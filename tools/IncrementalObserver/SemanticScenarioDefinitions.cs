using System.Globalization;
using System.Text.Json;

namespace TypeScriptCS.IncrementalObserver;

internal static class SemanticFixtureTemplates
{
    internal static string Leaf(int value, string revision) =>
        FileText($$"""
            export const leafValue: number = {{value}};
            // revision: {{revision}}
            """);

    internal static string Api(bool numericLabel, string revision)
    {
        var labelType = numericLabel ? "number" : "string";
        return FileText($$"""
            import { leafValue } from "./leaf";

            export interface PublicRecord {
              id: number;
              label: {{labelType}};
            }

            export function publicTotal(record: PublicRecord): number {
              return leafValue + record.id;
            }
            // revision: {{revision}}
            """);
    }

    internal static string CycleB(bool withTag, string revision) =>
        FileText($$"""
            import type { CycleA } from "./a";

            export interface CycleB {
              active: boolean;
              a: CycleA;
            {{(withTag ? "  tag: string;\n" : string.Empty)}}  // revision: {{revision}}
            }
            """);

    internal static string Standalone(string suffix, int value, string revision) =>
        FileText($$"""
            export const standalone{{suffix}}: number = {{value}};
            // revision: {{revision}}
            """);

    internal static string InvalidStandalone(string suffix, string revision) =>
        FileText($$"""
            export const standalone{{suffix}}: number = ;
            // revision: {{revision}}
            """);

    internal static string TypeBrokenStandalone(string suffix, string revision) =>
        FileText($$"""
            export const standalone{{suffix}}: number = "broken";
            // revision: {{revision}}
            """);

    internal static string RemovableFeature(string revision) =>
        FileText($$"""
            export const removableValue: string = "present";
            // revision: {{revision}}
            """);

    internal static string GlobalAugment(string revision) =>
        FileText($$"""
            export {};
            declare global {
              interface BenchGlobalState {
                revision: string;
              }
            }
            // revision: {{revision}}
            """);

    internal static string VendorDeclaration(string revision) =>
        FileText($$"""
            export interface VendorWidget {
              id: number;
              label: string;
            }

            export declare const vendorWidget: VendorWidget;
            // revision: {{revision}}
            """);

    internal static string Generated(int index, uint value, string revision) =>
        FileText($$"""
            export const generated{{index}}: number = {{value}};
            // revision: {{revision}}
            """);

    private static string FileText(string text) => text.ReplaceLineEndings("\n").TrimEnd('\n') + "\n";
}

internal static class SemanticScenarioDefinitions
{
    internal static IReadOnlyList<ScenarioDefinition> Build(uint seed, int longSteps)
    {
        var scenarios = new List<ScenarioDefinition>
        {
            BuildPublicApi(),
            BuildCycle(),
            BuildErrorRecovery(),
            BuildAddDelete(),
            BuildGlobalAndThirdParty(),
        };
        if (longSteps > 0)
        {
            scenarios.Add(BuildLongSequence(seed, longSteps));
        }

        return scenarios;
    }

    private static ScenarioDefinition BuildPublicApi() =>
        new ScenarioDefinition(
            "semantic-public-api",
            "An exported interface breaks an unchanged consumer while unrelated acyclic components are skipped.",
            ["public-api", "modify", "semantic-skip", "recovery"],
            [
                Step("public API label becomes number", ["public-api", "modify", "error"],
                    Write("src/feature/api.ts", SemanticFixtureTemplates.Api(numericLabel: true, "api-break"))),
                Step("public API label restored to string", ["public-api", "recovery", "modify"],
                    Write("src/feature/api.ts", SemanticFixtureTemplates.Api(numericLabel: false, "api-fixed"))),
            ],
            SemanticScenarioAssertions.ForPublicApi) with
        {
            FixtureName = "SemanticDailyProject",
        };

    private static ScenarioDefinition BuildCycle() =>
        new ScenarioDefinition(
            "semantic-cycle",
            "A cyclic weak component is checked as a unit while unrelated acyclic components are skipped.",
            ["cycle", "modify", "semantic-skip", "recovery"],
            [
                Step("cycle B gains required tag", ["cycle", "modify", "error"],
                    Write("src/cycle/b.ts", SemanticFixtureTemplates.CycleB(withTag: true, "cycle-break"))),
                Step("cycle B restores shape", ["cycle", "recovery", "modify"],
                    Write("src/cycle/b.ts", SemanticFixtureTemplates.CycleB(withTag: false, "cycle-fixed"))),
            ],
            SemanticScenarioAssertions.ForCycle) with
        {
            FixtureName = "SemanticDailyProject",
        };

    private static ScenarioDefinition BuildErrorRecovery() =>
        new ScenarioDefinition(
            "semantic-error-recovery",
            "Parse errors force full fallback; after recovery, a type error and fix use real component skipping.",
            ["error-recovery", "semantic-skip", "fallback"],
            [
                Step("standalone parse error", ["error-recovery", "fallback"],
                    Write("src/standalone/a.ts", SemanticFixtureTemplates.InvalidStandalone("A", "parse-broken"))),
                Step("standalone parse recovery", ["error-recovery", "fallback", "recovery"],
                    Write("src/standalone/a.ts", SemanticFixtureTemplates.Standalone("A", 4, "parse-fixed"))),
                Step("standalone semantic type error", ["error-recovery", "semantic-skip", "error"],
                    Write("src/standalone/a.ts", SemanticFixtureTemplates.TypeBrokenStandalone("A", "type-broken"))),
                Step("standalone semantic type recovery", ["error-recovery", "semantic-skip", "recovery"],
                    Write("src/standalone/a.ts", SemanticFixtureTemplates.Standalone("A", 5, "type-fixed"))),
            ],
            SemanticScenarioAssertions.ForErrorRecovery) with
        {
            FixtureName = "SemanticDailyProject",
        };

    private static ScenarioDefinition BuildAddDelete() =>
        new ScenarioDefinition(
            "semantic-add-delete",
            "Adding/deleting files and an imported dependency records full fallback reasons and recovery.",
            ["add", "delete", "fallback", "recovery", "semantic-skip"],
            [
                Step("add generated file", ["add", "fallback"],
                    Write("src/generated/generated-a.ts", SemanticFixtureTemplates.Generated(1, 101, "add-a"))),
                Step("delete generated file", ["delete", "fallback"],
                    Delete("src/generated/generated-a.ts")),
                Step("delete imported removable feature", ["delete", "fallback", "error"],
                    Delete("src/removable/feature.ts")),
                Step("re-add removable feature", ["add", "fallback", "recovery"],
                    Write("src/removable/feature.ts", SemanticFixtureTemplates.RemovableFeature("readded"))),
                Step("local edit after file-set recovery", ["local", "semantic-skip"],
                    Write("src/feature/leaf.ts", SemanticFixtureTemplates.Leaf(7, "after-fileset"))),
            ],
            SemanticScenarioAssertions.ForAddDelete) with
        {
            FixtureName = "SemanticDailyProject",
        };

    private static ScenarioDefinition BuildGlobalAndThirdParty() =>
        new ScenarioDefinition(
            "semantic-global-third-party",
            "Global augmentation and third-party declaration files fail closed, then incremental skipping resumes.",
            ["global", "third-party-declaration", "fallback", "semantic-skip", "recovery"],
            [
                Step("add global augmentation", ["global", "fallback"],
                    Write("src/globals/augment.ts", SemanticFixtureTemplates.GlobalAugment("global-add"))),
                Step("remove global augmentation", ["global", "fallback", "recovery"],
                    Delete("src/globals/augment.ts")),
                Step("incremental after global removal", ["local", "semantic-skip"],
                    Write("src/feature/leaf.ts", SemanticFixtureTemplates.Leaf(8, "after-global"))),
                Step("add third-party declaration", ["third-party-declaration", "fallback"],
                    Write("src/vendor/vendor-lib.d.ts", SemanticFixtureTemplates.VendorDeclaration("vendor-add"))),
                Step("remove third-party declaration", ["third-party-declaration", "fallback", "recovery"],
                    Delete("src/vendor/vendor-lib.d.ts")),
                Step("incremental after declaration removal", ["local", "semantic-skip"],
                    Write("src/feature/leaf.ts", SemanticFixtureTemplates.Leaf(9, "after-vendor"))),
            ],
            SemanticScenarioAssertions.ForGlobalAndThirdParty) with
        {
            FixtureName = "SemanticDailyProject",
        };

    private static ScenarioDefinition BuildLongSequence(uint seed, int steps)
    {
        var editSteps = BuildLongSequenceSteps(seed, steps);
        return new ScenarioDefinition(
            "semantic-long-sequence",
            $"Deterministic {steps}-edit xorshift32(seed={seed}) semantic sequence covering public API, globals, third-party declarations, cycles, add/delete and recovery.",
            ["semantic-long-sequence", "seeded", "reproducible", "public-api", "global", "third-party-declaration", "cycle", "add", "delete", "error-recovery", "semantic-skip"],
            editSteps,
            (cold, warm, diffs) => SemanticScenarioAssertions.ForLongSequence(seed, steps, cold, warm, diffs)) with
        {
            FixtureName = "SemanticDailyProject",
        };
    }

    internal static IReadOnlyList<SequenceStep> BuildLongSequenceSteps(uint seed, int steps)
    {
        var rng = new XorShift32(seed);
        var editSteps = new List<SequenceStep>(steps);
        while (editSteps.Count < steps)
        {
            var block = editSteps.Count / 20;
            var salt = rng.Next().ToString("x8", CultureInfo.InvariantCulture);
            var revision = $"b{block}-{salt}";
            var generatedPath = $"src/generated/generated-{block.ToString("000", CultureInfo.InvariantCulture)}.ts";
            var blockSteps = new SequenceStep[]
            {
                Step($"block {block} local leaf edit", ["local", "semantic-skip"],
                    Write("src/feature/leaf.ts", SemanticFixtureTemplates.Leaf(10 + block, revision + "-local"))),
                Step($"block {block} public API break", ["public-api", "modify", "error"],
                    Write("src/feature/api.ts", SemanticFixtureTemplates.Api(numericLabel: true, revision + "-api-break"))),
                Step($"block {block} public API recovery", ["public-api", "recovery", "semantic-skip"],
                    Write("src/feature/api.ts", SemanticFixtureTemplates.Api(numericLabel: false, revision + "-api-fixed"))),
                Step($"block {block} cycle break", ["cycle", "modify", "error"],
                    Write("src/cycle/b.ts", SemanticFixtureTemplates.CycleB(withTag: true, revision + "-cycle-break"))),
                Step($"block {block} cycle recovery", ["cycle", "recovery", "semantic-skip"],
                    Write("src/cycle/b.ts", SemanticFixtureTemplates.CycleB(withTag: false, revision + "-cycle-fixed"))),
                Step($"block {block} add global augmentation", ["global", "fallback", "error-recovery"],
                    Write("src/globals/augment.ts", SemanticFixtureTemplates.GlobalAugment(revision + "-global"))),
                Step($"block {block} remove global augmentation", ["global", "fallback", "recovery"],
                    Delete("src/globals/augment.ts")),
                Step($"block {block} incremental after global", ["local", "semantic-skip"],
                    Write("src/feature/leaf.ts", SemanticFixtureTemplates.Leaf(20 + block, revision + "-after-global"))),
                Step($"block {block} add third-party declaration", ["third-party-declaration", "fallback"],
                    Write("src/vendor/vendor-lib.d.ts", SemanticFixtureTemplates.VendorDeclaration(revision + "-vendor"))),
                Step($"block {block} remove third-party declaration", ["third-party-declaration", "fallback", "recovery"],
                    Delete("src/vendor/vendor-lib.d.ts")),
                Step($"block {block} incremental after declaration", ["local", "semantic-skip"],
                    Write("src/feature/leaf.ts", SemanticFixtureTemplates.Leaf(30 + block, revision + "-after-vendor"))),
                Step($"block {block} add generated file", ["add", "fallback"],
                    Write(generatedPath, SemanticFixtureTemplates.Generated(block + 2, rng.Next() % 10_000, revision + "-add"))),
                Step($"block {block} delete generated file", ["delete", "fallback"],
                    Delete(generatedPath)),
                Step($"block {block} delete removable feature", ["delete", "fallback", "error"],
                    Delete("src/removable/feature.ts")),
                Step($"block {block} re-add removable feature", ["add", "fallback", "recovery"],
                    Write("src/removable/feature.ts", SemanticFixtureTemplates.RemovableFeature(revision + "-readd"))),
                Step($"block {block} local after removable recovery", ["local", "semantic-skip"],
                    Write("src/feature/leaf.ts", SemanticFixtureTemplates.Leaf(40 + block, revision + "-after-removable"))),
                Step($"block {block} parse error", ["error-recovery", "fallback"],
                    Write("src/standalone/a.ts", SemanticFixtureTemplates.InvalidStandalone("A", revision + "-parse"))),
                Step($"block {block} parse recovery", ["error-recovery", "fallback", "recovery"],
                    Write("src/standalone/a.ts", SemanticFixtureTemplates.Standalone("A", 50 + block, revision + "-parse-fixed"))),
                Step($"block {block} semantic type error", ["error-recovery", "semantic-skip"],
                    Write("src/standalone/a.ts", SemanticFixtureTemplates.TypeBrokenStandalone("A", revision + "-type"))),
                Step($"block {block} semantic type recovery", ["error-recovery", "semantic-skip", "recovery"],
                    Write("src/standalone/a.ts", SemanticFixtureTemplates.Standalone("A", 60 + block, revision + "-type-fixed"))),
            };
            foreach (var blockStep in blockSteps)
            {
                if (editSteps.Count >= steps)
                {
                    break;
                }

                editSteps.Add(blockStep);
            }
        }

        return editSteps;
    }

    internal static IReadOnlyList<SequenceStep> NormalizeEditSteps(IEnumerable<SequenceStep> steps) =>
        steps.Select(step => new SequenceStep(
                step.Label.Trim(),
                step.Coverage.Distinct(StringComparer.Ordinal).ToArray(),
                step.Operations.Select(SequencePlan.NormalizeOperation).ToArray()))
            .ToArray();

    private static SequenceStep Step(string label, IReadOnlyList<string> coverage, params EditOperation[] operations) =>
        new(label, coverage, operations);

    private static EditOperation Write(string path, string content) => new("write", path, content);

    private static EditOperation Delete(string path) => new("delete", path);
}

internal static class SemanticScenarioAssertions
{
    internal static IReadOnlyList<AssertionObservation> ForPublicApi(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var breakGeneration = Semantic(warm[1]);
        var recoveryGeneration = Semantic(warm[2]);
        return
        [
            Check("semantic-public-api-break-diagnoses-unchanged-entry",
                warm[1].Compilation.DiagnosticCounts.Errors > 0 && HasErrorAt(warm[1].Compilation, "src/feature/entry.ts") &&
                HasErrorAt(cold[1], "src/feature/entry.ts"),
                FormatErrors(warm[1].Compilation)),
            Check("semantic-public-api-break-skips-unrelated-components",
                breakGeneration.Enabled && breakGeneration.Decision == "Incremental" &&
                breakGeneration.CheckedFileCount == 6 && breakGeneration.SkippedFileCount == 5 &&
                HasCheckedPathAccounting(breakGeneration),
                FormatSemantic(breakGeneration)),
            Check("semantic-public-api-recovery-clean-and-skipping",
                warm[2].Compilation.DiagnosticCounts.Errors == 0 &&
                recoveryGeneration.Decision == "Incremental" && recoveryGeneration.SkippedFileCount == 5 &&
                diffs[2].RemovedSincePrevious.Count > 0,
                $"{FormatSemantic(recoveryGeneration)} removed={diffs[2].RemovedSincePrevious.Count}"),
        ];
    }

    internal static IReadOnlyList<AssertionObservation> ForCycle(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var breakGeneration = Semantic(warm[1]);
        var recoveryGeneration = Semantic(warm[2]);
        return
        [
            Check("semantic-cycle-break-diagnoses-unchanged-consumer",
                HasErrorAt(warm[1].Compilation, "src/cycle/consumer.ts") && HasErrorAt(cold[1], "src/cycle/consumer.ts"),
                FormatErrors(warm[1].Compilation)),
            Check("semantic-cycle-rebuilds-cycle-and-skips-acyclic-components",
                breakGeneration.Enabled && breakGeneration.Decision == "Incremental" &&
                breakGeneration.CheckedFileCount == 3 && breakGeneration.SkippedFileCount == 8 &&
                breakGeneration.CyclicActiveComponentCount == 1,
                FormatSemantic(breakGeneration)),
            Check("semantic-cycle-recovery-clean",
                warm[2].Compilation.DiagnosticCounts.Errors == 0 && recoveryGeneration.SkippedFileCount == 8 &&
                diffs[2].RemovedSincePrevious.Count > 0,
                $"{FormatSemantic(recoveryGeneration)} removed={diffs[2].RemovedSincePrevious.Count}"),
        ];
    }

    internal static IReadOnlyList<AssertionObservation> ForErrorRecovery(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var parseError = Semantic(warm[1]);
        var parseRecovery = Semantic(warm[2]);
        var typeError = Semantic(warm[3]);
        var typeRecovery = Semantic(warm[4]);
        return
        [
            Check("semantic-error-recovery-parse-error-falls-back",
                HasErrorAt(warm[1].Compilation, "src/standalone/a.ts") && HasErrorAt(cold[1], "src/standalone/a.ts") &&
                parseError.FallbackCount > 0 && parseError.SkippedFileCount == 0 && parseError.CheckedFileCount == 11,
                FormatSemantic(parseError)),
            Check("semantic-error-recovery-parse-fix-falls-back-then-recovers",
                warm[2].Compilation.DiagnosticCounts.Errors == 0 && parseRecovery.FallbackCount > 0 &&
                parseRecovery.SkippedFileCount == 0 && diffs[2].RemovedSincePrevious.Count > 0,
                FormatSemantic(parseRecovery)),
            Check("semantic-error-recovery-semantic-error-keeps-skipping",
                HasErrorAt(warm[3].Compilation, "src/standalone/a.ts") && typeError.Decision == "Incremental" &&
                typeError.CheckedFileCount == 4 && typeError.SkippedFileCount == 7 && typeError.FallbackCount == 0,
                FormatSemantic(typeError)),
            Check("semantic-error-recovery-semantic-fix-clean",
                warm[4].Compilation.DiagnosticCounts.Errors == 0 && typeRecovery.Decision == "Incremental" &&
                typeRecovery.CheckedFileCount == 4 && typeRecovery.SkippedFileCount == 7,
                FormatSemantic(typeRecovery)),
        ];
    }

    internal static IReadOnlyList<AssertionObservation> ForAddDelete(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var added = Semantic(warm[1]);
        var deleted = Semantic(warm[2]);
        var deletedImport = Semantic(warm[3]);
        var readdedImport = Semantic(warm[4]);
        var afterRecovery = Semantic(warm[5]);
        return
        [
            Check("semantic-add-delete-add-falls-back-with-created-reason",
                added.FallbackCount > 0 && added.SkippedFileCount == 0 && HasPlanFallback(added, "FileCreated") &&
                warm[1].Compilation.DiagnosticCounts.Errors == 0,
                FormatSemantic(added)),
            Check("semantic-add-delete-delete-falls-back-with-deleted-reason",
                deleted.FallbackCount > 0 && deleted.SkippedFileCount == 0 && HasPlanFallback(deleted, "FileDeleted") &&
                warm[2].Compilation.DiagnosticCounts.Errors == 0,
                FormatSemantic(deleted)),
            Check("semantic-add-delete-delete-import-reports-error",
                deletedImport.FallbackCount > 0 && HasErrorAt(warm[3].Compilation, "src/removable/consumer.ts") &&
                HasErrorAt(cold[3], "src/removable/consumer.ts"),
                FormatSemantic(deletedImport)),
            Check("semantic-add-delete-readd-recovers",
                readdedImport.FallbackCount > 0 && warm[4].Compilation.DiagnosticCounts.Errors == 0 &&
                diffs[4].RemovedSincePrevious.Count > 0,
                FormatSemantic(readdedImport)),
            Check("semantic-add-delete-incremental-resumes",
                afterRecovery.Decision == "Incremental" && afterRecovery.SkippedFileCount == 5 &&
                afterRecovery.CheckedFileCount == 6 && afterRecovery.FallbackCount == 0,
                FormatSemantic(afterRecovery)),
        ];
    }

    internal static IReadOnlyList<AssertionObservation> ForGlobalAndThirdParty(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var globalAdd = Semantic(warm[1]);
        var globalRemove = Semantic(warm[2]);
        var afterGlobal = Semantic(warm[3]);
        var vendorAdd = Semantic(warm[4]);
        var vendorRemove = Semantic(warm[5]);
        var afterVendor = Semantic(warm[6]);
        return
        [
            Check("semantic-global-add-fails-closed",
                globalAdd.FallbackCount > 0 && globalAdd.SkippedFileCount == 0 &&
                ContainsSurface(globalAdd, "global"),
                FormatSemantic(globalAdd) + " detail=" + (globalAdd.EligibilityDetail ?? "") + "/" + (globalAdd.FallbackDetail ?? "")),
            Check("semantic-global-remove-recovers-by-full-fallback",
                globalRemove.FallbackCount > 0 && globalRemove.SkippedFileCount == 0 &&
                warm[2].Compilation.DiagnosticCounts.Errors == 0,
                FormatSemantic(globalRemove)),
            Check("semantic-global-then-incremental-skip-resumes",
                afterGlobal.Decision == "Incremental" && afterGlobal.SkippedFileCount == 5 && afterGlobal.FallbackCount == 0,
                FormatSemantic(afterGlobal)),
            Check("semantic-third-party-declaration-fails-closed",
                vendorAdd.FallbackCount > 0 && vendorAdd.SkippedFileCount == 0 &&
                HasFallbackReason(vendorAdd, "GraphCaptureUnsupported") &&
                warm[4].Compilation.ProjectFileIdentities.Any(static file => file.IsDeclarationFile) &&
                warm[4].Compilation.DiagnosticCounts.Errors == 0,
                FormatSemantic(vendorAdd) + " detail=" + (vendorAdd.FallbackDetail ?? "")),
            Check("semantic-third-party-removal-recovers",
                vendorRemove.FallbackCount > 0 && vendorRemove.SkippedFileCount == 0 &&
                warm[5].Compilation.DiagnosticCounts.Errors == 0,
                FormatSemantic(vendorRemove)),
            Check("semantic-declaration-then-incremental-skip-resumes",
                afterVendor.Decision == "Incremental" && afterVendor.SkippedFileCount == 5 && afterVendor.FallbackCount == 0 &&
                warm[6].Compilation.DiagnosticCounts.Errors == 0,
                FormatSemantic(afterVendor)),
        ];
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
        var requiredCoverage = new[]
        {
            "public-api", "global", "third-party-declaration", "cycle", "add", "delete", "error-recovery", "semantic-skip", "local",
        };
        var missingCoverage = requiredCoverage.Where(tag => !coverage.Contains(tag)).ToArray();
        assertions.Add(Check("semantic-long-sequence-steps-and-coverage",
            steps >= 300 && missingCoverage.Length == 0,
            $"steps={steps} coverage={string.Join(',', coverage.Order(StringComparer.Ordinal))} missing={string.Join(',', missingCoverage)}"));

        var semantic = warm.Select(static generation => generation.Driver.SemanticIncremental).Where(static item => item.Enabled).ToArray();
        var skipped = semantic.Sum(static item => item.SkippedFileCount ?? 0);
        var checkedFiles = semantic.Sum(static item => item.CheckedFileCount ?? 0);
        var checkEntries = semantic.Sum(static item => item.SemanticCheckEntryCount ?? 0);
        var projectCheckEntries = semantic.Sum(static item => item.ProjectSemanticCheckEntryCount ?? 0);
        var bundledLibraryCheckEntries = semantic.Sum(static item => item.BundledLibrarySemanticCheckEntryCount ?? 0);
        var fallbackGenerations = semantic.Count(static item => (item.FallbackCount ?? 0) > 0);
        var fallbackReasons = semantic.SelectMany(static item => item.FallbackReasons ?? []).Sum(static reason => reason.Count);
        var decisions = semantic.Where(static item => item.Decision is not null)
            .GroupBy(static item => item.Decision!, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Count(), StringComparer.Ordinal);
        var projectAccountingMatches = warm.Count == cold.Count && warm.Select((generation, index) =>
        {
            var item = generation.Driver.SemanticIncremental;
            if (!item.Enabled)
            {
                return true;
            }

            var fullCompile = item.Decision == "Baseline" || (item.FallbackCount ?? 0) > 0;
            return item.SemanticCheckEntryCount ==
                       item.ProjectSemanticCheckEntryCount + item.BundledLibrarySemanticCheckEntryCount &&
                   (fullCompile
                       ? item.ProjectSemanticCheckEntryCount == cold[index].ProjectCheckerEntryCount
                       : HasCheckedPathAccounting(item));
        }).All(static match => match);
        assertions.Add(Check("semantic-long-sequence-real-skip-and-fallback-budget",
            skipped > 0 && checkedFiles > 0 && projectAccountingMatches &&
            checkEntries == projectCheckEntries + bundledLibraryCheckEntries &&
            fallbackGenerations > 0 && fallbackReasons > 0 &&
            decisions.GetValueOrDefault("Baseline") == 1 && decisions.GetValueOrDefault("Incremental") > 0 &&
            decisions.GetValueOrDefault("FullRebuild") > 0,
            $"skip={skipped} checked={checkedFiles} checkEntries={checkEntries} projectEntries={projectCheckEntries} bundledLibraryEntries={bundledLibraryCheckEntries} projectAccountingMatches={projectAccountingMatches} fallbackGens={fallbackGenerations} fallbackReasons={fallbackReasons} decisions={string.Join(',', decisions.Select(static pair => pair.Key + ":" + pair.Value))}"));

        var fullBlocks = steps / 20;
        var blockViolations = new List<string>();
        for (var block = 0; block < fullBlocks; block++)
        {
            var parseError = block * 20 + 17;
            var parseRecovery = block * 20 + 18;
            var typeError = block * 20 + 19;
            var typeRecovery = block * 20 + 20;
            if (typeRecovery >= warm.Count)
            {
                continue;
            }

            if ((Semantic(warm[parseError]).FallbackCount ?? 0) == 0 ||
                (Semantic(warm[parseRecovery]).FallbackCount ?? 0) == 0 ||
                Semantic(warm[typeError]).SkippedFileCount != 7 ||
                Semantic(warm[typeRecovery]).SkippedFileCount != 7 ||
                warm[typeRecovery].Compilation.DiagnosticCounts.Errors != 0)
            {
                blockViolations.Add($"block{block}");
            }
        }
        assertions.Add(Check("semantic-long-sequence-repeated-recovery-blocks",
            blockViolations.Count == 0,
            blockViolations.Count == 0 ? $"fullBlocks={fullBlocks}" : string.Join(",", blockViolations)));

        var fullSequenceEndsClean = steps % 20 != 0 ||
            (cold[^1].DiagnosticCounts.Errors == 0 && warm[^1].Compilation.DiagnosticCounts.Errors == 0);
        assertions.Add(Check("semantic-long-sequence-final-generation-clean",
            fullSequenceEndsClean,
            $"coldErrors={cold[^1].DiagnosticCounts.Errors} warmErrors={warm[^1].Compilation.DiagnosticCounts.Errors}"));
        assertions.Add(Check("semantic-long-sequence-all-generation-invariants-pass",
            diffs.All(static diff => diff.Passed),
            $"passed={diffs.Count(static diff => diff.Passed)}/{diffs.Count}"));

        var first = SerializeLongSteps(seed, steps);
        var second = SerializeLongSteps(seed, steps);
        assertions.Add(Check("semantic-long-sequence-generator-deterministic",
            string.Equals(first, second, StringComparison.Ordinal),
            $"seed={seed} steps={steps} serializedLength={first.Length}"));
        return assertions;
    }

    private static string SerializeLongSteps(uint seed, int steps)
    {
        var document = new InputSequenceDocument(
            ObserverSchema.Version,
            "semantic-long-sequence",
            "semantic determinism probe",
            [],
            SemanticScenarioDefinitions.NormalizeEditSteps(SemanticScenarioDefinitions.BuildLongSequenceSteps(seed, steps)));
        return JsonSerializer.Serialize(document, JsonIo.Options);
    }

    private static SemanticIncrementalObservation Semantic(WarmGenerationObservation generation) =>
        generation.Driver.SemanticIncremental;

    private static bool HasCheckedPathAccounting(SemanticIncrementalObservation semantic)
    {
        if (semantic.CheckedFileCount is not int checkedFiles ||
            checkedFiles < 0 ||
            semantic.ProjectSemanticCheckEntryCount is not int projectEntries ||
            semantic.BundledLibrarySemanticCheckEntryCount is not int bundledEntries ||
            semantic.SemanticCheckEntryCount != projectEntries + bundledEntries ||
            semantic.Details is null ||
            !semantic.Details.TryGetValue("checkedModulePaths", out var checkedPathsText) ||
            !semantic.Details.TryGetValue("unexpectedCheckedModulePaths", out var unexpectedText) ||
            !int.TryParse(checkedPathsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var checkedPaths) ||
            !int.TryParse(unexpectedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unexpected))
        {
            return false;
        }

        return checkedPaths >= checkedFiles &&
               unexpected == 0 &&
               projectEntries >= checkedPaths;
    }

    private static bool HasPlanFallback(SemanticIncrementalObservation semantic, string reason) =>
        semantic.PlanFallbackReasons?.Any(item => item.Reason == reason && item.Count > 0) == true;

    private static bool HasFallbackReason(SemanticIncrementalObservation semantic, string reason) =>
        semantic.FallbackReasons?.Any(item => item.Reason == reason && item.Count > 0) == true;

    private static bool ContainsSurface(SemanticIncrementalObservation semantic, string marker) =>
        (semantic.EligibilityDetail?.Contains(marker, StringComparison.OrdinalIgnoreCase) ?? false) ||
        (semantic.FallbackDetail?.Contains(marker, StringComparison.OrdinalIgnoreCase) ?? false) ||
        (semantic.FallbackCode?.Contains(marker, StringComparison.OrdinalIgnoreCase) ?? false) ||
        (semantic.FallbackSubject?.Contains(marker, StringComparison.OrdinalIgnoreCase) ?? false) ||
        (semantic.Details?.Values.Any(value => value.Contains(marker, StringComparison.OrdinalIgnoreCase)) ?? false);

    private static bool HasErrorAt(CompilationObservation observation, string relativePath) =>
        observation.Diagnostics.Any(diagnostic =>
            diagnostic.Severity == "error" && string.Equals(diagnostic.RelativePath, relativePath, StringComparison.Ordinal));

    private static string FormatSemantic(SemanticIncrementalObservation semantic) =>
        $"decision={semantic.Decision} checked={semantic.CheckedFileCount} skipped={semantic.SkippedFileCount} entries={semantic.SemanticCheckEntryCount} projectEntries={semantic.ProjectSemanticCheckEntryCount} bundledLibraryEntries={semantic.BundledLibrarySemanticCheckEntryCount} fallbacks={semantic.FallbackCount} reasons={string.Join(',', (semantic.FallbackReasons ?? []).Select(static item => item.Reason + ":" + item.Count))}";

    private static string FormatErrors(CompilationObservation observation) =>
        observation.Diagnostics.Count == 0
            ? "no diagnostics"
            : string.Join("; ", observation.Diagnostics.Take(4).Select(static diagnostic => $"{diagnostic.RelativePath}:TS{diagnostic.Code}:{diagnostic.Message}"));

    private static AssertionObservation Check(string name, bool passed, string detail) => new(name, passed, detail);
}
