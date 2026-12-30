using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TypeScriptCS.IncrementalObserver;

internal static class ObserverSchema
{
    internal const int Version = 1;
    internal const string CaptureMode = "DiagnosticsOnly";
}

internal static class JsonIo
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    internal static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static readonly JsonSerializerOptions ReadOptions = new(Options)
    {
        PropertyNameCaseInsensitive = true,
    };

    internal static void Write<T>(string path, T value)
    {
        ArgumentNullException.ThrowIfNull(path);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, JsonSerializer.Serialize(value, Options) + Environment.NewLine, Utf8NoBom);
    }

    internal static T Read<T>(string path)
    {
        var value = JsonSerializer.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8), ReadOptions);
        return value ?? throw new InvalidOperationException($"JSON input is empty: {path}");
    }
}

internal sealed record EditOperation(
    string Kind,
    string Path,
    string? Content = null,
    string? ContentSha256 = null);

internal sealed record SequenceStep(
    string Label,
    IReadOnlyList<string> Coverage,
    IReadOnlyList<EditOperation> Operations);

internal sealed record InputSequenceDocument(
    int SchemaVersion,
    string Name,
    string Description,
    IReadOnlyList<string> Coverage,
    IReadOnlyList<SequenceStep> Steps);

internal sealed record SnapshotFileObservation(
    string RelativePath,
    long Length,
    string ContentVersion,
    bool IsOverlay);

internal sealed record SnapshotObservation(
    long Generation,
    int ModuleCount,
    int FileCount,
    IReadOnlyList<SnapshotFileObservation> Files);

internal sealed record ProjectFileObservation(
    string RelativePath,
    bool IsDeclarationFile,
    bool IsJsonFile,
    long SyntaxId,
    long SourceId)
{
    public bool? WasChecked { get; init; }

    public bool? WasReused { get; init; }
}

internal sealed record ReasonCountObservation(string Reason, int Count);

internal sealed record FailureCauseObservation(string Reason, string Code, int Count);

internal sealed record DecisionCountObservation(string Decision, int Count);

internal sealed record PathGuardObservation(
    bool Passed,
    IReadOnlyList<string> RejectedPaths,
    string AcceptedPath);

internal sealed record DiagnosticLocationObservation(
    int SpanStart,
    int SpanLength,
    int StartLine,
    int StartCharacter,
    int StartLineOneBased,
    int StartColumnOneBased,
    int EndLine,
    int EndCharacter,
    int EndLineOneBased,
    int EndColumnOneBased);

internal sealed record DiagnosticObservation(
    string Key,
    string FilePath,
    string RelativePath,
    string Severity,
    int Code,
    string Message,
    DiagnosticLocationObservation? Location);

internal sealed record DiagnosticCounts(
    int Total,
    int Errors,
    int Warnings,
    int Messages,
    int Suggestions);

internal sealed record MemorySample(
    long ManagedHeapBytes,
    long WorkingSetBytes,
    long PrivateMemoryBytes,
    long TotalAllocatedBytes,
    double ProcessCpuMilliseconds,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections);

internal sealed record MemoryObservation(
    MemorySample Before,
    MemorySample After,
    long ManagedHeapDeltaBytes,
    long WorkingSetDeltaBytes,
    long PrivateMemoryDeltaBytes,
    long AllocatedBytesDelta,
    double ProcessCpuMillisecondsDelta,
    int Gen0CollectionsDelta,
    int Gen1CollectionsDelta,
    int Gen2CollectionsDelta);

internal sealed record TimingObservation(
    double ElapsedMilliseconds,
    long ElapsedStopwatchTicks,
    long StopwatchFrequencyHz);

internal sealed record CompilationObservation(
    int Generation,
    string Label,
    IReadOnlyList<string> Coverage,
    IReadOnlyList<EditOperation> Operations,
    SnapshotObservation Snapshot,
    IReadOnlyList<string> ProjectFiles,
    IReadOnlyList<ProjectFileObservation> ProjectFileIdentities,
    int LoadedLibraryCount,
    IReadOnlyList<DiagnosticObservation> Diagnostics,
    DiagnosticCounts DiagnosticCounts,
    TimingObservation Timing,
    MemoryObservation Memory)
{
    public int? CheckerEntryCount { get; init; }

    public int? ProjectCheckerEntryCount { get; init; }

    public int? BundledLibraryCheckerEntryCount { get; init; }

    public bool? CheckerEntriesObserved { get; init; }
}

internal sealed record SyntaxCacheObservation(
    int Hits,
    int Misses,
    int HitsDelta,
    int MissesDelta,
    int EntryCount,
    long Generation,
    long GenerationDelta,
    bool ScopeReleased);

internal sealed record FileSyntaxReuseObservation(
    string RelativePath,
    string Status,
    bool PreviousPresent,
    bool CurrentPresent,
    bool SyntaxReferenceReused,
    bool SourceReferenceReused,
    bool? ContentChanged,
    string? PreviousContentVersion,
    string? CurrentContentVersion,
    long? PreviousSyntaxId,
    long? CurrentSyntaxId);

internal sealed record ParseReuseObservation(
    int PreviousGeneration,
    int CurrentGeneration,
    int CurrentFileCount,
    int ReusedCount,
    int ReparsedCount,
    int AddedCount,
    int DeletedCount,
    int InitialCount,
    IReadOnlyList<FileSyntaxReuseObservation> Files);

internal sealed record SemanticIncrementalObservation(
    string Provider,
    bool Enabled,
    long ReusedModules,
    long ReusedDeclarations,
    long ReusedTypes,
    long ReusedSymbols,
    int InvalidatedModules,
    double? ElapsedMilliseconds,
    IReadOnlyDictionary<string, string>? Details)
{
    public string? Decision { get; init; }

    public bool? Eligible { get; init; }

    public string? EligibilityDetail { get; init; }

    public int? ModuleCount { get; init; }

    public int? ParsedFileCount { get; init; }

    public int? CheckedFileCount { get; init; }

    public int? SkippedFileCount { get; init; }

    public int? SemanticCheckEntryCount { get; init; }

    public int? ProjectSemanticCheckEntryCount { get; init; }

    public int? BundledLibrarySemanticCheckEntryCount { get; init; }

    public bool? SemanticCheckEntriesObserved { get; init; }

    public int? ActiveComponentCount { get; init; }

    public int? SkippedComponentCount { get; init; }

    public int? CyclicActiveComponentCount { get; init; }

    public int? FallbackCount { get; init; }

    public int? PlanFallbackCount { get; init; }

    public IReadOnlyList<ReasonCountObservation>? FallbackReasons { get; init; }

    public IReadOnlyList<ReasonCountObservation>? PlanFallbackReasons { get; init; }

    public string? FallbackDetail { get; init; }

    public string? FallbackCode { get; init; }

    public string? FallbackSubject { get; init; }

    public int? ExitCode { get; init; }

    public bool? HasErrors { get; init; }
}

internal sealed record DriverObservation(
    string Engine,
    bool SyntaxReuseEnabled,
    bool SemanticIncrementalSupported,
    SemanticIncrementalObservation SemanticIncremental);

internal sealed record WarmGenerationObservation(
    CompilationObservation Compilation,
    SyntaxCacheObservation? SyntaxCache,
    ParseReuseObservation? ParseReuse,
    DriverObservation Driver);

internal sealed record ColdBaselineDocument(
    int SchemaVersion,
    string Kind,
    string Scenario,
    string ProjectInput,
    string CaptureMode,
    IReadOnlyList<CompilationObservation> Generations);

internal sealed record WarmObservationDocument(
    int SchemaVersion,
    string Kind,
    string Scenario,
    string ProjectInput,
    string CaptureMode,
    string DriverEngine,
    bool FormalPerformanceClaim,
    IReadOnlyList<WarmGenerationObservation> Generations);

internal sealed record AssertionObservation(
    string Name,
    bool Passed,
    string Detail);

internal sealed record GenerationDiffObservation(
    int Generation,
    string Label,
    bool DiagnosticParity,
    int ColdDiagnosticCount,
    int WarmDiagnosticCount,
    IReadOnlyList<DiagnosticObservation> ColdOnlyDiagnostics,
    IReadOnlyList<DiagnosticObservation> WarmOnlyDiagnostics,
    IReadOnlyList<DiagnosticObservation> AddedSincePrevious,
    IReadOnlyList<DiagnosticObservation> RemovedSincePrevious,
    int CacheHitsDelta,
    int CacheMissesDelta,
    int ProjectFilesReused,
    int ProjectFilesReparsed,
    int ProjectFilesAdded,
    int ProjectFilesDeleted,
    double WarmElapsedMilliseconds,
    double ColdElapsedMilliseconds,
    long WarmAllocatedBytesDelta,
    long ColdAllocatedBytesDelta,
    bool Passed,
    IReadOnlyList<AssertionObservation> Assertions)
{
    public string? SemanticDecision { get; init; }

    public int? SemanticCheckedFiles { get; init; }

    public int? SemanticSkippedFiles { get; init; }

    public int? SemanticCheckEntries { get; init; }

    public int? SemanticFallbackCount { get; init; }

    public IReadOnlyList<ReasonCountObservation>? SemanticFallbackReasons { get; init; }

    public IReadOnlyList<ReasonCountObservation>? SemanticPlanFallbackReasons { get; init; }

    public int? ColdCheckerEntries { get; init; }

    public int? WarmCheckerEntries { get; init; }

    public int? ColdProjectCheckerEntries { get; init; }

    public int? WarmProjectCheckerEntries { get; init; }

    public int? ColdBundledLibraryCheckerEntries { get; init; }

    public int? WarmBundledLibraryCheckerEntries { get; init; }

    public string? SemanticFallbackCode { get; init; }

    public string? SemanticFallbackSubject { get; init; }
}

internal sealed record GenerationDiffDocument(
    int SchemaVersion,
    string Kind,
    string Scenario,
    bool Passed,
    IReadOnlyList<GenerationDiffObservation> Generations);

internal sealed record ScenarioSummary(
    string Name,
    string Description,
    IReadOnlyList<string> Coverage,
    int EditSteps,
    int Generations,
    bool Passed,
    int AssertionCount,
    int FailedAssertionCount,
    int FinalDiagnosticCount,
    int FinalErrorCount,
    int TotalDiagnosticsCompared,
    int TotalProjectFilesReused,
    int TotalProjectFilesReparsed,
    int TotalProjectFilesAdded,
    int TotalProjectFilesDeleted,
    int TotalCacheHitsDelta,
    int TotalCacheMissesDelta,
    double WarmElapsedMillisecondsTotal,
    double ColdElapsedMillisecondsTotal,
    long WarmAllocatedBytesTotal,
    long ColdAllocatedBytesTotal,
    long PostDisposeForcedGcManagedHeapBytes,
    IReadOnlyList<string> InputFiles,
    string BaselinePath,
    string WarmOutputPath,
    string DiffPath,
    IReadOnlyList<AssertionObservation> ScenarioAssertions)
{
    public string? DriverEngine { get; init; }

    public int SemanticEnabledGenerations { get; init; }

    public long TotalSemanticSkippedFiles { get; init; }

    public long TotalSemanticCheckedFiles { get; init; }

    public long TotalSemanticCheckEntries { get; init; }

    public int SemanticFallbackGenerations { get; init; }

    public int SemanticFallbackReasonsTotal { get; init; }

    public IReadOnlyList<ReasonCountObservation> SemanticFallbackReasons { get; init; } = [];

    public IReadOnlyList<ReasonCountObservation> SemanticPlanFallbackReasons { get; init; } = [];

    public IReadOnlyDictionary<string, int> SemanticDecisionCounts { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);

    public long TotalColdCheckerEntries { get; init; }

    public long TotalWarmCheckerEntries { get; init; }

    public long TotalColdProjectCheckerEntries { get; init; }

    public long TotalWarmProjectCheckerEntries { get; init; }

    public long TotalColdBundledLibraryCheckerEntries { get; init; }

    public long TotalWarmBundledLibraryCheckerEntries { get; init; }

    public int ColdCheckerEntriesObservedGenerations { get; init; }

    public int WarmCheckerEntriesObservedGenerations { get; init; }

    public IReadOnlyList<FailureCauseObservation> SemanticFallbackCauses { get; init; } = [];
}

internal sealed record EnvironmentObservation(
    string OperatingSystem,
    string Runtime,
    string ProcessArchitecture,
    int ProcessorCount,
    long StopwatchFrequencyHz,
    string ToolVersion);

internal sealed record InputManifest(
    int SchemaVersion,
    string Kind,
    string GeneratedAtUtc,
    string? Label,
    EnvironmentObservation Environment,
    string CaptureMode,
    bool FormalPerformanceClaim,
    IReadOnlyList<ScenarioInputSummary> Scenarios)
{
    public string? DriverEngine { get; init; }
}

internal sealed record ScenarioInputSummary(
    string Name,
    string Description,
    IReadOnlyList<string> Coverage,
    string ProjectInput,
    string SequencePath,
    int EditSteps,
    IReadOnlyList<InputFileDigest> InitialInputFiles);

internal sealed record InputFileDigest(
    string RelativePath,
    long Length,
    string Sha256);

internal sealed record SuiteReport(
    int SchemaVersion,
    string Kind,
    string GeneratedAtUtc,
    string? Label,
    EnvironmentObservation Environment,
    uint Seed,
    int LongSequenceSteps,
    bool FormalPerformanceClaim,
    bool Passed,
    int ScenarioCount,
    int GenerationCount,
    int AssertionCount,
    int FailedAssertionCount,
    int TotalDiagnosticsCompared,
    int TotalProjectFilesReused,
    int TotalProjectFilesReparsed,
    int TotalCacheHitsDelta,
    int TotalCacheMissesDelta,
    long PostDisposeForcedGcManagedHeapBytes,
    IReadOnlyList<ScenarioSummary> Scenarios)
{
    public string? DriverEngine { get; init; }

    public long TotalSemanticSkippedFiles { get; init; }

    public long TotalSemanticCheckedFiles { get; init; }

    public long TotalSemanticCheckEntries { get; init; }

    public int SemanticFallbackGenerations { get; init; }

    public int SemanticFallbackReasonsTotal { get; init; }

    public IReadOnlyList<ReasonCountObservation> SemanticFallbackReasons { get; init; } = [];

    public IReadOnlyList<ReasonCountObservation> SemanticPlanFallbackReasons { get; init; } = [];

    public IReadOnlyList<DecisionCountObservation> SemanticDecisions { get; init; } = [];

    public long TotalColdCheckerEntries { get; init; }

    public long TotalWarmCheckerEntries { get; init; }

    public long TotalColdProjectCheckerEntries { get; init; }

    public long TotalWarmProjectCheckerEntries { get; init; }

    public long TotalColdBundledLibraryCheckerEntries { get; init; }

    public long TotalWarmBundledLibraryCheckerEntries { get; init; }

    public int ColdCheckerEntriesObservedGenerations { get; init; }

    public int WarmCheckerEntriesObservedGenerations { get; init; }

    public IReadOnlyList<FailureCauseObservation> SemanticFallbackCauses { get; init; } = [];

    public PathGuardObservation? PathGuard { get; init; }
}
