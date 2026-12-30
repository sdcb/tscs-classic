using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.IncrementalObserver;

internal enum ObserverDriverKind
{
    SyntaxReuse,
    SemanticIncremental,
    SemanticLocalReuse,
}

internal static class ObserverDrivers
{
    internal static ObserverDriverKind Parse(string value) => value.Trim().ToLowerInvariant() switch
    {
        "syntax" or "syntax-reuse" => ObserverDriverKind.SyntaxReuse,
        "semantic" or "semantic-incremental" => ObserverDriverKind.SemanticIncremental,
        "semantic-local" or "semantic-local-reuse" or "local-reuse" => ObserverDriverKind.SemanticLocalReuse,
        _ => throw new ArgumentException(
            $"Unsupported driver '{value}'. Expected 'syntax' (bench1 default), 'semantic', or 'semantic-local'."),
    };

    internal static IIncrementalWarmDriver Create(ObserverDriverKind kind) => kind switch
    {
        ObserverDriverKind.SyntaxReuse => new SyntaxReuseWarmDriver(),
        ObserverDriverKind.SemanticIncremental => new SemanticIncrementalWarmDriver(),
        ObserverDriverKind.SemanticLocalReuse => new SemanticIncrementalWarmDriver(
            enableExperimentalLocalReuse: true),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported warm driver kind."),
    };

    internal static string DefaultName(ObserverDriverKind kind) => kind switch
    {
        ObserverDriverKind.SyntaxReuse => "SyntaxReuseSession+ProjectSnapshot",
        ObserverDriverKind.SemanticIncremental => "SemanticIncrementalSession+ProjectSnapshot",
        ObserverDriverKind.SemanticLocalReuse => "SemanticIncrementalSession+LocalReuse+ProjectSnapshot",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported warm driver kind."),
    };
}

internal sealed record DriverFileView(
    string FilePath,
    SourceText Source,
    SourceFileSyntax Syntax,
    bool IsDeclarationFile,
    bool IsJsonFile,
    bool? WasChecked = null,
    bool? WasReused = null);

internal sealed record DriverCompilationView(
    ProjectSnapshot Snapshot,
    IReadOnlyList<DriverFileView> Files,
    IReadOnlyList<Diagnostic> Diagnostics,
    int LoadedLibraryCount,
    SemanticIncrementalCompilationResult? SemanticResult)
{
    internal static DriverCompilationView FromProjectSnapshotCompilation(ProjectSnapshotCompilation compilation) =>
        new(
            compilation.Snapshot,
            compilation.Result.Files
                .Select(static file => new DriverFileView(
                    file.Source.FilePath,
                    file.Source,
                    file.Syntax,
                    file.IsDeclarationFile,
                    file.IsJsonFile))
                .ToArray(),
            compilation.Result.Diagnostics.ToArray(),
            compilation.Result.LoadedLibraryFiles.Count,
            SemanticResult: null);
}

internal sealed record WarmDriverGeneration(
    DriverCompilationView Compilation,
    SemanticIncrementalGeneration? SemanticGeneration,
    SyntaxCacheObservation? SyntaxCache,
    DriverObservation Driver);

/// <summary>
/// Extension seam for syntax and semantic incremental engines. `SyntaxReuseWarmDriver` remains the
/// bench1 default; `SemanticIncrementalWarmDriver` is explicitly selected with --driver semantic.
/// Both keep the cold ProjectSnapshot oracle, diagnostics diff, evidence layout and assertions.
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
        var cache = DriverObservationFactory.CreateCacheObservation(before, after);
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
        return new WarmDriverGeneration(
            DriverCompilationView.FromProjectSnapshotCompilation(compilation),
            SemanticGeneration: null,
            cache,
            driver);
    }
}

internal sealed class SemanticIncrementalWarmDriver : IIncrementalWarmDriver
{
    private readonly bool _enableExperimentalLocalReuse;
    private readonly SemanticIncrementalSession _session;

    internal SemanticIncrementalWarmDriver(bool enableExperimentalLocalReuse = false)
    {
        _enableExperimentalLocalReuse = enableExperimentalLocalReuse;
        _session = new SemanticIncrementalSession(enableExperimentalLocalReuse);
    }

    public string Name => _enableExperimentalLocalReuse
        ? "SemanticIncrementalSession+LocalReuse+ProjectSnapshot"
        : "SemanticIncrementalSession+ProjectSnapshot";

    public bool SupportsSemanticIncremental => true;

    public async Task<WarmDriverGeneration> CreateAsync(
        string projectInput,
        CancellationToken cancellationToken)
    {
        var before = _session.SyntaxCacheStats;
        var generation = await _session.CreateForDiagnosticsAsync(
            projectInput,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var after = _session.SyntaxCacheStats;
        return CreateGeneration(generation, before, after);
    }

    public async Task<WarmDriverGeneration> UpdateAsync(
        WarmDriverGeneration previous,
        FileOverlay overlay,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(overlay);
        if (previous.SemanticGeneration is null)
        {
            throw new InvalidOperationException("Semantic warm driver requires a semantic previous generation.");
        }

        var before = _session.SyntaxCacheStats;
        var generation = await _session.UpdateForDiagnosticsAsync(
            previous.SemanticGeneration,
            overlay,
            cancellationToken).ConfigureAwait(false);
        var after = _session.SyntaxCacheStats;
        return CreateGeneration(generation, before, after);
    }

    public void Dispose() => _session.Dispose();

    private WarmDriverGeneration CreateGeneration(
        SemanticIncrementalGeneration generation,
        SourceSyntaxCacheStats before,
        SourceSyntaxCacheStats after)
    {
        var result = generation.Result;
        var stats = result.Stats;
        var fallbackReasons = stats.FallbackReasons
            .Select(static reason => new ReasonCountObservation(reason.Reason.ToString(), reason.Count))
            .ToArray();
        var planFallbackReasons = stats.PlanFallbackReasons
            .Select(static reason => new ReasonCountObservation(reason.Reason.ToString(), reason.Count))
            .ToArray();
        var fallbackCount = fallbackReasons.Sum(static reason => reason.Count);
        var planFallbackCount = planFallbackReasons.Sum(static reason => reason.Count);
        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["decision"] = stats.Decision.ToString(),
            ["eligible"] = generation.Eligible ? "true" : "false",
            ["eligibilityDetail"] = generation.EligibilityDetail,
            ["parsedFiles"] = stats.ParsedFileCount.ToString(CultureInfo.InvariantCulture),
            ["checkedFiles"] = stats.CheckedFileCount.ToString(CultureInfo.InvariantCulture),
            ["checkedModulePaths"] = stats.CheckedModulePathCount.ToString(CultureInfo.InvariantCulture),
            ["unexpectedCheckedModulePaths"] = stats.UnexpectedCheckedModulePathCount.ToString(CultureInfo.InvariantCulture),
            ["skippedFiles"] = stats.SkippedFileCount.ToString(CultureInfo.InvariantCulture),
            ["semanticCheckEntries"] = stats.SemanticCheckEntryCount.ToString(CultureInfo.InvariantCulture),
            ["projectSemanticCheckEntries"] = stats.ProjectSemanticCheckEntryCount.ToString(CultureInfo.InvariantCulture),
            ["bundledLibrarySemanticCheckEntries"] = stats.BundledLibrarySemanticCheckEntryCount.ToString(CultureInfo.InvariantCulture),
            ["semanticCheckEntriesObserved"] = stats.SemanticCheckEntriesObserved ? "true" : "false",
            ["activeComponents"] = stats.ActiveComponentCount.ToString(CultureInfo.InvariantCulture),
            ["skippedComponents"] = stats.SkippedComponentCount.ToString(CultureInfo.InvariantCulture),
            ["cyclicActiveComponents"] = stats.CyclicActiveComponentCount.ToString(CultureInfo.InvariantCulture),
            ["fallbackReasons"] = FormatReasons(fallbackReasons),
            ["planFallbackReasons"] = FormatReasons(planFallbackReasons),
            ["fallbackDetail"] = stats.FallbackDetail ?? string.Empty,
            ["fallbackCode"] = stats.FallbackCause?.Code ?? string.Empty,
            ["fallbackSubject"] = stats.FallbackCause?.Subject ?? string.Empty,
            ["exitCode"] = result.ExitCode.ToString(CultureInfo.InvariantCulture),
            ["hasErrors"] = result.HasErrors ? "true" : "false",
            ["semanticObjectReuse"] = "immutable-diagnostics-only",
        };
        if (_enableExperimentalLocalReuse)
        {
            details["localReuse"] = "experimental-enabled";
            details["localReuseApplied"] = stats.LocalReuseApplied ? "true" : "false";
        }
        var semantic = new SemanticIncrementalObservation(
            Provider: "SemanticIncrementalSession",
            Enabled: true,
            ReusedModules: stats.SkippedFileCount,
            ReusedDeclarations: 0,
            ReusedTypes: 0,
            ReusedSymbols: 0,
            InvalidatedModules: stats.CheckedFileCount,
            ElapsedMilliseconds: null,
            Details: details)
        {
            Decision = stats.Decision.ToString(),
            Eligible = generation.Eligible,
            EligibilityDetail = generation.EligibilityDetail,
            ModuleCount = stats.ModuleCount,
            ParsedFileCount = stats.ParsedFileCount,
            CheckedFileCount = stats.CheckedFileCount,
            SkippedFileCount = stats.SkippedFileCount,
            SemanticCheckEntryCount = stats.SemanticCheckEntryCount,
            ProjectSemanticCheckEntryCount = stats.ProjectSemanticCheckEntryCount,
            BundledLibrarySemanticCheckEntryCount = stats.BundledLibrarySemanticCheckEntryCount,
            SemanticCheckEntriesObserved = stats.SemanticCheckEntriesObserved,
            ActiveComponentCount = stats.ActiveComponentCount,
            SkippedComponentCount = stats.SkippedComponentCount,
            CyclicActiveComponentCount = stats.CyclicActiveComponentCount,
            FallbackCount = fallbackCount,
            PlanFallbackCount = planFallbackCount,
            FallbackReasons = fallbackReasons,
            PlanFallbackReasons = planFallbackReasons,
            FallbackDetail = stats.FallbackDetail,
            FallbackCode = stats.FallbackCause?.Code,
            FallbackSubject = stats.FallbackCause?.Subject,
            ExitCode = result.ExitCode,
            HasErrors = result.HasErrors,
        };
        var driver = new DriverObservation(
            Name,
            SyntaxReuseEnabled: true,
            SemanticIncrementalSupported: SupportsSemanticIncremental,
            SemanticIncremental: semantic);
        var compilation = new DriverCompilationView(
            generation.Snapshot,
            result.Files
                .Select(static file => new DriverFileView(
                    file.FilePath,
                    file.Source,
                    file.Syntax,
                    file.IsDeclarationFile,
                    file.IsJsonFile,
                    file.WasChecked,
                    file.WasReused))
                .ToArray(),
            result.FullDiagnostics.ToArray(),
            result.LoadedLibraryFiles.Count,
            result);
        return new WarmDriverGeneration(
            compilation,
            generation,
            DriverObservationFactory.CreateCacheObservation(before, after),
            driver);
    }

    private static string FormatReasons(IReadOnlyList<ReasonCountObservation> reasons) =>
        string.Join(
            ",",
            reasons.Select(static reason => $"{reason.Reason}:{reason.Count.ToString(CultureInfo.InvariantCulture)}"));
}

internal static class DriverObservationFactory
{
    internal static SyntaxCacheObservation CreateCacheObservation(
        SourceSyntaxCacheStats before,
        SourceSyntaxCacheStats after) =>
        new(
            after.Hits,
            after.Misses,
            after.Hits - before.Hits,
            after.Misses - before.Misses,
            after.EntryCount,
            after.Generation,
            after.Generation - before.Generation,
            ScopeReleased: CompilationFileSystem.CurrentSyntaxCache is null);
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
