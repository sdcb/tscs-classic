using System.Text;
using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal static class WarmSelfTests
{
    public static (bool Passed, JsonObject Report) Run()
    {
        var checks = new JsonArray();
        var allPassed = true;
        void Check(string name, bool passed, string detail)
        {
            allPassed &= passed;
            checks.Add(new JsonObject
            {
                ["name"] = name,
                ["passed"] = passed,
                ["detail"] = detail,
            });
        }

        var stats = LatencyStats.Create(Enumerable.Range(1, 100).Select(static value => (double)value));
        Check(
            "nearest-rank-p50-p95-p99",
            stats is { Count: 100, P50Ms: 50, P95Ms: 95, P99Ms: 99 },
            $"p50={stats?.P50Ms}, p95={stats?.P95Ms}, p99={stats?.P99Ms}");

        const string uri = "file:///w/project-a/src/main.ts";
        Check(
            "stale-push-sequence-rejected",
            !DiagnosticCorrelation.IsFreshPush(sequence: 10, version: 7, expectedVersion: 7, afterSequence: 10),
            "sequence equal to dispatch barrier is rejected");
        Check(
            "stale-push-version-rejected",
            !DiagnosticCorrelation.IsFreshPush(sequence: 11, version: 6, expectedVersion: 7, afterSequence: 10),
            "previous document version is rejected even after the sequence barrier");
        Check(
            "versionless-push-rejected",
            !DiagnosticCorrelation.IsFreshPush(sequence: 11, version: null, expectedVersion: 7, afterSequence: 10),
            "versionless diagnostics cannot satisfy an open document wait");
        Check(
            "fresh-exact-push-accepted",
            DiagnosticCorrelation.IsFreshPush(sequence: 11, version: 7, expectedVersion: 7, afterSequence: 10),
            "fresh sequence and exact monotonic version accepted");

        var pushCases = new List<(long Sequence, string Uri, int? Version, bool Expected)>
        {
            (9, uri, 7, false),
            (11, uri, 6, false),
            (12, uri, 7, true),
            (13, "file:///w/project-b/src/app.ts", 7, false),
            (14, uri, null, false),
        };
        var accepted = pushCases.FirstOrDefault(candidate =>
            string.Equals(candidate.Uri, uri, StringComparison.Ordinal) &&
            DiagnosticCorrelation.IsFreshPush(candidate.Sequence, candidate.Version, 7, afterSequence: 10));
        Check(
            "old-diagnostic-cannot-satisfy-new-wait",
            accepted == pushCases[2],
            $"selected sequence={accepted.Sequence}, version={accepted.Version}");

        var unchanged = DiagnosticCorrelation.ValidatePullReport(new JsonObject { ["kind"] = "unchanged" });
        var missingItems = DiagnosticCorrelation.ValidatePullReport(new JsonObject { ["kind"] = "full" });
        var full = DiagnosticCorrelation.ValidatePullReport(new JsonObject
        {
            ["kind"] = "full",
            ["items"] = new JsonArray(),
        });
        Check("pull-unchanged-rejected", !unchanged.Valid, unchanged.Error ?? string.Empty);
        Check("pull-missing-items-rejected", !missingItems.Valid, missingItems.Error ?? string.Empty);
        Check("pull-full-items-accepted", full.Valid, "fresh full report accepted");

        const string oldText = "const value = 1;\n";
        const string newText = "const value = 12;\n";
        var edit = WarmText.ComputeEdit(oldText, newText);
        var rebuilt = oldText.Remove(
            Offset(oldText, edit.Range.Start),
            Offset(oldText, edit.Range.End) - Offset(oldText, edit.Range.Start));
        rebuilt = rebuilt.Insert(Offset(oldText, edit.Range.Start), edit.NewText);
        Check(
            "minimal-incremental-edit-roundtrip",
            rebuilt == newText && edit.Range.Start.Line == 0 && edit.Range.End.Line == 0,
            $"range={WarmProtocol.FormatRange(edit.Range)}, replacement='{edit.NewText}'");

        var fixture = new WarmFixture();
        var signatureMatch = fixture.MainAFixed.Contains("formatAccount(account, \"user:\")", StringComparison.Ordinal) &&
            fixture.CatalogBMutated.Contains("formatEntry(entry: CatalogEntry, tag: string)", StringComparison.Ordinal);
        Check("fixture-dependency-signatures", signatureMatch, "unsaved signature edits are wired into both projects");

        const string utf16Old = "export const glyph: string = \"😀\"; export const doubled: number = result + 1;\n";
        const string utf16New = "export const glyph: string = \"😀\"; export const doubled: number = result + 11;\n";
        var utf16Edit = WarmText.ComputeEdit(utf16Old, utf16New);
        var utf16LinePrefix = utf16Old[..utf16Edit.Range.Start.Character];
        var utf16ScalarCount = utf16LinePrefix.EnumerateRunes().Count();
        var utf16Rebuilt = utf16Old.Remove(
            Offset(utf16Old, utf16Edit.Range.Start),
            Offset(utf16Old, utf16Edit.Range.End) - Offset(utf16Old, utf16Edit.Range.Start));
        utf16Rebuilt = utf16Rebuilt.Insert(Offset(utf16Old, utf16Edit.Range.Start), utf16Edit.NewText);
        Check(
            "utf16-surrogate-pair-range",
            utf16Rebuilt == utf16New &&
            utf16LinePrefix.Length > utf16ScalarCount &&
            utf16Edit.Range.Start.Character == utf16LinePrefix.Length,
            $"utf16Units={utf16LinePrefix.Length}, scalars={utf16ScalarCount}, startCharacter={utf16Edit.Range.Start.Character}");

        const string localTelemetryLine = "[tscs-lsp] incremental:decision=Incremental,eligible=true,modules=5,parsed=5,checked=1,skipped=4,entries=1,observed=true,localReuse=experimental-enabled,localReuseApplied=true,activeComponents=1,skippedComponents=2,cyclic=0,fallbacks=none,planFallbacks=none,recovery=None,detail=none";
        var telemetryBatch = WarmTelemetryParser.Parse([localTelemetryLine]);
        Check(
            "telemetry-parser-local-reuse",
            telemetryBatch.Errors.Count == 0 && telemetryBatch.Records.Count == 1 &&
            telemetryBatch.Records[0] is
            {
                Decision: "Incremental",
                Eligible: true,
                Checked: 1,
                Skipped: 4,
                LocalReuseEnabled: true,
                LocalReuseApplied: true,
            },
            $"records={telemetryBatch.Records.Count}, errors={telemetryBatch.Errors.Count}");
        var telemetryValidation = telemetryBatch.Records.Count == 1
            ? WarmTelemetryValidator.Validate(
                "round-0001",
                1,
                "leaf.safe-edit",
                telemetryBatch.Records[0],
                new WarmTelemetryExpectation(
                    Decision: "Incremental",
                    Eligible: true,
                    LocalReuseApplied: true,
                    Modules: 5,
                    Parsed: 5,
                    Checked: 1,
                    Skipped: 4,
                    Entries: 1,
                    Observed: true,
                    ActiveComponents: 1,
                    SkippedComponents: 2,
                    Cyclic: 0,
                    Fallbacks: "none"))
            : null;
        Check(
            "telemetry-validator-match",
            telemetryValidation is { Passed: true } &&
            telemetryValidation.Checks.Any(static check => check.Contains("invariant.checked+skipped==modules", StringComparison.Ordinal)) &&
            telemetryValidation.Checks.Any(static check => check.Contains("observed=true", StringComparison.Ordinal)),
            telemetryValidation is { Passed: true }
                ? "all 17 telemetry fields and conservation invariants matched"
                : telemetryValidation?.Error ?? "validation unavailable");

        var incompleteFieldCounterexample = localTelemetryLine
            .Replace("modules=5,parsed=5", "modules=0,parsed=0", StringComparison.Ordinal)
            .Replace(
                "entries=1,observed=true",
                "entries=0,observed=false",
                StringComparison.Ordinal)
            .Replace(
                "activeComponents=1,skippedComponents=2",
                "activeComponents=0,skippedComponents=0",
                StringComparison.Ordinal);
        var incompleteFieldBatch = WarmTelemetryParser.Parse([incompleteFieldCounterexample]);
        var incompleteFieldValidation = incompleteFieldBatch.Records.Count == 1
            ? WarmTelemetryValidator.Validate(
                "round-0001",
                1,
                "leaf.safe-edit",
                incompleteFieldBatch.Records[0],
                new WarmTelemetryExpectation(
                    Decision: "Incremental",
                    Eligible: true,
                    LocalReuseApplied: true,
                    Modules: 5,
                    Parsed: 5,
                    Checked: 1,
                    Skipped: 4,
                    Entries: 1,
                    Observed: true,
                    ActiveComponents: 1,
                    SkippedComponents: 2,
                    Cyclic: 0,
                    Fallbacks: "none"))
            : null;
        Check(
            "audit-counterexample-incomplete-telemetry-fields-rejected",
            incompleteFieldValidation is { Passed: false } &&
            incompleteFieldValidation.Error?.Contains("entries", StringComparison.Ordinal) == true &&
            incompleteFieldValidation.Error?.Contains("observed", StringComparison.Ordinal) == true &&
            incompleteFieldValidation.Error?.Contains("activeComponents", StringComparison.Ordinal) == true &&
            incompleteFieldValidation.Error?.Contains("skippedComponents", StringComparison.Ordinal) == true,
            incompleteFieldValidation is { Passed: false }
                ? incompleteFieldValidation.Error ?? "counterexample rejected"
                : "old validator accepted modules=parsed=0, entries=0, observed=false, activeComponents=0, skippedComponents=0");

        var conservationCounterexample = localTelemetryLine
            .Replace("checked=1,skipped=4,entries=1", "checked=2,skipped=1,entries=2", StringComparison.Ordinal);
        var conservationBatch = WarmTelemetryParser.Parse([conservationCounterexample]);
        var conservationValidation = conservationBatch.Records.Count == 1
            ? WarmTelemetryValidator.Validate(
                "round-0001",
                1,
                "leaf.safe-edit",
                conservationBatch.Records[0],
                new WarmTelemetryExpectation(
                    Decision: "Incremental",
                    Eligible: true,
                    LocalReuseApplied: true,
                    Modules: 5,
                    Parsed: 5,
                    Checked: 2,
                    Skipped: 1,
                    Entries: 2,
                    Observed: true,
                    ActiveComponents: 1,
                    SkippedComponents: 2,
                    Cyclic: 0,
                    Fallbacks: "none"))
            : null;
        Check(
            "audit-counterexample-telemetry-conservation-rejected",
            conservationValidation is { Passed: false } &&
            conservationValidation.Error?.Contains("checked+skipped==modules", StringComparison.Ordinal) == true,
            conservationValidation is { Passed: false }
                ? conservationValidation.Error ?? "conservation counterexample rejected"
                : "validator accepted checked=2, skipped=1 with modules=5");

        const string counterexampleDiagnosticRange = "{\"start\":{\"line\":2,\"character\":48},\"end\":{\"line\":2,\"character\":59}}";
        var warmDiagnostic = new JsonObject
        {
            ["range"] = JsonNode.Parse(counterexampleDiagnosticRange),
            ["severity"] = 1,
            ["code"] = 2322,
            ["source"] = "tscs",
            ["message"] = "Type 'string' is not assignable to type 'number'.",
        };
        var coldDiagnostic = new JsonObject
        {
            ["range"] = JsonNode.Parse(counterexampleDiagnosticRange),
            ["severity"] = 1,
            ["code"] = 2322,
            ["source"] = "tscs",
            ["message"] = "Type 'number' is not assignable to type 'string'.",
        };
        const string counterexampleUri = "file:///w/project/src/alpha/leaf.ts";
        const string counterexamplePath = "project/src/alpha/leaf.ts";
        var warmByPath = new Dictionary<string, List<WarmDiagnosticRecord>>(StringComparer.Ordinal)
        {
            [counterexamplePath] = WarmProtocol.ParseDiagnostics(
                new JsonArray(warmDiagnostic),
                counterexampleUri,
                "/w"),
        };
        var coldByPath = new Dictionary<string, List<WarmDiagnosticRecord>>(StringComparer.Ordinal)
        {
            [counterexamplePath] = WarmProtocol.ParseDiagnostics(
                new JsonArray(coldDiagnostic),
                counterexampleUri,
                "/w"),
        };
        var legacyWarmCanonical = WarmProtocol.BuildBatchCanonical(warmByPath, [counterexamplePath]);
        var legacyColdCanonical = WarmProtocol.BuildBatchCanonical(coldByPath, [counterexamplePath]);
        var warmFullCanonical = WarmProtocol.BuildBatchFullCanonical(warmByPath, [counterexamplePath]);
        var coldFullCanonical = WarmProtocol.BuildBatchFullCanonical(coldByPath, [counterexamplePath]);
        var legacySignatureEqual = JsonNode.DeepEquals(legacyWarmCanonical, legacyColdCanonical);
        Check(
            "audit-counterexample-cold-legacy-signature-ignores-message",
            legacySignatureEqual,
            $"signatureOnlyCanonicalEqual={legacySignatureEqual}; message differs but signature canonical hides it");
        var messageComparison = WarmColdControl.CompareDiagnostics(
            legacyWarmCanonical,
            warmFullCanonical,
            legacyColdCanonical,
            coldFullCanonical);
        Check(
            "audit-counterexample-cold-message-mismatch-rejected",
            legacySignatureEqual &&
            !messageComparison.Passed &&
            messageComparison.SignatureCanonicalEqual &&
            !messageComparison.FullCanonicalEqual &&
            messageComparison.Error?.Contains("complete diagnostic fields", StringComparison.Ordinal) == true,
            messageComparison.Error ?? "message mismatch was not rejected");

        (JsonObject Signature, JsonObject Full) CanonicalFor(JsonObject diagnostic)
        {
            var byPath = new Dictionary<string, List<WarmDiagnosticRecord>>(StringComparer.Ordinal)
            {
                [counterexamplePath] = WarmProtocol.ParseDiagnostics(
                    new JsonArray(diagnostic),
                    counterexampleUri,
                    "/w"),
            };
            return (
                WarmProtocol.BuildBatchCanonical(byPath, [counterexamplePath]),
                WarmProtocol.BuildBatchFullCanonical(byPath, [counterexamplePath]));
        }

        var sourceMismatchDiagnostic = new JsonObject
        {
            ["range"] = JsonNode.Parse(counterexampleDiagnosticRange),
            ["severity"] = 1,
            ["code"] = 2322,
            ["source"] = "other",
            ["message"] = "Type 'string' is not assignable to type 'number'.",
        };
        var sourceMismatch = CanonicalFor(sourceMismatchDiagnostic);
        var sourceComparison = WarmColdControl.CompareDiagnostics(
            legacyWarmCanonical,
            warmFullCanonical,
            sourceMismatch.Signature,
            sourceMismatch.Full);
        Check(
            "audit-counterexample-cold-source-mismatch-rejected",
            !sourceComparison.Passed && sourceComparison.SignatureCanonicalEqual && !sourceComparison.FullCanonicalEqual,
            sourceComparison.Error ?? "source mismatch was not rejected");

        var tagsMismatchDiagnostic = new JsonObject
        {
            ["range"] = JsonNode.Parse(counterexampleDiagnosticRange),
            ["severity"] = 1,
            ["code"] = 2322,
            ["source"] = "tscs",
            ["message"] = "Type 'string' is not assignable to type 'number'.",
            ["tags"] = new JsonArray(1),
        };
        var tagsMismatch = CanonicalFor(tagsMismatchDiagnostic);
        var tagsComparison = WarmColdControl.CompareDiagnostics(
            legacyWarmCanonical,
            warmFullCanonical,
            tagsMismatch.Signature,
            tagsMismatch.Full);
        Check(
            "audit-counterexample-cold-extra-field-mismatch-rejected",
            !tagsComparison.Passed && tagsComparison.SignatureCanonicalEqual && !tagsComparison.FullCanonicalEqual,
            tagsComparison.Error ?? "tags mismatch was not rejected");

        var exactCold = CanonicalFor((JsonObject)warmDiagnostic.DeepClone());
        var exactComparison = WarmColdControl.CompareDiagnostics(
            legacyWarmCanonical,
            warmFullCanonical,
            exactCold.Signature,
            exactCold.Full);
        Check(
            "cold-full-fields-positive-exact-match",
            exactComparison is { Passed: true, SignatureCanonicalEqual: true, FullCanonicalEqual: true, Error: null },
            exactComparison.Error ?? "exact diagnostic full fields matched");

        const string fallbackTelemetryLine = "[tscs-lsp] incremental:decision=FullRebuild,eligible=false,modules=5,parsed=5,checked=5,skipped=0,entries=4,observed=true,localReuse=experimental-enabled,localReuseApplied=false,activeComponents=0,skippedComponents=0,cyclic=0,fallbacks=GraphCaptureUnsupported:1,planFallbacks=none,recovery=None,detail=parse-errors";
        var fallbackBatch = WarmTelemetryParser.Parse([fallbackTelemetryLine]);
        var fallbackRecord = fallbackBatch.Records.Count == 1 ? fallbackBatch.Records[0] : null;
        var fallbackValidation = fallbackRecord is null
            ? null
            : WarmTelemetryValidator.Validate(
                "round-0001",
                1,
                "parse.error",
                fallbackRecord,
                new WarmTelemetryExpectation(
                    Decision: "FullRebuild",
                    Eligible: false,
                    LocalReuseApplied: false,
                    Modules: 5,
                    Parsed: 5,
                    Checked: 5,
                    Skipped: 0,
                    Entries: 4,
                    Observed: true,
                    ActiveComponents: 0,
                    SkippedComponents: 0,
                    Cyclic: 0,
                    Fallbacks: "GraphCaptureUnsupported:1",
                    Recovery: "None",
                    Detail: "parse-errors"));
        Check(
            "telemetry-fallback-reason",
            fallbackRecord is not null &&
            fallbackValidation is { Passed: true } &&
            JsonDefaults.GetInt(fallbackRecord.ToJson()["fallbacks"]?["GraphCaptureUnsupported"]) == 1,
            fallbackValidation is { Passed: true }
                ? "fallback reason GraphCaptureUnsupported:1 parsed and validated"
                : fallbackValidation?.Error ?? "fallback telemetry did not match");

        var defaultManifest = fixture.BuildManifest();
        Check(
            "default-two-module-fixture",
            defaultManifest["projects"] is JsonArray { Count: 2 } &&
            defaultManifest["files"] is JsonArray { Count: 6 },
            "default fixture keeps project-a and project-b with six baseline files");

        var connected = WarmScenarioCatalog.Create(WarmScenarioNames.Connected);
        var components = WarmScenarioCatalog.Create(WarmScenarioNames.Components);
        const string baselineTelemetryLine = "[tscs-lsp] incremental:decision=Baseline,eligible=true,modules=4,parsed=4,checked=4,skipped=0,entries=4,observed=true,localReuse=experimental-enabled,localReuseApplied=false,activeComponents=0,skippedComponents=0,cyclic=0,fallbacks=none,planFallbacks=none,recovery=None,detail=none";
        var baselineBatch = WarmTelemetryParser.Parse([baselineTelemetryLine]);
        var baselineValidation = baselineBatch.Records.Count == 1
            ? WarmTelemetryValidator.Validate(
                "open",
                1,
                "baseline",
                baselineBatch.Records[0],
                components.BaselineTelemetryExpectation)
            : null;
        Check(
            "baseline-telemetry-complete-fields-positive",
            baselineValidation is { Passed: true },
            baselineValidation?.Error ?? "baseline full-field telemetry matched");
        Check(
            "scenario-connected-catalog",
            connected.OpenOrder.Count == 5 &&
            connected.Steps.Any(static step =>
                step.Name == "leaf.safe-edit" &&
                step.Telemetry.LocalReuseApplied &&
                step.Telemetry.Checked == 1 &&
                step.Telemetry.Skipped == 4 &&
                step.VerifyUtf16Range) &&
            connected.Steps.Any(static step =>
                step.Name == "api.invalidation" &&
                !step.Telemetry.LocalReuseApplied &&
                step.Expectations.Count == 1) &&
            connected.Steps.Any(static step =>
                step.Name == "parse.error" &&
                step.Telemetry.Fallbacks == "GraphCaptureUnsupported:1") &&
            connected.Steps.Any(static step =>
                step.Name == "parse.recovery" &&
                step.Telemetry.Fallbacks == "SessionIneligible:1"),
            $"openOrder={connected.OpenOrder.Count}, steps={connected.Steps.Count}");
        Check(
            "scenario-components-catalog",
            components.OpenOrder.Count == 4 &&
            components.BaselineFiles.Keys.Count(static key => key.StartsWith("project/src/alpha/", StringComparison.Ordinal)) == 2 &&
            components.BaselineFiles.Keys.Count(static key => key.StartsWith("project/src/beta/", StringComparison.Ordinal)) == 2 &&
            components.Steps.Any(static step =>
                step.Name == "beta.leaf-while-alpha-errored" &&
                step.Telemetry.LocalReuseApplied &&
                step.Expectations.Count == 1) &&
            components.Steps.Any(static step =>
                step.Name == "alpha.api.invalidation" &&
                !step.Telemetry.LocalReuseApplied &&
                step.Telemetry.Checked == 2 &&
                step.Telemetry.Skipped == 2),
            $"openOrder={components.OpenOrder.Count}, steps={components.Steps.Count}");

        return (allPassed, new JsonObject
        {
            ["passed"] = allPassed,
            ["checks"] = checks,
        });
    }

    private static int Offset(string text, LspPosition position)
    {
        var line = 0;
        var offset = 0;
        while (line < position.Line && offset < text.Length)
        {
            if (text[offset++] == '\n')
            {
                line++;
            }
        }

        return Math.Clamp(offset + position.Character, 0, text.Length);
    }
}
