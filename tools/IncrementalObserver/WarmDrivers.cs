using System.Diagnostics;
using System.Runtime.CompilerServices;
using TypeScriptCS.Compilation;
using TypeScriptCS.Session;

namespace TypeScriptCS.IncrementalObserver;

internal sealed record WarmDriverGeneration(
    ProjectSnapshotCompilation Compilation,
    SyntaxCacheObservation? SyntaxCache,
    DriverObservation Driver);

/// <summary>
/// Extension seam for a future syntax + semantic incremental engine. The default implementation
/// owns a real SyntaxReuseSession; a future engine can replace only this driver and keep the
/// cold ProjectSnapshot oracle, diagnostics diff, per-generation report and evidence layout.
/// </summary>
internal interface IIncrementalWarmDriver : IDisposable
{
    string Name { get; }

    bool SupportsSemanticIncremental { get; }

    Task<WarmDriverGeneration> CreateAsync(string projectInput, CancellationToken cancellationToken);

    Task<WarmDriverGeneration> UpdateAsync(
        WarmDriverGeneration previous,
        FileOverlay overlay,
        CancellationToken cancellationToken);
}

internal sealed class SyntaxReuseWarmDriver : IIncrementalWarmDriver
{
    private static readonly IReadOnlyDictionary<string, string> DisabledSemanticDetails =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["reason"] = "SyntaxReuseSession reuses only immutable SourceText/SourceFileSyntax pairs; modules, binders, checkers, symbols and diagnostics are rebuilt every generation.",
        };

    private readonly SyntaxReuseSession _session = new();

    public string Name => "SyntaxReuseSession+ProjectSnapshot";

    public bool SupportsSemanticIncremental => false;

    public async Task<WarmDriverGeneration> CreateAsync(
        string projectInput,
        CancellationToken cancellationToken)
    {
        var before = _session.Cache.Stats;
        var compilation = await _session.CreateForDiagnosticsAsync(
            projectInput,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var after = _session.Cache.Stats;
        return CreateGeneration(compilation, before, after);
    }

    public async Task<WarmDriverGeneration> UpdateAsync(
        WarmDriverGeneration previous,
        FileOverlay overlay,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(overlay);
        cancellationToken.ThrowIfCancellationRequested();

        var before = _session.Cache.Stats;
        // ProjectSnapshot.UpdateForDiagnostics is synchronous in the core API. Running it on the
        // thread pool matches ProjectSnapshot.CreateForDiagnosticsAsync's worker-thread execution
        // for observation timing; no two compilations run concurrently.
        var compilation = await Task.Run(
            () => _session.UpdateForDiagnostics(previous.Compilation.Snapshot, overlay, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        var after = _session.Cache.Stats;
        return CreateGeneration(compilation, before, after);
    }

    public void Dispose() => _session.Dispose();

    private WarmDriverGeneration CreateGeneration(
        ProjectSnapshotCompilation compilation,
        SourceSyntaxCacheStats before,
        SourceSyntaxCacheStats after)
    {
        var cache = new SyntaxCacheObservation(
            after.Hits,
            after.Misses,
            after.Hits - before.Hits,
            after.Misses - before.Misses,
            after.EntryCount,
            after.Generation,
            after.Generation - before.Generation,
            ScopeReleased: CompilationFileSystem.CurrentSyntaxCache is null);
        var semantic = new SemanticIncrementalObservation(
            Provider: "none",
            Enabled: false,
            ReusedModules: 0,
            ReusedDeclarations: 0,
            ReusedTypes: 0,
            ReusedSymbols: 0,
            InvalidatedModules: 0,
            ElapsedMilliseconds: null,
            Details: DisabledSemanticDetails);
        var driver = new DriverObservation(
            Name,
            SyntaxReuseEnabled: true,
            SemanticIncrementalSupported: SupportsSemanticIncremental,
            SemanticIncremental: semantic);
        return new WarmDriverGeneration(compilation, cache, driver);
    }
}

internal sealed class ObjectIdentityTracker
{
    private readonly ConditionalWeakTable<object, IdHolder> _ids = new();
    private long _nextId;

    internal long GetId(object value) =>
        _ids.GetValue(value, _ => new IdHolder(Interlocked.Increment(ref _nextId))).Value;

    private sealed class IdHolder(long value)
    {
        internal long Value { get; } = value;
    }
}

internal static class MemorySampler
{
    internal static MemorySample Capture(Process process)
    {
        process.Refresh();
        return new MemorySample(
            GC.GetTotalMemory(forceFullCollection: false),
            process.WorkingSet64,
            process.PrivateMemorySize64,
            GC.GetTotalAllocatedBytes(precise: false),
            process.TotalProcessorTime.TotalMilliseconds,
            GC.CollectionCount(0),
            GC.CollectionCount(1),
            GC.CollectionCount(2));
    }

    internal static MemoryObservation Between(MemorySample before, MemorySample after) =>
        new(
            before,
            after,
            after.ManagedHeapBytes - before.ManagedHeapBytes,
            after.WorkingSetBytes - before.WorkingSetBytes,
            after.PrivateMemoryBytes - before.PrivateMemoryBytes,
            after.TotalAllocatedBytes - before.TotalAllocatedBytes,
            after.ProcessCpuMilliseconds - before.ProcessCpuMilliseconds,
            after.Gen0Collections - before.Gen0Collections,
            after.Gen1Collections - before.Gen1Collections,
            after.Gen2Collections - before.Gen2Collections);

    internal static long ForceGcCheckpoint()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    internal static TimingObservation Timing(Stopwatch stopwatch) =>
        new(stopwatch.Elapsed.TotalMilliseconds, stopwatch.ElapsedTicks, Stopwatch.Frequency);
}
