using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class BlindEndD1231RegressionTests
{
    [Fact]
    public void SameNameGlobalIntrinsicAttributesDoesNotUseManagedJsxTs2741()
    {
        const string source = """
            interface IntrinsicAttributes {
                value: number;
            }

            declare namespace JSX {
                interface Element {}
                interface IntrinsicElements {}
            }

            declare function Comp(
                props: IntrinsicAttributes & { other?: string }
            ): JSX.Element;

            const ok = <Comp other="x" />;
            """;

        var diagnostic = Assert.Single(CompileTsxDiagnostics(source));
        Assert.Equal(14, diagnostic.Line);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("Property 'value' is missing", diagnostic.Message);
    }

    [Fact]
    public void SameNameGlobalIntrinsicClassAttributesDoesNotUseManagedJsxTs2741()
    {
        const string source = """
            interface IntrinsicClassAttributes<T> {
                value: T;
            }

            declare namespace JSX {
                interface Element {}
                interface IntrinsicElements {}
            }

            declare function Comp(
                props: IntrinsicClassAttributes<number> & { other?: string }
            ): JSX.Element;

            const ok = <Comp other="x" />;
            """;

        var diagnostic = Assert.Single(CompileTsxDiagnostics(source));
        Assert.Equal(14, diagnostic.Line);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("Property 'value' is missing", diagnostic.Message);
    }

    [Fact]
    public void ActualJsxIntrinsicAttributesWithoutClassAttributesStillReportsTs2322()
    {
        const string source = """
            declare namespace JSX {
                interface Element {}
                interface IntrinsicAttributes {
                    key: string | number;
                }
                interface IntrinsicElements {}
            }

            declare function Comp(props: { other?: string }): JSX.Element;
            const ok = <Comp other="x" />;
            """;

        var diagnostic = Assert.Single(CompileTsxDiagnostics(source));
        Assert.Equal(10, diagnostic.Line);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("Property 'key' is missing", diagnostic.Message);
    }

    [Fact]
    public void ActualManagedJsxIntrinsicAttributesStillReportsTs2741()
    {
        const string source = """
            declare namespace JSX {
                interface Element {}
                interface ElementClass {
                    render: any;
                }
                interface IntrinsicAttributes {
                    key: string | number;
                }
                interface IntrinsicClassAttributes<T> {
                    ref: T;
                }
                interface IntrinsicElements {}
            }

            interface Component {
                new (name: string): {
                    x: number;
                    render(): void;
                };
            }
            declare var E: Component;
            <E x={10} />;
            """;

        var diagnostic = Assert.Single(CompileTsxDiagnostics(source));
        Assert.Equal(22, diagnostic.Line);
        Assert.Equal(2741, diagnostic.Code);
        Assert.Equal(
            "Property 'key' is missing in type '{ x: number; }' but required in type 'IntrinsicAttributes'.",
            diagnostic.Message);
    }

    [Fact]
    public void NonGenericTypeArgumentsStillReportTs2315()
    {
        const string source = """
            class NonGenericClass {}
            let classUse: NonGenericClass<string>;

            interface NonGenericInterface {}
            let interfaceUse: NonGenericInterface<number>;

            type NonGenericAlias = string;
            let aliasUse: NonGenericAlias<boolean>;

            class GenericClass<T> {}
            let validGeneric: GenericClass<string>;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015")
            .Select(static diagnostic => (diagnostic.Line, diagnostic.Code));

        Assert.Equal([(2, 2315), (5, 2315), (8, 2315)], diagnostics);
    }

    private static (int Line, int Code, string Message)[] CompileTsxDiagnostics(string source)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var config = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["compilerOptions"] = new Dictionary<string, object?>
                {
                    ["target"] = "es2015",
                    ["jsx"] = "preserve",
                    ["strict"] = true,
                    ["noEmit"] = true,
                },
                ["files"] = new[] { "index.tsx" },
            });
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            File.WriteAllText(Path.Combine(directory, "index.tsx"), source);
            var result = Compiler.CompileProject(ProjectLoader.Load(directory));
            var file = Assert.Single(
                result.Files,
                static file => file.Source.FilePath.EndsWith("index.tsx", StringComparison.Ordinal));
            return result.Diagnostics
                .Select(diagnostic =>
                {
                    var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                    return (position.Line + 1, diagnostic.Code, diagnostic.Message);
                })
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
