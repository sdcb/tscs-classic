namespace TypeScriptCS.Tests;

public sealed class WeakPrimitiveIntersectionRegressionTests
{
    [Fact]
    public void PrimitiveApparentTypesRelateToWeakTargetIntersectionMembers()
    {
        const string source = """
            type Primitive = null | undefined | string | number | boolean | symbol | bigint;
            type LiteralUnion<LiteralType extends BaseType, BaseType extends Primitive> =
              | LiteralType
              | (BaseType & {_?: never});
            type HttpMethod = LiteralUnion<'get' | 'post' | 'options' | 'trace', string>;
            type NestedHttpMethod = LiteralUnion<HttpMethod, string>;
            declare const text: string;
            declare const count: number;
            const nestedLiteral: NestedHttpMethod = text;
            const literal: HttpMethod = text;
            const intersection: string & {_?: never} = text;
            const reversedIntersection: {_?: never} & string = text;
            const numberIntersection: number & {_?: never} = count;
            const matchingWeakMember: string & {length?: number} = text;
            const disjointOptionalMember: string & {other?: never} = text;
            const nestedWeakProperty: string & {trim?: {a?: number}} = text;
            void nestedLiteral;
            void literal;
            void intersection;
            void reversedIntersection;
            void numberIntersection;
            void matchingWeakMember;
            void disjointOptionalMember;
            void nestedWeakProperty;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(
            source,
            strict: true,
            exactOptionalPropertyTypes: true));
    }

    [Fact]
    public void DirectAndDisjointWeakTargetsRetainTS2559Diagnostics()
    {
        const string source = """
            interface Weak { a?: number; }
            interface Disjoint { other?: never; }
            declare const text: string;
            declare const record: {x: number};
            declare const branded: string & {_?: never};
            const directPrimitive: Weak = text;
            const directObjectDisjoint: Disjoint = record;
            const directLiteralWeak: Weak = 1;
            const reverseDisjoint: Disjoint = branded;
            const reverseString: string = branded;
            void reverseString;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(6, 2559), (7, 2559), (8, 2559), (9, 2559)],
            diagnostics.Select(static item => (item.Line, item.Code)).ToArray());
        Assert.All(diagnostics, static item => Assert.Contains("has no properties in common", item.Message));
    }

    [Fact]
    public void NestedWeakChecksRemainActiveOutsidePrimitiveApparentReentry()
    {
        const string source = """
            interface Weak { a?: number; }
            interface Outer { p?: Weak; }
            declare const wrong: {p: {b: number}};
            const directNested: Outer = wrong;
            void directNested;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((4, 2322), (diagnostic.Line, diagnostic.Code));
        Assert.Contains("has no properties in common", diagnostic.Message);
    }

    [Fact]
    public void RecursiveWeakTargetsStayBoundedAndKeepDirectRejection()
    {
        const string source = """
            type RecursiveWeak = {next?: RecursiveWeak; tag?: never};
            type RecursivePair = {peer?: RecursivePair; value?: number};
            declare const text: string;
            const recursiveIntersection: string & RecursiveWeak = text;
            const pairIntersection: string & RecursivePair = text;
            const recursiveDirect: RecursiveWeak = text;
            void recursiveIntersection;
            void pairIntersection;
            void recursiveDirect;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((6, 2559), (diagnostic.Line, diagnostic.Code));
        Assert.Contains("has no properties in common", diagnostic.Message);
    }

    [Fact]
    public void AnyDefaultInitializerRemovesUndefinedFromAnnotatedDestructuring()
    {
        const string source = """
            type Fetch = (input: Request, init?: RequestInit) => Promise<Response>;
            interface Options { fetch?: Fetch | undefined; }
            const bound = ({fetch = globalThis.fetch.bind(globalThis)}: Options) => ({fetch});
            const explicitlyAny = ({fetch = undefined as any}: Options) => ({fetch});
            const first: {fetch: Fetch} = bound({});
            const second: {fetch: Fetch} = explicitlyAny({});
            void first;
            void second;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(
            source,
            strict: true,
            exactOptionalPropertyTypes: true));
    }

    [Fact]
    public void IntersectionSourceWeakGateUsesMergedStringInterfaceMembers()
    {
        const string source = """
            export {};
            interface String { localWeakMember?: number; }
            declare global {
              interface String { globalWeakMember?: number; }
              interface Object { globalObjectWeakMember?: number; }
            }
            declare const branded: string & {_?: never};
            declare const literal: 'x' & {_?: never};
            const matchMember: {match?: any} = branded;
            const searchMember: {search?: any} = branded;
            const replaceMember: {replace?: any} = branded;
            const splitMember: {split?: any} = branded;
            const atMember: {at?: any} = branded;
            const globalMember: {globalWeakMember?: any} = branded;
            const literalMatchMember: {match?: any} = literal;
            const localMember: {localWeakMember?: any} = branded;
            const disjointMember: {notAStringMember?: never} = branded;
            const globalObjectMember: {globalObjectWeakMember?: any} = branded;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(16, 2559), (17, 2559), (18, 2559)],
            diagnostics.Select(static item => (item.Line, item.Code)).ToArray());
        Assert.All(diagnostics, static item => Assert.Contains("has no properties in common", item.Message));
    }

    [Fact]
    public void IntersectionSourceWeakGateUsesMergedPrimitiveWrapperMembers()
    {
        const string source = """
            export {};

            interface Number { localNumberMember?: number; }
            interface Boolean { localBooleanMember?: number; }
            interface BigInt { localBigIntMember?: number; }
            interface Symbol { localSymbolMember?: number; }

            declare global {
              interface Number { globalNumberMember?: number; }
              interface Boolean { globalBooleanMember?: number; }
              interface BigInt { globalBigIntMember?: number; }
              interface Symbol { globalSymbolMember?: number; }
              interface Object { globalObjectMember?: number; }
            }

            declare const num: number & {_?: never};
            declare const numLit: 1 & {_?: never};
            declare const bool: boolean & {_?: never};
            declare const boolLit: true & {_?: never};
            declare const big: bigint & {_?: never};
            declare const bigLit: 1n & {_?: never};
            declare const sym: symbol & {_?: never};
            declare const uniq: unique symbol;
            declare const uniqBranded: typeof uniq & {_?: never};

            export const numberGlobal: {globalNumberMember?: any} = num;
            export const numberLiteralGlobal: {globalNumberMember?: any} = numLit;
            export const numberBuiltin: {toFixed?: any} = num;
            export const booleanGlobal: {globalBooleanMember?: any} = bool;
            export const booleanLiteralGlobal: {globalBooleanMember?: any} = boolLit;
            export const booleanBuiltin: {valueOf?: any} = bool;
            export const bigIntGlobal: {globalBigIntMember?: any} = big;
            export const bigIntLiteralGlobal: {globalBigIntMember?: any} = bigLit;
            export const bigIntBuiltin: {toString?: any} = big;
            export const symbolGlobal: {globalSymbolMember?: any} = sym;
            export const uniqueSymbolGlobal: {globalSymbolMember?: any} = uniqBranded;
            export const symbolBuiltin: {description?: any} = sym;

            export const numberLocal: {localNumberMember?: any} = num;
            export const booleanLocal: {localBooleanMember?: any} = bool;
            export const bigIntLocal: {localBigIntMember?: any} = big;
            export const symbolLocal: {localSymbolMember?: any} = sym;
            export const numberObject: {globalObjectMember?: any} = num;
            export const booleanDisjoint: {notABooleanMember?: never} = bool;
            export const bigIntDisjoint: {notABigIntMember?: never} = big;
            export const symbolDisjoint: {notASymbolMember?: never} = sym;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [39, 40, 41, 42, 43, 44, 45, 46],
            diagnostics.Select(static item => item.Line).ToArray());
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Line is 40 or 44)
            {
                Assert.Contains(diagnostic.Code, new[] {2322, 2559});
            }
            else
            {
                Assert.Equal(2559, diagnostic.Code);
            }
        }
    }
}
