namespace TypeScriptCS.Tests;

public sealed class HonoIifeContextFix3RegressionTests
{
    public static TheoryData<string, string> AwaitedWrapperCases => new()
    {
        { "Promise<T>", "Promise<T>" },
        { "PromiseLike<T>", "PromiseLike<T>" },
        { "Promise<T> | undefined", "Promise<T> | undefined" },
        { "Promise<Promise<T>>", "Promise<Promise<T>>" },
        { "Promise<T | string>", "Promise<T | string>" },
    };

    [Theory]
    [MemberData(nameof(AwaitedWrapperCases))]
    public void AsyncIifeAwaitedWrappersDoNotOverUnwrapGenericConstraint(
        string returnType,
        string castType)
    {
        var source = $$"""
            type Handler = (value: string) => number;
            function make<T extends Promise<Handler>>(): {{returnType}} {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as {{castType}});
            }
            make;
            """;

        AssertSingleImplicitAny(source, line: 4, column: 6);
    }

    [Fact]
    public void AsyncIifeCustomThenableWrapperDoesNotOverUnwrapGenericConstraint()
    {
        const string source = """
            type Handler = (value: string) => number;
            interface BoxedPromise<T> { then(onFulfilled: (value: T) => unknown): unknown; }
            function make<T extends Promise<Handler>>(): BoxedPromise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as BoxedPromise<T>);
            }
            make;
            """;

        AssertSingleImplicitAny(source, line: 5, column: 6);
    }

    [Fact]
    public void AsyncIifeTransitivePromiseWrapperDoesNotOverUnwrapGenericConstraint()
    {
        const string source = """
            type Handler = (value: string) => number;
            function make<U extends Promise<Handler>, T extends U>(): Promise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as Promise<T>);
            }
            make;
            """;

        AssertSingleImplicitAny(source, line: 4, column: 6);
    }

    [Theory]
    [InlineData("T extends PromiseLike<Handler>")]
    [InlineData("T extends Promise<Handler> | undefined")]
    [InlineData("T extends Promise<Handler> & { tag: string }")]
    [InlineData("U extends Promise<Handler>, T extends U")]
    public void DirectAwaitedConstraintsRetainGenericParameterContext(string typeParameters)
    {
        var source = $$"""
            type Handler = (value: string) => number;
            function make<{{typeParameters}}>(): T {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as T);
            }
            make;
            """;

        AssertSingleImplicitAny(source, line: 4, column: 6);
    }

    [Theory]
    [InlineData("string", "const bad: GenOver = fn;")]
    [InlineData("string[]", "const bad: GenOver = ((flag: boolean) => fn)(true);")]
    public void MixedGenericOverloadTargetRejectsNonGenericFunction(
        string genericReturn,
        string assignment)
    {
        var source = $$"""
            interface GenOver {
              <T>(value: T): {{genericReturn}};
              (value: string): number;
            }
            const fn = (value: string) => 0;
            {{assignment}}
            bad;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((6, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Type '(value: string) => number' is not assignable to type 'GenOver'.\n" +
            $"  Type 'number' is not assignable to type '{genericReturn}'.",
            diagnostic.Message);
    }

    [Fact]
    public void MixedGenericOverloadTargetAcceptsGenericSource()
    {
        const string source = """
            interface GenOver {
              <T>(value: T): T;
              (value: string): number;
            }
            const good: GenOver = ((flag: boolean) => <T>(value: T) => value)(true);
            good;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void MixedGenericOverloadTargetAcceptsMatchingNonGenericSource()
    {
        const string source = """
            interface GenOver {
              <T>(value: T): string;
              (value: string): string;
            }
            const good: GenOver = ((flag: boolean) => (value: string) => value)(true);
            good;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void AllGenericOverloadTargetRetainsGenericContextualTyping()
    {
        const string source = """
            interface GenOnly {
              <T>(value: T): T;
              <T>(value: T[]): T;
            }
            const good: GenOnly = ((flag: boolean) => <T>(value: T) => value)(true);
            good;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void SingleGenericCallableTargetStillRejectsIncompatibleReturn()
    {
        const string source = """
            interface Callable {
              (x: string): number;
            }
            const bad: Callable = <T>(x: T) => x;
            bad;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((4, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains("Type 'string' is not assignable to type 'number'.", diagnostic.Message, StringComparison.Ordinal);
    }

    private static void AssertSingleImplicitAny(string source, int line, int column)
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        var diagnostic = Assert.Single(diagnostics, static item => item.Code == 7006);

        Assert.Equal((line, column, 7006), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Parameter 'value' implicitly has an 'any' type.", diagnostic.Message);
    }
}
