using System.Diagnostics;
using System.Globalization;
using TypeScriptCS.Compilation;
using TypeScriptCS.Session;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.IncrementalObserver;

internal sealed record ObservationRunResult(
    ColdBaselineDocument Baseline,
    WarmObservationDocument Warm,
    GenerationDiffDocument Diffs,
    long PostDisposeForcedGcManagedHeapBytes);

internal static class ObservationRunner
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static async Task<ObservationRunResult> RunAsync(
        string scenarioName,
        string projectInput,
        string projectInputForReport,
        IReadOnlyList<SequenceStep> steps,
        Func<IIncrementalWarmDriver>? driverFactory = null,
        CancellationToken cancellationToken = default)
    {
        if (steps.Count == 0 || !string.Equals(steps[0].Label, "initial", StringComparison.Ordinal))
        {
            throw new ArgumentException("Normalized sequence must start with the initial empty step.", nameof(steps));
        }

        var projectDirectory = ResolveProjectDirectory(projectInput);
        var warmDriver = driverFactory?.Invoke() ?? new SyntaxReuseWarmDriver();
        var overlay = new CumulativeOverlay(projectDirectory);
        var process = Process.GetCurrentProcess();
        var warmIdentity = new ObjectIdentityTracker();
        var coldIdentity = new ObjectIdentityTracker();
        var warmGenerations = new List<WarmGenerationObservation>(steps.Count);
        var coldGenerations = new List<CompilationObservation>(steps.Count);
        var generationDiffs = new List<GenerationDiffObservation>(steps.Count);
        WarmDriverGeneration? previousWarm = null;
        WarmDriverGeneration? unconsumedWarm = null;
        Dictionary<string, ProjectFileState>? previousProjectStates = null;
        IReadOnlyList<DiagnosticObservation> previousColdDiagnostics = [];

        try
        {
            for (var generation = 0; generation < steps.Count; generation++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var step = steps[generation];
                if (generation > 0)
                {
                    overlay.Apply(step.Operations);
                }

                var currentOverlay = overlay.Build();

                var warmBefore = MemorySampler.Capture(process);
                var warmStopwatch = Stopwatch.StartNew();
                var warm = generation == 0
                    ? await warmDriver.CreateAsync(projectInput, cancellationToken).ConfigureAwait(false)
                    : await warmDriver.UpdateAsync(previousWarm!, currentOverlay, cancellationToken).ConfigureAwait(false);
                warmStopwatch.Stop();
                var warmAfter = MemorySampler.Capture(process);
                unconsumedWarm = warm;

                var warmObserved = ObserveCompilation(
                    warm.Compilation,
                    step,
                    generation,
                    projectDirectory,
                    warmIdentity,
                    warmStopwatch,
                    MemorySampler.Between(warmBefore, warmAfter));
                var warmParsed = previousProjectStates is null
                    ? BuildInitialParseReuse(warmObserved.States, generation)
                    : BuildParseReuse(previousProjectStates, warmObserved.States, generation - 1, generation);
                var warmGeneration = new WarmGenerationObservation(
                    warmObserved.Observation,
                    warm.SyntaxCache,
                    warmParsed,
                    warm.Driver);
                warmGenerations.Add(warmGeneration);

                if (previousWarm is not null)
                {
                    previousWarm.Compilation.Snapshot.Dispose();
                }

                previousWarm = warm;
                unconsumedWarm = null;
                previousProjectStates = warmObserved.States;

                var coldBefore = MemorySampler.Capture(process);
                var coldStopwatch = Stopwatch.StartNew();
                var coldCompilation = await ProjectSnapshot.CreateForDiagnosticsAsync(
                    projectInput,
                    currentOverlay,
                    cancellationToken).ConfigureAwait(false);
                coldStopwatch.Stop();
                var coldAfter = MemorySampler.Capture(process);
                CompilationObservation coldObservation;
                try
                {
                    coldObservation = ObserveCompilation(
                        coldCompilation,
                        step,
                        generation,
                        projectDirectory,
                        coldIdentity,
                        coldStopwatch,
                        MemorySampler.Between(coldBefore, coldAfter)).Observation;
                }
                finally
                {
                    coldCompilation.Snapshot.Dispose();
                }

                coldGenerations.Add(coldObservation);
                var warmOnly = DiagnosticFormatter.Diff(coldObservation.Diagnostics, warmGeneration.Compilation.Diagnostics);
                var coldOnly = DiagnosticFormatter.Diff(warmGeneration.Compilation.Diagnostics, coldObservation.Diagnostics);
                var addedSincePrevious = DiagnosticFormatter.Diff(previousColdDiagnostics, coldObservation.Diagnostics);
                var removedSincePrevious = DiagnosticFormatter.Diff(coldObservation.Diagnostics, previousColdDiagnostics);
                var invariantAssertions = EvaluateGenerationInvariants(
                    generation,
                    warmGeneration,
                    coldObservation,
                    warmOnly,
                    coldOnly);
                var generationPassed = invariantAssertions.All(static assertion => assertion.Passed);
                generationDiffs.Add(new GenerationDiffObservation(
                    generation,
                    step.Label,
                    coldOnly.Count == 0 && warmOnly.Count == 0,
                    coldObservation.DiagnosticCounts.Total,
                    warmGeneration.Compilation.DiagnosticCounts.Total,
                    coldOnly,
                    warmOnly,
                    addedSincePrevious,
                    removedSincePrevious,
                    warmGeneration.SyntaxCache?.HitsDelta ?? 0,
                    warmGeneration.SyntaxCache?.MissesDelta ?? 0,
                    warmGeneration.ParseReuse?.ReusedCount ?? 0,
                    warmGeneration.ParseReuse?.ReparsedCount ?? 0,
                    warmGeneration.ParseReuse?.AddedCount ?? 0,
                    warmGeneration.ParseReuse?.DeletedCount ?? 0,
                    warmGeneration.Compilation.Timing.ElapsedMilliseconds,
                    coldObservation.Timing.ElapsedMilliseconds,
                    warmGeneration.Compilation.Memory.AllocatedBytesDelta,
                    coldObservation.Memory.AllocatedBytesDelta,
                    generationPassed,
                    invariantAssertions));
                previousColdDiagnostics = coldObservation.Diagnostics;
            }
        }
        finally
        {
            unconsumedWarm?.Compilation.Snapshot.Dispose();
            previousWarm?.Compilation.Snapshot.Dispose();
            warmDriver.Dispose();
        }

        var postDisposeHeap = MemorySampler.ForceGcCheckpoint();
        var baseline = new ColdBaselineDocument(
            ObserverSchema.Version,
            "cold-baseline",
            scenarioName,
            projectInputForReport,
            ObserverSchema.CaptureMode,
            coldGenerations);
        var warmDocument = new WarmObservationDocument(
            ObserverSchema.Version,
            "warm-observation",
            scenarioName,
            projectInputForReport,
            ObserverSchema.CaptureMode,
            warmDriver.Name,
            FormalPerformanceClaim: false,
            warmGenerations);
        var diffDocument = new GenerationDiffDocument(
            ObserverSchema.Version,
            "diagnostic-diff",
            scenarioName,
            generationDiffs.All(static diff => diff.Passed),
            generationDiffs);
        return new ObservationRunResult(baseline, warmDocument, diffDocument, postDisposeHeap);
    }

    internal static string ResolveProjectDirectory(string projectInput)
    {
        var fullPath = Path.GetFullPath(projectInput);
        if (Directory.Exists(fullPath))
        {
            return Path.TrimEndingDirectorySeparator(fullPath);
        }

        if (File.Exists(fullPath))
        {
            return Path.GetDirectoryName(fullPath) ?? throw new ArgumentException($"Project file has no parent directory: {projectInput}");
        }

        throw new FileNotFoundException($"Project input was not found: {projectInput}", fullPath);
    }

    private static ObservedCompilation ObserveCompilation(
        ProjectSnapshotCompilation compilation,
        SequenceStep step,
        int generation,
        string projectDirectory,
        ObjectIdentityTracker identityTracker,
        Stopwatch stopwatch,
        MemoryObservation memory)
    {
        var snapshot = compilation.Snapshot;
        var result = compilation.Result;
        var snapshotFiles = snapshot.Files.Values
            .Select(file => new SnapshotFileObservation(
                RelativePath(projectDirectory, file.Path),
                file.Length,
                file.ContentVersion,
                file.IsOverlay))
            .OrderBy(static file => file.RelativePath, StringComparer.Ordinal)
            .ToArray();
        var snapshotObservation = new SnapshotObservation(
            snapshot.Generation,
            snapshot.ModulePaths.Count,
            snapshot.Files.Count,
            snapshotFiles);

        var states = new Dictionary<string, ProjectFileState>(PathComparer);
        foreach (var file in result.Files)
        {
            var relativePath = RelativePath(projectDirectory, file.Source.FilePath);
            var syntaxId = identityTracker.GetId(file.Syntax);
            var sourceId = identityTracker.GetId(file.Source);
            snapshot.Files.TryGetValue(file.Source.FilePath, out var snapshotFile);
            states[relativePath] = new ProjectFileState(
                file.Syntax,
                file.Source,
                syntaxId,
                sourceId,
                snapshotFile?.ContentVersion);
        }

        var projectFiles = states.Keys.Order(StringComparer.Ordinal).ToArray();
        var identities = projectFiles
            .Select(relativePath =>
            {
                var file = result.Files.First(candidate =>
                    string.Equals(RelativePath(projectDirectory, candidate.Source.FilePath), relativePath, StringComparison.Ordinal));
                var state = states[relativePath];
                return new ProjectFileObservation(
                    relativePath,
                    file.IsDeclarationFile,
                    file.IsJsonFile,
                    state.SyntaxId,
                    state.SourceId);
            })
            .ToArray();
        var diagnostics = DiagnosticFormatter.Observe(result, snapshot);
        var observation = new CompilationObservation(
            generation,
            step.Label,
            step.Coverage,
            step.Operations,
            snapshotObservation,
            projectFiles,
            identities,
            result.LoadedLibraryFiles.Count,
            diagnostics,
            DiagnosticFormatter.Count(diagnostics),
            MemorySampler.Timing(stopwatch),
            memory);
        return new ObservedCompilation(observation, states);
    }

    private static ParseReuseObservation BuildInitialParseReuse(
        Dictionary<string, ProjectFileState> current,
        int generation)
    {
        var files = current.Keys
            .Order(StringComparer.Ordinal)
            .Select(path =>
            {
                var state = current[path];
                return new FileSyntaxReuseObservation(
                    path,
                    "initial",
                    PreviousPresent: false,
                    CurrentPresent: true,
                    SyntaxReferenceReused: false,
                    SourceReferenceReused: false,
                    ContentChanged: null,
                    PreviousContentVersion: null,
                    CurrentContentVersion: state.ContentVersion,
                    PreviousSyntaxId: null,
                    CurrentSyntaxId: state.SyntaxId);
            })
            .ToArray();
        return new ParseReuseObservation(
            generation,
            generation,
            current.Count,
            ReusedCount: 0,
            ReparsedCount: 0,
            AddedCount: 0,
            DeletedCount: 0,
            InitialCount: current.Count,
            files);
    }

    private static ParseReuseObservation BuildParseReuse(
        Dictionary<string, ProjectFileState> previous,
        Dictionary<string, ProjectFileState> current,
        int previousGeneration,
        int generation)
    {
        var paths = previous.Keys.Concat(current.Keys).Distinct(PathComparer).Order(StringComparer.Ordinal).ToArray();
        var files = new List<FileSyntaxReuseObservation>(paths.Length);
        var reused = 0;
        var reparsed = 0;
        var added = 0;
        var deleted = 0;
        foreach (var path in paths)
        {
            previous.TryGetValue(path, out var previousState);
            current.TryGetValue(path, out var currentState);
            var previousPresent = previousState is not null;
            var currentPresent = currentState is not null;
            var syntaxReused = previousPresent && currentPresent && ReferenceEquals(previousState!.Syntax, currentState!.Syntax);
            var sourceReused = previousPresent && currentPresent && ReferenceEquals(previousState!.Source, currentState!.Source);
            bool? contentChanged = previousState?.ContentVersion is not null && currentState?.ContentVersion is not null
                ? !string.Equals(previousState.ContentVersion, currentState.ContentVersion, StringComparison.Ordinal)
                : null;
            var status = previousPresent && currentPresent
                ? syntaxReused ? "reused" : "reparsed"
                : currentPresent ? "added" : "deleted";
            switch (status)
            {
                case "reused":
                    reused++;
                    break;
                case "reparsed":
                    reparsed++;
                    break;
                case "added":
                    added++;
                    break;
                case "deleted":
                    deleted++;
                    break;
            }

            files.Add(new FileSyntaxReuseObservation(
                path,
                status,
                previousPresent,
                currentPresent,
                syntaxReused,
                sourceReused,
                contentChanged,
                previousState?.ContentVersion,
                currentState?.ContentVersion,
                previousState?.SyntaxId,
                currentState?.SyntaxId));
        }

        return new ParseReuseObservation(
            previousGeneration,
            generation,
            current.Count,
            reused,
            reparsed,
            added,
            deleted,
            InitialCount: 0,
            files);
    }

    private static IReadOnlyList<AssertionObservation> EvaluateGenerationInvariants(
        int generation,
        WarmGenerationObservation warm,
        CompilationObservation cold,
        IReadOnlyList<DiagnosticObservation> warmOnly,
        IReadOnlyList<DiagnosticObservation> coldOnly)
    {
        var assertions = new List<AssertionObservation>();

        var parity = warmOnly.Count == 0 && coldOnly.Count == 0;
        assertions.Add(new AssertionObservation(
            "cold-warm-diagnostic-parity",
            parity,
            parity
                ? $"cold={cold.DiagnosticCounts.Total} warm={warm.Compilation.DiagnosticCounts.Total} exact full diagnostics match"
                : $"coldOnly={coldOnly.Count} warmOnly={warmOnly.Count}; first={FormatFirstMismatch(coldOnly, warmOnly)}"));

        var warmFiles = warm.Compilation.ProjectFiles;
        var coldFiles = cold.ProjectFiles;
        var fileSetParity = warmFiles.Count == coldFiles.Count &&
            warmFiles.SequenceEqual(coldFiles, StringComparer.Ordinal);
        assertions.Add(new AssertionObservation(
            "cold-warm-project-file-set-parity",
            fileSetParity,
            fileSetParity
                ? $"files={warmFiles.Count} identical"
                : $"warm={string.Join(',', warmFiles)} cold={string.Join(',', coldFiles)}"));

        var reuseViolations = new List<string>();
        var parseReuse = warm.ParseReuse;
        if (parseReuse is not null)
        {
            var initialGeneration = parseReuse.InitialCount > 0;
            foreach (var file in parseReuse.Files)
            {
                if (file.PreviousPresent && file.CurrentPresent)
                {
                    if (file.ContentChanged == false && !file.SyntaxReferenceReused)
                    {
                        reuseViolations.Add($"{file.RelativePath}:unchanged-not-reused");
                    }

                    if (file.ContentChanged == true && file.SyntaxReferenceReused)
                    {
                        reuseViolations.Add($"{file.RelativePath}:changed-but-reused");
                    }

                    if (file.SyntaxReferenceReused != file.SourceReferenceReused)
                    {
                        reuseViolations.Add($"{file.RelativePath}:source-syntax-reuse-mismatch");
                    }
                }

                if (initialGeneration && file.Status != "initial")
                {
                    reuseViolations.Add($"{file.RelativePath}:initial-status={file.Status}");
                }
            }
        }
        else
        {
            reuseViolations.Add("missing-parse-reuse-observation");
        }

        assertions.Add(new AssertionObservation(
            "syntax-reference-reuse-invariants",
            reuseViolations.Count == 0,
            reuseViolations.Count == 0
                ? $"reused={parseReuse?.ReusedCount ?? 0} reparsed={parseReuse?.ReparsedCount ?? 0} added={parseReuse?.AddedCount ?? 0} deleted={parseReuse?.DeletedCount ?? 0} initial={parseReuse?.InitialCount ?? 0}"
                : string.Join("; ", reuseViolations.Take(8))));

        var cache = warm.SyntaxCache;
        var cacheViolations = new List<string>();
        if (cache is not null && parseReuse is not null)
        {
            if (!cache.ScopeReleased)
            {
                cacheViolations.Add("syntax-cache-scope-leaked");
            }

            if (cache.GenerationDelta != 1)
            {
                cacheViolations.Add($"generation-delta={cache.GenerationDelta}");
            }

            if (cache.HitsDelta + cache.MissesDelta <= 0)
            {
                cacheViolations.Add("no-parse-activity");
            }

            if (cache.HitsDelta < parseReuse.ReusedCount)
            {
                cacheViolations.Add($"hits={cache.HitsDelta}<reused={parseReuse.ReusedCount}");
            }

            var requiredMisses = parseReuse.ReparsedCount + parseReuse.AddedCount + parseReuse.InitialCount;
            if (cache.MissesDelta < requiredMisses)
            {
                cacheViolations.Add($"misses={cache.MissesDelta}<required={requiredMisses}");
            }

            if (cache.EntryCount < parseReuse.CurrentFileCount)
            {
                cacheViolations.Add($"entries={cache.EntryCount}<files={parseReuse.CurrentFileCount}");
            }

            if (generation == 0 && cache.HitsDelta != 0)
            {
                cacheViolations.Add($"initial-hits={cache.HitsDelta}");
            }
        }
        assertions.Add(new AssertionObservation(
            "syntax-cache-generation-invariants",
            cacheViolations.Count == 0,
            cacheViolations.Count == 0
                ? cache is null
                    ? "driver has no syntax cache"
                    : $"hitsDelta={cache.HitsDelta} missesDelta={cache.MissesDelta} entries={cache.EntryCount} generation={cache.Generation} scopeReleased=true"
                : string.Join("; ", cacheViolations)));

        var diagnosticViolations = new List<string>();
        foreach (var diagnostic in warm.Compilation.Diagnostics.Concat(cold.Diagnostics))
        {
            if (string.IsNullOrWhiteSpace(diagnostic.Message))
            {
                diagnosticViolations.Add($"TS{diagnostic.Code}:empty-message");
            }

            if (!string.IsNullOrEmpty(diagnostic.FilePath))
            {
                if (diagnostic.Location is null)
                {
                    diagnosticViolations.Add($"TS{diagnostic.Code}:missing-location:{diagnostic.RelativePath}");
                }
                else if (diagnostic.Location.SpanStart < 0 || diagnostic.Location.SpanLength < 0)
                {
                    diagnosticViolations.Add($"TS{diagnostic.Code}:negative-span");
                }
            }
        }
        assertions.Add(new AssertionObservation(
            "diagnostic-location-code-message-completeness",
            diagnosticViolations.Count == 0,
            diagnosticViolations.Count == 0
                ? $"checked={warm.Compilation.Diagnostics.Count + cold.Diagnostics.Count} diagnostics"
                : string.Join("; ", diagnosticViolations.Distinct(StringComparer.Ordinal).Take(8))));

        var snapshotViolation = new List<string>();
        if (warm.Compilation.Snapshot.Generation != generation)
        {
            snapshotViolation.Add($"warmSnapshotGeneration={warm.Compilation.Snapshot.Generation} expected={generation}");
        }

        if (cold.Snapshot.Generation != 0)
        {
            snapshotViolation.Add($"coldSnapshotGeneration={cold.Snapshot.Generation} expected=0");
        }

        assertions.Add(new AssertionObservation(
            "project-snapshot-generation-isolation",
            snapshotViolation.Count == 0,
            snapshotViolation.Count == 0
                ? $"warmSnapshotGeneration={warm.Compilation.Snapshot.Generation} coldSnapshotGeneration={cold.Snapshot.Generation} captureMode={ObserverSchema.CaptureMode}"
                : string.Join("; ", snapshotViolation)));

        var timingViolations = new List<string>();
        if (warm.Compilation.Timing.ElapsedMilliseconds <= 0 || cold.Timing.ElapsedMilliseconds <= 0)
        {
            timingViolations.Add("non-positive elapsed time");
        }

        if (warm.Compilation.Memory.AllocatedBytesDelta < 0 || cold.Memory.AllocatedBytesDelta < 0)
        {
            timingViolations.Add("negative allocated bytes delta");
        }

        assertions.Add(new AssertionObservation(
            "timing-and-memory-statistics-present",
            timingViolations.Count == 0,
            timingViolations.Count == 0
                ? $"warmMs={warm.Compilation.Timing.ElapsedMilliseconds:F3} coldMs={cold.Timing.ElapsedMilliseconds:F3} warmAlloc={warm.Compilation.Memory.AllocatedBytesDelta} coldAlloc={cold.Memory.AllocatedBytesDelta}"
                : string.Join("; ", timingViolations)));
        return assertions;
    }

    private static string FormatFirstMismatch(
        IReadOnlyList<DiagnosticObservation> coldOnly,
        IReadOnlyList<DiagnosticObservation> warmOnly)
    {
        if (coldOnly.Count > 0)
        {
            return "cold-only " + coldOnly[0].Key;
        }

        return "warm-only " + warmOnly[0].Key;
    }

    private static string RelativePath(string root, string path) =>
        Path.GetRelativePath(root, path).Replace('\\', '/');

    private sealed record ProjectFileState(
        SourceFileSyntax Syntax,
        SourceText Source,
        long SyntaxId,
        long SourceId,
        string? ContentVersion);

    private sealed record ObservedCompilation(
        CompilationObservation Observation,
        Dictionary<string, ProjectFileState> States);
}
