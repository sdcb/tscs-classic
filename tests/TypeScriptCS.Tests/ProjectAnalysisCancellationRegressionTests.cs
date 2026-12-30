using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Lsp;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class ProjectAnalysisCancellationRegressionTests
{
    private const int HeavyStatementCount = 2048;
    private const string BaseMain = "const value: number = 1;\nvalue;\n";

    [Fact]
    public async Task ParseCancellationStopsBeforeBindAndRestoresOuterCompilationScope()
    {
        using var workspace = new TemporaryWorkspace("parse-cancel");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts", "src/model.ts"));
        workspace.Write("src/model.ts", "export const value: number = 1;\n");
        var mainPath = workspace.PathOf("src/main.ts");
        var heavySource = BuildHeavyMain("import { value } from \"./model\";\nconst current: number = value;\n");
        workspace.Write("src/main.ts", heavySource);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var normalDiagnostics = DescribeDiagnostics(snapshot.CompileSnapshot(emit: false).Diagnostics);
        using var cancellation = new CancellationTokenSource();
        using var outerCancellation = new CancellationTokenSource();
        var outerFileSystem = new MarkerFileSystem();
        var fullParseHits = 0;
        var fullBindHits = 0;
        var invalidNormalScope = 0;
        var normalOuterToken = outerCancellation.Token;

        void ObserveNormal(CompilationCheckpoint checkpoint)
        {
            if (checkpoint == CompilationCheckpoint.ModuleParse)
            {
                Interlocked.Increment(ref fullParseHits);
            }
            else if (checkpoint == CompilationCheckpoint.ModuleBind)
            {
                Interlocked.Increment(ref fullBindHits);
            }

            if (!ReferenceEquals(CompilationFileSystem.Current, snapshot.FileSystem) ||
                CompilationFileSystem.CancellationToken != CancellationToken.None)
            {
                Interlocked.Increment(ref invalidNormalScope);
            }
        }

        using (CompilationFileSystem.Use(outerFileSystem, normalOuterToken, ObserveNormal))
        {
            using var fullAnalysis = await ProjectAnalysis.CreateAsync(snapshot);
            Assert.Equal(normalDiagnostics, DescribeDiagnostics(fullAnalysis.Diagnostics));
        }

        Assert.True(Volatile.Read(ref fullParseHits) > 10, "Uncancelled heavy analysis did not traverse parse checkpoints.");
        Assert.True(Volatile.Read(ref fullBindHits) > 0, "Uncancelled analysis did not traverse bind checkpoints.");
        Assert.Equal(0, invalidNormalScope);

        using var release = new ManualResetEventSlim(false);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var parseHits = 0;
        var bindHits = 0;
        var semanticHits = 0;
        var topLevelHits = 0;
        var invalidInnerScope = 0;

        void ObserveCanceled(CompilationCheckpoint checkpoint)
        {
            if (!ReferenceEquals(CompilationFileSystem.Current, snapshot.FileSystem) ||
                CompilationFileSystem.CancellationToken != cancellation.Token)
            {
                Interlocked.Increment(ref invalidInnerScope);
            }

            switch (checkpoint)
            {
                case CompilationCheckpoint.ModuleParse:
                    if (Interlocked.Increment(ref parseHits) == 1)
                    {
                        entered.TrySetResult();
                        if (!release.Wait(TimeSpan.FromSeconds(10)))
                        {
                            throw new TimeoutException("Parser cancellation checkpoint was not released.");
                        }
                    }

                    break;
                case CompilationCheckpoint.ModuleBind:
                    Interlocked.Increment(ref bindHits);
                    break;
                case CompilationCheckpoint.SemanticCheckEntry:
                case CompilationCheckpoint.BundledLibrarySemanticCheckEntry:
                    Interlocked.Increment(ref semanticHits);
                    break;
                case CompilationCheckpoint.TopLevelStatements:
                    Interlocked.Increment(ref topLevelHits);
                    break;
            }
        }

        using (var outerScope = CompilationFileSystem.Use(outerFileSystem, normalOuterToken, ObserveCanceled))
        {
            var createTask = ProjectAnalysis.CreateAsync(snapshot, cancellation.Token);
            try
            {
                var winner = await Task.WhenAny(entered.Task, createTask);
                Assert.Same(entered.Task, winner);
                Assert.False(createTask.IsCompleted);
                cancellation.Cancel();
                Assert.False(createTask.IsCompleted);
            }
            finally
            {
                release.Set();
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => createTask);
            Assert.Same(outerFileSystem, CompilationFileSystem.Current);
            Assert.Equal(normalOuterToken, CompilationFileSystem.CancellationToken);
        }

        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
        Assert.Equal(CancellationToken.None, CompilationFileSystem.CancellationToken);
        Assert.Equal(1, Volatile.Read(ref parseHits));
        Assert.Equal(0, Volatile.Read(ref bindHits));
        Assert.Equal(0, Volatile.Read(ref semanticHits));
        Assert.Equal(0, Volatile.Read(ref topLevelHits));
        Assert.Equal(0, invalidInnerScope);
        Assert.Equal(0, snapshot.ActiveLeaseCount);
        Assert.False(snapshot.IsDisposeRequested);

        using var reopened = await ProjectAnalysis.CreateAsync(snapshot);
        Assert.Equal(normalDiagnostics, DescribeDiagnostics(reopened.Diagnostics));
        using var lease = reopened.AcquireLease();
        var hover = await lease.HoverAsync(new HoverRequest(mainPath, Line: 1, Character: 7));
        Assert.NotNull(hover);
        Assert.Equal("current: number", hover!.PlainText);
    }

    [Fact]
    public async Task BindCancellationStopsBeforeCheckAndPreservesOldLeaseAndConcurrentReopen()
    {
        using var workspace = new TemporaryWorkspace("bind-cancel");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", BaseMain);
        var mainPath = workspace.PathOf("src/main.ts");
        var heavyOverlay = FileOverlay.Create().WithFile(mainPath, BuildHeavyMain(BaseMain));

        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        using var heavySnapshot = baseSnapshot.Update(heavyOverlay, CancellationToken.None);
        using var oldAnalysis = await ProjectAnalysis.CreateAsync(baseSnapshot);
        using var oldLease = oldAnalysis.AcquireLease();
        var request = new HoverRequest(mainPath, Line: 0, Character: 7);
        Assert.Equal("value: number", (await oldLease.HoverAsync(request))?.PlainText);

        using var cancellation = new CancellationTokenSource();
        using var release = new ManualResetEventSlim(false);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var parseHits = 0;
        var bindHits = 0;
        var semanticHits = 0;
        var topLevelHits = 0;
        var invalidScope = 0;
        const int CancelOnBindHit = 50;

        void Observe(CompilationCheckpoint checkpoint)
        {
            if (!ReferenceEquals(CompilationFileSystem.Current, heavySnapshot.FileSystem) ||
                CompilationFileSystem.CancellationToken != cancellation.Token)
            {
                Interlocked.Increment(ref invalidScope);
            }

            switch (checkpoint)
            {
                case CompilationCheckpoint.ModuleParse:
                    Interlocked.Increment(ref parseHits);
                    break;
                case CompilationCheckpoint.ModuleBind:
                    if (Interlocked.Increment(ref bindHits) == CancelOnBindHit)
                    {
                        entered.TrySetResult();
                        if (!release.Wait(TimeSpan.FromSeconds(10)))
                        {
                            throw new TimeoutException("Binder cancellation checkpoint was not released.");
                        }
                    }

                    break;
                case CompilationCheckpoint.SemanticCheckEntry:
                case CompilationCheckpoint.BundledLibrarySemanticCheckEntry:
                    Interlocked.Increment(ref semanticHits);
                    break;
                case CompilationCheckpoint.TopLevelStatements:
                    Interlocked.Increment(ref topLevelHits);
                    break;
            }
        }

        var outerFileSystem = new MarkerFileSystem();
        using (CompilationFileSystem.Use(outerFileSystem, CancellationToken.None, Observe))
        {
            var createTask = ProjectAnalysis.CreateAsync(heavySnapshot, cancellation.Token);
            try
            {
                var winner = await Task.WhenAny(entered.Task, createTask);
                Assert.Same(entered.Task, winner);
                Assert.False(createTask.IsCompleted);

                var concurrentOldLease = Task.Run(async () =>
                {
                    for (var index = 0; index < 8; index++)
                    {
                        var result = await oldLease.HoverAsync(request);
                        Assert.Equal("value: number", result?.PlainText);
                    }
                });
                await concurrentOldLease.WaitAsync(TimeSpan.FromSeconds(10));

                cancellation.Cancel();
                Assert.False(createTask.IsCompleted);
            }
            finally
            {
                release.Set();
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => createTask);
            Assert.Same(outerFileSystem, CompilationFileSystem.Current);
            Assert.Equal(CancellationToken.None, CompilationFileSystem.CancellationToken);
        }

        Assert.Equal(CancelOnBindHit, Volatile.Read(ref bindHits));
        Assert.True(Volatile.Read(ref parseHits) > 0, "Bind cancellation did not run after parsing.");
        Assert.Equal(0, Volatile.Read(ref semanticHits));
        Assert.Equal(0, Volatile.Read(ref topLevelHits));
        Assert.Equal(0, invalidScope);
        Assert.Equal(1, baseSnapshot.ActiveLeaseCount);
        Assert.Equal(0, heavySnapshot.ActiveLeaseCount);

        Assert.Equal("value: number", (await oldLease.HoverAsync(request))?.PlainText);
        using var reopened = await ProjectAnalysis.CreateAsync(heavySnapshot);
        using var reopenedLease = reopened.AcquireLease();
        var concurrentQueries = Enumerable.Range(0, 16)
            .Select(_ => Task.Run(async () => (await reopenedLease.HoverAsync(request))?.PlainText))
            .ToArray();
        var results = await Task.WhenAll(concurrentQueries);
        Assert.All(results, static result => Assert.Equal("value: number", result));
        Assert.Equal(1, reopened.GetDiagnostics().PeakConcurrentQueryCount);
        Assert.Equal(16, reopened.GetDiagnostics().CompletedQueryCount);
    }

    [Fact]
    public async Task PreCanceledAnalysisDoesNoWorkAndRepeatedCompilationKeepsDiagnostics()
    {
        using var workspace = new TemporaryWorkspace("pre-canceled-diagnostics");
        workspace.Write("tsconfig.json", CreateConfig("src/a.ts", "src/b.ts"));
        workspace.Write("src/a.ts", BuildHeavyMain("const bad: number = \"wrong\";\n"));
        workspace.Write("src/b.ts", "import { bad } from \"./a\";\nexport const copy = bad;\n");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var normalDiagnostics = DescribeDiagnostics(snapshot.CompileSnapshot(emit: false).Diagnostics);
        Assert.Contains(normalDiagnostics, static diagnostic => diagnostic.Contains("|2322|", StringComparison.Ordinal));

        var checkpointHits = 0;
        void Observe(CompilationCheckpoint _) => Interlocked.Increment(ref checkpointHits);
        var outerFileSystem = new MarkerFileSystem();
        using var preCanceled = new CancellationTokenSource();
        preCanceled.Cancel();
        using (CompilationFileSystem.Use(outerFileSystem, preCanceled.Token, Observe))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => ProjectAnalysis.CreateAsync(snapshot, preCanceled.Token));
            Assert.Same(outerFileSystem, CompilationFileSystem.Current);
            Assert.Equal(preCanceled.Token, CompilationFileSystem.CancellationToken);
        }

        Assert.Equal(0, Volatile.Read(ref checkpointHits));
        Assert.Equal(0, snapshot.ActiveLeaseCount);

        using var cancellation = new CancellationTokenSource();
        var parseChecks = 0;
        void CancelOnParse(CompilationCheckpoint checkpoint)
        {
            if (checkpoint == CompilationCheckpoint.ModuleParse &&
                Interlocked.Increment(ref parseChecks) == 2)
            {
                cancellation.Cancel();
            }
        }

        using (CompilationFileSystem.Use(outerFileSystem, CancellationToken.None, CancelOnParse))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => ProjectAnalysis.CreateAsync(snapshot, cancellation.Token));
        }

        Assert.True(Volatile.Read(ref parseChecks) >= 2);
        Assert.Equal(0, snapshot.ActiveLeaseCount);

        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        Assert.Equal(normalDiagnostics, DescribeDiagnostics(analysis.Diagnostics));
        using var lease = analysis.AcquireLease();
        var badStart = Utf16IndexOf("const bad: number = \"wrong\";", "bad");
        var hover = await lease.HoverAsync(new HoverRequest(workspace.PathOf("src/a.ts"), 0, badStart + 1));
        Assert.NotNull(hover);
        Assert.Equal("bad: number", hover!.PlainText);
    }

    [Fact]
    public async Task ProjectSessionCancellationReleasesAnalysisGateAndReopensAfterHeavyEdit()
    {
        using var workspace = new TemporaryWorkspace("session-cancel-reopen");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", BaseMain);
        var configPath = workspace.PathOf("tsconfig.json");
        var mainPath = workspace.PathOf("src/main.ts");
        var request = new HoverRequest(mainPath, Line: 0, Character: 7);
        var compileGate = new SemaphoreSlim(1, 1);
        var firstPublished = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondPublished = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publicationCount = 0;
        ProjectSession? session = null;
        try
        {
            session = new ProjectSession(
                configPath,
                compileGate,
                (_, compileRequest, _, _) =>
                {
                    var publication = Interlocked.Increment(ref publicationCount);
                    (publication == 1 ? firstPublished : secondPublished).TrySetResult(compileRequest.Sequence);
                },
                (_, _, exception) =>
                {
                    if (Volatile.Read(ref publicationCount) == 0)
                    {
                        firstPublished.TrySetException(exception);
                    }
                    else
                    {
                        secondPublished.TrySetException(exception);
                    }
                },
                static _ => { });

            session.RequestCompile(
                FileOverlay.Empty,
                forceCreate: true,
                openDocuments: new Dictionary<string, OpenDocumentSnapshot>(),
                knownUris: new Dictionary<string, string>(),
                affectedPaths: Array.Empty<string>(),
                retireAfterCompile: false);
            var firstSequence = await firstPublished.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var firstLease = Assert.IsType<ProjectAnalysisLease>(
                await session.AcquireAnalysisAsync(firstSequence, CancellationToken.None));
            try
            {
                Assert.Equal("value: number", (await firstLease.HoverAsync(request))?.PlainText);

                var heavyOverlay = FileOverlay.Create().WithFile(mainPath, BuildHeavyMain(BaseMain));
                session.RequestCompile(
                    heavyOverlay,
                    forceCreate: false,
                    openDocuments: new Dictionary<string, OpenDocumentSnapshot>(),
                    knownUris: new Dictionary<string, string>(),
                    affectedPaths: [mainPath],
                    retireAfterCompile: false);
                var secondSequence = await secondPublished.Task.WaitAsync(TimeSpan.FromSeconds(30));

                using var cancellation = new CancellationTokenSource();
                using var release = new ManualResetEventSlim(false);
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var invalidScope = 0;
                var outerFileSystem = new MarkerFileSystem();

                void Observe(CompilationCheckpoint checkpoint)
                {
                    if (ReferenceEquals(CompilationFileSystem.Current, outerFileSystem) ||
                        ReferenceEquals(CompilationFileSystem.Current, PhysicalFileSystem.Instance) ||
                        CompilationFileSystem.CancellationToken != cancellation.Token)
                    {
                        Interlocked.Increment(ref invalidScope);
                    }

                    if (checkpoint == CompilationCheckpoint.ModuleParse)
                    {
                        entered.TrySetResult();
                        if (!release.Wait(TimeSpan.FromSeconds(10)))
                        {
                            throw new TimeoutException("Session query cancellation checkpoint was not released.");
                        }
                    }
                }

                using (CompilationFileSystem.Use(outerFileSystem, CancellationToken.None, Observe))
                {
                    var acquireTask = session.AcquireAnalysisAsync(secondSequence, cancellation.Token);
                    try
                    {
                        var winner = await Task.WhenAny(entered.Task, acquireTask);
                        Assert.Same(entered.Task, winner);
                        Assert.False(acquireTask.IsCompleted);
                        Assert.Equal("value: number", (await firstLease.HoverAsync(request))?.PlainText);
                        cancellation.Cancel();
                        Assert.False(acquireTask.IsCompleted);
                    }
                    finally
                    {
                        release.Set();
                    }

                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquireTask);
                    Assert.Same(outerFileSystem, CompilationFileSystem.Current);
                    Assert.Equal(CancellationToken.None, CompilationFileSystem.CancellationToken);
                }

                Assert.Equal(0, invalidScope);
                var reopenedLease = Assert.IsType<ProjectAnalysisLease>(
                    await session.AcquireAnalysisAsync(secondSequence, CancellationToken.None));
                using (reopenedLease)
                {
                    Assert.Equal("value: number", (await reopenedLease.HoverAsync(request))?.PlainText);
                }
            }
            finally
            {
                firstLease.Dispose();
            }
        }
        finally
        {
            session?.Stop();
            if (session is not null)
            {
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(15));
            }

            compileGate.Dispose();
        }
    }

    [Fact]
    public async Task HeavyDidChangeCompilationCancelsAtParseAndPublishesFollowingEdit()
    {
        using var workspace = new TemporaryWorkspace("heavy-did-change");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", BaseMain);
        var configPath = workspace.PathOf("tsconfig.json");
        var mainPath = workspace.PathOf("src/main.ts");
        var compileGate = new SemaphoreSlim(1, 1);
        using var release = new ManualResetEventSlim(false);
        var heavyEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialPublished = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var restoredPublished = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publicationCount = 0;
        var blockNextParse = 0;
        var heavyContinueHits = 0;
        var invalidScope = 0;
        CancellationToken heavyToken = default;
        var outerFileSystem = new MarkerFileSystem();
        ProjectSession? session = null;

        void Observe(CompilationCheckpoint checkpoint)
        {
            if (ReferenceEquals(CompilationFileSystem.Current, outerFileSystem) ||
                ReferenceEquals(CompilationFileSystem.Current, PhysicalFileSystem.Instance) ||
                CompilationFileSystem.CancellationToken == CancellationToken.None)
            {
                Interlocked.Increment(ref invalidScope);
            }

            if (checkpoint != CompilationCheckpoint.ModuleParse)
            {
                if (heavyToken != default && CompilationFileSystem.CancellationToken == heavyToken)
                {
                    Interlocked.Increment(ref heavyContinueHits);
                }

                return;
            }

            if (Interlocked.Exchange(ref blockNextParse, 0) == 1)
            {
                heavyToken = CompilationFileSystem.CancellationToken;
                heavyEntered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                {
                    throw new TimeoutException("Heavy didChange cancellation checkpoint was not released.");
                }

                return;
            }

            if (heavyToken != default && CompilationFileSystem.CancellationToken == heavyToken)
            {
                Interlocked.Increment(ref heavyContinueHits);
            }
        }

        try
        {
            using (CompilationFileSystem.Use(outerFileSystem, CancellationToken.None, Observe))
            {
                session = new ProjectSession(
                    configPath,
                    compileGate,
                    (_, request, _, _) =>
                    {
                        if (Interlocked.Increment(ref publicationCount) == 1)
                        {
                            initialPublished.TrySetResult(request.Sequence);
                        }
                        else
                        {
                            restoredPublished.TrySetResult(request.Sequence);
                        }
                    },
                    (_, _, exception) =>
                    {
                        if (Volatile.Read(ref publicationCount) == 0)
                        {
                            initialPublished.TrySetException(exception);
                        }
                        else
                        {
                            restoredPublished.TrySetException(exception);
                        }
                    },
                    static _ => { });
            }

            session.RequestCompile(
                FileOverlay.Empty,
                forceCreate: true,
                openDocuments: new Dictionary<string, OpenDocumentSnapshot>(),
                knownUris: new Dictionary<string, string>(),
                affectedPaths: Array.Empty<string>(),
                retireAfterCompile: false);
            await initialPublished.Task.WaitAsync(TimeSpan.FromSeconds(30));

            Volatile.Write(ref blockNextParse, 1);
            var heavyOverlay = FileOverlay.Create().WithFile(mainPath, BuildHeavyMain(BaseMain));
            session.RequestCompile(
                heavyOverlay,
                forceCreate: false,
                openDocuments: new Dictionary<string, OpenDocumentSnapshot>(),
                knownUris: new Dictionary<string, string>(),
                affectedPaths: [mainPath],
                retireAfterCompile: false);
            await heavyEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            session.RequestCompile(
                FileOverlay.Empty,
                forceCreate: false,
                openDocuments: new Dictionary<string, OpenDocumentSnapshot>(),
                knownUris: new Dictionary<string, string>(),
                affectedPaths: [mainPath],
                retireAfterCompile: false);
            release.Set();

            var restoredSequence = await restoredPublished.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(2, Volatile.Read(ref publicationCount));
            Assert.Equal(0, Volatile.Read(ref heavyContinueHits));
            Assert.Equal(0, invalidScope);

            var lease = Assert.IsType<ProjectAnalysisLease>(
                await session.AcquireAnalysisAsync(restoredSequence, CancellationToken.None));
            using (lease)
            {
                var hover = await lease.HoverAsync(new HoverRequest(mainPath, Line: 0, Character: 7));
                Assert.Equal("value: number", hover?.PlainText);
            }
        }
        finally
        {
            release.Set();
            session?.Stop();
            if (session is not null)
            {
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(15));
            }

            compileGate.Dispose();
        }
    }

    private static string BuildHeavyMain(string prefix)
    {
        var builder = new System.Text.StringBuilder(prefix);
        if (builder.Length > 0 && builder[^1] != '\n')
        {
            builder.Append('\n');
        }

        for (var index = 0; index < HeavyStatementCount; index++)
        {
            builder.Append("const cancelFiller");
            builder.Append(index);
            builder.Append(": number = ");
            builder.Append(index);
            builder.Append(";\n");
        }

        return builder.ToString();
    }

    private static string[] DescribeDiagnostics(IEnumerable<Diagnostic> diagnostics) => diagnostics
        .Select(static diagnostic =>
            $"{diagnostic.FilePath}|{diagnostic.Span.Start}|{diagnostic.Span.Length}|{diagnostic.Severity}|{diagnostic.Code}|{diagnostic.Message}")
        .Order(StringComparer.Ordinal)
        .ToArray();

    private static int Utf16IndexOf(string line, string value)
    {
        var index = line.IndexOf(value, StringComparison.Ordinal);
        Assert.True(index >= 0, $"Expected '{value}' in '{line}'.");
        return index;
    }

    private static string CreateConfig(params string[] files)
    {
        var entries = string.Join(",\n", files.Select(static file => $"    \"{file}\""));
        return $$"""
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "lib": ["es2022"],
                "types": [],
                "strict": true,
                "noEmit": true
              },
              "files": [
            {{entries}}
              ]
            }
            """;
    }

    private sealed class MarkerFileSystem : IFileSystem
    {
        public bool FileExists(string path) => throw UnexpectedUse();

        public bool DirectoryExists(string path) => throw UnexpectedUse();

        public byte[] ReadAllBytes(string path) => throw UnexpectedUse();

        public IEnumerable<string> EnumerateFiles(string directory) => throw UnexpectedUse();

        public IEnumerable<string> EnumerateDirectories(string directory) => throw UnexpectedUse();

        private static InvalidOperationException UnexpectedUse() =>
            new("The outer test file system must not be used during project analysis creation.");
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public TemporaryWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-project-analysis-cancellation",
                label + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string relativePath, string content)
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
