namespace TypeScriptCS.Tests;

public sealed class PromiseThenIntersectionInferenceRegressionTests
{
    private static readonly IReadOnlyDictionary<string, string> PositiveCases = new Dictionary<string, string>
    {
        ["PrimitiveIntersectionThroughPromiseThen"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare function raw(v: unknown): S;
            declare const p: Promise<unknown>;
            export const a: S | Promise<S> = p.then((x) => raw(x));
            export const b: Promise<S> = p.then(() => raw(null));
            """,
        ["ObjectIntersectionThroughPromiseThen"] = """
            type Obj = { a: 1 } & { b: 2 };
            declare const p: Promise<unknown>;
            declare const o: Obj;
            export const a: Obj | Promise<Obj> = p.then(() => o);
            export const b: Promise<Obj> = p.then(() => o);
            """,
        ["GenericUnionParameterWithoutPromise"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            type Obj = { a: 1 } & { b: 2 };
            declare function raw(v: unknown): S;
            declare function id<T>(x: T | PromiseLike<T>): T;
            declare const ps: Promise<S>;
            declare const pls: PromiseLike<Obj>;
            export const a: S = id(raw(null));
            export const b: S = id(ps);
            export const c: Obj = id(pls);
            """,
        ["UnionAndWrappedIntersectionReturns"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare function raw(v: unknown): S;
            declare function escape(v: unknown): S | Promise<S>;
            declare const p: Promise<unknown>;
            export const a: Promise<S> = p.then(escape);
            export const b: Promise<S> = p.then((x) => raw(x) as S | Promise<S>);
            export const c: S | Promise<S> = p.then(escape);
            """,
        ["AsyncCallbackAndReturn"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare function raw(v: unknown): S;
            declare const p: Promise<unknown>;
            export const a: Promise<S> = p.then(async () => raw(null));
            export async function f(): Promise<S> {
              return p.then(() => raw(null));
            }
            """,
        ["PromiseLikeThen"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare function raw(v: unknown): S;
            declare const pl: PromiseLike<unknown>;
            export const a: PromiseLike<S> = pl.then(() => raw(null));
            export const b: PromiseLike<S> = pl.then((x) => raw(x));
            """,
        ["CustomThenable"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            interface CustomThenable<T> {
              then<TResult1 = T, TResult2 = never>(
                onfulfilled?: ((value: T) => TResult1 | PromiseLike<TResult1>) | null,
                onrejected?: ((reason: any) => TResult2 | PromiseLike<TResult2>) | null
              ): CustomThenable<TResult1 | TResult2>;
            }
            declare function raw(v: unknown): S;
            declare const ct: CustomThenable<unknown>;
            export const a: CustomThenable<S> = ct.then(() => raw(null));
            """,
        ["NestedThenables"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            interface CustomThenable<T> {
              then<TResult1 = T, TResult2 = never>(
                onfulfilled?: ((value: T) => TResult1 | PromiseLike<TResult1>) | null,
                onrejected?: ((reason: any) => TResult2 | PromiseLike<TResult2>) | null
              ): CustomThenable<TResult1 | TResult2>;
            }
            declare const p: Promise<unknown>;
            declare const pp: Promise<Promise<S>>;
            declare const plp: PromiseLike<PromiseLike<S>>;
            declare const pls: PromiseLike<S>;
            declare const cts: CustomThenable<S>;
            declare const ctcs: CustomThenable<CustomThenable<S>>;
            declare const ct: CustomThenable<unknown>;
            export const a: Promise<Promise<S>> = p.then(() => pp);
            export const b: Promise<PromiseLike<S>> = p.then(() => plp);
            export const c: Promise<S> = p.then(() => pls);
            export const d: CustomThenable<CustomThenable<S>> = ct.then(() => ctcs);
            export const e: CustomThenable<S> = ct.then(() => cts);
            export const f: Promise<S> = p.then(() => pls).then((v) => v);
            """,
        ["LegalNonIntersectionControls"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare const p: Promise<unknown>;
            declare const ps: Promise<S>;
            declare const s: S;
            export const plain: Promise<string> = p.then(() => 'ok');
            export const obj: Promise<{ a: number }> = p.then(() => ({ a: 1 }));
            export const direct: Promise<S> = p.then(() => s);
            export const wrapped: Promise<S> = p.then(() => ps);
            export const chained: Promise<S> = p.then(() => s).then((v) => v);
            """,
    };

    private static readonly IReadOnlyDictionary<string, string> HonoShapeCases = new Dictionary<string, string>
    {
        ["BaseRenderUntrustedObject"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare function renderChildren(xs: unknown[]): S | Promise<S>;
            declare const value: unknown;
            export function renderUntrustedObject(value: unknown): S | Promise<S> {
              const stringified = (value as { toString(): unknown }).toString();
              const escape = (result: unknown) => renderChildren([String(result)]);
              return stringified instanceof Promise ? stringified.then(escape) : escape(stringified);
            }
            """,
        ["ContextThen"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare function raw(v: unknown): S;
            declare const rendered: S | Promise<S>;
            export function render(): S | Promise<S> {
              return rendered instanceof Promise
                ? rendered.then((resString) => raw(resString))
                : raw(rendered);
            }
            """,
        ["ContextFinallyThen"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare function raw(v: unknown): S;
            declare const rendered: S | Promise<S>;
            declare const values: unknown[];
            export function render(): S | Promise<S> {
              if (rendered instanceof Promise) {
                return rendered
                  .finally(() => values.pop())
                  .then((resString) => raw(resString));
              }
              return raw(rendered);
            }
            """,
        ["JsxRuntimeTemplate"] = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare function raw(v: unknown): S;
            export const html = (strings: TemplateStringsArray, ...values: unknown[]): S | Promise<S> => raw(strings[0]);
            declare function markRenderedJSX(value: S): S;
            export const jsxTemplate: typeof html = (strings, ...values) => {
              const result = html(strings, ...values);
              return result instanceof Promise ? result.then(markRenderedJSX) : markRenderedJSX(result);
            };
            """,
    };

    public static TheoryData<string> PositiveCaseNames => new(PositiveCases.Keys);

    public static TheoryData<string> HonoShapeCaseNames => new(HonoShapeCases.Keys);

    [Theory]
    [MemberData(nameof(PositiveCaseNames))]
    public void IntersectionInferencePositiveCasesHaveNoDiagnostics(string caseName)
    {
        Assert.Empty(TestCompiler.CompileDiagnostics(PositiveCases[caseName]));
    }

    [Theory]
    [MemberData(nameof(HonoShapeCaseNames))]
    public void HonoPromiseThenShapesInferFullIntersection(string caseName)
    {
        Assert.Empty(TestCompiler.CompileDiagnostics(HonoShapeCases[caseName]));
    }

    [Fact]
    public void NegativeInferenceRetainsExactDiagnosticsAndSpans()
    {
        const string source = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            type Obj = { a: 1 } & { b: 2 };
            declare function raw(v: unknown): S;
            declare const p: Promise<unknown>;
            declare const pl: PromiseLike<unknown>;
            const plainString = p.then(() => 'plain');
            export const badStringToS: Promise<S> = plainString;
            declare const incomplete: { a: 1 };
            const incompleteResult = p.then(() => incomplete);
            export const badObjToIntersection: Promise<Obj> = incompleteResult;
            const numberResult = p.then(() => 1);
            export const badNever: Promise<never> = numberResult;
            const likeNumber = pl.then(() => 1);
            export const badLikeToS: PromiseLike<S> = likeNumber;
            const unionResult = p.then(() => raw(null) as S | number);
            export const badUnion: Promise<S> = unionResult;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);

        Assert.Equal([2322, 2322, 2322, 2322, 2322], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Equal([8, 11, 13, 15, 17], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(14, diagnostic.Column));
        Assert.Equal(
            "Type 'Promise<string>' is not assignable to type 'Promise<S>'.",
            diagnostics[0].Message.Split('\n')[0]);
        Assert.Contains("Property 'b' is missing", diagnostics[1].Message, StringComparison.Ordinal);
        Assert.Equal(
            "Type 'Promise<number>' is not assignable to type 'Promise<never>'.",
            diagnostics[2].Message.Split('\n')[0]);
        Assert.Equal(
            "Type 'PromiseLike<number>' is not assignable to type 'PromiseLike<S>'.",
            diagnostics[3].Message.Split('\n')[0]);
        Assert.Equal(
            "Type 'Promise<number | S>' is not assignable to type 'Promise<S>'.",
            diagnostics[4].Message.Split('\n')[0]);
    }

    [Fact]
    public void GenericIdentityNegativeRetainsExactDiagnostics()
    {
        const string source = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare function raw(v: unknown): S;
            declare function id<T>(x: T | PromiseLike<T>): T;
            const inferred = id(raw(null));
            export const bad: number = inferred;
            const plain = id(1);
            export const bad2: S = plain;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);

        Assert.Equal([(6, 14, 2322), (8, 14, 2322)], diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal("Type 'S' is not assignable to type 'number'.", diagnostics[0].Message);
        Assert.Equal("Type 'number' is not assignable to type 'S'.\n  Type 'number' is not assignable to type 'string'.", diagnostics[1].Message);
    }

    [Fact]
    public void AwaitedIntersectionControlStillMatchesOracle()
    {
        const string source = """
            type Escaped = { isEscaped: true };
            type S = string & Escaped;
            declare const awaited: Awaited<S>;
            export const ok: Escaped = awaited;
            export const bad: number = awaited;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((5, 14, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'S' is not assignable to type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void DirectContextualPromiseNeverNegativeStillReportsError()
    {
        const string source = """
            declare const p: Promise<unknown>;
            export const bad: Promise<never> = p.then(() => 1);
            """;

        // The contextual-return path currently reports this as TS2345 at the callback,
        // while the pinned oracle reports TS2322 at the initializer. Keep a hard guard
        // that this pre-existing mismatch remains an error and never becomes fail-open.
        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal(2, diagnostic.Line);
        Assert.Contains("is not assignable", diagnostic.Message, StringComparison.Ordinal);
    }
}
