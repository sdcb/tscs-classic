namespace TypeScriptCS.Tests;

public sealed class TypeParameterRelationFailureChainTests
{
    [Fact]
    public void PreservesTypeParameterConstraintChainsAcrossOrientationsAndShadowing()
    {
        const string source = """
            class Base { foo!: string; }
            class Mid extends Base { mid!: string; }
            class Leaf extends Mid { leaf!: string; }

            export function relationDirections<A extends Mid, B extends A, U extends Base>(b: B, u: U) {
                const forward: U = b;
                const reverse: B = u;
                return [forward, reverse];
            }

            export function shadowedConstraintChain<A extends Leaf, B extends A>(x: B) {
                function inner<A extends Mid>(y: A) {
                    const forward: A = x;
                    return [forward, y];
                }
                return inner;
            }

            export function shadowedConstrained<T extends Mid>(x: T) {
                function inner<T extends Base>(y: T) {
                    const forward: T = x;
                    return [forward, y];
                }
                return inner;
            }

            export function sameIdentity<T>(x: T): T {
                const y: T = x;
                return y;
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            strict: true,
            noErrorTruncation: true,
            sortByFile: false);

        Assert.Equal(
            [
                (
                    6,
                    11,
                    2322,
                    "Type 'B' is not assignable to type 'U'.\n" +
                    "  'B' is assignable to the constraint of type 'U', but 'U' could be instantiated with a different subtype of constraint 'Base'."),
                (
                    7,
                    11,
                    2322,
                    "Type 'U' is not assignable to type 'B'.\n" +
                    "  'B' could be instantiated with an arbitrary type which could be unrelated to 'U'."),
                (
                    13,
                    15,
                    2322,
                    "Type 'B' is not assignable to type 'A'.\n" +
                    "  'B' is assignable to the constraint of type 'A', but 'A' could be instantiated with a different subtype of constraint 'Mid'."),
                (
                    21,
                    15,
                    2719,
                    "Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "  'T' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'Base'."),
            ],
            diagnostics);
    }

    [Fact]
    public void MatchesCallSignatureAssignabilityInInheritance6OracleDiagnostics()
    {
        const string source = """
            // checking subtype relations for function types as it relates to contextual signature instantiation
            // same as subtypingWithCallSignatures4 but using class type parameters instead of generic signatures
            // all are errors

            class Base { foo: string; }
            class Derived extends Base { bar: string; }
            class Derived2 extends Derived { baz: string; }
            class OtherDerived extends Base { bing: string; }

            interface A { // T
                // M's
                a: <T>(x: T) => T[];
                a2: <T>(x: T) => string[];
                a3: <T>(x: T) => void;
                a4: <T,U>(x: T, y: U) => string;
                a5: <T,U>(x: (arg: T) => U) => T;
                a6: <T extends Base>(x: (arg: T) => Derived) => T;
                a11: <T>(x: { foo: T }, y: { foo: T; bar: T }) => Base;
                a15: <T>(x: { a: T; b: T }) => T[];
                a16: <T extends Base>(x: { a: T; b: T }) => T[];
            }

            // S's
            interface I<T> extends A {
                a: (x: T) => T[];
            }

            interface I2<T> extends A {
                a2: (x: T) => string[];
            }

            interface I3<T> extends A {
                a3: (x: T) => T;
            }

            interface I4<T> extends A {
                a4: <U>(x: T, y: U) => string;
            }

            interface I5<T> extends A {
                a5: <U>(x: (arg: T) => U) => T;
            }

            interface I7<T> extends A {
                a11: <U>(x: { foo: T }, y: { foo: U; bar: U }) => Base;
            }

            interface I9<T> extends A {
                a16: (x: { a: T; b: T }) => T[];
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            strict: true,
            noErrorTruncation: true,
            sortByFile: false);

        Assert.Equal(
            [
                (5, 14, 2564, "Property 'foo' has no initializer and is not definitely assigned in the constructor."),
                (6, 30, 2564, "Property 'bar' has no initializer and is not definitely assigned in the constructor."),
                (7, 34, 2564, "Property 'baz' has no initializer and is not definitely assigned in the constructor."),
                (8, 35, 2564, "Property 'bing' has no initializer and is not definitely assigned in the constructor."),
                (
                    24,
                    11,
                    2430,
                    "Interface 'I<T>' incorrectly extends interface 'A'.\n" +
                    "  Types of property 'a' are incompatible.\n" +
                    "    Type '(x: T) => T[]' is not assignable to type '<T>(x: T) => T[]'.\n" +
                    "      Types of parameters 'x' and 'x' are incompatible.\n" +
                    "        Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "          'T' could be instantiated with an arbitrary type which could be unrelated to 'T'."),
                (
                    28,
                    11,
                    2430,
                    "Interface 'I2<T>' incorrectly extends interface 'A'.\n" +
                    "  Types of property 'a2' are incompatible.\n" +
                    "    Type '(x: T) => string[]' is not assignable to type '<T>(x: T) => string[]'.\n" +
                    "      Types of parameters 'x' and 'x' are incompatible.\n" +
                    "        Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "          'T' could be instantiated with an arbitrary type which could be unrelated to 'T'."),
                (
                    32,
                    11,
                    2430,
                    "Interface 'I3<T>' incorrectly extends interface 'A'.\n" +
                    "  Types of property 'a3' are incompatible.\n" +
                    "    Type '(x: T) => T' is not assignable to type '<T>(x: T) => void'.\n" +
                    "      Types of parameters 'x' and 'x' are incompatible.\n" +
                    "        Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "          'T' could be instantiated with an arbitrary type which could be unrelated to 'T'."),
                (
                    36,
                    11,
                    2430,
                    "Interface 'I4<T>' incorrectly extends interface 'A'.\n" +
                    "  Types of property 'a4' are incompatible.\n" +
                    "    Type '<U>(x: T, y: U) => string' is not assignable to type '<T, U>(x: T, y: U) => string'.\n" +
                    "      Types of parameters 'x' and 'x' are incompatible.\n" +
                    "        Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "          'T' could be instantiated with an arbitrary type which could be unrelated to 'T'."),
                (
                    40,
                    11,
                    2430,
                    "Interface 'I5<T>' incorrectly extends interface 'A'.\n" +
                    "  Types of property 'a5' are incompatible.\n" +
                    "    Type '<U>(x: (arg: T) => U) => T' is not assignable to type '<T, U>(x: (arg: T) => U) => T'.\n" +
                    "      Types of parameters 'x' and 'x' are incompatible.\n" +
                    "        Types of parameters 'arg' and 'arg' are incompatible.\n" +
                    "          Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "            'T' could be instantiated with an arbitrary type which could be unrelated to 'T'."),
                (
                    44,
                    11,
                    2430,
                    "Interface 'I7<T>' incorrectly extends interface 'A'.\n" +
                    "  Types of property 'a11' are incompatible.\n" +
                    "    Type '<U>(x: { foo: T; }, y: { foo: U; bar: U; }) => Base' is not assignable to type '<T>(x: { foo: T; }, y: { foo: T; bar: T; }) => Base'.\n" +
                    "      Types of parameters 'x' and 'x' are incompatible.\n" +
                    "        Type '{ foo: T; }' is not assignable to type '{ foo: T; }'. Two different types with this name exist, but they are unrelated.\n" +
                    "          Types of property 'foo' are incompatible.\n" +
                    "            Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "              'T' could be instantiated with an arbitrary type which could be unrelated to 'T'."),
                (
                    48,
                    11,
                    2430,
                    "Interface 'I9<T>' incorrectly extends interface 'A'.\n" +
                    "  Types of property 'a16' are incompatible.\n" +
                    "    Type '(x: { a: T; b: T; }) => T[]' is not assignable to type '<T extends Base>(x: { a: T; b: T; }) => T[]'.\n" +
                    "      Types of parameters 'x' and 'x' are incompatible.\n" +
                    "        Type '{ a: T; b: T; }' is not assignable to type '{ a: T; b: T; }'. Two different types with this name exist, but they are unrelated.\n" +
                    "          Types of property 'a' are incompatible.\n" +
                    "            Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "              'T' could be instantiated with an arbitrary type which could be unrelated to 'T'."),
            ],
            diagnostics);
    }

    [Fact]
    public void ReportsTs2719WhenNamedTypesAreAssignedToUnrelatedTargetTypeParameters()
    {
        const string source = """
            interface T { x: string; }
            declare const sourceT: T;
            declare let targetT: T;

            class Unconstrained<T> {
                value!: T;
                assign() { this.value = sourceT; }
            }

            class Constrained<T extends { x: string }> {
                value!: T;
                assign() { this.value = sourceT; }
            }

            class DifferentName<U> {
                value!: U;
                assign() { this.value = sourceT; }
            }

            class Reverse<T> {
                value!: T;
                assign() { targetT = this.value; }
            }

            class Same<T> {
                value!: T;
                assign(other: T) { this.value = other; }
            }

            namespace N { export class C {} }
            declare const namespacedC: N.C;
            class UsesC<C> {
                value!: C;
                assign() { this.value = namespacedC; }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            strict: true,
            noErrorTruncation: true,
            sortByFile: false);

        Assert.Equal(
            [
                (
                    7,
                    16,
                    2719,
                    "Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "  'T' could be instantiated with an arbitrary type which could be unrelated to 'T'."),
                (
                    12,
                    16,
                    2719,
                    "Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "  'T' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint '{ x: string; }'."),
                (
                    17,
                    16,
                    2322,
                    "Type 'T' is not assignable to type 'U'.\n" +
                    "  'U' could be instantiated with an arbitrary type which could be unrelated to 'T'."),
                (
                    22,
                    16,
                    2719,
                    "Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated."),
                (
                    34,
                    16,
                    2322,
                    "Type 'N.C' is not assignable to type 'C'.\n" +
                    "  'C' could be instantiated with an arbitrary type which could be unrelated to 'N.C'."),
            ],
            diagnostics);
    }

    [Fact]
    public void PreservesNestedTs2719InUnionTypeParameterConstraintChain()
    {
        const string source = """
            interface T {}
            interface U { u: string; }
            declare const sourceUnion: T | U;

            class UnionTarget<T extends object> {
                value!: T;
                assign() { this.value = sourceUnion; }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            strict: true,
            noErrorTruncation: true,
            sortByFile: false);

        Assert.Equal(
            [
                (
                    7,
                    16,
                    2322,
                    "Type 'T | U' is not assignable to type 'T'.\n" +
                    "  'T | U' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'object'.\n" +
                    "    Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "      'T' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'object'."),
            ],
            diagnostics);
    }

    [Fact]
    public void UsesOuterMismatchCodeWhileKeepingFailedSourceConstraintChain()
    {
        const string source = """
            interface T { x: string; }
            interface U { x: string; }
            declare let targetT: T;
            declare let targetU: U;

            function sameNameString<T extends string>(source: T) {
                targetT = source;
            }

            function differentNameString<X extends string>(source: X) {
                targetU = source;
            }

            function sameNameObject<T extends {}>(source: T) {
                targetT = source;
            }

            function differentNameObject<X extends {}>(source: X) {
                targetU = source;
            }

            namespace N { export class C { x!: string; } }
            declare let targetC: N.C;
            function qualifiedName<C extends string>(source: C) {
                targetC = source;
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            strict: true,
            noErrorTruncation: true,
            sortByFile: false);

        Assert.Equal(
            [
                (
                    7,
                    5,
                    2719,
                    "Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "  Type 'string' is not assignable to type 'T'."),
                (
                    11,
                    5,
                    2322,
                    "Type 'X' is not assignable to type 'U'.\n" +
                    "  Type 'string' is not assignable to type 'U'."),
                (
                    15,
                    5,
                    2719,
                    "Type 'T' is not assignable to type 'T'. Two different types with this name exist, but they are unrelated.\n" +
                    "  Property 'x' is missing in type '{}' but required in type 'T'."),
                (
                    19,
                    5,
                    2322,
                    "Type 'X' is not assignable to type 'U'.\n" +
                    "  Property 'x' is missing in type '{}' but required in type 'U'."),
                (
                    25,
                    5,
                    2322,
                    "Type 'C' is not assignable to type 'N.C'.\n" +
                    "  Type 'string' is not assignable to type 'C'."),
            ],
            diagnostics);
    }

    [Fact]
    public void QualifiesNamespacedTypesBeforeSelectingTs2719()
    {
        const string source = """
            namespace N {
                export interface I { x: string; }
                export enum E { A }
                export type Alias = { x: string };
                export type PrimitiveAlias = string;
                export interface G<T> { value: T; }
                export namespace M { export interface Deep { x: string; } }
            }

            declare const sourceI: N.I;
            declare const sourceE: N.E;
            declare const sourceAlias: N.Alias;
            declare const sourcePrimitiveAlias: N.PrimitiveAlias;
            declare const sourceG: N.G<string>;
            declare const sourceDeep: N.M.Deep;
            declare let targetI: N.I;

            class ByInterface<I> {
                value!: I;
                assign() { this.value = sourceI; }
            }

            class ByEnum<E> {
                value!: E;
                assign() { this.value = sourceE; }
            }

            class ByAlias<Alias> {
                value!: Alias;
                assign() { this.value = sourceAlias; }
            }

            class ByPrimitiveAlias<PrimitiveAlias> {
                value!: PrimitiveAlias;
                assign() { this.value = sourcePrimitiveAlias; }
            }

            class ByGeneric<G> {
                value!: G;
                assign() { this.value = sourceG; }
            }

            class ByDeep<Deep> {
                value!: Deep;
                assign() { this.value = sourceDeep; }
            }

            function constrainedReverse<I extends string>(source: I) {
                targetI = source;
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            strict: true,
            noErrorTruncation: true,
            sortByFile: false);

        Assert.Equal(
            [
                (
                    20,
                    16,
                    2322,
                    "Type 'N.I' is not assignable to type 'I'.\n" +
                    "  'I' could be instantiated with an arbitrary type which could be unrelated to 'N.I'."),
                (
                    25,
                    16,
                    2322,
                    "Type 'N.E' is not assignable to type 'E'.\n" +
                    "  'E' could be instantiated with an arbitrary type which could be unrelated to 'N.E'."),
                (
                    30,
                    16,
                    2322,
                    "Type 'N.Alias' is not assignable to type 'Alias'.\n" +
                    "  'Alias' could be instantiated with an arbitrary type which could be unrelated to 'N.Alias'."),
                (
                    35,
                    16,
                    2322,
                    "Type 'string' is not assignable to type 'PrimitiveAlias'.\n" +
                    "  'PrimitiveAlias' could be instantiated with an arbitrary type which could be unrelated to 'string'."),
                (
                    40,
                    16,
                    2322,
                    "Type 'G<string>' is not assignable to type 'G'.\n" +
                    "  'G' could be instantiated with an arbitrary type which could be unrelated to 'G<string>'."),
                (
                    45,
                    16,
                    2322,
                    "Type 'N.M.Deep' is not assignable to type 'Deep'.\n" +
                    "  'Deep' could be instantiated with an arbitrary type which could be unrelated to 'N.M.Deep'."),
                (
                    49,
                    5,
                    2322,
                    "Type 'I' is not assignable to type 'N.I'.\n" +
                    "  Type 'string' is not assignable to type 'I'."),
            ],
            diagnostics);
    }

    [Fact]
    public void QualifiesNamespacedPreservedAliasKinds()
    {
        const string source = """
            namespace N {
                export type FnAlias = (x: string) => void;
                export type TupleAlias = [string];
                export type MappedAlias = { [K in "x"]: string };
            }
            declare const sourceFn: N.FnAlias;
            declare const sourceTuple: N.TupleAlias;
            declare const sourceMapped: N.MappedAlias;

            class ByFn<FnAlias> { value!: FnAlias; assign() { this.value = sourceFn; } }
            class ByTuple<TupleAlias> { value!: TupleAlias; assign() { this.value = sourceTuple; } }
            class ByMapped<MappedAlias> { value!: MappedAlias; assign() { this.value = sourceMapped; } }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            strict: true,
            noErrorTruncation: true,
            sortByFile: false);

        Assert.Equal(
            [
                (
                    10,
                    51,
                    2322,
                    "Type 'N.FnAlias' is not assignable to type 'FnAlias'.\n" +
                    "  'FnAlias' could be instantiated with an arbitrary type which could be unrelated to 'N.FnAlias'."),
                (
                    11,
                    60,
                    2322,
                    "Type 'N.TupleAlias' is not assignable to type 'TupleAlias'.\n" +
                    "  'TupleAlias' could be instantiated with an arbitrary type which could be unrelated to 'N.TupleAlias'."),
                (
                    12,
                    63,
                    2322,
                    "Type 'N.MappedAlias' is not assignable to type 'MappedAlias'.\n" +
                    "  'MappedAlias' could be instantiated with an arbitrary type which could be unrelated to 'N.MappedAlias'."),
            ],
            diagnostics);
    }

    [Fact]
    public void QualifiesRecomputedEnumsAcrossForwardReverseAndNarrowingPaths()
    {
        const string source = """
            namespace N {
                export enum E { A = 1, B = E.A }
                export enum M { A = 1 }
                export enum M { B = M.A }
                export namespace Deep { export enum D { A = 1, B = D.A } }
                export enum Flow { X = 1, Y = 2, Z = 3 }
                export enum Lit { A = 1, B = 2 }
            }

            declare const sourceE: N.E;
            class ByE<E> { value!: E; assign() { this.value = sourceE; } }

            declare let targetE: N.E;
            function reverseUnconstrained<E>(source: E) { targetE = source; }
            function reverseConstrained<E extends string>(source: E) { targetE = source; }

            declare const sourceM: N.M;
            class ByMerged<M> { value!: M; assign() { this.value = sourceM; } }

            declare const sourceD: N.Deep.D;
            class ByDeep<D> { value!: D; assign() { this.value = sourceD; } }

            declare const sourceLit: N.Lit.A;
            class ByLiteral<Lit> { value!: Lit; assign() { this.value = sourceLit; } }

            function narrowedToRemaining<Flow>(value: N.Flow) {
                if (value !== N.Flow.X) {
                    const assigned: Flow = value;
                    return assigned;
                }
                return value;
            }

            function narrowedLiteral<Flow>(value: N.Flow) {
                if (value === N.Flow.X) {
                    const assigned: Flow = value;
                    return assigned;
                }
                return value;
            }

            function narrowedConstLet<Flow>(value: N.Flow) {
                let current = value;
                if (current !== N.Flow.X) {
                    current = N.Flow.Y;
                    const assigned: Flow = current;
                    return assigned;
                }
                return current;
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            strict: true,
            noErrorTruncation: true,
            sortByFile: false);

        Assert.Equal(
            [
                (
                    11,
                    38,
                    2322,
                    "Type 'N.E' is not assignable to type 'E'.\n" +
                    "  'E' could be instantiated with an arbitrary type which could be unrelated to 'N.E'."),
                (14, 47, 2322, "Type 'E' is not assignable to type 'N.E'."),
                (
                    15,
                    60,
                    2322,
                    "Type 'E' is not assignable to type 'N.E'.\n" +
                    "  Type 'string' is not assignable to type 'E'."),
                (
                    18,
                    43,
                    2322,
                    "Type 'N.M' is not assignable to type 'M'.\n" +
                    "  'M' could be instantiated with an arbitrary type which could be unrelated to 'N.M'."),
                (
                    21,
                    41,
                    2322,
                    "Type 'N.Deep.D' is not assignable to type 'D'.\n" +
                    "  'D' could be instantiated with an arbitrary type which could be unrelated to 'N.Deep.D'."),
                (
                    24,
                    48,
                    2322,
                    "Type 'N.Lit' is not assignable to type 'Lit'.\n" +
                    "  'Lit' could be instantiated with an arbitrary type which could be unrelated to 'N.Lit'."),
                (
                    28,
                    15,
                    2322,
                    "Type 'N.Flow' is not assignable to type 'Flow'.\n" +
                    "  'Flow' could be instantiated with an arbitrary type which could be unrelated to 'N.Flow'."),
                (
                    36,
                    15,
                    2322,
                    "Type 'N.Flow' is not assignable to type 'Flow'.\n" +
                    "  'Flow' could be instantiated with an arbitrary type which could be unrelated to 'N.Flow'."),
                (
                    46,
                    15,
                    2322,
                    "Type 'N.Flow' is not assignable to type 'Flow'.\n" +
                    "  'Flow' could be instantiated with an arbitrary type which could be unrelated to 'N.Flow'."),
            ],
            diagnostics);
    }
}
