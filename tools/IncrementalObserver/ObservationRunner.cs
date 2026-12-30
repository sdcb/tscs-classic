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

                if (warm.Driver.SemanticIncremental.Enabled)
                {
                    var semanticWithElapsed = warm.Driver.SemanticIncremental with
                    {
                        ElapsedMilliseconds = warmStopwatch.Elapsed.TotalMilliseconds,
                    };
                    warm = warm with
                    {
                        Driver = warm.Driver with { SemanticIncremental = semanticWithElapsed },
                    };
                    unconsumedWarm = warm;
                }

                var warmObserved = ObserveCompilation(
                    warm.Compilation,
                    step,
                    generation,
                    projectDirectory,
                    warmIdentity,
                    warmStopwatch,
                    MemorySampler.Between(warmBefore, warmAfter),
                    checkerEntryCount: warm.Driver.SemanticIncremental.Enabled
                        ? warm.Driver.SemanticIncremental.SemanticCheckEntryCount
                        : null,
                    checkerEntriesObserved: warm.Driver.SemanticIncremental.Enabled
                        ? warm.Driver.SemanticIncremental.SemanticCheckEntriesObserved
                        : null,
                    projectCheckerEntryCount: warm.Driver.SemanticIncremental.Enabled
                        ? warm.Driver.SemanticIncremental.ProjectSemanticCheckEntryCount
                        : null,
                    bundledLibraryCheckerEntryCount: warm.Driver.SemanticIncremental.Enabled
                        ? warm.Driver.SemanticIncremental.BundledLibrarySemanticCheckEntryCount
                        : null);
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
                var coldCheckEntries = new SemanticCheckEntryCounter();
                var coldCompilation = await ProjectSnapshot.CreateForDiagnosticsAsync(
                    projectInput,
                    currentOverlay,
                    cancellationToken,
                    coldCheckEntries.Observe).ConfigureAwait(false);
                coldStopwatch.Stop();
                var coldAfter = MemorySampler.Capture(process);
                CompilationObservation coldObservation;
                try
                {
                    var coldView = DriverCompilationView.FromProjectSnapshotCompilation(coldCompilation);
                    coldObservation = ObserveCompilation(
                        coldView,
                        step,
                        generation,
                        projectDirectory,
                        coldIdentity,
                        coldStopwatch,
                        MemorySampler.Between(coldBefore, coldAfter),
                        checkerEntryCount: coldCheckEntries.Total,
                        checkerEntriesObserved: true,
                        projectCheckerEntryCount: coldCheckEntries.Project,
                        bundledLibraryCheckerEntryCount: coldCheckEntries.BundledLibrary).Observation;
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
                var semantic = warmGeneration.Driver.SemanticIncremental;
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
                    invariantAssertions)
                {
                    SemanticDecision = semantic.Enabled ? semantic.Decision : null,
                    SemanticCheckedFiles = semantic.Enabled ? semantic.CheckedFileCount : null,
                    SemanticSkippedFiles = semantic.Enabled ? semantic.SkippedFileCount : null,
                    SemanticCheckEntries = semantic.Enabled ? semantic.SemanticCheckEntryCount : null,
                    SemanticFallbackCount = semantic.Enabled ? semantic.FallbackCount : null,
                    SemanticFallbackReasons = semantic.Enabled ? semantic.FallbackReasons : null,
                    SemanticPlanFallbackReasons = semantic.Enabled ? semantic.PlanFallbackReasons : null,
                    ColdCheckerEntries = coldObservation.CheckerEntryCount,
                    WarmCheckerEntries = warmGeneration.Compilation.CheckerEntryCount,
                    ColdProjectCheckerEntries = coldObservation.ProjectCheckerEntryCount,
                    WarmProjectCheckerEntries = warmGeneration.Compilation.ProjectCheckerEntryCount,
                    ColdBundledLibraryCheckerEntries = coldObservation.BundledLibraryCheckerEntryCount,
                    WarmBundledLibraryCheckerEntries = warmGeneration.Compilation.BundledLibraryCheckerEntryCount,
                    SemanticFallbackCode = semantic.Enabled ? semantic.FallbackCode : null,
                    SemanticFallbackSubject = semantic.Enabled ? semantic.FallbackSubject : null,
                });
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
        DriverCompilationView compilation,
        SequenceStep step,
        int generation,
        string projectDirectory,
        ObjectIdentityTracker identityTracker,
        Stopwatch stopwatch,
        MemoryObservation memory,
        int? checkerEntryCount = null,
        bool? checkerEntriesObserved = null,
        int? projectCheckerEntryCount = null,
        int? bundledLibraryCheckerEntryCount = null)
    {
        var snapshot = compilation.Snapshot;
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
        var filesByRelativePath = new Dictionary<string, DriverFileView>(PathComparer);
        foreach (var file in compilation.Files)
        {
            var relativePath = RelativePath(projectDirectory, file.FilePath);
            var syntaxId = identityTracker.GetId(file.Syntax);
            var sourceId = identityTracker.GetId(file.Source);
            snapshot.Files.TryGetValue(file.FilePath, out var snapshotFile);
            filesByRelativePath[relativePath] = file;
            states[relativePath] = new ProjectFileState(
                file.Syntax,
                file.Source,
                syntaxId,
                sourceId,
                snapshotFile?.ContentVersion,
                file.WasChecked,
                file.WasReused);
        }

        var projectFiles = states.Keys.Order(StringComparer.Ordinal).ToArray();
        var identities = projectFiles
            .Select(relativePath =>
            {
                var file = filesByRelativePath[relativePath];
                var state = states[relativePath];
                return new ProjectFileObservation(
                    relativePath,
                    file.IsDeclarationFile,
                    file.IsJsonFile,
                    state.SyntaxId,
                    state.SourceId)
                {
                    WasChecked = state.WasChecked,
                    WasReused = state.WasReused,
                };
            })
            .ToArray();
        var sources = compilation.Files.ToDictionary(static file => file.FilePath, static file => file.Source, PathComparer);
        var diagnostics = DiagnosticFormatter.Observe(compilation.Diagnostics, snapshot, sources);
        var observation = new CompilationObservation(
            generation,
            step.Label,
            step.Coverage,
            step.Operations,
            snapshotObservation,
            projectFiles,
            identities,
            compilation.LoadedLibraryCount,
            diagnostics,
            DiagnosticFormatter.Count(diagnostics),
            MemorySampler.Timing(stopwatch),
            memory)
        {
            CheckerEntryCount = checkerEntryCount,
            CheckerEntriesObserved = checkerEntriesObserved,
            ProjectCheckerEntryCount = projectCheckerEntryCount,
            BundledLibraryCheckerEntryCount = bundledLibraryCheckerEntryCount,
        };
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

        var warmSnapshotFiles = warm.Compilation.Snapshot.Files.ToDictionary(
            static file => file.RelativePath,
            StringComparer.Ordinal);
        var coldSnapshotFiles = cold.Snapshot.Files.ToDictionary(
            static file => file.RelativePath,
            StringComparer.Ordinal);
        var contentViolations = new List<string>();
        foreach (var path in warmSnapshotFiles.Keys.Union(coldSnapshotFiles.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (!warmSnapshotFiles.TryGetValue(path, out var warmFile))
            {
                contentViolations.Add(path + ":cold-only");
            }
            else if (!coldSnapshotFiles.TryGetValue(path, out var coldFile))
            {
                contentViolations.Add(path + ":warm-only");
            }
            else if (warmFile.Length != coldFile.Length ||
                     !string.Equals(warmFile.ContentVersion, coldFile.ContentVersion, StringComparison.Ordinal))
            {
                contentViolations.Add(path + ":content-version-mismatch");
            }
        }
        assertions.Add(new AssertionObservation(
            "cold-warm-snapshot-content-parity",
            contentViolations.Count == 0,
            contentViolations.Count == 0
                ? $"files={warmSnapshotFiles.Count} identical lengths and content hashes"
                : string.Join("; ", contentViolations.Take(8))));

        var coldCheckerObserved = cold.CheckerEntriesObserved == true &&
            cold.CheckerEntryCount is >= 0 &&
            cold.ProjectCheckerEntryCount is >= 0 &&
            cold.BundledLibraryCheckerEntryCount is >= 0;
        assertions.Add(new AssertionObservation(
            "cold-checker-entry-observation",
            coldCheckerObserved,
            coldCheckerObserved
                ? $"coldCheckerEntries={cold.CheckerEntryCount} project={cold.ProjectCheckerEntryCount} bundledLibrary={cold.BundledLibraryCheckerEntryCount} observed=true"
                : $"coldCheckerEntries={cold.CheckerEntryCount} project={cold.ProjectCheckerEntryCount} bundledLibrary={cold.BundledLibraryCheckerEntryCount} observed={cold.CheckerEntriesObserved}"));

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

        if (warm.Driver.SemanticIncrementalSupported || warm.Driver.SemanticIncremental.Enabled)
        {
            assertions.Add(EvaluateSemanticInvariants(warm, cold));
        }

        return assertions;
    }

    private static AssertionObservation EvaluateSemanticInvariants(
        WarmGenerationObservation warm,
        CompilationObservation cold)
    {
        var semantic = warm.Driver.SemanticIncremental;
        var violations = new List<string>();
        if (!warm.Driver.SemanticIncrementalSupported)
        {
            violations.Add("driver-does-not-support-semantic-incremental");
        }

        if (!semantic.Enabled)
        {
            violations.Add("semantic-incremental-not-enabled");
        }

        if (!string.Equals(semantic.Provider, "SemanticIncrementalSession", StringComparison.Ordinal))
        {
            violations.Add($"provider={semantic.Provider}");
        }

        var identities = warm.Compilation.ProjectFileIdentities;
        var checkedFlags = identities.Count(static file => file.WasChecked == true);
        var reusedFlags = identities.Count(static file => file.WasReused == true);
        var missingFlags = identities.Count(static file => file.WasChecked is null || file.WasReused is null);
        var bothFlags = identities.Count(static file => file.WasChecked == true && file.WasReused == true);
        var neitherFlags = identities.Count(static file => file.WasChecked == false && file.WasReused == false);
        if (missingFlags != 0)
        {
            violations.Add($"files-without-semantic-flags={missingFlags}");
        }

        if (bothFlags != 0 || neitherFlags != 0)
        {
            violations.Add($"invalid-semantic-flags both={bothFlags} neither={neitherFlags}");
        }

        CompareInt("checkedFileCount", semantic.CheckedFileCount, checkedFlags);
        CompareInt("skippedFileCount", semantic.SkippedFileCount, reusedFlags);
        CompareInt("moduleCount", semantic.ModuleCount, warm.Compilation.Snapshot.ModuleCount);
        CompareInt("moduleFileIdentityCount", semantic.ModuleCount, identities.Count);
        CompareInt("reusedModules", checkedInt(semantic.ReusedModules), reusedFlags);
        CompareInt("invalidatedModules", semantic.InvalidatedModules, checkedFlags);
        CompareInt("reusedDeclarations", checkedInt(semantic.ReusedDeclarations), 0);
        CompareInt("reusedTypes", checkedInt(semantic.ReusedTypes), 0);
        CompareInt("reusedSymbols", checkedInt(semantic.ReusedSymbols), 0);
        if (semantic.SemanticCheckEntryCount is null)
        {
            violations.Add("semanticCheckEntryCount=missing");
        }
        else if (warm.Compilation.CheckerEntryCount is { } observedEntries &&
                 semantic.SemanticCheckEntryCount != observedEntries)
        {
            violations.Add(
                $"semanticCheckEntryCount={semantic.SemanticCheckEntryCount} compilationObserved={observedEntries}");
        }

        if (semantic.ProjectSemanticCheckEntryCount is null ||
            semantic.BundledLibrarySemanticCheckEntryCount is null ||
            semantic.SemanticCheckEntryCount is null ||
            semantic.ProjectSemanticCheckEntryCount + semantic.BundledLibrarySemanticCheckEntryCount !=
                semantic.SemanticCheckEntryCount)
        {
            violations.Add(
                $"semanticCheckEntryBreakdown project={semantic.ProjectSemanticCheckEntryCount} bundledLibrary={semantic.BundledLibrarySemanticCheckEntryCount} total={semantic.SemanticCheckEntryCount}");
        }

        if (warm.Compilation.ProjectCheckerEntryCount is { } compilationProjectEntries &&
            semantic.ProjectSemanticCheckEntryCount != compilationProjectEntries)
        {
            violations.Add(
                $"projectSemanticCheckEntryCount={semantic.ProjectSemanticCheckEntryCount} compilationObserved={compilationProjectEntries}");
        }

        if (warm.Compilation.BundledLibraryCheckerEntryCount is { } compilationBundledEntries &&
            semantic.BundledLibrarySemanticCheckEntryCount != compilationBundledEntries)
        {
            violations.Add(
                $"bundledLibrarySemanticCheckEntryCount={semantic.BundledLibrarySemanticCheckEntryCount} compilationObserved={compilationBundledEntries}");
        }

        if (warm.Compilation.CheckerEntryCount is { } compilationTotalEntries &&
            (warm.Compilation.ProjectCheckerEntryCount is not { } observedProjectEntries ||
             warm.Compilation.BundledLibraryCheckerEntryCount is not { } observedBundledEntries ||
             observedProjectEntries + observedBundledEntries != compilationTotalEntries))
        {
            violations.Add(
                $"warmCheckerEntryBreakdown project={warm.Compilation.ProjectCheckerEntryCount} bundledLibrary={warm.Compilation.BundledLibraryCheckerEntryCount} total={compilationTotalEntries}");
        }

        if (cold.CheckerEntryCount is { } coldTotalEntries &&
            (cold.ProjectCheckerEntryCount is not { } coldProjectEntries ||
             cold.BundledLibraryCheckerEntryCount is not { } coldBundledEntries ||
             coldProjectEntries + coldBundledEntries != coldTotalEntries))
        {
            violations.Add(
                $"coldCheckerEntryBreakdown project={cold.ProjectCheckerEntryCount} bundledLibrary={cold.BundledLibraryCheckerEntryCount} total={coldTotalEntries}");
        }

        if (warm.Compilation.CheckerEntriesObserved is { } compilationObserved &&
            semantic.SemanticCheckEntriesObserved != compilationObserved)
        {
            violations.Add(
                $"semanticCheckEntriesObserved={semantic.SemanticCheckEntriesObserved} compilationObserved={compilationObserved}");
        }
        if (semantic.CheckedFileCount is { } checkedCount &&
            semantic.SkippedFileCount is { } skippedCount &&
            semantic.ModuleCount is { } moduleCount &&
            checkedCount + skippedCount != moduleCount)
        {
            violations.Add($"checked+skipped={checkedCount + skippedCount}!=modules={moduleCount}");
        }

        var fallbackCount = semantic.FallbackCount ?? -1;
        var fallbackTotal = semantic.FallbackReasons?.Sum(static reason => reason.Count) ?? -1;
        var planFallbackCount = semantic.PlanFallbackCount ?? -1;
        var planFallbackTotal = semantic.PlanFallbackReasons?.Sum(static reason => reason.Count) ?? -1;
        if (fallbackCount < 0 || fallbackCount != fallbackTotal)
        {
            violations.Add($"fallbackCount={fallbackCount} reasonsTotal={fallbackTotal}");
        }

        if (fallbackCount > 0 && string.IsNullOrWhiteSpace(semantic.FallbackCode))
        {
            violations.Add("fallback-cause-code-missing");
        }
        else if (fallbackCount == 0 && !string.IsNullOrWhiteSpace(semantic.FallbackCode))
        {
            violations.Add($"unexpected-fallback-cause-code={semantic.FallbackCode}");
        }

        if (planFallbackCount < 0 || planFallbackCount != planFallbackTotal)
        {
            violations.Add($"planFallbackCount={planFallbackCount} reasonsTotal={planFallbackTotal}");
        }

        if (fallbackCount > 0 &&
            (semantic.SkippedFileCount != 0 || semantic.CheckedFileCount != semantic.ModuleCount))
        {
            violations.Add(
                $"fallback-not-full-rebuild checked={semantic.CheckedFileCount} skipped={semantic.SkippedFileCount} modules={semantic.ModuleCount}");
        }

        var decision = semantic.Decision;
        if (string.IsNullOrWhiteSpace(decision))
        {
            violations.Add("missing-decision");
        }
        else if (decision is not ("Baseline" or "NoChanges" or "Incremental" or "FullRebuild"))
        {
            violations.Add($"unknown-decision={decision}");
        }

        var observed = semantic.SemanticCheckEntriesObserved;
        if (observed is null)
        {
            violations.Add("semanticCheckEntriesObserved-missing");
        }
        else if (!observed.Value)
        {
            violations.Add("checker-entry-count-not-observed-from-checkpoint");
        }

        var pathAccountingCheckedModulePaths = ParseOptionalInt(
            semantic.Details,
            "checkedModulePaths");
        var pathAccountingUnexpected = ParseOptionalInt(
            semantic.Details,
            "unexpectedCheckedModulePaths");

        if (fallbackCount == 0 &&
            !string.Equals(decision, "Baseline", StringComparison.Ordinal))
        {
            var projectEntries = semantic.ProjectSemanticCheckEntryCount;
            if (projectEntries is null || projectEntries.Value < checkedFlags)
            {
                violations.Add(
                    $"candidateProjectCheckerEntries={projectEntries?.ToString(CultureInfo.InvariantCulture) ?? "missing"} expected>={checkedFlags}");
            }

            if (pathAccountingCheckedModulePaths is null || pathAccountingCheckedModulePaths.Value < checkedFlags)
            {
                violations.Add(
                    $"checkedModulePaths={pathAccountingCheckedModulePaths?.ToString(CultureInfo.InvariantCulture) ?? "missing"} expected>={checkedFlags}");
            }
            else if (projectEntries is { } entries && entries < pathAccountingCheckedModulePaths.Value)
            {
                violations.Add(
                    $"candidateProjectCheckerEntries={entries} expected>={pathAccountingCheckedModulePaths.Value}");
            }

            if (pathAccountingUnexpected is null || pathAccountingUnexpected.Value != 0)
            {
                violations.Add(
                    $"unexpectedCheckedModulePaths={pathAccountingUnexpected?.ToString(CultureInfo.InvariantCulture) ?? "missing"} expected=0");
            }
        }

        if ((string.Equals(decision, "Baseline", StringComparison.Ordinal) || fallbackCount > 0) &&
            cold.CheckerEntryCount is { } coldCheckerEntries)
        {
            CompareInt("fullCompileCheckerEntries", semantic.SemanticCheckEntryCount, coldCheckerEntries);
            CompareInt(
                "fullCompileProjectCheckerEntries",
                semantic.ProjectSemanticCheckEntryCount,
                cold.ProjectCheckerEntryCount ?? -1);
            CompareInt(
                "fullCompileBundledLibraryCheckerEntries",
                semantic.BundledLibrarySemanticCheckEntryCount,
                cold.BundledLibraryCheckerEntryCount ?? -1);
        }

        if (semantic.HasErrors is not { } hasErrors ||
            hasErrors != (warm.Compilation.DiagnosticCounts.Errors > 0))
        {
            violations.Add($"hasErrors={semantic.HasErrors} diagnosticErrors={warm.Compilation.DiagnosticCounts.Errors}");
        }

        if (semantic.ExitCode is not { } exitCode ||
            (semantic.HasErrors == false && exitCode != 0) ||
            (semantic.HasErrors == true && exitCode == 0))
        {
            violations.Add($"exitCode={semantic.ExitCode} hasErrors={semantic.HasErrors}");
        }

        var details = semantic.Details;
        var requiredDetailKeys = new[]
        {
            "decision",
            "parsedFiles",
            "checkedFiles",
            "checkedModulePaths",
            "unexpectedCheckedModulePaths",
            "skippedFiles",
            "semanticCheckEntries",
            "projectSemanticCheckEntries",
            "bundledLibrarySemanticCheckEntries",
            "semanticCheckEntriesObserved",
            "fallbackReasons",
            "planFallbackReasons",
            "fallbackDetail",
            "fallbackCode",
        };
        if (details is null || requiredDetailKeys.Any(key => !details.ContainsKey(key)))
        {
            violations.Add("semantic-detail-map-missing-required-keys");
        }

        if ((warm.Driver.Engine?.Contains("LocalReuse", StringComparison.Ordinal) ?? false) &&
            details is not null)
        {
            if (!details.TryGetValue("localReuse", out var localReuseMode) ||
                !string.Equals(localReuseMode, "experimental-enabled", StringComparison.Ordinal))
            {
                violations.Add("local-reuse-driver-missing-experimental-marker");
            }

            if (!details.TryGetValue("localReuseApplied", out var localReuseApplied) ||
                localReuseApplied is not ("true" or "false"))
            {
                violations.Add("local-reuse-driver-missing-applied-flag");
            }
            else if (localReuseApplied == "true" &&
                     (semantic.SemanticCheckEntriesObserved != true ||
                      semantic.FallbackCount != 0 ||
                      semantic.CheckedFileCount is not int localCheckedFiles ||
                      localCheckedFiles < 0 ||
                      semantic.ProjectSemanticCheckEntryCount is not int localProjectEntries ||
                      semantic.BundledLibrarySemanticCheckEntryCount is not int localBundledEntries ||
                      semantic.SemanticCheckEntryCount != localProjectEntries + localBundledEntries ||
                      pathAccountingCheckedModulePaths is not int localCheckedModulePaths ||
                      localCheckedModulePaths < localCheckedFiles ||
                      localProjectEntries < localCheckedModulePaths ||
                      pathAccountingUnexpected != 0))
            {
                violations.Add(
                    $"local-reuse-applied-stats-mismatch entries={semantic.SemanticCheckEntryCount} projectEntries={semantic.ProjectSemanticCheckEntryCount} bundledLibraryEntries={semantic.BundledLibrarySemanticCheckEntryCount} checked={semantic.CheckedFileCount} checkedModulePaths={pathAccountingCheckedModulePaths?.ToString(CultureInfo.InvariantCulture) ?? "missing"} unexpectedCheckedModulePaths={pathAccountingUnexpected?.ToString(CultureInfo.InvariantCulture) ?? "missing"} observed={semantic.SemanticCheckEntriesObserved} fallbacks={semantic.FallbackCount}");
            }
        }

        var parseFiles = warm.ParseReuse?.Files.ToDictionary(
            static file => file.RelativePath,
            StringComparer.Ordinal);
        foreach (var identity in identities.Where(static file => file.WasReused == true))
        {
            if (parseFiles is null ||
                !parseFiles.TryGetValue(identity.RelativePath, out var reuse) ||
                !reuse.SyntaxReferenceReused ||
                reuse.ContentChanged != false)
            {
                violations.Add($"skipped-file-not-content-identical-syntax-reuse:{identity.RelativePath}");
            }
        }

        return new AssertionObservation(
            "semantic-incremental-session-invariants",
            violations.Count == 0,
            violations.Count == 0
                ? $"decision={decision} checked={semantic.CheckedFileCount} skipped={semantic.SkippedFileCount} entries={semantic.SemanticCheckEntryCount} projectEntries={semantic.ProjectSemanticCheckEntryCount} bundledLibraryEntries={semantic.BundledLibrarySemanticCheckEntryCount} observed={semantic.SemanticCheckEntriesObserved} fallbacks={fallbackCount} reasons={FormatReasons(semantic.FallbackReasons)} cause={semantic.FallbackCode ?? "none"}"
                : string.Join("; ", violations.Take(12)));

        static int checkedInt(long value) => checked((int)value);

        void CompareInt(string name, int? actual, int expected)
        {
            if (actual is null)
            {
                violations.Add($"{name}=missing expected={expected}");
            }
            else if (actual.Value != expected)
            {
                violations.Add($"{name}={actual.Value} expected={expected}");
            }
        }

        static int? ParseOptionalInt(IReadOnlyDictionary<string, string>? details, string key) =>
            details is not null &&
            details.TryGetValue(key, out var text) &&
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
    }

    private static string FormatReasons(IReadOnlyList<ReasonCountObservation>? reasons) =>
        reasons is null || reasons.Count == 0
            ? "none"
            : string.Join(",", reasons.Select(static reason => $"{reason.Reason}:{reason.Count}"));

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
        string? ContentVersion,
        bool? WasChecked,
        bool? WasReused);

    private sealed record ObservedCompilation(
        CompilationObservation Observation,
        Dictionary<string, ProjectFileState> States);
}
