using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Emit;
using TypeScriptCS.Project;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class RewriteRelativeImportExtensionsWaveTests
{
    [Fact]
    public void PreservesCaseSensitiveTypeScriptExtensionBoundariesAcrossEmitModes()
    {
        const string source = """
            import "./upper.D.TS";
            import "./upper-ext.d.TS";
            import "./upper-tsx.D.TSX";
            import "./upper-mts.d.MTS";
            import "./upper-cts.d.CTS";
            import "./rewrite-di.D.ts";
            import "./rewrite-mts.D.mts";
            import "./rewrite-cts.D.cts";
            import "./decl.d.ts";
            import "./decl-mts.d.mts";
            import "./decl-cts.d.cts";
            import "./custom.d.css.ts";
            import "./upper-ts.TS";
            import "./title-ts.Ts";
            import "./rewrite-plain.ts";
            import "./rewrite-tsx.tsx";
            import "./rewrite-mts.mts";
            import "./rewrite-cts.cts";
            import "./rewrite-dotted.d.tsx";
            """;

        AssertCaseSensitiveRewrite(Emit(source, moduleKind: "esnext", jsx: "react"), ".js");
        AssertCaseSensitiveRewrite(Emit(source, moduleKind: "commonjs", jsx: "react"), ".js");
        AssertCaseSensitiveRewrite(Emit(source, moduleKind: "esnext", jsx: "preserve"), ".jsx");
    }

    private static void AssertCaseSensitiveRewrite(string output, string tsxOutputExtension)
    {
        Assert.Contains("./upper.D.TS", output);
        Assert.DoesNotContain("./upper.D.js", output);
        Assert.Contains("./upper-ext.d.TS", output);
        Assert.DoesNotContain("./upper-ext.d.js", output);
        Assert.Contains("./upper-tsx.D.TSX", output);
        Assert.DoesNotContain("./upper-tsx.D.js", output);
        Assert.DoesNotContain("./upper-tsx.D.jsx", output);
        Assert.Contains("./upper-mts.d.MTS", output);
        Assert.DoesNotContain("./upper-mts.d.mjs", output);
        Assert.Contains("./upper-cts.d.CTS", output);
        Assert.DoesNotContain("./upper-cts.d.cjs", output);
        Assert.Contains("./upper-ts.TS", output);
        Assert.DoesNotContain("./upper-ts.js", output);
        Assert.Contains("./title-ts.Ts", output);
        Assert.DoesNotContain("./title-ts.js", output);

        Assert.Contains("./rewrite-di.D.js", output);
        Assert.DoesNotContain("./rewrite-di.D.ts", output);
        Assert.Contains("./rewrite-mts.D.mjs", output);
        Assert.DoesNotContain("./rewrite-mts.D.mts", output);
        Assert.Contains("./rewrite-cts.D.cjs", output);
        Assert.DoesNotContain("./rewrite-cts.D.cts", output);
        Assert.Contains("./rewrite-plain.js", output);
        Assert.DoesNotContain("./rewrite-plain.ts", output);
        Assert.Contains($"./rewrite-tsx{tsxOutputExtension}", output);
        Assert.Contains($"./rewrite-dotted.d{tsxOutputExtension}", output);
        Assert.Contains("./rewrite-mts.mjs", output);
        Assert.DoesNotContain("./rewrite-mts.mts", output);
        Assert.Contains("./rewrite-cts.cjs", output);
        Assert.DoesNotContain("./rewrite-cts.cts", output);

        Assert.Contains("./decl.d.ts", output);
        Assert.DoesNotContain("./decl.d.js", output);
        Assert.Contains("./decl-mts.d.mts", output);
        Assert.DoesNotContain("./decl-mts.d.mjs", output);
        Assert.Contains("./decl-cts.d.cts", output);
        Assert.DoesNotContain("./decl-cts.d.cjs", output);
        Assert.Contains("./custom.d.css.ts", output);
        Assert.DoesNotContain("./custom.d.css.js", output);
    }

    [Fact]
    public void RewritesEsmStaticSpecifiersAndPreservesQuoteStyleAndDeclarations()
    {
        const string source = """
            import d from './a.ts';
            export * from "./b.mts";
            export * from './c.cts';
            export { x } from './d.tsx';
            export * as ns from './e.ts';
            import './style.d.ts';
            import 'pkg/entry.ts';
            console.log(d);
            """ + "\n";
        const string expected = """
            import d from './a.js';
            export * from "./b.mjs";
            export * from './c.cjs';
            export { x } from './d.js';
            export * as ns from './e.js';
            import './style.d.ts';
            import 'pkg/entry.ts';
            console.log(d);
            """ + "\n";

        Assert.Equal(expected, Emit(source, moduleKind: "esnext", jsx: "react"));
    }

    [Fact]
    public void UsesJsxExtensionWhenJsxPreserveIsEnabled()
    {
        const string source = "export { view } from './view.tsx';\n";
        Assert.Equal(
            "export { view } from './view.jsx';\n",
            Emit(source, moduleKind: "esnext", jsx: "preserve"));
    }

    [Fact]
    public void RewritesStaticAndDynamicLiteralSpecifiersInCommonJs()
    {
        const string source = """
            import d from './a.ts';
            export { x } from './b.mts';
            console.log(d);
            export function load() { return import('./lazy.ts'); }
            """ + "\n";

        var output = Emit(source, moduleKind: "commonjs", jsx: "react");

        Assert.Contains("require(\"./a.js\")", output);
        Assert.Contains("require(\"./b.mjs\")", output);
        Assert.Contains("require('./lazy.js')", output);
        Assert.DoesNotContain(".ts\")", output);
        Assert.DoesNotContain(".ts')", output);
    }

    [Fact]
    public void RewritesDynamicImportLiteralInEsm()
    {
        const string source = "export function load() { return import('./lazy.ts'); }\n";
        Assert.Equal(
            "export function load() { return import('./lazy.js'); }\n",
            Emit(source, moduleKind: "esnext", jsx: "react"));
    }

    [Fact]
    public void CompilerOptionAllowsAndRewritesRelativeTsImportsEndToEnd()
    {
        var observation = Compile(
            new Dictionary<string, object?>
            {
                ["target"] = "es2018",
                ["module"] = "esnext",
                ["moduleResolution"] = "bundler",
                ["rewriteRelativeImportExtensions"] = true,
                ["allowImportingTsExtensions"] = true,
                ["outDir"] = "out",
                ["types"] = Array.Empty<string>(),
            },
            "import { value } from './dep.ts';\nexport const result = value;\n",
            "export const value = 42;\n");

        Assert.Empty(observation.Result.Diagnostics);
        Assert.NotNull(observation.IndexJavaScript);
        Assert.Contains("from './dep.js'", observation.IndexJavaScript);
        Assert.DoesNotContain(".ts'", observation.IndexJavaScript);
    }

    [Fact]
    public void ReportsTs5096WhenAllowImportingTsExtensionsHasNoEmitOrRewrite()
    {
        var result = Compile(
            new Dictionary<string, object?>
            {
                ["target"] = "es2018",
                ["module"] = "commonjs",
                ["allowImportingTsExtensions"] = true,
                ["types"] = Array.Empty<string>(),
            },
            "export const value = 1;\n");

        Assert.Contains(result.Result.Diagnostics, static diagnostic => diagnostic.Code == 5096);
    }

    private static string Emit(string source, string moduleKind, string jsx)
    {
        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source, "index.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        var options = new JavaScriptEmitOptions(moduleKind, "es2018")
        {
            Jsx = jsx,
            RewriteRelativeImportExtensions = true,
        };
        return new JavaScriptEmitter(options).Emit(file);
    }

    private sealed record CompileObservation(CompilationResult Result, string? IndexJavaScript);

    private static CompileObservation Compile(
        Dictionary<string, object?> compilerOptions,
        string mainSource,
        string? dependencySource = null)
    {
        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = compilerOptions,
            ["files"] = dependencySource is null ? new[] { "index.ts" } : new[] { "index.ts", "dep.ts" },
        });
        var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-rewrite-relative", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            File.WriteAllText(Path.Combine(directory, "index.ts"), mainSource);
            if (dependencySource is not null)
            {
                File.WriteAllText(Path.Combine(directory, "dep.ts"), dependencySource);
            }

            var result = Compiler.CompileProject(ProjectLoader.Load(directory));
            var indexOutput = result.EmittedFiles.FirstOrDefault(static path => path.EndsWith("index.js", StringComparison.Ordinal));
            var text = indexOutput is null ? null : File.ReadAllText(indexOutput);
            return new CompileObservation(result, text);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
