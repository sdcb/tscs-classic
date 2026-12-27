using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Semantic;

namespace TypeScriptCS.Session;

/// <summary>A UTF-16 line and code-unit character position, with zero-based coordinates.</summary>
public sealed record HoverRequest(string FilePath, int Line, int Character);

/// <summary>A half-open UTF-16 range in a source file.</summary>
public readonly record struct HoverRange(
    int StartLine,
    int StartCharacter,
    int EndLine,
    int EndCharacter);

/// <summary>Plain-text hover output copied out of one snapshot-bound analysis.</summary>
public sealed record HoverResult(HoverRange Range, string PlainText);

/// <summary>Read-only lifecycle and serialization diagnostics for a <see cref="ProjectAnalysis"/>.</summary>
public sealed record ProjectAnalysisDiagnostics(
    long Generation,
    bool IsDisposeRequested,
    bool IsDisposed,
    int ActiveLeaseCount,
    int ActiveQueryCount,
    int PeakConcurrentQueryCount,
    long CompletedQueryCount,
    int IndexedHoverCount);

/// <summary>
/// Immutable query view of one project snapshot. Creation performs one query-enabled full
/// compilation while holding a snapshot lease. All facts produced by that compilation belong
/// exclusively to this analysis generation; checker and symbol state are never shared with
/// another snapshot. Disposing the owner retires new leases, while request leases keep the
/// internal snapshot lease alive until the last request operation exits.
/// </summary>
public sealed class ProjectAnalysis : IDisposable
{
    private readonly object _lifecycleGate = new();
    private readonly SemaphoreSlim _queryGate = new(initialCount: 1, maxCount: 1);
    private readonly ProjectSnapshotLease _snapshotLease;
    private readonly CompilationResult _compilation;
    private readonly SemanticQueryIndex _index;
    private readonly IReadOnlyList<Diagnostic> _diagnostics;
    private int _activeLeases;
    private int _activeOperations;
    private int _activeQueries;
    private int _peakConcurrentQueries;
    private long _completedQueries;
    private bool _disposeRequested;
    private bool _snapshotLeaseReleased;

    private ProjectAnalysis(
        ProjectSnapshotLease snapshotLease,
        long generation,
        CompilationResult compilation,
        SemanticQueryIndex index)
    {
        _snapshotLease = snapshotLease;
        Generation = generation;
        _compilation = compilation;
        _diagnostics = Array.AsReadOnly(compilation.Diagnostics.ToArray());
        _index = index;
    }

    public long Generation { get; }

    public int FileCount => _compilation.Files.Count;

    /// <summary>Diagnostics copied from the single query-enabled compilation of this snapshot.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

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

    public bool IsDisposed
    {
        get
        {
            lock (_lifecycleGate)
            {
                return _snapshotLeaseReleased;
            }
        }
    }

    public static Task<ProjectAnalysis> CreateAsync(
        ProjectSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<ProjectAnalysis>(cancellationToken);
        }

        var snapshotLease = snapshot.AcquireLease();
        return CreateCoreAsync(snapshotLease, cancellationToken);
    }

    public ProjectAnalysisDiagnostics GetDiagnostics()
    {
        lock (_lifecycleGate)
        {
            return new ProjectAnalysisDiagnostics(
                Generation,
                _disposeRequested,
                _snapshotLeaseReleased,
                _activeLeases,
                _activeQueries,
                _peakConcurrentQueries,
                _completedQueries,
                _index.FactCount);
        }
    }

    /// <summary>
    /// Binds one request to this analysis generation. The returned lease must be disposed when
    /// the request finishes (including cancellation and failure).
    /// </summary>
    public ProjectAnalysisLease AcquireLease()
    {
        lock (_lifecycleGate)
        {
            if (_disposeRequested || _snapshotLeaseReleased)
            {
                throw new ObjectDisposedException(nameof(ProjectAnalysis));
            }

            _activeLeases++;
            return new ProjectAnalysisLease(this);
        }
    }

    /// <summary>
    /// Retires the owner. Active request leases (and an in-flight request operation) keep the
    /// internal snapshot lease alive; the last release disposes it exactly once.
    /// </summary>
    public void Dispose()
    {
        lock (_lifecycleGate)
        {
            if (_disposeRequested)
            {
                return;
            }

            _disposeRequested = true;
            ReleaseSnapshotLeaseIfSafeLocked();
        }
    }

    internal bool TryBeginLeaseOperation(ProjectAnalysisLease lease)
    {
        lock (_lifecycleGate)
        {
            if (_snapshotLeaseReleased || !ReferenceEquals(lease.OwnedAnalysis, this))
            {
                return false;
            }

            _activeOperations++;
            return true;
        }
    }

    internal async Task<HoverResult?> HoverForLeaseAsync(
        HoverRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await HoverSerializedAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_lifecycleGate)
            {
                _activeOperations--;
                ReleaseSnapshotLeaseIfSafeLocked();
            }
        }
    }

    internal void ReleaseLease()
    {
        lock (_lifecycleGate)
        {
            if (_activeLeases > 0)
            {
                _activeLeases--;
            }

            ReleaseSnapshotLeaseIfSafeLocked();
        }
    }

    private async Task<HoverResult?> HoverSerializedAsync(
        HoverRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var enteredGate = false;
        try
        {
            await _queryGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            enteredGate = true;
            cancellationToken.ThrowIfCancellationRequested();

            lock (_lifecycleGate)
            {
                _activeQueries++;
                if (_activeQueries > _peakConcurrentQueries)
                {
                    _peakConcurrentQueries = _activeQueries;
                }
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return _index.QueryHover(request, cancellationToken);
            }
            finally
            {
                lock (_lifecycleGate)
                {
                    _activeQueries--;
                    _completedQueries++;
                }
            }
        }
        finally
        {
            if (enteredGate)
            {
                _queryGate.Release();
            }
        }
    }

    private void ReleaseSnapshotLeaseIfSafeLocked()
    {
        if (_snapshotLeaseReleased ||
            !_disposeRequested ||
            _activeLeases != 0 ||
            _activeOperations != 0)
        {
            return;
        }

        _snapshotLeaseReleased = true;
        _snapshotLease.Dispose();
    }

    private static async Task<ProjectAnalysis> CreateCoreAsync(
        ProjectSnapshotLease snapshotLease,
        CancellationToken cancellationToken)
    {
        try
        {
            var (compilation, index, generation) = await Task.Run(
                () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var snapshot = snapshotLease.Snapshot;
                    using (CompilationFileSystem.Use(snapshot.FileSystem))
                    {
                        var recorder = new SemanticQueryRecorder();
                        var result = Compiler.CompileProject(
                            SnapshotProjectCloner.Clone(snapshot.Project),
                            emit: false,
                            writeEmit: false,
                            recorder);
                        // Observe cancellation at the compile boundary so an OCE can never
                        // escape from halfway through a lazy checker/type-graph mutation.
                        cancellationToken.ThrowIfCancellationRequested();
                        return (result, recorder.BuildIndex(), snapshot.Generation);
                    }
                }).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            return new ProjectAnalysis(snapshotLease, generation, compilation, index);
        }
        catch
        {
            snapshotLease.Dispose();
            throw;
        }
    }
}

/// <summary>
/// Request-scoped handle that keeps one <see cref="ProjectAnalysis"/> (and therefore its
/// snapshot lease) alive. Disposal is idempotent and may race with cancellation or owner
/// retirement.
/// </summary>
public sealed class ProjectAnalysisLease : IDisposable
{
    private ProjectAnalysis? _analysis;

    internal ProjectAnalysisLease(ProjectAnalysis analysis)
    {
        _analysis = analysis;
    }

    public ProjectAnalysis Analysis =>
        Volatile.Read(ref _analysis) ?? throw new ObjectDisposedException(nameof(ProjectAnalysisLease));

    public bool IsDisposed => Volatile.Read(ref _analysis) is null;

    internal ProjectAnalysis? OwnedAnalysis => Volatile.Read(ref _analysis);

    public Task<HoverResult?> HoverAsync(
        HoverRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var analysis = Volatile.Read(ref _analysis) ??
            throw new ObjectDisposedException(nameof(ProjectAnalysisLease));
        if (!analysis.TryBeginLeaseOperation(this))
        {
            throw new ObjectDisposedException(nameof(ProjectAnalysisLease));
        }

        return analysis.HoverForLeaseAsync(request, cancellationToken);
    }

    public void Dispose()
    {
        var analysis = Interlocked.Exchange(ref _analysis, null);
        analysis?.ReleaseLease();
    }
}
