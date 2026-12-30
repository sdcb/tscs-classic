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
