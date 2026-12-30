using System.Collections.Concurrent;
using System.Reflection;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Lsp;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

[Collection("SerializedStress")]
public sealed class HostSyntaxReuseTests
{
    private const string ConfigNoEmit = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
        """;

    private const string TypesV1 = "export interface Box { value: string; }\n";

    private const string TypesV2 = "export interface Box { value: number; }\n";

    private const string ProtectedClasses = """
        export class Base { protected value: string = ""; }
        export class Mid extends Base {}
        export class Leaf extends Mid {
          read(other: Leaf): string { return other.value; }
        }
        """;

    private const string LspMain = """
        import { Box } from "./types";
        import { Leaf } from "./classes";
        import { extra } from "./extra";
        export const box: Box = { value: "ok" };
        export const leaf = new Leaf();
        export const tag = extra;
        """;

    private static readonly Assembly WatchAssembly =
        Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "TypeScriptCS.Watch.Core.dll"));

    private static readonly Type WatchProgramType =
        WatchAssembly.GetType("TypeScriptCS.Watch.Program", throwOnError: true)!;

    [Fact]
    public async Task LspProjectSession_ReusesSyntaxAcrossDiagnosticsUpdatesAndKeepsOldSnapshotStable()
    {
        using var workspace = new TempWorkspace("host-lsp-reuse");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/types.ts", TypesV1);
        workspace.Write("src/classes.ts", ProtectedClasses);
        workspace.Write("src/extra.ts", "export const extra = 1;\n");
        workspace.Write("src/main.ts", LspMain);

        var observer = new SessionObserver(pinSequence: 1);
        using var compileGate = new SemaphoreSlim(1, 1);
        var session = new ProjectSession(
            Path.Combine(workspace.Root, "tsconfig.json"),
            compileGate,
            observer.OnCompiled,
            observer.OnFailed,
            static _ => { });
        try
        {
            var firstWaiter = observer.Expect(1);
            session.RequestCompile(
                FileOverlay.Empty,
                forceCreate: true,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var first = await firstWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(first.Error);
            Assert.NotNull(first.Result);
            Assert.True(first.CacheScopeWasCleared, "LSP compilation returned with an active syntax cache scope.");
            Assert.DoesNotContain(first.Result.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

            var initialStats = session.SyntaxReuseStats;
            Assert.Equal(4, initialStats.Misses);
            Assert.Equal(4, initialStats.EntryCount);
            var firstMain = FindFile(first.Result, "main.ts");
            var firstClasses = FindFile(first.Result, "classes.ts");
            var firstTypes = FindFile(first.Result, "types.ts");

            var overlay = FileOverlay.Create(workspace.Root).WithFile("src/types.ts", TypesV2);
            var secondWaiter = observer.Expect(2);
            session.RequestCompile(
                overlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var second = await secondWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(second.Error);
            Assert.NotNull(second.Result);
            Assert.Equal(2, second.Sequence);
            Assert.True(second.CacheScopeWasCleared, "LSP update returned with an active syntax cache scope.");

            Assert.Same(firstMain.Syntax, FindFile(second.Result, "main.ts").Syntax);
            Assert.Same(firstClasses.Syntax, FindFile(second.Result, "classes.ts").Syntax);
            Assert.NotSame(firstTypes.Syntax, FindFile(second.Result, "types.ts").Syntax);
            Assert.Contains(
                second.Result.Diagnostics,
                static diagnostic => diagnostic.Code == 2322 && diagnostic.FilePath.EndsWith("main.ts", StringComparison.Ordinal));
            Assert.DoesNotContain(
                second.Result.Diagnostics,
                static diagnostic => diagnostic.Code == 2445);

            using (var cold = ProjectSnapshot.Create(workspace.Root, overlay))
            {
                var coldResult = await cold.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
                AssertDiagnosticParity(coldResult, second.Result, "LSP update versus cold full compile");
            }

            var updatedStats = session.SyntaxReuseStats;
            Assert.Equal(initialStats.Misses + 1, updatedStats.Misses);
            Assert.Equal(4, updatedStats.EntryCount);
            Assert.True(
                updatedStats.Hits >= initialStats.Hits + 3,
                $"Expected LSP update to reuse three unchanged files; stats={updatedStats}.");

            var retainedLease = observer.RetainedLease;
            Assert.NotNull(retainedLease);
            var oldAgain = await retainedLease.Snapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
            AssertDiagnosticParity(first.Result, oldAgain, "pinned LSP snapshot after a newer generation");
            Assert.DoesNotContain(oldAgain.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            GC.KeepAlive(second.Result);
        }
        finally
        {
            observer.ReleaseRetainedLease();
            session.Stop();
            try
            {
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (TimeoutException)
            {
            }
        }

        Assert.Equal(0, session.SyntaxReuseStats.EntryCount);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
    }

    [Fact]
    public async Task LspProjectSession_CancellationOomAndDisposeRestoreCacheBoundaries()
    {
        using var workspace = new TempWorkspace("host-lsp-boundaries");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write(
            "src/main.ts",
            "import { a } from \"./a\";\nexport const total: number = a + 1;\n");

        var checkpoints = new CheckpointController();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var firstRelease = new ManualResetEventSlim(false);
        var stopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stopRelease = new ManualResetEventSlim(false);
        using var checkpointScope = CompilationFileSystem.Use(
            PhysicalFileSystem.Instance,
            CancellationToken.None,
            checkpoint =>
            {
                if (!CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint))
                {
                    return;
                }

                switch (checkpoints.Phase)
                {
                    case CheckpointController.CancelInitial:
                        if (checkpoints.TryTransition(
                                CheckpointController.CancelInitial,
                                CheckpointController.Normal))
                        {
                            firstEntered.TrySetResult();
                            firstRelease.Wait(TimeSpan.FromSeconds(20));
                        }

                        break;
                    case CheckpointController.ThrowOom:
                        if (checkpoints.TryTransition(
                                CheckpointController.ThrowOom,
                                CheckpointController.Normal))
                        {
                            throw new OutOfMemoryException("synthetic LSP syntax-reuse failure");
                        }

                        break;
                    case CheckpointController.BlockForStop:
                        if (checkpoints.TryTransition(
                                CheckpointController.BlockForStop,
                                CheckpointController.Normal))
                        {
                            stopEntered.TrySetResult();
                            stopRelease.Wait(TimeSpan.FromSeconds(20));
                        }

                        break;
                }
            });

        var observer = new SessionObserver();
        using var compileGate = new SemaphoreSlim(1, 1);
        var session = new ProjectSession(
            Path.Combine(workspace.Root, "tsconfig.json"),
            compileGate,
            observer.OnCompiled,
            observer.OnFailed,
            static _ => { });
        try
        {
            checkpoints.Phase = CheckpointController.CancelInitial;
            var canceledWaiter = observer.Expect(1);
            session.RequestCompile(
                FileOverlay.Empty,
                forceCreate: true,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(30));

            var updatedOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export const a: number = 2;\n");
            var secondWaiter = observer.Expect(2);
            session.RequestCompile(
                updatedOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            firstRelease.Set();

            var second = await secondWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.False(canceledWaiter.IsCompleted, "The superseded LSP request unexpectedly published diagnostics.");
            Assert.Null(second.Error);
            Assert.NotNull(second.Result);
            Assert.True(second.CacheScopeWasCleared);
            Assert.DoesNotContain(second.Result.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            using (var cold = ProjectSnapshot.Create(workspace.Root, updatedOverlay))
            {
                var coldResult = await cold.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
                AssertDiagnosticParity(coldResult, second.Result, "LSP request after cancellation");
            }

            var afterCancelStats = session.SyntaxReuseStats;
            Assert.Equal(2, afterCancelStats.EntryCount);
            Assert.True(afterCancelStats.Hits >= 1, $"Canceled capture should still reuse parsed unchanged syntax; stats={afterCancelStats}.");

            checkpoints.Phase = CheckpointController.ThrowOom;
            var failedOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export const a: string = \"bad\";\n");
            var failedWaiter = observer.Expect(3);
            session.RequestCompile(
                failedOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var failed = await failedWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.IsType<OutOfMemoryException>(failed.Error);
            Assert.True(failed.CacheScopeWasCleared, "Failed LSP compilation leaked its syntax cache scope.");
            Assert.Equal(2, session.SyntaxReuseStats.EntryCount);
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

            var recoveredWaiter = observer.Expect(4);
            session.RequestCompile(
                failedOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var recovered = await recoveredWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(recovered.Error);
            Assert.NotNull(recovered.Result);
            Assert.True(recovered.CacheScopeWasCleared);
            Assert.Contains(
                recovered.Result.Diagnostics,
                static diagnostic => diagnostic.Code == 2322 && diagnostic.FilePath.EndsWith("main.ts", StringComparison.Ordinal));
            using (var cold = ProjectSnapshot.Create(workspace.Root, failedOverlay))
            {
                var coldResult = await cold.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
                AssertDiagnosticParity(coldResult, recovered.Result, "LSP request after synthetic OOM");
            }

            var afterOomStats = session.SyntaxReuseStats;
            Assert.Equal(2, afterOomStats.EntryCount);
            Assert.True(afterOomStats.Hits > afterCancelStats.Hits, "Syntax cache did not recover after the synthetic OOM.");

            checkpoints.Phase = CheckpointController.BlockForStop;
            var stoppedWaiter = observer.Expect(5);
            session.RequestCompile(
                FileOverlay.Create(workspace.Root).WithFile("src/a.ts", "export const a: number = 3;\n"),
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            await stopEntered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            session.Stop();
            stopRelease.Set();
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.False(stoppedWaiter.IsCompleted, "A stopped LSP session unexpectedly published diagnostics.");
            Assert.Equal(0, session.SyntaxReuseStats.EntryCount);
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        }
        finally
        {
            firstRelease.Set();
            stopRelease.Set();
            observer.ReleaseRetainedLease();
            session.Stop();
            try
            {
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (TimeoutException)
            {
            }
        }
    }

    [Fact]
    public async Task LspProjectSession_IncrementalDiagnosticsSkipsCheckerEntriesAndProjectsSameGenerationForQueries()
    {
        using var workspace = new TempWorkspace("host-lsp-incremental");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        const string leafV1 = "export const value: number = 1;\n";
        const string entryV1 =
            "import { value } from \"./leaf\";\nexport const result: number = value;\n";
        const string leafV2 = "export const value: string = \"overlay\";\n";
        const string entryV2 =
            "import { value } from \"./leaf\";\nexport const result: number = value;\nexport const currentTag: number = 2;\n";
        workspace.Write("src/feature/leaf.ts", leafV1);
        workspace.Write("src/feature/entry.ts", entryV1);
        workspace.Write("src/standalone/one.ts", "export const one: number = 1;\n");
        workspace.Write("src/standalone/two.ts", "export const two: string = \"two\";\n");

        var observer = new IncrementalSessionObserver();
        using var compileGate = new SemaphoreSlim(1, 1);
        var session = new ProjectSession(
            Path.Combine(workspace.Root, "tsconfig.json"),
            compileGate,
            observer.OnCompiled,
            observer.OnFailed,
            static _ => { },
            incrementalDiagnostics: true);
        try
        {
            var baselineWaiter = observer.Expect(1);
            session.RequestCompile(
                FileOverlay.Empty,
                forceCreate: true,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var baseline = await baselineWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(baseline.Error);
            var baselineOutcome = Assert.IsType<ProjectCompilationOutcome>(baseline.Outcome);
            var baselineStats = Assert.IsType<SemanticIncrementalStats>(baselineOutcome.IncrementalStats);
            Assert.Equal(SemanticIncrementalDecision.Baseline, baselineStats.Decision);
            Assert.Equal(4, baselineStats.CheckedFileCount);
            Assert.Equal(0, baselineStats.SkippedFileCount);
            Assert.Same(baselineOutcome.RetainedSnapshot, baselineOutcome.Snapshot);

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/feature/leaf.ts", leafV2)
                .WithFile("src/feature/entry.ts", entryV2);
            var incrementalWaiter = observer.Expect(2);
            session.RequestCompile(
                overlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var incremental = await incrementalWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(incremental.Error);
            var outcome = Assert.IsType<ProjectCompilationOutcome>(incremental.Outcome);
            var generation = Assert.IsType<SemanticIncrementalGeneration>(outcome.IncrementalGeneration);
            var stats = Assert.IsType<SemanticIncrementalStats>(outcome.IncrementalStats);
            Assert.True(generation.Eligible, generation.EligibilityDetail);
            Assert.Equal(SemanticIncrementalDecision.Incremental, stats.Decision);
            Assert.Equal(2, stats.CheckedFileCount);
            Assert.Equal(2, stats.SkippedFileCount);
            Assert.True(stats.SemanticCheckEntriesObserved);
            Assert.Equal(2, stats.SemanticCheckEntryCount);
            Assert.Equal(1, stats.ActiveComponentCount);
            Assert.Equal(2, stats.SkippedComponentCount);
            Assert.Empty(stats.FallbackReasons);
            Assert.True(outcome.RecoveredFromIncrementalFailure == false);
            Assert.True(generation.Snapshot.IsGraphOnlyCapture);
            Assert.False(outcome.Snapshot.IsGraphOnlyCapture);
            Assert.Equal(generation.Snapshot.Generation, outcome.Snapshot.Generation);
            Assert.Equal(generation.Snapshot.ProjectPath, outcome.Snapshot.ProjectPath);
            Assert.Equal(
                generation.Snapshot.Files.OrderBy(static pair => pair.Key, StringComparer.Ordinal)
                    .Select(static pair => pair.Value.ContentVersion),
                outcome.Snapshot.Files.OrderBy(static pair => pair.Key, StringComparer.Ordinal)
                    .Select(static pair => pair.Value.ContentVersion));
            await Assert.ThrowsAsync<InvalidOperationException>(() => ProjectAnalysis.CreateAsync(generation.Snapshot));

            await AssertIncrementalColdParityAsync(workspace.Root, overlay, generation.Result);
            var projected = await outcome.Snapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(4, projected.Files.Count);

            // Change disk after publication, before a query. The analysis lease must project the
            // exact graph-only generation content and identity instead of reading this disk state.
            workspace.Write("src/feature/entry.ts", "export const diskOnly: string = \"disk\";\n");
            workspace.Write("src/feature/leaf.ts", "export const value: number = 99;\n");
            using (var analysisLease = await session.AcquireAnalysisAsync(
                       session.LatestSequence,
                       CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)))
            {
                Assert.NotNull(analysisLease);
                var entryPath = Path.Combine(workspace.Root, "src", "feature", "entry.ts");
                var tag = FindTokenPosition(entryV2, "currentTag");
                var hover = await analysisLease.HoverAsync(
                    new HoverRequest(entryPath, tag.Line, tag.Character + 1),
                    CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.NotNull(hover);
                Assert.Equal("currentTag: number", hover.PlainText);

                var externalError = "export const two: number = \"external\";\n";
                workspace.Write("src/standalone/two.ts", externalError);
                var externalWaiter = observer.Expect(3);
                session.RequestCompile(
                    overlay,
                    forceCreate: false,
                    new Dictionary<string, OpenDocumentSnapshot>(),
                    new Dictionary<string, string>(),
                    [],
                    retireAfterCompile: false);
                var external = await externalWaiter.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Null(external.Error);
                var externalOutcome = Assert.IsType<ProjectCompilationOutcome>(external.Outcome);
                var externalStats = Assert.IsType<SemanticIncrementalStats>(externalOutcome.IncrementalStats);
                Assert.Equal(SemanticIncrementalDecision.Incremental, externalStats.Decision);
                Assert.Equal(1, externalStats.CheckedFileCount);
                Assert.Equal(3, externalStats.SkippedFileCount);
                Assert.True(externalStats.SemanticCheckEntriesObserved);
                Assert.Equal(1, externalStats.SemanticCheckEntryCount);
                await AssertIncrementalColdParityAsync(
                    workspace.Root,
                    overlay,
                    Assert.IsType<SemanticIncrementalGeneration>(externalOutcome.IncrementalGeneration).Result);

                var oldHover = await analysisLease.HoverAsync(
                    new HoverRequest(entryPath, tag.Line, tag.Character + 1),
                    CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.NotNull(oldHover);
                Assert.Equal("currentTag: number", oldHover.PlainText);
            }

            Assert.NotNull(session.IncrementalStats);
            Assert.Equal(1, session.IncrementalStats!.CheckedFileCount);
            Assert.Equal(3, session.IncrementalStats.SkippedFileCount);
            Assert.Equal(0, session.IncrementalFailureRecoveryCount);
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        }
        finally
        {
            session.Stop();
            try
            {
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (TimeoutException)
            {
            }
        }

        Assert.NotNull(session.IncrementalStats);
        Assert.Equal(1, session.IncrementalStats!.CheckedFileCount);
        Assert.Equal(3, session.IncrementalStats.SkippedFileCount);
        Assert.Equal(1, session.IncrementalStats.SemanticCheckEntryCount);
        Assert.Equal(0, session.SyntaxReuseStats.EntryCount);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
    }

    [Fact]
    public async Task LspProjectSession_IncrementalFailureAndCancellationFallBackConservatively()
    {
        using var workspace = new TempWorkspace("host-lsp-incremental-recovery");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/feature/leaf.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/feature/entry.ts",
            "import { value } from \"./leaf\";\nexport const result: number = value;\n");
        workspace.Write("src/standalone/one.ts", "export const one: number = 1;\n");
        workspace.Write("src/standalone/two.ts", "export const two: string = \"two\";\n");

        var controller = new IncrementalCheckpointController();
        using var checkpointScope = CompilationFileSystem.Use(
            PhysicalFileSystem.Instance,
            CancellationToken.None,
            controller.OnCheckpoint);
        var observer = new IncrementalSessionObserver();
        using var compileGate = new SemaphoreSlim(1, 1);
        var session = new ProjectSession(
            Path.Combine(workspace.Root, "tsconfig.json"),
            compileGate,
            observer.OnCompiled,
            observer.OnFailed,
            static _ => { },
            incrementalDiagnostics: true,
            incrementalCheckpointObserver: controller.OnCheckpoint);
        try
        {
            var baselineWaiter = observer.Expect(1);
            session.RequestCompile(
                FileOverlay.Empty,
                forceCreate: true,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var baseline = await baselineWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(baseline.Error);

            controller.ArmThrowOnce();
            var failedOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/feature/leaf.ts", "export const value: number = \"bad\";\n");
            var failedWaiter = observer.Expect(2);
            session.RequestCompile(
                failedOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var recoveredBaseline = await failedWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(recoveredBaseline.Error);
            var recoveredOutcome = Assert.IsType<ProjectCompilationOutcome>(recoveredBaseline.Outcome);
            Assert.True(recoveredOutcome.RecoveredFromIncrementalFailure);
            var recoveredStats = Assert.IsType<SemanticIncrementalStats>(recoveredOutcome.IncrementalStats);
            Assert.Equal(SemanticIncrementalDecision.Baseline, recoveredStats.Decision);
            Assert.Equal(4, recoveredStats.CheckedFileCount);
            Assert.Equal(0, recoveredStats.SkippedFileCount);
            Assert.Equal(1, session.IncrementalFailureRecoveryCount);
            await AssertIncrementalColdParityAsync(
                workspace.Root,
                failedOverlay,
                Assert.IsType<SemanticIncrementalGeneration>(recoveredOutcome.IncrementalGeneration).Result);

            var recoveryOverlay = failedOverlay.WithFile(
                "src/feature/entry.ts",
                "import { value } from \"./leaf\";\nexport const result: string = value;\n");
            var nextWaiter = observer.Expect(3);
            session.RequestCompile(
                recoveryOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var next = await nextWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(next.Error);
            var nextStats = Assert.IsType<SemanticIncrementalStats>(
                Assert.IsType<ProjectCompilationOutcome>(next.Outcome).IncrementalStats);
            Assert.Equal(SemanticIncrementalDecision.Incremental, nextStats.Decision);
            Assert.Equal(2, nextStats.CheckedFileCount);
            Assert.Equal(2, nextStats.SkippedFileCount);
            Assert.Equal(2, nextStats.SemanticCheckEntryCount);
            Assert.True(nextStats.SemanticCheckEntriesObserved);

            using var releaseCancellation = new ManualResetEventSlim(false);
            var enteredCancellation = controller.ArmBlockOnce(releaseCancellation);
            var canceledOverlay = recoveryOverlay.WithFile(
                "src/standalone/one.ts",
                "export const one: number = \"canceled\";\n");
            var canceledWaiter = observer.Expect(4);
            session.RequestCompile(
                canceledOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            await enteredCancellation.WaitAsync(TimeSpan.FromSeconds(30));

            var finalOverlay = recoveryOverlay.WithFile(
                "src/standalone/one.ts",
                "export const one: number = \"final\";\n");
            var finalWaiter = observer.Expect(5);
            session.RequestCompile(
                finalOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            releaseCancellation.Set();
            var final = await finalWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.False(canceledWaiter.IsCompleted, "The superseded incremental request unexpectedly published diagnostics.");
            Assert.Null(final.Error);
            var finalOutcome = Assert.IsType<ProjectCompilationOutcome>(final.Outcome);
            var finalStats = Assert.IsType<SemanticIncrementalStats>(finalOutcome.IncrementalStats);
            Assert.Equal(SemanticIncrementalDecision.Incremental, finalStats.Decision);
            Assert.Equal(1, finalStats.CheckedFileCount);
            Assert.Equal(3, finalStats.SkippedFileCount);
            Assert.Equal(1, finalStats.SemanticCheckEntryCount);
            Assert.True(finalStats.SemanticCheckEntriesObserved);
            await AssertIncrementalColdParityAsync(
                workspace.Root,
                finalOverlay,
                Assert.IsType<SemanticIncrementalGeneration>(finalOutcome.IncrementalGeneration).Result);
            Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        }
        finally
        {
            session.Stop();
            try
            {
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (TimeoutException)
            {
            }
        }

        Assert.Equal(0, session.SyntaxReuseStats.EntryCount);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
    }

    [Fact]
    public async Task WatchDiagnosticsPath_ReusesUnchangedSyntaxAndMatchesColdFullCompile()
    {
        using var workspace = new TempWorkspace("host-watch-reuse");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/shared.ts", "export const shared: number = 1;\n");
        workspace.Write("src/extra.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/main.ts",
            "import { shared } from \"./shared\";\nimport { value } from \"./extra\";\nexport const total: number = shared + value;\n");

        var createMethod = GetWatchMethod("CreateInitialDiagnosticsAsync");
        var refreshMethod = GetWatchMethod("RefreshDiagnosticsAsync");
        using var session = new SyntaxReuseSession();
        var captured0 = await InvokeWatchDiagnosticsAsync(
            createMethod,
            session,
            workspace.Root,
            CancellationToken.None);
        using var snapshot0 = captured0.Snapshot;
        var stats0 = session.Cache.Stats;
        Assert.Equal(3, stats0.Misses);
        Assert.Equal(3, stats0.EntryCount);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        Assert.DoesNotContain(captured0.Result.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var firstMain = FindFile(captured0.Result, "main.ts");
        var firstShared = FindFile(captured0.Result, "shared.ts");
        var firstExtra = FindFile(captured0.Result, "extra.ts");

        workspace.Write("src/extra.ts", "export const value: string = \"bad\";\n");
        var captured1 = await InvokeWatchDiagnosticsAsync(
            refreshMethod,
            session,
            snapshot0,
            CancellationToken.None);
        using var snapshot1 = captured1.Snapshot;
        Assert.Same(firstMain.Syntax, FindFile(captured1.Result, "main.ts").Syntax);
        Assert.Same(firstShared.Syntax, FindFile(captured1.Result, "shared.ts").Syntax);
        Assert.NotSame(firstExtra.Syntax, FindFile(captured1.Result, "extra.ts").Syntax);
        Assert.Contains(
            captured1.Result.Diagnostics,
            static diagnostic => diagnostic.Code == 2322 && diagnostic.FilePath.EndsWith("main.ts", StringComparison.Ordinal));
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

        using (var cold = ProjectSnapshot.Create(workspace.Root))
        {
            var coldResult = await cold.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
            AssertDiagnosticParity(coldResult, captured1.Result, "Watch refresh versus cold full compile");
        }

        var stats1 = session.Cache.Stats;
        Assert.Equal(3, stats1.EntryCount);
        Assert.Equal(stats0.Misses + 1, stats1.Misses);
        Assert.True(stats1.Hits >= stats0.Hits + 2, $"Expected Watch refresh to reuse two unchanged files; stats={stats1}.");

        var oldAgain = await session.CompileAsync(snapshot0, emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        AssertDiagnosticParity(captured0.Result, oldAgain, "old Watch snapshot after refresh");
        Assert.DoesNotContain(oldAgain.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        session.Dispose();
        Assert.Equal(0, session.Cache.EntryCount);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        var fallback = await snapshot0.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        AssertDiagnosticParity(captured0.Result, fallback, "Watch snapshot after session disposal");
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
    }

    [Fact]
    public async Task WatchDiagnosticsPath_CancellationExceptionOomAndDisposeRestoreCacheScopes()
    {
        using var workspace = new TempWorkspace("host-watch-boundaries");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write(
            "src/main.ts",
            "import { a } from \"./a\";\nexport const total: number = a + 1;\n");

        var createMethod = GetWatchMethod("CreateInitialDiagnosticsAsync");
        var refreshMethod = GetWatchMethod("RefreshDiagnosticsAsync");
        var session = new SyntaxReuseSession();
        var captured0 = await InvokeWatchDiagnosticsAsync(
            createMethod,
            session,
            workspace.Root,
            CancellationToken.None);
        using var snapshot0 = captured0.Snapshot;
        var stats0 = session.Cache.Stats;

        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                InvokeWatchDiagnosticsAsync(refreshMethod, session, snapshot0, canceled.Token));
        }

        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        Assert.Equal(0, session.Cache.EntryCount);
        Assert.True(session.Cache.Stats.Generation > stats0.Generation);

        workspace.Write("src/a.ts", "export const a: number = 2;\n");
        using (CompilationFileSystem.Use(
                   PhysicalFileSystem.Instance,
                   CancellationToken.None,
                   checkpoint =>
                   {
                       if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint))
                       {
                           throw new InvalidOperationException("synthetic Watch syntax-reuse failure");
                       }
                   }))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                InvokeWatchDiagnosticsAsync(refreshMethod, session, snapshot0, CancellationToken.None));
        }

        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        Assert.Equal(stats0.EntryCount, session.Cache.EntryCount);

        workspace.Write("src/a.ts", "export const a: number = 3;\n");
        using (CompilationFileSystem.Use(
                   PhysicalFileSystem.Instance,
                   CancellationToken.None,
                   checkpoint =>
                   {
                       if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint))
                       {
                           throw new OutOfMemoryException("synthetic Watch syntax-reuse OOM");
                       }
                   }))
        {
            await Assert.ThrowsAsync<OutOfMemoryException>(() =>
                InvokeWatchDiagnosticsAsync(refreshMethod, session, snapshot0, CancellationToken.None));
        }

        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        Assert.Equal(stats0.EntryCount, session.Cache.EntryCount);

        var hitsBeforeRecovery = session.Cache.HitCount;
        workspace.Write("src/a.ts", "export const a: string = \"bad\";\n");
        var recovered = await InvokeWatchDiagnosticsAsync(
            refreshMethod,
            session,
            snapshot0,
            CancellationToken.None);
        using var recoveredSnapshot = recovered.Snapshot;
        Assert.True(session.Cache.HitCount > hitsBeforeRecovery, "Watch syntax cache was unusable after failures.");
        Assert.Equal(2, session.Cache.EntryCount);
        Assert.Contains(
            recovered.Result.Diagnostics,
            static diagnostic => diagnostic.Code == 2322 && diagnostic.FilePath.EndsWith("main.ts", StringComparison.Ordinal));
        using (var cold = ProjectSnapshot.Create(workspace.Root))
        {
            var coldResult = await cold.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
            AssertDiagnosticParity(coldResult, recovered.Result, "Watch refresh after cancellation and failures");
        }

        var oldAgain = await session.CompileAsync(snapshot0, emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        AssertDiagnosticParity(captured0.Result, oldAgain, "old Watch snapshot after failures and recovery");
        GC.KeepAlive(recovered.Result);

        session.Dispose();
        session.Dispose();
        Assert.Equal(0, session.Cache.EntryCount);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            InvokeWatchDiagnosticsAsync(refreshMethod, session, snapshot0, CancellationToken.None));
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        var fallback = await snapshot0.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        AssertDiagnosticParity(captured0.Result, fallback, "Watch snapshot after cache disposal");
    }

    private static MethodInfo GetWatchMethod(string name) =>
        WatchProgramType.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new MissingMethodException(WatchProgramType.FullName, name);

    private static async Task<ProjectSnapshotCompilation> InvokeWatchDiagnosticsAsync(
        MethodInfo method,
        SyntaxReuseSession session,
        object projectOrSnapshot,
        CancellationToken cancellationToken)
    {
        var task = (Task<ProjectSnapshotCompilation>?)method.Invoke(
            null,
            [session, projectOrSnapshot, cancellationToken])
            ?? throw new InvalidOperationException($"Watch method '{method.Name}' did not return a task.");
        return await task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static (int Line, int Character) FindTokenPosition(string source, string token)
    {
        var index = source.IndexOf(token, StringComparison.Ordinal);
        Assert.True(index >= 0, $"Token '{token}' was not found in test source.");
        var line = 0;
        var lineStart = 0;
        for (var position = 0; position < index; position++)
        {
            if (source[position] == '\n')
            {
                line++;
                lineStart = position + 1;
            }
        }

        return (line, index - lineStart);
    }

    private static async Task AssertIncrementalColdParityAsync(
        string projectRoot,
        FileOverlay? overlay,
        SemanticIncrementalCompilationResult candidate)
    {
        using var cold = ProjectSnapshot.Create(projectRoot, overlay);
        var coldResult = await cold.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        var report = IncrementalReuseAcceptance.Compare(
            candidate.CreateDiagnosticSnapshot(),
            IncrementalDiagnosticSnapshot.FromCompilation(coldResult));
        Assert.True(
            report.Accepted,
            "Incremental result diverged from the cold compile: " +
            string.Join(",", report.Differences.Select(static item => $"{item.Kind}:{item.Detail}")));
    }

    private static FileCompilation FindFile(CompilationResult result, string fileName) =>
        Assert.Single(result.Files, file => file.Source.FilePath.EndsWith(fileName, StringComparison.Ordinal));

    private static string DiagnosticSignature(CompilationResult result) =>
        string.Join(
            "\n",
            result.Diagnostics
                .Select(static diagnostic =>
                    $"{diagnostic.FilePath}|{diagnostic.Span.Start}|{diagnostic.Span.Length}|{diagnostic.Severity}|{diagnostic.Code}|{diagnostic.Message}")
                .Order(StringComparer.Ordinal));

    private static void AssertDiagnosticParity(
        CompilationResult expected,
        CompilationResult actual,
        string context)
    {
        var expectedSignature = DiagnosticSignature(expected);
        var actualSignature = DiagnosticSignature(actual);
        Assert.True(
            string.Equals(expectedSignature, actualSignature, StringComparison.Ordinal),
            $"{context} diverged from the cold compile.\nCold:\n{expectedSignature}\nWarm:\n{actualSignature}");
    }

    private sealed class IncrementalSessionObserver
    {
        private readonly ConcurrentDictionary<long, TaskCompletionSource<IncrementalOutcome>> _waiters = new();

        public Task<IncrementalOutcome> Expect(long sequence)
        {
            var waiter = new TaskCompletionSource<IncrementalOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_waiters.TryAdd(sequence, waiter))
            {
                throw new InvalidOperationException($"A waiter already exists for sequence {sequence}.");
            }

            return waiter.Task;
        }

        public void OnCompiled(
            ProjectSession session,
            CompileRequest request,
            ProjectCompilationOutcome outcome) =>
            Publish(new IncrementalOutcome(
                request.Sequence,
                outcome,
                null,
                CompilationFileSystem.CurrentSyntaxCache is null));

        public void OnFailed(ProjectSession session, CompileRequest request, Exception exception) =>
            Publish(new IncrementalOutcome(
                request.Sequence,
                null,
                exception,
                CompilationFileSystem.CurrentSyntaxCache is null));

        private void Publish(IncrementalOutcome outcome)
        {
            if (_waiters.TryRemove(outcome.Sequence, out var waiter))
            {
                waiter.TrySetResult(outcome);
            }
        }
    }

    private sealed record IncrementalOutcome(
        long Sequence,
        ProjectCompilationOutcome? Outcome,
        Exception? Error,
        bool CacheScopeWasCleared);

    private sealed class IncrementalCheckpointController
    {
        private const int Normal = 0;
        private const int ThrowOnce = 1;
        private const int BlockOnce = 2;

        private int _phase;
        private TaskCompletionSource _blockEntered = CreateSignal();
        private ManualResetEventSlim? _blockRelease;

        public void ArmThrowOnce() => Volatile.Write(ref _phase, ThrowOnce);

        public Task ArmBlockOnce(ManualResetEventSlim release)
        {
            _blockRelease = release;
            _blockEntered = CreateSignal();
            Volatile.Write(ref _phase, BlockOnce);
            return _blockEntered.Task;
        }

        public void OnCheckpoint(CompilationCheckpoint checkpoint)
        {
            if (!CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint))
            {
                return;
            }

            var phase = Volatile.Read(ref _phase);
            if (phase == ThrowOnce &&
                Interlocked.CompareExchange(ref _phase, Normal, ThrowOnce) == ThrowOnce)
            {
                throw new InvalidOperationException("synthetic incremental update failure");
            }

            if (phase == BlockOnce &&
                Interlocked.CompareExchange(ref _phase, Normal, BlockOnce) == BlockOnce)
            {
                _blockEntered.TrySetResult();
                _blockRelease!.Wait(TimeSpan.FromSeconds(20));
            }
        }

        private static TaskCompletionSource CreateSignal() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class SessionObserver(long? pinSequence = null)
    {
        private readonly ConcurrentDictionary<long, TaskCompletionSource<SessionOutcome>> _waiters = new();
        private ProjectSnapshotLease? _retainedLease;

        public ProjectSnapshotLease? RetainedLease => Volatile.Read(ref _retainedLease);

        public Task<SessionOutcome> Expect(long sequence)
        {
            var waiter = new TaskCompletionSource<SessionOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_waiters.TryAdd(sequence, waiter))
            {
                throw new InvalidOperationException($"A waiter already exists for sequence {sequence}.");
            }

            return waiter.Task;
        }

        public void OnCompiled(
            ProjectSession session,
            CompileRequest request,
            CompilationResult result,
            ProjectSnapshot snapshot)
        {
            var cacheScopeWasCleared = CompilationFileSystem.CurrentSyntaxCache is null;
            if (pinSequence == request.Sequence)
            {
                Volatile.Write(ref _retainedLease, snapshot.AcquireLease());
            }

            Publish(new SessionOutcome(request.Sequence, result, snapshot, null, cacheScopeWasCleared));
        }

        public void OnFailed(ProjectSession session, CompileRequest request, Exception exception)
        {
            Publish(new SessionOutcome(
                request.Sequence,
                null,
                null,
                exception,
                CompilationFileSystem.CurrentSyntaxCache is null));
        }

        public void ReleaseRetainedLease()
        {
            var lease = Interlocked.Exchange(ref _retainedLease, null);
            lease?.Dispose();
        }

        private void Publish(SessionOutcome outcome)
        {
            if (_waiters.TryRemove(outcome.Sequence, out var waiter))
            {
                waiter.TrySetResult(outcome);
            }
        }
    }

    private sealed class CheckpointController
    {
        internal const int Normal = 0;
        internal const int CancelInitial = 1;
        internal const int ThrowOom = 2;
        internal const int BlockForStop = 3;

        private int _phase;

        internal int Phase
        {
            get => Volatile.Read(ref _phase);
            set => Volatile.Write(ref _phase, value);
        }

        internal bool TryTransition(int expected, int next) =>
            Interlocked.CompareExchange(ref _phase, next, expected) == expected;
    }

    private sealed record SessionOutcome(
        long Sequence,
        CompilationResult? Result,
        ProjectSnapshot? Snapshot,
        Exception? Error,
        bool CacheScopeWasCleared);

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-host-syntax-reuse",
                label,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

        internal void Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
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
