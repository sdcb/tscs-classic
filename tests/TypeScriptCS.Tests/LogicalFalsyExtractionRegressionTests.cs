namespace TypeScriptCS.Tests;

// Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
// internal/checker/checker.go checkBinaryLikeExpression AmpersandAmpersandToken,
// extractDefinitelyFalsyTypes and getDefinitelyFalsyPartOfType.
public sealed class LogicalFalsyExtractionRegressionTests
{
    [Fact]
    public void LogicalAndNarrowsPrimitiveFalsyBranchesAndRejectsStringWidening()
    {
        const string source = """
            declare const text: string;
            declare const count: number;
            declare const flag: boolean;
            declare const big: bigint;

            const fromText: number | "" = text && 1;
            const fromCount: string | 0 = count && "x";
            const fromFlag: string | false = flag && "x";
            const fromBig: string | 0n = big && "x";
            const chained = (text && text.length) || 0;
            const numeric: number = chained + 1;
            void fromText; void fromCount; void fromFlag; void fromBig; void numeric;
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source));

        var rejected = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            declare const text: string;
            declare function takeString(value: string): void;
            takeString((text && text.length) || 0);
            """));
        Assert.Equal((3, 12, 2345), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Equal("Argument of type 'number' is not assignable to parameter of type 'string'.", rejected.Message);
    }

    [Fact]
    public void NonStrictLogicalAndUsesBaseRightTypeAndKeepsInvalidTargetRejected()
    {
        const string source = """
            declare const text: string;
            declare const count: number;
            declare const flag: boolean;
            declare const big: bigint;

            const fromText: number = text && 1;
            const fromCount: string = count && "x";
            const fromFlag: string = flag && "x";
            const fromBig: string = big && "x";
            const chained: number = (text && text.length) || 0;
            void fromText; void fromCount; void fromFlag; void fromBig; void chained;
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source, strict: false));

        var rejected = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            declare const text: string;
            const wrong: string = text && 1;
            void wrong;
            """, strict: false));
        Assert.Equal((2, 7, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Contains("Type 'number' is not assignable to type 'string'.", rejected.Message);
    }

    [Fact]
    public void NonStrictLogicalAndMapsDeferredStringMappingsBeforeFalsyExtraction()
    {
        const string accepted = """
            function f<T extends string>(
              s: string,
              up: Uppercase<T>,
              low: Lowercase<T>,
              cap: Capitalize<T>,
              unc: Uncapitalize<T>,
              union: Uppercase<T> | Lowercase<T>,
              maybe: Uppercase<T> | undefined,
            ) {
              const rUp = s && up;
              const eUp: "" | Uppercase<T> = rUp;
              const rLow = s && low;
              const eLow: "" | Lowercase<T> = rLow;
              const rCap = s && cap;
              const eCap: "" | Capitalize<T> = rCap;
              const rUnc = s && unc;
              const eUnc: "" | Uncapitalize<T> = rUnc;
              const rUnion = s && union;
              const eUnion: "" | Uppercase<T> | Lowercase<T> = rUnion;
              const rMaybe = s && maybe;
              const eMaybe: "" | Uppercase<T> | undefined = rMaybe;
              const asString: string = rUp;
              void eUp; void eLow; void eCap; void eUnc;
              void eUnion; void eMaybe; void asString;
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(accepted, strict: false));

        var rejected = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            function f<T extends string>(s: string, p: Uppercase<T>) {
              const result = s && p;
              const bad: number = result;
              void bad;
            }
            """, strict: false));
        Assert.Equal((3, 9, 2322), (rejected.Line, rejected.Column, rejected.Code));
        Assert.Contains("Type '\"\" | Uppercase<T>' is not assignable to type 'number'.", rejected.Message);

        var chain = string.Join(" && ", Enumerable.Repeat("s", 260)) + " && p";
        var longChain = $$"""
            function f<T extends string>(s: string, p: Uppercase<T>) {
              const result = {{chain}};
              const bad: number = result;
              void bad;
            }
            """;
        var longRejected = Assert.Single(
            TestCompiler.CompileDiagnosticsWithPositions(longChain, strict: false));
        Assert.Equal((3, 9, 2322), (longRejected.Line, longRejected.Column, longRejected.Code));
        Assert.Contains("not assignable to type 'number'.", longRejected.Message);
    }

    [Fact]
    public void NonStrictLogicalAndRemovesSubsumedPrimitiveLiteralsAndUsesEnumBase()
    {
        const string accepted = """
            type ExtendsZero<T> = T extends 0 ? "zero" : "other";
            type ExtendsZeroBig<T> = T extends 0n ? "zero" : "other";
            enum E { A, B }
            function f(s: string, n: number, b: bigint, flag: boolean) {
              const rn = s && n;
              const onlyOther: "other" = null as any as ExtendsZero<typeof rn>;
              const rb = s && b;
              const bigOther: "other" = null as any as ExtendsZeroBig<typeof rb>;
              const rf = s && flag;
              const asBoolean: boolean = rf;
              const enumResult = s && E.A;
              const asEnum: E = enumResult;
              void onlyOther; void bigOther; void asBoolean; void asEnum;
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(accepted, strict: false));

        var zeroRejected = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            function f(s: string, n: number) {
              const result = s && n;
              const bad: 0 = result;
              void bad;
            }
            """, strict: false));
        Assert.Equal((3, 9, 2322), (zeroRejected.Line, zeroRejected.Column, zeroRejected.Code));
        Assert.Contains("Type 'number' is not assignable to type '0'.", zeroRejected.Message);

        var enumRejected = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            enum E { A, B }
            function f(s: string) {
              const result = s && E.A;
              const ok: E = result;
              const bad: string = result;
              void ok; void bad;
            }
            """, strict: false));
        Assert.Equal((5, 9, 2322), (enumRejected.Line, enumRejected.Column, enumRejected.Code));
        Assert.StartsWith("Type 'E' is not assignable to type 'string'.", enumRejected.Message);
    }
}
