namespace TypeScriptCS.Tests;

public sealed class CollectionConstructorInferenceRegressionTests
{
    [Fact]
    public void NonConstUniqueSymbolArrayLiteralsWidenToSymbol()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            declare const first: unique symbol;
            declare const second: unique symbol;
            declare const cond: boolean;
            const pair = [first, second];
            const single = [first];
            const conditional = [cond ? first : second];
            const broadPair: symbol[] = pair;
            const broadSingle: symbol[] = single;
            const broadConditional: symbol[] = conditional;
            const narrowedPair: (typeof first | typeof second)[] = pair;
            const narrowedSingle: (typeof first)[] = single;
            const narrowedConditional: (typeof first | typeof second)[] = conditional;
            """);

        Assert.Equal(
            [
                (10, 7, 2322, "Type 'symbol[]' is not assignable to type '(typeof first | typeof second)[]'.\n  Type 'symbol' is not assignable to type 'typeof first | typeof second'."),
                (11, 7, 2322, "Type 'symbol[]' is not assignable to type 'typeof first[]'.\n  Type 'symbol' is not assignable to type 'typeof first'."),
                (12, 7, 2322, "Type 'symbol[]' is not assignable to type '(typeof first | typeof second)[]'.\n  Type 'symbol' is not assignable to type 'typeof first | typeof second'."),
            ],
            diagnostics);
    }

    [Fact]
    public void ContextualUniqueSymbolArrayLiteralsPreserveUniqueSymbols()
    {
        Assert.Empty(TestCompiler.CompileDiagnostics("""
            declare const first: unique symbol;
            declare const second: unique symbol;
            declare const cond: boolean;
            const contextual: (typeof first | typeof second)[] = [first, second];
            const single: (typeof first)[] = [first];
            const readonlyPair: readonly (typeof first | typeof second)[] = [first, second];
            const broad: symbol[] = [first, second];
            const contextualConditional: (typeof first | typeof second)[] = [cond ? first : second];
            const setExplicit = new Set<typeof first | typeof second>([first, second]);
            setExplicit.has(first);
            """));
    }

    [Fact]
    public void SetConstructorWidensUniqueSymbolsAndAcceptsStringIterable()
    {
        Assert.Empty(TestCompiler.CompileDiagnostics("""
            declare const first: unique symbol;
            declare const second: unique symbol;
            declare const broad: symbol;
            const helpers = new Set([first, second]);
            helpers.has(broad);
            helpers.add(broad);
            const widened: Set<symbol> = helpers;
            const mixed = new Set([first, 'name']);
            mixed.has(broad);
            mixed.has('name');
            const chars = new Set('abc');
            chars.has('a');
            const typedChars = new Set<string>('abc');
            typedChars.has('a');
            const numbers = new Set([1, 2, 3]);
            numbers.has(1);
            const nested = new Set(new Set([1, 2]));
            nested.has(1);
            const values = new Set([1, 2].values());
            values.has(1);
            declare const iterable: Iterable<string>;
            const fromIterable = new Set(iterable);
            fromIterable.has('a');
            declare const uniqueOne: unique symbol;
            declare const uniqueTwo: unique symbol;
            const readonlyUnique: readonly (typeof uniqueOne | typeof uniqueTwo)[] = [uniqueOne, uniqueTwo];
            const fromReadonlyUnique = new Set(readonlyUnique);
            fromReadonlyUnique.has(uniqueOne);
            """));
    }

    [Fact]
    public void SetConstructorAndUniqueSymbolWideningKeepInvalidCasesDiagnostic()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            declare const first: unique symbol;
            declare const second: unique symbol;
            const widened = [first, second];
            const narrowedArray: (typeof first | typeof second)[] = widened;
            const wrongPrimitive: string[] = widened;
            const setFromUnique = new Set([first, second]);
            setFromUnique.has('not-a-symbol');
            const badNumber = new Set(42);
            const badBoolean = new Set(true);
            """);

        Assert.Equal(
            [
                (4, 7, 2322),
                (5, 7, 2322),
                (7, 19, 2345),
                (8, 27, 2769),
                (9, 28, 2769),
            ],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.All(diagnostics, static diagnostic =>
            Assert.True(
                diagnostic.Message.Contains("not assignable", StringComparison.Ordinal) ||
                diagnostic.Message.StartsWith("No overload matches this call.", StringComparison.Ordinal),
                diagnostic.Message));
    }

    [Fact]
    public void ArrayLiteralTypeAssertionsPreserveUniqueSymbolTypes()
    {
        Assert.Empty(TestCompiler.CompileDiagnostics("""
            declare const s: unique symbol;
            const asserted = [s as typeof s];
            const assertedNarrow: (typeof s)[] = asserted;
            const assertedParens = [(s as typeof s)];
            const assertedParensNarrow: (typeof s)[] = assertedParens;
            const angleAsserted = [<typeof s>s];
            const angleAssertedNarrow: (typeof s)[] = angleAsserted;
            const nested = [[(s as typeof s)]];
            const nestedNarrow: (typeof s)[][] = nested;
            declare function identity<T>(value: T): T;
            const fromGeneric = identity([s as typeof s]);
            const fromGenericNarrow: (typeof s)[] = fromGeneric;
            function inferredReturn() { return [s as typeof s]; }
            const fromReturn: (typeof s)[] = inferredReturn();
            const contextualBroad: symbol[] = [s as typeof s];
            const contextualNarrow: (typeof s)[] = [s as typeof s];
            const tupleContext: [symbol, number] = [s as typeof s, 1];
            declare function identityTuple<T extends unknown[]>(value: T): T;
            const fromTupleGeneric: [typeof s, number] = identityTuple([s as typeof s, 1]);
            """));
    }

    [Fact]
    public void ArrayLiteralAssertionExceptionsKeepConstAndSatisfiesControls()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            declare const s: unique symbol;
            const constElement = [s as const];
            const constElementNarrow: (typeof s)[] = constElement;
            const constArray = [s] as const;
            const constArrayNarrow: readonly [typeof s] = constArray;
            const satisfiesElement = [s satisfies typeof s];
            const satisfiesNarrow: (typeof s)[] = satisfiesElement;
            """);

        Assert.Equal(
            [
                (2, 23, 1355),
                (7, 7, 2322),
            ],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Type 'symbol[]' is not assignable to type 'typeof s[]'.\n  Type 'symbol' is not assignable to type 'typeof s'.",
            diagnostics[1].Message);
    }

    [Fact]
    public void StringApparentPropertiesRelateToCustomIterableAndWrapperShapes()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            declare const text: string;
            interface HasIncludes { includes(search: string): boolean; }
            const hasIncludes: HasIncludes = text;
            interface HasLengthOnly { length: number; }
            const hasLength: HasLengthOnly = text;
            declare class Box<T> {
              constructor(values?: Iterable<T> | null);
              value: T;
            }
            const box = new Box('abc');
            const boxValue: string = box.value;
            declare function takeIterable<T>(values: Iterable<T>): T;
            const first: string = takeIterable('abc');
            interface HasMissing { missingProp: number; }
            const hasMissing: HasMissing = text;
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((15, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'string' is not assignable to type 'HasMissing'.", diagnostic.Message);
    }
}
