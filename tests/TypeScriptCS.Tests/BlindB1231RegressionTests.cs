namespace TypeScriptCS.Tests;

public sealed class BlindB1231RegressionTests
{
    [Fact]
    public void TypeofNarrowingUsesSimplifiedUnionConstraintsForGenericIntersections()
    {
        const string source = """
            function stringOrNumber<T extends string | number>(x: string & T) {
                if (typeof x === "string") return x.length;
                return 0;
            }
            function literalUnion<T extends "a" | "b">(x: string & T) {
                if (typeof x === "string") return x.length;
                return 0;
            }
            function numberBranch<T extends string | number>(x: string & T) {
                if (typeof x === "number") {
                    const impossible: never = x;
                    return 0;
                }
                return x.length;
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void TypeofNarrowingStillRejectsDisjointUnionConstraints()
    {
        const string source = """
            function disjoint<T extends number | boolean>(x: string & T) {
                if (typeof x === "string") {
                    const probe: number = x;
                    return x.length;
                }
                return 0;
            }
            function disjointNot<T extends number | boolean>(x: string & T) {
                if (typeof x !== "string") return 0;
                const probe: number = x;
                return x.length;
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source)
            .Select(static diagnostic => (diagnostic.Line, diagnostic.Code));

        Assert.Equal([(4, 2339), (11, 2339)], diagnostics);
    }

    [Fact]
    public void LegacyDecoratorsReceiveContextualCallSignatures()
    {
        const string source = """
            @((target) => {})
            class ClassDecoratorSample {
                @((target, key, descriptor) => {})
                method() {}

                @((target, key) => {})
                field = 1;

                constructor(@((target, key, index) => {}) value: number) {}
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(
            source,
            target: "esnext",
            experimentalDecorators: true));
    }

    [Fact]
    public void LegacyDecoratorContextPreservesNegativeDiagnostics()
    {
        const string source = """
            @((target) => 123)
            class WrongReturn {}

            @((target: number) => {})
            class WrongParameterType {}

            @((target, extra) => {})
            class ExtraImplicitAny {}

            class ParameterArity {
                constructor(@((target) => {}) value: number) {}
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
                source,
                target: "esnext",
                experimentalDecorators: true)
            .Select(static diagnostic => (diagnostic.Line, diagnostic.Code));

        Assert.Equal(
            [(1, 1270), (4, 1238), (7, 1238), (7, 7006), (7, 7006), (11, 1239)],
            diagnostics);
    }
}
