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
        Assert.Equal(observer.Project, next.Result.Stats.ProjectSemanticCheckEntryCount);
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
