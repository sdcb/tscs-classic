namespace TypeScriptCS.Tests;

public sealed class EnumDecoratorRecoveryRegressionTests
{
    [Fact]
    public void DecoratorAtEnumStartMatchesPinnedGoParseRecovery()
    {
        Assert.Equal(
            [(4, 5, 1132), (4, 9, 1146), (5, 1, 1128)],
            Compile("""
                declare function dec<T>(target: T): T;

                enum E {
                    @dec A
                }
                """));
    }

    [Fact]
    public void DecoratorAfterCommaMatchesPinnedGoParseRecovery()
    {
        Assert.Equal(
            [(2, 5, 1132), (2, 9, 1146), (4, 1, 1128)],
            Compile("""
                enum E {
                    @dec A,
                    B
                }
                """));
    }

    [Fact]
    public void DecoratorAloneInEnumMatchesPinnedGoParseRecovery()
    {
        Assert.Equal(
            [(2, 5, 1132), (2, 9, 1146), (3, 1, 1128)],
            Compile("""
                enum E {
                    @dec
                }
                """));
    }

    [Fact]
    public void DecoratorAfterExistingMemberMatchesPinnedGoParseRecovery()
    {
        Assert.Equal(
            [(3, 5, 1132), (3, 9, 1146), (4, 1, 1128)],
            Compile("""
                enum E {
                    A,
                    @dec B
                }
                """));
    }

    [Fact]
    public void DecoratorAfterMemberWithoutCommaKeepsMergedRecovery()
    {
        Assert.Equal(
            [(2, 7, 1357), (2, 11, 1146), (3, 1, 1128)],
            Compile("""
                enum E {
                    A @dec B
                }
                """));
    }

    [Fact]
    public void MissingEnumCommaStillReportsTs1357Cleanly()
    {
        Assert.Equal(
            [(2, 7, 1357)],
            Compile("""
                enum E {
                    A B
                }
                """));
    }

    [Fact]
    public void TopLevelDecoratorWithoutDeclarationUsesTs1146AndFullStart()
    {
        Assert.Equal(
            [(2, 5, 1146)],
            Compile("""
                declare function dec<T>(target: T): T;
                @dec A
                """));
    }

    [Fact]
    public void ValidEnumAndDecoratedClassRemainDiagnosticFree()
    {
        Assert.Empty(Compile("""
            declare function dec<T>(target: T): T;

            enum E {
                A,
                B = 2
            }

            @dec
            class C {}
            """));
    }

    [Fact]
    public void ValidEnumMemberFormsRemainDiagnosticFree()
    {
        Assert.Empty(Compile("""
            enum E {
                A,
                B = 2,
                "C" = 3
            }
            """));
    }

    private static (int Line, int Column, int Code)[] Compile(string source) =>
        TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015")
            .Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code))
            .ToArray();
}
