using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal sealed record WarmToolOptions(
    string RepoRoot,
    string TscsLspPath,
    string TsgoPath,
    string GoTreePath,
    string ArtifactRoot,
    string? RequestedRunId,
    int Rounds,
    int WarmupRounds,
    int TimeoutMs,
    bool Quiet,
    bool TscsIncremental,
    bool TscsIncrementalLocal,
    bool GcProbe,
    string ServerOrder,
    string Scenario);

internal sealed record WarmTimingSample(
    string Operation,
    string Phase,
    bool Measured,
    int ProcessRound,
    double DurationMs);

internal sealed record WarmSubTiming(string Operation, double DurationMs);

internal sealed class WarmStepResult
{
    public required string Name { get; init; }
    public required string Operation { get; init; }
    public required string Category { get; init; }
    public required string Phase { get; init; }
    public int ProcessRound { get; init; }
    public bool Measured { get; init; }
    public double DurationMs { get; init; }
    public double? RequestLatencyMs { get; init; }
    public bool Passed { get; set; }
    public string? Error { get; set; }
    public List<string> Checks { get; init; } = [];
    public JsonNode? Canonical { get; init; }
    public JsonObject? FullCanonical { get; init; }
    public JsonNode? Raw { get; init; }
    public JsonObject? Details { get; set; }
    public List<WarmSubTiming> SubTimings { get; init; } = [];

    public JsonObject ToJson()
    {
        var checks = new JsonArray();
        foreach (var check in Checks)
        {
            checks.Add(check);
        }

        var timings = new JsonArray();
        foreach (var timing in SubTimings)
        {
            timings.Add(new JsonObject
            {
                ["operation"] = timing.Operation,
                ["durationMs"] = Math.Round(timing.DurationMs, 4),
            });
        }

        var json = new JsonObject
        {
            ["name"] = Name,
            ["operation"] = Operation,
            ["category"] = Category,
            ["phase"] = Phase,
            ["processRound"] = ProcessRound,
            ["measured"] = Measured,
            ["durationMs"] = Math.Round(DurationMs, 4),
            ["requestLatencyMs"] = RequestLatencyMs.HasValue ? Math.Round(RequestLatencyMs.Value, 4) : null,
            ["passed"] = Passed,
            ["error"] = Error,
            ["checks"] = checks,
            ["canonical"] = Canonical?.DeepClone(),
            ["raw"] = Raw?.DeepClone(),
            ["details"] = Details?.DeepClone(),
            ["subTimings"] = timings,
        };
        if (FullCanonical is not null)
        {
            json["fullCanonical"] = FullCanonical.DeepClone();
        }

        return json;
    }
}

internal sealed class WarmRoundResult
{
    public required string RoundId { get; init; }
    public int ProcessRound { get; init; }
    public bool Warmup { get; init; }
    public required string Phase { get; init; }
    public bool Passed { get; set; }
    public string? FatalError { get; set; }
    public double DurationMs { get; init; }
    public List<WarmStepResult> Steps { get; init; } = [];
    public JsonObject Canonical { get; init; } = new();
    public List<ResourceSample> ResourceSamples { get; init; } = [];
    public List<string> ActiveProjectSequence { get; init; } = [];

    public JsonObject ToJson()
    {
        var steps = new JsonArray();
        foreach (var step in Steps)
        {
            steps.Add(step.ToJson());
        }

        var samples = new JsonArray();
        foreach (var sample in ResourceSamples)
        {
            samples.Add(JsonDefaults.ToNode(sample));
        }

        var projects = new JsonArray();
        foreach (var project in ActiveProjectSequence)
        {
            projects.Add(project);
        }

        return new JsonObject
        {
            ["roundId"] = RoundId,
            ["processRound"] = ProcessRound,
            ["warmup"] = Warmup,
            ["phase"] = Phase,
            ["passed"] = Passed,
            ["fatalError"] = FatalError,
            ["durationMs"] = Math.Round(DurationMs, 4),
            ["activeProjectSequence"] = projects,
            ["steps"] = steps,
            ["resourceSamples"] = samples,
            ["canonical"] = Canonical.DeepClone(),
        };
    }
}

internal sealed class WarmColdStartResult
{
    public double ProcessSpawnMs { get; init; }
    public double InitializeAndInitializedMs { get; init; }
    public double TotalMs { get; init; }
    public int? ProcessId { get; init; }
    public int? SyncKind { get; init; }
    public string? DiagnosticMode { get; init; }
    public JsonObject? ServerCapabilities { get; init; }
    public JsonObject? Canonical { get; init; }
    public ResourceSample? ResourceSample { get; init; }

    public JsonObject ToJson() => new()
    {
        ["processSpawnMs"] = Math.Round(ProcessSpawnMs, 4),
        ["initializeAndInitializedMs"] = Math.Round(InitializeAndInitializedMs, 4),
        ["totalMs"] = Math.Round(TotalMs, 4),
        ["processId"] = ProcessId,
        ["syncKind"] = SyncKind,
        ["diagnosticMode"] = DiagnosticMode,
        ["serverCapabilities"] = ServerCapabilities?.DeepClone(),
        ["canonical"] = Canonical?.DeepClone(),
        ["resourceSample"] = ResourceSample is null ? null : JsonDefaults.ToNode(ResourceSample),
    };
}

internal sealed class WarmGcProbeResult
{
    public bool Applicable { get; init; }
    public bool Attempted { get; init; }
    public bool Available { get; init; }
    public bool? Succeeded { get; init; }
    public string? Tool { get; init; }
    public string? Reason { get; init; }
    public double? CollectDurationMs { get; init; }
    public double? ReportDurationMs { get; init; }
    public int? CollectExitCode { get; init; }
    public int? ReportExitCode { get; init; }
    public string? DumpPath { get; init; }
    public string? ReportPath { get; init; }
    public long? DumpBytes { get; init; }
    public long? HeapStatTotalBytes { get; init; }
    public long? HeapStatTotalObjects { get; init; }
    public string? ReportPreview { get; init; }
    public string? Error { get; init; }

    public JsonObject ToJson() => new()
    {
        ["applicable"] = Applicable,
        ["attempted"] = Attempted,
        ["available"] = Available,
        ["succeeded"] = Succeeded,
        ["tool"] = Tool,
        ["reason"] = Reason,
        ["collectDurationMs"] = CollectDurationMs.HasValue ? Math.Round(CollectDurationMs.Value, 4) : null,
        ["reportDurationMs"] = ReportDurationMs.HasValue ? Math.Round(ReportDurationMs.Value, 4) : null,
        ["collectExitCode"] = CollectExitCode,
        ["reportExitCode"] = ReportExitCode,
        ["dumpPath"] = DumpPath,
        ["reportPath"] = ReportPath,
        ["dumpBytes"] = DumpBytes,
        ["heapStatTotalBytes"] = HeapStatTotalBytes,
        ["heapStatTotalObjects"] = HeapStatTotalObjects,
        ["reportPreview"] = ReportPreview,
        ["error"] = Error,
    };
}

internal sealed class WarmSessionResult
{
    public required string Server { get; init; }
    public required string WorkspacePath { get; init; }
    public required string ProtocolPath { get; init; }
    public required string StderrPath { get; init; }
    public required string SessionEvidencePath { get; init; }
    public required WarmColdStartResult ColdStart { get; init; }
    public required List<WarmStepResult> OpenSteps { get; init; }
    public required List<WarmRoundResult> Rounds { get; init; }
    public WarmStepResult? ShutdownStep { get; init; }
    public required List<ResourceSample> ResourceSamples { get; init; }
    public required List<WarmTimingSample> TimingSamples { get; init; }
    public required CounterSnapshot Counters { get; init; }
    public WarmGcProbeResult? GcProbe { get; init; }
    public ProcessExitRecord? Exit { get; init; }
    public int ProcessId { get; init; }
    public string GuardKind { get; init; } = string.Empty;
    public int SyncKind { get; init; }
    public string DiagnosticMode { get; init; } = string.Empty;
    public int ProcessRoundsExecuted { get; init; }
    public int MeasuredRoundsExecuted { get; init; }
    public int HealthChecks { get; init; }
    public int FailedHealthChecks { get; init; }
    public bool SameProcessForAllRounds { get; init; }
    public bool Passed { get; set; }
    public string? FatalError { get; set; }
    public string Scenario { get; init; } = WarmScenarioNames.TwoModule;
    public WarmScenarioReport? ScenarioReport { get; set; }

    public JsonObject ToJson()
    {
        var opens = new JsonArray();
        foreach (var step in OpenSteps)
        {
            opens.Add(step.ToJson());
        }

        var rounds = new JsonArray();
        foreach (var round in Rounds)
        {
            rounds.Add(round.ToJson());
        }

        var samples = new JsonArray();
        foreach (var sample in ResourceSamples)
        {
            samples.Add(JsonDefaults.ToNode(sample));
        }

        var timings = new JsonArray();
        foreach (var timing in TimingSamples)
        {
            timings.Add(new JsonObject
            {
                ["operation"] = timing.Operation,
                ["phase"] = timing.Phase,
                ["measured"] = timing.Measured,
                ["processRound"] = timing.ProcessRound,
                ["durationMs"] = Math.Round(timing.DurationMs, 4),
            });
        }

        var json = new JsonObject
        {
            ["server"] = Server,
            ["workspacePath"] = WorkspacePath,
            ["protocolPath"] = ProtocolPath,
            ["stderrPath"] = StderrPath,
            ["sessionEvidencePath"] = SessionEvidencePath,
            ["passed"] = Passed,
            ["fatalError"] = FatalError,
            ["processId"] = ProcessId,
            ["guardKind"] = GuardKind,
            ["syncKind"] = SyncKind,
            ["diagnosticMode"] = DiagnosticMode,
            ["processRoundsExecuted"] = ProcessRoundsExecuted,
            ["measuredRoundsExecuted"] = MeasuredRoundsExecuted,
            ["healthChecks"] = HealthChecks,
            ["failedHealthChecks"] = FailedHealthChecks,
            ["sameProcessForAllRounds"] = SameProcessForAllRounds,
            ["coldStart"] = ColdStart.ToJson(),
            ["openSteps"] = opens,
            ["rounds"] = rounds,
            ["shutdownStep"] = ShutdownStep?.ToJson(),
            ["resourceSamples"] = samples,
            ["timingSamples"] = timings,
            ["counters"] = JsonDefaults.ToNode(Counters),
            ["gcProbe"] = GcProbe?.ToJson(),
            ["exit"] = Exit is null ? null : JsonDefaults.ToNode(Exit),
        };
        if (!string.Equals(Scenario, WarmScenarioNames.TwoModule, StringComparison.Ordinal))
        {
            json["scenario"] = Scenario;
        }

        if (ScenarioReport is not null)
        {
            json["scenarioReport"] = ScenarioReport.ToJson();
        }

        return json;
    }
}

internal sealed record WarmInformationalDifference(
    string Path,
    string Kind,
    JsonNode? Tscs,
    JsonNode? Go);

internal sealed class WarmDifferentialResult
{
    public required string RoundId { get; init; }
    public required bool Pass { get; init; }
    public required bool TscsPassed { get; init; }
    public required bool GoPassed { get; init; }
    public required List<WarmInformationalDifference> CriticalDifferences { get; init; }
    public required List<WarmInformationalDifference> InformationalDifferences { get; init; }
    public required JsonObject TscsCanonical { get; init; }
    public required JsonObject GoCanonical { get; init; }

    public JsonObject ToJson()
    {
        static JsonArray ToArray(IEnumerable<WarmInformationalDifference> differences)
        {
            var array = new JsonArray();
            foreach (var difference in differences)
            {
                array.Add(new JsonObject
                {
                    ["path"] = difference.Path,
                    ["kind"] = difference.Kind,
                    ["tscs"] = difference.Tscs?.DeepClone(),
                    ["go"] = difference.Go?.DeepClone(),
                });
            }

            return array;
        }

        return new JsonObject
        {
            ["roundId"] = RoundId,
            ["pass"] = Pass,
            ["tscsPassed"] = TscsPassed,
            ["goPassed"] = GoPassed,
            ["canonicalEqual"] = CriticalDifferences.Count == 0,
            ["criticalDifferences"] = ToArray(CriticalDifferences),
            ["informationalDifferences"] = ToArray(InformationalDifferences),
            ["tscsCanonical"] = TscsCanonical.DeepClone(),
            ["goCanonical"] = GoCanonical.DeepClone(),
        };
    }
}
