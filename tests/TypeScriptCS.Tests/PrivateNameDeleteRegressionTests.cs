namespace TypeScriptCS.Tests;

public sealed class PrivateNameDeleteRegressionTests
{
    private const string DeleteMustBeOptional = "The operand of a 'delete' operator must be optional.";
    private const string DeleteCannotBePrivate = "The operand of a 'delete' operator cannot be a private identifier.";
    private const string DeleteCannotBeReadonly = "The operand of a 'delete' operator cannot be a read-only property.";

    [Fact]
    public void PrivateNameDeleteMatchesPinnedOracleDiagnostics()
    {
        const string source = """
            class A {
                #v = 1;
                constructor() {
                    delete this.#v;
                }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6");

        Assert.Equal(
            new[]
            {
                (4, 16, 2790, DeleteMustBeOptional),
                (4, 16, 18011, DeleteCannotBePrivate),
            },
            diagnostics);
    }

    [Fact]
    public void PrivateNameDeleteHonorsOptionalityReadonlyMethodsAndParentheses()
    {
        const string source = """
            class PrivateFields {
                #plain = 1;
                #optional?: number;
                #maybe: number | undefined;
                #anyValue: any;
                readonly #readonlyValue = 1;
                #method() {}
                constructor() {
                    delete this.#plain;
                    delete this.#optional;
                    delete this.#maybe;
                    delete this.#anyValue;
                    delete this.#readonlyValue;
                    delete this.#method;
                    delete (this.#plain);
                }
            }
            """;

        var strictDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6");
        Assert.Equal(
            new[]
            {
                (9, 16, 2790, DeleteMustBeOptional),
                (9, 16, 18011, DeleteCannotBePrivate),
                (10, 16, 18011, DeleteCannotBePrivate),
                (11, 16, 18011, DeleteCannotBePrivate),
                (12, 16, 18011, DeleteCannotBePrivate),
                (13, 16, 2704, DeleteCannotBeReadonly),
                (13, 16, 18011, DeleteCannotBePrivate),
                (14, 16, 2790, DeleteMustBeOptional),
                (14, 16, 18011, DeleteCannotBePrivate),
                (15, 17, 2790, DeleteMustBeOptional),
                (15, 17, 18011, DeleteCannotBePrivate),
            },
            strictDiagnostics);

        var exactDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es6",
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            new[]
            {
                (9, 16, 2790, DeleteMustBeOptional),
                (9, 16, 18011, DeleteCannotBePrivate),
                (10, 16, 18011, DeleteCannotBePrivate),
                (11, 16, 2790, DeleteMustBeOptional),
                (11, 16, 18011, DeleteCannotBePrivate),
                (12, 16, 18011, DeleteCannotBePrivate),
                (13, 16, 2704, DeleteCannotBeReadonly),
                (13, 16, 18011, DeleteCannotBePrivate),
                (14, 16, 2790, DeleteMustBeOptional),
                (14, 16, 18011, DeleteCannotBePrivate),
                (15, 17, 2790, DeleteMustBeOptional),
                (15, 17, 18011, DeleteCannotBePrivate),
            },
            exactDiagnostics);

        var nonStrictDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es6",
            strict: false);
        Assert.Equal(
            new[]
            {
                (9, 16, 18011, DeleteCannotBePrivate),
                (10, 16, 18011, DeleteCannotBePrivate),
                (11, 16, 18011, DeleteCannotBePrivate),
                (12, 16, 18011, DeleteCannotBePrivate),
                (13, 16, 2704, DeleteCannotBeReadonly),
                (13, 16, 18011, DeleteCannotBePrivate),
                (14, 16, 18011, DeleteCannotBePrivate),
                (15, 17, 18011, DeleteCannotBePrivate),
            },
            nonStrictDiagnostics);
    }

    [Fact]
    public void OrdinaryPropertyDeletePreservesOptionalityReadonlyClassAndGenericContract()
    {
        const string source = """
            interface Props {
                optional?: number;
                required: number;
                undefinedValue: number | undefined;
                anyValue: any;
                readonly readonlyValue: number;
            }
            declare const props: Props;

            delete props.optional;
            delete props.required;
            delete props.undefinedValue;
            delete props.anyValue;
            delete props.readonlyValue;

            class Container {
                required = 1;
                optional?: number;
                constructor() {
                    delete this.required;
                    delete this.optional;
                }
            }
            function generic<T extends { required: number }>(value: T) {
                delete value.required;
            }
            """;

        var strictDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6");
        Assert.Equal(
            new[]
            {
                (11, 8, 2790, DeleteMustBeOptional),
                (14, 8, 2704, DeleteCannotBeReadonly),
                (20, 16, 2790, DeleteMustBeOptional),
                (25, 12, 2790, DeleteMustBeOptional),
            },
            strictDiagnostics);

        var exactDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es6",
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            new[]
            {
                (11, 8, 2790, DeleteMustBeOptional),
                (12, 8, 2790, DeleteMustBeOptional),
                (14, 8, 2704, DeleteCannotBeReadonly),
                (20, 16, 2790, DeleteMustBeOptional),
                (25, 12, 2790, DeleteMustBeOptional),
            },
            exactDiagnostics);

        var nonStrictDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es6",
            strict: false);
        Assert.Equal(
            new[]
            {
                (14, 8, 2704, DeleteCannotBeReadonly),
            },
            nonStrictDiagnostics);
    }

    [Fact]
    public void PrivateNameDeleteEnforcesInheritedClassAndReceiverOwnership()
    {
        const string source = """
            class Base {
                #v = 1;
                allowed() {
                    delete this.#v;
                }
                sameClass(other: Base) {
                    delete other.#v;
                }
            }

            class Derived extends Base {
                inheritedThis() {
                    delete this.#v;
                }
            }

            const base = new Base();
            delete base.#v;

            function outsideReceivers(unknownReceiver: unknown, anyReceiver: any) {
                delete unknownReceiver.#v;
                delete anyReceiver.#v;
            }
            """;

        Assert.Equal(
            new[]
            {
                (4, 16, 2790, DeleteMustBeOptional),
                (4, 16, 18011, DeleteCannotBePrivate),
                (7, 16, 2790, DeleteMustBeOptional),
                (7, 16, 18011, DeleteCannotBePrivate),
                (13, 16, 18011, DeleteCannotBePrivate),
                (13, 21, 18013, InaccessiblePrivate),
                (18, 8, 18011, DeleteCannotBePrivate),
                (18, 13, 18013, InaccessiblePrivate),
                (21, 12, 18011, DeleteCannotBePrivate),
                (21, 12, 18046, UnknownReceiver),
                (21, 28, 18016, PrivateOutsideClass),
                (22, 12, 18011, DeleteCannotBePrivate),
                (22, 24, 18016, PrivateOutsideClass),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6"));

        const string nonStrictSource = """
            class Base {
                #v = 1;
                allowed() {
                    delete this.#v;
                }
                sameClass(other: Base) {
                    delete other.#v;
                }
            }

            class Derived extends Base {
                inheritedThis() {
                    delete this.#v;
                }
            }

            const base = new Base();
            delete base.#v;
            """;

        Assert.Equal(
            new[]
            {
                (4, 16, 18011, DeleteCannotBePrivate),
                (7, 16, 18011, DeleteCannotBePrivate),
                (13, 16, 18011, DeleteCannotBePrivate),
                (13, 21, 18013, InaccessiblePrivate),
                (18, 8, 18011, DeleteCannotBePrivate),
                (18, 13, 18013, InaccessiblePrivate),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source: nonStrictSource, target: "es6", strict: false));
    }

    [Fact]
    public void ElementAccessDeleteChecksResolvedOptionalityAndReadonlyMetadata()
    {
        const string source = """
            class Box {
                "#v" = 1;
                optional?: number;
                maybe: number | undefined;
                readonly readonlyField = 1;
                numberField = 1;
                remove() {
                    delete this["#v"];
                    delete this["optional"];
                    delete this["maybe"];
                    delete this["readonlyField"];
                    delete this["numberField"];
                }
            }

            interface Shape {
                required: number;
                optional?: number;
                maybe: number | undefined;
                readonly locked: number;
            }
            declare const shape: Shape;
            delete shape["required"];
            delete shape["optional"];
            delete shape["maybe"];
            delete shape["locked"];
            """;

        Assert.Equal(
            new[]
            {
                (8, 16, 2790, DeleteMustBeOptional),
                (11, 16, 2704, DeleteCannotBeReadonly),
                (12, 16, 2790, DeleteMustBeOptional),
                (23, 8, 2790, DeleteMustBeOptional),
                (26, 8, 2704, DeleteCannotBeReadonly),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6"));

        Assert.Equal(
            new[]
            {
                (8, 16, 2790, DeleteMustBeOptional),
                (10, 16, 2790, DeleteMustBeOptional),
                (11, 16, 2704, DeleteCannotBeReadonly),
                (12, 16, 2790, DeleteMustBeOptional),
                (23, 8, 2790, DeleteMustBeOptional),
                (25, 8, 2790, DeleteMustBeOptional),
                (26, 8, 2704, DeleteCannotBeReadonly),
            },
            TestCompiler.CompileDiagnosticsWithPositions(
                source,
                target: "es6",
                exactOptionalPropertyTypes: true));

        Assert.Equal(
            new[]
            {
                (11, 16, 2704, DeleteCannotBeReadonly),
                (26, 8, 2704, DeleteCannotBeReadonly),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6", strict: false));
    }

    [Fact]
    public void ElementAccessDeleteChecksReadonlyIndexesConstantsAndParentheses()
    {
        const string source = """
            interface Shape {
                required: number;
                optional?: number;
                readonly locked: number;
            }
            declare const shape: Shape;

            const literalKey = "required" as const;
            delete shape[literalKey];
            delete (shape["required"]);

            interface Indexed {
                readonly [key: string]: number;
            }
            declare const indexed: Indexed;
            delete indexed["value"];
            delete indexed.value;

            class Box {
                "#v" = 1;
                remove() {
                    delete (this["#v"]);
                }
            }
            """;

        Assert.Equal(
            new[]
            {
                (9, 8, 2790, DeleteMustBeOptional),
                (10, 9, 2790, DeleteMustBeOptional),
                (16, 8, 2542, ReadonlyIndex),
                (17, 8, 2542, ReadonlyIndex),
                (22, 17, 2790, DeleteMustBeOptional),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6"));
    }

    [Fact]
    public void PrivateNameDeleteSkipsReadonlyIndexLookupAndReportsMissingProperty()
    {
        const string source = """
            interface Indexed {
              readonly [key: string]: number;
            }
            declare const x: Indexed;
            delete x.#p;
            """;

        Assert.Equal(
            new[]
            {
                (5, 8, 18011, DeleteCannotBePrivate),
                (5, 10, 2339, "Property '#p' does not exist on type 'Indexed'."),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6"));
    }

    private const string InaccessiblePrivate =
        "Property '#v' is not accessible outside class 'Base' because it has a private identifier.";
    private const string UnknownReceiver = "'unknownReceiver' is of type 'unknown'.";
    private const string PrivateOutsideClass = "Private identifiers are not allowed outside class bodies.";
    private const string ReadonlyIndex = "Index signature in type 'Indexed' only permits reading.";
}
