namespace TypeScriptCS.Tests;

public sealed class BlindFix1231RegressionTests
{
    private const string UninitializedSource = """
        function read(flag: boolean) {
            var value;
            value.prop = 1;
            if (flag) {
                return value.other;
            }
            return value;
        }
        function readLet() {
            let local;
            local.prop = 1;
            return local;
        }
        """;

    [Fact]
    public void UninitializedAutoTypedVariablesStayAnyWithoutNoImplicitAny()
    {
        Assert.Empty(TestCompiler.CompileDiagnostics(
            UninitializedSource,
            strict: false,
            strictNullChecks: true));
    }

    [Fact]
    public void UninitializedAutoTypedVariablesStillFlowNarrowWithNoImplicitAny()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(UninitializedSource)
            .Select(static diagnostic => (diagnostic.Line, diagnostic.Code));

        Assert.Equal([(3, 18048), (5, 18048), (11, 18048)], diagnostics);
    }

    [Fact]
    public void TypeofNarrowingPreservesBrandedPrimitiveAndFunctionIntersections()
    {
        const string source = """
            type BrandedString = string & { readonly __brand: "s" };
            type BrandedNumber = number & { readonly __brand: "n" };
            type BrandedFunction = ((value: number) => string) & { readonly __brand: "f" };

            function brandedString(value: BrandedString) {
                if (typeof value !== "string") throw new Error();
                return value.length;
            }
            function genericString<T extends { readonly __tag: unknown }>(value: string & T) {
                if (typeof value !== "string") throw new Error();
                return value.length;
            }
            function brandedNumber(value: BrandedNumber) {
                if (typeof value === "number") return value.toFixed();
                const impossible: never = value;
                return impossible;
            }
            function brandedFunction(value: BrandedFunction) {
                if (typeof value === "function") return value(1);
                const impossible: never = value;
                return impossible;
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2015"));
    }

    [Fact]
    public void TypeofNarrowingStillRejectsImpossibleIntersections()
    {
        const string source = """
            function impossiblePrimitive(value: string & number) {
                if (typeof value === "string") {
                    const probe: number = value;
                    return value.length;
                }
                const impossible: never = value;
                return impossible;
            }
            function constrainedNumber<T extends number>(value: string & T) {
                if (typeof value === "string") {
                    const probe: number = value;
                    return value.length;
                }
                const impossible: never = value;
                return impossible;
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015")
            .Select(static diagnostic => (diagnostic.Line, diagnostic.Code));

        Assert.Equal([(4, 2339), (12, 2339)], diagnostics);
    }

    [Fact]
    public void DecoratorExpressionsReceiveContextualCallSignatures()
    {
        const string source = """
            @((target, context) => {})
            class Sample {
                @((value, context) => {})
                method() {}

                @((value, context) => {})
                static property = 1;

                @((value, context) => {})
                accessor field = 1;

                @((value, context) => {})
                get answer() { return 1; }
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "esnext"));
    }

    [Fact]
    public void DecoratorContextPreservesImplicitAnyAndSignatureDiagnostics()
    {
        const string source = """
            @((target, context) => {})
            class Sample {
                @((value, context) => {})
                method() {}

                @((value, context) => {})
                static property = 1;

                @((value, context) => {})
                accessor field = 1;

                @((value, context) => {})
                get answer() { return 1; }
            }

            const uncontextualized = (first, second) => first + second;

            @((target, context) => 123)
            class WrongReturn {}

            @((target: number, context: string) => {})
            class WrongParameters {}

            @((target, context) => target.missing)
            class BadBody {}
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "esnext")
            .Select(static diagnostic => (diagnostic.Line, diagnostic.Code));

        Assert.Equal(
            [(16, 7006), (16, 7006), (18, 1270), (21, 1238), (24, 2339)],
            diagnostics);
    }
}
