using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class ParserVariableDeclarationRecoveryRegressionTests
{
    [Theory]
    [InlineData("const", 1, 6, 1123)]
    [InlineData("var;", 1, 4, 1123)]
    [InlineData("export let", 1, 11, 1123)]
    [InlineData("declare var;", 1, 12, 1123)]
    [InlineData("declare namespace N { const }", 1, 28, 1123)]
    [InlineData("for (const; ; ) {}", 1, 11, 1123)]
    [InlineData("for (let; ; ) {}", 1, 9, 1123)]
    [InlineData("for (var; ; ) {}", 1, 9, 1123)]
    [InlineData("let xs = []; for (const of xs) {}", 1, 24, 1123)]
    [InlineData("let xs = {}; for (const in xs) {}", 1, 24, 1123)]
    public void ReportsEmptyVariableDeclarationListsAtGoPositions(
        string source,
        int expectedLine,
        int expectedColumn,
        int expectedCode)
    {
        var diagnostics = Compile(source);

        Assert.Equal([(expectedLine, expectedColumn, expectedCode)], diagnostics);
    }

    [Fact]
    public void AcceptsValidVarLetConstDeclarationsAndForInitializers()
    {
        var diagnostics = Compile("""
            const x = 1;
            let y = 2;
            var z = 3;
            for (let i = 0; i < 1; i++) {}
            for (const item of [x]) {}
            for (var key in { a: 1 }) {}
            void y; void z;
            """);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AmbientBareLetReportsAmbientStatementAndMissingNameWithoutReservedWordNoise()
    {
        var eof = Compile("declare namespace N { let }");
        var semicolon = Compile("declare namespace N { let; }");

        Assert.Equal([(1, 23, 1036), (1, 23, 2304)], eof);
        Assert.Equal([(1, 23, 1036), (1, 23, 2304)], semicolon);
    }

    [Fact]
    public void DeclarationFileBareLetReportsAmbientStatementAndMissingNameWithoutReservedWordNoise()
    {
        var diagnostics = Compile("let", declarationFile: true);

        Assert.Equal([(1, 1, 1036), (1, 1, 2304)], diagnostics);
    }

    [Fact]
    public void NonAmbientBareLetStillReportsStrictReservedWordAndMissingName()
    {
        var diagnostics = Compile("let");

        Assert.Equal([(1, 1, 1212), (1, 1, 2304)], diagnostics);
    }

    [Fact]
    public void ClassMethodBareLetReportsClassStrictReservedWordAndMissingName()
    {
        var diagnostics = Compile("class C_let { method() { let } }");

        Assert.Equal([(1, 26, 1213), (1, 26, 2304)], diagnostics);
    }

    [Fact]
    public void AmbientStatementStateSuppressesOnlyTheFirstForInitializerGrammarError()
    {
        var single = Compile("declare namespace N { for (const; ; ) {} }");
        var two = Compile("declare namespace N { for (const; ; ) {} for (const; ; ) {} }");
        var functionBody = Compile("declare function f(): void { for (const; ; ) {} }");

        Assert.Equal([(1, 23, 1036)], single);
        Assert.Equal([(1, 23, 1036), (1, 52, 1123)], two);
        Assert.Equal([(1, 28, 1183), (1, 40, 1123)], functionBody);
    }

    [Theory]
    [InlineData("for (const) {}", 11, 15)]
    [InlineData("for (let) {}", 9, 13)]
    [InlineData("for (var) {}", 9, 13)]
    public void RecoversForHeaderCloserIntoFollowingBlockLikeGo(string source, int closerColumn, int eofColumn)
    {
        var diagnostics = Compile(source);

        Assert.Equal(
            [(1, closerColumn, 1134), (1, eofColumn, 1005)],
            diagnostics);
    }

    [Fact]
    public void ConsumesInvalidVariableDeclaratorTokensUntilEnclosingStatementResumes()
    {
        var assignment = Compile("for (const = 0; ; ) {}");
        var comma = Compile("for (const, x; ; ) {}");
        var topLevel = Compile("const = 1");

        Assert.Equal(
            [(1, 12, 1134), (1, 14, 1134), (1, 17, 1109), (1, 19, 1128)],
            assignment);
        Assert.Equal([(1, 11, 1134)], comma);
        Assert.Equal([(1, 7, 1134), (1, 9, 1134)], topLevel);
    }

    [Fact]
    public void ModifierErrorSuppressesEmptyDeclarationListInAmbientModuleAndNamespace()
    {
        var module = Compile("declare module \"p\" { declare const; }");
        var namespaceExport = Compile("declare namespace N { export declare const; }");
        var moduleExportVar = Compile("declare module \"p\" { export declare var; }");

        Assert.Equal([(1, 22, 1038)], module);
        Assert.Equal([(1, 30, 1038)], namespaceExport);
        Assert.Equal([(1, 29, 1038)], moduleExportVar);
    }

    [Theory]
    [InlineData("readonly const;", 1, 1, 1024)]
    [InlineData("public const;", 1, 1, 1044)]
    [InlineData("function f() { declare const; }", 1, 16, 1184)]
    [InlineData("export export const;", 1, 8, 1030)]
    [InlineData("@dec const;", 1, 1, 1206)]
    public void ModifierOrDecoratorErrorSuppressesEmptyDeclarationList(
        string source,
        int line,
        int column,
        int code)
    {
        Assert.Equal([(line, column, code)], Compile(source));
    }

    [Fact]
    public void ModifierShortCircuitIsPerStatementAndPreservesEmptyListOrder()
    {
        var errorThenEmpty = Compile("declare module \"p\" { export declare const; const; }");
        var emptyThenError = Compile("declare module \"p\" { const; export declare const; }");
        var emptyErrorEmpty = Compile("declare module \"p\" { const; declare const; const; }");

        Assert.Equal([(1, 29, 1038), (1, 49, 1123)], errorThenEmpty);
        Assert.Equal([(1, 27, 1123), (1, 36, 1038)], emptyThenError);
        Assert.Equal([(1, 27, 1123), (1, 29, 1038), (1, 49, 1123)], emptyErrorEmpty);
    }

    [Fact]
    public void PositiveEmptyListAndValidDeclarationControlsRemainReported()
    {
        Assert.Equal([(1, 27, 1123)], Compile("declare module \"p\" { const; }"));
        Assert.Equal([(1, 34, 1123)], Compile("declare module \"p\" { export const; }"));
        Assert.Equal([(1, 14, 1123)], Compile("declare const;"));
        Assert.Equal([(1, 14, 1123)], Compile("declare const;", declarationFile: true));
        Assert.Equal([(1, 38, 1038)], Compile("declare module \"@scope/pkg\" { export declare const; }"));
        Assert.Equal([(1, 29, 1038)], Compile("declare module \"p\" { export declare const x: number; }"));
        Assert.Empty(Compile("declare module \"p\" { export const x: number; }"));
    }

    private static (int Line, int Column, int Code)[] Compile(string source, bool declarationFile = false)
    {
        var fileName = declarationFile ? "case.d.ts" : "case.ts";
        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = new Dictionary<string, object?>
            {
                ["noEmit"] = true,
                ["pretty"] = false,
                ["target"] = "ESNext",
                ["skipDefaultLibCheck"] = true,
            },
            ["files"] = new[] { fileName },
        });
        var directory = Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-variable-recovery",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            File.WriteAllText(Path.Combine(directory, fileName), source);
            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            return result.Diagnostics
                .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Span.Length)
                .ThenBy(static diagnostic => diagnostic.Code)
                .Select(diagnostic =>
                {
                    var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                    var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                    return (position.Line + 1, position.Character + 1, diagnostic.Code);
                })
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
