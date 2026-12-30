using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal sealed class WarmSessionDifferentialResult
{
    public List<WarmInformationalDifference> CriticalDifferences { get; } = [];
    public List<WarmInformationalDifference> InformationalDifferences { get; } = [];
    public bool Pass => CriticalDifferences.Count == 0;
}

internal static class WarmDifferentialComparer
{
    public static WarmDifferentialResult CompareRounds(WarmRoundResult tscs, WarmRoundResult go)
    {
        var critical = new List<WarmInformationalDifference>();
        var informational = new List<WarmInformationalDifference>();
        CompareNodes("canonical", tscs.Canonical, go.Canonical, critical);

        AddInfoIfDifferent(
            informational,
            "round.editSyncModes",
            BuildEditSyncModes(tscs),
            BuildEditSyncModes(go));
        AddInfoIfDifferent(
            informational,
            "round.diagnosticObservationMode",
            BuildObservationModeCounts(tscs),
            BuildObservationModeCounts(go));

        foreach (var stepName in new[]
                 {
                     "diagnostics.project-a.cross-error",
                     "diagnostics.project-a.completion-probe",
                     "diagnostics.project-a.model-restored",
                     "diagnostics.project-b.cross-error",
                     "diagnostics.project-b.catalog-restored",
                 })
        {
            AddInfoIfDifferent(
                informational,
                $"{stepName}.messageAndSource",
                BuildDiagnosticPresentation(FindStep(tscs, stepName)),
                BuildDiagnosticPresentation(FindStep(go, stepName)));
        }

        AddInfoIfDifferent(
            informational,
            "query.completion.presentation",
            BuildCompletionPresentation(FindStep(tscs, "query.completion.project-a")),
            BuildCompletionPresentation(FindStep(go, "query.completion.project-a")));
        AddInfoIfDifferent(
            informational,
            "query.signatureHelp.presentation",
            BuildSignaturePresentation(FindStep(tscs, "query.signatureHelp.project-a")),
            BuildSignaturePresentation(FindStep(go, "query.signatureHelp.project-a")));
        AddInfoIfDifferent(
            informational,
            "query.hover.text",
            FindStep(tscs, "health.hover.project-a")?.Details?["hoverText"]?.DeepClone(),
            FindStep(go, "health.hover.project-a")?.Details?["hoverText"]?.DeepClone());

        return new WarmDifferentialResult
        {
            RoundId = tscs.RoundId,
            Pass = tscs.Passed && go.Passed && critical.Count == 0,
            TscsPassed = tscs.Passed,
            GoPassed = go.Passed,
            CriticalDifferences = critical,
            InformationalDifferences = informational,
            TscsCanonical = (JsonObject)tscs.Canonical.DeepClone(),
            GoCanonical = (JsonObject)go.Canonical.DeepClone(),
        };
    }

    public static WarmSessionDifferentialResult CompareSessions(WarmSessionResult tscs, WarmSessionResult go)
    {
        var result = new WarmSessionDifferentialResult();
        CompareNodes("coldStart.canonical", tscs.ColdStart.Canonical, go.ColdStart.Canonical, result.CriticalDifferences);

        var tscsOpen = new JsonObject();
        foreach (var step in tscs.OpenSteps)
        {
            if (step.Canonical is not null)
            {
                tscsOpen[step.Name] = step.Canonical.DeepClone();
            }
        }

        var goOpen = new JsonObject();
        foreach (var step in go.OpenSteps)
        {
            if (step.Canonical is not null)
            {
                goOpen[step.Name] = step.Canonical.DeepClone();
            }
        }

        CompareNodes("open.canonical", tscsOpen, goOpen, result.CriticalDifferences);
        AddInfoIfDifferent(
            result.InformationalDifferences,
            "coldStart.capabilities.textDocumentSyncKind",
            JsonValue.Create(tscs.SyncKind),
            JsonValue.Create(go.SyncKind));
        AddInfoIfDifferent(
            result.InformationalDifferences,
            "coldStart.capabilities.diagnosticMode",
            JsonValue.Create(tscs.DiagnosticMode),
            JsonValue.Create(go.DiagnosticMode));
        AddInfoIfDifferent(
            result.InformationalDifferences,
            "transport.pushPullCounts",
            BuildPushPullCounts(tscs),
            BuildPushPullCounts(go));
        return result;
    }

    private static JsonObject BuildEditSyncModes(WarmRoundResult round)
    {
        var modes = new JsonObject();
        foreach (var step in round.Steps)
        {
            if (step.Details?["syncMode"] is JsonNode syncMode)
            {
                modes[step.Name] = syncMode.DeepClone();
            }
        }

        return modes;
    }

    private static JsonObject BuildObservationModeCounts(WarmRoundResult round)
    {
        var push = 0;
        var pull = 0;
        foreach (var step in round.Steps)
        {
            if (step.Category != "diagnostics" || step.Raw is not JsonObject raw)
            {
                continue;
            }

            var mode = JsonDefaults.GetString(raw["mode"]);
            if (mode == "push")
            {
                push++;
            }
            else if (mode == "pull")
            {
                pull++;
            }
        }

        return new JsonObject { ["pushSteps"] = push, ["pullSteps"] = pull };
    }

    private static JsonArray? BuildDiagnosticPresentation(WarmStepResult? step)
    {
        if (step?.Raw is not JsonObject raw || raw["observations"] is not JsonArray observations)
        {
            return null;
        }

        var items = new List<JsonObject>();
        foreach (var observationNode in observations)
        {
            if (observationNode is not JsonObject observation)
            {
                continue;
            }

            var path = JsonDefaults.GetString(observation["path"]);
            JsonArray? diagnostics = null;
            if (JsonDefaults.GetString(observation["mode"]) == "push" &&
                observation["notification"] is JsonObject notification &&
                notification["diagnostics"] is JsonArray pushItems)
            {
                diagnostics = pushItems;
            }
            else if (JsonDefaults.GetString(observation["mode"]) == "pull" &&
                     observation["result"] is JsonObject report &&
                     report["items"] is JsonArray pullItems)
            {
                diagnostics = pullItems;
            }

            if (diagnostics is null)
            {
                continue;
            }

            foreach (var diagnosticNode in diagnostics)
            {
                if (diagnosticNode is not JsonObject diagnostic)
                {
                    continue;
                }

                items.Add(new JsonObject
                {
                    ["path"] = path,
                    ["code"] = diagnostic["code"]?.DeepClone(),
                    ["message"] = diagnostic["message"]?.DeepClone(),
                    ["source"] = diagnostic["source"]?.DeepClone(),
                });
            }
        }

        return new JsonArray(items
            .OrderBy(node => JsonDefaults.GetString(node["path"]), StringComparer.Ordinal)
            .ThenBy(node => JsonDefaults.GetString(node["code"]), StringComparer.Ordinal)
            .ThenBy(node => JsonDefaults.GetString(node["message"]), StringComparer.Ordinal)
            .Select(static node => (JsonNode?)node.DeepClone())
            .ToArray());
    }

    private static JsonArray? BuildCompletionPresentation(WarmStepResult? step)
    {
        if (step?.Raw is null)
        {
            return null;
        }

        JsonArray? rawItems = step.Raw switch
        {
            JsonArray array => array,
            JsonObject obj when obj["items"] is JsonArray nested => nested,
            _ => null,
        };
        if (rawItems is null)
        {
            return null;
        }

        var items = new List<JsonObject>();
        foreach (var node in rawItems)
        {
            if (node is not JsonObject item)
            {
                continue;
            }

            var projection = new JsonObject
            {
                ["label"] = item["label"]?.DeepClone(),
                ["kind"] = item["kind"]?.DeepClone(),
                ["detail"] = item["detail"]?.DeepClone(),
                ["sortText"] = item["sortText"]?.DeepClone(),
                ["filterText"] = item["filterText"]?.DeepClone(),
                ["labelDetails"] = item["labelDetails"]?.DeepClone(),
                ["preselect"] = item["preselect"]?.DeepClone(),
                ["deprecated"] = item["deprecated"]?.DeepClone(),
                ["insertText"] = item["insertText"]?.DeepClone(),
                ["textEditText"] = item["textEditText"]?.DeepClone(),
                ["textEdit"] = item["textEdit"]?.DeepClone(),
            };
            items.Add(projection);
        }

        return new JsonArray(items
            .OrderBy(node => JsonDefaults.GetString(node["label"]), StringComparer.Ordinal)
            .Select(static node => (JsonNode?)node.DeepClone())
            .ToArray());
    }

    private static JsonArray? BuildSignaturePresentation(WarmStepResult? step)
    {
        if (step?.Raw is not JsonObject raw || raw["signatures"] is not JsonArray signatures)
        {
            return null;
        }

        var items = new List<JsonObject>();
        foreach (var node in signatures)
        {
            if (node is not JsonObject signature)
            {
                continue;
            }

            var parameters = new JsonArray();
            if (signature["parameters"] is JsonArray rawParameters)
            {
                foreach (var parameterNode in rawParameters)
                {
                    if (parameterNode is JsonObject parameter)
                    {
                        parameters.Add(new JsonObject
                        {
                            ["label"] = parameter["label"]?.DeepClone(),
                            ["documentation"] = parameter["documentation"]?.DeepClone(),
                            ["tags"] = parameter["tags"]?.DeepClone(),
                        });
                    }
                }
            }

            items.Add(new JsonObject
            {
                ["label"] = signature["label"]?.DeepClone(),
                ["documentation"] = signature["documentation"]?.DeepClone(),
                ["tags"] = signature["tags"]?.DeepClone(),
                ["parameters"] = parameters,
            });
        }

        return new JsonArray(items
            .OrderBy(node => JsonDefaults.GetString(node["label"]), StringComparer.Ordinal)
            .Select(static node => (JsonNode?)node.DeepClone())
            .ToArray());
    }

    private static JsonObject BuildPushPullCounts(WarmSessionResult session) => new()
    {
        ["diagnosticMode"] = session.DiagnosticMode,
        ["syncKind"] = session.SyncKind,
        ["pushNotifications"] = session.Counters.DiagnosticPushes,
        ["pullRequests"] = session.Counters.DiagnosticPulls,
        ["didChange"] = session.Counters.DidChange,
    };

    private static WarmStepResult? FindStep(WarmRoundResult round, string name) =>
        round.Steps.LastOrDefault(step => string.Equals(step.Name, name, StringComparison.Ordinal));

    private static void CompareNodes(
        string path,
        JsonNode? tscs,
        JsonNode? go,
        List<WarmInformationalDifference> differences)
    {
        if (tscs is null && go is null)
        {
            return;
        }

        if (tscs is null || go is null)
        {
            differences.Add(new WarmInformationalDifference(path, "missing", tscs?.DeepClone(), go?.DeepClone()));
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
                CompareNodes($"{path}.{name}", tscsObject[name], goObject[name], differences);
            }

            return;
        }

        if (tscs is JsonArray tscsArray && go is JsonArray goArray)
        {
            if (tscsArray.Count != goArray.Count)
            {
                differences.Add(new WarmInformationalDifference(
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

        if (JsonNode.DeepEquals(tscs, go) || tscs.ToJsonString() == go.ToJsonString())
        {
            return;
        }

        differences.Add(new WarmInformationalDifference(path, "value", tscs.DeepClone(), go.DeepClone()));
    }

    private static void AddInfoIfDifferent(
        List<WarmInformationalDifference> differences,
        string path,
        JsonNode? tscs,
        JsonNode? go)
    {
        if (JsonNode.DeepEquals(tscs, go))
        {
            return;
        }

        differences.Add(new WarmInformationalDifference(path, "informational", tscs?.DeepClone(), go?.DeepClone()));
    }
}
