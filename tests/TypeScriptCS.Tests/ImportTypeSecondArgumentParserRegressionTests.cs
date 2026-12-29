using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class ImportTypeSecondArgumentParserRegressionTests
{
    private const string BlindParseImportAttributesErrorSource =
        "export type LocalInterface =\n" +
        "    & import(\"pkg\", { with: {1234, \"resolution-mode\": \"require\"} }).RequireInterface\n" +
        "    & import(\"pkg\", { with: {1234, \"resolution-mode\": \"import\"} }).ImportInterface;\n" +
        "\n" +
        "export const a = (null as any as import(\"pkg\", { with: {1234, \"resolution-mode\": \"require\"} }).RequireInterface);\n" +
        "export const b = (null as any as import(\"pkg\", { with: {1234, \"resolution-mode\": \"import\"} }).ImportInterface);\n";

    [Fact]
    public void BlindParseImportAttributesErrorMatchesPinnedOracle23Diagnostics()
    {
        var actual = ParseAndFormat(BlindParseImportAttributesErrorSource);

        Assert.Equal(
            Normalize("""
                2,30:TS1478:Identifier or string literal expected.
                2,53:TS1005:';' expected.
                2,64:TS1128:Declaration or statement expected.
                2,66:TS1128:Declaration or statement expected.
                2,67:TS1128:Declaration or statement expected.
                2,68:TS1128:Declaration or statement expected.
                3,34:TS1005:':' expected.
                5,57:TS1478:Identifier or string literal expected.
                5,80:TS1005:';' expected.
                5,91:TS1128:Declaration or statement expected.
                5,93:TS1128:Declaration or statement expected.
                5,94:TS1128:Declaration or statement expected.
                5,95:TS1128:Declaration or statement expected.
                5,96:TS1434:Unexpected keyword or identifier.
                5,112:TS1128:Declaration or statement expected.
                6,57:TS1478:Identifier or string literal expected.
                6,80:TS1005:';' expected.
                6,90:TS1128:Declaration or statement expected.
                6,92:TS1128:Declaration or statement expected.
                6,93:TS1128:Declaration or statement expected.
                6,94:TS1128:Declaration or statement expected.
                6,95:TS1434:Unexpected keyword or identifier.
                6,110:TS1128:Declaration or statement expected.
                """),
            actual);
    }

    [Fact]
    public void PreservesRealImportAttributesAstAndExpressionValues()
    {
        const string source = """
            export type RequireMode = import("./pkg.js", { with: { "resolution-mode": "require" } }).X;
            export type Values = import("./pkg.js", { with: { payload: getValue(), nested: { meta: true }, identifier: value } }).X;
            """;
        var text = SourceText.FromString(source, "index.ts");
        var diagnostics = new DiagnosticBag();

        var file = Parser.ParseSourceFile(text, diagnostics);

        Assert.Empty(diagnostics.Diagnostics);
        var requireAlias = Assert.IsType<TypeAliasDeclarationSyntax>(file.Statements[0]);
        var requireImport = Assert.IsType<ImportTypeSyntax>(requireAlias.Type);
        var requireAttributes = Assert.IsType<ImportAttributesSyntax>(requireImport.Attributes);
        Assert.Equal(SyntaxKind.ImportAttributes, requireAttributes.Kind);
        Assert.Equal(SyntaxKind.WithKeyword, requireAttributes.Keyword);
        Assert.Equal("{ \"resolution-mode\": \"require\" }", requireAttributes.Text);
        var resolutionMode = Assert.Single(requireAttributes.Attributes);
        var resolutionModeName = Assert.IsType<LiteralNameSyntax>(resolutionMode.Name);
        Assert.Equal("\"resolution-mode\"", resolutionModeName.Text);
        var resolutionModeValue = Assert.IsType<LiteralExpressionSyntax>(resolutionMode.Value);
        Assert.Equal(SyntaxKind.StringLiteralExpression, resolutionModeValue.Kind);
        Assert.Equal("require", resolutionModeValue.CookedValue);

        var valuesImport = Assert.IsType<ImportTypeSyntax>(
            Assert.IsType<TypeAliasDeclarationSyntax>(file.Statements[1]).Type);
        var valuesAttributes = Assert.IsType<ImportAttributesSyntax>(valuesImport.Attributes);
        Assert.Equal(3, valuesAttributes.Attributes.Count);

        var callAttribute = valuesAttributes.Attributes[0];
        Assert.Equal("payload", Assert.IsType<IdentifierNameSyntax>(callAttribute.Name).Value);
        var call = Assert.IsType<CallExpressionSyntax>(callAttribute.Value);
        Assert.Equal("getValue", Assert.IsType<IdentifierExpressionSyntax>(call.Expression).Value);
        Assert.Empty(call.Arguments);

        var objectAttribute = valuesAttributes.Attributes[1];
        Assert.Equal("nested", Assert.IsType<IdentifierNameSyntax>(objectAttribute.Name).Value);
        var objectLiteral = Assert.IsType<ObjectLiteralExpressionSyntax>(objectAttribute.Value);
        var property = Assert.IsType<PropertyAssignmentSyntax>(Assert.Single(objectLiteral.Properties));
        Assert.Equal("meta", Assert.IsType<IdentifierNameSyntax>(property.Name).Value);
        Assert.Equal("true", Assert.IsType<LiteralExpressionSyntax>(property.Initializer).Text);

        var identifierAttribute = valuesAttributes.Attributes[2];
        Assert.Equal("identifier", Assert.IsType<IdentifierNameSyntax>(identifierAttribute.Name).Value);
        Assert.Equal("value", Assert.IsType<IdentifierExpressionSyntax>(identifierAttribute.Value).Value);
    }

    [Fact]
    public void ParsesTriviaAndEscapedStringAttributeNamesAndValues()
    {
        const string source = """
            export type T = import(
                /* before */ "./pkg.js",
                /* outer */ {
                    /* keyword */ with /* colon */ : /* inner brace */ {
                        "resolution\u002dmode" /* name */ : /* value */ "requ\u0069re",
                    },
                }
            ).X;
            """;
        var text = SourceText.FromString(source, "index.ts");
        var diagnostics = new DiagnosticBag();

        var file = Parser.ParseSourceFile(text, diagnostics);

        Assert.Empty(diagnostics.Diagnostics);
        var importType = Assert.IsType<ImportTypeSyntax>(
            Assert.IsType<TypeAliasDeclarationSyntax>(Assert.Single(file.Statements)).Type);
        var attributes = Assert.IsType<ImportAttributesSyntax>(importType.Attributes);
        Assert.Equal(SyntaxKind.WithKeyword, attributes.Keyword);
        var attribute = Assert.Single(attributes.Attributes);
        var name = Assert.IsType<LiteralNameSyntax>(attribute.Name);
        Assert.Equal("\"resolution\\u002dmode\"", name.Text);
        var value = Assert.IsType<LiteralExpressionSyntax>(attribute.Value);
        Assert.Equal("\"requ\\u0069re\"", value.Text);
        Assert.Equal("require", value.CookedValue);
    }

    [Fact]
    public void AssertKeywordAndMalformedAssertionStillUseImportAttributesNode()
    {
        const string source = "export type T = import(\"./pkg.js\", { assert: { \"resolution-mode\": \"require\" } }).X;";
        var text = SourceText.FromString(source, "index.ts");
        var diagnostics = new DiagnosticBag();

        var file = Parser.ParseSourceFile(text, diagnostics);

        var diagnostic = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(2880, diagnostic.Code);
        Assert.Equal(37, diagnostic.Span.Start);
        var importType = Assert.IsType<ImportTypeSyntax>(
            Assert.IsType<TypeAliasDeclarationSyntax>(Assert.Single(file.Statements)).Type);
        var attributes = Assert.IsType<ImportAttributesSyntax>(importType.Attributes);
        Assert.Equal(SyntaxKind.AssertKeyword, attributes.Keyword);
        var attribute = Assert.Single(attributes.Attributes);
        Assert.Equal("require", Assert.IsType<LiteralExpressionSyntax>(attribute.Value).CookedValue);
    }

    [Fact]
    public void DeclarationEmitterPreservesExpressionValuesAndResolutionMode()
    {
        var config = """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "strict": true,
                "declaration": true,
                "emitDeclarationOnly": true,
                "outDir": "out"
              },
              "files": ["index.ts", "pkg.d.ts"]
            }
            """;
        using var project = TemporaryProject.Create(
            config,
            ("index.ts", """
                declare const value: string;
                declare function getValue(): string;

                export type Literal = import("./pkg", { with: { "resolution-mode": "require" } }).X;
                export type Identifier = import("./pkg", { with: { payload: value } }).X;
                export type Call = import("./pkg", { with: { payload: getValue() } }).X;
                export type Object = import("./pkg", { with: { payload: { nested: true, list: [1, "x"] } } }).X;
                export type Arrow = import("./pkg", { with: { payload: (item: number) => item + 1 } }).X;
                """),
            ("pkg.d.ts", "export interface X { value: number; }\n"));

        var loaded = ProjectLoader.Load(project.Directory);
        var result = Compiler.CompileProject(loaded);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(0, CompilerExitCodes.FromResult(result, loaded.Options));
        var emitted = File.ReadAllText(Path.Combine(project.Directory, "out", "index.d.ts"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(
            "export type Literal = import(\"./pkg\", { with: { \"resolution-mode\": \"require\" } }).X;\n" +
            "export type Identifier = import(\"./pkg\", { with: { payload: value } }).X;\n" +
            "export type Call = import(\"./pkg\", { with: { payload: getValue() } }).X;\n" +
            "export type Object = import(\"./pkg\", { with: { payload: { nested: true, list: [1, \"x\"] } } }).X;\n" +
            "export type Arrow = import(\"./pkg\", { with: { payload: (item: number) => item + 1 } }).X;\n",
            emitted);
    }

    public static TheoryData<string, string> MalformedImportTypeSecondArguments => new()
    {
        {
            "export type T = import(\"./pkg.js\", ).X;",
            "1,36:TS1005:'{' expected."
        },
        {
            "export type T = import(\"./pkg.js\", {}).X;",
            "1,37:TS1005:'with' expected."
        },
        {
            "export type T = import(\"./pkg.js\", { with { \"resolution-mode\": \"require\" } }).X;",
            "1,43:TS1005:':' expected."
        },
        {
            "export type T = import(\"./pkg.js\", { with: }).X;",
            "1,44:TS1005:'{' expected."
        },
        {
            "export type T = import(\"./pkg.js\", { with: { \"resolution-mode\" \"require\" } }).X;",
            "1,64:TS1005:':' expected."
        },
        {
            "export type T = import(\"./pkg.js\", { with: { \"resolution-mode\": \"require\" \"extra\": \"x\" } }).X;",
            "1,75:TS1005:',' expected."
        },
        {
            "export type T = import(\"./pkg.js\", { with: { \"resolution-mode\": \"require\"; } }).X;",
            "1,74:TS1005:',' expected."
        },
        {
            "export type T = import(\"./pkg.js\", { assert: { \"resolution-mode\": \"require\" } }).X;",
            "1,38:TS2880:Import assertions have been replaced by import attributes. Use 'with' instead of 'assert'."
        },
        {
            """export type T = import("./pkg.js", { w\u0069th: { "resolution-mode": "require" } }).X;""",
            "1,38:TS1260:Keywords cannot contain escape characters."
        },
        {
            "export type T = import(\"./pkg.js\", { with: {1234, \"resolution-mode\": \"require\"} }).X;",
            Normalize("""
                1,45:TS1478:Identifier or string literal expected.
                1,68:TS1005:';' expected.
                1,79:TS1128:Declaration or statement expected.
                1,81:TS1128:Declaration or statement expected.
                1,82:TS1128:Declaration or statement expected.
                1,83:TS1128:Declaration or statement expected.
                """)
        },
        {
            "export type T = import(\"./pkg.js\", { with: { \"resolution-mode\": \"require\", 1234 } }).X;",
            Normalize("""
                1,76:TS1478:Identifier or string literal expected.
                1,81:TS1128:Declaration or statement expected.
                1,83:TS1128:Declaration or statement expected.
                1,84:TS1128:Declaration or statement expected.
                1,85:TS1128:Declaration or statement expected.
                """)
        },
        {
            "export type T = import(\"./pkg.js\", { foo: { \"resolution-mode\": \"require\" } }).X;",
            Normalize("""
                1,38:TS1005:'with' expected.
                1,62:TS1005:';' expected.
                1,76:TS1128:Declaration or statement expected.
                1,77:TS1128:Declaration or statement expected.
                1,78:TS1128:Declaration or statement expected.
                """)
        },
    };

    [Theory]
    [MemberData(nameof(MalformedImportTypeSecondArguments))]
    public void RejectsMalformedImportTypeSecondArgumentAtOracleSpan(
        string source,
        string expected)
    {
        Assert.Equal(Normalize(expected), ParseAndFormat(source));
    }

    [Fact]
    public void RecoversAfterMissingBracesAndParsesFollowingDeclaration()
    {
        const string source = """
            export type MissingBrace = import("./pkg", { with: "resolution-mode": "require" }).X;
            export type MissingClose = import("./pkg", { with: { "resolution-mode": "require" }).X;
            export type After = string;
            """;

        Assert.Equal(
            Normalize("""
                1,52:TS1005:'{' expected.
                1,69:TS1005:';' expected.
                1,81:TS1128:Declaration or statement expected.
                1,82:TS1128:Declaration or statement expected.
                1,83:TS1128:Declaration or statement expected.
                2,84:TS1005:'}' expected.
                """),
            ParseAndFormat(source));

        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source, "index.ts"), diagnostics);
        var after = Assert.IsType<TypeAliasDeclarationSyntax>(file.Statements[^1]);
        Assert.Equal("After", after.Name.Value);
        Assert.Equal(SyntaxKind.StringKeyword, Assert.IsType<KeywordTypeSyntax>(after.Type).Keyword);
    }

    [Fact]
    public void KeepsRegularAndDynamicImportAttributeGrammarIntact()
    {
        const string validSource = """
            import value from "./pkg.js" with { type: "json" };
            export * from "./pkg.js" with { type: "json" };
            const dynamic = import("./pkg.js", { with: { type: "json" } });
            type Plain = import("./pkg.js").X;
            """;
        const string invalidRegularImport = "import value from \"./pkg.js\" with { type \"json\" };\n";

        Assert.Equal(string.Empty, ParseAndFormat(validSource));
        Assert.Equal("1,42:TS1005:':' expected.", ParseAndFormat(invalidRegularImport));
    }

    [Fact]
    public void AmbientDeclarationAllowsExpressionValuedImportTypeAttributes()
    {
        var config = """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "strict": true,
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["index.d.ts", "pkg.d.ts"]
            }
            """;
        using var project = TemporaryProject.Create(
            config,
            ("index.d.ts", """
                export type AmbientIdentifier = import("./pkg", { with: { payload: value } }).X;
                export type AmbientObject = import("./pkg", { with: { payload: { nested: true } } }).X;
                export type AmbientCall = import("./pkg", { with: { payload: getValue() } }).X;
                export type AmbientMode = import("./pkg", { with: { "resolution-mode": "require" } }).X;
                """),
            ("pkg.d.ts", "export interface X { value: number; }\n"));

        var loaded = ProjectLoader.Load(project.Directory);
        var result = Compiler.CompileProject(loaded, emit: false);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(0, CompilerExitCodes.FromResult(result, loaded.Options));
    }

    [Fact]
    public void AmbientDeclarationStillReportsInvalidResolutionModeAttributes()
    {
        var config = """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "strict": true,
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["invalid.d.ts", "pkg.d.ts"]
            }
            """;
        using var project = TemporaryProject.Create(
            config,
            ("invalid.d.ts", """
                export type Empty = import("./pkg", { with: {} }).X;
                export type WrongKey = import("./pkg", { with: { "other": "require" } }).X;
                export type WrongValue = import("./pkg", { with: { "resolution-mode": "invalid" } }).X;
                """),
            ("pkg.d.ts", "export interface X { value: number; }\n"));

        var loaded = ProjectLoader.Load(project.Directory);
        var result = Compiler.CompileProject(loaded, emit: false);

        Assert.Equal(
            [
                ("invalid.d.ts", 1, 45, 1464, "Type import attributes should have exactly one key - 'resolution-mode' - with value 'import' or 'require'."),
                ("invalid.d.ts", 2, 50, 1463, "'resolution-mode' is the only valid key for type import attributes."),
                ("invalid.d.ts", 3, 71, 1453, "`resolution-mode` should be either `require` or `import`."),
            ],
            FormatDiagnostics(result, project.Directory));
    }

    [Fact]
    public void InvalidImportTypeAttributeValuesReportPinnedResolutionModeDiagnostics()
    {
        var config = """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "strict": true,
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["invalid-attributes.ts", "pkg.d.ts"]
            }
            """;
        using var project = TemporaryProject.Create(
            config,
            ("invalid-attributes.ts", """
                export type Empty = import("./pkg", { with: {} }).X;
                export type TwoKeys = import("./pkg", { with: { "resolution-mode": "require", other: "x" } }).X;
                export type WrongKey = import("./pkg", { with: { other: "require" } }).X;
                export type WrongValue = import("./pkg", { with: { "resolution-mode": "invalid" } }).X;
                export type NonLiteralKey = import("./pkg", { with: { resolutionMode: "require" } }).X;
                export type NonLiteralValue = import("./pkg", { with: { "resolution-mode": mode } }).X;
                export type WrongStringKey = import("./pkg", { with: { "other": "require" } }).X;
                export type NonLiteralStringKeyValue = import("./pkg", { with: { "resolution-mode": "require", nested: { ok: true } } }).X;
                declare const mode: string;
                """),
            ("pkg.d.ts", "export interface X { value: number; }\n"));

        var loaded = ProjectLoader.Load(project.Directory);
        var result = Compiler.CompileProject(loaded, emit: false);

        Assert.Equal(
            [
                ("invalid-attributes.ts", 1, 45, 1464, "Type import attributes should have exactly one key - 'resolution-mode' - with value 'import' or 'require'."),
                ("invalid-attributes.ts", 2, 47, 1464, "Type import attributes should have exactly one key - 'resolution-mode' - with value 'import' or 'require'."),
                ("invalid-attributes.ts", 4, 71, 1453, "`resolution-mode` should be either `require` or `import`."),
                ("invalid-attributes.ts", 7, 56, 1463, "'resolution-mode' is the only valid key for type import attributes."),
                ("invalid-attributes.ts", 8, 64, 1464, "Type import attributes should have exactly one key - 'resolution-mode' - with value 'import' or 'require'."),
            ],
            FormatDiagnostics(result, project.Directory));
    }

    [Fact]
    public void StrictModeBinderTraversesImportAttributeExpressions()
    {
        var config = """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "strict": true,
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["index.ts", "pkg.d.ts"]
            }
            """;
        using var project = TemporaryProject.Create(
            config,
            ("index.ts", "export type StrictExpression = import(\"./pkg\", { with: { payload: (eval = 1) } }).X;\n"),
            ("pkg.d.ts", "export interface X { value: number; }\n"));

        var loaded = ProjectLoader.Load(project.Directory);
        var result = Compiler.CompileProject(loaded, emit: false);

        Assert.Equal(
            [("index.ts", 1, 68, 1215, "Invalid use of 'eval'. Modules are automatically in strict mode.")],
            FormatDiagnostics(result, project.Directory));
    }

    [Theory]
    [InlineData("esnext")]
    [InlineData("preserve")]
    [InlineData("node16")]
    [InlineData("node18")]
    [InlineData("node20")]
    [InlineData("nodenext")]
    public void ImportTypeResolutionModeAttributesCompileAcrossModuleOptions(string moduleKind)
    {
        var config = $$"""
            {
              "compilerOptions": {
                "target": "es2015",
                "module": "{{moduleKind}}",
                "declaration": true,
                "noEmit": true,
                "noErrorTruncation": true,
                "skipDefaultLibCheck": true
              },
              "files": ["index.ts", "pkg.d.ts"]
            }
            """;
        using var project = TemporaryProject.Create(
            config,
            ("index.ts", """
                export type RequireMode = import("./pkg.js", { with: { "resolution-mode": "require" } }).X;
                export type ImportMode = import("./pkg.js", { with: { "resolution-mode": "import" } }).X;
                """),
            ("pkg.d.ts", "export interface X { value: number; }\n"));

        var loaded = ProjectLoader.Load(project.Directory);
        var result = Compiler.CompileProject(loaded, emit: false);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(0, CompilerExitCodes.FromResult(result, loaded.Options));
    }

    [Fact]
    public void ResolutionModeSelectsConditionalPackageTargets()
    {
        var config = """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "strict": true,
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["index.ts"]
            }
            """;
        using var project = TemporaryProject.Create(
            config,
            ("index.ts", """
                export type RequireMode = import("pkg", { with: { "resolution-mode": "require" } }).RequireInterface;
                export type ImportMode = import("pkg", { with: { "resolution-mode": "import" } }).ImportInterface;
                export interface Combined extends RequireMode, ImportMode {}
                """),
            ("node_modules/pkg/package.json", """
                {
                  "name": "pkg",
                  "version": "1.0.0",
                  "exports": {
                    "import": "./import.js",
                    "require": "./require.js"
                  }
                }
                """),
            ("node_modules/pkg/import.d.ts", "export interface ImportInterface { imported: true; }\n"),
            ("node_modules/pkg/require.d.ts", "export interface RequireInterface { required: true; }\n"));

        var loaded = ProjectLoader.Load(project.Directory);
        var result = Compiler.CompileProject(loaded, emit: false);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(0, CompilerExitCodes.FromResult(result, loaded.Options));
    }

    private static string ParseAndFormat(string source)
    {
        var text = SourceText.FromString(source, "index.ts");
        var diagnostics = new DiagnosticBag();
        _ = Parser.ParseSourceFile(text, diagnostics);
        return string.Join(
            "\n",
            diagnostics.Diagnostics.Select(diagnostic =>
            {
                var position = text.GetLinePosition(diagnostic.Span.Start);
                return $"{position.Line + 1},{position.Character + 1}:TS{diagnostic.Code}:{diagnostic.Message}";
            }));
    }

    private static (string File, int Line, int Column, int Code, string Message)[] FormatDiagnostics(
        CompilationResult result,
        string projectDirectory) =>
        result.Diagnostics
            .Select(diagnostic =>
            {
                var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                return (
                    Path.GetRelativePath(projectDirectory, diagnostic.FilePath).Replace('\\', '/'),
                    position.Line + 1,
                    position.Character + 1,
                    diagnostic.Code,
                    diagnostic.Message);
            })
            .ToArray();

    private static string Normalize(string value) => value.Replace("\r\n", "\n").Trim();

    private sealed class TemporaryProject(string directory) : IDisposable
    {
        public string Directory { get; } = directory;

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-import-type-second-arg", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (relativePath, content) in files)
            {
                var fullPath = Path.Combine(directory, relativePath);
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllText(fullPath, content);
            }

            return new TemporaryProject(directory);
        }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
