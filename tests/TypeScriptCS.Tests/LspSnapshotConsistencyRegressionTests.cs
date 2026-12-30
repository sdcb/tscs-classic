using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Lsp;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

[Collection("SerializedStress")]
public sealed class LspSnapshotConsistencyRegressionTests
{
    private const string Config = """
        {
          "compilerOptions": {
            "strict": true,
            "noEmit": true,
            "module": "esnext",
            "moduleResolution": "bundler",
            "lib": ["es2022"],
            "types": []
          },
          "include": ["src/**/*.ts"]
        }
        """;

    [Fact]
    public async Task DidCloseRefreshesDiskAndKeepsOtherOpenDocumentOverlays()
    {
        using var workspace = new TemporaryWorkspace("did-close");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/dep.ts", "export const value = 1;\n");
        workspace.Write(
            "src/a.ts",
            "import { value } from \"./dep\";\nexport const result: number = value;\n");
        workspace.Write("src/b.ts", "export const b: number = 1;\n");

        var aPath = workspace.PathOf("src/a.ts");
        var bPath = workspace.PathOf("src/b.ts");
        var aUri = ToUri(aPath);
        var bUri = ToUri(bPath);
        var aOverlay = "import { value } from \"./dep\";\nexport const result: number = value;\n";
        var bOverlay = "export const b: number = \"overlay error\";\n";

        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync();
        lsp.DidOpen(aUri, version: 1, aOverlay);
        lsp.DidOpen(bUri, version: 1, bOverlay);
        var initialA = await lsp.WaitDiagnosticAsync(aUri, version: 1, diagnosticCount: null);
        var initialB = await lsp.WaitDiagnosticAsync(bUri, version: 1, diagnosticCount: null);
        Assert.Equal(0, GetDiagnosticCount(initialA));
        Assert.Equal(1, GetDiagnosticCount(initialB));

        // dep.ts is not overlaid, so its first bytes are captured in the snapshot. It then
        // changes on disk while a.ts remains open. Closing a.ts must refresh the project's disk
        // inputs while b's still-open overlay remains authoritative.
        workspace.Write("src/dep.ts", "export const value = \"changed\";\n");
        var closeStart = lsp.Output.MessageCount;
        lsp.DidClose(aUri);

        var closedA = await lsp.WaitDiagnosticAfterAsync(
            closeStart,
            aUri,
            version: null,
            diagnosticCount: null);
        var stillOpenB = await lsp.WaitDiagnosticAfterAsync(
            closeStart,
            bUri,
            version: 1,
            diagnosticCount: null);

        Assert.Null(GetDiagnosticVersion(closedA));
        Assert.Equal(1, GetDiagnosticCount(closedA));
        Assert.Equal(1, GetDiagnosticVersion(stillOpenB));
        Assert.Equal(1, GetDiagnosticCount(stillOpenB));
        await lsp.ShutdownAsync();
    }

    [Fact]
    public async Task DidChangeCancelsInFlightRenameBeforeStaleCrossDocumentEditsCanBePublished()
    {
        using var workspace = new TemporaryWorkspace("rename-change");
        workspace.Write("tsconfig.json", Config);
        const string model = "export const shared = 1;\n";
        const string main = """
            import { shared } from "./model";
            export const total = shared + 1;
            """;
        workspace.Write("src/model.ts", model);
        workspace.Write("src/main.ts", main);

        var modelPath = workspace.PathOf("src/model.ts");
        var mainPath = workspace.PathOf("src/main.ts");
        var modelUri = ToUri(modelPath);
        var mainUri = ToUri(mainPath);
        var sharedInMain = main.Split('\n')[1].IndexOf("shared", StringComparison.Ordinal) + 1;

        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync();
        lsp.DidOpen(modelUri, version: 1, model);
        lsp.DidOpen(mainUri, version: 1, main);
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(mainUri, version: 1, diagnosticCount: null)));
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(modelUri, version: 1, diagnosticCount: null)));

        // Build and cache a published generation, then hold its serial query gate so the old
        // rename remains in flight when another document changes.
        lsp.Request(
            id: 20,
            method: "textDocument/hover",
            parameters: new
            {
                textDocument = new { uri = mainUri },
                position = new { line = 1, character = sharedInMain },
            });
        var hover = await lsp.WaitResponseAsync(20);
        Assert.False(hover.AsObject().ContainsKey("error"));

        var session = GetDocumentSession(lsp.Server, mainPath);
        var analysis = Assert.IsType<ProjectAnalysis>(GetFieldValue(typeof(ProjectSession), session, "_analysis"));
        await WaitUntilAsync(
            () => analysis.GetDiagnostics().ActiveLeaseCount == 0 && analysis.GetDiagnostics().ActiveQueryCount == 0,
            lsp.RunTask,
            TimeSpan.FromSeconds(10));
        var queryGate = Assert.IsType<SemaphoreSlim>(GetFieldValue(typeof(ProjectAnalysis), analysis, "_queryGate"));
        Assert.True(await queryGate.WaitAsync(TimeSpan.FromSeconds(5)));
        var gateHeld = true;
        try
        {
            lsp.Request(
                id: 21,
                method: "textDocument/rename",
                parameters: new
                {
                    textDocument = new { uri = mainUri },
                    position = new { line = 1, character = sharedInMain },
                    newName = "renamed",
                });
            await WaitUntilAsync(
                () => analysis.GetDiagnostics().ActiveLeaseCount == 1,
                lsp.RunTask,
                TimeSpan.FromSeconds(10));

            const string changedModel = "// shifted\nexport const shared = 1;\n";
            lsp.DidChange(modelUri, version: 2, changedModel);
            Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(modelUri, version: 2, diagnosticCount: null)));

            queryGate.Release();
            gateHeld = false;
            var staleResponse = await lsp.WaitResponseAsync(21);
            Assert.False(staleResponse.AsObject().ContainsKey("error"));
            Assert.True(staleResponse.AsObject().ContainsKey("result"));
            Assert.Null(staleResponse["result"]);

            // A request issued after didChange binds to the new frontier and must describe the
            // shifted declaration rather than replaying the old cross-file ranges.
            lsp.Request(
                id: 22,
                method: "textDocument/rename",
                parameters: new
                {
                    textDocument = new { uri = mainUri },
                    position = new { line = 1, character = sharedInMain },
                    newName = "renamed",
                });
            var freshResponse = await lsp.WaitResponseAsync(22);
            Assert.False(freshResponse.AsObject().ContainsKey("error"));
            var changes = freshResponse["result"]?["changes"]?.AsObject()
                ?? throw new InvalidOperationException("Expected a cross-document WorkspaceEdit.");

            var modelEdits = changes[modelUri]?.AsArray()
                ?? throw new InvalidOperationException("Expected an edit for model.ts.");
            var modelEdit = Assert.Single(modelEdits)
                ?? throw new InvalidOperationException("Expected one model.ts edit.");
            Assert.Equal((1, 13, 1, 19), GetRange(modelEdit));
            Assert.Equal("renamed", modelEdit["newText"]?.GetValue<string>());

            var mainEdits = changes[mainUri]?.AsArray()
                ?? throw new InvalidOperationException("Expected edits for main.ts.");
            Assert.Equal(
                new[] { (0, 9, 0, 15), (1, 21, 1, 27) },
                mainEdits
                    .Select(static edit => GetRange(edit ?? throw new InvalidOperationException()))
                    .OrderBy(static range => range.StartLine)
                    .ToArray());
            Assert.All(
                mainEdits,
                edit => Assert.Equal("renamed", edit?["newText"]?.GetValue<string>()));
        }
        finally
        {
            if (gateHeld)
            {
                queryGate.Release();
            }

            await lsp.ShutdownAsync();
        }
    }

    [Fact]
    public async Task DidCloseRefreshSurvivesFollowingDidChangeBeforeCompileStarts()
    {
        using var workspace = new TemporaryWorkspace("refresh-superseded");
        workspace.Write("tsconfig.json", Config);
        const string aSource = """
            import { value } from "./dep";
            export const result: number = value;
            """;
        const string bSource = "export const b: number = 1;\n";
        workspace.Write("src/dep.ts", "export const value = 1;\n");
        workspace.Write("src/a.ts", aSource);
        workspace.Write("src/b.ts", bSource);

        var aUri = ToUri(workspace.PathOf("src/a.ts"));
        var bUri = ToUri(workspace.PathOf("src/b.ts"));
        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync();
        lsp.DidOpen(aUri, version: 1, aSource);
        lsp.DidOpen(bUri, version: 1, bSource);
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(aUri, version: 1, diagnosticCount: null)));
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(bUri, version: 1, diagnosticCount: null)));

        workspace.Write("src/dep.ts", "export const value = \"changed\";\n");
        var compileGate = Assert.IsType<SemaphoreSlim>(
            GetFieldValue(typeof(LspServer), lsp.Server, "_compileGate"));
        Assert.True(await compileGate.WaitAsync(TimeSpan.FromSeconds(5)));
        var gateHeld = true;
        try
        {
            var start = lsp.Output.MessageCount;
            lsp.DidClose(aUri);
            lsp.DidChange(bUri, version: 2, "// bump\nexport const b: number = 1;\n");
            // This unknown request is a message-loop barrier: once its response arrives, both
            // notifications above have been consumed and superseded the close request.
            lsp.Request(30, "workspace/life2RefreshBarrier", parameters: new { });
            var barrier = await lsp.WaitResponseAsync(30);
            Assert.True(barrier.AsObject().ContainsKey("error"));

            compileGate.Release();
            gateHeld = false;
            var changedB = await lsp.WaitDiagnosticAfterAsync(
                start,
                bUri,
                version: 2,
                diagnosticCount: null);
            var closedA = lsp.FindDiagnosticAfter(start, aUri, version: null);

            Assert.NotNull(closedA);
            Assert.Equal(1, GetDiagnosticCount(closedA));
            Assert.Equal(0, GetDiagnosticCount(changedB));
        }
        finally
        {
            if (gateHeld)
            {
                compileGate.Release();
            }

            await lsp.ShutdownAsync();
        }
    }

    [Fact]
    public async Task ReopenForceCreateSurvivesImmediateDidChangeBeforeCompileStarts()
    {
        using var workspace = new TemporaryWorkspace("force-create-superseded");
        workspace.Write("tsconfig.json", Config);
        const string v1 = """
            import { value } from "./dep";
            export const result: number = value;
            """;
        const string v2 = """
            // reopened
            import { value } from "./dep";
            export const result: number = value;
            """;
        const string v3 = """
            // reopened
            // edited immediately
            import { value } from "./dep";
            export const result: number = value;
            """;
        workspace.Write("src/dep.ts", "export const value = 1;\n");
        workspace.Write("src/a.ts", v1);

        var aUri = ToUri(workspace.PathOf("src/a.ts"));
        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync();
        lsp.DidOpen(aUri, version: 1, v1);
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(aUri, version: 1, diagnosticCount: null)));

        workspace.Write("src/dep.ts", "export const value = \"changed\";\n");
        var compileGate = Assert.IsType<SemaphoreSlim>(
            GetFieldValue(typeof(LspServer), lsp.Server, "_compileGate"));
        Assert.True(await compileGate.WaitAsync(TimeSpan.FromSeconds(5)));
        var gateHeld = true;
        try
        {
            var start = lsp.Output.MessageCount;
            lsp.DidClose(aUri);
            lsp.DidOpen(aUri, version: 2, v2);
            lsp.DidChange(aUri, version: 3, v3);
            lsp.Request(31, "workspace/life2ReopenBarrier", parameters: new { });
            var barrier = await lsp.WaitResponseAsync(31);
            Assert.True(barrier.AsObject().ContainsKey("error"));

            compileGate.Release();
            gateHeld = false;
            var reopened = await lsp.WaitDiagnosticAfterAsync(
                start,
                aUri,
                version: 3,
                diagnosticCount: null);

            Assert.Equal(3, GetDiagnosticVersion(reopened));
            Assert.Equal(1, GetDiagnosticCount(reopened));
        }
        finally
        {
            if (gateHeld)
            {
                compileGate.Release();
            }

            await lsp.ShutdownAsync();
        }
    }

    [Fact]
    public async Task RapidConsecutiveClosesRetainEveryClosedDocumentPath()
    {
        using var workspace = new TemporaryWorkspace("rapid-close-paths");
        workspace.Write("tsconfig.json", Config);
        const string aSource = """
            import { value } from "./dep";
            export const result: number = value;
            """;
        const string bSource = "export const b: number = 1;\n";
        workspace.Write("src/dep.ts", "export const value = 1;\n");
        workspace.Write("src/a.ts", aSource);
        workspace.Write("src/b.ts", bSource);

        var aUri = ToUri(workspace.PathOf("src/a.ts"));
        var bUri = ToUri(workspace.PathOf("src/b.ts"));
        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync();
        lsp.DidOpen(aUri, version: 1, aSource);
        lsp.DidOpen(bUri, version: 1, bSource);
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(aUri, version: 1, diagnosticCount: null)));
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(bUri, version: 1, diagnosticCount: null)));

        workspace.Write("src/dep.ts", "export const value = \"changed\";\n");
        var compileGate = Assert.IsType<SemaphoreSlim>(
            GetFieldValue(typeof(LspServer), lsp.Server, "_compileGate"));
        Assert.True(await compileGate.WaitAsync(TimeSpan.FromSeconds(5)));
        var gateHeld = true;
        try
        {
            var start = lsp.Output.MessageCount;
            lsp.DidClose(aUri);
            lsp.DidClose(bUri);
            lsp.Request(32, "workspace/life3CloseBarrier", parameters: new { });
            var barrier = await lsp.WaitResponseAsync(32);
            Assert.True(barrier.AsObject().ContainsKey("error"));

            compileGate.Release();
            gateHeld = false;
            var closedB = await lsp.WaitDiagnosticAfterAsync(
                start,
                bUri,
                version: null,
                diagnosticCount: null);
            var closedA = lsp.FindDiagnosticAfter(start, aUri, version: null);

            Assert.Equal(0, GetDiagnosticCount(closedB));
            Assert.NotNull(closedA);
            Assert.Equal(1, GetDiagnosticCount(closedA));
        }
        finally
        {
            if (gateHeld)
            {
                compileGate.Release();
            }

            await lsp.ShutdownAsync();
        }
    }

    [Fact]
    public async Task RapidCloseChangeReopenCloseRetainsCumulativeAffectedPaths()
    {
        using var workspace = new TemporaryWorkspace("rapid-path-accumulation");
        workspace.Write("tsconfig.json", Config);
        const string aSource = """
            import { value } from "./dep";
            export const result: number = value;
            """;
        const string bSource = "export const b: number = 1;\n";
        workspace.Write("src/dep.ts", "export const value = 1;\n");
        workspace.Write("src/a.ts", aSource);
        workspace.Write("src/b.ts", bSource);

        var aUri = ToUri(workspace.PathOf("src/a.ts"));
        var bUri = ToUri(workspace.PathOf("src/b.ts"));
        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync();
        lsp.DidOpen(aUri, version: 1, aSource);
        lsp.DidOpen(bUri, version: 1, bSource);
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(aUri, version: 1, diagnosticCount: null)));
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(bUri, version: 1, diagnosticCount: null)));

        workspace.Write("src/dep.ts", "export const value = \"changed\";\n");
        var compileGate = Assert.IsType<SemaphoreSlim>(
            GetFieldValue(typeof(LspServer), lsp.Server, "_compileGate"));
        Assert.True(await compileGate.WaitAsync(TimeSpan.FromSeconds(5)));
        var gateHeld = true;
        try
        {
            var start = lsp.Output.MessageCount;
            lsp.DidClose(aUri);
            lsp.DidChange(bUri, version: 2, "// changed before close\nexport const b: number = 1;\n");
            lsp.DidClose(bUri);
            lsp.DidOpen(aUri, version: 2, aSource);
            lsp.DidChange(aUri, version: 3, "// reopened and edited\n" + aSource);
            lsp.DidClose(aUri);
            lsp.Request(33, "workspace/life3AccumulationBarrier", parameters: new { });
            var barrier = await lsp.WaitResponseAsync(33);
            Assert.True(barrier.AsObject().ContainsKey("error"));

            compileGate.Release();
            gateHeld = false;
            var closedA = await lsp.WaitDiagnosticAfterAsync(
                start,
                aUri,
                version: null,
                diagnosticCount: null);
            var closedB = lsp.FindDiagnosticAfter(start, bUri, version: null);

            Assert.Equal(1, GetDiagnosticCount(closedA));
            Assert.NotNull(closedB);
            Assert.Equal(0, GetDiagnosticCount(closedB));
        }
        finally
        {
            if (gateHeld)
            {
                compileGate.Release();
            }

            await lsp.ShutdownAsync();
        }
    }

    private static string ToUri(string path) => new Uri(path).AbsoluteUri;

    private static ProjectSession GetDocumentSession(LspServer server, string filePath)
    {
        var documents = Assert.IsAssignableFrom<IDictionary>(
            GetFieldValue(typeof(LspServer), server, "_documents"));
        var document = documents[filePath] ?? throw new InvalidOperationException(
            $"Expected an open document '{filePath}'; keys=[{string.Join(", ", documents.Keys.Cast<object>())}].");
        var sessionProperty = document.GetType().GetProperty(
            "Session",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingMemberException(document.GetType().FullName, "Session");
        return Assert.IsType<ProjectSession>(sessionProperty.GetValue(document));
    }

    private static object GetFieldValue(Type type, object instance, string name)
    {
        var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(type.FullName, name);
        return field.GetValue(instance) ?? throw new InvalidOperationException($"Field '{name}' was null.");
    }

    private static async Task WaitUntilAsync(Func<bool> condition, Task runTask, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (runTask.IsCompleted)
            {
                await runTask;
                throw new InvalidOperationException("LSP server exited before reaching the expected state.");
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for the LSP query gate to be acquired.");
            }

            await Task.Delay(10);
        }
    }

    private static int? GetDiagnosticVersion(JsonNode message) =>
        message["params"]?["version"] is JsonValue version && version.TryGetValue<int>(out var value)
            ? value
            : null;

    private static int GetDiagnosticCount(JsonNode message) =>
        message["params"]?["diagnostics"] is JsonArray diagnostics
            ? diagnostics.Count
            : -1;

    private static (int StartLine, int StartCharacter, int EndLine, int EndCharacter) GetRange(JsonNode edit)
    {
        var range = edit["range"]?.AsObject()
            ?? throw new InvalidOperationException("Expected an edit range.");
        var start = range["start"]?.AsObject()
            ?? throw new InvalidOperationException("Expected a range start.");
        var end = range["end"]?.AsObject()
            ?? throw new InvalidOperationException("Expected a range end.");
        return (
            start["line"]!.GetValue<int>(),
            start["character"]!.GetValue<int>(),
            end["line"]!.GetValue<int>(),
            end["character"]!.GetValue<int>());
    }

    private sealed class LspHarness : IAsyncDisposable
    {
        private readonly BlockingInputStream _input = new();
        private bool _shutdownRequested;

        public LspHarness(string projectRoot)
        {
            ProjectRoot = projectRoot;
            Output = new RecordingOutput();
            Server = new LspServer(new JsonRpcTransport(_input, Output));
            RunTask = Server.RunAsync();
        }

        public string ProjectRoot { get; }

        public RecordingOutput Output { get; }

        public LspServer Server { get; }

        public Task<int> RunTask { get; }

        public async Task InitializeAsync()
        {
            Request(
                id: 1,
                method: "initialize",
                parameters: new
                {
                    rootUri = ToUri(ProjectRoot),
                    capabilities = new { },
                });
            var response = await WaitResponseAsync(1);
            Assert.False(response.AsObject().ContainsKey("error"));
            Notification("initialized", new { });
        }

        public void DidOpen(string uri, int version, string text) =>
            Notification(
                "textDocument/didOpen",
                new
                {
                    textDocument = new
                    {
                        uri,
                        languageId = "typescript",
                        version,
                        text,
                    },
                });

        public void DidChange(string uri, int version, string text) =>
            Notification(
                "textDocument/didChange",
                new
                {
                    textDocument = new { uri, version },
                    contentChanges = new[] { new { text } },
                });

        public void DidClose(string uri) =>
            Notification(
                "textDocument/didClose",
                new { textDocument = new { uri } });

        public void Request(int id, string method, object? parameters) =>
            _input.Append(Frame(BuildMessage(id, method, parameters)));

        public void Notification(string method, object? parameters) =>
            _input.Append(Frame(BuildMessage(id: null, method, parameters)));

        public Task<JsonNode> WaitResponseAsync(int id) =>
            Output.WaitForMessageAsync(
                message => message["method"] is null &&
                           message["id"] is JsonValue value &&
                           value.TryGetValue<int>(out var responseId) &&
                           responseId == id,
                RunTask,
                TimeSpan.FromSeconds(30));

        public Task<JsonNode> WaitDiagnosticAsync(string uri, int? version, int? diagnosticCount) =>
            Output.WaitForMessageAsync(
                message => IsDiagnostic(message, uri, version, diagnosticCount),
                RunTask,
                TimeSpan.FromSeconds(30));

        public Task<JsonNode> WaitDiagnosticAfterAsync(
            int startIndex,
            string uri,
            int? version,
            int? diagnosticCount) =>
            Output.WaitForMessageAfterAsync(
                startIndex,
                message => IsDiagnostic(message, uri, version, diagnosticCount),
                RunTask,
                TimeSpan.FromSeconds(30));

        public JsonNode? FindDiagnosticAfter(int startIndex, string uri, int? version) =>
            Output.FindMessageAfter(startIndex, message => IsDiagnostic(message, uri, version, null));

        public async Task ShutdownAsync()
        {
            if (RunTask.IsCompleted || _shutdownRequested)
            {
                if (!RunTask.IsCompleted)
                {
                    Notification("exit", parameters: null);
                    _input.ReleaseEof();
                }

                await AwaitExitAsync();
                return;
            }

            _shutdownRequested = true;
            Request(id: 900, method: "shutdown", parameters: null);
            await WaitResponseAsync(900);
            Notification("exit", parameters: null);
            _input.ReleaseEof();
            await AwaitExitAsync();
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await ShutdownAsync();
            }
            catch
            {
                _input.ReleaseEof();
                try
                {
                    await RunTask.WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch
                {
                }
            }
        }

        private async Task AwaitExitAsync()
        {
            if (!RunTask.IsCompleted)
            {
                await RunTask.WaitAsync(TimeSpan.FromSeconds(15));
            }
        }

        private static bool IsDiagnostic(JsonNode message, string uri, int? version, int? diagnosticCount)
        {
            if (message["method"]?.GetValue<string>() != "textDocument/publishDiagnostics" ||
                message["params"]?["uri"]?.GetValue<string>() != uri)
            {
                return false;
            }

            var actualVersion = GetDiagnosticVersion(message);
            return actualVersion == version &&
                   (diagnosticCount is null || GetDiagnosticCount(message) == diagnosticCount.Value);
        }

        private static string BuildMessage(int? id, string method, object? parameters)
        {
            var message = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = method,
            };
            if (id.HasValue)
            {
                message["id"] = id.Value;
            }

            if (parameters is not null)
            {
                message["params"] = JsonSerializer.SerializeToNode(parameters);
            }

            return message.ToJsonString();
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
    }

    private sealed class BlockingInputStream : Stream
    {
        private readonly object _gate = new();
        private readonly Queue<byte[]> _chunks = [];
        private TaskCompletionSource _available = CreateSignal();
        private int _offset;
        private bool _eof;

        public void Append(byte[] bytes)
        {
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
                    while (_chunks.Count > 0)
                    {
                        var chunk = _chunks.Peek();
                        var remaining = chunk.Length - _offset;
                        if (remaining == 0)
                        {
                            _chunks.Dequeue();
                            _offset = 0;
                            continue;
                        }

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

    private sealed class RecordingOutput : Stream
    {
        private readonly object _gate = new();
        private readonly List<JsonNode> _messages = [];
        private TaskCompletionSource _messageWritten = CreateSignal();

        public int MessageCount
        {
            get
            {
                lock (_gate)
                {
                    return _messages.Count;
                }
            }
        }

        public async Task<JsonNode> WaitForMessageAsync(
            Func<JsonNode, bool> predicate,
            Task runTask,
            TimeSpan timeout)
        {
            while (true)
            {
                Task messageWritten;
                lock (_gate)
                {
                    var match = _messages.FirstOrDefault(predicate);
                    if (match is not null)
                    {
                        return match;
                    }

                    messageWritten = _messageWritten.Task;
                }

                var completed = await Task.WhenAny(messageWritten, runTask)
                    .WaitAsync(timeout)
                    .ConfigureAwait(false);
                if (ReferenceEquals(completed, runTask))
                {
                    await runTask.ConfigureAwait(false);
                    throw new InvalidOperationException("LSP server exited before producing the expected message.");
                }
            }
        }

        public JsonNode? FindMessageAfter(int startIndex, Func<JsonNode, bool> predicate)
        {
            lock (_gate)
            {
                for (var index = startIndex; index < _messages.Count; index++)
                {
                    if (predicate(_messages[index]))
                    {
                        return _messages[index];
                    }
                }

                return null;
            }
        }

        public Task<JsonNode> WaitForMessageAfterAsync(
            int startIndex,
            Func<JsonNode, bool> predicate,
            Task runTask,
            TimeSpan timeout) =>
            WaitForMessageCoreAfterAsync(startIndex, predicate, runTask, timeout);

        private async Task<JsonNode> WaitForMessageCoreAfterAsync(
            int startIndex,
            Func<JsonNode, bool> predicate,
            Task runTask,
            TimeSpan timeout)
        {
            while (true)
            {
                Task messageWritten;
                lock (_gate)
                {
                    for (var index = startIndex; index < _messages.Count; index++)
                    {
                        if (predicate(_messages[index]))
                        {
                            return _messages[index];
                        }
                    }

                    messageWritten = _messageWritten.Task;
                }

                var completed = await Task.WhenAny(messageWritten, runTask)
                    .WaitAsync(timeout)
                    .ConfigureAwait(false);
                if (ReferenceEquals(completed, runTask))
                {
                    await runTask.ConfigureAwait(false);
                    throw new InvalidOperationException("LSP server exited before producing the expected message.");
                }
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

        private static TaskCompletionSource CreateSignal() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public TemporaryWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-lsp-life1-" + label + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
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
