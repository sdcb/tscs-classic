using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

[Collection("SerializedStress")]
public sealed class CompilationCancellationCheckpointTests
{
    [Fact]
    public async Task CancellationDuringCompilation_CheckpointBarrierCancelsRestoresScopeAndReleasesLease()
    {
        using var workspace = new TempWorkspace("checkpoint-cancel");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"noLib":true,"noEmit":true,"strict":true},"files":["main.ts"]}
            """);
        var source = new StringBuilder(1024);
        // noLib skips semantic checking unless all required core globals are declared.
        source.Append("interface Array {}\n")
            .Append("interface Boolean {}\n")
            .Append("interface CallableFunction {}\n")
            .Append("interface Function {}\n")
            .Append("interface IArguments {}\n")
            .Append("interface NewableFunction {}\n")
            .Append("interface Number {}\n")
            .Append("interface Object {}\n")
            .Append("interface RegExp {}\n")
            .Append("interface String {}\n");
        for (var index = 0; index < 502; index++)
        {
            source.Append("type T").Append(index).Append(" = number;\n");
        }

        workspace.Write("main.ts", source.ToString());

        using var cancellation = new CancellationTokenSource();
        using var release = new ManualResetEventSlim(false);
        var entered = new TaskCompletionSource<CheckpointObservation>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var phase = 0;
        var semanticCheckpoints = 0;
        var topLevelCheckpoints = 0;
        var cancellationObservedAfterRelease = 0;

        void Observe(CompilationCheckpoint checkpoint)
        {
            if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint))
            {
                Interlocked.Increment(ref semanticCheckpoints);
                return;
            }

            if (checkpoint != CompilationCheckpoint.TopLevelStatements)
            {
                return;
            }

            var ordinal = Interlocked.Increment(ref topLevelCheckpoints);
            if (Volatile.Read(ref phase) == 0 || ordinal != 1)
            {
                return;
            }

            entered.TrySetResult(new CheckpointObservation(
                CompilationFileSystem.Current,
                CompilationFileSystem.CancellationToken,
                CompilationFileSystem.CancellationToken.IsCancellationRequested));
            if (!release.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("Compilation checkpoint barrier was not released.");
            }

            Volatile.Write(
                ref cancellationObservedAfterRelease,
                CompilationFileSystem.CancellationToken.IsCancellationRequested ? 1 : 0);
        }

        var outerFileSystem = new MarkerFileSystem();
        using var outerCancellation = new CancellationTokenSource();
        Task<CompilationResult> compilation;
        using (CompilationFileSystem.Use(outerFileSystem, outerCancellation.Token, Observe))
        {
            using var snapshot = ProjectSnapshot.Create(workspace.Root);
            Assert.Equal(1, Volatile.Read(ref semanticCheckpoints));
            Assert.Equal(2, Volatile.Read(ref topLevelCheckpoints));

            Interlocked.Exchange(ref semanticCheckpoints, 0);
            Interlocked.Exchange(ref topLevelCheckpoints, 0);
            Volatile.Write(ref phase, 1);

            compilation = snapshot.CompileAsync(emit: false, cancellationToken: cancellation.Token);
            Assert.Equal(1, snapshot.ActiveLeaseCount);

            try
            {
                var winner = await Task.WhenAny(entered.Task, compilation);
                Assert.Same(entered.Task, winner);
                Assert.False(
                    compilation.IsCompleted,
                    "Compilation completed before reaching the cancellation checkpoint.");

                var observation = await entered.Task;
                Assert.Same(snapshot.FileSystem, observation.FileSystem);
                Assert.Equal(cancellation.Token, observation.CancellationToken);
                Assert.False(observation.WasCancellationRequested);

                cancellation.Cancel();
                Assert.False(
                    compilation.IsCompleted,
                    "Compilation completed while the checkpoint barrier was held.");
            }
            finally
            {
                release.Set();
            }

            var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => compilation);
            Assert.Equal(cancellation.Token, exception.CancellationToken);
            Assert.Equal(1, Volatile.Read(ref cancellationObservedAfterRelease));
            Assert.Equal(1, Volatile.Read(ref semanticCheckpoints));
            Assert.Equal(1, Volatile.Read(ref topLevelCheckpoints));
            Assert.Equal(0, snapshot.ActiveLeaseCount);
            Assert.False(snapshot.IsDisposeRequested);
            Assert.False(snapshot.IsDisposed);

            // The canceled operation must release its lease without poisoning the snapshot.
            using (var lease = snapshot.AcquireLease())
            {
                Assert.Same(snapshot, lease.Snapshot);
                Assert.False(lease.IsDisposed);
            }

            Assert.Equal(0, snapshot.ActiveLeaseCount);
            Assert.Single(snapshot.ModulePaths);

            Assert.Same(outerFileSystem, CompilationFileSystem.Current);
            Assert.Equal(outerCancellation.Token, CompilationFileSystem.CancellationToken);
        }

        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
        Assert.Equal(CancellationToken.None, CompilationFileSystem.CancellationToken);
    }

    private sealed record CheckpointObservation(
        IFileSystem FileSystem,
        CancellationToken CancellationToken,
        bool WasCancellationRequested);

    private sealed class MarkerFileSystem : IFileSystem
    {
        public bool FileExists(string path) => throw UnexpectedUse();

        public bool DirectoryExists(string path) => throw UnexpectedUse();

        public byte[] ReadAllBytes(string path) => throw UnexpectedUse();

        public IEnumerable<string> EnumerateFiles(string directory) => throw UnexpectedUse();

        public IEnumerable<string> EnumerateDirectories(string directory) => throw UnexpectedUse();

        private static InvalidOperationException UnexpectedUse() =>
            new("The outer test file system must not be used during snapshot compilation.");
    }

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-cancellation-checkpoint",
                label,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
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
