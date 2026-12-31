namespace TypeScriptCS.Tests;

public sealed class IndexGuardD1231RegressionTests
{
    [Fact]
    public void BrandedIntersectionsResolveValidIndexesWithoutTs7053()
    {
        const string source = """
            type Id = number & { readonly __id: unique symbol };
            type Key = string & { readonly __key: unique symbol };
            declare const i: Id;
            declare const k: Key;

            declare const a: string[];
            const fromArray = a[i];

            declare const readonlyArray: readonly string[];
            const fromReadonlyArray = readonlyArray[i];

            interface NumericMap { [index: number]: string; }
            interface InheritedMap extends NumericMap {}
            declare const map: InheritedMap;
            const fromInheritedMap = map[i];

            declare class DerivedArray extends Array<string> {}
            interface DerivedArrayInterface extends Array<string> {}
            declare const derivedArray: DerivedArray;
            declare const derivedArrayInterface: DerivedArrayInterface;
            const fromDerivedArray = derivedArray[i];
            const fromDerivedArrayInterface = derivedArrayInterface[i];

            declare const tuple: [string, number];
            const fromTuple = tuple[i];

            declare const stringMap: { [key: string]: string };
            const fromBrandedString = stringMap[k];

            declare const numericMap: { [index: number]: string };
            const fromBrandedNumber = numericMap[i];

            declare const stringIndexWithNumber: { [key: string]: string };
            const fromNumberOnStringIndex = stringIndexWithNumber[i];

            declare const dualSignature: { [key: string]: number; [index: number]: number };
            const fromDualSignature = dualSignature[i];
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void BrandedIntersectionKeysOnUnindexedObjectsReportTs7053()
    {
        const string keySource = """
            type Key = string & { readonly __key: unique symbol };
            declare const k: Key;
            declare const o: { a: string };
            const s = o[k];
            """;
        const string idSource = """
            type Id = number & { readonly __id: unique symbol };
            declare const i: Id;
            declare const o: { a: string };
            const s = o[i];
            """;
        const string numericPropertySource = """
            type Id = number & { readonly __id: unique symbol };
            declare const i: Id;
            declare const o: { 0: string; 1: string };
            const s = o[i];
            """;

        Assert.Equal(
            [(4, 11, 7053,
                "Element implicitly has an 'any' type because expression of type 'Key' can't be used to index type '{ a: string; }'.")],
            TestCompiler.CompileDiagnosticsWithPositions(keySource, strict: true));
        Assert.Equal(
            [(4, 11, 7053,
                "Element implicitly has an 'any' type because expression of type 'Id' can't be used to index type '{ a: string; }'.")],
            TestCompiler.CompileDiagnosticsWithPositions(idSource, strict: true));
        Assert.Equal(
            [(4, 11, 7053,
                "Element implicitly has an 'any' type because expression of type 'Id' can't be used to index type '{ 0: string; 1: string; }'.")],
            TestCompiler.CompileDiagnosticsWithPositions(numericPropertySource, strict: true));
    }

}
