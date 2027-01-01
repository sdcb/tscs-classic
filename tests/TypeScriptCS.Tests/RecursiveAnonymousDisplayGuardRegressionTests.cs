using TypeScriptCS.Semantic;

namespace TypeScriptCS.Tests;

public sealed class RecursiveAnonymousDisplayGuardRegressionTests
{
    [Fact]
    public void RecursiveAnonymousObjectDisplayIsFiniteAndResetsAfterFormatting()
    {
        ObjectType? recursive = null;
        recursive = new ObjectType(
            name: null,
            propertyResolver: () => [new TsProperty("self", recursive!, false, false)]);

        var first = recursive.DisplayName;
        var second = recursive.DisplayName;

        Assert.Equal("{ self: { ... }; }", first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void NonRecursiveAnonymousObjectDisplayRemainsCompleteWhenTypeIsShared()
    {
        var leaf = new ObjectType(
            name: null,
            propertyResolver: () => [new TsProperty("value", PrimitiveType.Number, false, false)]);
        var container = new ObjectType(
            name: null,
            propertyResolver: () =>
            [
                new TsProperty("first", leaf, false, false),
                new TsProperty("second", leaf, false, false),
            ]);

        Assert.Equal(
            "{ first: { value: number; }; second: { value: number; }; }",
            container.DisplayName);
    }

    [Fact]
    public void IndexedClassExpressionDisplayCompletesWithOnlyExistingMismatchDiagnostic()
    {
        const string source = """
            class Base {
              [key: string]: unknown;
              probe = new (class extends Base {
                own = 3;
              })();
            }
            const bad: string = new Base().probe;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal(
            (7, 7, 2322, "Type '{ [key: string]: unknown; probe: { ... }; own: number; }' is not assignable to type 'string'."),
            diagnostic);
    }

    [Fact]
    public void CallableConstructIndexedClassExpressionDisplayCompletesWithOnlyExistingMismatchDiagnostic()
    {
        const string source = """
            interface BaseCall {
              (value: string): number;
              new (value: string): { made: number };
            }
            interface Base extends BaseCall {}
            class Base {
              [key: string]: unknown;
              [key: number]: unknown;
              probe = new (class extends Base {
                own = 3;
                self(): this { return this; }
              })();
            }
            const probe = new Base().probe;
            const bad: string = probe.probe;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal(
            (15, 7, 2322, "Type '{ [key: string]: unknown; [key: number]: unknown; probe: { ... }; own: number; self(): this; }' is not assignable to type 'string'."),
            diagnostic);
    }

    [Fact]
    public void DisplayInputsWithoutDiagnosticUseRemainDiagnosticFree()
    {
        const string indexed = """
            class Base {
              [key: string]: unknown;
              probe = new (class extends Base {
                own = 3;
              })();
            }
            """;
        const string callable = """
            interface BaseCall {
              (value: string): number;
              new (value: string): { made: number };
            }
            interface Base extends BaseCall {}
            class Base {
              [key: string]: unknown;
              [key: number]: unknown;
              probe = new (class extends Base {
                own = 3;
                self(): this { return this; }
              })();
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(indexed, strict: true));
        Assert.Empty(TestCompiler.CompileDiagnostics(callable, strict: true));
    }

    [Fact]
    public void ArrowReturningClassExpressionDoesNotAddCircularityDiagnostic()
    {
        const string valid = """
            class Base {
              [key: string]: unknown;
              probe = () => class extends Base {};
            }
            """;
        const string withMismatch = """
            class Base {
              [key: string]: unknown;
              probe = () => class extends Base {};
            }
            const bad: string = new Base().probe;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(valid, strict: true));

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(withMismatch, strict: true));
        Assert.Equal((5, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains("not assignable to type 'string'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ConditionalAndPropertyAccessWrappersRemainFiniteWithoutInjectedTS7022()
    {
        const string conditional = """
            declare const flag: boolean;
            class Base {
              [key: string]: unknown;
              probe = flag ? new (class extends Base {})() : null;
            }
            const bad: string = new Base().probe;
            """;
        const string propertyAccess = """
            class Base {
              [key: string]: unknown;
              probe = ({ value: new (class extends Base {})() }).value;
            }
            const bad: string = new Base().probe;
            """;

        var conditionalDiagnostic = Assert.Single(
            TestCompiler.CompileDiagnosticsWithPositions(conditional, strict: true));
        Assert.Equal((6, 7, 2322), (conditionalDiagnostic.Line, conditionalDiagnostic.Column, conditionalDiagnostic.Code));
        Assert.Contains("{ ... }", conditionalDiagnostic.Message, StringComparison.Ordinal);
        Assert.True(conditionalDiagnostic.Message.Length < 256);

        var accessDiagnostic = Assert.Single(
            TestCompiler.CompileDiagnosticsWithPositions(propertyAccess, strict: true));
        Assert.Equal((5, 7, 2322), (accessDiagnostic.Line, accessDiagnostic.Column, accessDiagnostic.Code));
        Assert.Contains("{ ... }", accessDiagnostic.Message, StringComparison.Ordinal);
        Assert.True(accessDiagnostic.Message.Length < 256);
    }

    [Fact]
    public void CommaWrapperDoesNotInjectTS7022()
    {
        const string source = """
            class Base {
              [key: string]: unknown;
              probe = (0, new (class extends Base {})());
            }
            const bad: string = new Base().probe;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));
        Assert.Equal((3, 12, 2695), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
    }

    [Fact]
    public void StringLiteralsContainingClassDoNotAlterHeritageDiagnostics()
    {
        const string selfHeritage = """
            class Self<T> extends Self {
              tag = "class";
            }
            """;
        const string defaultedHeritage = """
            class Base<T1, T2 = string> {}
            class Derived extends Base<string, string, string> {
              tag = "class";
            }
            """;

        var selfDiagnostic = Assert.Single(
            TestCompiler.CompileDiagnosticsWithPositions(selfHeritage, strict: true));
        Assert.Equal(
            (1, 7, 2506, "'Self' is referenced directly or indirectly in its own base expression."),
            selfDiagnostic);

        var defaultedDiagnostic = Assert.Single(
            TestCompiler.CompileDiagnosticsWithPositions(defaultedHeritage, strict: true));
        Assert.Equal(
            (2, 23, 2707, "Generic type 'Base<T1, T2>' requires between 1 and 2 type arguments."),
            defaultedDiagnostic);
    }
}
