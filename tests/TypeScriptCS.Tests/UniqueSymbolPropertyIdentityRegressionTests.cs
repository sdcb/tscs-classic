using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class UniqueSymbolPropertyIdentityRegressionTests
{
    [Fact]
    public void ProbeTenReportsTheTwoDistinctSymbolPropertyMismatches()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;

            interface SymbolTarget {
              [sym]: number;
              [key: string]: any;
            }

            interface StringTarget {
              "[sym]": number;
              [key: string]: any;
            }

            interface StringSource { "[sym]": number }
            interface SymbolSource { [sym]: number }
            interface Extra { extra: boolean }

            declare const stringSource: StringSource & Extra;
            declare const symbolSource: SymbolSource & Extra;

            export const rejectStringAsSymbol: SymbolTarget = stringSource;
            export const rejectSymbolAsString: StringTarget = symbolSource;
            export const acceptSymbolSource: SymbolTarget = symbolSource;
            export const acceptStringSource: StringTarget = stringSource;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var missing = diagnostics.Where(static diagnostic => diagnostic.Code == 2741).ToArray();
        Assert.Equal(2, missing.Length);
        Assert.Equal(22, missing[0].Line);
        Assert.Contains("Property '[sym]' is missing", missing[0].Message);
        Assert.Equal(23, missing[1].Line);
        Assert.Contains("Property '\"[sym]\"' is missing", missing[1].Message);
        Assert.DoesNotContain(missing, static diagnostic => diagnostic.Line is 24 or 25);
    }

    [Fact]
    public void DirectAssignmentsAndObjectLiteralsDistinguishStringAndUniqueSymbolKeys()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;

            interface SymbolTarget { [sym]: number }
            interface StringTarget { "[sym]": number }

            declare const stringSource: StringTarget;
            declare const symbolSource: SymbolTarget;

            export const rejectStringAsSymbol: SymbolTarget = stringSource;
            export const rejectSymbolAsString: StringTarget = symbolSource;
            export const acceptSymbolSource: SymbolTarget = symbolSource;
            export const acceptStringSource: StringTarget = stringSource;
            export const rejectSymbolLiteralAsString: StringTarget = { [sym]: 1 };
            export const rejectStringLiteralAsSymbol: SymbolTarget = { "[sym]": 1 };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([11, 12, 15, 16], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.Equal([2741, 2741, 2353, 2353], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Property '[sym]' is missing", diagnostics[0].Message);
        Assert.Contains("Property '\"[sym]\"' is missing", diagnostics[1].Message);
        Assert.Contains("'[sym]' does not exist", diagnostics[2].Message);
        Assert.Contains("'\"[sym]\"' does not exist", diagnostics[3].Message);
    }

    [Fact]
    public void SameNamedUniqueSymbolsInTwoScopesRemainUnrelatedThroughReturnType()
    {
        const string source = """
            export {};

            function makeFirst() {
              const sym: unique symbol = Symbol();
              const value = { [sym]: 1 };
              return value;
            }

            function makeSecond() {
              const sym: unique symbol = Symbol();
              const value = { [sym]: "x" };
              return value;
            }

            declare const first: ReturnType<typeof makeFirst>;
            declare const second: ReturnType<typeof makeSecond>;

            export const rejectFirstAsSecond: ReturnType<typeof makeSecond> = first;
            export const rejectSecondAsFirst: ReturnType<typeof makeFirst> = second;
            export const acceptFirst: ReturnType<typeof makeFirst> = first;
            export const acceptSecond: ReturnType<typeof makeSecond> = second;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal(2, diagnostics.Length);
        Assert.Equal([18, 19], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.All(diagnostics, static diagnostic =>
        {
            Assert.Equal(2741, diagnostic.Code);
            Assert.Contains("Property '[sym]' is missing", diagnostic.Message);
        });
    }

    [Fact]
    public void ProvisionalReturnInferencePreservesLocalUniqueSymbolKeys()
    {
        const string source = """
            export {};

            interface StringTarget { "[sym]": number }

            function checkLocalSymbolScope() {
              const sym: unique symbol = Symbol();
              const value = { [sym]: 1 };
              const rejectLocalSymbolAsString: StringTarget = value;
              const acceptLocalObject: typeof value = value;
              return acceptLocalObject;
            }

            function makeOne() {
              const sym: unique symbol = Symbol();
              return { [sym]: 1 };
            }

            const one = makeOne();
            const rejectReturnedSymbolAsString: StringTarget = one;
            const returnedType: ReturnType<typeof makeOne> = one;
            const rejectReturnTypeSymbolAsString: StringTarget = returnedType;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([8, 19, 21], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.All(diagnostics, static diagnostic =>
        {
            Assert.Equal(2741, diagnostic.Code);
            Assert.Contains("Property '\"[sym]\"' is missing", diagnostic.Message);
        });
    }

    [Fact]
    public void OneTypeCanContainBothAStringPropertyAndAUniqueSymbolPropertyWithTheSameText()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;

            interface Both {
              "[sym]": string;
              [sym]: number;
            }

            declare const both: Both;
            export const readString: string = both["[sym]"];
            export const readNumber: number = both[sym];
            export const acceptBoth: Both = { "[sym]": "ok", [sym]: 1 };
            export const rejectMissingSymbol: Both = { "[sym]": "ok" };
            export const rejectMissingString: Both = { [sym]: 1 };
            export const rejectSwapped: Both = { "[sym]": 1, [sym]: "x" };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.Code == 1117);
        Assert.Equal([14, 15, 16, 16], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.Equal([2741, 2741, 2322, 2322], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Property '[sym]' is missing", diagnostics[0].Message);
        Assert.Contains("Property '\"[sym]\"' is missing", diagnostics[1].Message);
    }

    [Fact]
    public void MappedAndUnionOperationsPreserveUniqueSymbolKeys()
    {
        const string source = """
            export {};

            declare const a: unique symbol;
            declare const b: unique symbol;

            interface Source {
              [a]: number;
              "[a]": string;
              [b]: boolean;
            }

            type Mapped = { [K in keyof Source]: Source[K] };
            declare const mapped: Mapped;

            export const okA: number = mapped[a];
            export const okString: string = mapped["[a]"];
            export const okB: boolean = mapped[b];
            export const rejectBAsA: number = mapped[b];
            export const rejectStringAsA: number = mapped["[a]"];
            export const acceptMapped: Mapped = { [a]: 1, "[a]": "x", [b]: true };
            export const rejectMissingB: Mapped = { [a]: 1, "[a]": "x" };

            type UnionKeys = keyof ({ [a]: number } | { [b]: string });
            export const noSharedUniqueSymbolKey: [UnionKeys] extends [never] ? true : false = true;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([18, 19, 21], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.Equal([2322, 2322, 2741], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Property '[b]' is missing", diagnostics[2].Message);
    }

    [Fact]
    public void MappedUnionAcrossTwoScopesKeepsSameDisplayKeysDistinct()
    {
        const string source = """
            export {};

            function makeNumber() {
              const sym: unique symbol = Symbol();
              return { [sym]: 1 };
            }

            function makeString() {
              const sym: unique symbol = Symbol();
              return { [sym]: "x" };
            }

            type NumberShape = ReturnType<typeof makeNumber>;
            type StringShape = ReturnType<typeof makeString>;
            type BothScopes = NumberShape & StringShape;
            type MappedBoth = { [K in keyof BothScopes]: BothScopes[K] };
            type UnionKeys = keyof (NumberShape | StringShape);

            export const noCommonSameDisplayKey: [UnionKeys] extends [never] ? true : false = true;

            declare const mapped: MappedBoth;
            export const asNumberShape: NumberShape = mapped;
            export const asStringShape: StringShape = mapped;
            export const rejectMissingSecondScope: MappedBoth = mapped as NumberShape;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal(24, diagnostic.Line);
        Assert.Equal(2741, diagnostic.Code);
        Assert.Contains("Property '[sym]' is missing", diagnostic.Message);
    }

    [Fact]
    public void ClassInstancePropertiesUseTheSamePropertyKeyIdentity()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;

            class Both {
              "[sym]": string = "x";
              [sym]: number = 1;
            }

            declare const both: Both;
            const readString: string = both["[sym]"];
            const readNumber: number = both[sym];
            const acceptBoth: Both = { "[sym]": "x", [sym]: 1 };
            const rejectMissingSymbol: Both = { "[sym]": "x" };
            const rejectMissingString: Both = { [sym]: 1 };
            const rejectSwapped: Both = { "[sym]": 1, [sym]: "x" };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([14, 15, 16, 16], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.Equal([2741, 2741, 2322, 2322], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Property '[sym]' is missing", diagnostics[0].Message);
        Assert.Contains("Property '\"[sym]\"' is missing", diagnostics[1].Message);
    }

    [Fact]
    public void CrossFileAliasesPreserveTheDeclaringSymbolIdentity()
    {
        const string symbolsA = """
            export declare const sym: unique symbol;
            export interface A { [sym]: number }
            export type AliasA = A;
            """;
        const string symbolsB = """
            export declare const sym: unique symbol;
            export interface B { [sym]: string }
            export type AliasB = B;
            """;
        const string index = """
            import { sym as aSym, type AliasA } from "./symbols-a";
            import { sym as bSym, type AliasB } from "./symbols-b";

            declare const a: AliasA;
            declare const b: AliasB;

            export const rejectAAsB: AliasB = a;
            export const rejectBAsA: AliasA = b;
            export const acceptA: AliasA = { [aSym]: 1 };
            export const rejectBKeyForA: AliasA = { [bSym]: 1 };
            export const rejectStringForA: AliasA = { "[sym]": 1 };
            export const acceptAliasSource: AliasA = a;

            export const acceptAliasedSymbol: typeof aSym = aSym;
            export const rejectAliasedSymbolAsOther: typeof bSym = aSym;
            type MappedA = { [K in keyof AliasA]: AliasA[K] };
            declare const mappedA: MappedA;
            export const acceptMappedA: MappedA = { [aSym]: 1 };
            export const rejectStringMappedA: AliasA = { "[sym]": 1 };
            export const rejectMappedAAsB: AliasB = mappedA;
            """;

        var diagnostics = CompileProject(
            ("symbols-a.ts", symbolsA),
            ("symbols-b.ts", symbolsB),
            ("index.ts", index));
        var indexDiagnostics = diagnostics.Where(static diagnostic => diagnostic.Path == "index.ts").ToArray();
        Assert.Equal([7, 8, 10, 11, 15, 19, 20], indexDiagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.Equal([2741, 2741, 2353, 2353, 2322, 2353, 2741], indexDiagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
    }

    [Fact]
    public void ExplicitSymbolAnnotationsAndMutableDeclarationsStayPlainSymbol()
    {
        const string source = """
            export {};

            declare const other: symbol;

            const inferred = Symbol();
            const annotated: symbol = Symbol();
            let mutable = Symbol();

            const rejectInferredFromSymbol: typeof inferred = other;
            const acceptAnnotatedFromSymbol: typeof annotated = other;
            const acceptMutableFromSymbol: typeof mutable = other;
            const acceptInferredSelf: typeof inferred = inferred;

            function checkLocal() {
              const localInferred = Symbol();
              const localAnnotated: symbol = Symbol();
              let localMutable = Symbol();
              const rejectLocalInferred: typeof localInferred = other;
              const acceptLocalAnnotated: typeof localAnnotated = other;
              const acceptLocalMutable: typeof localMutable = other;
              return { localInferred, localAnnotated, localMutable };
            }

            declare const makeLocal: typeof checkLocal;
            const localResult = makeLocal();
            const rejectReturnedInferredFromSymbol: typeof localResult.localInferred = other;
            const acceptReturnedAnnotatedFromSymbol: typeof localResult.localAnnotated = other;
            const acceptReturnedMutableFromSymbol: typeof localResult.localMutable = other;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([9, 18], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void UniqueSymbolDestructuringUsesSymbolIndexSignatureValueTypes()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;
            declare const source: { [key: symbol]: number };

            const { [sym]: value } = source;
            const acceptNumber: number = value;
            const rejectString: string = value;

            declare const intersection: { [key: symbol]: number } & { marker: string };
            const { [sym]: intersectionValue } = intersection;
            const acceptIntersectionNumber: number = intersectionValue;
            const rejectIntersectionString: string = intersectionValue;

            declare const exact: { [sym]: string } & { [key: symbol]: number | string };
            const { [sym]: exactValue } = exact;
            const acceptExactString: string = exactValue;
            const rejectExactNumber: number = exactValue;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([8, 13, 18], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void MergedInterfacesTrackOwnMembersByKeyIdentity()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;

            interface Base {
              [sym]: number;
            }

            interface Derived extends Base {
              "[sym]": string;
            }

            interface Derived {
              [sym]: 1;
            }

            declare const derived: Derived;
            const acceptExactSymbolValue: 1 = derived[sym];
            const acceptStringValue: string = derived["[sym]"];
            const rejectSymbolAsString: string = derived[sym];

            interface StringBase {
              "[sym]": number;
            }

            interface StringDerived extends StringBase {
              [sym]: string;
            }

            interface StringDerived {
              "[sym]": 1;
            }

            declare const stringDerived: StringDerived;
            const acceptExactStringValue: 1 = stringDerived["[sym]"];
            const acceptSymbolValue: string = stringDerived[sym];
            const rejectStringAsSymbol: symbol = stringDerived["[sym]"];
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([20, 37], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void TupleUnionLengthUsesTupleMetadataAndNarrowsMatchingTuplePaths()
    {
        const string source = """
            export {};

            type Basic = [string[], string[]] | [string[]];
            declare const basic: Basic;

            const width: 1 | 2 = basic.length;
            const rejectWidth: 1 = basic.length;
            if (basic.length === 2) {
              const acceptStash: string[] = basic[1];
              const rejectStash: number = basic[1];
            } else {
              const acceptOnly: string = basic[0][0];
              const rejectOnly: number = basic[0][0];
            }

            type RouterRoute = { path: string };
            type Result<T> = [[T, Record<string, number>][], string[]] | [[T, Record<string, string>][]];
            declare const result: Result<[unknown, RouterRoute]>;
            const resultWidth: 1 | 2 = result.length;
            if (result.length === 2) {
              const stash = result[1];
              const paramIndex = result[0][0][1]["id"];
              const value = stash[paramIndex];
              const acceptString: string = value;
              const rejectNumber: number = value;
              const rejectIndexAsString: string = paramIndex;
            } else {
              const params = result[0][0][1];
              const value = params["id"];
              const acceptString: string = value;
              const rejectNumber: number = value;
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([7, 10, 13, 25, 26, 31], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void WritingANestedTupleElementDoesNotNarrowItsParentUnion()
    {
        const string source = """
            export {};

            declare const stash: unique symbol;
            type Context = [number];
            type NodeObject = {
              [stash]:
                | [number, unknown[][], unknown[] | undefined, [Context, Function, NodeObject]]
                | [number, unknown[][]];
            };

            declare const child: NodeObject;

            function writeTwoThenThree(oldChild: NodeObject) {
              oldChild[stash][2] = child[stash][2] || [];
              oldChild[stash][3] = child[stash][3];
            }

            function writeTwoThenReadThree(oldChild: NodeObject) {
              oldChild[stash][0] = child[stash][0];
              oldChild[stash][2] = [];
              const value = oldChild[stash][3];
              const acceptUnion: [Context, Function, NodeObject] | undefined = value;
              const rejectNarrow: [Context, Function, NodeObject] = value;
            }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal(23, diagnostic.Line);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("undefined", diagnostic.Message);
    }

    [Fact]
    public void UniqueSymbolObjectLiteralKeysRespectStringAndSymbolIndexSignatures()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;
            declare const other: unique symbol;

            const acceptStringIndex: { [key: string]: number } = { [sym]: 1 };
            const acceptStringMember: { [key: string]: number } = { sym: 2 };
            const acceptBothDomains: { [key: string]: number; [key: symbol]: number } = { sym: 2, [sym]: 1 };
            const acceptSymbolIndex: { [key: symbol]: number } = { [sym]: 1 };
            const acceptRecordSymbol: Record<symbol, string> = { [sym]: "ok" };

            let assigned: { [key: symbol]: number };
            assigned = { [sym]: 1 };
            function take(value: { [key: symbol]: number }) {}
            take({ [sym]: 1 });
            function ret(): { [key: symbol]: number } { return { [sym]: 1 }; }
            const nested: { value: { [key: string]: number } } = { value: { [sym]: 1 } };

            const rejectRecordValue: Record<symbol, string> = { [sym]: 1 };
            const rejectSymbolValue: { [key: symbol]: string } = { [sym]: 1 };
            const rejectWrongStringMember: { [key: string]: number; [key: symbol]: number } = { sym: "bad", [sym]: 1 };
            const rejectWrongSymbolMember: { [key: string]: number; [key: symbol]: number } = { sym: 2, [sym]: "bad" };
            const rejectStringKeyInSymbolIndex: { [key: symbol]: number } = { sym: 2 };
            const rejectOtherSymbol: { [sym]: number } = { [other]: 1 };
            const rejectStringLiteralKey: { [sym]: number } = { "[sym]": 1 };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([19, 20, 21, 22, 23, 24, 25], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.Equal([2322, 2322, 2322, 2322, 2353, 2353, 2353], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Type 'number' is not assignable to type 'string'", diagnostics[0].Message);
        Assert.Contains("Type 'number' is not assignable to type 'string'", diagnostics[1].Message);
        Assert.Contains("Type 'string' is not assignable to type 'number'", diagnostics[2].Message);
        Assert.Contains("Type 'string' is not assignable to type 'number'", diagnostics[3].Message);
        Assert.Contains("'sym' does not exist", diagnostics[4].Message);
        Assert.Contains("'[other]' does not exist", diagnostics[5].Message);
        Assert.Contains("'\"[sym]\"' does not exist", diagnostics[6].Message);
    }

    [Fact]
    public void UniqueSymbolObjectLiteralMethodsUseIndexSignatureContext()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;

            const acceptSymbolMethod: { [key: symbol]: () => number } = { [sym]() { return 1; } };
            const acceptStringMethod: { [key: string]: () => number } = { [sym]() { return 1; } };
            const acceptSymbolGetter: { [key: symbol]: number } = { get [sym]() { return 1; } };
            const acceptStringGetter: { [key: string]: number } = { get [sym]() { return 1; } };
            const acceptSymbolFunctionProperty: { [key: symbol]: () => number } = { [sym]: () => 1 };
            const acceptStringFunctionProperty: { [key: string]: () => number } = { [sym]: () => 1 };

            const rejectWrongSymbolMethod: { [key: symbol]: (value: string) => number } = { [sym](value: number) { return value; } };
            const rejectStringMethodInSymbolIndex: { [key: symbol]: () => number } = { sym() { return 1; } };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([12, 13], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.Equal([2322, 2353], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("(value: number) => number", diagnostics[0].Message);
        Assert.Contains("(value: string) => number", diagnostics[0].Message);
        Assert.Contains("'sym' does not exist", diagnostics[1].Message);
    }

    [Fact]
    public void NestedUniqueSymbolDestructuringReportsExcessProperties()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;

            const { [sym]: { absent = 1 } } = { [sym]: { present: 2 } };
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((5, 46, 2353), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Object literal may only specify known properties, and 'present' does not exist in type '{ absent?: 1 | undefined; }'.",
            diagnostic.Message);

        var asserted = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare const sym: unique symbol;
            const { [sym]: { absent = 1 } } = ({ [sym]: { present: 2 } } as const);
            """));
        Assert.Equal((3, 47, 2353), (asserted.Line, asserted.Column, asserted.Code));
        Assert.Equal(diagnostic.Message, asserted.Message);

        const string scopedAndDeepSource = """
            export {};

            declare const sym: unique symbol;
            declare const other: unique symbol;

            const { outer: { [sym]: { absent: outerAbsent = 1 } } } = {
              outer: { [sym]: { present: 2 } }
            };

            function local() {
              const { [sym]: { inner: { missing: localMissing = 1 } } } = {
                [sym]: { inner: { present: 2 } }
              };
            }

            const { [sym]: { [other]: { absent: deepAbsent = 1 } } } = {
              [sym]: { [other]: { present: 2 } }
            };
            """;

        var nested = TestCompiler.CompileDiagnosticsWithPositions(scopedAndDeepSource);
        Assert.Equal(
            [(7, 21, 2353), (12, 23, 2353), (17, 23, 2353)],
            nested.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.Equal(
            "Object literal may only specify known properties, and 'present' does not exist in type '{ absent?: 1 | undefined; }'.",
            nested[0].Message);
        Assert.Equal(
            "Object literal may only specify known properties, and 'present' does not exist in type '{ missing?: 1 | undefined; }'.",
            nested[1].Message);
        Assert.Equal(nested[0].Message, nested[2].Message);
    }

    [Fact]
    public void NestedUniqueSymbolDestructuringAcceptsMatchingProperties()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;

            const { [sym]: { absent: matchedAbsent = 1 } } = { [sym]: { absent: 2 } };
            const { [sym]: { present: matchedPresent = 1 } } = { [sym]: { present: 2 } };

            const localSym = Symbol();
            const { [localSym]: { absent: localAbsent = 1 } } = { [localSym]: { absent: 2 } };
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source));
    }

    [Fact]
    public void NestedDestructuringSeparatesStringAndUniqueSymbolPropertyKeys()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;

            const {
              [sym]: { absent = 1 },
              "[sym]": { otherAbsent = 2 }
            } = {
              [sym]: { present: 3 },
              "[sym]": { otherPresent: 4 }
            };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal(
            [(9, 12, 2353), (10, 14, 2353)],
            diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.Equal(
            "Object literal may only specify known properties, and 'present' does not exist in type '{ absent?: 1 | undefined; }'.",
            diagnostics[0].Message);
        Assert.Equal(
            "Object literal may only specify known properties, and 'otherPresent' does not exist in type '{ otherAbsent?: 2 | undefined; }'.",
            diagnostics[1].Message);
    }

    [Fact]
    public void NestedDestructuringDoesNotRecurseIntoMismatchedSymbolKeys()
    {
        var stringSource = TestCompiler.CompileDiagnosticsWithPositions("""
            export {};

            declare const sym: unique symbol;

            const { [sym]: { absent = 1 } } = { "[sym]": { present: 2 } };
            """);
        var stringExcess = Assert.Single(stringSource, static item => item.Code == 2353);
        Assert.Equal((5, 37), (stringExcess.Line, stringExcess.Column));
        Assert.DoesNotContain(stringSource, static item => item.Message.Contains("'present'", StringComparison.Ordinal));

        var symbolSource = TestCompiler.CompileDiagnosticsWithPositions("""
            export {};

            declare const sym: unique symbol;

            const { "[sym]": { absent = 1 } } = { [sym]: { present: 2 } };
            """);
        var symbolExcess = Assert.Single(symbolSource, static item => item.Code == 2353);
        Assert.Equal((5, 39), (symbolExcess.Line, symbolExcess.Column));
        Assert.DoesNotContain(symbolSource, static item => item.Message.Contains("'present'", StringComparison.Ordinal));

        var otherSymbolSource = TestCompiler.CompileDiagnosticsWithPositions("""
            export {};

            declare const sym: unique symbol;
            declare const other: unique symbol;

            const { [sym]: { absent = 1 } } = { [other]: { present: 2 } };
            """);
        var otherSymbolExcess = Assert.Single(otherSymbolSource, static item => item.Code == 2353);
        Assert.Equal((6, 37), (otherSymbolExcess.Line, otherSymbolExcess.Column));
        Assert.DoesNotContain(otherSymbolSource, static item => item.Message.Contains("'present'", StringComparison.Ordinal));
    }

    [Fact]
    public void ObjectRestExcludesOnlyTheSelectedPropertyKey()
    {
        const string source = """
            export {};
            declare const sym: unique symbol;
            interface Both { "[sym]": string; [sym]: number; other: boolean; }
            declare const both: Both;

            const { [sym]: ignoredSymbol, ...afterSymbol } = both;
            const checkAfterSymbol: { "[sym]": string; other: boolean } = afterSymbol;
            const rejectAfterSymbol: { [sym]: number } = afterSymbol;
            const { "[sym]": ignoredString, ...afterString } = both;
            const checkAfterString: { [sym]: number; other: boolean } = afterString;
            const rejectAfterString: { "[sym]": string } = afterString;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([8, 11], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2741, diagnostic.Code));
        Assert.Contains("Property '[sym]' is missing", diagnostics[0].Message);
        Assert.Contains("Property '\"[sym]\"' is missing", diagnostics[1].Message);
    }

    [Fact]
    public void ObjectRestRetainsDistinctKeysWithTheSameDisplayName()
    {
        const string source = """
            export {};
            declare const sym: unique symbol;
            interface Both { other: boolean; "[sym]": string; [sym]: number; }
            declare const both: Both;

            const { other, ...rest } = both;
            const checkBoth: { "[sym]": string; [sym]: number } = rest;
            const checkString: string = rest["[sym]"];
            const checkSymbol: number = rest[sym];
            const rejectString: number = rest["[sym]"];
            const rejectSymbol: string = rest[sym];
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([10, 11], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.Equal([2322, 2322], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostics[0].Message);
        Assert.Equal("Type 'number' is not assignable to type 'string'.", diagnostics[1].Message);
    }

    [Fact]
    public void CrossFileObjectRestRetainsDistinctSameDisplayUniqueSymbols()
    {
        const string symbolsA = """
            export const sym = Symbol();
            export interface A { [sym]: string; }
            """;
        const string symbolsB = """
            export const sym = Symbol();
            export interface B { [sym]: number; }
            """;
        const string index = """
            import { sym as aSym, type A } from "./symbols-a";
            import { sym as bSym, type B } from "./symbols-b";

            interface Both extends A, B { other: boolean; }
            declare const both: Both;

            const { other, ...rest } = both;
            const checkBoth: { [aSym]: string; [bSym]: number } = rest;
            const checkA: string = rest[aSym];
            const checkB: number = rest[bSym];

            const { [aSym]: selectedA, ...afterA } = both;
            const checkSelectedA: string = selectedA;
            const checkAfterA: { [bSym]: number; other: boolean } = afterA;

            const { [bSym]: selectedB, ...afterB } = both;
            const checkSelectedB: number = selectedB;
            const checkAfterB: { [aSym]: string; other: boolean } = afterB;
            """;

        var diagnostics = CompileProject(
            ("symbols-a.ts", symbolsA),
            ("symbols-b.ts", symbolsB),
            ("index.ts", index));
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void InterfaceAndClassDuplicateChecksPreserveUniqueSymbolIdentity()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;

            interface X {
              [sym]: number;
              "typeof sym": string;
            }

            class Y {
              [sym]: number = 1;
              "typeof sym": string = "x";
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source));

        var duplicate = TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare const sym: unique symbol;
            interface X { [sym]: number; [sym]: string }
            """);
        var duplicateDiagnostics = duplicate
            .Where(static diagnostic => diagnostic.Code == 2300)
            .Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code))
            .ToArray();
        Assert.Equal([(3, 15, 2300), (3, 30, 2300)], duplicateDiagnostics);

        var crossFile = CompileProject(
            ("symbols-a.ts", """
                export declare const sym: unique symbol;
                """),
            ("symbols-b.ts", """
                export declare const sym: unique symbol;
                """),
            ("index.ts", """
                import { sym as aSym } from "./symbols-a";
                import { sym as bSym } from "./symbols-b";
                interface Both { [aSym]: number; [bSym]: string }
                declare const both: Both;
                const n: number = both[aSym];
                const s: string = both[bSym];
                """));
        Assert.Empty(crossFile);
    }

    [Fact]
    public void ShadowedLocalSymbolIsNotTreatedAsUniqueSymbolConstructor()
    {
        const string source = """
            export {};

            function Symbol(): symbol { return 0 as any; }
            const x = Symbol();
            const o = { [x]: 1, [x]: 2 };
            type T = { [x]: number; [x]: string };
            const acceptsSymbol: symbol = x;
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source));

        const string shadowedSymbolFor = """
            export {};
            const Symbol = { for: (_key: string): symbol => 0 as any };
            const key = Symbol.for("k");
            const dynamic = { [key]: 1, [key]: 2 };
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(shadowedSymbolFor));

        var globalDuplicate = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            const sym = Symbol();
            const o = { [sym]: 1, [sym]: 2 };
            """));
        Assert.Equal((3, 23, 1117), (globalDuplicate.Line, globalDuplicate.Column, globalDuplicate.Code));
    }

    [Fact]
    public void ShadowedOrAugmentedPlainSymbolMembersRetainDynamicSymbolIndex()
    {
        var shadowed = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare const Symbol: { foo: symbol };
            const o = { [Symbol.foo]: 1 };
            const bad: string = o[Symbol.foo];
            """));
        Assert.Equal((4, 7, 2322), (shadowed.Line, shadowed.Column, shadowed.Code));
        Assert.Equal("Type 'number' is not assignable to type 'string'.", shadowed.Message);

        var shadowedIterator = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare const Symbol: { iterator: symbol };
            const o = { [Symbol.iterator]: 1 };
            const bad: string = o[Symbol.iterator];
            """));
        Assert.Equal((4, 7, 2322), (shadowedIterator.Line, shadowedIterator.Column, shadowedIterator.Code));

        var augmented = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare global {
              interface SymbolConstructor {
                readonly foo: symbol;
              }
            }
            const o = { [Symbol.foo]: 1 };
            const bad: string = o[Symbol.foo];
            """));
        Assert.Equal((8, 7, 2322), (augmented.Line, augmented.Column, augmented.Code));
    }

    [Fact]
    public void DeclaredUniqueSymbolMembersRemainNamedObjectKeys()
    {
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            const iterable: Iterable<number> = {
              *[Symbol.iterator](): Generator<number> {
                yield 1;
              },
            };
            """));

        var globalWellKnown = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            const o = { [Symbol.iterator]: 1, [Symbol.iterator]: 2 };
            """));
        Assert.Equal((2, 35, 1117), (globalWellKnown.Line, globalWellKnown.Column, globalWellKnown.Code));

        var shadowedUnique = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare const Symbol: { readonly foo: unique symbol };
            const o = { [Symbol.foo]: 1, [Symbol.foo]: 2 };
            """));
        Assert.Equal((3, 30, 1117), (shadowedUnique.Line, shadowedUnique.Column, shadowedUnique.Code));

        var augmentedUnique = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare global {
              interface SymbolConstructor {
                readonly foo: unique symbol;
              }
            }
            const o = { [Symbol.foo]: 1, [Symbol.foo]: 2 };
            """));
        Assert.Equal((7, 30, 1117), (augmentedUnique.Line, augmentedUnique.Column, augmentedUnique.Code));
    }

    [Fact]
    public void NestedDestructuringRestKeepsOuterExcessPropertyCheck()
    {
        const string source = """
            export {};
            declare const sym: unique symbol;
            const { [sym]: { keep, ...innerRest } } = { [sym]: { keep: 1 }, "[sym]": 2 };
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((3, 65, 2353), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains("'\"[sym]\"' does not exist", diagnostic.Message);

        const string accepted = """
            export {};
            declare const sym: unique symbol;
            const { [sym]: { keep, ...innerRest } } = { [sym]: { keep: 1, extra: 2 } };
            const { [sym]: { ...onlyRest } } = { [sym]: { anything: 1 } };
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(accepted));
    }

    [Fact]
    public void ConditionalInferLooksUpPatternPropertiesByKeyIdentity()
    {
        const string source = """
            export {};

            declare const sym: unique symbol;
            type P<T> = T extends { [sym]: infer U } ? U : never;
            type PS<T> = T extends { "[sym]": infer U } ? U : never;
            type B = { "[sym]": string; [sym]: number };

            const inferredNumber: P<B> = 1;
            const inferredString: PS<B> = "x";
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source));

        var wrong = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare const sym: unique symbol;
            type P<T> = T extends { [sym]: infer U } ? U : never;
            type B = { "[sym]": string; [sym]: number };
            const wrong: P<B> = "x";
            """));
        Assert.Equal((5, 7, 2322), (wrong.Line, wrong.Column, wrong.Code));
        Assert.Contains("Type 'string' is not assignable to type 'number'", wrong.Message);
    }

    [Fact]
    public void SpreadIntersectionRetainsDistinctSameDisplayPropertyKeys()
    {
        const string source = """
            export {};
            declare const sym: unique symbol;
            type Both = { [sym]: number } & { "[sym]": string };
            declare const both: Both;
            const spread = { ...both };
            const okNumber: number = spread[sym];
            const okString: string = spread["[sym]"];
            const checkBoth: { [sym]: number; "[sym]": string } = spread;
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source));

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            export {};
            declare const sym: unique symbol;
            type Both = { [sym]: number } & { "[sym]": string };
            declare const both: Both;
            const spread = { ...both };
            const wrongNumber: string = spread[sym];
            const wrongString: number = spread["[sym]"];
            """);
        Assert.Equal([6, 7], diagnostics.Select(static diagnostic => diagnostic.Line).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Equal((7, 2322), (diagnostic.Column, diagnostic.Code)));
        Assert.Equal(
            ["Type 'number' is not assignable to type 'string'.", "Type 'string' is not assignable to type 'number'."],
            diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());

        var crossFile = CompileProject(
            ("a.ts", """
                export const sym = Symbol();
                export interface A { [sym]: string }
                """),
            ("b.ts", """
                export const sym = Symbol();
                export interface B { [sym]: number }
                """),
            ("index.ts", """
                import { sym as aSym, type A } from "./a";
                import { sym as bSym, type B } from "./b";
                declare const both: A & B;
                const spread = { ...both };
                const fromA: string = spread[aSym];
                const fromB: number = spread[bSym];
                """));
        Assert.Empty(crossFile);
    }

    private static (string Path, int Line, int Column, int Code, string Message)[] CompileProject(
        params (string Path, string Content)[] files)
    {
        var compilerOptions = new Dictionary<string, object?>
        {
            ["target"] = "es2022",
            ["module"] = "esnext",
            ["moduleResolution"] = "bundler",
            ["strict"] = true,
            ["noEmit"] = true,
            ["skipLibCheck"] = true,
        };
        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = compilerOptions,
            ["files"] = files.Select(static file => file.Path).ToArray(),
        });
        using var project = TemporaryProject.Create(config, files);
        var result = Compiler.CompileProject(ProjectLoader.Load(project.Directory), emit: false);
        return result.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ThenBy(static diagnostic => diagnostic.Code)
            .Select(diagnostic =>
            {
                var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                return (Path.GetFileName(diagnostic.FilePath), position.Line + 1, position.Character + 1, diagnostic.Code, diagnostic.Message);
            })
            .ToArray();
    }

    private sealed class TemporaryProject(string directory) : IDisposable
    {
        public string Directory { get; } = directory;

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-tests", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (path, content) in files)
            {
                var target = Path.Combine(directory, path);
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, content);
            }

            return new TemporaryProject(directory);
        }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
