namespace TypeScriptCS.Tests;

public sealed class HonoIifeContextFix2RegressionTests
{
    [Fact]
    public void GenericPromiseConstrainedAsyncIifeDoesNotOverUnwrapConstraint()
    {
        const string source = """
            type Handler = (value: string) => number;

            function make<T extends Promise<Handler>>(): T {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as T);
            }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((5, 6, 7006), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Parameter 'value' implicitly has an 'any' type.", diagnostic.Message);
    }

    [Fact]
    public void GenericSyncIifeConstraintStillProvidesReturnContext()
    {
        const string source = """
            type Handler = (value: string) => number;

            function make<T extends Handler>(): T {
              return (((flag: boolean) =>
                (value) => value.length
              )(true) as T);
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void OverloadedTargetIifeKeepsRelationErrorWithWidenedLiteral()
    {
        const string source = """
            interface Over {
              (value: string): number;
              (value: number): string;
            }

            const impl: Over = ((flag: boolean) => (value) => 0)(true);
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((6, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains(
            "Type '(value: string | number) => number' is not assignable to type 'Over'.",
            diagnostic.Message,
            StringComparison.Ordinal);
        Assert.Contains("Type 'number' is not assignable to type 'string'.", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("=> 0'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OverloadedTargetDirectAnnotatedAndIifeAllReportRelationErrors()
    {
        const string source = """
            interface SameParams {
              (value: string): number;
              (value: string): string;
            }
            type UnionTarget = ((value: string) => number) | ((value: string) => string);

            const direct: SameParams = (value) => value.length;
            const annotated: SameParams = (value: string): number => value.length;
            const iife: SameParams = ((flag: boolean) => (value) => value.length)(true);
            const unionTarget: UnionTarget = ((flag: boolean) => (value) => value.length)(true);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [(7, 7, 2322), (8, 7, 2322), (9, 7, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.All(
            diagnostics,
            static diagnostic => Assert.Contains(
                "Type '(value: string) => number' is not assignable to type 'SameParams'.",
                diagnostic.Message,
                StringComparison.Ordinal));
    }

    [Fact]
    public void OverloadTargetParameterMismatchKeepsOuterTargetMessage()
    {
        const string source = """
            interface Over {
              (value: string): number;
              (value: number): string;
            }

            const impl: Over = ((flag: boolean) => (value: string) => 0)(true);
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((6, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains(
            "Type '(value: string) => number' is not assignable to type 'Over'.",
            diagnostic.Message,
            StringComparison.Ordinal);
        Assert.Contains("Types of parameters 'value' and 'value' are incompatible.", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("Type 'number' is not assignable to type 'string'.", diagnostic.Message, StringComparison.Ordinal);
    }
}
