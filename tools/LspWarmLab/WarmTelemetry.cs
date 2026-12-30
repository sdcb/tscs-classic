using System.Globalization;
using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal sealed record WarmTelemetryExpectation(
    string Decision,
    bool Eligible,
    bool LocalReuseApplied,
    int Modules,
    int Parsed,
    int Checked,
    int Skipped,
    int Entries,
    bool Observed,
    int ActiveComponents,
    int SkippedComponents,
    int Cyclic,
    string Fallbacks,
    string PlanFallbacks = "none",
    string Recovery = "None",
    string Detail = "none");

internal sealed class WarmTelemetryRecord
{
    private static readonly string[] RequiredFieldNames =
    [
        "decision",
        "eligible",
        "modules",
        "parsed",
        "checked",
        "skipped",
        "entries",
        "observed",
        "localReuse",
        "localReuseApplied",
        "activeComponents",
        "skippedComponents",
        "cyclic",
        "fallbacks",
        "planFallbacks",
        "recovery",
        "detail",
    ];

    private WarmTelemetryRecord(
        int lineNumber,
        string rawLine,
        IReadOnlyDictionary<string, string> fields)
    {
        LineNumber = lineNumber;
        RawLine = rawLine;
        Fields = fields;
        Decision = GetString(fields, "decision");
        Eligible = GetBool(fields, "eligible");
        Modules = GetInt(fields, "modules");
        Parsed = GetInt(fields, "parsed");
        Checked = GetInt(fields, "checked");
        Skipped = GetInt(fields, "skipped");
        Entries = GetInt(fields, "entries");
        Observed = GetBool(fields, "observed");
        LocalReuseEnabled = fields.TryGetValue("localReuse", out var localReuse) &&
            string.Equals(localReuse, "experimental-enabled", StringComparison.Ordinal);
        LocalReuseApplied = GetBool(fields, "localReuseApplied");
        ActiveComponents = GetInt(fields, "activeComponents");
        SkippedComponents = GetInt(fields, "skippedComponents");
        Cyclic = GetInt(fields, "cyclic");
        Fallbacks = GetString(fields, "fallbacks");
        PlanFallbacks = GetString(fields, "planFallbacks");
        Recovery = GetString(fields, "recovery");
        Detail = GetString(fields, "detail");
    }

    public int LineNumber { get; }
    public string RawLine { get; }
    public IReadOnlyDictionary<string, string> Fields { get; }
    public string Decision { get; }
    public bool? Eligible { get; }
    public int? Modules { get; }
    public int? Parsed { get; }
    public int? Checked { get; }
    public int? Skipped { get; }
    public int? Entries { get; }
    public bool? Observed { get; }
    public bool LocalReuseEnabled { get; }
    public bool? LocalReuseApplied { get; }
    public int? ActiveComponents { get; }
    public int? SkippedComponents { get; }
    public int? Cyclic { get; }
    public string Fallbacks { get; }
    public string PlanFallbacks { get; }
    public string Recovery { get; }
    public string Detail { get; }
    public IReadOnlyList<string> MissingRequiredFields =>
        RequiredFieldNames.Where(fieldName => !Fields.ContainsKey(fieldName)).ToArray();

    public static WarmTelemetryRecord? TryParse(string line, int lineNumber, out string? error)
    {
        error = null;
        const string marker = "incremental:";
        var markerIndex = line.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            return null;
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var payload = line[(markerIndex + marker.Length)..];
        foreach (var segment in payload.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = segment.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                error = $"line {lineNumber}: telemetry segment '{segment}' has no key=value pair";
                return null;
            }

            var key = segment[..equals].Trim();
            var value = segment[(equals + 1)..].Trim();
            if (key.Length == 0 || fields.ContainsKey(key))
            {
                error = $"line {lineNumber}: invalid or duplicate telemetry key '{key}'";
                return null;
            }

            fields.Add(key, value);
        }

        if (!fields.ContainsKey("decision"))
        {
            error = $"line {lineNumber}: telemetry is missing decision";
            return null;
        }

        return new WarmTelemetryRecord(lineNumber, line, fields);
    }

    public JsonObject ToJson()
    {
        var fields = new JsonObject();
        foreach (var pair in Fields.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            fields[pair.Key] = pair.Value;
        }

        return new JsonObject
        {
            ["lineNumber"] = LineNumber,
            ["rawLine"] = RawLine,
            ["decision"] = Decision,
            ["eligible"] = Eligible,
            ["modules"] = Modules,
            ["parsed"] = Parsed,
            ["checked"] = Checked,
            ["skipped"] = Skipped,
            ["entries"] = Entries,
            ["observed"] = Observed,
            ["localReuseEnabled"] = LocalReuseEnabled,
            ["localReuseApplied"] = LocalReuseApplied,
            ["activeComponents"] = ActiveComponents,
            ["skippedComponents"] = SkippedComponents,
            ["cyclic"] = Cyclic,
            ["fallbacksText"] = Fallbacks,
            ["planFallbacksText"] = PlanFallbacks,
            ["recovery"] = Recovery,
            ["detail"] = Detail,
            ["fallbacks"] = ParseCountMap(Fallbacks),
            ["planFallbacks"] = ParseCountMap(PlanFallbacks),
            ["missingRequiredFields"] = new JsonArray(MissingRequiredFields
                .Select(static field => (JsonNode?)JsonValue.Create(field))
                .ToArray()),
            ["fields"] = fields,
        };
    }

    private static JsonObject ParseCountMap(string text)
    {
        var result = new JsonObject();
        if (string.IsNullOrEmpty(text) || string.Equals(text, "none", StringComparison.Ordinal))
        {
            return result;
        }

        foreach (var item in text.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = item.LastIndexOf(':');
            if (separator <= 0 ||
                !int.TryParse(item[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            {
                continue;
            }

            result[item[..separator]] = count;
        }

        return result;
    }

    private static string GetString(IReadOnlyDictionary<string, string> fields, string key) =>
        fields.TryGetValue(key, out var value) ? value : string.Empty;

    private static bool? GetBool(IReadOnlyDictionary<string, string> fields, string key) =>
        fields.TryGetValue(key, out var value) && bool.TryParse(value, out var parsed) ? parsed : null;

    private static int? GetInt(IReadOnlyDictionary<string, string> fields, string key) =>
        fields.TryGetValue(key, out var value) &&
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
}

internal sealed class WarmTelemetryBatch
{
    public List<WarmTelemetryRecord> Records { get; } = [];
    public List<string> Errors { get; } = [];
}

internal static class WarmTelemetryParser
{
    public static WarmTelemetryBatch Parse(IEnumerable<string> lines)
    {
        var batch = new WarmTelemetryBatch();
        var lineNumber = 0;
        foreach (var line in lines)
        {
            lineNumber++;
            var record = WarmTelemetryRecord.TryParse(line, lineNumber, out var error);
            if (error is not null)
            {
                batch.Errors.Add(error);
            }
            else if (record is not null)
            {
                batch.Records.Add(record);
            }
        }

        return batch;
    }
}

internal sealed class WarmTelemetryValidation
{
    public required string RoundId { get; init; }
    public required int ProcessRound { get; init; }
    public required string StepName { get; init; }
    public required WarmTelemetryExpectation Expectation { get; init; }
    public required WarmTelemetryRecord Record { get; init; }
    public required List<string> Checks { get; init; }
    public required bool Passed { get; init; }
    public string? Error { get; init; }

    public JsonObject ToJson()
    {
        var checks = new JsonArray();
        foreach (var check in Checks)
        {
            checks.Add(check);
        }

        return new JsonObject
        {
            ["roundId"] = RoundId,
            ["processRound"] = ProcessRound,
            ["stepName"] = StepName,
            ["passed"] = Passed,
            ["error"] = Error,
            ["expectation"] = new JsonObject
            {
                ["decision"] = Expectation.Decision,
                ["eligible"] = Expectation.Eligible,
                ["localReuseApplied"] = Expectation.LocalReuseApplied,
                ["modules"] = Expectation.Modules,
                ["parsed"] = Expectation.Parsed,
                ["checked"] = Expectation.Checked,
                ["skipped"] = Expectation.Skipped,
                ["entries"] = Expectation.Entries,
                ["observed"] = Expectation.Observed,
                ["activeComponents"] = Expectation.ActiveComponents,
                ["skippedComponents"] = Expectation.SkippedComponents,
                ["cyclic"] = Expectation.Cyclic,
                ["fallbacks"] = Expectation.Fallbacks,
                ["planFallbacks"] = Expectation.PlanFallbacks,
                ["recovery"] = Expectation.Recovery,
                ["detail"] = Expectation.Detail,
            },
            ["telemetry"] = Record.ToJson(),
            ["checks"] = checks,
        };
    }
}

internal static class WarmTelemetryValidator
{
    public static WarmTelemetryValidation Validate(
        string roundId,
        int processRound,
        string stepName,
        WarmTelemetryRecord record,
        WarmTelemetryExpectation expectation)
    {
        var checks = new List<string>();
        var errors = new List<string>();
        void Check(string name, object? actual, object? expected)
        {
            var passed = Equals(actual, expected);
            checks.Add(passed
                ? $"{name}={Format(actual)} matched"
                : $"{name}={Format(actual)} expected {Format(expected)}");
            if (!passed)
            {
                errors.Add($"{name}: expected {Format(expected)}, got {Format(actual)}");
            }
        }

        void Invariant(string name, bool passed, string detail)
        {
            checks.Add($"{name}: {(passed ? "matched" : "violated")} ({detail})");
            if (!passed)
            {
                errors.Add($"{name}: {detail}");
            }
        }

        Check("decision", record.Decision, expectation.Decision);
        Check("eligible", record.Eligible, expectation.Eligible);
        Check("localReuseEnabled", record.LocalReuseEnabled, true);
        Check("localReuseApplied", record.LocalReuseApplied, expectation.LocalReuseApplied);
        Check("modules", record.Modules, expectation.Modules);
        Check("parsed", record.Parsed, expectation.Parsed);
        Check("checked", record.Checked, expectation.Checked);
        Check("skipped", record.Skipped, expectation.Skipped);
        Check("entries", record.Entries, expectation.Entries);
        Check("observed", record.Observed, expectation.Observed);
        Check("activeComponents", record.ActiveComponents, expectation.ActiveComponents);
        Check("skippedComponents", record.SkippedComponents, expectation.SkippedComponents);
        Check("cyclic", record.Cyclic, expectation.Cyclic);
        Check("fallbacks", record.Fallbacks, expectation.Fallbacks);
        Check("planFallbacks", record.PlanFallbacks, expectation.PlanFallbacks);
        Check("recovery", record.Recovery, expectation.Recovery);
        Check("detail", record.Detail, expectation.Detail);

        var missingFields = record.MissingRequiredFields;
        Invariant(
            "invariant.requiredFieldsPresent",
            missingFields.Count == 0,
            missingFields.Count == 0
                ? "all 17 telemetry fields present"
                : $"missing {string.Join(',', missingFields)}");
        var completeCounts = record.Modules.HasValue &&
            record.Parsed.HasValue &&
            record.Checked.HasValue &&
            record.Skipped.HasValue &&
            record.Entries.HasValue &&
            record.ActiveComponents.HasValue &&
            record.SkippedComponents.HasValue &&
            record.Cyclic.HasValue;
        if (!completeCounts)
        {
            Invariant("invariant.countsParse", false, "one or more numeric telemetry fields are missing or malformed");
        }
        else
        {
            var modules = record.Modules!.Value;
            var parsed = record.Parsed!.Value;
            var checkedFiles = record.Checked!.Value;
            var skippedFiles = record.Skipped!.Value;
            var entries = record.Entries!.Value;
            var activeComponents = record.ActiveComponents!.Value;
            var skippedComponents = record.SkippedComponents!.Value;
            var cyclic = record.Cyclic!.Value;
            Invariant(
                "invariant.nonNegativeCounts",
                modules > 0 && parsed >= 0 && checkedFiles >= 0 && skippedFiles >= 0 &&
                entries >= 0 && activeComponents >= 0 && skippedComponents >= 0 && cyclic >= 0,
                $"modules={modules}, parsed={parsed}, checked={checkedFiles}, skipped={skippedFiles}, entries={entries}, active={activeComponents}, skippedComponents={skippedComponents}, cyclic={cyclic}");
            Invariant(
                "invariant.modules==parsed",
                modules == parsed,
                $"modules={modules}, parsed={parsed}");
            Invariant(
                "invariant.checked+skipped==modules",
                checkedFiles + skippedFiles == modules,
                $"checked={checkedFiles}, skipped={skippedFiles}, modules={modules}");
            Invariant(
                "invariant.cyclic<=activeComponents",
                cyclic <= activeComponents,
                $"cyclic={cyclic}, activeComponents={activeComponents}");
            Invariant(
                "invariant.skippedComponentsConserveSkippedFiles",
                (skippedFiles == 0) == (skippedComponents == 0),
                $"skipped={skippedFiles}, skippedComponents={skippedComponents}");
            Invariant(
                "invariant.localReuseAppliedShape",
                record.LocalReuseApplied != true ||
                (string.Equals(record.Decision, "Incremental", StringComparison.Ordinal) &&
                 checkedFiles >= 1 && skippedFiles > 0 && record.Observed == true),
                $"decision={record.Decision}, localReuseApplied={Format(record.LocalReuseApplied)}, checked={checkedFiles}, skipped={skippedFiles}, observed={Format(record.Observed)}");
            Invariant(
                "invariant.ineligibleCannotApplyLocalReuse",
                record.Eligible != false || record.LocalReuseApplied == false,
                $"eligible={Format(record.Eligible)}, localReuseApplied={Format(record.LocalReuseApplied)}");
        }

        Invariant(
            "invariant.observedCheckEntries",
            record.Observed == true,
            $"observed={Format(record.Observed)} must be true for recorded checker entries");
        return new WarmTelemetryValidation
        {
            RoundId = roundId,
            ProcessRound = processRound,
            StepName = stepName,
            Expectation = expectation,
            Record = record,
            Checks = checks,
            Passed = errors.Count == 0,
            Error = errors.Count == 0 ? null : string.Join("; ", errors),
        };
    }

    private static string Format(object? value) => value switch
    {
        null => "<null>",
        bool boolean => boolean ? "true" : "false",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };
}

internal sealed class WarmColdControlResult
{
    public required string StepName { get; init; }
    public int ProcessRound { get; init; }
    public bool Passed { get; init; }
    public string? Error { get; init; }
    public double DurationMs { get; init; }
    public int? ProcessId { get; init; }
    public int? SyncKind { get; init; }
    public string? DiagnosticMode { get; init; }
    public string? WorkspacePath { get; init; }
    public string? ProtocolPath { get; init; }
    public string? StderrPath { get; init; }
    public string? EvidencePath { get; init; }
    public JsonObject? WarmCanonical { get; init; }
    public JsonObject? ColdCanonical { get; init; }
    public JsonObject? WarmFullCanonical { get; init; }
    public JsonObject? ColdFullCanonical { get; init; }
    public bool SignatureCanonicalEqual { get; init; }
    public bool FullCanonicalEqual { get; init; }
    public IReadOnlyDictionary<string, string>? OverlaySha256 { get; init; }
    public ProcessExitRecord? Exit { get; init; }

    public JsonObject ToJson()
    {
        var overlayHashes = new JsonObject();
        if (OverlaySha256 is not null)
        {
            foreach (var pair in OverlaySha256.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                overlayHashes[pair.Key] = pair.Value;
            }
        }

        return new JsonObject
        {
            ["stepName"] = StepName,
            ["processRound"] = ProcessRound,
            ["passed"] = Passed,
            ["error"] = Error,
            ["durationMs"] = Math.Round(DurationMs, 4),
            ["processId"] = ProcessId,
            ["syncKind"] = SyncKind,
            ["diagnosticMode"] = DiagnosticMode,
            ["workspacePath"] = WorkspacePath,
            ["protocolPath"] = ProtocolPath,
            ["stderrPath"] = StderrPath,
            ["evidencePath"] = EvidencePath,
            ["overlaySha256"] = overlayHashes,
            ["warmCanonical"] = WarmCanonical?.DeepClone(),
            ["coldCanonical"] = ColdCanonical?.DeepClone(),
            ["signatureCanonicalEqual"] = SignatureCanonicalEqual,
            ["warmFullCanonical"] = WarmFullCanonical?.DeepClone(),
            ["coldFullCanonical"] = ColdFullCanonical?.DeepClone(),
            ["fullCanonicalEqual"] = FullCanonicalEqual,
            ["exit"] = Exit is null ? null : JsonDefaults.ToNode(Exit),
        };
    }
}

internal sealed class WarmScenarioReport
{
    public required string Scenario { get; init; }
    public required string ProjectKey { get; init; }
    public required string StderrPath { get; init; }
    public required WarmTelemetryBatch Telemetry { get; init; }
    public required List<WarmTelemetryValidation> Validations { get; init; }
    public required List<WarmColdControlResult> ColdControls { get; init; }
    public required bool Passed { get; init; }
    public string? Error { get; init; }
    public int BaselineLineCount { get; init; }
    public int EditLineCount { get; init; }

    public JsonObject ToJson()
    {
        var records = new JsonArray();
        foreach (var record in Telemetry.Records)
        {
            records.Add(record.ToJson());
        }

        var validations = new JsonArray();
        foreach (var validation in Validations)
        {
            validations.Add(validation.ToJson());
        }

        var coldControls = new JsonArray();
        foreach (var coldControl in ColdControls)
        {
            coldControls.Add(coldControl.ToJson());
        }

        var parseErrors = new JsonArray();
        foreach (var error in Telemetry.Errors)
        {
            parseErrors.Add(error);
        }

        return new JsonObject
        {
            ["scenario"] = Scenario,
            ["projectKey"] = ProjectKey,
            ["passed"] = Passed,
            ["error"] = Error,
            ["stderrPath"] = StderrPath,
            ["telemetryLineCount"] = Telemetry.Records.Count,
            ["baselineLineCount"] = BaselineLineCount,
            ["editLineCount"] = EditLineCount,
            ["parseErrors"] = parseErrors,
            ["telemetry"] = records,
            ["validations"] = validations,
            ["coldControls"] = coldControls,
        };
    }
}
