using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class CrossFileGlobalScriptRegressionTests
{
    [Fact]
    public void CrossFileGlobalScriptInterfaceResolvesInSpreadAndPreservesExplicitFileOrder()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["a.ts"] = """
                    interface A {
                      a: string;
                    }
                    """,
                ["b.ts"] = """
                    interface B {
                      b: number;
                    }
                    declare const both: B & A;
                    const s = { ...both };
                    const bad: { z: 0 } = s;
                    """,
            },
            ["b.ts", "a.ts"]);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(("b.ts", 6, 7, 2741), (diagnostic.File, diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Property 'z' is missing in type '{ b: number; a: string; }' but required in type '{ z: 0; }'.",
            diagnostic.Message);
    }

    [Fact]
    public void CrossFileGlobalScriptValuesResolveForLaterScripts()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["a.ts"] = """
                    function globalMake(): { ok: true } {
                      return { ok: true };
                    }
                    class GlobalBox {
                      readonly value = 1;
                    }
                    const globalNumber: number = 1;
                    """,
                ["b.ts"] = """
                    const made = globalMake();
                    const inferred: true = made.ok;
                    const box = new GlobalBox();
                    const num: number = box.value + globalNumber;
                    """,
            },
            ["b.ts", "a.ts"]);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void CrossFileGlobalScriptUnannotatedVariableKeepsInferredType()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["a.ts"] = "const box = { n: 1 };",
                ["b.ts"] = "box.missing;",
            },
            ["b.ts", "a.ts"]);

        Assert.Equal(
            [("b.ts", 1, 5, 2339, "Property 'missing' does not exist on type '{ n: number; }'.")],
            diagnostics);
    }

    [Fact]
    public void CrossFileGlobalScriptInterfacesMergeAcrossProgram()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["a.ts"] = """
                    interface Merged {
                      a: number;
                    }
                    """,
                ["b.ts"] = """
                    interface Merged {
                      b: string;
                    }
                    """,
                ["c.ts"] = """
                    declare const merged: Merged;
                    const good: { a: number; b: string } = merged;
                    const bad: { c: 0 } = merged;
                    """,
            },
            ["a.ts", "b.ts", "c.ts"]);

        Assert.Equal(
            [("c.ts", 3, 7, 2741, "Property 'c' is missing in type 'Merged' but required in type '{ c: 0; }'.")],
            diagnostics);
    }

    [Fact]
    public void CrossFileGlobalScriptTypesResolveAfterCompleteRegistration()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["a-consumer.ts"] = """
                    interface Local {
                      local: boolean;
                    }
                    declare const both: Local & M & Z;
                    const s = { ...both };
                    const bad: { missing: 0 } = s;
                    """,
                ["m.d.ts"] = """
                    interface M {
                      mike: number;
                    }
                    """,
                ["z.d.ts"] = """
                    interface Z {
                      zed: string;
                    }
                    """,
            },
            ["a-consumer.ts", "m.d.ts", "z.d.ts"]);

        Assert.Equal(
            [
                (
                    "a-consumer.ts",
                    6,
                    7,
                    2741,
                    "Property 'missing' is missing in type '{ local: boolean; mike: number; zed: string; }' but required in type '{ missing: 0; }'."),
            ],
            diagnostics);
    }

    [Fact]
    public void CrossFileGlobalScriptAnnotationCanUseUmdGlobalInstalledDuringLinking()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["consumer.ts"] = """
                    declare const point: UmdNs.Point;
                    const x: number = point.x;
                    """,
                ["module.d.ts"] = """
                    export as namespace UmdNs;
                    export interface Point {
                      x: number;
                    }
                    """,
            },
            ["consumer.ts", "module.d.ts"]);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ModuleLocalDeclarationsDoNotLeakIntoProgramGlobals()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["hidden.ts"] = """
                    export {};
                    interface Hidden {
                      x: number;
                    }
                    const hiddenValue = 1;
                    """,
                ["consumer.ts"] = """
                    declare const hidden: Hidden;
                    hiddenValue;
                    """,
            },
            ["consumer.ts", "hidden.ts"]);

        Assert.Equal(
            [
                ("consumer.ts", 1, 23, 2304, "Cannot find name 'Hidden'."),
                ("consumer.ts", 2, 1, 2304, "Cannot find name 'hiddenValue'."),
            ],
            diagnostics);
    }

    [Fact]
    public void ModuleLocalTypeShadowsCrossFileGlobalScriptType()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["global.ts"] = """
                    interface Shape {
                      global: string;
                    }
                    """,
                ["module.ts"] = """
                    export {};
                    interface Shape {
                      local: number;
                    }
                    const good: Shape = { local: 1 };
                    const probe = ({ local: 1 } as Shape).global;
                    """,
            },
            ["module.ts", "global.ts"]);

        Assert.Equal(
            [("module.ts", 6, 39, 2339, "Property 'global' does not exist on type 'Shape'.")],
            diagnostics);
    }

    [Theory]
    [InlineData("class Hidden {}\nmodule.exports = Hidden;")]
    [InlineData("class Hidden {}\nexports.Hidden = Hidden;")]
    [InlineData("class Hidden {}\nObject.defineProperty(exports, \"Hidden\", { value: Hidden });")]
    [InlineData("class Hidden {}\nmodule[\"exports\"][\"Hidden\"] = Hidden;")]
    [InlineData("const dep = require(\"./dep\");\nclass Hidden {}\nvoid dep;")]
    [InlineData("class Hidden {}\nfunction load() { return require(\"./dep\"); }\nvoid load;")]
    public void CommonJSJavaScriptModuleDoesNotContributeProgramGlobals(string library)
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["use.ts"] = "declare const x: Hidden;",
                ["lib.js"] = library,
                ["dep.js"] = "module.exports = {};",
                ["ambient.d.ts"] = """
                    declare var module: { exports: Record<string, unknown> };
                    declare var exports: Record<string, unknown>;
                    declare function require(id: string): unknown;
                    """,
            },
            ["use.ts", "lib.js", "dep.js", "ambient.d.ts"],
            allowJs: true);

        Assert.Equal(
            [("use.ts", 1, 18, 2304, "Cannot find name 'Hidden'.")],
            diagnostics);
    }

    [Fact]
    public void PlainJavaScriptScriptContributesProgramGlobals()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["use.ts"] = "declare const x: Visible;",
                ["globals.js"] = "class Visible {}",
            },
            ["use.ts", "globals.js"],
            allowJs: true);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void CommonJSAliasAssignmentDoesNotMarkJavaScriptModule()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["use.ts"] = "declare const x: Hidden;",
                ["lib.js"] = "class Hidden {}\nmodule.exports = exports;",
                ["ambient.d.ts"] = """
                    declare var module: { exports: unknown };
                    declare var exports: unknown;
                    """,
            },
            ["use.ts", "lib.js", "ambient.d.ts"],
            allowJs: true);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void TypeScriptModuleExportsAssignmentRemainsGlobalScript()
    {
        var diagnostics = CompileProject(
            new Dictionary<string, string>
            {
                ["use.ts"] = "declare const x: Hidden;",
                ["lib.ts"] = """
                    declare const module: { exports: unknown };
                    class Hidden {}
                    module.exports = Hidden;
                    """,
            },
            ["use.ts", "lib.ts"]);

        Assert.Empty(diagnostics);
    }

    private static (string File, int Line, int Column, int Code, string Message)[] CompileProject(
        IReadOnlyDictionary<string, string> files,
        string[] entryFiles,
        bool allowJs = false)
    {
        var options = new Dictionary<string, object?>
        {
            ["target"] = "esnext",
            ["strict"] = true,
            ["noEmit"] = true,
            ["noErrorTruncation"] = true,
        };
        if (allowJs)
        {
            options["allowJs"] = true;
        }

        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = options,
            ["files"] = entryFiles,
        });

        var directory = Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-cross-file-global-scripts",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (path, content) in files)
            {
                File.WriteAllText(Path.Combine(directory, path), content);
            }

            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            return result.Diagnostics
                .Select(diagnostic =>
                {
                    var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                    var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                    return (
                        Path.GetFileName(diagnostic.FilePath),
                        position.Line + 1,
                        position.Character + 1,
                        diagnostic.Code,
                        diagnostic.Message);
                })
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
