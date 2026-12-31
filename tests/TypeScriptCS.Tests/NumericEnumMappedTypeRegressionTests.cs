namespace TypeScriptCS.Tests;

public sealed class NumericEnumMappedTypeRegressionTests
{
    [Fact]
    public void OriginalNumericEnumMappedTypeHasNoDiagnostics()
    {
        const string source = """
            // Repro from #31771

            enum E1 { ONE, TWO, THREE }
            declare enum E2 { ONE, TWO, THREE }

            type Bins1 = { [k in E1]?: string; }
            type Bins2 = { [k in E2]?: string; }

            const b1: Bins1 = {};
            const b2: Bins2 = {};

            const e1: E1 = E1.ONE;
            const e2: E2 = E2.ONE;

            b1[1] = "a";
            b1[e1] = "b";

            b2[1] = "a";
            b2[e2] = "b";

            declare function val(): number;

            enum N1 { A = val(), B = val() }
            enum N2 { C = val(), D = val() }

            type T1 = { [K in N1 | N2]: K };

            declare enum E { ONE, TWO, THREE = 'x' }
            const e: E = E.ONE;
            const x: E.ONE = e;
            void b1; void b2; void x;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2015", strict: true));
    }

    [Fact]
    public void LiteralNumericEnumMappedKeysExposeFiniteValueProperties()
    {
        const string source = """
            enum E1 { ONE, TWO, THREE }
            type Bins = { [k in E1]?: string };
            declare const bins: Bins;
            bins[0] = "a";
            bins["1"] = "b";
            bins[E1.TWO] = "c";
            const good: string | undefined = bins[2];
            const bad: number = bins[0];
            void good; void bad;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithLineCode(source, target: "es2015", strict: true);
        Assert.Equal([(8, 2322, "Type 'string' is not assignable to type 'number'.")], diagnostics);
    }

    [Fact]
    public void AmbientNumericEnumMappedUsesNumericIndexSignature()
    {
        const string source = """
            declare enum E2 { ONE, TWO, THREE }
            type Bins = { [k in E2]?: string };
            declare const bins: Bins;
            bins[0] = "a";
            bins[3] = "x";
            const good: string | undefined = bins[5];
            const bad: number = bins[0];
            void good; void bad;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithLineCode(source, target: "es2015", strict: true);
        Assert.Equal([(7, 2322, "Type 'string' is not assignable to type 'number'.")], diagnostics);
    }

    [Fact]
    public void ComputedEnumUnionMappedMergesNumericIndexValues()
    {
        const string source = """
            declare function val(): number;
            enum N1 { A = val(), B = val() }
            enum N2 { C = val(), D = val() }
            type T1 = { [K in N1 | N2]: K };
            declare const t1: T1;
            const good: N1 | N2 = t1[0];
            const bad: N1 = t1[0];
            void good; void bad;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithLineCode(source, target: "es2015", strict: true);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((7, 2322), (diagnostic.Line, diagnostic.Code));
        Assert.Contains("is not assignable to type 'N1'.", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("Type 'N2.C' is not assignable to type 'N1'.", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateEnumMappedPropertiesMergeTheirIterationKeys()
    {
        const string source = """
            enum Keys { A = 1, B = 1, C = 2 }
            type M = { [K in Keys]: K };
            declare const m: M;
            const good: Keys.A = m[1];
            const bad: Keys.C = m[1];
            void good; void bad;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithLineCode(source, target: "es2015", strict: true);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 2322), (diagnostic.Line, diagnostic.Code));
        Assert.Contains("Keys.C", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RemappedDuplicateDestinationPreservesUnionValue()
    {
        const string source = """
            type M = { [K in "a" | "b" as "same"]: K };
            declare const m: M;
            const good: "a" | "b" = m.same;
            const bad: "a" = m.same;
            void good; void bad;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015", strict: true));
        Assert.Equal((4, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Type '\"a\" | \"b\"' is not assignable to type '\"a\"'.\n  Type '\"b\"' is not assignable to type '\"a\"'.",
            diagnostic.Message);
    }

    [Fact]
    public void AmbientMixedEnumFlowNarrowsOnlyCompatibleMembers()
    {
        const string source = """
            declare enum E { ONE, TWO, THREE = 'x' }
            declare const value: E;
            const bad: E.ONE = value;
            const assigned: E = E.ONE;
            const good: E.ONE = assigned;
            const other: E = E.TWO;
            const wrong: E.ONE = other;
            void bad; void good; void wrong;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithLineCode(source, target: "es2015", strict: true);
        Assert.Equal([(3, 2322), (7, 2322)], diagnostics.Select(static item => (item.Line, item.Code)).ToArray());
    }

    [Fact]
    public void ComputedEnumKeyPreservesConstructorExemptionAndOutsideReadonlyNegative()
    {
        const string source = """
            enum E { A = 'a' }
            class C {
              readonly [E.A]: boolean = false;
              constructor() {
                this[E.A] = true;
              }
            }
            interface I { readonly [E.A]: boolean }
            declare const i: I;
            i[E.A] = true;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015", strict: true));
        Assert.Equal((10, 3, 2540), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
    }

    [Fact]
    public void EnumMemberPropertyReferencesResolveFiniteMappedKeys()
    {
        const string source = """
            enum E { A = 1, B = E.A }
            type M = { [K in E]: K };
            type O = { [K in E]?: K };
            const good: M = { 1: E.A };
            const goodB: M = { 1: E.B };
            const optional: O = {};
            const bad: M = { 1: 2 };
            const missing: M = {};
            const badOptional: O = { 1: 2 };
            void good; void goodB; void optional; void bad; void missing; void badOptional;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015", strict: true);
        Assert.Equal(
            [(7, 18, 2322), (8, 7, 2741), (9, 26, 2322)],
            diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.Equal(
            "Property '1' is missing in type '{}' but required in type 'M'.",
            diagnostics[1].Message);
    }

    [Fact]
    public void ConstVariableEnumMembersResolveFiniteMappedKeys()
    {
        const string source = """
            const V = 1;
            enum E { A = V }
            type M = { [K in E]: K };
            const good: M = { 1: E.A };
            const bad: M = { 1: 2 };
            const missing: M = {};
            void good; void bad; void missing;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015", strict: true);
        Assert.Equal(
            [(5, 18, 2322), (6, 7, 2741)],
            diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.Equal(
            "Property '1' is missing in type '{}' but required in type 'M'.",
            diagnostics[1].Message);
    }

    [Fact]
    public void UnknownComputedMappedMembersRemainNumericIndexSignature()
    {
        const string source = """
            declare function val(): number;
            enum N { A = val() }
            type M = { [K in N]: K };
            declare const m: M;
            m[0] = N.A;
            m[1] = 1;
            const empty: M = {};
            void m; void empty;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2015", strict: true));
    }

    [Fact]
    public void CrossEnumMemberReferencesResolveFiniteMappedKeys()
    {
        const string source = """
            enum E { A = 1 }
            enum F { X = E.A }
            enum G { Y = E["A"] }
            type M = { [K in F]: K };
            type N = { [K in G]: K };
            const goodM: M = { 1: F.X };
            const goodN: N = { 1: G.Y };
            const badM: M = { 1: 2 };
            const missingM: M = {};
            const badN: N = { 1: 2 };
            const missingN: N = {};
            void goodM; void goodN; void badM; void missingM; void badN; void missingN;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015", strict: true);
        Assert.Equal(
            [(8, 19, 2322), (9, 7, 2741), (10, 19, 2322), (11, 7, 2741)],
            diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.All(
            diagnostics.Where(static item => item.Code == 2741),
            static item => Assert.Contains("Property '1' is missing", item.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void NamespaceConstMemberReferencesResolveFiniteMappedKeys()
    {
        const string source = """
            namespace NS { export const X = 2; }
            enum E { Y = NS.X, Z }
            type M = { [K in E]: K };
            const good: M = { 2: E.Y, 3: E.Z };
            const badKey: M = { 2: E.Y, 3: E.Z, 4: E.Z };
            const missing: M = {};
            void good; void badKey; void missing;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015", strict: true);
        Assert.Equal(
            [(5, 37, 2353), (6, 7, 2739)],
            diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.Equal(
            "Type '{}' is missing the following properties from type 'M': 2, 3",
            diagnostics[1].Message);
    }
}
