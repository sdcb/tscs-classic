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
    bool RetireAfterCompile);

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
    private readonly Task _worker;
    private CancellationTokenSource? _currentCts;
    private ProjectSnapshot? _snapshot;
    private CompileRequest? _pending;
    private long _latestSequence;
    private bool _stopping;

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
        _worker = Task.Run(ProcessLoopAsync);
    }

    public string ProjectPath { get; }

    // Accessed only by the stdio message loop while the session is active.
    public HashSet<string> OpenPaths { get; } = new(PathComparer);

    // Accessed only by this session's compilation worker.
    public HashSet<string> PublishedDiagnosticPaths { get; set; } = new(PathComparer);

    public Task Completion => _worker;

    public void RequestCompile(
        FileOverlay overlay,
        bool forceCreate,
        IReadOnlyDictionary<string, OpenDocumentSnapshot> openDocuments,
        IReadOnlyDictionary<string, string> knownUris,
        IReadOnlyCollection<string> affectedPaths,
        bool retireAfterCompile)
    {
        lock (_gate)
        {
            if (_stopping)
            {
                throw new InvalidOperationException($"Project session '{ProjectPath}' is stopping.");
            }

            var sequence = ++_latestSequence;
            _pending = new CompileRequest(sequence, overlay, forceCreate, openDocuments, knownUris, affectedPaths, retireAfterCompile);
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
                _snapshot = null;
                snapshot?.Dispose();
            }
        }
    }

    private async Task ProcessRequestAsync(CompileRequest request, CancellationTokenSource cts)
    {
        ProjectSnapshot? newSnapshot = null;
        var retained = false;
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

                newSnapshot = _snapshot is null || request.ForceCreate
                    ? await ProjectSnapshot.CreateAsync(ProjectPath, request.Overlay, cts.Token).ConfigureAwait(false)
                    : _snapshot.Update(request.Overlay, cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                if (!IsCurrent(request, cts))
                {
                    return;
                }

                var result = await newSnapshot.CompileAsync(emit: false, cts.Token).ConfigureAwait(false);
                cts.Token.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    if (!IsCurrentLocked(request, cts))
                    {
                        return;
                    }

                    _onCompiled(this, request, result, newSnapshot);
                    var previous = _snapshot;
                    _snapshot = newSnapshot;
                    retained = true;
                    previous?.Dispose();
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
                            _onFailed(this, request, exception);
                        }
                        catch (Exception callbackException)
                        {
                            _log($"Failed to publish compilation failure: {callbackException}");
                        }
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
}
