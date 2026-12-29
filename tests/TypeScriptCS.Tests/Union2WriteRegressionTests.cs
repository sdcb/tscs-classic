namespace TypeScriptCS.Tests;

/// <summary>
/// Pinned typescript-go follow-ups for write-index distribution, generic homomorphic
/// mapped templates, and compound-assignment result precedence.
/// </summary>
public sealed class Union2WriteRegressionTests
{
    [Fact]
    public void GenericIntersectionKeysResolveArrayTupleAndIntersectionWrites()
    {
        const string source = """
            export {};

            declare const arr: number[];
            function setArray<K>(key: K & number) {
              arr[key] = 1;
              arr[key] = "x";
            }

            declare const tuple: [string, number];
            function setTupleLiteral<K>(key: K & 0) {
              tuple[key] = "x";
              tuple[key] = 1;
            }
            function setTupleNumber<K>(key: K & number) {
              tuple[key] = "x";
              tuple[key] = 1;
              tuple[key] = true;
            }

            declare const partialIntersection: { a: number } & { b: string };
            declare const sharedIntersection: { a: number; c: string } & { a: number; b: string };
            declare const indexIntersection: { a: number } & { [key: string]: number };
            function setIntersection<K>(key: K & "a") {
              partialIntersection[key] = 1;
              partialIntersection[key] = "x";
              sharedIntersection[key] = 1;
              sharedIntersection[key] = "x";
              indexIntersection[key] = 1;
              indexIntersection[key] = "x";
            }
            """;

        (int Line, int Code)[] expected =
        [
            (6, 2322),
            (12, 2322),
            (17, 2322),
            (24, 2322),
            (25, 2322),
            (27, 2322),
            (29, 2322),
        ];

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            expected,
            strict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            expected,
            exact.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
    }

    [Fact]
    public void GenericIntersectionKeysDistributeUnionReceiverWrites()
    {
        const string source = """
            export {};

            declare const same: { a: number; c: string } | { a: number; b: string };
            declare const mixed: { a: number } | { a: string };
            declare const arrays: number[] | number[];
            function writeSame<K>(key: K & "a") {
              same[key] = 1;
              same[key] = "x";
            }
            function writeMixed<K>(key: K & "a") {
              mixed[key] = 1;
              mixed[key] = "x";
            }
            function writeArrays<K>(key: K & number) {
              arrays[key] = 1;
              arrays[key] = "x";
            }
            """;

        (int Line, int Code)[] expected =
        [
            (8, 2322),
            (11, 2322),
            (12, 2322),
            (16, 2322),
        ];

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            expected,
            strict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            expected,
            exact.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
    }

    [Fact]
    public void GenericMappedWritesUseTemplatesOptionalityAndDeferredTargets()
    {
        const string source = """
            export {};

            interface H { a?: string; b?: string; }
            type Id<T> = { [P in keyof T]: T[P] };
            type OptStr<T> = { [P in keyof T]?: string };
            type Req<T> = { [P in keyof T]-?: T[P] };

            function partialWrite<T extends H, K extends keyof T>(o: Partial<T>, k: K, v: T[K], p: Partial<T>[K]) {
              o[k] = "x";
              o[k] = undefined;
              o[k] = v;
              o[k] = p;
            }
            function optStrWrite<T extends H, K extends keyof T>(o: OptStr<T>, k: K) {
              o[k] = "x";
              o[k] = 1;
              o[k] = undefined;
            }
            function idWrite<T extends H, K extends keyof T>(o: Id<T>, k: K) {
              o[k] = "x";
              o[k] = undefined;
            }
            function reqWrite<T extends H, K extends keyof T>(o: Req<T>, k: K) {
              o[k] = "x";
              o[k] = undefined;
            }

            type ConcreteMap = { [P in "a" | "b"]?: string };
            function concreteWrite<K extends keyof ConcreteMap>(o: ConcreteMap, k: K) {
              o[k] = "x";
              o[k] = undefined;
            }
            """;

        (int Line, int Code)[] strictExpected =
        [
            (9, 2322),
            (16, 2322),
            (20, 2322),
            (21, 2322),
            (24, 2322),
            (25, 2322),
        ];
        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            strictExpected,
            strict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Contains("T[K]", strict[0].Message, StringComparison.Ordinal);
        Assert.Contains("T[K]", strict[2].Message, StringComparison.Ordinal);

        (int Line, int Code)[] exactExpected =
        [
            (9, 2322),
            (16, 2322),
            (20, 2322),
            (21, 2322),
            (24, 2322),
            (25, 2322),
            (31, 2322),
        ];
        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            exactExpected,
            exact.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
    }

    [Fact]
    public void AnyCompoundAssignmentUsesStringPrecedenceForElementAccess()
    {
        const string source = """
            export {};

            declare const arbitrary: any;
            declare const textHolder: { p: string };
            declare const numberHolder: { p: number };

            const arbitraryPlusString = arbitrary["p"] += "s";
            const checkArbitraryPlusString: number = arbitraryPlusString;
            const stringPlusArbitrary = textHolder["p"] += arbitrary;
            const checkStringPlusArbitrary: number = stringPlusArbitrary;
            const arbitraryPlusNumber = arbitrary["p"] += 1;
            const checkArbitraryPlusNumber: number = arbitraryPlusNumber;
            const numberPlusArbitrary = numberHolder["p"] += arbitrary;
            const checkNumberPlusArbitrary: number = numberPlusArbitrary;
            """;

        (int Line, int Code)[] expected =
        [
            (8, 2322),
            (10, 2322),
        ];

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            expected,
            strict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            expected,
            exact.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
    }
}
