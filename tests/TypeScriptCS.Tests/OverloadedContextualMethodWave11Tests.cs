using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class OverloadedContextualMethodWave11Tests
{
    [Fact]
    public void ContextualizesOverloadedCallableMethod()
    {
        const string source = """
            interface Callable {
              (x: number): string;
              (x: number, y: number): string;
            }
            interface Target { m: Callable }
            const target: Target = {
              m(x) { return String(x); }
            };
            const out: string = target.m(1);
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void RejectsMemberMissingFromOverloadedMethodParameterType()
    {
        const string source = """
            interface Callable {
              (x: number): string;
              (x: number, y: number): string;
            }
            interface Target { m: Callable }
            const target: Target = {
              m(x) { return x.toUpperCase(); }
            };
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'toUpperCase' does not exist on type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void UnionsApplicableOverloadParameterTypes()
    {
        const string source = """
            interface Callable {
              (x: number): string;
              (x: string): string;
            }
            interface Target { m: Callable }
            const target: Target = {
              m(x) { return x.toFixed(); }
            };
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Contains("Property 'toFixed' does not exist on type 'string | number'.", diagnostic.Message);
    }

    [Fact]
    public void FiltersOverloadsByRequiredMethodArity()
    {
        const string source = """
            interface Callable {
              (x: number): string;
              (x: string, y: string): string;
            }
            interface Target { m: Callable }
            const target: Target = {
              m(x: string, y: string) { return x.toFixed() + y.toLowerCase(); }
            };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal(
            [(7, 3, 2322), (7, 38, 2551)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Type '(x: string, y: string) => string' is not assignable to type 'Callable'.\n" +
            "  Target signature provides too few arguments. Expected 2 or more, but got 1.",
            diagnostics[0].Message);
        Assert.Equal(
            "Property 'toFixed' does not exist on type 'string'. Did you mean 'fixed'?",
            diagnostics[1].Message);
    }

    [Fact]
    public void ContextualizesCallableIntersectionMethodParameter()
    {
        const string source = """
            type Callable = ((x: number) => string) & ((x: number, y: number) => string);
            interface Target { m: Callable }
            const target: Target = {
              m(x) { return x.toUpperCase(); }
            };
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'toUpperCase' does not exist on type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void UnionsParametersAcrossIntersectedCallableSignatures()
    {
        const string source = """
            type Callable = ((x: number) => string) & ((x: string) => string);
            interface Target { m: Callable }
            const target: Target = {
              m(x) { return x.toFixed(); }
            };
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Contains("Property 'toFixed' does not exist on type 'string | number'.", diagnostic.Message);
    }

    [Fact]
    public void ContextualizesNestedReturnCallbackFromOverloadedMethod()
    {
        const string source = """
            interface Callable {
              (x: number): (y: number) => string;
              (x: number, y: number): (y: number) => string;
            }
            interface Target { m: Callable }
            const target: Target = {
              m(x) { return (y) => y.toUpperCase(); }
            };
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'toUpperCase' does not exist on type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void MapsCompatibleGenericOverloadTypeParameters()
    {
        const string source = """
            interface Callable {
              <T>(x: T): string;
              <U>(x: U, y: U): string;
            }
            interface Target { m: Callable }
            const target: Target = {
              m(x) { return x.toUpperCase(); }
            };
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'toUpperCase' does not exist on type 'T'.", diagnostic.Message);
    }

    [Fact]
    public void PreservesSingleCallSignatureContextualTyping()
    {
        const string source = """
            interface Callable {
              (x: number): string;
            }
            interface Target { m: Callable }
            const target: Target = {
              m(x) { return x.toUpperCase(); }
            };
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'toUpperCase' does not exist on type 'number'.", diagnostic.Message);
    }

    private static IReadOnlyList<Diagnostic> CompileCheck(string source)
    {
        var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-overloaded-contextual-method-wave11", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), """
                {"compilerOptions":{"target":"es2022","noEmit":true,"strict":true,"skipDefaultLibCheck":true},"files":["index.ts"]}
                """);
            File.WriteAllText(Path.Combine(directory, "index.ts"), source);
            return Compiler.CompileProject(ProjectLoader.Load(directory), emit: false).Diagnostics
                .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

