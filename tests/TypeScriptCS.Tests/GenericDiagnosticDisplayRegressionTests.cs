namespace TypeScriptCS.Tests;

public sealed class GenericDiagnosticDisplayRegressionTests
{
    [Fact]
    public void GenericMemberAccessKeepsDeclaredClassTypeParameters()
    {
        const string source = """
            class Box<T> {
                constructor(private secret: T, protected guarded: T) {}
            }
            declare const box: Box<string>;
            box.secret;
            box.guarded;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            noErrorTruncation: true,
            sortByFile: false);

        Assert.Equal(
            [
                (5, 5, 2341, "Property 'secret' is private and only accessible within class 'Box<T>'."),
                (6, 5, 2445, "Property 'guarded' is protected and only accessible within class 'Box<T>' and its subclasses."),
            ],
            diagnostics);
    }

    [Fact]
    public void NonGenericMemberAccessKeepsShortClassName()
    {
        const string source = """
            class Plain {
                constructor(private secret: string) {}
            }
            declare const plain: Plain;
            plain.secret;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            noErrorTruncation: true));

        Assert.Equal(
            (5, 7, 2341, "Property 'secret' is private and only accessible within class 'Plain'."),
            diagnostic);
    }

    [Fact]
    public void TypeQueryInstantiationDisplaysAnonymousConstructorObject()
    {
        const string source = """
            declare class Box<T> { x: T; }
            type BA<T> = typeof Box<T>;
            declare const box: BA<number>;
            box as BA<string>;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            noErrorTruncation: true,
            sortByFile: false));

        Assert.Equal(
            (
                4,
                1,
                2352,
                "Conversion of type '{ new (): Box<number>; prototype: Box<any>; }' to type " +
                "'{ new (): Box<string>; prototype: Box<any>; }' may be a mistake because neither type " +
                "sufficiently overlaps with the other. If this was intentional, convert the expression to 'unknown' first.\n" +
                "  Type 'Box<number>' is not comparable to type 'Box<string>'.\n" +
                "    Type 'number' is not comparable to type 'string'."
            ),
            diagnostic);
    }

    [Fact]
    public void GenericIntersectionAssertionPreservesAliasAndNestedComparableChain()
    {
        const string source = """
            declare class Class<T> { x: T; }
            declare function fn<T>(): T;
            type ClassAlias<T> = typeof Class<T>;
            type FnAlias<T> = typeof fn<T>;
            type Wat<T> = ClassAlias<T> & FnAlias<T>;
            declare const wat: Wat<number>;
            wat as Wat<string>;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            noErrorTruncation: true,
            sortByFile: false));

        Assert.Equal(
            (
                7,
                1,
                2352,
                "Conversion of type 'Wat<number>' to type 'Wat<string>' may be a mistake because neither type " +
                "sufficiently overlaps with the other. If this was intentional, convert the expression to 'unknown' first.\n" +
                "  Type 'Wat<number>' is not comparable to type " +
                "'{ new (): Class<string>; prototype: Class<any>; }'.\n" +
                "    Type 'Class<number>' is not comparable to type 'Class<string>'.\n" +
                "      Type 'number' is not comparable to type 'string'."
            ),
            diagnostic);
    }

    [Fact]
    public void MatchingGenericAliasAssertionsRemainValid()
    {
        const string source = """
            declare class Class<T> { x: T; }
            declare function fn<T>(): T;
            type ClassAlias<T> = typeof Class<T>;
            type FnAlias<T> = typeof fn<T>;
            type Wat<T> = ClassAlias<T> & FnAlias<T>;
            declare const wat: Wat<number>;
            wat as Wat<number>;
            type BA<T> = typeof Class<T>;
            declare const box: BA<number>;
            box as BA<number>;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(
            source,
            target: "es2015",
            noErrorTruncation: true,
            sortByFile: false));
    }

    [Fact]
    public void RecursiveAliasDisplayTerminatesAndPreservesNamedReference()
    {
        const string source = """
            type Direct = { next?: Direct; value: string };
            declare const direct: Direct;
            direct as { next?: Direct; value: number };
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            noErrorTruncation: true,
            sortByFile: false));

        Assert.Equal(
            (
                3,
                1,
                2352,
                "Conversion of type 'Direct' to type '{ next?: Direct | undefined; value: number; }' may be " +
                "a mistake because neither type sufficiently overlaps with the other. If this was intentional, " +
                "convert the expression to 'unknown' first.\n" +
                "  Types of property 'value' are incompatible.\n" +
                "    Type 'string' is not comparable to type 'number'."
            ),
            diagnostic);
    }

    [Fact]
    public void GenericConstructorReadonlyWriteControlStaysValidAndExternalWriteStillFails()
    {
        const string valid = """
            class Box<T> {
              readonly value: T;
              constructor(value: T) {
                this.value = value;
              }
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(valid, target: "es2022"));

        const string negative = """
            class Box<T> {
              readonly value: T;
              constructor(value: T) {
                this.value = value;
              }
            }
            declare const box: Box<number>;
            box.value = 1;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithLineCode(
            negative,
            target: "es2022"));
        Assert.Equal(
            (8, 2540, "Cannot assign to 'value' because it is a read-only property."),
            diagnostic);
    }
}
