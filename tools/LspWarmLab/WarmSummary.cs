using System.Globalization;
using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal sealed record WarmRoundComparison(
    WarmDifferentialResult Diff,
    string DifferentialPath,
    WarmRoundResult TscsRound,
    WarmRoundResult GoRound);

internal static class WarmSummaryBuilder
{
    public const int SchemaVersion = 1;

    public static JsonObject Build(
        WarmToolOptions options,
        string runId,
        DateTimeOffset startedUtc,
        DateTimeOffset startedLocal,
        JsonObject environment,
        JsonObject pins,
        JsonObject artifacts,
        JsonObject timeoutGuard,
        WarmSessionResult tscs,
        WarmSessionResult go,
        IReadOnlyList<WarmRoundComparison> roundComparisons,
        WarmSessionDifferentialResult sessionDifferential,
        string tscsSpecDescription,
        string goSpecDescription,
        string? coldTscsSpecDescription = null)
    {
        var finishedUtc = DateTimeOffset.UtcNow;
        var expectedProcessRounds = options.Rounds + options.WarmupRounds;
        var measuredComparisons = roundComparisons.Count(static comparison => !comparison.TscsRound.Warmup);
        var warmupComparisons = roundComparisons.Count(static comparison => comparison.TscsRound.Warmup);
        var tscsMeasuredPassed = tscs.Rounds.Count(static round => !round.Warmup && round.Passed);
        var tscsWarmupPassed = tscs.Rounds.Count(static round => round.Warmup && round.Passed);
        var goMeasuredPassed = go.Rounds.Count(static round => !round.Warmup && round.Passed);
        var goWarmupPassed = go.Rounds.Count(static round => round.Warmup && round.Passed);
        var measuredDiffPassed = roundComparisons.Count(static comparison => !comparison.TscsRound.Warmup && comparison.Diff.Pass);
        var warmupDiffPassed = roundComparisons.Count(static comparison => comparison.TscsRound.Warmup && comparison.Diff.Pass);

        var allInformational = sessionDifferential.InformationalDifferences
            .Concat(roundComparisons.SelectMany(static comparison => comparison.Diff.InformationalDifferences))
            .ToList();
        var allCritical = sessionDifferential.CriticalDifferences
            .Concat(roundComparisons.SelectMany(static comparison => comparison.Diff.CriticalDifferences))
            .ToList();
        var timeoutGuardPassed = timeoutGuard["passed"] is JsonValue guardValue &&
            guardValue.TryGetValue<bool>(out var guardPassed) &&
            guardPassed;
        var roundsComplete = tscs.Rounds.Count == expectedProcessRounds &&
            go.Rounds.Count == expectedProcessRounds &&
            roundComparisons.Count == expectedProcessRounds &&
            tscs.MeasuredRoundsExecuted == options.Rounds &&
            go.MeasuredRoundsExecuted == options.Rounds;
        var passed = timeoutGuardPassed &&
            tscs.Passed &&
            go.Passed &&
            sessionDifferential.Pass &&
            roundsComplete &&
            roundComparisons.All(static comparison => comparison.Diff.Pass) &&
            (tscs.ScenarioReport?.Passed ?? true) &&
            allCritical.Count == 0;

        var rounds = new JsonArray();
        foreach (var comparison in roundComparisons)
        {
            rounds.Add(new JsonObject
            {
                ["roundId"] = comparison.Diff.RoundId,
                ["processRound"] = comparison.TscsRound.ProcessRound,
                ["warmup"] = comparison.TscsRound.Warmup,
                ["phase"] = comparison.TscsRound.Phase,
                ["tscsPassed"] = comparison.Diff.TscsPassed,
                ["goPassed"] = comparison.Diff.GoPassed,
                ["differentialPass"] = comparison.Diff.Pass,
                ["criticalDifferenceCount"] = comparison.Diff.CriticalDifferences.Count,
                ["informationalDifferenceCount"] = comparison.Diff.InformationalDifferences.Count,
                ["tscsDurationMs"] = Math.Round(comparison.TscsRound.DurationMs, 4),
                ["goDurationMs"] = Math.Round(comparison.GoRound.DurationMs, 4),
                ["tscsEvidence"] = tscs.SessionEvidencePath,
                ["goEvidence"] = go.SessionEvidencePath,
                ["differentialEvidence"] = comparison.DifferentialPath,
            });
        }

        var informationalAggregate = new JsonArray();
        foreach (var group in allInformational
                     .GroupBy(static difference => (difference.Path, difference.Kind))
                     .OrderBy(static group => group.Key.Path, StringComparer.Ordinal)
                     .ThenBy(static group => group.Key.Kind, StringComparer.Ordinal))
        {
            informationalAggregate.Add(new JsonObject
            {
                ["path"] = group.Key.Path,
                ["kind"] = group.Key.Kind,
                ["count"] = group.Count(),
            });
        }

        var critical = new JsonArray();
        foreach (var difference in allCritical.Take(200))
        {
            critical.Add(new JsonObject
            {
                ["path"] = difference.Path,
                ["kind"] = difference.Kind,
                ["tscs"] = difference.Tscs?.DeepClone(),
                ["go"] = difference.Go?.DeepClone(),
            });
        }

        var tscsSummary = BuildServerSummary(tscs);
        var goSummary = BuildServerSummary(go);
        var transport = BuildTransportSummary(tscs, go);
        var configuration = new JsonObject
        {
            ["rounds"] = options.Rounds,
            ["warmupRounds"] = options.WarmupRounds,
            ["expectedProcessRounds"] = expectedProcessRounds,
            ["timeoutMs"] = options.TimeoutMs,
            ["tscsIncrementalFlag"] = options.TscsIncremental,
            ["tscsIncrementalLocalFlag"] = options.TscsIncrementalLocal,
            ["gcProbe"] = options.GcProbe,
            ["serverOrder"] = options.ServerOrder,
            ["serializedProcesses"] = true,
            ["quiet"] = options.Quiet,
            ["tscsProcessSpec"] = tscsSpecDescription,
            ["goProcessSpec"] = goSpecDescription,
        };
        if (options.Scenario != WarmScenarioNames.TwoModule)
        {
            configuration["scenario"] = options.Scenario;
            configuration["coldControlTscsProcessSpec"] = coldTscsSpecDescription;
        }

        var summary = new JsonObject
        {
            ["schemaVersion"] = SchemaVersion,
            ["tool"] = "tscs-lsp-warmlab",
            ["runId"] = runId,
            ["pass"] = passed,
            ["startedAtUtc"] = startedUtc.ToString("O"),
            ["startedAtLocal"] = startedLocal.ToString("O"),
            ["finishedAtUtc"] = finishedUtc.ToString("O"),
            ["finishedAtLocal"] = finishedUtc.ToLocalTime().ToString("O"),
            ["configuration"] = configuration,
            ["environment"] = environment.DeepClone(),
            ["pins"] = pins.DeepClone(),
            ["artifacts"] = artifacts.DeepClone(),
            ["timeoutGuardSelfCheck"] = timeoutGuard.DeepClone(),
            ["processReuse"] = new JsonObject
            {
                ["tscs"] = BuildProcessReuse(tscs),
                ["go"] = BuildProcessReuse(go),
                ["singleProcessPerServer"] = tscs.SameProcessForAllRounds && go.SameProcessForAllRounds &&
                    tscs.ProcessRoundsExecuted == expectedProcessRounds &&
                    go.ProcessRoundsExecuted == expectedProcessRounds,
            },
            ["totals"] = new JsonObject
            {
                ["configuredMeasuredRounds"] = options.Rounds,
                ["configuredWarmupRounds"] = options.WarmupRounds,
                ["pairedProcessRounds"] = roundComparisons.Count,
                ["measuredRoundComparisons"] = measuredComparisons,
                ["warmupRoundComparisons"] = warmupComparisons,
                ["tscsMeasuredPassed"] = tscsMeasuredPassed,
                ["tscsWarmupPassed"] = tscsWarmupPassed,
                ["goMeasuredPassed"] = goMeasuredPassed,
                ["goWarmupPassed"] = goWarmupPassed,
                ["differentialMeasuredPassed"] = measuredDiffPassed,
                ["differentialWarmupPassed"] = warmupDiffPassed,
                ["criticalDifferenceCount"] = allCritical.Count,
                ["informationalDifferenceCount"] = allInformational.Count,
                ["tscsHealthChecks"] = tscs.HealthChecks,
                ["tscsFailedHealthChecks"] = tscs.FailedHealthChecks,
                ["goHealthChecks"] = go.HealthChecks,
                ["goFailedHealthChecks"] = go.FailedHealthChecks,
                ["tscsServerErrors"] = tscs.Counters.ServerErrorResponses,
                ["goServerErrors"] = go.Counters.ServerErrorResponses,
                ["clientTimeouts"] = tscs.Counters.Timeouts + go.Counters.Timeouts,
            },
            ["servers"] = new JsonObject
            {
                ["tscs"] = tscsSummary,
                ["go"] = goSummary,
            },
            ["transport"] = transport,
            ["differential"] = new JsonObject
            {
                ["pass"] = sessionDifferential.Pass && roundComparisons.All(static comparison => comparison.Diff.Pass),
                ["criticalDifferenceCount"] = allCritical.Count,
                ["informationalDifferenceCount"] = allInformational.Count,
                ["criticalDifferences"] = critical,
                ["informationalAggregate"] = informationalAggregate,
                ["sessionDifferential"] = new JsonObject
                {
                    ["pass"] = sessionDifferential.Pass,
                    ["criticalDifferences"] = ToDifferenceArray(sessionDifferential.CriticalDifferences),
                    ["informationalDifferences"] = ToDifferenceArray(sessionDifferential.InformationalDifferences),
                },
            },
            ["rounds"] = rounds,
        };
        if (tscs.ScenarioReport is not null)
        {
            summary["scenarioValidation"] = tscs.ScenarioReport.ToJson();
        }

        return summary;
    }

    private static JsonObject BuildServerSummary(WarmSessionResult session)
    {
        var timing = BuildTimingStats(session);
        var summary = new JsonObject
        {
            ["passed"] = session.Passed,
            ["fatalError"] = session.FatalError,
            ["processId"] = session.ProcessId,
            ["guardKind"] = session.GuardKind,
            ["syncKind"] = session.SyncKind,
            ["diagnosticMode"] = session.DiagnosticMode,
            ["processRoundsExecuted"] = session.ProcessRoundsExecuted,
            ["measuredRoundsExecuted"] = session.MeasuredRoundsExecuted,
            ["sameProcessForAllRounds"] = session.SameProcessForAllRounds,
            ["healthChecks"] = session.HealthChecks,
            ["failedHealthChecks"] = session.FailedHealthChecks,
            ["coldStart"] = new JsonObject
            {
                ["processSpawnMs"] = Math.Round(session.ColdStart.ProcessSpawnMs, 4),
                ["initializeAndInitializedMs"] = Math.Round(session.ColdStart.InitializeAndInitializedMs, 4),
                ["totalMs"] = Math.Round(session.ColdStart.TotalMs, 4),
                ["canonical"] = session.ColdStart.Canonical?.DeepClone(),
                ["syncKind"] = session.ColdStart.SyncKind,
                ["diagnosticMode"] = session.ColdStart.DiagnosticMode,
            },
            ["timing"] = timing,
            ["memoryDrift"] = BuildMemoryDrift(session),
            ["gcProbe"] = session.GcProbe?.ToJson(),
            ["counters"] = JsonDefaults.ToNode(session.Counters),
            ["exit"] = session.Exit is null ? null : JsonDefaults.ToNode(session.Exit),
            ["sessionEvidence"] = session.SessionEvidencePath,
            ["protocolPath"] = session.ProtocolPath,
            ["stderrPath"] = session.StderrPath,
        };
        if (session.ScenarioReport is not null)
        {
            summary["scenarioReport"] = session.ScenarioReport.ToJson();
        }

        return summary;
    }

    private static JsonObject BuildProcessReuse(WarmSessionResult session) => new()
    {
        ["pid"] = session.ProcessId,
        ["processStarts"] = 1,
        ["guardKind"] = session.GuardKind,
        ["processRoundsExecuted"] = session.ProcessRoundsExecuted,
        ["measuredRoundsExecuted"] = session.MeasuredRoundsExecuted,
        ["healthChecks"] = session.HealthChecks,
        ["failedHealthChecks"] = session.FailedHealthChecks,
        ["sameProcessForAllRounds"] = session.SameProcessForAllRounds,
        ["gracefulShutdown"] = session.Exit is
        {
            Exited: true,
            ExitCode: 0,
            ShutdownTimedOut: false,
            ForcedTreeCleanup: false,
            ResourceReclaimed: true,
            ResidualDescendantPids.Count: 0,
        },
    };

    private static JsonObject BuildTimingStats(WarmSessionResult session)
    {
        var phases = new (string Name, Func<WarmTimingSample, bool> Filter)[]
        {
            ("coldStart", static sample => sample.Phase == "coldStart"),
            ("first", static sample => sample.Measured && sample.Phase == "first"),
            ("subsequent", static sample => sample.Measured && sample.Phase == "subsequent"),
            ("final", static sample => sample.Measured && sample.Phase == "final"),
            ("measuredAll", static sample => sample.Measured && sample.Phase != "coldStart"),
        };
        var result = new JsonObject();
        var counts = new JsonObject();
        foreach (var (name, filter) in phases)
        {
            var phaseSamples = session.TimingSamples.Where(filter).ToArray();
            counts[name] = phaseSamples.Length;
            var operations = new JsonObject();
            foreach (var group in phaseSamples
                         .GroupBy(static sample => sample.Operation, StringComparer.Ordinal)
                         .OrderBy(static group => group.Key, StringComparer.Ordinal))
            {
                var stats = LatencyStats.Create(group.Select(static sample => sample.DurationMs));
                operations[group.Key] = stats is null ? null : JsonDefaults.ToNode(stats);
            }

            result[name] = operations;
        }

        result["sampleCounts"] = counts;
        result["percentileMethod"] = "nearest-rank: ceil(percentile * count) - 1";
        return result;
    }

    private static JsonObject BuildMemoryDrift(WarmSessionResult session)
    {
        var afterInitialize = session.ResourceSamples.FirstOrDefault(static sample => sample.Label == "after_initialize");
        var measuredSamples = session.Rounds
            .Where(static round => !round.Warmup)
            .Select(static round => (Round: round.ProcessRound, Sample: round.ResourceSamples.FirstOrDefault()))
            .Where(static pair => pair.Sample is not null)
            .Select(static pair => (pair.Round, Sample: pair.Sample!))
            .ToArray();
        var afterTiming = session.ResourceSamples.FirstOrDefault(static sample => sample.Label == "after_timing");
        var afterGc = session.ResourceSamples.FirstOrDefault(static sample => sample.Label == "after_gc_probe");
        var first = measuredSamples.FirstOrDefault();
        var last = measuredSamples.LastOrDefault();
        var series = new JsonArray();
        foreach (var (round, sample) in measuredSamples)
        {
            series.Add(new JsonObject
            {
                ["processRound"] = round,
                ["sample"] = JsonDefaults.ToNode(sample),
            });
        }

        return new JsonObject
        {
            ["measuredRoundCount"] = measuredSamples.Length,
            ["afterInitialize"] = afterInitialize is null ? null : JsonDefaults.ToNode(afterInitialize),
            ["firstMeasuredRound"] = first.Sample is null
                ? null
                : new JsonObject
                {
                    ["processRound"] = first.Round,
                    ["sample"] = JsonDefaults.ToNode(first.Sample),
                },
            ["lastMeasuredRound"] = last.Sample is null
                ? null
                : new JsonObject
                {
                    ["processRound"] = last.Round,
                    ["sample"] = JsonDefaults.ToNode(last.Sample),
                },
            ["afterTiming"] = afterTiming is null ? null : JsonDefaults.ToNode(afterTiming),
            ["afterGcProbe"] = afterGc is null ? null : JsonDefaults.ToNode(afterGc),
            ["workingSetBytes"] = BuildMetricDrift(measuredSamples, static sample => sample.WorkingSetBytes),
            ["privateMemoryBytes"] = BuildMetricDrift(measuredSamples, static sample => sample.PrivateMemoryBytes),
            ["cpuMs"] = BuildMetricDrift(measuredSamples, static sample => sample.CpuMs.HasValue ? (long?)sample.CpuMs.Value : null),
            ["threadCount"] = BuildMetricDrift(measuredSamples, static sample => sample.ThreadCount),
            ["handleCount"] = BuildMetricDrift(measuredSamples, static sample => sample.HandleCount),
            ["peakWorkingSetBytes"] = measuredSamples
                .Select(static pair => pair.Sample.PeakWorkingSetBytes)
                .Where(static value => value.HasValue)
                .Select(static value => value!.Value)
                .DefaultIfEmpty()
                .Max(),
            ["fromColdToLastMeasured"] = BuildColdToLast(afterInitialize, last.Sample),
            ["roundSamples"] = series,
        };
    }

    private static JsonObject? BuildColdToLast(ResourceSample? afterInitialize, ResourceSample? last)
    {
        if (afterInitialize is null || last is null)
        {
            return null;
        }

        return new JsonObject
        {
            ["workingSetDeltaBytes"] = Delta(afterInitialize.WorkingSetBytes, last.WorkingSetBytes),
            ["privateMemoryDeltaBytes"] = Delta(afterInitialize.PrivateMemoryBytes, last.PrivateMemoryBytes),
            ["privateMemoryStartBytes"] = afterInitialize.PrivateMemoryBytes,
            ["privateMemoryEndBytes"] = last.PrivateMemoryBytes,
            ["privateMemoryDeltaPercent"] = PercentDelta(afterInitialize.PrivateMemoryBytes, last.PrivateMemoryBytes),
        };
    }

    private static JsonObject BuildMetricDrift(
        IReadOnlyList<(int Round, ResourceSample Sample)> samples,
        Func<ResourceSample, long?> selector)
    {
        var values = samples
            .Select(pair => (pair.Round, Value: selector(pair.Sample)))
            .Where(static pair => pair.Value.HasValue)
            .Select(static pair => (pair.Round, Value: pair.Value!.Value))
            .ToArray();
        if (values.Length == 0)
        {
            return new JsonObject { ["count"] = 0 };
        }

        var start = values[0];
        var end = values[^1];
        var delta = end.Value - start.Value;
        var spanRounds = end.Round - start.Round;
        var slope = spanRounds > 0 ? (double)delta / spanRounds : 0.0;
        var percent = start.Value == 0 ? (double?)null : (double)delta / Math.Abs(start.Value) * 100.0;
        return new JsonObject
        {
            ["count"] = values.Length,
            ["startRound"] = start.Round,
            ["endRound"] = end.Round,
            ["startValue"] = start.Value,
            ["endValue"] = end.Value,
            ["minValue"] = values.Min(static pair => pair.Value),
            ["maxValue"] = values.Max(static pair => pair.Value),
            ["delta"] = delta,
            ["deltaPercent"] = percent.HasValue ? Math.Round(percent.Value, 4) : null,
            ["endpointSlopePerRound"] = Math.Round(slope, 4),
        };
    }

    private static long? Delta(long? start, long? end) => start.HasValue && end.HasValue ? end.Value - start.Value : null;

    private static double? PercentDelta(long? start, long? end)
    {
        if (!start.HasValue || !end.HasValue || start.Value == 0)
        {
            return null;
        }

        return Math.Round((double)(end.Value - start.Value) / Math.Abs(start.Value) * 100.0, 4);
    }

    private static JsonObject BuildTransportSummary(WarmSessionResult tscs, WarmSessionResult go)
    {
        var differences = new JsonArray();
        if (tscs.SyncKind != go.SyncKind)
        {
            differences.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"tscs advertises textDocumentSyncKind={tscs.SyncKind} ({SyncKindName(tscs.SyncKind)}) while Go advertises textDocumentSyncKind={go.SyncKind} ({SyncKindName(go.SyncKind)})"));
        }

        if (!string.Equals(tscs.DiagnosticMode, go.DiagnosticMode, StringComparison.Ordinal))
        {
            differences.Add($"tscs observes diagnostics via {tscs.DiagnosticMode} while Go observes diagnostics via {go.DiagnosticMode}");
        }

        differences.Add(
            $"counters: tscs pushes={tscs.Counters.DiagnosticPushes}, pulls={tscs.Counters.DiagnosticPulls}; " +
            $"go pushes={go.Counters.DiagnosticPushes}, pulls={go.Counters.DiagnosticPulls}");
        return new JsonObject
        {
            ["tscs"] = BuildTransportSide(tscs),
            ["go"] = BuildTransportSide(go),
            ["differences"] = differences,
        };
    }

    private static JsonObject BuildTransportSide(WarmSessionResult session)
    {
        var syncModes = new JsonArray();
        var observationModes = new JsonArray();
        foreach (var round in session.Rounds)
        {
            foreach (var step in round.Steps)
            {
                if (step.Details?["syncMode"] is JsonNode syncMode)
                {
                    var text = JsonDefaults.GetString(syncMode);
                    if (!syncModes.Any(node => JsonDefaults.GetString(node) == text))
                    {
                        syncModes.Add(text);
                    }
                }
            }
        }

        if (session.DiagnosticMode.Length > 0)
        {
            observationModes.Add(session.DiagnosticMode);
        }

        return new JsonObject
        {
            ["diagnosticMode"] = session.DiagnosticMode,
            ["syncKind"] = session.SyncKind,
            ["syncKindName"] = SyncKindName(session.SyncKind),
            ["editSyncModesObserved"] = syncModes,
            ["diagnosticObservationModes"] = observationModes,
            ["didOpen"] = session.Counters.DidOpen,
            ["didChange"] = session.Counters.DidChange,
            ["didClose"] = session.Counters.DidClose,
            ["diagnosticPushesReceived"] = session.Counters.DiagnosticPushes,
            ["diagnosticPullRequestsSent"] = session.Counters.DiagnosticPulls,
            ["requestsSent"] = session.Counters.RequestsSent,
            ["responsesReceived"] = session.Counters.ResponsesReceived,
            ["queryRequestsCountedByClient"] = session.Counters.QueryRequests,
            ["serverErrorResponses"] = session.Counters.ServerErrorResponses,
            ["clientTimeouts"] = session.Counters.Timeouts,
        };
    }

    private static string SyncKindName(int syncKind) => syncKind switch
    {
        1 => "full",
        2 => "incremental",
        _ => "unknown",
    };

    private static JsonArray ToDifferenceArray(IEnumerable<WarmInformationalDifference> differences)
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
}
