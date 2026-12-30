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

internal sealed class ProjectSession
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly SemaphoreSlim _compileGate;
    private readonly Action<ProjectSession, CompileRequest, CompilationResult, ProjectSnapshot> _onCompiled;
    private readonly Action<ProjectSession, CompileRequest, Exception> _onFailed;
    private readonly Action<string> _log;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private readonly SemaphoreSlim _analysisGate = new(1, 1);
    private readonly SyntaxReuseSession _syntaxReuse;
    private readonly Task _worker;
    private CancellationTokenSource? _currentCts;
    private ProjectSnapshot? _snapshot;
    private ProjectAnalysis? _analysis;
    private CompileRequest? _pending;
    private long _latestSequence;
    private long _publishedSequence = -1;
    private long _failedSequence = -1;
    private long _analysisSequence = -1;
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
        Action<string> log)
    {
        ProjectPath = Path.GetFullPath(projectPath);
        _compileGate = compileGate ?? throw new ArgumentNullException(nameof(compileGate));
        _onCompiled = onCompiled ?? throw new ArgumentNullException(nameof(onCompiled));
        _onFailed = onFailed ?? throw new ArgumentNullException(nameof(onFailed));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _syntaxReuse = new SyntaxReuseSession();
        try
        {
            _worker = Task.Run(ProcessLoopAsync);
        }
        catch
        {
            _syntaxReuse.Dispose();
            throw;
        }
    }

    public string ProjectPath { get; }

    // Accessed only by the stdio message loop while the session is active.
    public HashSet<string> OpenPaths { get; } = new(PathComparer);

    // Accessed only by this session's compilation worker.
    public HashSet<string> PublishedDiagnosticPaths { get; set; } = new(PathComparer);

    public Task Completion => _worker;

    internal SourceSyntaxCacheStats SyntaxReuseStats => _syntaxReuse.Cache.Stats;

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

    public async Task<ProjectAnalysisLease?> AcquireAnalysisAsync(
        long minimumSequence,
        CancellationToken cancellationToken)
    {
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

                if (_snapshot is null || _publishedSequence < minimumSequence)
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
                    candidateSnapshot = _snapshot;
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

                if (_snapshot is null ||
                    _publishedSequence < minimumSequence ||
                    !ReferenceEquals(_snapshot, candidateSnapshot) ||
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
                            ReferenceEquals(_snapshot, candidateSnapshot))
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
                        if (ReferenceEquals(_snapshot, candidateSnapshot) &&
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
        lock (_gate)
        {
            if (_stopping)
            {
                throw new InvalidOperationException($"Project session '{ProjectPath}' is stopping.");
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
            lock (_gate)
            {
                var snapshot = _snapshot;
                var analysis = _analysis;
                _snapshot = null;
                _analysis = null;
                _stopping = true;
                _analysisSequence = -1;
                SignalPublicationLocked();
                try
                {
                    snapshot?.Dispose();
                    analysis?.Dispose();
                }
                finally
                {
                    _syntaxReuse.Dispose();
                }
            }
        }
    }

    private async Task ProcessRequestAsync(CompileRequest request, CancellationTokenSource cts)
    {
        ProjectSnapshot? newSnapshot = null;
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
                ProjectSnapshotCompilation compilation;
                if (existingSnapshot is null || forceCreate)
                {
                    compilation = await _syntaxReuse.CreateForDiagnosticsAsync(
                        ProjectPath,
                        request.Overlay,
                        cts.Token).ConfigureAwait(false);
                }
                else if (refreshFromDisk)
                {
                    compilation = await _syntaxReuse.RefreshForDiagnosticsAsync(
                        existingSnapshot,
                        request.Overlay,
                        cts.Token).ConfigureAwait(false);
                }
                else
                {
                    compilation = _syntaxReuse.UpdateForDiagnostics(
                        existingSnapshot,
                        request.Overlay,
                        cts.Token);
                }

                newSnapshot = compilation.Snapshot;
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

                    _onCompiled(this, effectiveRequest, compilation.Result, newSnapshot);
                    var previous = _snapshot;
                    var previousAnalysis = _analysis;
                    _snapshot = newSnapshot;
                    _analysis = null;
                    _analysisSequence = -1;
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

                    SignalPublicationLocked();
                    retained = true;
                    previous?.Dispose();
                    previousAnalysis?.Dispose();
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
                        SignalPublicationLocked();
                    }
                }
            }
        }
        finally
        {
            if (!retained)
            {
                newSnapshot?.Dispose();
            }
        }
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
}
