using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Tests;

public sealed class AsyncIterableForAwaitRegressionTests
{
    [Fact]
    public void AcceptsAsyncIterablesAndCustomAsyncIteratorInForAwait()
    {
        var diagnostics = CompileCheck("""
            async function* asyncGen(): AsyncGenerator<number> {
              yield 1;
            }

            declare const asyncIterable: AsyncIterable<Promise<number>>;
            declare const customAsyncIterable: {
              [Symbol.asyncIterator](): {
                next(): Promise<IteratorResult<number, void>>;
              };
            };

            async function f() {
              for await (const a of asyncGen()) {
                const n: number = a;
                void n;
              }
              for await (const b of asyncIterable) {
                const n: number = b;
                void n;
              }
              for await (const c of customAsyncIterable) {
                const n: number = c;
                void n;
              }
            }
            """);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AwaitsSyncAndAsyncValuesForAwait()
    {
        var diagnostics = CompileCheck("""
            declare const iterablePromises: Iterable<Promise<number>>;

            async function f() {
              for await (const a of [Promise.resolve(1)]) {
                const n: number = a;
                void n;
              }
              for await (const b of iterablePromises) {
                const n: number = b;
                void n;
              }
            }
            """);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void CompilesOfficialArrayFromAsyncShapeAfterForAwaitResolution()
    {
        var diagnostics = TestCompiler.CompileDiagnostics("""
            export { };
            async function* asyncGen(n: number) {
              for (let i = 0; i < n; i++) yield i * 2;
            }

            function* genPromises(n: number) {
              for (let i = 0; i < n; i++) yield Promise.resolve(i * 2);
            }

            const arrLike = {
              0: Promise.resolve(0),
              1: Promise.resolve(2),
              2: Promise.resolve(4),
              3: Promise.resolve(6),
              length: 4,
            };

            const arr: number[] = [];
            for await (const v of asyncGen(4)) {
              const n: number = v;
              arr.push(n);
            }

            const sameArr1 = await Array.fromAsync(arrLike);
            const sameArr2 = await Array.fromAsync([Promise.resolve(0), Promise.resolve(2)]);
            const sameArr3 = await Array.fromAsync(genPromises(4));
            const sameArr4 = await Array.fromAsync(asyncGen(4));

            function Data(n: number) { void n; }
            Data.fromAsync = Array.fromAsync;
            const sameArr5 = await Data.fromAsync(asyncGen(4));

            const mapArr1 = await Array.fromAsync(asyncGen(4), v => v ** 2);
            const mapArr2 = await Array.fromAsync([0, 2, 4, 6], v => Promise.resolve(v ** 2));
            const mapArr3 = await Array.fromAsync([0, 2, 4, 6], v => v ** 2);

            const err = new Error();
            const badIterable = { [Symbol.iterator]() { throw err; } };
            const badArray = await Array.fromAsync(badIterable);

            const withIndexResult = await Array.fromAsync(["a", "b"], (str, index) => ({ index, str }));
            void sameArr1; void sameArr2; void sameArr3; void sameArr4; void sameArr5;
            void mapArr1; void mapArr2; void mapArr3; void badArray; void withIndexResult;
            """, target: "esnext", strict: false, module: "esnext");

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ReportsTs2504ForNonAsyncIterablesAndAsyncIteratorWithoutProtocol()
    {
        var diagnostics = CompileCheck("""
            declare const iterator: AsyncIterator<number>;

            async function f() {
              for await (const a of 0) { void a; }
              for await (const b of { value: 1 }) { void b; }
              for await (const c of iterator) { void c; }
            }
            """);

        Assert.Equal([2504, 2504, 2504], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("must have a '[Symbol.asyncIterator]()' method", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("AsyncIterator<number, any, any>", diagnostics[2].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SyncForOfStillRejectsAsyncOnlyIterable()
    {
        var diagnostics = CompileCheck("""
            async function* asyncGen(): AsyncGenerator<number> {
              yield 1;
            }

            function consume() {
              for (const value of asyncGen()) {
                const n: number = value;
                void n;
              }
            }
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2488, diagnostic.Code);
        Assert.Contains("must have a '[Symbol.iterator]()' method", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AcceptsEmptyTupleInForAwait()
    {
        var diagnostics = CompileCheck("""
            declare const empty: readonly [];

            async function f() {
              for await (const item of empty) {
                void item;
              }
            }
            """);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void PrioritizesAsyncProtocolForIntersectionInForAwait()
    {
        var diagnostics = CompileCheck("""
            class S { s = 1; }
            class A { a = 1; }
            declare const stream: Iterable<S> & AsyncIterable<A>;

            async function f() {
              for await (const value of stream) {
                const same: typeof value = new A();
                void same;
              }

              for (const value of stream) {
                const same: typeof value = new S();
                void same;
              }
            }
            """);

        Assert.Empty(diagnostics);
    }

    private static IReadOnlyList<Diagnostic> CompileCheck(string source) =>
        TestCompiler.CompileDiagnostics(source, target: "esnext", strict: true, module: "esnext");
}
