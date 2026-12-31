using TypeScriptCS.Compilation;
using TypeScriptCS.Session;

namespace TypeScriptCS.Lsp;

internal sealed record OpenDocumentSnapshot(string FilePath, string Uri, int Version);

internal sealed record CompileRequest(
    long Sequence,
    FileOverlay Overlay,
    bool ForceCreate,
    IReadOnlyDictionary<string, OpenDocumentSnapshot> OpenDocuments,
    IReadOnlyDictionary<string, string> KnownUris,
    IReadOnlyCollection<string> AffectedPaths,
    bool RetireAfterCompile,
    bool RefreshFromDisk);

internal sealed class ProjectCompilationOutcome
{
    internal ProjectCompilationOutcome(CompilationResult result, ProjectSnapshot snapshot)
    {
        FullResult = result ?? throw new ArgumentNullException(nameof(result));
        RetainedSnapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        Snapshot = snapshot;
    }

    internal ProjectCompilationOutcome(
        SemanticIncrementalGeneration generation,
        ProjectSnapshot querySnapshot,
        bool ownsQuerySnapshot,
        bool recoveredFromIncrementalFailure,
        ProjectAnalysis? preparedAnalysis = null)
    {
        IncrementalGeneration = generation ?? throw new ArgumentNullException(nameof(generation));
        RetainedSnapshot = generation.Snapshot;
        Snapshot = querySnapshot ?? throw new ArgumentNullException(nameof(querySnapshot));
        OwnsQuerySnapshot = ownsQuerySnapshot;
        RecoveredFromIncrementalFailure = recoveredFromIncrementalFailure;
        PreparedAnalysis = preparedAnalysis;
    }

    internal CompilationResult? FullResult { get; }

    internal SemanticIncrementalGeneration? IncrementalGeneration { get; }

    internal SemanticIncrementalCompilationResult? IncrementalResult => IncrementalGeneration?.Result;

    internal SemanticIncrementalStats? IncrementalStats => IncrementalResult?.Stats;

    internal ProjectSnapshot RetainedSnapshot { get; }

    // Never graph-only: queries and diagnostics consume this exact query-visible generation.
    internal ProjectSnapshot Snapshot { get; }

    internal bool OwnsQuerySnapshot { get; }

    internal bool RecoveredFromIncrementalFailure { get; }

    internal ProjectAnalysis? PreparedAnalysis { get; private set; }

    internal CompilationResult RequireFullResult() =>
        FullResult ?? throw new InvalidOperationException("Incremental outcomes do not expose a full CompilationResult.");

    internal ProjectAnalysis? TakePreparedAnalysis()
    {
        var analysis = PreparedAnalysis;
        PreparedAnalysis = null;
        return analysis;
    }

    internal void DisposeUnpublished()
    {
        PreparedAnalysis?.Dispose();
        PreparedAnalysis = null;
        if (OwnsQuerySnapshot && !ReferenceEquals(Snapshot, RetainedSnapshot))
        {
            Snapshot.Dispose();
        }

        RetainedSnapshot.Dispose();
    }
}

internal sealed class ProjectSession
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly SemaphoreSlim _compileGate;
    private readonly Action<ProjectSession, CompileRequest, ProjectCompilationOutcome> _onCompiled;
    private readonly Action<ProjectSession, CompileRequest, Exception> _onFailed;
    private readonly Action<ProjectSession> _onExited;
    private readonly Action<string> _log;
    private readonly Action<CompilationCheckpoint>? _incrementalCheckpointObserver;
    private readonly bool _enableExperimentalLocalReuse;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private readonly SemaphoreSlim _analysisGate = new(1, 1);
    private readonly SyntaxReuseSession? _syntaxReuse;
    private readonly SemanticIncrementalSession? _incrementalSession;
    private readonly Task _worker;
    private CancellationTokenSource? _currentCts;
    private ProjectSnapshot? _snapshot;
    private ProjectSnapshot? _querySnapshot;
    private SemanticIncrementalGeneration? _incrementalGeneration;
    private SemanticIncrementalStats? _incrementalStats;
    private ProjectAnalysis? _analysis;
    private CompileRequest? _pending;
    private long _latestSequence;
    private long _publishedSequence = -1;
    private long _failedSequence = -1;
    private long _analysisSequence = -1;
    private long _queryDemandSequence = -1;
    private long _incrementalFailureRecoveryCount;
    private TaskCompletionSource<bool> _publicationSignal = CreatePublicationSignal();
    private bool _stopping;
    // Disk freshness requested by didOpen/didClose remains a session obligation until a fresh
    // compilation is published. A later didChange may replace the pending request's overlay and
    // metadata, but must not downgrade that request back to the captured-base update path.
    private bool _forceCreateRequired;
    private bool _refreshFromDiskRequired;
    // Closed/changed paths must remain publishable even when a later request cancels the compile
    // that first reported them. Keep them until a successful publication includes every path.
    private readonly HashSet<string> _unpublishedAffectedPaths = new(PathComparer);

    public ProjectSession(
        string projectPath,
        SemaphoreSlim compileGate,
        Action<ProjectSession, CompileRequest, CompilationResult, ProjectSnapshot> onCompiled,
        Action<ProjectSession, CompileRequest, Exception> onFailed,
        Action<string> log,
        Action<ProjectSession>? onExited = null)
        : this(
            projectPath,
            compileGate,
            WrapFullCallback(onCompiled),
            onFailed,
            log,
            incrementalDiagnostics: false,
            onExited: onExited)
    {
    }

    internal ProjectSession(
        string projectPath,
        SemaphoreSlim compileGate,
        Action<ProjectSession, CompileRequest, ProjectCompilationOutcome> onCompiled,
        Action<ProjectSession, CompileRequest, Exception> onFailed,
        Action<string> log,
        bool incrementalDiagnostics,
        Action<CompilationCheckpoint>? incrementalCheckpointObserver = null,
        bool enableExperimentalLocalReuse = false,
        Action<ProjectSession>? onExited = null)
    {
        ProjectPath = Path.GetFullPath(projectPath);
        _compileGate = compileGate ?? throw new ArgumentNullException(nameof(compileGate));
        _onCompiled = onCompiled ?? throw new ArgumentNullException(nameof(onCompiled));
        _onFailed = onFailed ?? throw new ArgumentNullException(nameof(onFailed));
        _onExited = onExited ?? IgnoreSessionExit;
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _incrementalCheckpointObserver = incrementalCheckpointObserver;
        _enableExperimentalLocalReuse = enableExperimentalLocalReuse;
        var useSemanticIncremental = incrementalDiagnostics || enableExperimentalLocalReuse;
        _syntaxReuse = useSemanticIncremental ? null : new SyntaxReuseSession();
        _incrementalSession = useSemanticIncremental
            ? new SemanticIncrementalSession(enableExperimentalLocalReuse: enableExperimentalLocalReuse)
            : null;
        try
        {
            _worker = Task.Run(ProcessLoopAsync);
        }
        catch
        {
            _syntaxReuse?.Dispose();
            _incrementalSession?.Dispose();
            throw;
        }
    }

    public string ProjectPath { get; }

    // Accessed only by the stdio message loop while the session is active.
    public HashSet<string> OpenPaths { get; } = new(PathComparer);

    // Client URIs for paths opened in this session remain available while the session lives.
    internal HashSet<string> KnownPaths { get; } = new(PathComparer);

    // Accessed only by this session's compilation worker.
    public HashSet<string> PublishedDiagnosticPaths { get; set; } = new(PathComparer);

    public Task Completion => _worker;

    internal SourceSyntaxCacheStats SyntaxReuseStats =>
        _incrementalSession?.SyntaxCacheStats ?? _syntaxReuse!.Cache.Stats;

    internal SemanticIncrementalStats? IncrementalStats
    {
        get
        {
            lock (_gate)
            {
                return _incrementalStats;
            }
        }
    }

    internal long IncrementalFailureRecoveryCount
    {
        get
        {
            lock (_gate)
            {
                return _incrementalFailureRecoveryCount;
            }
        }
    }

    internal bool IsKnownInputPath(string filePath, bool allowBeforeFirstSnapshot = false)
    {
        var fullPath = Path.GetFullPath(filePath);
        lock (_gate)
        {
            var snapshot = _snapshot;
            if (snapshot is null)
            {
                return allowBeforeFirstSnapshot;
            }

            if (PathComparer.Equals(snapshot.ProjectPath, fullPath) ||
                snapshot.Files.ContainsKey(fullPath))
            {
                return true;
            }

            foreach (var modulePath in snapshot.ModulePaths)
            {
                if (PathComparer.Equals(modulePath, fullPath))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public long LatestSequence
    {
        get
        {
            lock (_gate)
            {
                return _latestSequence;
            }
        }
    }

    public bool IsStopping
    {
        get
        {
            lock (_gate)
            {
                return _stopping;
            }
        }
    }

    public async Task<ProjectAnalysisLease?> AcquireAnalysisAsync(
        long minimumSequence,
        CancellationToken cancellationToken)
    {
        RequestQueryAnalysis(minimumSequence);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task? waitForPublication = null;
            ProjectSnapshot? candidateSnapshot = null;
            long candidateSequence = -1;

            lock (_gate)
            {
                if (_stopping)
                {
                    return null;
                }

                if (_querySnapshot is null || _publishedSequence < minimumSequence)
                {
                    if (_failedSequence >= minimumSequence)
                    {
                        return null;
                    }

                    waitForPublication = _publicationSignal.Task;
                }
                else if (_analysis is not null && _analysisSequence == _publishedSequence)
                {
                    return _analysis.AcquireLease();
                }
                else
                {
                    candidateSnapshot = _querySnapshot;
                    candidateSequence = _publishedSequence;
                }
            }

            if (waitForPublication is not null)
            {
                await waitForPublication.WaitAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            ProjectSnapshotLease candidateSnapshotLease;
            lock (_gate)
            {
                if (_stopping)
                {
                    return null;
                }

                if (_querySnapshot is null ||
                    _publishedSequence < minimumSequence ||
                    !ReferenceEquals(_querySnapshot, candidateSnapshot) ||
                    _publishedSequence != candidateSequence)
                {
                    continue;
                }

                if (_analysis is not null && _analysisSequence == _publishedSequence)
                {
                    return _analysis.AcquireLease();
                }

                candidateSnapshotLease = candidateSnapshot.AcquireLease();
            }

            try
            {
                await _analysisGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    lock (_gate)
                    {
                        if (_stopping)
                        {
                            return null;
                        }

                        if (_analysis is not null &&
                            _analysisSequence == candidateSequence &&
                            ReferenceEquals(_querySnapshot, candidateSnapshot))
                        {
                            return _analysis.AcquireLease();
                        }
                    }

                    await _compileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    ProjectAnalysis created;
                    try
                    {
                        created = await ProjectAnalysis.CreateAsync(candidateSnapshot, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    finally
                    {
                        _compileGate.Release();
                    }

                    lock (_gate)
                    {
                        if (_stopping)
                        {
                            created.Dispose();
                            return null;
                        }

                        var requestLease = created.AcquireLease();
                        if (ReferenceEquals(_querySnapshot, candidateSnapshot) &&
                            _publishedSequence == candidateSequence &&
                            _analysis is null)
                        {
                            _analysis = created;
                            _analysisSequence = candidateSequence;
                        }
                        else
                        {
                            // The request edge still pins this exact generation; the session no
                            // longer owns it because a newer snapshot (or an existing cached
                            // analysis) superseded it while it was being built.
                            created.Dispose();
                        }

                        return requestLease;
                    }
                }
                finally
                {
                    _analysisGate.Release();
                }
            }
            finally
            {
                candidateSnapshotLease.Dispose();
            }
        }
    }

    public void RequestCompile(
        FileOverlay overlay,
        bool forceCreate,
        IReadOnlyDictionary<string, OpenDocumentSnapshot> openDocuments,
        IReadOnlyDictionary<string, string> knownUris,
        IReadOnlyCollection<string> affectedPaths,
        bool retireAfterCompile,
        bool refreshFromDisk = false)
    {
        if (!TryRequestCompile(
                overlay,
                forceCreate,
                openDocuments,
                knownUris,
                affectedPaths,
                retireAfterCompile,
                refreshFromDisk))
        {
            throw new InvalidOperationException($"Project session '{ProjectPath}' is stopping.");
        }
    }

    internal bool TryRequestCompile(
        FileOverlay overlay,
        bool forceCreate,
        IReadOnlyDictionary<string, OpenDocumentSnapshot> openDocuments,
        IReadOnlyDictionary<string, string> knownUris,
        IReadOnlyCollection<string> affectedPaths,
        bool retireAfterCompile,
        bool refreshFromDisk = false)
    {
        lock (_gate)
        {
            if (_stopping)
            {
                return false;
            }

            var sequence = ++_latestSequence;
            _forceCreateRequired |= forceCreate;
            _refreshFromDiskRequired |= refreshFromDisk;
            foreach (var affectedPath in affectedPaths)
            {
                _unpublishedAffectedPaths.Add(affectedPath);
            }

            _pending = new CompileRequest(
                sequence,
                overlay,
                forceCreate,
                openDocuments,
                knownUris,
                affectedPaths,
                retireAfterCompile,
                refreshFromDisk);
            CancelCurrentNoThrow();
            _wake.Release();
            return true;
        }
    }

    /// <summary>
    /// Records that a real query request is waiting for the specified compilation sequence.
    /// Syntax-error query recovery may be folded into that capture only when this demand is
    /// observed before the compiler binds modules; diagnostics-only and Watch/observer sessions
    /// never call this path.
    /// </summary>
    internal void RequestQueryAnalysis(long sequence)
    {
        if (!_enableExperimentalLocalReuse)
        {
            return;
        }

        lock (_gate)
        {
            if (!_stopping && sequence > _queryDemandSequence)
            {
                _queryDemandSequence = sequence;
            }
        }
    }

    private bool ShouldCaptureQueryAnalysis(long sequence)
    {
        lock (_gate)
        {
            return !_stopping &&
                   _enableExperimentalLocalReuse &&
                   _queryDemandSequence == sequence;
        }
    }

    public void CancelPending()
    {
        lock (_gate)
        {
            _latestSequence++;
            _pending = null;
            CancelCurrentNoThrow();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_stopping)
            {
                return;
            }

            _stopping = true;
            _latestSequence++;
            _pending = null;
            CancelCurrentNoThrow();
            SignalPublicationLocked();
            _wake.Release();
        }
    }

    public string[] StopAndGetPublishedPaths()
    {
        Stop();
        lock (_gate)
        {
            return PublishedDiagnosticPaths.ToArray();
        }
    }

    private async Task ProcessLoopAsync()
    {
        try
        {
            while (true)
            {
                await _wake.WaitAsync().ConfigureAwait(false);
                while (true)
                {
                    CompileRequest? request;
                    CancellationTokenSource cts;
                    lock (_gate)
                    {
                        if (_pending is null)
                        {
                            if (_stopping)
                            {
                                return;
                            }

                            break;
                        }

                        request = _pending;
                        _pending = null;
                        cts = new CancellationTokenSource();
                        _currentCts = cts;
                    }

                    try
                    {
                        await ProcessRequestAsync(request, cts).ConfigureAwait(false);
                    }
                    finally
                    {
                        lock (_gate)
                        {
                            if (ReferenceEquals(_currentCts, cts))
                            {
                                _currentCts = null;
                            }
                        }

                        cts.Dispose();
                    }
                }
            }
        }
        finally
        {
            try
            {
                lock (_gate)
                {
                    var snapshot = _snapshot;
                    var querySnapshot = _querySnapshot;
                    var analysis = _analysis;
                    _snapshot = null;
                    _querySnapshot = null;
                    _incrementalGeneration = null;
                    _analysis = null;
                    _stopping = true;
                    _analysisSequence = -1;
                    SignalPublicationLocked();
                    try
                    {
                        analysis?.Dispose();
                        snapshot?.Dispose();
                        if (querySnapshot is not null && !ReferenceEquals(querySnapshot, snapshot))
                        {
                            querySnapshot.Dispose();
                        }
                    }
                    finally
                    {
                        _incrementalSession?.Dispose();
                        _syntaxReuse?.Dispose();
                    }
                }
            }
            finally
            {
                try
                {
                    _onExited(this);
                }
                catch (Exception exception)
                {
                    _log($"Session exit callback failed: {exception.Message}");
                }
            }
        }
    }

    private async Task ProcessRequestAsync(CompileRequest request, CancellationTokenSource cts)
    {
        ProjectCompilationOutcome? outcome = null;
        var retained = false;
        var effectiveRequest = request;
        try
        {
            if (!IsCurrent(request, cts))
            {
                return;
            }

            await _compileGate.WaitAsync(cts.Token).ConfigureAwait(false);
            try
            {
                cts.Token.ThrowIfCancellationRequested();
                if (!IsCurrent(request, cts))
                {
                    return;
                }

                ProjectSnapshot? existingSnapshot;
                bool forceCreate;
                bool refreshFromDisk;
                string[] affectedPaths;
                lock (_gate)
                {
                    if (!IsCurrentLocked(request, cts))
                    {
                        return;
                    }

                    existingSnapshot = _snapshot;
                    forceCreate = request.ForceCreate || _forceCreateRequired;
                    refreshFromDisk = request.RefreshFromDisk || _refreshFromDiskRequired;
                    affectedPaths = _unpublishedAffectedPaths.ToArray();
                }

                effectiveRequest = request with { AffectedPaths = affectedPaths };
                outcome = _incrementalSession is null
                    ? await CreateDefaultOutcomeAsync(
                        request,
                        existingSnapshot,
                        forceCreate,
                        refreshFromDisk,
                        cts.Token).ConfigureAwait(false)
                    : await CreateIncrementalOutcomeAsync(
                        request,
                        forceCreate,
                        refreshFromDisk,
                        cts.Token).ConfigureAwait(false);
                cts.Token.ThrowIfCancellationRequested();
                if (!IsCurrent(request, cts))
                {
                    return;
                }

                lock (_gate)
                {
                    if (!IsCurrentLocked(request, cts))
                    {
                        return;
                    }

                    if (outcome.IncrementalGeneration is { } incrementalGeneration)
                    {
                        _log(IncrementalDiagnosticsTelemetry.Format(
                            incrementalGeneration,
                            outcome.RecoveredFromIncrementalFailure,
                            _enableExperimentalLocalReuse));
                    }

                    var retainedSnapshot = outcome.RetainedSnapshot;
                    var querySnapshot = outcome.Snapshot;
                    _onCompiled(this, effectiveRequest, outcome);
                    var previousSnapshot = _snapshot;
                    var previousQuerySnapshot = _querySnapshot;
                    var previousAnalysis = _analysis;
                    _snapshot = retainedSnapshot;
                    _querySnapshot = querySnapshot;
                    _incrementalGeneration = outcome.IncrementalGeneration;
                    _incrementalStats = outcome.IncrementalStats;
                    if (outcome.RecoveredFromIncrementalFailure)
                    {
                        _incrementalFailureRecoveryCount++;
                    }

                    var preparedAnalysis = outcome.TakePreparedAnalysis();
                    _analysis = preparedAnalysis;
                    _analysisSequence = preparedAnalysis is null ? -1 : request.Sequence;
                    _publishedSequence = request.Sequence;
                    _failedSequence = -1;
                    if (existingSnapshot is null || forceCreate || refreshFromDisk)
                    {
                        _forceCreateRequired = false;
                        _refreshFromDiskRequired = false;
                    }

                    foreach (var affectedPath in effectiveRequest.AffectedPaths)
                    {
                        _unpublishedAffectedPaths.Remove(affectedPath);
                    }

                    if (request.RetireAfterCompile)
                    {
                        _stopping = true;
                    }

                    SignalPublicationLocked();
                    retained = true;
                    previousAnalysis?.Dispose();
                    previousSnapshot?.Dispose();
                    if (previousQuerySnapshot is not null &&
                        !ReferenceEquals(previousQuerySnapshot, previousSnapshot))
                    {
                        previousQuerySnapshot.Dispose();
                    }
                }
            }
            finally
            {
                _compileGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // A newer edit, close, or shutdown superseded this request.
        }
        catch (Exception exception)
        {
            if (IsCurrent(request, cts))
            {
                _log($"Compilation failed for '{ProjectPath}': {exception}");
                lock (_gate)
                {
                    if (IsCurrentLocked(request, cts))
                    {
                        try
                        {
                            _onFailed(this, effectiveRequest, exception);
                        }
                        catch (Exception callbackException)
                        {
                            _log($"Failed to publish compilation failure: {callbackException}");
                        }

                        _failedSequence = request.Sequence;
                        if (request.RetireAfterCompile)
                        {
                            _stopping = true;
                        }

                        SignalPublicationLocked();
                    }
                }
            }
        }
        finally
        {
            if (!retained)
            {
                outcome?.DisposeUnpublished();
            }
        }
    }

    private async Task<ProjectCompilationOutcome> CreateDefaultOutcomeAsync(
        CompileRequest request,
        ProjectSnapshot? existingSnapshot,
        bool forceCreate,
        bool refreshFromDisk,
        CancellationToken cancellationToken)
    {
        var syntaxReuse = _syntaxReuse!;
        ProjectSnapshotCompilation compilation;
        if (existingSnapshot is null || forceCreate)
        {
            compilation = await syntaxReuse.CreateForDiagnosticsAsync(
                ProjectPath,
                request.Overlay,
                cancellationToken).ConfigureAwait(false);
        }
        else if (refreshFromDisk)
        {
            compilation = await syntaxReuse.RefreshForDiagnosticsAsync(
                existingSnapshot,
                request.Overlay,
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            compilation = syntaxReuse.UpdateForDiagnostics(
                existingSnapshot,
                request.Overlay,
                cancellationToken);
        }

        return new ProjectCompilationOutcome(compilation.Result, compilation.Snapshot);
    }

    private async Task<ProjectCompilationOutcome> CreateIncrementalOutcomeAsync(
        CompileRequest request,
        bool forceCreate,
        bool refreshFromDisk,
        CancellationToken cancellationToken)
    {
        var session = _incrementalSession!;
        SemanticIncrementalGeneration generation;
        var recoveredFromFailure = false;
        if (_incrementalGeneration is null || forceCreate)
        {
            generation = await session.CreateForDiagnosticsAsync(
                ProjectPath,
                request.Overlay,
                cancellationToken,
                shouldCaptureQueryIndexForSyntaxErrors: () => ShouldCaptureQueryAnalysis(request.Sequence))
                .ConfigureAwait(false);
        }
        else
        {
            try
            {
                generation = await session.UpdateForDiagnosticsAsync(
                    _incrementalGeneration,
                    request.Overlay,
                    cancellationToken,
                    checkpointObserver: _incrementalCheckpointObserver,
                    refreshFromDisk: refreshFromDisk,
                    shouldCaptureQueryIndexForSyntaxErrors: () => ShouldCaptureQueryAnalysis(request.Sequence))
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                _log($"Incremental diagnostics update failed for '{ProjectPath}'; retrying with a full baseline: {exception.Message}");
                recoveredFromFailure = true;
                generation = await session.CreateForDiagnosticsAsync(
                    ProjectPath,
                    request.Overlay,
                    cancellationToken,
                    shouldCaptureQueryIndexForSyntaxErrors: () => ShouldCaptureQueryAnalysis(request.Sequence))
                    .ConfigureAwait(false);
            }
        }

        try
        {
            var querySnapshot = generation.Snapshot.IsGraphOnlyCapture
                ? generation.Snapshot.CreateQuerySnapshot()
                : generation.Snapshot;
            var preparedAnalysis = CreatePreparedAnalysisIfAvailable(generation, querySnapshot);
            return new ProjectCompilationOutcome(
                generation,
                querySnapshot,
                ownsQuerySnapshot: !ReferenceEquals(generation.Snapshot, querySnapshot),
                recoveredFromFailure,
                preparedAnalysis);
        }
        catch (Exception exception) when (
            exception is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            generation.Snapshot.Dispose();
            _log($"Incremental query snapshot projection failed for '{ProjectPath}'; retrying with a full baseline: {exception.Message}");
            recoveredFromFailure = true;
            generation = await session.CreateForDiagnosticsAsync(
                ProjectPath,
                request.Overlay,
                cancellationToken,
                shouldCaptureQueryIndexForSyntaxErrors: () => ShouldCaptureQueryAnalysis(request.Sequence))
                .ConfigureAwait(false);
            return new ProjectCompilationOutcome(
                generation,
                generation.Snapshot,
                ownsQuerySnapshot: false,
                recoveredFromFailure,
                CreatePreparedAnalysisIfAvailable(generation, generation.Snapshot));
        }
    }

    private static ProjectAnalysis? CreatePreparedAnalysisIfAvailable(
        SemanticIncrementalGeneration generation,
        ProjectSnapshot querySnapshot)
    {
        if (generation.QueryIndex is not { } queryIndex || querySnapshot.IsGraphOnlyCapture)
        {
            return null;
        }

        return ProjectAnalysis.CreatePrepared(querySnapshot, generation.Result, queryIndex);
    }

    private static Action<ProjectSession, CompileRequest, ProjectCompilationOutcome> WrapFullCallback(
        Action<ProjectSession, CompileRequest, CompilationResult, ProjectSnapshot> onCompiled)
    {
        ArgumentNullException.ThrowIfNull(onCompiled);
        return (session, request, outcome) =>
            onCompiled(session, request, outcome.RequireFullResult(), outcome.Snapshot);
    }

    private bool IsCurrent(CompileRequest request, CancellationTokenSource cts)
    {
        lock (_gate)
        {
            return IsCurrentLocked(request, cts);
        }
    }

    private bool IsCurrentLocked(CompileRequest request, CancellationTokenSource cts) =>
        !_stopping && request.Sequence == _latestSequence && !cts.IsCancellationRequested;

    private void CancelCurrentNoThrow()
    {
        if (_currentCts is null)
        {
            return;
        }

        try
        {
            _currentCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (AggregateException exception)
        {
            _log($"Cancellation callback failed: {exception.Message}");
        }
    }

    private void SignalPublicationLocked()
    {
        var signal = _publicationSignal;
        _publicationSignal = CreatePublicationSignal();
        signal.TrySetResult(true);
    }

    private static TaskCompletionSource<bool> CreatePublicationSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static void IgnoreSessionExit(ProjectSession session)
    {
    }
}
