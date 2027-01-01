namespace TypeScriptCS.Tests;

public sealed class IntersectionPrimitiveApparentRelationRegressionTests
{
    [Fact]
    public void PrimitiveIntersectionApparentLengthDoesNotBecomeASecondMissingProperty()
    {
        const string source = """
            interface Target { missing: string; length: number }
            declare const s: string & { z: number }
            const t: Target = s
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2741, diagnostic.Code);
        Assert.Equal(
            "Property 'missing' is missing in type 'string & { z: number; }' but required in type 'Target'.",
            diagnostic.Message);
    }

    [Fact]
    public void ExplicitLengthControlStillReportsOnlyTheMissingProperty()
    {
        const string source = """
            interface Target { missing: string; length: number }
            declare const s: { z: number; length: number }
            const t: Target = s
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2741, diagnostic.Code);
        Assert.Equal(
            "Property 'missing' is missing in type '{ z: number; length: number; }' but required in type 'Target'.",
            diagnostic.Message);
    }

    [Fact]
    public void ExplicitRequiredPropertiesAndLengthRemainAssignable()
    {
        const string source = """
            interface Target { missing: string; length: number }
            declare const s: { missing: string; length: number; z: number }
            const t: Target = s
            void t
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void PrimitiveIntersectionApparentLengthBeforeMissingReportsOnlyMissing()
    {
        const string source = """
            interface Target { length: number; missing: string }
            declare const s: string & { z: number }
            const t: Target = s
            """;

        AssertSingleDiagnostic(
            source,
            2741,
            "Property 'missing' is missing in type 'string & { z: number; }' but required in type 'Target'.");
    }

    [Fact]
    public void StringLiteralIntersectionApparentLengthDoesNotDependOnPropertyOrder()
    {
        const string missingFirst = """
            interface Target { missing: string; length: number }
            declare const s: "x" & { z: number }
            const t: Target = s
            """;
        const string lengthFirst = """
            interface Target { length: number; missing: string }
            declare const s: "x" & { z: number }
            const t: Target = s
            """;
        const string expected =
            "Property 'missing' is missing in type '\"x\" & { z: number; }' but required in type 'Target'.";

        AssertSingleDiagnostic(missingFirst, 2741, expected);
        AssertSingleDiagnostic(lengthFirst, 2741, expected);
    }

    [Fact]
    public void AliasedIntersectionsPreserveSourceDisplayAndMissingSet()
    {
        const string aliasedPrimitive = """
            interface Target { length: number; missing: string }
            type Source = string & { z: number }
            declare const s: Source
            const t: Target = s
            """;
        const string aliasedLiteral = """
            interface Target { missing: string; length: number }
            type Source = "x" & { z: number }
            declare const s: Source
            const t: Target = s
            """;
        const string aliasedTarget = """
            type Target = { missing: string; length: number }
            declare const s: string & { z: number }
            const t: Target = s
            """;
        const string expected =
            "Property 'missing' is missing in type 'Source' but required in type 'Target'.";

        AssertSingleDiagnostic(aliasedPrimitive, 2741, expected);
        AssertSingleDiagnostic(aliasedLiteral, 2741, expected);
        AssertSingleDiagnostic(
            aliasedTarget,
            2741,
            "Property 'missing' is missing in type 'string & { z: number; }' but required in type 'Target'.");
    }

    [Fact]
    public void PrimitiveAndLiteralApparentLengthSatisfyTargetsIncludingCombinedObjects()
    {
        const string primitiveLength = """
            interface Target { length: number }
            declare const s: string & { z: number }
            const t: Target = s
            """;
        const string literalLength = """
            interface Target { length: number }
            declare const s: "x" & { z: number }
            const t: Target = s
            """;
        const string primitiveCombined = """
            interface Target { missing: string; length: number }
            declare const s: string & { z: number; missing: string }
            const t: Target = s
            """;
        const string literalCombined = """
            interface Target { missing: string; length: number }
            declare const s: "x" & { z: number; missing: string }
            const t: Target = s
            """;
        const string aliasCombined = """
            interface Target { missing: string; length: number }
            type Source = string & { z: number; missing: string }
            declare const s: Source
            const t: Target = s
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(primitiveLength));
        Assert.Empty(TestCompiler.CompileDiagnostics(literalLength));
        Assert.Empty(TestCompiler.CompileDiagnostics(primitiveCombined));
        Assert.Empty(TestCompiler.CompileDiagnostics(literalCombined));
        Assert.Empty(TestCompiler.CompileDiagnostics(aliasCombined));
    }

    [Fact]
    public void ApparentLengthTypeIsComparedAfterTheMissingPropertyPreScan()
    {
        const string typeMismatch = """
            interface Target { length: string }
            declare const s: string & { z: number }
            const t: Target = s
            """;
        const string missingPrecedence = """
            interface Target { length: string; missing: string }
            declare const s: string & { z: number }
            const t: Target = s
            """;
        const string explicitObjectControl = """
            interface Target { length: number; missing: string }
            declare const s: { z: number; length: string }
            const t: Target = s
            """;

        AssertSingleDiagnostic(
            typeMismatch,
            2322,
            "Type 'string & { z: number; }' is not assignable to type 'Target'.\n" +
            "  Types of property 'length' are incompatible.\n" +
            "    Type 'number' is not assignable to type 'string'.");
        AssertSingleDiagnostic(
            missingPrecedence,
            2741,
            "Property 'missing' is missing in type 'string & { z: number; }' but required in type 'Target'.");
        AssertSingleDiagnostic(
            explicitObjectControl,
            2741,
            "Property 'missing' is missing in type '{ z: number; length: string; }' but required in type 'Target'.");
    }

    private static void AssertSingleDiagnostic(string source, int code, string message)
    {
        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(message, diagnostic.Message);
    }
}
