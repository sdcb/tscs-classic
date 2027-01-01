namespace TypeScriptCS.Tests;

public sealed class RouterSelfConstraintProtectedAccessRegressionTests
{
    [Fact]
    public void SelfConstrainedRouterInstantiationAcceptsMatchingGenericArgument()
    {
        const string source = """
            interface Router<T> {
              match(method: string, path: string): T
            }

            function match<R extends Router<T>, T>(this: R, method: string, path: string): T {
              return this.match(method, path)
            }

            class Prepared<T> implements Router<T> {
              match: typeof match<Router<T>, T> = match
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void SelfConstrainedRouterInstantiationStillRejectsMismatchedArgument()
    {
        const string source = """
            interface Router<T> {
              match(method: string, path: string): T
            }

            function match<R extends Router<T>, T>(this: R, method: string, path: string): T {
              return this.match(method, path)
            }

            type Wrong = typeof match<Router<string>, number>
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((9, 27, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Type 'Router<string>' does not satisfy the constraint 'Router<number>'.\n" +
            "  Type 'string' is not assignable to type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void ProtectedBaseMemberIsAccessibleFromGenericClassExpressionSubclass()
    {
        const string source = """
            class Base<T> {
              protected read(): T {
                return null!
              }
            }

            const Derived = class<T> extends Base<T> {
              readTwice(): [T, T] {
                return [this.read(), super.read()]
              }
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ClassExpressionHeritageResolvesCapturedOuterTypeParameter()
    {
        const string source = """
            class Container<T> {
              value!: T
            }

            function create<Outer>() {
              return class Inner<InnerType> extends Container<Outer> {
                inner!: InnerType
              }
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ProtectedBaseMemberRejectsBaseReceiverAndOutsideAccess()
    {
        const string source = """
            class Base<T> {
              protected read(): T {
                return null!
              }
            }

            const Derived = class Named<T> extends Base<T> {
              readFromBase(other: Base<T>): T {
                return other.read()
              }
            }

            function outside<T>(base: Base<T>): T {
              return base.read()
            }

            new Base<number>().read()
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal(
            [(9, 18, 2446), (14, 15, 2445), (17, 20, 2445)],
            diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.Equal(
            "Property 'read' is protected and only accessible through an instance of class 'Named<T>'. This is an instance of class 'Base<T>'.",
            diagnostics[0].Message);
        Assert.Equal(
            "Property 'read' is protected and only accessible within class 'Base<T>' and its subclasses.",
            diagnostics[1].Message);
        Assert.Equal(diagnostics[1].Message, diagnostics[2].Message);
    }

    [Fact]
    public void ProtectedBaseMemberRejectsUnrelatedClassExpressionReceiver()
    {
        const string source = """
            class Base {
              protected p = 1
            }
            const Other = class Other extends Base {}
            const x = new Other()
            const Derived = class Derived extends Base {
              f() {
                return x.p
              }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((8, 14, 2446), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Property 'p' is protected and only accessible through an instance of class 'Derived'. This is an instance of class 'Other'.",
            diagnostic.Message);
    }

    [Fact]
    public void ProtectedBaseMemberRejectsUnrelatedGenericClassExpressionReceiver()
    {
        const string source = """
            class Base<T> {
              protected p!: T
            }
            const Other = class<T> extends Base<T> {}
            const x = new Other<string>()
            const Derived = class<T> extends Base<T> {
              f() {
                return x.p
              }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((8, 14, 2446), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Property 'p' is protected and only accessible through an instance of class 'Derived<T>'. This is an instance of class 'Other<string>'.",
            diagnostic.Message);
    }
}
