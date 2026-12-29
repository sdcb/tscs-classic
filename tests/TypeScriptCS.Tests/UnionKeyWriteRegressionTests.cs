namespace TypeScriptCS.Tests;

/// <summary>
/// Behavioral probes pinned to typescript-go getIndexedAccessTypeOrUndefined and
/// getPropertyTypeForIndexType: union-key reads project a union, while writes resolve each
/// key through the declared write type and intersect the results.
/// </summary>
public sealed class UnionKeyWriteRegressionTests
{
    [Fact]
    public void UnionKeyWritesIntersectWhileReadsUnionAndPreserveExplicitUndefined()
    {
        const string source = """
            interface Hom { a?: string; b?: string; }
            interface Explicit { a?: string | undefined; b?: string | undefined; }
            interface Hetero { a?: string; b?: number; }
            interface Mixed { a?: string; b?: string | undefined; }
            declare const hom: Hom;
            declare const explicit: Explicit;
            declare const hetero: Hetero;
            declare const mixed: Mixed;
            declare let key: "a" | "b";
            hom[key] = undefined;
            hom[key] = "x";
            hom[key] = 1;
            const homRead: string = hom[key];
            const homReadOk: string | undefined = hom[key];
            explicit[key] = undefined;
            explicit[key] = "x";
            mixed[key] = undefined;
            mixed[key] = "x";
            hetero[key] = undefined;
            hetero[key] = "x";
            hetero[key] = 1;
            """;

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(10, 2322), (12, 2322), (13, 2322), (17, 2322), (19, 2322), (20, 2322), (21, 2322)],
            exact.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Equal("Type 'undefined' is not assignable to type 'string'.", exact[0].Message);
        Assert.Equal("Type 'undefined' is not assignable to type 'never'.", exact[4].Message);

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(12, 2322), (13, 2322), (20, 2322), (21, 2322)],
            strict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
    }

    [Fact]
    public void ExactOptionalUnionWritesCoverMappedIndexSignatureAndReadonlyKeys()
    {
        const string source = """
            interface Hom { a?: string; b?: string; }
            type PartialHom = Partial<{ a: string; b: string }>;
            type Mapped = { [K in "a" | "b"]?: K extends "a" ? string : number };
            interface IndexOnly { [key: string]: string; }
            interface ReadonlyHom { readonly a?: string; readonly b?: string; }
            declare const hom: Hom;
            declare const partial: PartialHom;
            declare const mapped: Mapped;
            declare const indexed: IndexOnly;
            declare const readonlyHom: ReadonlyHom;
            declare let key: "a" | "b";
            hom["a"] = undefined;
            hom[key] = undefined;
            hom[key] = "x";
            partial[key] = undefined;
            partial[key] = "x";
            mapped[key] = undefined;
            mapped[key] = "x";
            mapped[key] = 1;
            indexed[key] = undefined;
            indexed[key] = "x";
            readonlyHom[key] = "x";
            """;

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [
                (12, 2322), (13, 2322), (15, 2322), (17, 2322), (18, 2322), (19, 2322),
                (20, 2322), (22, 2540), (22, 2540),
            ],
            exact.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Contains("read-only property", exact[7].Message, StringComparison.Ordinal);

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(18, 2322), (19, 2322), (20, 2322), (22, 2540), (22, 2540)],
            strict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
    }

    [Fact]
    public void GenericUnionKeyWritesResolveSafeConstraintsAndKeepUnsafeCasesRejected()
    {
        const string source = """
            interface Hom { a?: string; b?: string; }
            interface Explicit { a?: string | undefined; b?: string | undefined; }
            function writeHom<K extends keyof Hom>(obj: Hom, key: K): void {
              obj[key] = undefined;
              obj[key] = "x";
              obj[key] = 1;
            }
            function writeExplicit<K extends keyof Explicit>(obj: Explicit, key: K): void {
              obj[key] = undefined;
              obj[key] = "x";
            }
            function writeSame<T extends Hom, K extends keyof T>(obj: T, key: K, value: T[K]): void {
              obj[key] = value;
            }
            function writeUnsafe<T extends Hom, K extends keyof T>(obj: T, key: K): void {
              obj[key] = "x";
              obj[key] = undefined;
            }
            """;

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(4, 2322), (6, 2322), (16, 2322), (17, 2322)],
            exact.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Contains("T[K]", exact[2].Message, StringComparison.Ordinal);
        Assert.Contains("T[K]", exact[3].Message, StringComparison.Ordinal);

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(6, 2322), (16, 2322), (17, 2322)],
            strict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
    }

    [Fact]
    public void CompoundAssignmentsUseUnionWriteTargetsAndExactOptionalRules()
    {
        const string source = """
            interface Numbers { a?: number; b?: number; }
            interface Hetero { a?: number; b?: string; }
            interface Explicit { a?: number | undefined; b?: number | undefined; }
            declare const numbers: Numbers;
            declare const hetero: Hetero;
            declare const explicit: Explicit;
            declare let key: "a" | "b";
            numbers[key] += 1;
            numbers[key] += undefined;
            numbers[key] -= 1;
            hetero[key] += 1;
            hetero[key] += "x";
            explicit[key] += 1;
            numbers[key] ??= undefined;
            numbers.a ??= undefined;
            """;

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(9, 18050), (11, 2322), (12, 2322), (13, 2532), (14, 2322), (15, 2412)],
            exact.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [
                (8, 2532), (9, 2532), (9, 18050), (10, 2532), (11, 2532),
                (12, 2322), (13, 2532),
            ],
            strict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
    }

    [Fact]
    public void FailedExactUnionWriteStillNarrowsSubsequentReadsLikeOracle()
    {
        const string source = """
            export {};
            interface Hetero { a?: string; b?: number; }
            declare const hetero: Hetero;
            declare let key: "a" | "b";
            hetero[key] = 1;
            const readAsNumber: number = hetero[key];
            const readAsUnion: string | number = hetero[key];
            """;

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        var diagnostic = Assert.Single(exact);
        Assert.Equal((5, 2322), (diagnostic.Line, diagnostic.Code));
        Assert.Equal("Type '1' is not assignable to type 'never'.", diagnostic.Message);
    }

    [Fact]
    public void GenericSelfAssignmentAndIntersectionKeyWritesFollowBaseConstraints()
    {
        const string source = """
            export {};

            interface Base {
              a: number;
              b: number;
            }

            declare const map: { [key: string]: number };

            function copy<T extends Base, K extends keyof T>(obj: T, key: K) {
              obj[key] = obj[key];
            }

            function putIntersection<K>(map: { [key: string]: number }, key: K & string) {
              map[key] = 1;
              map[key] = "x";
            }

            function putLiteral<T extends Base, K extends "a">(obj: T, key: K) {
              obj[key] = 1;
              obj[key] = "x";
            }

            function putUnsafe<T extends Base, K extends keyof T>(obj: T, key: K) {
              obj[key] = 1;
              obj[key] = "x";
            }

            type RecordBase = Record<string, string>;

            function copyRecord<T extends RecordBase, K extends keyof T>(obj: T, key: K) {
              obj[key] = obj[key];
            }
            """;

        (int Line, int Code)[] expected =
        [
            (16, 2322),
            (21, 2322),
            (25, 2322),
            (26, 2322),
        ];

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            expected,
            strict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Contains("T[K]", strict[2].Message, StringComparison.Ordinal);
        Assert.Contains("T[K]", strict[3].Message, StringComparison.Ordinal);

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            expected,
            exact.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Contains("T[K]", exact[2].Message, StringComparison.Ordinal);
        Assert.Contains("T[K]", exact[3].Message, StringComparison.Ordinal);
    }
}
