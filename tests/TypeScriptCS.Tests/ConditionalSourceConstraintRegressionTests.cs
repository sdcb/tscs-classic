namespace TypeScriptCS.Tests;

/// <summary>
/// Regression coverage for deferred source conditional types relating through their default
/// and distributive constraints. Provenance: pinned typescript-go internal/checker/relater.go
/// structuredTypeRelatedToWorker TypeFlagsConditional and internal/checker/checker.go
/// getDefaultConstraintOfConditionalType / getConstraintOfDistributiveConditionalType.
/// </summary>
public sealed class ConditionalSourceConstraintRegressionTests
{
    [Fact]
    public void BlindReturnTypeGenericIndexedAccessRejectsConcreteObject()
    {
        const string source = """
            interface A { x: number }

            declare function isA(a: unknown): a is A;

            type FunctionsObj<T> = {
                [K in keyof T]: () => unknown
            }

            function g<
                T extends FunctionsObj<T>,
                M extends keyof T
            >(a2: ReturnType<T[M]>, x: A) {
                x = a2;
            }

            // Original CFA report of the above issue

            function g2<
                T extends FunctionsObj<T>,
                M extends keyof T
            >(a2: ReturnType<T[M]>) {
                if (isA(a2)) {
                    // a2 is not narrowed
                    a2.x // error, but should be ok
                }
            }
            """;

        var diagnostics = Compile(source, noErrorTruncation: true);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((13, 5, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Type 'ReturnType<T[M]>' is not assignable to type 'A'.\n" +
            "  Type 'ReturnType<T[keyof T]>' is not assignable to type 'A'.\n" +
            "    Type 'ReturnType<T[string | number | symbol]>' is not assignable to type 'A'.\n" +
            "      Type 'ReturnType<T[string]> | ReturnType<T[number]> | ReturnType<T[symbol]>' is not assignable to type 'A'.\n" +
            "        Type 'ReturnType<T[string]>' is not assignable to type 'A'.\n" +
            "          Type 'ReturnType<FunctionsObj<T>[string]>' is not assignable to type 'A'.\n" +
            "            Type 'unknown' is not assignable to type 'A'.",
            diagnostic.Message);
    }

    [Fact]
    public void ConditionalDefaultConstraintElidesAnyBranch()
    {
        Assert.Empty(Compile("""
            interface A { x: number }
            type Cond<T> = T extends string ? A : any;
            export function f<T>(a: Cond<T>, x: A) {
                x = a;
            }
            """));

        var rejected = Assert.Single(Compile("""
            interface A { x: number }
            interface B { y: string }
            type Cond<T> = T extends string ? A : any;
            export function f<T>(a: Cond<T>, y: B) {
                y = a;
            }
            """));
        Assert.Equal((5, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal(
            "Type 'Cond<T>' is not assignable to type 'B'.\n" +
            "  Property 'y' is missing in type 'A' but required in type 'B'.",
            rejected.Message);
    }

    [Fact]
    public void ConditionalDefaultUnknownBranchRejectsConcreteTarget()
    {
        var rejected = Assert.Single(Compile("""
            interface A { x: number }
            type Cond<T> = T extends string ? unknown : any;
            export function f<T>(a: Cond<T>, x: A) {
                x = a;
            }
            """));
        Assert.Equal((4, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal(
            "Type 'Cond<T>' is not assignable to type 'A'.\n" +
            "  Type 'unknown' is not assignable to type 'A'.",
            rejected.Message);

        Assert.Empty(Compile("""
            interface A { x: number }
            type Cond<T> = T extends string ? any : any;
            export function f<T>(a: Cond<T>, x: A) {
                x = a;
            }
            """));
    }

    [Fact]
    public void DistributiveConstraintUsesSimplifiedOrConstrainedCheckType()
    {
        Assert.Empty(Compile("""
            type NonNull<T> = T extends null | undefined ? never : T;
            export function f<T extends string | null>(a: NonNull<T>) {
                const s: string = a;
            }
            """));

        var rejected = Assert.Single(Compile("""
            type Cond<T> = T extends string ? number : boolean;
            export function f<T extends "a">(a: Cond<T>) {
                const x: boolean = a;
            }
            """));
        Assert.Equal((3, 11, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal(
            "Type 'Cond<T>' is not assignable to type 'boolean'.\n" +
            "  Type 'number' is not assignable to type 'boolean'.",
            rejected.Message);
    }

    [Fact]
    public void InferConstraintSubstitutesForDefaultTrueBranch()
    {
        var diagnostics = Compile("""
            interface A { x: number }
            type Elem<T> = T extends (infer R extends string)[] ? R : any;
            export function f<T>(a: Elem<T>, x: A) {
                x = a;
            }
            export function g<T>(a: Elem<T>, x: string) {
                x = a;
            }
            """);
        var rejected = Assert.Single(diagnostics);
        Assert.Equal((4, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal(
            "Type 'Elem<T>' is not assignable to type 'A'.\n" +
            "  Type 'string' is not assignable to type 'A'.",
            rejected.Message);
    }

    [Fact]
    public void RecursiveConditionalConstraintDoesNotLoop()
    {
        var rejected = Assert.Single(Compile("""
            interface A { x: number }
            type Deep<T> = T extends { a: infer U } ? Deep<U> : number;
            export function f<T>(a: Deep<T>, x: A) {
                x = a;
            }
            """));
        Assert.Equal((4, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal(
            "Type 'Deep<T>' is not assignable to type 'A'.\n" +
            "  Type 'number' is not assignable to type 'A'.",
            rejected.Message);
    }

    [Fact]
    public void DeferredConditionalUnionTargetUsesConstraintAfterUnionBreakdown()
    {
        Assert.Empty(Compile("""
            type Cond<T> = T extends string ? number : boolean;
            export function f<T>(a: Cond<T>, x: number | boolean) {
                x = a as Cond<T>;
            }
            """));

        var rejected = Assert.Single(Compile("""
            type Cond<T> = T extends string ? number : boolean;
            export function f<T>(a: Cond<T>, x: string | number) {
                x = a as Cond<T>;
            }
            """));
        Assert.Equal((3, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal(
            "Type 'Cond<T>' is not assignable to type 'string | number'.\n" +
            "  Type 'number | boolean' is not assignable to type 'string | number'.\n" +
            "    Type 'boolean' is not assignable to type 'string | number'.",
            rejected.Message);
    }

    [Fact]
    public void ConditionalSourceRemainsRejectedAgainstTypeParameter()
    {
        var rejected = Assert.Single(Compile("""
            type Cond<T> = T extends string ? number : boolean;
            export function f<T>(a: Cond<T>, b: T) {
                b = a;
            }
            """));
        Assert.Equal((3, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.StartsWith("Type 'Cond<T>' is not assignable to type 'T'.", rejected.Message);
    }

    [Fact]
    public void DeferredConditionalsWithStructuralTargetsRemainRelated()
    {
        Assert.Empty(Compile("""
            type C1<T> = T extends string ? number : boolean;
            type C2<U> = U extends string ? number : boolean;
            export function f<T>(a: C1<T>, b: C2<T>) {
                b = a;
            }
            """));
    }

    [Fact]
    public void FixedRestTupleConditionalEvaluatesBothBranchesEagerly()
    {
        Assert.Empty(Compile("""
            type Cond<T> = [string, ...number[]] extends { tag: T } ? string : number;
            export function ok<T>(x: Cond<T>, n: number) {
                n = x;
            }
            """));

        var rejectedFalseBranch = Assert.Single(Compile("""
            type Cond<T> = [string, ...number[]] extends { tag: T } ? T : boolean;
            export function bad<T>(x: Cond<T>, n: number) {
                n = x;
            }
            """));
        Assert.Equal((3, 5, 2322), (rejectedFalseBranch.Line, rejectedFalseBranch.Column, rejectedFalseBranch.Code));
        Assert.Equal("Type 'boolean' is not assignable to type 'number'.", rejectedFalseBranch.Message);

        var rejectedTrueBranch = Assert.Single(Compile("""
            type Cond<T> = [string, ...number[]] extends { 0: string; length: number; tag?: T } ? T : boolean;
            export function bad<T>(x: Cond<T>, n: number) {
                n = x;
            }
            """));
        Assert.Equal((3, 5, 2322), (rejectedTrueBranch.Line, rejectedTrueBranch.Column, rejectedTrueBranch.Code));
        Assert.Equal("Type 'T' is not assignable to type 'number'.", rejectedTrueBranch.Message);
    }

    [Fact]
    public void GenericArrayElementInFixedRestTupleDoesNotMakeTupleGeneric()
    {
        Assert.Empty(Compile("""
            type Cond<T, U> = [string, ...T[]] extends { tag: U } ? string : number;
            export function ok<T, U>(x: Cond<T, U>, n: number) {
                n = x;
            }
            """));

        var rejected = Assert.Single(Compile("""
            type Cond<T, U> = [string, ...T[]] extends { tag: U } ? T : boolean;
            export function bad<T, U>(x: Cond<T, U>, n: number) {
                n = x;
            }
            """));
        Assert.Equal((3, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal("Type 'boolean' is not assignable to type 'number'.", rejected.Message);
    }

    [Fact]
    public void ConcreteAndNestedTupleSpreadsNormalizeToFixedElements()
    {
        string[] accepted =
        [
            """
            type Tail = number[];
            type Cond<T> = [string, ...Tail] extends { tag: T } ? string : number;
            export function ok<T>(x: Cond<T>, n: number) { n = x; }
            """,
            """
            type Cond<T> = [string, ...[number, boolean]] extends { tag: T } ? string : number;
            export function ok<T>(x: Cond<T>, n: number) { n = x; }
            """,
            """
            type Cond<T> = [string, ...[number, ...boolean[]]] extends { tag: T } ? string : number;
            export function ok<T>(x: Cond<T>, n: number) { n = x; }
            """,
            """
            type Cond<T> = [string, ...(number[] | boolean[])] extends { tag: T } ? string : number;
            export function ok<T>(x: Cond<T>, n: number) { n = x; }
            """,
        ];
        foreach (var source in accepted)
        {
            Assert.Empty(Compile(source));
        }

        var rejected = Assert.Single(Compile("""
            type Cond<T> = [string, ...[number, ...boolean[]]] extends { tag: T } ? T : boolean;
            export function bad<T>(x: Cond<T>, n: number) {
                n = x;
            }
            """));
        Assert.Equal((3, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal("Type 'boolean' is not assignable to type 'number'.", rejected.Message);
    }

    [Fact]
    public void GenericVariadicTupleConditionalRemainsDeferred()
    {
        string[] rejectedSources =
        [
            """
            type Cond<T extends unknown[], U> = [string, ...T] extends { tag: U } ? string : number;
            export function bad<T extends unknown[], U>(x: Cond<T, U>, n: number) {
                n = x;
            }
            """,
            """
            type Cond<T extends number[], U> = [string, ...T] extends { tag: U } ? string : number;
            export function bad<T extends number[], U>(x: Cond<T, U>, n: number) {
                n = x;
            }
            """,
        ];
        foreach (var source in rejectedSources)
        {
            var rejected = Assert.Single(Compile(source));
            Assert.Equal((3, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
            Assert.Equal(
                "Type 'Cond<T, U>' is not assignable to type 'number'.\n" +
                "  Type 'string | number' is not assignable to type 'number'.\n" +
                "    Type 'string' is not assignable to type 'number'.",
                rejected.Message);
        }
    }

    [Fact]
    public void NestedGenericVariadicTupleSpreadRemainsDeferred()
    {
        var rejected = Assert.Single(Compile("""
            type Cond<T extends unknown[], U> = [string, ...[number, ...T]] extends { tag: U } ? string : number;
            export function bad<T extends unknown[], U>(x: Cond<T, U>, n: number) {
                n = x;
            }
            """));
        Assert.Equal((3, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal(
            "Type 'Cond<T, U>' is not assignable to type 'number'.\n" +
            "  Type 'string | number' is not assignable to type 'number'.\n" +
            "    Type 'string' is not assignable to type 'number'.",
            rejected.Message);
    }

    [Fact]
    public void PatternTemplateLiteralConditionalEvaluatesEagerly()
    {
        Assert.Empty(Compile("""
            type Bad<T> = `a${string}` extends number ? T : number;
            export function f<T>(a: Bad<T>) {
                const n: number = a;
            }
            """));

        var rejected = Assert.Single(Compile("""
            type Good<T> = `a${string}` extends string ? T : number;
            export function f<T>(a: Good<T>, n: number) {
                n = a;
            }
            """));
        Assert.Equal((3, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal("Type 'T' is not assignable to type 'number'.", rejected.Message);
    }

    [Fact]
    public void GenericTemplateLiteralConditionalRemainsDeferred()
    {
        var diagnostics = Compile("""
            type Cond<T> = `${T}` extends string ? T : number;
            export function f<T>(a: Cond<T>, n: number) {
                n = a;
            }
            """);
        Assert.Contains(diagnostics, diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code) == (3, 5, 2322));
    }

    [Fact]
    public void DistinctConditionalAliasesDoNotShareRecursionDepth()
    {
        var rejected = Assert.Single(Compile("""
            type C0<T>  = T extends string ? number : never;
            type C1<T>  = T extends string ? C0<T> : never;
            type C2<T>  = T extends string ? C1<T> : never;
            type C3<T>  = T extends string ? C2<T> : never;
            type C4<T>  = T extends string ? C3<T> : never;
            type C5<T>  = T extends string ? C4<T> : never;
            type C6<T>  = T extends string ? C5<T> : never;
            type C7<T>  = T extends string ? C6<T> : never;
            type C8<T>  = T extends string ? C7<T> : never;
            type C9<T>  = T extends string ? C8<T> : never;
            type C10<T> = T extends string ? C9<T> : never;

            export function f<T>(a: C10<T>, b: boolean) {
                b = a;
            }
            """));
        Assert.Equal((14, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.StartsWith("Type 'C10<T>' is not assignable to type 'boolean'.", rejected.Message);
    }

    [Fact]
    public void GenericInstanceTypeOfInstantiationExpressionResolves()
    {
        Assert.Empty(Compile("""
            abstract class Directive {
              constructor(_part: string) {}
              abstract render(...props: unknown[]): unknown;
            }
            interface DirectiveClass {
              new (part: string): Directive;
            }
            type DirectiveParameters<D extends Directive> = Parameters<D['render']>;
            interface DirectiveResult<DC extends DirectiveClass = DirectiveClass> {
              values: DirectiveParameters<InstanceType<DC>>;
            }
            declare const directive: <DC extends DirectiveClass>(c: DC) =>
              (...values: DirectiveParameters<InstanceType<DC>>) => DirectiveResult<DC>;
            class Keyed<V> extends Directive {
              render(k: unknown, v: V): V { return v; }
            }
            interface KeyedFunc {
              <V>(k: unknown, v: V): DirectiveResult<typeof Keyed<V>>;
            }
            const keyed: KeyedFunc = directive(Keyed);
            const result = keyed('k', 'v');
            const directValues: [unknown, unknown] = result.values;
            class Renderer {
              render<T>(value: T): T { return value; }
            }
            type RenderParameters = Parameters<InstanceType<typeof Renderer>['render']>;
            declare const renderParameters: RenderParameters;
            const validRender: [value: unknown] = renderParameters;
            """, strict: true));
    }

    [Fact]
    public void ExtractTruthinessUsesImpliedTrueBranchConstraintAndNonNullable()
    {
        Assert.Empty(Compile("""
            function f2<T>(x: Extract<T, string | undefined> | null): string {
                if (x) {
                    x.length;
                    return x;
                }
                return "hello";
            }
            export function acceptNonNullable<T>(
                x: NonNullable<Extract<T, string | undefined>>,
                target: string): void {
                target = x;
            }
            export function acceptExtractString<T>(x: Extract<T, string>, target: string): void {
                target = x;
            }
            export function acceptUnion<T>(
                x: Extract<T, string | undefined>,
                target: string | undefined): void {
                target = x;
            }
            """));

        var rejected = Assert.Single(Compile("""
            export function reject<T>(x: Extract<T, string | undefined>, target: string): void {
                target = x;
            }
            """));
        Assert.Equal((2, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
    }

    [Fact]
    public void ExactConditionalReturnUsesImpliedOuterTrueBranchConstraint()
    {
        Assert.Empty(Compile("""
            type Exact<Type, Shape> = Type extends Shape
                ? Exclude<keyof Type, keyof Shape> extends never
                    ? Type
                    : never
                : never;
            export const isExact =
                <Expected>() =>
                <Actual>(actual: Exact<Actual, Expected>): Expected => actual;
            """, strict: true));

        var rejected = Assert.Single(Compile("""
            type Exact<Type, Shape> = Type extends Shape
                ? Exclude<keyof Type, keyof Shape> extends never
                    ? Type
                    : never
                : never;
            export const isExact =
                <Expected>() =>
                <Actual>(actual: Exact<Actual, Expected>): number => actual;
            """, strict: true));
        Assert.Equal(2322, rejected.Code);
    }

    [Fact]
    public void ConditionalTruthinessNarrowsBooleanAndUnionBaseConstraints()
    {
        const string source = """
            type BoolC<T> = T extends number ? boolean : boolean;
            type UnionC<T> = T extends number ? (string | boolean) : (string | boolean);
            type NumberUnionC<T> = T extends number ? (boolean | number) : (boolean | number);
            type OneBoolC<T> = T extends number ? (1 | boolean) : (1 | boolean);
            type InferBool<T> = T extends (infer R)[] ? boolean : boolean;
            export function truthyBool<T>(x: BoolC<T>): true { if (x) return x; return true; }
            export function truthyUnion<T>(x: UnionC<T>): string | true { if (x) return x; return ""; }
            export function truthyNumberUnion<T>(x: NumberUnionC<T>): true | number { if (x) return x; return 0; }
            export function truthyOne<T>(x: OneBoolC<T>): 1 | true { if (x) return x; return 1; }
            export function truthyInfer<T>(x: InferBool<T>): true { if (x) return x; return true; }
            export function falsyBoolStrict<T>(x: BoolC<T>): false { if (!x) return x; return false; }
            export function keepOriginal<T>(x: BoolC<T>): BoolC<T> { if (x) return x; if (!x) return x; return x; }
            """;

        Assert.Empty(Compile(source, strict: true));

        var nonStrict = Assert.Single(Compile(source, strict: false));
        Assert.Equal((11, 66, 2322), (nonStrict.Line, nonStrict.Column, nonStrict.Code));
    }

    [Fact]
    public void InferenceConditionalTrueBranchConstrainsCheckedParameter()
    {
        const string accepted = """
            type InferArray<T> = T extends (infer R)[] ? T : never;
            type InferConstrainedArray<T, U> = T extends (infer R extends U)[] ? T : never;
            type InferTuple<T, U> = T extends [infer R extends U] ? T : never;
            type InferObject<T, U> = T extends { a: infer R extends U } ? T : never;
            type InferNested<T, U> = T extends { a: infer R extends U; b: infer S extends U } ? T : never;
            type InferUnionArray<T> = T extends (infer R extends string | number)[] ? T : never;
            export function f1<T>(x: InferArray<T>): unknown[] { return x; }
            export function f2<T, U>(x: InferConstrainedArray<T, U>): U[] { return x; }
            export function f3<T, U>(x: InferTuple<T, U>): [U] { return x; }
            export function f4<T, U>(x: InferObject<T, U>): { a: U } { return x; }
            export function f5<T, U>(x: InferNested<T, U>): { a: U; b: U } { return x; }
            export function f6<T>(x: InferUnionArray<T>): (string | number)[] { return x; }
            """;

        Assert.Empty(Compile(accepted, strict: true));
        Assert.Empty(Compile(accepted, strict: false));

        var rejected = Assert.Single(Compile("""
            type InferArray<T> = T extends (infer R)[] ? T : never;
            export function bad<T>(x: InferArray<T>): number { return x; }
            """, strict: true));
        Assert.Equal((2, 2322), (rejected.Line, rejected.Code));
    }

    [Fact]
    public void NonStrictObjectConditionalFalseBranchKeepsConditionalType()
    {
        const string source = """
            type ObjectC<T> = T extends string ? { a: 1 } : { a: 2 };
            type ObjectKeywordC<T> = T extends string ? object : object;
            function objectFalse<T>(x: ObjectC<T>) { if (!x) { const n: never = x; } }
            function objectKeywordFalse<T>(x: ObjectKeywordC<T>) { if (!x) { const n: never = x; } }
            """;

        Assert.Empty(Compile(source, strict: true));

        var nonStrict = Compile(source, strict: false);
        Assert.Equal(
            [(3, 58, 2322), (4, 72, 2322)],
            nonStrict.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
    }

    [Fact]
    public void EmptyObjectAndPrimitiveIntersectionConditionalFalsyRemainsPossible()
    {
        const string source = """
            type EmptyC<T> = T extends number ? {} : {};
            type TaggedC<T> = T extends string ? (string & { tag: 1 }) : (string & { tag: 1 });
            type PlainIntersectionC<T> = T extends string ? (string & {}) : (string & {});
            function emptyFalse<T>(x: EmptyC<T>) { if (!x) { const n: never = x; } }
            function taggedFalse<T>(x: TaggedC<T>) { if (!x) { const n: never = x; } }
            function plainIntersectionFalse<T>(x: PlainIntersectionC<T>) { if (!x) { const n: never = x; } }
            """;

        foreach (var strict in new[] { true, false })
        {
            var diagnostics = Compile(source, strict: strict);
            Assert.Equal(
                [(4, 56, 2322), (5, 58, 2322), (6, 80, 2322)],
                diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        }
    }

    [Fact]
    public void ParenthesizedInferCheckUsesImpliedTrueBranchConstraint()
    {
        const string accepted = """
            type E<T> = (T) extends (infer R)[] ? T : never;
            export function f<T>(x: E<T>): unknown[] { return x; }
            """;

        Assert.Empty(Compile(accepted, strict: true));
        Assert.Empty(Compile(accepted, strict: false));

        var rejected = Assert.Single(Compile("""
            type E<T> = (T) extends (infer R)[] ? T : never;
            export function f<T>(x: E<T>): number { return x; }
            """, strict: true));
        Assert.Equal((2, 41, 2322), (rejected.Line, rejected.Column, rejected.Code));
    }

    [Fact]
    public void FixedTupleConditionalUsesImpliedConstraintAndRejectsUnrelatedTarget()
    {
        const string accepted = """
            type Id<T, U> = [T] extends [U] ? T : never;
            export function f<T, U>(x: Id<T, U>): U { return x; }
            """;

        Assert.Empty(Compile(accepted, strict: true));
        Assert.Empty(Compile(accepted, strict: false));

        var rejected = Assert.Single(Compile("""
            type Id<T, U> = [T] extends [U] ? T : never;
            export function f<T, U>(x: Id<T, U>): number { return x; }
            """, strict: true));
        Assert.Equal((2, 48, 2322), (rejected.Line, rejected.Column, rejected.Code));
    }

    [Fact]
    public void FixedTupleConditionalDefersWhenEitherTupleContainsGenericElements()
    {
        Assert.Empty(Compile("""
            type C<U> = [string] extends [U] ? string : number;
            export function ok<U>(x: C<U>, value: string | number) { value = x; }
            """));

        var reviewCounterexample = Assert.Single(Compile("""
            type C<U> = [string] extends [U] ? string : number;
            export function f<U>(x: C<U>, n: number) { n = x; }
            """));
        Assert.Equal((2, 44, 2322), (reviewCounterexample.Line, reviewCounterexample.Column, reviewCounterexample.Code));
        Assert.Contains("string | number", reviewCounterexample.Message, StringComparison.Ordinal);
        Assert.Contains("not assignable to type 'number'", reviewCounterexample.Message, StringComparison.Ordinal);

        string[] rejectedSources =
        [
            """
            type C<U> = [first: string] extends [second: U] ? string : number;
            export function f<U>(x: C<U>, n: number) {
                n = x;
            }
            """,
            """
            type C<U> = [string] extends [U | number] ? string : number;
            export function f<U>(x: C<U>, n: number) {
                n = x;
            }
            """,
            """
            type C<U> = [U] extends [string] ? string : number;
            export function f<U>(x: C<U>, n: number) {
                n = x;
            }
            """,
        ];
        foreach (var source in rejectedSources)
        {
            var rejected = Assert.Single(Compile(source));
            Assert.Equal((3, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
            Assert.Contains("string | number", rejected.Message, StringComparison.Ordinal);
            Assert.Contains("not assignable to type 'number'", rejected.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void GenericExtendsOperandDefersConditionalConstraint()
    {
        Assert.Empty(Compile("""
            type C<U> = string extends U ? string : number;
            export function ok<U>(x: C<U>, value: string | number) { value = x; }
            """));

        var rejected = Assert.Single(Compile("""
            type C<U> = string extends U ? string : number;
            export function f<U>(x: C<U>, n: number) {
                n = x;
            }
            """));
        Assert.Equal((3, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Contains("string | number", rejected.Message, StringComparison.Ordinal);
        Assert.Contains("not assignable to type 'number'", rejected.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ConcreteAndNonSimpleTupleConditionalsKeepEagerResolution()
    {
        string[] acceptedSources =
        [
            """
            type C<T> = [string] extends [number] ? T : number;
            export function ok<T>(x: C<T>, n: number) {
                n = x;
            }
            """,
            """
            type C<U> = [string] extends [{ tag: U }] ? string : number;
            export function ok<U>(x: C<U>, n: number) {
                n = x;
            }
            """,
            """
            type C<U> = string extends [U] ? string : number;
            export function ok<U>(x: C<U>, n: number) {
                n = x;
            }
            """,
        ];
        foreach (var source in acceptedSources)
        {
            Assert.Empty(Compile(source));
        }

        var rejected = Assert.Single(Compile("""
            type C = [string] extends [string] ? string : number;
            export function f(x: C, n: number) {
                n = x;
            }
            """));
        Assert.Equal((3, 5, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Contains("Type 'string' is not assignable to type 'number'", rejected.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void IntersectionWithUnionConstrainedTypeParametersRelatesToUnionTarget()
    {
        const string accepted = """
            export function f<T extends string | number, U>(x: T & U): string | number {
              return x;
            }
            """;

        Assert.Empty(Compile(accepted, strict: true));
        Assert.Empty(Compile(accepted, strict: false));

        var rejected = Assert.Single(Compile("""
            export function f<T extends string | number, U>(x: T & U): boolean {
              return x;
            }
            """, strict: true));
        Assert.Equal((2, 3, 2322), (rejected.Line, rejected.Column, rejected.Code));
    }

    [Fact]
    public void NarrowedConditionalInConstraintPositionUsesFilteredBaseConstraint()
    {
        const string accepted = """
            type C<T> = T extends number ? ({ a: number } | null) : ({ a: number } | null);
            export function f<T>(x: C<T>): string | number {
              if (x) return x.a;
              return "";
            }
            """;

        Assert.Empty(Compile(accepted, strict: true));
        Assert.Empty(Compile(accepted, strict: false));

        var rejected = Assert.Single(Compile("""
            type C<T> = T extends number ? ({ a: number } | null) : ({ a: number } | null);
            export function f<T>(x: C<T>): string {
              if (x) return x.a;
              return "";
            }
            """, strict: true));
        Assert.Equal((3, 10, 2322), (rejected.Line, rejected.Column, rejected.Code));
    }

    [Fact]
    public void NamedEmptyInterfaceUsesObjectTruthinessFacts()
    {
        const string source = """
            interface Empty {}
            type C<T> = T extends 0 ? Empty | string : Empty | string;
            export function f<T>(x: C<T>, s: string) {
              if (!x) s = x;
            }
            """;

        Assert.Empty(Compile(source, strict: true));

        var rejected = Assert.Single(Compile(source, strict: false));
        Assert.Equal((4, 11, 2322), (rejected.Line, rejected.Column, rejected.Code));
    }

    [Fact]
    public void GenericMapCallbackUsesReturnOnlyArgumentInferenceOverContextualProvisional()
    {
        var diagnostics = Compile("""
            type Builtin = string | number | boolean | symbol | null | undefined | Function
            type DeepReadonly<T> = T extends Builtin
              ? T
              : T extends Map<infer K, infer V>
                ? ReadonlyMap<DeepReadonly<K>, DeepReadonly<V>>
                : T extends object
                  ? { readonly [K in keyof T]: DeepReadonly<T[K]> }
                  : Readonly<T>;
            declare const toReadonly: <T extends unknown>(value: T) => DeepReadonly<T>;
            export function f<T>(array: T[]): T[] {
              return array.map(toReadonly) as T[];
            }
            export const rejected: <T>(value: T) => T = toReadonly;
            """, strict: true, noErrorTruncation: true);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((13, 14, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.StartsWith(
            "Type '<T extends unknown>(value: T) => DeepReadonly<T>' is not assignable to type '<T>(value: T) => T'.",
            diagnostic.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ConcreteCheckTrueBranchCarriesImpliedConstraint()
    {
        const string accepted = """
            type MyExtract<T, U> = T extends U ? T : never;
            type Local<U> = any[] extends U ? any[] : never;

            export function inline<U>(a: U, b: any[] extends U ? any[] : never) { a = b; }
            export function extract<U>(a: U, b: Extract<any[], U>) { a = b; }
            export function alias<U>(a: U, b: MyExtract<any[], U>) { a = b; }
            export function local<U>(a: U, b: Local<U>) { a = b; }
            """;

        Assert.Empty(Compile(accepted, strict: true));
        Assert.Empty(Compile(accepted, strict: false));

        var direct = Assert.Single(Compile("""
            export function direct<T>(a: T, b: any[]) {
              a = b;
            }
            """, strict: true));
        Assert.Equal((2, 3, 2322), (direct.Line, direct.Column, direct.Code));

        var nonNever = Assert.Single(Compile("""
            type NonNever<U> = any[] extends U ? any[] : number;
            export function f<U>(x: NonNever<U>, n: number) {
              n = x;
            }
            """, strict: true));
        Assert.Equal((3, 3, 2322), (nonNever.Line, nonNever.Column, nonNever.Code));
        Assert.Contains("number | any[]", nonNever.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnaryTupleWrappedConcreteCheckCarriesImpliedConstraint()
    {
        const string accepted = """
            type Local<U> = [any[]] extends [U] ? any[] : never;
            export function f<U>(a: U, b: Local<U>) { a = b; }
            """;

        Assert.Empty(Compile(accepted, strict: true));
        Assert.Empty(Compile(accepted, strict: false));
    }

    private static (int Line, int Column, int Code, string Message)[] Compile(
        string source,
        bool? strict = null,
        bool noErrorTruncation = false) =>
        TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2015",
            strict: strict,
            noErrorTruncation: noErrorTruncation,
            sortByFile: false);
}

