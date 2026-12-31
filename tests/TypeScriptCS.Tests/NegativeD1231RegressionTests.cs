namespace TypeScriptCS.Tests;

public sealed class NegativeD1231RegressionTests
{
    [Fact]
    public void TemplateLiteralIndexSignatureRejectsMatchingIntersectionProperty()
    {
        const string source = """
            declare const value: { 'data-x': string } & { other: number }
            const bad: { [key: string]: any; [key: `data-${string}`]: number } = value
            void bad
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((2, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Type '{ 'data-x': string; } & { other: number; }' is not assignable to type " +
            "'{ [key: string]: any; [key: `data-${string}`]: number; }'.\n" +
            "  Property ''data-x'' is incompatible with index signature.\n" +
            "    Type 'string' is not assignable to type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void TypeLiteralPropertyViolatingOwnIndexSignatureReportsTs2411()
    {
        const string source = """
            type Target = { required: string; [key: string]: number }
            """;

        var diagnostic = Assert.Single(
            TestCompiler.CompileDiagnosticsWithPositions(source),
            static item => item.Code == 2411);
        Assert.Equal((1, 17), (diagnostic.Line, diagnostic.Column));
        Assert.Equal(
            "Property 'required' of type 'string' is not assignable to 'string' index type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void MergedInterfaceConflictingPropertyReportsTs2717()
    {
        const string source = """
            interface Node {
              kind: string | Node
              x: string
            }
            interface Node {
              x: number
              y: boolean
            }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((6, 3, 2717), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Subsequent property declarations must have the same type.  " +
            "Property 'x' must be of type 'string', but here has type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void MergedInterfaceDifferentGenericDeclarationsWithSameDisplayReportTs2717()
    {
        const string source = """
            namespace A { export interface Box<T> { a: T } }
            namespace B { export interface Box<T> { b: T } }
            interface M { x: A.Box<string> }
            interface M { x: B.Box<string> }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((4, 15, 2717), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Subsequent property declarations must have the same type.  " +
            "Property 'x' must be of type 'Box<string>', but here has type 'Box<string>'.",
            diagnostic.Message);
    }

    [Fact]
    public void MergedInterfaceStructurallyIdenticalGenericDeclarationsRemainCompatible()
    {
        const string source = """
            namespace A { export interface Box<T> { a: T } }
            namespace B { export interface Box<T> { a: T } }
            interface M { x: A.Box<string> }
            interface M { x: B.Box<string> }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void MergedInterfaceHeritageReportsAtCanonicalDeclaration()
    {
        const string source = """
            interface Base { x: number; tag: string }
            interface Node {
              kind: string | Node
              x: string
            }
            interface Node extends Base { y: boolean }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((2, 11, 2430), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Interface 'Node' incorrectly extends interface 'Base'.\n" +
            "  Types of property 'x' are incompatible.\n" +
            "    Type 'string' is not assignable to type 'number'.",
            diagnostic.Message);
    }
}
