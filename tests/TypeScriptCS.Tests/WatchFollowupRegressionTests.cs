using System.Collections;
using System.Reflection;
using System.Text;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

[CollectionDefinition("WatchConsole", DisableParallelization = true)]
public sealed class WatchConsoleCollectionDefinition
{
}

// The Watch host keeps its queue/watcher state machine private. These tests load the built
// shared Watch core assembly and exercise those exact runtime objects without adding a test seam to the
// product. The collection is non-parallel because two tests capture process-wide Console.Error.
[Collection("WatchConsole")]
public sealed class WatchFollowupRegressionTests
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Assembly WatchAssembly =
        Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "TypeScriptCS.Watch.Core.dll"));

    private static readonly Type ProgramType =
        WatchAssembly.GetType("TypeScriptCS.Watch.Program", throwOnError: true)!;

    private static readonly Type QueueType =
        ProgramType.GetNestedType("WatchEventQueue", BindingFlags.NonPublic)!;

    private static readonly Type WatchersType =
        ProgramType.GetNestedType("ProjectWatchers", BindingFlags.NonPublic)!;

    [Fact]
    public async Task WatchEventQueue_CoalescesBurstAndConsumesFullRebuildLatch()
    {
        var queue = CreateQueue();
        long finalVersion;
        try
        {
            var wait = WaitForChangeAsync(queue, handledVersion: 0, timeoutMs: 0, CancellationToken.None);
            Assert.False(wait.IsCompleted);

            for (var index = 0; index < 2500; index++)
            {
                Enqueue(queue, requiresFullRebuild: false);
            }

            Assert.True(await wait.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal(2500, GetQueueVersion(queue));
            var coalesced = MarkHandled(queue);
            Assert.Equal(2500, GetBatchVersion(coalesced));
            Assert.False(GetBatchRequiresFullRebuild(coalesced));

            Enqueue(queue, requiresFullRebuild: true);
            for (var index = 0; index < 10; index++)
            {
                Enqueue(queue, requiresFullRebuild: false);
            }

            finalVersion = GetQueueVersion(queue);
            Assert.Equal(2511, finalVersion);
            var overflow = MarkHandled(queue);
            Assert.Equal(finalVersion, GetBatchVersion(overflow));
            Assert.True(GetBatchRequiresFullRebuild(overflow));

            var cleared = MarkHandled(queue);
            Assert.Equal(finalVersion, GetBatchVersion(cleared));
            Assert.False(GetBatchRequiresFullRebuild(cleared));
        }
        finally
        {
            ((IDisposable)queue).Dispose();
        }

        Assert.False(await WaitForChangeAsync(queue, finalVersion, timeoutMs: 0, CancellationToken.None));
        Enqueue(queue, requiresFullRebuild: true);
        Assert.Equal(finalVersion, GetQueueVersion(queue));
    }

    [Fact]
    public async Task WatchEventQueue_WaitForChangeAsync_TimeoutAndCancellationLeaveNoStaleWaiter()
    {
        var queue = CreateQueue();
        try
        {
            Assert.False(await WaitForChangeAsync(queue, handledVersion: 0, timeoutMs: 10, CancellationToken.None));
            Enqueue(queue, requiresFullRebuild: false);
            Assert.Equal(1, GetQueueVersion(queue));
            var handled = MarkHandled(queue);
            Assert.Equal(1, GetBatchVersion(handled));

            using var cancellation = new CancellationTokenSource();
            var pending = WaitForChangeAsync(queue, GetQueueVersion(queue), timeoutMs: 0, cancellation.Token);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

            Enqueue(queue, requiresFullRebuild: false);
            Assert.Equal(2, GetQueueVersion(queue));
            Assert.True(await WaitForChangeAsync(queue, handledVersion: 1, timeoutMs: 0, CancellationToken.None));
        }
        finally
        {
            ((IDisposable)queue).Dispose();
        }
    }

    [Fact]
    public void ProjectWatchers_SetRoot_RebuildsInvalidatedRootAndReusesHealthyRoot()
    {
        using var temp = new TempDirectory();
        var queue = CreateQueue();
        var watchers = CreateWatchers(queue);
        try
        {
            SetRoot(watchers, temp.Root);
            var rootField = WatchersType.GetField("_rootWatcher", AnyInstance)!;
            var healthy = rootField.GetValue(watchers);
            Assert.NotNull(healthy);

            SetRoot(watchers, temp.Root);
            Assert.Same(healthy, rootField.GetValue(watchers));

            healthy!.GetType().GetMethod("Invalidate", AnyInstance)!.Invoke(healthy, null);
            Assert.True((bool)healthy.GetType().GetProperty("IsInvalidated", AnyInstance)!.GetValue(healthy)!);

            SetRoot(watchers, temp.Root);
            var rebuilt = rootField.GetValue(watchers);
            Assert.NotNull(rebuilt);
            Assert.NotSame(healthy, rebuilt);
            Assert.False((bool)rebuilt!.GetType().GetProperty("IsInvalidated", AnyInstance)!.GetValue(rebuilt)!);
        }
        finally
        {
            ((IDisposable)watchers).Dispose();
            ((IDisposable)queue).Dispose();
        }
    }

    [Fact]
    public void FormatDiagnostic_WhenCapturedTsconfigWasDeleted_UsesSnapshotBytes()
    {
        using var temp = new TempDirectory();
        var project = Path.Combine(temp.Root, "project");
        Directory.CreateDirectory(Path.Combine(project, "src"));
        var tsconfigPath = Path.Combine(project, "tsconfig.json");
        var tsconfig = "{\n  \"compilerOptions\": {\n    \"strict\": true,\n    \"noEmit\": true\n  },\n  \"include\": [\"src\"]\n}\n";
        File.WriteAllText(tsconfigPath, tsconfig, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.WriteAllText(
            Path.Combine(project, "src", "a.ts"),
            "export const x: number = 1;\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        using var snapshot = ProjectSnapshot.CreateForDiagnostics(project).Snapshot;
        File.Delete(tsconfigPath);
        Assert.False(File.Exists(tsconfigPath));

        var offset = tsconfig.IndexOf("strict", StringComparison.Ordinal);
        var line = 1;
        var lastLineStart = 0;
        for (var index = 0; index < offset; index++)
        {
            if (tsconfig[index] == '\n')
            {
                line++;
                lastLineStart = index + 1;
            }
        }

        var character = offset - lastLineStart + 1;
        var diagnostic = new Diagnostic(
            tsconfigPath,
            new TextSpan(offset, 6),
            DiagnosticSeverity.Error,
            9999,
            "probe");
        var sources = new Dictionary<string, SourceText>(StringComparer.OrdinalIgnoreCase);
        var formatted = (string)ProgramType.GetMethod("FormatDiagnostic", AnyStatic)!
            .Invoke(null, new object?[] { diagnostic, snapshot, sources })!;

        Assert.Equal($"tsconfig.json({line},{character}): error TS9999: probe", formatted);
    }

    [Fact]
    public async Task ProjectWatchers_Reconcile_WatchesIntermediateDirectoryCreatedAfterCapture()
    {
        using var temp = new TempDirectory();
        var project = Path.Combine(temp.Root, "project");
        Directory.CreateDirectory(Path.Combine(project, "src"));
        File.WriteAllText(
            Path.Combine(project, "tsconfig.json"),
            "{\"compilerOptions\":{\"target\":\"ES2022\",\"module\":\"ESNext\",\"strict\":true,\"noEmit\":true},\"include\":[\"src\"]}");
        File.WriteAllText(
            Path.Combine(project, "src", "main.ts"),
            "import { outside } from \"../../missingA/missingB/outside\";\nexport const v = outside;\n");

        using var snapshot = ProjectSnapshot.CreateForDiagnostics(project).Snapshot;
        // Only the first missing directory exists by the time Reconcile installs watchers, so the
        // subscription must move there and stay able to observe the next missing path segment.
        Directory.CreateDirectory(Path.Combine(temp.Root, "missingA"));
        var queue = CreateQueue();
        var watchers = CreateWatchers(queue);
        try
        {
            Reconcile(watchers, snapshot);
            Assert.Equal(0, GetQueueVersion(queue));

            var missingB = Path.Combine(temp.Root, "missingA", "missingB");
            Directory.CreateDirectory(missingB);
            File.WriteAllText(
                Path.Combine(missingB, "outside.ts"),
                "export const outside: number = 1;\n");
            Assert.True(await WaitForChangeAsync(queue, handledVersion: 0, timeoutMs: 5000, CancellationToken.None));
            Assert.True(GetQueueVersion(queue) > 0);
        }
        finally
        {
            ((IDisposable)watchers).Dispose();
            ((IDisposable)queue).Dispose();
        }
    }

    [Fact]
    public void ProjectWatchers_Reconcile_ReenqueuesWhenPositiveExternalFileChangesAfterCapture()
    {
        using var temp = new TempDirectory();
        var project = Path.Combine(temp.Root, "project");
        var shared = Path.Combine(temp.Root, "shared");
        Directory.CreateDirectory(Path.Combine(project, "src"));
        Directory.CreateDirectory(shared);
        File.WriteAllText(
            Path.Combine(project, "tsconfig.json"),
            "{\"compilerOptions\":{\"target\":\"ES2022\",\"module\":\"ESNext\",\"strict\":true,\"noEmit\":true},\"include\":[\"src\"]}");
        File.WriteAllText(
            Path.Combine(project, "src", "main.ts"),
            "import { outside } from \"../../shared/outside\";\nexport const v: number = outside;\n");
        var outside = Path.Combine(shared, "outside.ts");
        File.WriteAllText(outside, "export const outside: number = 1;\n");

        using var snapshot = ProjectSnapshot.CreateForDiagnostics(project).Snapshot;
        var baselineQueue = CreateQueue();
        var baselineWatchers = CreateWatchers(baselineQueue);
        try
        {
            Reconcile(baselineWatchers, snapshot);
            Assert.Equal(0, GetQueueVersion(baselineQueue));
        }
        finally
        {
            ((IDisposable)baselineWatchers).Dispose();
            ((IDisposable)baselineQueue).Dispose();
        }

        File.WriteAllText(outside, "export const outside: number = 2;\n");
        var raceQueue = CreateQueue();
        var raceWatchers = CreateWatchers(raceQueue);
        try
        {
            Reconcile(raceWatchers, snapshot);
            Assert.True(GetQueueVersion(raceQueue) > 0);
        }
        finally
        {
            ((IDisposable)raceWatchers).Dispose();
            ((IDisposable)raceQueue).Dispose();
        }
    }

    [Fact]
    public async Task ProjectWatchers_Reconcile_DetectsExternalConfigDirectoryReplacement()
    {
        using var temp = new TempDirectory();
        var project = Path.Combine(temp.Root, "project");
        var shared = Path.Combine(temp.Root, "shared");
        Directory.CreateDirectory(Path.Combine(project, "src"));
        Directory.CreateDirectory(shared);
        File.WriteAllText(
            Path.Combine(project, "tsconfig.json"),
            "{\"extends\":\"../shared/base.json\",\"compilerOptions\":{\"target\":\"ES2022\",\"module\":\"ESNext\",\"moduleResolution\":\"bundler\",\"strict\":true,\"noEmit\":true},\"include\":[\"src\"]}");
        File.WriteAllText(
            Path.Combine(project, "src", "main.ts"),
            "export const value: number = 1;\n");
        File.WriteAllText(
            Path.Combine(shared, "base.json"),
            "{\"compilerOptions\":{\"strict\":true}}");

        using var snapshot = ProjectSnapshot.CreateForDiagnostics(project).Snapshot;
        var queue = CreateQueue();
        var watchers = CreateWatchers(queue);
        try
        {
            Reconcile(watchers, snapshot);
            Assert.Equal(0, GetQueueVersion(queue));

            File.WriteAllText(Path.Combine(temp.Root, "unrelated.txt"), "ignored");
            Assert.False(await WaitForChangeAsync(queue, handledVersion: 0, timeoutMs: 200, CancellationToken.None));

            Directory.Move(shared, Path.Combine(temp.Root, "shared-old"));
            Assert.True(await WaitForChangeAsync(queue, handledVersion: 0, timeoutMs: 5000, CancellationToken.None));
            Assert.True(GetQueueVersion(queue) > 0);

            var replacementVersion = GetBatchVersion(MarkHandled(queue));
            Directory.CreateDirectory(shared);
            File.WriteAllText(
                Path.Combine(shared, "base.json"),
                "{\"compilerOptions\":{\"strict\":false}}");
            Assert.True(await WaitForChangeAsync(
                queue,
                handledVersion: replacementVersion,
                timeoutMs: 5000,
                CancellationToken.None));

            using var replacedSnapshot = ProjectSnapshot.CreateForDiagnostics(project).Snapshot;
            Reconcile(watchers, replacedSnapshot);
            var quietVersion = GetBatchVersion(MarkHandled(queue));
            File.WriteAllText(
                Path.Combine(shared, "base.json"),
                "{\"compilerOptions\":{\"strict\":true}}");
            Assert.True(await WaitForChangeAsync(
                queue,
                handledVersion: quietVersion,
                timeoutMs: 5000,
                CancellationToken.None));
        }
        finally
        {
            ((IDisposable)watchers).Dispose();
            ((IDisposable)queue).Dispose();
        }
    }

    [Fact]
    public void ProjectWatchers_Reconcile_ReenqueuesWhenRootInputChangesAfterCapture()
    {
        using var temp = new TempDirectory();
        var project = Path.Combine(temp.Root, "project");
        Directory.CreateDirectory(project);
        File.WriteAllText(
            Path.Combine(project, "tsconfig.json"),
            "{\"compilerOptions\":{\"target\":\"ES2022\",\"module\":\"ESNext\",\"strict\":true,\"noEmit\":true},\"files\":[\"main.ts\"]}");
        var main = Path.Combine(project, "main.ts");
        File.WriteAllText(main, "export const value: number = 1;\n");

        using var snapshot = ProjectSnapshot.CreateForDiagnostics(project).Snapshot;
        File.WriteAllText(main, "export const value: number = 2;\n");
        var queue = CreateQueue();
        var watchers = CreateWatchers(queue);
        try
        {
            // Root watchers can be installed or rebuilt after capture (for example after startup
            // or invalidation). The snapshot-to-watch boundary must detect a change that arrived
            // while no watcher was observing the root.
            Reconcile(watchers, snapshot);
            Assert.True(GetQueueVersion(queue) > 0);
        }
        finally
        {
            ((IDisposable)watchers).Dispose();
            ((IDisposable)queue).Dispose();
        }
    }

    [Fact]
    public void ProjectWatchers_SnapshotMatchesDisk_DetectsRootInputChanges()
    {
        using var temp = new TempDirectory();
        var project = Path.Combine(temp.Root, "project");
        Directory.CreateDirectory(project);
        File.WriteAllText(
            Path.Combine(project, "tsconfig.json"),
            "{\"compilerOptions\":{\"target\":\"ES2022\",\"module\":\"ESNext\",\"strict\":true,\"noEmit\":true},\"files\":[\"main.ts\"]}");
        var main = Path.Combine(project, "main.ts");
        File.WriteAllText(main, "export const value: number = 1;\n");

        using var snapshot = ProjectSnapshot.CreateForDiagnostics(project).Snapshot;
        var queue = CreateQueue();
        var watchers = CreateWatchers(queue);
        try
        {
            Reconcile(watchers, snapshot);
            Assert.True(SnapshotMatchesDisk(watchers, snapshot));

            File.WriteAllText(main, "export const value: number = 2;\n");
            Assert.False(SnapshotMatchesDisk(watchers, snapshot));
        }
        finally
        {
            ((IDisposable)watchers).Dispose();
            ((IDisposable)queue).Dispose();
        }
    }

    [Fact]
    public async Task ProjectWatchers_SnapshotMatchesDisk_OwnedOutputDirectoryDoesNotHideNewInput()
    {
        using var temp = new TempDirectory();
        var project = Path.Combine(temp.Root, "project");
        var src = Path.Combine(project, "src");
        Directory.CreateDirectory(src);
        File.WriteAllText(
            Path.Combine(project, "tsconfig.json"),
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "strict": true,
                "rootDir": "src",
                "outDir": "src/gen"
              },
              "include": ["src/**/*.ts"],
              "exclude": []
            }
            """);
        File.WriteAllText(Path.Combine(src, "a.ts"), "export const alpha: number = 1;\n");

        using var snapshot = await ProjectSnapshot.CreateAsync(project);
        var compilation = await snapshot.CompileAsync(emit: false);
        var queue = CreateQueue();
        var watchers = CreateWatchers(queue);
        try
        {
            Reconcile(watchers, snapshot);
            var register = (Action<IReadOnlyList<string>, IReadOnlyList<string>>)Delegate.CreateDelegate(
                typeof(Action<IReadOnlyList<string>, IReadOnlyList<string>>),
                watchers,
                WatchersType.GetMethod("RegisterIgnoredOutputs", AnyInstance)!);
            var emitMethod = WatchAssembly.GetType("TypeScriptCS.Watch.WatchEmitter", throwOnError: true)!
                .GetMethod("EmitAsync", AnyStatic)!;
            await (Task)emitMethod.Invoke(
                null,
                new object[] { snapshot, compilation, register, CancellationToken.None })!;

            var outputDirectory = Path.Combine(src, "gen");
            Assert.True(Directory.Exists(outputDirectory));
            Assert.True(File.Exists(Path.Combine(outputDirectory, "a.js")));
            Assert.True(SnapshotMatchesDisk(watchers, snapshot));

            // Rewriting an exact owned output stays suppressed; a new non-owned source under
            // the owned output directory must still invalidate the captured observation.
            File.WriteAllText(Path.Combine(outputDirectory, "a.js"), "// touched output\n");
            Assert.True(SnapshotMatchesDisk(watchers, snapshot));
            File.WriteAllText(
                Path.Combine(outputDirectory, "b.ts"),
                "export const beta: number = 2;\n");
            Assert.False(SnapshotMatchesDisk(watchers, snapshot));
        }
        finally
        {
            ((IDisposable)watchers).Dispose();
            ((IDisposable)queue).Dispose();
        }
    }

    [Fact]
    public void ProjectWatchers_WatcherFailure_ReportsBoundedRetriesAndTracksAttempts()
    {
        using var temp = new TempDirectory();
        var directory = Path.Combine(temp.Root, "unwatchable");
        var queue = CreateQueue();
        var watchers = CreateWatchers(queue);
        try
        {
            var originalError = Console.Error;
            var error = new StringWriter();
            Console.SetError(error);
            try
            {
                for (var attempt = 0; attempt < 4; attempt++)
                {
                    RecordWatcherFailure(watchers, directory, new IOException("access denied"));
                }
            }
            finally
            {
                Console.SetError(originalError);
            }

            var text = error.ToString();
            Assert.Contains("retry 1/3 scheduled.", text);
            Assert.Contains("retry 2/3 scheduled.", text);
            Assert.Contains("automatic retries exhausted; waiting for the next filesystem change.", text);
            Assert.Equal(3, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);

            var failures = (IDictionary)WatchersType.GetField("_watcherFailures", AnyInstance)!
                .GetValue(watchers)!;
            Assert.True(failures.Contains(directory));
            var state = failures[directory]!;
            var attempts = (int)state.GetType().GetProperty("Attempts", AnyInstance)!.GetValue(state)!;
            Assert.Equal(4, attempts);
        }
        finally
        {
            ((IDisposable)watchers).Dispose();
            ((IDisposable)queue).Dispose();
        }
    }

    [Fact]
    public async Task ProjectWatchers_WatcherFailure_SchedulesCoalescedReconcile()
    {
        using var temp = new TempDirectory();
        var directory = Path.Combine(temp.Root, "retry");
        var queue = CreateQueue();
        var watchers = CreateWatchers(queue);
        try
        {
            var originalError = Console.Error;
            Console.SetError(TextWriter.Null);
            try
            {
                RecordWatcherFailure(watchers, directory, new IOException("access denied"));
            }
            finally
            {
                Console.SetError(originalError);
            }

            Assert.True(await WaitForChangeAsync(queue, handledVersion: 0, timeoutMs: 3000, CancellationToken.None));
            Assert.Equal(1, GetQueueVersion(queue));
            Assert.False(GetBatchRequiresFullRebuild(MarkHandled(queue)));
        }
        finally
        {
            ((IDisposable)watchers).Dispose();
            ((IDisposable)queue).Dispose();
        }
    }

    private static object CreateQueue() =>
        QueueType.GetConstructor(AnyInstance, null, Type.EmptyTypes, null)!.Invoke(null);

    private static object CreateWatchers(object queue) =>
        WatchersType.GetConstructor(AnyInstance, null, new[] { QueueType }, null)!
            .Invoke(new[] { queue });

    private static void Enqueue(object queue, bool requiresFullRebuild) =>
        QueueType.GetMethod("Enqueue", AnyInstance)!.Invoke(queue, new object[] { requiresFullRebuild });

    private static object MarkHandled(object queue) =>
        QueueType.GetMethod("MarkHandled", AnyInstance)!.Invoke(queue, null)!;

    private static Task<bool> WaitForChangeAsync(
        object queue,
        long handledVersion,
        int timeoutMs,
        CancellationToken cancellationToken) =>
        (Task<bool>)QueueType.GetMethod("WaitForChangeAsync", AnyInstance)!
            .Invoke(queue, new object[] { handledVersion, timeoutMs, cancellationToken })!;

    private static long GetQueueVersion(object queue) =>
        (long)QueueType.GetProperty("Version", AnyInstance)!.GetValue(queue)!;

    private static long GetBatchVersion(object batch) =>
        (long)batch.GetType().GetProperty("Version", AnyInstance)!.GetValue(batch)!;

    private static bool GetBatchRequiresFullRebuild(object batch) =>
        (bool)batch.GetType().GetProperty("RequiresFullRebuild", AnyInstance)!.GetValue(batch)!;

    private static void SetRoot(object watchers, string directory) =>
        WatchersType.GetMethod("SetRoot", AnyInstance)!.Invoke(watchers, new object[] { directory });

    private static void Reconcile(object watchers, ProjectSnapshot snapshot) =>
        WatchersType.GetMethod("Reconcile", AnyInstance)!.Invoke(watchers, new object[] { snapshot });

    private static bool SnapshotMatchesDisk(object watchers, ProjectSnapshot snapshot) =>
        (bool)WatchersType.GetMethod("SnapshotMatchesDisk", AnyInstance)!
            .Invoke(watchers, new object[] { snapshot })!;

    private static void RecordWatcherFailure(object watchers, string directory, Exception exception) =>
        WatchersType.GetMethod("RecordWatcherFailure", AnyInstance)!
            .Invoke(watchers, new object[] { directory, exception });

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-watch-regression-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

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
