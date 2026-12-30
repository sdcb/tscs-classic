using System.Text.Json;

namespace TypeScriptCS.IncrementalObserver;

internal static class ScenarioAssertions
{
    internal static IReadOnlyList<AssertionObservation> ForLocalEdit(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var assertions = new List<AssertionObservation>();
        assertions.Add(Check("local-edit-remains-clean", warm.All(static generation => generation.Compilation.DiagnosticCounts.Errors == 0),
            $"coldErrors={cold.All(static generation => generation.DiagnosticCounts.Errors == 0)} warmGenerations={warm.Count}"));
        for (var generation = 1; generation < warm.Count; generation++)
        {
            var reuse = warm[generation].ParseReuse;
            var main = File(reuse, "src/main.ts");
            var api = File(reuse, "src/api.ts");
            assertions.Add(Check($"local-edit-generation-{generation}-reparses-only-main",
                reuse is not null && reuse.ReparsedCount == 1 && reuse.AddedCount == 0 && reuse.DeletedCount == 0 &&
                reuse.ReusedCount == reuse.CurrentFileCount - 1 && main?.Status == "reparsed" && api?.Status == "reused",
                FormatReuse(reuse)));
            assertions.Add(Check($"local-edit-generation-{generation}-diagnostics-stable",
                diffs[generation].AddedSincePrevious.Count == 0 && diffs[generation].RemovedSincePrevious.Count == 0,
                $"added={diffs[generation].AddedSincePrevious.Count} removed={diffs[generation].RemovedSincePrevious.Count}"));
        }

        return assertions;
    }

    internal static IReadOnlyList<AssertionObservation> ForApiEdit(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var assertions = new List<AssertionObservation>
        {
            Check("api-edit-break-produces-consumer-error",
                warm[1].Compilation.DiagnosticCounts.Errors > 0 && HasErrorAt(warm[1].Compilation, "src/main.ts"),
                $"errors={warm[1].Compilation.DiagnosticCounts.Errors} mainError={HasErrorAt(warm[1].Compilation, "src/main.ts")}"),
            Check("api-edit-unchanged-consumers-reuse-syntax",
                File(warm[1].ParseReuse, "src/core.ts")?.Status == "reparsed" &&
                File(warm[1].ParseReuse, "src/api.ts")?.Status == "reused" &&
                File(warm[1].ParseReuse, "src/main.ts")?.Status == "reused",
                FormatReuse(warm[1].ParseReuse)),
            Check("api-edit-break-adds-diagnostic", diffs[1].AddedSincePrevious.Count > 0,
                $"added={diffs[1].AddedSincePrevious.Count}"),
            Check("api-edit-recovery-is-clean", warm[2].Compilation.DiagnosticCounts.Errors == 0 && diffs[2].RemovedSincePrevious.Count > 0,
                $"errors={warm[2].Compilation.DiagnosticCounts.Errors} removed={diffs[2].RemovedSincePrevious.Count}"),
            Check("api-edit-recovery-reuses-consumers",
                File(warm[2].ParseReuse, "src/core.ts")?.Status == "reparsed" &&
                File(warm[2].ParseReuse, "src/api.ts")?.Status == "reused" &&
                File(warm[2].ParseReuse, "src/main.ts")?.Status == "reused",
                FormatReuse(warm[2].ParseReuse)),
        };
        assertions.Add(Check("api-edit-cold-baseline-has-matching-error", HasErrorAt(cold[1], "src/main.ts"), FormatErrors(cold[1])));
        return assertions;
    }

    internal static IReadOnlyList<AssertionObservation> ForDependencyChain(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var assertions = new List<AssertionObservation>
        {
            Check("dependency-chain-break-reports-leaf-consumer-error",
                warm[1].Compilation.DiagnosticCounts.Errors > 0 && HasErrorAt(warm[1].Compilation, "src/chain/level1.ts"),
                FormatErrors(warm[1].Compilation)),
            Check("dependency-chain-reuses-unchanged-chain-members",
                File(warm[1].ParseReuse, "src/chain/level3.ts")?.Status == "reparsed" &&
                File(warm[1].ParseReuse, "src/chain/level2.ts")?.Status == "reused" &&
                File(warm[1].ParseReuse, "src/chain/level1.ts")?.Status == "reused" &&
                File(warm[1].ParseReuse, "src/cycle/consumer.ts")?.Status == "reused",
                FormatReuse(warm[1].ParseReuse)),
            Check("dependency-chain-propagates-to-cold-baseline", HasErrorAt(cold[1], "src/chain/level1.ts"), FormatErrors(cold[1])),
            Check("dependency-chain-recovers-cleanly",
                warm[2].Compilation.DiagnosticCounts.Errors == 0 && diffs[2].RemovedSincePrevious.Count > 0 &&
                File(warm[2].ParseReuse, "src/chain/level1.ts")?.Status == "reused",
                $"errors={warm[2].Compilation.DiagnosticCounts.Errors} removed={diffs[2].RemovedSincePrevious.Count}"),
        };
        return assertions;
    }

    internal static IReadOnlyList<AssertionObservation> ForCycle(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var assertions = new List<AssertionObservation>
        {
            Check("cycle-break-reports-unchanged-consumer-error",
                warm[1].Compilation.DiagnosticCounts.Errors > 0 && HasErrorAt(warm[1].Compilation, "src/cycle/consumer.ts"),
                FormatErrors(warm[1].Compilation)),
            Check("cycle-break-reuses-peer-and-consumer-syntax",
                File(warm[1].ParseReuse, "src/cycle/b.ts")?.Status == "reparsed" &&
                File(warm[1].ParseReuse, "src/cycle/a.ts")?.Status == "reused" &&
                File(warm[1].ParseReuse, "src/cycle/consumer.ts")?.Status == "reused",
                FormatReuse(warm[1].ParseReuse)),
            Check("cycle-break-propagates-to-cold-baseline", HasErrorAt(cold[1], "src/cycle/consumer.ts"), FormatErrors(cold[1])),
            Check("cycle-recovers-cleanly",
                warm[2].Compilation.DiagnosticCounts.Errors == 0 && diffs[2].RemovedSincePrevious.Count > 0 &&
                File(warm[2].ParseReuse, "src/cycle/a.ts")?.Status == "reused" &&
                File(warm[2].ParseReuse, "src/cycle/consumer.ts")?.Status == "reused",
                $"errors={warm[2].Compilation.DiagnosticCounts.Errors} removed={diffs[2].RemovedSincePrevious.Count}"),
        };
        return assertions;
    }

    internal static IReadOnlyList<AssertionObservation> ForAddDeleteModify(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var modified = warm[1];
        var deleted = warm[2];
        var restored = warm[3];
        var added = warm[4];
        var deletedGenerated = warm[5];
        var assertions = new List<AssertionObservation>
        {
            Check("add-delete-modify-modified-file-errors",
                modified.Compilation.DiagnosticCounts.Errors > 0 && HasErrorAt(modified.Compilation, "src/features/feature.ts"),
                FormatErrors(modified.Compilation)),
            Check("add-delete-modify-delete-prunes-file-and-breaks-import",
                deleted.ParseReuse is not null && deleted.ParseReuse.DeletedCount == 1 &&
                !deleted.Compilation.ProjectFiles.Contains("src/features/feature.ts", StringComparer.Ordinal) &&
                deleted.Compilation.ProjectFiles.Count == modified.Compilation.ProjectFiles.Count - 1 &&
                HasErrorAt(deleted.Compilation, "src/api.ts"),
                $"deleted={deleted.ParseReuse?.DeletedCount} files={deleted.Compilation.ProjectFiles.Count} errors={deleted.Compilation.DiagnosticCounts.Errors}"),
            Check("add-delete-modify-readd-parses-added-file-and-recovers",
                restored.ParseReuse is not null && restored.ParseReuse.AddedCount == 1 &&
                File(restored.ParseReuse, "src/features/feature.ts")?.Status == "added" &&
                restored.Compilation.DiagnosticCounts.Errors == 0 &&
                diffs[3].RemovedSincePrevious.Count > 0,
                FormatReuse(restored.ParseReuse)),
            Check("add-delete-modify-adds-file-and-cache-entry",
                added.ParseReuse is not null && added.ParseReuse.AddedCount == 1 &&
                added.Compilation.ProjectFiles.Count == restored.Compilation.ProjectFiles.Count + 1 &&
                added.SyntaxCache is not null && restored.SyntaxCache is not null &&
                added.SyntaxCache.MissesDelta >= 1 && added.SyntaxCache.EntryCount == restored.SyntaxCache.EntryCount + 1,
                $"files={added.Compilation.ProjectFiles.Count} entries={added.SyntaxCache?.EntryCount} missesDelta={added.SyntaxCache?.MissesDelta}"),
            Check("add-delete-modify-deletes-file-and-prunes-cache-entry",
                deletedGenerated.ParseReuse is not null && deletedGenerated.ParseReuse.DeletedCount == 1 &&
                deletedGenerated.Compilation.ProjectFiles.Count == added.Compilation.ProjectFiles.Count - 1 &&
                deletedGenerated.SyntaxCache is not null && added.SyntaxCache is not null &&
                deletedGenerated.SyntaxCache.EntryCount == added.SyntaxCache.EntryCount - 1 &&
                deletedGenerated.Compilation.DiagnosticCounts.Errors == 0,
                $"files={deletedGenerated.Compilation.ProjectFiles.Count} entries={deletedGenerated.SyntaxCache?.EntryCount} errors={deletedGenerated.Compilation.DiagnosticCounts.Errors}"),
            Check("add-delete-modify-cold-baseline-matches-delete-error", HasErrorAt(cold[2], "src/api.ts"), FormatErrors(cold[2])),
        };
        return assertions;
    }

    internal static IReadOnlyList<AssertionObservation> ForErrorRecovery(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var syntaxError = warm[1];
        var typeError = warm[2];
        var recovered = warm[3];
        var assertions = new List<AssertionObservation>
        {
            Check("error-recovery-syntax-error-reported-in-edited-file",
                syntaxError.Compilation.DiagnosticCounts.Errors > 0 && HasErrorAt(syntaxError.Compilation, "src/recovery/broken.ts"),
                FormatErrors(syntaxError.Compilation)),
            Check("error-recovery-syntax-error-reuses-unchanged-files",
                File(syntaxError.ParseReuse, "src/recovery/broken.ts")?.Status == "reparsed" &&
                File(syntaxError.ParseReuse, "src/api.ts")?.Status == "reused" &&
                File(syntaxError.ParseReuse, "src/main.ts")?.Status == "reused",
                FormatReuse(syntaxError.ParseReuse)),
            Check("error-recovery-type-error-reported-with-code",
                typeError.Compilation.DiagnosticCounts.Errors > 0 &&
                typeError.Compilation.Diagnostics.Any(static diagnostic => diagnostic.Code == 2322 && diagnostic.RelativePath == "src/recovery/broken.ts"),
                FormatErrors(typeError.Compilation)),
            Check("error-recovery-clean-generation-clears-all-diagnostics",
                recovered.Compilation.DiagnosticCounts.Errors == 0 &&
                diffs[3].RemovedSincePrevious.Count > 0 &&
                File(recovered.ParseReuse, "src/recovery/broken.ts")?.Status == "reparsed" &&
                File(recovered.ParseReuse, "src/api.ts")?.Status == "reused",
                $"errors={recovered.Compilation.DiagnosticCounts.Errors} removed={diffs[3].RemovedSincePrevious.Count}"),
            Check("error-recovery-cold-baseline-tracks-errors",
                cold[1].DiagnosticCounts.Errors > 0 && cold[2].DiagnosticCounts.Errors > 0 && cold[3].DiagnosticCounts.Errors == 0,
                $"coldErrors=[{cold[1].DiagnosticCounts.Errors},{cold[2].DiagnosticCounts.Errors},{cold[3].DiagnosticCounts.Errors}]"),
        };
        return assertions;
    }

    internal static IReadOnlyList<AssertionObservation> ForLongSequence(
        uint seed,
        int steps,
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var assertions = new List<AssertionObservation>();
        var coverage = warm.Skip(1).SelectMany(static generation => generation.Compilation.Coverage).ToHashSet(StringComparer.Ordinal);
        var requiredCoverage = new[] { "local", "api", "dependency-chain", "cycle", "add", "delete", "modify", "error-recovery" };
        var missingCoverage = requiredCoverage.Where(tag => !coverage.Contains(tag)).ToArray();
        assertions.Add(Check("long-sequence-required-operation-coverage",
            steps < 14 || missingCoverage.Length == 0,
            $"steps={steps} coverage={string.Join(',', coverage.Order(StringComparer.Ordinal))} missing={string.Join(',', missingCoverage)}"));

        var reused = warm.Sum(static generation => generation.ParseReuse?.ReusedCount ?? 0);
        var added = warm.Sum(static generation => generation.ParseReuse?.AddedCount ?? 0);
        var deleted = warm.Sum(static generation => generation.ParseReuse?.DeletedCount ?? 0);
        var hits = warm.Sum(static generation => generation.SyntaxCache?.HitsDelta ?? 0);
        var misses = warm.Sum(static generation => generation.SyntaxCache?.MissesDelta ?? 0);
        assertions.Add(Check("long-sequence-observes-parse-reuse-and-file-churn",
            reused > 0 && hits > 0 && (steps < 10 || (added > 0 && deleted > 0)),
            $"reused={reused} added={added} deleted={deleted} hits={hits} misses={misses}"));

        var fullBlocks = steps / 14;
        var blockViolations = new List<string>();
        for (var block = 0; block < fullBlocks; block++)
        {
            var syntaxGeneration = block * 14 + 11;
            var typeGeneration = block * 14 + 12;
            var recoveryGeneration = block * 14 + 13;
            if (syntaxGeneration >= warm.Count || typeGeneration >= warm.Count || recoveryGeneration >= warm.Count)
            {
                continue;
            }

            if (warm[syntaxGeneration].Compilation.DiagnosticCounts.Errors == 0)
            {
                blockViolations.Add($"block{block}:syntax-not-observed");
            }

            if (warm[typeGeneration].Compilation.DiagnosticCounts.Errors == 0)
            {
                blockViolations.Add($"block{block}:type-not-observed");
            }

            if (warm[recoveryGeneration].Compilation.DiagnosticCounts.Errors != 0)
            {
                blockViolations.Add($"block{block}:recovery-not-clean");
            }
        }
        assertions.Add(Check("long-sequence-repeated-error-recovery-blocks",
            blockViolations.Count == 0,
            blockViolations.Count == 0 ? $"fullBlocks={fullBlocks}" : string.Join("; ", blockViolations)));
        var fullSequenceEndsClean = steps % 14 != 0 || (cold[^1].DiagnosticCounts.Errors == 0 && warm[^1].Compilation.DiagnosticCounts.Errors == 0);
        assertions.Add(Check("long-sequence-final-generation-matches-clean-cold",
            fullSequenceEndsClean,
            $"coldErrors={cold[^1].DiagnosticCounts.Errors} warmErrors={warm[^1].Compilation.DiagnosticCounts.Errors}"));
        assertions.Add(Check("long-sequence-all-generation-invariants-pass", diffs.All(static diff => diff.Passed),
            $"passed={diffs.Count(static diff => diff.Passed)}/{diffs.Count}"));

        var first = SerializeLongSteps(seed, steps);
        var second = SerializeLongSteps(seed, steps);
        assertions.Add(Check("long-sequence-generator-deterministic", string.Equals(first, second, StringComparison.Ordinal),
            $"seed={seed} steps={steps} serializedLength={first.Length}"));
        return assertions;
    }

    private static string SerializeLongSteps(uint seed, int steps)
    {
        var document = new InputSequenceDocument(
            ObserverSchema.Version,
            "long-sequence",
            "determinism probe",
            [],
            ScenarioDefinitions.NormalizeEditSteps(ScenarioDefinitions.BuildLongSequenceSteps(seed, steps)));
        return JsonSerializer.Serialize(document, JsonIo.Options);
    }

    private static FileSyntaxReuseObservation? File(ParseReuseObservation? reuse, string relativePath) =>
        reuse?.Files.FirstOrDefault(file => string.Equals(file.RelativePath, relativePath, StringComparison.Ordinal));

    private static bool HasErrorAt(CompilationObservation observation, string relativePath) =>
        observation.Diagnostics.Any(diagnostic =>
            diagnostic.Severity == "error" && string.Equals(diagnostic.RelativePath, relativePath, StringComparison.Ordinal));

    private static string FormatReuse(ParseReuseObservation? reuse) =>
        reuse is null
            ? "no parse reuse data"
            : $"reused={reuse.ReusedCount} reparsed={reuse.ReparsedCount} added={reuse.AddedCount} deleted={reuse.DeletedCount} initial={reuse.InitialCount}";

    private static string FormatErrors(CompilationObservation observation) =>
        observation.Diagnostics.Count == 0
            ? "no diagnostics"
            : string.Join("; ", observation.Diagnostics.Take(4).Select(static diagnostic => $"{diagnostic.RelativePath}:TS{diagnostic.Code}:{diagnostic.Message}"));

    private static AssertionObservation Check(string name, bool passed, string detail) =>
        new(name, passed, detail);
}
