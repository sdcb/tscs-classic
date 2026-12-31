namespace TypeScriptCS.Tests;

public sealed class StringLikeUnionPlusRegressionTests
{
    [Fact]
    public void NumericEnumPlusStringUnionProducesString()
    {
        const string source = """
            enum PatchFlags {
                TEXT = 1,
                CACHED = -2,
            }
            declare const dev: boolean;
            declare function takesString(value: string): void;
            takesString(PatchFlags.TEXT + (dev ? ` /* ${PatchFlags.TEXT} */` : ``));
            takesString(PatchFlags.CACHED + (dev ? ` /* ${PatchFlags.CACHED} */` : ``));
            declare const suffix: `item-${string}` | '';
            takesString(1 + suffix);
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source));
    }

    [Fact]
    public void StringUnionPlusPreservesNegativeAndMixedUnionDiagnostics()
    {
        const string source = """
            enum PatchFlags { TEXT = 1 }
            declare const dev: boolean;
            declare function takesString(value: string): void;
            declare function takesNumber(value: number): void;
            takesNumber(PatchFlags.TEXT + (dev ? ` /* ${PatchFlags.TEXT} */` : ``));
            takesString(PatchFlags.TEXT + 2);
            declare const mixed: 1 | `item-${string}`;
            takesString(mixed + 1);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);

        Assert.Equal(
            [
                (5, 13, 2345, "Argument of type 'string' is not assignable to parameter of type 'number'."),
                (6, 13, 2345, "Argument of type 'number' is not assignable to parameter of type 'string'."),
                (8, 13, 2365, "Operator '+' cannot be applied to types 'string | number' and 'number'."),
            ],
            diagnostics);
    }

    [Fact]
    public void NullableStringPlusPreservesOnlyNullishDiagnostic()
    {
        const string source = """
            declare function takesString(value: string): void;
            declare let maybe: string | undefined;
            takesString(maybe + 1);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);

        Assert.Equal(
            [(3, 13, 18048, "'maybe' is possibly 'undefined'.")],
            diagnostics);
    }
}
