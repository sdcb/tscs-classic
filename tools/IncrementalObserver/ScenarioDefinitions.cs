namespace TypeScriptCS.IncrementalObserver;

internal sealed record ScenarioDefinition(
    string Name,
    string Description,
    IReadOnlyList<string> Coverage,
    IReadOnlyList<SequenceStep> EditSteps,
    Func<IReadOnlyList<CompilationObservation>, IReadOnlyList<WarmGenerationObservation>, IReadOnlyList<GenerationDiffObservation>, IReadOnlyList<AssertionObservation>> SpecificAssertions)
{
    public string FixtureName { get; init; } = "DailyProject";
}

internal static class ScenarioDefinitions
{
    internal static IReadOnlyList<ScenarioDefinition> Build(uint seed, int longSteps)
    {
        var scenarios = new List<ScenarioDefinition>
        {
            BuildLocalEdit(),
            BuildApiEdit(),
            BuildDependencyChain(),
            BuildCycle(),
            BuildAddDeleteModify(),
            BuildErrorRecovery(),
        };
        if (longSteps > 0)
        {
            scenarios.Add(BuildLongSequence(seed, longSteps));
        }

        return scenarios;
    }

    private static ScenarioDefinition BuildLocalEdit() =>
        new(
            "local-edit",
            "Body-only edits keep the export API stable and exercise local syntax reparsing with downstream syntax reuse.",
            ["local", "modify", "syntax-reuse"],
            [
                Step("local literal edit", ["local", "modify"], Write("src/main.ts", DailyFixtureTemplates.MainSource("main-v2", "local-1"))),
                Step("second local edit", ["local", "modify"], Write("src/main.ts", DailyFixtureTemplates.MainSource("main-v3", "local-2"))),
            ],
            ScenarioAssertions.ForLocalEdit);

    private static ScenarioDefinition BuildApiEdit() =>
        new(
            "api-edit",
            "An exported interface changes while consumers retain their syntax, producing a semantic error and then recovery.",
            ["api", "modify", "semantic-propagation", "recovery"],
            [
                Step("API label becomes number", ["api", "modify"], Write("src/core.ts", DailyFixtureTemplates.Core("core-v1", numericLabel: true))),
                Step("API label restored to string", ["api", "recovery", "modify"], Write("src/core.ts", DailyFixtureTemplates.Core("core-v2", numericLabel: false))),
            ],
            ScenarioAssertions.ForApiEdit);

    private static ScenarioDefinition BuildDependencyChain() =>
        new(
            "dependency-chain",
            "A leaf export changes through a three-module chain and a top-level consumer, then recovers.",
            ["dependency-chain", "modify", "semantic-propagation", "recovery"],
            [
                Step("chain leaf text becomes number", ["dependency-chain", "modify"], Write("src/chain/level3.ts", DailyFixtureTemplates.ChainLevel3(numeric: true, "break"))),
                Step("chain leaf restored to string", ["dependency-chain", "recovery", "modify"], Write("src/chain/level3.ts", DailyFixtureTemplates.ChainLevel3(numeric: false, "fixed"))),
            ],
            ScenarioAssertions.ForDependencyChain);

    private static ScenarioDefinition BuildCycle() =>
        new(
            "cycle",
            "Mutually importing interface declarations change one side of a cycle and affect an unchanged cycle consumer.",
            ["cycle", "modify", "semantic-propagation", "recovery"],
            [
                Step("cycle B gains required tag", ["cycle", "modify"], Write("src/cycle/b.ts", DailyFixtureTemplates.CycleB(withTag: true, "break"))),
                Step("cycle B restores shape", ["cycle", "recovery", "modify"], Write("src/cycle/b.ts", DailyFixtureTemplates.CycleB(withTag: false, "fixed"))),
            ],
            ScenarioAssertions.ForCycle);

    private static ScenarioDefinition BuildAddDeleteModify() =>
        new(
            "add-delete-modify",
            "Adds, deletes and modifies physical fixture files through cumulative overlays, including a deleted import.",
            ["add", "delete", "modify", "recovery"],
            [
                Step("modify imported feature type", ["modify"], Write("src/features/feature.ts", DailyFixtureTemplates.Feature(invalidType: true, "broken"))),
                Step("delete imported feature", ["delete"], Delete("src/features/feature.ts")),
                Step("re-add clean feature", ["add", "recovery"], Write("src/features/feature.ts", DailyFixtureTemplates.Feature(invalidType: false, "restored"))),
                Step("add generated feature file", ["add"], Write("src/features/generated-01.ts", DailyFixtureTemplates.GeneratedFeature(1, 101))),
                Step("delete generated feature file", ["delete"], Delete("src/features/generated-01.ts")),
            ],
            ScenarioAssertions.ForAddDeleteModify);

    private static ScenarioDefinition BuildErrorRecovery() =>
        new(
            "error-recovery",
            "A parse error and a semantic error are introduced and cleared while unchanged modules retain syntax reuse.",
            ["error-recovery", "syntax-error", "semantic-error", "recovery"],
            [
                Step("introduce syntax error", ["error-recovery", "syntax-error"], Write("src/recovery/broken.ts", DailyFixtureTemplates.Recovery("syntax", "syntax"))),
                Step("replace with type error", ["error-recovery", "semantic-error"], Write("src/recovery/broken.ts", DailyFixtureTemplates.Recovery("type", "type"))),
                Step("clear diagnostics", ["error-recovery", "recovery"], Write("src/recovery/broken.ts", DailyFixtureTemplates.Recovery("clean", "fixed"))),
            ],
            ScenarioAssertions.ForErrorRecovery);

    private static ScenarioDefinition BuildLongSequence(uint seed, int steps)
    {
        var editSteps = BuildLongSequenceSteps(seed, steps);
        return new ScenarioDefinition(
            "long-sequence",
            $"Deterministic {steps}-edit xorshift32(seed={seed}) sequence mixing local, API, chain, cycle, add/delete, modify and recovery operations.",
            ["long-sequence", "seeded", "reproducible", "local", "api", "dependency-chain", "cycle", "add", "delete", "modify", "error-recovery"],
            editSteps,
            (cold, warm, diffs) => ScenarioAssertions.ForLongSequence(seed, steps, cold, warm, diffs));
    }

    internal static IReadOnlyList<SequenceStep> BuildLongSequenceSteps(uint seed, int steps)
    {
        var rng = new XorShift32(seed);
        var editSteps = new List<SequenceStep>(steps);
        var generated = 0;
        var block = 0;
        var patternIndex = 0;
        var lastGeneratedPath = string.Empty;
        while (editSteps.Count < steps)
        {
            var caseId = patternIndex % 14;
            var salt = rng.Next().ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
            var revision = $"b{block}-p{patternIndex}-{salt}";
            SequenceStep step;
            switch (caseId)
            {
                case 0:
                    step = Step($"block {block} local edit", ["long-sequence", "local", "modify"],
                        Write("src/main.ts", DailyFixtureTemplates.MainSource($"main-{block}-{salt}", revision)));
                    break;
                case 1:
                    step = Step($"block {block} API break", ["long-sequence", "api", "modify"],
                        Write("src/core.ts", DailyFixtureTemplates.Core($"core-{block}-{salt}", numericLabel: true)));
                    break;
                case 2:
                    step = Step($"block {block} API recover", ["long-sequence", "api", "recovery", "modify"],
                        Write("src/core.ts", DailyFixtureTemplates.Core($"core-{block}-{salt}", numericLabel: false)));
                    break;
                case 3:
                    step = Step($"block {block} chain break", ["long-sequence", "dependency-chain", "modify"],
                        Write("src/chain/level3.ts", DailyFixtureTemplates.ChainLevel3(numeric: true, revision)));
                    break;
                case 4:
                    step = Step($"block {block} chain recover", ["long-sequence", "dependency-chain", "recovery", "modify"],
                        Write("src/chain/level3.ts", DailyFixtureTemplates.ChainLevel3(numeric: false, revision)));
                    break;
                case 5:
                    step = Step($"block {block} cycle break", ["long-sequence", "cycle", "modify"],
                        Write("src/cycle/b.ts", DailyFixtureTemplates.CycleB(withTag: true, revision)));
                    break;
                case 6:
                    step = Step($"block {block} cycle recover", ["long-sequence", "cycle", "recovery", "modify"],
                        Write("src/cycle/b.ts", DailyFixtureTemplates.CycleB(withTag: false, revision)));
                    break;
                case 7:
                    generated++;
                    lastGeneratedPath = $"src/features/generated-{generated:000}.ts";
                    step = Step($"block {block} add generated file", ["long-sequence", "add"],
                        Write(lastGeneratedPath, DailyFixtureTemplates.GeneratedFeature(generated, rng.Next() % 10_000)));
                    break;
                case 8:
                    step = Step($"block {block} modify feature", ["long-sequence", "modify"],
                        Write("src/features/feature.ts", DailyFixtureTemplates.Feature(invalidType: false, revision)));
                    break;
                case 9:
                    step = Step($"block {block} delete generated file", ["long-sequence", "delete"],
                        Delete(lastGeneratedPath));
                    break;
                case 10:
                    step = Step($"block {block} syntax error", ["long-sequence", "error-recovery", "syntax-error"],
                        Write("src/recovery/broken.ts", DailyFixtureTemplates.Recovery("syntax", revision)));
                    break;
                case 11:
                    step = Step($"block {block} semantic error", ["long-sequence", "error-recovery", "semantic-error"],
                        Write("src/recovery/broken.ts", DailyFixtureTemplates.Recovery("type", revision)));
                    break;
                case 12:
                    step = Step($"block {block} recovery clean", ["long-sequence", "error-recovery", "recovery"],
                        Write("src/recovery/broken.ts", DailyFixtureTemplates.Recovery("clean", revision)));
                    break;
                default:
                    step = Step($"block {block} local clean", ["long-sequence", "local", "modify"],
                        Write("src/main.ts", DailyFixtureTemplates.MainSource($"main-{block}-{salt}", $"{revision}-tail")));
                    break;
            }

            editSteps.Add(step);
            patternIndex++;
            if (patternIndex % 14 == 0)
            {
                block++;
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

    private static EditOperation Write(string path, string content) =>
        new("write", path, content);

    private static EditOperation Delete(string path) =>
        new("delete", path);
}
