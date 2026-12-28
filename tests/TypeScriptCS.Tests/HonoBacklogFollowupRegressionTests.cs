using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class HonoBacklogFollowupRegressionTests
{
    [Fact]
    public void GlobalThisQualifiedTypeReferencesResolveGlobalTypesAndNamespaces()
    {
        const string source = """
            export type DomEvent = globalThis.Event
            export type ResponseInitType = globalThis.ResponseInit
            export type IntlDateFormat = globalThis.Intl.DateTimeFormat

            declare global {
              namespace HonoBacklogGlobal {
                interface Payload { value: string }
              }
            }

            export type AugmentedPayload = globalThis.HonoBacklogGlobal.Payload
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void GlobalThisQualifiedTypeReferencesReportMissingMembersAtTheRightNamespace()
    {
        const string source = """
            export {}
            type Missing = globalThis.MissingHonoBacklogGlobal
            declare namespace LocalOnly {
              interface Inner { value: string }
            }
            type LocalIsNotGlobal = globalThis.LocalOnly.Inner
            type NestedMissing = globalThis.Intl.MissingHonoBacklogType
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal([2694, 2694, 2694], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Namespace 'globalThis' has no exported member 'MissingHonoBacklogGlobal'.", diagnostics[0].Message);
        Assert.Contains("Namespace 'globalThis' has no exported member 'LocalOnly'.", diagnostics[1].Message);
        Assert.Contains("Namespace 'Intl' has no exported member 'MissingHonoBacklogType'.", diagnostics[2].Message);
    }

    [Fact]
    public void AsyncReturnsCompareAwaitedExpressionTypesToUnwrappedReturnTypes()
    {
        const string source = """
            declare function respond(): Response | Promise<Response>
            declare function nextMaybe(): Promise<void> | undefined

            async function mixedPromiseAndValue(): Promise<Response> {
              return respond()
            }

            async function optionalPromise(): Promise<void> {
              return nextMaybe()
            }

            async function conditionalPromise(flag: boolean): Promise<number> {
              return flag ? 1 : Promise.resolve(2)
            }

            const concise = async (): Promise<Response> => respond()

            const middleware: (c: unknown, next: () => Promise<void>) => Promise<Response | void> =
              async function bodyLimit(_c, next) {
                return Math.random() > 0.5 ? new Response() : next()
              }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void AsyncReturnsStillRejectAwaitedMismatchesAndInvalidThenables()
    {
        const string source = """
            interface BadThen {
              then(onfulfilled: number): void
            }
            declare const badThen: BadThen

            async function wrongPromiseValue(): Promise<number> {
              return Promise.resolve('wrong')
            }

            async function invalidThenable(): Promise<number> {
              return badThen
            }

            async function nonPromiseAnnotation(): number {
              return Promise.resolve(1)
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal([2322, 1058, 1064], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("string", diagnostics[0].Message);
        Assert.Contains("number", diagnostics[0].Message);
        Assert.Contains("valid promise", diagnostics[1].Message);
        Assert.Contains("Promise<number>", diagnostics[2].Message);
    }

    [Fact]
    public void AsyncReturnsPreserveThenableConstrainedGenericParameters()
    {
        const string source = """
            declare function concreteResponse(): Response | Promise<Response>
            declare const concretePromiseLike: PromiseLike<number>

            async function genericIdentity<T>(value: T): Promise<T> {
              return value
            }

            async function genericPromiseWrapper<T>(value: T): Promise<T> {
              return Promise.resolve(value)
            }

            async function constrainedPrimitive<T extends number>(value: T): Promise<number> {
              return value
            }

            async function constrainedPromiseLikeBlock<T extends PromiseLike<number>>(
              value: T
            ): Promise<number> {
              return value
            }

            const constrainedPromiseLikeArrow = async <T extends PromiseLike<number>>(
              value: T
            ): Promise<number> => value

            async function constrainedPromiseBlock<T extends Promise<number>>(
              value: T
            ): Promise<number> {
              return value
            }

            async function constrainedNestedPromiseBlock<T extends Promise<Promise<number>>>(
              value: T
            ): Promise<number> {
              return value
            }

            const constrainedNestedPromiseArrow = async <T extends Promise<Promise<number>>>(
              value: T
            ): Promise<number> => value

            interface CustomThenable<T> {
              then(onfulfilled: (value: T) => unknown): unknown
            }

            async function constrainedCustomThenable<T extends CustomThenable<number>>(
              value: T
            ): Promise<number> {
              return value
            }

            async function constrainedThenableToGeneric<T extends PromiseLike<number>>(
              value: T
            ): Promise<T> {
              return value
            }

            async function wrappedThenable<T extends PromiseLike<number>>(
              value: Promise<T>
            ): Promise<number> {
              return value
            }

            async function mixedPromiseAndValue(): Promise<Response> {
              return concreteResponse()
            }

            async function concreteNestedPromise(): Promise<number> {
              return Promise.resolve(Promise.resolve(1))
            }

            async function concretePromiseLikeBlock(): Promise<number> {
              return concretePromiseLike
            }

            const concretePromiseLikeArrow = async (): Promise<number> => concretePromiseLike

            const concreteMismatchArrow = async (): Promise<number> => Promise.resolve('wrong')

            async function concreteMismatchBlock(): Promise<number> {
              return Promise.resolve('wrong')
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal(9, diagnostics.Count);
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
        Assert.All(diagnostics.Take(7), static diagnostic =>
        {
            Assert.Contains("Type 'T' is not assignable to type 'number'.", diagnostic.Message);
        });
        Assert.Contains("PromiseLike<number>", diagnostics[0].Message);
        Assert.Contains("Promise<number>", diagnostics[2].Message);
        Assert.Contains("Promise<Promise<number>>", diagnostics[3].Message);
        Assert.Contains("CustomThenable<number>", diagnostics[5].Message);
        Assert.Contains("string", diagnostics[7].Message);
        Assert.Contains("number", diagnostics[7].Message);
        Assert.Contains("string", diagnostics[8].Message);
        Assert.Contains("number", diagnostics[8].Message);
    }

    [Fact]
    public void GlobalThisQualifiedTypeReferencesDistinguishExportSymbolDiagnostics()
    {
        const string source = """
            export {}

            declare global {
              namespace A {
                namespace B {
                  interface Leaf { leaf: true }
                  interface Other { other: true }
                }
                var value: number
                namespace Inner {
                  interface X { x: true }
                }
              }
              var globalValue: number
              interface GlobalOnlyInterface { value: string }
              namespace OnlyTypes {
                interface X { x: true }
              }
            }

            type ValidNested = globalThis.A.B.Leaf
            type ValidDirect = globalThis.Event
            type ValidAugmented = globalThis.GlobalOnlyInterface

            type MissingDirect = globalThis.DoesNotExistHono
            type MisspelledDirect = globalThis.GlobalOnlyInterfac
            type MisspelledLibrary = globalThis.Evnt
            type MisspelledDeclaredValue = globalThis.globalValu
            type MisspelledNested = globalThis.A.B.Lea
            type MissingNested = globalThis.A.B.DoesNotExistHono
            type IntlAsType = globalThis.Intl
            type NamespaceAsType = globalThis.A
            type NestedNamespaceAsType = globalThis.A.Inner
            type DeclaredValueAsType = globalThis.globalValue
            type NestedValueAsType = globalThis.A.value
            type GlobalThisAsType = globalThis
            type ValidUninstantiatedMember = globalThis.OnlyTypes.X
            type OnlyTypesAsType = globalThis.OnlyTypes
            type OnlyTypesMissing = globalThis.OnlyTypes.Y
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal(
            [
                (25, 33, 2694),
                (26, 36, 2724),
                (27, 37, 2724),
                (28, 43, 2724),
                (29, 40, 2724),
                (30, 37, 2694),
                (31, 19, 2749),
                (32, 24, 2749),
                (33, 43, 2694),
                (34, 28, 2749),
                (35, 26, 2749),
                (36, 25, 2709),
                (38, 35, 2694),
                (39, 46, 2694),
            ],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Contains("Namespace 'globalThis' has no exported member 'DoesNotExistHono'.", diagnostics[0].Message);
        Assert.Contains("'globalThis' has no exported member named 'GlobalOnlyInterfac'. Did you mean 'GlobalOnlyInterface'?", diagnostics[1].Message);
        Assert.Contains("'globalThis' has no exported member named 'Evnt'. Did you mean 'Event'?", diagnostics[2].Message);
        Assert.Contains("'globalThis' has no exported member named 'globalValu'. Did you mean 'globalValue'?", diagnostics[3].Message);
        Assert.Contains("'global.A.B' has no exported member named 'Lea'. Did you mean 'Leaf'?", diagnostics[4].Message);
        Assert.Contains("Namespace 'global.A.B' has no exported member 'DoesNotExistHono'.", diagnostics[5].Message);
        Assert.Contains("'globalThis.Intl' refers to a value", diagnostics[6].Message);
        Assert.Contains("'globalThis.A' refers to a value", diagnostics[7].Message);
        Assert.Contains("Namespace 'global.A' has no exported member 'Inner'.", diagnostics[8].Message);
        Assert.Contains("'globalThis.globalValue' refers to a value", diagnostics[9].Message);
        Assert.Contains("'globalThis.A.value' refers to a value", diagnostics[10].Message);
        Assert.Contains("Cannot use namespace 'globalThis' as a type.", diagnostics[11].Message);
        Assert.Contains("Namespace 'globalThis' has no exported member 'OnlyTypes'.", diagnostics[12].Message);
        Assert.Contains("Namespace 'global.OnlyTypes' has no exported member 'Y'.", diagnostics[13].Message);
    }

    [Fact]
    public void CyclicGlobalNamespaceAliasesTerminateWithoutStackOverflow()
    {
        const string source = """
            export {}
            declare global {
              namespace CycleMin { export import Self = CycleMin }
              namespace CycleM { export import N = CycleN }
              namespace CycleN { export import M = CycleM }
              namespace OuterCycle {
                namespace Inner {
                  export import Back = OuterCycle
                  export import Self = Inner
                }
              }
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void CrossFileNestedNamespaceHeritageSeesMergedCanonicalInterfaces()
    {
        const string baseA = """
            export {}
            declare global {
              namespace Root {
                namespace Inner {
                  interface Base { a: string }
                }
              }
            }
            """;
        const string baseB = """
            export {}
            declare global {
              namespace Root {
                namespace Inner {
                  interface Base { b: number }
                  interface Derived extends Base { c: boolean }
                }
              }
            }
            declare const d: Root.Inner.Derived
            const aOk: string = d.a
            const bOk: number = d.b
            const cOk: boolean = d.c
            type BaseView = globalThis.Root.Inner.Base
            declare const base: BaseView
            const baseA: string = base.a
            const baseB: number = base.b
            type DerivedView = globalThis.Root.Inner.Derived
            declare const viaGlobal: DerivedView
            const globalA: string = viaGlobal.a
            const globalB: number = viaGlobal.b
            const globalC: boolean = viaGlobal.c
            """;
        const string inheritedOnlyB = """
            export {}
            declare global {
              namespace Root {
                namespace Inner {
                  interface Derived extends Base { c: boolean }
                }
              }
            }
            declare const d: Root.Inner.Derived
            const aOk: string = d.a
            const cOk: boolean = d.c
            type GlobalDerived = globalThis.Root.Inner.Derived
            declare const gd: GlobalDerived
            const ga: string = gd.a
            const gc: boolean = gd.c
            """;

        Assert.Empty(CompileFiles(("a.ts", baseA), ("b.ts", baseB)));
        Assert.Empty(CompileFiles(("a.ts", baseB), ("b.ts", baseA)));
        Assert.Empty(CompileFiles(("a.ts", baseA), ("b.ts", inheritedOnlyB)));
        Assert.Empty(CompileFiles(("a.ts", inheritedOnlyB), ("b.ts", baseA)));
    }

    [Fact]
    public void CrossFileNamespaceValuesAndRuntimeOwnershipAreOrderIndependent()
    {
        const string sharedA = """
            export {}
            declare global { namespace SharedRoot { namespace Inner { interface X { x: true } } } }
            """;
        const string sharedB = """
            export {}
            declare global { namespace SharedRoot { var value: number; function fn(): string } }
            """;
        const string sharedC = """
            export {}
            const v: number = globalThis.SharedRoot.value
            const f: string = globalThis.SharedRoot.fn()
            globalThis.SharedRoot.value = 2
            type InnerX = globalThis.SharedRoot.Inner.X
            declare const x: InnerX
            const xOk: true = x.x
            """;

        Assert.Empty(CompileFiles(("a.ts", sharedA), ("b.ts", sharedB), ("c.ts", sharedC)));
        Assert.Empty(CompileFiles(("a.ts", sharedB), ("b.ts", sharedA), ("c.ts", sharedC)));

        const string typeA = """
            export {}
            declare global { namespace Root { namespace Inner { interface X { x: true } } } }
            """;
        const string typeB = """
            export {}
            declare global { namespace Root { var rootValue: number } }
            """;
        const string typeC = """
            export {}
            const rv: number = globalThis.Root.rootValue
            type NestedType = globalThis.Root.Inner.X
            declare const nested: NestedType
            const nestedOk: true = nested.x
            type R = globalThis.Root
            export { rv, nestedOk }
            export type { R }
            """;

        foreach (var diagnostics in new[]
                 {
                     CompileFiles(("a.ts", typeA), ("b.ts", typeB), ("c.ts", typeC)),
                     CompileFiles(("a.ts", typeB), ("b.ts", typeA), ("c.ts", typeC)),
                 })
        {
            var diagnostic = Assert.Single(diagnostics);
            Assert.Equal(2749, diagnostic.Code);
            Assert.Contains("'globalThis.Root' refers to a value", diagnostic.Message);
        }
    }

    [Fact]
    public void CrossFileNamespaceLocalExportsTerminateWithoutStackOverflow()
    {
        const string ambientA = """
            export {}
            declare global { namespace MergeLocal { interface X { x: true }; export { MissingLocalExport } } }
            """;
        const string ambientB = """
            export {}
            declare global { namespace MergeLocal { interface Y { y: true } } }
            """;
        const string scriptA = """
            namespace NsExport { export { MissingFromNs } }
            """;
        const string scriptB = """
            namespace NsExport { interface Y { y: true } }
            """;

        // Reaching these assertions proves DeclaresLocally terminates over the symmetric
        // merged-binder graph; a regression terminates the test host with a stack overflow.
        var ambientForward = CompileFiles(("a.ts", ambientA), ("b.ts", ambientB));
        var ambientReverse = CompileFiles(("a.ts", ambientB), ("b.ts", ambientA));
        Assert.Contains(ambientForward, static diagnostic => diagnostic.Code == 1036);
        Assert.Equal(
            ambientForward.Select(static diagnostic => diagnostic.Code),
            ambientReverse.Select(static diagnostic => diagnostic.Code));

        var scriptForward = CompileFiles(("a.ts", scriptA), ("b.ts", scriptB));
        var scriptReverse = CompileFiles(("a.ts", scriptB), ("b.ts", scriptA));
        Assert.Equal(
            scriptForward.Select(static diagnostic => diagnostic.Code),
            scriptReverse.Select(static diagnostic => diagnostic.Code));
    }

    [Fact]
    public void CrossFileNestedNamespaceFunctionOverloadsMergeInBothContentOrders()
    {
        const string stringFile = """
            export {}
            declare global {
              namespace MV { namespace Inner { function fn(x: string): string; enum E { A = 1 } } }
            }
            """;
        const string numberFile = """
            export {}
            declare global {
              namespace MV { namespace Inner { function fn(x: number): number; enum E { B = 2 } } }
            }
            """;
        const string consumer = """
            export {}
            const s: string = MV.Inner.fn('x')
            const n: number = MV.Inner.fn(1)
            const gs: string = globalThis.MV.Inner.fn('x')
            const gn: number = globalThis.MV.Inner.fn(1)
            const eA: number = MV.Inner.E.A
            const eB: number = MV.Inner.E.B
            const geA: number = globalThis.MV.Inner.E.A
            const geB: number = globalThis.MV.Inner.E.B
            export { s, n, gs, gn, eA, eB, geA, geB }
            """;

        Assert.Empty(CompileFiles(("a.ts", stringFile), ("b.ts", numberFile), ("c.ts", consumer)));
        Assert.Empty(CompileFiles(("a.ts", numberFile), ("b.ts", stringFile), ("c.ts", consumer)));
    }

    [Fact]
    public void CrossFileNestedNamespaceOverloadDiagnosticsMatchBothContentOrders()
    {
        const string stringAndNumber = """
            export {}
            declare global {
              namespace MB { namespace Inner { function fn(x: string): string; function fn(x: number): number } }
            }
            """;
        const string boolean = """
            export {}
            declare global { namespace MB { namespace Inner { function fn(x: boolean): boolean } } }
            """;
        const string consumer = """
            export {}
            const bad1: boolean = MB.Inner.fn('x')
            const bad2: boolean = globalThis.MB.Inner.fn('x')
            const wrong = MB.Inner.fn({})
            const gwrong = globalThis.MB.Inner.fn({})
            const ok = MB.Inner.fn(true)
            const gok = globalThis.MB.Inner.fn(true)
            export { bad1, bad2, wrong, gwrong, ok, gok }
            """;

        var forward = CompileFiles(("a.ts", stringAndNumber), ("b.ts", boolean), ("c.ts", consumer));
        Assert.Equal([2322, 2322, 2769, 2769], forward.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("parameter of type 'number'", forward[2].Message);

        var reverse = CompileFiles(("a.ts", boolean), ("b.ts", stringAndNumber), ("c.ts", consumer));
        Assert.Equal([2322, 2322, 2769, 2769], reverse.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("parameter of type 'boolean'", reverse[2].Message);
    }

    [Fact]
    public void CrossFileFunctionAndClassNamespaceValuesMergeInBothContentOrders()
    {
        const string functions = """
            export {}
            declare global {
              namespace MNF { namespace Inner { function fn(x: string): string } }
              namespace MCN { namespace Inner { class C { x: string } } }
            }
            """;
        const string namespaces = """
            export {}
            declare global {
              namespace MNF { namespace Inner { namespace fn { const tag: 'tagged' } } }
              namespace MCN { namespace Inner { namespace C { const tag: 'tagged' } } }
            }
            """;
        const string consumer = """
            export {}
            const s: string = MNF.Inner.fn('x')
            const tag: 'tagged' = MNF.Inner.fn.tag
            const gs: string = globalThis.MNF.Inner.fn('x')
            const gtag: 'tagged' = globalThis.MNF.Inner.fn.tag
            const c: MCN.Inner.C = new MCN.Inner.C()
            const ctag: 'tagged' = MCN.Inner.C.tag
            const gc: globalThis.MCN.Inner.C = new globalThis.MCN.Inner.C()
            const gctag: 'tagged' = globalThis.MCN.Inner.C.tag
            export { s, tag, gs, gtag, c, ctag, gc, gctag }
            """;

        Assert.Empty(CompileFiles(("a.ts", functions), ("b.ts", namespaces), ("c.ts", consumer)));
        Assert.Empty(CompileFiles(("a.ts", namespaces), ("b.ts", functions), ("c.ts", consumer)));
    }

    [Fact]
    public void CrossFileScriptNamespaceFunctionOverloadsMergeInBothContentOrders()
    {
        const string stringFile = "declare namespace SN { namespace Inner { function fn(x: string): string } }\n";
        const string numberFile = "declare namespace SN { namespace Inner { function fn(x: number): number } }\n";
        const string consumer = """
            const s: string = SN.Inner.fn('x')
            const n: number = SN.Inner.fn(1)
            const gs: string = globalThis.SN.Inner.fn('x')
            const gn: number = globalThis.SN.Inner.fn(1)
            """;

        Assert.Empty(CompileFiles(("a.ts", stringFile), ("b.ts", numberFile), ("c.ts", consumer)));
        Assert.Empty(CompileFiles(("a.ts", numberFile), ("b.ts", stringFile), ("c.ts", consumer)));
    }

    [Fact]
    public void CrossFilePremergedFunctionNamespaceValuesMergeAppendedOverloadAndNamespaceInBothContentOrders()
    {
        const string premerged = """
            export {}
            declare global {
              namespace PreFnNs {
                namespace Inner {
                  function overloadFn(x: string): string
                  namespace overloadFn { const own: 'overload-own' }
                  function namespaceFn(x: string): string
                  namespace namespaceFn { const own: 'namespace-own' }
                }
              }
            }
            """;
        const string additions = """
            export {}
            declare global {
              namespace PreFnNs {
                namespace Inner {
                  function overloadFn(x: number): number
                  namespace namespaceFn { const extra: 'namespace-extra' }
                }
              }
            }
            """;
        const string consumer = """
            export {}
            const s: string = PreFnNs.Inner.overloadFn('s')
            const n: number = PreFnNs.Inner.overloadFn(1)
            const own: 'overload-own' = PreFnNs.Inner.overloadFn.own
            const fns: string = PreFnNs.Inner.namespaceFn('s')
            const nsOwn: 'namespace-own' = PreFnNs.Inner.namespaceFn.own
            const nsExtra: 'namespace-extra' = PreFnNs.Inner.namespaceFn.extra
            const gs: string = globalThis.PreFnNs.Inner.overloadFn('s')
            const gn: number = globalThis.PreFnNs.Inner.overloadFn(1)
            const gOwn: 'overload-own' = globalThis.PreFnNs.Inner.overloadFn.own
            const gfns: string = globalThis.PreFnNs.Inner.namespaceFn('s')
            const gNsOwn: 'namespace-own' = globalThis.PreFnNs.Inner.namespaceFn.own
            const gNsExtra: 'namespace-extra' = globalThis.PreFnNs.Inner.namespaceFn.extra
            export {
              s, n, own, fns, nsOwn, nsExtra,
              gs, gn, gOwn, gfns, gNsOwn, gNsExtra,
            }
            """;

        Assert.Empty(CompileFiles(("a.ts", premerged), ("b.ts", additions), ("c.ts", consumer)));
        Assert.Empty(CompileFiles(("a.ts", additions), ("b.ts", premerged), ("c.ts", consumer)));
    }

    [Fact]
    public void CrossFilePremergedFunctionNamespaceValuesMergeWhenBothFilesCarryBothDeclarations()
    {
        const string stringFile = """
            export {}
            declare global {
              namespace BothFnNs {
                namespace Inner {
                  function both(x: string): string
                  namespace both { const fromStringFile: 'string-file' }
                }
              }
            }
            """;
        const string numberFile = """
            export {}
            declare global {
              namespace BothFnNs {
                namespace Inner {
                  function both(x: number): number
                  namespace both { const fromNumberFile: 'number-file' }
                }
              }
            }
            """;
        const string consumer = """
            export {}
            const s: string = BothFnNs.Inner.both('s')
            const n: number = BothFnNs.Inner.both(1)
            const a: 'string-file' = BothFnNs.Inner.both.fromStringFile
            const b: 'number-file' = BothFnNs.Inner.both.fromNumberFile
            const gs: string = globalThis.BothFnNs.Inner.both('s')
            const gn: number = globalThis.BothFnNs.Inner.both(1)
            const ga: 'string-file' = globalThis.BothFnNs.Inner.both.fromStringFile
            const gb: 'number-file' = globalThis.BothFnNs.Inner.both.fromNumberFile
            export { s, n, a, b, gs, gn, ga, gb }
            """;

        Assert.Empty(CompileFiles(("a.ts", stringFile), ("b.ts", numberFile), ("c.ts", consumer)));
        Assert.Empty(CompileFiles(("a.ts", numberFile), ("b.ts", stringFile), ("c.ts", consumer)));
    }

    [Fact]
    public void CrossFilePremergedClassNamespaceValuesMergeInBothContentOrders()
    {
        const string withClass = """
            export {}
            declare global {
              namespace PreClassNs {
                namespace Inner {
                  class C { base: string }
                  namespace C { const own: 'class-own' }
                }
              }
            }
            """;
        const string augmentation = """
            export {}
            declare global {
              namespace PreClassNs {
                namespace Inner {
                  namespace C { const extra: 'class-extra' }
                }
              }
            }
            """;
        const string consumer = """
            export {}
            const c: PreClassNs.Inner.C = new PreClassNs.Inner.C()
            const base: string = c.base
            const own: 'class-own' = PreClassNs.Inner.C.own
            const extra: 'class-extra' = PreClassNs.Inner.C.extra
            const gc: globalThis.PreClassNs.Inner.C = new globalThis.PreClassNs.Inner.C()
            const gBase: string = gc.base
            const gOwn: 'class-own' = globalThis.PreClassNs.Inner.C.own
            const gExtra: 'class-extra' = globalThis.PreClassNs.Inner.C.extra
            export { c, base, own, extra, gc, gBase, gOwn, gExtra }
            """;

        Assert.Empty(CompileFiles(("a.ts", withClass), ("b.ts", augmentation), ("c.ts", consumer)));
        Assert.Empty(CompileFiles(("a.ts", augmentation), ("b.ts", withClass), ("c.ts", consumer)));
    }

    [Fact]
    public void CrossFilePremergedValueConflictsRemainUnmergedInBothContentOrders()
    {
        const string premerged = """
            export {}
            declare global {
              namespace PreConflict {
                namespace Inner {
                  function f(x: string): string
                  namespace f { const own: 'own' }
                }
              }
            }
            """;
        const string conflictingVariable = """
            export {}
            declare global {
              namespace PreConflict {
                namespace Inner { var f: number }
              }
            }
            """;
        const string consumer = """
            export {}
            const local: string = PreConflict.Inner.f('x')
            const globalCall: string = globalThis.PreConflict.Inner.f('x')
            export { local, globalCall }
            """;

        var premergedFirst = CompileFiles(
            ("a.ts", premerged),
            ("b.ts", conflictingVariable),
            ("c.ts", consumer));
        Assert.DoesNotContain(premergedFirst, static diagnostic => diagnostic.Code == 2349);

        var variableFirst = CompileFiles(
            ("a.ts", conflictingVariable),
            ("b.ts", premerged),
            ("c.ts", consumer));
        Assert.Equal(
            [2349, 2349],
            variableFirst.Where(static diagnostic => diagnostic.Code == 2349)
                .Select(static diagnostic => diagnostic.Code)
                .ToArray());
    }

    [Fact]
    public void CrossFileMergedOverloadsDoNotDuplicateExcessiveDepthDiagnosticsInBothContentOrders()
    {
        const string typesAndOverload = """
            export {}
            declare global {
              type Loop<T> = T extends any ? Loop<T> : never
              type LoopResult = Loop<string>
              type Circular<T> = { [P in keyof T]: Circular<T> }
              type Tuple = [number, number, number, number]
              namespace ExDepth {
                namespace Inner {
                  function f(value: Circular<Tuple>): Tuple
                  function g<T>(x: T): T
                }
              }
            }
            """;
        const string overloadOnly = """
            export {}
            declare global {
              namespace ExDepth {
                namespace Inner {
                  function f(value: Circular<Tuple>): Tuple
                  function g<T>(x: T): T
                }
              }
            }
            """;
        const string consumer = """
            export {}
            const fRef: typeof ExDepth.Inner.f = ExDepth.Inner.f
            const gs: string = ExDepth.Inner.g('x')
            const gn: number = ExDepth.Inner.g(1)
            export { fRef, gs, gn }
            """;

        var forward = CompileFiles(
            ("a.ts", typesAndOverload),
            ("b.ts", overloadOnly),
            ("c.ts", consumer));
        var swapped = CompileFiles(
            ("a.ts", overloadOnly),
            ("b.ts", typesAndOverload),
            ("c.ts", consumer));

        foreach (var diagnostics in new[] { forward, swapped })
        {
            var excessiveDepth = diagnostics
                .Where(static diagnostic => diagnostic.Code == 2589)
                .ToArray();
            Assert.NotEmpty(excessiveDepth);
            Assert.Equal(
                excessiveDepth.Length,
                excessiveDepth
                    .Select(static diagnostic => (diagnostic.FilePath, diagnostic.Span, diagnostic.Code, diagnostic.Message))
                    .Distinct()
                    .Count());
        }
    }


    private static IReadOnlyList<Diagnostic> CompileFiles(params (string Name, string Source)[] files)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-hono-backlog-fix3",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var config = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["compilerOptions"] = new Dictionary<string, object?>
                {
                    ["target"] = "es2022",
                    ["module"] = "es2020",
                    ["moduleResolution"] = "Bundler",
                    ["strict"] = true,
                    ["noEmit"] = true,
                    ["skipLibCheck"] = true,
                },
                ["files"] = files.Select(static file => file.Name).ToArray(),
            });
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (name, source) in files)
            {
                File.WriteAllText(Path.Combine(directory, name), source);
            }

            return Compiler.CompileProject(ProjectLoader.Load(directory), emit: false).Diagnostics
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
