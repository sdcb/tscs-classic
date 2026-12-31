using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class BlindNextD1231RegressionTests
{
    [Fact]
    public void NonGenericTypesWithTypeArgumentsReportTs2315AcrossDeclarations()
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

    [Fact]
    public void JsxManagedIntrinsicIntersectionReportsInnerMissingPropertyTs2741()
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

            var diagnostic = Assert.Single(result.Diagnostics);
            var file = Assert.Single(
                result.Files,
                static file => file.Source.FilePath.EndsWith("index.tsx", StringComparison.Ordinal));
            var position = file.Source.GetLinePosition(diagnostic.Span.Start);
            Assert.Equal(22, position.Line + 1);
            Assert.Equal(2741, diagnostic.Code);
            Assert.Equal(
                "Property 'key' is missing in type '{ x: number; }' but required in type 'IntrinsicAttributes'.",
                diagnostic.Message);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void DirectNonJsxIntersectionMissingPropertyStillReportsTs2322()
    {
        const string source = """
            interface First {
                key: string;
            }
            interface Second {
                value: number;
            }
            declare const source: { value: number };
            const target: First & Second = source;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015");

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(8, diagnostic.Line);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("Property 'key' is missing", diagnostic.Message);
    }

    [Fact]
    public void NamespaceClassPlaceholdersRetainAbstractAndInstanceIdentity()
    {
        const string source = """
            namespace M {
                export class A { x = 1; }
                new A().missing;
                export abstract class B {}
                new B;
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2015")
            .Select(static diagnostic => (diagnostic.Line, diagnostic.Code));

        Assert.Equal([(3, 2339), (5, 2511)], diagnostics);
    }
}
