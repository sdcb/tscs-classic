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

/// <summary>A zero-based UTF-16 position used by Core query requests.</summary>
public sealed record DefinitionRequest(string FilePath, int Line, int Character);

public sealed record TypeDefinitionRequest(string FilePath, int Line, int Character);

public sealed record ReferencesRequest(string FilePath, int Line, int Character, bool IncludeDeclaration = false);

public sealed record RenameRequest(string FilePath, int Line, int Character, string NewName);

public sealed record CompletionRequest(string FilePath, int Line, int Character);

/// <summary>A half-open UTF-16 range in a source file.</summary>
public readonly record struct QueryRange(
    int StartLine,
    int StartCharacter,
    int EndLine,
    int EndCharacter);

/// <summary>An immutable absolute file path and UTF-16 range.</summary>
public sealed record QueryLocation(string FilePath, QueryRange Range);

public enum QueryGapKind
{
    InvalidPosition,
    NoSymbol,
    DeclarationUnavailable,
    TypeDefinitionUnavailable,
    InvalidNewName,
    UnsupportedConstruct,
    LocalScopeUnsupported,
}

/// <summary>Explicit record of a construct or scope the minimal query index does not cover.</summary>
public sealed record QueryGap(QueryGapKind Kind, string Message);

public sealed record DefinitionResult(
    IReadOnlyList<QueryLocation> Locations,
    IReadOnlyList<QueryGap> Gaps);

public sealed record TypeDefinitionResult(
    IReadOnlyList<QueryLocation> Locations,
    IReadOnlyList<QueryGap> Gaps);

public sealed record ReferencesResult(
    IReadOnlyList<QueryLocation> Locations,
    IReadOnlyList<QueryGap> Gaps);

/// <summary>A workspace edit proposal in UTF-16 coordinates. Core never writes it to disk.</summary>
public sealed record RenameEdit(string FilePath, QueryRange Range, string NewText);

public sealed record RenameResult(
    IReadOnlyList<RenameEdit> Edits,
    IReadOnlyList<QueryGap> Gaps);

public enum CompletionItemKind
{
    Variable,
    Function,
    Parameter,
    Method,
    Property,
    Class,
    Interface,
    TypeAlias,
    Enum,
    Namespace,
    Constant,
    TypeParameter,
}

public sealed record CompletionItem(
    string Label,
    QueryRange Range,
    string NewText,
    CompletionItemKind Kind,
    string? Detail);

public sealed record CompletionResult(
    IReadOnlyList<CompletionItem> Items,
    IReadOnlyList<QueryGap> Gaps);

/// <summary>Read-only lifecycle and serialization diagnostics for a <see cref="ProjectAnalysis"/>.</summary>
public sealed record ProjectAnalysisDiagnostics(
    long Generation,
    bool IsDisposeRequested,
    bool IsDisposed,
    int ActiveLeaseCount,
    int ActiveQueryCount,
    int PeakConcurrentQueryCount,
    long CompletedQueryCount,
    int IndexedHoverCount,
    int IndexedSymbolCount,
    long GapCount);

/// <summary>
/// Immutable query view of one project snapshot. Creation normally performs one query-enabled
/// full compilation while holding a snapshot lease; a diagnostics capture that already built
/// a detached query index for the exact same snapshot may hand it over through
/// <see cref="CreatePrepared"/> without compiling a second time. All facts belong exclusively
/// to this analysis generation; checker and symbol state are never shared with another
/// snapshot. Disposing the owner retires new leases, while request leases keep the internal
/// snapshot lease alive until the last request operation exits.
/// </summary>
public sealed class ProjectAnalysis : IDisposable
{
    private readonly object _lifecycleGate = new();
    private readonly SemaphoreSlim _queryGate = new(initialCount: 1, maxCount: 1);
    private readonly ProjectSnapshotLease _snapshotLease;
    private readonly int _fileCount;
    private readonly SemanticQueryIndex _index;
    private readonly IReadOnlyList<Diagnostic> _diagnostics;
    private int _activeLeases;
    private int _activeOperations;
    private int _activeQueries;
    private int _peakConcurrentQueries;
    private long _completedQueries;
    private long _gapCount;
    private bool _disposeRequested;
    private bool _snapshotLeaseReleased;

    private ProjectAnalysis(
        ProjectSnapshotLease snapshotLease,
        long generation,
        int fileCount,
        IReadOnlyList<Diagnostic> diagnostics,
        SemanticQueryIndex index)
    {
        _snapshotLease = snapshotLease;
        Generation = generation;
        _fileCount = fileCount;
        _diagnostics = diagnostics;
        _index = index;
    }

    public long Generation { get; }

    public int FileCount => _fileCount;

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
        if (snapshot.IsGraphOnlyCapture)
        {
            throw new InvalidOperationException(
                "Graph-only snapshots cannot be analyzed directly; project a query snapshot from the same generation.");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<ProjectAnalysis>(cancellationToken);
        }

        var snapshotLease = snapshot.AcquireLease();
        return CreateCoreAsync(snapshotLease, cancellationToken);
    }

    internal static ProjectAnalysis CreatePrepared(
        ProjectSnapshot snapshot,
        SemanticIncrementalCompilationResult result,
        SemanticQueryIndex index)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(index);
        if (snapshot.IsGraphOnlyCapture)
        {
            throw new InvalidOperationException(
                "Graph-only snapshots cannot be analyzed directly; project a query snapshot from the same generation.");
        }

        var snapshotLease = snapshot.AcquireLease();
        return new ProjectAnalysis(
            snapshotLease,
            snapshot.Generation,
            result.Files.Count,
            result.FullDiagnostics,
            index);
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
                _index.HoverFactCount,
                _index.SymbolCount,
                _gapCount);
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
        return await RunLeaseOperationAsync(
            token => RunSerializedAsync(token2 => _index.QueryHover(request, token2), token),
            cancellationToken).ConfigureAwait(false);
    }

    internal async Task<DocumentSymbolResult> DocumentSymbolsForLeaseAsync(
        DocumentSymbolRequest request,
        CancellationToken cancellationToken)
    {
        return await RunLeaseOperationAsync(
            token => RunSerializedAsync(token2 => _index.QueryDocumentSymbols(request, token2), token),
            cancellationToken).ConfigureAwait(false);
    }

    internal async Task<DefinitionResult> DefinitionForLeaseAsync(
        DefinitionRequest request,
        CancellationToken cancellationToken)
    {
        return await RunLeaseOperationAsync(
            token => RunSerializedAsync(token2 => _index.QueryDefinition(request, token2), token),
            cancellationToken).ConfigureAwait(false);
    }

    internal async Task<TypeDefinitionResult> TypeDefinitionForLeaseAsync(
        TypeDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        return await RunLeaseOperationAsync(
            token => RunSerializedAsync(token2 => _index.QueryTypeDefinition(request, token2), token),
            cancellationToken).ConfigureAwait(false);
    }

    internal async Task<ReferencesResult> ReferencesForLeaseAsync(
        ReferencesRequest request,
        CancellationToken cancellationToken)
    {
        return await RunLeaseOperationAsync(
            token => RunSerializedAsync(token2 => _index.QueryReferences(request, token2), token),
            cancellationToken).ConfigureAwait(false);
    }

    internal async Task<RenameResult> RenameForLeaseAsync(
        RenameRequest request,
        CancellationToken cancellationToken)
    {
        return await RunLeaseOperationAsync(
            token => RunSerializedAsync(token2 => _index.QueryRename(request, token2), token),
            cancellationToken).ConfigureAwait(false);
    }

    internal async Task<CompletionResult> CompletionForLeaseAsync(
        CompletionRequest request,
        CancellationToken cancellationToken)
    {
        return await RunLeaseOperationAsync(
            token => RunSerializedAsync(token2 => _index.QueryCompletion(request, token2), token),
            cancellationToken).ConfigureAwait(false);
    }

    internal async Task<SignatureHelpResult> SignatureHelpForLeaseAsync(
        SignatureHelpRequest request,
        CancellationToken cancellationToken)
    {
        return await RunLeaseOperationAsync(
            token => RunSerializedAsync(token2 => _index.QuerySignatureHelp(request, token2), token),
            cancellationToken).ConfigureAwait(false);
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

    private async Task<T> RunLeaseOperationAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            return await operation(cancellationToken).ConfigureAwait(false);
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

    private async Task<T> RunSerializedAsync<T>(
        Func<CancellationToken, T> query,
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
                var result = query(cancellationToken);
                RecordGaps(result);
                return result;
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

    private void RecordGaps<T>(T result)
    {
        IEnumerable<QueryGap>? gaps = result switch
        {
            DefinitionResult definition => definition.Gaps,
            TypeDefinitionResult typeDefinition => typeDefinition.Gaps,
            ReferencesResult references => references.Gaps,
            RenameResult rename => rename.Gaps,
            CompletionResult completion => completion.Gaps,
            SignatureHelpResult signatureHelp => signatureHelp.Gaps,
            _ => null,
        };
        if (gaps is null)
        {
            return;
        }

        var count = 0;
        foreach (var _ in gaps)
        {
            count++;
        }

        if (count > 0)
        {
            lock (_lifecycleGate)
            {
                _gapCount += count;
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
            var (fileCount, diagnostics, index, generation) = await Task.Run(
                () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var snapshot = snapshotLease.Snapshot;
                    using (CompilationFileSystem.Use(snapshot.FileSystem, cancellationToken))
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
                        if (snapshot.RequiresClosedWorldQuery &&
                            snapshot.NotCapturedQueryCount != 0)
                        {
                            throw new InvalidOperationException(
                                "Query compilation read inputs that were not captured by the graph-only generation.");
                        }

                        // Copy all observable facts out of this compilation before returning
                        // from the worker so neither the analysis nor its completed Task can
                        // retain the full syntax/checker graph.
                        var diagnostics = Array.AsReadOnly(result.Diagnostics.ToArray());
                        return (result.Files.Count, (IReadOnlyList<Diagnostic>)diagnostics, recorder.BuildIndex(cancellationToken), snapshot.Generation);
                    }
                }, cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            return new ProjectAnalysis(snapshotLease, generation, fileCount, diagnostics, index);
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

    public Task<DocumentSymbolResult> DocumentSymbolsAsync(
        DocumentSymbolRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var analysis = BeginOperation();
        return analysis.DocumentSymbolsForLeaseAsync(request, cancellationToken);
    }

    public Task<DefinitionResult> DefinitionAsync(
        DefinitionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var analysis = BeginOperation();
        return analysis.DefinitionForLeaseAsync(request, cancellationToken);
    }

    public Task<TypeDefinitionResult> TypeDefinitionAsync(
        TypeDefinitionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var analysis = BeginOperation();
        return analysis.TypeDefinitionForLeaseAsync(request, cancellationToken);
    }

    public Task<ReferencesResult> ReferencesAsync(
        ReferencesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var analysis = BeginOperation();
        return analysis.ReferencesForLeaseAsync(request, cancellationToken);
    }

    public Task<RenameResult> RenameAsync(
        RenameRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var analysis = BeginOperation();
        return analysis.RenameForLeaseAsync(request, cancellationToken);
    }

    public Task<CompletionResult> CompletionAsync(
        CompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var analysis = BeginOperation();
        return analysis.CompletionForLeaseAsync(request, cancellationToken);
    }

    public Task<SignatureHelpResult> SignatureHelpAsync(
        SignatureHelpRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var analysis = BeginOperation();
        return analysis.SignatureHelpForLeaseAsync(request, cancellationToken);
    }

    private ProjectAnalysis BeginOperation()
    {
        var analysis = Volatile.Read(ref _analysis) ??
            throw new ObjectDisposedException(nameof(ProjectAnalysisLease));
        if (!analysis.TryBeginLeaseOperation(this))
        {
            throw new ObjectDisposedException(nameof(ProjectAnalysisLease));
        }

        return analysis;
    }

    public void Dispose()
    {
        var analysis = Interlocked.Exchange(ref _analysis, null);
        analysis?.ReleaseLease();
    }
}
