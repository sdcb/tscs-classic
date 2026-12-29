namespace TypeScriptCS.Tests;

/// <summary>
/// Regression coverage for declaration initializers on optional class fields. The pinned
/// checker validates an initializer against the complete optional property symbol type,
/// while exact optional writes and read types retain their distinct behavior.
/// </summary>
public sealed class OptionalClassPropertyInitializerRegressionTests
{
    [Fact]
    public void AllowsUndefinedInitializersForOptionalClassPropertiesUnderStrictAndExactOptions()
    {
        const string strictSource = """
            interface Link {
              next?: Link
            }

            class StrictOptional {
              deps?: Link = undefined
              static staticDeps?: Link = undefined

              constructor() {
                this.deps = undefined
              }

              static {
                this.staticDeps = undefined
              }

              read(): Link | undefined {
                return this.deps
              }

              static readStatic(): Link | undefined {
                return this.staticDeps
              }
            }

            class Box<T> {
              value?: T = undefined

              read(): T | undefined {
                return this.value
              }
            }
            """;
        Assert.Empty(TestCompiler.CompileDiagnostics(strictSource, strict: true));

        const string exactSource = """
            interface Link {
              next?: Link
            }

            class ExactOptional {
              deps?: Link = undefined
              explicit?: Link | undefined = undefined
              static staticDeps?: Link = undefined
              static staticExplicit?: Link | undefined = undefined

              constructor() {
                this.explicit = undefined
              }

              static {
                this.staticExplicit = undefined
              }

              read(): Link | undefined {
                return this.deps
              }

              static readStatic(): Link | undefined {
                return this.staticDeps
              }
            }

            class Box<T> {
              value?: T = undefined

              read(): T | undefined {
                return this.value
              }
            }
            """;
        Assert.Empty(TestCompiler.CompileDiagnostics(
            exactSource,
            strict: true,
            exactOptionalPropertyTypes: true));
    }

    [Fact]
    public void ExactOptionalInitializersRemainDistinctFromWritesAndReads()
    {
        const string source = """
            interface Link {
              next?: Link
            }

            class ExactOptional {
              deps?: Link = undefined
              explicit?: Link | undefined = undefined
              next?: Link

              constructor() {
                this.deps = undefined
                this.next = undefined
                this.explicit = undefined
              }

              read(): Link | undefined {
                return this.deps
              }

              badRead(): Link {
                return this.deps
              }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(11, 5, 2412), (12, 5, 2412), (21, 5, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Type 'undefined' is not assignable to type 'Link' with 'exactOptionalPropertyTypes: true'. Consider adding 'undefined' to the type of the target.",
            diagnostics[0].Message);
        Assert.Equal(diagnostics[0].Message, diagnostics[1].Message);
        Assert.Equal(
            "Type 'Link | undefined' is not assignable to type 'Link'.\n" +
            "  Type 'undefined' is not assignable to type 'Link'.",
            diagnostics[2].Message);
    }

    [Fact]
    public void OptionalInitializerStillValidatesNonUndefinedValuesUnderStrictAndExactOptions()
    {
        const string source = """
            interface Link {
              next?: Link
            }

            class NegativeOptional {
              badNull?: Link = null
              badNumber?: Link = 42
            }
            """;

        foreach (var exact in new[] { false, true })
        {
            var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
                source,
                strict: true,
                exactOptionalPropertyTypes: exact);
            Assert.Equal(
                [(6, 3, 2322), (7, 3, 2559)],
                diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
            Assert.Equal(
                "Type 'null' is not assignable to type 'Link | undefined'.",
                diagnostics[0].Message);
            Assert.Equal(
                "Type '42' has no properties in common with type 'Link'.",
                diagnostics[1].Message);
        }
    }

    [Fact]
    public void StrictFalseOptionalInitializerAndReadKeepNonStrictBehavior()
    {
        const string source = """
            interface Link {
              next?: Link
            }

            class LooseOptional {
              deps?: Link = undefined

              constructor() {
                this.deps = undefined
              }

              read(): Link {
                return this.deps
              }
            }

            declare const loose: LooseOptional
            const read: Link = loose.deps
            const bad: { missing: 1 } = loose.deps
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: false);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((19, 7, 2741), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Property 'missing' is missing in type 'Link' but required in type '{ missing: 1; }'.",
            diagnostic.Message);
    }

    [Fact]
    public void OptionalInitializerPreservesDuplicateAnonymousUnionMembersInDiagnostics()
    {
        const string source = """
            class Valid {
              value?: { a: number } | { a: number } | undefined = undefined
            }

            class Invalid {
              value?: { a: number } | { a: number } | undefined = null
            }
            """;

        foreach (var exact in new[] { false, true })
        {
            var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
                source,
                strict: true,
                exactOptionalPropertyTypes: exact);
            var diagnostic = Assert.Single(diagnostics);
            Assert.Equal((6, 3, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
            Assert.Equal(
                "Type 'null' is not assignable to type '{ a: number; } | { a: number; } | undefined'.",
                diagnostic.Message);
        }
    }
}
