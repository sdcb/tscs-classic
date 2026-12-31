using System.Collections.ObjectModel;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Session;

internal sealed record IncrementalParsedModule(
    string Path,
    SourceText Source,
    SourceFileSyntax Syntax,
    bool IsDeclarationFile,
    bool IsJsonFile);

internal sealed class IncrementalGraphCapture
{
    private IncrementalGraphCapture(
        ProjectSnapshot? snapshot,
        IReadOnlyList<IncrementalParsedModule> parsedModules,
        CapturedProjectGraph? capturedGraph,
        string? unsupportedReason)
    {
        Snapshot = snapshot;
        ParsedModules = Array.AsReadOnly(parsedModules.ToArray());
        CapturedGraph = capturedGraph;
        UnsupportedReason = unsupportedReason;
    }

    internal ProjectSnapshot? Snapshot { get; }

    internal IReadOnlyList<IncrementalParsedModule> ParsedModules { get; }

    internal CapturedProjectGraph? CapturedGraph { get; }

    internal string? UnsupportedReason { get; }

    internal bool Succeeded => Snapshot is not null;

    internal static IncrementalGraphCapture Supported(
        ProjectSnapshot snapshot,
        IEnumerable<IncrementalParsedModule> parsedModules,
        CapturedProjectGraph capturedGraph) =>
        new(snapshot, parsedModules.ToArray(), capturedGraph, unsupportedReason: null);

    internal static IncrementalGraphCapture Unsupported(string reason) =>
        new(snapshot: null, Array.Empty<IncrementalParsedModule>(), capturedGraph: null, reason);
}

internal enum SemanticIncrementalDecision
{
    Baseline,
    NoChanges,
    Incremental,
    FullRebuild,
}

internal enum SemanticIncrementalFallbackReason
{
    SessionIneligible,
    GraphCaptureUnsupported,
    PlannerFullRebuild,
    QueryEscape,
    ProjectDiagnosticsChanged,
    LoadedLibraryClosureChanged,
    ActiveProjectShapeMismatch,
    SemanticCheckEntryMismatch,
    DiagnosticCacheMismatch,
    LocalReuseGuardFailed,
}

internal sealed record SemanticIncrementalFallbackReasonCount(
    SemanticIncrementalFallbackReason Reason,
    int Count);

internal sealed record SemanticIncrementalFailureDetail(
    SemanticIncrementalFallbackReason Reason,
    string Code,
    string? Subject = null)
{
    internal static SemanticIncrementalFailureDetail FromDetail(
        SemanticIncrementalFallbackReason reason,
        string? detail)
    {
        var code = reason switch
        {
            SemanticIncrementalFallbackReason.PlannerFullRebuild => "planner-full-rebuild",
            SemanticIncrementalFallbackReason.QueryEscape => "query-escape",
            SemanticIncrementalFallbackReason.ProjectDiagnosticsChanged => "project-diagnostics-changed",
            SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged => "loaded-library-closure-changed",
            SemanticIncrementalFallbackReason.ActiveProjectShapeMismatch => "active-project-shape-mismatch",
            SemanticIncrementalFallbackReason.SemanticCheckEntryMismatch => "semantic-check-entry-mismatch",
            SemanticIncrementalFallbackReason.DiagnosticCacheMismatch => "diagnostic-cache-mismatch",
            SemanticIncrementalFallbackReason.LocalReuseGuardFailed => "local-reuse-guard-failed",
            SemanticIncrementalFallbackReason.SessionIneligible when string.IsNullOrWhiteSpace(detail) =>
                "previous-generation-ineligible",
            SemanticIncrementalFallbackReason.GraphCaptureUnsupported when string.IsNullOrWhiteSpace(detail) =>
                "unsupported-graph-capture",
            _ => reason.ToString(),
        };
        string? subject = null;
        if ((reason is SemanticIncrementalFallbackReason.SessionIneligible or
            SemanticIncrementalFallbackReason.GraphCaptureUnsupported) &&
            !string.IsNullOrWhiteSpace(detail))
        {
            var separator = detail.IndexOf(':');
            if (separator > 0)
            {
                code = detail[..separator];
                subject = detail[(separator + 1)..];
            }
            else
            {
                code = detail;
            }
        }

        return new SemanticIncrementalFailureDetail(reason, code, subject);
    }
}

internal static class SemanticIncrementalCheckpointGuard
{
    internal static bool IsExactShape(
        bool exactActiveFileSet,
        int activePathCount,
        int projectCheckEntryCount,
        int bundledLibraryCheckEntryCount,
        int totalCheckEntryCount) =>
        exactActiveFileSet &&
        activePathCount >= 0 &&
        projectCheckEntryCount == activePathCount &&
        bundledLibraryCheckEntryCount >= 0 &&
        totalCheckEntryCount == projectCheckEntryCount + bundledLibraryCheckEntryCount;
}

internal sealed class SemanticIncrementalStats
{
    internal SemanticIncrementalStats(
        SemanticIncrementalDecision decision,
        long fromGeneration,
        long toGeneration,
        int moduleCount,
        int parsedFileCount,
        int checkedFileCount,
        int skippedFileCount,
        int semanticCheckEntryCount,
        int projectSemanticCheckEntryCount,
        int bundledLibrarySemanticCheckEntryCount,
        bool semanticCheckEntriesObserved,
        int activeComponentCount,
        int skippedComponentCount,
        int cyclicActiveComponentCount,
        bool localReuseApplied,
        IEnumerable<IncrementalFallbackReasonCount> planFallbackReasons,
        IEnumerable<SemanticIncrementalFallbackReasonCount> fallbackReasons,
        string? fallbackDetail,
        SemanticIncrementalFailureDetail? fallbackCause = null)
    {
        Decision = decision;
        FromGeneration = fromGeneration;
        ToGeneration = toGeneration;
        ModuleCount = moduleCount;
        ParsedFileCount = parsedFileCount;
        CheckedFileCount = checkedFileCount;
        SkippedFileCount = skippedFileCount;
        SemanticCheckEntryCount = semanticCheckEntryCount;
        ProjectSemanticCheckEntryCount = projectSemanticCheckEntryCount;
        BundledLibrarySemanticCheckEntryCount = bundledLibrarySemanticCheckEntryCount;
        SemanticCheckEntriesObserved = semanticCheckEntriesObserved;
        ActiveComponentCount = activeComponentCount;
        SkippedComponentCount = skippedComponentCount;
        CyclicActiveComponentCount = cyclicActiveComponentCount;
        LocalReuseApplied = localReuseApplied;
        PlanFallbackReasons = Array.AsReadOnly(planFallbackReasons.ToArray());
        FallbackReasons = Array.AsReadOnly(fallbackReasons.ToArray());
        FallbackDetail = fallbackDetail;
        FallbackCause = fallbackCause;
    }

    internal SemanticIncrementalDecision Decision { get; }

    internal long FromGeneration { get; }

    internal long ToGeneration { get; }

    internal int ModuleCount { get; }

    internal int ParsedFileCount { get; }

    internal int CheckedFileCount { get; }

    internal int SkippedFileCount { get; }

    internal int SemanticCheckEntryCount { get; }

    internal int ProjectSemanticCheckEntryCount { get; }

    internal int BundledLibrarySemanticCheckEntryCount { get; }

    internal bool SemanticCheckEntriesObserved { get; }

    internal int ActiveComponentCount { get; }

    internal int SkippedComponentCount { get; }

    internal int CyclicActiveComponentCount { get; }

    internal bool LocalReuseApplied { get; }

    internal IReadOnlyList<IncrementalFallbackReasonCount> PlanFallbackReasons { get; }

    internal IReadOnlyList<SemanticIncrementalFallbackReasonCount> FallbackReasons { get; }

    internal string? FallbackDetail { get; }

    internal SemanticIncrementalFailureDetail? FallbackCause { get; }

    internal int GetFallbackCount(SemanticIncrementalFallbackReason reason)
    {
        foreach (var item in FallbackReasons)
        {
            if (item.Reason == reason)
            {
                return item.Count;
            }
        }

        return 0;
    }
}

internal sealed class SemanticIncrementalFileResult
{
    internal SemanticIncrementalFileResult(
        string filePath,
        SourceText source,
        SourceFileSyntax syntax,
        IEnumerable<Diagnostic> diagnostics,
        bool isDeclarationFile,
        bool isJsonFile,
        bool wasChecked,
        bool wasReused)
    {
        FilePath = filePath;
        Source = source;
        Syntax = syntax;
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
        IsDeclarationFile = isDeclarationFile;
        IsJsonFile = isJsonFile;
        WasChecked = wasChecked;
        WasReused = wasReused;
    }

    internal string FilePath { get; }

    internal SourceText Source { get; }

    internal SourceFileSyntax Syntax { get; }

    internal IReadOnlyList<Diagnostic> Diagnostics { get; }

    internal bool IsDeclarationFile { get; }

    internal bool IsJsonFile { get; }

    internal bool WasChecked { get; }

    internal bool WasReused { get; }
}

internal sealed class SemanticIncrementalCompilationResult
{
    internal SemanticIncrementalCompilationResult(
        IEnumerable<SemanticIncrementalFileResult> files,
        IEnumerable<Diagnostic> projectDiagnostics,
        IEnumerable<string> loadedLibraryFiles,
        IEnumerable<Diagnostic> diagnosticsAdded,
        IEnumerable<Diagnostic> diagnosticsRemoved,
        SemanticIncrementalStats stats)
    {
        Files = Array.AsReadOnly(files.ToArray());
        ProjectDiagnostics = Array.AsReadOnly(projectDiagnostics.ToArray());
        LoadedLibraryFiles = Array.AsReadOnly(loadedLibraryFiles.ToArray());
        DiagnosticsAdded = Array.AsReadOnly(diagnosticsAdded.ToArray());
        DiagnosticsRemoved = Array.AsReadOnly(diagnosticsRemoved.ToArray());
        Stats = stats;

        var fullDiagnostics = new List<Diagnostic>(ProjectDiagnostics.Count + Files.Sum(static file => file.Diagnostics.Count));
        fullDiagnostics.AddRange(ProjectDiagnostics);
        foreach (var file in Files)
        {
            fullDiagnostics.AddRange(file.Diagnostics);
        }

        FullDiagnostics = Array.AsReadOnly(fullDiagnostics.ToArray());
        HasErrors = FullDiagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        ExitCode = FullDiagnostics.Count == 0 ? CompilerExitCodes.Success : CompilerExitCodes.Diagnostics;
    }

    internal IReadOnlyList<SemanticIncrementalFileResult> Files { get; }

    internal IReadOnlyList<Diagnostic> ProjectDiagnostics { get; }

    internal IReadOnlyList<Diagnostic> FullDiagnostics { get; }

    internal IReadOnlyList<Diagnostic> DiagnosticsAdded { get; }

    internal IReadOnlyList<Diagnostic> DiagnosticsRemoved { get; }

    internal IReadOnlyList<string> LoadedLibraryFiles { get; }

    internal bool HasErrors { get; }

    internal int ExitCode { get; }

    internal SemanticIncrementalStats Stats { get; }

    internal IncrementalDiagnosticSnapshot CreateDiagnosticSnapshot() =>
        IncrementalDiagnosticSnapshot.Create(
            HasErrors,
            ExitCode,
            ProjectDiagnostics,
            Files.Select(static file => new IncrementalFileDiagnosticSnapshot(
                file.FilePath,
                file.IsDeclarationFile,
                file.IsJsonFile,
                file.Diagnostics)),
            LoadedLibraryFiles,
            emitSkipped: false,
            emittedFiles: []);
}

internal sealed class SemanticDiagnosticCacheEntry
{
    internal SemanticDiagnosticCacheEntry(
        string filePath,
        string contentVersion,
        bool isDeclarationFile,
        bool isJsonFile,
        IEnumerable<Diagnostic> diagnostics)
    {
        FilePath = filePath;
        ContentVersion = contentVersion;
        IsDeclarationFile = isDeclarationFile;
        IsJsonFile = isJsonFile;
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
    }

    internal string FilePath { get; }

    internal string ContentVersion { get; }

    internal bool IsDeclarationFile { get; }

    internal bool IsJsonFile { get; }

    internal IReadOnlyList<Diagnostic> Diagnostics { get; }
}

internal sealed record LoadedLibraryAttribution(
    IReadOnlyList<string> InitialLoadedLibraryFiles,
    IReadOnlyDictionary<string, IReadOnlyList<BundledLibraryLoader.LibraryQueryObservation>> ModuleLibraryQueries,
    IReadOnlyDictionary<string, IReadOnlyList<string>> QueryLoadedLibraryFiles,
    IReadOnlyDictionary<string, IReadOnlyList<string>> LibraryFileDependencies);

internal sealed class SemanticIncrementalGeneration
{
    internal SemanticIncrementalGeneration(
        int ownerSessionId,
        ProjectSnapshot snapshot,
        SemanticIncrementalCompilationResult result,
        IReadOnlyDictionary<string, SemanticDiagnosticCacheEntry> diagnosticCache,
        bool eligible,
        string eligibilityDetail = "",
        LoadedLibraryAttribution? loadedLibraryAttribution = null,
        string? loadedLibraryAttributionFailure = null,
        SemanticQueryIndex? queryIndex = null)
    {
        OwnerSessionId = ownerSessionId;
        Snapshot = snapshot;
        Result = result;
        DiagnosticCache = new ReadOnlyDictionary<string, SemanticDiagnosticCacheEntry>(
            new Dictionary<string, SemanticDiagnosticCacheEntry>(diagnosticCache, PathComparer));
        Eligible = eligible;
        EligibilityDetail = eligibilityDetail;
        LoadedLibraryAttribution = loadedLibraryAttribution;
        LoadedLibraryAttributionFailure = loadedLibraryAttributionFailure;
        QueryIndex = queryIndex;
    }

    internal static StringComparer PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    internal int OwnerSessionId { get; }

    internal ProjectSnapshot Snapshot { get; }

    internal SemanticIncrementalCompilationResult Result { get; }

    internal bool Eligible { get; }

    internal string EligibilityDetail { get; }

    internal LoadedLibraryAttribution? LoadedLibraryAttribution { get; }

    internal string? LoadedLibraryAttributionFailure { get; }

    internal IReadOnlyDictionary<string, SemanticDiagnosticCacheEntry> DiagnosticCache { get; }

    internal SemanticQueryIndex? QueryIndex { get; }
}

/// <summary>
/// Explicit opt-in semantic diagnostic session. It reduces checker work by compiling only the
/// weak dependency components that contain changed files (plus cyclic components that are proven
/// unsafe to skip). Unchanged, closed, acyclic components reuse detached immutable diagnostics;
/// no binder, checker, symbol, type, semantic model, or DiagnosticBag crosses a generation.
/// </summary>
internal sealed class SemanticIncrementalSession : IDisposable
{
    private static int s_nextSessionId;
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly object _lifecycleGate = new();
    private readonly SyntaxReuseSession _syntaxSession;
    private readonly int _sessionId = Interlocked.Increment(ref s_nextSessionId);
    private readonly bool _enableExperimentalLocalReuse;
    private bool _allowPinnedGlobalTypes;
    private int _activeOperations;
    private bool _disposeRequested;
    private int _disposed;

    internal SemanticIncrementalSession(
        bool enableExperimentalLocalReuse = false,
        Action<CompilerOptions>? applyCommandLine = null)
    {
        _enableExperimentalLocalReuse = enableExperimentalLocalReuse;
        _syntaxSession = new SyntaxReuseSession(applyCommandLine);
    }

    internal int CacheEntryCount => _syntaxSession.Cache.EntryCount;

    internal SourceSyntaxCacheStats SyntaxCacheStats => _syntaxSession.Cache.Stats;

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public bool IsDisposeRequested
    {
        get
        {
            lock (_lifecycleGate)
            {
                return _disposeRequested;
            }
        }
    }

    internal SemanticIncrementalGeneration CreateForDiagnostics(
        string projectPath,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null) =>
        CreateForDiagnosticsAsync(
            projectPath,
            overlay,
            cancellationToken,
            shouldCaptureQueryIndexForSyntaxErrors).GetAwaiter().GetResult();

    internal async Task<SemanticIncrementalGeneration> CreateForDiagnosticsAsync(
        string projectPath,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
    {
        using var operation = BeginOperation();
        cancellationToken.ThrowIfCancellationRequested();
        ProjectSnapshotCompilation? captured = null;
        try
        {
            var checkEntries = new SemanticCheckEntryCounter();
            captured = await _syntaxSession.CreateForDiagnosticsAsync(
                projectPath,
                overlay,
                cancellationToken,
                checkEntries.Observe,
                shouldCaptureQueryIndexForSyntaxErrors).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return CreateBaselineGeneration(captured, checkEntries);
        }
        catch
        {
            captured?.Snapshot.Dispose();
            throw;
        }
    }

    internal SemanticIncrementalGeneration UpdateForDiagnostics(
        SemanticIncrementalGeneration previous,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default,
        Action<CompilationCheckpoint>? checkpointObserver = null,
        bool refreshFromDisk = false,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        using var operation = BeginOperation();
        ValidatePrevious(previous);
        cancellationToken.ThrowIfCancellationRequested();
        return _syntaxSession.ExecuteInGeneration(() =>
            UpdateCore(
                previous,
                overlay ?? FileOverlay.Empty,
                cancellationToken,
                checkpointObserver,
                refreshFromDisk,
                shouldCaptureQueryIndexForSyntaxErrors));
    }

    internal Task<SemanticIncrementalGeneration> UpdateForDiagnosticsAsync(
        SemanticIncrementalGeneration previous,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default,
        Action<CompilationCheckpoint>? checkpointObserver = null,
        bool refreshFromDisk = false,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return Task.Run(
            () => UpdateForDiagnostics(
                previous,
                overlay,
                cancellationToken,
                checkpointObserver,
                refreshFromDisk,
                shouldCaptureQueryIndexForSyntaxErrors),
            cancellationToken);
    }

    public void Dispose()
    {
        var disposeCache = false;
        lock (_lifecycleGate)
        {
            if (_disposeRequested || _disposed != 0)
            {
                return;
            }

            _disposeRequested = true;
            if (_activeOperations == 0)
            {
                Volatile.Write(ref _disposed, 1);
                disposeCache = true;
            }
        }

        if (disposeCache)
        {
            _syntaxSession.Dispose();
        }
    }

    private SemanticIncrementalGeneration CreateBaselineGeneration(
        ProjectSnapshotCompilation captured,
        SemanticCheckEntryCounter checkEntries)
    {
        var parsedModules = captured.Result.Files
            .Select(static file => new IncrementalParsedModule(
                file.Source.FilePath,
                file.Source,
                file.Syntax,
                file.IsDeclarationFile,
                file.IsJsonFile))
            .ToArray();
        _allowPinnedGlobalTypes = IncrementalSemanticEligibility.IsPinnedGlobalTypesPolicyEligible(captured.Snapshot.Project);
        var eligible = IncrementalSemanticEligibility.TryCheckSnapshot(
            captured.Snapshot,
            parsedModules,
            captured.Result,
            _allowPinnedGlobalTypes,
            out var eligibilityDetail);
        var stats = new SemanticIncrementalStats(
            SemanticIncrementalDecision.Baseline,
            captured.Snapshot.Generation,
            captured.Snapshot.Generation,
            captured.Snapshot.ModulePaths.Count,
            parsedModules.Length,
            checkedFileCount: parsedModules.Length,
            skippedFileCount: 0,
            semanticCheckEntryCount: checkEntries.Total,
            projectSemanticCheckEntryCount: checkEntries.Project,
            bundledLibrarySemanticCheckEntryCount: checkEntries.BundledLibrary,
            semanticCheckEntriesObserved: true,
            activeComponentCount: 0,
            skippedComponentCount: 0,
            cyclicActiveComponentCount: 0,
            localReuseApplied: false,
            planFallbackReasons: [],
            fallbackReasons: [],
            fallbackDetail: null);
        var result = BuildResultFromFullCompilation(
            captured.Result,
            previousDiagnostics: [],
            stats);
        var loadedLibraryAttribution = TryCreateCompilationLibraryAttribution(
            captured.Result,
            out var loadedLibraryAttributionFailure);
        return new SemanticIncrementalGeneration(
            _sessionId,
            captured.Snapshot,
            result,
            BuildDiagnosticCache(captured.Snapshot, result),
            eligible,
            eligibilityDetail,
            loadedLibraryAttribution,
            loadedLibraryAttributionFailure,
            captured.QueryIndex);
    }

    private SemanticIncrementalGeneration UpdateCore(
        SemanticIncrementalGeneration previous,
        FileOverlay overlay,
        CancellationToken cancellationToken,
        Action<CompilationCheckpoint>? checkpointObserver,
        bool refreshFromDisk,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors)
    {
        if (!previous.Eligible)
        {
            return FullFallback(
                previous,
                overlay,
                cancellationToken,
                SemanticIncrementalFallbackReason.SessionIneligible,
                planFallbackReasons: [],
                graphCapture: null,
                detail: string.IsNullOrWhiteSpace(previous.EligibilityDetail)
                    ? "previous-generation-ineligible"
                    : previous.EligibilityDetail,
                refreshFromDisk: refreshFromDisk,
                shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
        }

        var graphCapture = previous.Snapshot.UpdateForIncrementalGraph(
            overlay,
            cancellationToken,
            refreshFromDisk);
        if (!graphCapture.Succeeded)
        {
            return FullFallback(
                previous,
                overlay,
                cancellationToken,
                SemanticIncrementalFallbackReason.GraphCaptureUnsupported,
                planFallbackReasons: [],
                graphCapture: null,
                detail: graphCapture.UnsupportedReason,
                refreshFromDisk: refreshFromDisk,
                shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
        }

        var nextSnapshot = graphCapture.Snapshot!;
        try
        {
            var generationMismatch = nextSnapshot.Generation != previous.Snapshot.Generation + 1;
            var eligibilityDetail = string.Empty;
            var eligibleNext = !generationMismatch && IncrementalSemanticEligibility.TryCheckSnapshot(
                nextSnapshot,
                graphCapture.ParsedModules,
                compilation: null,
                _allowPinnedGlobalTypes,
                out eligibilityDetail);
            if (!eligibleNext)
            {
                if (!generationMismatch &&
                    string.Equals(eligibilityDetail, "parse-errors", StringComparison.Ordinal) &&
                    graphCapture.CapturedGraph is { } capturedGraph)
                {
                    // Reuse only this same-generation captured snapshot and unbound graph.
                    // FullFallbackFromCapturedGraph still builds a fresh binder, checkers,
                    // diagnostics and result, and owns fail-closed disposal.
                    return FullFallbackFromCapturedGraph(
                        previous,
                        nextSnapshot,
                        graphCapture.ParsedModules,
                        capturedGraph,
                        overlay,
                        cancellationToken,
                        refreshFromDisk,
                        eligibilityDetail,
                        shouldCaptureQueryIndexForSyntaxErrors);
                }

                nextSnapshot.Dispose();
                return FullFallback(
                    previous,
                    overlay,
                    cancellationToken,
                    SemanticIncrementalFallbackReason.GraphCaptureUnsupported,
                    planFallbackReasons: [],
                    graphCapture: null,
                    detail: generationMismatch
                        ? "generation-mismatch"
                        : string.IsNullOrEmpty(eligibilityDetail) ? "shape-mismatch" : eligibilityDetail,
                    refreshFromDisk: refreshFromDisk,
                    shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
            }

            IReadOnlySet<string>? pinnedAmbientModuleSpecifiers = null;
            if (_allowPinnedGlobalTypes)
            {
                var previousAmbient = IncrementalPinnedGlobalClosure.CollectAmbientModuleSpecifiers(
                    previous.Snapshot.Observation,
                    previous.Result.Files,
                    PathComparer);
                var nextAmbient = IncrementalPinnedGlobalClosure.CollectAmbientModuleSpecifiers(
                    nextSnapshot.Observation,
                    graphCapture.ParsedModules,
                    PathComparer);
                if (SetEquals(previousAmbient, nextAmbient))
                {
                    pinnedAmbientModuleSpecifiers = nextAmbient;
                }
            }

            var plan = IncrementalReusePlanner.Plan(
                previous.Snapshot,
                nextSnapshot,
                cancellationToken,
                pinnedAmbientModuleSpecifiers);
            var planFallbackReasons = plan.Diagnostics.FallbackReasons.ToArray();
            var cycleOnlyFallback = plan.Decision == IncrementalReuseDecision.FullRebuild &&
                planFallbackReasons.Length != 0 &&
                planFallbackReasons.All(static item => item.Reason == IncrementalFallbackReason.CycleDetected);
            if (plan.Decision == IncrementalReuseDecision.FullRebuild && !cycleOnlyFallback)
            {
                nextSnapshot.Dispose();
                return FullFallback(
                    previous,
                    overlay,
                    cancellationToken,
                    SemanticIncrementalFallbackReason.PlannerFullRebuild,
                    planFallbackReasons,
                    graphCapture: null,
                    detail: plan.Diagnostics.FallbackDetail ?? "planner conservatively requested a full rebuild",
                    refreshFromDisk: refreshFromDisk,
                    shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
            }

            var components = BuildComponents(plan.Graph);
            var seeds = new HashSet<string>(plan.DirectlyChangedModulePaths, PathComparer);
            var pinnedClosureMode = nextSnapshot.Observation.Config.TypeDirectiveFiles.Count != 0;
            var pinnedDeclarationPaths = pinnedClosureMode
                ? IncrementalPinnedGlobalClosure.CollectDeclarationPaths(nextSnapshot.Observation, PathComparer)
                : new HashSet<string>(PathComparer);
            var pinnedSourcePaths = pinnedClosureMode
                ? IncrementalPinnedGlobalClosure.CollectPinnedSourcePaths(nextSnapshot.Observation, PathComparer)
                : new HashSet<string>(PathComparer);
            var pinnedProjectDependencyPaths = pinnedClosureMode
                ? IncrementalPinnedGlobalClosure.CollectProjectDependencyClosure(
                    nextSnapshot.Observation,
                    plan.Graph,
                    PathComparer)
                : new HashSet<string>(PathComparer);
            var activeComponents = new List<IncrementalModuleComponent>();
            var skippedComponents = new List<IncrementalModuleComponent>();
            foreach (var component in components)
            {
                var hasChanged = component.Modules.Any(seeds.Contains);
                // A source module that augments an ambient/global surface keeps its whole
                // weak component active, so its real dependencies are never skipped.
                var hasPinnedSource = pinnedClosureMode && component.Modules.Any(pinnedSourcePaths.Contains);
                // Pinned declarations and guarded ambient augmenters can reach project source
                // modules. Keep each corresponding weak component active so an ambient module
                // never links against a target omitted from the active compilation subset.
                var hasPinnedProjectDependency = pinnedClosureMode &&
                    component.Modules.Any(pinnedProjectDependencyPaths.Contains);
                var active = cycleOnlyFallback || plan.Decision == IncrementalReuseDecision.Incremental
                    ? hasChanged || component.IsCyclic || hasPinnedSource || hasPinnedProjectDependency
                    : component.IsCyclic;
                if (active)
                {
                    activeComponents.Add(component);
                }
                else
                {
                    if (component.IsCyclic)
                    {
                        throw new InvalidOperationException("A cyclic component cannot be skipped.");
                    }

                    skippedComponents.Add(component);
                }
            }

            var activePaths = new HashSet<string>(
                activeComponents.SelectMany(static component => component.Modules),
                PathComparer);
            var pinnedProjectDependencyComponents = pinnedClosureMode
                ? components
                    .Where(component => component.Modules.Any(pinnedProjectDependencyPaths.Contains))
                    .SelectMany(static component => component.Modules)
                    .ToHashSet(PathComparer)
                : new HashSet<string>(PathComparer);
            IncrementalLocalReuseCandidate? localReuse = null;
            if (_enableExperimentalLocalReuse &&
                (plan.Decision == IncrementalReuseDecision.Incremental || cycleOnlyFallback))
            {
                localReuse = cycleOnlyFallback
                    ? IncrementalLocalReusePlanner.TryCreateResidualCycle(
                        previous.Result,
                        graphCapture.ParsedModules,
                        nextSnapshot,
                        plan)
                    : IncrementalLocalReusePlanner.TryCreate(
                        previous.Result,
                        graphCapture.ParsedModules,
                        nextSnapshot,
                        plan);
                if (localReuse is not null)
                {
                    activePaths = new HashSet<string>(localReuse.CheckedPaths, PathComparer);
                    activePaths.UnionWith(pinnedProjectDependencyComponents);
                }
            }

            var skippedPaths = new HashSet<string>(
                nextSnapshot.ModulePaths.Where(path => !activePaths.Contains(path)),
                PathComparer);
            var compilationPaths = localReuse is null
                ? new HashSet<string>(activePaths, PathComparer)
                : new HashSet<string>(localReuse.CompilationPaths, PathComparer);
            var zeroDependencyPinnedLocalReuse = localReuse is not null &&
                pinnedClosureMode &&
                localReuse.CompilationPaths.Count == 1 &&
                IncrementalSemanticEligibility.HasNoBindingPhaseLibraryQueries(
                    graphCapture.ParsedModules,
                    localReuse.ChangedPath);
            var fullBindLocalReuse = zeroDependencyPinnedLocalReuse &&
                IncrementalSemanticEligibility.HasUnchangedIdentifierSurface(
                    previous.Result,
                    graphCapture.ParsedModules,
                    localReuse!.ChangedPath);
            if (zeroDependencyPinnedLocalReuse && !fullBindLocalReuse)
            {
                nextSnapshot.Dispose();
                return FullFallback(
                    previous,
                    overlay,
                    cancellationToken,
                    SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged,
                    planFallbackReasons,
                    graphCapture: null,
                    detail: "changed leaf identifier surface may alter checker library queries before selective reuse",
                    refreshFromDisk: refreshFromDisk,
                    shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
            }
            if (pinnedClosureMode)
            {
                compilationPaths.UnionWith(pinnedDeclarationPaths);
                if (localReuse is not null)
                {
                    // Source-level ambient/global modules remain bound in the selective
                    // compilation subset as support even when their stationary detached
                    // diagnostics are reused. Any on-demand checker entry still fails closed.
                    compilationPaths.UnionWith(pinnedSourcePaths);
                    compilationPaths.UnionWith(pinnedProjectDependencyComponents);
                }
            }
            if (fullBindLocalReuse)
            {
                // Keep every module in the binding graph when a zero-dependency leaf is
                // selectively rechecked. Binding the stationary full graph preserves the
                // exact physical initial-loaded-library sequence without running checkers
                // for skipped modules, while activePaths remains the narrow checked subset.
                compilationPaths.UnionWith(nextSnapshot.ModulePaths);
            }
            var cacheMismatch = ValidateSkippedComponents(
                previous,
                nextSnapshot,
                seeds,
                skippedPaths);
            if (cacheMismatch is not null)
            {
                nextSnapshot.Dispose();
                return FullFallback(
                    previous,
                    overlay,
                    cancellationToken,
                    SemanticIncrementalFallbackReason.DiagnosticCacheMismatch,
                    planFallbackReasons,
                    graphCapture: null,
                    detail: cacheMismatch,
                    refreshFromDisk: refreshFromDisk,
                    shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
            }

            // Pre-check active-subset library accounting before entering any checker.
            // A pinned-closure update without local reuse either compiles the full program
            // (which the later checkpoint-shape guard would only repeat) or a source subset
            // whose library sequence must match the prior full program exactly. Fail closed
            // here so an invalid first checker pass is never observed as an extra callback.
            if (localReuse is null && pinnedClosureMode)
            {
                var coversAllModules = compilationPaths.Count == nextSnapshot.ModulePaths.Count &&
                    nextSnapshot.ModulePaths.All(compilationPaths.Contains);
                var observationByPath = nextSnapshot.Observation.Graph.Modules.ToDictionary(
                    static module => module.Path,
                    PathComparer);
                var hasSkippedSource = !coversAllModules && nextSnapshot.ModulePaths.Any(path =>
                    !compilationPaths.Contains(path) &&
                    observationByPath.TryGetValue(path, out var module) &&
                    !module.IsDeclarationFile &&
                    !module.IsJsonFile);
                if (hasSkippedSource)
                {
                    var querySurfaceChanged = plan.DirectlyChangedModulePaths.Any(path =>
                        !IncrementalSemanticEligibility.HasUnchangedIdentifierSurface(
                            previous.Result,
                            graphCapture.ParsedModules,
                            path));
                    if (querySurfaceChanged)
                    {
                        nextSnapshot.Dispose();
                        return FullFallback(
                            previous,
                            overlay,
                            cancellationToken,
                            SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged,
                            planFallbackReasons,
                            graphCapture: null,
                            detail: "changed source query surface may alter active-subset loaded-library closure before selective reuse",
                            refreshFromDisk: refreshFromDisk,
                            shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                    }

                    var attribution = previous.LoadedLibraryAttribution;
                    if (attribution is null)
                    {
                        nextSnapshot.Dispose();
                        return FullFallback(
                            previous,
                            overlay,
                            cancellationToken,
                            SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged,
                            planFallbackReasons,
                            graphCapture: null,
                            detail: "loaded-library attribution unavailable before selective reuse",
                            refreshFromDisk: refreshFromDisk,
                            shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                    }

                    var activeQueries = new Dictionary<string, IReadOnlyList<BundledLibraryLoader.LibraryQueryObservation>>(PathComparer);
                    foreach (var path in nextSnapshot.ModulePaths)
                    {
                        if (!compilationPaths.Contains(path))
                        {
                            continue;
                        }

                        activeQueries[path] = attribution.ModuleLibraryQueries.TryGetValue(path, out var queries)
                            ? queries
                            : Array.Empty<BundledLibraryLoader.LibraryQueryObservation>();
                    }

                    var expectedActiveLibraries = ReconstructLoadedLibraries(
                        attribution.InitialLoadedLibraryFiles,
                        activeQueries,
                        attribution.QueryLoadedLibraryFiles,
                        attribution.LibraryFileDependencies,
                        nextSnapshot.ModulePaths.Where(compilationPaths.Contains));
                    if (!StringSequenceEqual(expectedActiveLibraries, previous.Result.LoadedLibraryFiles))
                    {
                        nextSnapshot.Dispose();
                        return FullFallback(
                            previous,
                            overlay,
                            cancellationToken,
                            SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged,
                            planFallbackReasons,
                            graphCapture: null,
                            detail: "active subset would change loaded-library sequence before selective reuse",
                            refreshFromDisk: refreshFromDisk,
                            shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                    }
                }
            }

            if (localReuse is not null &&
                !fullBindLocalReuse &&
                pinnedClosureMode &&
                pinnedAmbientModuleSpecifiers is { Count: > 0 } pinnedAmbientSpecifiers)
            {
                var changedObservation = nextSnapshot.Observation.Graph.Modules.FirstOrDefault(module =>
                    PathComparer.Equals(module.Path, localReuse.ChangedPath));
                var hasUnresolvedAmbientEdge = changedObservation is not null &&
                    (changedObservation.Edges.Any(edge =>
                         string.IsNullOrWhiteSpace(edge.ResolvedPath) &&
                         pinnedAmbientSpecifiers.Contains(edge.Specifier) &&
                         !edge.Specifier.StartsWith("node:", StringComparison.Ordinal)) ||
                     changedObservation.ImportTypeReferences.Any(reference =>
                         string.IsNullOrWhiteSpace(reference.ResolvedPath) &&
                         pinnedAmbientSpecifiers.Contains(reference.Specifier) &&
                         !reference.Specifier.StartsWith("node:", StringComparison.Ordinal)));
                if (hasUnresolvedAmbientEdge)
                {
                    nextSnapshot.Dispose();
                    return FullFallback(
                        previous,
                        overlay,
                        cancellationToken,
                        SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged,
                        planFallbackReasons,
                        graphCapture: null,
                        detail: "residual local reuse cannot skip unresolved ambient dependency edges",
                        refreshFromDisk: refreshFromDisk,
                        shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                }
            }

            IReadOnlyList<string>? loadedLibrariesOverride = null;
            LoadedLibraryAttribution? loadedLibraryAttribution = previous.LoadedLibraryAttribution;
            var checkEntries = new SemanticCheckEntryCounter();
            CompilationResult? activeCompilation = null;
            if (activePaths.Count != 0)
            {
                Action<CompilationCheckpoint> observer = checkpoint =>
                {
                    checkEntries.Observe(checkpoint);
                    checkpointObserver?.Invoke(checkpoint);
                };
                // A weakly connected source component can cover the whole program, in which
                // case the planner still chooses incremental bookkeeping but has no component
                // to skip. Reuse the same-generation unbound graph already captured above when
                // every project module remains active and no selective local reuse applies.
                // This removes only the duplicate ModuleGraph.Build; binding, checking,
                // diagnostics, checkpoint accounting and snapshot ownership remain fresh.
                // Provenance: compJoin prepared-graph reuse (Experiment 0118) extended from
                // parse-error fallback to the equivalent all-active incremental plan.
                var snapshotProject = nextSnapshot.Project;
                var canReuseCapturedGraph = localReuse is null &&
                    graphCapture.CapturedGraph is not null &&
                    compilationPaths.Count == nextSnapshot.ModulePaths.Count &&
                    nextSnapshot.ModulePaths.All(compilationPaths.Contains) &&
                    snapshotProject.SourceFiles.All(compilationPaths.Contains);
                using (CompilationFileSystem.Use(nextSnapshot.FileSystem, cancellationToken, observer))
                {
                    if (canReuseCapturedGraph)
                    {
                        activeCompilation = Compiler.CompileProjectFromPreparedGraph(
                            snapshotProject,
                            graphCapture.CapturedGraph!,
                            emit: false,
                            writeEmit: false,
                            out _);
                    }
                    else
                    {
                        var activeProject = SnapshotProjectCloner.CloneSubset(
                            snapshotProject,
                            compilationPaths,
                            PathComparer);
                        activeCompilation = localReuse is null
                            ? Compiler.CompileProject(activeProject, emit: false, writeEmit: false)
                            : Compiler.CompileProjectSelective(activeProject, activePaths);
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (nextSnapshot.FileSystemDiagnostics.NotCapturedQueryCount != 0)
                {
                    nextSnapshot.Dispose();
                    return FullFallback(
                        previous,
                        overlay,
                        cancellationToken,
                        SemanticIncrementalFallbackReason.QueryEscape,
                        planFallbackReasons,
                        graphCapture: null,
                        detail: "active compilation queried inputs outside graph-only capture",
                        refreshFromDisk: refreshFromDisk,
                        shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                }

                if (!DiagnosticSequenceEqual(activeCompilation.ProjectDiagnostics, previous.Result.ProjectDiagnostics))
                {
                    nextSnapshot.Dispose();
                    return FullFallback(
                        previous,
                        overlay,
                        cancellationToken,
                        SemanticIncrementalFallbackReason.ProjectDiagnosticsChanged,
                        planFallbackReasons,
                        graphCapture: null,
                        detail: "active subset project diagnostics differ from prior full diagnostics",
                        refreshFromDisk: refreshFromDisk,
                        shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                }

                var activeAttribution = TryCreateCompilationLibraryAttribution(
                    activeCompilation,
                    out var attributionFailure);
                if (localReuse is null)
                {
                    if (!StringSequenceEqual(activeCompilation.LoadedLibraryFiles, previous.Result.LoadedLibraryFiles))
                    {
                        nextSnapshot.Dispose();
                        return FullFallback(
                            previous,
                            overlay,
                            cancellationToken,
                            SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged,
                            planFallbackReasons,
                            graphCapture: null,
                            detail: "active subset loaded-library closure changed",
                            refreshFromDisk: refreshFromDisk,
                            shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                    }

                    loadedLibraryAttribution =
                        TryUpdateLoadedLibraryAttribution(
                            previous.LoadedLibraryAttribution,
                            nextSnapshot.ModulePaths,
                            activeAttribution,
                            out var updatedAttribution,
                            out var fullLoadedLibraries,
                            out _) &&
                        StringSequenceEqual(fullLoadedLibraries, previous.Result.LoadedLibraryFiles)
                            ? updatedAttribution
                            : null;
                }
                else if (!pinnedClosureMode)
                {
                    if (!StringSequenceEqual(activeCompilation.LoadedLibraryFiles, previous.Result.LoadedLibraryFiles))
                    {
                        nextSnapshot.Dispose();
                        return FullFallback(
                            previous,
                            overlay,
                            cancellationToken,
                            SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged,
                            planFallbackReasons,
                            graphCapture: null,
                            detail: "active subset loaded-library closure changed",
                            refreshFromDisk: refreshFromDisk,
                            shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                    }

                    loadedLibraryAttribution = null;
                }
                else if (!TryUpdateLoadedLibraryAttribution(
                             previous.LoadedLibraryAttribution,
                             nextSnapshot.ModulePaths,
                             activeAttribution,
                             out var updatedAttribution,
                             out var fullLoadedLibraries,
                             out var attributionUpdateFailure))
                {
                    nextSnapshot.Dispose();
                    return FullFallback(
                        previous,
                        overlay,
                        cancellationToken,
                        SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged,
                        planFallbackReasons,
                        graphCapture: null,
                        detail: "current loaded-library closure could not be verified: " +
                            (attributionFailure ??
                             previous.LoadedLibraryAttributionFailure ??
                             attributionUpdateFailure),
                        refreshFromDisk: refreshFromDisk,
                        shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                }
                else
                {
                    // A skipped module's cached diagnostics can depend on both the set and the
                    // first-load order of merged bundled-library interfaces. If reconstructing
                    // the current full program changes that sequence while skipped modules still
                    // carry bundled-library queries, refresh attribution through a full rebuild.
                    var librarySequenceChanged = !StringSequenceEqual(
                        fullLoadedLibraries,
                        previous.Result.LoadedLibraryFiles);
                    if (librarySequenceChanged && updatedAttribution is not null)
                    {
                        var compiledFilePaths = new HashSet<string>(
                            activeCompilation.Files.Select(static file => file.Source.FilePath),
                            PathComparer);
                        foreach (var path in nextSnapshot.ModulePaths)
                        {
                            if (compiledFilePaths.Contains(path) ||
                                !previous.LoadedLibraryAttribution!.ModuleLibraryQueries.TryGetValue(path, out var skippedQueries) ||
                                skippedQueries.Count == 0)
                            {
                                continue;
                            }

                            nextSnapshot.Dispose();
                            return FullFallback(
                                previous,
                                overlay,
                                cancellationToken,
                                SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged,
                                planFallbackReasons,
                                graphCapture: null,
                                detail: "current loaded-library sequence changed while skipped modules still query bundled libraries",
                                refreshFromDisk: refreshFromDisk,
                                shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                        }
                    }

                    loadedLibrariesOverride = fullLoadedLibraries;
                    loadedLibraryAttribution = updatedAttribution;
                }

                var selectiveShapeMismatch = localReuse is not null &&
                    (activeCompilation.UnselectedModuleDiagnosticsChanged ||
                     !SetEquals(activeCompilation.CheckedModulePaths, activePaths));
                if (selectiveShapeMismatch)
                {
                    nextSnapshot.Dispose();
                    return FullFallback(
                        previous,
                        overlay,
                        cancellationToken,
                        SemanticIncrementalFallbackReason.LocalReuseGuardFailed,
                        planFallbackReasons,
                        graphCapture: null,
                        detail: activeCompilation.UnselectedModuleDiagnosticsChanged
                            ? "selective compilation mutated an unselected module's diagnostic bag"
                            : "selective compilation observed an on-demand checker entry",
                        refreshFromDisk: refreshFromDisk,
                        shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                }

                var expectedCompilationFiles = localReuse is null ? compilationPaths : activePaths;
                var exactActiveFileSet = HasExactFileSet(activeCompilation.Files, expectedCompilationFiles);
                var exactCheckpointShape = SemanticIncrementalCheckpointGuard.IsExactShape(
                    exactActiveFileSet,
                    activePaths.Count,
                    checkEntries.Project,
                    checkEntries.BundledLibrary,
                    checkEntries.Total);
                // A full pinned program compile checks every snapshot module, including
                // pinned declaration files whose project checkpoint entries are not in
                // activePaths (the source graph excludes pinned declarations). Accept that
                // complete first pass instead of running the same full compile again.
                var fullPinnedProgram =
                    pinnedClosureMode &&
                    localReuse is null &&
                    exactActiveFileSet &&
                    activePaths.Count > 0 &&
                    compilationPaths.Count == nextSnapshot.ModulePaths.Count &&
                    nextSnapshot.ModulePaths.All(compilationPaths.Contains) &&
                    nextSnapshot.Observation.Graph.Modules.All(module =>
                        module.IsDeclarationFile ||
                        module.IsJsonFile ||
                        activePaths.Contains(module.Path)) &&
                    checkEntries.Total == checkEntries.Project + checkEntries.BundledLibrary &&
                    checkEntries.Project >= activePaths.Count;
                if (!exactCheckpointShape && !fullPinnedProgram)
                {
                    nextSnapshot.Dispose();
                    return FullFallback(
                        previous,
                        overlay,
                        cancellationToken,
                        SemanticIncrementalFallbackReason.SemanticCheckEntryMismatch,
                        planFallbackReasons,
                        graphCapture: null,
                        detail: $"active compilation file/checkpoint shape differed: files={activeCompilation.Files.Count}/{expectedCompilationFiles.Count}, checkedFiles={activePaths.Count}, projectCheckpoints={checkEntries.Project}/{activePaths.Count}, bundledLibraryCheckpoints={checkEntries.BundledLibrary}, totalCheckpoints={checkEntries.Total}, loadedLibraries={activeCompilation.LoadedLibraryFiles.Count}",
                        refreshFromDisk: refreshFromDisk,
                        shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                }
            }

            var parsedByPath = graphCapture.ParsedModules.ToDictionary(
                static module => module.Path,
                PathComparer);
            var compiledByPath = (activeCompilation?.Files ?? [])
                .ToDictionary(static file => file.Source.FilePath, PathComparer);
            var files = new SemanticIncrementalFileResult[nextSnapshot.ModulePaths.Count];
            for (var index = 0; index < nextSnapshot.ModulePaths.Count; index++)
            {
                var path = nextSnapshot.ModulePaths[index];
                if (activePaths.Contains(path))
                {
                    if (!compiledByPath.TryGetValue(path, out var compiled))
                    {
                        nextSnapshot.Dispose();
                        return FullFallback(
                            previous,
                            overlay,
                            cancellationToken,
                            SemanticIncrementalFallbackReason.ActiveProjectShapeMismatch,
                            planFallbackReasons,
                            graphCapture: null,
                            detail: "active result was missing " + path,
                            refreshFromDisk: refreshFromDisk,
                            shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                    }

                    files[index] = new SemanticIncrementalFileResult(
                        path,
                        compiled.Source,
                        compiled.Syntax,
                        compiled.Diagnostics.Diagnostics,
                        compiled.IsDeclarationFile,
                        compiled.IsJsonFile,
                        wasChecked: true,
                        wasReused: false);
                }
                else if (pinnedClosureMode &&
                    pinnedDeclarationPaths.Contains(path) &&
                    activeCompilation is not null)
                {
                    // Pinned declarations remain in compilationPaths even though their
                    // detached diagnostics are reused. With skipLibCheck they produce no
                    // project checker entries, so the file flags stay conservatively reused
                    // while the active subset either verifies their compiled diagnostics
                    // unchanged (component fallback) or keeps them bound as selective support
                    // after exact stationary-closure and checker-entry guards.
                    if (!compilationPaths.Contains(path))
                    {
                        nextSnapshot.Dispose();
                        return FullFallback(
                            previous,
                            overlay,
                            cancellationToken,
                            SemanticIncrementalFallbackReason.ActiveProjectShapeMismatch,
                            planFallbackReasons,
                            graphCapture: null,
                            detail: "pinned global declaration support was missing from active compilation: " + path,
                            refreshFromDisk: refreshFromDisk,
                            shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                    }

                    if (!parsedByPath.TryGetValue(path, out var parsed) ||
                        !previous.DiagnosticCache.TryGetValue(path, out var cached))
                    {
                        nextSnapshot.Dispose();
                        return FullFallback(
                            previous,
                            overlay,
                            cancellationToken,
                            SemanticIncrementalFallbackReason.DiagnosticCacheMismatch,
                            planFallbackReasons,
                            graphCapture: null,
                            detail: "pinned global declaration support had no detached diagnostic cache entry: " + path,
                            refreshFromDisk: refreshFromDisk,
                            shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                    }

                    if (localReuse is null)
                    {
                        if (!compiledByPath.TryGetValue(path, out var compiled))
                        {
                            nextSnapshot.Dispose();
                            return FullFallback(
                                previous,
                                overlay,
                                cancellationToken,
                                SemanticIncrementalFallbackReason.ActiveProjectShapeMismatch,
                                planFallbackReasons,
                                graphCapture: null,
                                detail: "pinned global declaration support was missing from active compilation: " + path,
                                refreshFromDisk: refreshFromDisk,
                                shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                        }

                        if (!DiagnosticSequenceEqual(compiled.Diagnostics.Diagnostics, cached.Diagnostics))
                        {
                            nextSnapshot.Dispose();
                            return FullFallback(
                                previous,
                                overlay,
                                cancellationToken,
                                SemanticIncrementalFallbackReason.DiagnosticCacheMismatch,
                                planFallbackReasons,
                                graphCapture: null,
                                detail: "pinned global declaration support diagnostics changed: " + path,
                                refreshFromDisk: refreshFromDisk,
                                shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                        }
                    }

                    files[index] = new SemanticIncrementalFileResult(
                        path,
                        parsed.Source,
                        parsed.Syntax,
                        cached.Diagnostics,
                        parsed.IsDeclarationFile,
                        parsed.IsJsonFile,
                        wasChecked: false,
                        wasReused: true);
                }
                else
                {
                    if (!parsedByPath.TryGetValue(path, out var parsed) ||
                        !previous.DiagnosticCache.TryGetValue(path, out var cached))
                    {
                        nextSnapshot.Dispose();
                        return FullFallback(
                            previous,
                            overlay,
                            cancellationToken,
                            SemanticIncrementalFallbackReason.DiagnosticCacheMismatch,
                            planFallbackReasons,
                            graphCapture: null,
                            detail: "skipped component had no detached diagnostic cache entry",
                            refreshFromDisk: refreshFromDisk,
                            shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
                    }

                    files[index] = new SemanticIncrementalFileResult(
                        path,
                        parsed.Source,
                        parsed.Syntax,
                        cached.Diagnostics,
                        parsed.IsDeclarationFile,
                        parsed.IsJsonFile,
                        wasChecked: false,
                        wasReused: true);
                }
            }

            var decision = activePaths.Count == 0
                ? SemanticIncrementalDecision.NoChanges
                : skippedPaths.Count == 0
                    ? SemanticIncrementalDecision.FullRebuild
                    : SemanticIncrementalDecision.Incremental;
            var stats = new SemanticIncrementalStats(
                decision,
                previous.Snapshot.Generation,
                nextSnapshot.Generation,
                nextSnapshot.ModulePaths.Count,
                parsedFileCount: nextSnapshot.ModulePaths.Count,
                checkedFileCount: activePaths.Count,
                skippedFileCount: skippedPaths.Count,
                semanticCheckEntryCount: checkEntries.Total,
                projectSemanticCheckEntryCount: checkEntries.Project,
                bundledLibrarySemanticCheckEntryCount: checkEntries.BundledLibrary,
                semanticCheckEntriesObserved: true,
                activeComponentCount: activeComponents.Count,
                skippedComponentCount: skippedComponents.Count,
                cyclicActiveComponentCount: activeComponents.Count(static component => component.IsCyclic),
                localReuseApplied: localReuse is not null,
                planFallbackReasons,
                fallbackReasons: [],
                fallbackDetail: null);
            var projectDiagnostics = activeCompilation?.ProjectDiagnostics ?? previous.Result.ProjectDiagnostics;
            var loadedLibraries = loadedLibrariesOverride ??
                activeCompilation?.LoadedLibraryFiles ??
                previous.Result.LoadedLibraryFiles;
            var result = BuildMergedResult(
                files,
                projectDiagnostics,
                loadedLibraries,
                previous.Result.FullDiagnostics,
                stats);
            return new SemanticIncrementalGeneration(
                _sessionId,
                nextSnapshot,
                result,
                BuildDiagnosticCache(nextSnapshot, result),
                eligible: true,
                loadedLibraryAttribution: loadedLibraryAttribution);
        }
        catch
        {
            nextSnapshot.Dispose();
            throw;
        }
    }

    private SemanticIncrementalGeneration FullFallbackFromCapturedGraph(
        SemanticIncrementalGeneration previous,
        ProjectSnapshot capturedGraph,
        IReadOnlyList<IncrementalParsedModule> parsedModules,
        CapturedProjectGraph preparedGraph,
        FileOverlay overlay,
        CancellationToken cancellationToken,
        bool refreshFromDisk,
        string eligibilityDetail,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors)
    {
        try
        {
            var checkEntries = new SemanticCheckEntryCounter();
            var ambientObserver = CompilationFileSystem.CurrentCheckpointObserver;
            Action<CompilationCheckpoint> observer = checkpoint =>
            {
                checkEntries.Observe(checkpoint);
                ambientObserver?.Invoke(checkpoint);
            };
            CompilationResult compilation;
            SemanticQueryIndex? queryIndex = null;
            try
            {
                using (CompilationFileSystem.Use(capturedGraph.FileSystem, cancellationToken, observer))
                {
                    compilation = Compiler.CompileProjectFromPreparedGraph(
                        SnapshotProjectCloner.Clone(capturedGraph.Project),
                        preparedGraph,
                        emit: false,
                        writeEmit: false,
                        out queryIndex,
                        shouldCaptureQueryIndexForSyntaxErrors);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch when (
                shouldCaptureQueryIndexForSyntaxErrors is not null &&
                !cancellationToken.IsCancellationRequested)
            {
                // Query recovery is additive to diagnostics capture. A failure here must not
                // consume the already mutated prepared graph; fall back to a fresh capture
                // without query preparation so syntax diagnostics still publish.
                capturedGraph.Dispose();
                return FullFallback(
                    previous,
                    overlay,
                    cancellationToken,
                    SemanticIncrementalFallbackReason.GraphCaptureUnsupported,
                    planFallbackReasons: [],
                    graphCapture: null,
                    detail: eligibilityDetail,
                    refreshFromDisk: refreshFromDisk,
                    shouldCaptureQueryIndexForSyntaxErrors: null);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (capturedGraph.FileSystemDiagnostics.NotCapturedQueryCount != 0)
            {
                capturedGraph.Dispose();
                return FullFallback(
                    previous,
                    overlay,
                    cancellationToken,
                    SemanticIncrementalFallbackReason.GraphCaptureUnsupported,
                    planFallbackReasons: [],
                    graphCapture: null,
                    detail: eligibilityDetail,
                    refreshFromDisk: refreshFromDisk,
                    shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndexForSyntaxErrors);
            }

            var stats = new SemanticIncrementalStats(
                SemanticIncrementalDecision.FullRebuild,
                previous.Snapshot.Generation,
                capturedGraph.Generation,
                capturedGraph.ModulePaths.Count,
                parsedFileCount: parsedModules.Count,
                checkedFileCount: parsedModules.Count,
                skippedFileCount: 0,
                semanticCheckEntryCount: checkEntries.Total,
                projectSemanticCheckEntryCount: checkEntries.Project,
                bundledLibrarySemanticCheckEntryCount: checkEntries.BundledLibrary,
                semanticCheckEntriesObserved: true,
                activeComponentCount: 0,
                skippedComponentCount: 0,
                cyclicActiveComponentCount: 0,
                localReuseApplied: false,
                planFallbackReasons: [],
                fallbackReasons:
                [
                    new SemanticIncrementalFallbackReasonCount(
                        SemanticIncrementalFallbackReason.GraphCaptureUnsupported,
                        1),
                ],
                fallbackDetail: eligibilityDetail,
                fallbackCause: SemanticIncrementalFailureDetail.FromDetail(
                    SemanticIncrementalFallbackReason.GraphCaptureUnsupported,
                    eligibilityDetail));
            var result = BuildResultFromFullCompilation(
                compilation,
                previous.Result.FullDiagnostics,
                stats);
            var loadedLibraryAttribution = TryCreateCompilationLibraryAttribution(
                compilation,
                out var loadedLibraryAttributionFailure);
            return new SemanticIncrementalGeneration(
                _sessionId,
                capturedGraph,
                result,
                BuildDiagnosticCache(capturedGraph, result),
                eligible: false,
                eligibilityDetail,
                loadedLibraryAttribution,
                loadedLibraryAttributionFailure,
                queryIndex);
        }
        catch
        {
            capturedGraph.Dispose();
            throw;
        }
    }

    private SemanticIncrementalGeneration FullFallback(
        SemanticIncrementalGeneration previous,
        FileOverlay overlay,
        CancellationToken cancellationToken,
        SemanticIncrementalFallbackReason reason,
        IEnumerable<IncrementalFallbackReasonCount> planFallbackReasons,
        IncrementalGraphCapture? graphCapture,
        string? detail,
        bool refreshFromDisk,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors)
    {
        graphCapture?.Snapshot?.Dispose();
        // A Watch disk-refresh step must also bypass the previous captured base on full
        // fallback; reusing it would publish stale inputs after create/delete/config changes.
        var checkEntries = new SemanticCheckEntryCounter();
        var captured = refreshFromDisk
            ? previous.Snapshot.RefreshForDiagnosticsAsync(
                overlay,
                cancellationToken,
                checkEntries.Observe,
                shouldCaptureQueryIndexForSyntaxErrors).GetAwaiter().GetResult()
            : previous.Snapshot.UpdateForDiagnostics(
                overlay,
                cancellationToken,
                checkEntries.Observe,
                shouldCaptureQueryIndexForSyntaxErrors);
        try
        {
            var parsedModules = captured.Result.Files
                .Select(static file => new IncrementalParsedModule(
                    file.Source.FilePath,
                    file.Source,
                    file.Syntax,
                    file.IsDeclarationFile,
                    file.IsJsonFile))
                .ToArray();
            var eligible = IncrementalSemanticEligibility.TryCheckSnapshot(
                captured.Snapshot,
                parsedModules,
                captured.Result,
                _allowPinnedGlobalTypes,
                out var eligibilityDetail);
            var stats = new SemanticIncrementalStats(
                SemanticIncrementalDecision.FullRebuild,
                previous.Snapshot.Generation,
                captured.Snapshot.Generation,
                captured.Snapshot.ModulePaths.Count,
                parsedFileCount: parsedModules.Length,
                checkedFileCount: parsedModules.Length,
                skippedFileCount: 0,
                semanticCheckEntryCount: checkEntries.Total,
                projectSemanticCheckEntryCount: checkEntries.Project,
                bundledLibrarySemanticCheckEntryCount: checkEntries.BundledLibrary,
                semanticCheckEntriesObserved: true,
                activeComponentCount: 0,
                skippedComponentCount: 0,
                cyclicActiveComponentCount: 0,
                localReuseApplied: false,
                planFallbackReasons,
                fallbackReasons: [new SemanticIncrementalFallbackReasonCount(reason, 1)],
                fallbackDetail: detail,
                fallbackCause: SemanticIncrementalFailureDetail.FromDetail(reason, detail));
            var result = BuildResultFromFullCompilation(
                captured.Result,
                previous.Result.FullDiagnostics,
                stats);
            var loadedLibraryAttribution = TryCreateCompilationLibraryAttribution(
                captured.Result,
                out var loadedLibraryAttributionFailure);
            return new SemanticIncrementalGeneration(
                _sessionId,
                captured.Snapshot,
                result,
                BuildDiagnosticCache(captured.Snapshot, result),
                eligible,
                eligibilityDetail,
                loadedLibraryAttribution,
                loadedLibraryAttributionFailure,
                captured.QueryIndex);
        }
        catch
        {
            captured.Snapshot.Dispose();
            throw;
        }
    }

    private static SemanticIncrementalCompilationResult BuildResultFromFullCompilation(
        CompilationResult compilation,
        IReadOnlyList<Diagnostic> previousDiagnostics,
        SemanticIncrementalStats stats)
    {
        var files = compilation.Files.Select(static file => new SemanticIncrementalFileResult(
            file.Source.FilePath,
            file.Source,
            file.Syntax,
            file.Diagnostics.Diagnostics,
            file.IsDeclarationFile,
            file.IsJsonFile,
            wasChecked: true,
            wasReused: false)).ToArray();
        var result = BuildMergedResult(
            files,
            compilation.ProjectDiagnostics,
            compilation.LoadedLibraryFiles,
            previousDiagnostics,
            stats);
        return result;
    }

    private static SemanticIncrementalCompilationResult BuildMergedResult(
        IReadOnlyList<SemanticIncrementalFileResult> files,
        IEnumerable<Diagnostic> projectDiagnostics,
        IEnumerable<string> loadedLibraries,
        IReadOnlyList<Diagnostic> previousDiagnostics,
        SemanticIncrementalStats stats)
    {
        var currentDiagnostics = new List<Diagnostic>(projectDiagnostics);
        foreach (var file in files)
        {
            currentDiagnostics.AddRange(file.Diagnostics);
        }

        var (added, removed) = ComputeDiagnosticDelta(previousDiagnostics, currentDiagnostics);
        return new SemanticIncrementalCompilationResult(
            files,
            projectDiagnostics,
            loadedLibraries,
            added,
            removed,
            stats);
    }

    private static IReadOnlyDictionary<string, SemanticDiagnosticCacheEntry> BuildDiagnosticCache(
        ProjectSnapshot snapshot,
        SemanticIncrementalCompilationResult result)
    {
        var cache = new Dictionary<string, SemanticDiagnosticCacheEntry>(PathComparer);
        foreach (var file in result.Files)
        {
            if (!snapshot.Files.TryGetValue(file.FilePath, out var snapshotFile))
            {
                throw new InvalidOperationException(
                    "Snapshot file metadata was missing for module '" + file.FilePath + "'.");
            }

            cache[file.FilePath] = new SemanticDiagnosticCacheEntry(
                file.FilePath,
                snapshotFile.ContentVersion,
                file.IsDeclarationFile,
                file.IsJsonFile,
                file.Diagnostics);
        }

        return new ReadOnlyDictionary<string, SemanticDiagnosticCacheEntry>(cache);
    }

    private static string? ValidateSkippedComponents(
        SemanticIncrementalGeneration previous,
        ProjectSnapshot next,
        IReadOnlySet<string> changedPaths,
        IReadOnlySet<string> skippedPaths)
    {
        foreach (var path in skippedPaths)
        {
            if (changedPaths.Contains(path))
            {
                return "changed module '" + path + "' was selected for skip";
            }

            if (!previous.DiagnosticCache.TryGetValue(path, out var cached) ||
                !previous.Snapshot.Files.TryGetValue(path, out var previousFile) ||
                !next.Files.TryGetValue(path, out var nextFile) ||
                !string.Equals(previousFile.ContentVersion, nextFile.ContentVersion, StringComparison.Ordinal) ||
                !string.Equals(cached.ContentVersion, nextFile.ContentVersion, StringComparison.Ordinal))
            {
                return "skipped module '" + path + "' was missing an exact content-version diagnostic cache entry";
            }
        }

        return null;
    }

    private static LoadedLibraryAttribution? TryCreateCompilationLibraryAttribution(
        CompilationResult compilation,
        out string? failure)
    {
        var moduleOrder = compilation.Files
            .Select(static file => file.Source.FilePath)
            .ToArray();
        var moduleQueries = new Dictionary<string, IReadOnlyList<BundledLibraryLoader.LibraryQueryObservation>>(PathComparer);
        foreach (var path in moduleOrder)
        {
            moduleQueries[path] = compilation.ModuleLibraryQueries.TryGetValue(path, out var queries)
                ? queries
                : Array.Empty<BundledLibraryLoader.LibraryQueryObservation>();
        }

        var reconstructed = ReconstructLoadedLibraries(
            compilation.InitialLoadedLibraryFiles,
            moduleQueries,
            compilation.QueryLoadedLibraryFiles,
            compilation.LoadedLibraryFileDependencies,
            moduleOrder);
        if (!StringSequenceEqual(reconstructed, compilation.LoadedLibraryFiles))
        {
            var shared = Math.Min(reconstructed.Count, compilation.LoadedLibraryFiles.Count);
            var mismatch = 0;
            while (mismatch < shared &&
                   string.Equals(reconstructed[mismatch], compilation.LoadedLibraryFiles[mismatch], StringComparison.Ordinal))
            {
                mismatch++;
            }

            var actual = mismatch < compilation.LoadedLibraryFiles.Count
                ? compilation.LoadedLibraryFiles[mismatch]
                : "<end>";
            var observed = mismatch < reconstructed.Count
                ? reconstructed[mismatch]
                : "<end>";
            failure = $"active compilation library attribution did not reproduce its loaded-library sequence: " +
                $"actual={compilation.LoadedLibraryFiles.Count},reconstructed={reconstructed.Count},mismatch={mismatch},actualFile={actual},reconstructedFile={observed}";
            return null;
        }

        failure = null;
        return new LoadedLibraryAttribution(
            Array.AsReadOnly(compilation.InitialLoadedLibraryFiles.ToArray()),
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<BundledLibraryLoader.LibraryQueryObservation>>(moduleQueries),
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<string>>(
                new Dictionary<string, IReadOnlyList<string>>(
                    compilation.QueryLoadedLibraryFiles,
                    StringComparer.Ordinal)),
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<string>>(
                new Dictionary<string, IReadOnlyList<string>>(
                    compilation.LoadedLibraryFileDependencies,
                    StringComparer.OrdinalIgnoreCase)));
    }

    private static bool TryUpdateLoadedLibraryAttribution(
        LoadedLibraryAttribution? previous,
        IReadOnlyList<string> moduleOrder,
        LoadedLibraryAttribution? active,
        out LoadedLibraryAttribution? updated,
        out IReadOnlyList<string> fullLoadedLibraries,
        out string failure)
    {
        updated = null;
        fullLoadedLibraries = Array.Empty<string>();
        if (previous is null || active is null)
        {
            failure = "prior or active loaded-library attribution was unavailable";
            return false;
        }

        if (!StringSequenceEqual(active.InitialLoadedLibraryFiles, previous.InitialLoadedLibraryFiles))
        {
            failure = "binding-phase loaded-library closure changed";
            return false;
        }

        var moduleQueries = new Dictionary<string, IReadOnlyList<BundledLibraryLoader.LibraryQueryObservation>>(PathComparer);
        foreach (var path in moduleOrder)
        {
            if (active.ModuleLibraryQueries.TryGetValue(path, out var activeQueries))
            {
                moduleQueries[path] = activeQueries;
            }
            else if (previous.ModuleLibraryQueries.TryGetValue(path, out var previousQueries))
            {
                moduleQueries[path] = previousQueries;
            }
            else
            {
                failure = "missing loaded-library attribution for module " + path;
                return false;
            }
        }

        var queryLoadedFiles = new Dictionary<string, IReadOnlyList<string>>(
            previous.QueryLoadedLibraryFiles,
            StringComparer.Ordinal);
        foreach (var pair in active.QueryLoadedLibraryFiles)
        {
            queryLoadedFiles[pair.Key] = pair.Value;
        }

        var libraryDependencies = new Dictionary<string, IReadOnlyList<string>>(
            previous.LibraryFileDependencies,
            StringComparer.OrdinalIgnoreCase);
        foreach (var pair in active.LibraryFileDependencies)
        {
            libraryDependencies[pair.Key] = pair.Value;
        }

        fullLoadedLibraries = ReconstructLoadedLibraries(
            active.InitialLoadedLibraryFiles,
            moduleQueries,
            queryLoadedFiles,
            libraryDependencies,
            moduleOrder);
        updated = new LoadedLibraryAttribution(
            Array.AsReadOnly(active.InitialLoadedLibraryFiles.ToArray()),
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<BundledLibraryLoader.LibraryQueryObservation>>(moduleQueries),
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<string>>(queryLoadedFiles),
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyList<string>>(libraryDependencies));
        failure = string.Empty;
        return true;
    }

    private static IReadOnlyList<string> ReconstructLoadedLibraries(
        IReadOnlyList<string> initialLoadedLibraries,
        IReadOnlyDictionary<string, IReadOnlyList<BundledLibraryLoader.LibraryQueryObservation>> moduleQueries,
        IReadOnlyDictionary<string, IReadOnlyList<string>> queryLoadedLibraryFiles,
        IReadOnlyDictionary<string, IReadOnlyList<string>> libraryFileDependencies,
        IEnumerable<string> moduleOrder)
    {
        var result = new List<string>();
        var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var expanding = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void EmitLibraryFile(string fileName)
        {
            if (emitted.Contains(fileName) || !expanding.Add(fileName))
            {
                return;
            }

            if (libraryFileDependencies.TryGetValue(fileName, out var dependencies))
            {
                foreach (var dependency in dependencies)
                {
                    EmitLibraryFile(dependency);
                }
            }

            expanding.Remove(fileName);
            if (emitted.Add(fileName))
            {
                result.Add(fileName);
            }
        }

        foreach (var fileName in initialLoadedLibraries)
        {
            if (emitted.Add(fileName))
            {
                result.Add(fileName);
            }
        }

        foreach (var modulePath in moduleOrder)
        {
            if (!moduleQueries.TryGetValue(modulePath, out var queries))
            {
                continue;
            }

            foreach (var query in queries)
            {
                foreach (var candidate in query.CandidateFiles)
                {
                    EmitLibraryFile(candidate);
                }

                if (queryLoadedLibraryFiles.TryGetValue(query.Key, out var loadedFiles))
                {
                    foreach (var fileName in loadedFiles)
                    {
                        EmitLibraryFile(fileName);
                    }
                }
            }
        }

        return Array.AsReadOnly(result.ToArray());
    }

    private static bool HasExactFileSet(IReadOnlyList<FileCompilation> files, IReadOnlySet<string> expected)
    {
        if (files.Count != expected.Count)
        {
            return false;
        }

        var seen = new HashSet<string>(PathComparer);
        foreach (var file in files)
        {
            if (!expected.Contains(file.Source.FilePath) || !seen.Add(file.Source.FilePath))
            {
                return false;
            }
        }

        return true;
    }

    private static bool DiagnosticSequenceEqual(
        IReadOnlyList<Diagnostic> left,
        IReadOnlyList<Diagnostic> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var index = 0; index < left.Count; index++)
        {
            if (!left[index].Equals(right[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool StringSequenceEqual(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var index = 0; index < left.Count; index++)
        {
            if (!string.Equals(left[index], right[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SetEquals(IReadOnlySet<string>? left, IReadOnlySet<string> right)
    {
        if (left is null || left.Count != right.Count)
        {
            return false;
        }

        foreach (var path in right)
        {
            if (!left.Contains(path))
            {
                return false;
            }
        }

        return true;
    }

    private static (IReadOnlyList<Diagnostic> Added, IReadOnlyList<Diagnostic> Removed) ComputeDiagnosticDelta(
        IReadOnlyList<Diagnostic> previous,
        IReadOnlyList<Diagnostic> current)
    {
        var previousCounts = new Dictionary<Diagnostic, int>();
        foreach (var diagnostic in previous)
        {
            previousCounts.TryGetValue(diagnostic, out var count);
            previousCounts[diagnostic] = count + 1;
        }

        var added = new List<Diagnostic>();
        foreach (var diagnostic in current)
        {
            if (previousCounts.TryGetValue(diagnostic, out var count) && count > 0)
            {
                previousCounts[diagnostic] = count - 1;
            }
            else
            {
                added.Add(diagnostic);
            }
        }

        var currentCounts = new Dictionary<Diagnostic, int>();
        foreach (var diagnostic in current)
        {
            currentCounts.TryGetValue(diagnostic, out var count);
            currentCounts[diagnostic] = count + 1;
        }

        var removed = new List<Diagnostic>();
        foreach (var diagnostic in previous)
        {
            if (currentCounts.TryGetValue(diagnostic, out var count) && count > 0)
            {
                currentCounts[diagnostic] = count - 1;
            }
            else
            {
                removed.Add(diagnostic);
            }
        }

        return (Array.AsReadOnly(added.ToArray()), Array.AsReadOnly(removed.ToArray()));
    }

    private static IReadOnlyList<IncrementalModuleComponent> BuildComponents(IncrementalDependencyGraph graph)
    {
        var adjacency = new Dictionary<string, List<string>>(PathComparer);
        foreach (var path in graph.ModulePaths)
        {
            adjacency[path] = [];
        }

        foreach (var edge in graph.Edges)
        {
            adjacency[edge.OwnerPath].Add(edge.DependencyPath);
            adjacency[edge.DependencyPath].Add(edge.OwnerPath);
        }

        var visited = new HashSet<string>(PathComparer);
        var components = new List<IncrementalModuleComponent>();
        foreach (var start in graph.ModulePaths)
        {
            if (!visited.Add(start))
            {
                continue;
            }

            var modules = new List<string>();
            var queue = new Queue<string>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                modules.Add(current);
                foreach (var neighbor in adjacency[current])
                {
                    if (visited.Add(neighbor))
                    {
                        queue.Enqueue(neighbor);
                    }
                }
            }

            modules.Sort(StringComparer.Ordinal);
            components.Add(new IncrementalModuleComponent(
                Array.AsReadOnly(modules.ToArray()),
                ComponentHasCycle(graph, modules)));
        }

        return Array.AsReadOnly(components.ToArray());
    }

    private static bool ComponentHasCycle(IncrementalDependencyGraph graph, IReadOnlyList<string> modules)
    {
        var moduleSet = new HashSet<string>(modules, PathComparer);
        var indegree = new Dictionary<string, int>(PathComparer);
        var outgoing = new Dictionary<string, List<string>>(PathComparer);
        foreach (var module in modules)
        {
            indegree[module] = 0;
            outgoing[module] = [];
        }

        foreach (var edge in graph.Edges)
        {
            if (!moduleSet.Contains(edge.OwnerPath) || !moduleSet.Contains(edge.DependencyPath))
            {
                continue;
            }

            indegree[edge.DependencyPath]++;
            outgoing[edge.OwnerPath].Add(edge.DependencyPath);
        }

        var queue = new Queue<string>();
        foreach (var module in modules)
        {
            if (indegree[module] == 0)
            {
                queue.Enqueue(module);
            }
        }

        var processed = 0;
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            processed++;
            foreach (var dependency in outgoing[current])
            {
                indegree[dependency]--;
                if (indegree[dependency] == 0)
                {
                    queue.Enqueue(dependency);
                }
            }
        }

        return processed != modules.Count;
    }

    private void ValidatePrevious(SemanticIncrementalGeneration previous)
    {
        if (previous.OwnerSessionId != _sessionId)
        {
            throw new ArgumentException("The previous generation belongs to a different semantic incremental session.", nameof(previous));
        }

        if (previous.Snapshot.IsDisposed || previous.Snapshot.IsDisposeRequested)
        {
            throw new ObjectDisposedException(nameof(ProjectSnapshot));
        }
    }

    private OperationLease BeginOperation()
    {
        lock (_lifecycleGate)
        {
            if (_disposeRequested || _disposed != 0)
            {
                throw new ObjectDisposedException(nameof(SemanticIncrementalSession));
            }

            _activeOperations++;
            return new OperationLease(this);
        }
    }

    private void EndOperation()
    {
        var disposeCache = false;
        lock (_lifecycleGate)
        {
            if (_activeOperations > 0)
            {
                _activeOperations--;
            }

            if (_activeOperations == 0 && _disposeRequested && _disposed == 0)
            {
                Volatile.Write(ref _disposed, 1);
                disposeCache = true;
            }
        }

        if (disposeCache)
        {
            _syntaxSession.Dispose();
        }
    }

    private sealed class OperationLease(SemanticIncrementalSession owner) : IDisposable
    {
        private SemanticIncrementalSession? _owner = owner;

        public void Dispose()
        {
            Interlocked.Exchange(ref _owner, null)?.EndOperation();
        }
    }

    private sealed record IncrementalModuleComponent(
        IReadOnlyList<string> Modules,
        bool IsCyclic);
}

/// <summary>
/// Narrow eligibility contract for the explicit semantic incremental session. It intentionally
/// rejects global surfaces, declarations, reference directives, unresolved/dynamic edges, JSON,
/// JS/JSX, automatic type directives, emit-coupled options, and parse errors.
/// </summary>
internal static class IncrementalSemanticEligibility
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    internal static bool IsPinnedGlobalTypesPolicyEligible(CompilerProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var options = project.Options;
        if (!options.HasExplicitTypes ||
            options.Types.Count == 0 ||
            options.HasExplicitTypeRoots ||
            !options.SkipLibCheck ||
            project.TypeDirectiveFiles.Count == 0)
        {
            return false;
        }

        var distinctTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var typeName in options.Types)
        {
            if (string.IsNullOrWhiteSpace(typeName) ||
                string.Equals(typeName, "*", StringComparison.Ordinal) ||
                !distinctTypes.Add(typeName))
            {
                return false;
            }
        }

        return project.TypeDirectiveFiles.Count == distinctTypes.Count;
    }

    internal static bool TryCheckProject(
        CompilerProject project,
        out string reason,
        bool allowPinnedGlobalTypes = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        var options = project.Options;
        if (project.ConfigDiagnostics.Count != 0)
        {
            reason = "config-diagnostics";
            return false;
        }

        var pinnedGlobalTypes = allowPinnedGlobalTypes && IsPinnedGlobalTypesPolicyEligible(project);
        if (!pinnedGlobalTypes && project.TypeDirectiveFiles.Count != 0)
        {
            reason = "type-directives";
            return false;
        }

        if (options.Declaration ||
            options.DeclarationMap ||
            options.Composite == true ||
            options.EmitDeclarationOnly ||
            !string.IsNullOrEmpty(options.DeclarationDir) ||
            options.NoCheck ||
            options.NoResolve ||
            options.ImportHelpers ||
            options.NoLib ||
            (options.HasExplicitLib && options.Lib.Count == 0) ||
            !options.HasExplicitTypes ||
            (!pinnedGlobalTypes && options.Types.Count != 0) ||
            options.AllowJs ||
            options.HasExplicitJsx ||
            IsAutomaticJsxRuntime(options.Jsx))
        {
            reason = "unsupported-compiler-options";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    internal static bool TryCheckSnapshot(
        ProjectSnapshot snapshot,
        IReadOnlyList<IncrementalParsedModule> parsedModules,
        CompilationResult? compilation,
        bool allowPinnedGlobalTypes,
        out string reason)
    {
        if (snapshot.Observation.SchemaVersion != SnapshotObservation.CurrentSchemaVersion ||
            !snapshot.Observation.IsComplete ||
            snapshot.Observation.IncompleteReasons.Count != 0)
        {
            reason = "incomplete-or-unsupported-observation";
            return false;
        }

        if (!TryCheckProject(snapshot.Project, out reason, allowPinnedGlobalTypes))
        {
            return false;
        }

        var pinnedGlobalTypes = allowPinnedGlobalTypes &&
            IsPinnedGlobalTypesPolicyEligible(snapshot.Project);
        var pinnedAmbientModuleSpecifiers = pinnedGlobalTypes
            ? IncrementalPinnedGlobalClosure.CollectAmbientModuleSpecifiers(
                snapshot.Observation,
                parsedModules,
                PathComparer)
            : new HashSet<string>(StringComparer.Ordinal);
        if (snapshot.Observation.Config.ConfigDiagnostics.Count != 0)
        {
            reason = "config-diagnostics";
            return false;
        }

        if (!pinnedGlobalTypes && snapshot.Observation.Config.TypeDirectiveFiles.Count != 0)
        {
            reason = "type-directives";
            return false;
        }

        if (!pinnedGlobalTypes && snapshot.Observation.Libraries.ExplicitDeclarationFiles.Count != 0)
        {
            reason = "explicit-declaration-files";
            return false;
        }

        if (snapshot.Observation.Graph.ParseErrorModuleCount != 0)
        {
            reason = "parse-errors";
            return false;
        }

        var modulePaths = snapshot.ModulePaths;
        if (modulePaths.Count == 0 ||
            snapshot.Observation.Graph.ModulePaths.Count != modulePaths.Count ||
            snapshot.Observation.Graph.Modules.Count != modulePaths.Count ||
            parsedModules.Count != modulePaths.Count)
        {
            reason = "module-collection-mismatch";
            return false;
        }

        var moduleSet = new HashSet<string>(modulePaths, PathComparer);
        if (moduleSet.Count != modulePaths.Count)
        {
            reason = "duplicate-module-path";
            return false;
        }

        for (var index = 0; index < modulePaths.Count; index++)
        {
            if (!string.Equals(modulePaths[index], snapshot.Observation.Graph.ModulePaths[index], StringComparison.Ordinal) ||
                !string.Equals(modulePaths[index], parsedModules[index].Path, StringComparison.Ordinal))
            {
                reason = "module-order-or-shape-mismatch";
                return false;
            }
        }

        if (!pinnedGlobalTypes && snapshot.Observation.Graph.ReferenceTypeEdges.Count != 0)
        {
            reason = "reference-type-edges";
            return false;
        }

        var modulesByPath = snapshot.Observation.Graph.Modules.ToDictionary(
            static module => module.Path,
            PathComparer);
        HashSet<string>? pinnedDeclarationPaths = null;
        if (pinnedGlobalTypes)
        {
            pinnedDeclarationPaths = snapshot.Observation.Graph.Modules
                .Where(static module => module.IsDeclarationFile)
                .Select(static module => module.Path)
                .ToHashSet(PathComparer);
            if (pinnedDeclarationPaths.Count == 0 ||
                snapshot.Observation.Config.TypeDirectiveFiles.Count != snapshot.Project.TypeDirectiveFiles.Count ||
                snapshot.Observation.Libraries.ExplicitDeclarationFiles.Count != pinnedDeclarationPaths.Count)
            {
                reason = "type-directive-closure-mismatch";
                return false;
            }

            foreach (var path in snapshot.Observation.Config.TypeDirectiveFiles)
            {
                if (!moduleSet.Contains(path) ||
                    !modulesByPath.TryGetValue(path, out var directiveModule) ||
                    !directiveModule.IsDeclarationFile ||
                    !directiveModule.IsTypeDirectiveFile)
                {
                    reason = "type-directive-closure-mismatch:" + path;
                    return false;
                }
            }

            foreach (var declaration in snapshot.Observation.Libraries.ExplicitDeclarationFiles)
            {
                if (!pinnedDeclarationPaths.Contains(declaration.Path))
                {
                    reason = "explicit-declaration-closure-mismatch:" + declaration.Path;
                    return false;
                }
            }

            foreach (var edge in snapshot.Observation.Graph.ReferenceTypeEdges)
            {
                if (string.IsNullOrWhiteSpace(edge.OwnerPath) ||
                    !pinnedDeclarationPaths.Contains(edge.OwnerPath) ||
                    string.IsNullOrWhiteSpace(edge.TargetPath) ||
                    !pinnedDeclarationPaths.Contains(edge.TargetPath) ||
                    edge.DiagnosticCode != 0)
                {
                    reason = "reference-type-edges:" + edge.OwnerPath;
                    return false;
                }
            }
        }

        foreach (var module in snapshot.Observation.Graph.Modules)
        {
            if (pinnedGlobalTypes && module.IsDeclarationFile)
            {
                if (module.IsJsonFile ||
                    module.IsGeneratedLibrary ||
                    !HasDeclarationExtension(module.Path) ||
                    module.IsTypeDirectiveFile != snapshot.Project.TypeDirectiveFiles.Contains(module.Path))
                {
                    reason = "unsupported-module-shape:" + module.Path;
                    return false;
                }
            }
            else if (pinnedGlobalTypes && module.AffectsGlobalScope && !module.IsDeclarationFile)
            {
                if (!module.IsExternalModule ||
                    module.IsJsonFile ||
                    module.IsTypeDirectiveFile ||
                    module.IsGeneratedLibrary ||
                    module.ReferencePaths.Count != 0 ||
                    module.ReferenceLibraries.Count != 0 ||
                    !HasSupportedExtension(module.Path))
                {
                    reason = "unsupported-module-shape:" + module.Path;
                    return false;
                }
            }
            else if (module.AffectsGlobalScope)
            {
                reason = "global-scope-module:" + module.Path;
                return false;
            }
            else if (!module.IsExternalModule ||
                     module.IsDeclarationFile ||
                     module.IsJsonFile ||
                     module.IsTypeDirectiveFile ||
                     module.IsGeneratedLibrary ||
                     module.ReferencePaths.Count != 0 ||
                     module.ReferenceLibraries.Count != 0 ||
                     !HasSupportedExtension(module.Path))
            {
                reason = "unsupported-module-shape:" + module.Path;
                return false;
            }

            foreach (var edge in module.Edges)
            {
                var unresolvedOrDynamic =
                    string.Equals(edge.Kind, "dynamic-import", StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(edge.ResolvedPath) ||
                    !moduleSet.Contains(edge.ResolvedPath);
                var pinnedAmbientImport = pinnedGlobalTypes &&
                    !string.Equals(edge.Kind, "dynamic-import", StringComparison.Ordinal) &&
                    string.IsNullOrWhiteSpace(edge.ResolvedPath) &&
                    ((!module.IsDeclarationFile &&
                      (IsPinnedNodeAmbientImport(edge.Specifier, snapshot.Project.Options) ||
                       pinnedAmbientModuleSpecifiers.Contains(edge.Specifier))) ||
                     (module.IsDeclarationFile && IsBareStaticAmbientSpecifier(edge.Specifier, edge.Kind)));
                if (unresolvedOrDynamic && !pinnedAmbientImport)
                {
                    reason = "unresolved-or-dynamic-edge:" + module.Path;
                    return false;
                }

            }

            foreach (var reference in module.ImportTypeReferences)
            {
                var unresolvedImportType =
                    string.IsNullOrWhiteSpace(reference.ResolvedPath) ||
                    !moduleSet.Contains(reference.ResolvedPath);
                var pinnedAmbientImportType = pinnedGlobalTypes &&
                    string.IsNullOrWhiteSpace(reference.ResolvedPath) &&
                    ((!module.IsDeclarationFile &&
                      (IsPinnedNodeAmbientImport(reference.Specifier, snapshot.Project.Options) ||
                       pinnedAmbientModuleSpecifiers.Contains(reference.Specifier))) ||
                     (module.IsDeclarationFile &&
                      IsBareStaticAmbientSpecifier(reference.Specifier, "import-type")));
                if (unresolvedImportType && !pinnedAmbientImportType)
                {
                    reason = "unresolved-import-type:" + module.Path;
                    return false;
                }

            }
        }

        foreach (var parsed in parsedModules)
        {
            if (!moduleSet.Contains(parsed.Path))
            {
                reason = "parsed-module-missing-from-graph:" + parsed.Path;
                return false;
            }

            if (pinnedGlobalTypes && parsed.IsDeclarationFile)
            {
                continue;
            }

            var allowPinnedGlobalSyntax = pinnedGlobalTypes &&
                modulesByPath.TryGetValue(parsed.Path, out var parsedModule) &&
                parsedModule.AffectsGlobalScope;
            if (!IsEligibleSyntax(
                    parsed.Source,
                    parsed.Syntax,
                    parsed.Path,
                    parsed.IsDeclarationFile,
                    parsed.IsJsonFile,
                    allowPinnedGlobalSyntax,
                    out reason))
            {
                return false;
            }
        }

        if (compilation is not null)
        {
            if (compilation.ProjectDiagnostics.Count != 0 ||
                compilation.Files.Count != modulePaths.Count)
            {
                reason = "project-diagnostics-or-file-count";
                return false;
            }

            for (var index = 0; index < modulePaths.Count; index++)
            {
                if (!string.Equals(compilation.Files[index].Source.FilePath, modulePaths[index], StringComparison.Ordinal))
                {
                    reason = "compilation-module-order-mismatch";
                    return false;
                }
            }
        }

        reason = string.Empty;
        return true;
    }

    internal static bool IsEligibleSyntax(
        SourceText source,
        SourceFileSyntax syntax,
        string path,
        bool isDeclarationFile,
        bool isJsonFile,
        bool allowPinnedGlobalSyntax,
        out string reason)
    {
        if (isDeclarationFile || isJsonFile || !HasSupportedExtension(path))
        {
            reason = "unsupported-file-kind:" + path;
            return false;
        }

        if (!syntax.IsExternalModule || syntax.IsNoCheck)
        {
            reason = "script-or-nocheck-module:" + path;
            return false;
        }

        foreach (var statement in syntax.Statements)
        {
            if (statement is NamespaceExportDeclarationSyntax ||
                (statement is ModuleDeclarationSyntax && !allowPinnedGlobalSyntax))
            {
                reason = "global-or-namespace-declaration:" + path;
                return false;
            }
        }

        var text = source.ToString(0, source.Length);
        if (text.Contains("<reference", StringComparison.Ordinal))
        {
            reason = "reference-directive:" + path;
            return false;
        }

        reason = string.Empty;
        return true;
    }

    internal static bool HasNoBindingPhaseLibraryQueries(
        IReadOnlyList<IncrementalParsedModule> parsedModules,
        string changedPath)
    {
        var parsed = parsedModules.FirstOrDefault(module =>
            PathComparer.Equals(module.Path, changedPath));
        if (parsed is null)
        {
            return false;
        }

        foreach (var statement in parsed.Syntax.Statements)
        {
            if (statement is ImportDeclarationSyntax or
                ImportEqualsDeclarationSyntax or
                ExportDeclarationSyntax or
                ExportAssignmentSyntax or
                NamespaceExportDeclarationSyntax or
                ModuleDeclarationSyntax)
            {
                return false;
            }
        }

        return true;
    }

    internal static bool HasUnchangedIdentifierSurface(
        SemanticIncrementalCompilationResult previousResult,
        IReadOnlyList<IncrementalParsedModule> parsedModules,
        string changedPath)
    {
        var previous = previousResult.Files.FirstOrDefault(file =>
            PathComparer.Equals(file.FilePath, changedPath));
        var next = parsedModules.FirstOrDefault(module =>
            PathComparer.Equals(module.Path, changedPath));
        if (previous is null || next is null)
        {
            return false;
        }

        var previousIdentifiers = ReadIdentifierSurface(previous.Source);
        var nextIdentifiers = ReadIdentifierSurface(next.Source);
        if (previousIdentifiers.Count != nextIdentifiers.Count)
        {
            return false;
        }

        for (var index = 0; index < previousIdentifiers.Count; index++)
        {
            if (!string.Equals(previousIdentifiers[index], nextIdentifiers[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static List<string> ReadIdentifierSurface(SourceText source)
    {
        var identifiers = new List<string>();
        var scanner = new Scanner(source, new DiagnosticBag());
        while (true)
        {
            scanner.NextToken();
            var token = scanner.Token;
            if (token.Kind == SyntaxKind.EndOfFileToken)
            {
                break;
            }

            if (token.Kind == SyntaxKind.Identifier)
            {
                identifiers.Add("I:" + source.ToString(token.Span));
            }
            else if (token.Kind == SyntaxKind.BigIntLiteral)
            {
                identifiers.Add("BIGINT_LITERAL");
            }
            else if (token.Kind.IsKeyword() && IsQuerySensitiveKeyword(token.Kind))
            {
                identifiers.Add("K:" + source.ToString(token.Span));
            }
        }

        return identifiers;
    }

    private static bool IsQuerySensitiveKeyword(SyntaxKind kind) => kind switch
    {
        SyntaxKind.AnyKeyword or
        SyntaxKind.AsKeyword or
        SyntaxKind.BooleanKeyword or
        SyntaxKind.BreakKeyword or
        SyntaxKind.CaseKeyword or
        SyntaxKind.CatchKeyword or
        SyntaxKind.ConstKeyword or
        SyntaxKind.ContinueKeyword or
        SyntaxKind.DebuggerKeyword or
        SyntaxKind.DefaultKeyword or
        SyntaxKind.DeleteKeyword or
        SyntaxKind.DoKeyword or
        SyntaxKind.ElseKeyword or
        SyntaxKind.FalseKeyword or
        SyntaxKind.FinallyKeyword or
        SyntaxKind.ForKeyword or
        SyntaxKind.FromKeyword or
        SyntaxKind.IfKeyword or
        SyntaxKind.InKeyword or
        SyntaxKind.InstanceOfKeyword or
        SyntaxKind.LetKeyword or
        SyntaxKind.NeverKeyword or
        SyntaxKind.NullKeyword or
        SyntaxKind.NumberKeyword or
        SyntaxKind.ObjectKeyword or
        SyntaxKind.OfKeyword or
        SyntaxKind.ReturnKeyword or
        SyntaxKind.StringKeyword or
        SyntaxKind.SwitchKeyword or
        SyntaxKind.ThisKeyword or
        SyntaxKind.ThrowKeyword or
        SyntaxKind.TrueKeyword or
        SyntaxKind.TryKeyword or
        SyntaxKind.TypeOfKeyword or
        SyntaxKind.UndefinedKeyword or
        SyntaxKind.UnknownKeyword or
        SyntaxKind.VarKeyword or
        SyntaxKind.VoidKeyword or
        SyntaxKind.WhileKeyword or
        SyntaxKind.WithKeyword => false,
        _ => true,
    };

    private static bool HasSupportedExtension(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".ts", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".mts", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".cts", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasDeclarationExtension(string path) =>
        PathUtilities.IsDeclarationFileName(path);

    private static bool IsPinnedNodeAmbientImport(string specifier, CompilerOptions options) =>
        specifier.StartsWith("node:", StringComparison.Ordinal) &&
        options.Types.Contains("node", StringComparer.Ordinal);

    private static bool IsBareStaticAmbientSpecifier(string specifier, string kind)
    {
        if (string.Equals(kind, "dynamic-import", StringComparison.Ordinal) ||
            !IncrementalPinnedGlobalClosure.IsEligibleAmbientModuleSpecifier(specifier))
        {
            return false;
        }

        return true;
    }

    private static bool IsAutomaticJsxRuntime(string? jsx)
    {
        if (string.IsNullOrWhiteSpace(jsx))
        {
            return false;
        }

        var normalized = jsx.Trim().ToLowerInvariant();
        return normalized is "react-jsx" or "react-jsxdev";
    }
}
