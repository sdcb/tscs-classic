namespace TypeScriptCS.Tests;

public sealed class ForInTargetAssignabilityRegressionTests
{
    [Fact]
    public void ForInTargetAssignabilityUsesStringKeysOfRightHandSide()
    {
        const string source = """
            interface ParserOptions {
              decodeEntities?: boolean;
              whitespace?: "preserve" | "condense";
            }
            declare const options: ParserOptions;
            let key: keyof ParserOptions;
            for (key in options) {
              if (options[key] != null) {
                const value = options[key];
                void value;
              }
            }
            let literalKey: "decodeEntities" | "whitespace";
            for (literalKey in options) {
              const value = options[literalKey];
              void value;
            }
            declare const holder: { key: "decodeEntities" | "whitespace" };
            for (holder.key in options) {
              const value = options[holder.key];
              void value;
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2022",
            strict: true));
    }

    [Fact]
    public void ForInInvalidTargetStillGetsAssignedFlowWithoutCascade()
    {
        const string source = """
            declare const options: { decodeEntities?: boolean; whitespace?: string };
            let wrong: number;
            for (wrong in options) {
              const retained: number = wrong;
              void retained;
            }
            let narrow: "decodeEntities";
            for (narrow in options) {
              void narrow;
            }
            """;

        Assert.Equal(
            [
                (3, 6, 2405),
                (8, 6, 2405),
            ],
            TestCompiler.CompileDiagnosticsWithPositions(
                    source,
                    target: "es2022",
                    strict: true,
                    sortByFile: false)
                .Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code))
                .ToArray());
    }

    [Fact]
    public void ForInValidUnionTargetNarrowsToAssignedString()
    {
        const string source = """
            declare const options: { a: number; b: string };
            let nullable: string | undefined;
            for (nullable in options) {
              const narrowed: string = nullable;
              void narrowed;
            }
            let wider: string | number;
            for (wider in options) {
              const narrowed: string = wider;
              void narrowed;
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2022",
            strict: true));
    }
}
