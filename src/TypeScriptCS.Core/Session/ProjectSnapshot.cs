using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;

namespace TypeScriptCS.Session;

public sealed record ProjectSnapshotFile(string Path, long Length, string ContentVersion, bool IsOverlay);

/// <summary>
/// Records a file-system query that was not captured while the snapshot was built and therefore
/// had to fall back to the physical file system.
/// </summary>
public sealed record SnapshotFileSystemQuery(string Operation, string Path);

/// <summary>
/// Read-only view of the immutable file observations held by a snapshot file-system chain.
/// <see cref="NotCapturedQueries"/> contains distinct operation/path pairs; the count includes
/// every physical fallback, including repeated queries for the same pair.
/// </summary>
public sealed record SnapshotFileSystemDiagnostics(
    int CapturedFileCount,
    int CapturedFileExistsCount,
    int CapturedDirectoryExistsCount,
    int CapturedFileEnumerationCount,
    int CapturedDirectoryEnumerationCount,
    long NotCapturedQueryCount,
    IReadOnlyList<SnapshotFileSystemQuery> NotCapturedQueries);

/// <summary>
/// Read-only lifecycle and capture diagnostics for a <see cref="ProjectSnapshot"/>.
/// </summary>
public sealed record ProjectSnapshotDiagnostics(
    long Generation,
    bool IsDisposeRequested,
    bool IsDisposed,
    int ActiveLeaseCount,
    int ModuleCount,
    int FileCount,
    SnapshotFileSystemDiagnostics FileSystem);

/// <summary>
/// Selects which closed-world inputs a <see cref="ProjectSnapshot"/> records during creation.
/// </summary>
public enum ProjectSnapshotCaptureMode
{
    /// <summary>
    /// Records both check inputs and the A-1 declaration/JavaScript emit input preflight. Snapshots
    /// in this default mode support both check and emit compilation.
    /// </summary>
    FullEmitInputs,

    /// <summary>
    /// Records only inputs observed by check compilation and skips emit generation entirely.
    /// Emit compilation is rejected for snapshots captured in this mode.
    /// </summary>
    DiagnosticsOnly,
}

/// <summary>
/// A snapshot and the single check result produced while capturing it. The snapshot does not
/// retain the result; callers own the snapshot lifetime and consume the result for this call.
/// </summary>
public sealed class ProjectSnapshotCompilation
{
    internal ProjectSnapshotCompilation(
        ProjectSnapshot snapshot,
        CompilationResult result,
        SemanticQueryIndex? queryIndex = null)
    {
        Snapshot = snapshot;
        Result = result;
        QueryIndex = queryIndex;
    }

    public ProjectSnapshot Snapshot { get; }

    public CompilationResult Result { get; }

    internal SemanticQueryIndex? QueryIndex { get; }
}

/// <summary>
/// Keeps a <see cref="ProjectSnapshot"/> alive until the caller releases the lease. Lease
/// disposal is idempotent and may be performed concurrently.
/// </summary>
public sealed class ProjectSnapshotLease : IDisposable
{
    private ProjectSnapshot? _snapshot;

    internal ProjectSnapshotLease(ProjectSnapshot snapshot)
    {
        _snapshot = snapshot;
    }

    public ProjectSnapshot Snapshot =>
        Volatile.Read(ref _snapshot) ?? throw new ObjectDisposedException(nameof(ProjectSnapshotLease));

    public bool IsDisposed => Volatile.Read(ref _snapshot) is null;

    public void Dispose()
    {
        var snapshot = Interlocked.Exchange(ref _snapshot, null);
        snapshot?.ReleaseLease();
    }
}

/// <summary>
/// Immutable compilation snapshot: captured project configuration, source/dependency bytes,
/// overlay state, resolved module path list and a frozen file system view. Compiling a snapshot
/// performs a full rebuild under the captured inputs without cross-call mutable caches.
/// Updating an overlay produces a new snapshot; existing snapshots remain usable.
/// </summary>
public sealed class ProjectSnapshot : IDisposable
{
    private readonly object _lifecycleGate = new();
    private readonly SnapshotFileSystem _baseFileSystem;
    private readonly IFileSystem _effectiveFileSystem;
    private readonly IReadOnlyDictionary<string, ProjectSnapshotFile> _files;
    private readonly CompilerProject _project;
    private readonly SnapshotObservation _observation;
    private readonly ProjectSnapshotCaptureMode _captureMode;
    private readonly bool _graphOnlyCapture;
    private readonly bool _requiresClosedWorldQuery;
    // Preserve the directory-or-config input so deriving snapshots issues the same loader probes as Create;
    // ProjectPath itself is normalized to the resolved tsconfig.json path.
    private readonly string _projectInputPath;
    private readonly Action<CompilerOptions>? _applyCommandLine;
    private int _activeLeases;
    private bool _disposeRequested;
    private int _disposed;

    private ProjectSnapshot(
        string projectPath,
        string projectDirectory,
        CompilerProject project,
        FileOverlay overlay,
        IFileSystem effectiveFileSystem,
        SnapshotFileSystem baseFileSystem,
        IReadOnlyList<string> modulePaths,
        IReadOnlyDictionary<string, ProjectSnapshotFile> files,
        string projectInputPath,
        SnapshotObservation observation,
        long generation,
        ProjectSnapshotCaptureMode captureMode,
        Action<CompilerOptions>? applyCommandLine,
        bool graphOnlyCapture = false,
        bool requiresClosedWorldQuery = false)
    {
        ProjectPath = projectPath;
        ProjectDirectory = projectDirectory;
        _project = SnapshotProjectCloner.Clone(project);
        Overlay = overlay;
        _effectiveFileSystem = effectiveFileSystem;
        _baseFileSystem = baseFileSystem;
        ModulePaths = Array.AsReadOnly(modulePaths.ToArray());
        _files = files;
        _projectInputPath = projectInputPath;
        _applyCommandLine = applyCommandLine;
        _observation = observation;
        Generation = generation;
        _captureMode = captureMode;
        _graphOnlyCapture = graphOnlyCapture;
        _requiresClosedWorldQuery = requiresClosedWorldQuery;
    }

    public string ProjectPath { get; }

    public string ProjectDirectory { get; }

    public CompilerProject Project => SnapshotProjectCloner.Clone(_project);

    public FileOverlay Overlay { get; }

    public long Generation { get; }

    public ProjectSnapshotCaptureMode CaptureMode => _captureMode;

    public IReadOnlyList<string> ModulePaths { get; }

    public IReadOnlyDictionary<string, ProjectSnapshotFile> Files => _files;

    public IFileSystem FileSystem => _effectiveFileSystem;

    internal SnapshotObservation Observation => _observation;

    internal bool IsGraphOnlyCapture => _graphOnlyCapture;

    internal bool RequiresClosedWorldQuery => _requiresClosedWorldQuery;

    /// <summary>
    /// Projects a graph-only generation into a query-visible snapshot without re-reading disk or
    /// advancing its identity. The projection keeps the exact captured generation, overlay, file
    /// table and closed-world observation so a late query cannot observe a newer disk version; any
    /// check-time read outside those observations is rejected rather than answered from disk.
    /// </summary>
    internal ProjectSnapshot CreateQuerySnapshot()
    {
        using var operationLease = RetainForOperation();
        if (!_graphOnlyCapture)
        {
            throw new InvalidOperationException(
                "Only a graph-only generation needs a query snapshot projection.");
        }

        if (!_observation.IsComplete || _baseFileSystem.NotCapturedQueryCount != 0)
        {
            throw new InvalidOperationException(
                "Graph-only snapshot observations are incomplete and cannot be projected for queries.");
        }

        return new ProjectSnapshot(
            ProjectPath,
            ProjectDirectory,
            _project,
            Overlay,
            _effectiveFileSystem,
            _baseFileSystem,
            ModulePaths,
            _files,
            _projectInputPath,
            _observation,
            Generation,
            _captureMode,
            applyCommandLine: _applyCommandLine,
            graphOnlyCapture: false,
            requiresClosedWorldQuery: true);
    }

    internal SnapshotDiffResult ComputeDiff(ProjectSnapshot previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return SnapshotDiff.Compute(previous._observation, _observation);
    }

    internal SnapshotDiffResult ComputeDiff(SnapshotObservation previous) =>
        SnapshotDiff.Compute(previous, _observation);

    /// <summary>
    /// True once disposal has completed. If leases are active, <see cref="Dispose"/> only marks
    /// disposal as requested and finalization waits until the last lease is released.
    /// </summary>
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

    public int ActiveLeaseCount
    {
        get
        {
            lock (_lifecycleGate)
            {
                return _activeLeases;
            }
        }
    }

    public SnapshotFileSystemDiagnostics FileSystemDiagnostics => _baseFileSystem.GetDiagnostics();

    internal long NotCapturedQueryCount => _baseFileSystem.NotCapturedQueryCount;

    internal int FileSystemLayerCount => _baseFileSystem.LayerCount;

    public ProjectSnapshotDiagnostics GetDiagnostics()
    {
        lock (_lifecycleGate)
        {
            return new ProjectSnapshotDiagnostics(
                Generation,
                _disposeRequested,
                _disposed != 0,
                _activeLeases,
                ModulePaths.Count,
                _files.Count,
                _baseFileSystem.GetDiagnostics());
        }
    }

    /// <summary>
    /// Acquire a lease that prevents disposal from completing until the returned lease is
    /// disposed. New leases are rejected once disposal has been requested.
    /// </summary>
    public ProjectSnapshotLease AcquireLease()
    {
        lock (_lifecycleGate)
        {
            if (_disposed != 0 || _disposeRequested)
            {
                throw new ObjectDisposedException(nameof(ProjectSnapshot));
            }

            _activeLeases++;
            return new ProjectSnapshotLease(this);
        }
    }

    public static ProjectSnapshot Create(string projectPath, FileOverlay? overlay = null)
        => CreateAsync(projectPath, overlay, CancellationToken.None).GetAwaiter().GetResult();

    public static Task<ProjectSnapshot> CreateAsync(
        string projectPath,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default)
        => CreateAsync(projectPath, overlay, cancellationToken, applyCommandLine: null);

    internal static Task<ProjectSnapshot> CreateAsync(
        string projectPath,
        FileOverlay? overlay,
        CancellationToken cancellationToken,
        Action<CompilerOptions>? applyCommandLine)
    {
        var fullPath = Path.GetFullPath(projectPath);
        var effectiveOverlay = overlay ?? FileOverlay.Empty;
        var expectedConfig = Path.Combine(fullPath, "tsconfig.json");
        var baseDirectory = Directory.Exists(fullPath) ||
            effectiveOverlay.Resolve(fullPath).ContainsKey(expectedConfig)
            ? fullPath
            : Path.GetDirectoryName(fullPath) ?? Environment.CurrentDirectory;
        return Task.Run(
            () => CreateCapturedCore(
                fullPath,
                baseDirectory,
                effectiveOverlay,
                generation: 0,
                cancellationToken,
                ProjectSnapshotCaptureMode.FullEmitInputs,
                checkpointObserver: null,
                applyCommandLine: applyCommandLine).Snapshot,
            cancellationToken);
    }

    /// <summary>
    /// Create a diagnostics-only snapshot and return the single check result evaluated while its
    /// closed-world inputs were captured. Emit compilation is rejected for the returned snapshot.
    /// </summary>
    public static ProjectSnapshotCompilation CreateForDiagnostics(
        string projectPath,
        FileOverlay? overlay = null)
        => CreateForDiagnosticsAsync(projectPath, overlay, CancellationToken.None).GetAwaiter().GetResult();

    public static Task<ProjectSnapshotCompilation> CreateForDiagnosticsAsync(
        string projectPath,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default)
        => CreateForDiagnosticsAsync(
            projectPath,
            overlay,
            cancellationToken,
            checkpointObserver: null);

    internal static Task<ProjectSnapshotCompilation> CreateForDiagnosticsAsync(
        string projectPath,
        FileOverlay? overlay,
        CancellationToken cancellationToken,
        Action<CompilationCheckpoint>? checkpointObserver,
        Action<CompilerOptions>? applyCommandLine = null,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
    {
        var fullPath = Path.GetFullPath(projectPath);
        var effectiveOverlay = overlay ?? FileOverlay.Empty;
        var expectedConfig = Path.Combine(fullPath, "tsconfig.json");
        var baseDirectory = Directory.Exists(fullPath) ||
            effectiveOverlay.Resolve(fullPath).ContainsKey(expectedConfig)
            ? fullPath
            : Path.GetDirectoryName(fullPath) ?? Environment.CurrentDirectory;
        return Task.Run(
            () => CreateCapturedCore(
                fullPath,
                baseDirectory,
                effectiveOverlay,
                generation: 0,
                cancellationToken,
                ProjectSnapshotCaptureMode.DiagnosticsOnly,
                checkpointObserver,
                applyCommandLine,
                shouldCaptureQueryIndexForSyntaxErrors).ToCompilation(),
            cancellationToken);
    }

    /// <summary>
    /// Derive a new snapshot from the same immutable captured base and a replacement overlay
    /// (null or empty means the untouched captured base). This snapshot is not modified.
    /// </summary>
    public ProjectSnapshot Update(FileOverlay? overlay = null) => Update(overlay, CancellationToken.None);

    /// <summary>
    /// Derive a new snapshot while recording any additional physical reads needed by the new
    /// overlay into a new immutable layer above the previous captured base.
    /// </summary>
    public ProjectSnapshot Update(FileOverlay? overlay, CancellationToken cancellationToken)
        => UpdateCore(overlay, cancellationToken, _captureMode).Snapshot;

    /// <summary>
    /// Derive a diagnostics-only snapshot and return the check result evaluated during capture.
    /// The base snapshot is not modified and the result is not retained by the new snapshot.
    /// </summary>
    public ProjectSnapshotCompilation UpdateForDiagnostics(FileOverlay? overlay = null)
        => UpdateForDiagnostics(overlay, CancellationToken.None);

    public ProjectSnapshotCompilation UpdateForDiagnostics(
        FileOverlay? overlay,
        CancellationToken cancellationToken)
        => UpdateForDiagnostics(overlay, cancellationToken, checkpointObserver: null);

    internal ProjectSnapshotCompilation UpdateForDiagnostics(
        FileOverlay? overlay,
        CancellationToken cancellationToken,
        Action<CompilationCheckpoint>? checkpointObserver,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
        => UpdateCore(
            overlay,
            cancellationToken,
            ProjectSnapshotCaptureMode.DiagnosticsOnly,
            checkpointObserver,
            shouldCaptureQueryIndexForSyntaxErrors).ToCompilation();

    /// <summary>
    /// Capture the next module graph for the semantic incremental session. The default keeps
    /// the prior captured base for overlay-only updates; <paramref name="refreshFromDisk"/>
    /// bypasses that cache so physical config, file creation/deletion and content changes are
    /// observed from disk before planning.
    /// </summary>
    internal IncrementalGraphCapture UpdateForIncrementalGraph(
        FileOverlay? overlay,
        CancellationToken cancellationToken,
        bool refreshFromDisk = false)
    {
        using var operationLease = RetainForOperation();
        cancellationToken.ThrowIfCancellationRequested();
        return CaptureIncrementalGraph(
            _projectInputPath,
            ProjectDirectory,
            overlay ?? FileOverlay.Empty,
            refreshFromDisk ? null : _baseFileSystem,
            Generation + 1,
            cancellationToken,
            _observation,
            _applyCommandLine);
    }

    private CapturedSnapshot UpdateCore(
        FileOverlay? overlay,
        CancellationToken cancellationToken,
        ProjectSnapshotCaptureMode captureMode,
        Action<CompilationCheckpoint>? checkpointObserver = null,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
    {
        using var operationLease = RetainForOperation();
        cancellationToken.ThrowIfCancellationRequested();

        var nextOverlay = overlay ?? FileOverlay.Empty;
        return CaptureSnapshot(
            _projectInputPath,
            ProjectDirectory,
            nextOverlay,
            _baseFileSystem,
            Generation + 1,
            cancellationToken,
            captureMode,
            checkpointObserver,
            _applyCommandLine,
            shouldCaptureQueryIndexForSyntaxErrors);
    }

    public ProjectSnapshot WithOverlay(FileOverlay overlay) => Update(overlay);

    /// <summary>
    /// Re-read the project from disk into a fresh snapshot. Existing snapshots keep their
    /// captured content; this is the entry used by watch workflows after disk edits.
    /// </summary>
    public Task<ProjectSnapshot> RefreshAsync(FileOverlay? overlay = null, CancellationToken cancellationToken = default)
        => CompleteRefreshAsync(RefreshCapturedAsync(overlay, cancellationToken, _captureMode));

    /// <summary>
    /// Re-read the project from disk into a diagnostics-only snapshot and return the check result
    /// evaluated while capturing it. Existing snapshots keep their captured content.
    /// </summary>
    public ProjectSnapshotCompilation RefreshForDiagnostics(FileOverlay? overlay = null)
        => RefreshForDiagnosticsAsync(overlay, CancellationToken.None).GetAwaiter().GetResult();

    public async Task<ProjectSnapshotCompilation> RefreshForDiagnosticsAsync(
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default)
        => await RefreshForDiagnosticsAsync(
            overlay,
            cancellationToken,
            checkpointObserver: null).ConfigureAwait(false);

    internal async Task<ProjectSnapshotCompilation> RefreshForDiagnosticsAsync(
        FileOverlay? overlay,
        CancellationToken cancellationToken,
        Action<CompilationCheckpoint>? checkpointObserver,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
    {
        var captured = await RefreshCapturedAsync(
            overlay,
            cancellationToken,
            ProjectSnapshotCaptureMode.DiagnosticsOnly,
            checkpointObserver,
            shouldCaptureQueryIndexForSyntaxErrors).ConfigureAwait(false);
        return captured.ToCompilation();
    }

    private Task<CapturedSnapshot> RefreshCapturedAsync(
        FileOverlay? overlay,
        CancellationToken cancellationToken,
        ProjectSnapshotCaptureMode captureMode,
        Action<CompilationCheckpoint>? checkpointObserver = null,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
    {
        var operationLease = RetainForOperation();
        try
        {
            return Task.Run(
                () =>
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        return CreateCapturedCore(
                            _projectInputPath,
                            ProjectDirectory,
                            overlay ?? FileOverlay.Empty,
                            Generation + 1,
                            cancellationToken,
                            captureMode,
                            checkpointObserver,
                            _applyCommandLine,
                            shouldCaptureQueryIndexForSyntaxErrors);
                    }
                    finally
                    {
                        operationLease.Dispose();
                    }
                });
        }
        catch
        {
            operationLease.Dispose();
            throw;
        }
    }

    private static async Task<ProjectSnapshot> CompleteRefreshAsync(Task<CapturedSnapshot> refresh) =>
        (await refresh.ConfigureAwait(false)).Snapshot;

    public Task<CompilationResult> CompileAsync(bool emit = false, CancellationToken cancellationToken = default)
    {
        if (_graphOnlyCapture)
        {
            throw new InvalidOperationException(
                "Graph-only snapshots are internal semantic-session state and cannot be compiled directly.");
        }

        var operationLease = RetainForOperation();
        try
        {
            if (emit && _captureMode == ProjectSnapshotCaptureMode.DiagnosticsOnly)
            {
                throw new InvalidOperationException(
                    "Diagnostics-only snapshots capture check inputs only and cannot emit; create a default full snapshot instead.");
            }

            return Task.Run(
                () =>
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        using (CompilationFileSystem.Use(_effectiveFileSystem, cancellationToken))
                        {
                    var result = Compiler.CompileProject(SnapshotProjectCloner.Clone(_project), emit);
                            cancellationToken.ThrowIfCancellationRequested();
                            return result;
                        }
                    }
                    finally
                    {
                        operationLease.Dispose();
                    }
                });
        }
        catch
        {
            operationLease.Dispose();
            throw;
        }
    }

    public Task<CompilationResult> CompileSnapshotAsync(
        FileOverlay? overlay = null,
        bool emit = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (emit && _captureMode == ProjectSnapshotCaptureMode.DiagnosticsOnly)
        {
            using var operationLease = RetainForOperation();
            throw new InvalidOperationException(
                "Diagnostics-only snapshots capture check inputs only and cannot emit; create a default full snapshot instead.");
        }

        if (!emit && overlay is not null && _captureMode == ProjectSnapshotCaptureMode.DiagnosticsOnly)
        {
            var captured = UpdateCore(overlay, cancellationToken, ProjectSnapshotCaptureMode.DiagnosticsOnly);
            var compilation = captured.ToCompilation();
            captured.Snapshot.Dispose();
            return Task.FromResult(compilation.Result);
        }

        var target = overlay is null ? this : Update(overlay, cancellationToken);
        return target.CompileAsync(emit, cancellationToken);
    }

    public CompilationResult CompileSnapshot(FileOverlay? overlay = null, bool emit = false)
        => CompileSnapshotAsync(overlay, emit, CancellationToken.None).GetAwaiter().GetResult();

    public void Dispose()
    {
        lock (_lifecycleGate)
        {
            if (_disposed != 0 || _disposeRequested)
            {
                return;
            }

            _disposeRequested = true;
            if (_activeLeases == 0)
            {
                CompleteDisposeLocked();
            }
        }
    }

    private static CapturedSnapshot CreateCapturedCore(
        string projectInputPath,
        string baseDirectory,
        FileOverlay overlay,
        long generation,
        CancellationToken cancellationToken,
        ProjectSnapshotCaptureMode captureMode,
        Action<CompilationCheckpoint>? checkpointObserver = null,
        Action<CompilerOptions>? applyCommandLine = null,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
    {
        return CaptureSnapshot(
            projectInputPath,
            baseDirectory,
            overlay,
            capturedBase: null,
            generation,
            cancellationToken,
            captureMode,
            checkpointObserver,
            applyCommandLine,
            shouldCaptureQueryIndexForSyntaxErrors);
    }

    private static CapturedSnapshot CaptureSnapshot(
        string projectInputPath,
        string overlayBaseDirectory,
        FileOverlay overlay,
        SnapshotFileSystem? capturedBase,
        long generation,
        CancellationToken cancellationToken,
        ProjectSnapshotCaptureMode captureMode,
        Action<CompilationCheckpoint>? checkpointObserver = null,
        Action<CompilerOptions>? applyCommandLine = null,
        Func<bool>? shouldCaptureQueryIndexForSyntaxErrors = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resolved = overlay.Resolve(overlayBaseDirectory);
        var recording = new RecordingFileSystem(PhysicalFileSystem.Instance, capturedBase, cancellationToken);
        var overlayFileSystem = new OverlayFileSystem(recording, resolved);
        var observationFileSystem = new ObservationFileSystem(overlayFileSystem);
        var ambientCheckpointObserver = CompilationFileSystem.CurrentCheckpointObserver;
        using var fileSystemScope = checkpointObserver is null
            ? CompilationFileSystem.Use(observationFileSystem, cancellationToken)
            : CompilationFileSystem.Use(
                observationFileSystem,
                cancellationToken,
                ComposeCheckpointObservers(checkpointObserver, ambientCheckpointObserver));
        observationFileSystem.BeginConfigFileReads();
        var project = ProjectLoader.Load(projectInputPath, applyCommandLine);
        var configFiles = observationFileSystem.EndConfigFileReads();
        // Full snapshots preflight emit while recording so declaration-only and emit-only
        // file-system probes enter the snapshot; diagnostics-only snapshots stop at check.
        SnapshotModuleGraphObservation? observedGraph = null;
        IReadOnlyList<string>? referencedLibraries = null;
        var finalGraphCaptured = false;
        IReadOnlyList<string> modulePaths = [];
        SemanticQueryIndex? queryIndex = null;
        CompilationResult CompileCaptured(Func<bool>? shouldCaptureQueryIndex)
        {
            observedGraph = null;
            referencedLibraries = null;
            finalGraphCaptured = false;
            queryIndex = null;
            return Compiler.CompileProjectForSnapshot(
                project,
                captureEmitInputs: captureMode == ProjectSnapshotCaptureMode.FullEmitInputs,
                out modulePaths,
                graphObserver: (compiledGraph, libraries, referenceTypeEdges, parseErrorModuleCount) =>
                {
                    observedGraph = SnapshotObservationBuilder.CaptureGraph(
                        compiledGraph,
                        referenceTypeEdges,
                        parseErrorModuleCount);
                    referencedLibraries = libraries.ToArray();
                    finalGraphCaptured = true;
                },
                out queryIndex,
                shouldCaptureQueryIndexForSyntaxErrors: shouldCaptureQueryIndex);
        }

        CompilationResult preflight;
        try
        {
            preflight = CompileCaptured(shouldCaptureQueryIndexForSyntaxErrors);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch when (
            shouldCaptureQueryIndexForSyntaxErrors is not null &&
            !cancellationToken.IsCancellationRequested)
        {
            // Query recovery is additive preparation for syntax-error snapshots. If it fails,
            // preserve the diagnostics capture contract by retrying without query capture so
            // the same snapshot can still publish syntax diagnostics and construct analysis lazily.
            preflight = CompileCaptured(shouldCaptureQueryIndex: null);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var baseFileSystem = recording.CreateSnapshot(capturedBase);
        var effective = new OverlayFileSystem(baseFileSystem, resolved);
        var files = BuildFileTable(baseFileSystem, resolved);
        var fileObservations = files.Values
            .Select(static file => new SnapshotFileObservation(
                file.Path,
                file.Length,
                file.ContentVersion,
                file.IsOverlay))
            .ToArray();
        var incompleteReasons = observationFileSystem
            .GetIncompleteReasons(baseFileSystem.NotCapturedQueryCount)
            .ToList();
        var graphObservation = observedGraph ?? new SnapshotModuleGraphObservation([], []);
        if (!finalGraphCaptured || observedGraph is null)
        {
            incompleteReasons.Add("FinalModuleGraphNotCaptured");
        }

        var libraryObservation = SnapshotObservationBuilder.CaptureLibraries(
            referencedLibraries ?? [],
            preflight.LoadedLibraryFiles,
            graphObservation,
            fileObservations);
        var observation = SnapshotObservationBuilder.Capture(
            generation,
            project,
            fileObservations,
            observationFileSystem.GetQueries(),
            graphObservation,
            libraryObservation,
            configFiles,
            incompleteReasons);
        var configPath = string.IsNullOrEmpty(project.ConfigPath) ? projectInputPath : project.ConfigPath;
        var snapshot = new ProjectSnapshot(
            configPath,
            project.Directory,
            project,
            overlay,
            effective,
            baseFileSystem,
            modulePaths,
            files,
            projectInputPath,
            observation,
            generation,
            captureMode,
            applyCommandLine);
        return new CapturedSnapshot(
            snapshot,
            captureMode == ProjectSnapshotCaptureMode.DiagnosticsOnly ? preflight : null,
            queryIndex);
    }

    private static Action<CompilationCheckpoint> ComposeCheckpointObservers(
        Action<CompilationCheckpoint> checkpointObserver,
        Action<CompilationCheckpoint>? ambientObserver) =>
        ambientObserver is null || ReferenceEquals(ambientObserver, checkpointObserver)
            ? checkpointObserver
            : checkpoint =>
            {
                checkpointObserver(checkpoint);
                ambientObserver(checkpoint);
            };

    private static IncrementalGraphCapture CaptureIncrementalGraph(
        string projectInputPath,
        string overlayBaseDirectory,
        FileOverlay overlay,
        SnapshotFileSystem? capturedBase,
        long generation,
        CancellationToken cancellationToken,
        SnapshotObservation previousObservation,
        Action<CompilerOptions>? applyCommandLine = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resolved = overlay.Resolve(overlayBaseDirectory);
        var recording = new RecordingFileSystem(PhysicalFileSystem.Instance, capturedBase, cancellationToken);
        var overlayFileSystem = new OverlayFileSystem(recording, resolved);
        var observationFileSystem = new ObservationFileSystem(overlayFileSystem);
        using (CompilationFileSystem.Use(observationFileSystem, cancellationToken))
        {
            observationFileSystem.BeginConfigFileReads();
            var project = ProjectLoader.Load(projectInputPath, applyCommandLine);
            var configFiles = observationFileSystem.EndConfigFileReads();
            if (!IncrementalSemanticEligibility.TryCheckProject(
                    project,
                    out var projectEligibility,
                    allowPinnedGlobalTypes: true))
            {
                return IncrementalGraphCapture.Unsupported(projectEligibility);
            }

            var capturedProjectGraph = Compiler.CaptureProjectGraph(project);
            var graph = capturedProjectGraph.Graph;
            var referencedLibraries = capturedProjectGraph.ReferencedLibraries;
            var referenceTypeEdges = capturedProjectGraph.ReferenceTypeEdges;
            var parseErrorModuleCount = capturedProjectGraph.ParseErrorModuleCount;
            if (graph.Modules.Count == 0)
            {
                return IncrementalGraphCapture.Unsupported("empty-module-graph");
            }

            var hasSourceReferencedLibrary = graph.Modules.Any(static module =>
                !module.IsDeclarationFile &&
                ModuleGraph.GetReferencedLibraryDirectives(module).Count != 0);
            if (hasSourceReferencedLibrary)
            {
                return IncrementalGraphCapture.Unsupported("referenced-libraries");
            }

            if (previousObservation.Config.TypeDirectiveFiles.Count != 0)
            {
                observationFileSystem.ReplayMissingQueries(previousObservation.Queries);
            }

            var modulePaths = graph.Modules.Select(static module => module.FilePath).ToArray();
            var graphObservation = SnapshotObservationBuilder.CaptureGraph(
                graph,
                referenceTypeEdges,
                parseErrorModuleCount);
            var parsedModules = graph.Modules.Select(static module => new IncrementalParsedModule(
                module.FilePath,
                module.Source,
                module.Syntax,
                module.IsDeclarationFile,
                module.IsJsonFile)).ToArray();
            var baseFileSystem = recording.CreateSnapshot(capturedBase);
            var effective = new OverlayFileSystem(baseFileSystem, resolved);
            var files = BuildFileTable(baseFileSystem, resolved);
            var fileObservations = files.Values
                .Select(static file => new SnapshotFileObservation(
                    file.Path,
                    file.Length,
                    file.ContentVersion,
                    file.IsOverlay))
                .ToArray();
            var incompleteReasons = observationFileSystem
                .GetIncompleteReasons(baseFileSystem.NotCapturedQueryCount)
                .ToList();
            if (incompleteReasons.Count != 0)
            {
                return IncrementalGraphCapture.Unsupported(
                    "incomplete-graph-observation:" + string.Join(",", incompleteReasons));
            }

            var libraryObservation = SnapshotObservationBuilder.CaptureLibraries(
                referencedLibraries,
                previousObservation.Libraries.LoadedBundledLibraries,
                graphObservation,
                fileObservations);
            var observation = SnapshotObservationBuilder.Capture(
                generation,
                project,
                fileObservations,
                observationFileSystem.GetQueries(),
                graphObservation,
                libraryObservation,
                configFiles,
                incompleteReasons);
            var configPath = string.IsNullOrEmpty(project.ConfigPath) ? projectInputPath : project.ConfigPath;
            var snapshot = new ProjectSnapshot(
                configPath,
                project.Directory,
                project,
                overlay,
                effective,
                baseFileSystem,
                modulePaths,
                files,
                projectInputPath,
                observation,
                generation,
                ProjectSnapshotCaptureMode.DiagnosticsOnly,
                applyCommandLine,
                graphOnlyCapture: true);
            return IncrementalGraphCapture.Supported(snapshot, parsedModules, capturedProjectGraph);
        }
    }

    private readonly record struct CapturedSnapshot(
        ProjectSnapshot Snapshot,
        CompilationResult? DiagnosticsResult,
        SemanticQueryIndex? QueryIndex)
    {
        public ProjectSnapshotCompilation ToCompilation() =>
            new(
                Snapshot,
                DiagnosticsResult ?? throw new InvalidOperationException("Diagnostics-only capture did not produce a check result."),
                QueryIndex);
    }

    private static IReadOnlyDictionary<string, ProjectSnapshotFile> BuildFileTable(
        SnapshotFileSystem baseFileSystem,
        IReadOnlyDictionary<string, byte[]?> overlayEntries)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = new Dictionary<string, ProjectSnapshotFile>(comparer);
        foreach (var pair in baseFileSystem.EnumerateCapturedFiles())
        {
            if (overlayEntries.TryGetValue(pair.Key, out var overlaid) && overlaid is null)
            {
                continue;
            }

            var bytes = overlaid ?? pair.Value;
            files[pair.Key] = new ProjectSnapshotFile(pair.Key, bytes.LongLength, ComputeVersion(bytes), overlaid is not null);
        }

        foreach (var pair in overlayEntries)
        {
            if (pair.Value is null || files.ContainsKey(pair.Key))
            {
                continue;
            }

            files[pair.Key] = new ProjectSnapshotFile(pair.Key, pair.Value.LongLength, ComputeVersion(pair.Value), IsOverlay: true);
        }

        return new ReadOnlyDictionary<string, ProjectSnapshotFile>(files);
    }

    private static string ComputeVersion(byte[] bytes) =>
        "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private ProjectSnapshotLease RetainForOperation()
    {
        lock (_lifecycleGate)
        {
            if (_disposed != 0)
            {
                throw new ObjectDisposedException(nameof(ProjectSnapshot));
            }

            _activeLeases++;
            return new ProjectSnapshotLease(this);
        }
    }

    internal void ReleaseLease()
    {
        lock (_lifecycleGate)
        {
            if (_activeLeases <= 0)
            {
                return;
            }

            _activeLeases--;
            if (_activeLeases == 0 && _disposeRequested)
            {
                CompleteDisposeLocked();
            }
        }
    }

    private void CompleteDisposeLocked()
    {
        if (_disposed == 0)
        {
            Volatile.Write(ref _disposed, 1);
        }
    }
}

internal sealed class RecordingFileSystem : IFileSystem
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly object _gate = new();
    private readonly IFileSystem _fallback;
    private readonly SnapshotFileSystem? _capturedBase;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<string, bool> _fileExists = new(PathComparer);
    private readonly Dictionary<string, bool> _directoryExists = new(PathComparer);
    private readonly Dictionary<string, byte[]> _files = new(PathComparer);
    private readonly Dictionary<string, string[]> _enumeratedFiles = new(PathComparer);
    private readonly Dictionary<string, string[]> _enumeratedDirectories = new(PathComparer);

    public RecordingFileSystem(
        IFileSystem fallback,
        SnapshotFileSystem? capturedBase = null,
        CancellationToken cancellationToken = default)
    {
        _fallback = fallback ?? throw new ArgumentNullException(nameof(fallback));
        _capturedBase = capturedBase;
        _cancellationToken = cancellationToken;
    }

    public bool FileExists(string path)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var key = Path.GetFullPath(path);
        lock (_gate)
        {
            if (_files.ContainsKey(key))
            {
                return true;
            }

            if (_fileExists.TryGetValue(key, out var exists))
            {
                return exists;
            }

            if (_capturedBase?.TryGetCapturedFileExists(key, out exists) == true)
            {
                return exists;
            }

            exists = _fallback.FileExists(key);
            _cancellationToken.ThrowIfCancellationRequested();
            _fileExists[key] = exists;
            return exists;
        }
    }

    public bool DirectoryExists(string path)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        lock (_gate)
        {
            if (_directoryExists.TryGetValue(key, out var exists))
            {
                return exists;
            }

            if (_capturedBase?.TryGetCapturedDirectoryExists(key, out exists) == true)
            {
                return exists;
            }

            exists = _fallback.DirectoryExists(key);
            _cancellationToken.ThrowIfCancellationRequested();
            _directoryExists[key] = exists;
            return exists;
        }
    }

    public byte[] ReadAllBytes(string path)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var key = Path.GetFullPath(path);
        lock (_gate)
        {
            if (_files.TryGetValue(key, out var cached))
            {
                return (byte[])cached.Clone();
            }

            if (_fileExists.TryGetValue(key, out var exists) && !exists)
            {
                throw MissingFile(key);
            }

            if (_capturedBase?.TryGetCapturedFileBytes(key, out var baseBytes, out var baseMissing) == true)
            {
                if (baseMissing)
                {
                    _fileExists[key] = false;
                    throw MissingFile(key);
                }

                return (byte[])baseBytes!.Clone();
            }

            try
            {
                var bytes = _fallback.ReadAllBytes(key);
                _cancellationToken.ThrowIfCancellationRequested();
                _files[key] = bytes.ToArray();
                _fileExists[key] = true;
                return bytes;
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                _fileExists[key] = false;
                throw;
            }
        }
    }

    public IEnumerable<string> EnumerateFiles(string directory)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        lock (_gate)
        {
            if (_enumeratedFiles.TryGetValue(key, out var cached))
            {
                return (string[])cached.Clone();
            }

            if (_directoryExists.TryGetValue(key, out var exists) && !exists)
            {
                throw MissingDirectory(key);
            }

            if (_capturedBase?.TryGetCapturedFileEnumeration(key, out var baseFiles, out var baseMissing) == true)
            {
                if (baseMissing)
                {
                    _directoryExists[key] = false;
                    throw MissingDirectory(key);
                }

                return (string[])baseFiles!.Clone();
            }

            try
            {
                var result = _fallback.EnumerateFiles(key).Select(Path.GetFullPath).ToArray();
                _cancellationToken.ThrowIfCancellationRequested();
                _enumeratedFiles[key] = result;
                _directoryExists[key] = true;
                return (string[])result.Clone();
            }
            catch (DirectoryNotFoundException)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                _directoryExists[key] = false;
                throw;
            }
        }
    }

    public IEnumerable<string> EnumerateDirectories(string directory)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        lock (_gate)
        {
            if (_enumeratedDirectories.TryGetValue(key, out var cached))
            {
                return (string[])cached.Clone();
            }

            if (_directoryExists.TryGetValue(key, out var exists) && !exists)
            {
                throw MissingDirectory(key);
            }

            if (_capturedBase?.TryGetCapturedDirectoryEnumeration(key, out var baseDirectories, out var baseMissing) == true)
            {
                if (baseMissing)
                {
                    _directoryExists[key] = false;
                    throw MissingDirectory(key);
                }

                return (string[])baseDirectories!.Clone();
            }

            try
            {
                var result = _fallback.EnumerateDirectories(key).Select(Path.GetFullPath).ToArray();
                _cancellationToken.ThrowIfCancellationRequested();
                _enumeratedDirectories[key] = result;
                _directoryExists[key] = true;
                return (string[])result.Clone();
            }
            catch (DirectoryNotFoundException)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                _directoryExists[key] = false;
                throw;
            }
        }
    }

    public SnapshotFileSystem CreateSnapshot(SnapshotFileSystem? previous = null)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_files.Count == 0 &&
                _fileExists.Count == 0 &&
                _directoryExists.Count == 0 &&
                _enumeratedFiles.Count == 0 &&
                _enumeratedDirectories.Count == 0)
            {
                return SnapshotFileSystem.CreateEmptyView(previous);
            }

            return new SnapshotFileSystem(
                _files,
                _fileExists,
                _directoryExists,
                _enumeratedFiles,
                _enumeratedDirectories,
                previous);
        }
    }

    private static FileNotFoundException MissingFile(string path) =>
        new($"The file was not present in the captured snapshot: '{path}'.", path);

    private static DirectoryNotFoundException MissingDirectory(string path) =>
        new($"The directory was not present in the captured snapshot: '{path}'.");
}

/// <summary>
/// Immutable replay of all file queries observed while building a snapshot. Layers are resolved
/// in order: this layer's recorded observations, the previous captured snapshot, and finally the
/// physical file system. Physical fallback is tracked explicitly as a not-captured query so
/// callers can detect inputs that escaped snapshot capture.
/// </summary>
public sealed class SnapshotFileSystem : IFileSystem
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly IReadOnlyDictionary<string, byte[]> EmptyFiles =
        new ReadOnlyDictionary<string, byte[]>(new Dictionary<string, byte[]>(PathComparer));
    private static readonly IReadOnlyDictionary<string, bool> EmptyFileExists =
        new ReadOnlyDictionary<string, bool>(new Dictionary<string, bool>(PathComparer));
    private static readonly IReadOnlyDictionary<string, bool> EmptyDirectoryExists =
        new ReadOnlyDictionary<string, bool>(new Dictionary<string, bool>(PathComparer));
    private static readonly IReadOnlyDictionary<string, string[]> EmptyEnumeratedFiles =
        new ReadOnlyDictionary<string, string[]>(new Dictionary<string, string[]>(PathComparer));
    private static readonly IReadOnlyDictionary<string, string[]> EmptyEnumeratedDirectories =
        new ReadOnlyDictionary<string, string[]>(new Dictionary<string, string[]>(PathComparer));
    private static readonly IReadOnlyList<SnapshotFileSystemQuery> EmptyNotCapturedQueries =
        Array.AsReadOnly(Array.Empty<SnapshotFileSystemQuery>());
    private readonly SnapshotFileSystem? _previous;
    private readonly IReadOnlyDictionary<string, byte[]> _files;
    private readonly IReadOnlyDictionary<string, bool> _fileExists;
    private readonly IReadOnlyDictionary<string, bool> _directoryExists;
    private readonly IReadOnlyDictionary<string, string[]> _enumeratedFiles;
    private readonly IReadOnlyDictionary<string, string[]> _enumeratedDirectories;
    private readonly bool _hasCapturedObservations;
    private readonly int _capturedFileCount;
    private readonly int _capturedFileExistsCount;
    private readonly int _capturedDirectoryExistsCount;
    private readonly int _capturedFileEnumerationCount;
    private readonly int _capturedDirectoryEnumerationCount;
    private ConcurrentDictionary<string, SnapshotFileSystemQuery>? _notCapturedQueries;
    private long _notCapturedQueryCount;

    internal SnapshotFileSystem(
        Dictionary<string, byte[]> files,
        Dictionary<string, bool> fileExists,
        Dictionary<string, bool> directoryExists,
        Dictionary<string, string[]> enumeratedFiles,
        Dictionary<string, string[]> enumeratedDirectories,
        SnapshotFileSystem? previous = null)
    {
        _previous = previous?.CapturedDataHead;
        _files = new ReadOnlyDictionary<string, byte[]>(
            files.ToDictionary(static pair => pair.Key, static pair => pair.Value.ToArray(), PathComparer));
        _fileExists = new ReadOnlyDictionary<string, bool>(new Dictionary<string, bool>(fileExists, PathComparer));
        _directoryExists = new ReadOnlyDictionary<string, bool>(new Dictionary<string, bool>(directoryExists, PathComparer));
        _enumeratedFiles = new ReadOnlyDictionary<string, string[]>(
            enumeratedFiles.ToDictionary(
                static pair => pair.Key,
                static pair => (string[])pair.Value.Clone(),
                PathComparer));
        _enumeratedDirectories = new ReadOnlyDictionary<string, string[]>(
            enumeratedDirectories.ToDictionary(
                static pair => pair.Key,
                static pair => (string[])pair.Value.Clone(),
                PathComparer));
        _hasCapturedObservations = _files.Count != 0 ||
            _fileExists.Count != 0 ||
            _directoryExists.Count != 0 ||
            _enumeratedFiles.Count != 0 ||
            _enumeratedDirectories.Count != 0;
        _capturedFileCount = (_previous?._capturedFileCount ?? 0) +
            CountNewFileKeys(_files, _previous);
        _capturedFileExistsCount = (_previous?._capturedFileExistsCount ?? 0) +
            CountNewFileExistsKeys(_fileExists, _previous);
        _capturedDirectoryExistsCount = (_previous?._capturedDirectoryExistsCount ?? 0) +
            CountNewDirectoryExistsKeys(_directoryExists, _previous);
        _capturedFileEnumerationCount = (_previous?._capturedFileEnumerationCount ?? 0) +
            CountNewEnumeratedFileKeys(_enumeratedFiles, _previous);
        _capturedDirectoryEnumerationCount = (_previous?._capturedDirectoryEnumerationCount ?? 0) +
            CountNewEnumeratedDirectoryKeys(_enumeratedDirectories, _previous);
    }

    private SnapshotFileSystem(SnapshotFileSystem? capturedDataHead)
    {
        _previous = capturedDataHead;
        _files = EmptyFiles;
        _fileExists = EmptyFileExists;
        _directoryExists = EmptyDirectoryExists;
        _enumeratedFiles = EmptyEnumeratedFiles;
        _enumeratedDirectories = EmptyEnumeratedDirectories;
        _hasCapturedObservations = false;
        _capturedFileCount = capturedDataHead?._capturedFileCount ?? 0;
        _capturedFileExistsCount = capturedDataHead?._capturedFileExistsCount ?? 0;
        _capturedDirectoryExistsCount = capturedDataHead?._capturedDirectoryExistsCount ?? 0;
        _capturedFileEnumerationCount = capturedDataHead?._capturedFileEnumerationCount ?? 0;
        _capturedDirectoryEnumerationCount = capturedDataHead?._capturedDirectoryEnumerationCount ?? 0;
    }

    internal static SnapshotFileSystem CreateEmptyView(SnapshotFileSystem? previous) =>
        new(previous?.CapturedDataHead);

    private SnapshotFileSystem? CapturedDataHead => _hasCapturedObservations ? this : _previous;

    internal int LayerCount
    {
        get
        {
            var count = 0;
            for (var layer = this; layer is not null; layer = layer._previous)
            {
                count++;
            }
            return count;
        }
    }

    private static int CountNewFileKeys(
        IReadOnlyDictionary<string, byte[]> current,
        SnapshotFileSystem? previous)
    {
        var added = 0;
        foreach (var key in current.Keys)
        {
            var known = false;
            for (var layer = previous; layer is not null; layer = layer._previous)
            {
                if (layer._files.ContainsKey(key))
                {
                    known = true;
                    break;
                }
            }

            if (!known)
            {
                added++;
            }
        }

        return added;
    }

    private static int CountNewFileExistsKeys(
        IReadOnlyDictionary<string, bool> current,
        SnapshotFileSystem? previous)
    {
        var added = 0;
        foreach (var key in current.Keys)
        {
            var known = false;
            for (var layer = previous; layer is not null; layer = layer._previous)
            {
                if (layer._fileExists.ContainsKey(key))
                {
                    known = true;
                    break;
                }
            }

            if (!known)
            {
                added++;
            }
        }

        return added;
    }

    private static int CountNewDirectoryExistsKeys(
        IReadOnlyDictionary<string, bool> current,
        SnapshotFileSystem? previous)
    {
        var added = 0;
        foreach (var key in current.Keys)
        {
            var known = false;
            for (var layer = previous; layer is not null; layer = layer._previous)
            {
                if (layer._directoryExists.ContainsKey(key))
                {
                    known = true;
                    break;
                }
            }

            if (!known)
            {
                added++;
            }
        }

        return added;
    }

    private static int CountNewEnumeratedFileKeys(
        IReadOnlyDictionary<string, string[]> current,
        SnapshotFileSystem? previous)
    {
        var added = 0;
        foreach (var key in current.Keys)
        {
            var known = false;
            for (var layer = previous; layer is not null; layer = layer._previous)
            {
                if (layer._enumeratedFiles.ContainsKey(key))
                {
                    known = true;
                    break;
                }
            }

            if (!known)
            {
                added++;
            }
        }

        return added;
    }

    private static int CountNewEnumeratedDirectoryKeys(
        IReadOnlyDictionary<string, string[]> current,
        SnapshotFileSystem? previous)
    {
        var added = 0;
        foreach (var key in current.Keys)
        {
            var known = false;
            for (var layer = previous; layer is not null; layer = layer._previous)
            {
                if (layer._enumeratedDirectories.ContainsKey(key))
                {
                    known = true;
                    break;
                }
            }

            if (!known)
            {
                added++;
            }
        }

        return added;
    }

    public int CapturedFileCount => _capturedFileCount;

    internal long NotCapturedQueryCount => Interlocked.Read(ref _notCapturedQueryCount);

    public SnapshotFileSystemDiagnostics GetDiagnostics()
    {
        var notCapturedQueries = Volatile.Read(ref _notCapturedQueries);
        var orderedQueries = EmptyNotCapturedQueries;
        if (notCapturedQueries is not null && !notCapturedQueries.IsEmpty)
        {
            orderedQueries = Array.AsReadOnly(notCapturedQueries.Values
                .OrderBy(static query => query.Operation, StringComparer.Ordinal)
                .ThenBy(static query => query.Path, StringComparer.Ordinal)
                .ToArray());
        }

        return new SnapshotFileSystemDiagnostics(
            _capturedFileCount,
            _capturedFileExistsCount,
            _capturedDirectoryExistsCount,
            _capturedFileEnumerationCount,
            _capturedDirectoryEnumerationCount,
            NotCapturedQueryCount,
            orderedQueries);
    }

    internal IEnumerable<KeyValuePair<string, byte[]>> EnumerateCapturedFiles()
    {
        if (_previous is not null)
        {
            foreach (var pair in _previous.EnumerateCapturedFiles())
            {
                yield return pair;
            }
        }

        foreach (var pair in _files)
        {
            yield return pair;
        }
    }

    internal bool TryGetCapturedFileExists(string key, out bool exists)
    {
        if (_files.ContainsKey(key))
        {
            exists = true;
            return true;
        }

        if (_fileExists.TryGetValue(key, out exists))
        {
            return true;
        }

        return _previous?.TryGetCapturedFileExists(key, out exists) == true;
    }

    internal bool TryGetCapturedDirectoryExists(string key, out bool exists)
    {
        if (_directoryExists.TryGetValue(key, out exists))
        {
            return true;
        }

        return _previous?.TryGetCapturedDirectoryExists(key, out exists) == true;
    }

    internal bool TryGetCapturedFileBytes(string key, out byte[]? bytes, out bool knownMissing)
    {
        if (_files.TryGetValue(key, out bytes))
        {
            knownMissing = false;
            return true;
        }

        if (_fileExists.TryGetValue(key, out var exists) && !exists)
        {
            bytes = null;
            knownMissing = true;
            return true;
        }

        if (_previous is not null)
        {
            return _previous.TryGetCapturedFileBytes(key, out bytes, out knownMissing);
        }

        bytes = null;
        knownMissing = false;
        return false;
    }

    internal bool TryGetCapturedFileEnumeration(string key, out string[]? files, out bool knownMissing)
    {
        if (_enumeratedFiles.TryGetValue(key, out files))
        {
            knownMissing = false;
            return true;
        }

        if (_directoryExists.TryGetValue(key, out var exists) && !exists)
        {
            files = null;
            knownMissing = true;
            return true;
        }

        if (_previous is not null)
        {
            return _previous.TryGetCapturedFileEnumeration(key, out files, out knownMissing);
        }

        files = null;
        knownMissing = false;
        return false;
    }

    internal bool TryGetCapturedDirectoryEnumeration(string key, out string[]? directories, out bool knownMissing)
    {
        if (_enumeratedDirectories.TryGetValue(key, out directories))
        {
            knownMissing = false;
            return true;
        }

        if (_directoryExists.TryGetValue(key, out var exists) && !exists)
        {
            directories = null;
            knownMissing = true;
            return true;
        }

        if (_previous is not null)
        {
            return _previous.TryGetCapturedDirectoryEnumeration(key, out directories, out knownMissing);
        }

        directories = null;
        knownMissing = false;
        return false;
    }

    public bool FileExists(string path)
    {
        var key = Path.GetFullPath(path);
        if (TryGetCapturedFileExists(key, out var exists))
        {
            return exists;
        }

        RecordNotCaptured(nameof(FileExists), key);
        return false;
    }

    public bool DirectoryExists(string path)
    {
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (TryGetCapturedDirectoryExists(key, out var exists))
        {
            return exists;
        }

        RecordNotCaptured(nameof(DirectoryExists), key);
        return false;
    }

    public byte[] ReadAllBytes(string path)
    {
        var key = Path.GetFullPath(path);
        if (TryGetCapturedFileBytes(key, out var bytes, out var knownMissing))
        {
            if (knownMissing)
            {
                throw new FileNotFoundException($"The file was not present in the captured snapshot: '{key}'.", key);
            }

            return (byte[])bytes!.Clone();
        }

        RecordNotCaptured(nameof(ReadAllBytes), key);
        throw new FileNotFoundException($"The file was not present in the captured snapshot: '{key}'.", key);
    }

    public IEnumerable<string> EnumerateFiles(string directory)
    {
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (TryGetCapturedFileEnumeration(key, out var files, out var knownMissing))
        {
            if (knownMissing)
            {
                throw new DirectoryNotFoundException($"The directory was not present in the captured snapshot: '{key}'.");
            }

            return (string[])files!.Clone();
        }

        RecordNotCaptured(nameof(EnumerateFiles), key);
        throw new DirectoryNotFoundException($"The directory was not present in the captured snapshot: '{key}'.");
    }

    public IEnumerable<string> EnumerateDirectories(string directory)
    {
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (TryGetCapturedDirectoryEnumeration(key, out var directories, out var knownMissing))
        {
            if (knownMissing)
            {
                throw new DirectoryNotFoundException($"The directory was not present in the captured snapshot: '{key}'.");
            }

            return (string[])directories!.Clone();
        }

        RecordNotCaptured(nameof(EnumerateDirectories), key);
        throw new DirectoryNotFoundException($"The directory was not present in the captured snapshot: '{key}'.");
    }

    private void RecordNotCaptured(string operation, string path)
    {
        Interlocked.Increment(ref _notCapturedQueryCount);
        var notCapturedQueries = Volatile.Read(ref _notCapturedQueries);
        if (notCapturedQueries is null)
        {
            var created = new ConcurrentDictionary<string, SnapshotFileSystemQuery>(StringComparer.Ordinal);
            notCapturedQueries = Interlocked.CompareExchange(
                ref _notCapturedQueries,
                created,
                comparand: null) ?? created;
        }
        notCapturedQueries.TryAdd(
            operation + "\0" + path,
            new SnapshotFileSystemQuery(operation, path));
    }
}
