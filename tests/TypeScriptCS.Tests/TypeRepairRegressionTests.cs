using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class TypeRepairRegressionTests
{
    [Fact]
    public void StandardLibraryDestructuringBindsPolymorphicThis()
    {
        Assert.Empty(TestCompiler.CompileDiagnostics("""
            export {};
            const { set } = new Map<string, number>();
            const m = set("x", 1);
            m.get("x");
            """));
    }

    [Fact]
    public void RecursiveInterfaceRebindingCrossesThislessMiddleLayer()
    {
        Assert.Empty(TestCompiler.CompileDiagnostics("""
            export {};
            interface A { self: this }
            interface B extends A {}
            interface C extends B { c: string }
            declare const c: C;
            const { self } = c;
            self.c;
            """));
    }

    [Fact]
    public void MergedLibraryInterfaceInvalidatesContainsThisSyntaxCache()
    {
        var diagnostics = CompileProject(
            ("first.ts", """
                interface Map<K, V> {
                  marker: true;
                }
                """),
            ("use.ts", """
                const { set } = new Map<string, number>();
                const m = set("x", 1);
                const value = m.get("x");
                const marker: true = m.marker;
                void value;
                void marker;
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void CrossFileMappedThisCycleWaitsForProvisionalSource()
    {
        const string useNodeSource = """
            import type { Node } from './node'
            export const useNode = {
              use(v: Node) {
                const ok: string = v.mirrored.x
                const bad: number = v.mirrored.x
                return [ok, bad]
              }
            }
            """;
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useNode } from './use-node'
                export interface Node {
                  kind: typeof useNode
                  x: string
                  mirrored: { [K in keyof this]: this[K] }
                }
                """),
            ("use-node.ts", useNodeSource));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(useNodeSource.IndexOf("bad: number", StringComparison.Ordinal), diagnostic.Span.Start);
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void CrossFileMappedThisCycleStillRejectsMissingProperty()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useNode } from './use-node'
                export interface Node {
                  kind: string | Node | typeof useNode
                  x: string
                  mirrored: { [K in keyof this]: this[K] }
                  self?: this
                }
                """),
            ("use-node.ts", """
                import type { Node } from './node'
                export const useNode = {
                  check(v: Node) {
                    const ok: string = v.mirrored.x
                    const bad: number = v.mirrored.x
                    const missing = v.mirrored.notThere
                    const badSelf: number = v.self!.mirrored.x
                    return [ok, bad, missing, badSelf]
                  }
                }
                """));

        Assert.Equal([2322, 2339, 2322], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Property 'notThere' does not exist", diagnostics[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CrossFileProvisionalInheritedUniqueSymbolDoesNotMatchStringName()
    {
        const string useNodeSource = """
            import type { Node } from './node'
            export const useNode = {
              check(v: Node) {
                const { "[sym]": n } = v
                const ok: number = n
              }
            }
            """;
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useNode } from './use-node'
                declare const sym: unique symbol
                interface Base { [sym]: number }
                export interface Node extends Base { kind: typeof useNode }
                """),
            ("use-node.ts", useNodeSource));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal(useNodeSource.IndexOf("\"[sym]\"", StringComparison.Ordinal), diagnostic.Span.Start);
        Assert.Equal("Property '[sym]' does not exist on type 'Node'.", diagnostic.Message);
    }

    [Fact]
    public void CrossFileProvisionalInheritedStringRemainsVisibleBesideUniqueSymbol()
    {
        const string useNodeSource = """
            import type { Node } from './node'
            export const useNode = {
              check(v: Node) {
                const { "[sym]": value } = v
                const ok: string = value
                const wrong: number = value
                return [ok, wrong]
              }
            }
            """;
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useNode } from './use-node'
                declare const sym: unique symbol
                interface Base {
                  [sym]: number
                  "[sym]": string
                }
                export interface Node extends Base { kind: typeof useNode }
                """),
            ("use-node.ts", useNodeSource));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(useNodeSource.IndexOf("wrong: number", StringComparison.Ordinal), diagnostic.Span.Start);
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void CrossFilePartialThisCycleKeepsProjectedProperties()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useNode } from './use-node'
                export interface Node {
                  kind: string | Node | typeof useNode
                  x: string
                  picked: Pick<this, 'x'>
                  partial: Partial<this>
                }
                """),
            ("use-node.ts", """
                import type { Node } from './node'
                export const useNode = {
                  check(v: Node) {
                    const okPick: string = v.picked.x
                    const badPick: number = v.picked.x
                    const missPick = v.picked.notThere
                    const okPartial: string = v.partial.x!
                    const badPartial: number = v.partial.x!
                    return [okPick, badPick, missPick, okPartial, badPartial]
                  }
                }
                """));

        Assert.Equal([2322, 2339, 2322], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostics[0].Message);
        Assert.Equal("Property 'notThere' does not exist on type 'Pick<Node, \"x\">'.", diagnostics[1].Message);
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostics[2].Message);
    }

    // Provenance: def62c2 (including c6db089) UniqueSymbolPropertyIdentityRegressionTests.
    [Fact]
    public void ShadowedOrAugmentedPlainSymbolMembersRetainDynamicSymbolIndex()
    {
        var shadowed = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare const Symbol: { foo: symbol };
            const o = { [Symbol.foo]: 1 };
            const bad: string = o[Symbol.foo];
            """));
        Assert.Equal((4, 7, 2322), (shadowed.Line, shadowed.Column, shadowed.Code));
        Assert.Equal("Type 'number' is not assignable to type 'string'.", shadowed.Message);

        var shadowedIterator = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare const Symbol: { iterator: symbol };
            const o = { [Symbol.iterator]: 1 };
            const bad: string = o[Symbol.iterator];
            """));
        Assert.Equal((4, 7, 2322), (shadowedIterator.Line, shadowedIterator.Column, shadowedIterator.Code));

        var augmented = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare global {
              interface SymbolConstructor {
                readonly foo: symbol;
              }
            }
            const o = { [Symbol.foo]: 1 };
            const bad: string = o[Symbol.foo];
            """));
        Assert.Equal((8, 7, 2322), (augmented.Line, augmented.Column, augmented.Code));
    }

    [Fact]
    public void DeclaredUniqueSymbolMembersRemainNamedObjectKeys()
    {
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            const iterable: Iterable<number> = {
              *[Symbol.iterator](): Generator<number> {
                yield 1;
              },
            };
            """));

        var globalWellKnown = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            const o = { [Symbol.iterator]: 1, [Symbol.iterator]: 2 };
            """));
        Assert.Equal((2, 35, 1117), (globalWellKnown.Line, globalWellKnown.Column, globalWellKnown.Code));

        var shadowedUnique = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare const Symbol: { readonly foo: unique symbol };
            const o = { [Symbol.foo]: 1, [Symbol.foo]: 2 };
            """));
        Assert.Equal((3, 30, 1117), (shadowedUnique.Line, shadowedUnique.Column, shadowedUnique.Code));

        var augmentedUnique = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare global {
              interface SymbolConstructor {
                readonly foo: unique symbol;
              }
            }
            const o = { [Symbol.foo]: 1, [Symbol.foo]: 2 };
            """));
        Assert.Equal((7, 30, 1117), (augmentedUnique.Line, augmentedUnique.Column, augmentedUnique.Code));
    }

    private static TypeScriptCS.Diagnostics.Diagnostic[] CompileProject(
        params (string Path, string Content)[] files)
    {
        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = new Dictionary<string, object?>
            {
                ["target"] = "es2020",
                ["module"] = "esnext",
                ["moduleResolution"] = "bundler",
                ["strict"] = true,
                ["skipDefaultLibCheck"] = true,
                ["skipLibCheck"] = true,
                ["noEmit"] = true,
            },
            ["files"] = files.Select(static file => file.Path).ToArray(),
        });
        var directory = Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-type-repair",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var file in files)
            {
                File.WriteAllText(Path.Combine(directory, file.Path), file.Content);
            }

            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            return result.Diagnostics
                .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
