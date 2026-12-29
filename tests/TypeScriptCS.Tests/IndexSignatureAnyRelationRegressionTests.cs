namespace TypeScriptCS.Tests;

// Independent guards for pinned typescript-go internal/checker/relater.go
// indexSignaturesRelatedTo: a non-primitive source relates to a target string index
// signature whose value is any; other index and property checks must remain active.
public sealed class IndexSignatureAnyRelationRegressionTests
{
    [Fact]
    public void StringIndexAnyAcceptsIntersectionUnionDictionaryAndReadonlyTargets()
    {
        const string source = """
            interface Alpha { alpha: string }
            interface Beta { beta: number }
            interface Dict { [key: string]: any }

            declare const intersectionValue: Alpha & Beta;
            const objectLiteralTarget: { [key: string]: any } = intersectionValue;
            const interfaceTarget: Dict = intersectionValue;
            const readonlyTarget: Readonly<Record<string, any>> = intersectionValue;

            declare const unionValue: Alpha | Beta;
            const unionTarget: { [key: string]: any } = unionValue;
            void objectLiteralTarget;
            void interfaceTarget;
            void readonlyTarget;
            void unionTarget;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void StringIndexAnyStillRejectsPrimitiveSource()
    {
        const string source = """
            declare const value: string;
            const target: { [key: string]: any } = value;
            void target;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
    }

    [Fact]
    public void NumericIndexAnyWithoutStringIndexStillRejectsIntersection()
    {
        const string source = """
            interface Alpha { alpha: string }
            interface Beta { beta: number }
            declare const value: Alpha & Beta;
            const target: { [index: number]: any } = value;
            void target;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
    }

    [Fact]
    public void StringIndexAnyDoesNotSuppressConflictingNumberIndex()
    {
        const string source = """
            interface NumberIndexed { [index: number]: number }
            interface Beta { beta: string }
            declare const value: NumberIndexed & Beta;
            const target: { [key: string]: any; [index: number]: string } = value;
            void target;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
    }

    [Fact]
    public void StringIndexAnyStillRequiresMissingExplicitTargetProperty()
    {
        const string source = """
            interface Alpha { alpha: string }
            interface Beta { beta: number }
            declare const value: Alpha & Beta;
            const target: { required: string; [key: string]: any } = value;
            void target;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2741, diagnostic.Code);
    }

    [Fact]
    public void NonAnyStringIndexStillRejectsIntersectionWithoutIndexSignature()
    {
        const string source = """
            interface Alpha { alpha: string }
            interface Beta { beta: number }
            declare const value: Alpha & Beta;
            const target: { [key: string]: string } = value;
            void target;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
    }

    [Fact]
    public void StringIndexAnyStillRejectsOptionalSourceForRequiredTargetProperty()
    {
        const string source = """
            interface OptionalAlpha { alpha?: string }
            interface Beta { beta: number }
            declare const value: OptionalAlpha & Beta;
            const target: { alpha: string; [key: string]: any } = value;
            void target;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
    }
}
