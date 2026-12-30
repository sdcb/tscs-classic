namespace TypeScriptCS.Tests;

// Regression coverage for pinned typescript-go 89d5d5b internal/checker/checker.go
// resolveIntersectionTypeMembers/appendIndexInfo and internal/checker/relater.go
// indexSignaturesRelatedTo/typeRelatedToIndexInfo.
public sealed class MixedIndexSignatureRelationRegressionTests
{
    [Fact]
    public void IntersectionConstituentSatisfiesMixedTargets()
    {
        const string source = """
            interface NumIndex { [n: number]: string }
            interface Extra { x: string }
            declare const numberString: NumIndex & Extra;
            const mixedSame: { [s: string]: any; [n: number]: string } = numberString;
            const numericOnly: { [n: number]: string } = numberString;

            interface NumNum { [n: number]: number }
            declare const numberNumber: NumNum & Extra;
            const mixedNumber: { [s: string]: any; [n: number]: number } = numberNumber;
            void mixedSame;
            void numericOnly;
            void mixedNumber;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void StringAnyIntersectionConstituentSatisfiesMixedTargets()
    {
        const string source = """
            interface OnlyStringAny { [s: string]: any }
            interface OnlyNumberString { [n: number]: string }
            declare const source: OnlyStringAny & OnlyNumberString;
            const mixedString: { [s: string]: any; [n: number]: string } = source;
            const mixedNumber: { [s: string]: any; [n: number]: number } = source;
            const stringAndNumber: { [s: string]: string; [n: number]: string } = source;
            const numericOnly: { [n: number]: string } = source;
            void mixedString;
            void mixedNumber;
            void stringAndNumber;
            void numericOnly;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void IntersectionAggregatesSameKeyIndexValuesForTargetCheck()
    {
        const string source = """
            interface Left { [key: string]: { a: string } }
            interface Right { [key: string]: { b: number } }
            declare const value: Left & Right;
            const target: { [key: string]: { a: string; b: number } } = value;
            void target;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void IntersectionAggregatedIncompatibleNumberIndexStillRejects()
    {
        const string source = """
            interface OnlyNumberString { [n: number]: string }
            interface Extra { x: string }
            declare const value: OnlyNumberString & Extra;
            const target: { [s: string]: any; [n: number]: number } = value;
            void target;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("'number' index signatures are incompatible.", diagnostic.Message);
        Assert.Contains("Type 'string' is not assignable to type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void PlainInterfaceCannotSatisfyMixedNumericTarget()
    {
        const string source = """
            interface Plain { x: string }
            declare const plain: Plain;
            const stringTarget: { [s: string]: any; [n: number]: string } = plain;
            const numberTarget: { [s: string]: any; [n: number]: number } = plain;
            void stringTarget;
            void numberTarget;
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal(2, diagnostics.Count);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal(2322, diagnostic.Code);
            Assert.Contains("Index signature for type 'number' is missing in type 'Plain'.", diagnostic.Message);
        });
    }

    [Fact]
    public void NumberIndexDoesNotSatisfyStringIndexTargets()
    {
        const string source = """
            interface OnlyNumberString { [n: number]: string }
            declare const value: OnlyNumberString;
            const stringTarget: { [s: string]: string } = value;
            const mixedSame: { [s: string]: string; [n: number]: string } = value;
            const mixedNumber: { [s: string]: any; [n: number]: number } = value;
            void stringTarget;
            void mixedSame;
            void mixedNumber;
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal(3, diagnostics.Count);
        Assert.All(diagnostics, diagnostic => Assert.Equal(2322, diagnostic.Code));
        Assert.Contains("Index signature for type 'string' is missing in type 'OnlyNumberString'.", diagnostics[0].Message);
        Assert.Contains("Index signature for type 'string' is missing in type 'OnlyNumberString'.", diagnostics[1].Message);
        Assert.Contains("'number' index signatures are incompatible.", diagnostics[2].Message);
    }

    [Fact]
    public void StringIndexRemainsApplicableToNumericIndexTarget()
    {
        const string source = """
            interface StringAny { [s: string]: any }
            interface StringString { [s: string]: string }
            interface Mixed { [s: string]: any; [n: number]: string }
            declare const anyValue: StringAny;
            declare const stringValue: StringString;
            declare const mixedValue: Mixed;
            const fromAny: { [n: number]: string } = anyValue;
            const fromString: { [n: number]: string } = stringValue;
            const fromMixed: { [n: number]: string } = mixedValue;
            void fromAny;
            void fromString;
            void fromMixed;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void InferableObjectLiteralStillUsesMemberChecksForIndexTargets()
    {
        const string source = """
            declare const value: { x: string };
            const target: { [s: string]: string } = value;
            void target;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void MixedStringAnyGuardDoesNotWeakenOtherIndexOrPropertyChecks()
    {
        const string source = """
            interface Alpha { alpha: string }
            interface Beta { beta: number }
            interface NumberIndexed { [index: number]: number }
            interface OptionalAlpha { alpha?: string }
            declare const intersection: Alpha & Beta;
            declare const mixedNumeric: NumberIndexed & Beta;
            declare const optionalIntersection: OptionalAlpha & Beta;

            const accepted: { [key: string]: any } = intersection;
            const numericAny: { [index: number]: any } = intersection;
            const missingNumber: { [key: string]: any; [index: number]: string } = intersection;
            const incompatibleNumeric: { [key: string]: any; [index: number]: string } = mixedNumeric;
            const missingProperty: { required: string; [key: string]: any } = intersection;
            const optionalProperty: { alpha: string; [key: string]: any } = optionalIntersection;
            void accepted;
            void numericAny;
            void missingNumber;
            void incompatibleNumeric;
            void missingProperty;
            void optionalProperty;
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal(5, diagnostics.Count);
        Assert.Equal(new[] { 2322, 2322, 2322, 2741, 2322 }, diagnostics.Select(static diagnostic => diagnostic.Code));
        Assert.Contains("Index signature for type 'number' is missing in type 'Alpha & Beta'.", diagnostics[0].Message);
        Assert.Contains("Index signature for type 'number' is missing in type 'Alpha & Beta'.", diagnostics[1].Message);
        Assert.Contains("'number' index signatures are incompatible.", diagnostics[2].Message);
        Assert.Contains("Property 'required' is missing", diagnostics[3].Message);
    }

    [Fact]
    public void PrimitiveStillRejectsMixedStringAnyTarget()
    {
        const string source = """
            declare const primitive: string;
            const target: { [s: string]: any; [n: number]: string } = primitive;
            void target;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
    }

    [Fact]
    public void NonObjectIntersectionConstituentsRetainApparentMemberFastPaths()
    {
        const string source = """
            declare function pick<T>(value: Iterable<T>): T;

            declare const arrayMixed: string[] & { x: number };
            const arrayIterable: Iterable<string> = arrayMixed;
            const arrayPick: string = pick(arrayMixed);
            const arrayLength: { length: number } = arrayMixed;

            declare const tupleMixed: [string, number] & { x: number };
            const tupleIterable: Iterable<string | number> = tupleMixed;
            const tuplePick: string | number = pick(tupleMixed);
            const tupleLength: { length: number } = tupleMixed;

            declare const readonlyMixed: readonly string[] & { x: number };
            const readonlyIterable: Iterable<string> = readonlyMixed;
            const readonlyLength: { readonly length: number } = readonlyMixed;

            const assigned = Object.assign(["discard"], { x: 42 });
            const assignedIterable: Iterable<string> = assigned;
            const assignedPick: string = pick(assigned);
            const assignedLength: { length: number } = assigned;

            declare const functionMixed: (() => string) & { x: number };
            const functionLength: { length: number } = functionMixed;

            declare const mappedMixed: { [K in "a" | "b"]: number } & { x: number };
            const mappedShape: { a: number } = mappedMixed;

            void arrayIterable;
            void arrayPick;
            void arrayLength;
            void tupleIterable;
            void tuplePick;
            void tupleLength;
            void readonlyIterable;
            void readonlyLength;
            void assignedIterable;
            void assignedPick;
            void assignedLength;
            void functionLength;
            void mappedShape;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void NonObjectIntersectionFastPathsStillRejectIncompatibleTargets()
    {
        const string source = """
            declare const badArray: number[] & { x: number };
            const badIterable: Iterable<string> = badArray;
            const badLength: { length: string } = badArray;

            declare const badTuple: [number, number] & { x: number };
            const badTupleIterable: Iterable<string> = badTuple;
            const badTupleLength: { length: string } = badTuple;

            void badIterable;
            void badLength;
            void badTupleIterable;
            void badTupleLength;
            """;

        Assert.Equal(4, TestCompiler.CompileDiagnostics(source).Count);
    }

    [Fact]
    public void IntersectionConstituentDoesNotInferIndexSignatureUnderSourceState()
    {
        const string source = """
            interface I { b: string }
            declare const value: { a: string } & I;
            const target: { [s: string]: string } = value;

            declare const standalone: { a: string };
            const standaloneTarget: { [s: string]: string } = standalone;
            void target;
            void standaloneTarget;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("Type '{ a: string; } & I' is not assignable to type '{ [s: string]: string; }'.", diagnostic.Message);
        Assert.Contains("Index signature for type 'string' is missing in type '{ a: string; } & I'.", diagnostic.Message);
    }

    [Fact]
    public void ArrayAndTupleIndexSignaturesAggregateWithObjectConstituents()
    {
        const string source = """
            interface Extra { x: number; [n: number]: number }
            declare const arrayValue: string[] & Extra;
            declare const tupleValue: [string] & Extra;
            const arrayTarget: { x: number; [n: number]: string } = arrayValue;
            const tupleTarget: { x: number; [n: number]: string } = tupleValue;

            interface StringExtra { x: number; [n: number]: string }
            declare const incompatible: string[] & StringExtra;
            const incompatibleTarget: { x: number; [n: number]: number } = incompatible;
            void arrayTarget;
            void tupleTarget;
            void incompatibleTarget;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("'number' index signatures are incompatible.", diagnostic.Message);
        Assert.Contains("Type 'string' is not assignable to type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void ArrayAndTupleLengthMembersMergeWithObjectProperties()
    {
        const string source = """
            declare const arrayMixed: string[] & { x: number };
            const arrayTarget: { x: number; length: number } = arrayMixed;

            declare const tupleMixed: [string, number] & { x: number };
            const tupleTarget: { x: number; length: 2 } = tupleMixed;
            const tupleWide: { x: number; length: number } = tupleMixed;

            declare const optionalTuple: [string?] & { x: number };
            const optionalTupleTarget: { x: number; length: 0 | 1 } = optionalTuple;

            declare const restTuple: [string, ...number[]] & { x: number };
            const restTupleTarget: { x: number; length: number } = restTuple;

            const badArray: { x: number; length: string } = arrayMixed;
            const badTuple: { x: number; length: 3 } = tupleMixed;
            const badOptional: { x: number; length: 1 } = optionalTuple;
            void arrayTarget;
            void tupleTarget;
            void tupleWide;
            void optionalTupleTarget;
            void restTupleTarget;
            void badArray;
            void badTuple;
            void badOptional;
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal(3, diagnostics.Count);
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void ArrayIntersectionUsesRealConcatParameterDomain()
    {
        const string source = """
            declare const value: string[] & { x: number };

            const concatStrings: { x: number; concat: (...items: string[]) => string[] } = value;
            const concatReadonlyStrings: { x: number; concat: (...items: readonly string[]) => string[] } = value;
            const concatConcatStrings: { x: number; concat: (...items: ConcatArray<string>[]) => string[] } = value;
            const concatMixedStrings: { x: number; concat: (...items: (string | ConcatArray<string>)[]) => string[] } = value;

            const badNumbers: { x: number; concat: (...items: number[]) => string[] } = value;
            const badConcatNumbers: { x: number; concat: (...items: ConcatArray<number>[]) => string[] } = value;
            const badMixedNumbers: { x: number; concat: (...items: (number | ConcatArray<number>)[]) => string[] } = value;

            declare const tupleValue: [string] & { x: number };
            const tupleGood: { x: number; concat: (...items: string[]) => string[] } = tupleValue;
            const tupleBad: { x: number; concat: (...items: number[]) => string[] } = tupleValue;

            void concatStrings;
            void concatReadonlyStrings;
            void concatConcatStrings;
            void concatMixedStrings;
            void badNumbers;
            void badConcatNumbers;
            void badMixedNumbers;
            void tupleGood;
            void tupleBad;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal(
            [(8, 7, 2322), (9, 7, 2322), (10, 7, 2322), (14, 7, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.All(
            diagnostics,
            static diagnostic => Assert.Contains("Types of property 'concat' are incompatible.", diagnostic.Message));
    }
}
