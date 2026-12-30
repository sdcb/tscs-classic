using System.Globalization;
using System.Text.Json;

namespace TypeScriptCS.IncrementalObserver;

internal static class LocalReuseFixtureTemplates
{
    internal static string StableValue(int value, int add, string revision, bool typeError = false) =>
        FileText($$"""
            export const stableValue: number = {{(typeError ? "\"broken\"" : value.ToString(CultureInfo.InvariantCulture))}};
            export function stableAdd(input: number): number { return input + {{add}}; }
            // revision: {{revision}}
            """);

    internal static string StableConsumer(int delta, string revision) =>
        FileText($$"""
            import { stableValue, stableAdd } from "./value";
            export const stableResult: number = stableAdd(stableValue) + {{delta}};
            // revision: {{revision}}
            """);

    internal static string UnstableApi(bool broken, int add, string revision) =>
        FileText($$"""
            export function unstableApi(input: number) { return {{(broken ? "\"broken\"" : $"input + {add}")}}; }
            // revision: {{revision}}
            """);

    internal static string ReexportSource(bool stringType, int value, string revision)
    {
        var type = stringType ? "string" : "number";
        var literal = stringType ? $"\"v{value}\"" : value.ToString(CultureInfo.InvariantCulture);
        return FileText($$"""
            export const reexportValue: {{type}} = {{literal}};
            // revision: {{revision}}
            """);
    }

    internal static string ReexportBarrel(bool renamed, string revision) =>
        FileText($$"""
            export { reexportValue{{(renamed ? " as renamedValue" : string.Empty)}} } from "./source";
            // revision: {{revision}}
            """);

    internal static string CycleA(bool cyclic, string revision) =>
        FileText(cyclic
            ? $$"""
              import type { CycleB } from "./b";

              export interface CycleA {
                name: string;
                b: CycleB;
              }
              // revision: {{revision}}
              """
            : $$"""
              export interface CycleA {
                name: string;
              }
              // revision: {{revision}}
              """);

    internal static string CycleB(bool cyclic, bool withTag, string revision) =>
        FileText(cyclic
            ? $$"""
              import type { CycleA } from "./a";

              export interface CycleB {
                active: boolean;
                a: CycleA;
              {{(withTag ? "  tag: string;\n" : string.Empty)}}  // revision: {{revision}}
              }
              """
            : $$"""
              export interface CycleB {
                active: boolean;
              {{(withTag ? "  tag: string;\n" : string.Empty)}}  // revision: {{revision}}
              }
              """);

    internal static string ExpandoHost(int meta, string revision) =>
        FileText($$"""
            export function expandoHost(input: number): number { return input + 1; }
            expandoHost.meta = {{meta}};
            // revision: {{revision}}
            """);

    internal static string PlainExternalHost(string revision) =>
        FileText($$"""
            export const expandoHost: number = 1;
            // revision: {{revision}}
            """);

    internal static string Standalone(int value, string revision) =>
        FileText($$"""
            export const standaloneA: number = {{value}};
            // revision: {{revision}}
            """);

    internal static string InvalidStandalone(string revision) =>
        FileText($$"""
            export const standaloneA: number = ;
            // revision: {{revision}}
            """);

    private static string FileText(string text) => text.ReplaceLineEndings("\n").TrimEnd('\n') + "\n";
}

internal static class SemanticLocalReuseScenarioDefinitions
{
    private const string Fixture = "LocalReuseDailyProject";
    private const int ModuleCount = 13;

    internal static IReadOnlyList<ScenarioDefinition> Build(uint seed, int longSteps)
    {
        var scenarios = new List<ScenarioDefinition>
        {
            BuildStableExport(),
            BuildNonstableApi(),
            BuildReexport(),
            BuildCycle(),
            BuildExpando(),
            BuildErrorExternalRecovery(),
        };
        if (longSteps > 0)
        {
            scenarios.Add(BuildLongSequence(seed, longSteps));
        }

        return scenarios;
    }

    private static ScenarioDefinition BuildStableExport() =>
        new ScenarioDefinition(
            "local-stable-export",
            "Stable primitive exports and safe named imports skip unchanged dependencies/importers while preserving full diagnostics.",
            ["stable-export", "external-dependency", "local-reuse", "error-recovery", "checker-stats"],
            [
                Step("stable producer body edit", ["stable-export", "local-reuse"],
                    Write("src/stable/value.ts", LocalReuseFixtureTemplates.StableValue(2, 2, "stable-body"))),
                Step("stable consumer body edit", ["stable-export", "external-dependency", "local-reuse"],
                    Write("src/stable/consumer.ts", LocalReuseFixtureTemplates.StableConsumer(1, "consumer-body"))),
                Step("stable producer semantic error", ["stable-export", "error-recovery", "local-reuse"],
                    Write("src/stable/value.ts", LocalReuseFixtureTemplates.StableValue(2, 2, "stable-error", typeError: true))),
                Step("stable producer semantic recovery", ["stable-export", "error-recovery", "local-reuse"],
                    Write("src/stable/value.ts", LocalReuseFixtureTemplates.StableValue(3, 2, "stable-recovered"))),
            ],
            SemanticLocalReuseAssertions.ForStableExport) with { FixtureName = Fixture };

    private static ScenarioDefinition BuildNonstableApi() =>
        new ScenarioDefinition(
            "local-nonstable-api",
            "An inferred return type changes across an unchanged consumer; local reuse must fall back to component checking and catch TS2322.",
            ["nonstable-api", "external-dependency", "checker-stats", "fallback"],
            [
                Step("inferred API returns string", ["nonstable-api", "error"],
                    Write("src/unstable/api.ts", LocalReuseFixtureTemplates.UnstableApi(broken: true, 1, "api-break"))),
                Step("inferred API recovers", ["nonstable-api", "recovery"],
                    Write("src/unstable/api.ts", LocalReuseFixtureTemplates.UnstableApi(broken: false, 2, "api-fixed"))),
            ],
            SemanticLocalReuseAssertions.ForNonstableApi) with { FixtureName = Fixture };

    private static ScenarioDefinition BuildReexport() =>
        new ScenarioDefinition(
            "local-reexport",
            "Stable source bodies skip a re-export chain; type changes and barrel re-exports rebuild the connected re-export component.",
            ["reexport", "stable-export", "nonstable-api", "fallback", "checker-stats"],
            [
                Step("reexport source body edit", ["reexport", "stable-export", "local-reuse"],
                    Write("src/reexport/source.ts", LocalReuseFixtureTemplates.ReexportSource(false, 2, "source-body"))),
                Step("reexport source type breaks", ["reexport", "nonstable-api", "error"],
                    Write("src/reexport/source.ts", LocalReuseFixtureTemplates.ReexportSource(true, 2, "source-break"))),
                Step("reexport source type recovers", ["reexport", "recovery"],
                    Write("src/reexport/source.ts", LocalReuseFixtureTemplates.ReexportSource(false, 3, "source-fixed"))),
                Step("barrel renames export", ["reexport", "api", "error"],
                    Write("src/reexport/barrel.ts", LocalReuseFixtureTemplates.ReexportBarrel(true, "barrel-break"))),
                Step("barrel restores export", ["reexport", "api", "recovery"],
                    Write("src/reexport/barrel.ts", LocalReuseFixtureTemplates.ReexportBarrel(false, "barrel-fixed"))),
            ],
            SemanticLocalReuseAssertions.ForReexport) with { FixtureName = Fixture };

    private static ScenarioDefinition BuildCycle() =>
        new ScenarioDefinition(
            "local-cycle",
            "A cycle rebuilds its weak component only, reports a cycle plan fallback, and recovers without touching the acyclic component.",
            ["cycle", "fallback", "checker-stats"],
            [
                Step("cycle B gains required tag", ["cycle", "error"],
                    Write("src/cycle/b.ts", LocalReuseFixtureTemplates.CycleB(true, true, "cycle-break"))),
                Step("cycle B recovers", ["cycle", "recovery"],
                    Write("src/cycle/b.ts", LocalReuseFixtureTemplates.CycleB(true, false, "cycle-fixed"))),
            ],
            SemanticLocalReuseAssertions.ForCycle) with { FixtureName = "LocalReuseCycleProject" };

    private static ScenarioDefinition BuildExpando() =>
        new ScenarioDefinition(
            "local-expando",
            "An exported function expando mutation fails closed to ordinary component checking and matches the cold result.",
            ["object-expando", "fallback", "checker-stats"],
            [
                Step("expando meta changes", ["object-expando", "fallback"],
                    Write("src/expando/host.ts", LocalReuseFixtureTemplates.ExpandoHost(2, "expando-change"))),
                Step("expando meta restores", ["object-expando", "recovery"],
                    Write("src/expando/host.ts", LocalReuseFixtureTemplates.ExpandoHost(1, "expando-fixed"))),
            ],
            SemanticLocalReuseAssertions.ForExpando) with { FixtureName = "LocalReuseExpandoProject" };

    private static ScenarioDefinition BuildErrorExternalRecovery() =>
        new ScenarioDefinition(
            "local-error-external-recovery",
            "Parse errors, global augmentation and third-party declaration inputs force full fallback; local selective reuse resumes afterward.",
            ["error-recovery", "external-dependency", "global", "third-party-declaration", "fallback", "local-reuse"],
            [
                Step("stable type error", ["error-recovery", "local-reuse"],
                    Write("src/stable/value.ts", LocalReuseFixtureTemplates.StableValue(4, 1, "err-type", typeError: true))),
                Step("stable type recovery", ["error-recovery", "local-reuse"],
                    Write("src/stable/value.ts", LocalReuseFixtureTemplates.StableValue(5, 1, "err-type-fixed"))),
                Step("standalone parse error", ["error-recovery", "fallback"],
                    Write("src/standalone/a.ts", LocalReuseFixtureTemplates.InvalidStandalone("parse-break"))),
                Step("standalone parse recovery", ["error-recovery", "fallback"],
                    Write("src/standalone/a.ts", LocalReuseFixtureTemplates.Standalone(2, "parse-fixed"))),
                Step("add global augmentation", ["global", "fallback"],
                    Write("src/globals/augment.ts", SemanticFixtureTemplates.GlobalAugment("local-global"))),
                Step("remove global augmentation", ["global", "fallback", "recovery"],
                    Delete("src/globals/augment.ts")),
                Step("add third-party declaration", ["third-party-declaration", "external-dependency", "fallback"],
                    Write("src/vendor/vendor-lib.d.ts", SemanticFixtureTemplates.VendorDeclaration("local-vendor"))),
                Step("remove third-party declaration", ["third-party-declaration", "external-dependency", "fallback", "recovery"],
                    Delete("src/vendor/vendor-lib.d.ts")),
                Step("local reuse resumes", ["local-reuse", "stable-export"],
                    Write("src/stable/value.ts", LocalReuseFixtureTemplates.StableValue(6, 1, "resumed"))),
            ],
            SemanticLocalReuseAssertions.ForErrorExternalRecovery) with { FixtureName = Fixture };

    private static ScenarioDefinition BuildLongSequence(uint seed, int steps)
    {
        var editSteps = BuildLongSequenceSteps(seed, steps);
        return new ScenarioDefinition(
            "local-long-sequence",
            $"Deterministic {steps}-edit xorshift32(seed={seed}) local-reuse sequence covering stable/nonstable APIs, external dependencies, expando, re-exports, cycles, recovery, support and fallback.",
            ["local-long-sequence", "seeded", "stable-export", "nonstable-api", "external-dependency", "error-recovery", "object-expando", "reexport", "cycle", "fallback", "checker-stats"],
            editSteps,
            (cold, warm, diffs) => SemanticLocalReuseAssertions.ForLongSequence(seed, steps, cold, warm, diffs)) with
        { FixtureName = Fixture };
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
            var blockSteps = new SequenceStep[]
            {
                Step($"block {block} stable producer body", ["stable-export", "local-reuse"],
                    Write("src/stable/value.ts", LocalReuseFixtureTemplates.StableValue(10 + block, 1, revision + "-sv"))),
                Step($"block {block} stable consumer body", ["stable-export", "external-dependency", "local-reuse"],
                    Write("src/stable/consumer.ts", LocalReuseFixtureTemplates.StableConsumer(block % 2, revision + "-sc"))),
                Step($"block {block} stable type error", ["stable-export", "error-recovery", "local-reuse"],
                    Write("src/stable/value.ts", LocalReuseFixtureTemplates.StableValue(20 + block, 1, revision + "-se", typeError: true))),
                Step($"block {block} stable type recovery", ["stable-export", "error-recovery", "local-reuse"],
                    Write("src/stable/value.ts", LocalReuseFixtureTemplates.StableValue(20 + block, 1, revision + "-sf"))),
                Step($"block {block} nonstable API break", ["nonstable-api", "error", "fallback"],
                    Write("src/unstable/api.ts", LocalReuseFixtureTemplates.UnstableApi(true, 1, revision + "-ub"))),
                Step($"block {block} nonstable API recovery", ["nonstable-api", "recovery", "fallback"],
                    Write("src/unstable/api.ts", LocalReuseFixtureTemplates.UnstableApi(false, 1 + (block % 3), revision + "-uf"))),
                Step($"block {block} reexport source body", ["reexport", "stable-export", "local-reuse"],
                    Write("src/reexport/source.ts", LocalReuseFixtureTemplates.ReexportSource(false, 30 + block, revision + "-rs"))),
                Step($"block {block} reexport type break", ["reexport", "nonstable-api", "error", "fallback"],
                    Write("src/reexport/source.ts", LocalReuseFixtureTemplates.ReexportSource(true, 30 + block, revision + "-rb"))),
                Step($"block {block} reexport type recovery", ["reexport", "recovery", "fallback"],
                    Write("src/reexport/source.ts", LocalReuseFixtureTemplates.ReexportSource(false, 40 + block, revision + "-rf"))),
                Step($"block {block} barrel rename break", ["reexport", "api", "error", "fallback"],
                    Write("src/reexport/barrel.ts", LocalReuseFixtureTemplates.ReexportBarrel(true, revision + "-br"))),
                Step($"block {block} barrel recovery", ["reexport", "api", "recovery", "fallback"],
                    Write("src/reexport/barrel.ts", LocalReuseFixtureTemplates.ReexportBarrel(false, revision + "-bf"))),
                Step($"block {block} cycle break", ["cycle", "error"],
                    Write("src/cycle/a.ts", LocalReuseFixtureTemplates.CycleA(true, revision + "-ca")),
                    Write("src/cycle/b.ts", LocalReuseFixtureTemplates.CycleB(true, true, revision + "-cb"))),
                Step($"block {block} cycle recovery", ["cycle", "recovery"],
                    Write("src/cycle/a.ts", LocalReuseFixtureTemplates.CycleA(false, revision + "-ca")),
                    Write("src/cycle/b.ts", LocalReuseFixtureTemplates.CycleB(false, false, revision + "-cf"))),
                Step($"block {block} expando mutation", ["object-expando", "fallback"],
                    Write("src/expando/host.ts", LocalReuseFixtureTemplates.ExpandoHost(2 + block, revision + "-eb"))),
                Step($"block {block} expando recovery", ["object-expando", "recovery", "fallback"],
                    Write("src/expando/host.ts", LocalReuseFixtureTemplates.PlainExternalHost(revision + "-ef"))),
                Step($"block {block} parse error", ["error-recovery", "fallback"],
                    Write("src/standalone/a.ts", LocalReuseFixtureTemplates.InvalidStandalone(revision + "-pb"))),
                Step($"block {block} parse recovery", ["error-recovery", "recovery", "fallback"],
                    Write("src/standalone/a.ts", LocalReuseFixtureTemplates.Standalone(50 + block, revision + "-pf"))),
                block % 2 == 0
                    ? Step($"block {block} vendor add", ["external-dependency", "third-party-declaration", "fallback"],
                        Write("src/vendor/vendor-lib.d.ts", SemanticFixtureTemplates.VendorDeclaration(revision + "-va")))
                    : Step($"block {block} global add", ["global", "error-recovery", "fallback"],
                        Write("src/globals/augment.ts", SemanticFixtureTemplates.GlobalAugment(revision + "-ga"))),
                block % 2 == 0
                    ? Step($"block {block} vendor remove", ["external-dependency", "third-party-declaration", "fallback", "recovery"],
                        Delete("src/vendor/vendor-lib.d.ts"))
                    : Step($"block {block} global remove", ["global", "error-recovery", "fallback", "recovery"],
                        Delete("src/globals/augment.ts")),
                Step($"block {block} stable local recovery", ["stable-export", "local-reuse", "checker-stats"],
                    Write("src/stable/value.ts", LocalReuseFixtureTemplates.StableValue(60 + block, 1, revision + "-final"))),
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

    private static SequenceStep Step(string label, IReadOnlyList<string> coverage, params EditOperation[] operations) =>
        new(label, coverage, operations);

    private static EditOperation Write(string path, string content) => new("write", path, content);

    private static EditOperation Delete(string path) => new("delete", path);
}

internal static class SemanticLocalReuseAssertions
{
    private const int ModuleCount = 13;

    internal static IReadOnlyList<AssertionObservation> ForStableExport(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var assertions = new List<AssertionObservation>();
        for (var index = 1; index <= 4; index++)
        {
            var semantic = Semantic(warm[index]);
            assertions.Add(Check(
                $"local-stable-export-generation-{index}-real-entry-statistics",
                LocalReuseApplied(semantic) && semantic.CheckedFileCount == 1 &&
                semantic.SkippedFileCount == 12 && HasCheckedPathAccounting(semantic, 1) &&
                semantic.SemanticCheckEntriesObserved == true && semantic.FallbackCount == 0,
                FormatSemantic(semantic)));
        }

        assertions.Add(Check("local-stable-export-error-and-recovery",
            HasErrorAt(warm[3].Compilation, "src/stable/value.ts") &&
            warm[2].Compilation.DiagnosticCounts.Errors == 0 &&
            warm[4].Compilation.DiagnosticCounts.Errors == 0,
            FormatErrors(warm[3].Compilation)));
        assertions.Add(Check("local-stable-export-all-cold-diffs-pass",
            diffs.All(static diff => diff.Passed), $"{diffs.Count(static diff => diff.Passed)}/{diffs.Count}"));
        return assertions;
    }

    internal static IReadOnlyList<AssertionObservation> ForNonstableApi(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var breakGeneration = Semantic(warm[1]);
        var recoveryGeneration = Semantic(warm[2]);
        return
        [
            Check("local-nonstable-api-break-catches-consumer-error",
                HasErrorAt(warm[1].Compilation, "src/unstable/consumer.ts") &&
                HasErrorAt(cold[1], "src/unstable/consumer.ts"),
                FormatErrors(warm[1].Compilation)),
            Check("local-nonstable-api-falls-back-to-component-check",
                !LocalReuseApplied(breakGeneration) && breakGeneration.FallbackCount == 0 &&
                breakGeneration.CheckedFileCount == 2 && breakGeneration.SkippedFileCount == 11 &&
                HasCheckedPathAccounting(breakGeneration, 2) && breakGeneration.SemanticCheckEntriesObserved == true,
                FormatSemantic(breakGeneration)),
            Check("local-nonstable-api-recovery-clean",
                !LocalReuseApplied(recoveryGeneration) && warm[2].Compilation.DiagnosticCounts.Errors == 0 &&
                recoveryGeneration.CheckedFileCount == 2 && HasCheckedPathAccounting(recoveryGeneration, 2) &&
                diffs.All(static diff => diff.Passed),
                FormatSemantic(recoveryGeneration)),
        ];
    }

    internal static IReadOnlyList<AssertionObservation> ForReexport(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var stable = Semantic(warm[1]);
        var typeBreak = Semantic(warm[2]);
        var recovery = Semantic(warm[3]);
        var barrelBreak = Semantic(warm[4]);
        var barrelRecovery = Semantic(warm[5]);
        return
        [
            Check("local-reexport-stable-source-skips-chain",
                LocalReuseApplied(stable) && stable.CheckedFileCount == 1 && stable.SkippedFileCount == 12 &&
                HasCheckedPathAccounting(stable, 1) && stable.SemanticCheckEntriesObserved == true,
                FormatSemantic(stable)),
            Check("local-reexport-type-change-rechecks-chain",
                !LocalReuseApplied(typeBreak) && typeBreak.CheckedFileCount == 3 && typeBreak.SkippedFileCount == 10 &&
                HasCheckedPathAccounting(typeBreak, 3) && HasErrorAt(warm[2].Compilation, "src/reexport/consumer.ts"),
                FormatSemantic(typeBreak)),
            Check("local-reexport-type-recovery-clean",
                !LocalReuseApplied(recovery) && recovery.CheckedFileCount == 3 &&
                HasCheckedPathAccounting(recovery, 3) && warm[3].Compilation.DiagnosticCounts.Errors == 0,
                FormatSemantic(recovery)),
            Check("local-reexport-barrel-change-rechecks-chain-with-error",
                !LocalReuseApplied(barrelBreak) && barrelBreak.CheckedFileCount == 3 &&
                HasCheckedPathAccounting(barrelBreak, 3) && HasErrorAt(warm[4].Compilation, "src/reexport/consumer.ts"),
                FormatSemantic(barrelBreak)),
            Check("local-reexport-barrel-recovery-clean",
                !LocalReuseApplied(barrelRecovery) && barrelRecovery.CheckedFileCount == 3 &&
                HasCheckedPathAccounting(barrelRecovery, 3) && warm[5].Compilation.DiagnosticCounts.Errors == 0 &&
                diffs.All(static diff => diff.Passed),
                FormatSemantic(barrelRecovery)),
        ];
    }

    internal static IReadOnlyList<AssertionObservation> ForCycle(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var cycleBreak = Semantic(warm[1]);
        var cycleRecovery = Semantic(warm[2]);
        return
        [
            Check("local-cycle-break-rebuilds-only-cycle-component",
                !LocalReuseApplied(cycleBreak) && cycleBreak.CheckedFileCount == 3 && cycleBreak.SkippedFileCount == 1 &&
                HasCheckedPathAccounting(cycleBreak, 3) && HasPlanFallback(cycleBreak, "CycleDetected") &&
                HasErrorAt(warm[1].Compilation, "src/cycle/consumer.ts"),
                FormatSemantic(cycleBreak)),
            Check("local-cycle-recovery-clean",
                cycleRecovery.CheckedFileCount == 3 && HasCheckedPathAccounting(cycleRecovery, 3) &&
                cycleRecovery.SkippedFileCount == 1 && warm[2].Compilation.DiagnosticCounts.Errors == 0 &&
                diffs.All(static diff => diff.Passed),
                FormatSemantic(cycleRecovery)),
        ];
    }

    internal static IReadOnlyList<AssertionObservation> ForExpando(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var change = Semantic(warm[1]);
        var recovery = Semantic(warm[2]);
        return
        [
            Check("local-expando-change-fails-closed-to-component-check",
                !LocalReuseApplied(change) && change.Decision == "Incremental" &&
                change.CheckedFileCount == 2 && change.SkippedFileCount == 1 &&
                HasCheckedPathAccounting(change, 2) && change.FallbackCount == 0 &&
                change.SemanticCheckEntriesObserved == true && diffs[1].Passed,
                FormatSemantic(change)),
            Check("local-expando-recovery-cold-identical",
                !LocalReuseApplied(recovery) && recovery.Decision == "Incremental" &&
                recovery.CheckedFileCount == 2 && recovery.SkippedFileCount == 1 &&
                HasCheckedPathAccounting(recovery, 2) && recovery.FallbackCount == 0 &&
                warm[2].Compilation.DiagnosticCounts.Errors == 0 &&
                diffs.All(static diff => diff.Passed),
                FormatSemantic(recovery)),
        ];
    }

    internal static IReadOnlyList<AssertionObservation> ForErrorExternalRecovery(
        IReadOnlyList<CompilationObservation> cold,
        IReadOnlyList<WarmGenerationObservation> warm,
        IReadOnlyList<GenerationDiffObservation> diffs)
    {
        var assertions = new List<AssertionObservation>
        {
            Check("local-error-external-stable-error-local",
                LocalReuseApplied(Semantic(warm[1])) && Semantic(warm[1]).CheckedFileCount == 1 &&
                HasErrorAt(warm[1].Compilation, "src/stable/value.ts"),
                FormatSemantic(Semantic(warm[1]))),
            Check("local-error-external-stable-recovery-local",
                LocalReuseApplied(Semantic(warm[2])) && Semantic(warm[2]).CheckedFileCount == 1 &&
                warm[2].Compilation.DiagnosticCounts.Errors == 0,
                FormatSemantic(Semantic(warm[2]))),
        };
        foreach (var index in new[] { 3, 4, 5, 6, 7, 8 })
        {
            var semantic = Semantic(warm[index]);
            assertions.Add(Check($"local-error-external-full-fallback-{index}",
                !LocalReuseApplied(semantic) && semantic.FallbackCount > 0 &&
                semantic.CheckedFileCount is ModuleCount or (ModuleCount + 1) && semantic.SkippedFileCount == 0 &&
                HasExactProjectEntries(semantic, cold[index].ProjectCheckerEntryCount),
                FormatSemantic(semantic)));
        }

        assertions.Add(Check("local-error-external-parse-recovers-clean",
            HasErrorAt(warm[3].Compilation, "src/standalone/a.ts") &&
            warm[4].Compilation.DiagnosticCounts.Errors == 0 &&
            warm[6].Compilation.DiagnosticCounts.Errors == 0 &&
            warm[8].Compilation.DiagnosticCounts.Errors == 0,
            FormatErrors(warm[3].Compilation)));
        assertions.Add(Check("local-error-external-local-reuse-resumes",
            LocalReuseApplied(Semantic(warm[9])) && Semantic(warm[9]).CheckedFileCount == 1 &&
            Semantic(warm[9]).SkippedFileCount == 12 && HasCheckedPathAccounting(Semantic(warm[9]), 1) &&
            diffs.All(static diff => diff.Passed),
            FormatSemantic(Semantic(warm[9]))));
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
        var requiredCoverage = new[]
        {
            "stable-export", "nonstable-api", "external-dependency", "error-recovery", "object-expando",
            "reexport", "cycle", "fallback", "local-reuse", "checker-stats",
        };
        var missingCoverage = requiredCoverage.Where(tag => !coverage.Contains(tag)).ToArray();
        assertions.Add(Check("local-long-sequence-steps-and-coverage",
            steps >= 300 && missingCoverage.Length == 0,
            $"steps={steps} coverage={string.Join(',', coverage.Order(StringComparer.Ordinal))} missing={string.Join(',', missingCoverage)}"));

        var semantic = warm.Select(static generation => generation.Driver.SemanticIncremental)
            .Where(static item => item.Enabled).ToArray();
        var localApplied = semantic.Count(LocalReuseApplied);
        var componentRechecks = semantic.Count(static item =>
            item.FallbackCount == 0 && !LocalReuseApplied(item) && item.Decision is not (null or "Baseline" or "NoChanges"));
        var fullFallbacks = semantic.Count(static item => (item.FallbackCount ?? 0) > 0);
        var entryStatsMatch = warm.Count == cold.Count && warm.Select((generation, index) =>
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
                       : HasCheckedPathAccounting(item, item.CheckedFileCount));
        }).All(static match => match);
        var localStatsValid = semantic.Where(LocalReuseApplied).All(static item =>
            item.CheckedFileCount == 1 && item.SkippedFileCount > 0 &&
            HasCheckedPathAccounting(item, 1) && item.SemanticCheckEntriesObserved == true &&
            item.FallbackCount == 0);
        assertions.Add(Check("local-long-sequence-real-checker-statistics",
            localApplied > 0 && componentRechecks > 0 && fullFallbacks > 0 && entryStatsMatch && localStatsValid,
            $"localApplied={localApplied} componentRechecks={componentRechecks} fullFallbacks={fullFallbacks} entryStatsMatch={entryStatsMatch} localStatsValid={localStatsValid}"));

        var violations = new List<string>();
        var fullBlocks = steps / 20;
        for (var block = 0; block < fullBlocks; block++)
        {
            var start = block * 20;
            if (LocalReuseApplied(Semantic(warm[start + 1])) is false || Semantic(warm[start + 1]).CheckedFileCount != 1 ||
                LocalReuseApplied(Semantic(warm[start + 2])) is false || Semantic(warm[start + 2]).CheckedFileCount != 1 ||
                LocalReuseApplied(Semantic(warm[start + 3])) is false || Semantic(warm[start + 4]).CheckedFileCount != 1 ||
                LocalReuseApplied(Semantic(warm[start + 7])) is false || Semantic(warm[start + 7]).CheckedFileCount != 1 ||
                LocalReuseApplied(Semantic(warm[start + 20])) is false || Semantic(warm[start + 20]).CheckedFileCount != 1)
            {
                violations.Add($"b{block}:local");
            }

            if (LocalReuseApplied(Semantic(warm[start + 5])) || Semantic(warm[start + 5]).CheckedFileCount != 2 ||
                LocalReuseApplied(Semantic(warm[start + 6])) || Semantic(warm[start + 6]).CheckedFileCount != 2 ||
                LocalReuseApplied(Semantic(warm[start + 8])) || Semantic(warm[start + 8]).CheckedFileCount != 3 ||
                LocalReuseApplied(Semantic(warm[start + 9])) || Semantic(warm[start + 9]).CheckedFileCount != 3 ||
                LocalReuseApplied(Semantic(warm[start + 10])) || Semantic(warm[start + 10]).CheckedFileCount != 3 ||
                LocalReuseApplied(Semantic(warm[start + 11])) || Semantic(warm[start + 11]).CheckedFileCount != 3 ||
                LocalReuseApplied(Semantic(warm[start + 13])) || Semantic(warm[start + 13]).CheckedFileCount != 3)
            {
                violations.Add($"b{block}:component");
            }

            if (!HasPlanFallback(Semantic(warm[start + 12]), "CycleDetected") ||
                Semantic(warm[start + 12]).CheckedFileCount != 3)
            {
                violations.Add($"b{block}:cycle");
            }

            foreach (var offset in new[] { 14, 15, 16, 17, 18, 19 })
            {
                var full = Semantic(warm[start + offset]);
                if ((full.FallbackCount ?? 0) == 0 || full.SkippedFileCount != 0 ||
                    !HasExactProjectEntries(full, cold[start + offset].ProjectCheckerEntryCount))
                {
                    violations.Add($"b{block}:full{offset}");
                }
            }
        }
        assertions.Add(Check("local-long-sequence-block-support-and-fallback",
            violations.Count == 0,
            violations.Count == 0 ? $"fullBlocks={fullBlocks}" : string.Join(',', violations.Take(12))));

        var fullSequenceEndsClean = steps % 20 != 0 ||
            (cold[^1].DiagnosticCounts.Errors == 0 && warm[^1].Compilation.DiagnosticCounts.Errors == 0);
        assertions.Add(Check("local-long-sequence-final-generation-clean",
            fullSequenceEndsClean,
            $"coldErrors={cold[^1].DiagnosticCounts.Errors} warmErrors={warm[^1].Compilation.DiagnosticCounts.Errors}"));
        assertions.Add(Check("local-long-sequence-all-cold-diffs-pass",
            diffs.All(static diff => diff.Passed),
            $"passed={diffs.Count(static diff => diff.Passed)}/{diffs.Count}"));

        var first = SerializeSteps(seed, steps);
        var second = SerializeSteps(seed, steps);
        assertions.Add(Check("local-long-sequence-generator-deterministic",
            string.Equals(first, second, StringComparison.Ordinal),
            $"seed={seed} steps={steps} serializedLength={first.Length}"));
        return assertions;
    }

    private static string SerializeSteps(uint seed, int steps)
    {
        var document = new InputSequenceDocument(
            ObserverSchema.Version,
            "local-long-sequence",
            "local reuse determinism probe",
            [],
            SemanticScenarioDefinitions.NormalizeEditSteps(
                SemanticLocalReuseScenarioDefinitions.BuildLongSequenceSteps(seed, steps)));
        return JsonSerializer.Serialize(document, JsonIo.Options);
    }

    private static SemanticIncrementalObservation Semantic(WarmGenerationObservation generation) =>
        generation.Driver.SemanticIncremental;

    private static bool LocalReuseApplied(SemanticIncrementalObservation semantic) =>
        semantic.Details is not null &&
        semantic.Details.TryGetValue("localReuseApplied", out var value) &&
        string.Equals(value, "true", StringComparison.Ordinal);

    private static bool HasExactProjectEntries(SemanticIncrementalObservation semantic, int? expectedProjectEntries) =>
        semantic.ProjectSemanticCheckEntryCount == expectedProjectEntries &&
        semantic.BundledLibrarySemanticCheckEntryCount is >= 0 &&
        semantic.SemanticCheckEntryCount ==
            semantic.ProjectSemanticCheckEntryCount + semantic.BundledLibrarySemanticCheckEntryCount;

    private static bool HasCheckedPathAccounting(
        SemanticIncrementalObservation semantic,
        int? expectedCheckedPaths)
    {
        if (semantic.CheckedFileCount != expectedCheckedPaths ||
            expectedCheckedPaths is not int expected ||
            expected < 0 ||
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

        return checkedPaths == expected &&
               unexpected == 0 &&
               projectEntries >= checkedPaths;
    }

    private static bool HasPlanFallback(SemanticIncrementalObservation semantic, string reason) =>
        semantic.PlanFallbackReasons?.Any(item => item.Reason == reason && item.Count > 0) == true;

    private static bool HasErrorAt(CompilationObservation observation, string relativePath) =>
        observation.Diagnostics.Any(diagnostic =>
            diagnostic.Severity == "error" && string.Equals(diagnostic.RelativePath, relativePath, StringComparison.Ordinal));

    private static string FormatSemantic(SemanticIncrementalObservation semantic) =>
        $"decision={semantic.Decision} checked={semantic.CheckedFileCount} skipped={semantic.SkippedFileCount} entries={semantic.SemanticCheckEntryCount} projectEntries={semantic.ProjectSemanticCheckEntryCount} bundledLibraryEntries={semantic.BundledLibrarySemanticCheckEntryCount} observed={semantic.SemanticCheckEntriesObserved} local={LocalReuseApplied(semantic)} fallbacks={semantic.FallbackCount}";

    private static string FormatErrors(CompilationObservation observation) =>
        observation.Diagnostics.Count == 0
            ? "no diagnostics"
            : string.Join("; ", observation.Diagnostics.Take(4).Select(static diagnostic =>
                $"{diagnostic.RelativePath}:TS{diagnostic.Code}:{diagnostic.Message}"));

    private static AssertionObservation Check(string name, bool passed, string detail) =>
        new(name, passed, detail);
}
