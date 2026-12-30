using TypeScriptCS.Compilation;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class SemanticIncrementalStressAProbeTests
{
    private const string PinnedConfig = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"]},"include":["src/**/*.ts"]}
        """;

    private const string PinnedPathsConfig = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"],"paths":{"@bridge-target":["./src/reexport-target"]}},"include":["src/**/*.ts"]}
        """;

    [Fact]
    public async Task ResidualCycle_PinnedGlobal_LibraryUseReductionMustMatchFreshColdClosure()
    {
        using var workspace = new TempWorkspace("stressa-pinned-library-reduction");
        WritePinnedResidualCycleFixture(workspace);
        workspace.Write(
            "src/other.ts",
            "import type { CoreB } from \"./core-b\";\n" +
            "export const otherValues: Map<string, number> = new Map();\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Contains(baseline.Result.LoadedLibraryFiles, static item =>
                item.Contains("es2015.collection", StringComparison.OrdinalIgnoreCase));

            var firstOverlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/leaf.ts",
                    "import { value } from \"node:probe\";\n" +
                    "import type { CoreA } from \"./core-a\";\n" +
                    "export const leafValue: number = value + 2;\n");
            var first = await session.UpdateForDiagnosticsAsync(baseline, firstOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(first.Snapshot);
            Assert.True(first.Result.Stats.LocalReuseApplied);
            Assert.Equal(3, first.Result.Stats.CheckedFileCount);
            await AssertColdParityAsync(workspace.Root, firstOverlay, first.Result);

            var overlay = firstOverlay
                .WithFile(
                    "src/other.ts",
                    "import type { CoreB } from \"./core-b\";\n" +
                    "export const otherValue: string = \"other\";\n");
            var updated = await session.UpdateForDiagnosticsAsync(first, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);

            Assert.True(updated.Eligible, updated.EligibilityDetail);
            Assert.True(updated.Result.Stats.LocalReuseApplied);
            Assert.Equal(3, updated.Result.Stats.CheckedFileCount);
            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Fact]
    public async Task PinnedGlobal_CommentReferenceSubstringIsConservativelyIneligible()
    {
        using var workspace = new TempWorkspace("stressa-empty-global-reference");
        WritePinnedResidualCycleFixture(workspace);
        workspace.Write(
            "src/other.ts",
            "import type { CoreB } from \"./core-b\";\n" +
            "export const otherValue: string = \"other\";\n");
        workspace.Write(
            "src/ambient-note.ts",
            "// ordinary comment mentioning /// <reference types=\"node\" /> must not become a directive\n" +
            "export {};\n" +
            "declare global {}\n");

        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.False(baseline.Eligible);
            Assert.Contains("reference-directive", baseline.EligibilityDetail, StringComparison.Ordinal);
            Assert.Equal(SemanticIncrementalDecision.Baseline, baseline.Result.Stats.Decision);
            await AssertColdParityAsync(workspace.Root, overlay: null, baseline.Result);

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/ambient-note.ts",
                    "// revised empty global augmentation\n" +
                    "export {};\n" +
                    "declare global {}\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.FullRebuild, updated.Result.Stats.Decision);
            Assert.True(updated.Eligible, updated.EligibilityDetail);
            Assert.Equal(
                1,
                updated.Result.Stats.GetFallbackCount(SemanticIncrementalFallbackReason.SessionIneligible));
            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Fact]
    public async Task PinnedDeclaration_AmbientModuleNestedReexportKeepsTransitiveSourceFresh()
    {
        using var workspace = new TempWorkspace("stressa-ambient-nested-reexport");
        WritePinnedResidualCycleFixture(workspace);
        workspace.Write("tsconfig.json", PinnedPathsConfig);
        workspace.Write(
            "src/reexport-target.ts",
            "export interface ReexportedThing { label: string; }\n");
        workspace.Write(
            "node_modules/@types/node/bridge.d.ts",
            "declare module \"node:bridge\" {\n" +
            "  export { ReexportedThing } from \"@bridge-target\";\n" +
            "}\n");
        workspace.Write(
            "node_modules/@types/node/index.d.ts",
            "/// <reference path=\"ambient.d.ts\" />\n" +
            "/// <reference path=\"undici-like.d.ts\" />\n" +
            "/// <reference path=\"bridge.d.ts\" />\n" +
            "declare module \"node:probe\" {\n  export const value: number;\n}\n");
        workspace.Write(
            "src/leaf.ts",
            "import type { ReexportedThing } from \"node:bridge\";\n" +
            "export const leafValue: ReexportedThing = { label: \"v1\" };\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.DoesNotContain(
                baseline.Result.FullDiagnostics,
                static diagnostic => diagnostic.Severity == TypeScriptCS.Diagnostics.DiagnosticSeverity.Error);

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/leaf.ts",
                    "import type { ReexportedThing } from \"node:bridge\";\n" +
                    "export const leafValue: ReexportedThing = { label: \"v2\" };\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);
            Assert.True(updated.Eligible, updated.EligibilityDetail);
            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Fact]
    public async Task PinnedDeclaration_NestedAmbientReexport_DriftsInDefaultPinnedSessionWithoutAnyCycle()
    {
        using var workspace = new TempWorkspace("stressa-ambient-nested-reexport-minimal");
        workspace.Write("tsconfig.json", PinnedPathsConfig);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write(
            "node_modules/@types/node/index.d.ts",
            "/// <reference path=\"bridge.d.ts\" />\n" +
            "declare module \"node:probe\" {\n  export const value: number;\n}\n");
        workspace.Write(
            "node_modules/@types/node/bridge.d.ts",
            "declare module \"node:bridge\" {\n" +
            "  export { ReexportedThing } from \"@bridge-target\";\n" +
            "}\n");
        workspace.Write(
            "src/reexport-target.ts",
            "export interface ReexportedThing { label: string; }\n");
        workspace.Write(
            "src/leaf.ts",
            "import type { ReexportedThing } from \"node:bridge\";\n" +
            "export const leafValue: ReexportedThing = { label: \"v1\" };\n");

        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Empty(baseline.Result.FullDiagnostics);

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/leaf.ts",
                    "import type { ReexportedThing } from \"node:bridge\";\n" +
                    "export const leafValue: ReexportedThing = { label: \"v2\" };\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);
            Assert.True(updated.Eligible, updated.EligibilityDetail);
            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Fact]
    public async Task PinnedDeclaration_NestedAmbientReexport_TypeChangeMustInvalidateImportingLeaf()
    {
        using var workspace = new TempWorkspace("stressa-ambient-nested-reexport-type-change");
        workspace.Write("tsconfig.json", PinnedPathsConfig);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write(
            "node_modules/@types/node/index.d.ts",
            "/// <reference path=\"bridge.d.ts\" />\n" +
            "declare module \"node:probe\" {\n  export const value: number;\n}\n");
        workspace.Write(
            "node_modules/@types/node/bridge.d.ts",
            "declare module \"node:bridge\" {\n" +
            "  export { ReexportedThing } from \"@bridge-target\";\n" +
            "}\n");
        workspace.Write(
            "src/reexport-target.ts",
            "export interface ReexportedThing { label: string; }\n");
        workspace.Write(
            "src/leaf.ts",
            "import type { ReexportedThing } from \"node:bridge\";\n" +
            "export const leafValue: ReexportedThing = { label: \"v1\" };\n");

        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Empty(baseline.Result.FullDiagnostics);

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/reexport-target.ts",
                    "export interface ReexportedThing { label: number; }\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);
            Assert.True(updated.Eligible, updated.EligibilityDetail);
            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Fact]
    public async Task PinnedGlobal_EmptyGlobalAugmentationEditForcesFullRebuild()
    {
        using var workspace = new TempWorkspace("stressa-empty-global-augmentation");
        workspace.Write("tsconfig.json", PinnedConfig);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write(
            "node_modules/@types/node/index.d.ts",
            "declare module \"node:probe\" {\n  export const value: number;\n}\n");
        workspace.Write("src/ambient.ts", "export {};\ndeclare global {}\n");
        workspace.Write(
            "src/leaf.ts",
            "import { value } from \"node:probe\";\nexport const leaf: number = value + 1;\n");

        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/ambient.ts", "export {};\ndeclare global {}\n// edited\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, updated.Result.Stats.Decision);
            Assert.Equal(0, updated.Result.Stats.SkippedFileCount);
            Assert.Contains(
                updated.Result.Stats.PlanFallbackReasons,
                static item => item.Reason == IncrementalFallbackReason.GlobalScope);
            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Fact]
    public async Task ResidualCycle_ReexportAndPrimitiveSignatureChangesStayColdExactAcrossGenerations()
    {
        const string config = """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
            """;
        using var workspace = new TempWorkspace("stressa-residual-reexport-multigen");
        workspace.Write("tsconfig.json", config);
        workspace.Write(
            "src/core-a.ts",
            "import type { CoreB } from \"./core-b\";\nexport interface CoreA { b: CoreB; }\n");
        workspace.Write(
            "src/core-b.ts",
            "import type { CoreA } from \"./core-a\";\nexport interface CoreB { a: CoreA; }\n");
        workspace.Write(
            "src/producer.ts",
            "export function stableValue(input: number): number { return input; }\n");
        workspace.Write(
            "src/barrel.ts",
            "export { stableValue } from \"./producer\";\n");
        workspace.Write(
            "src/consumer.ts",
            "import { stableValue } from \"./barrel\";\n" +
            "import type { CoreA } from \"./core-a\";\n" +
            "export const result: number = stableValue(1);\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        var current = baseline;
        var currentOverlay = FileOverlay.Create(workspace.Root);
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);

            currentOverlay = currentOverlay.WithFile(
                "src/producer.ts",
                "export function stableValue(input: number): number { return input + 1; }\n");
            current = await session.UpdateForDiagnosticsAsync(current, currentOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.True(current.Result.Stats.LocalReuseApplied);
            Assert.Equal(1, current.Result.Stats.CheckedFileCount);
            await AssertColdParityAsync(workspace.Root, currentOverlay, current.Result);

            currentOverlay = currentOverlay.WithFile(
                "src/producer.ts",
                "export function stableValue(input: number): string { return \"x\"; }\n");
            current = await session.UpdateForDiagnosticsAsync(current, currentOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.False(current.Result.Stats.LocalReuseApplied);
            Assert.Equal(5, current.Result.Stats.CheckedFileCount);
            Assert.Contains(
                current.Result.FullDiagnostics,
                static diagnostic => diagnostic.Code == 2322);
            await AssertColdParityAsync(workspace.Root, currentOverlay, current.Result);

            currentOverlay = currentOverlay.WithFile(
                "src/producer.ts",
                "export function stableValue(input: number): number { return input + 2; }\n");
            current = await session.UpdateForDiagnosticsAsync(current, currentOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.False(current.Result.Stats.LocalReuseApplied);
            Assert.Equal(5, current.Result.Stats.CheckedFileCount);
            await AssertColdParityAsync(workspace.Root, currentOverlay, current.Result);

            currentOverlay = currentOverlay.WithFile(
                "src/producer.ts",
                "export function stableValue(input: number): number { return input + 3; }\n");
            current = await session.UpdateForDiagnosticsAsync(current, currentOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.True(current.Result.Stats.LocalReuseApplied);
            Assert.Equal(1, current.Result.Stats.CheckedFileCount);
            await AssertColdParityAsync(workspace.Root, currentOverlay, current.Result);

            currentOverlay = currentOverlay.WithFile(
                "src/barrel.ts",
                "export { stableValue as renamedValue } from \"./producer\";\n");
            current = await session.UpdateForDiagnosticsAsync(current, currentOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.False(current.Result.Stats.LocalReuseApplied);
            Assert.Equal(5, current.Result.Stats.CheckedFileCount);
            Assert.Contains(
                current.Result.FullDiagnostics,
                static diagnostic => diagnostic.Code == 2305);
            await AssertColdParityAsync(workspace.Root, currentOverlay, current.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Fact]
    public async Task ResidualCycle_TopLevelExpandoSideEffectChangeFailsClosed()
    {
        const string config = """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
            """;
        using var workspace = new TempWorkspace("stressa-residual-expando");
        workspace.Write("tsconfig.json", config);
        workspace.Write(
            "src/core-a.ts",
            "import type { CoreB } from \"./core-b\";\nexport interface CoreA { b: CoreB; }\n");
        workspace.Write(
            "src/core-b.ts",
            "import type { CoreA } from \"./core-a\";\nexport interface CoreB { a: CoreA; }\n");
        workspace.Write(
            "src/producer.ts",
            "export function expandoHost(): number { return 1; }\n" +
            "expandoHost.meta = 1;\n");
        workspace.Write(
            "src/consumer.ts",
            "import { expandoHost } from \"./producer\";\n" +
            "import type { CoreA } from \"./core-a\";\n" +
            "export const result: number = expandoHost();\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Empty(baseline.Result.FullDiagnostics);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/producer.ts",
                    "export function expandoHost(): number { return 1; }\n" +
                    "expandoHost.meta = \"changed\";\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);
            Assert.False(updated.Result.Stats.LocalReuseApplied);
            Assert.Equal(4, updated.Result.Stats.CheckedFileCount);
            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Fact]
    public async Task PinnedGlobal_ReducedLibraryClosure_DefaultSessionFailsClosed()
    {
        using var workspace = new TempWorkspace("stressa-pinned-default-library-reduction");
        workspace.Write("tsconfig.json", PinnedConfig);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write(
            "node_modules/@types/node/index.d.ts",
            "declare module \"node:probe\" {\n  export const value: number;\n}\n");
        workspace.Write(
            "src/leaf.ts",
            "import { value } from \"node:probe\";\n" +
            "export const leafMap: Map<string, number> = new Map();\n" +
            "export const leafValue: number = value + 1;\n");

        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Contains(baseline.Result.LoadedLibraryFiles, static item =>
                item.Contains("es2015.collection", StringComparison.OrdinalIgnoreCase));
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/leaf.ts",
                    "import { value } from \"node:probe\";\n" +
                    "export const leafValue: number = value + 2;\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);
            Assert.True(updated.Eligible, updated.EligibilityDetail);
            Assert.False(updated.Result.Stats.LocalReuseApplied);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, updated.Result.Stats.Decision);
            Assert.Equal(
                1,
                updated.Result.Stats.GetFallbackCount(
                    SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged));
            Assert.Empty(updated.Result.LoadedLibraryFiles);
            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    private static void WritePinnedResidualCycleFixture(TempWorkspace workspace)
    {
        workspace.Write("tsconfig.json", PinnedConfig);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write(
            "node_modules/@types/node/index.d.ts",
            "/// <reference path=\"ambient.d.ts\" />\n" +
            "/// <reference path=\"undici-like.d.ts\" />\n" +
            "declare module \"node:probe\" {\n  export const value: number;\n}\n");
        workspace.Write("node_modules/@types/node/ambient.d.ts", "export {};\n");
        workspace.Write(
            "node_modules/@types/node/undici-like.d.ts",
            "/// <reference types=\"node\" />\nexport {};\n");
        workspace.Write(
            "src/core-a.ts",
            "import type { CoreB } from \"./core-b\";\nexport interface CoreA { b: CoreB; }\n");
        workspace.Write(
            "src/core-b.ts",
            "import type { CoreA } from \"./core-a\";\nexport interface CoreB { a: CoreA; }\n");
        workspace.Write(
            "src/leaf.ts",
            "import { value } from \"node:probe\";\n" +
            "import type { CoreA } from \"./core-a\";\n" +
            "export const leafValue: number = value + 1;\n");
        workspace.Write("src/other.ts", "export const otherValue: string = \"other\";\n");
        workspace.Write(
            "src/producer.ts",
            "export function stableFlag(enabled: boolean): boolean { return enabled; }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { stableFlag } from \"./producer\";\n" +
            "import type { CoreA } from \"./core-a\";\n" +
            "export const consumerFlag: boolean = stableFlag(true);\n");
    }

    private static async Task AssertColdParityAsync(
        string projectRoot,
        FileOverlay? overlay,
        SemanticIncrementalCompilationResult warmResult)
    {
        using var coldSnapshot = await ProjectSnapshot.CreateAsync(projectRoot, overlay)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var coldResult = await coldSnapshot.CompileAsync(emit: false)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var report = IncrementalReuseAcceptance.Compare(
            warmResult.CreateDiagnosticSnapshot(),
            IncrementalDiagnosticSnapshot.FromCompilation(coldResult));
        Assert.True(
            report.Accepted,
            string.Join("; ", report.Differences.Select(static difference =>
                difference.Kind + ":" + difference.Path + ":" + difference.Detail)) +
            " | warmErrors=" + DescribeWarmDiagnostics(warmResult.Files) +
            " | coldErrors=" + DescribeColdDiagnostics(coldResult.Files) +
            " | warmDecision=" + warmResult.Stats.Decision +
            ", localReuse=" + warmResult.Stats.LocalReuseApplied +
            ", checked=" + warmResult.Stats.CheckedFileCount +
            ", skipped=" + warmResult.Stats.SkippedFileCount +
            ", fallbacks=" + string.Join(",", warmResult.Stats.FallbackReasons.Select(static item => item.Reason + ":" + item.Count)));
    }

    private static string DescribeWarmDiagnostics(IEnumerable<SemanticIncrementalFileResult> files)
    {
        var items = new List<string>();
        foreach (var file in files)
        {
            foreach (var diagnostic in file.Diagnostics)
            {
                items.Add(file.FilePath + ":TS" + diagnostic.Code + ":" + diagnostic.Message);
            }
        }

        return string.Join(" || ", items);
    }

    private static string DescribeColdDiagnostics(IEnumerable<FileCompilation> files)
    {
        var items = new List<string>();
        foreach (var file in files)
        {
            foreach (var diagnostic in file.Diagnostics.Diagnostics)
            {
                items.Add(file.Source.FilePath + ":TS" + diagnostic.Code + ":" + diagnostic.Message);
            }
        }

        return string.Join(" || ", items);
    }

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-semantic-stressa",
                label,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

        internal string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        internal void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
