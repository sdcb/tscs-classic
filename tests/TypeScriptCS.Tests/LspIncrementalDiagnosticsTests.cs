using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using TypeScriptCS.Lsp;
using TypeScriptCS.Session;
using Xunit.Abstractions;

namespace TypeScriptCS.Tests;

[Collection("SerializedStress")]
public sealed class LspIncrementalDiagnosticsTests(ITestOutputHelper output)
{
    private static readonly string DotnetPath =
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";

    private const string Config = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
        """;

    private const string LeafV1 = "export const value: number = 1;\n";
    private const string EntryV1 =
        "import { value } from \"./leaf\";\nexport const result: number = value;\n";
    private const string EntryV2 =
        "import { value } from \"./leaf\";\nexport const result: string = value;\nexport const currentTag: number = 2;\n";
    private const string OneV1 = "export const one: number = 1;\n";
    private const string TwoV1 = "export const two: string = \"two\";\n";

    [Fact]
    public async Task RealStdioProtocol_IncrementalOptInSkipsCheckersAndMatchesColdAcrossUpdatesAndReopen()
    {
        using var workspace = new ProtocolWorkspace("real-protocol-incremental");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/feature/leaf.ts", LeafV1);
        workspace.Write("src/feature/entry.ts", EntryV1);
        workspace.Write("src/standalone/one.ts", OneV1);
        workspace.Write("src/standalone/two.ts", TwoV1);

        var lspDll = FindLspDll();
        await using var server = RealLspServer.Start(lspDll, workspace.Root, "--incremental");
        var entryPath = workspace.PathOf("src/feature/entry.ts");
        var onePath = workspace.PathOf("src/standalone/one.ts");
        var twoPath = workspace.PathOf("src/standalone/two.ts");
        var entryUri = ToFileUri(entryPath);
        var oneUri = ToFileUri(onePath);
        var twoUri = ToFileUri(twoPath);

        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        var capabilities = initialize["result"]?["capabilities"];
        Assert.NotNull(capabilities);
        Assert.Equal(2, capabilities?["textDocumentSync"]?.GetValue<int>() ?? 0);
        server.Notify("initialized", new JsonObject());

        server.Notify("textDocument/didOpen", OpenParameters(entryUri, 1, EntryV1));
        await server.WaitForDiagnosticsAsync(entryUri, expectedVersion: 1, expectedCodes: []);
        server.Notify("textDocument/didOpen", OpenParameters(oneUri, 1, OneV1));
        await server.WaitForDiagnosticsAsync(entryUri, expectedVersion: 1, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(oneUri, expectedVersion: 1, expectedCodes: []);
        var baselineLine = await server.WaitForTelemetryAsync(
            0,
            "decision=Baseline",
            "checked=4",
            "skipped=0",
            "observed=true");
        Assert.Equal("4", TelemetryField(baselineLine, "checked"));
        output.WriteLine(baselineLine);

        var editTelemetryStart = server.TelemetryCount;
        server.Notify("textDocument/didChange", ChangeParameters(entryUri, 2, EntryV2));
        await server.WaitForDiagnosticsAsync(entryUri, expectedVersion: 2, expectedCodes: [2322]);
        var editLine = await server.WaitForTelemetryAsync(
            editTelemetryStart,
            "decision=Incremental",
            "checked=2",
            "skipped=2",
            "entries=2",
            "observed=true");
        Assert.Equal("2", TelemetryField(editLine, "entries"));
        output.WriteLine(editLine);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/feature/entry.ts"] = EntryV2,
                ["src/standalone/one.ts"] = OneV1,
            },
            ("src/feature/entry.ts", 2),
            ("src/standalone/one.ts", 1));

        var marker = FindTokenPosition(EntryV2, "currentTag");
        var hover = await server.RequestAsync(
            2,
            "textDocument/hover",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = entryUri },
                ["position"] = new JsonObject
                {
                    ["line"] = marker.Line,
                    ["character"] = marker.Character + 1,
                },
            });
        Assert.Equal("currentTag: number", hover["result"]?["contents"]?["value"]?.GetValue<string>());

        var externalTelemetryStart = server.TelemetryCount;
        workspace.Write("src/standalone/two.ts", "export const two: number = \"external\";\n");
        server.Notify(
            "workspace/didChangeWatchedFiles",
            new JsonObject
            {
                ["changes"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["uri"] = twoUri,
                        ["type"] = 2,
                    },
                },
            });
        await server.WaitForDiagnosticsAsync(twoUri, expectedVersion: null, expectedCodes: [2322]);
        var externalLine = await server.WaitForTelemetryAsync(
            externalTelemetryStart,
            "decision=Incremental",
            "checked=1",
            "skipped=3",
            "entries=1",
            "observed=true");
        Assert.Equal("1", TelemetryField(externalLine, "entries"));
        output.WriteLine(externalLine);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/feature/entry.ts"] = EntryV2,
                ["src/standalone/one.ts"] = OneV1,
            },
            ("src/feature/entry.ts", 2),
            ("src/standalone/one.ts", 1),
            ("src/standalone/two.ts", null));

        server.Notify(
            "textDocument/didClose",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = oneUri },
            });
        await server.WaitForDiagnosticsAsync(oneUri, expectedVersion: null, expectedCodes: []);

        var reopenTelemetryStart = server.TelemetryCount;
        workspace.Write("src/standalone/one.ts", "export const one: number = \"disk\";\n");
        server.Notify("textDocument/didOpen", OpenParameters(oneUri, 1, OneV1));
        await server.WaitForDiagnosticsAsync(oneUri, expectedVersion: 1, expectedCodes: []);
        var reopenLine = await server.WaitForTelemetryAsync(
            reopenTelemetryStart,
            "decision=Baseline",
            "checked=4",
            "skipped=0",
            "observed=true");
        output.WriteLine(reopenLine);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/feature/entry.ts"] = EntryV2,
                ["src/standalone/one.ts"] = OneV1,
            },
            ("src/feature/entry.ts", 2),
            ("src/standalone/one.ts", 1),
            ("src/standalone/two.ts", null));

        var closeTelemetryStart = server.TelemetryCount;
        server.Notify(
            "textDocument/didClose",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = oneUri },
            });
        await server.WaitForDiagnosticsAsync(oneUri, expectedVersion: null, expectedCodes: [2322]);
        var closeLine = await server.WaitForTelemetryAsync(
            closeTelemetryStart,
            "decision=Incremental",
            "checked=1",
            "skipped=3",
            "entries=1",
            "observed=true");
        output.WriteLine(closeLine);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/feature/entry.ts"] = EntryV2,
            },
            ("src/feature/entry.ts", 2),
            ("src/standalone/one.ts", null),
            ("src/standalone/two.ts", null));

        var shutdown = await server.RequestAsync(900, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(server.StderrLines, static line => line.Contains("Compilation failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RealStdioProtocol_DefaultModeKeepsSemanticIncrementalDisabled()
    {
        using var workspace = new ProtocolWorkspace("real-protocol-default");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/main.ts", "export const value: number = 1;\n");

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);
        var mainPath = workspace.PathOf("src/main.ts");
        var mainUri = ToFileUri(mainPath);
        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        Assert.Equal(
            1,
            initialize["result"]?["capabilities"]?["textDocumentSync"]?.GetValue<int>() ?? 0);
        server.Notify("initialized", new JsonObject());
        server.Notify("textDocument/didOpen", OpenParameters(mainUri, 1, "export const value: number = 1;\n"));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);
        server.Notify("textDocument/didChange", ChangeParameters(mainUri, 2, "export const value: number = \"bad\";\n"));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 2, expectedCodes: [2322]);
        await server.RequestAsync(2, "shutdown", new JsonObject());
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(server.StderrLines, static line => line.Contains("incremental:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RealStdioProtocol_IncrementalLocalModeSkipsConnectedDependentsPreservesQueriesAndColdDiagnostics()
    {
        const string modelV1 = """
            export const value: number = 1;
            export function format(input: number): number { return input + 1; }
            """;
        const string modelV2 = """
            export const value: number = 2;
            export function format(input: number): number { return input + 2; }
            """;
        const string modelV3 = """
            export const value: string = "bad";
            export function format(input: number): number { return input + 2; }
            """;
        const string modelV4 = """
            export const value: number = 3;
            export function format(input: number): number { return input + 1; }
            """;
        const string consumerV1 = """
            import { value, format } from "./value";
            export const result: number = format(value);
            export const currentTag: number = 7;
            """;
        const string consumerV2 = """
            import { value } from "./value";
            export const resultText: string = value;
            export const currentTag: number = 8;
            """;
        const string consumerV3 = """
            import { value, format } from "./value";
            export const result: number = format(value);
            export const currentTag: number = 9;
            """;

        using var workspace = new ProtocolWorkspace("real-protocol-incremental-local");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/feature/value.ts", modelV1);
        workspace.Write("src/feature/consumer.ts", consumerV1);
        workspace.Write("src/standalone/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/standalone/b.ts", "export const b: number = 2;\n");
        workspace.Write("src/standalone/c.ts", "export const c: number = 3;\n");

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root, "--incremental-local");
        var valuePath = workspace.PathOf("src/feature/value.ts");
        var consumerPath = workspace.PathOf("src/feature/consumer.ts");
        var valueUri = ToFileUri(valuePath);
        var consumerUri = ToFileUri(consumerPath);

        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        Assert.NotNull(initialize["result"]?["capabilities"]);
        server.Notify("initialized", new JsonObject());
        server.Notify("textDocument/didOpen", OpenParameters(valueUri, 1, modelV1));
        server.Notify("textDocument/didOpen", OpenParameters(consumerUri, 1, consumerV1));
        await server.WaitForDiagnosticsAsync(valueUri, expectedVersion: 1, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(consumerUri, expectedVersion: 1, expectedCodes: []);
        var baselineLine = await server.WaitForTelemetryAsync(
            0,
            "decision=Baseline",
            "checked=5",
            "skipped=0",
            "observed=true",
            "localReuse=experimental-enabled",
            "localReuseApplied=false");
        Assert.Equal("false", TelemetryField(baselineLine, "localReuseApplied"));
        output.WriteLine(baselineLine);

        async Task AssertHoverAsync(int id, string uri, string source, string token, string expected)
        {
            var position = FindTokenPosition(source, token);
            var response = await server.RequestAsync(
                id,
                "textDocument/hover",
                PositionParameters(uri, position.Line, position.Character + 1));
            Assert.Equal(expected, response["result"]?["contents"]?["value"]?.GetValue<string>());
        }

        var localEditStart = server.TelemetryCount;
        server.Notify("textDocument/didChange", ChangeParameters(valueUri, 2, modelV2));
        await server.WaitForDiagnosticsAsync(valueUri, expectedVersion: 2, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(consumerUri, expectedVersion: 1, expectedCodes: []);
        var localEditLine = await server.WaitForTelemetryAsync(
            localEditStart,
            "decision=Incremental",
            "checked=1",
            "skipped=4",
            "entries=1",
            "observed=true",
            "localReuseApplied=true");
        Assert.Equal("true", TelemetryField(localEditLine, "localReuseApplied"));
        output.WriteLine(localEditLine);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/feature/value.ts"] = modelV2,
                ["src/feature/consumer.ts"] = consumerV1,
            },
            ("src/feature/value.ts", 2),
            ("src/feature/consumer.ts", 1));
        await AssertHoverAsync(10, valueUri, modelV2, "value", "value: number");
        await AssertHoverAsync(11, consumerUri, consumerV1, "currentTag", "currentTag: number");

        var exportChangeStart = server.TelemetryCount;
        server.Notify("textDocument/didChange", ChangeParameters(valueUri, 3, modelV3));
        await server.WaitForDiagnosticsAsync(valueUri, expectedVersion: 3, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(consumerUri, expectedVersion: 1, expectedCodes: [2345]);
        var exportChangeLine = await server.WaitForTelemetryAsync(
            exportChangeStart,
            "decision=Incremental",
            "checked=2",
            "skipped=3",
            "entries=2",
            "observed=true",
            "localReuseApplied=true");
        output.WriteLine(exportChangeLine);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/feature/value.ts"] = modelV3,
                ["src/feature/consumer.ts"] = consumerV1,
            },
            ("src/feature/value.ts", 3),
            ("src/feature/consumer.ts", 1));
        await AssertHoverAsync(12, valueUri, modelV3, "value", "value: string");

        var consumerEditStart = server.TelemetryCount;
        server.Notify("textDocument/didChange", ChangeParameters(consumerUri, 2, consumerV2));
        await server.WaitForDiagnosticsAsync(valueUri, expectedVersion: 3, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(consumerUri, expectedVersion: 2, expectedCodes: []);
        var consumerEditLine = await server.WaitForTelemetryAsync(
            consumerEditStart,
            "decision=Incremental",
            "checked=1",
            "skipped=4",
            "entries=1",
            "observed=true",
            "localReuseApplied=true");
        Assert.Equal("true", TelemetryField(consumerEditLine, "localReuseApplied"));
        output.WriteLine(consumerEditLine);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/feature/value.ts"] = modelV3,
                ["src/feature/consumer.ts"] = consumerV2,
            },
            ("src/feature/value.ts", 3),
            ("src/feature/consumer.ts", 2));
        await AssertHoverAsync(13, consumerUri, consumerV2, "resultText", "resultText: string");
        await AssertHoverAsync(14, consumerUri, consumerV2, "currentTag", "currentTag: number");

        var exportRevertStart = server.TelemetryCount;
        server.Notify("textDocument/didChange", ChangeParameters(valueUri, 4, modelV4));
        await server.WaitForDiagnosticsAsync(valueUri, expectedVersion: 4, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(consumerUri, expectedVersion: 2, expectedCodes: [2322]);
        var exportRevertLine = await server.WaitForTelemetryAsync(
            exportRevertStart,
            "decision=Incremental",
            "checked=2",
            "skipped=3",
            "entries=2",
            "observed=true",
            "localReuseApplied=true");
        output.WriteLine(exportRevertLine);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/feature/value.ts"] = modelV4,
                ["src/feature/consumer.ts"] = consumerV2,
            },
            ("src/feature/value.ts", 4),
            ("src/feature/consumer.ts", 2));
        await AssertHoverAsync(15, valueUri, modelV4, "value", "value: number");

        var recoveryStart = server.TelemetryCount;
        server.Notify("textDocument/didChange", ChangeParameters(consumerUri, 3, consumerV3));
        await server.WaitForDiagnosticsAsync(valueUri, expectedVersion: 4, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(consumerUri, expectedVersion: 3, expectedCodes: []);
        var recoveryLine = await server.WaitForTelemetryAsync(
            recoveryStart,
            "decision=Incremental",
            "checked=1",
            "skipped=4",
            "entries=1",
            "observed=true",
            "localReuseApplied=true");
        Assert.Equal("true", TelemetryField(recoveryLine, "localReuseApplied"));
        output.WriteLine(recoveryLine);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/feature/value.ts"] = modelV4,
                ["src/feature/consumer.ts"] = consumerV3,
            },
            ("src/feature/value.ts", 4),
            ("src/feature/consumer.ts", 3));
        await AssertHoverAsync(16, consumerUri, consumerV3, "result", "result: number");
        var renamePosition = FindTokenPosition(consumerV3, "format(value)");
        var rename = await server.RequestAsync(
            17,
            "textDocument/rename",
            RenameParameters(consumerUri, renamePosition.Line, renamePosition.Character + 2, "formatNumber"));
        var renameChanges = rename["result"]?["changes"]?.AsObject();
        Assert.NotNull(renameChanges);
        Assert.True(renameChanges!.ContainsKey(valueUri));
        Assert.True(renameChanges.ContainsKey(consumerUri));

        var shutdown = await server.RequestAsync(900, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(server.StderrLines, static line => line.Contains("Compilation failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RealStdioProtocol_IncrementalLocalSyntaxErrorCancelsWaitingCompletion()
    {
        const string model = """
            export interface Account {
              id: number;
              name: string;
              active: boolean;
            }
            """;
        const string cleanMain = """
            import { Account } from "./model";
            const account: Account = { id: 1, name: "Ada", active: true };
            account.id;
            account.name;
            """;
        var brokenMain = cleanMain.Replace("account.name;", "account.;", StringComparison.Ordinal)
            + "\n"
            + string.Join(
                "\n",
                Enumerable.Range(0, 1200).Select(static index => "const completionFiller" + index + " = " + index + ";"))
            + "\n";
        Assert.NotEqual(cleanMain, brokenMain);

        using var workspace = new ProtocolWorkspace("real-protocol-incremental-local-cancel");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/model.ts", model);
        workspace.Write("src/main.ts", cleanMain);

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root, "--incremental-local");
        var mainPath = workspace.PathOf("src/main.ts");
        var modelPath = workspace.PathOf("src/model.ts");
        var mainUri = ToFileUri(mainPath);
        var modelUri = ToFileUri(modelPath);

        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        Assert.NotNull(initialize["result"]?["capabilities"]);
        server.Notify("initialized", new JsonObject());
        server.Notify("textDocument/didOpen", OpenParameters(modelUri, 1, model));
        server.Notify("textDocument/didOpen", OpenParameters(mainUri, 1, cleanMain));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(modelUri, expectedVersion: 1, expectedCodes: []);

        var position = FindTokenPosition(brokenMain, "account.;");
        server.Notify("textDocument/didChange", ChangeParameters(mainUri, 2, brokenMain));
        const int completionId = 20;
        server.SendRequest(
            completionId,
            "textDocument/completion",
            PositionParameters(mainUri, position.Line, position.Character + "account.".Length));
        server.Notify("$/cancelRequest", new JsonObject { ["id"] = completionId });
        var cancelled = await server.WaitForResponseAsync(completionId, "completion");
        Assert.Equal(-32800, cancelled["error"]?["code"]?.GetValue<int>() ?? 0);
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 2, expectedCodes: [1003]);

        var completion = await server.RequestAsync(
            21,
            "textDocument/completion",
            PositionParameters(mainUri, position.Line, position.Character + "account.".Length));
        var labels = CompletionLabels(completion);
        Assert.Contains("active", labels);
        Assert.Contains("id", labels);
        Assert.Contains("name", labels);

        var shutdown = await server.RequestAsync(22, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(server.StderrLines, static line => line.Contains("Compilation failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RealStdioProtocol_LongSessionCompletionOverlayDiskRefreshAndCancellation()
    {
        const string modelV1 = """
            export interface Account {
              id: number;
              name: string;
              active: boolean;
            }
            """;
        const string modelV2 = """
            export interface Account {
              id: number;
              name: string;
              active: boolean;
              nickname?: string;
            }
            """;
        const string diskMain = "export const diskOnly = 1;\n";
        static string BuildMain(int generation) => $$"""
            import { Account } from "./model";
            const account: Account = { id: 1, name: "Ada", active: true };
            export const generation: number = {{generation}};
            account.;
            """;

        using var workspace = new ProtocolWorkspace("real-protocol-long-session");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/model.ts", modelV1);
        workspace.Write("src/main.ts", BuildMain(1));

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root, "--incremental-local");
        var mainPath = workspace.PathOf("src/main.ts");
        var modelPath = workspace.PathOf("src/model.ts");
        var mainUri = ToFileUri(mainPath);
        var modelUri = ToFileUri(modelPath);
        var initialMain = BuildMain(1);
        var probe = FindTokenPosition(initialMain, "account.;");
        var completionPosition = PositionParameters(
            mainUri,
            probe.Line,
            probe.Character + "account.".Length);

        await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        server.Notify("initialized", new JsonObject());
        server.Notify("textDocument/didOpen", OpenParameters(mainUri, 1, initialMain));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: [1003]);
        _ = await server.WaitForTelemetryAsync(0, "decision=Baseline");

        for (var version = 2; version <= 33; version++)
        {
            var text = BuildMain(version);
            server.Notify("textDocument/didChange", ChangeParameters(mainUri, version, text));
            await server.WaitForDiagnosticsAsync(mainUri, version, [1003]);
            var completion = await server.RequestAsync(
                100 + version,
                "textDocument/completion",
                completionPosition);
            var labels = CompletionLabels(completion);
            Assert.Contains("active", labels);
            Assert.Contains("id", labels);
            Assert.Contains("name", labels);
            Assert.DoesNotContain("nickname", labels);
        }

        var repeatedCompletion = await server.RequestAsync(
            200,
            "textDocument/completion",
            completionPosition);
        Assert.Contains("active", CompletionLabels(repeatedCompletion));
        Assert.Equal(BuildMain(1), File.ReadAllText(mainPath));
        Assert.True(server.TelemetryCount >= 2);

        // Disk refresh adopts the unopened model while the open main overlay stays topmost.
        workspace.Write("src/model.ts", modelV2);
        workspace.Write("src/main.ts", diskMain);
        server.Notify(
            "workspace/didChangeWatchedFiles",
            new JsonObject
            {
                ["changes"] = new JsonArray
                {
                    new JsonObject { ["uri"] = modelUri, ["type"] = 2 },
                    new JsonObject { ["uri"] = mainUri, ["type"] = 2 },
                },
            });
        var refreshedCompletion = await server.RequestAsync(
            201,
            "textDocument/completion",
            completionPosition);
        var refreshedLabels = CompletionLabels(refreshedCompletion);
        Assert.Contains("id", refreshedLabels);
        Assert.Contains("name", refreshedLabels);
        Assert.Contains("nickname", refreshedLabels);
        Assert.Equal(diskMain, File.ReadAllText(mainPath));

        var filler = string.Join(
            "\n",
            Enumerable.Range(0, 1200).Select(static index => "const longSessionFiller" + index + " = " + index + ";"));
        var slowMain = BuildMain(34) + "\n" + filler + "\n";
        server.Notify("textDocument/didChange", ChangeParameters(mainUri, 34, slowMain));
        const int cancelledCompletionId = 202;
        server.SendRequest(cancelledCompletionId, "textDocument/completion", completionPosition);
        server.Notify("$/cancelRequest", new JsonObject { ["id"] = cancelledCompletionId });
        var cancelledCompletion = await server.WaitForResponseAsync(cancelledCompletionId, "completion");
        Assert.Equal(-32800, cancelledCompletion["error"]?["code"]?.GetValue<int>() ?? 0);
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 34, expectedCodes: [1003]);
        var recoveredCompletion = await server.RequestAsync(
            203,
            "textDocument/completion",
            completionPosition);
        var recoveredLabels = CompletionLabels(recoveredCompletion);
        Assert.Contains("id", recoveredLabels);
        Assert.Contains("name", recoveredLabels);
        Assert.Contains("nickname", recoveredLabels);

        var shutdown = await server.RequestAsync(204, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(server.StderrLines, static line => line.Contains("Compilation failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RealStdioProtocol_IncrementalLocalArgumentConflictsWithIncremental()
    {
        using var workspace = new ProtocolWorkspace("real-protocol-incremental-local-conflict");
        await using var server = RealLspServer.Start(
            FindLspDll(),
            workspace.Root,
            "--incremental",
            "--incremental-local");
        Assert.Equal(2, await server.WaitForExitAsync());
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline &&
               !server.StderrLines.Any(static line => line.Contains("mutually exclusive", StringComparison.Ordinal)))
        {
            await Task.Delay(20);
        }

        Assert.Contains("--incremental and --incremental-local are mutually exclusive", string.Join("\n", server.StderrLines));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealStdioProtocol_IncrementalModeRefreshesExternalImportedInputOnWatchedFileNotification(
        bool rootUriIsProjectDirectory)
    {
        const string config = """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
            """;
        const string main = """
            import { dep } from "../../shared/dep";
            export const value: number = dep;
            """;
        const string depV1 = "export const dep: number = 1;\n";
        const string depV2 = "export const dep: string = \"bad\";\n";
        const string depV3 = "export const dep: number = 2;\n";

        using var workspace = new ProtocolWorkspace("real-protocol-incremental-external-input");
        workspace.Write("project/tsconfig.json", config);
        workspace.Write("project/src/main.ts", main);
        workspace.Write("shared/dep.ts", depV1);

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root, "--incremental");
        var mainPath = workspace.PathOf("project/src/main.ts");
        var dependencyPath = workspace.PathOf("shared/dep.ts");
        var mainUri = ToFileUri(mainPath);
        var dependencyUri = ToFileUri(dependencyPath);
        var rootUri = rootUriIsProjectDirectory
            ? ToFileUri(workspace.PathOf("project"))
            : ToFileUri(workspace.Root);

        await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = rootUri,
                ["capabilities"] = new JsonObject(),
            });
        server.Notify("initialized", new JsonObject());
        server.Notify("textDocument/didOpen", OpenParameters(mainUri, 1, main));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);
        _ = await server.WaitForTelemetryAsync(0, "decision=Baseline");

        workspace.Write("shared/dep.ts", depV2);
        var failureTelemetryStart = server.TelemetryCount;
        server.Notify(
            "workspace/didChangeWatchedFiles",
            new JsonObject
            {
                ["changes"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["uri"] = dependencyUri,
                        ["type"] = 2,
                    },
                },
            });
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: [2322]);
        var failureLine = await server.WaitForTelemetryAsync(
            failureTelemetryStart,
            "decision=FullRebuild",
            "checked=2",
            "skipped=0",
            "observed=true",
            "recovery=None");
        output.WriteLine(failureLine);

        workspace.Write("shared/dep.ts", depV3);
        var recoveryTelemetryStart = server.TelemetryCount;
        server.Notify(
            "workspace/didChangeWatchedFiles",
            new JsonObject
            {
                ["changes"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["uri"] = dependencyUri,
                        ["type"] = 2,
                    },
                },
            });
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);
        var recoveryLine = await server.WaitForTelemetryAsync(
            recoveryTelemetryStart,
            "decision=FullRebuild",
            "checked=2",
            "skipped=0",
            "observed=true",
            "recovery=None");
        output.WriteLine(recoveryLine);

        var shutdown = await server.RequestAsync(2, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(server.StderrLines, static line => line.Contains("Compilation failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RealStdioProtocol_IncrementalModeCoversCloseCancelRenameCompletionSignatureAndErrorRecovery()
    {
        const string config = """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"esnext","moduleResolution":"bundler","lib":["es2022"],"types":[]},"include":["src/**/*.ts"]}
            """;
        const string model = """
            export interface User {
                id: number;
                name: string;
            }

            export class Counter {
                count: number = 0;

                increment(step: number): number {
                    return this.count + step;
                }
            }

            export function combine(left: number, right: number): number {
                return left + right;
            }

            export function formatUser(user: User, prefix?: string): string {
                return `${prefix ?? ">"}${user.name}`;
            }
            """;
        const string mainV1 = """
            import { Counter, User, combine, formatUser } from "./model";

            const user: User = { id: 1, name: "Ada" };
            const counter = new Counter();

            export const basic = combine(1, 2);
            export const summary = formatUser(user, "pre");
            export const total = counter.increment(2);
            """;
        const string mainSyntaxError = """
            import { Counter, User, combine, formatUser } from "./model";

            const user: User = { id: 1, name: "Ada" };
            const counter = new Counter();
            counter.;

            export const basic = combine(1, 2);
            export const summary = formatUser(user, "pre");
            """;
        const string mainRecovered = """
            import { Counter, User, combine, formatUser } from "./model";

            const user: User = { id: 1, name: "Ada" };
            const counter = new Counter();

            export const basic = combine(1, 2);
            export const summary = formatUser(user, "pre");
            export const afterCancel = combine(3, 4);
            """;
        const string mainIncremental = mainV1 + "\nexport const incrementalMarker = 1;\n";
        const string closeValid = "export const closeTarget: number = 1;\n";
        const string overlayValid = "export const overlayDoc: number = 1;\n";

        using var workspace = new ProtocolWorkspace("real-protocol-incremental-combo");
        workspace.Write("tsconfig.json", config);
        workspace.Write("src/model.ts", model);
        workspace.Write("src/main.ts", mainV1);
        workspace.Write("src/closeTarget.ts", closeValid);
        workspace.Write("src/overlayDoc.ts", "export const overlayDoc: number = \"disk error\";\n");
        workspace.Write("src/isolated/one.ts", "export const one: number = 1;\n");
        workspace.Write("src/isolated/two.ts", "export const two: number = 2;\n");

        var lspDll = FindLspDll();
        await using var server = RealLspServer.Start(lspDll, workspace.Root, "--incremental");
        var mainPath = workspace.PathOf("src/main.ts");
        var modelPath = workspace.PathOf("src/model.ts");
        var closeTargetPath = workspace.PathOf("src/closeTarget.ts");
        var overlayDocPath = workspace.PathOf("src/overlayDoc.ts");
        var mainUri = ToFileUri(mainPath);
        var modelUri = ToFileUri(modelPath);
        var closeTargetUri = ToFileUri(closeTargetPath);
        var overlayDocUri = ToFileUri(overlayDocPath);

        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        var capabilities = initialize["result"]?["capabilities"];
        Assert.NotNull(capabilities?["completionProvider"]);
        Assert.NotNull(capabilities?["signatureHelpProvider"]);
        server.Notify("initialized", new JsonObject());

        server.Notify("textDocument/didOpen", OpenParameters(mainUri, 1, mainV1));
        server.Notify("textDocument/didOpen", OpenParameters(closeTargetUri, 1, closeValid));
        server.Notify("textDocument/didOpen", OpenParameters(overlayDocUri, 1, overlayValid));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(closeTargetUri, expectedVersion: 1, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(overlayDocUri, expectedVersion: 1, expectedCodes: []);
        _ = await server.WaitForTelemetryAsync(0, "decision=Baseline");

        // Closing one document refreshes its disk content while another document's overlay stays
        // authoritative, all on the opt-in semantic incremental generation.
        workspace.Write("src/closeTarget.ts", "export const closeTarget: number = \"disk error\";\n");
        var closeTelemetryStart = server.TelemetryCount;
        server.Notify(
            "textDocument/didClose",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = closeTargetUri },
            });
        await server.WaitForDiagnosticsAsync(closeTargetUri, expectedVersion: null, expectedCodes: [2322]);
        var closeLine = await server.WaitForTelemetryAsync(
            closeTelemetryStart,
            "decision=Incremental",
            "recovery=None");
        output.WriteLine(closeLine);

        var overlayToken = FindTokenPosition(overlayValid, "overlayDoc");
        var overlayHover = await server.RequestAsync(
            10,
            "textDocument/hover",
            PositionParameters(overlayDocUri, overlayToken.Line, overlayToken.Character + 1));
        Assert.Equal(
            "overlayDoc: number",
            overlayHover["result"]?["contents"]?["value"]?.GetValue<string>());

        var overlayCloseTelemetryStart = server.TelemetryCount;
        server.Notify(
            "textDocument/didClose",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = overlayDocUri },
            });
        await server.WaitForDiagnosticsAsync(overlayDocUri, expectedVersion: null, expectedCodes: [2322]);
        var overlayCloseLine = await server.WaitForTelemetryAsync(
            overlayCloseTelemetryStart,
            "decision=Incremental",
            "recovery=None");
        output.WriteLine(overlayCloseLine);

        // A syntax error must recover queries on the exact projected incremental generation.
        var syntaxErrorTelemetryStart = server.TelemetryCount;
        server.Notify("textDocument/didChange", ChangeParameters(mainUri, 2, mainSyntaxError));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 2, expectedCodes: [1003]);
        var syntaxErrorLine = await server.WaitForTelemetryAsync(
            syntaxErrorTelemetryStart,
            "decision=FullRebuild",
            "eligible=false",
            "fallbacks=GraphCaptureUnsupported:1",
            "recovery=None");
        output.WriteLine(syntaxErrorLine);

        var syntaxLines = mainSyntaxError.Split('\n');
        var incompleteMemberLine = Array.FindIndex(syntaxLines, static line => line.Trim() == "counter.;");
        Assert.True(incompleteMemberLine >= 0);
        var syntaxCompletion = await server.RequestAsync(
            20,
            "textDocument/completion",
            PositionParameters(
                mainUri,
                incompleteMemberLine,
                syntaxLines[incompleteMemberLine].IndexOf('.') + 1));
        var syntaxLabels = CompletionLabels(syntaxCompletion);
        Assert.Contains("count", syntaxLabels);
        Assert.Contains("increment", syntaxLabels);

        var recoveryTelemetryStart = server.TelemetryCount;
        server.Notify("textDocument/didChange", ChangeParameters(mainUri, 3, mainV1));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 3, expectedCodes: []);
        var recoveryLine = await server.WaitForTelemetryAsync(
            recoveryTelemetryStart,
            "decision=FullRebuild",
            "eligible=true",
            "fallbacks=SessionIneligible:1",
            "recovery=None");
        output.WriteLine(recoveryLine);

        var incrementalTelemetryStart = server.TelemetryCount;
        server.Notify("textDocument/didChange", ChangeParameters(mainUri, 4, mainIncremental));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 4, expectedCodes: []);
        var incrementalLine = await server.WaitForTelemetryAsync(
            incrementalTelemetryStart,
            "decision=Incremental",
            "recovery=None");
        output.WriteLine(incrementalLine);

        var incrementalScopeToken = FindTokenPosition(mainIncremental, "counter");
        var incrementalCompletion = await server.RequestAsync(
            23,
            "textDocument/completion",
            PositionParameters(mainUri, incrementalScopeToken.Line, incrementalScopeToken.Character + 3));
        Assert.Contains("counter", CompletionLabels(incrementalCompletion));

        var basicArgument = FindTokenPosition(mainIncremental, "2);");
        var signature = await server.RequestAsync(
            21,
            "textDocument/signatureHelp",
            PositionParameters(mainUri, basicArgument.Line, basicArgument.Character + 1));
        var signatures = signature["result"]?["signatures"]?.AsArray();
        Assert.NotNull(signatures);
        var singleSignature = Assert.Single(signatures!);
        Assert.Contains(
            "combine(left: number, right: number",
            singleSignature?["label"]?.GetValue<string>() ?? string.Empty,
            StringComparison.Ordinal);
        var signatureParameters = singleSignature?["parameters"]?.AsArray();
        Assert.NotNull(signatureParameters);
        Assert.Equal(2, signatureParameters!.Count);
        Assert.Equal("left", signatureParameters[0]?["label"]?.GetValue<string>());
        Assert.Equal("right", signatureParameters[1]?["label"]?.GetValue<string>());
        Assert.Equal(1, signature["result"]?["activeParameter"]?.GetValue<int>() ?? -1);

        var renamePosition = FindTokenPosition(mainIncremental, "combine(1, 2)");
        var rename = await server.RequestAsync(
            22,
            "textDocument/rename",
            RenameParameters(mainUri, renamePosition.Line, renamePosition.Character + 2, "joinNumbers"));
        var renameChanges = rename["result"]?["changes"]?.AsObject();
        Assert.NotNull(renameChanges);
        Assert.True(renameChanges!.ContainsKey(modelUri));
        Assert.True(renameChanges.ContainsKey(mainUri));
        Assert.True((renameChanges[modelUri]?.AsArray().Count ?? 0) > 0);
        Assert.True((renameChanges[mainUri]?.AsArray().Count ?? 0) >= 2);
        Assert.All(
            renameChanges[modelUri]!.AsArray(),
            static edit => Assert.Equal("joinNumbers", edit?["newText"]?.GetValue<string>()));

        // Client cancellation must observe the published frontier and return -32800.
        var filler = string.Join(
            "\n",
            Enumerable.Range(0, 1200).Select(static index => "const completionFiller" + index + " = " + index + ";"));
        var mainSlowV5 = mainIncremental + "\n" + filler + "\n";
        server.Notify("textDocument/didChange", ChangeParameters(mainUri, 5, mainSlowV5));
        const int completionCancelId = 400;
        server.SendRequest(
            completionCancelId,
            "textDocument/completion",
            PositionParameters(mainUri, basicArgument.Line, basicArgument.Character + 1));
        server.Notify("$/cancelRequest", new JsonObject { ["id"] = completionCancelId });
        var cancelledCompletion = await server.WaitForResponseAsync(completionCancelId, "completion");
        Assert.Equal(-32800, cancelledCompletion["error"]?["code"]?.GetValue<int>() ?? 0);

        // A document change supersedes an in-flight rename and returns null; the following
        // generation must remain queryable and recover incrementally.
        var renameCancelTelemetryStart = server.TelemetryCount;
        const string staleRenameSuffix = "// stale rename generation\n";
        server.Notify(
            "textDocument/didChange",
            ChangeParameters(
                mainUri,
                6,
                Changes(Partial(RangeAt(mainSlowV5, mainSlowV5.Length, mainSlowV5.Length), staleRenameSuffix))));
        const int staleRenameId = 401;
        server.SendRequest(
            staleRenameId,
            "textDocument/rename",
            RenameParameters(mainUri, renamePosition.Line, renamePosition.Character + 2, "staleName"));
        server.Notify("textDocument/didChange", ChangeParameters(mainUri, 7, mainRecovered));
        var staleRename = await server.WaitForResponseAsync(staleRenameId, "rename");
        Assert.True(staleRename.AsObject().ContainsKey("result"));
        Assert.Null(staleRename["result"]);
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 7, expectedCodes: []);
        var renameCancelLine = await server.WaitForTelemetryAsync(
            renameCancelTelemetryStart,
            "decision=Incremental",
            "recovery=None");
        output.WriteLine(renameCancelLine);

        var recoveredScopeToken = FindTokenPosition(mainRecovered, "counter");
        var recoveredCompletion = await server.RequestAsync(
            402,
            "textDocument/completion",
            PositionParameters(mainUri, recoveredScopeToken.Line, recoveredScopeToken.Character + 3));
        Assert.Contains("counter", CompletionLabels(recoveredCompletion));

        var recoveredArgument = FindTokenPosition(mainRecovered, "2);");
        var recoveredSignature = await server.RequestAsync(
            403,
            "textDocument/signatureHelp",
            PositionParameters(mainUri, recoveredArgument.Line, recoveredArgument.Character + 1));
        Assert.Single(recoveredSignature["result"]?["signatures"]?.AsArray() ?? new JsonArray());
        Assert.Equal(1, recoveredSignature["result"]?["activeParameter"]?.GetValue<int>() ?? -1);

        var freshRenamePosition = FindTokenPosition(mainRecovered, "combine(1, 2)");
        var freshRename = await server.RequestAsync(
            404,
            "textDocument/rename",
            RenameParameters(mainUri, freshRenamePosition.Line, freshRenamePosition.Character + 2, "joinNumbers"));
        var freshChanges = freshRename["result"]?["changes"]?.AsObject();
        Assert.NotNull(freshChanges);
        Assert.True(freshChanges!.ContainsKey(modelUri));
        Assert.True(freshChanges.ContainsKey(mainUri));

        server.Notify(
            "textDocument/didClose",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = mainUri },
            });
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: null, expectedCodes: []);
        var closedCompletion = await server.RequestAsync(
            410,
            "textDocument/completion",
            PositionParameters(mainUri, 0, 0));
        Assert.True(closedCompletion.AsObject().ContainsKey("result"));
        Assert.Null(closedCompletion["result"]);
        var closedSignature = await server.RequestAsync(
            411,
            "textDocument/signatureHelp",
            PositionParameters(mainUri, 0, 0));
        Assert.True(closedSignature.AsObject().ContainsKey("result"));
        Assert.Null(closedSignature["result"]);

        var shutdown = await server.RequestAsync(900, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(server.StderrLines, static line => line.Contains("Compilation failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RealStdioProtocol_IncrementalRangeEditCancelsInFlightRename()
    {
        const string config = """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"esnext","moduleResolution":"bundler","lib":["es2022"],"types":[]},"include":["src/**/*.ts"]}
            """;
        const string model = """
            export function combine(left: number, right: number): number {
                return left + right;
            }
            """;
        const string mainV1 = """
            import { combine } from "./model";
            export const basic = combine(1, 2);
            """;

        using var workspace = new ProtocolWorkspace("real-protocol-range-cancel-rename");
        workspace.Write("tsconfig.json", config);
        workspace.Write("src/model.ts", model);
        workspace.Write("src/main.ts", mainV1);

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root, "--incremental");
        var mainPath = workspace.PathOf("src/main.ts");
        var modelPath = workspace.PathOf("src/model.ts");
        var mainUri = ToFileUri(mainPath);
        var modelUri = ToFileUri(modelPath);

        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        Assert.Equal(
            2,
            initialize["result"]?["capabilities"]?["textDocumentSync"]?.GetValue<int>() ?? 0);
        server.Notify("initialized", new JsonObject());
        server.Notify("textDocument/didOpen", OpenParameters(mainUri, 1, mainV1));
        server.Notify("textDocument/didOpen", OpenParameters(modelUri, 1, model));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(modelUri, expectedVersion: 1, expectedCodes: []);

        // Make the rename query expensive enough to remain in flight while the range edit
        // reaches the stdio loop.
        var filler = string.Join(
            "\n",
            Enumerable.Range(0, 3000).Select(static index => "const renameFiller" + index + " = " + index + ";"));
        var mainV2 = mainV1 + "\n" + filler + "\n";
        server.Notify("textDocument/didChange", ChangeParameters(mainUri, 2, mainV2));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 2, expectedCodes: []);

        var renamePosition = FindTokenPosition(mainV2, "combine(1, 2)");
        const int inFlightRenameId = 501;
        server.SendRequest(
            inFlightRenameId,
            "textDocument/rename",
            RenameParameters(mainUri, renamePosition.Line, renamePosition.Character + 2, "staleName"));

        // This localized range replacement is the edit that supersedes the in-flight rename.
        const string replacement = "combine(7, 8)";
        var mainV3 = mainV2.Replace("combine(1, 2)", replacement, StringComparison.Ordinal);
        server.Notify(
            "textDocument/didChange",
            ChangeParameters(
                mainUri,
                3,
                Changes(Partial(RangeForToken(mainV2, "combine(1, 2)"), replacement))));

        var cancelledRename = await server.WaitForResponseAsync(inFlightRenameId, "rename");
        Assert.True(cancelledRename.AsObject().ContainsKey("result"));
        Assert.Null(cancelledRename["result"]);
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 3, expectedCodes: []);

        var recoveredPosition = FindTokenPosition(mainV3, replacement);
        var recoveredRename = await server.RequestAsync(
            502,
            "textDocument/rename",
            RenameParameters(mainUri, recoveredPosition.Line, recoveredPosition.Character + 2, "joinNumbers"));
        var changes = recoveredRename["result"]?["changes"]?.AsObject();
        Assert.NotNull(changes);
        Assert.True(changes!.ContainsKey(mainUri));
        Assert.True(changes.ContainsKey(modelUri));
        Assert.All(
            changes[mainUri]!.AsArray(),
            static edit => Assert.Equal("joinNumbers", edit?["newText"]?.GetValue<string>()));

        var shutdown = await server.RequestAsync(900, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(server.StderrLines, static line => line.Contains("Compilation failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RealStdioProtocol_IncrementalRangeSyncCoversUtf16CrlfFullContentAtomicVersionAndMultiDocumentState()
    {
        const string firstV1 =
            "export const greeting = \"😀 old\";\r\nexport const count: number = 1;\r\n";
        const string insertedLine = "export const added = \"😀\";\r\n";
        var afterInsertion = insertedLine + firstV1;
        var firstV2 = afterInsertion
            .Replace("old", "new", StringComparison.Ordinal)
            .Replace("= 1;", "= \"bad\";", StringComparison.Ordinal);
        var firstV3 = firstV2.Replace("\"bad\"", "1", StringComparison.Ordinal);
        var firstV4 = firstV3.Replace("new", "latest", StringComparison.Ordinal);
        const string secondV1 = "export const other: string = \"two\";\n";
        const string secondV2 = "export const other: string = 2;\n";

        using var workspace = new ProtocolWorkspace("real-protocol-incremental-range-sync");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/first.ts", firstV1);
        workspace.Write("src/second.ts", secondV1);

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root, "--incremental");
        var firstUri = ToFileUri(workspace.PathOf("src/first.ts"));
        var secondUri = ToFileUri(workspace.PathOf("src/second.ts"));

        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        var capabilities = initialize["result"]?["capabilities"];
        Assert.Equal(2, capabilities?["textDocumentSync"]?.GetValue<int>() ?? 0);
        Assert.Equal("utf-16", capabilities?["positionEncoding"]?.GetValue<string>());
        server.Notify("initialized", new JsonObject());

        server.Notify("textDocument/didOpen", OpenParameters(firstUri, 1, firstV1));
        server.Notify("textDocument/didOpen", OpenParameters(secondUri, 1, secondV1));
        await server.WaitForDiagnosticsAsync(firstUri, expectedVersion: 1, expectedCodes: []);
        await server.WaitForDiagnosticsAsync(secondUri, expectedVersion: 1, expectedCodes: []);

        // One notification applies all ranges sequentially to the evolving document. The second
        // and third ranges use coordinates in the text produced by the preceding change, and
        // the greeting token follows a supplementary UTF-16 character on a CRLF line.
        var countSearchStart = afterInsertion.IndexOf("count:", StringComparison.Ordinal);
        Assert.True(countSearchStart >= 0);
        server.Notify(
            "textDocument/didChange",
            ChangeParameters(
                firstUri,
                2,
                Changes(
                    Partial(RangeAt(firstV1, 0, 0), insertedLine),
                    Partial(RangeForToken(afterInsertion, "1", countSearchStart), "\"bad\""),
                    Partial(RangeForToken(afterInsertion, "old"), "new"))));
        var firstDiagnosticsV2 = await server.WaitForDiagnosticsAsync(firstUri, expectedVersion: 2, expectedCodes: [2322]);
        var firstItemsV2 = firstDiagnosticsV2["params"]?["diagnostics"]?.AsArray();
        Assert.NotNull(firstItemsV2);
        var firstDiagnosticV2 = Assert.Single(firstItemsV2!);
        Assert.Equal(2, firstDiagnosticV2?["range"]?["start"]?["line"]?.GetValue<int>() ?? -1);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/first.ts"] = firstV2,
                ["src/second.ts"] = secondV1,
            },
            ("src/first.ts", 2),
            ("src/second.ts", 1));

        // Whole-document changes remain valid in incremental sync mode.
        server.Notify("textDocument/didChange", ChangeParameters(secondUri, 2, secondV2));
        var secondDiagnosticsV2 = await server.WaitForDiagnosticsAsync(secondUri, expectedVersion: 2, expectedCodes: [2322]);
        var secondItemsV2 = secondDiagnosticsV2["params"]?["diagnostics"]?.AsArray();
        Assert.NotNull(secondItemsV2);
        Assert.Equal(
            0,
            Assert.Single(secondItemsV2!)?["range"]?["start"]?["line"]?.GetValue<int>() ?? -1);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/first.ts"] = firstV2,
                ["src/second.ts"] = secondV2,
            },
            ("src/first.ts", 2),
            ("src/second.ts", 2));

        // Two invalid version-3 notifications each start with a would-be edit. Neither text nor
        // version may advance, so a subsequent valid version-3 edit must still be accepted.
        server.Notify(
            "textDocument/didChange",
            ChangeParameters(
                firstUri,
                3,
                Changes(
                    Partial(RangeForToken(firstV2, "added"), "ghost"),
                    Partial(ExplicitRange(2, -1, 2, -1), "x"))));
        server.Notify(
            "textDocument/didChange",
            ChangeParameters(
                firstUri,
                3,
                Changes(
                    Partial(RangeForToken(firstV2, "added"), "ghost"),
                    Partial(ExplicitRange(2, 5, 2, 2), "x"))));

        var countStartV2 = firstV2.IndexOf("count:", StringComparison.Ordinal);
        Assert.True(countStartV2 >= 0);
        server.Notify(
            "textDocument/didChange",
            ChangeParameters(
                firstUri,
                3,
                Changes(Partial(RangeForToken(firstV2, "\"bad\"", countStartV2), "1"))));
        await server.WaitForDiagnosticsAsync(firstUri, expectedVersion: 3, expectedCodes: []);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/first.ts"] = firstV3,
                ["src/second.ts"] = secondV2,
            },
            ("src/first.ts", 3),
            ("src/second.ts", 2));

        var addedToken = FindTokenPosition(firstV3, "added");
        var addedHover = await server.RequestAsync(
            50,
            "textDocument/hover",
            PositionParameters(firstUri, addedToken.Line, addedToken.Character + 1));
        var hoverValue = addedHover["result"]?["contents"]?["value"]?.GetValue<string>();
        Assert.NotNull(hoverValue);
        Assert.StartsWith("added:", hoverValue, StringComparison.Ordinal);

        // A duplicate/stale version 3 must be ignored. The following version-4 edit remains
        // clean only when the stale assignment did not reach the overlay.
        var countStartV3 = firstV3.IndexOf("count:", StringComparison.Ordinal);
        Assert.True(countStartV3 >= 0);
        server.Notify(
            "textDocument/didChange",
            ChangeParameters(
                firstUri,
                3,
                Changes(Partial(RangeForToken(firstV3, "1", countStartV3), "\"stale\""))));
        server.Notify(
            "textDocument/didChange",
            ChangeParameters(
                firstUri,
                4,
                Changes(Partial(RangeForToken(firstV3, "new"), "latest"))));
        await server.WaitForDiagnosticsAsync(firstUri, expectedVersion: 4, expectedCodes: []);
        await AssertColdDiagnosticsMatchAsync(
            server,
            workspace.Root,
            new Dictionary<string, string>
            {
                ["src/first.ts"] = firstV4,
                ["src/second.ts"] = secondV2,
            },
            ("src/first.ts", 4),
            ("src/second.ts", 2));

        var shutdown = await server.RequestAsync(900, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(server.StderrLines, static line => line.Contains("Compilation failed", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealStdioProtocol_DynamicWatchedFilesRefreshDependenciesRespectingOverlayAndRebuild(bool incremental)
    {
        const string mainV1 = "import { value } from \"./model\";\nexport const result: number = value;\n";
        using var workspace = new ProtocolWorkspace(incremental ? "real-watched-incremental" : "real-watched-default");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/model.ts", LeafV1);
        workspace.Write("src/main.ts", mainV1);

        var mainPath = workspace.PathOf("src/main.ts");
        var modelPath = workspace.PathOf("src/model.ts");
        var mainUri = ToFileUri(mainPath);
        var modelUri = ToFileUri(modelPath);
        var rootUri = ToFileUri(workspace.Root);
        string[] arguments = incremental ? ["--incremental"] : [];
        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root, arguments);

        await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = rootUri,
                ["capabilities"] = DynamicWatchedFilesCapabilities(dynamicRegistration: true),
            });
        server.Notify("initialized", new JsonObject());
        var registrationRequest = await server.WaitForServerRequestAsync("client/registerCapability");
        _ = AssertWatchedFilesRegistration(registrationRequest, rootUri);
        server.SendResponse(registrationRequest["id"], result: null);

        server.Notify("textDocument/didOpen", OpenParameters(mainUri, 1, mainV1));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);

        workspace.Write("src/model.ts", "export const value: string = \"disk\";\n");
        server.Notify("workspace/didChangeWatchedFiles", WatchedFileChange(modelUri, 2));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: [2322]);
        Assert.Contains("string", HoverText(await server.RequestAsync(2, "textDocument/hover", HoverParameters(mainUri))));

        const string overlayModel = "export const value: number = 2;\n";
        server.Notify("textDocument/didOpen", OpenParameters(modelUri, 1, overlayModel));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);
        workspace.Write("src/model.ts", "export const value: string = \"disk-under-overlay\";\n");
        server.Notify("workspace/didChangeWatchedFiles", WatchedFileChange(modelUri, 2));
        Assert.Contains("number", HoverText(await server.RequestAsync(3, "textDocument/hover", HoverParameters(mainUri))));

        server.Notify(
            "textDocument/didClose",
            new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = modelUri } });
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: [2322]);

        File.Delete(modelPath);
        server.Notify("workspace/didChangeWatchedFiles", WatchedFileChange(modelUri, 3));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: [2307]);

        workspace.Write("src/model.ts", "export const value: string = \"recreated\";\n");
        server.Notify("workspace/didChangeWatchedFiles", WatchedFileChange(modelUri, 1));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: [2322]);

        workspace.Write("src/model.ts", "export const value: string = \"racing\";\n");
        server.Notify("workspace/didChangeWatchedFiles", WatchedFileChange(modelUri, 2));
        workspace.Write("src/model.ts", "export const value: number = 3;\n");
        server.Notify("workspace/didChangeWatchedFiles", WatchedFileChange(modelUri, 2));
        Assert.Contains("number", HoverText(await server.RequestAsync(4, "textDocument/hover", HoverParameters(mainUri))));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);

        var shutdown = await server.RequestAsync(800, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(server.StderrLines, static line => line.Contains("Compilation failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RealStdioProtocol_DynamicWatchedFilesRegistrationConsumesErrorAndUnknownResponses()
    {
        using var workspace = new ProtocolWorkspace("real-watched-registration-errors");
        var rootUri = ToFileUri(workspace.Root);
        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);

        await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = rootUri,
                ["capabilities"] = DynamicWatchedFilesCapabilities(dynamicRegistration: true),
            });
        Assert.Empty(server.ServerRequests);

        server.Notify("initialized", new JsonObject());
        var registrationRequest = await server.WaitForServerRequestAsync("client/registerCapability");
        _ = AssertWatchedFilesRegistration(registrationRequest, rootUri);
        server.Notify("initialized", new JsonObject());
        server.SendResponse(
            registrationRequest["id"],
            result: null,
            error: new JsonObject
            {
                ["code"] = -32603,
                ["message"] = "registration denied by test client",
            });
        server.SendResponse(JsonValue.Create("client-unknown-response-id"), result: null);

        var hover = await server.RequestAsync(
            2,
            "textDocument/hover",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = ToFileUri(workspace.PathOf("src/missing.ts")) },
                ["position"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
            });
        Assert.True(hover.ContainsKey("result"));
        Assert.Null(hover["result"]);
        Assert.Single(
            server.ServerRequests,
            static request => request["method"]?.GetValue<string>() == "client/registerCapability");
        Assert.DoesNotContain(
            server.Messages,
            message => !message.ContainsKey("method") && SameJsonId(message["id"], registrationRequest["id"]));
        Assert.DoesNotContain(
            server.Messages,
            message => !message.ContainsKey("method") &&
                       message["id"]?.ToJsonString() == "\"client-unknown-response-id\"");
        var registrationFailure = await server.WaitForStderrAsync(
            "JSON-RPC client request 'client/registerCapability' failed");
        Assert.Contains("registration denied by test client", registrationFailure);

        var secondRoot = workspace.PathOf("second-root");
        Directory.CreateDirectory(secondRoot);
        var secondRootUri = ToFileUri(secondRoot);
        server.Notify(
            "workspace/didChangeWorkspaceFolders",
            new JsonObject
            {
                ["event"] = new JsonObject
                {
                    ["removed"] = new JsonArray(
                        new JsonObject { ["uri"] = rootUri, ["name"] = "first" }),
                    ["added"] = new JsonArray(
                        new JsonObject { ["uri"] = secondRootUri, ["name"] = "second" }),
                },
            });
        var replacementRegistration = await server.WaitForServerRequestAsync("client/registerCapability");
        _ = AssertWatchedFilesRegistration(replacementRegistration, secondRootUri);
        server.SendResponse(replacementRegistration["id"], result: null);
        Assert.Equal(
            2,
            server.ServerRequests.Count(static request =>
                request["method"]?.GetValue<string>() == "client/registerCapability"));
        Assert.DoesNotContain(
            server.ServerRequests,
            static request => request["method"]?.GetValue<string>() == "client/unregisterCapability");

        var shutdown = await server.RequestAsync(3, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
    }

    [Fact]
    public async Task RealStdioProtocol_DynamicWatchedFilesRegistrationRequiresDeclaredCapability()
    {
        using var workspace = new ProtocolWorkspace("real-watched-registration-disabled");
        var secondRoot = workspace.PathOf("second-root");
        Directory.CreateDirectory(secondRoot);
        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);

        await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = DynamicWatchedFilesCapabilities(dynamicRegistration: false),
            });
        server.Notify("initialized", new JsonObject());
        server.Notify(
            "workspace/didChangeWorkspaceFolders",
            new JsonObject
            {
                ["event"] = new JsonObject
                {
                    ["added"] = new JsonArray(
                        new JsonObject { ["uri"] = ToFileUri(secondRoot), ["name"] = "second" }),
                    ["removed"] = new JsonArray(),
                },
            });
        var hover = await server.RequestAsync(
            2,
            "textDocument/hover",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = ToFileUri(workspace.PathOf("src/missing.ts")) },
                ["position"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
            });
        Assert.True(hover.ContainsKey("result"));
        Assert.Empty(server.ServerRequests);

        var shutdown = await server.RequestAsync(3, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
    }

    [Fact]
    public async Task RealStdioProtocol_DynamicWatchedFilesRegistrationTracksWorkspaceFolderChanges()
    {
        using var workspace = new ProtocolWorkspace("real-watched-registration-workspaces");
        var firstRoot = workspace.PathOf("first-root");
        var secondRoot = workspace.PathOf("second-root");
        Directory.CreateDirectory(firstRoot);
        Directory.CreateDirectory(secondRoot);
        var firstUri = ToFileUri(firstRoot);
        var secondUri = ToFileUri(secondRoot);
        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);

        await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = firstUri,
                ["capabilities"] = DynamicWatchedFilesCapabilities(dynamicRegistration: true),
            });
        server.Notify("initialized", new JsonObject());
        var firstRegistration = await server.WaitForServerRequestAsync("client/registerCapability");
        var firstRegistrationId = AssertWatchedFilesRegistration(firstRegistration, firstUri);
        server.SendResponse(firstRegistration["id"], result: null);

        server.Notify(
            "workspace/didChangeWorkspaceFolders",
            new JsonObject
            {
                ["event"] = new JsonObject
                {
                    ["removed"] = new JsonArray(
                        new JsonObject { ["uri"] = firstUri, ["name"] = "first" }),
                    ["added"] = new JsonArray(
                        new JsonObject { ["uri"] = secondUri, ["name"] = "second" }),
                },
            });
        var unregisterRequest = await server.WaitForServerRequestAsync("client/unregisterCapability");
        var unregistrations = unregisterRequest["params"]?["unregisterations"]?.AsArray();
        Assert.NotNull(unregistrations);
        var unregister = Assert.Single(unregistrations);
        Assert.Equal(firstRegistrationId, unregister?["id"]?.GetValue<string>());
        Assert.Equal("workspace/didChangeWatchedFiles", unregister?["method"]?.GetValue<string>());
        server.SendResponse(unregisterRequest["id"], result: null);

        var secondRegistration = await server.WaitForServerRequestAsync("client/registerCapability");
        var secondRegistrationId = AssertWatchedFilesRegistration(secondRegistration, secondUri);
        Assert.NotEqual(firstRegistrationId, secondRegistrationId);
        server.SendResponse(secondRegistration["id"], result: null);

        var shutdown = await server.RequestAsync(2, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
    }

    [Fact]
    public async Task RealStdioProtocol_DynamicWatchedFilesPendingRegistrationDoesNotBlockShutdown()
    {
        using var workspace = new ProtocolWorkspace("real-watched-registration-shutdown");
        var rootUri = ToFileUri(workspace.Root);
        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);

        await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = rootUri,
                ["capabilities"] = DynamicWatchedFilesCapabilities(dynamicRegistration: true),
            });
        server.Notify("initialized", new JsonObject());
        var registrationRequest = await server.WaitForServerRequestAsync("client/registerCapability");
        _ = AssertWatchedFilesRegistration(registrationRequest, rootUri);

        var shutdown = await server.RequestAsync(2, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.SendResponse(
            registrationRequest["id"],
            result: null,
            error: new JsonObject { ["code"] = -32800, ["message"] = "cancelled while shutting down" });
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
        Assert.DoesNotContain(
            server.Messages,
            message => !message.ContainsKey("method") && SameJsonId(message["id"], registrationRequest["id"]));
        Assert.Contains(
            server.StderrLines,
            static line => line.Contains("JSON-RPC client request 'client/registerCapability' failed", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("string")]
    [InlineData("array")]
    [InlineData("number")]
    [InlineData("null")]
    [InlineData("missing-fields")]
    public async Task RealStdioProtocol_DynamicWatchedFilesMalformedErrorResponseIsConsumed(string shape)
    {
        using var workspace = new ProtocolWorkspace("real-watched-malformed-error-" + shape);
        var rootUri = ToFileUri(workspace.Root);
        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);

        await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = rootUri,
                ["capabilities"] = DynamicWatchedFilesCapabilities(dynamicRegistration: true),
            });
        server.Notify("initialized", new JsonObject());
        var registrationRequest = await server.WaitForServerRequestAsync("client/registerCapability");
        _ = AssertWatchedFilesRegistration(registrationRequest, rootUri);

        var malformed = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = registrationRequest["id"]?.DeepClone(),
        };
        switch (shape)
        {
            case "string":
                malformed["error"] = "boom";
                break;
            case "array":
                malformed["error"] = new JsonArray();
                break;
            case "number":
                malformed["error"] = 42;
                break;
            case "null":
                malformed["error"] = null;
                break;
            case "missing-fields":
                break;
            default:
                throw new InvalidOperationException("Unknown malformed response shape: " + shape);
        }

        server.SendRaw(malformed);
        var hover = await server.RequestAsync(
            2,
            "textDocument/hover",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = ToFileUri(workspace.PathOf("src/missing.ts")) },
                ["position"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
            });
        Assert.True(hover.ContainsKey("result"));
        Assert.Null(hover["result"]);
        _ = await server.WaitForStderrAsync("Ignoring malformed JSON-RPC");
        Assert.DoesNotContain(
            server.StderrLines,
            static line => line.Contains("fatal:", StringComparison.Ordinal));
        Assert.DoesNotContain(
            server.Messages,
            message => !message.ContainsKey("method") && SameJsonId(message["id"], registrationRequest["id"]));

        var secondRoot = workspace.PathOf("second-root");
        Directory.CreateDirectory(secondRoot);
        var secondRootUri = ToFileUri(secondRoot);
        server.Notify(
            "workspace/didChangeWorkspaceFolders",
            new JsonObject
            {
                ["event"] = new JsonObject
                {
                    ["removed"] = new JsonArray(
                        new JsonObject { ["uri"] = rootUri, ["name"] = "first" }),
                    ["added"] = new JsonArray(
                        new JsonObject { ["uri"] = secondRootUri, ["name"] = "second" }),
                },
            });
        var replacementRegistration = await server.WaitForServerRequestAsync("client/registerCapability");
        _ = AssertWatchedFilesRegistration(replacementRegistration, secondRootUri);
        server.SendResponse(replacementRegistration["id"], result: null);
        Assert.DoesNotContain(
            server.ServerRequests,
            static request => request["method"]?.GetValue<string>() == "client/unregisterCapability");

        var shutdown = await server.RequestAsync(3, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
    }

    [Fact]
    public async Task RealStdioProtocol_DynamicWatchedFilesDoesNotPromoteFileRootToParent()
    {
        using var workspace = new ProtocolWorkspace("real-watched-file-root");
        workspace.Write("root.ts", "export const root = 1;\n");
        var fileRootUri = ToFileUri(workspace.PathOf("root.ts"));
        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);

        await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = fileRootUri,
                ["capabilities"] = DynamicWatchedFilesCapabilities(dynamicRegistration: true),
            });
        server.Notify("initialized", new JsonObject());
        var hover = await server.RequestAsync(
            2,
            "textDocument/hover",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = ToFileUri(workspace.PathOf("src/missing.ts")) },
                ["position"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
            });
        Assert.True(hover.ContainsKey("result"));
        Assert.Empty(server.ServerRequests);

        var declaredDirectory = workspace.PathOf("declared-directory");
        Directory.CreateDirectory(declaredDirectory);
        var declaredDirectoryUri = ToFileUri(declaredDirectory);
        server.Notify(
            "workspace/didChangeWorkspaceFolders",
            new JsonObject
            {
                ["event"] = new JsonObject
                {
                    ["removed"] = new JsonArray(
                        new JsonObject { ["uri"] = fileRootUri, ["name"] = "file-root" }),
                    ["added"] = new JsonArray(
                        new JsonObject { ["uri"] = declaredDirectoryUri, ["name"] = "directory" }),
                },
            });
        var registrationRequest = await server.WaitForServerRequestAsync("client/registerCapability");
        _ = AssertWatchedFilesRegistration(registrationRequest, declaredDirectoryUri);
        server.SendResponse(registrationRequest["id"], result: null);

        var shutdown = await server.RequestAsync(3, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
    }

    [Fact]
    public async Task RealStdioProtocol_DynamicWatchedFilesWaitsForInitializedBeforeRegistering()
    {
        using var workspace = new ProtocolWorkspace("real-watched-pre-initialized");
        var firstRoot = workspace.PathOf("first-root");
        var secondRoot = workspace.PathOf("second-root");
        Directory.CreateDirectory(firstRoot);
        Directory.CreateDirectory(secondRoot);
        var firstRootUri = ToFileUri(firstRoot);
        var secondRootUri = ToFileUri(secondRoot);
        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);

        await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = firstRootUri,
                ["capabilities"] = DynamicWatchedFilesCapabilities(dynamicRegistration: true),
            });
        server.Notify(
            "workspace/didChangeWorkspaceFolders",
            new JsonObject
            {
                ["event"] = new JsonObject
                {
                    ["added"] = new JsonArray(
                        new JsonObject { ["uri"] = secondRootUri, ["name"] = "second" }),
                    ["removed"] = new JsonArray(),
                },
            });
        var hover = await server.RequestAsync(
            2,
            "textDocument/hover",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = ToFileUri(workspace.PathOf("src/missing.ts")) },
                ["position"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
            });
        Assert.True(hover.ContainsKey("result"));
        Assert.Empty(server.ServerRequests);

        server.Notify("initialized", new JsonObject());
        var registrationRequest = await server.WaitForServerRequestAsync("client/registerCapability");
        _ = AssertWatchedFilesRegistration(registrationRequest, firstRootUri, secondRootUri);
        server.SendResponse(registrationRequest["id"], result: null);

        var shutdown = await server.RequestAsync(3, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
    }

    [Fact]
    public async Task RealStdioProtocol_ReferencesAndRenameHandleExplicitNamedReExportsAndGaps()
    {
        using var workspace = new ProtocolWorkspace("real-protocol-reexport-queries");
        workspace.Write("tsconfig.json", Config);
        const string modelText =
            "export const value: number = 1;\nexport const original: number = 2;\n";
        const string barrelText =
            "export { value as exportedValue } from \"./model\";\nexport { original as publicOriginal } from \"./model\";\n";
        const string mainText =
            "import { value } from \"./model\";\nexport const total: number = value;\n";
        const string consumerText =
            "import { exportedValue, exportedValue as localValue } from \"./barrel\";\nexport const sum: number = exportedValue + localValue;\n";
        const string starText = "export * from \"./model\";\n";
        const string starConsumerText =
            "import { original } from \"./star\";\nexport const leaked: number = original;\n";
        workspace.Write("src/model.ts", modelText);
        workspace.Write("src/barrel.ts", barrelText);
        workspace.Write("src/main.ts", mainText);
        workspace.Write("src/consumer.ts", consumerText);
        workspace.Write("src/star.ts", starText);
        workspace.Write("src/starConsumer.ts", starConsumerText);
        var modelPath = workspace.PathOf("src/model.ts");
        var barrelPath = workspace.PathOf("src/barrel.ts");
        var mainPath = workspace.PathOf("src/main.ts");
        var consumerPath = workspace.PathOf("src/consumer.ts");
        var starConsumerPath = workspace.PathOf("src/starConsumer.ts");
        var modelUri = ToFileUri(modelPath);
        var barrelUri = ToFileUri(barrelPath);
        var mainUri = ToFileUri(mainPath);
        var consumerUri = ToFileUri(consumerPath);
        var starConsumerUri = ToFileUri(starConsumerPath);

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);
        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        Assert.NotNull(initialize["result"]?["capabilities"]);
        server.Notify("initialized", new JsonObject());
        server.Notify("textDocument/didOpen", OpenParameters(mainUri, 1, mainText));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);
        server.Notify("textDocument/didOpen", OpenParameters(consumerUri, 1, consumerText));
        await server.WaitForDiagnosticsAsync(consumerUri, expectedVersion: 1, expectedCodes: []);
        server.Notify("textDocument/didOpen", OpenParameters(starConsumerUri, 1, starConsumerText));
        await server.WaitForDiagnosticsAsync(starConsumerUri, expectedVersion: 1, expectedCodes: []);

        var mainUse = FindTokenPosition(mainText, "value", occurrence: 1);
        var directReferences = await server.RequestAsync(
            10,
            "textDocument/references",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = mainUri },
                ["position"] = new JsonObject
                {
                    ["line"] = mainUse.Line,
                    ["character"] = mainUse.Character + 1,
                },
                ["context"] = new JsonObject { ["includeDeclaration"] = true },
            });
        var directLocations = directReferences["result"]?.AsArray();
        Assert.NotNull(directLocations);
        Assert.Equal(4, directLocations!.Count);
        var directUris = directLocations
            .Select(static location => location?["uri"]?.GetValue<string>() ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains(modelUri, directUris);
        Assert.Contains(barrelUri, directUris);
        Assert.Contains(mainUri, directUris);

        var directRename = await server.RequestAsync(
            11,
            "textDocument/rename",
            RenameParameters(mainUri, mainUse.Line, mainUse.Character + 1, "renamedValue"));
        var directChanges = directRename["result"]?["changes"]?.AsObject();
        Assert.NotNull(directChanges);
        Assert.True(directChanges!.ContainsKey(modelUri));
        Assert.True(directChanges.ContainsKey(barrelUri));
        Assert.True(directChanges.ContainsKey(mainUri));
        Assert.Equal(4, directChanges.Sum(static pair => pair.Value?.AsArray().Count ?? 0));

        var publicUse = FindTokenPosition(consumerText, "exportedValue", occurrence: 2);
        var publicReferences = await server.RequestAsync(
            12,
            "textDocument/references",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = consumerUri },
                ["position"] = new JsonObject
                {
                    ["line"] = publicUse.Line,
                    ["character"] = publicUse.Character + 1,
                },
                ["context"] = new JsonObject { ["includeDeclaration"] = true },
            });
        var publicLocations = publicReferences["result"]?.AsArray();
        Assert.NotNull(publicLocations);
        Assert.Equal(4, publicLocations!.Count);
        Assert.Contains(
            publicLocations,
            location => location?["uri"]?.GetValue<string>() == barrelUri);

        var publicRename = await server.RequestAsync(
            13,
            "textDocument/rename",
            RenameParameters(consumerUri, publicUse.Line, publicUse.Character + 1, "publicName"));
        var publicChanges = publicRename["result"]?["changes"]?.AsObject();
        Assert.NotNull(publicChanges);
        Assert.Equal(4, publicChanges!.Sum(static pair => pair.Value?.AsArray().Count ?? 0));
        Assert.Equal(1, publicChanges[barrelUri]?.AsArray().Count ?? 0);
        Assert.Equal(3, publicChanges[consumerUri]?.AsArray().Count ?? 0);
        Assert.All(
            publicChanges.SelectMany(static pair => pair.Value?.AsArray() ?? []),
            static edit => Assert.Equal("publicName", edit?["newText"]?.GetValue<string>()));

        static bool HasEditAt(
            JsonObject changes,
            string uri,
            string source,
            string token,
            int occurrence)
        {
            var position = FindTokenPosition(source, token, occurrence);
            return changes[uri]?.AsArray().Any(edit =>
                edit?["range"]?["start"]?["line"]?.GetValue<int>() == position.Line &&
                edit?["range"]?["start"]?["character"]?.GetValue<int>() == position.Character &&
                edit?["range"]?["end"]?["line"]?.GetValue<int>() == position.Line &&
                edit?["range"]?["end"]?["character"]?.GetValue<int>() == position.Character + token.Length) == true;
        }

        Assert.True(HasEditAt(publicChanges, consumerUri, consumerText, "exportedValue", 0));
        Assert.True(HasEditAt(publicChanges, consumerUri, consumerText, "exportedValue", 1));
        Assert.True(HasEditAt(publicChanges, consumerUri, consumerText, "exportedValue", 2));
        Assert.False(HasEditAt(publicChanges, consumerUri, consumerText, "localValue", 0));
        Assert.False(HasEditAt(publicChanges, consumerUri, consumerText, "localValue", 1));

        var starUse = FindTokenPosition(starConsumerText, "original", occurrence: 1);
        var starReferences = await server.RequestAsync(
            14,
            "textDocument/references",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = starConsumerUri },
                ["position"] = new JsonObject
                {
                    ["line"] = starUse.Line,
                    ["character"] = starUse.Character + 1,
                },
                ["context"] = new JsonObject { ["includeDeclaration"] = true },
            });
        Assert.Equal(-32803, starReferences["error"]?["code"]?.GetValue<int>() ?? 0);
        Assert.False(starReferences.ContainsKey("result"));

        var starRename = await server.RequestAsync(
            15,
            "textDocument/rename",
            RenameParameters(starConsumerUri, starUse.Line, starUse.Character + 1, "renamedOriginal"));
        Assert.Equal(-32803, starRename["error"]?["code"]?.GetValue<int>() ?? 0);
        Assert.False(starRename.ContainsKey("result"));

        var invalidRename = await server.RequestAsync(
            16,
            "textDocument/rename",
            RenameParameters(mainUri, mainUse.Line, mainUse.Character + 1, "not valid"));
        Assert.Equal(-32602, invalidRename["error"]?["code"]?.GetValue<int>() ?? 0);
        Assert.False(invalidRename.ContainsKey("result"));

        var shutdown = await server.RequestAsync(900, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
    }

    [Fact]
    public async Task RealStdioProtocol_SameNameValueAndTypeReExportFailsClosedOrAliasesExactly()
    {
        using var workspace = new ProtocolWorkspace("real-protocol-same-name-reexport");
        workspace.Write("tsconfig.json", Config);
        const string modelText = "export const Foo = 1;\nexport type Foo = string;\n";
        const string barrelText = "export { Foo } from \"./model\";\n";
        const string consumerText =
            "import { Foo } from \"./barrel\";\nlet item: Foo;\n";
        const string aliasedModelText = "export const Source = 1;\nexport type Source = string;\n";
        const string aliasedBarrelText =
            "export { Source as PublicAlias } from \"./aliased-model\";\n";
        const string aliasedConsumerText =
            "import { PublicAlias } from \"./aliased-barrel\";\n" +
            "export const value = PublicAlias;\n" +
            "let item: PublicAlias;\n";
        const string localAliasedConsumerText =
            "import { PublicAlias as LocalAlias } from \"./aliased-barrel\";\n" +
            "export const value = LocalAlias;\n" +
            "let item: LocalAlias;\n";
        workspace.Write("src/model.ts", modelText);
        workspace.Write("src/barrel.ts", barrelText);
        workspace.Write("src/consumer.ts", consumerText);
        workspace.Write("src/aliased-model.ts", aliasedModelText);
        workspace.Write("src/aliased-barrel.ts", aliasedBarrelText);
        workspace.Write("src/aliased-consumer.ts", aliasedConsumerText);
        workspace.Write("src/local-aliased-consumer.ts", localAliasedConsumerText);
        var aliasedBarrelPath = workspace.PathOf("src/aliased-barrel.ts");
        var aliasedModelPath = workspace.PathOf("src/aliased-model.ts");
        var consumerPath = workspace.PathOf("src/consumer.ts");
        var aliasedConsumerPath = workspace.PathOf("src/aliased-consumer.ts");
        var localAliasedConsumerPath = workspace.PathOf("src/local-aliased-consumer.ts");
        var aliasedBarrelUri = ToFileUri(aliasedBarrelPath);
        var aliasedModelUri = ToFileUri(aliasedModelPath);
        var consumerUri = ToFileUri(consumerPath);
        var aliasedConsumerUri = ToFileUri(aliasedConsumerPath);
        var localAliasedConsumerUri = ToFileUri(localAliasedConsumerPath);

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);
        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["processId"] = null,
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        Assert.NotNull(initialize["result"]?["capabilities"]);
        server.Notify("initialized", new JsonObject());
        server.Notify("textDocument/didOpen", OpenParameters(consumerUri, 1, consumerText));
        await server.WaitForDiagnosticsAsync(consumerUri, expectedVersion: 1, expectedCodes: []);
        server.Notify("textDocument/didOpen", OpenParameters(aliasedConsumerUri, 1, aliasedConsumerText));
        await server.WaitForDiagnosticsAsync(aliasedConsumerUri, expectedVersion: 1, expectedCodes: []);
        server.Notify("textDocument/didOpen", OpenParameters(localAliasedConsumerUri, 1, localAliasedConsumerText));
        await server.WaitForDiagnosticsAsync(localAliasedConsumerUri, expectedVersion: 1, expectedCodes: []);

        var typeUse = FindTokenPosition(consumerText, "Foo", occurrence: 1);
        var references = await server.RequestAsync(
            10,
            "textDocument/references",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = consumerUri },
                ["position"] = new JsonObject
                {
                    ["line"] = typeUse.Line,
                    ["character"] = typeUse.Character + 1,
                },
                ["context"] = new JsonObject { ["includeDeclaration"] = true },
            });
        Assert.Equal(-32803, references["error"]?["code"]?.GetValue<int>() ?? 0);
        Assert.False(references.ContainsKey("result"));

        var rename = await server.RequestAsync(
            11,
            "textDocument/rename",
            RenameParameters(consumerUri, typeUse.Line, typeUse.Character + 1, "NewFoo"));
        Assert.Equal(-32803, rename["error"]?["code"]?.GetValue<int>() ?? 0);
        Assert.False(rename.ContainsKey("result"));

        var aliasTypeUse = FindTokenPosition(aliasedConsumerText, "PublicAlias", occurrence: 2);
        var aliasReferences = await server.RequestAsync(
            12,
            "textDocument/references",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = aliasedConsumerUri },
                ["position"] = new JsonObject
                {
                    ["line"] = aliasTypeUse.Line,
                    ["character"] = aliasTypeUse.Character + 1,
                },
                ["context"] = new JsonObject { ["includeDeclaration"] = true },
            });
        var aliasLocations = aliasReferences["result"]?.AsArray();
        Assert.NotNull(aliasLocations);
        Assert.Equal(5, aliasLocations!.Count);

        var aliasRename = await server.RequestAsync(
            13,
            "textDocument/rename",
            RenameParameters(aliasedConsumerUri, aliasTypeUse.Line, aliasTypeUse.Character + 1, "PublicName"));
        var aliasChanges = aliasRename["result"]?["changes"]?.AsObject();
        Assert.NotNull(aliasChanges);
        Assert.Equal(5, aliasChanges!.Sum(static pair => pair.Value?.AsArray().Count ?? 0));
        Assert.Equal(1, aliasChanges[aliasedBarrelUri]?.AsArray().Count ?? 0);
        Assert.Equal(3, aliasChanges[aliasedConsumerUri]?.AsArray().Count ?? 0);
        Assert.Equal(1, aliasChanges[localAliasedConsumerUri]?.AsArray().Count ?? 0);
        Assert.False(aliasChanges.ContainsKey(aliasedModelUri));
        Assert.All(
            aliasChanges.SelectMany(static pair => pair.Value?.AsArray() ?? []),
            static edit => Assert.Equal("PublicName", edit?["newText"]?.GetValue<string>()));

        var localAliasTypeUse = FindTokenPosition(localAliasedConsumerText, "LocalAlias", occurrence: 2);
        var localAliasReferences = await server.RequestAsync(
            14,
            "textDocument/references",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = localAliasedConsumerUri },
                ["position"] = new JsonObject
                {
                    ["line"] = localAliasTypeUse.Line,
                    ["character"] = localAliasTypeUse.Character + 1,
                },
                ["context"] = new JsonObject { ["includeDeclaration"] = true },
            });
        Assert.Equal(-32803, localAliasReferences["error"]?["code"]?.GetValue<int>() ?? 0);
        Assert.False(localAliasReferences.ContainsKey("result"));

        var localAliasRename = await server.RequestAsync(
            15,
            "textDocument/rename",
            RenameParameters(localAliasedConsumerUri, localAliasTypeUse.Line, localAliasTypeUse.Character + 1, "RenamedLocal"));
        Assert.Equal(-32803, localAliasRename["error"]?["code"]?.GetValue<int>() ?? 0);
        Assert.False(localAliasRename.ContainsKey("result"));

        var shutdown = await server.RequestAsync(900, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
    }

    [Fact]
    public async Task RealStdioProtocol_QualifiedNamespaceTypeQueriesFailClosed()
    {
        using var workspace = new ProtocolWorkspace("real-protocol-qualified-namespace-types");
        workspace.Write("tsconfig.json", Config);
        const string modelText =
            "export interface Thing { x: number; }\nexport interface Direct { d: number; }\n";
        const string mainText =
            "import * as ns from \"./model\";\nlet thing: ns.Thing;\n";
        const string mainPositiveText =
            "import { Direct } from \"./model\";\nlet direct: Direct;\n";
        const string aliasedModelText = "export interface Internal { i: number; }\n";
        const string barrelText =
            "export { Internal as Public } from \"./aliased-model\";\n";
        const string mainAliasText =
            "import * as aliasNs from \"./barrel\";\nlet pub: aliasNs.Public;\n";
        workspace.Write("src/model.ts", modelText);
        workspace.Write("src/main.ts", mainText);
        workspace.Write("src/main-positive.ts", mainPositiveText);
        workspace.Write("src/aliased-model.ts", aliasedModelText);
        workspace.Write("src/barrel.ts", barrelText);
        workspace.Write("src/main-alias.ts", mainAliasText);
        var modelPath = workspace.PathOf("src/model.ts");
        var mainPath = workspace.PathOf("src/main.ts");
        var mainPositivePath = workspace.PathOf("src/main-positive.ts");
        var mainAliasPath = workspace.PathOf("src/main-alias.ts");
        var modelUri = ToFileUri(modelPath);
        var mainUri = ToFileUri(mainPath);
        var mainPositiveUri = ToFileUri(mainPositivePath);
        var mainAliasUri = ToFileUri(mainAliasPath);

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);
        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["processId"] = null,
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        Assert.NotNull(initialize["result"]?["capabilities"]);
        server.Notify("initialized", new JsonObject());
        server.Notify("textDocument/didOpen", OpenParameters(modelUri, 1, modelText));
        await server.WaitForDiagnosticsAsync(modelUri, expectedVersion: 1, expectedCodes: []);
        server.Notify("textDocument/didOpen", OpenParameters(mainUri, 1, mainText));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);
        server.Notify("textDocument/didOpen", OpenParameters(mainPositiveUri, 1, mainPositiveText));
        await server.WaitForDiagnosticsAsync(mainPositiveUri, expectedVersion: 1, expectedCodes: []);
        server.Notify("textDocument/didOpen", OpenParameters(mainAliasUri, 1, mainAliasText));
        await server.WaitForDiagnosticsAsync(mainAliasUri, expectedVersion: 1, expectedCodes: []);

        async Task AssertUnsupportedAsync(
            int firstId,
            string uri,
            int line,
            int character,
            string newName)
        {
            var references = await server.RequestAsync(
                firstId,
                "textDocument/references",
                new JsonObject
                {
                    ["textDocument"] = new JsonObject { ["uri"] = uri },
                    ["position"] = new JsonObject
                    {
                        ["line"] = line,
                        ["character"] = character + 1,
                    },
                    ["context"] = new JsonObject { ["includeDeclaration"] = true },
                });
            Assert.True(
                references["error"]?["code"]?.GetValue<int>() == -32803,
                $"references did not fail closed: {references.ToJsonString()}");
            Assert.False(references.ContainsKey("result"));
            var rename = await server.RequestAsync(
                firstId + 1,
                "textDocument/rename",
                RenameParameters(uri, line, character + 1, newName));
            Assert.True(
                rename["error"]?["code"]?.GetValue<int>() == -32803,
                $"rename did not fail closed: {rename.ToJsonString()}");
            Assert.False(rename.ContainsKey("result"));
        }

        var modelThing = FindTokenPosition(modelText, "Thing");
        await AssertUnsupportedAsync(10, modelUri, modelThing.Line, modelThing.Character, "RenamedThing");
        var qualifiedThing = FindTokenPosition(mainText, "Thing");
        await AssertUnsupportedAsync(12, mainUri, qualifiedThing.Line, qualifiedThing.Character, "RenamedThing");
        var nsRoot = FindTokenPosition(mainText, "ns.Thing");
        await AssertUnsupportedAsync(14, mainUri, nsRoot.Line, nsRoot.Character, "RenamedNs");
        var qualifiedPublic = FindTokenPosition(mainAliasText, "Public");
        await AssertUnsupportedAsync(16, mainAliasUri, qualifiedPublic.Line, qualifiedPublic.Character, "RenamedPublic");

        var directUse = FindTokenPosition(mainPositiveText, "Direct", occurrence: 1);
        var directReferences = await server.RequestAsync(
            18,
            "textDocument/references",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = mainPositiveUri },
                ["position"] = new JsonObject
                {
                    ["line"] = directUse.Line,
                    ["character"] = directUse.Character + 1,
                },
                ["context"] = new JsonObject { ["includeDeclaration"] = true },
            });
        Assert.Equal(3, directReferences["result"]?.AsArray().Count ?? 0);
        var directRename = await server.RequestAsync(
            19,
            "textDocument/rename",
            RenameParameters(mainPositiveUri, directUse.Line, directUse.Character + 1, "RenamedDirect"));
        Assert.Equal(
            3,
            directRename["result"]?["changes"]?.AsObject()
                .Sum(static pair => pair.Value?.AsArray().Count ?? 0) ?? 0);

        var shutdown = await server.RequestAsync(900, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
    }

    [Fact]
    public async Task RealStdioProtocol_LocalSameNameExportAndEmptyPositionsAreHonest()
    {
        using var workspace = new ProtocolWorkspace("real-protocol-ref22-honesty");
        workspace.Write("tsconfig.json", Config);
        const string mainText =
            "export const value: number = 1;\n\n// comment\n\nvalue;\n";
        const string localModelText =
            "const LocalFoo = 1;\ntype LocalFoo = string;\nexport { LocalFoo };\n";
        const string localConsumerText =
            "import type { LocalFoo } from \"./local-model\";\nlet item: LocalFoo;\n";
        workspace.Write("src/main.ts", mainText);
        workspace.Write("src/local-model.ts", localModelText);
        workspace.Write("src/local-consumer.ts", localConsumerText);
        var mainPath = workspace.PathOf("src/main.ts");
        var localConsumerPath = workspace.PathOf("src/local-consumer.ts");
        var mainUri = ToFileUri(mainPath);
        var localConsumerUri = ToFileUri(localConsumerPath);

        await using var server = RealLspServer.Start(FindLspDll(), workspace.Root);
        var initialize = await server.RequestAsync(
            1,
            "initialize",
            new JsonObject
            {
                ["processId"] = null,
                ["rootUri"] = ToFileUri(workspace.Root),
                ["capabilities"] = new JsonObject(),
            });
        Assert.NotNull(initialize["result"]?["capabilities"]);
        server.Notify("initialized", new JsonObject());
        server.Notify("textDocument/didOpen", OpenParameters(mainUri, 1, mainText));
        await server.WaitForDiagnosticsAsync(mainUri, expectedVersion: 1, expectedCodes: []);
        server.Notify("textDocument/didOpen", OpenParameters(localConsumerUri, 1, localConsumerText));
        await server.WaitForDiagnosticsAsync(localConsumerUri, expectedVersion: 1, expectedCodes: []);

        var emptyPositions = new (string Label, int Line, int Character, int RequestId)[]
        {
            ("blank line", 1, 0, 10),
            ("comment", 2, 3, 12),
        };
        foreach (var (label, line, character, requestId) in emptyPositions)
        {
            var references = await server.RequestAsync(
                requestId,
                "textDocument/references",
                new JsonObject
                {
                    ["textDocument"] = new JsonObject { ["uri"] = mainUri },
                    ["position"] = new JsonObject
                    {
                        ["line"] = line,
                        ["character"] = character,
                    },
                    ["context"] = new JsonObject { ["includeDeclaration"] = true },
                });
            Assert.True(references.ContainsKey("result"), $"{label}: missing result.");
            Assert.False(references.ContainsKey("error"), $"{label}: unexpected error.");
            Assert.Equal(0, references["result"]?.AsArray().Count ?? -1);

            var rename = await server.RequestAsync(
                requestId + 1,
                "textDocument/rename",
                RenameParameters(mainUri, line, character, "renamed"));
            Assert.True(rename.ContainsKey("result"), $"{label}: missing rename result.");
            Assert.False(rename.ContainsKey("error"), $"{label}: unexpected rename error.");
            Assert.Null(rename["result"]);
        }

        var validUse = FindTokenPosition(mainText, "value", occurrence: 1);
        var validReferences = await server.RequestAsync(
            14,
            "textDocument/references",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = mainUri },
                ["position"] = new JsonObject
                {
                    ["line"] = validUse.Line,
                    ["character"] = validUse.Character + 1,
                },
                ["context"] = new JsonObject { ["includeDeclaration"] = true },
            });
        Assert.Equal(2, validReferences["result"]?.AsArray().Count ?? 0);

        var localTypeUse = FindTokenPosition(localConsumerText, "LocalFoo", occurrence: 1);
        var localReferences = await server.RequestAsync(
            16,
            "textDocument/references",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = localConsumerUri },
                ["position"] = new JsonObject
                {
                    ["line"] = localTypeUse.Line,
                    ["character"] = localTypeUse.Character + 1,
                },
                ["context"] = new JsonObject { ["includeDeclaration"] = true },
            });
        Assert.Equal(-32803, localReferences["error"]?["code"]?.GetValue<int>() ?? 0);
        Assert.False(localReferences.ContainsKey("result"));
        var localRename = await server.RequestAsync(
            17,
            "textDocument/rename",
            RenameParameters(localConsumerUri, localTypeUse.Line, localTypeUse.Character + 1, "NewLocalFoo"));
        Assert.Equal(-32803, localRename["error"]?["code"]?.GetValue<int>() ?? 0);
        Assert.False(localRename.ContainsKey("result"));

        var shutdown = await server.RequestAsync(900, "shutdown", new JsonObject());
        Assert.True(shutdown.ContainsKey("result"));
        server.Notify("exit", null);
        Assert.Equal(0, await server.WaitForExitAsync());
    }

    private static async Task AssertColdDiagnosticsMatchAsync(
        RealLspServer server,
        string projectRoot,
        IReadOnlyDictionary<string, string> openOverlays,
        params (string RelativePath, int? Version)[] paths)
    {
        var overlay = FileOverlay.Create(projectRoot);
        foreach (var pair in openOverlays)
        {
            overlay = overlay.WithFile(pair.Key, pair.Value);
        }

        using var snapshot = ProjectSnapshot.Create(projectRoot, overlay);
        var cold = await snapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        var expected = LspDiagnostics.Build(cold, snapshot);
        var checkedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (relativePath, version) in paths)
        {
            var path = Path.GetFullPath(Path.Combine(projectRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            checkedPaths.Add(path);
            var uri = ToFileUri(path);
            var codes = expected.TryGetValue(path, out var items)
                ? items.Select(static item => item.Code).Distinct().Order().ToArray()
                : [];
            var payload = await server.WaitForDiagnosticsAsync(uri, version, codes);
            var expectedSignatures = items is null ? Array.Empty<string>() : Signatures(items);
            var actualSignatures = Signatures(payload);
            Assert.True(
                expectedSignatures.SequenceEqual(actualSignatures, StringComparer.Ordinal),
                $"LSP diagnostics for '{relativePath}' diverged from the cold compile.\n" +
                $"Cold:\n{string.Join("\n", expectedSignatures)}\nLSP:\n{string.Join("\n", actualSignatures)}");
        }

        foreach (var path in expected.Keys)
        {
            Assert.True(
                checkedPaths.Contains(path),
                $"Cold diagnostics contained an unchecked path '{path}'.");
        }
    }

    private static JsonObject DynamicWatchedFilesCapabilities(bool dynamicRegistration) => new()
    {
        ["workspace"] = new JsonObject
        {
            ["didChangeWatchedFiles"] = new JsonObject
            {
                ["dynamicRegistration"] = dynamicRegistration,
            },
        },
    };

    private static JsonObject WatchedFileChange(string uri, int changeType) => new()
    {
        ["changes"] = new JsonArray
        {
            new JsonObject
            {
                ["uri"] = uri,
                ["type"] = changeType,
            },
        },
    };

    private static JsonObject HoverParameters(string uri) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = 1, ["character"] = 30 },
    };

    private static string HoverText(JsonObject response)
    {
        var value = response["result"]?["contents"]?["value"]?.GetValue<string>();
        Assert.False(string.IsNullOrWhiteSpace(value), "Expected a plaintext hover value.");
        return value!;
    }

    private static string AssertWatchedFilesRegistration(JsonObject request, params string[] expectedBaseUris)
    {
        Assert.Equal("2.0", request["jsonrpc"]?.GetValue<string>());
        Assert.NotNull(request["id"]);
        var registrations = Assert.IsType<JsonArray>(request["params"]?["registrations"]);
        var registration = Assert.IsType<JsonObject>(Assert.Single(registrations));
        Assert.Equal("workspace/didChangeWatchedFiles", registration["method"]?.GetValue<string>());
        var registrationId = registration["id"]?.GetValue<string>();
        Assert.False(string.IsNullOrWhiteSpace(registrationId));
        var watchers = Assert.IsType<JsonArray>(registration["registerOptions"]?["watchers"]);
        var actualPairs = new List<(string BaseUri, string Pattern)>();
        foreach (var watcherNode in watchers)
        {
            var watcher = Assert.IsType<JsonObject>(watcherNode);
            var glob = Assert.IsType<JsonObject>(watcher["globPattern"]);
            actualPairs.Add((
                glob["baseUri"]?.GetValue<string>() ?? string.Empty,
                glob["pattern"]?.GetValue<string>() ?? string.Empty));
            Assert.Equal(7, watcher["kind"]?.GetValue<int>());
        }

        var expectedPatterns = new[]
        {
            "**/*.cjs", "**/*.cts", "**/*.js", "**/*.json", "**/*.jsx",
            "**/*.mjs", "**/*.mts", "**/*.ts", "**/*.tsx",
        };
        var expectedPairs = expectedBaseUris
            .SelectMany(baseUri => expectedPatterns.Select(pattern => (BaseUri: baseUri, Pattern: pattern)))
            .OrderBy(static pair => pair.BaseUri, StringComparer.Ordinal)
            .ThenBy(static pair => pair.Pattern, StringComparer.Ordinal)
            .ToArray();
        var orderedActualPairs = actualPairs
            .OrderBy(static pair => pair.BaseUri, StringComparer.Ordinal)
            .ThenBy(static pair => pair.Pattern, StringComparer.Ordinal)
            .ToArray();
        Assert.True(
            expectedPairs.SequenceEqual(orderedActualPairs),
            "Unexpected watched-file glob set: " +
            string.Join(", ", orderedActualPairs.Select(static pair => $"{pair.BaseUri}:{pair.Pattern}")));
        return registrationId!;
    }

    private static bool SameJsonId(JsonNode? left, JsonNode? right) =>
        string.Equals(left?.ToJsonString(), right?.ToJsonString(), StringComparison.Ordinal);

    private static JsonObject OpenParameters(string uri, int version, string text) => new()
    {
        ["textDocument"] = new JsonObject
        {
            ["uri"] = uri,
            ["languageId"] = "typescript",
            ["version"] = version,
            ["text"] = text,
        },
    };

    private static JsonObject ChangeParameters(string uri, int version, string text) =>
        ChangeParameters(uri, version, Changes(new JsonObject { ["text"] = text }));

    private static JsonObject ChangeParameters(string uri, int version, JsonArray contentChanges) => new()
    {
        ["textDocument"] = new JsonObject
        {
            ["uri"] = uri,
            ["version"] = version,
        },
        ["contentChanges"] = contentChanges,
    };

    private static JsonArray Changes(params JsonObject[] changes)
    {
        var array = new JsonArray();
        foreach (var change in changes)
        {
            array.Add(change);
        }

        return array;
    }

    private static JsonObject Partial(JsonObject range, string text) => new()
    {
        ["range"] = range,
        ["text"] = text,
    };

    private static JsonObject ExplicitRange(
        int startLine,
        int startCharacter,
        int endLine,
        int endCharacter) => new()
    {
        ["start"] = LspPositionObject(startLine, startCharacter),
        ["end"] = LspPositionObject(endLine, endCharacter),
    };

    private static JsonObject LspPositionObject(int line, int character) => new()
    {
        ["line"] = line,
        ["character"] = character,
    };

    private static JsonObject RangeForToken(string text, string token, int searchStart = 0)
    {
        var start = text.IndexOf(token, searchStart, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Token '{token}' was not found.");
        return RangeAt(text, start, start + token.Length);
    }

    private static JsonObject RangeAt(string text, int startOffset, int endOffset)
    {
        var start = OffsetToLspPosition(text, startOffset);
        var end = OffsetToLspPosition(text, endOffset);
        return ExplicitRange(start.Line, start.Character, end.Line, end.Character);
    }

    private static (int Line, int Character) OffsetToLspPosition(string text, int offset)
    {
        Assert.InRange(offset, 0, text.Length);
        var line = 0;
        var lineStart = 0;
        var index = 0;
        while (index < offset)
        {
            if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                if (index + 2 <= offset)
                {
                    index += 2;
                    line++;
                    lineStart = index;
                    continue;
                }

                index++;
                continue;
            }

            if (text[index] is '\r' or '\n')
            {
                index++;
                line++;
                lineStart = index;
                continue;
            }

            index++;
        }

        return (line, offset - lineStart);
    }

    private static JsonObject PositionParameters(string uri, int line, int character) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject
        {
            ["line"] = line,
            ["character"] = character,
        },
    };

    private static JsonObject RenameParameters(string uri, int line, int character, string newName)
    {
        var parameters = PositionParameters(uri, line, character);
        parameters["newName"] = newName;
        return parameters;
    }

    private static string[] CompletionLabels(JsonObject response) =>
        response["result"]?["items"]?.AsArray()
            .Select(static item => item?["label"]?.GetValue<string>() ?? string.Empty)
            .ToArray()
        ?? [];

    private static string[] Signatures(IEnumerable<LspDiagnostic> diagnostics) =>
        diagnostics
            .Select(static diagnostic =>
                String.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{diagnostic.StartLine}:{diagnostic.StartCharacter}:{diagnostic.EndLine}:{diagnostic.EndCharacter}:{diagnostic.Severity}:{diagnostic.Code}:{diagnostic.Message}"))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static string[] Signatures(JsonObject payload)
    {
        var parameters = payload["params"]?.AsObject()
            ?? throw new InvalidDataException("Missing publishDiagnostics params.");
        var diagnostics = parameters["diagnostics"]?.AsArray()
            ?? throw new InvalidDataException("Missing publishDiagnostics diagnostics.");
        return diagnostics
            .Select(static node =>
            {
                var diagnostic = node?.AsObject()
                    ?? throw new InvalidDataException("Malformed diagnostic item.");
                var range = diagnostic["range"]?.AsObject()
                    ?? throw new InvalidDataException("Missing diagnostic range.");
                var start = range["start"]?.AsObject()
                    ?? throw new InvalidDataException("Missing diagnostic range start.");
                var end = range["end"]?.AsObject()
                    ?? throw new InvalidDataException("Missing diagnostic range end.");
                return String.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{start["line"]}:{start["character"]}:{end["line"]}:{end["character"]}:{diagnostic["severity"]}:{diagnostic["code"]}:{diagnostic["message"]}");
            })
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static string TelemetryField(string line, string name)
    {
        var prefix = "," + name + "=";
        var start = line.IndexOf(prefix, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Telemetry line did not contain '{name}': {line}");
        start += prefix.Length;
        var end = line.IndexOf(',', start);
        return end < 0 ? line[start..] : line[start..end];
    }

    private static (int Line, int Character) FindTokenPosition(string source, string token, int occurrence = 0)
    {
        var index = -1;
        for (var current = 0; current <= occurrence; current++)
        {
            index = source.IndexOf(token, index + 1, StringComparison.Ordinal);
            Assert.True(index >= 0, $"Token '{token}' occurrence {occurrence} was not found.");
        }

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

    private static string ToFileUri(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;

    private static string FindLspDll()
    {
        var baseDirectory = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var configuration = baseDirectory.Parent?.Name ?? "Release";
        var repoRoot = baseDirectory.Parent?.Parent?.Parent?.Parent?.Parent?.FullName;
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "tscs-lsp.dll"),
        };
        if (repoRoot is not null)
        {
            candidates.Add(Path.Combine(repoRoot, "tools", "Lsp", "bin", configuration, "net11.0", "tscs-lsp.dll"));
            candidates.Add(Path.Combine(repoRoot, "tools", "Lsp", "bin", "Release", "net11.0", "tscs-lsp.dll"));
            candidates.Add(Path.Combine(repoRoot, "tools", "Lsp", "bin", "Debug", "net11.0", "tscs-lsp.dll"));
        }

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            "Could not find tscs-lsp.dll for the real protocol test. Checked: " + string.Join(" | ", candidates));
    }

    private sealed class RealLspServer : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly JsonRpcTransport _transport;
        private readonly ConcurrentQueue<string> _stderr = new();
        private readonly object _diagnosticsGate = new();
        private readonly Dictionary<string, JsonObject> _latestDiagnostics = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _messageGate = new();
        private readonly List<JsonObject> _messages = [];
        private readonly List<JsonObject> _receivedServerRequests = [];
        private readonly HashSet<string> _consumedServerRequestKeys = new(StringComparer.Ordinal);
        private int _incrementalTelemetryCount;

        private RealLspServer(Process process)
        {
            _process = process;
            _transport = new JsonRpcTransport(process.StandardOutput.BaseStream, process.StandardInput.BaseStream);
        }

        public static RealLspServer Start(string dllPath, string workingDirectory, params string[] arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = DotnetPath,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add(dllPath);
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            var process = new Process
            {
                StartInfo = startInfo,
                EnableRaisingEvents = true,
            };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start tscs-lsp.");
            }

            var server = new RealLspServer(process);
            process.ErrorDataReceived += (_, eventArgs) =>
            {
                if (eventArgs.Data is null)
                {
                    return;
                }

                server._stderr.Enqueue(eventArgs.Data);
                if (eventArgs.Data.Contains("incremental:", StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref server._incrementalTelemetryCount);
                }
            };
            process.BeginErrorReadLine();
            return server;
        }

        public int TelemetryCount => Volatile.Read(ref _incrementalTelemetryCount);

        public string[] StderrLines => _stderr.ToArray();

        public async Task<string> WaitForStderrAsync(string fragment)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                var line = StderrLines.FirstOrDefault(candidate =>
                    candidate.Contains(fragment, StringComparison.Ordinal));
                if (line is not null)
                {
                    return line;
                }

                await Task.Delay(20);
            }

            throw new TimeoutException(
                $"Timed out waiting for stderr containing '{fragment}'. Stderr: {string.Join(" | ", StderrLines)}");
        }

        public JsonObject[] ServerRequests
        {
            get
            {
                lock (_messageGate)
                {
                    return _receivedServerRequests.Select(static request => request.DeepClone().AsObject()).ToArray();
                }
            }
        }

        public JsonObject[] Messages
        {
            get
            {
                lock (_messageGate)
                {
                    return _messages.Select(static message => message.DeepClone().AsObject()).ToArray();
                }
            }
        }

        public void Notify(string method, JsonObject? parameters)
        {
            var message = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = method,
            };
            if (parameters is not null)
            {
                message["params"] = parameters.DeepClone();
            }

            _transport.Send(message);
        }

        public void SendRequest(int id, string method, JsonObject parameters)
        {
            _transport.Send(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
                ["params"] = parameters.DeepClone(),
            });
        }

        public void SendResponse(JsonNode? id, JsonNode? result, JsonObject? error = null)
        {
            var message = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id?.DeepClone(),
            };
            if (error is not null)
            {
                message["error"] = error.DeepClone();
            }
            else
            {
                message["result"] = result?.DeepClone();
            }

            _transport.Send(message);
        }

        public void SendRaw(JsonObject message)
        {
            _transport.Send(message.DeepClone().AsObject());
        }

        public async Task<JsonObject> RequestAsync(int id, string method, JsonObject parameters)
        {
            SendRequest(id, method, parameters);
            return await WaitForResponseAsync(id, method).ConfigureAwait(false);
        }

        public async Task<JsonObject> WaitForResponseAsync(int id, string method)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(45);
            while (true)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    throw new TimeoutException($"Timed out waiting for response to {method} (id {id}).");
                }

                var message = await ReadMessageAsync(remaining);
                if (!message.ContainsKey("method") &&
                    message["id"] is JsonValue responseId &&
                    responseId.TryGetValue<int>(out var numericId) &&
                    numericId == id)
                {
                    return message;
                }
            }
        }

        public async Task<JsonObject> WaitForServerRequestAsync(string method)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(45);
            while (true)
            {
                var request = TakeUnconsumedServerRequest(method);
                if (request is not null)
                {
                    return request;
                }

                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    throw new TimeoutException(
                        $"Timed out waiting for server request {method}. Stderr: {string.Join(" | ", StderrLines)}");
                }

                await ReadMessageAsync(remaining);
            }
        }

        public async Task<JsonObject> WaitForDiagnosticsAsync(
            string uri,
            int? expectedVersion,
            IReadOnlyCollection<int> expectedCodes)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(45);
            while (true)
            {
                JsonObject? current;
                lock (_diagnosticsGate)
                {
                    _latestDiagnostics.TryGetValue(uri, out current);
                }

                if (current is not null && MatchesDiagnostics(current, uri, expectedVersion, expectedCodes))
                {
                    return current;
                }

                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    throw new TimeoutException(
                        $"Timed out waiting for diagnostics for {uri} version={expectedVersion?.ToString() ?? "closed"} " +
                        $"codes=[{string.Join(",", expectedCodes)}]. Stderr: {string.Join(" | ", StderrLines)}");
                }

                await ReadMessageAsync(remaining);
            }
        }

        public async Task<string> WaitForTelemetryAsync(int startingCount, params string[] fragments)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(45);
            while (DateTime.UtcNow < deadline)
            {
                var lines = _stderr.Where(static line => line.Contains("incremental:", StringComparison.Ordinal)).ToArray();
                for (var index = startingCount; index < lines.Length; index++)
                {
                    if (fragments.All(fragment => lines[index].Contains(fragment, StringComparison.Ordinal)))
                    {
                        return lines[index];
                    }
                }

                await Task.Delay(20);
            }

            throw new TimeoutException(
                $"Timed out waiting for incremental telemetry [{string.Join(", ", fragments)}]. " +
                $"Stderr: {string.Join(" | ", StderrLines)}");
        }

        public async Task<int> WaitForExitAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                await _process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException("Timed out waiting for tscs-lsp to exit. Stderr: " + string.Join(" | ", StderrLines));
            }

            return _process.ExitCode;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }

                await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch
            {
            }
            finally
            {
                _process.Dispose();
            }
        }

        private async Task<JsonObject> ReadMessageAsync(TimeSpan timeout)
        {
            using var cancellation = new CancellationTokenSource(timeout);
            var payload = await _transport.ReadPayloadAsync(cancellation.Token);
            if (payload is null)
            {
                throw new EndOfStreamException("tscs-lsp closed stdout while a response was expected.");
            }

            var message = JsonRpcTransport.ParsePayload(payload)?.AsObject()
                ?? throw new InvalidDataException("LSP frame did not contain a JSON object.");
            lock (_messageGate)
            {
                _messages.Add(message.DeepClone().AsObject());
                if (message.ContainsKey("method") && message["id"] is not null)
                {
                    _receivedServerRequests.Add(message.DeepClone().AsObject());
                }
            }

            if (message["method"]?.GetValue<string>() == "textDocument/publishDiagnostics" &&
                message["params"] is JsonObject parameters &&
                parameters["uri"]?.GetValue<string>() is { } uri)
            {
                lock (_diagnosticsGate)
                {
                    _latestDiagnostics[uri] = message.DeepClone().AsObject();
                }
            }

            return message;
        }

        private JsonObject? TakeUnconsumedServerRequest(string method)
        {
            lock (_messageGate)
            {
                foreach (var request in _receivedServerRequests)
                {
                    if (request["method"]?.GetValue<string>() != method)
                    {
                        continue;
                    }

                    var key = request["id"]?.ToJsonString()
                        ?? throw new InvalidDataException("Server request had no id.");
                    if (_consumedServerRequestKeys.Add(key))
                    {
                        return request.DeepClone().AsObject();
                    }
                }

                return null;
            }
        }

        private static bool MatchesDiagnostics(
            JsonObject message,
            string expectedUri,
            int? expectedVersion,
            IReadOnlyCollection<int> expectedCodes)
        {
            var parameters = message["params"]?.AsObject();
            if (parameters is null ||
                !string.Equals(parameters["uri"]?.GetValue<string>(), expectedUri, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (expectedVersion.HasValue)
            {
                if (parameters["version"]?.GetValue<int>() != expectedVersion.Value)
                {
                    return false;
                }
            }
            else if (parameters.ContainsKey("version"))
            {
                return false;
            }

            var actualCodes = (parameters["diagnostics"]?.AsArray() ?? new JsonArray())
                .Select(static diagnostic => diagnostic?["code"]?.GetValue<int>() ?? 0)
                .Distinct()
                .Order()
                .ToArray();
            return actualCodes.SequenceEqual(expectedCodes.Distinct().Order());
        }
    }

    private sealed class ProtocolWorkspace : IDisposable
    {
        public ProtocolWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-lsp-incremental",
                label,
                Guid.NewGuid().ToString("N"));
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
