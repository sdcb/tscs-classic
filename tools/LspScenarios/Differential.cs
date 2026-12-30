using System.Text.Json.Nodes;

namespace TypeScriptCS.LspScenarios;

internal sealed record DifferenceRecord(
    string Path,
    string Kind,
    JsonNode? Tscs,
    JsonNode? Go);

internal sealed class DifferentialResult
{
    public required string IterationId { get; init; }
    public required bool Pass { get; init; }
    public required bool TscsPassed { get; init; }
    public required bool GoPassed { get; init; }
    public required List<DifferenceRecord> CriticalDifferences { get; init; }
    public required List<DifferenceRecord> InformationalDifferences { get; init; }
    public required JsonObject TscsCanonical { get; init; }
    public required JsonObject GoCanonical { get; init; }

    public JsonObject ToJson()
    {
        var critical = new JsonArray();
        foreach (var difference in CriticalDifferences)
        {
            critical.Add(DifferenceToJson(difference));
        }

        var informational = new JsonArray();
        foreach (var difference in InformationalDifferences)
        {
            informational.Add(DifferenceToJson(difference));
        }

        return new JsonObject
        {
            ["iterationId"] = IterationId,
            ["pass"] = Pass,
            ["tscsPassed"] = TscsPassed,
            ["goPassed"] = GoPassed,
            ["canonicalEqual"] = CriticalDifferences.Count == 0,
            ["criticalDifferences"] = critical,
            ["informationalDifferences"] = informational,
            ["tscsCanonical"] = TscsCanonical.DeepClone(),
            ["goCanonical"] = GoCanonical.DeepClone(),
        };
    }

    private static JsonObject DifferenceToJson(DifferenceRecord difference) => new()
    {
        ["path"] = difference.Path,
        ["kind"] = difference.Kind,
        ["tscs"] = difference.Tscs?.DeepClone(),
        ["go"] = difference.Go?.DeepClone(),
    };
}

internal static class DifferentialComparer
{
    public static DifferentialResult Compare(ServerJourneyResult tscs, ServerJourneyResult go)
    {
        var critical = new List<DifferenceRecord>();
        CompareNodes("canonical", tscs.CanonicalSnapshot, go.CanonicalSnapshot, critical);

        var informational = new List<DifferenceRecord>();
        AddInfoIfDifferent(
            informational,
            "capabilities.textDocumentSyncKind",
            JsonValue.Create(tscs.SyncKind),
            JsonValue.Create(go.SyncKind));
        AddInfoIfDifferent(
            informational,
            "capabilities.diagnosticMode",
            JsonValue.Create(tscs.DiagnosticMode),
            JsonValue.Create(go.DiagnosticMode));
        AddInfoIfDifferent(
            informational,
            "capabilities.serverInfo",
            tscs.ServerCapabilities is null ? null : FindStep(tscs, "initialize")?.Details?["serverInfo"]?.DeepClone(),
            go.ServerCapabilities is null ? null : FindStep(go, "initialize")?.Details?["serverInfo"]?.DeepClone());

        var tscsHover = FindStep(tscs, "query.hover")?.Details?["hoverText"]?.DeepClone();
        var goHover = FindStep(go, "query.hover")?.Details?["hoverText"]?.DeepClone();
        AddInfoIfDifferent(informational, "query.hover.text", tscsHover, goHover);

        foreach (var stepName in new[]
                 {
                     "edit.local.error",
                     "edit.cross.main.error",
                     "edit.closeProbe",
                 })
        {
            var tscsDetails = DiagnosticDetails(FindStep(tscs, stepName));
            var goDetails = DiagnosticDetails(FindStep(go, stepName));
            AddInfoIfDifferent(informational, $"{stepName}.messageAndSource", tscsDetails, goDetails);
        }

        return new DifferentialResult
        {
            IterationId = tscs.IterationId,
            Pass = tscs.Passed && go.Passed && critical.Count == 0,
            TscsPassed = tscs.Passed,
            GoPassed = go.Passed,
            CriticalDifferences = critical,
            InformationalDifferences = informational,
            TscsCanonical = (JsonObject)tscs.CanonicalSnapshot.DeepClone(),
            GoCanonical = (JsonObject)go.CanonicalSnapshot.DeepClone(),
        };
    }

    private static void CompareNodes(
        string path,
        JsonNode? tscs,
        JsonNode? go,
        List<DifferenceRecord> differences)
    {
        if (tscs is null && go is null)
        {
            return;
        }

        if (tscs is null || go is null)
        {
            differences.Add(new DifferenceRecord(path, "missing", tscs?.DeepClone(), go?.DeepClone()));
            return;
        }

        if (tscs is JsonObject tscsObject && go is JsonObject goObject)
        {
            var names = tscsObject.Select(static pair => pair.Key)
                .Concat(goObject.Select(static pair => pair.Key))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static name => name, StringComparer.Ordinal);
            foreach (var name in names)
            {
                CompareNodes(
                    $"{path}.{name}",
                    tscsObject[name],
                    goObject[name],
                    differences);
            }

            return;
        }

        if (tscs is JsonArray tscsArray && go is JsonArray goArray)
        {
            if (tscsArray.Count != goArray.Count)
            {
                differences.Add(new DifferenceRecord(
                    $"{path}.length",
                    "arrayLength",
                    JsonValue.Create(tscsArray.Count),
                    JsonValue.Create(goArray.Count)));
            }

            var count = Math.Min(tscsArray.Count, goArray.Count);
            for (var index = 0; index < count; index++)
            {
                CompareNodes($"{path}[{index}]", tscsArray[index], goArray[index], differences);
            }

            return;
        }

        if (tscs is JsonValue && go is JsonValue && JsonNode.DeepEquals(tscs, go))
        {
            return;
        }

        if (tscs.ToJsonString() == go.ToJsonString())
        {
            return;
        }

        differences.Add(new DifferenceRecord(path, "value", tscs.DeepClone(), go.DeepClone()));
    }

    private static JsonArray? DiagnosticDetails(StepResult? step)
    {
        if (step?.Raw is not JsonObject raw)
        {
            return null;
        }

        JsonArray? items = null;
        if (raw["notification"] is JsonObject notification && notification["diagnostics"] is JsonArray pushItems)
        {
            items = pushItems;
        }
        else if (raw["result"] is JsonObject report && report["items"] is JsonArray pullItems)
        {
            items = pullItems;
        }

        if (items is null)
        {
            return null;
        }

        var details = new JsonArray();
        foreach (var itemNode in items)
        {
            if (itemNode is not JsonObject item)
            {
                continue;
            }

            details.Add(new JsonObject
            {
                ["code"] = item["code"]?.DeepClone(),
                ["message"] = item["message"]?.DeepClone(),
                ["source"] = item["source"]?.DeepClone(),
            });
        }

        return details;
    }

    private static StepResult? FindStep(ServerJourneyResult result, string name) =>
        result.Steps.LastOrDefault(step => step.Name == name);

    private static void AddInfoIfDifferent(
        List<DifferenceRecord> differences,
        string path,
        JsonNode? tscs,
        JsonNode? go)
    {
        if (JsonNode.DeepEquals(tscs, go))
        {
            return;
        }

        differences.Add(new DifferenceRecord(path, "informational", tscs?.DeepClone(), go?.DeepClone()));
    }
}

internal sealed class SummaryBuilder
{
    private readonly List<MeasuredIteration> _measured = [];
    private readonly List<MeasuredIteration> _warmups = [];

    public void AddMeasured(string iterationId, ServerJourneyResult tscs, ServerJourneyResult go, DifferentialResult diff) =>
        _measured.Add(new MeasuredIteration(iterationId, tscs, go, diff));

    public void AddWarmup(string iterationId, ServerJourneyResult tscs, ServerJourneyResult go, DifferentialResult diff) =>
        _warmups.Add(new MeasuredIteration(iterationId, tscs, go, diff));

    public JsonObject Build(
        ToolOptions options,
        string runId,
        JsonObject environment,
        JsonObject pins,
        JsonObject artifacts,
        JsonObject timeoutGuard,
        string startedAtUtc,
        string startedAtLocal)
    {
        var finished = DateTimeOffset.UtcNow;
        var tscsSummary = BuildServerSummary(_measured.Select(static item => item.Tscs));
        var goSummary = BuildServerSummary(_measured.Select(static item => item.Go));
        var measuredEntries = BuildIterationArray(_measured);
        var warmupEntries = BuildIterationArray(_warmups);
        var timeoutPassed = timeoutGuard["passed"] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
        var measuredPassed = _measured.All(static item => item.Tscs.Passed && item.Go.Passed && item.Diff.Pass);
        var warmupsPassed = _warmups.All(static item => item.Tscs.Passed && item.Go.Passed && item.Diff.Pass);
        var pass = timeoutPassed && measuredPassed && warmupsPassed && _measured.Count == options.Iterations;

        return new JsonObject
        {
            ["schemaVersion"] = PinConstants.SchemaVersion,
            ["runId"] = runId,
            ["pass"] = pass,
            ["startedAtUtc"] = startedAtUtc,
            ["startedAtLocal"] = startedAtLocal,
            ["finishedAtUtc"] = finished.ToString("O"),
            ["finishedAtLocal"] = finished.ToLocalTime().ToString("O"),
            ["environment"] = environment.DeepClone(),
            ["configuration"] = new JsonObject
            {
                ["iterations"] = options.Iterations,
                ["warmup"] = options.Warmup,
                ["timeoutMs"] = options.TimeoutMs,
                ["cancelFillerLines"] = options.CancelFillerLines,
                ["cancelDelayMs"] = options.CancelDelayMs,
                ["rapidChars"] = options.RapidChars,
                ["runOrder"] = "alternating-serial",
                ["parallel"] = false,
                ["percentileMethod"] = "nearest-rank",
                ["artifactRoot"] = options.ArtifactRoot,
            },
            ["pins"] = pins.DeepClone(),
            ["artifacts"] = artifacts.DeepClone(),
            ["timeoutGuardSelfCheck"] = timeoutGuard.DeepClone(),
            ["totals"] = new JsonObject
            {
                ["iterationsRequested"] = options.Iterations,
                ["iterationsCompleted"] = _measured.Count,
                ["warmupsRequested"] = options.Warmup,
                ["warmupsCompleted"] = _warmups.Count,
                ["tscsPassed"] = _measured.Count(static item => item.Tscs.Passed),
                ["goPassed"] = _measured.Count(static item => item.Go.Passed),
                ["differentialPassed"] = _measured.Count(static item => item.Diff.Pass),
                ["warmupsPassed"] = _warmups.Count(static item => item.Tscs.Passed && item.Go.Passed && item.Diff.Pass),
                ["timeouts"] = _measured.Sum(static item => item.Tscs.Counters.Timeouts + item.Go.Counters.Timeouts),
                ["serverErrors"] = _measured.Sum(static item => item.Tscs.Counters.ServerErrorResponses + item.Go.Counters.ServerErrorResponses),
                ["criticalDifferences"] = _measured.Sum(static item => item.Diff.CriticalDifferences.Count),
                ["informationalDifferences"] = _measured.Sum(static item => item.Diff.InformationalDifferences.Count),
            },
            ["servers"] = new JsonObject
            {
                ["tscs"] = tscsSummary,
                ["go"] = goSummary,
            },
            ["iterations"] = measuredEntries,
            ["warmups"] = warmupEntries,
        };
    }

    private static JsonArray BuildIterationArray(IEnumerable<MeasuredIteration> iterations)
    {
        var array = new JsonArray();
        foreach (var item in iterations)
        {
            array.Add(new JsonObject
            {
                ["iterationId"] = item.IterationId,
                ["tscsPassed"] = item.Tscs.Passed,
                ["goPassed"] = item.Go.Passed,
                ["differentialPassed"] = item.Diff.Pass,
                ["canonicalEqual"] = item.Diff.CriticalDifferences.Count == 0,
                ["criticalDifferences"] = item.Diff.CriticalDifferences.Count,
                ["informationalDifferences"] = item.Diff.InformationalDifferences.Count,
                ["tscsDurationMs"] = Math.Round(item.Tscs.DurationMs, 4),
                ["goDurationMs"] = Math.Round(item.Go.DurationMs, 4),
                ["tscsProcessId"] = item.Tscs.ProcessId,
                ["goProcessId"] = item.Go.ProcessId,
                ["tscsEvidence"] = item.Tscs.ProtocolPath,
                ["goBaseline"] = item.Go.ProtocolPath,
            });
        }

        return array;
    }

    private static JsonObject BuildServerSummary(IEnumerable<ServerJourneyResult> results)
    {
        var list = results.ToArray();
        var counters = new CounterSnapshot();
        foreach (var result in list)
        {
            counters.Add(result.Counters);
        }

        var latency = new JsonObject();
        var latencyKeys = list.SelectMany(static result => result.LatencySamples.Keys)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static key => key, StringComparer.Ordinal);
        foreach (var key in latencyKeys)
        {
            var values = list.SelectMany(result =>
                result.LatencySamples.TryGetValue(key, out var samples) ? samples : []);
            var stats = LatencyStats.Create(values);
            if (stats is not null)
            {
                latency[key] = JsonDefaults.ToNode(stats);
            }
        }

        var cpuSamples = new List<double>();
        var peakWorkingSets = new List<long>();
        var beforeShutdownWorkingSets = new List<long>();
        foreach (var result in list)
        {
            var lastCpu = result.ResourceSamples.LastOrDefault(static sample => sample.CpuMs.HasValue);
            if (lastCpu?.CpuMs is { } cpu)
            {
                cpuSamples.Add(cpu);
            }

            var peak = result.ResourceSamples
                .Where(static sample => sample.PeakWorkingSetBytes.HasValue)
                .Select(static sample => sample.PeakWorkingSetBytes!.Value)
                .DefaultIfEmpty(0)
                .Max();
            if (peak > 0)
            {
                peakWorkingSets.Add(peak);
            }

            var beforeShutdown = result.ResourceSamples.LastOrDefault(static sample => sample.Label == "before_shutdown")
                ?.WorkingSetBytes;
            if (beforeShutdown.HasValue)
            {
                beforeShutdownWorkingSets.Add(beforeShutdown.Value);
            }
        }

        var lastCpuStat = LatencyStats.Create(cpuSamples);
        return new JsonObject
        {
            ["iterations"] = list.Length,
            ["passed"] = list.Count(static result => result.Passed),
            ["counters"] = JsonDefaults.ToNode(counters),
            ["latencyMs"] = latency,
            ["resources"] = new JsonObject
            {
                ["cpuSampledIterations"] = cpuSamples.Count,
                ["totalCpuMs"] = cpuSamples.Count == 0 ? 0 : Math.Round(cpuSamples.Sum(), 4),
                ["avgCpuMs"] = cpuSamples.Count == 0 ? 0 : Math.Round(cpuSamples.Average(), 4),
                ["cpuLatencyStats"] = lastCpuStat is null ? null : JsonDefaults.ToNode(lastCpuStat),
                ["maxPeakWorkingSetBytes"] = peakWorkingSets.Count == 0 ? 0 : peakWorkingSets.Max(),
                ["avgPeakWorkingSetBytes"] = peakWorkingSets.Count == 0 ? 0 : Math.Round(peakWorkingSets.Average(), 2),
                ["avgWorkingSetBeforeShutdownBytes"] = beforeShutdownWorkingSets.Count == 0
                    ? 0
                    : Math.Round(beforeShutdownWorkingSets.Average(), 2),
                ["allExited"] = list.All(static result => result.Exit is { Exited: true }),
                ["allResourceReclaimed"] = list.All(static result => result.Exit is { ResourceReclaimed: true }),
                ["forcedTreeCleanups"] = list.Count(static result => result.Exit is { ForcedTreeCleanup: true }),
                ["activeProcessesObservedBeforeDispose"] = list
                    .Where(static result => result.Exit?.ActiveProcesses.HasValue == true)
                    .Select(static result => result.Exit!.ActiveProcesses!.Value)
                    .DefaultIfEmpty(0)
                    .Max(),
            },
        };
    }

    private sealed record MeasuredIteration(
        string IterationId,
        ServerJourneyResult Tscs,
        ServerJourneyResult Go,
        DifferentialResult Diff);
}
