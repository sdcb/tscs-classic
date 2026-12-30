using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Semantic;
using TypeScriptCS.Session;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;
using Xunit.Abstractions;

namespace TypeScriptCS.Tests;

public sealed class SemanticIncrementalSessionTests(ITestOutputHelper output)
{
    private const string Config = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
        """;

    [Fact]
    public async Task Update_IndependentComponentEdit_SkipsClosedUnchangedComponentsAndMatchesCold()
    {
        using var workspace = new TempWorkspace("independent");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a/leaf.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/a/entry.ts",
            "import { value } from \"./leaf\";\nexport const result: number = value;\n");
        workspace.Write("src/isolated/one.ts", "export const one: number = 1;\n");
        workspace.Write("src/isolated/two.ts", "export const two: string = \"two\";\n");

        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Equal(SemanticIncrementalDecision.Baseline, baseline.Result.Stats.Decision);
            Assert.Equal(4, baseline.Result.Stats.CheckedFileCount);
            Assert.Equal(0, baseline.Result.Stats.SkippedFileCount);
            Assert.True(baseline.Result.Stats.SemanticCheckEntriesObserved);
            Assert.Equal(4, baseline.Result.Stats.SemanticCheckEntryCount);

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/a/leaf.ts", "export const value: string = \"bad\";\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay).WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.True(updated.Eligible);
                Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Result.Stats.Decision);
                Assert.Equal(4, updated.Result.Stats.ParsedFileCount);
                Assert.Equal(2, updated.Result.Stats.CheckedFileCount);
                Assert.Equal(2, updated.Result.Stats.SkippedFileCount);
                Assert.True(updated.Result.Stats.SemanticCheckEntriesObserved);
                Assert.Equal(2, updated.Result.Stats.SemanticCheckEntryCount);
                Assert.Equal(1, updated.Result.Stats.ActiveComponentCount);
                Assert.Equal(2, updated.Result.Stats.SkippedComponentCount);
                Assert.Empty(updated.Result.Stats.PlanFallbackReasons);
                Assert.Empty(updated.Result.Stats.FallbackReasons);
                Assert.Equal(
                    [workspace.PathOf("src/a/entry.ts"), workspace.PathOf("src/a/leaf.ts")],
                    updated.Result.Files.Where(static file => file.WasChecked).Select(static file => file.FilePath));
                Assert.Equal(
                    [workspace.PathOf("src/isolated/one.ts"), workspace.PathOf("src/isolated/two.ts")],
                    updated.Result.Files.Where(static file => file.WasReused).Select(static file => file.FilePath));
                Assert.Contains(updated.Result.DiagnosticsAdded, static diagnostic => diagnostic.Code == 2322);
                Assert.Empty(updated.Result.DiagnosticsRemoved);
                Assert.Same(
                    FindFile(baseline.Result, "src/isolated/one.ts").Syntax,
                    FindFile(updated.Result, "src/isolated/one.ts").Syntax);
                Assert.NotSame(
                    FindFile(baseline.Result, "src/a/leaf.ts").Syntax,
                    FindFile(updated.Result, "src/a/leaf.ts").Syntax);
                await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
                Assert.Equal(4, baseline.Result.Files.Count);
                Assert.Empty(baseline.Result.DiagnosticsAdded);
                Assert.Empty(baseline.Result.DiagnosticsRemoved);
                Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
            }
            finally
            {
                updated.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task Update_NoChanges_SkipsEveryCheckAndPreservesDiagnostics()
    {
        using var workspace = new TempWorkspace("no-changes");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/b.ts", "export const b: number = 2;\n");
        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            var updated = await session.UpdateForDiagnosticsAsync(baseline).WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.Equal(SemanticIncrementalDecision.NoChanges, updated.Result.Stats.Decision);
                Assert.Equal(0, updated.Result.Stats.CheckedFileCount);
                Assert.Equal(2, updated.Result.Stats.SkippedFileCount);
                Assert.Equal(0, updated.Result.Stats.SemanticCheckEntryCount);
                Assert.Empty(updated.Result.DiagnosticsAdded);
                Assert.Empty(updated.Result.DiagnosticsRemoved);
                Assert.All(updated.Result.Files, static file =>
                {
                    Assert.False(file.WasChecked);
                    Assert.True(file.WasReused);
                });
                await AssertColdParityAsync(workspace.Root, null, updated.Result);
            }
            finally
            {
                updated.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task Update_CycleComponentIsRebuiltWhileIndependentAcyclicComponentIsSkipped()
    {
        using var workspace = new TempWorkspace("cycle-safe-component");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/cycle/a.ts", "import type { B } from \"./b\";\nexport interface A { b: B; }\n");
        workspace.Write("src/cycle/b.ts", "import type { A } from \"./a\";\nexport interface B { a: A; }\n");
        workspace.Write("src/changed.ts", "export const changed: number = 1;\n");
        workspace.Write("src/untouched.ts", "export const untouched: number = 2;\n");
        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/changed.ts", "export const changed: number = 3;\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay).WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Result.Stats.Decision);
                Assert.Equal(3, updated.Result.Stats.CheckedFileCount);
                Assert.Equal(1, updated.Result.Stats.SkippedFileCount);
                Assert.Equal(3, updated.Result.Stats.SemanticCheckEntryCount);
                Assert.Equal(1, updated.Result.Stats.CyclicActiveComponentCount);
                Assert.Equal(2, updated.Result.Stats.ActiveComponentCount);
                Assert.Equal(1, updated.Result.Stats.SkippedComponentCount);
                Assert.Contains(
                    updated.Result.Stats.PlanFallbackReasons,
                    static item => item.Reason == IncrementalFallbackReason.CycleDetected && item.Count >= 1);
                Assert.True(FindFile(updated.Result, "src/untouched.ts").WasReused);
                Assert.False(FindFile(updated.Result, "src/untouched.ts").WasChecked);
                await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
            }
            finally
            {
                updated.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task ObservedSequence_RecordsProcessedSkippedFilesAndDiagnosticDeltasThroughRecovery()
    {
        using var workspace = new TempWorkspace("sequence");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/feature/leaf.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/feature/entry.ts",
            "import { value } from \"./leaf\";\nexport const result: number = value;\n");
        workspace.Write("src/standalone/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/standalone/b.ts", "export const b: number = 2;\n");
        using var session = new SemanticIncrementalSession();

        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var current = baseline;
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        var log = new List<object>
        {
            ObserveStep(baseline.Result),
        };
        try
        {
            var edits = new (string Label, FileOverlay Overlay)[]
            {
                (
                    "leaf-body-edit",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/feature/leaf.ts", "export const value: number = 2;\n")),
                (
                    "leaf-type-break",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/feature/leaf.ts", "export const value: string = \"bad\";\n")),
                (
                    "leaf-type-recovery",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/feature/leaf.ts", "export const value: number = 3;\n")),
                (
                    "parse-error",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/feature/leaf.ts", "export const value: number = 3;\n")
                        .WithFile("src/standalone/a.ts", "export const a: number = ;\n")),
                (
                    "parse-recovery",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/feature/leaf.ts", "export const value: number = 3;\n")
                        .WithFile("src/standalone/a.ts", "export const a: number = 4;\n")),
                (
                    "incremental-after-recovery",
                    FileOverlay.Create(workspace.Root)
                        .WithFile("src/feature/leaf.ts", "export const value: number = 5;\n")
                        .WithFile("src/standalone/a.ts", "export const a: number = 4;\n")),
            };

            for (var index = 0; index < edits.Length; index++)
            {
                var next = await session.UpdateForDiagnosticsAsync(current, edits[index].Overlay)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                snapshots.Add(next.Snapshot);
                log.Add(ObserveStep(next.Result, edits[index].Label));
                await AssertColdParityAsync(workspace.Root, edits[index].Overlay, next.Result);
                current = next;
            }

            Assert.Equal(SemanticIncrementalDecision.Incremental, current.Result.Stats.Decision);
            Assert.Equal(2, current.Result.Stats.CheckedFileCount);
            Assert.Equal(2, current.Result.Stats.SkippedFileCount);
            Assert.Equal(2, current.Result.Stats.SemanticCheckEntryCount);
            output.WriteLine(JsonSerializer.Serialize(log));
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
    public async Task ConfigAndFileSetChanges_FailClosedThenRemainRecoverable()
    {
        using var workspace = new TempWorkspace("config-fileset");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/b.ts", "export const b: number = 2;\n");
        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var current = baseline;
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            var configOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("tsconfig.json", Config.Replace("\"strict\":true", "\"strict\":false", StringComparison.Ordinal));
            current = await session.UpdateForDiagnosticsAsync(current, configOverlay).WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, current.Result.Stats.Decision);
            Assert.Equal(2, current.Result.Stats.CheckedFileCount);
            Assert.Equal(0, current.Result.Stats.SkippedFileCount);
            Assert.Equal(1, current.Result.Stats.GetFallbackCount(SemanticIncrementalFallbackReason.PlannerFullRebuild));
            await AssertColdParityAsync(workspace.Root, configOverlay, current.Result);

            var createdOverlay = configOverlay
                .WithFile("src/created.ts", "export const created: number = 3;\n");
            current = await session.UpdateForDiagnosticsAsync(current, createdOverlay).WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, current.Result.Stats.Decision);
            Assert.Equal(3, current.Result.Stats.CheckedFileCount);
            Assert.Equal(1, current.Result.Stats.GetFallbackCount(SemanticIncrementalFallbackReason.PlannerFullRebuild));
            await AssertColdParityAsync(workspace.Root, createdOverlay, current.Result);

            var deletedOverlay = configOverlay.WithDelete("src/created.ts");
            current = await session.UpdateForDiagnosticsAsync(current, deletedOverlay).WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, current.Result.Stats.Decision);
            Assert.Equal(2, current.Result.Stats.CheckedFileCount);
            await AssertColdParityAsync(workspace.Root, deletedOverlay, current.Result);

            var incrementalOverlay = configOverlay
                .WithFile("src/a.ts", "export const a: number = 9;\n");
            current = await session.UpdateForDiagnosticsAsync(current, incrementalOverlay).WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.Incremental, current.Result.Stats.Decision);
            Assert.Equal(1, current.Result.Stats.CheckedFileCount);
            Assert.Equal(1, current.Result.Stats.SkippedFileCount);
            await AssertColdParityAsync(workspace.Root, incrementalOverlay, current.Result);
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
    public async Task CancellationAndFailureRecoverWithoutCorruptingPreviousGeneration()
    {
        using var workspace = new TempWorkspace("cancel");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/b.ts", "export const b: number = 2;\n");
        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export const a: number = 3;\n");
            using var cancellation = new CancellationTokenSource();
            var entries = 0;
            Assert.ThrowsAny<OperationCanceledException>(() => session.UpdateForDiagnostics(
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
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
            Assert.Empty(baseline.Result.DiagnosticsAdded);
            Assert.Empty(baseline.Result.DiagnosticsRemoved);

            using var preCanceled = new CancellationTokenSource();
            preCanceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => session.UpdateForDiagnosticsAsync(baseline, overlay, preCanceled.Token));
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

            Assert.Throws<InvalidOperationException>(() => session.UpdateForDiagnostics(
                baseline,
                overlay,
                cancellationToken: default,
                checkpointObserver: checkpoint =>
                {
                    if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint))
                    {
                        throw new InvalidOperationException("synthetic observer failure");
                    }
                }));
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

            var recovered = await session.UpdateForDiagnosticsAsync(baseline, overlay).WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.Equal(SemanticIncrementalDecision.Incremental, recovered.Result.Stats.Decision);
                Assert.Equal(1, recovered.Result.Stats.CheckedFileCount);
                Assert.Equal(1, recovered.Result.Stats.SkippedFileCount);
                Assert.Equal(1, recovered.Result.Stats.SemanticCheckEntryCount);
                await AssertColdParityAsync(workspace.Root, overlay, recovered.Result);
            }
            finally
            {
                recovered.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task Dispose_ReleasesCacheRejectsFurtherUseAndKeepsOldSnapshotUsable()
    {
        using var workspace = new TempWorkspace("dispose");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/b.ts", "export const b: number = 2;\n");
        var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export const a: number = 3;\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay).WaitAsync(TimeSpan.FromSeconds(30));
            updated.Snapshot.Dispose();
            Assert.True(session.CacheEntryCount > 0);

            session.Dispose();
            session.Dispose();
            Assert.True(session.IsDisposed);
            Assert.Equal(0, session.CacheEntryCount);
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
            Assert.Throws<ObjectDisposedException>(() => session.UpdateForDiagnostics(baseline));
            await Assert.ThrowsAsync<ObjectDisposedException>(
                () => session.CreateForDiagnosticsAsync(workspace.Root));

            Assert.False(baseline.Snapshot.IsDisposed);
            var oldCold = await baseline.Snapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
            var report = IncrementalReuseAcceptance.Compare(
                baseline.Result.CreateDiagnosticSnapshot(),
                IncrementalDiagnosticSnapshot.FromCompilation(oldCold));
            Assert.True(report.Accepted);
            Assert.NotEmpty(baseline.Result.Files);
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task ForeignSessionGeneration_IsRejected()
    {
        using var workspace = new TempWorkspace("foreign");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        using var first = new SemanticIncrementalSession();
        using var second = new SemanticIncrementalSession();
        var baseline = await first.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.Throws<ArgumentException>(() => second.UpdateForDiagnostics(baseline));
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task LoadedLibraryClosureDifference_FailsClosedToFullRebuild()
    {
        using var workspace = new TempWorkspace("library-closure");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write(
            "src/library-user.ts",
            "export const map: Map<string, number> = new Map();\n");
        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.NotEmpty(baseline.Result.LoadedLibraryFiles);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export const a: number = 2;\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.Equal(SemanticIncrementalDecision.FullRebuild, updated.Result.Stats.Decision);
                Assert.Equal(2, updated.Result.Stats.CheckedFileCount);
                Assert.Equal(0, updated.Result.Stats.SkippedFileCount);
                Assert.Equal(
                    1,
                    updated.Result.Stats.GetFallbackCount(
                        SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged));
                await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
            }
            finally
            {
                updated.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task GlobalSurfaceProject_IsIneligibleAndAlwaysFullRebuilds()
    {
        using var workspace = new TempWorkspace("global-ineligible");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/global.ts",
            "export {};\ndeclare global { interface Window { incrementalProbe: string; } }\n");
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.False(baseline.Eligible);
            Assert.Contains("global", baseline.EligibilityDetail, StringComparison.Ordinal);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export const a: number = 2;\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.False(updated.Eligible);
                Assert.Equal(SemanticIncrementalDecision.FullRebuild, updated.Result.Stats.Decision);
                Assert.Equal(2, updated.Result.Stats.CheckedFileCount);
                Assert.Equal(0, updated.Result.Stats.SkippedFileCount);
                Assert.True(updated.Result.Stats.SemanticCheckEntriesObserved);
                Assert.Equal(2, updated.Result.Stats.SemanticCheckEntryCount);
                Assert.Equal(
                    1,
                    updated.Result.Stats.GetFallbackCount(SemanticIncrementalFallbackReason.SessionIneligible));
                Assert.Equal("global-scope-module", updated.Result.Stats.FallbackCause?.Code);
                Assert.EndsWith("global.ts", updated.Result.Stats.FallbackCause?.Subject, StringComparison.OrdinalIgnoreCase);
                await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
            }
            finally
            {
                updated.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public void StandaloneChecker_DefaultCheckpointRemainsProjectUnclassified()
    {
        var diagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(
            SourceText.FromString("export const value: number = 1;\n", "probe.ts"),
            diagnostics);
        var observer = new SemanticCheckEntryCounter();
        using (CompilationFileSystem.Use(PhysicalFileSystem.Instance, CancellationToken.None, observer.Observe))
        {
            _ = new Checker(syntax, diagnostics).Check();
        }

        Assert.True(observer.Project >= 1);
        Assert.Equal(0, observer.BundledLibrary);
        Assert.Equal(observer.Project, observer.Total);
    }

    [Theory]
    [InlineData(true, 1, 1, 1, 2, true)]
    [InlineData(true, 1, 2, 1, 3, false)]
    [InlineData(true, 1, 0, 1, 1, false)]
    [InlineData(true, 1, 1, 1, 3, false)]
    [InlineData(false, 1, 1, 1, 2, false)]
    public void CheckpointGuard_RejectsUnclassifiedOrUnaccountedEntries(
        bool exactActiveFileSet,
        int activePathCount,
        int projectCheckEntryCount,
        int bundledLibraryCheckEntryCount,
        int totalCheckEntryCount,
        bool expected)
    {
        Assert.Equal(
            expected,
            SemanticIncrementalCheckpointGuard.IsExactShape(
                exactActiveFileSet,
                activePathCount,
                projectCheckEntryCount,
                bundledLibraryCheckEntryCount,
                totalCheckEntryCount));
    }

    [Fact]
    public async Task BundledLibraryEntries_AreClassifiedWithoutWeakeningActiveShapeGuard()
    {
        using var workspace = new TempWorkspace("bundled-library-origin");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", "export type ARecord = Record<string, number>;\n");
        workspace.Write("src/b.ts", "export type BRecord = Record<string, number>;\n");
        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.True(baseline.Result.Stats.SemanticCheckEntriesObserved);
            Assert.Equal(2, baseline.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.True(baseline.Result.Stats.BundledLibrarySemanticCheckEntryCount > 0);
            Assert.Equal(
                baseline.Result.Stats.SemanticCheckEntryCount,
                baseline.Result.Stats.ProjectSemanticCheckEntryCount + baseline.Result.Stats.BundledLibrarySemanticCheckEntryCount);

            var editARecord = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export type ARecord = Record<string, string>;\n");
            var incremental = await session.UpdateForDiagnosticsAsync(baseline, editARecord)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(incremental.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.Incremental, incremental.Result.Stats.Decision);
            Assert.Equal(1, incremental.Result.Stats.CheckedFileCount);
            Assert.Equal(1, incremental.Result.Stats.SkippedFileCount);
            Assert.Empty(incremental.Result.Stats.FallbackReasons);
            Assert.Equal(1, incremental.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.True(incremental.Result.Stats.BundledLibrarySemanticCheckEntryCount > 0);
            Assert.Equal(
                incremental.Result.Stats.SemanticCheckEntryCount,
                incremental.Result.Stats.ProjectSemanticCheckEntryCount + incremental.Result.Stats.BundledLibrarySemanticCheckEntryCount);
            Assert.True(FindFile(incremental.Result, "src/b.ts").WasReused);
            await AssertColdParityAsync(workspace.Root, editARecord, incremental.Result);

            var removeBRecord = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export type ARecord = Record<string, string>;\n")
                .WithFile("src/b.ts", "export type BRecord = string;\n");
            var closureChanged = await session.UpdateForDiagnosticsAsync(incremental, removeBRecord)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(closureChanged.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, closureChanged.Result.Stats.Decision);
            Assert.Equal(
                1,
                closureChanged.Result.Stats.GetFallbackCount(
                    SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged));
            Assert.Equal(0, closureChanged.Result.Stats.SkippedFileCount);
            Assert.Equal(2, closureChanged.Result.Stats.ProjectSemanticCheckEntryCount);
            await AssertColdParityAsync(workspace.Root, removeBRecord, closureChanged.Result);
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
    public async Task DeclarationFallback_RecordsGraphCauseAndTrueCheckerEntriesThroughRecovery()
    {
        using var workspace = new TempWorkspace("declaration-fallback-cause");
        workspace.Write(
            "tsconfig.json",
            """{"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[],"skipLibCheck":true},"include":["src/**/*.ts"]}""");
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/b.ts", "export const b: number = 2;\n");
        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.True(baseline.Result.Stats.SemanticCheckEntriesObserved);
            Assert.Equal(2, baseline.Result.Stats.SemanticCheckEntryCount);
            Assert.Equal(2, baseline.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.Equal(0, baseline.Result.Stats.BundledLibrarySemanticCheckEntryCount);

            var addDeclaration = FileOverlay.Create(workspace.Root)
                .WithFile("src/vendor.d.ts", "export declare const vendorProbe: number;\n");
            var ineligible = await session.UpdateForDiagnosticsAsync(baseline, addDeclaration)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.False(ineligible.Eligible);
                Assert.Equal(SemanticIncrementalDecision.FullRebuild, ineligible.Result.Stats.Decision);
                Assert.Equal(
                    1,
                    ineligible.Result.Stats.GetFallbackCount(SemanticIncrementalFallbackReason.GraphCaptureUnsupported));
                Assert.Equal("explicit-declaration-files", ineligible.Result.Stats.FallbackCause?.Code);
                Assert.True(ineligible.Result.Stats.SemanticCheckEntriesObserved);
                Assert.Equal(3, ineligible.Result.Stats.CheckedFileCount);
                Assert.Equal(2, ineligible.Result.Stats.SemanticCheckEntryCount);
                Assert.Equal(2, ineligible.Result.Stats.ProjectSemanticCheckEntryCount);
                Assert.Equal(0, ineligible.Result.Stats.BundledLibrarySemanticCheckEntryCount);
                await AssertColdParityAsync(workspace.Root, addDeclaration, ineligible.Result);
            }
            finally
            {
                snapshots.Add(ineligible.Snapshot);
            }

            var removeDeclaration = FileOverlay.Create(workspace.Root).WithDelete("src/vendor.d.ts");
            var recovered = await session.UpdateForDiagnosticsAsync(ineligible, removeDeclaration)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.True(recovered.Eligible, recovered.EligibilityDetail);
                Assert.Equal(SemanticIncrementalDecision.FullRebuild, recovered.Result.Stats.Decision);
                Assert.Equal(
                    1,
                    recovered.Result.Stats.GetFallbackCount(SemanticIncrementalFallbackReason.SessionIneligible));
                Assert.Equal("explicit-declaration-files", recovered.Result.Stats.FallbackCause?.Code);
                Assert.True(recovered.Result.Stats.SemanticCheckEntriesObserved);
                Assert.Equal(2, recovered.Result.Stats.SemanticCheckEntryCount);
                Assert.Equal(2, recovered.Result.Stats.ProjectSemanticCheckEntryCount);
                Assert.Equal(0, recovered.Result.Stats.BundledLibrarySemanticCheckEntryCount);
                await AssertColdParityAsync(workspace.Root, removeDeclaration, recovered.Result);
            }
            finally
            {
                snapshots.Add(recovered.Snapshot);
            }

            var edit = FileOverlay.Create(workspace.Root)
                .WithDelete("src/vendor.d.ts")
                .WithFile("src/a.ts", "export const a: number = 3;\n");
            var incremental = await session.UpdateForDiagnosticsAsync(recovered, edit)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.Equal(SemanticIncrementalDecision.Incremental, incremental.Result.Stats.Decision);
                Assert.True(incremental.Result.Stats.SemanticCheckEntriesObserved);
                Assert.Equal(1, incremental.Result.Stats.SemanticCheckEntryCount);
                Assert.Equal(1, incremental.Result.Stats.ProjectSemanticCheckEntryCount);
                Assert.Equal(0, incremental.Result.Stats.BundledLibrarySemanticCheckEntryCount);
                Assert.Equal(1, incremental.Result.Stats.SkippedFileCount);
                Assert.Null(incremental.Result.Stats.FallbackCause);
                await AssertColdParityAsync(workspace.Root, edit, incremental.Result);
            }
            finally
            {
                snapshots.Add(incremental.Snapshot);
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
    public async Task DependencyOutsideInclude_RemainsInActiveWeakComponentAndIsRecomputed()
    {
        using var workspace = new TempWorkspace("dependency-outside-include");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("shared/dep.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/main.ts",
            "import { value } from \"../shared/dep\";\nexport const total: number = value;\n");
        workspace.Write("src/isolated.ts", "export const isolated: number = 1;\n");
        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Equal(3, baseline.Result.Stats.ModuleCount);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/main.ts", "import { value } from \"../shared/dep\";\nexport const total: number = value + 1;\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Result.Stats.Decision);
                Assert.Equal(2, updated.Result.Stats.CheckedFileCount);
                Assert.Equal(1, updated.Result.Stats.SkippedFileCount);
                Assert.Equal(2, updated.Result.Stats.SemanticCheckEntryCount);
                Assert.True(FindFile(updated.Result, "src/isolated.ts").WasReused);
                await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
            }
            finally
            {
                updated.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    [Fact]
    public async Task DiskRefresh_ReadsChangedCreatedAndDeletedInputsAndMatchesColdEachGeneration()
    {
        using var workspace = new TempWorkspace("disk-refresh");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a/leaf.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/a/entry.ts",
            "import { value } from \"./leaf\";\nexport const result: number = value;\n");
        workspace.Write("src/isolated/one.ts", "export const one: number = 1;\n");
        workspace.Write("src/isolated/two.ts", "export const two: string = \"two\";\n");

        using var session = new SemanticIncrementalSession();
        var current = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { current.Snapshot };
        try
        {
            workspace.Write("src/a/leaf.ts", "export const value: string = \"changed on disk\";\n");
            current = await session.UpdateForDiagnosticsAsync(current, refreshFromDisk: true)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.Incremental, current.Result.Stats.Decision);
            Assert.Equal(2, current.Result.Stats.CheckedFileCount);
            Assert.Equal(2, current.Result.Stats.SkippedFileCount);
            Assert.Equal(2, current.Result.Stats.SemanticCheckEntryCount);
            Assert.True(FindFile(current.Result, "src/isolated/one.ts").WasReused);
            await AssertColdParityAsync(workspace.Root, overlay: null, current.Result);

            workspace.Write("src/isolated/one.ts", "export const one: number = \"bad\";\n");
            current = await session.UpdateForDiagnosticsAsync(current, refreshFromDisk: true)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.Incremental, current.Result.Stats.Decision);
            Assert.Equal(1, current.Result.Stats.CheckedFileCount);
            Assert.Equal(3, current.Result.Stats.SkippedFileCount);
            Assert.Equal(1, current.Result.Stats.SemanticCheckEntryCount);
            await AssertColdParityAsync(workspace.Root, overlay: null, current.Result);

            var createdPath = workspace.PathOf("src/created.ts");
            workspace.Write("src/created.ts", "export const created: number = 3;\n");
            current = await session.UpdateForDiagnosticsAsync(current, refreshFromDisk: true)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, current.Result.Stats.Decision);
            Assert.Equal(5, current.Result.Stats.CheckedFileCount);
            Assert.Equal(0, current.Result.Stats.SkippedFileCount);
            Assert.Equal(
                1,
                current.Result.Stats.GetFallbackCount(SemanticIncrementalFallbackReason.PlannerFullRebuild));
            Assert.Contains(current.Result.Files, file => file.FilePath.EndsWith("created.ts", StringComparison.OrdinalIgnoreCase));
            await AssertColdParityAsync(workspace.Root, overlay: null, current.Result);

            File.Delete(createdPath);
            current = await session.UpdateForDiagnosticsAsync(current, refreshFromDisk: true)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, current.Result.Stats.Decision);
            Assert.Equal(4, current.Result.Stats.CheckedFileCount);
            Assert.DoesNotContain(current.Result.Files, file => file.FilePath.EndsWith("created.ts", StringComparison.OrdinalIgnoreCase));
            await AssertColdParityAsync(workspace.Root, overlay: null, current.Result);

            workspace.Write("src/a/leaf.ts", "export const value: number = 4;\n");
            current = await session.UpdateForDiagnosticsAsync(current, refreshFromDisk: true)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(current.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.Incremental, current.Result.Stats.Decision);
            Assert.Equal(2, current.Result.Stats.CheckedFileCount);
            Assert.Equal(2, current.Result.Stats.SkippedFileCount);
            Assert.Equal(2, current.Result.Stats.SemanticCheckEntryCount);
            await AssertColdParityAsync(workspace.Root, overlay: null, current.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    private static object ObserveStep(SemanticIncrementalCompilationResult result, string? label = null) => new
    {
        Label = label,
        Generation = result.Stats.ToGeneration,
        Decision = result.Stats.Decision.ToString(),
        Parsed = result.Stats.ParsedFileCount,
        Checked = result.Stats.CheckedFileCount,
        Skipped = result.Stats.SkippedFileCount,
        CheckEntries = result.Stats.SemanticCheckEntryCount,
        ProjectCheckEntries = result.Stats.ProjectSemanticCheckEntryCount,
        BundledLibraryCheckEntries = result.Stats.BundledLibrarySemanticCheckEntryCount,
        Added = result.DiagnosticsAdded.Select(DescribeDiagnostic).ToArray(),
        Removed = result.DiagnosticsRemoved.Select(DescribeDiagnostic).ToArray(),
        Fallbacks = result.Stats.FallbackReasons.Select(static item => item.Reason + ":" + item.Count).ToArray(),
        PlanFallbacks = result.Stats.PlanFallbackReasons.Select(static item => item.Reason + ":" + item.Count).ToArray(),
    };

    private static string DescribeDiagnostic(Diagnostic diagnostic) => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"TS{diagnostic.Code}:{Path.GetFileName(diagnostic.FilePath)}:{diagnostic.Span.Start}:{diagnostic.Message}");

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

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-semantic-incremental-session",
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
