namespace TypeScriptCS.Tests;

/// <summary>
/// Regression coverage for polymorphic this flowing through generic index and mapped
/// contextual types versus interface-owned this declarations.
/// </summary>
public sealed class ContextualThisIndexMappedRegressionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GenericIndexSignatureContextKeepsOuterPolymorphicThis(bool strict)
    {
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Index<T> { [key: string]: T; }
            class Outer {
              marker = 1;
              copy(): Index<this> {
                return { x: this };
              }
            }
            """, strict: strict));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GenericMappedContextKeepsOuterPolymorphicThis(bool strict)
    {
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions("""
            type Mapped<T> = { [K in "x"]: T };
            class Outer {
              marker = 1;
              copy(): Mapped<this> {
                return { x: this };
              }
            }
            """, strict: strict));
    }

    [Theory]
    [InlineData("interface Index<T> { [key: string]: T; }")]
    [InlineData("type Index<T> = { [K in string]: T };")]
    public void ContextualPolymorphicThisStillRejectsUnrelatedValue(string declaration)
    {
        const string classSource = """
            class Outer {
              marker = 1;
              copy(): Index<this> {
                return { x: 1 };
              }
            }
            """;
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            declaration + "\n" + classSource,
            strict: true);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InterfaceIndexSignatureBindsOwnThis(bool strict)
    {
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            interface IndexSelf {
              [key: string]: this;
            }
            declare const self: IndexSelf;
            const indexSelf: IndexSelf = { x: self };
            """, strict: strict));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InterfaceMappedPropertyBindsOwnThis(bool strict)
    {
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            interface MappedSelf {
              marker: number;
              m: { [K in "x"]: this };
            }
            declare const self: MappedSelf;
            const mappedSelf: MappedSelf = {
              marker: 1,
              m: {
                x: self,
              },
            };
            """, strict: strict));
    }
}
