using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class SemanticIncrementalLocalReuseTests
{
    private const string Config = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
        """;

    private const string PinnedConfig = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"]},"include":["src/**/*.ts"]}
        """;

    [Fact]
    public async Task ExperimentalLocalReuse_LeafConsumerEdit_ChecksOnlyConsumerAndSkipsDependency()
    {
        using var workspace = new TempWorkspace("local-leaf-consumer");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/dep.ts",
            "export const value: number = 1;\n" +
            "export function addOne(input: number): number { return input + 1; }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { value, addOne } from \"./dep\";\n" +
            "export const result: number = addOne(value);\n");
        workspace.Write("src/other.ts", "export const other: string = \"x\";\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/consumer.ts",
                    "import { value, addOne } from \"./dep\";\n" +
                    "export const result: number = addOne(value) + 1;\n");
            var step = await UpdateObservedAsync(
                session,
                baseline,
                overlay,
                totalFileCount: 3,
                expectedChecked: ["src/consumer.ts"]);
            try
            {
                var updated = step.Generation;
                Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Result.Stats.Decision);
                Assert.Empty(updated.Result.Stats.FallbackReasons);
                Assert.Empty(updated.Result.Stats.PlanFallbackReasons);
                Assert.Equal(1, updated.Result.Stats.ActiveComponentCount);
                Assert.Equal(1, updated.Result.Stats.SkippedComponentCount);
                Assert.Equal(0, updated.Snapshot.FileSystemDiagnostics.NotCapturedQueryCount);
                Assert.Equal(baseline.Result.LoadedLibraryFiles, updated.Result.LoadedLibraryFiles);
                Assert.Equal(1, step.ObservedCheckEntries);
                Assert.True(FindFile(updated.Result, "src/consumer.ts").WasChecked);
                Assert.False(FindFile(updated.Result, "src/dep.ts").WasChecked);
                Assert.True(FindFile(updated.Result, "src/dep.ts").WasReused);
                Assert.True(FindFile(updated.Result, "src/other.ts").WasReused);
                Assert.Equal(
                    FindFile(baseline.Result, "src/dep.ts").Diagnostics,
                    FindFile(updated.Result, "src/dep.ts").Diagnostics);
                Assert.Same(
                    FindFile(baseline.Result, "src/dep.ts").Syntax,
                    FindFile(updated.Result, "src/dep.ts").Syntax);
                Assert.NotSame(
                    FindFile(baseline.Result, "src/consumer.ts").Syntax,
                    FindFile(updated.Result, "src/consumer.ts").Syntax);
                await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
                Assert.Empty(baseline.Result.DiagnosticsAdded);
                Assert.Empty(baseline.Result.DiagnosticsRemoved);
            }
            finally
            {
                step.Generation.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task ExperimentalLocalReuse_StableExportImplementationEdit_SkipsDependentsAndDependencies()
    {
        using var workspace = new TempWorkspace("local-stable-export");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/dep.ts",
            "export const value: number = 1;\n" +
            "export function add(input: number): number { return input + 1; }\n");
        workspace.Write(
            "src/mid.ts",
            "import { value, add } from \"./dep\";\n" +
            "export const total: number = add(value);\n");
        workspace.Write(
            "src/top.ts",
            "import { total } from \"./mid\";\n" +
            "export const finalValue: number = total + 1;\n");
        workspace.Write("src/unrelated.ts", "export const unrelated: boolean = true;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/dep.ts",
                    "export const value: number = 2;\n" +
                    "export function add(input: number): number { return input + 2; }\n");
            var step = await UpdateObservedAsync(
                session,
                baseline,
                overlay,
                totalFileCount: 4,
                expectedChecked: ["src/dep.ts"]);
            try
            {
                var updated = step.Generation;
                Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Result.Stats.Decision);
                Assert.Empty(updated.Result.Stats.FallbackReasons);
                Assert.Empty(updated.Result.Stats.PlanFallbackReasons);
                Assert.Equal(1, step.ObservedCheckEntries);
                Assert.True(FindFile(updated.Result, "src/dep.ts").WasChecked);
                foreach (var path in new[] { "src/mid.ts", "src/top.ts", "src/unrelated.ts" })
                {
                    var file = FindFile(updated.Result, path);
                    Assert.False(file.WasChecked);
                    Assert.True(file.WasReused);
                }

                await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
            }
            finally
            {
                step.Generation.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task ExperimentalLocalReuse_UnstableInferredExport_RechecksConsumerForCrossFileDiagnostic()
    {
        using var workspace = new TempWorkspace("local-unstable-export");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/dep.ts", "export const value = 1;\n");
        workspace.Write(
            "src/consumer.ts",
            "import { value } from \"./dep\";\n" +
            "export const result: number = value;\n");
        workspace.Write("src/isolated.ts", "export const isolated: number = 0;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Empty(baseline.Result.FullDiagnostics);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/dep.ts", "export const value = \"text\";\n");
            var step = await UpdateObservedAsync(
                session,
                baseline,
                overlay,
                totalFileCount: 3,
                expectedChecked: ["src/consumer.ts", "src/dep.ts"]);
            try
            {
                var updated = step.Generation;
                Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Result.Stats.Decision);
                Assert.Equal(2, step.ObservedCheckEntries);
                Assert.Contains(
                    FindFile(updated.Result, "src/consumer.ts").Diagnostics,
                    static diagnostic => diagnostic.Code == 2322);
                Assert.True(FindFile(updated.Result, "src/isolated.ts").WasReused);
                await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
            }
            finally
            {
                step.Generation.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task ExperimentalLocalReuse_UnannotatedImportedFunction_FallsBackToComponentCheck()
    {
        using var workspace = new TempWorkspace("local-unsafe-import");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/a-dep.ts",
            "export function compute(input: number) { return input + 1; }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { compute } from \"./a-dep\";\n" +
            "export const result: number = compute(1);\n");
        workspace.Write("src/z-isolated.ts", "export const isolated: number = 0;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/consumer.ts",
                    "import { compute } from \"./a-dep\";\n" +
                    "export const result: number = compute(2);\n");
            var step = await UpdateObservedAsync(
                session,
                baseline,
                overlay,
                totalFileCount: 3,
                expectedChecked: ["src/a-dep.ts", "src/consumer.ts"]);
            try
            {
                Assert.Equal(SemanticIncrementalDecision.Incremental, step.Generation.Result.Stats.Decision);
                Assert.Equal(2, step.ObservedCheckEntries);
                Assert.Empty(step.Generation.Result.Stats.FallbackReasons);
                Assert.DoesNotContain(
                    step.Generation.Result.Stats.FallbackReasons,
                    static item => item.Reason == SemanticIncrementalFallbackReason.LocalReuseGuardFailed);
                await AssertColdParityAsync(workspace.Root, overlay, step.Generation.Result);
            }
            finally
            {
                step.Generation.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task ExperimentalLocalReuse_UnreferencedAndDirectApiChangesNarrowMultiGenerationScope()
    {
        using var workspace = new TempWorkspace("local-api-change-narrow");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/api.ts",
            "export function format(value: string): string { return value; }\n" +
            "export function transform(value: number): number { return value; }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { transform } from \"./api\";\n" +
            "export const result: number = transform(1);\n");
        workspace.Write(
            "src/transitive.ts",
            "import { result } from \"./consumer\";\n" +
            "export const finalValue: number = result + 1;\n");
        workspace.Write("src/isolated.ts", "export const isolated: boolean = true;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        var current = baseline;
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var steps = new (string Label, FileOverlay Overlay, string[] Checked, bool ExpectError)[]
            {
                (
                    "unreferenced export signature change",
                    FileOverlay.Create(workspace.Root).WithFile(
                        "src/api.ts",
                        "export function format(value: string): number { return 0; }\n" +
                        "export function transform(value: number): number { return value; }\n"),
                    ["src/api.ts"],
                    false),
                (
                    "referenced direct consumer break",
                    FileOverlay.Create(workspace.Root).WithFile(
                        "src/api.ts",
                        "export function format(value: string): number { return 0; }\n" +
                        "export function transform(value: number): string { return \"\"; }\n"),
                    ["src/api.ts", "src/consumer.ts"],
                    true),
                (
                    "referenced direct consumer recovery",
                    FileOverlay.Create(workspace.Root).WithFile(
                        "src/api.ts",
                        "export function format(value: string): number { return 0; }\n" +
                        "export function transform(value: number): number { return value; }\n"),
                    ["src/api.ts", "src/consumer.ts"],
                    false),
                (
                    "stable body after API changes",
                    FileOverlay.Create(workspace.Root).WithFile(
                        "src/api.ts",
                        "export function format(value: string): number { return 1; }\n" +
                        "export function transform(value: number): number { return value + 2; }\n"),
                    ["src/api.ts"],
                    false),
            };

            foreach (var stepDefinition in steps)
            {
                var step = await UpdateObservedAsync(
                    session,
                    current,
                    stepDefinition.Overlay,
                    totalFileCount: 4,
                    expectedChecked: stepDefinition.Checked);
                snapshots.Add(step.Generation.Snapshot);
                var updated = step.Generation.Result;
                Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Stats.Decision);
                Assert.True(updated.Stats.LocalReuseApplied, stepDefinition.Label);
                Assert.Empty(updated.Stats.FallbackReasons);
                Assert.Empty(updated.Stats.PlanFallbackReasons);
                Assert.Equal(stepDefinition.Checked.Length, step.ObservedCheckEntries);
                Assert.Equal(
                    stepDefinition.ExpectError,
                    FindFile(updated, "src/consumer.ts").Diagnostics.Any(static item => item.Code == 2322));
                Assert.True(FindFile(updated, "src/transitive.ts").WasReused);
                Assert.True(FindFile(updated, "src/isolated.ts").WasReused);
                await AssertColdParityAsync(workspace.Root, stepDefinition.Overlay, updated);
                current = step.Generation;
            }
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
    public async Task ExperimentalLocalReuse_ApiChangeInferredAndReexportPropagationFallsBackConservatively()
    {
        using var workspace = new TempWorkspace("local-api-change-transitive");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/api.ts",
            "export function coerce(value: string): string { return value; }\n" +
            "export const stable: number = 1;\n");
        workspace.Write(
            "src/mid-value.ts",
            "import { coerce } from \"./api\";\n" +
            "export const forwarded = coerce;\n" +
            "export const stableForwarded: number = 1;\n");
        workspace.Write(
            "src/mid-reexport.ts",
            "export { coerce as forwarded } from \"./api\";\n" +
            "export const stableForwarded: number = 1;\n");
        workspace.Write(
            "src/top-value.ts",
            "import { forwarded } from \"./mid-value\";\n" +
            "export const result: string = forwarded(\"x\");\n");
        workspace.Write(
            "src/top-reexport.ts",
            "import { forwarded } from \"./mid-reexport\";\n" +
            "export const result: string = forwarded(\"x\");\n");
        workspace.Write(
            "src/unrelated.ts",
            "import { stable } from \"./api\";\n" +
            "export const unrelated: number = stable;\n");
        workspace.Write(
            "src/leaf.ts",
            "import { result } from \"./top-value\";\n" +
            "export const finalValue: string = result;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var expectedChecked = new[]
            {
                "src/api.ts",
                "src/mid-value.ts",
                "src/mid-reexport.ts",
                "src/unrelated.ts",
                "src/top-value.ts",
                "src/top-reexport.ts",
                "src/leaf.ts",
            };
            var breakOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): number { return 0; }\n" +
                "export const stable: number = 1;\n");
            var broken = await UpdateObservedAsync(
                session,
                baseline,
                breakOverlay,
                totalFileCount: 7,
                expectedChecked: expectedChecked);
            snapshots.Add(broken.Generation.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.FullRebuild, broken.Generation.Result.Stats.Decision);
            Assert.False(broken.Generation.Result.Stats.LocalReuseApplied);
            Assert.Empty(broken.Generation.Result.Stats.FallbackReasons);
            Assert.Equal(expectedChecked.Length, broken.ObservedCheckEntries);
            Assert.Contains(
                FindFile(broken.Generation.Result, "src/top-value.ts").Diagnostics,
                static item => item.Code == 2322);
            Assert.Contains(
                FindFile(broken.Generation.Result, "src/top-reexport.ts").Diagnostics,
                static item => item.Code == 2322);
            Assert.True(FindFile(broken.Generation.Result, "src/unrelated.ts").WasChecked);
            Assert.True(FindFile(broken.Generation.Result, "src/leaf.ts").WasChecked);
            await AssertColdParityAsync(workspace.Root, breakOverlay, broken.Generation.Result);

            var restoreOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): string { return value; }\n" +
                "export const stable: number = 1;\n");
            var restored = await UpdateObservedAsync(
                session,
                broken.Generation,
                restoreOverlay,
                totalFileCount: 7,
                expectedChecked: expectedChecked);
            snapshots.Add(restored.Generation.Snapshot);
            Assert.False(restored.Generation.Result.Stats.LocalReuseApplied);
            Assert.Empty(restored.Generation.Result.Stats.FallbackReasons);
            Assert.DoesNotContain(
                FindFile(restored.Generation.Result, "src/top-value.ts").Diagnostics,
                static item => item.Code == 2322);
            Assert.DoesNotContain(
                FindFile(restored.Generation.Result, "src/top-reexport.ts").Diagnostics,
                static item => item.Code == 2322);
            await AssertColdParityAsync(workspace.Root, restoreOverlay, restored.Generation.Result);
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
    public async Task ExperimentalLocalReuse_ExplicitNamedReexportChainPropagatesPreciselyAcrossGenerations()
    {
        using var workspace = new TempWorkspace("local-explicit-reexport-chain");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/api.ts",
            "export function coerce(value: string): string { return value; }\n" +
            "export function stable(value: number): number { return value; }\n");
        workspace.Write(
            "src/barrel.ts",
            "export { coerce as forwarded, coerce as relayed } from \"./api\";\n" +
            "export { stable as stableAlias } from \"./api\";\n");
        workspace.Write(
            "src/mid.ts",
            "import { relayed as relayed_7f3a } from \"./barrel\";\n" +
            "export { forwarded as finalForwarded } from \"./barrel\";\n" +
            "export const marker: number = relayed_7f3a.length;\n");
        workspace.Write(
            "src/leaf.ts",
            "import { finalForwarded } from \"./mid\";\n" +
            "export const leafValue: string = finalForwarded(\"x\");\n");
        workspace.Write(
            "src/consumer.ts",
            "import { relayed as relayed_9c1e } from \"./barrel\";\n" +
            "export const directValue: string = relayed_9c1e(\"y\");\n");
        workspace.Write(
            "src/unrelated.ts",
            "import { stableAlias } from \"./barrel\";\n" +
            "export const count: number = stableAlias(1);\n");
        workspace.Write("src/isolated.ts", "export const isolated: boolean = true;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        var current = baseline;
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Empty(baseline.Result.DiagnosticsAdded);
            var coerceOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): number { return 0; }\n" +
                "export function stable(value: number): number { return value; }\n");
            var coerceChecked = new[]
            {
                "src/api.ts",
                "src/barrel.ts",
                "src/mid.ts",
                "src/leaf.ts",
                "src/consumer.ts",
            };
            var broken = await UpdateObservedAsync(
                session,
                current,
                coerceOverlay,
                totalFileCount: 7,
                expectedChecked: coerceChecked);
            snapshots.Add(broken.Generation.Snapshot);
            var brokenResult = broken.Generation.Result;
            Assert.Equal(SemanticIncrementalDecision.Incremental, brokenResult.Stats.Decision);
            Assert.True(brokenResult.Stats.LocalReuseApplied);
            Assert.Empty(brokenResult.Stats.FallbackReasons);
            Assert.Empty(brokenResult.Stats.PlanFallbackReasons);
            Assert.Equal(coerceChecked.Length, broken.ObservedCheckEntries);
            Assert.True(FindFile(brokenResult, "src/unrelated.ts").WasReused);
            Assert.True(FindFile(brokenResult, "src/isolated.ts").WasReused);
            Assert.Contains(
                FindFile(brokenResult, "src/leaf.ts").Diagnostics,
                static item => item.Code == 2322);
            Assert.Contains(
                FindFile(brokenResult, "src/consumer.ts").Diagnostics,
                static item => item.Code == 2322);
            await AssertColdParityAsync(workspace.Root, coerceOverlay, brokenResult);

            var restoreCoerceOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): string { return value; }\n" +
                "export function stable(value: number): number { return value; }\n");
            var restored = await UpdateObservedAsync(
                session,
                broken.Generation,
                restoreCoerceOverlay,
                totalFileCount: 7,
                expectedChecked: coerceChecked);
            snapshots.Add(restored.Generation.Snapshot);
            var restoredResult = restored.Generation.Result;
            Assert.Equal(SemanticIncrementalDecision.Incremental, restoredResult.Stats.Decision);
            Assert.True(restoredResult.Stats.LocalReuseApplied);
            Assert.Empty(restoredResult.Stats.FallbackReasons);
            Assert.Empty(restoredResult.Stats.PlanFallbackReasons);
            Assert.Equal(coerceChecked.Length, restored.ObservedCheckEntries);
            Assert.DoesNotContain(
                FindFile(restoredResult, "src/leaf.ts").Diagnostics,
                static item => item.Code == 2322);
            Assert.DoesNotContain(
                FindFile(restoredResult, "src/consumer.ts").Diagnostics,
                static item => item.Code == 2322);
            await AssertColdParityAsync(workspace.Root, restoreCoerceOverlay, restoredResult);

            var stableOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): string { return value; }\n" +
                "export function stable(value: number): string { return \"\"; }\n");
            var stableChecked = new[] { "src/api.ts", "src/barrel.ts", "src/unrelated.ts" };
            var stableBroken = await UpdateObservedAsync(
                session,
                restored.Generation,
                stableOverlay,
                totalFileCount: 7,
                expectedChecked: stableChecked);
            snapshots.Add(stableBroken.Generation.Snapshot);
            var stableBrokenResult = stableBroken.Generation.Result;
            Assert.Equal(SemanticIncrementalDecision.Incremental, stableBrokenResult.Stats.Decision);
            Assert.True(stableBrokenResult.Stats.LocalReuseApplied);
            Assert.Empty(stableBrokenResult.Stats.FallbackReasons);
            Assert.Empty(stableBrokenResult.Stats.PlanFallbackReasons);
            Assert.Equal(stableChecked.Length, stableBroken.ObservedCheckEntries);
            Assert.True(FindFile(stableBrokenResult, "src/mid.ts").WasReused);
            Assert.True(FindFile(stableBrokenResult, "src/leaf.ts").WasReused);
            Assert.True(FindFile(stableBrokenResult, "src/consumer.ts").WasReused);
            Assert.Contains(
                FindFile(stableBrokenResult, "src/unrelated.ts").Diagnostics,
                static item => item.Code == 2322);
            await AssertColdParityAsync(workspace.Root, stableOverlay, stableBrokenResult);

            var restoreStableOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): string { return value; }\n" +
                "export function stable(value: number): number { return value; }\n");
            var stableRestored = await UpdateObservedAsync(
                session,
                stableBroken.Generation,
                restoreStableOverlay,
                totalFileCount: 7,
                expectedChecked: stableChecked);
            snapshots.Add(stableRestored.Generation.Snapshot);
            var stableRestoredResult = stableRestored.Generation.Result;
            Assert.Equal(SemanticIncrementalDecision.Incremental, stableRestoredResult.Stats.Decision);
            Assert.True(stableRestoredResult.Stats.LocalReuseApplied);
            Assert.Empty(stableRestoredResult.Stats.FallbackReasons);
            Assert.Empty(stableRestoredResult.Stats.PlanFallbackReasons);
            Assert.DoesNotContain(
                FindFile(stableRestoredResult, "src/unrelated.ts").Diagnostics,
                static item => item.Code == 2322);
            await AssertColdParityAsync(workspace.Root, restoreStableOverlay, stableRestoredResult);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Theory]
    [InlineData("renamed-display-paths")]
    [InlineData("reordered-export-declarations")]
    [InlineData("shorthand-and-separate-aliases")]
    public async Task ExperimentalLocalReuse_ExplicitReexportOrderDisplayAliasMatrix(string variant)
    {
        using var workspace = new TempWorkspace("local-reexport-matrix-" + variant);
        workspace.Write("tsconfig.json", Config);
        const string baselineApi =
            "export function coerce(value: string): string { return value; }\n" +
            "export function stable(value: number): number { return value; }\n";
        const string breakApi =
            "export function coerce(value: string): number { return 0; }\n" +
            "export function stable(value: number): number { return value; }\n";
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        string apiPath;
        string[] expectedChecked;
        switch (variant)
        {
            case "renamed-display-paths":
                apiPath = "src/pkg/public-api.ts";
                files[apiPath] = baselineApi;
                files["src/pkg/ReExports.ts"] =
                    "export { coerce as forwarded, coerce as relayed } from \"./public-api\";\n" +
                    "export { stable as stableAlias } from \"./public-api\";\n";
                files["src/pkg/renamed-pass.ts"] =
                    "export { forwarded as finalForwarded } from \"./ReExports\";\n";
                files["src/AppEntry.ts"] =
                    "import { finalForwarded } from \"./pkg/renamed-pass\";\n" +
                    "export const leafValue: string = finalForwarded(\"x\");\n";
                files["src/other-entry.ts"] =
                    "import { relayed } from \"./pkg/ReExports\";\n" +
                    "export const directValue: string = relayed(\"y\");\n";
                files["src/stable-entry.ts"] =
                    "import { stableAlias } from \"./pkg/ReExports\";\n" +
                    "export const count: number = stableAlias(1);\n";
                expectedChecked =
                [
                    "src/pkg/public-api.ts",
                    "src/pkg/ReExports.ts",
                    "src/pkg/renamed-pass.ts",
                    "src/AppEntry.ts",
                    "src/other-entry.ts",
                ];
                break;
            case "reordered-export-declarations":
                apiPath = "src/api.ts";
                files[apiPath] = baselineApi;
                files["src/barrel.ts"] =
                    "export { stable as stableAlias } from \"./api\";\n" +
                    "export { coerce as relayed } from \"./api\";\n" +
                    "export { coerce as forwarded } from \"./api\";\n";
                files["src/mid.ts"] =
                    "import { relayed as relayed_7f3a } from \"./barrel\";\n" +
                    "export { forwarded as finalForwarded } from \"./barrel\";\n" +
                    "export const marker: number = relayed_7f3a.length;\n";
                files["src/leaf.ts"] =
                    "import { finalForwarded } from \"./mid\";\n" +
                    "export const leafValue: string = finalForwarded(\"x\");\n";
                files["src/consumer.ts"] =
                    "import { relayed as relayed_9c1e } from \"./barrel\";\n" +
                    "export const directValue: string = relayed_9c1e(\"y\");\n";
                files["src/unrelated.ts"] =
                    "import { stableAlias } from \"./barrel\";\n" +
                    "export const count: number = stableAlias(1);\n";
                expectedChecked =
                    ["src/api.ts", "src/barrel.ts", "src/mid.ts", "src/leaf.ts", "src/consumer.ts"];
                break;
            case "shorthand-and-separate-aliases":
                apiPath = "src/api.ts";
                files[apiPath] = baselineApi;
                files["src/barrel.ts"] =
                    "export { coerce } from \"./api\";\n" +
                    "export { stable as stableAlias } from \"./api\";\n" +
                    "export { coerce as relayed } from \"./api\";\n";
                files["src/mid.ts"] =
                    "export { coerce as finalForwarded } from \"./barrel\";\n";
                files["src/leaf.ts"] =
                    "import { finalForwarded } from \"./mid\";\n" +
                    "export const leafValue: string = finalForwarded(\"x\");\n";
                files["src/consumer.ts"] =
                    "import { relayed as relayed_9c1e } from \"./barrel\";\n" +
                    "export const directValue: string = relayed_9c1e(\"y\");\n";
                files["src/unrelated.ts"] =
                    "import { stableAlias } from \"./barrel\";\n" +
                    "export const count: number = stableAlias(1);\n";
                expectedChecked =
                    ["src/api.ts", "src/barrel.ts", "src/mid.ts", "src/leaf.ts", "src/consumer.ts"];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(variant));
        }

        foreach (var file in files)
        {
            workspace.Write(file.Key, file.Value);
        }

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Empty(baseline.Result.DiagnosticsAdded);
            var breakOverlay = FileOverlay.Create(workspace.Root).WithFile(apiPath, breakApi);
            var broken = await UpdateObservedAsync(
                session,
                baseline,
                breakOverlay,
                totalFileCount: files.Count,
                expectedChecked: expectedChecked);
            snapshots.Add(broken.Generation.Snapshot);
            var brokenResult = broken.Generation.Result;
            Assert.Equal(SemanticIncrementalDecision.Incremental, brokenResult.Stats.Decision);
            Assert.True(brokenResult.Stats.LocalReuseApplied);
            Assert.Empty(brokenResult.Stats.FallbackReasons);
            Assert.Empty(brokenResult.Stats.PlanFallbackReasons);
            Assert.Equal(expectedChecked.Length, broken.ObservedCheckEntries);
            Assert.Contains(
                brokenResult.Files.SelectMany(static file => file.Diagnostics),
                static diagnostic => diagnostic.Code == 2322);
            await AssertColdParityAsync(workspace.Root, breakOverlay, brokenResult);

            var restoreOverlay = FileOverlay.Create(workspace.Root).WithFile(apiPath, baselineApi);
            var restored = await UpdateObservedAsync(
                session,
                broken.Generation,
                restoreOverlay,
                totalFileCount: files.Count,
                expectedChecked: expectedChecked);
            snapshots.Add(restored.Generation.Snapshot);
            var restoredResult = restored.Generation.Result;
            Assert.Equal(SemanticIncrementalDecision.Incremental, restoredResult.Stats.Decision);
            Assert.True(restoredResult.Stats.LocalReuseApplied);
            Assert.Empty(restoredResult.Stats.FallbackReasons);
            Assert.Empty(restoredResult.Stats.PlanFallbackReasons);
            Assert.DoesNotContain(
                restoredResult.Files.SelectMany(static file => file.Diagnostics),
                static diagnostic => diagnostic.Code == 2322);
            await AssertColdParityAsync(workspace.Root, restoreOverlay, restoredResult);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Theory]
    [InlineData("wildcard")]
    [InlineData("namespace")]
    [InlineData("duplicate")]
    [InlineData("mixed-inferred")]
    [InlineData("local-forward")]
    [InlineData("import-attributes")]
    [InlineData("unresolved-edge")]
    [InlineData("dynamic-import")]
    public async Task ExperimentalLocalReuse_ExplicitReexportCounterexamplesRemainFailClosed(string variant)
    {
        using var workspace = new TempWorkspace("local-reexport-negative-" + variant);
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/api.ts",
            "export function coerce(value: string): string { return value; }\n" +
            "export function stable(value: number): number { return value; }\n");
        workspace.Write(
            "src/other.ts",
            "export function other(value: number): number { return value; }\n");
        workspace.Write(
            "src/barrel.ts",
            variant switch
            {
                "wildcard" =>
                    "export { coerce as forwarded } from \"./api\";\n" +
                    "export * from \"./other\";\n",
                "namespace" =>
                    "export { coerce as forwarded } from \"./api\";\n" +
                    "export * as otherNamespace from \"./other\";\n",
                "duplicate" =>
                    "export { coerce as forwarded } from \"./api\";\n" +
                    "export { other as forwarded } from \"./other\";\n",
                "mixed-inferred" =>
                    "import { coerce } from \"./api\";\n" +
                    "export { coerce as forwarded } from \"./api\";\n" +
                    "export const inferred = coerce;\n",
                "local-forward" =>
                    "import { coerce } from \"./api\";\n" +
                    "export { coerce as forwarded };\n",
                "import-attributes" =>
                    "export { coerce as forwarded } from \"./api\" with { type: \"json\" };\n" +
                    "export { other as otherAlias } from \"./other\";\n",
                "unresolved-edge" =>
                    "export { coerce as forwarded } from \"./api\";\n" +
                    "export { ghost } from \"./missing\";\n" +
                    "export { other as otherAlias } from \"./other\";\n",
                "dynamic-import" =>
                    "export { coerce as forwarded } from \"./api\";\n" +
                    "export { other as otherAlias } from \"./other\";\n" +
                    "export const load = () => import(\"./other\");\n",
                _ => throw new ArgumentOutOfRangeException(nameof(variant)),
            });
        workspace.Write(
            "src/leaf.ts",
            "import { forwarded } from \"./barrel\";\n" +
            "export const result: string = forwarded(\"x\");\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            var allChecked = new[] { "src/api.ts", "src/barrel.ts", "src/other.ts", "src/leaf.ts" };
            if (variant is "dynamic-import" or "unresolved-edge")
            {
                Assert.False(baseline.Eligible);
                Assert.StartsWith("unresolved-or-dynamic-edge:", baseline.EligibilityDetail);
                var unresolvedBreakOverlay = FileOverlay.Create(workspace.Root).WithFile(
                    "src/api.ts",
                    "export function coerce(value: string): number { return 0; }\n" +
                    "export function stable(value: number): number { return value; }\n");
                var unresolvedBroken = await session.UpdateForDiagnosticsAsync(baseline, unresolvedBreakOverlay)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                snapshots.Add(unresolvedBroken.Snapshot);
                Assert.Equal(SemanticIncrementalDecision.FullRebuild, unresolvedBroken.Result.Stats.Decision);
                Assert.False(unresolvedBroken.Result.Stats.LocalReuseApplied);
                Assert.Equal(4, unresolvedBroken.Result.Stats.CheckedFileCount);
                Assert.Equal(0, unresolvedBroken.Result.Stats.SkippedFileCount);
                Assert.Equal(
                    1,
                    unresolvedBroken.Result.Stats.GetFallbackCount(
                        SemanticIncrementalFallbackReason.SessionIneligible));
                Assert.StartsWith("unresolved-or-dynamic-edge:", unresolvedBroken.Result.Stats.FallbackDetail);
                await AssertColdParityAsync(workspace.Root, unresolvedBreakOverlay, unresolvedBroken.Result);
                return;
            }

            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var allModulesConnected = variant is not ("mixed-inferred" or "local-forward");
            var expectedChecked = allModulesConnected
                ? allChecked
                : ["src/api.ts", "src/barrel.ts", "src/leaf.ts"];
            var expectedDecision = allModulesConnected
                ? SemanticIncrementalDecision.FullRebuild
                : SemanticIncrementalDecision.Incremental;
            var breakOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): number { return 0; }\n" +
                "export function stable(value: number): number { return value; }\n");
            var broken = await UpdateObservedAsync(
                session,
                baseline,
                breakOverlay,
                totalFileCount: 4,
                expectedChecked: expectedChecked);
            snapshots.Add(broken.Generation.Snapshot);
            Assert.Equal(expectedDecision, broken.Generation.Result.Stats.Decision);
            Assert.False(broken.Generation.Result.Stats.LocalReuseApplied);
            Assert.Empty(broken.Generation.Result.Stats.FallbackReasons);
            Assert.Equal(expectedChecked.Length, broken.ObservedCheckEntries);
            if (!allModulesConnected)
            {
                Assert.True(FindFile(broken.Generation.Result, "src/other.ts").WasReused);
            }

            await AssertColdParityAsync(workspace.Root, breakOverlay, broken.Generation.Result);

            var restoreOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): string { return value; }\n" +
                "export function stable(value: number): number { return value; }\n");
            var restored = await UpdateObservedAsync(
                session,
                broken.Generation,
                restoreOverlay,
                totalFileCount: 4,
                expectedChecked: expectedChecked);
            snapshots.Add(restored.Generation.Snapshot);
            Assert.Equal(expectedDecision, restored.Generation.Result.Stats.Decision);
            Assert.False(restored.Generation.Result.Stats.LocalReuseApplied);
            Assert.Equal(expectedChecked.Length, restored.ObservedCheckEntries);
            Assert.DoesNotContain(
                FindFile(restored.Generation.Result, "src/leaf.ts").Diagnostics,
                static item => item.Code == 2322);
            await AssertColdParityAsync(workspace.Root, restoreOverlay, restored.Generation.Result);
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
    public async Task ExperimentalLocalReuse_ExplicitReexportCycleStaysFailClosed()
    {
        using var workspace = new TempWorkspace("local-explicit-reexport-cycle");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/api.ts",
            "import { decorate } from \"./barrel\";\n" +
            "export function coerce(value: string): string { return decorate(value); }\n");
        workspace.Write(
            "src/barrel.ts",
            "export { coerce as forwarded } from \"./api\";\n" +
            "export function decorate(value: string): string { return value; }\n");
        workspace.Write(
            "src/leaf.ts",
            "import { forwarded } from \"./barrel\";\n" +
            "export const result: string = forwarded(\"x\");\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var breakOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "import { decorate } from \"./barrel\";\n" +
                "export function coerce(value: string): number { return 0; }\n");
            var broken = await UpdateObservedAsync(
                session,
                baseline,
                breakOverlay,
                totalFileCount: 3,
                expectedChecked: ["src/api.ts", "src/barrel.ts", "src/leaf.ts"]);
            snapshots.Add(broken.Generation.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, broken.Generation.Result.Stats.Decision);
            Assert.False(broken.Generation.Result.Stats.LocalReuseApplied);
            Assert.Contains(
                broken.Generation.Result.Stats.PlanFallbackReasons,
                static item => item.Reason == IncrementalFallbackReason.CycleDetected);
            Assert.Contains(
                FindFile(broken.Generation.Result, "src/leaf.ts").Diagnostics,
                static item => item.Code == 2322);
            await AssertColdParityAsync(workspace.Root, breakOverlay, broken.Generation.Result);

            var restoreOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "import { decorate } from \"./barrel\";\n" +
                "export function coerce(value: string): string { return decorate(value); }\n");
            var restored = await UpdateObservedAsync(
                session,
                broken.Generation,
                restoreOverlay,
                totalFileCount: 3,
                expectedChecked: ["src/api.ts", "src/barrel.ts", "src/leaf.ts"]);
            snapshots.Add(restored.Generation.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, restored.Generation.Result.Stats.Decision);
            Assert.False(restored.Generation.Result.Stats.LocalReuseApplied);
            Assert.DoesNotContain(
                FindFile(restored.Generation.Result, "src/leaf.ts").Diagnostics,
                static item => item.Code == 2322);
            await AssertColdParityAsync(workspace.Root, restoreOverlay, restored.Generation.Result);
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
    public async Task ExperimentalLocalReuse_ApiChangeUnsafeUnselectedDependencyFallsBackConservatively()
    {
        using var workspace = new TempWorkspace("local-api-change-unsafe-link");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/api.ts",
            "export function coerce(value: string): string { return value; }\n");
        workspace.Write(
            "src/other.ts",
            "export interface Marker { value: number; }\n" +
            "export function passthrough(value: number): number { return value; }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { coerce } from \"./api\";\n" +
            "import { passthrough } from \"./other\";\n" +
            "export const output: string = coerce(\"x\");\n" +
            "export const numeric: number = passthrough(1);\n");
        workspace.Write("src/isolated.ts", "export const isolated: number = 0;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): number { return 0; }\n");
            var step = await UpdateObservedAsync(
                session,
                baseline,
                overlay,
                totalFileCount: 4,
                expectedChecked: ["src/api.ts", "src/consumer.ts", "src/other.ts"]);
            snapshots.Add(step.Generation.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.Incremental, step.Generation.Result.Stats.Decision);
            Assert.False(step.Generation.Result.Stats.LocalReuseApplied);
            Assert.Empty(step.Generation.Result.Stats.FallbackReasons);
            Assert.Equal(3, step.Generation.Result.Stats.CheckedFileCount);
            Assert.True(FindFile(step.Generation.Result, "src/isolated.ts").WasReused);
            Assert.Contains(
                FindFile(step.Generation.Result, "src/consumer.ts").Diagnostics,
                static diagnostic => diagnostic.Code == 2322);
            await AssertColdParityAsync(workspace.Root, overlay, step.Generation.Result);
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
    public async Task ExperimentalLocalReuse_DefaultSessionDoesNotEnableSelectiveComponentSkip()
    {
        using var workspace = new TempWorkspace("local-default-off");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/dep.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/consumer.ts",
            "import { value } from \"./dep\";\n" +
            "export const result: number = value + 1;\n");
        workspace.Write("src/isolated.ts", "export const isolated: number = 0;\n");

        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/consumer.ts",
                    "import { value } from \"./dep\";\n" +
                    "export const result: number = value + 2;\n");
            var step = await UpdateObservedAsync(
                session,
                baseline,
                overlay,
                totalFileCount: 3,
                expectedChecked: ["src/consumer.ts", "src/dep.ts"]);
            try
            {
                Assert.Equal(2, step.ObservedCheckEntries);
                await AssertColdParityAsync(workspace.Root, overlay, step.Generation.Result);
            }
            finally
            {
                step.Generation.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task ExperimentalLocalReuse_MultiGenerationSequence_MatchesCompleteColdResults()
    {
        using var workspace = new TempWorkspace("local-multigen");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/dep.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/consumer.ts",
            "import { value } from \"./dep\";\n" +
            "export const result: number = value + 1;\n");
        workspace.Write("src/standalone.ts", "export const standalone: number = 0;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        var current = baseline;
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var steps = new (string Label, FileOverlay Overlay, string[] Checked)[ ]
            {
                (
                    "consumer-local-body",
                    FileOverlay.Create(workspace.Root)
                        .WithFile(
                            "src/consumer.ts",
                            "import { value } from \"./dep\";\nexport const result: number = value + 2;\n"),
                    ["src/consumer.ts"]),
                (
                    "producer-stable-body",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/dep.ts", "export const value: number = 5;\n")
                        .WithFile(
                            "src/consumer.ts",
                            "import { value } from \"./dep\";\nexport const result: number = value + 2;\n"),
                    ["src/dep.ts"]),
                (
                    "producer-stable-error",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/dep.ts", "export const value: number = \"bad\";\n")
                        .WithFile(
                            "src/consumer.ts",
                            "import { value } from \"./dep\";\nexport const result: number = value + 2;\n"),
                    ["src/dep.ts"]),
                (
                    "consumer-local-error",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/dep.ts", "export const value: number = \"bad\";\n")
                        .WithFile(
                            "src/consumer.ts",
                            "import { value } from \"./dep\";\nexport const result: string = value + 2;\n"),
                    ["src/consumer.ts"]),
                (
                    "both-recover",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/dep.ts", "export const value: number = 6;\n")
                        .WithFile(
                            "src/consumer.ts",
                            "import { value } from \"./dep\";\nexport const result: number = value + 2;\n"),
                    ["src/consumer.ts", "src/dep.ts"]),
                (
                    "producer-export-type-change",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/dep.ts", "export const value: string = \"x\";\n")
                        .WithFile(
                            "src/consumer.ts",
                            "import { value } from \"./dep\";\nexport const result: number = value + 2;\n"),
                    ["src/consumer.ts", "src/dep.ts"]),
                (
                    "consumer-local-new-surface-uses-current-producer",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/dep.ts", "export const value: string = \"x\";\n")
                        .WithFile(
                            "src/consumer.ts",
                            "import { value } from \"./dep\";\nexport const result: string = value + \"!\";\n"),
                    ["src/consumer.ts"]),
                (
                    "producer-back-to-number",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/dep.ts", "export const value: number = 7;\n")
                        .WithFile(
                            "src/consumer.ts",
                            "import { value } from \"./dep\";\nexport const result: string = value + \"!\";\n"),
                    ["src/consumer.ts", "src/dep.ts"]),
            };

            foreach (var stepDefinition in steps)
            {
                var step = await UpdateObservedAsync(
                    session,
                    current,
                    stepDefinition.Overlay,
                    totalFileCount: 3,
                    expectedChecked: stepDefinition.Checked);
                snapshots.Add(step.Generation.Snapshot);
                Assert.Equal(stepDefinition.Checked.Length, step.ObservedCheckEntries);
                Assert.True(step.Generation.Result.Stats.SemanticCheckEntriesObserved);
                await AssertColdParityAsync(
                    workspace.Root,
                    stepDefinition.Overlay,
                    step.Generation.Result);
                current = step.Generation;
            }

            Assert.Equal(2, current.Result.Stats.CheckedFileCount);
            Assert.Equal(1, current.Result.Stats.SkippedFileCount);
            Assert.Equal(2, current.Result.Stats.SemanticCheckEntryCount);
            Assert.True(FindFile(current.Result, "src/standalone.ts").WasReused);
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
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
    public async Task ResidualCycle_LeafConsumerAndStableExport_NarrowCyclicWeakComponentAndInvalidateSurface()
    {
        using var workspace = new TempWorkspace("local-residual-cycle");
        WriteResidualCycleFixture(workspace, Config, includePinnedNodeProbe: false);

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);

            var leafEdit = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/leaf.ts",
                    "import type { CoreA } from \"./core-a\";\nexport const leafValue: string = \"leaf-v2\";\n");
            var leafStep = await UpdateObservedAsync(
                session,
                baseline,
                leafEdit,
                totalFileCount: 6,
                expectedChecked: ["src/core-a.ts", "src/core-b.ts", "src/leaf.ts"]);
            snapshots.Add(leafStep.Generation.Snapshot);
            Assert.True(leafStep.Generation.Result.Stats.LocalReuseApplied);
            Assert.Empty(leafStep.Generation.Result.Stats.FallbackReasons);
            Assert.Contains(
                leafStep.Generation.Result.Stats.PlanFallbackReasons,
                static item => item.Reason == IncrementalFallbackReason.CycleDetected);
            Assert.True(FindFile(leafStep.Generation.Result, "src/other.ts").WasReused);
            await AssertColdParityAsync(workspace.Root, leafEdit, leafStep.Generation.Result);

            var stableProducerEdit = leafEdit
                .WithFile(
                    "src/producer.ts",
                    "export function stableFlag(enabled: boolean): boolean { return enabled ? true : false; }\n");
            var stableStep = await UpdateObservedAsync(
                session,
                leafStep.Generation,
                stableProducerEdit,
                totalFileCount: 6,
                expectedChecked: ["src/producer.ts"]);
            snapshots.Add(stableStep.Generation.Snapshot);
            Assert.True(stableStep.Generation.Result.Stats.LocalReuseApplied);
            Assert.True(FindFile(stableStep.Generation.Result, "src/consumer.ts").WasReused);
            Assert.True(FindFile(stableStep.Generation.Result, "src/core-a.ts").WasReused);
            await AssertColdParityAsync(workspace.Root, stableProducerEdit, stableStep.Generation.Result);

            var breakingProducerEdit = leafEdit
                .WithFile(
                    "src/producer.ts",
                    "export function stableFlag(enabled: boolean): string { return enabled ? \"yes\" : \"no\"; }\n");
            var breakingStep = await UpdateObservedAsync(
                session,
                stableStep.Generation,
                breakingProducerEdit,
                totalFileCount: 6,
                expectedChecked:
                [
                    "src/consumer.ts",
                    "src/core-a.ts",
                    "src/core-b.ts",
                    "src/leaf.ts",
                    "src/other.ts",
                    "src/producer.ts",
                ]);
            snapshots.Add(breakingStep.Generation.Snapshot);
            Assert.False(breakingStep.Generation.Result.Stats.LocalReuseApplied);
            Assert.Contains(
                FindFile(breakingStep.Generation.Result, "src/consumer.ts").Diagnostics,
                static diagnostic => diagnostic.Code == 2322);
            await AssertColdParityAsync(workspace.Root, breakingProducerEdit, breakingStep.Generation.Result);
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
    public async Task ResidualCycle_PinnedGlobalClosure_ValidatesCurrentLibraryClosure()
    {
        using var workspace = new TempWorkspace("local-pinned-residual-cycle");
        WriteResidualCycleFixture(workspace, PinnedConfig, includePinnedNodeProbe: true);

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.True(baseline.Result.Stats.BundledLibrarySemanticCheckEntryCount > 0);
            var baselineBundledEntries = baseline.Result.Stats.BundledLibrarySemanticCheckEntryCount;

            var leafEdit = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/leaf.ts",
                    "import { value } from \"node:probe\";\n" +
                    "import type { CoreA } from \"./core-a\";\n" +
                    "export const leafValue: number = value + 2;\n");
            var leafStep = await UpdateObservedAsync(
                session,
                baseline,
                leafEdit,
                totalFileCount: 9,
                expectedChecked: ["src/core-a.ts", "src/core-b.ts", "src/leaf.ts"]);
            snapshots.Add(leafStep.Generation.Snapshot);
            Assert.True(leafStep.Generation.Result.Stats.LocalReuseApplied);
            Assert.Equal(baseline.Result.LoadedLibraryFiles, leafStep.Generation.Result.LoadedLibraryFiles);
            Assert.True(leafStep.Generation.Result.Stats.BundledLibrarySemanticCheckEntryCount < baselineBundledEntries);
            await AssertColdParityAsync(workspace.Root, leafEdit, leafStep.Generation.Result);

            var stableProducerEdit = leafEdit
                .WithFile(
                    "src/producer.ts",
                    "export function stableFlag(enabled: boolean): boolean { return enabled ? true : false; }\n");
            var stableStep = await UpdateObservedAsync(
                session,
                leafStep.Generation,
                stableProducerEdit,
                totalFileCount: 9,
                expectedChecked: ["src/producer.ts"]);
            snapshots.Add(stableStep.Generation.Snapshot);
            Assert.True(stableStep.Generation.Result.Stats.LocalReuseApplied);
            Assert.Equal(baseline.Result.LoadedLibraryFiles, stableStep.Generation.Result.LoadedLibraryFiles);
            Assert.True(stableStep.Generation.Result.Stats.BundledLibrarySemanticCheckEntryCount < baselineBundledEntries);
            await AssertColdParityAsync(workspace.Root, stableProducerEdit, stableStep.Generation.Result);

            var breakingProducerEdit = leafEdit
                .WithFile(
                    "src/producer.ts",
                    "export function stableFlag(enabled: boolean): string { return enabled ? \"yes\" : \"no\"; }\n");
            var breakingStep = await UpdateObservedAsync(
                session,
                stableStep.Generation,
                breakingProducerEdit,
                totalFileCount: 9,
                expectedChecked:
                [
                    "src/consumer.ts",
                    "src/core-a.ts",
                    "src/core-b.ts",
                    "src/leaf.ts",
                    "src/other.ts",
                    "src/producer.ts",
                ]);
            snapshots.Add(breakingStep.Generation.Snapshot);
            Assert.False(breakingStep.Generation.Result.Stats.LocalReuseApplied);
            Assert.Contains(
                FindFile(breakingStep.Generation.Result, "src/consumer.ts").Diagnostics,
                static diagnostic => diagnostic.Code == 2322);
            await AssertColdParityAsync(workspace.Root, breakingProducerEdit, breakingStep.Generation.Result);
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
    public async Task ResidualCycle_PinnedGlobalClosure_LibraryShrinkMatchesFreshColdClosure()
    {
        using var workspace = new TempWorkspace("local-pinned-library-shrink");
        WriteResidualCycleFixture(workspace, PinnedConfig, includePinnedNodeProbe: true);
        workspace.Write(
            "src/other2.ts",
            "import type { CoreB } from \"./core-b\";\n" +
            "export const otherValues2: Map<string, number> = new Map();\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Contains(
                baseline.Result.LoadedLibraryFiles,
                static item => item.Contains("es2015.collection", StringComparison.OrdinalIgnoreCase));

            var firstOverlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/leaf.ts",
                    "import { value } from \"node:probe\";\n" +
                    "import type { CoreA } from \"./core-a\";\n" +
                    "export const leafValue: number = value + 2;\n");
            var first = await session.UpdateForDiagnosticsAsync(baseline, firstOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(first.Snapshot);
            Assert.True(first.Result.Stats.LocalReuseApplied, first.Result.Stats.FallbackDetail);
            Assert.Equal(3, first.Result.Stats.CheckedFileCount);
            Assert.Equal(baseline.Result.LoadedLibraryFiles, first.Result.LoadedLibraryFiles);
            await AssertColdParityAsync(workspace.Root, firstOverlay, first.Result);

            var shrinkOverlay = firstOverlay
                .WithFile(
                    "src/other.ts",
                    "import type { CoreB } from \"./core-b\";\n" +
                    "export const otherValue: string = \"other\";\n");
            var partial = await session.UpdateForDiagnosticsAsync(first, shrinkOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(partial.Snapshot);
            Assert.False(partial.Result.Stats.LocalReuseApplied);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, partial.Result.Stats.Decision);
            Assert.Equal(
                1,
                partial.Result.Stats.GetFallbackCount(
                    SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged));
            Assert.Equal(baseline.Result.LoadedLibraryFiles, partial.Result.LoadedLibraryFiles);
            await AssertColdParityAsync(workspace.Root, shrinkOverlay, partial.Result);

            var finalOverlay = shrinkOverlay.WithFile(
                "src/other2.ts",
                "import type { CoreB } from \"./core-b\";\n" +
                "export const otherValue2: string = \"other-2\";\n");
            var shrunk = await session.UpdateForDiagnosticsAsync(partial, finalOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(shrunk.Snapshot);
            Assert.True(shrunk.Result.Stats.LocalReuseApplied);
            Assert.Equal(3, shrunk.Result.Stats.CheckedFileCount);
            Assert.Empty(shrunk.Result.LoadedLibraryFiles);
            await AssertColdParityAsync(workspace.Root, finalOverlay, shrunk.Result);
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
    public async Task ResidualCycle_ModuleAugmentationWithoutExplicitImport_KeepsTargetInClosureAndPreservesTS2666()
    {
        using var workspace = new TempWorkspace("local-pinned-augmentation-closure");
        workspace.Write("tsconfig.json", PinnedConfig);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write("node_modules/@types/node/index.d.ts", "export {};\n");
        workspace.Write("src/target.ts", "export interface Foo { a: number }\n");
        var augmentSource = "export {};\ndeclare module \"./target\" {\n  export {};\n}\n";
        Assert.DoesNotContain("import", augmentSource, StringComparison.Ordinal);
        workspace.Write("src/augment.ts", augmentSource);
        workspace.Write(
            "src/bridge.ts",
            "import \"./augment\";\nexport const bridge: number = 1;\n");
        workspace.Write(
            "src/cycle-a.ts",
            "import type { CoreB } from \"./cycle-b\";\nexport interface CoreA { b: CoreB; }\n");
        workspace.Write(
            "src/cycle-b.ts",
            "import type { CoreA } from \"./cycle-a\";\nexport interface CoreB { a: CoreA; }\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var baselineDiagnostic = Assert.Single(baseline.Result.FullDiagnostics);
            Assert.Equal(2666, baselineDiagnostic.Code);
            Assert.Equal("augment.ts", Path.GetFileName(baselineDiagnostic.FilePath));

            var augmentPath = workspace.PathOf("src/augment.ts");
            var augmentModule = Assert.Single(
                baseline.Snapshot.Observation.Graph.Modules,
                module => string.Equals(module.Path, augmentPath, StringComparison.OrdinalIgnoreCase));
            var augmentationEdge = Assert.Single(
                augmentModule.Edges,
                static edge => string.Equals(edge.Kind, "module-augmentation", StringComparison.Ordinal));
            Assert.EndsWith(
                workspace.PathOf("src/target.ts"),
                augmentationEdge.ResolvedPath,
                StringComparison.OrdinalIgnoreCase);

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/bridge.ts", "import \"./augment\";\nexport const bridge: number = 2;\n");
            var updated = await UpdateObservedAsync(
                session,
                baseline,
                overlay,
                totalFileCount: 6,
                expectedChecked: ["src/augment.ts", "src/bridge.ts", "src/target.ts"]);
            snapshots.Add(updated.Generation.Snapshot);
            Assert.True(updated.Generation.Result.Stats.LocalReuseApplied);
            var incrementalDiagnostic = Assert.Single(updated.Generation.Result.FullDiagnostics);
            Assert.Equal(2666, incrementalDiagnostic.Code);
            Assert.Equal("augment.ts", Path.GetFileName(incrementalDiagnostic.FilePath));
            await AssertColdParityAsync(workspace.Root, overlay, updated.Generation.Result);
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
    public async Task PinnedAmbient_ZeroDependencyLeaf_FullBindingPreservesLibraryClosureAndSkipsRealSources()
    {
        using var workspace = new TempWorkspace("pinned-ambient-full-bind");
        workspace.Write(
            "tsconfig.json",
            """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"]},"include":["global.d.ts","external-augment.d.ts","src/**/*.ts"]}
            """);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write("node_modules/@types/node/index.d.ts", "export {};\n");
        workspace.Write(
            "global.d.ts",
            "declare module \"missing-package\" {\n" +
            "  export function walk(root: unknown): void;\n" +
            "}\n");
        workspace.Write(
            "external-augment.d.ts",
            "export {};\ndeclare module \"augment-only\" { export const value: number; }\n");
        workspace.Write("src/dep.ts", "export const item: number = 1;\n");
        workspace.Write(
            "src/anchor.ts",
            "import { item as Map } from \"./dep\";\nexport const anchor: typeof Map = Map;\n");
        workspace.Write(
            "src/extra.ts",
            "import { item as Promise } from \"./dep\";\nexport const extra: number = 1;\n");
        workspace.Write(
            "src/ambient.ts",
            "import { walk } from \"missing-package\";\nexport const invoke = walk;\n");
        workspace.Write(
            "src/cycle-a.ts",
            "import type { CoreB } from \"./cycle-b\";\nexport interface CoreA { b: CoreB; }\n");
        workspace.Write(
            "src/cycle-b.ts",
            "import type { CoreA } from \"./cycle-a\";\nexport interface CoreB { a: CoreA; }\n");
        workspace.Write(
            "src/leaf.ts",
            "export function leafMap(str: string): (key: string) => boolean { return key => str.includes(key); }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { leafMap } from \"./leaf\";\nexport const consumed: boolean = leafMap(\"a\")(\"a\");\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.NotNull(baseline.LoadedLibraryAttribution);
            Assert.NotEmpty(baseline.LoadedLibraryAttribution!.InitialLoadedLibraryFiles);
            Assert.Contains(
                baseline.Result.LoadedLibraryFiles,
                static path => path.Contains("es2015.collection", StringComparison.OrdinalIgnoreCase));

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/leaf.ts",
                    "export function leafMap(str: string): (key: string) => boolean { return key => !str.includes(key); }\n");
            var step = await UpdateObservedAsync(
                session,
                baseline,
                overlay,
                totalFileCount: baseline.Result.Files.Count,
                expectedChecked: ["src/leaf.ts"]);
            snapshots.Add(step.Generation.Snapshot);
            var updated = step.Generation;
            Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Result.Stats.Decision);
            Assert.True(updated.Result.Stats.LocalReuseApplied);
            Assert.Empty(updated.Result.Stats.FallbackReasons);
            Assert.Contains(
                updated.Result.Stats.PlanFallbackReasons,
                static item => item.Reason == IncrementalFallbackReason.CycleDetected);
            Assert.Equal(step.ObservedCheckEntries, updated.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.Equal(
                baseline.LoadedLibraryAttribution!.InitialLoadedLibraryFiles,
                updated.LoadedLibraryAttribution!.InitialLoadedLibraryFiles);
            Assert.Equal(
                baseline.Result.LoadedLibraryFiles,
                updated.Result.LoadedLibraryFiles);
            Assert.True(FindFile(updated.Result, "src/leaf.ts").WasChecked);
            foreach (var reused in new[]
                     {
                         "src/consumer.ts",
                         "src/ambient.ts",
                         "src/anchor.ts",
                         "src/extra.ts",
                         "src/dep.ts",
                         "src/cycle-a.ts",
                         "src/cycle-b.ts",
                     })
            {
                Assert.True(FindFile(updated.Result, reused).WasReused, reused);
            }

            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);

            var libraryChangeOverlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/leaf.ts",
                    "export function leafMap(str: string): (key: string) => boolean { const marker: number = new BigInt64Array(1).length; return key => marker > 0 && str.includes(key); }\n");
            var libraryObserver = new SemanticCheckEntryCounter();
            SemanticIncrementalGeneration libraryRejected;
            using (CompilationFileSystem.Use(
                       PhysicalFileSystem.Instance,
                       CancellationToken.None,
                       libraryObserver.Observe))
            {
                libraryRejected = await session.UpdateForDiagnosticsAsync(
                        baseline,
                        libraryChangeOverlay,
                        CancellationToken.None,
                        libraryObserver.Observe)
                    .WaitAsync(TimeSpan.FromSeconds(30));
            }
            snapshots.Add(libraryRejected.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, libraryRejected.Result.Stats.Decision);
            Assert.Equal(
                1,
                libraryRejected.Result.Stats.GetFallbackCount(
                    SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged));
            Assert.Contains(
                "identifier surface",
                libraryRejected.Result.Stats.FallbackDetail,
                StringComparison.Ordinal);
            Assert.Equal(libraryObserver.Project, libraryRejected.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.Equal(
                libraryObserver.BundledLibrary,
                libraryRejected.Result.Stats.BundledLibrarySemanticCheckEntryCount);
            Assert.Equal(libraryObserver.Total, libraryRejected.Result.Stats.SemanticCheckEntryCount);
            Assert.Equal(0, libraryRejected.Result.Stats.SkippedFileCount);
            await AssertColdParityAsync(workspace.Root, libraryChangeOverlay, libraryRejected.Result);

            var undeclaredOverlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/ambient.ts",
                    "import { value } from \"augment-only\";\nexport const invoke: number = value;\n");
            var rejected = await session.UpdateForDiagnosticsAsync(baseline, undeclaredOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(rejected.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, rejected.Result.Stats.Decision);
            Assert.Equal(
                1,
                rejected.Result.Stats.GetFallbackCount(
                    SemanticIncrementalFallbackReason.GraphCaptureUnsupported));
            Assert.Contains("unresolved-or-dynamic-edge", rejected.Result.Stats.FallbackDetail, StringComparison.Ordinal);
            Assert.Equal(0, rejected.Result.Stats.SkippedFileCount);
            await AssertColdParityAsync(workspace.Root, undeclaredOverlay, rejected.Result);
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
    public async Task PinnedAmbient_ReExportThroughPinnedDeclaration_InvalidatesAmbientConsumer()
    {
        using var workspace = new TempWorkspace("pinned-ambient-reexport-consumer");
        workspace.Write(
            "tsconfig.json",
            """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"],"paths":{"internal-target":["./src/target.ts"]}},"include":["global.d.ts","src/**/*.ts"]}
            """);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write("node_modules/@types/node/index.d.ts", "export {};\n");
        workspace.Write(
            "global.d.ts",
            "declare module \"ambient-pkg\" {\n" +
            "  export { value } from \"internal-target\";\n" +
            "}\n");
        workspace.Write("src/target.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/consumer.ts",
            "import { value } from \"ambient-pkg\";\nexport const bad: number = value;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Empty(baseline.Result.FullDiagnostics);

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/target.ts", "export const value: string = \"x\";\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.FullRebuild, updated.Result.Stats.Decision);
            Assert.Contains(
                updated.Result.Stats.PlanFallbackReasons,
                static item => item.Reason == IncrementalFallbackReason.GlobalScope);
            var diagnostic = Assert.Single(
                updated.Result.FullDiagnostics,
                static item => item.Code == 2322);
            Assert.EndsWith("consumer.ts", diagnostic.FilePath, StringComparison.OrdinalIgnoreCase);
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
    public async Task PinnedAmbient_RelativeReExportInsideAmbientModule_InvalidatesAmbientConsumer()
    {
        using var workspace = new TempWorkspace("pinned-ambient-relative-reexport");
        workspace.Write(
            "tsconfig.json",
            """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"]},"include":["global.d.ts","src/**/*.ts"]}
            """);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write("node_modules/@types/node/index.d.ts", "export {};\n");
        workspace.Write(
            "global.d.ts",
            "declare module \"ambient-pkg\" {\n" +
            "  export { value } from \"./src/target\";\n" +
            "}\n");
        workspace.Write("src/target.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/consumer.ts",
            "import { value } from \"ambient-pkg\";\nexport const bad: number = value;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Empty(baseline.Result.FullDiagnostics);
            var globalPath = workspace.PathOf("global.d.ts");
            var globalModule = Assert.Single(
                baseline.Snapshot.Observation.Graph.Modules,
                module => string.Equals(module.Path, globalPath, StringComparison.OrdinalIgnoreCase));
            var relativeEdge = Assert.Single(globalModule.Edges);
            Assert.Equal("reexport-value", relativeEdge.Kind);
            Assert.EndsWith(
                workspace.PathOf("src/target.ts"),
                relativeEdge.ResolvedPath,
                StringComparison.OrdinalIgnoreCase);

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/target.ts", "export const value: string = \"x\";\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.FullRebuild, updated.Result.Stats.Decision);
            Assert.Contains(
                updated.Result.Stats.PlanFallbackReasons,
                static item => item.Reason == IncrementalFallbackReason.GlobalScope);
            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
            // Provenance: pinned typescript-go collectModuleReferences omits relative static
            // ambient edges, so the imported alias remains unknown and the target type change
            // produces no diagnostic.
            Assert.Empty(updated.Result.FullDiagnostics);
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
    public async Task PinnedAmbient_RelativeImportQueryInsideAmbientModule_ReportsTs2322AndRecovers()
    {
        using var workspace = new TempWorkspace("pinned-ambient-relative-import-query");
        workspace.Write(
            "tsconfig.json",
            """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"]},"include":["global.d.ts","src/**/*.ts"]}
            """);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write("node_modules/@types/node/index.d.ts", "export {};\n");
        workspace.Write(
            "global.d.ts",
            "declare module \"ambient-query\" {\n" +
            "  export type Copy = import(\"./src/target\").Value;\n" +
            "}\n");
        workspace.Write("src/target.ts", "export type Value = number;\n");
        workspace.Write(
            "src/consumer.ts",
            "import type { Copy } from \"ambient-query\";\nexport const bad: Copy = 1;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Empty(baseline.Result.FullDiagnostics);
            var globalPath = workspace.PathOf("global.d.ts");
            var globalModule = Assert.Single(
                baseline.Snapshot.Observation.Graph.Modules,
                module => string.Equals(module.Path, globalPath, StringComparison.OrdinalIgnoreCase));
            Assert.NotEmpty(globalModule.ImportTypeReferences);
            foreach (var importType in globalModule.ImportTypeReferences)
            {
                Assert.Equal("./src/target", importType.Specifier);
                Assert.EndsWith(
                    workspace.PathOf("src/target.ts"),
                    importType.ResolvedPath,
                    StringComparison.OrdinalIgnoreCase);
            }

            var breakOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/target.ts", "export type Value = string;\n");
            var broken = await session.UpdateForDiagnosticsAsync(baseline, breakOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(broken.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.FullRebuild, broken.Result.Stats.Decision);
            Assert.Contains(
                broken.Result.Stats.PlanFallbackReasons,
                static item => item.Reason == IncrementalFallbackReason.GlobalScope);
            await AssertColdParityAsync(workspace.Root, breakOverlay, broken.Result);
            var diagnostic = Assert.Single(
                broken.Result.FullDiagnostics,
                static item => item.Code == 2322);
            Assert.EndsWith("consumer.ts", diagnostic.FilePath, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(
                "Type 'number' is not assignable to type 'string'.",
                diagnostic.Message);

            var recoveryOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/target.ts", "export type Value = number;\n");
            var recovered = await session.UpdateForDiagnosticsAsync(broken, recoveryOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(recovered.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.FullRebuild, recovered.Result.Stats.Decision);
            Assert.Contains(
                recovered.Result.Stats.PlanFallbackReasons,
                static item => item.Reason == IncrementalFallbackReason.GlobalScope);
            await AssertColdParityAsync(workspace.Root, recoveryOverlay, recovered.Result);
            Assert.Empty(recovered.Result.FullDiagnostics);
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
    public async Task PinnedAmbient_NewSourceImport_FullFallbackDoesNotDoubleCheck()
    {
        using var workspace = new TempWorkspace("pinned-ambient-new-import-fallback");
        workspace.Write(
            "tsconfig.json",
            """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"]},"include":["global.d.ts","src/**/*.ts"]}
            """);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write("node_modules/@types/node/index.d.ts", "export {};\n");
        workspace.Write(
            "global.d.ts",
            "declare module \"missing-package\" {\n" +
            "  export function walk(root: unknown): void;\n" +
            "}\n");
        workspace.Write("src/dep.ts", "export const item: number = 1;\n");
        workspace.Write(
            "src/extra.ts",
            "import { item as Promise } from \"./dep\";\nexport const extra: number = 1;\n");
        workspace.Write(
            "src/ambient.ts",
            "import { walk } from \"missing-package\";\nexport const invoke = walk;\n");
        workspace.Write(
            "src/leaf.ts",
            "export function leafMap(str: string): (key: string) => boolean { return key => str.includes(key); }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { leafMap } from \"./leaf\";\nexport const consumed: boolean = leafMap(\"a\")(\"a\");\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/extra.ts",
                    "import { item as Promise } from \"./dep\";\n" +
                    "import { walk } from \"missing-package\";\n" +
                    "export const extra: number = 1;\n" +
                    "export const invoke = walk;\n");

            var warmObserver = new SemanticCheckEntryCounter();
            SemanticIncrementalGeneration updated;
            using (CompilationFileSystem.Use(
                       PhysicalFileSystem.Instance,
                       CancellationToken.None,
                       warmObserver.Observe))
            {
                updated = await session.UpdateForDiagnosticsAsync(
                        baseline,
                        overlay,
                        CancellationToken.None,
                        warmObserver.Observe)
                    .WaitAsync(TimeSpan.FromSeconds(30));
            }
            snapshots.Add(updated.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.FullRebuild, updated.Result.Stats.Decision);
            Assert.Equal(
                1,
                updated.Result.Stats.GetFallbackCount(
                    SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged));
            Assert.Contains(
                "query surface",
                updated.Result.Stats.FallbackDetail,
                StringComparison.Ordinal);
            Assert.Equal(0, updated.Result.Stats.SkippedFileCount);
            Assert.True(updated.Result.Stats.SemanticCheckEntriesObserved);
            Assert.Equal(warmObserver.Project, updated.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.Equal(
                warmObserver.BundledLibrary,
                updated.Result.Stats.BundledLibrarySemanticCheckEntryCount);
            Assert.Equal(warmObserver.Total, updated.Result.Stats.SemanticCheckEntryCount);

            var coldObserver = new SemanticCheckEntryCounter();
            ProjectSnapshotCompilation cold;
            using (CompilationFileSystem.Use(
                       PhysicalFileSystem.Instance,
                       CancellationToken.None,
                       coldObserver.Observe))
            {
                cold = await ProjectSnapshot.CreateForDiagnosticsAsync(workspace.Root, overlay)
                    .WaitAsync(TimeSpan.FromSeconds(30));
            }
            try
            {
                Assert.Equal(coldObserver.Project, warmObserver.Project);
                Assert.Equal(coldObserver.BundledLibrary, warmObserver.BundledLibrary);
                Assert.Equal(coldObserver.Total, warmObserver.Total);
                Assert.Equal(cold.Result.LoadedLibraryFiles, updated.Result.LoadedLibraryFiles);
            }
            finally
            {
                cold.Snapshot.Dispose();
            }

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
    public async Task PinnedFullProgram_ApiBreak_ChecksOnce()
    {
        using var workspace = new TempWorkspace("pinned-full-program-api-break");
        WritePinnedApiFixture(workspace);

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = PinnedApiBreakOverlay(workspace);
            var warmObserver = new SemanticCheckEntryCounter();
            SemanticIncrementalGeneration updated;
            using (CompilationFileSystem.Use(
                       PhysicalFileSystem.Instance,
                       CancellationToken.None,
                       warmObserver.Observe))
            {
                updated = await session.UpdateForDiagnosticsAsync(
                        baseline,
                        overlay,
                        CancellationToken.None,
                        warmObserver.Observe)
                    .WaitAsync(TimeSpan.FromSeconds(30));
            }
            snapshots.Add(updated.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Result.Stats.Decision);
            Assert.Empty(updated.Result.Stats.FallbackReasons);
            Assert.False(updated.Result.Stats.LocalReuseApplied);
            Assert.Equal(3, updated.Result.Stats.CheckedFileCount);
            Assert.Equal(1, updated.Result.Stats.SkippedFileCount);
            Assert.True(
                updated.Result.Stats.ProjectSemanticCheckEntryCount > 3,
                "project=" + updated.Result.Stats.ProjectSemanticCheckEntryCount +
                ",bundled=" + updated.Result.Stats.BundledLibrarySemanticCheckEntryCount +
                ",checked=" + updated.Result.Stats.CheckedFileCount +
                ",skipped=" + updated.Result.Stats.SkippedFileCount);
            Assert.True(updated.Result.Stats.SemanticCheckEntriesObserved);
            Assert.Equal(warmObserver.Project, updated.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.Equal(
                warmObserver.BundledLibrary,
                updated.Result.Stats.BundledLibrarySemanticCheckEntryCount);
            Assert.Equal(warmObserver.Total, updated.Result.Stats.SemanticCheckEntryCount);

            var coldObserver = new SemanticCheckEntryCounter();
            ProjectSnapshotCompilation cold;
            using (CompilationFileSystem.Use(
                       PhysicalFileSystem.Instance,
                       CancellationToken.None,
                       coldObserver.Observe))
            {
                cold = await ProjectSnapshot.CreateForDiagnosticsAsync(workspace.Root, overlay)
                    .WaitAsync(TimeSpan.FromSeconds(30));
            }
            try
            {
                Assert.Equal(coldObserver.Project, warmObserver.Project);
                Assert.Equal(coldObserver.BundledLibrary, warmObserver.BundledLibrary);
                Assert.Equal(coldObserver.Total, warmObserver.Total);
                Assert.Equal(cold.Result.LoadedLibraryFiles, updated.Result.LoadedLibraryFiles);
            }
            finally
            {
                cold.Snapshot.Dispose();
            }

            var diagnostic = Assert.Single(updated.Result.FullDiagnostics, static item => item.Code == 2345);
            Assert.EndsWith("consumer.ts", diagnostic.FilePath, StringComparison.OrdinalIgnoreCase);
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
    public async Task PinnedFullProgram_WarmColdAndCancellationRemainConsistent()
    {
        using var workspace = new TempWorkspace("pinned-full-program-cancel-parity");
        WritePinnedApiFixture(workspace);
        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = PinnedApiBreakOverlay(workspace);

            using var cancellation = new CancellationTokenSource();
            var entries = 0;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                session.UpdateForDiagnosticsAsync(
                    baseline,
                    overlay,
                    cancellation.Token,
                    checkpoint =>
                    {
                        if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint) &&
                            Interlocked.Increment(ref entries) == 1)
                        {
                            cancellation.Cancel();
                        }
                    }));
            Assert.True(entries >= 1);
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
            Assert.Empty(baseline.Result.DiagnosticsAdded);
            Assert.Empty(baseline.Result.DiagnosticsRemoved);

            using var preCanceled = new CancellationTokenSource();
            preCanceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => session.UpdateForDiagnosticsAsync(baseline, overlay, preCanceled.Token));
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

            var coldObserver = new SemanticCheckEntryCounter();
            ProjectSnapshotCompilation cold;
            using (CompilationFileSystem.Use(
                       PhysicalFileSystem.Instance,
                       CancellationToken.None,
                       coldObserver.Observe))
            {
                cold = await ProjectSnapshot.CreateForDiagnosticsAsync(workspace.Root, overlay)
                    .WaitAsync(TimeSpan.FromSeconds(30));
            }
            try
            {
                var warmObserver = new SemanticCheckEntryCounter();
                SemanticIncrementalGeneration recovered;
                using (CompilationFileSystem.Use(
                           PhysicalFileSystem.Instance,
                           CancellationToken.None,
                           warmObserver.Observe))
                {
                    recovered = await session.UpdateForDiagnosticsAsync(
                            baseline,
                            overlay,
                            CancellationToken.None,
                            warmObserver.Observe)
                        .WaitAsync(TimeSpan.FromSeconds(30));
                }
                snapshots.Add(recovered.Snapshot);

                Assert.Equal(SemanticIncrementalDecision.Incremental, recovered.Result.Stats.Decision);
                Assert.Empty(recovered.Result.Stats.FallbackReasons);
                Assert.True(recovered.Result.Stats.SemanticCheckEntriesObserved);
                Assert.Equal(coldObserver.Project, warmObserver.Project);
                Assert.Equal(coldObserver.BundledLibrary, warmObserver.BundledLibrary);
                Assert.Equal(coldObserver.Total, warmObserver.Total);
                Assert.Equal(warmObserver.Project, recovered.Result.Stats.ProjectSemanticCheckEntryCount);
                Assert.Equal(
                    warmObserver.BundledLibrary,
                    recovered.Result.Stats.BundledLibrarySemanticCheckEntryCount);
                Assert.Equal(warmObserver.Total, recovered.Result.Stats.SemanticCheckEntryCount);
                Assert.Equal(cold.Result.LoadedLibraryFiles, recovered.Result.LoadedLibraryFiles);
                await AssertColdParityAsync(workspace.Root, overlay, recovered.Result);
            }
            finally
            {
                cold.Snapshot.Dispose();
            }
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
    public async Task ExperimentalLocalReuse_ApiChangeScopeCancellationPinnedLibrariesAndShadowGuard()
    {
        using var workspace = new TempWorkspace("local-api-change-pinned-cancel");
        workspace.Write("tsconfig.json", PinnedConfig);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write(
            "node_modules/@types/node/index.d.ts",
            "/// <reference lib=\"es2020\" />\nexport {};\n");
        workspace.Write(
            "src/api.ts",
            "export function coerce(value: string): string { return value; }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { coerce } from \"./api\";\n" +
            "export const output: string = coerce(\"x\");\n");
        workspace.Write("src/isolated.ts", "export const isolated: number = 1;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var breakOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): number { return 0; }\n");

            using var cancellation = new CancellationTokenSource();
            var entries = 0;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                session.UpdateForDiagnosticsAsync(
                    baseline,
                    breakOverlay,
                    cancellation.Token,
                    checkpoint =>
                    {
                        if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint) &&
                            Interlocked.Increment(ref entries) == 1)
                        {
                            cancellation.Cancel();
                        }
                    }));
            Assert.True(entries >= 1);
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
            Assert.Empty(baseline.Result.DiagnosticsAdded);
            Assert.Empty(baseline.Result.DiagnosticsRemoved);

            using var preCanceled = new CancellationTokenSource();
            preCanceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                session.UpdateForDiagnosticsAsync(baseline, breakOverlay, preCanceled.Token));
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

            var coldObserver = new SemanticCheckEntryCounter();
            ProjectSnapshotCompilation cold;
            using (CompilationFileSystem.Use(
                       PhysicalFileSystem.Instance,
                       CancellationToken.None,
                       coldObserver.Observe))
            {
                cold = await ProjectSnapshot.CreateForDiagnosticsAsync(workspace.Root, breakOverlay)
                    .WaitAsync(TimeSpan.FromSeconds(30));
            }

            SemanticIncrementalGeneration recovered;
            try
            {
                var warmObserver = new SemanticCheckEntryCounter();
                using (CompilationFileSystem.Use(
                           PhysicalFileSystem.Instance,
                           CancellationToken.None,
                           warmObserver.Observe))
                {
                    recovered = await session.UpdateForDiagnosticsAsync(
                            baseline,
                            breakOverlay,
                            CancellationToken.None,
                            warmObserver.Observe)
                        .WaitAsync(TimeSpan.FromSeconds(30));
                }
                snapshots.Add(recovered.Snapshot);

                Assert.Equal(SemanticIncrementalDecision.Incremental, recovered.Result.Stats.Decision);
                Assert.True(recovered.Result.Stats.LocalReuseApplied);
                Assert.Empty(recovered.Result.Stats.FallbackReasons);
                Assert.Equal(2, recovered.Result.Stats.ProjectSemanticCheckEntryCount);
                Assert.Equal(warmObserver.Project, recovered.Result.Stats.ProjectSemanticCheckEntryCount);
                Assert.Equal(
                    warmObserver.BundledLibrary,
                    recovered.Result.Stats.BundledLibrarySemanticCheckEntryCount);
                Assert.Equal(warmObserver.Total, recovered.Result.Stats.SemanticCheckEntryCount);
                Assert.True(warmObserver.Total > 0);
                Assert.Equal(cold.Result.LoadedLibraryFiles, recovered.Result.LoadedLibraryFiles);
                Assert.True(FindFile(recovered.Result, "src/api.ts").WasChecked);
                Assert.True(FindFile(recovered.Result, "src/consumer.ts").WasChecked);
                Assert.True(FindFile(recovered.Result, "src/isolated.ts").WasReused);
                Assert.Contains(
                    FindFile(recovered.Result, "src/consumer.ts").Diagnostics,
                    static diagnostic => diagnostic.Code == 2322);
                await AssertColdParityAsync(workspace.Root, breakOverlay, recovered.Result);
            }
            finally
            {
                cold.Snapshot.Dispose();
            }

            var restoreOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): string { return value; }\n");
            var restored = await UpdateObservedAsync(
                session,
                recovered,
                restoreOverlay,
                totalFileCount: recovered.Snapshot.ModulePaths.Count,
                expectedChecked: ["src/api.ts", "src/consumer.ts"]);
            snapshots.Add(restored.Generation.Snapshot);
            Assert.True(restored.Generation.Result.Stats.LocalReuseApplied);
            Assert.Empty(restored.Generation.Result.Stats.FallbackReasons);
            Assert.Equal(baseline.Result.LoadedLibraryFiles, restored.Generation.Result.LoadedLibraryFiles);
            Assert.True(FindFile(restored.Generation.Result, "src/isolated.ts").WasReused);
            await AssertColdParityAsync(workspace.Root, restoreOverlay, restored.Generation.Result);

            var stableBodyOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/api.ts",
                "export function coerce(value: string): string { return value + \"\"; }\n");
            var stable = await UpdateObservedAsync(
                session,
                restored.Generation,
                stableBodyOverlay,
                totalFileCount: restored.Generation.Snapshot.ModulePaths.Count,
                expectedChecked: ["src/api.ts"]);
            snapshots.Add(stable.Generation.Snapshot);
            Assert.True(stable.Generation.Result.Stats.LocalReuseApplied);
            Assert.Empty(stable.Generation.Result.Stats.FallbackReasons);
            Assert.True(FindFile(stable.Generation.Result, "src/consumer.ts").WasReused);
            Assert.Equal(baseline.Result.LoadedLibraryFiles, stable.Generation.Result.LoadedLibraryFiles);
            await AssertColdParityAsync(workspace.Root, stableBodyOverlay, stable.Generation.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    private static void WritePinnedApiFixture(TempWorkspace workspace)
    {
        workspace.Write(
            "tsconfig.json",
            """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"]},"include":["src/**/*.ts"]}
            """);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write("node_modules/@types/node/index.d.ts", "export {};\n");
        workspace.Write("src/base.ts", "export function seed() { return \"seed\"; }\n");
        workspace.Write(
            "src/api.ts",
            "import { seed } from \"./base\";\n" +
            "export function coerce(value: string): string { void seed(); void value; return \"x\"; }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { coerce } from \"./api\";\nexport const output: string = coerce(\"x\");\n");
    }

    private static FileOverlay PinnedApiBreakOverlay(TempWorkspace workspace) =>
        FileOverlay.Create(workspace.Root)
            .WithFile("src/base.ts", "export function seed() { return \"updated\"; }\n")
            .WithFile(
                "src/api.ts",
                "import { seed } from \"./base\";\n" +
                "export function coerce(value: number): string { void seed(); void value; return \"x\"; }\n");

    private static void WriteResidualCycleFixture(TempWorkspace workspace, string config, bool includePinnedNodeProbe)
    {
        workspace.Write("tsconfig.json", config);
        if (includePinnedNodeProbe)
        {
            workspace.Write(
                "node_modules/@types/node/package.json",
                "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
            workspace.Write(
                "node_modules/@types/node/index.d.ts",
                "/// <reference path=\"ambient.d.ts\" />\n" +
                "/// <reference path=\"undici-like.d.ts\" />\n" +
                "/// <reference lib=\"es2020\" />\n" +
                "declare module \"node:probe\" {\n  export const value: number;\n}\n");
            workspace.Write("node_modules/@types/node/ambient.d.ts", "export {};\n");
            workspace.Write("node_modules/@types/node/undici-like.d.ts", "/// <reference types=\"node\" />\nexport {};\n");
        }

        workspace.Write(
            "src/core-a.ts",
            "import type { CoreB } from \"./core-b\";\nexport interface CoreA { b: CoreB; }\n");
        workspace.Write(
            "src/core-b.ts",
            "import type { CoreA } from \"./core-a\";\nexport interface CoreB { a: CoreA; }\n");
        workspace.Write(
            "src/leaf.ts",
            includePinnedNodeProbe
                ? "import { value } from \"node:probe\";\nimport type { CoreA } from \"./core-a\";\nexport const leafValue: number = value + 1;\n"
                : "import type { CoreA } from \"./core-a\";\nexport const leafValue: string = \"leaf-v1\";\n");
        workspace.Write(
            "src/other.ts",
            includePinnedNodeProbe
                ? "import type { CoreB } from \"./core-b\";\nexport const otherValues: Map<string, number> = new Map();\n"
                : "import type { CoreB } from \"./core-b\";\nexport const otherValue: string = \"other\";\n");
        workspace.Write(
            "src/producer.ts",
            "export function stableFlag(enabled: boolean): boolean { return enabled; }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { stableFlag } from \"./producer\";\n" +
            "import type { CoreA } from \"./core-a\";\n" +
            "export const consumerFlag: boolean = stableFlag(true);\n");
    }

    [Fact]
    public async Task ExperimentalLocalReuse_CycleRemainsFailClosed()
    {
        using var workspace = new TempWorkspace("local-cycle");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/a.ts",
            "import type { B } from \"./b\";\nexport interface A { b: B; }\n");
        workspace.Write(
            "src/b.ts",
            "import type { A } from \"./a\";\nexport interface B { a: A; }\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/a.ts",
                    "import type { B } from \"./b\";\nexport interface A { b: B; changed: number; }\n");
            var step = await UpdateObservedAsync(
                session,
                baseline,
                overlay,
                totalFileCount: 2,
                expectedChecked: ["src/a.ts", "src/b.ts"]);
            try
            {
                Assert.Equal(SemanticIncrementalDecision.FullRebuild, step.Generation.Result.Stats.Decision);
                Assert.Contains(
                    step.Generation.Result.Stats.PlanFallbackReasons,
                    static item => item.Reason == IncrementalFallbackReason.CycleDetected);
                Assert.Equal(2, step.ObservedCheckEntries);
                await AssertColdParityAsync(workspace.Root, overlay, step.Generation.Result);
            }
            finally
            {
                step.Generation.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task SelectiveCompilation_RealEntryTrackingFlagsOnDemandDependencyCheck()
    {
        using var workspace = new TempWorkspace("selective-on-demand");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/dep.ts",
            "export function compute(input: number) { return input + 1; }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { compute } from \"./dep\";\nexport const result: number = compute(1);\n");

        using var snapshot = await ProjectSnapshot.CreateAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var observer = new SemanticCheckEntryCounter();
        CompilationResult result;
        using (CompilationFileSystem.Use(
                   snapshot.FileSystem,
                   CancellationToken.None,
                   observer.Observe))
        {
            result = Compiler.CompileProjectSelective(
                SnapshotProjectCloner.Clone(snapshot.Project),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    workspace.PathOf("src/consumer.ts"),
                });
        }

        Assert.Equal(2, observer.Project);
        Assert.Equal(observer.Total, observer.Project + observer.BundledLibrary);
        Assert.NotNull(result.CheckedModulePaths);
        Assert.Contains(workspace.PathOf("src/consumer.ts"), result.CheckedModulePaths!);
        Assert.Contains(workspace.PathOf("src/dep.ts"), result.CheckedModulePaths!);
        Assert.Equal(2, result.CheckedModulePaths!.Count);
    }

    [Fact]
    public async Task SelectiveCompilation_DetectsDiagnosticMutationOnUnselectedDependency()
    {
        using var workspace = new TempWorkspace("selective-cross-file-diagnostic");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/dep.ts", "export const value = missingName;\n");
        workspace.Write(
            "src/consumer.ts",
            "import { value } from \"./dep\";\nexport const result: number = value;\n");

        using var snapshot = await ProjectSnapshot.CreateAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var observer = new SemanticCheckEntryCounter();
        CompilationResult result;
        using (CompilationFileSystem.Use(
                   snapshot.FileSystem,
                   CancellationToken.None,
                   observer.Observe))
        {
            result = Compiler.CompileProjectSelective(
                SnapshotProjectCloner.Clone(snapshot.Project),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    workspace.PathOf("src/consumer.ts"),
                });
        }

        Assert.Equal(1, observer.Project);
        Assert.Equal(observer.Total, observer.Project + observer.BundledLibrary);
        Assert.True(result.UnselectedModuleDiagnosticsChanged);
        Assert.NotNull(result.CheckedModulePaths);
        Assert.DoesNotContain(workspace.PathOf("src/dep.ts"), result.CheckedModulePaths!);
    }

    [Theory]
    [InlineData("export const value: number = 1;", true)]
    [InlineData("export let value: number | string = 1;", true)]
    [InlineData("export function add(input: number): number { return input + 1; }", true)]
    [InlineData("export function makeMap(str: string): (key: string) => boolean { return key => str.includes(key); }", true)]
    [InlineData("export function bad(str: string): (key: External) => boolean { return () => true; }", false)]
    [InlineData("export function badGeneric(str: string): <T>(key: T) => boolean { return () => true; }", false)]
    [InlineData("export const value = 1;", false)]
    [InlineData("export function add(input: number) { return input + 1; }", false)]
    [InlineData("export type Value = number;", false)]
    [InlineData("export interface Value { count: number; }", false)]
    [InlineData("export const value: { count: number } = { count: 1 };", false)]
    [InlineData("export default function add(): number { return 1; }", false)]
    [InlineData("export const value: number = 1; export { value };", false)]
    [InlineData("export function expandoHost(): number { return 1; } expandoHost.meta = 1;", false)]
    [InlineData("export const expandoHost: any = () => 1;", false)]
    public void StableExportSurface_AdmitsOnlySelfContainedExplicitDeclarations(string text, bool expected)
    {
        var source = SourceText.FromString(text, "inline.ts");
        var diagnostics = new DiagnosticBag();
        var syntax = Compiler.ParseSourceFileRobust(source, diagnostics);

        Assert.Equal(expected, StableExportSurface.TryBuild(source, syntax, out _));
    }

    [Fact]
    public async Task ExperimentalLocalReuse_WithBundledLibraries_ClassifiesEntriesAndFallsBackSafely()
    {
        const string TypeDirectiveConfig = """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":["node"]},"include":["src/**/*.ts"]}
            """;
        using var workspace = new TempWorkspace("local-bundled-library-guards");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", "export type ARecord = Record<string, number>;\n");
        workspace.Write("src/b.ts", "export type BRecord = Record<string, number>;\n");
        workspace.Write("src/c.ts", "export type CRecord = Record<string, number>;\n");
        workspace.Write("node_modules/@types/node/index.d.ts", "declare const nodeProbe: string;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.True(baseline.Result.Stats.SemanticCheckEntriesObserved);
            Assert.Equal(3, baseline.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.True(baseline.Result.Stats.BundledLibrarySemanticCheckEntryCount > 0);
            Assert.Equal(
                baseline.Result.Stats.SemanticCheckEntryCount,
                baseline.Result.Stats.ProjectSemanticCheckEntryCount + baseline.Result.Stats.BundledLibrarySemanticCheckEntryCount);

            var sameClosureOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export type ARecord = Record<string, string>;\n");
            var local = await session.UpdateForDiagnosticsAsync(baseline, sameClosureOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(local.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.Incremental, local.Result.Stats.Decision);
            Assert.True(local.Result.Stats.LocalReuseApplied);
            Assert.Equal(1, local.Result.Stats.CheckedFileCount);
            Assert.Equal(2, local.Result.Stats.SkippedFileCount);
            Assert.Empty(local.Result.Stats.FallbackReasons);
            Assert.True(local.Result.Stats.SemanticCheckEntriesObserved);
            Assert.Equal(1, local.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.True(local.Result.Stats.BundledLibrarySemanticCheckEntryCount > 0);
            Assert.Equal(
                local.Result.Stats.SemanticCheckEntryCount,
                local.Result.Stats.ProjectSemanticCheckEntryCount + local.Result.Stats.BundledLibrarySemanticCheckEntryCount);
            await AssertColdParityAsync(workspace.Root, sameClosureOverlay, local.Result);

            var closureOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export type ARecord = string;\n");
            var closureChanged = await session.UpdateForDiagnosticsAsync(local, closureOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(closureChanged.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, closureChanged.Result.Stats.Decision);
            Assert.False(closureChanged.Result.Stats.LocalReuseApplied);
            Assert.Equal(
                1,
                closureChanged.Result.Stats.GetFallbackCount(
                    SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged));
            Assert.Equal("loaded-library-closure-changed", closureChanged.Result.Stats.FallbackCause?.Code);
            Assert.Equal(0, closureChanged.Result.Stats.SkippedFileCount);
            Assert.Equal(3, closureChanged.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.Equal(
                closureChanged.Result.Stats.SemanticCheckEntryCount,
                closureChanged.Result.Stats.ProjectSemanticCheckEntryCount + closureChanged.Result.Stats.BundledLibrarySemanticCheckEntryCount);
            await AssertColdParityAsync(workspace.Root, closureOverlay, closureChanged.Result);

            var typeDirectiveOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("tsconfig.json", TypeDirectiveConfig);
            var typeDirective = await session.UpdateForDiagnosticsAsync(closureChanged, typeDirectiveOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(typeDirective.Snapshot);
            Assert.False(typeDirective.Eligible);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, typeDirective.Result.Stats.Decision);
            Assert.False(typeDirective.Result.Stats.LocalReuseApplied);
            Assert.Equal(
                1,
                typeDirective.Result.Stats.GetFallbackCount(
                    SemanticIncrementalFallbackReason.GraphCaptureUnsupported));
            Assert.Equal("type-directives", typeDirective.Result.Stats.FallbackCause?.Code);
            Assert.Equal(0, typeDirective.Result.Stats.SkippedFileCount);
            Assert.Equal(
                typeDirective.Result.Stats.SemanticCheckEntryCount,
                typeDirective.Result.Stats.ProjectSemanticCheckEntryCount + typeDirective.Result.Stats.BundledLibrarySemanticCheckEntryCount);
            await AssertColdParityAsync(workspace.Root, typeDirectiveOverlay, typeDirective.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    private static async Task<ObservedStep> UpdateObservedAsync(
        SemanticIncrementalSession session,
        SemanticIncrementalGeneration previous,
        FileOverlay overlay,
        int totalFileCount,
        string[] expectedChecked)
    {
        var observer = new SemanticCheckEntryCounter();
        var next = await session.UpdateForDiagnosticsAsync(
                previous,
                overlay,
                CancellationToken.None,
                observer.Observe)
            .WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(
            next.Result.Stats.SemanticCheckEntriesObserved,
            "decision=" + next.Result.Stats.Decision +
            ",fallbacks=" + string.Join(",", next.Result.Stats.FallbackReasons.Select(static item => item.Reason + ":" + item.Count)) +
            ",planFallbacks=" + string.Join(",", next.Result.Stats.PlanFallbackReasons.Select(static item => item.Reason + ":" + item.Count)) +
            ",detail=" + next.Result.Stats.FallbackDetail);
        Assert.True(
            observer.Project == next.Result.Stats.ProjectSemanticCheckEntryCount,
            "observer=" + observer.Project +
            ",stats=" + next.Result.Stats.ProjectSemanticCheckEntryCount +
            ",fallbacks=" + string.Join(",", next.Result.Stats.FallbackReasons.Select(static item => item.Reason + ":" + item.Count)) +
            ",planFallbacks=" + string.Join(",", next.Result.Stats.PlanFallbackReasons.Select(static item => item.Reason + ":" + item.Count)) +
            ",detail=" + next.Result.Stats.FallbackDetail);
        Assert.Equal(
            next.Result.Stats.SemanticCheckEntryCount,
            next.Result.Stats.ProjectSemanticCheckEntryCount + next.Result.Stats.BundledLibrarySemanticCheckEntryCount);
        Assert.Equal(observer.Total, next.Result.Stats.SemanticCheckEntryCount);
        Assert.Equal(observer.BundledLibrary, next.Result.Stats.BundledLibrarySemanticCheckEntryCount);
        Assert.Equal(expectedChecked.Length, next.Result.Stats.ProjectSemanticCheckEntryCount);
        Assert.Equal(expectedChecked.Length, next.Result.Stats.CheckedFileCount);
        Assert.Equal(totalFileCount - expectedChecked.Length, next.Result.Stats.SkippedFileCount);
        var checkedFiles = next.Result.Files.Where(static file => file.WasChecked).ToArray();
        Assert.Equal(expectedChecked.Length, checkedFiles.Length);
        foreach (var relativePath in expectedChecked)
        {
            var suffix = relativePath.Replace('/', Path.DirectorySeparatorChar);
            Assert.Contains(checkedFiles, file =>
                file.FilePath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var file in next.Result.Files)
        {
            Assert.NotEqual(file.WasChecked, file.WasReused);
            if (!file.WasChecked)
            {
                Assert.True(file.WasReused);
            }
        }

        return new ObservedStep(next, observer.Project);
    }

    private static async Task AssertColdParityAsync(
        string projectRoot,
        FileOverlay? overlay,
        SemanticIncrementalCompilationResult warmResult)
    {
        using var coldSnapshot = await ProjectSnapshot.CreateAsync(projectRoot, overlay)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var coldResult = await coldSnapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        var report = IncrementalReuseAcceptance.Compare(
            warmResult.CreateDiagnosticSnapshot(),
            IncrementalDiagnosticSnapshot.FromCompilation(coldResult));
        Assert.True(
            report.Accepted,
            string.Join("; ", report.Differences.Select(static difference =>
                difference.Kind + ":" + difference.Path + ":" + difference.Detail)));
    }

    private static SemanticIncrementalFileResult FindFile(
        SemanticIncrementalCompilationResult result,
        string relativePath)
    {
        var suffix = relativePath.Replace('/', Path.DirectorySeparatorChar);
        return Assert.Single(result.Files, file =>
            file.FilePath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    private sealed record ObservedStep(
        SemanticIncrementalGeneration Generation,
        int ObservedCheckEntries);

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-semantic-local-reuse",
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
