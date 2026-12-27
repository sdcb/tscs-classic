using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Compilation;
using TypeScriptCS.Lsp;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class LspProtocolRegressionTests
{
    [Fact]
    public async Task BackgroundQueryTransportFailureIsObservedWithoutUnobservedTaskException()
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
            using var project = new TemporaryLspProject();
            var input = new BlockingInputStream(BuildFrames(project).SelectMany(static frame => frame).ToArray());
            var output = new ThrowOnQueryOutput(queryId: 2, marker);
            var transport = new JsonRpcTransport(input, output);
            var server = new LspServer(transport);
            var runTask = server.RunAsync();

            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (output.ThrowCount < 2)
            {
                Assert.False(runTask.IsCompleted, "LSP server exited before the query transport failure was injected.");
                if (DateTime.UtcNow >= deadline)
                {
                    throw new TimeoutException("Timed out waiting for the query response transport failure.");
                }

                await Task.Delay(10);
            }

            await Task.Delay(100);
            input.ReleaseEof();
            var exitCode = await runTask.WaitAsync(TimeSpan.FromSeconds(10));
            for (var pass = 0; pass < 4; pass++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(25);
            }

            Assert.Equal(1, exitCode);
            Assert.True(output.ThrowCount >= 2, $"Expected both response write attempts to fail, got {output.ThrowCount}.");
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

            Assert.Equal(0, output.CountResponseFrames(90001));
            Assert.True(cancellation.IsCancellationRequested);
            Assert.NotSame(previous, queryRequests[RequestKey]);

            session.Stop();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (queryRequests.Count != 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "Superseding query state was not released after session stop.");
                await Task.Delay(10);
            }

            await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));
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

    private static IEnumerable<byte[]> BuildFrames(TemporaryLspProject project)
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
                        text = project.Source,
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
                    position = new { line = 0, character = 15 },
                },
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
        public TemporaryLspProject()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-lsp-fault-" + Guid.NewGuid().ToString("N"));
            var sourceDirectory = Path.Combine(Root, "src");
            Directory.CreateDirectory(sourceDirectory);
            SourcePath = Path.Combine(sourceDirectory, "a.ts");
            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            File.WriteAllText(
                Path.Combine(Root, "tsconfig.json"),
                """{"compilerOptions":{"strict":true,"noEmit":true,"module":"esnext","moduleResolution":"bundler","lib":["es2022"],"types":[]},"include":["src/**/*.ts"]}""",
                utf8NoBom);
            File.WriteAllText(SourcePath, Source, utf8NoBom);
        }

        public string Root { get; }

        public string SourcePath { get; }

        public string Source => "export const value = 1;\nvalue;\n";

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

    private sealed class BlockingInputStream(byte[] initialBytes) : Stream
    {
        private readonly TaskCompletionSource _eof = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _offset;

        public void ReleaseEof() => _eof.TrySetResult();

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
            if (_offset < initialBytes.Length)
            {
                var take = Math.Min(initialBytes.Length - _offset, buffer.Length);
                initialBytes.AsMemory(_offset, take).CopyTo(buffer);
                _offset += take;
                return take;
            }

            await _eof.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ThrowOnQueryOutput : Stream
    {
        private readonly string _targetId;
        private readonly string _marker;
        private int _throwCount;

        public ThrowOnQueryOutput(int queryId, string marker)
        {
            _targetId = "\"id\":" + queryId;
            _marker = marker;
        }

        public int ThrowCount => Volatile.Read(ref _throwCount);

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
                    Interlocked.Increment(ref _throwCount);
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
    }

    private sealed class RecordingOutput : Stream
    {
        private readonly object _gate = new();
        private readonly List<JsonNode> _messages = [];

        public int CountResponseFrames(int id)
        {
            lock (_gate)
            {
                return _messages.Count(message =>
                    message["id"] is JsonValue idNode &&
                    idNode.TryGetValue<int>(out var responseId) &&
                    responseId == id &&
                    message["method"] is null);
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
            }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
