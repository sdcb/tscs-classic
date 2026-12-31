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
            var observedDiff = baselineOutcome.RetainedSnapshot.ComputeDiff(generation.Snapshot);
            Assert.True(
                stats.Decision == SemanticIncrementalDecision.Incremental,
                "Expected incremental update; decision=" + stats.Decision +
                ", fallbacks=" + string.Join(",", stats.FallbackReasons.Select(static item => item.Reason + ":" + item.Count)) +
                ", diffReasons=" + string.Join(",", observedDiff.Reasons.Select(static item => item.Kind + ":" + item.Path)) +
                ", changes=" + observedDiff.FileChanges.Count);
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
                    retireAfterCompile: false,
                    refreshFromDisk: true);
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
    public async Task LspProjectSession_OverlayUpdatesReuseCapturedBaseWithCallbacksIsolationAndCancellation()
    {
        using var workspace = new TempWorkspace("host-lsp-overlay-base");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        const string modelV1 = """
            export interface Account {
              id: number;
              name: string;
              active: boolean;
            }
            export const fallbackAccount: Account = { id: 1, name: "Ada", active: true };
            """;
        const string mainV1 = """
            import { Account, fallbackAccount } from "./model";
            const title = "warm";
            const account: Account = { id: 2, name: "Grace", active: true };
            const fallback: Account = fallbackAccount;
            account.name;
            fallback.name;
            title;
            """;
        workspace.Write("src/model.ts", modelV1);
        workspace.Write("src/main.ts", mainV1);
        workspace.Write("src/standalone.ts", "export const standalone: number = 1;\n");

        var modelV2 = modelV1
            .Replace("  active: boolean;", "  active: boolean;\n  nickname: string;", StringComparison.Ordinal)
            .Replace("active: true", "active: true, nickname: \"Ada\"", StringComparison.Ordinal);
        Assert.NotEqual(modelV1, modelV2);
        var mainV2 = mainV1.Replace("const title = \"warm\";", "const title = \"warm2\";", StringComparison.Ordinal);
        var mainBroken = mainV1.Replace("account.name;", "account.;", StringComparison.Ordinal);
        var mainStale = mainV1.Replace("const title = \"warm\";", "const title = \"stale\";", StringComparison.Ordinal);
        var mainFinal = mainV1.Replace(
            "const title = \"warm\";",
            "const title = \"final\";\nconst finalMarker: number = 1;",
            StringComparison.Ordinal);
        var mainPath = Path.Combine(workspace.Root, "src", "main.ts");
        var brokenPosition = FindTokenPosition(mainBroken, "account.;");
        var brokenCompletion = new CompletionRequest(
            mainPath,
            brokenPosition.Line,
            brokenPosition.Character + "account.".Length);
        var validPosition = FindTokenPosition(mainV1, "account.name;");
        var validCompletion = new CompletionRequest(
            mainPath,
            validPosition.Line,
            validPosition.Character + "account.".Length);

        var checkpoints = new ConcurrentQueue<CompilationCheckpoint>();
        var controller = new IncrementalCheckpointController();
        void Observe(CompilationCheckpoint checkpoint)
        {
            checkpoints.Enqueue(checkpoint);
            controller.OnCheckpoint(checkpoint);
        }

        using var checkpointScope = CompilationFileSystem.Use(
            PhysicalFileSystem.Instance,
            CancellationToken.None,
            Observe);
        using var compileGate = new SemaphoreSlim(1, 1);
        var observer = new IncrementalSessionObserver();
        var session = new ProjectSession(
            Path.Combine(workspace.Root, "tsconfig.json"),
            compileGate,
            observer.OnCompiled,
            observer.OnFailed,
            static _ => { },
            incrementalDiagnostics: true,
            incrementalCheckpointObserver: Observe,
            enableExperimentalLocalReuse: true);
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
            Assert.True(baselineStats.SemanticCheckEntriesObserved);
            var baselineCallbacks = checkpoints.ToArray();
            Assert.Equal(
                baselineStats.SemanticCheckEntryCount,
                baselineCallbacks.Count(static checkpoint => checkpoint == CompilationCheckpoint.SemanticCheckEntry) +
                baselineCallbacks.Count(static checkpoint => checkpoint == CompilationCheckpoint.BundledLibrarySemanticCheckEntry));
            Assert.Contains(baselineCallbacks, static checkpoint => checkpoint == CompilationCheckpoint.ModuleBind);
            using var oldSnapshotLease = baselineOutcome.Snapshot.AcquireLease();

            using var oldAnalysisLease = await session.AcquireAnalysisAsync(1, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(30));
            Assert.NotNull(oldAnalysisLease);
            var oldQueriesBefore = oldAnalysisLease!.Analysis.GetDiagnostics().CompletedQueryCount;
            var oldCallbacksBefore = checkpoints.Count;
            var oldCompletion = await oldAnalysisLease.CompletionAsync(validCompletion)
                .WaitAsync(TimeSpan.FromSeconds(30));
            var oldRepeatCompletion = await oldAnalysisLease.CompletionAsync(validCompletion)
                .WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(oldCallbacksBefore, checkpoints.Count);
            Assert.Equal(oldQueriesBefore + 2, oldAnalysisLease.Analysis.GetDiagnostics().CompletedQueryCount);
            Assert.Contains(oldCompletion.Items, static item => item.Label == "active");
            Assert.DoesNotContain(oldCompletion.Items, static item => item.Label == "nickname");
            Assert.Equal(
                oldCompletion.Items.Select(static item => item.Label),
                oldRepeatCompletion.Items.Select(static item => item.Label));

            // Warm overlay edit on the same captured base must match a cold compile and
            // publish fresh real callbacks while a repeated completion adds no compiler work.
            var warmOverlay = FileOverlay.Create(workspace.Root).WithFile("src/main.ts", mainV2);
            var callbacksBeforeWarm = checkpoints.Count;
            var warmWaiter = observer.Expect(2);
            session.RequestCompile(
                warmOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [mainPath],
                retireAfterCompile: false);
            var warm = await warmWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(warm.Error);
            var warmOutcome = Assert.IsType<ProjectCompilationOutcome>(warm.Outcome);
            var warmStats = Assert.IsType<SemanticIncrementalStats>(warmOutcome.IncrementalStats);
            var warmGeneration = Assert.IsType<SemanticIncrementalGeneration>(warmOutcome.IncrementalGeneration);
            var warmCallbacks = checkpoints.ToArray()[callbacksBeforeWarm..];
            Assert.Equal(SemanticIncrementalDecision.Incremental, warmStats.Decision);
            Assert.Equal(2, warmStats.CheckedFileCount);
            Assert.Equal(1, warmStats.SkippedFileCount);
            Assert.True(warmStats.SemanticCheckEntriesObserved);
            Assert.True(
                warmCallbacks.Count(static checkpoint => checkpoint == CompilationCheckpoint.SemanticCheckEntry) >=
                warmStats.SemanticCheckEntryCount);
            Assert.Contains(warmCallbacks, static checkpoint => checkpoint == CompilationCheckpoint.ModuleBind);
            await AssertIncrementalColdParityAsync(workspace.Root, warmOverlay, warmGeneration.Result);

            using (var warmLease = await session.AcquireAnalysisAsync(2, CancellationToken.None)
                       .WaitAsync(TimeSpan.FromSeconds(30)))
            {
                Assert.NotNull(warmLease);
                var repeatBefore = checkpoints.Count;
                var first = await warmLease!.CompletionAsync(validCompletion)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                var second = await warmLease.CompletionAsync(validCompletion)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Equal(repeatBefore, checkpoints.Count);
                Assert.Contains(first.Items, static item => item.Label == "name");
                Assert.Equal(
                    first.Items.Select(static item => item.Label),
                    second.Items.Select(static item => item.Label));
            }

            // An overlay-only update must use this session's captured base even when the
            // untouched file changed on disk and no watched-files refresh was requested.
            workspace.Write("src/model.ts", modelV2);
            var brokenOverlay = FileOverlay.Create(workspace.Root).WithFile("src/main.ts", mainBroken);
            var warmCallbacksBeforeBroken = checkpoints.Count;
            var brokenWaiter = observer.Expect(3);
            session.RequestCompile(
                brokenOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [mainPath],
                retireAfterCompile: false);
            var broken = await brokenWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(broken.Error);
            var brokenOutcome = Assert.IsType<ProjectCompilationOutcome>(broken.Outcome);
            var brokenStats = Assert.IsType<SemanticIncrementalStats>(brokenOutcome.IncrementalStats);
            var brokenGeneration = Assert.IsType<SemanticIncrementalGeneration>(brokenOutcome.IncrementalGeneration);
            var brokenCallbacks = checkpoints.ToArray()[warmCallbacksBeforeBroken..];
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, brokenStats.Decision);
            Assert.True(
                brokenCallbacks.Count(static checkpoint => checkpoint == CompilationCheckpoint.SemanticCheckEntry) >=
                brokenStats.SemanticCheckEntryCount);
            Assert.Contains(brokenCallbacks, static checkpoint => checkpoint == CompilationCheckpoint.ModuleBind);
            using (var brokenLease = await session.AcquireAnalysisAsync(3, CancellationToken.None)
                       .WaitAsync(TimeSpan.FromSeconds(30)))
            {
                Assert.NotNull(brokenLease);
                var completion = await brokenLease!.CompletionAsync(brokenCompletion)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Contains(completion.Items, static item => item.Label == "active");
                Assert.DoesNotContain(completion.Items, static item => item.Label == "nickname");
            }

            // Restore only the physical fixture temporarily to compare the captured-base
            // generation with a cold compile over exactly the same inputs.
            workspace.Write("src/model.ts", modelV1);
            await AssertIncrementalColdParityAsync(workspace.Root, brokenOverlay, brokenGeneration.Result);
            workspace.Write("src/model.ts", modelV2);

            // A second session must cold-load disk and must not inherit session one's base.
            using var isolationGate = new SemaphoreSlim(1, 1);
            var isolationObserver = new IncrementalSessionObserver();
            var isolationSession = new ProjectSession(
                Path.Combine(workspace.Root, "tsconfig.json"),
                isolationGate,
                isolationObserver.OnCompiled,
                isolationObserver.OnFailed,
                static _ => { },
                incrementalDiagnostics: true,
                incrementalCheckpointObserver: Observe,
                enableExperimentalLocalReuse: true);
            try
            {
                var isolationWaiter = isolationObserver.Expect(1);
                isolationSession.RequestCompile(
                    FileOverlay.Empty,
                    forceCreate: true,
                    new Dictionary<string, OpenDocumentSnapshot>(),
                    new Dictionary<string, string>(),
                    [],
                    retireAfterCompile: false);
                var isolation = await isolationWaiter.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Null(isolation.Error);
                using var isolationLease = await isolationSession.AcquireAnalysisAsync(1, CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                Assert.NotNull(isolationLease);
                var isolationCompletion = await isolationLease!.CompletionAsync(validCompletion)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Contains(isolationCompletion.Items, static item => item.Label == "nickname");
            }
            finally
            {
                isolationSession.Stop();
                await isolationSession.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            }

            // The explicit disk-refresh path must still observe the physical model change.
            var refreshWaiter = observer.Expect(4);
            session.RequestCompile(
                brokenOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [mainPath],
                retireAfterCompile: false,
                refreshFromDisk: true);
            var refresh = await refreshWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(refresh.Error);
            using (var refreshLease = await session.AcquireAnalysisAsync(4, CancellationToken.None)
                       .WaitAsync(TimeSpan.FromSeconds(30)))
            {
                Assert.NotNull(refreshLease);
                var completion = await refreshLease!.CompletionAsync(brokenCompletion)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                Assert.Contains(completion.Items, static item => item.Label == "nickname");
            }

            // Cancel an in-flight overlay update at a real semantic callback and ensure only
            // the superseding sequence publishes while prior analysis/snapshot stay stable.
            using var release = new ManualResetEventSlim(false);
            var blockedEntered = controller.ArmBlockOnce(release);
            var canceledWaiter = observer.Expect(5);
            var staleOverlay = FileOverlay.Create(workspace.Root).WithFile("src/main.ts", mainStale);
            session.RequestCompile(
                staleOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [mainPath],
                retireAfterCompile: false);
            await blockedEntered.WaitAsync(TimeSpan.FromSeconds(30));
            var finalWaiter = observer.Expect(6);
            var finalOverlay = FileOverlay.Create(workspace.Root).WithFile("src/main.ts", mainFinal);
            session.RequestCompile(
                finalOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [mainPath],
                retireAfterCompile: false);
            release.Set();
            var final = await finalWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(final.Error);
            Assert.False(canceledWaiter.IsCompleted, "Canceled overlay update unexpectedly published.");

            var finalMarkerPosition = FindTokenPosition(mainFinal, "finalMarker: number");
            using (var finalLease = await session.AcquireAnalysisAsync(6, CancellationToken.None)
                       .WaitAsync(TimeSpan.FromSeconds(30)))
            {
                Assert.NotNull(finalLease);
                var hover = await finalLease!.HoverAsync(new HoverRequest(
                        mainPath,
                        finalMarkerPosition.Line,
                        finalMarkerPosition.Character + 2),
                    CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
                Assert.NotNull(hover);
                Assert.Contains("finalMarker", hover.PlainText, StringComparison.Ordinal);
            }

            var oldAgain = await oldAnalysisLease.CompletionAsync(validCompletion)
                .WaitAsync(TimeSpan.FromSeconds(30));
            Assert.DoesNotContain(oldAgain.Items, static item => item.Label == "nickname");
            var oldCompiled = await oldSnapshotLease.Snapshot.CompileAsync(emit: false)
                .WaitAsync(TimeSpan.FromSeconds(30));
            Assert.DoesNotContain(oldCompiled.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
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
    public async Task LspProjectSession_IncrementalLocalSyntaxErrorPublishesPreparedAnalysisWithoutRecompile()
    {
        using var workspace = new TempWorkspace("host-lsp-local-prepared");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        const string model = """
            export interface Account {
              id: number;
              name: string;
              active: boolean;
            }
            export function describeAccount(account: Account): string { return account.name; }
            """;
        const string cleanMain = """
            import { Account, describeAccount } from "./model";
            const account: Account = { id: 1, name: "Ada", active: true };
            describeAccount(account);
            account.id;
            account.name;
            """;
        var brokenMain = cleanMain.Replace("account.name;", "account.;", StringComparison.Ordinal);
        Assert.NotEqual(cleanMain, brokenMain);
        workspace.Write("src/model.ts", model);
        workspace.Write("src/main.ts", cleanMain);
        var mainPath = Path.Combine(workspace.Root, "src", "main.ts");
        var completionPosition = FindTokenPosition(brokenMain, "account.;");
        var completionRequest = new CompletionRequest(
            mainPath,
            completionPosition.Line,
            completionPosition.Character + "account.".Length);

        var observer = new IncrementalSessionObserver();
        var preparedAtPublish = new ConcurrentDictionary<long, (bool HasPrepared, ProjectAnalysis? Analysis)>();
        var controller = new IncrementalCheckpointController();
        using var checkpointScope = CompilationFileSystem.Use(
            PhysicalFileSystem.Instance,
            CancellationToken.None,
            controller.OnCheckpoint);
        using var compileGate = new SemaphoreSlim(1, 1);
        ManualResetEventSlim? releaseCancellation = null;
        ProjectSession? session = null;
        try
        {
            session = new ProjectSession(
                Path.Combine(workspace.Root, "tsconfig.json"),
                compileGate,
                (compiledSession, request, outcome) =>
                {
                    preparedAtPublish[request.Sequence] = (
                        outcome.PreparedAnalysis is not null,
                        outcome.PreparedAnalysis);
                    observer.OnCompiled(compiledSession, request, outcome);
                },
                observer.OnFailed,
                static _ => { },
                incrementalDiagnostics: true,
                enableExperimentalLocalReuse: true);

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
            var baselineGeneration = Assert.IsType<SemanticIncrementalGeneration>(baselineOutcome.IncrementalGeneration);
            Assert.Null(baselineGeneration.QueryIndex);
            Assert.False(preparedAtPublish[1].HasPrepared);

            var brokenOverlay = FileOverlay.Create(workspace.Root).WithFile("src/main.ts", brokenMain);
            var brokenWaiter = observer.Expect(2);
            await compileGate.WaitAsync();
            try
            {
                session.RequestCompile(
                    brokenOverlay,
                    forceCreate: false,
                    new Dictionary<string, OpenDocumentSnapshot>(),
                    new Dictionary<string, string>(),
                    [],
                    retireAfterCompile: false);
                session.RequestQueryAnalysis(session.LatestSequence);
            }
            finally
            {
                compileGate.Release();
            }
            var broken = await brokenWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(broken.Error);
            var brokenOutcome = Assert.IsType<ProjectCompilationOutcome>(broken.Outcome);
            var brokenGeneration = Assert.IsType<SemanticIncrementalGeneration>(brokenOutcome.IncrementalGeneration);
            Assert.NotNull(brokenGeneration.QueryIndex);
            Assert.Equal(1, brokenGeneration.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.True(preparedAtPublish[2].HasPrepared);
            var preparedAnalysis = preparedAtPublish[2].Analysis ?? throw new InvalidOperationException("Expected a prepared analysis.");
            await AssertIncrementalColdParityAsync(workspace.Root, brokenOverlay, brokenGeneration.Result);

            using var coldSnapshot = ProjectSnapshot.Create(workspace.Root, brokenOverlay);
            using var coldAnalysis = await ProjectAnalysis.CreateAsync(coldSnapshot);
            Assert.Equal(
                DiagnosticSequenceSignature(coldAnalysis.Diagnostics),
                DiagnosticSequenceSignature(preparedAnalysis.Diagnostics));
            Assert.Equal(
                coldAnalysis.GetDiagnostics().IndexedHoverCount,
                preparedAnalysis.GetDiagnostics().IndexedHoverCount);
            Assert.Equal(
                coldAnalysis.GetDiagnostics().IndexedSymbolCount,
                preparedAnalysis.GetDiagnostics().IndexedSymbolCount);
            CompletionResult coldCompletion;
            using (var coldLease = coldAnalysis.AcquireLease())
            {
                coldCompletion = await coldLease.CompletionAsync(completionRequest);
            }

            var checkpointsDuringQueries = new ConcurrentBag<CompilationCheckpoint>();
            using (CompilationFileSystem.Use(
                       PhysicalFileSystem.Instance,
                       CancellationToken.None,
                       checkpoint => checkpointsDuringQueries.Add(checkpoint)))
            {
                var queryTasks = Enumerable.Range(0, 8)
                    .Select(async _ =>
                    {
                        using var lease = await session.AcquireAnalysisAsync(
                            session.LatestSequence,
                            CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
                        Assert.NotNull(lease);
                        Assert.Same(preparedAnalysis, lease!.Analysis);
                        return await lease.CompletionAsync(completionRequest)
                            .WaitAsync(TimeSpan.FromSeconds(30));
                    })
                    .ToArray();
                var completions = await Task.WhenAll(queryTasks);
                Assert.Empty(checkpointsDuringQueries);
                Assert.Equal(1, preparedAnalysis.GetDiagnostics().PeakConcurrentQueryCount);
                Assert.Equal(8, preparedAnalysis.GetDiagnostics().CompletedQueryCount);
                foreach (var completion in completions)
                {
                    Assert.Equal(coldCompletion.Gaps, completion.Gaps);
                    Assert.Equal(coldCompletion.Items.ToArray(), completion.Items.ToArray());
                }

                Assert.Contains(completions[0].Items, static item => item.Label == "active");
                Assert.Contains(completions[0].Items, static item => item.Label == "id");
                Assert.Contains(completions[0].Items, static item => item.Label == "name");
            }

            var retainedLease = await session.AcquireAnalysisAsync(
                session.LatestSequence,
                CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.NotNull(retainedLease);
            var fixedOverlay = brokenOverlay.WithFile("src/main.ts", cleanMain);
            var fixedWaiter = observer.Expect(3);
            session.RequestCompile(
                fixedOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var fixedGeneration = await fixedWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(fixedGeneration.Error);
            var fixedOutcome = Assert.IsType<ProjectCompilationOutcome>(fixedGeneration.Outcome);
            Assert.Null(Assert.IsType<SemanticIncrementalGeneration>(fixedOutcome.IncrementalGeneration).QueryIndex);
            Assert.False(preparedAtPublish[3].HasPrepared);

            Assert.False(retainedLease!.Analysis.IsDisposed);
            var oldCompletion = await retainedLease.CompletionAsync(completionRequest)
                .WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(coldCompletion.Items.ToArray(), oldCompletion.Items.ToArray());
            retainedLease.Dispose();

            releaseCancellation = new ManualResetEventSlim(false);
            var enteredCancellation = controller.ArmBlockOnce(releaseCancellation);
            var canceledOverlay = fixedOverlay.WithFile("src/main.ts", brokenMain);
            var canceledWaiter = observer.Expect(4);
            await compileGate.WaitAsync();
            try
            {
                session.RequestCompile(
                    canceledOverlay,
                    forceCreate: false,
                    new Dictionary<string, OpenDocumentSnapshot>(),
                    new Dictionary<string, string>(),
                    [],
                    retireAfterCompile: false);
                session.RequestQueryAnalysis(session.LatestSequence);
            }
            finally
            {
                compileGate.Release();
            }
            await enteredCancellation.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(preparedAnalysis.IsDisposed);
            Assert.True(brokenGeneration.Snapshot.IsDisposed);

            var finalOverlay = fixedOverlay.WithFile(
                "src/main.ts",
                cleanMain + "\nexport const finalTail: number = 1;\n");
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
            Assert.Null(final.Error);
            Assert.False(canceledWaiter.IsCompleted, "The canceled syntax-error recovery unexpectedly published.");
            var finalOutcome = Assert.IsType<ProjectCompilationOutcome>(final.Outcome);
            Assert.Null(Assert.IsType<SemanticIncrementalGeneration>(finalOutcome.IncrementalGeneration).QueryIndex);
            Assert.False(preparedAtPublish[5].HasPrepared);

            controller.ArmThrowOnce();
            var diagnosticFallbackOverlay = finalOverlay.WithFile("src/main.ts", brokenMain);
            var diagnosticFallbackWaiter = observer.Expect(6);
            await compileGate.WaitAsync();
            try
            {
                session.RequestCompile(
                    diagnosticFallbackOverlay,
                    forceCreate: false,
                    new Dictionary<string, OpenDocumentSnapshot>(),
                    new Dictionary<string, string>(),
                    [],
                    retireAfterCompile: false);
                session.RequestQueryAnalysis(session.LatestSequence);
            }
            finally
            {
                compileGate.Release();
            }
            var diagnosticFallback = await diagnosticFallbackWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(diagnosticFallback.Error);
            var diagnosticFallbackOutcome = Assert.IsType<ProjectCompilationOutcome>(diagnosticFallback.Outcome);
            var diagnosticFallbackGeneration = Assert.IsType<SemanticIncrementalGeneration>(
                diagnosticFallbackOutcome.IncrementalGeneration);
            Assert.Null(diagnosticFallbackGeneration.QueryIndex);
            Assert.False(preparedAtPublish[6].HasPrepared);
            Assert.Contains(diagnosticFallbackGeneration.Result.FullDiagnostics, static diagnostic => diagnostic.Code == 1003);
            await AssertIncrementalColdParityAsync(
                workspace.Root,
                diagnosticFallbackOverlay,
                diagnosticFallbackGeneration.Result);
        }
        finally
        {
            releaseCancellation?.Set();
            if (session is not null)
            {
                session.Stop();
                try
                {
                    await session.Completion.WaitAsync(TimeSpan.FromSeconds(30));
                }
                catch (TimeoutException)
                {
                }
            }
        }
    }

    [Fact]
    public async Task LspProjectSession_IncrementalLocalSyntaxErrorWithoutQueryDoesNotRunQueryRecovery()
    {
        using var workspace = new TempWorkspace("host-lsp-local-no-query");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write(
            "src/model.ts",
            "export interface Account { id: number; name: string; active: boolean; }\n");
        const string cleanMain = """
            import { Account } from "./model";
            const account: Account = { id: 1, name: "Ada", active: true };
            account.id;
            account.name;
            """;
        var brokenMain = cleanMain.Replace("account.name;", "account.;", StringComparison.Ordinal);
        Assert.NotEqual(cleanMain, brokenMain);
        workspace.Write("src/main.ts", cleanMain);
        var mainPath = Path.Combine(workspace.Root, "src", "main.ts");

        var rawCounts = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        using var checkpointScope = CompilationFileSystem.Use(
            PhysicalFileSystem.Instance,
            CancellationToken.None,
            checkpoint => rawCounts.AddOrUpdate(checkpoint.ToString(), 1, static (_, value) => value + 1));
        var observer = new IncrementalSessionObserver();
        var preparedAtPublish = new ConcurrentDictionary<long, (bool HasPrepared, ProjectAnalysis? Analysis)>();
        using var compileGate = new SemaphoreSlim(1, 1);
        ProjectSession? session = null;
        try
        {
            session = new ProjectSession(
                Path.Combine(workspace.Root, "tsconfig.json"),
                compileGate,
                (compiledSession, request, outcome) =>
                {
                    preparedAtPublish[request.Sequence] = (
                        outcome.PreparedAnalysis is not null,
                        outcome.PreparedAnalysis);
                    observer.OnCompiled(compiledSession, request, outcome);
                },
                observer.OnFailed,
                static _ => { },
                incrementalDiagnostics: true,
                enableExperimentalLocalReuse: true);

            var baselineWaiter = observer.Expect(1);
            session.RequestCompile(
                FileOverlay.Empty,
                forceCreate: true,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            Assert.Null((await baselineWaiter.WaitAsync(TimeSpan.FromSeconds(30))).Error);

            rawCounts.Clear();
            var brokenOverlay = FileOverlay.Create(workspace.Root).WithFile("src/main.ts", brokenMain);
            var brokenWaiter = observer.Expect(2);
            session.RequestCompile(
                brokenOverlay,
                forceCreate: false,
                new Dictionary<string, OpenDocumentSnapshot>(),
                new Dictionary<string, string>(),
                [],
                retireAfterCompile: false);
            var broken = await brokenWaiter.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Null(broken.Error);
            var brokenOutcome = Assert.IsType<ProjectCompilationOutcome>(broken.Outcome);
            var brokenGeneration = Assert.IsType<SemanticIncrementalGeneration>(brokenOutcome.IncrementalGeneration);
            Assert.Null(brokenGeneration.QueryIndex);
            Assert.False(preparedAtPublish[2].HasPrepared);
            Assert.Equal(1, brokenGeneration.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.Equal(1, rawCounts.GetValueOrDefault(nameof(CompilationCheckpoint.SemanticCheckEntry)));
            Assert.Equal(0, rawCounts.GetValueOrDefault(nameof(CompilationCheckpoint.TopLevelStatements)));
            Assert.Equal(28, rawCounts.GetValueOrDefault(nameof(CompilationCheckpoint.ModuleBind)));
            Assert.True(rawCounts.GetValueOrDefault(nameof(CompilationCheckpoint.BundledLibraryLoad)) > 0);

            var position = FindTokenPosition(brokenMain, "account.;");
            var request = new CompletionRequest(
                mainPath,
                position.Line,
                position.Character + "account.".Length);
            using var lease = await session.AcquireAnalysisAsync(
                session.LatestSequence,
                CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.NotNull(lease);
            var completion = await lease!.CompletionAsync(request).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Contains(completion.Items, static item => item.Label == "active");
            Assert.Contains(completion.Items, static item => item.Label == "id");
            Assert.Contains(completion.Items, static item => item.Label == "name");
        }
        finally
        {
            if (session is not null)
            {
                session.Stop();
                try
                {
                    await session.Completion.WaitAsync(TimeSpan.FromSeconds(30));
                }
                catch (TimeoutException)
                {
                }
            }
        }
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

    private static string DiagnosticSequenceSignature(IEnumerable<Diagnostic> diagnostics) =>
        string.Join(
            "\n",
            diagnostics.Select(static diagnostic =>
                $"{diagnostic.FilePath}|{diagnostic.Span.Start}|{diagnostic.Span.Length}|{diagnostic.Severity}|{diagnostic.Code}|{diagnostic.Message}"));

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
