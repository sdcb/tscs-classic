namespace TypeScriptCS.Tests;

public sealed class DerivedMethodReturnInferenceTests
{
    [Fact]
    public void ClassAndControlFlowMethodReturnsMatchPinnedGo()
    {
        const string source = """
            class Empty { m() {} }
            class BareOnly { m() { return; } }
            class ThrowOnly { m() { throw new Error("x"); } }
            class MixedBare { m(c: boolean) { if (c) return 1; return; } }
            class BranchThrow { m(c: boolean) { if (c) return 1; throw new Error("x"); } }
            class Nested {
                m(c: boolean) {
                    if (c) return 1;
                    try { return "x"; } finally {}
                }
                unreachable() { throw new Error("x"); return 1; }
                finallyReturn() {
                    try { return 1; } finally { return "x"; }
                }
                loop(c: boolean) { while (c) return 1; return; }
            }
            class FlowEdges {
                maybe(c: boolean) { if (c) return 1; }
                always(c: boolean) { if (c) return 1; else return "x"; }
                maybeUndefined(c: boolean) { if (c) return undefined; }
                nestedFunction() {
                    const inner = () => { return "x"; };
                    return 1;
                }
                localConst() { const value = 1; return value; }
                localLet() { let value = 1; return value; }
            }

            declare const empty: Empty;
            declare const bare: BareOnly;
            declare const throwOnly: ThrowOnly;
            declare const mixed: MixedBare;
            declare const branchThrow: BranchThrow;
            declare const nested: Nested;
            declare const edges: FlowEdges;

            const rEmpty: never = empty.m;
            const rBare: never = bare.m;
            const rThrow: never = throwOnly.m;
            const rMixed: never = mixed.m;
            const rBranchThrow: never = branchThrow.m;
            const rNested: never = nested.m;
            const rUnreachable: never = nested.unreachable;
            const rFinally: never = nested.finallyReturn;
            const rLoop: never = nested.loop;
            const rMaybe: never = edges.maybe;
            const rAlways: never = edges.always;
            const rMaybeUndefined: never = edges.maybeUndefined;
            const rNestedFunction: never = edges.nestedFunction;
            const rLocalConst: never = edges.localConst;
            const rLocalLet: never = edges.localLet;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '() => void' is not assignable to type 'never'.",
            "Type '() => void' is not assignable to type 'never'.",
            "Type '() => void' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
            "Type '(c: boolean) => number' is not assignable to type 'never'.",
            "Type '(c: boolean) => \"x\" | 1' is not assignable to type 'never'.",
            "Type '() => number' is not assignable to type 'never'.",
            "Type '() => \"x\" | 1' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
            "Type '(c: boolean) => \"x\" | 1' is not assignable to type 'never'.",
            "Type '(c: boolean) => undefined' is not assignable to type 'never'.",
            "Type '() => number' is not assignable to type 'never'.",
            "Type '() => number' is not assignable to type 'never'.",
            "Type '() => number' is not assignable to type 'never'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void AsyncAndGeneratorMethodReturnsMatchPinnedGo()
    {
        const string source = """
            class AsyncMethods {
                async empty() {}
                async value(c: boolean) { if (c) return 1; return "x"; }
                async throwOnly() { throw new Error("x"); }
                async bare() { return; }
            }
            class GeneratorMethods {
                *empty() {}
                *yieldNumber() { yield 1; }
                *yieldReturn() { yield 1; return "x"; }
                *throwOnly() { throw new Error("x"); }
                async *asyncEmpty() {}
                async *asyncYieldReturn() { yield 1; return "x"; }
            }

            declare const asyncValue: AsyncMethods;
            declare const generatorValue: GeneratorMethods;
            const rAsyncEmpty: never = asyncValue.empty;
            const rAsyncValue: never = asyncValue.value;
            const rAsyncThrow: never = asyncValue.throwOnly;
            const rAsyncBare: never = asyncValue.bare;
            const rGenEmpty: never = generatorValue.empty;
            const rGenYield: never = generatorValue.yieldNumber;
            const rGenYieldReturn: never = generatorValue.yieldReturn;
            const rGenThrow: never = generatorValue.throwOnly;
            const rAsyncGenEmpty: never = generatorValue.asyncEmpty;
            const rAsyncGenYieldReturn: never = generatorValue.asyncYieldReturn;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '() => Promise<void>' is not assignable to type 'never'.",
            "Type '(c: boolean) => Promise<\"x\" | 1>' is not assignable to type 'never'.",
            "Type '() => Promise<void>' is not assignable to type 'never'.",
            "Type '() => Promise<void>' is not assignable to type 'never'.",
            "Type '() => Generator<never, void, unknown>' is not assignable to type 'never'.",
            "Type '() => Generator<number, void, unknown>' is not assignable to type 'never'.",
            "Type '() => Generator<number, string, unknown>' is not assignable to type 'never'.",
            "Type '() => Generator<never, void, unknown>' is not assignable to type 'never'.",
            "Type '() => AsyncGenerator<never, void, unknown>' is not assignable to type 'never'.",
            "Type '() => AsyncGenerator<number, string, unknown>' is not assignable to type 'never'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void AbstractAndObjectLiteralMethodBoundariesMatchPinnedGo()
    {
        const string signatures = """
            abstract class AbstractMethod {
                abstract missingReturn();
                abstract annotated(): string;
            }
            interface InterfaceMethod { missingReturn(); annotated(): number; }
            declare class DeclaredMethod { missingReturn(); }
            declare const a: AbstractMethod;
            declare const i: InterfaceMethod;
            declare const d: DeclaredMethod;
            const ra: never = a.missingReturn;
            const rsa: never = a.annotated;
            const ri: never = i.missingReturn;
            const rsi: never = i.annotated;
            const rd: never = d.missingReturn;
            """;
        var signatureDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(signatures, noErrorTruncation: true);
        Assert.Equal(new[] { 7010, 7010, 7010, 2322, 2322, 2322, 2322, 2322 },
            signatureDiagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Equal(new[]
        {
            "Type '() => any' is not assignable to type 'never'.",
            "Type '() => string' is not assignable to type 'never'.",
            "Type '() => any' is not assignable to type 'never'.",
            "Type '() => number' is not assignable to type 'never'.",
            "Type '() => any' is not assignable to type 'never'.",
        }, signatureDiagnostics.Where(static diagnostic => diagnostic.Code == 2322)
            .Select(static diagnostic => diagnostic.Message).ToArray());

        const string objectMethods = """
            const value = {
                empty() {},
                throwOnly() { throw new Error("x"); },
                async asyncThrowOnly() { throw new Error("x"); },
                *generatorThrowOnly() { throw new Error("x"); },
            };
            const rEmpty: never = value.empty;
            const rThrow: never = value.throwOnly;
            const rAsyncThrow: never = value.asyncThrowOnly;
            const rGeneratorThrow: never = value.generatorThrowOnly;
            """;
        var objectDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(objectMethods, noErrorTruncation: true);
        Assert.Equal(new[]
        {
            "Type '() => void' is not assignable to type 'never'.",
            "Type '() => never' is not assignable to type 'never'.",
            "Type '() => Promise<never>' is not assignable to type 'never'.",
            "Type '() => Generator<never, never, unknown>' is not assignable to type 'never'.",
        }, objectDiagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
    }

    [Fact]
    public void ExplicitOverloadsAndImplementationOnlyMethodsKeepDistinctReturns()
    {
        const string source = """
            class Overloaded {
                pick(value: string): string;
                pick(value: number): number;
                pick(value: string | number) { return value; }
            }
            class ImplementationOnly {
                pick(value: string | number) { return value; }
            }
            declare const overloaded: Overloaded;
            declare const implementationOnly: ImplementationOnly;
            const rImplementation: never = implementationOnly.pick;
            const overloadString: string = overloaded.pick("x");
            const overloadNumber: number = overloaded.pick(1);
            const overloadBad: boolean = overloaded.pick("x");
            const implementationValue: string | number = implementationOnly.pick(1);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '(value: string | number) => string | number' is not assignable to type 'never'.",
            "Type 'string' is not assignable to type 'boolean'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void DerivedClassTransitivityReportsOnlyNegativeAssignmentWithVoidSignatures()
    {
        const string source = """
            class C<T> { foo(x: T, y: T) {} }
            class D<T> extends C<T> { foo(x: T) {} }
            class E<T> extends D<T> { foo(x: T, y?: number) {} }
            declare const c: C<string>;
            declare const d: D<string>;
            declare const e: E<string>;
            const cFromD: C<string> = d;
            const dFromE: D<string> = e;
            const cFromE: C<string> = e;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true));

        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal("""
            Type 'E<string>' is not assignable to type 'C<string>'.
              Types of property 'foo' are incompatible.
                Type '(x: string, y?: number | undefined) => void' is not assignable to type '(x: string, y: string) => void'.
                  Types of parameters 'y' and 'y' are incompatible.
                    Type 'string' is not assignable to type 'number'.
            """, diagnostic.Message);
    }

    [Fact]
    public void SwitchLoopAndTryCatchReachabilityMatchesPinnedGo()
    {
        const string source = """
            class MoreFlow {
                switchAll(x: number) {
                    switch (x) {
                        case 1: return 1;
                        default: return "x";
                    }
                }
                switchBreak(x: number) {
                    switch (x) {
                        case 1: return 1;
                        default: break;
                    }
                }
                infinite() { while (true) return 1; }
                loopBreak(c: boolean) {
                    while (true) { if (c) break; }
                    return 1;
                }
                tryCatchReturn(c: boolean) {
                    try {
                        if (c) throw new Error("x");
                        return 1;
                    } catch {}
                }
                tryCatchAlwaysReturn(c: boolean) {
                    try {
                        if (c) throw new Error("x");
                        return 1;
                    } catch { return "x"; }
                }
                tryCatchEmpty() {
                    try { return 1; } catch {}
                }
            }

            declare const value: MoreFlow;
            const rSwitchAll: never = value.switchAll;
            const rSwitchBreak: never = value.switchBreak;
            const rInfinite: never = value.infinite;
            const rLoopBreak: never = value.loopBreak;
            const rTryCatchReturn: never = value.tryCatchReturn;
            const rTryCatchAlways: never = value.tryCatchAlwaysReturn;
            const rTryCatchEmpty: never = value.tryCatchEmpty;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '(x: number) => \"x\" | 1' is not assignable to type 'never'.",
            "Type '(x: number) => 1 | undefined' is not assignable to type 'never'.",
            "Type '() => number' is not assignable to type 'never'.",
            "Type '(c: boolean) => number' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
            "Type '(c: boolean) => \"x\" | 1' is not assignable to type 'never'.",
            "Type '() => 1 | undefined' is not assignable to type 'never'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void SameBaseLiteralUnionsFoldWhileMixedFreshLiteralsRemain()
    {
        const string source = """
            class SameBaseLiterals {
                f(n: number, c: boolean) { if (c) return n; return 1; }
                g(c: boolean) { return c ? true : false; }
                h(c: boolean) { if (c) return true; return false; }
                s(value: string, c: boolean) { if (c) return value; return "x"; }
                mixed(c: boolean) { if (c) return "x"; return 1; }
            }
            declare const value: SameBaseLiterals;
            const rF: never = value.f;
            const rG: never = value.g;
            const rH: never = value.h;
            const rS: never = value.s;
            const rMixed: never = value.mixed;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '(n: number, c: boolean) => number' is not assignable to type 'never'.",
            "Type '(c: boolean) => boolean' is not assignable to type 'never'.",
            "Type '(c: boolean) => boolean' is not assignable to type 'never'.",
            "Type '(value: string, c: boolean) => string' is not assignable to type 'never'.",
            "Type '(c: boolean) => \"x\" | 1' is not assignable to type 'never'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void DoWhileExitAndAwaitedYieldStarInferenceMatchPinnedGo()
    {
        const string source = """
            class DoWhileFlow {
                alwaysTrue(c: boolean) {
                    do { if (c) return 1; } while (true);
                }
                exitsByBreak(c: boolean) {
                    do {
                        if (c) return 1;
                        break;
                    } while (true);
                }
                exitsByCondition(c: boolean) {
                    do { if (c) return 1; } while (c);
                }
            }
            class AwaitedMethods {
                async returned(p: Promise<number>) { return p; }
                async awaited(p: Promise<number>) { return await p; }
                *delegated(g: Generator<number>) { yield* g; }
                async *yieldPromise(p: Promise<number>) { yield p; }
            }
            declare const flow: DoWhileFlow;
            declare const methods: AwaitedMethods;
            const rTrue: never = flow.alwaysTrue;
            const rBreak: never = flow.exitsByBreak;
            const rCondition: never = flow.exitsByCondition;
            const rReturned: never = methods.returned;
            const rAwaited: never = methods.awaited;
            const rDelegated: never = methods.delegated;
            const rYieldPromise: never = methods.yieldPromise;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '(c: boolean) => number' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
            "Type '(p: Promise<number>) => Promise<number>' is not assignable to type 'never'.",
            "Type '(p: Promise<number>) => Promise<number>' is not assignable to type 'never'.",
            "Type '(g: Generator<number, any, any>) => Generator<number, void, any>' is not assignable to type 'never'.",
            "Type '(p: Promise<number>) => AsyncGenerator<number, void, unknown>' is not assignable to type 'never'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void AsyncYieldStarNextIntersectionAndObjectGeneratorReturnsMatchPinnedGo()
    {
        const string source = """
            class AsyncYieldStar {
                async *delegated(g: AsyncGenerator<number>) { yield* g; }
                async *custom(value: { [Symbol.asyncIterator](): AsyncIterator<number> }) {
                    yield* value;
                }
            }
            class MultipleYieldStarNext {
                *m(a: Generator<number, void, string>, b: Generator<number, void, number>) {
                    yield* a;
                    yield* b;
                }
            }
            const objectAsyncGenerator = {
                async *m(p: Promise<number>) { return p; },
            };
            declare const delegated: AsyncYieldStar;
            declare const multiple: MultipleYieldStarNext;
            const rAsync: never = delegated.delegated;
            const rCustom: never = delegated.custom;
            const rMultiple: never = multiple.m;
            const rObject: never = objectAsyncGenerator.m;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '(g: AsyncGenerator<number, any, any>) => AsyncGenerator<number, void, any>' is not assignable to type 'never'.",
            "Type '(value: { [Symbol.asyncIterator](): AsyncIterator<number, any, any>; }) => AsyncGenerator<number, void, any>' is not assignable to type 'never'.",
            "Type '(a: Generator<number, void, string>, b: Generator<number, void, number>) => Generator<number, void, never>' is not assignable to type 'never'.",
            "Type '(p: Promise<number>) => AsyncGenerator<never, number, unknown>' is not assignable to type 'never'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void DoWhileContinueAndSwitchBreakReachabilityMatchPinnedGo()
    {
        const string source = """
            class Reachability {
                continueToFalse(c: boolean) {
                    do {
                        if (c) return 1;
                        continue;
                    } while (false);
                }
                unreachableContinue() {
                    do {
                        return 1;
                        continue;
                    } while (false);
                }
                unreachableSwitchBreak(x: number) {
                    switch (x) {
                        case 1:
                            return 1;
                            break;
                        default:
                            return "x";
                    }
                }
                reachableSwitchBreak(c: boolean) {
                    switch (1) {
                        case 1:
                            if (c) break;
                            return 1;
                        default:
                            return "x";
                    }
                }
            }
            declare const value: Reachability;
            const rContinue: never = value.continueToFalse;
            const rUnreachableContinue: never = value.unreachableContinue;
            const rUnreachableSwitch: never = value.unreachableSwitchBreak;
            const rReachableSwitch: never = value.reachableSwitchBreak;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
            "Type '() => number' is not assignable to type 'never'.",
            "Type '(x: number) => \"x\" | 1' is not assignable to type 'never'.",
            "Type '(c: boolean) => \"x\" | 1 | undefined' is not assignable to type 'never'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void MixedAsyncSyncYieldStarUnionAndLabeledBreakMatchPinnedGo()
    {
        const string source = """
            class MixedAsyncYieldStar {
                async *m(
                    value: AsyncGenerator<number, void, string> | Generator<string, void, string>
                ) {
                    yield* value;
                }
            }
            class LabeledBreakFlow {
                unreachable() {
                    done: {
                        return 1;
                        break done;
                    }
                }
                reachable(c: boolean) {
                    done: {
                        if (c) break done;
                        return 1;
                    }
                }
            }
            declare const mixed: MixedAsyncYieldStar;
            declare const labels: LabeledBreakFlow;
            const rMixed: never = mixed.m;
            const rUnreachable: never = labels.unreachable;
            const rReachable: never = labels.reachable;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '(value: AsyncGenerator<number, void, string> | Generator<string, void, string>) => AsyncGenerator<string | number, void, string>' is not assignable to type 'never'.",
            "Type '() => number' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void IterableIteratorNextTypesAndLabeledContinueMatrixMatchPinnedGo()
    {
        const string source = """
            type AliasIterableIterator = IterableIterator<number, void, string>;
            class Matrix {
                *direct(it: IterableIterator<number, void, string>) { yield* it; }
                *alias(it: AliasIterableIterator) { yield* it; }
                *custom(it: { [Symbol.iterator](): IterableIterator<number, void, string> }) { yield* it; }
                *union(it: IterableIterator<number, void, string> | Generator<string, void, number>) { yield* it; }
                *builtin() { yield* [1, 2]; }
                async *asyncDirect(it: AsyncIterableIterator<number, void, string>) { yield* it; }
                async *mixed(
                    it: AsyncGenerator<number, void, string> | IterableIterator<string, void, number>
                ) { yield* it; }
                directContinue(c: boolean) {
                    outer: do {
                        if (c) return 1;
                        continue outer;
                    } while (false);
                }
                infiniteContinue(c: boolean) {
                    outer: do {
                        if (c) return 1;
                        continue outer;
                    } while (true);
                }
                nestedOuter(c: boolean) {
                    outer: do {
                        inner: do {
                            if (c) return 1;
                            continue outer;
                        } while (true);
                    } while (false);
                }
                nestedInner(c: boolean) {
                    outer: do {
                        inner: do { continue inner; } while (false);
                        if (c) return 1;
                    } while (false);
                }
                unreachableContinue(c: boolean) {
                    outer: do {
                        if (c) return 1;
                        return 2;
                        continue outer;
                    } while (false);
                }
            }
            declare const value: Matrix;
            declare const aliasIterator: AliasIterableIterator;
            const aliasCheck: (it: AliasIterableIterator) => Generator<number, void, string> = value.alias;
            const rDirect: never = value.direct;
            const rCustom: never = value.custom;
            const rUnion: never = value.union;
            const rBuiltin: never = value.builtin;
            const rAsyncDirect: never = value.asyncDirect;
            const rAsyncMixed: never = value.mixed;
            const rDirectContinue: never = value.directContinue;
            const rInfiniteContinue: never = value.infiniteContinue;
            const rNestedOuter: never = value.nestedOuter;
            const rNestedInner: never = value.nestedInner;
            const rUnreachable: never = value.unreachableContinue;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '(it: IterableIterator<number, void, string>) => Generator<number, void, string>' is not assignable to type 'never'.",
            "Type '(it: { [Symbol.iterator](): IterableIterator<number, void, string>; }) => Generator<number, void, string>' is not assignable to type 'never'.",
            "Type '(it: Generator<string, void, number> | IterableIterator<number, void, string>) => Generator<string | number, void, string | number>' is not assignable to type 'never'.",
            "Type '() => Generator<number, void, unknown>' is not assignable to type 'never'.",
            "Type '(it: AsyncIterableIterator<number, void, string>) => AsyncGenerator<number, void, string>' is not assignable to type 'never'.",
            "Type '(it: AsyncGenerator<number, void, string> | IterableIterator<string, void, number>) => AsyncGenerator<string | number, void, string | number>' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
            "Type '(c: boolean) => number' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | undefined' is not assignable to type 'never'.",
            "Type '(c: boolean) => 1 | 2' is not assignable to type 'never'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void ConstAssertedYieldLiteralsStayLiteralWhilePlainYieldsWiden()
    {
        const string source = """
            class ConstYields {
                *f() { yield "x" as const; }
                async *g() { yield 1 as const; }
                *h() { yield "x"; }
                *i(c: boolean) { yield c ? ("x" as const) : ("y" as const); }
            }
            const constF: Generator<"x", void, unknown> = new ConstYields().f();
            const constG: AsyncGenerator<1, void, unknown> = new ConstYields().g();
            const constBad: Generator<"x", void, unknown> = new ConstYields().h();
            const constConditional: Generator<"x" | "y", void, unknown> = new ConstYields().i(true);
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            noErrorTruncation: true,
            module: "esnext"));

        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("Generator<string, void, unknown>", diagnostic.Message);
        Assert.Contains("Generator<\"x\", void, unknown>", diagnostic.Message);
    }

    [Fact]
    public void DualProtocolYieldStarPrioritizesAsyncNextWithSyncFallback()
    {
        const string source = """
            type Dual = {
                [Symbol.asyncIterator](): AsyncGenerator<number, void, boolean>;
                [Symbol.iterator](): Generator<string, void, string>;
            };
            type DualReverse = {
                [Symbol.iterator](): Generator<string, void, string>;
                [Symbol.asyncIterator](): AsyncGenerator<number, void, boolean>;
            };
            class DualMethods {
                async *asyncDual(dual: Dual) { yield* dual; }
                *syncDual(dual: Dual) { yield* dual; }
                async *asyncDualReverse(dual: DualReverse) { yield* dual; }
            }
            declare const dual: Dual;
            declare const dualReverse: DualReverse;
            const asyncDual = new DualMethods().asyncDual(dual);
            asyncDual.next(true);
            asyncDual.next("bad");
            const syncDual = new DualMethods().syncDual(dual);
            syncDual.next("ok");
            syncDual.next(true);
            const asyncDualReverse = new DualMethods().asyncDualReverse(dualReverse);
            asyncDualReverse.next(true);
            asyncDualReverse.next("bad");
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            noErrorTruncation: true,
            module: "esnext");

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2345, diagnostic.Code));
        Assert.Contains("[] | [boolean]", diagnostics[0].Message);
        Assert.Contains("[] | [string]", diagnostics[1].Message);
        Assert.Contains("[] | [boolean]", diagnostics[2].Message);
    }

    [Fact]
    public void BigIntBinaryMethodReturnsRemainBigInt()
    {
        const string source = """
            class BigIntOps {
                add(x: bigint) { if (x) return x + x; return x; }
                subtract(x: bigint) { if (x) return x - x; return x; }
                bitwise(x: bigint) { return (x & x) | x; }
                shift(x: bigint) { if (x) return x << 1n; return x; }
                exponent(x: bigint) { return x ** 2n; }
                literalOperand(x: bigint) { return x + 1n; }
                numeric(x: number) { if (x) return x + x; return x; }
            }
            const bigAdd: (x: bigint) => bigint = new BigIntOps().add;
            const bigSubtract: (x: bigint) => bigint = new BigIntOps().subtract;
            const bigBitwise: (x: bigint) => bigint = new BigIntOps().bitwise;
            const bigShift: (x: bigint) => bigint = new BigIntOps().shift;
            const bigExponent: (x: bigint) => bigint = new BigIntOps().exponent;
            const bigLiteral: (x: bigint) => bigint = new BigIntOps().literalOperand;
            const numberAdd: (x: number) => number = new BigIntOps().numeric;
            const bigAddWrong: (x: bigint) => number = new BigIntOps().add;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            noErrorTruncation: true));

        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal("""
            Type '(x: bigint) => bigint' is not assignable to type '(x: bigint) => number'.
              Type 'bigint' is not assignable to type 'number'.
            """, diagnostic.Message);
    }

    [Fact]
    public void BigIntUnionAndConstrainedTypeParameterReturnsMatchPinnedGo()
    {
        const string source = """
            type BigLiteralUnion = 1n | 2n;
            type BigAlias = bigint;
            type ReversedBigUnion = 2n | 1n;
            class BigIntBoundaryMatrix {
                union(x: 1n | 2n) { return x + x; }
                reversedUnion(x: ReversedBigUnion) { return x + x; }
                aliasUnion(x: BigLiteralUnion) { return x + x; }
                aliasPrimitive(x: BigAlias) { return x + x; }
                constrained<T extends bigint>(x: T) { return x + x; }
                constrainedUnion<T extends 1n | 2n>(x: T) { return x + x; }
                constrainedAlias<T extends BigLiteralUnion>(x: T) { return x + x; }
                numericUnion(x: 1 | 2) { return x + x; }
                numericConstraint<T extends number>(x: T) { return x + x; }
            }
            declare const value: BigIntBoundaryMatrix;
            const union: (x: 1n | 2n) => bigint = value.union;
            const reversedUnion: (x: 2n | 1n) => bigint = value.reversedUnion;
            const aliasUnion: (x: BigLiteralUnion) => bigint = value.aliasUnion;
            const aliasPrimitive: (x: BigAlias) => bigint = value.aliasPrimitive;
            const constrained: <T extends bigint>(x: T) => bigint = value.constrained;
            const constrainedUnion: <T extends 1n | 2n>(x: T) => bigint = value.constrainedUnion;
            const constrainedAlias: <T extends BigLiteralUnion>(x: T) => bigint = value.constrainedAlias;
            const numericUnion: (x: 1 | 2) => number = value.numericUnion;
            const numericConstraint: <T extends number>(x: T) => number = value.numericConstraint;
            const numericUnionWrong: (x: 1 | 2) => bigint = value.numericUnion;
            const numericConstraintWrong: <T extends number>(x: T) => bigint = value.numericConstraint;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, noErrorTruncation: true);

        Assert.Equal(new[]
        {
            "Type '(x: 1 | 2) => number' is not assignable to type '(x: 1 | 2) => bigint'.\n  Type 'number' is not assignable to type 'bigint'.",
            "Type '<T extends number>(x: T) => number' is not assignable to type '<T extends number>(x: T) => bigint'.\n  Type 'number' is not assignable to type 'bigint'.",
        }, diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }
}
