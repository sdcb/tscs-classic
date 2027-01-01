using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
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
    public async Task DocumentSymbolHierarchyUsesUtf16OverlayIncompleteSyntaxAndCancellation()
    {
        using var workspace = new TemporaryWorkspace("document-symbol");
        workspace.Write("tsconfig.json", Config);
        var original = """
            export namespace Demo {
              export interface Shape<T> {
                readonly label: string;
                area(scale: number): number;
              }
              export enum Color { Red, Blue }
              export class Box<T> {
                public label = "box";
                private static count = 0;
                constructor(public value: T, private readonly hidden: number) {
                  const local = value;
                }
                get current(): T { return this.value; }
                set current(next: T) { this.value = next; }
                area(scale: number): number {
                  const inner = () => scale;
                  return inner();
                }
              }
              export type Alias = Shape<string>;
            }
            /* 😀 */ export function afterEmoji(value: number): number { return value; }
            """;
        workspace.Write("src/main.ts", original);
        var mainPath = workspace.PathOf("src/main.ts");
        var uri = ToUri(mainPath);

        await using var lsp = new LspHarness(workspace.Root);
        var initialize = await lsp.InitializeAsync(new
        {
            textDocument = new
            {
                documentSymbol = new { hierarchicalDocumentSymbolSupport = true },
            },
        });
        Assert.True(initialize["result"]!["capabilities"]!["documentSymbolProvider"]!.GetValue<bool>());
        lsp.DidOpen(uri, version: 1, original);

        lsp.Request(20, "textDocument/documentSymbol", new { textDocument = new { uri } });
        var first = await lsp.WaitResponseAsync(20);
        Assert.False(first.AsObject().ContainsKey("error"));
        var symbols = Assert.IsType<JsonArray>(first["result"]);
        Assert.Equal(["Demo", "afterEmoji"], DocumentSymbolNames(symbols));
        var demo = FindDocumentSymbol(symbols, "Demo");
        Assert.Equal(3, demo["kind"]!.GetValue<int>());
        Assert.Equal(["Shape", "Color", "Box", "Alias"], DocumentSymbolNames(Assert.IsType<JsonArray>(demo["children"])));
        var box = FindDocumentSymbol(Assert.IsType<JsonArray>(demo["children"]), "Box");
        Assert.Equal(["label", "count", "constructor", "value", "hidden", "current", "current", "area"], DocumentSymbolNames(Assert.IsType<JsonArray>(box["children"])));
        var constructor = FindDocumentSymbol(Assert.IsType<JsonArray>(box["children"]), "constructor");
        Assert.Equal(["local"], DocumentSymbolNames(Assert.IsType<JsonArray>(constructor["children"])));
        var area = FindDocumentSymbol(Assert.IsType<JsonArray>(box["children"]), "area");
        var inner = FindDocumentSymbol(Assert.IsType<JsonArray>(area["children"]), "inner");
        Assert.Empty(DocumentSymbolNames(Assert.IsType<JsonArray>(inner["children"])));
        Assert.True(symbols.All(static node => node!.AsObject().ContainsKey("selectionRange")));

        var afterEmoji = FindDocumentSymbol(symbols, "afterEmoji");
        var originalLines = original.Split('\n');
        var lineIndex = Array.FindIndex(originalLines, line => line.Contains("afterEmoji", StringComparison.Ordinal));
        var lineText = originalLines[lineIndex];
        Assert.Equal(lineIndex, afterEmoji["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(lineText.IndexOf("export", StringComparison.Ordinal), afterEmoji["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(lineText.IndexOf("afterEmoji", StringComparison.Ordinal), afterEmoji["selectionRange"]!["start"]!["character"]!.GetValue<int>());

        lsp.Request(21, "textDocument/documentSymbol", new { textDocument = new { uri } });
        var second = await lsp.WaitResponseAsync(21);
        Assert.Equal(first["result"]!.ToJsonString(), second["result"]!.ToJsonString());

        const string changed = "export const overlayOnly = 1;\nexport namespace Next { export class Item {} }\n";
        lsp.DidChange(uri, version: 2, changed);
        lsp.Request(22, "textDocument/documentSymbol", new { textDocument = new { uri } });
        var overlay = await lsp.WaitResponseAsync(22);
        Assert.Equal(["overlayOnly", "Next"], DocumentSymbolNames(Assert.IsType<JsonArray>(overlay["result"])));
        Assert.Equal(original, File.ReadAllText(mainPath));

        const string incomplete = """
            export class Partial<T> {
              constructor(public value: T) {}
              method(input: number) {
                const local = input;
                const broken = (
              }
            }
            export function stillVisible() {}
            """;
        lsp.DidChange(uri, version: 3, incomplete);
        lsp.Request(23, "textDocument/documentSymbol", new { textDocument = new { uri } });
        var partialResponse = await lsp.WaitResponseAsync(23);
        Assert.False(partialResponse.AsObject().ContainsKey("error"));
        var partialSymbols = Assert.IsType<JsonArray>(partialResponse["result"]);
        Assert.Equal(["Partial", "stillVisible"], DocumentSymbolNames(partialSymbols));
        var partial = FindDocumentSymbol(partialSymbols, "Partial");
        var partialChildren = DocumentSymbolNames(Assert.IsType<JsonArray>(partial["children"]));
        Assert.Contains("constructor", partialChildren);
        Assert.Contains("value", partialChildren);
        Assert.Contains("method", partialChildren);
        var partialMethod = FindDocumentSymbol(Assert.IsType<JsonArray>(partial["children"]), "method");
        var broken = FindDocumentSymbol(Assert.IsType<JsonArray>(partialMethod["children"]), "broken");
        var brokenLineIndex = Array.FindIndex(incomplete.Split('\n'), line => line.Contains("const broken = (", StringComparison.Ordinal));
        Assert.Equal(brokenLineIndex, broken["range"]!["end"]!["line"]!.GetValue<int>());
        Assert.Equal(incomplete.Split('\n')[brokenLineIndex].Length, broken["range"]!["end"]!["character"]!.GetValue<int>());

        var filler = string.Join('\n', Enumerable.Range(0, 1500).Select(index => $"export const cancelFiller{index} = {index};"));
        lsp.DidChange(uri, version: 4, original + "\n" + filler + "\n");
        lsp.Request(24, "textDocument/documentSymbol", new { textDocument = new { uri } });
        lsp.Notification("$/cancelRequest", new { id = 24 });
        var cancelled = await lsp.WaitResponseAsync(24);
        Assert.Equal(-32800, cancelled["error"]!["code"]!.GetValue<int>());

        lsp.DidChange(uri, version: 5, original);
        lsp.Request(25, "textDocument/documentSymbol", new { textDocument = new { uri } });
        var recovered = await lsp.WaitResponseAsync(25);
        Assert.Equal(["Demo", "afterEmoji"], DocumentSymbolNames(Assert.IsType<JsonArray>(recovered["result"])));

        lsp.Request(26, "textDocument/documentSymbol", new { });
        var invalid = await lsp.WaitResponseAsync(26);
        Assert.Equal(-32602, invalid["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task DocumentSymbolFallsBackToFlatSymbolInformationWithoutHierarchyCapability()
    {
        using var workspace = new TemporaryWorkspace("document-symbol-flat");
        workspace.Write("tsconfig.json", Config);
        const string source = """
            export namespace Demo {
              export class Box {
                method() { const local = 1; }
              }
            }
            export const root = 1;
            """;
        workspace.Write("src/main.ts", source);
        var mainPath = workspace.PathOf("src/main.ts");
        var uri = ToUri(mainPath);

        await using var lsp = new LspHarness(workspace.Root);
        var initialize = await lsp.InitializeAsync();
        Assert.True(initialize["result"]!["capabilities"]!["documentSymbolProvider"]!.GetValue<bool>());
        lsp.DidOpen(uri, version: 1, source);
        lsp.Request(30, "textDocument/documentSymbol", new { textDocument = new { uri } });
        var response = await lsp.WaitResponseAsync(30);
        Assert.False(response.AsObject().ContainsKey("error"));
        var flat = Assert.IsType<JsonArray>(response["result"]);
        Assert.Equal(["Demo", "Box", "method", "local", "root"], DocumentSymbolNames(flat));
        foreach (var itemNode in flat)
        {
            var item = Assert.IsType<JsonObject>(itemNode);
            Assert.True(item.ContainsKey("location"));
            Assert.False(item.ContainsKey("selectionRange"));
            Assert.False(item.ContainsKey("children"));
            Assert.Equal(uri, item["location"]!["uri"]!.GetValue<string>());
            Assert.NotNull(item["location"]!["range"]);
        }

        Assert.Null(flat[0]!["containerName"]);
        Assert.Equal("Demo", flat[1]!["containerName"]!.GetValue<string>());
        Assert.Equal("Box", flat[2]!["containerName"]!.GetValue<string>());
        Assert.Equal("method", flat[3]!["containerName"]!.GetValue<string>());
        Assert.Null(flat[4]!["containerName"]);

        lsp.Request(31, "textDocument/documentSymbol", new { textDocument = new { uri = "untitled:Untitled-1" } });
        var invalidUri = await lsp.WaitResponseAsync(31);
        Assert.Equal(-32602, invalidUri["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task DocumentSymbolMatchesOracleNamesHeritageAssignmentAliasesAndElidedBindings()
    {
        using var workspace = new TemporaryWorkspace("document-symbol-oracle-edges");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/dep.ts", "export const orig = 1;\nexport const other = 2;\nexport default orig;\n");
        const string source = """
            import d, * as nsAll from "./dep";
            import { orig as aliasLocal, other } from "./dep";
            export { aliasLocal as publicAlias } from "./dep";

            declare module 'm' {}
            declare module 'it\'s' {}
            export const names = {
              'x': 1,
              'line\nbreak': 2,
              'unicode\u0061': 3,
              ['z']: 4,
              ["w"]: 5,
              [`t`]: 6,
              [key]: 7,
            };
            function make(cb: () => void) { return null; }
            class D extends make(() => { const inner = 1; }) {
              own() {}
            }
            class H extends (class { static x = 1; }) {
              h() {}
            }
            let f;
            f = () => { const assignedInner = 1; };
            let paren;
            paren = (() => { const parenInner = 2; });
            export const [firstItem, , thirdItem = () => 1] = arr;
            """;
        workspace.Write("src/main.ts", source);
        var mainPath = workspace.PathOf("src/main.ts");
        var uri = ToUri(mainPath);

        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync(new
        {
            textDocument = new
            {
                documentSymbol = new { hierarchicalDocumentSymbolSupport = true },
            },
        });
        lsp.DidOpen(uri, version: 1, source);
        lsp.Request(40, "textDocument/documentSymbol", new { textDocument = new { uri } });
        var response = await lsp.WaitResponseAsync(40);
        Assert.False(response.AsObject().ContainsKey("error"));
        var symbols = Assert.IsType<JsonArray>(response["result"]);
        Assert.Equal(
            [
                "d", "nsAll", "aliasLocal", "other", "publicAlias",
                "\"m\"", "\"it's\"", "names", "make", "D", "H",
                "f", "f", "paren", "<function>", "firstItem", "thirdItem",
            ],
            DocumentSymbolNames(symbols));

        var names = FindDocumentSymbol(symbols, "names");
        Assert.Equal(
            ["\"x\"", "\"line\\nbreak\"", "\"unicodea\"", "\"z\"", "\"w\"", "`t`", "[key]"],
            DocumentSymbolNames(Assert.IsType<JsonArray>(names["children"])));

        var d = FindDocumentSymbol(symbols, "D");
        Assert.Equal(
            ["make() callback", "own"],
            DocumentSymbolNames(Assert.IsType<JsonArray>(d["children"])));
        var callback = FindDocumentSymbol(Assert.IsType<JsonArray>(d["children"]), "make() callback");
        Assert.Equal(["inner"], DocumentSymbolNames(Assert.IsType<JsonArray>(callback["children"])));

        var h = FindDocumentSymbol(symbols, "H");
        Assert.Equal(
            ["<class>", "h"],
            DocumentSymbolNames(Assert.IsType<JsonArray>(h["children"])));
        var nestedClass = FindDocumentSymbol(Assert.IsType<JsonArray>(h["children"]), "<class>");
        Assert.Equal(["x"], DocumentSymbolNames(Assert.IsType<JsonArray>(nestedClass["children"])));

        var assigned = FindDocumentSymbol(symbols, "f", occurrence: 1);
        Assert.Equal(12, assigned["kind"]!.GetValue<int>());
        Assert.Equal(["assignedInner"], DocumentSymbolNames(Assert.IsType<JsonArray>(assigned["children"])));
        var parenthesized = FindDocumentSymbol(symbols, "<function>");
        Assert.Equal(["parenInner"], DocumentSymbolNames(Assert.IsType<JsonArray>(parenthesized["children"])));
        Assert.DoesNotContain(",", DocumentSymbolNames(symbols));
    }

    [Fact]
    public async Task DocumentSymbolIncompletePropertyInitializerRangeIncludesOpenDelimiter()
    {
        using var workspace = new TemporaryWorkspace("document-symbol-incomplete-property");
        workspace.Write("tsconfig.json", Config);
        const string source = """
            export class PartialProp {
              value = (
            }
            export function afterProp() {}
            """;
        workspace.Write("src/main.ts", source);
        var mainPath = workspace.PathOf("src/main.ts");
        var uri = ToUri(mainPath);

        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync(new
        {
            textDocument = new
            {
                documentSymbol = new { hierarchicalDocumentSymbolSupport = true },
            },
        });
        lsp.DidOpen(uri, version: 1, source);
        lsp.Request(41, "textDocument/documentSymbol", new { textDocument = new { uri } });
        var response = await lsp.WaitResponseAsync(41);
        Assert.False(response.AsObject().ContainsKey("error"));
        var symbols = Assert.IsType<JsonArray>(response["result"]);
        Assert.Equal(["PartialProp", "afterProp"], DocumentSymbolNames(symbols));
        var partial = FindDocumentSymbol(symbols, "PartialProp");
        var value = FindDocumentSymbol(Assert.IsType<JsonArray>(partial["children"]), "value");
        var valueLine = source.Split('\n')[1];
        Assert.Equal(1, value["range"]!["end"]!["line"]!.GetValue<int>());
        Assert.Equal(valueLine.Length, value["range"]!["end"]!["character"]!.GetValue<int>());
    }

    private static string[] DocumentSymbolNames(JsonArray symbols) =>
        symbols.Select(node => node!["name"]!.GetValue<string>()).ToArray();

    private static JsonObject FindDocumentSymbol(JsonArray symbols, string name, int occurrence = 0)
    {
        var remaining = occurrence;
        foreach (var node in symbols)
        {
            var symbol = Assert.IsType<JsonObject>(node);
            if (symbol["name"]!.GetValue<string>() != name)
            {
                continue;
            }

            if (remaining-- == 0)
            {
                return symbol;
            }
        }

        throw new Xunit.Sdk.XunitException($"Symbol '{name}' occurrence {occurrence} was not found.");
    }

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

    [Fact]
    public async Task LastCloseRefreshesDiskConfigPublishesLatestDiagnosticsAndReopenStartsFresh()
    {
        const string relaxedConfig = """
            {
              "compilerOptions": {
                "strict": false,
                "noEmit": true,
                "module": "esnext",
                "moduleResolution": "bundler",
                "lib": ["es2022"],
                "types": []
              },
              "include": ["src/**/*.ts"]
            }
            """;
        const string untypedSource = "export function identity(value) { return value; }\n";
        const string typedSource = "export function identity(value: number) { return value; }\n";

        using var workspace = new TemporaryWorkspace("retire-config-refresh");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", untypedSource);
        var sourcePath = workspace.PathOf("src/a.ts");
        var sourceUri = ToUri(sourcePath);

        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync();
        lsp.DidOpen(sourceUri, version: 1, typedSource);
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(sourceUri, 1, 0)));

        // The overlay is strict-clean, while the disk copy is untyped. Changing tsconfig on
        // disk before the last close must refresh configuration for the retiring compile.
        workspace.Write("tsconfig.json", relaxedConfig);
        var firstCloseStart = lsp.Output.MessageCount;
        lsp.DidClose(sourceUri);
        var firstClosed = await lsp.WaitDiagnosticAfterAsync(
            firstCloseStart,
            sourceUri,
            version: null,
            diagnosticCount: null);
        Assert.Null(GetDiagnosticVersion(firstClosed));
        Assert.Equal(0, GetDiagnosticCount(firstClosed));

        var retired = await WaitForSessionCountsAsync(
            lsp.Server,
            expectedActive: 0,
            expectedAll: 0,
            TimeSpan.FromSeconds(5));
        Assert.True(
            retired.Active == 0 && retired.All == 0,
            $"Last close did not retire the session: active={retired.Active}, all={retired.All}.");

        // Reopening must use a fresh project session and observe the config rewritten on disk.
        workspace.Write("tsconfig.json", Config);
        var reopenStart = lsp.Output.MessageCount;
        lsp.DidOpen(sourceUri, version: 2, untypedSource);
        var reopened = await lsp.WaitDiagnosticAfterAsync(
            reopenStart,
            sourceUri,
            version: 2,
            diagnosticCount: null);
        Assert.Equal(2, GetDiagnosticVersion(reopened));
        Assert.Equal(1, GetDiagnosticCount(reopened));
        var reopenedCounts = GetSessionCounts(lsp.Server);
        Assert.Equal(1, reopenedCounts.Active);
        Assert.Equal(1, reopenedCounts.All);

        // A retiring close still publishes the latest disk diagnostic before dropping the
        // session, including when that final diagnostic is non-empty.
        var secondCloseStart = lsp.Output.MessageCount;
        lsp.DidClose(sourceUri);
        var secondClosed = await lsp.WaitDiagnosticAfterAsync(
            secondCloseStart,
            sourceUri,
            version: null,
            diagnosticCount: null);
        Assert.Null(GetDiagnosticVersion(secondClosed));
        Assert.Equal(1, GetDiagnosticCount(secondClosed));
        var retiredAgain = await WaitForSessionCountsAsync(
            lsp.Server,
            expectedActive: 0,
            expectedAll: 0,
            TimeSpan.FromSeconds(5));
        Assert.True(
            retiredAgain.Active == 0 && retiredAgain.All == 0,
            $"Second last close did not retire the session: active={retiredAgain.Active}, all={retiredAgain.All}.");
    }

    [Fact]
    public async Task ClosingOneOfMultipleDocumentsKeepsSharedSessionUntilLastClose()
    {
        const string source = "export const value: number = 1;\n";
        using var workspace = new TemporaryWorkspace("retire-shared-session");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", source);
        workspace.Write("src/b.ts", source);
        var aPath = workspace.PathOf("src/a.ts");
        var bPath = workspace.PathOf("src/b.ts");
        var aUri = ToUri(aPath);
        var bUri = ToUri(bPath);

        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync();
        lsp.DidOpen(aUri, version: 1, source);
        lsp.DidOpen(bUri, version: 1, source);
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(aUri, 1, 0)));
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(bUri, 1, 0)));

        var sharedSession = GetDocumentSession(lsp.Server, aPath);
        Assert.Same(sharedSession, GetDocumentSession(lsp.Server, bPath));

        var firstCloseStart = lsp.Output.MessageCount;
        lsp.DidClose(aUri);
        Assert.Equal(
            0,
            GetDiagnosticCount(await lsp.WaitDiagnosticAfterAsync(
                firstCloseStart,
                aUri,
                version: null,
                diagnosticCount: 0)));
        var stillOpen = await WaitForSessionCountsAsync(
            lsp.Server,
            expectedActive: 1,
            expectedAll: 1,
            TimeSpan.FromSeconds(5));
        Assert.Equal(1, stillOpen.Active);
        Assert.Equal(1, stillOpen.All);
        Assert.Same(sharedSession, GetDocumentSession(lsp.Server, bPath));

        lsp.Request(
            id: 45,
            method: "textDocument/hover",
            parameters: new
            {
                textDocument = new { uri = bUri },
                position = new { line = 0, character = 15 },
            });
        var hover = await lsp.WaitResponseAsync(45);
        Assert.False(hover.AsObject().ContainsKey("error"));
        Assert.NotNull(hover["result"]);

        var lastCloseStart = lsp.Output.MessageCount;
        lsp.DidClose(bUri);
        Assert.Equal(
            0,
            GetDiagnosticCount(await lsp.WaitDiagnosticAfterAsync(
                lastCloseStart,
                bUri,
                version: null,
                diagnosticCount: 0)));
        var retired = await WaitForSessionCountsAsync(
            lsp.Server,
            expectedActive: 0,
            expectedAll: 0,
            TimeSpan.FromSeconds(5));
        Assert.Equal(0, retired.Active);
        Assert.Equal(0, retired.All);
    }

    [Fact]
    public async Task ClosingLastDocumentRetiresManyProjectSessionsAndWeakReferencesCollect()
    {
        const int ProjectCount = 12;
        using var workspace = new TemporaryWorkspace("retire-many-projects");
        var projects = new List<(string Path, string Uri)>(ProjectCount);
        for (var index = 0; index < ProjectCount; index++)
        {
            workspace.Write($"project-{index}/tsconfig.json", Config);
            workspace.Write(
                $"project-{index}/src/main.ts",
                $"export const value{index}: number = {index};\n");
            var path = workspace.PathOf($"project-{index}/src/main.ts");
            projects.Add((path, ToUri(path)));
        }

        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync();
        var references = await OpenAndCloseProjectsAsync(lsp, projects);
        var counts = await WaitForSessionCountsAsync(
            lsp.Server,
            expectedActive: 0,
            expectedAll: 0,
            TimeSpan.FromSeconds(5));
        var collected = CollectAll(references);
        Assert.True(
            counts.Active == 0 && counts.All == 0 && collected,
            $"After closing {ProjectCount} projects: active={counts.Active}, all={counts.All}, " +
            $"weak={FailureMessage(references)}.");
        Assert.Equal(0, GetDocumentUriCount(lsp.Server));

        // Keep the server alive across collection and verify it can still serve a new project.
        GC.KeepAlive(lsp.Server);
        var probe = projects[^1];
        const string probeSource = "export const probe: number = 1;\n";
        var probeStart = lsp.Output.MessageCount;
        lsp.DidOpen(probe.Uri, version: 2, probeSource);
        Assert.Equal(
            0,
            GetDiagnosticCount(await lsp.WaitDiagnosticAfterAsync(
                probeStart,
                probe.Uri,
                version: 2,
                diagnosticCount: 0)));
        var reopened = await WaitForSessionCountsAsync(
            lsp.Server,
            expectedActive: 1,
            expectedAll: 1,
            TimeSpan.FromSeconds(5));
        Assert.Equal(1, reopened.Active);
        Assert.Equal(1, reopened.All);
        Assert.Equal(1, GetDocumentUriCount(lsp.Server));

        var probeCloseStart = lsp.Output.MessageCount;
        lsp.DidClose(probe.Uri);
        Assert.Equal(
            0,
            GetDiagnosticCount(await lsp.WaitDiagnosticAfterAsync(
                probeCloseStart,
                probe.Uri,
                version: null,
                diagnosticCount: 0)));
        var finalCounts = await WaitForSessionCountsAsync(
            lsp.Server,
            expectedActive: 0,
            expectedAll: 0,
            TimeSpan.FromSeconds(5));
        Assert.Equal(0, finalCounts.Active);
        Assert.Equal(0, finalCounts.All);
        Assert.Equal(0, GetDocumentUriCount(lsp.Server));
    }

    [Fact]
    public async Task DidCloseSupersededByDidOpenKeepsSessionAndRepeatedRacesPublishLatest()
    {
        const string cleanSource = "export const value: number = 1;\n";
        const string errorSource = "export const value: number = \"bad\";\n";
        using var workspace = new TemporaryWorkspace("retire-close-open-race");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", cleanSource);
        var sourcePath = workspace.PathOf("src/a.ts");
        var sourceUri = ToUri(sourcePath);

        await using var lsp = new LspHarness(workspace.Root);
        await lsp.InitializeAsync();
        lsp.DidOpen(sourceUri, version: 1, cleanSource);
        Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(sourceUri, 1, 0)));
        var originalSession = GetDocumentSession(lsp.Server, sourcePath);
        var compileGate = Assert.IsType<SemaphoreSlim>(
            GetFieldValue(typeof(LspServer), lsp.Server, "_compileGate"));
        Assert.True(await compileGate.WaitAsync(TimeSpan.FromSeconds(5)));
        var gateHeld = true;
        try
        {
            var raceStart = lsp.Output.MessageCount;
            lsp.DidClose(sourceUri);
            lsp.DidOpen(sourceUri, version: 2, errorSource);
            lsp.Request(600, "workspace/retireRaceBarrier", parameters: new { });
            var barrier = await lsp.WaitResponseAsync(600);
            Assert.True(barrier.AsObject().ContainsKey("error"));

            compileGate.Release();
            gateHeld = false;
            var latest = await lsp.WaitDiagnosticAfterAsync(
                raceStart,
                sourceUri,
                version: 2,
                diagnosticCount: 1);
            Assert.Equal(2, GetDiagnosticVersion(latest));
            Assert.Same(originalSession, GetDocumentSession(lsp.Server, sourcePath));
            var reused = await WaitForSessionCountsAsync(
                lsp.Server,
                expectedActive: 1,
                expectedAll: 1,
                TimeSpan.FromSeconds(5));
            Assert.Equal(1, reused.Active);
            Assert.Equal(1, reused.All);
        }
        finally
        {
            if (gateHeld)
            {
                compileGate.Release();
            }
        }

        lsp.Request(
            id: 601,
            method: "textDocument/hover",
            parameters: new
            {
                textDocument = new { uri = sourceUri },
                position = new { line = 0, character = 15 },
            });
        var hover = await lsp.WaitResponseAsync(601);
        Assert.False(hover.AsObject().ContainsKey("error"));
        Assert.NotNull(hover["result"]);

        // Repeated back-to-back close/open pairs exercise both legal winners: close may be
        // superseded by reopen, or close may commit retirement before reopen creates a new
        // session. In both cases the open document's diagnostic must be the last one published.
        for (var version = 3; version <= 14; version++)
        {
            var expectError = (version & 1) != 0;
            var expectedCount = expectError ? 1 : 0;
            var overlay = expectError
                ? $"export const value: number = \"bad-{version}\";\n"
                : $"export const value: number = {version};\n";
            var start = lsp.Output.MessageCount;
            lsp.DidClose(sourceUri);
            lsp.DidOpen(sourceUri, version, overlay);
            var diagnostic = await lsp.WaitDiagnosticAfterAsync(
                start,
                sourceUri,
                version: version,
                diagnosticCount: expectedCount);
            Assert.Equal(version, GetDiagnosticVersion(diagnostic));
            var counts = await WaitForSessionCountsAsync(
                lsp.Server,
                expectedActive: 1,
                expectedAll: 1,
                TimeSpan.FromSeconds(5));
            Assert.True(
                counts.Active == 1 && counts.All == 1,
                $"Race version {version} left sessions active={counts.Active}, all={counts.All}.");
            var last = lsp.Output.FindLastMessageAfter(
                start,
                message => message["method"]?.GetValue<string>() == "textDocument/publishDiagnostics" &&
                           message["params"]?["uri"]?.GetValue<string>() == sourceUri);
            Assert.NotNull(last);
            Assert.Equal(version, GetDiagnosticVersion(last!));
            Assert.Equal(expectedCount, GetDiagnosticCount(last!));
        }

        lsp.Request(
            id: 602,
            method: "textDocument/hover",
            parameters: new
            {
                textDocument = new { uri = sourceUri },
                position = new { line = 0, character = 15 },
            });
        var postRaceHover = await lsp.WaitResponseAsync(602);
        Assert.False(postRaceHover.AsObject().ContainsKey("error"));
        Assert.NotNull(postRaceHover["result"]);

        var finalCloseStart = lsp.Output.MessageCount;
        lsp.DidClose(sourceUri);
        Assert.Equal(
            0,
            GetDiagnosticCount(await lsp.WaitDiagnosticAfterAsync(
                finalCloseStart,
                sourceUri,
                version: null,
                diagnosticCount: 0)));
        var retired = await WaitForSessionCountsAsync(
            lsp.Server,
            expectedActive: 0,
            expectedAll: 0,
            TimeSpan.FromSeconds(5));
        Assert.Equal(0, retired.Active);
        Assert.Equal(0, retired.All);

        var reopenStart = lsp.Output.MessageCount;
        lsp.DidOpen(sourceUri, version: 15, errorSource);
        Assert.Equal(
            1,
            GetDiagnosticCount(await lsp.WaitDiagnosticAfterAsync(
                reopenStart,
                sourceUri,
                version: 15,
                diagnosticCount: 1)));
        Assert.NotSame(originalSession, GetDocumentSession(lsp.Server, sourcePath));
        var reopenedCloseStart = lsp.Output.MessageCount;
        lsp.DidClose(sourceUri);
        Assert.Equal(
            0,
            GetDiagnosticCount(await lsp.WaitDiagnosticAfterAsync(
                reopenedCloseStart,
                sourceUri,
                version: null,
                diagnosticCount: 0)));
        var finalRetired = await WaitForSessionCountsAsync(
            lsp.Server,
            expectedActive: 0,
            expectedAll: 0,
            TimeSpan.FromSeconds(5));
        Assert.Equal(0, finalRetired.Active);
        Assert.Equal(0, finalRetired.All);
    }

    [Fact]
    public async Task LastCloseCancelsInFlightQueryLeaseAndWeakReferencesCollect()
    {
        const string source = "export const value = 1;\nvalue;\n";
        using var workspace = new TemporaryWorkspace("retire-query-lease");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", source);
        var sourcePath = workspace.PathOf("src/a.ts");
        var sourceUri = ToUri(sourcePath);

        var lsp = new LspHarness(workspace.Root);
        try
        {
            await lsp.InitializeAsync();
            var observation = RunLastCloseQueryLeaseScenario(lsp, sourcePath, sourceUri, source);
            Assert.True(observation.ReturnedNullResult, "Closing the last document must cancel an in-flight query to a null result.");
            Assert.Equal(0, observation.ActiveLeases);
            Assert.Equal(0, observation.ActiveQueries);
            Assert.Equal(0, observation.SessionCounts.Active);
            Assert.Equal(0, observation.SessionCounts.All);
            Assert.True(
                CollectAll(observation.References),
                $"Retired query-lease references survived GC: {FailureMessage(observation.References)}.");
            GC.KeepAlive(lsp.Server);
        }
        finally
        {
            await lsp.DisposeAsync();
        }
    }

    [Fact]
    public async Task ExternalWatchedInputDuringRetiredSessionReopenCancelsStaleFirstCompile()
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

        using var workspace = new TemporaryWorkspace("retire-external-watch-reopen");
        workspace.Write("project/tsconfig.json", config);
        workspace.Write("project/src/main.ts", main);
        workspace.Write("shared/dep.ts", depV1);
        var projectRoot = workspace.PathOf("project");
        var mainPath = workspace.PathOf("project/src/main.ts");
        var dependencyPath = workspace.PathOf("shared/dep.ts");
        var mainUri = ToUri(mainPath);
        var dependencyUri = ToUri(dependencyPath);

        var compileEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCompile = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseCompile = 0;
        void Observe(CompilationCheckpoint checkpoint)
        {
            if (CompilationCheckpointKinds.IsProjectSemanticCheckEntry(checkpoint) &&
                Volatile.Read(ref pauseCompile) != 0)
            {
                compileEntered.TrySetResult();
                releaseCompile.Task.GetAwaiter().GetResult();
            }
        }

        using (CompilationFileSystem.Use(PhysicalFileSystem.Instance, CancellationToken.None, Observe))
        {
            await using var lsp = new LspHarness(projectRoot, incrementalDiagnostics: true);
            try
            {
                await lsp.InitializeAsync();
                lsp.DidOpen(mainUri, version: 1, main);
                Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(mainUri, 1, 0)));

                var closeStart = lsp.Output.MessageCount;
                lsp.DidClose(mainUri);
                Assert.Equal(
                    0,
                    GetDiagnosticCount(await lsp.WaitDiagnosticAfterAsync(
                        closeStart,
                        mainUri,
                        version: null,
                        diagnosticCount: 0)));
                var retired = await WaitForSessionCountsAsync(
                    lsp.Server,
                    expectedActive: 0,
                    expectedAll: 0,
                    TimeSpan.FromSeconds(5));
                Assert.True(
                    retired.Active == 0 && retired.All == 0,
                    $"Expected last-document close to retire the session, got active={retired.Active}, all={retired.All}.");

                Volatile.Write(ref pauseCompile, 1);
                var reopenStart = lsp.Output.MessageCount;
                lsp.DidOpen(mainUri, version: 2, main);
                await compileEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

                var reopenedSession = GetDocumentSession(lsp.Server, mainPath);
                var snapshotField = typeof(ProjectSession).GetField(
                    "_snapshot",
                    BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingFieldException(typeof(ProjectSession).FullName, "_snapshot");
                Assert.Null(snapshotField.GetValue(reopenedSession));

                workspace.Write("shared/dep.ts", depV2);
                lsp.Notification(
                    "workspace/didChangeWatchedFiles",
                    new
                    {
                        changes = new[]
                        {
                            new { uri = dependencyUri, type = 2 },
                        },
                    });
                lsp.Request(700, "workspace/retireWatchBarrier", parameters: new { });
                var barrier = await lsp.WaitResponseAsync(700);
                Assert.True(barrier.AsObject().ContainsKey("error"));

                releaseCompile.TrySetResult();
                var latest = await lsp.WaitDiagnosticAfterAsync(
                    reopenStart,
                    mainUri,
                    version: 2,
                    diagnosticCount: null);
                Assert.Equal(2, GetDiagnosticVersion(latest));
                Assert.Equal(1, GetDiagnosticCount(latest));
                Assert.Contains(2322, GetDiagnosticCodes(latest));

                var last = lsp.Output.FindLastMessageAfter(
                    reopenStart,
                    message => message["method"]?.GetValue<string>() == "textDocument/publishDiagnostics" &&
                               message["params"]?["uri"]?.GetValue<string>() == mainUri);
                Assert.NotNull(last);
                Assert.Equal(2, GetDiagnosticVersion(last!));
                Assert.Contains(2322, GetDiagnosticCodes(last!));
            }
            finally
            {
                releaseCompile.TrySetResult();
            }
        }
    }

    [Fact]
    public async Task IrrelevantExternalWatchedFileBeforeFirstSnapshotDoesNotScheduleRefresh()
    {
        const string config = """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
            """;
        const string main = """
            import { dep } from "../../shared/dep";
            export const value: number = dep;
            """;
        const string dep = "export const dep: number = 1;\n";

        using var workspace = new TemporaryWorkspace("retire-external-watch-irrelevant");
        workspace.Write("project/tsconfig.json", config);
        workspace.Write("project/src/main.ts", main);
        workspace.Write("shared/dep.ts", dep);
        var projectRoot = workspace.PathOf("project");
        var mainPath = workspace.PathOf("project/src/main.ts");
        var irrelevantPath = workspace.PathOf("shared/readme.txt");
        var mainUri = ToUri(mainPath);
        var irrelevantUri = ToUri(irrelevantPath);

        var compileEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCompile = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseCompile = 0;
        void Observe(CompilationCheckpoint checkpoint)
        {
            if (CompilationCheckpointKinds.IsProjectSemanticCheckEntry(checkpoint) &&
                Volatile.Read(ref pauseCompile) != 0)
            {
                compileEntered.TrySetResult();
                releaseCompile.Task.GetAwaiter().GetResult();
            }
        }

        using (CompilationFileSystem.Use(PhysicalFileSystem.Instance, CancellationToken.None, Observe))
        {
            await using var lsp = new LspHarness(projectRoot, incrementalDiagnostics: true);
            try
            {
                await lsp.InitializeAsync();
                lsp.DidOpen(mainUri, version: 1, main);
                Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(mainUri, 1, 0)));

                var closeStart = lsp.Output.MessageCount;
                lsp.DidClose(mainUri);
                Assert.Equal(
                    0,
                    GetDiagnosticCount(await lsp.WaitDiagnosticAfterAsync(
                        closeStart,
                        mainUri,
                        version: null,
                        diagnosticCount: 0)));
                var retired = await WaitForSessionCountsAsync(
                    lsp.Server,
                    expectedActive: 0,
                    expectedAll: 0,
                    TimeSpan.FromSeconds(5));
                Assert.True(retired.Active == 0 && retired.All == 0);

                Volatile.Write(ref pauseCompile, 1);
                var reopenStart = lsp.Output.MessageCount;
                lsp.DidOpen(mainUri, version: 2, main);
                await compileEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var reopenedSession = GetDocumentSession(lsp.Server, mainPath);
                var sequenceBeforeWatch = reopenedSession.LatestSequence;

                workspace.Write("shared/readme.txt", "not a TypeScript input\n");
                lsp.Notification(
                    "workspace/didChangeWatchedFiles",
                    new
                    {
                        changes = new[]
                        {
                            new { uri = irrelevantUri, type = 2 },
                        },
                    });
                lsp.Request(710, "workspace/retireWatchIrrelevantBarrier", parameters: new { });
                var barrier = await lsp.WaitResponseAsync(710);
                Assert.True(barrier.AsObject().ContainsKey("error"));
                Assert.Equal(sequenceBeforeWatch, reopenedSession.LatestSequence);

                releaseCompile.TrySetResult();
                var latest = await lsp.WaitDiagnosticAfterAsync(
                    reopenStart,
                    mainUri,
                    version: 2,
                    diagnosticCount: 0);
                Assert.Equal(2, GetDiagnosticVersion(latest));
                Assert.Equal(0, GetDiagnosticCount(latest));
                Assert.Equal(sequenceBeforeWatch, reopenedSession.LatestSequence);
            }
            finally
            {
                releaseCompile.TrySetResult();
            }
        }
    }

    private static string ToUri(string path) => new Uri(path).AbsoluteUri;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference[]> OpenAndCloseProjectsAsync(
        LspHarness lsp,
        IReadOnlyList<(string Path, string Uri)> projects)
    {
        var references = new List<WeakReference>(projects.Count * 4);
        for (var index = 0; index < projects.Count; index++)
        {
            var project = projects[index];
            var text = $"export const value{index}: number = {index}; // {Guid.NewGuid():N}\n";
            lsp.DidOpen(project.Uri, version: 1, text);
            Assert.Equal(0, GetDiagnosticCount(await lsp.WaitDiagnosticAsync(project.Uri, 1, 0)));
            references.AddRange(CaptureDocumentWeakReferences(lsp.Server, project.Path));
            var closeStart = lsp.Output.MessageCount;
            lsp.DidClose(project.Uri);
            Assert.Equal(
                0,
                GetDiagnosticCount(await lsp.WaitDiagnosticAfterAsync(
                    closeStart,
                    project.Uri,
                    version: null,
                    diagnosticCount: 0)));
        }

        return references.ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] CaptureDocumentWeakReferences(LspServer server, string filePath)
    {
        var documents = Assert.IsAssignableFrom<IDictionary>(
            GetFieldValue(typeof(LspServer), server, "_documents"));
        var document = documents[filePath]
            ?? throw new InvalidOperationException($"Expected open document '{filePath}'.");
        var documentType = document.GetType();
        var session = Assert.IsType<ProjectSession>(
            GetProperty(documentType, "Session").GetValue(document));
        var text = (string)(GetProperty(documentType, "Text").GetValue(document) ?? string.Empty);
        return
        [
            new WeakReference(session),
            new WeakReference(session.Completion),
            new WeakReference(document),
            new WeakReference(text),
        ];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static QueryLeaseObservation RunLastCloseQueryLeaseScenario(
        LspHarness lsp,
        string sourcePath,
        string sourceUri,
        string source)
    {
        lsp.DidOpen(sourceUri, version: 1, source);
        Assert.Equal(
            0,
            GetDiagnosticCount(lsp.WaitDiagnosticAsync(sourceUri, 1, 0).GetAwaiter().GetResult()));
        lsp.Request(
            id: 20,
            method: "textDocument/hover",
            parameters: new
            {
                textDocument = new { uri = sourceUri },
                position = new { line = 1, character = 2 },
            });
        var warmup = lsp.WaitResponseAsync(20).GetAwaiter().GetResult();
        Assert.False(warmup.AsObject().ContainsKey("error"));

        var session = GetDocumentSession(lsp.Server, sourcePath);
        var analysis = Assert.IsType<ProjectAnalysis>(
            GetFieldValue(typeof(ProjectSession), session, "_analysis"));
        WaitUntilAsync(
            () => analysis.GetDiagnostics().ActiveLeaseCount == 0 &&
                  analysis.GetDiagnostics().ActiveQueryCount == 0,
            lsp.RunTask,
            TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        var queryGate = Assert.IsType<SemaphoreSlim>(
            GetFieldValue(typeof(ProjectAnalysis), analysis, "_queryGate"));
        Assert.True(queryGate.Wait(TimeSpan.FromSeconds(5)));
        var gateHeld = true;
        try
        {
            lsp.Request(
                id: 21,
                method: "textDocument/hover",
                parameters: new
                {
                    textDocument = new { uri = sourceUri },
                    position = new { line = 1, character = 2 },
                });
            WaitUntilAsync(
                () => analysis.GetDiagnostics().ActiveLeaseCount == 1,
                lsp.RunTask,
                TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            var queryRequests = Assert.IsAssignableFrom<IDictionary>(
                GetFieldValue(typeof(LspServer), lsp.Server, "_queryRequests"));
            var queryState = queryRequests["21"]
                ?? throw new InvalidOperationException("Expected in-flight query state 21.");
            var queryStateType = queryState.GetType();
            var queryTask = Assert.IsAssignableFrom<Task>(
                GetProperty(queryStateType, "Task").GetValue(queryState));
            var cancellation = Assert.IsType<CancellationTokenSource>(
                GetProperty(queryStateType, "Cancellation").GetValue(queryState));
            var references = new List<WeakReference>(CaptureDocumentWeakReferences(lsp.Server, sourcePath))
            {
                new(queryState),
                new(queryTask),
                new(cancellation),
            };

            var closeStart = lsp.Output.MessageCount;
            lsp.DidClose(sourceUri);
            var response = lsp.WaitResponseAsync(21).GetAwaiter().GetResult();
            var returnedNull = response.AsObject().ContainsKey("result") && response["result"] is null;
            queryGate.Release();
            gateHeld = false;
            var closed = lsp.WaitDiagnosticAfterAsync(
                closeStart,
                sourceUri,
                version: null,
                diagnosticCount: 0).GetAwaiter().GetResult();
            Assert.Equal(0, GetDiagnosticCount(closed));
            WaitUntilAsync(
                () => analysis.GetDiagnostics().ActiveLeaseCount == 0 &&
                      analysis.GetDiagnostics().ActiveQueryCount == 0,
                lsp.RunTask,
                TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            Assert.True(queryTask.Wait(TimeSpan.FromSeconds(5)), "Query task did not finish after close.");
            var counts = WaitForSessionCountsAsync(
                lsp.Server,
                expectedActive: 0,
                expectedAll: 0,
                TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            return new QueryLeaseObservation(
                returnedNull,
                analysis.GetDiagnostics().ActiveLeaseCount,
                analysis.GetDiagnostics().ActiveQueryCount,
                counts,
                references.ToArray());
        }
        finally
        {
            if (gateHeld)
            {
                queryGate.Release();
            }
        }
    }

    private static (int Active, int All) GetSessionCounts(LspServer server)
    {
        var gateField = typeof(LspServer).GetField(
            "_sessionGate",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (gateField?.GetValue(server) is { } gate)
        {
            lock (gate)
            {
                return ReadSessionCounts(server);
            }
        }

        return ReadSessionCounts(server);
    }

    private static (int Active, int All) ReadSessionCounts(LspServer server)
    {
        var active = Assert.IsAssignableFrom<IDictionary>(
            GetFieldValue(typeof(LspServer), server, "_activeSessions"));
        var all = Assert.IsAssignableFrom<ICollection>(
            GetFieldValue(typeof(LspServer), server, "_allSessions"));
        return (active.Count, all.Count);
    }

    private static int GetDocumentUriCount(LspServer server)
    {
        var gateField = typeof(LspServer).GetField(
            "_sessionGate",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (gateField?.GetValue(server) is { } gate)
        {
            lock (gate)
            {
                var documentUris = Assert.IsAssignableFrom<IDictionary>(
                    GetFieldValue(typeof(LspServer), server, "_documentUris"));
                return documentUris.Count;
            }
        }

        var fallback = Assert.IsAssignableFrom<IDictionary>(
            GetFieldValue(typeof(LspServer), server, "_documentUris"));
        return fallback.Count;
    }

    private static async Task<(int Active, int All)> WaitForSessionCountsAsync(
        LspServer server,
        int expectedActive,
        int expectedAll,
        TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var counts = GetSessionCounts(server);
            if (counts.Active == expectedActive && counts.All == expectedAll)
            {
                return counts;
            }

            if (DateTime.UtcNow >= deadline)
            {
                return counts;
            }

            await Task.Delay(20);
        }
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

    private sealed record QueryLeaseObservation(
        bool ReturnedNullResult,
        int ActiveLeases,
        int ActiveQueries,
        (int Active, int All) SessionCounts,
        WeakReference[] References);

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

    private static PropertyInfo GetProperty(Type type, string name) =>
        type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new MissingMemberException(type.FullName, name);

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

    private static int[] GetDiagnosticCodes(JsonNode message) =>
        message["params"]?["diagnostics"] is JsonArray diagnostics
            ? diagnostics
                .Select(static diagnostic =>
                {
                    var codeNode = diagnostic?["code"];
                    if (codeNode is JsonValue codeValue)
                    {
                        if (codeValue.TryGetValue<int>(out var numericCode))
                        {
                            return numericCode;
                        }

                        if (int.TryParse(codeValue.ToString(), out numericCode))
                        {
                            return numericCode;
                        }
                    }

                    return -1;
                })
                .ToArray()
            : [];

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

        public LspHarness(string projectRoot, bool incrementalDiagnostics = false)
        {
            ProjectRoot = projectRoot;
            Output = new RecordingOutput();
            Server = new LspServer(new JsonRpcTransport(_input, Output), incrementalDiagnostics);
            RunTask = Server.RunAsync();
        }

        public string ProjectRoot { get; }

        public RecordingOutput Output { get; }

        public LspServer Server { get; }

        public Task<int> RunTask { get; }

        public async Task<JsonNode> InitializeAsync(object? capabilities = null)
        {
            Request(
                id: 1,
                method: "initialize",
                parameters: new
                {
                    rootUri = ToUri(ProjectRoot),
                    capabilities = capabilities ?? new { },
                });
            var response = await WaitResponseAsync(1);
            Assert.False(response.AsObject().ContainsKey("error"));
            Notification("initialized", new { });
            return response;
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

        public JsonNode? FindLastMessageAfter(int startIndex, Func<JsonNode, bool> predicate)
        {
            lock (_gate)
            {
                for (var index = _messages.Count - 1; index >= startIndex; index--)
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
