namespace TypeScriptCS.Tests;

public sealed class ConditionalTupleRestRecursionRegressionTests
{
    [Fact]
    public void GenericTupleRestConditionalDoesNotReenterValidation()
    {
        // Reduced from type-fest merge-deep.d.ts. Resolving the rest element's default
        // constraint re-entered ResolveTupleType for the same recursive conditional branch.
        const string source = """
            type Tail<T extends unknown[]> = T extends [unknown, ...infer Rest] ? Rest : [];

            type Recurse<T extends unknown[]> = T extends []
                ? []
                : [unknown, ...Recurse<Tail<T>>];

            type Root<T extends unknown[]> = [...Recurse<T>];
            type Result = Root<[1, 2, 3]>;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022"));
    }

    [Fact]
    public void ConditionalTrueBranchNarrowingAcceptsNestedParametersRest()
    {
        // Reduced from type-fest non-nullable-deep.d.ts. The grammar pass must retain the
        // narrowed type-parameter identity while resolving Parameters<T> in a nested alias.
        const string source = """
            type BuiltIns = string | number | boolean | symbol | bigint | undefined | null | Date | RegExp | Error | Function;

            type NonNullableDeep<T> =
                T extends BuiltIns | (new (...arguments_: any[]) => unknown)
                    ? Exclude<T, null | undefined>
                    : T extends Map<infer KeyType, infer ValueType>
                        ? Map<NonNullableDeep<KeyType>, NonNullableDeep<ValueType>>
                        : T extends (...arguments_: any[]) => unknown
                            ? (...arguments_: NonNullableDeep<Parameters<T>>) => NonNullableDeep<ReturnType<T>>
                            : T extends object
                                ? {[P in keyof T]: NonNullableDeep<T[P]>}
                                : unknown;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022"));
    }

    [Fact]
    public void InvalidTupleRestDiagnosticsArePreserved()
    {
        const string source = """
            type Direct = [...number];
            type Generic<T> = [...number];
            type Branch<T> = T extends string ? [] : [...number];
            """;

        Assert.Equal(
            [
                (1, 16, 2574, "A rest element type must be an array type."),
                (2, 20, 2574, "A rest element type must be an array type."),
                (3, 43, 2574, "A rest element type must be an array type."),
            ],
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2022", sortByFile: false));
    }

    [Fact]
    public void NarrowedTrueBranchDoesNotPoisonFalseBranchAliasInstantiation()
    {
        // The narrowed T in the true branch must use a distinct alias-instantiation cache key
        // from the original T in the false branch; otherwise Id<T> returns the narrowed array
        // type and the false-branch rest parameter diagnostic disappears.
        const string source = """
            type Id<T> = T;
            type Test<T> = T extends unknown[]
              ? (...args: Id<T>) => void
              : (...args: Id<T>) => void;
            """;

        Assert.Equal(
            [(4, 6, 2370, "A rest parameter must be of an array type.")],
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2022", sortByFile: false));
    }

    [Fact]
    public void ConstrainedParameterCacheControlRemainsValid()
    {
        const string source = """
            type Id<T> = T;
            type Ok<T extends unknown[]> = T extends unknown[]
              ? (...args: Id<T>) => void
              : (...args: Id<T>) => void;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022"));
    }

    [Fact]
    public void ConditionalBranchDiagnosticsDoNotLeakIntoOrdinaryAliasInstantiation()
    {
        // A speculative true-branch alias instantiation skips source rest revalidation, but
        // that context must be released before the ordinary N.Bad instantiation below.
        const string source = """
            type Id<T> = T;

            declare namespace N {
                type Bad = [...number];
            }

            type Conditional<T> = T extends unknown[]
              ? (...args: Id<T>) => void
              : (...args: Id<T>) => void;

            type Use = N.Bad;
            """;

        Assert.Equal(
            [
                (4, 17, 2574, "A rest element type must be an array type."),
                (9, 6, 2370, "A rest parameter must be of an array type."),
            ],
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2022", sortByFile: false));
    }
}
