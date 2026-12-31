namespace TypeScriptCS.Tests;

public sealed class DefaultParameterContextualAndCapturedFlowRegressionTests
{
    [Fact]
    public void DefaultParameterInitializerUsesDeclaredTypeAsContext()
    {
        const string source = """
            function contextualSet(values: Set<string> = new Set()): void {
              values.add("ok");
            }

            function contextualMap(values: Map<string, number> = new Map()): void {
              values.set("ok", 1);
            }

            const initialized: Set<string> = new Set();
            contextualSet();
            contextualMap();
            void initialized;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void DefaultParameterInitializerStillRejectsWrongExplicitGeneric()
    {
        const string source = """
            function wrongGeneric(values: Set<string> = new Set<number>()): void {
              values.add("ok");
            }

            wrongGeneric();
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.StartsWith("Type 'Set<number>' is not assignable to type 'Set<string>'.", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("Type 'number' is not assignable to type 'string'.", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void IndexedOptionalDefaultParameterRemovesUndefinedWhenInitializerCannotBeUndefined()
    {
        const string source = """
            interface SecureOptions {
              reportingEndpoints?: ReportingEndpoint[];
            }

            interface ReportingEndpoint {
              name: string;
              url: string;
            }

            function formatEndpoints(
              reportingEndpoints: SecureOptions["reportingEndpoints"] = []
            ): string {
              return reportingEndpoints
                .map((endpoint) => `${endpoint.name}="${endpoint.url}"`)
                .join(", ");
            }

            formatEndpoints();
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void IndexedOptionalDefaultParameterKeepsUndefinedForNullableInitializers()
    {
        const string source = """
            interface SecureOptions {
              reportingEndpoints?: ReportingEndpoint[];
            }

            interface ReportingEndpoint {
              name: string;
              url: string;
            }

            declare const maybeEndpoints: ReportingEndpoint[] | undefined;

            function fromUndefined(
              reportingEndpoints: SecureOptions["reportingEndpoints"] = undefined
            ): string {
              return reportingEndpoints.map((endpoint) => endpoint.name).join(", ");
            }

            function fromMaybe(
              reportingEndpoints: SecureOptions["reportingEndpoints"] = maybeEndpoints
            ): string {
              return reportingEndpoints.map((endpoint) => endpoint.name).join(", ");
            }

            function fromAsserted(
              reportingEndpoints: SecureOptions["reportingEndpoints"] =
                [] as ReportingEndpoint[] | undefined
            ): string {
              return reportingEndpoints.map((endpoint) => endpoint.name).join(", ");
            }

            fromUndefined();
            fromMaybe();
            fromAsserted();
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal(3, diagnostics.Count);
        Assert.All(diagnostics, diagnostic => Assert.Equal(18048, diagnostic.Code));
        Assert.All(
            diagnostics,
            diagnostic => Assert.Equal("'reportingEndpoints' is possibly 'undefined'.", diagnostic.Message));
    }

    [Fact]
    public void DefaultParameterMayReferenceLaterModuleConst()
    {
        const string source = """
            export const getMime = (
              name: string,
              mimes: Record<string, string> = baseMimes
            ): string | undefined => mimes[name];

            export const getUnannotated = (mimes = baseMimes) => mimes;

            export function getMimeDecl(
              name: string,
              mimes: Record<string, string> = baseMimesDecl
            ): string | undefined {
              return mimes[name];
            }

            const baseMimes: Record<string, string> = { txt: "text/plain" };
            const baseMimesDecl: Record<string, string> = { html: "text/html" };
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void LaterModuleConstStillReportsUseBeforeDeclarationAtTopLevel()
    {
        const string source = """
            export const before = baseMimes;
            const baseMimes: Record<string, string> = { txt: "text/plain" };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, sortByFile: false);
        Assert.Equal(2, diagnostics.Length);
        Assert.Equal((1, 23, 2448), (diagnostics[0].Line, diagnostics[0].Column, diagnostics[0].Code));
        Assert.Equal("Block-scoped variable 'baseMimes' used before its declaration.", diagnostics[0].Message);
        Assert.Equal((1, 23, 2454), (diagnostics[1].Line, diagnostics[1].Column, diagnostics[1].Code));
        Assert.Equal("Variable 'baseMimes' is used before being assigned.", diagnostics[1].Message);
    }

    [Theory]
    [InlineData("x += 1;")]
    [InlineData("x -= 1;")]
    [InlineData("x++;")]
    [InlineData("++x;")]
    public void CompoundAssignmentDoesNotDefinitelyInitializeCapturedModuleLet(string assignment)
    {
        string source = $$"""
            export {};
            let x: number;
            // @ts-ignore
            {{assignment}}
            function f(a = x): void {
              void a;
            }
            f();
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, sortByFile: false);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 16, 2454), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Variable 'x' is used before being assigned.", diagnostic.Message);
    }

    [Fact]
    public void CompoundAssignmentStillReportsCapturedReadInFunctionBody()
    {
        const string source = """
            export {};
            let x: number;
            // @ts-ignore
            x += 1;
            function f(): number {
              return x;
            }
            f();
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, sortByFile: false);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((6, 10, 2454), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Variable 'x' is used before being assigned.", diagnostic.Message);
    }

    [Theory]
    [InlineData("x = 1;")]
    [InlineData("x ||= 1;")]
    [InlineData("x &&= 1;")]
    [InlineData("x ??= 1;")]
    public void DefiniteAssignmentKeepsCapturedModuleLetInitialized(string assignment)
    {
        string source = $$"""
            export {};
            let x: number;
            // @ts-ignore
            {{assignment}}
            function f(a = x): void {
              void a;
            }
            f();
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ForOfAssignmentDefinitelyInitializesCapturedModuleLet()
    {
        const string source = """
            export {};
            let x: number;
            for (x of [1]) {
            }
            function f(a = x): void {
              void a;
            }
            f();
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }
}
