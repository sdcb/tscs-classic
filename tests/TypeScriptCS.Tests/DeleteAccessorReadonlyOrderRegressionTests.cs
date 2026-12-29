using TypeScriptCS.Compilation;

namespace TypeScriptCS.Tests;

public sealed class DeleteAccessorReadonlyOrderRegressionTests
{
    private const string DeleteMustBeOptional = "The operand of a 'delete' operator must be optional.";
    private const string DeleteCannotBePrivate = "The operand of a 'delete' operator cannot be a private identifier.";
    private const string DeleteCannotBeReadonly = "The operand of a 'delete' operator cannot be a read-only property.";

    [Fact]
    public void InterfaceAndTypeLiteralAccessorOrderPreservesWritableReadonlyFlag()
    {
        const string source = """
            interface SetterFirst {
                set x(v: number);
                get x(): number;
            }
            interface GetterFirst {
                get y(): number;
                set y(v: number);
            }
            interface GetterOnly {
                get z(): number;
            }
            interface SetterOnly {
                set w(v: number);
            }
            interface CallableAccessor {
                set callback(v: () => number);
                get callback(): () => number;
            }
            type SetterFirstLiteral = {
                set a(v: number);
                get a(): number;
            };
            type GetterFirstLiteral = {
                get b(): number;
                set b(v: number);
            };

            declare const setterFirst: SetterFirst;
            declare const getterFirst: GetterFirst;
            declare const getterOnly: GetterOnly;
            declare const setterOnly: SetterOnly;
            declare const callableAccessor: CallableAccessor;
            declare const setterFirstLiteral: SetterFirstLiteral;
            declare const getterFirstLiteral: GetterFirstLiteral;

            delete setterFirst.x;
            delete getterFirst.y;
            delete getterOnly.z;
            delete setterOnly.w;
            delete callableAccessor.callback;
            delete setterFirstLiteral.a;
            delete getterFirstLiteral.b;
            """;

        Assert.Equal(
            new[]
            {
                (36, 8, 2790, DeleteMustBeOptional),
                (37, 8, 2790, DeleteMustBeOptional),
                (38, 8, 2704, DeleteCannotBeReadonly),
                (39, 8, 2790, DeleteMustBeOptional),
                (40, 8, 2790, DeleteMustBeOptional),
                (41, 8, 2790, DeleteMustBeOptional),
                (42, 8, 2790, DeleteMustBeOptional),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6"));

        Assert.Equal(
            new[]
            {
                (38, 8, 2704, DeleteCannotBeReadonly),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6", strict: false));
    }

    [Fact]
    public void GenericAccessorDeleteUsesMergedSetterFlags()
    {
        const string source = """
            interface GenericSetterFirst<T extends number> {
                set value(v: T);
                get value(): T;
            }
            interface GenericGetterFirst<T extends number> {
                get value(): T;
                set value(v: T);
            }
            interface GenericGetterOnly<T extends number> {
                get value(): T;
            }
            declare const directSetterFirst: GenericSetterFirst<number>;
            declare const directGetterFirst: GenericGetterFirst<number>;
            declare const directGetterOnly: GenericGetterOnly<number>;

            delete directSetterFirst.value;
            delete directGetterFirst.value;
            delete directGetterOnly.value;

            function viaSetterFirstConstraint<T extends GenericSetterFirst<number>>(value: T) {
                delete value.value;
            }
            function viaGetterFirstConstraint<T extends GenericGetterFirst<number>>(value: T) {
                delete value.value;
            }
            function viaGetterOnlyConstraint<T extends GenericGetterOnly<number>>(value: T) {
                delete value.value;
            }
            """;

        Assert.Equal(
            new[]
            {
                (16, 8, 2790, DeleteMustBeOptional),
                (17, 8, 2790, DeleteMustBeOptional),
                (18, 8, 2704, DeleteCannotBeReadonly),
                (21, 12, 2790, DeleteMustBeOptional),
                (24, 12, 2790, DeleteMustBeOptional),
                (27, 12, 2704, DeleteCannotBeReadonly),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6"));
    }

    [Fact]
    public void PrivateAccessorDeleteMatchesMergedSetterFlagContract()
    {
        const string source = """
            class PrivateAccessors {
                set #setterFirst(v: number) {}
                get #setterFirst(): number { return 1; }
                get #getterFirst(): number { return 1; }
                set #getterFirst(v: number) {}
                get #getterOnly(): number { return 1; }

                deleteValues() {
                    delete this.#setterFirst;
                    delete this.#getterFirst;
                    delete this.#getterOnly;
                }
            }
            """;

        Assert.Equal(
            new[]
            {
                (9, 16, 2790, DeleteMustBeOptional),
                (9, 16, 18011, DeleteCannotBePrivate),
                (10, 16, 2790, DeleteMustBeOptional),
                (10, 16, 18011, DeleteCannotBePrivate),
                (11, 16, 2704, DeleteCannotBeReadonly),
                (11, 16, 18011, DeleteCannotBePrivate),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6"));
    }

    [Fact]
    public void MergedAccessorFlagsPropagateThroughMappedUnionAndIntersectionTypes()
    {
        const string source = """
            interface GenericSetterFirst<T extends number> {
                set value(v: T);
                get value(): T;
            }
            interface GenericGetterFirst<T extends number> {
                get value(): T;
                set value(v: T);
            }
            interface ReadonlyAccessor {
                get value(): number;
            }
            type ReadonlyMapped = Readonly<{ value: number }>;
            type MutableMapped = { -readonly [K in "value"]: number };
            type OptionalMapped = Partial<{ value: number }>;
            declare const readonlyMapped: ReadonlyMapped;
            declare const mutableMapped: MutableMapped;
            declare const optionalMapped: OptionalMapped;
            delete readonlyMapped.value;
            delete mutableMapped.value;
            delete optionalMapped.value;

            type WritableIntersection = GenericSetterFirst<number> & GenericGetterFirst<number>;
            type ReadonlyIntersection = ReadonlyMapped & ReadonlyAccessor;
            type WritabilityIntersection = ReadonlyMapped & GenericSetterFirst<number>;
            declare const writableIntersection: WritableIntersection;
            declare const readonlyIntersection: ReadonlyIntersection;
            declare const writabilityIntersection: WritabilityIntersection;
            delete writableIntersection.value;
            delete readonlyIntersection.value;
            delete writabilityIntersection.value;

            type WritableUnion = GenericSetterFirst<number> | GenericGetterFirst<number>;
            type ReadonlyUnion = ReadonlyMapped | ReadonlyAccessor;
            type MixedUnion = ReadonlyMapped | GenericSetterFirst<number>;
            declare const writableUnion: WritableUnion;
            declare const readonlyUnion: ReadonlyUnion;
            declare const mixedUnion: MixedUnion;
            delete writableUnion.value;
            delete readonlyUnion.value;
            delete mixedUnion.value;
            """;

        Assert.Equal(
            new[]
            {
                (18, 8, 2704, DeleteCannotBeReadonly),
                (19, 8, 2790, DeleteMustBeOptional),
                (28, 8, 2790, DeleteMustBeOptional),
                (29, 8, 2704, DeleteCannotBeReadonly),
                (30, 8, 2790, DeleteMustBeOptional),
                (38, 8, 2790, DeleteMustBeOptional),
                (39, 8, 2704, DeleteCannotBeReadonly),
                (40, 8, 2704, DeleteCannotBeReadonly),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6"));
    }

    [Fact]
    public void ObjectLiteralAccessorPairsAndSetterOnlyPropertiesUseMergedFlags()
    {
        const string source = """
            const setterFirst = {
                set x(v: number) {},
                get x(): number { return 1; },
            };
            delete setterFirst.x;

            const getterFirst = {
                get y(): number { return 1; },
                set y(v: number) {},
            };
            delete getterFirst.y;

            const getterOnly = {
                get z(): number { return 1; },
            };
            delete getterOnly.z;

            const setterOnly = {
                set w(v: number) {},
            };
            delete setterOnly.w;
            """;

        var strictDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6");
        Assert.Equal(
            new[]
            {
                (5, 8, 2790, DeleteMustBeOptional),
                (11, 8, 2790, DeleteMustBeOptional),
                (16, 8, 2704, DeleteCannotBeReadonly),
                (21, 8, 2790, DeleteMustBeOptional),
            },
            strictDiagnostics);

        Assert.Equal(
            strictDiagnostics,
            TestCompiler.CompileDiagnosticsWithPositions(
                source,
                target: "es6",
                exactOptionalPropertyTypes: true));

        Assert.Equal(
            new[]
            {
                (16, 8, 2704, DeleteCannotBeReadonly),
            },
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6", strict: false));
    }

    [Fact]
    public void SetterOnlyMissingParameterTypeReportsOnceBeforeProjectDeduplication()
    {
        const string source = """
            const obj = {
              set x(value: MissingType) {}
            };
            """;

        var path = Path.Combine(Path.GetTempPath(), $"typescriptcs-delete4-setter-{Guid.NewGuid():N}.ts");
        try
        {
            File.WriteAllText(path, source);
            var rawDiagnostic = Assert.Single(Compiler.CompileFile(path).Diagnostics.Diagnostics);
            Assert.Equal(2304, rawDiagnostic.Code);
            Assert.Equal(11, rawDiagnostic.Span.Length);
            Assert.Equal("Cannot find name 'MissingType'.", rawDiagnostic.Message);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        var projectDiagnostic = Assert.Single(
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6"));
        Assert.Equal((2, 16, 2304, "Cannot find name 'MissingType'."), projectDiagnostic);
    }
}
