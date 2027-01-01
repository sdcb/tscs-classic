using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Compilation;
using TypeScriptCS.Lsp;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

[Collection("SerializedStress")]
public sealed class LspProtocolRegressionTests
{
    [Fact]
    public void BackgroundQueryTransportFailureIsObservedWithoutUnobservedTaskException()
    {
        var marker = "simulated transport write failure " + Guid.NewGuid().ToString("N");
        var unobserved = 0;
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            if (args.Exception.Flatten().InnerExceptions.Any(
                    exception => exception.Message.Contains(marker, StringComparison.Ordinal)))
            {
                Interlocked.Increment(ref unobserved);
                args.SetObserved();
            }
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            var observation = RunBackgroundQueryFailureScenario(marker);
            ForceGcWithFinalizers(2);

            Assert.Equal(1, observation.ExitCode);
            Assert.True(
                observation.ThrowCount >= 2,
                $"Expected both response write attempts to fail, got {observation.ThrowCount}.");
            Assert.Equal(0, Volatile.Read(ref unobserved));
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }

    [Fact]
    public void CleanupWorkerAggregationFaultIsObservedWithoutUnobservedTaskException()
    {
        var marker = "simulated cleanup worker aggregation failure " + Guid.NewGuid().ToString("N");
        var unobserved = 0;
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            if (args.Exception.Flatten().InnerExceptions.Any(
                    exception => exception.Message.Contains(marker, StringComparison.Ordinal)))
            {
                Interlocked.Increment(ref unobserved);
                args.SetObserved();
            }
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            var observation = RunCleanupWorkerAggregationScenario(marker);
            ForceGcWithFinalizers(6);

            Assert.Equal(1, observation.ExitCode);
            Assert.IsType<InvalidOperationException>(observation.CleanupFault);
            Assert.Equal(marker, observation.CleanupFault.Message);
            Assert.Equal(0, Volatile.Read(ref unobserved));
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }

    [Fact]
    public async Task SupersededQueryCancellationContinuationIsSuppressedBeforeReplacementCompletes()
    {
        using var project = new TemporaryLspProject();
        var output = new RecordingOutput();
        var transport = new JsonRpcTransport(Stream.Null, output);
        var server = new LspServer(transport);
        var serverType = typeof(LspServer);
        var compileGate = new SemaphoreSlim(1, 1);
        var session = new ProjectSession(
            Path.Combine(project.Root, "tsconfig.json"),
            compileGate,
            static (_, _, _, _) => { },
            static (_, _, _) => { },
            static _ => { });

        try
        {
            var lifecycleField = GetField(serverType, "_lifecycleState");
            lifecycleField.SetValue(server, Enum.Parse(lifecycleField.FieldType, "Initialized"));

            var openDocumentType = serverType.GetNestedType("OpenDocument", BindingFlags.NonPublic)
                ?? throw new MissingMemberException(nameof(LspServer), "OpenDocument");
            var openDocument = Activator.CreateInstance(openDocumentType, nonPublic: true)
                ?? throw new MissingMethodException(openDocumentType.FullName, ".ctor");
            SetProperty(openDocumentType, openDocument, "FilePath", project.SourcePath);
            SetProperty(openDocumentType, openDocument, "Uri", new Uri(project.SourcePath).AbsoluteUri);
            SetProperty(openDocumentType, openDocument, "Version", 1);
            SetProperty(openDocumentType, openDocument, "Text", project.Source);
            SetProperty(openDocumentType, openDocument, "Session", session);
            var documents = (IDictionary)GetField(serverType, "_documents").GetValue(server)!;
            documents.Add(project.SourcePath, openDocument);

            var stateType = serverType.GetNestedType("QueryRequestState", BindingFlags.NonPublic)
                ?? throw new MissingMemberException(nameof(LspServer), "QueryRequestState");
            var previous = Activator.CreateInstance(stateType, nonPublic: true)
                ?? throw new MissingMethodException(stateType.FullName, ".ctor");
            var cancellation = new CancellationTokenSource();
            SetProperty(stateType, previous, "Kind", Enum.Parse(GetProperty(stateType, "Kind").PropertyType, "Hover"));
            SetProperty(stateType, previous, "FilePath", project.SourcePath);
            SetProperty(stateType, previous, "Cancellation", cancellation);

            var queryRequests = (IDictionary)GetField(serverType, "_queryRequests").GetValue(server)!;
            const string RequestKey = "90001";
            queryRequests.Add(RequestKey, previous);
            var sendQueryResponse = GetMethod(serverType, "SendQueryResponse");
            var oldId = JsonValue.Create(90001);
            cancellation.Token.Register(() =>
            {
                // Simulate a synchronous continuation that re-enters SendQueryResponse from
                // inside CancellationTokenSource.Cancel on the replacement caller's thread.
                sendQueryResponse.Invoke(server, [RequestKey, previous, oldId, null, true]);
            });

            var parameters = JsonSerializer.SerializeToNode(new
            {
                textDocument = new { uri = new Uri(project.SourcePath).AbsoluteUri },
                position = new { line = 0, character = 15 },
            });
            var startQueryRequest = GetMethod(serverType, "StartQueryRequest");
            var kind = Enum.Parse(startQueryRequest.GetParameters()[2].ParameterType, "Hover");
            startQueryRequest.Invoke(server, [JsonValue.Create(90001), parameters, kind]);
            var replacement = queryRequests[RequestKey]!;
            var replacementTask = (Task?)GetProperty(stateType, "Task").GetValue(replacement)
                ?? throw new InvalidOperationException("Expected a task for the replacement query state.");

            Assert.Equal(0, output.CountResponseFrames(90001));
            Assert.True(cancellation.IsCancellationRequested);
            Assert.NotSame(previous, replacement);

            session.Stop();
            await replacementTask.WaitAsync(TimeSpan.FromSeconds(5));
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(queryRequests.Count == 0, "Expected the superseding query state to be released.");
            Assert.Equal(1, output.CountResponseFrames(90001));
            cancellation.Dispose();
        }
        finally
        {
            session.Stop();
            try
            {
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (TimeoutException)
            {
            }

            compileGate.Dispose();
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void RunAsyncClearsRetainedHostStateAndReleasesStoppedSessionAndDocumentReferences(
        bool gracefulExit,
        int expectedExitCode)
    {
        var observation = RunRetainedHostScenario(gracefulExit);

        Assert.Equal(expectedExitCode, observation.ExitCode);
        Assert.True(observation.DiagnosticNotifications > 0, "Expected compiled-project diagnostics before shutdown.");
        Assert.Equal(1, observation.QueryResponses);
        Assert.Equal(gracefulExit ? 1 : 0, observation.ShutdownResponses);
        AssertRetainedStateIsCleared(
            observation.RetainedServer,
            gracefulExit ? "ShutdownRequested" : "Initialized");

        var references = new[]
        {
            observation.Session,
            observation.Worker,
            observation.Document,
            observation.DocumentText,
            observation.DocumentUri,
        };
        Assert.True(CollectAll(references), FailureMessage(references));
        GC.KeepAlive(observation.RetainedServer);
    }

    [Fact]
    public void RunAsyncClearsPendingQueryStateAndSuppressesLateResponseAfterReturn()
    {
        var observation = RunPendingQueryScenario();

        Assert.True(observation.StateWasPopulated, "Expected the pending query and document state before shutdown.");
        Assert.Equal(1, observation.ExitCode);
        Assert.Equal(0, observation.LateResponses);
        AssertRetainedStateIsCleared(observation.RetainedServer, "Initialized");

        var references = new[]
        {
            observation.Session,
            observation.Document,
            observation.DocumentText,
            observation.DocumentUri,
            observation.QueryState,
            observation.QueryCancellation,
            observation.QueryTask,
        };
        Assert.True(CollectAll(references), FailureMessage(references));
        GC.KeepAlive(observation.RetainedServer);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static BackgroundQueryObservation RunBackgroundQueryFailureScenario(string marker)
    {
        using var project = new TemporaryLspProject(minimalScript: true);
        var input = new BlockingInputStream(
            BuildFrames(project, project.Source, queryCharacter: 8).SelectMany(static frame => frame).ToArray());
        var output = new ThrowOnQueryOutput(queryId: 2, marker);
        var queryFaultObserved = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new LspServer(
            new JsonRpcTransport(input, output),
            cleanupTimeProvider: null,
            taskFaultObserver: exception => queryFaultObserved.TrySetResult(exception));
        Task<int>? runTask = null;
        try
        {
            runTask = server.RunAsync();
            output.WaitForSecondWriteAttempt().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            var fault = queryFaultObserved.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            Assert.Equal(marker, fault.Message);

            var queryRequests = (IDictionary)GetField(typeof(LspServer), "_queryRequests").GetValue(server)!;
            Assert.True(queryRequests.Count == 0, "Expected the faulted query request to retire before EOF cleanup.");

            input.ReleaseEof();
            var exitCode = runTask.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            return new BackgroundQueryObservation(exitCode, output.ThrowCount);
        }
        finally
        {
            if (runTask is not null && !runTask.IsCompleted)
            {
                input.ReleaseEof();
                try
                {
                    runTask.Wait(TimeSpan.FromSeconds(10));
                }
                catch
                {
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CleanupAggregationObservation RunCleanupWorkerAggregationScenario(string marker)
    {
        var input = new BlockingInputStream([]);
        var cleanupClock = new ManualTimeProvider();
        var cleanupFaultObserved = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new LspServer(
            new JsonRpcTransport(input, Stream.Null),
            cleanupClock,
            exception => cleanupFaultObserved.TrySetResult(exception));
        var serverType = typeof(LspServer);
        var stateType = serverType.GetNestedType("QueryRequestState", BindingFlags.NonPublic)
            ?? throw new MissingMemberException(nameof(LspServer), "QueryRequestState");
        var cancellation = new CancellationTokenSource();
        var secondCancellation = new CancellationTokenSource();
        var faultedWorker = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingWorker = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<int>? runTask = null;
        try
        {
            var state = Activator.CreateInstance(stateType, nonPublic: true)
                ?? throw new MissingMethodException(stateType.FullName, ".ctor");
            SetProperty(stateType, state, "Kind", Enum.Parse(GetProperty(stateType, "Kind").PropertyType, "Hover"));
            SetProperty(stateType, state, "FilePath", "synthetic-cleanup-worker");
            SetProperty(stateType, state, "Cancellation", cancellation);
            SetProperty(stateType, state, "Task", faultedWorker.Task);

            var queryRequests = (IDictionary)GetField(serverType, "_queryRequests").GetValue(server)!;
            queryRequests.Add("77", state);

            var secondState = Activator.CreateInstance(stateType, nonPublic: true)
                ?? throw new MissingMethodException(stateType.FullName, ".ctor");
            SetProperty(stateType, secondState, "Kind", Enum.Parse(GetProperty(stateType, "Kind").PropertyType, "Hover"));
            SetProperty(stateType, secondState, "FilePath", "synthetic-pending-cleanup-worker");
            SetProperty(stateType, secondState, "Cancellation", secondCancellation);
            SetProperty(stateType, secondState, "Task", pendingWorker.Task);
            queryRequests.Add("78", secondState);

            runTask = server.RunAsync();
            input.ReleaseEof();
            cleanupClock.WaitForTimerAsync().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();

            faultedWorker.TrySetException(new InvalidOperationException(marker));
            _ = faultedWorker.Task.Exception; // Observe the child; cleanup's WhenAll wrapper must be observed too.
            cleanupClock.Advance(TimeSpan.FromSeconds(2));
            var exitCode = runTask.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            Assert.True(queryRequests.Count == 0, "Expected cleanup to clear query state when the grace timer fires.");

            pendingWorker.TrySetResult(new object());
            var cleanupFault = cleanupFaultObserved.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            return new CleanupAggregationObservation(exitCode, cleanupFault);
        }
        finally
        {
            pendingWorker.TrySetResult(new object());
            cleanupClock.Advance(TimeSpan.FromSeconds(2));
            if (runTask is not null && !runTask.IsCompleted)
            {
                input.ReleaseEof();
                try
                {
                    runTask.Wait(TimeSpan.FromSeconds(5));
                }
                catch
                {
                }
            }

            cancellation.Dispose();
            secondCancellation.Dispose();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ForceGcWithFinalizers(int passes)
    {
        for (var pass = 0; pass < passes; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static RetentionObservation RunRetainedHostScenario(bool gracefulExit)
    {
        using var project = new TemporaryLspProject();
        var documentText = $"export const value = 1;\nvalue; // {Guid.NewGuid():N}\n";
        var input = new BlockingInputStream(BuildFrames(project, documentText)
            .SelectMany(static frame => frame)
            .ToArray());
        var output = new RecordingOutput();
        var server = new LspServer(new JsonRpcTransport(input, output));
        var runTask = server.RunAsync();
        try
        {
            output.WaitForResponseAsync(2, runTask, TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();

            var captured = CaptureRetainedEntries(server);
            if (gracefulExit)
            {
                input.Append(BuildShutdownAndExitFrames()
                    .SelectMany(static frame => frame)
                    .ToArray());
            }
            else
            {
                input.ReleaseEof();
            }

            var exitCode = runTask.GetAwaiter().GetResult();
            return new RetentionObservation(
                server,
                exitCode,
                captured.Session,
                captured.Worker,
                captured.Document,
                captured.DocumentText,
                captured.DocumentUri,
                output.CountMethodFrames("textDocument/publishDiagnostics"),
                output.CountResponseFrames(2),
                output.CountResponseFrames(100));
        }
        finally
        {
            if (!runTask.IsCompleted)
            {
                input.ReleaseEof();
                try
                {
                    runTask.Wait(TimeSpan.FromSeconds(10));
                }
                catch
                {
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static PendingQueryObservation RunPendingQueryScenario()
    {
        using var project = new TemporaryLspProject();
        var documentText = $"export const value = 1;\nvalue; // {Guid.NewGuid():N}\n";
        var sourceUri = new Uri(project.SourcePath).AbsoluteUri;
        var projectPath = Path.Combine(project.Root, "tsconfig.json");
        var input = new BlockingInputStream([]);
        var output = new RecordingOutput();
        var server = new LspServer(new JsonRpcTransport(input, output));
        var serverType = typeof(LspServer);
        var compileGate = (SemaphoreSlim)GetField(serverType, "_compileGate").GetValue(server)!;
        var session = new ProjectSession(
            projectPath,
            compileGate,
            static (_, _, _, _) => { },
            static (_, _, _) => { },
            static _ => { });
        var cancellation = new CancellationTokenSource();
        var cancellationDisposed = false;

        try
        {
            var lifecycleField = GetField(serverType, "_lifecycleState");
            lifecycleField.SetValue(server, Enum.Parse(lifecycleField.FieldType, "Initialized"));

            var openDocumentType = serverType.GetNestedType("OpenDocument", BindingFlags.NonPublic)
                ?? throw new MissingMemberException(nameof(LspServer), "OpenDocument");
            var openDocument = Activator.CreateInstance(openDocumentType, nonPublic: true)
                ?? throw new MissingMethodException(openDocumentType.FullName, ".ctor");
            SetProperty(openDocumentType, openDocument, "FilePath", project.SourcePath);
            SetProperty(openDocumentType, openDocument, "Uri", sourceUri);
            SetProperty(openDocumentType, openDocument, "Version", 1);
            SetProperty(openDocumentType, openDocument, "Text", documentText);
            SetProperty(openDocumentType, openDocument, "Session", session);

            var documents = (IDictionary)GetField(serverType, "_documents").GetValue(server)!;
            documents.Add(project.SourcePath, openDocument);
            var documentUris = (IDictionary)GetField(serverType, "_documentUris").GetValue(server)!;
            documentUris.Add(project.SourcePath, sourceUri);
            var activeSessions = (IDictionary)GetField(serverType, "_activeSessions").GetValue(server)!;
            activeSessions.Add(session.ProjectPath, session);
            var allSessions = (IList)GetField(serverType, "_allSessions").GetValue(server)!;
            allSessions.Add(session);
            var workspaceRoots = (IList)GetField(serverType, "_workspaceRoots").GetValue(server)!;
            workspaceRoots.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(project.Root)));

            var stateType = serverType.GetNestedType("QueryRequestState", BindingFlags.NonPublic)
                ?? throw new MissingMemberException(nameof(LspServer), "QueryRequestState");
            var queryState = Activator.CreateInstance(stateType, nonPublic: true)
                ?? throw new MissingMethodException(stateType.FullName, ".ctor");
            SetProperty(stateType, queryState, "Kind", Enum.Parse(GetProperty(stateType, "Kind").PropertyType, "Hover"));
            SetProperty(stateType, queryState, "FilePath", project.SourcePath);
            SetProperty(stateType, queryState, "Cancellation", cancellation);
            var pendingSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var pendingCancellation = cancellation.Token.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetCanceled(CancellationToken.None),
                pendingSignal);
            var pendingTask = pendingSignal.Task;
            SetProperty(stateType, queryState, "Task", pendingTask);
            var queryRequests = (IDictionary)GetField(serverType, "_queryRequests").GetValue(server)!;
            queryRequests.Add("90001", queryState);

            var stateWasPopulated = queryRequests.Count == 1 &&
                                    documents.Count == 1 &&
                                    activeSessions.Count == 1 &&
                                    allSessions.Count == 1 &&
                                    documentUris.Count == 1 &&
                                    workspaceRoots.Count == 1;

            input.ReleaseEof();
            var exitCode = server.RunAsync().GetAwaiter().GetResult();

            var sendQueryResponse = GetMethod(serverType, "SendQueryResponse");
            sendQueryResponse.Invoke(server, ["90001", queryState, JsonValue.Create(90001), null, false]);
            pendingCancellation.Dispose();
            cancellation.Dispose();
            cancellationDisposed = true;

            return new PendingQueryObservation(
                server,
                exitCode,
                stateWasPopulated,
                new WeakReference(session),
                new WeakReference(openDocument),
                new WeakReference(documentText),
                new WeakReference(sourceUri),
                new WeakReference(queryState),
                new WeakReference(cancellation),
                new WeakReference(pendingTask),
                output.CountResponseFrames(90001));
        }
        finally
        {
            if (!cancellationDisposed)
            {
                cancellation.Dispose();
            }

            try
            {
                session.Stop();
                session.Completion.Wait(TimeSpan.FromSeconds(5));
            }
            catch
            {
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CapturedRetention CaptureRetainedEntries(LspServer server)
    {
        var serverType = typeof(LspServer);
        var allSessions = (IList)GetField(serverType, "_allSessions").GetValue(server)!;
        var activeSessions = (IDictionary)GetField(serverType, "_activeSessions").GetValue(server)!;
        var documents = (IDictionary)GetField(serverType, "_documents").GetValue(server)!;
        var documentUris = (IDictionary)GetField(serverType, "_documentUris").GetValue(server)!;
        var workspaceRoots = (IList)GetField(serverType, "_workspaceRoots").GetValue(server)!;
        if (allSessions.Count != 1 ||
            activeSessions.Count != 1 ||
            documents.Count != 1 ||
            documentUris.Count != 1 ||
            workspaceRoots.Count != 1)
        {
            throw new InvalidOperationException("Expected one active session, document, URI, and workspace root before shutdown.");
        }

        var document = documents.Values.Cast<object>().Single();
        var documentType = document.GetType();
        var session = (ProjectSession)GetProperty(documentType, "Session").GetValue(document)!;
        if (!ReferenceEquals(session, allSessions[0]) ||
            !ReferenceEquals(session, activeSessions.Values.Cast<object>().Single()))
        {
            throw new InvalidOperationException("Expected retained session tables to reference the document session.");
        }

        return new CapturedRetention(
            new WeakReference(session),
            new WeakReference(session.Completion),
            new WeakReference(document),
            new WeakReference((string)GetProperty(documentType, "Text").GetValue(document)!),
            new WeakReference((string)GetProperty(documentType, "Uri").GetValue(document)!));
    }

    private static void AssertRetainedStateIsCleared(LspServer server, string expectedLifecycle)
    {
        var serverType = typeof(LspServer);
        foreach (var fieldName in new[]
                 {
                     "_allSessions",
                     "_activeSessions",
                     "_documents",
                     "_documentUris",
                     "_queryRequests",
                     "_pendingServerRequests",
                     "_workspaceRoots",
                 })
        {
            var collection = (ICollection)GetField(serverType, fieldName).GetValue(server)!;
            Assert.True(collection.Count == 0, $"Expected {fieldName} to be empty after RunAsync returned.");
        }

        Assert.True((bool)GetField(serverType, "_closing").GetValue(server)!);
        Assert.Equal(
            expectedLifecycle,
            GetField(serverType, "_lifecycleState").GetValue(server)?.ToString());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CollectAll(WeakReference[] references)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            if (references.All(static reference => !reference.IsAlive))
            {
                return true;
            }
        }

        return references.All(static reference => !reference.IsAlive);
    }

    private static string FailureMessage(WeakReference[] references) =>
        string.Join(",", references.Select(static (reference, index) => $"{index}:{reference.IsAlive}"));

    private static FieldInfo GetField(Type type, string name) =>
        type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(type.FullName, name);

    private static PropertyInfo GetProperty(Type type, string name) =>
        type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new MissingMemberException(type.FullName, name);

    private static MethodInfo GetMethod(Type type, string name) =>
        type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingMethodException(type.FullName, name);

    private static void SetProperty(Type type, object instance, string name, object? value) =>
        GetProperty(type, name).SetValue(instance, value);

    private static IEnumerable<byte[]> BuildFrames(TemporaryLspProject project) =>
        BuildFrames(project, project.Source);

    private static IEnumerable<byte[]> BuildFrames(
        TemporaryLspProject project,
        string documentText,
        int queryCharacter = 15)
    {
        var sourceUri = new Uri(project.SourcePath).AbsoluteUri;
        var messages = new[]
        {
            JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 1,
                method = "initialize",
                @params = new { rootUri = new Uri(project.Root).AbsoluteUri, capabilities = new { } },
            }),
            JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                method = "initialized",
                @params = new { },
            }),
            JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new
                {
                    textDocument = new
                    {
                        uri = sourceUri,
                        languageId = "typescript",
                        version = 1,
                        text = documentText,
                    },
                },
            }),
            JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "textDocument/definition",
                @params = new
                {
                    textDocument = new { uri = sourceUri },
                    position = new { line = 0, character = queryCharacter },
                },
            }),
        };

        return messages.Select(Frame);
    }

    private static IEnumerable<byte[]> BuildShutdownAndExitFrames()
    {
        var messages = new[]
        {
            JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 100,
                method = "shutdown",
            }),
            JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                method = "exit",
            }),
        };

        return messages.Select(Frame);
    }

    private static byte[] Frame(string json)
    {
        var payload = Encoding.UTF8.GetBytes(json);
        var header = Encoding.ASCII.GetBytes($"Content-Length: {payload.Length}\r\n\r\n");
        var frame = new byte[header.Length + payload.Length];
        header.CopyTo(frame, 0);
        payload.CopyTo(frame, header.Length);
        return frame;
    }

    private sealed class TemporaryLspProject : IDisposable
    {
        public TemporaryLspProject(bool minimalScript = false)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-lsp-fault-" + Guid.NewGuid().ToString("N"));
            var sourceDirectory = Path.Combine(Root, "src");
            Directory.CreateDirectory(sourceDirectory);
            SourcePath = Path.Combine(sourceDirectory, "a.ts");
            Source = minimalScript ? "const value = 1;\nvalue;\n" : "export const value = 1;\nvalue;\n";
            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            var config = minimalScript
                ? """{"compilerOptions":{"strict":true,"noEmit":true,"lib":[],"types":[]},"include":["src/**/*.ts"]}"""
                : """{"compilerOptions":{"strict":true,"noEmit":true,"module":"esnext","moduleResolution":"bundler","lib":["es2022"],"types":[]},"include":["src/**/*.ts"]}""";
            File.WriteAllText(
                Path.Combine(Root, "tsconfig.json"),
                config,
                utf8NoBom);
            File.WriteAllText(SourcePath, Source, utf8NoBom);
        }

        public string Root { get; }

        public string SourcePath { get; }

        public string Source { get; }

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

    private sealed class BlockingInputStream : Stream
    {
        private readonly object _gate = new();
        private readonly Queue<byte[]> _chunks = new();
        private TaskCompletionSource _available = CreateSignal();
        private int _offset;
        private bool _eof;

        public BlockingInputStream(byte[] initialBytes)
        {
            if (initialBytes.Length > 0)
            {
                _chunks.Enqueue(initialBytes);
                _available.TrySetResult();
            }
        }

        public void Append(byte[] bytes)
        {
            if (bytes.Length == 0)
            {
                return;
            }

            lock (_gate)
            {
                _chunks.Enqueue(bytes);
                _available.TrySetResult();
            }
        }

        public void ReleaseEof()
        {
            lock (_gate)
            {
                _eof = true;
                _available.TrySetResult();
            }
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            while (true)
            {
                Task wait;
                lock (_gate)
                {
                    if (_chunks.Count > 0)
                    {
                        var chunk = _chunks.Peek();
                        var remaining = chunk.Length - _offset;
                        if (remaining > 0)
                        {
                            var take = Math.Min(remaining, buffer.Length);
                            chunk.AsSpan(_offset, take).CopyTo(buffer.Span);
                            _offset += take;
                            if (_offset == chunk.Length)
                            {
                                _chunks.Dequeue();
                                _offset = 0;
                            }

                            return take;
                        }

                        _chunks.Dequeue();
                        _offset = 0;
                        continue;
                    }

                    if (_eof)
                    {
                        return 0;
                    }

                    if (_available.Task.IsCompleted)
                    {
                        _available = CreateSignal();
                    }

                    wait = _available.Task;
                }

                await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private static TaskCompletionSource CreateSignal() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ThrowOnQueryOutput : Stream
    {
        private readonly string _targetId;
        private readonly string _marker;
        private readonly TaskCompletionSource _secondWriteAttempt = CreateSignal();
        private int _throwCount;

        public ThrowOnQueryOutput(int queryId, string marker)
        {
            _targetId = "\"id\":" + queryId;
            _marker = marker;
        }

        public int ThrowCount => Volatile.Read(ref _throwCount);

        public Task WaitForSecondWriteAttempt() => _secondWriteAttempt.Task;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count > 0 && buffer[offset] == (byte)'{')
            {
                var payload = Encoding.UTF8.GetString(buffer, offset, count);
                if (payload.Contains(_targetId, StringComparison.Ordinal) &&
                    !payload.Contains("\"method\"", StringComparison.Ordinal))
                {
                    var attempt = Interlocked.Increment(ref _throwCount);
                    if (attempt == 2)
                    {
                        _secondWriteAttempt.TrySetResult();
                    }

                    throw new IOException(_marker);
                }
            }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        private static TaskCompletionSource CreateSignal() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class RecordingOutput : Stream
    {
        private readonly object _gate = new();
        private readonly List<JsonNode> _messages = [];
        private TaskCompletionSource _messageWritten = CreateSignal();

        public int CountResponseFrames(int id)
        {
            lock (_gate)
            {
                return CountResponseFramesLocked(id);
            }
        }

        public async Task WaitForResponseAsync(int id, Task runTask, TimeSpan timeout)
        {
            while (true)
            {
                Task messageWritten;
                lock (_gate)
                {
                    if (CountResponseFramesLocked(id) > 0)
                    {
                        return;
                    }

                    messageWritten = _messageWritten.Task;
                }

                var completed = await Task.WhenAny(messageWritten, runTask)
                    .WaitAsync(timeout)
                    .ConfigureAwait(false);
                if (ReferenceEquals(completed, runTask))
                {
                    await runTask.ConfigureAwait(false);
                    throw new InvalidOperationException("LSP server exited before producing the expected query response.");
                }
            }
        }

        public int CountMethodFrames(string method)
        {
            lock (_gate)
            {
                return _messages.Count(message =>
                    message["method"] is JsonValue methodNode &&
                    methodNode.TryGetValue<string>(out var value) &&
                    value == method);
            }
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count <= 0 || buffer[offset] != (byte)'{')
            {
                return;
            }

            var message = JsonNode.Parse(Encoding.UTF8.GetString(buffer, offset, count))
                ?? throw new InvalidDataException("Expected a JSON-RPC message.");
            lock (_gate)
            {
                _messages.Add(message);
                var signal = _messageWritten;
                _messageWritten = CreateSignal();
                signal.TrySetResult();
            }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        private int CountResponseFramesLocked(int id) =>
            _messages.Count(message =>
                message["id"] is JsonValue idNode &&
                idNode.TryGetValue<int>(out var responseId) &&
                responseId == id &&
                message["method"] is null);

        private static TaskCompletionSource CreateSignal() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object _gate = new();
        private readonly TaskCompletionSource _timerCreated = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private DateTimeOffset _utcNow = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private ManualTimer? _timer;

        public Task WaitForTimerAsync() => _timerCreated.Task;

        public void Advance(TimeSpan delta)
        {
            TimerCallback? callback = null;
            object? state = null;
            lock (_gate)
            {
                _utcNow += delta;
                if (_timer is { Disposed: false, Fired: false } timer && timer.DueAt <= _utcNow)
                {
                    timer.Fired = true;
                    callback = timer.Callback;
                    state = timer.State;
                }
            }

            callback?.Invoke(state);
        }

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return _utcNow;
            }
        }

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
        {
            ArgumentNullException.ThrowIfNull(callback);
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            lock (_gate)
            {
                _timer = timer;
                _timerCreated.TrySetResult();
            }

            return timer;
        }

        private void ChangeTimer(ManualTimer timer, TimeSpan dueTime, TimeSpan period)
        {
            if (period != Timeout.InfiniteTimeSpan)
            {
                throw new NotSupportedException("ManualTimeProvider supports one-shot timers only.");
            }

            lock (_gate)
            {
                if (!timer.Disposed)
                {
                    timer.DueAt = dueTime == Timeout.InfiniteTimeSpan
                        ? DateTimeOffset.MaxValue
                        : _utcNow + dueTime;
                    timer.Fired = false;
                }
            }
        }

        private void DisposeTimer(ManualTimer timer)
        {
            lock (_gate)
            {
                timer.Disposed = true;
            }
        }

        private sealed class ManualTimer : ITimer
        {
            private readonly ManualTimeProvider _owner;

            public ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state)
            {
                _owner = owner;
                Callback = callback;
                State = state;
            }

            public TimerCallback Callback { get; }

            public object? State { get; }

            public DateTimeOffset DueAt { get; set; }

            public bool Disposed { get; set; }

            public bool Fired { get; set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _owner.ChangeTimer(this, dueTime, period);
                return !Disposed;
            }

            public void Dispose() => _owner.DisposeTimer(this);

            public ValueTask DisposeAsync()
            {
                Dispose();
                return default;
            }
        }
    }

    private sealed record BackgroundQueryObservation(int ExitCode, int ThrowCount);

    private sealed record CleanupAggregationObservation(int ExitCode, Exception CleanupFault);

    private sealed record CapturedRetention(
        WeakReference Session,
        WeakReference Worker,
        WeakReference Document,
        WeakReference DocumentText,
        WeakReference DocumentUri);

    private sealed record RetentionObservation(
        LspServer RetainedServer,
        int ExitCode,
        WeakReference Session,
        WeakReference Worker,
        WeakReference Document,
        WeakReference DocumentText,
        WeakReference DocumentUri,
        int DiagnosticNotifications,
        int QueryResponses,
        int ShutdownResponses);

    private sealed record PendingQueryObservation(
        LspServer RetainedServer,
        int ExitCode,
        bool StateWasPopulated,
        WeakReference Session,
        WeakReference Document,
        WeakReference DocumentText,
        WeakReference DocumentUri,
        WeakReference QueryState,
        WeakReference QueryCancellation,
        WeakReference QueryTask,
        int LateResponses);
}
