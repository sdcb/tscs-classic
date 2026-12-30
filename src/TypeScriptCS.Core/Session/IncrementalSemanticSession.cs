using System.Collections.ObjectModel;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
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
        string? unsupportedReason)
    {
        Snapshot = snapshot;
        ParsedModules = Array.AsReadOnly(parsedModules.ToArray());
        UnsupportedReason = unsupportedReason;
    }

    internal ProjectSnapshot? Snapshot { get; }

    internal IReadOnlyList<IncrementalParsedModule> ParsedModules { get; }

    internal string? UnsupportedReason { get; }

    internal bool Succeeded => Snapshot is not null;

    internal static IncrementalGraphCapture Supported(
        ProjectSnapshot snapshot,
        IEnumerable<IncrementalParsedModule> parsedModules) =>
        new(snapshot, parsedModules.ToArray(), unsupportedReason: null);

    internal static IncrementalGraphCapture Unsupported(string reason) =>
        new(snapshot: null, Array.Empty<IncrementalParsedModule>(), reason);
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

internal sealed class SemanticIncrementalGeneration
{
    internal SemanticIncrementalGeneration(
        int ownerSessionId,
        ProjectSnapshot snapshot,
        SemanticIncrementalCompilationResult result,
        IReadOnlyDictionary<string, SemanticDiagnosticCacheEntry> diagnosticCache,
        bool eligible,
        string eligibilityDetail = "")
    {
        OwnerSessionId = ownerSessionId;
        Snapshot = snapshot;
        Result = result;
        DiagnosticCache = new ReadOnlyDictionary<string, SemanticDiagnosticCacheEntry>(
            new Dictionary<string, SemanticDiagnosticCacheEntry>(diagnosticCache, PathComparer));
        Eligible = eligible;
        EligibilityDetail = eligibilityDetail;
    }

    internal static StringComparer PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    internal int OwnerSessionId { get; }

    internal ProjectSnapshot Snapshot { get; }

    internal SemanticIncrementalCompilationResult Result { get; }

    internal bool Eligible { get; }

    internal string EligibilityDetail { get; }

    internal IReadOnlyDictionary<string, SemanticDiagnosticCacheEntry> DiagnosticCache { get; }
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
    private readonly SyntaxReuseSession _syntaxSession = new();
    private readonly int _sessionId = Interlocked.Increment(ref s_nextSessionId);
    private readonly bool _enableExperimentalLocalReuse;
    private int _activeOperations;
    private bool _disposeRequested;
    private int _disposed;

    internal SemanticIncrementalSession(bool enableExperimentalLocalReuse = false)
    {
        _enableExperimentalLocalReuse = enableExperimentalLocalReuse;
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
        CancellationToken cancellationToken = default) =>
        CreateForDiagnosticsAsync(projectPath, overlay, cancellationToken).GetAwaiter().GetResult();

    internal async Task<SemanticIncrementalGeneration> CreateForDiagnosticsAsync(
        string projectPath,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default)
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
                checkEntries.Observe).ConfigureAwait(false);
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
        bool refreshFromDisk = false)
    {
        ArgumentNullException.ThrowIfNull(previous);
        using var operation = BeginOperation();
        ValidatePrevious(previous);
        cancellationToken.ThrowIfCancellationRequested();
        return _syntaxSession.ExecuteInGeneration(() =>
            UpdateCore(previous, overlay ?? FileOverlay.Empty, cancellationToken, checkpointObserver, refreshFromDisk));
    }

    internal Task<SemanticIncrementalGeneration> UpdateForDiagnosticsAsync(
        SemanticIncrementalGeneration previous,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default,
        Action<CompilationCheckpoint>? checkpointObserver = null,
        bool refreshFromDisk = false)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return Task.Run(
            () => UpdateForDiagnostics(
                previous,
                overlay,
                cancellationToken,
                checkpointObserver,
                refreshFromDisk),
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
        var eligible = IncrementalSemanticEligibility.TryCheckSnapshot(
            captured.Snapshot,
            parsedModules,
            captured.Result,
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
        return new SemanticIncrementalGeneration(
            _sessionId,
            captured.Snapshot,
            result,
            BuildDiagnosticCache(captured.Snapshot, result),
            eligible,
            eligibilityDetail);
    }

    private SemanticIncrementalGeneration UpdateCore(
        SemanticIncrementalGeneration previous,
        FileOverlay overlay,
        CancellationToken cancellationToken,
        Action<CompilationCheckpoint>? checkpointObserver,
        bool refreshFromDisk)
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
                refreshFromDisk: refreshFromDisk);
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
                refreshFromDisk: refreshFromDisk);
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
                out eligibilityDetail);
            if (!eligibleNext)
            {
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
                    refreshFromDisk: refreshFromDisk);
            }

            var plan = IncrementalReusePlanner.Plan(previous.Snapshot, nextSnapshot, cancellationToken);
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
                    detail: "planner conservatively requested a full rebuild",
                    refreshFromDisk: refreshFromDisk);
            }

            var components = BuildComponents(plan.Graph);
            var seeds = new HashSet<string>(plan.DirectlyChangedModulePaths, PathComparer);
            var activeComponents = new List<IncrementalModuleComponent>();
            var skippedComponents = new List<IncrementalModuleComponent>();
            foreach (var component in components)
            {
                var hasChanged = component.Modules.Any(seeds.Contains);
                var active = cycleOnlyFallback || plan.Decision == IncrementalReuseDecision.Incremental
                    ? hasChanged || component.IsCyclic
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
            var skippedPaths = new HashSet<string>(
                skippedComponents.SelectMany(static component => component.Modules),
                PathComparer);
            IncrementalLocalReuseCandidate? localReuse = null;
            if (_enableExperimentalLocalReuse &&
                !cycleOnlyFallback &&
                plan.Decision == IncrementalReuseDecision.Incremental)
            {
                localReuse = IncrementalLocalReusePlanner.TryCreate(
                    previous.Result,
                    graphCapture.ParsedModules,
                    nextSnapshot,
                    plan);
                if (localReuse is not null)
                {
                    activePaths = new HashSet<string>(localReuse.CheckedPaths, PathComparer);
                    skippedPaths = new HashSet<string>(
                        nextSnapshot.ModulePaths.Where(path => !activePaths.Contains(path)),
                        PathComparer);
                }
            }

            var compilationPaths = localReuse is null
                ? activePaths
                : new HashSet<string>(localReuse.CompilationPaths, PathComparer);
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
                    refreshFromDisk: refreshFromDisk);
            }

            var checkEntries = new SemanticCheckEntryCounter();
            CompilationResult? activeCompilation = null;
            if (activePaths.Count != 0)
            {
                var activeProject = SnapshotProjectCloner.CloneSubset(
                    nextSnapshot.Project,
                    compilationPaths,
                    PathComparer);
                Action<CompilationCheckpoint> observer = checkpoint =>
                {
                    checkEntries.Observe(checkpoint);
                    checkpointObserver?.Invoke(checkpoint);
                };
                using (CompilationFileSystem.Use(nextSnapshot.FileSystem, cancellationToken, observer))
                {
                    activeCompilation = localReuse is null
                        ? Compiler.CompileProject(activeProject, emit: false, writeEmit: false)
                        : Compiler.CompileProjectSelective(activeProject, activePaths);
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
                        refreshFromDisk: refreshFromDisk);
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
                        refreshFromDisk: refreshFromDisk);
                }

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
                        refreshFromDisk: refreshFromDisk);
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
                        refreshFromDisk: refreshFromDisk);
                }

                var exactActiveFileSet = HasExactFileSet(activeCompilation.Files, activePaths);
                if (!SemanticIncrementalCheckpointGuard.IsExactShape(
                        exactActiveFileSet,
                        activePaths.Count,
                        checkEntries.Project,
                        checkEntries.BundledLibrary,
                        checkEntries.Total))
                {
                    nextSnapshot.Dispose();
                    return FullFallback(
                        previous,
                        overlay,
                        cancellationToken,
                        SemanticIncrementalFallbackReason.SemanticCheckEntryMismatch,
                        planFallbackReasons,
                        graphCapture: null,
                        detail: $"active compilation file/checkpoint shape differed: files={activeCompilation.Files.Count}/{activePaths.Count}, projectCheckpoints={checkEntries.Project}/{activePaths.Count}, bundledLibraryCheckpoints={checkEntries.BundledLibrary}, totalCheckpoints={checkEntries.Total}, loadedLibraries={activeCompilation.LoadedLibraryFiles.Count}",
                        refreshFromDisk: refreshFromDisk);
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
                            refreshFromDisk: refreshFromDisk);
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
                            refreshFromDisk: refreshFromDisk);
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
            var loadedLibraries = activeCompilation?.LoadedLibraryFiles ?? previous.Result.LoadedLibraryFiles;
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
                eligible: true);
        }
        catch
        {
            nextSnapshot.Dispose();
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
        bool refreshFromDisk)
    {
        graphCapture?.Snapshot?.Dispose();
        // A Watch disk-refresh step must also bypass the previous captured base on full
        // fallback; reusing it would publish stale inputs after create/delete/config changes.
        var checkEntries = new SemanticCheckEntryCounter();
        var captured = refreshFromDisk
            ? previous.Snapshot.RefreshForDiagnosticsAsync(
                overlay,
                cancellationToken,
                checkEntries.Observe).GetAwaiter().GetResult()
            : previous.Snapshot.UpdateForDiagnostics(overlay, cancellationToken, checkEntries.Observe);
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
            return new SemanticIncrementalGeneration(
                _sessionId,
                captured.Snapshot,
                result,
                BuildDiagnosticCache(captured.Snapshot, result),
                eligible,
                eligibilityDetail);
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

    internal static bool TryCheckProject(CompilerProject project, out string reason)
    {
        ArgumentNullException.ThrowIfNull(project);
        var options = project.Options;
        if (project.ConfigDiagnostics.Count != 0)
        {
            reason = "config-diagnostics";
            return false;
        }

        if (project.TypeDirectiveFiles.Count != 0)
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
            options.Types.Count != 0 ||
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
        out string reason)
    {
        if (snapshot.Observation.SchemaVersion != SnapshotObservation.CurrentSchemaVersion ||
            !snapshot.Observation.IsComplete ||
            snapshot.Observation.IncompleteReasons.Count != 0)
        {
            reason = "incomplete-or-unsupported-observation";
            return false;
        }

        if (!TryCheckProject(snapshot.Project, out reason))
        {
            return false;
        }

        if (snapshot.Observation.Config.ConfigDiagnostics.Count != 0)
        {
            reason = "config-diagnostics";
            return false;
        }

        if (snapshot.Observation.Config.TypeDirectiveFiles.Count != 0)
        {
            reason = "type-directives";
            return false;
        }

        if (snapshot.Observation.Libraries.ExplicitDeclarationFiles.Count != 0)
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

        if (snapshot.Observation.Graph.ReferenceTypeEdges.Count != 0)
        {
            reason = "reference-type-edges";
            return false;
        }

        foreach (var module in snapshot.Observation.Graph.Modules)
        {
            if (module.AffectsGlobalScope)
            {
                reason = "global-scope-module:" + module.Path;
                return false;
            }

            if (!module.IsExternalModule ||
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
                if (string.Equals(edge.Kind, "dynamic-import", StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(edge.ResolvedPath) ||
                    !moduleSet.Contains(edge.ResolvedPath))
                {
                    reason = "unresolved-or-dynamic-edge:" + module.Path;
                    return false;
                }
            }

            foreach (var reference in module.ImportTypeReferences)
            {
                if (string.IsNullOrWhiteSpace(reference.ResolvedPath) ||
                    !moduleSet.Contains(reference.ResolvedPath))
                {
                    reason = "unresolved-import-type:" + module.Path;
                    return false;
                }
            }
        }

        foreach (var parsed in parsedModules)
        {
            if (!moduleSet.Contains(parsed.Path) ||
                !IsEligibleSyntax(parsed.Source, parsed.Syntax, parsed.Path, parsed.IsDeclarationFile, parsed.IsJsonFile, out reason))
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
            if (statement is ModuleDeclarationSyntax or NamespaceExportDeclarationSyntax)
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

    private static bool HasSupportedExtension(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".ts", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".mts", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".cts", StringComparison.OrdinalIgnoreCase);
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
