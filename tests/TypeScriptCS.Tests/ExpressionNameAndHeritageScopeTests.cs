using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class ExpressionNameAndHeritageScopeTests
{
    [Fact]
    public void NamedFunctionExpressionSelfBindingSupportsShadowingAndAnnotations()
    {
        const string source = """
            export const f1 = function named() {
              const self: typeof named = named
              return self
            }
            const same = 1
            export const f2 = function same() {
              same()
              const s: typeof f2 = same
              return s
            }
            export const f3 = function param(param: number) {
              return param.toFixed(2)
            }
            export const f4 = function varName() {
              var varName = 1
              return varName.toFixed(2)
            }
            export const f5 = function letName() {
              let letName = 1
              return letName.toFixed(2)
            }
            export const f6 = function self6(x = self6) {
              return x
            }
            export const f7 = function self7(): typeof self7 {
              return self7
            }
            export const f8 = function self8(x: typeof self8) {
              return x
            }
            export const f9 = function outer9() {
              return function inner9() {
                return outer9
              }
            }
            export const f10 = function shadow10() {
              const inner = function shadow10() {
                return shadow10
              }
              return [shadow10, inner]
            }
            export const f11 = async function asyncSelf() {
              return asyncSelf
            }
            export const f12 = function* genSelf() {
              yield genSelf
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));
    }

    [Fact]
    public void NamedFunctionExpressionNameDoesNotLeakOutside()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            const f = function uniqueSelfBindingName() {
              return uniqueSelfBindingName
            }
            export const outside = uniqueSelfBindingName
            """, strict: true);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(
            (4, 24, 2304, "Cannot find name 'uniqueSelfBindingName'."),
            diagnostic);
    }

    [Fact]
    public void NamespaceHeritageScopeShadowingAndVisibilityMatrix()
    {
        const string source = """
            interface Base {
              kind: 'outer'
            }
            namespace N {
              export interface Base {
                kind: 'inner'
              }
              export interface Derived extends Base {
                extra: number
              }
              declare const value: Derived
              const ok: 'inner' = value.kind
              const bad: 'outer' = value.kind
            }
            declare const outerBase: Base
            const outerVal: 'outer' = outerBase.kind

            namespace V {
              interface Hidden {
                secret: number
              }
              export interface Public extends Hidden {
                ok: boolean
              }
              declare const p: Public
              const s: number = p.secret
            }
            declare const pub: V.Public
            const inherited: number = pub.secret
            type HiddenAlias = V.Hidden

            namespace M {
              export interface Base {
                a: string
              }
            }
            namespace M {
              export interface Derived extends Base {
                b: number
              }
              declare const d: Derived
              const a: string = d.a
            }

            namespace A.B {
              export interface Base {
                n: number
              }
              export interface Derived extends Base {
                m: number
              }
              declare const d: Derived
              const n: number = d.n
            }
            namespace A.B {
              export interface Derived2 extends Base {
                k: number
              }
              declare const d2: Derived2
              const n: number = d2.n
            }

            namespace Q1 {
              export interface Base {
                x: number
              }
            }
            namespace Q2 {
              export interface Derived extends Q1.Base {
                y: number
              }
              declare const d: Derived
              const x: number = d.x
            }

            namespace Arr {
              export interface Item {
                id: number
              }
              export interface List extends Array<Item> {
                label: string
              }
              declare const list: List
              for (const item of list) {
                const id: number = item.id
              }
              const spread = [...list]
              const firstId: number = spread[0].id
            }

            namespace Gen {
              export interface Item {
                id: number
              }
              export interface Stream extends Generator<Item, void, unknown> {}
              export function* produce(): Stream {
                yield { id: 1 }
              }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [
                (13, 9, 2322, "Type '\"inner\"' is not assignable to type '\"outer\"'."),
                (30, 22, 2694, "Namespace 'V' has no exported member 'Hidden'."),
            ],
            diagnostics);
    }

    [Fact]
    public void NonExportedNamespaceBaseIsNotVisibleAcrossMergedBlocks()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            namespace P1 {
              interface PrivateBase {
                z: number
              }
            }
            namespace P1 {
              export interface UsesPrivate extends PrivateBase {
                w: number
              }
            }
            """, strict: true);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(
            (7, 40, 2304, "Cannot find name 'PrivateBase'."),
            diagnostic);
    }

    [Fact]
    public void CrossFilePropertyAccessResolvesNamespaceLocalHeritage()
    {
        var diagnostics = CompileProject(
            ("jsx.ts", """
                export namespace JSX {
                  interface HTMLAttributes {
                    disabled?: boolean
                    href?: string
                  }
                  export interface LinkHTMLAttributes extends HTMLAttributes {
                    rel?: string
                    precedence?: string
                  }
                  export interface StyleHTMLAttributes extends HTMLAttributes {
                    blocking?: 'render'
                  }
                  export interface IntrinsicElements {
                    link: LinkHTMLAttributes
                    style: StyleHTMLAttributes
                  }
                }
                export interface IntrinsicElements extends JSX.IntrinsicElements {}
                """),
            ("consumer.ts", """
                import type { IntrinsicElements, JSX } from './jsx'

                declare const link: IntrinsicElements['link']
                declare const style: IntrinsicElements['style']
                link.href
                link.rel
                link.disabled
                style.blocking
                style.href
                export type Link = JSX.LinkHTMLAttributes
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ReducedHonoProxyCallbackAndIntrinsicElementsHaveNoMissingNames()
    {
        var diagnostics = CompileProject(
            ("jsx.ts", """
                export namespace JSX {
                  export interface HTMLAttributes {
                    disabled?: boolean
                    href?: string
                    title?: string
                  }
                  interface LinkHTMLAttributes extends HTMLAttributes {
                    rel?: string
                    precedence?: string
                  }
                  interface StyleHTMLAttributes extends HTMLAttributes {
                    blocking?: 'render'
                  }
                  export interface IntrinsicElements {
                    link: LinkHTMLAttributes
                    style: StyleHTMLAttributes
                  }
                }
                export interface IntrinsicElements extends JSX.IntrinsicElements {}

                export const hc = (
                  callback: (opts: {
                    link: IntrinsicElements['link']
                    style: IntrinsicElements['style']
                  }) => unknown
                ) => callback
                export const client = hc(function proxyCallback(opts) {
                  opts.link.rel
                  opts.style.blocking
                  if (opts.link.disabled) {
                    return proxyCallback.toString()
                  }
                  return proxyCallback
                })
                """),
            ("consumer.ts", """
                import type { IntrinsicElements } from './jsx'

                declare const link: IntrinsicElements['link']
                declare const style: IntrinsicElements['style']
                const rel: string | undefined = link.rel
                const blocking: 'render' | undefined = style.blocking
                export { rel, blocking }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ReviewCounterexampleMergedArrayHeritageResolvesAcrossBlocks()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            namespace M {
              export interface Item {
                id: number
              }
            }
            namespace M {
              export interface List<T> extends Array<Item> {}
            }

            declare const list: M.List<string>
            const id: number = list[0].id
            const spread = [...list]
            const badSpread: string = spread[0].id
            """, strict: true);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(
            (13, 7, 2322, "Type 'number' is not assignable to type 'string'."),
            diagnostic);
    }

    [Fact]
    public void MergedNamespaceHeritageMatrixMatchesGo()
    {
        const string source = """
            declare namespace M {
              export interface Item {
                id: number
              }
              export interface Base {
                run(x: string): string
                run(x: number): number
              }
            }
            declare namespace M {
              export interface List<T> extends Array<Item> {}
              export interface Box<T> {
                item: Item
                value: T
              }
              export interface Derived extends Base {
                extra?: boolean
              }
              export interface Stream extends Generator<Item, void, unknown> {}
            }

            declare const list: M.List<string>
            const spread = [...list]
            const badSpread: string = spread[0].id
            for (const item of list) {
              const badItem: string = item.id
            }
            declare const box: M.Box<string>
            const badBox: string = box.item.id
            declare const derived: M.Derived
            const s: string = derived.run('a')
            const badRun: number = derived.run('a')
            declare const stream: M.Stream
            const next = stream.next()
            if (!next.done) {
              const badYield: string = next.value.id
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [
                (24, 7, 2322, "Type 'number' is not assignable to type 'string'."),
                (26, 9, 2322, "Type 'number' is not assignable to type 'string'."),
                (29, 7, 2322, "Type 'number' is not assignable to type 'string'."),
                (32, 7, 2322, "Type 'string' is not assignable to type 'number'."),
                (36, 9, 2322, "Type 'number' is not assignable to type 'string'."),
            ],
            diagnostics);
    }

    [Fact]
    public void MergedNamespaceMembersAndAliasesResolve()
    {
        const string source = """
            namespace M {
              export interface Item {
                id: number
              }
            }
            namespace M {
              export interface Box<T> {
                item: Item
                value: T
              }
              export type ItemAlias = Item
              export type BoxAlias<T> = Box<T>
            }

            declare const box: M.Box<string>
            const badBox: string = box.item.id
            const goodValue: string = box.value
            declare const alias: M.ItemAlias
            const badAlias: string = alias.id
            declare const boxAlias: M.BoxAlias<string>
            const badBoxAlias: string = boxAlias.item.id
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [
                (16, 7, 2322, "Type 'number' is not assignable to type 'string'."),
                (19, 7, 2322, "Type 'number' is not assignable to type 'string'."),
                (21, 7, 2322, "Type 'number' is not assignable to type 'string'."),
            ],
            diagnostics);
    }

    [Fact]
    public void NestedNamespaceHeritageResolvesParentItem()
    {
        const string source = """
            namespace A {
              export interface Item {
                id: number
              }
              export namespace B {
                export interface List<T> extends Array<Item> {}
              }
            }

            declare const list: A.B.List<string>
            const spread = [...list]
            const badSpread: string = spread[0].id
            for (const item of list) {
              const badItem: string = item.id
            }
            const goodId: number = spread[0].id
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [
                (12, 7, 2322, "Type 'number' is not assignable to type 'string'."),
                (14, 9, 2322, "Type 'number' is not assignable to type 'string'."),
            ],
            diagnostics);
    }

    [Fact]
    public void CrossFileMergedNamespaceHeritageResolves()
    {
        var diagnostics = CompileProject(
            ("provider.ts", """
                export namespace M {
                  export interface Item {
                    id: number
                  }
                  export interface Base {
                    run(x: string): string
                    run(x: number): number
                  }
                }
                export namespace M {
                  export interface List<T> extends Array<Item> {}
                  export interface Box<T> {
                    item: Item
                    value: T
                  }
                  export type ItemAlias = Item
                  export interface Derived extends Base {
                    extra?: boolean
                  }
                  export interface Stream extends Generator<Item, void, unknown> {}
                  export function* produce(): Stream {
                    yield { id: 1 }
                  }
                }
                """),
            ("consumer.ts", """
                import type { M } from './provider'

                declare const list: M.List<string>
                const spread = [...list]
                const badSpread: string = spread[0].id
                for (const item of list) {
                  const badItem: string = item.id
                }
                declare const box: M.Box<string>
                const badBox: string = box.item.id
                const goodValue: string = box.value
                declare const alias: M.ItemAlias
                const badAlias: string = alias.id
                declare const derived: M.Derived
                const goodRun: string = derived.run('a')
                const badRun: number = derived.run('a')
                declare const stream: M.Stream
                const next = stream.next()
                if (!next.done) {
                  const badYield: string = next.value.id
                }
                """));

        Assert.Equal(6, diagnostics.Count);
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    private static IReadOnlyList<Diagnostic> CompileProject(
        (string Path, string Content) first,
        (string Path, string Content) second)
    {
        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = new Dictionary<string, object?>
            {
                ["target"] = "es2022",
                ["module"] = "es2020",
                ["moduleResolution"] = "bundler",
                ["strict"] = true,
                ["skipLibCheck"] = true,
                ["noEmit"] = true,
            },
            ["files"] = new[] { first.Path, second.Path },
        });

        using var project = TemporaryProject.Create(config, first, second);
        return Compiler.CompileProject(ProjectLoader.Load(project.Directory), emit: false).Diagnostics.ToArray();
    }

    private sealed class TemporaryProject(string directory) : IDisposable
    {
        public string Directory { get; } = directory;

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-expression-scope", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (relativePath, content) in files)
            {
                var fullPath = Path.Combine(directory, relativePath);
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllText(fullPath, content);
            }

            return new TemporaryProject(directory);
        }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
