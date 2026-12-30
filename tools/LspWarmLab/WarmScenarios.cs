using System.Text;
using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal static class WarmScenarioNames
{
    public const string TwoModule = "two-module";
    public const string Connected = "connected";
    public const string Components = "components";

    public static bool IsSupported(string scenario) => scenario is TwoModule or Connected or Components;

    public static bool RequiresLocalReuse(string scenario) => scenario is Connected or Components;
}

internal sealed record WarmScenarioStep(
    string Name,
    string DocumentKey,
    string NewText,
    IReadOnlyList<ExpectedDiagnosticRule> Expectations,
    WarmTelemetryExpectation Telemetry,
    bool VerifyUtf16Range);

internal sealed class WarmScenarioDefinition
{
    public WarmScenarioDefinition(
        string name,
        string projectKey,
        IReadOnlyDictionary<string, string> baselineFiles,
        IReadOnlyList<string> openOrder,
        IReadOnlyList<WarmScenarioStep> steps,
        string utf16ProbeDescription)
    {
        Name = name;
        ProjectKey = projectKey;
        BaselineFiles = baselineFiles;
        OpenOrder = openOrder;
        Steps = steps;
        Utf16ProbeDescription = utf16ProbeDescription;
    }

    public string Name { get; }
    public string ProjectKey { get; }
    public IReadOnlyDictionary<string, string> BaselineFiles { get; }
    public IReadOnlyList<string> OpenOrder { get; }
    public IReadOnlyList<WarmScenarioStep> Steps { get; }
    public string Utf16ProbeDescription { get; }
    public string TsConfigPath => $"{ProjectKey}/tsconfig.json";
    public int ModuleCount => OpenOrder.Count;
    public WarmTelemetryExpectation BaselineTelemetryExpectation => new(
        Decision: "Baseline",
        Eligible: true,
        LocalReuseApplied: false,
        Modules: ModuleCount,
        Parsed: ModuleCount,
        Checked: ModuleCount,
        Skipped: 0,
        Entries: ModuleCount,
        Observed: true,
        ActiveComponents: 0,
        SkippedComponents: 0,
        Cyclic: 0,
        Fallbacks: "none");

    public void MaterializeTemplate(string destination)
    {
        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        foreach (var pair in BaselineFiles)
        {
            var path = Path.Combine(destination, pair.Key.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, pair.Value, utf8NoBom);
        }
    }

    public JsonObject BuildManifest()
    {
        var files = new JsonArray();
        foreach (var pair in BaselineFiles.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            files.Add(new JsonObject
            {
                ["path"] = pair.Key,
                ["bytes"] = Encoding.UTF8.GetByteCount(pair.Value),
                ["sha256"] = PathTools.Sha256Text(pair.Value),
            });
        }

        var steps = new JsonArray();
        foreach (var step in Steps)
        {
            steps.Add(new JsonObject
            {
                ["name"] = step.Name,
                ["document"] = step.DocumentKey,
                ["verifyUtf16Range"] = step.VerifyUtf16Range,
                ["localReuse"] = new JsonObject
                {
                    ["decision"] = step.Telemetry.Decision,
                    ["eligible"] = step.Telemetry.Eligible,
                    ["localReuseApplied"] = step.Telemetry.LocalReuseApplied,
                    ["modules"] = step.Telemetry.Modules,
                    ["parsed"] = step.Telemetry.Parsed,
                    ["checked"] = step.Telemetry.Checked,
                    ["skipped"] = step.Telemetry.Skipped,
                    ["entries"] = step.Telemetry.Entries,
                    ["observed"] = step.Telemetry.Observed,
                    ["activeComponents"] = step.Telemetry.ActiveComponents,
                    ["skippedComponents"] = step.Telemetry.SkippedComponents,
                    ["cyclic"] = step.Telemetry.Cyclic,
                    ["fallbacks"] = step.Telemetry.Fallbacks,
                    ["planFallbacks"] = step.Telemetry.PlanFallbacks,
                    ["recovery"] = step.Telemetry.Recovery,
                },
            });
        }

        return new JsonObject
        {
            ["scenario"] = Name,
            ["projects"] = new JsonArray(ProjectKey),
            ["workspaceFolders"] = new JsonArray(ProjectKey),
            ["files"] = files,
            ["openOrder"] = new JsonArray(OpenOrder.Select(static key => (JsonNode?)JsonValue.Create(key)).ToArray()),
            ["steps"] = steps,
            ["unsavedOnly"] = true,
            ["positionEncoding"] = "utf-16",
            ["utf16Probe"] = Utf16ProbeDescription,
            ["baselineTelemetry"] = new JsonObject
            {
                ["modules"] = ModuleCount,
                ["parsed"] = ModuleCount,
                ["checked"] = ModuleCount,
                ["skipped"] = 0,
                ["entries"] = ModuleCount,
                ["observed"] = true,
            },
        };
    }
}

internal static class WarmScenarioCatalog
{
    public static WarmScenarioDefinition Create(string scenario) => scenario switch
    {
        WarmScenarioNames.Connected => CreateConnected(),
        WarmScenarioNames.Components => CreateComponents(),
        _ => throw new ArgumentException($"Scenario '{scenario}' has no local-reuse definition."),
    };

    private static WarmScenarioDefinition CreateConnected()
    {
        const string config = """
        {
          "compilerOptions": {
            "strict": true,
            "noEmit": true,
            "target": "ES2022",
            "module": "ESNext",
            "moduleResolution": "Bundler",
            "lib": ["ES2022"],
            "types": []
          },
          "include": ["src/**/*.ts"]
        }
        """;
        const string valueBase = """
        export const value: number = 1;
        export function format(input: number): number {
            return input + 1;
        }
        """;
        const string valueImplementation = """
        export const value: number = 2;
        export function format(input: number): number {
            return input + 2;
        }
        """;
        const string valueBrokenApi = """
        export const value: string = "bad";
        export function format(input: number): number {
            return input + 2;
        }
        """;
        const string consumer = """
        import { value } from "./value";

        export const result: number = value;
        export const consumerLabel: string = "connected";
        """;
        const string entryBase = """
        import { result } from "./consumer";

        export const glyph: string = "😀"; export const doubled: number = result + 1;
        """;
        var entrySafeEdit = entryBase.Replace(
            "result + 1;",
            "result + 2;",
            StringComparison.Ordinal);
        var entryResumed = entryBase.Replace(
            "result + 1;",
            "result + 3;",
            StringComparison.Ordinal);
        var entryParseError = entryBase.Replace(
            "result + 1;",
            "result + ;",
            StringComparison.Ordinal);
        const string isolatedOne = "export const isolatedOne: number = 1;\n";
        const string isolatedTwo = "export const isolatedTwo: string = \"two\";\n";

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["project/tsconfig.json"] = config,
            ["project/src/value.ts"] = valueBase,
            ["project/src/consumer.ts"] = consumer,
            ["project/src/entry.ts"] = entryBase,
            ["project/src/isolated/one.ts"] = isolatedOne,
            ["project/src/isolated/two.ts"] = isolatedTwo,
        };
        var openOrder = new[]
        {
            "project/src/value.ts",
            "project/src/consumer.ts",
            "project/src/entry.ts",
            "project/src/isolated/one.ts",
            "project/src/isolated/two.ts",
        };
        WarmTelemetryExpectation Expect(
            string decision,
            bool eligible,
            bool applied,
            int checkedFiles,
            int skippedFiles,
            int entries,
            int activeComponents,
            int skippedComponents,
            string fallbacks = "none",
            string recovery = "None",
            string detail = "none") => new(
                Decision: decision,
                Eligible: eligible,
                LocalReuseApplied: applied,
                Modules: 5,
                Parsed: 5,
                Checked: checkedFiles,
                Skipped: skippedFiles,
                Entries: entries,
                Observed: true,
                ActiveComponents: activeComponents,
                SkippedComponents: skippedComponents,
                Cyclic: 0,
                Fallbacks: fallbacks,
                Recovery: recovery,
                Detail: detail);
        var steps = new[]
        {
            Step(
                "leaf.safe-edit",
                "project/src/entry.ts",
                entrySafeEdit,
                [],
                Expect("Incremental", true, true, checkedFiles: 1, skippedFiles: 4, entries: 1, activeComponents: 1, skippedComponents: 2),
                verifyUtf16Range: true),
            Step(
                "api.stable-implementation",
                "project/src/value.ts",
                valueImplementation,
                [],
                Expect("Incremental", true, true, checkedFiles: 1, skippedFiles: 4, entries: 1, activeComponents: 1, skippedComponents: 2),
                verifyUtf16Range: false),
            Step(
                "api.invalidation",
                "project/src/value.ts",
                valueBrokenApi,
                [new ExpectedDiagnosticRule("project/src/consumer.ts", "2322", 1)],
                Expect("Incremental", true, false, checkedFiles: 3, skippedFiles: 2, entries: 3, activeComponents: 1, skippedComponents: 2),
                verifyUtf16Range: false),
            Step(
                "api.restore",
                "project/src/value.ts",
                valueBase,
                [],
                Expect("Incremental", true, false, checkedFiles: 3, skippedFiles: 2, entries: 3, activeComponents: 1, skippedComponents: 2),
                verifyUtf16Range: false),
            Step(
                "parse.error",
                "project/src/entry.ts",
                entryParseError,
                [new ExpectedDiagnosticRule("project/src/entry.ts", null, 1)],
                Expect("FullRebuild", false, false, checkedFiles: 5, skippedFiles: 0, entries: 4, activeComponents: 0, skippedComponents: 0, fallbacks: "GraphCaptureUnsupported:1", detail: "parse-errors"),
                verifyUtf16Range: true),
            Step(
                "parse.recovery",
                "project/src/entry.ts",
                entryBase,
                [],
                Expect("FullRebuild", true, false, checkedFiles: 5, skippedFiles: 0, entries: 5, activeComponents: 0, skippedComponents: 0, fallbacks: "SessionIneligible:1", detail: "parse-errors"),
                verifyUtf16Range: true),
            Step(
                "leaf.resume-local-reuse",
                "project/src/entry.ts",
                entryResumed,
                [],
                Expect("Incremental", true, true, checkedFiles: 1, skippedFiles: 4, entries: 1, activeComponents: 1, skippedComponents: 2),
                verifyUtf16Range: true),
            Step(
                "leaf.restore",
                "project/src/entry.ts",
                entryBase,
                [],
                Expect("Incremental", true, true, checkedFiles: 1, skippedFiles: 4, entries: 1, activeComponents: 1, skippedComponents: 2),
                verifyUtf16Range: true),
        };

        return new WarmScenarioDefinition(
            WarmScenarioNames.Connected,
            "project",
            files,
            openOrder,
            steps,
            "src/entry.ts edit range starts after an astral emoji on the same line; UTF-16 code units differ from Unicode scalar counts.");
    }

    private static WarmScenarioDefinition CreateComponents()
    {
        const string config = """
        {
          "compilerOptions": {
            "strict": true,
            "noEmit": true,
            "target": "ES2022",
            "module": "ESNext",
            "moduleResolution": "Bundler",
            "lib": ["ES2022"],
            "types": []
          },
          "include": ["src/**/*.ts"]
        }
        """;
        const string alphaValue = "export const alphaValue: number = 1;\n";
        const string alphaValueBroken = "export const alphaValue: string = \"bad\";\n";
        const string alphaLeafBase = """
        import { alphaValue } from "./value";

        export const glyph: string = "😀"; export const alphaResult: number = alphaValue + 1;
        """;
        var alphaLeafSecond = alphaLeafBase.Replace(
            "alphaValue + 1;",
            "alphaValue + 2;",
            StringComparison.Ordinal);
        var alphaLeafResumed = alphaLeafBase.Replace(
            "alphaValue + 1;",
            "alphaValue + 3;",
            StringComparison.Ordinal);
        var alphaLeafParseError = alphaLeafBase.Replace(
            "alphaValue + 1;",
            "alphaValue + ;",
            StringComparison.Ordinal);
        const string betaValue = "export const betaValue: number = 10;\n";
        const string betaLeafBase = """
        import { betaValue } from "./value";

        export const betaResult: number = betaValue + 2;
        """;
        var betaLeafSecond = betaLeafBase.Replace(
            "betaValue + 2;",
            "betaValue + 3;",
            StringComparison.Ordinal);
        var betaLeafWhileAlphaErrored = betaLeafBase.Replace(
            "betaValue + 2;",
            "betaValue + 4;",
            StringComparison.Ordinal);

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["project/tsconfig.json"] = config,
            ["project/src/alpha/value.ts"] = alphaValue,
            ["project/src/alpha/leaf.ts"] = alphaLeafBase,
            ["project/src/beta/value.ts"] = betaValue,
            ["project/src/beta/leaf.ts"] = betaLeafBase,
        };
        var openOrder = new[]
        {
            "project/src/alpha/value.ts",
            "project/src/alpha/leaf.ts",
            "project/src/beta/value.ts",
            "project/src/beta/leaf.ts",
        };
        var alphaError = new ExpectedDiagnosticRule("project/src/alpha/leaf.ts", "2322", 1);
        WarmTelemetryExpectation Expect(
            string decision,
            bool eligible,
            bool applied,
            int checkedFiles,
            int skippedFiles,
            int entries,
            int activeComponents,
            int skippedComponents,
            string fallbacks = "none",
            string recovery = "None",
            string detail = "none") => new(
                Decision: decision,
                Eligible: eligible,
                LocalReuseApplied: applied,
                Modules: 4,
                Parsed: 4,
                Checked: checkedFiles,
                Skipped: skippedFiles,
                Entries: entries,
                Observed: true,
                ActiveComponents: activeComponents,
                SkippedComponents: skippedComponents,
                Cyclic: 0,
                Fallbacks: fallbacks,
                Recovery: recovery,
                Detail: detail);
        var steps = new[]
        {
            Step(
                "alpha.leaf.safe-edit",
                "project/src/alpha/leaf.ts",
                alphaLeafSecond,
                [],
                Expect("Incremental", true, true, checkedFiles: 1, skippedFiles: 3, entries: 1, activeComponents: 1, skippedComponents: 1),
                verifyUtf16Range: true),
            Step(
                "beta.leaf.safe-edit",
                "project/src/beta/leaf.ts",
                betaLeafSecond,
                [],
                Expect("Incremental", true, true, checkedFiles: 1, skippedFiles: 3, entries: 1, activeComponents: 1, skippedComponents: 1),
                verifyUtf16Range: false),
            Step(
                "alpha.api.invalidation",
                "project/src/alpha/value.ts",
                alphaValueBroken,
                [alphaError],
                Expect("Incremental", true, false, checkedFiles: 2, skippedFiles: 2, entries: 2, activeComponents: 1, skippedComponents: 1),
                verifyUtf16Range: false),
            Step(
                "beta.leaf-while-alpha-errored",
                "project/src/beta/leaf.ts",
                betaLeafWhileAlphaErrored,
                [alphaError],
                Expect("Incremental", true, true, checkedFiles: 1, skippedFiles: 3, entries: 1, activeComponents: 1, skippedComponents: 1),
                verifyUtf16Range: false),
            Step(
                "alpha.api.restore",
                "project/src/alpha/value.ts",
                alphaValue,
                [],
                Expect("Incremental", true, false, checkedFiles: 2, skippedFiles: 2, entries: 2, activeComponents: 1, skippedComponents: 1),
                verifyUtf16Range: false),
            Step(
                "alpha.leaf.parse.error",
                "project/src/alpha/leaf.ts",
                alphaLeafParseError,
                [new ExpectedDiagnosticRule("project/src/alpha/leaf.ts", null, 1)],
                Expect("FullRebuild", false, false, checkedFiles: 4, skippedFiles: 0, entries: 3, activeComponents: 0, skippedComponents: 0, fallbacks: "GraphCaptureUnsupported:1", detail: "parse-errors"),
                verifyUtf16Range: true),
            Step(
                "alpha.leaf.parse.recovery",
                "project/src/alpha/leaf.ts",
                alphaLeafBase,
                [],
                Expect("FullRebuild", true, false, checkedFiles: 4, skippedFiles: 0, entries: 4, activeComponents: 0, skippedComponents: 0, fallbacks: "SessionIneligible:1", detail: "parse-errors"),
                verifyUtf16Range: true),
            Step(
                "alpha.leaf.resume-local-reuse",
                "project/src/alpha/leaf.ts",
                alphaLeafResumed,
                [],
                Expect("Incremental", true, true, checkedFiles: 1, skippedFiles: 3, entries: 1, activeComponents: 1, skippedComponents: 1),
                verifyUtf16Range: true),
            Step(
                "alpha.leaf.restore",
                "project/src/alpha/leaf.ts",
                alphaLeafBase,
                [],
                Expect("Incremental", true, true, checkedFiles: 1, skippedFiles: 3, entries: 1, activeComponents: 1, skippedComponents: 1),
                verifyUtf16Range: true),
            Step(
                "beta.leaf.restore",
                "project/src/beta/leaf.ts",
                betaLeafBase,
                [],
                Expect("Incremental", true, true, checkedFiles: 1, skippedFiles: 3, entries: 1, activeComponents: 1, skippedComponents: 1),
                verifyUtf16Range: false),
        };

        return new WarmScenarioDefinition(
            WarmScenarioNames.Components,
            "project",
            files,
            openOrder,
            steps,
            "src/alpha/leaf.ts edits start after an astral emoji while alpha and beta are disconnected components.");
    }

    private static WarmScenarioStep Step(
        string name,
        string documentKey,
        string newText,
        IReadOnlyList<ExpectedDiagnosticRule> expectations,
        WarmTelemetryExpectation telemetry,
        bool verifyUtf16Range) =>
        new(name, documentKey, newText, expectations, telemetry, verifyUtf16Range);
}
