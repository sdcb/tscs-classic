using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class CustomDeclarationFileRegressionTests
{
    private const string MissingTopLevelModifier =
        "Top-level declarations in .d.ts files must start with either a 'declare' or 'export' modifier.";

    private const string AmbientImplementation =
        "An implementation cannot be declared in ambient contexts.";

    [Fact]
    public void CustomDeclarationFileAppliesAmbientGrammarGuards()
    {
        var valid = Compile(
            SingleFileConfig("component.d.html.ts"),
            ("component.d.html.ts", """
                declare const doc: string;
                export default doc;
                export const blogPost: number;
                export class HTML5Element {
                    connectedCallback(): void;
                }
                """));

        Assert.Empty(valid.Diagnostics);
        Assert.True(Assert.Single(valid.Files).IsDeclarationFile);

        var missingModifier = Compile(
            SingleFileConfig("component.d.html.ts"),
            ("component.d.html.ts", "let value: number;\n"));
        var missingModifierDiagnostic = Assert.Single(missingModifier.Diagnostics);
        AssertDiagnostic(
            missingModifier,
            missingModifierDiagnostic,
            "component.d.html.ts",
            1,
            1,
            1046,
            MissingTopLevelModifier);

        var implementation = Compile(
            SingleFileConfig("component.d.html.ts"),
            ("component.d.html.ts", "export function implemented() {}\n"));
        var implementationDiagnostic = Assert.Single(implementation.Diagnostics);
        AssertDiagnostic(
            implementation,
            implementationDiagnostic,
            "component.d.html.ts",
            1,
            31,
            1183,
            AmbientImplementation);
    }

    [Fact]
    public void CustomDeclarationFileParticipatesInResolutionAndImportGuards()
    {
        var indirect = Compile(
            MultiFileConfig("component.d.html.ts", "bridge.d.ts", "main.ts"),
            ("component.d.html.ts", "export declare const value: number;\n"),
            ("bridge.d.ts", "export * as custom from \"./component.html\";\n"),
            ("main.ts", """
                import { custom } from "./bridge.js";
                const value: number = custom.value;
                void value;
                """));

        Assert.Empty(indirect.Diagnostics);
        Assert.True(indirect.Files.Single(file => Path.GetFileName(file.Source.FilePath) == "component.d.html.ts").IsDeclarationFile);

        var direct = Compile(
            MultiFileConfig("component.d.html.ts", "main.ts"),
            ("component.d.html.ts", "export declare const value: number;\n"),
            ("main.ts", """
                import { value } from "./component.d.html.ts";
                void value;
                """));
        var directDiagnostic = Assert.Single(direct.Diagnostics);
        AssertDiagnostic(
            direct,
            directDiagnostic,
            "main.ts",
            1,
            23,
            2846,
            "A declaration file cannot be imported without 'import type'. Did you mean to import an implementation file './component.d.html' instead?");

        var typeOnly = Compile(
            MultiFileConfig("component.d.html.ts", "main.ts"),
            ("component.d.html.ts", "export interface Shape { value: number; }\n"),
            ("main.ts", """
                import type { Shape } from "./component.d.html.ts";
                const shape = {} as Shape;
                void shape;
                """));
        Assert.Empty(typeOnly.Diagnostics);
    }

    [Fact]
    public void DeclarationFileNameBoundariesMatchPinnedOracle()
    {
        var boundaries = Compile(
            MultiFileConfig("decl.d.custom.ts", "notd.ts", "plain.dhtml.ts", "plain.d.tsx"),
            ("decl.d.custom.ts", "export const value: number;\n"),
            ("notd.ts", "export const value: number;\n"),
            ("plain.dhtml.ts", "export const value: number;\n"),
            ("plain.d.tsx", "export const value: number;\n"));

        var initializedRequired = boundaries.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .Select(diagnostic => Path.GetFileName(diagnostic.FilePath))
            .ToArray();
        Assert.Equal(["notd.ts", "plain.d.tsx", "plain.dhtml.ts"], initializedRequired);
        Assert.All(boundaries.Diagnostics, static diagnostic => Assert.Equal(1155, diagnostic.Code));
        Assert.True(boundaries.Files.Single(file => Path.GetFileName(file.Source.FilePath) == "decl.d.custom.ts").IsDeclarationFile);
        Assert.All(
            boundaries.Files.Where(file => Path.GetFileName(file.Source.FilePath) != "decl.d.custom.ts"),
            static file => Assert.False(file.IsDeclarationFile));

        var caseBoundary = Compile(
            MultiFileConfig("upper.D.html.ts", "lower.d.HTML.ts"),
            ("upper.D.html.ts", "export const value: number;\n"),
            ("lower.d.HTML.ts", "export const value: number;\n"));
        var caseDiagnostic = Assert.Single(caseBoundary.Diagnostics);
        Assert.Equal("upper.D.html.ts", Path.GetFileName(caseDiagnostic.FilePath));
        Assert.Equal(1155, caseDiagnostic.Code);
        Assert.False(caseBoundary.Files.Single(file => Path.GetFileName(file.Source.FilePath) == "upper.D.html.ts").IsDeclarationFile);
        Assert.True(caseBoundary.Files.Single(file => Path.GetFileName(file.Source.FilePath) == "lower.d.HTML.ts").IsDeclarationFile);
    }

    [Fact]
    public void PackageTypesEntryRecognizesCustomDeclarationFile()
    {
        const string config = """
            {
              "compilerOptions": {
                "strict": true,
                "noEmit": true,
                "skipDefaultLibCheck": true,
                "types": ["pkg"],
                "typeRoots": ["types"]
              },
              "files": ["main.ts"]
            }
            """;
        var result = Compile(
            config,
            ("main.ts", "const value: number = MAGIC;\n"),
            ("types/pkg/package.json", "{\"name\":\"pkg\",\"version\":\"1.0.0\",\"types\":\"./entry.d.html.ts\"}\n"),
            ("types/pkg/entry.d.html.ts", "declare const MAGIC: number;\n"));

        Assert.Empty(result.Diagnostics);
        Assert.True(result.Files.Single(file => Path.GetFileName(file.Source.FilePath) == "entry.d.html.ts").IsDeclarationFile);
    }

    [Fact]
    public void NodeDynamicImportSuggestionUsesEsmUsageModeInCommonJsFiles()
    {
        const string dynamicImport = "void import(\"./component.d.html.ts\");\n";

        foreach (var module in new[] { "node16", "node20", "nodenext" })
        {
            var result = Compile(
                NodeConfig(module, null, ["component.d.html.ts", "main.cts"]),
                ("component.d.html.ts", "export declare const value: number;\n"),
                ("main.cts", dynamicImport));
            AssertDeclarationImportDiagnostic(result, "main.cts", 1, 13, "./component.d.html.js");
        }

        var packageCommonJs = Compile(
            NodeConfig("nodenext", "nodenext", ["component.d.html.ts", "main.ts"]),
            ("package.json", "{\"type\":\"commonjs\"}\n"),
            ("component.d.html.ts", "export declare const value: number;\n"),
            ("main.ts", dynamicImport));
        AssertDeclarationImportDiagnostic(packageCommonJs, "main.ts", 1, 13, "./component.d.html.js");

        foreach (var options in new[]
                 {
                     (Allow: true, Rewrite: false),
                     (Allow: false, Rewrite: true),
                 })
        {
            var preferTs = Compile(
                NodeConfig(
                    "nodenext",
                    "nodenext",
                    ["component.d.html.ts", "main.cts"],
                    allowImportingTsExtensions: options.Allow,
                    rewriteRelativeImportExtensions: options.Rewrite),
                ("component.d.html.ts", "export declare const value: number;\n"),
                ("main.cts", dynamicImport));
            AssertDeclarationImportDiagnostic(preferTs, "main.cts", 1, 13, "./component.d.html.ts");
        }
    }

    [Fact]
    public void NodeImportEqualsSuggestionUsesCommonJsUsageModeInEsmFiles()
    {
        const string importEquals = "import mod = require(\"./component.d.html.ts\");\nvoid mod;\n";

        var extensionFile = Compile(
            NodeConfig("nodenext", "nodenext", ["component.d.html.ts", "main.mts"]),
            ("component.d.html.ts", "export declare const value: number;\n"),
            ("main.mts", importEquals));
        AssertDeclarationImportDiagnostic(extensionFile, "main.mts", 1, 22, "./component.d.html");

        var packageEsm = Compile(
            NodeConfig("nodenext", "nodenext", ["component.d.html.ts", "main.ts"]),
            ("package.json", "{\"type\":\"module\"}\n"),
            ("component.d.html.ts", "export declare const value: number;\n"),
            ("main.ts", importEquals));
        AssertDeclarationImportDiagnostic(packageEsm, "main.ts", 1, 22, "./component.d.html");

        var commonJsFile = Compile(
            NodeConfig("nodenext", "nodenext", ["component.d.html.ts", "main.cts"]),
            ("component.d.html.ts", "export declare const value: number;\n"),
            ("main.cts", importEquals));
        AssertDeclarationImportDiagnostic(commonJsFile, "main.cts", 1, 22, "./component.d.html");
    }

    [Fact]
    public void DeclarationImportSuggestionPreservesEsNextAndTypeOnlyControls()
    {
        const string staticImport = "import { value } from \"./component.d.html.ts\";\nvoid value;\n";

        var esNext = Compile(
            NodeConfig("esnext", "bundler", ["component.d.html.ts", "main.ts"]),
            ("component.d.html.ts", "export declare const value: number;\n"),
            ("main.ts", staticImport));
        AssertDeclarationImportDiagnostic(esNext, "main.ts", 1, 23, "./component.d.html.js");

        var commonJs = Compile(
            NodeConfig("commonjs", null, ["component.d.html.ts", "main.ts"]),
            ("component.d.html.ts", "export declare const value: number;\n"),
            ("main.ts", staticImport));
        AssertDeclarationImportDiagnostic(commonJs, "main.ts", 1, 23, "./component.d.html");

        var preserve = Compile(
            NodeConfig(
                "preserve",
                "bundler",
                ["component.d.html.ts", "main.ts"],
                resolvePackageJsonExports: true),
            ("component.d.html.ts", "export declare const value: number;\n"),
            ("main.ts", staticImport));
        AssertDeclarationImportDiagnostic(preserve, "main.ts", 1, 23, "./component.d.html.js");

        var typeOnly = Compile(
            NodeConfig("nodenext", "nodenext", ["component.d.html.ts", "main.cts"]),
            ("component.d.html.ts", "export interface Shape { value: number; }\n"),
            ("main.cts", """
                import type { Shape } from "./component.d.html.ts";
                const shape = {} as Shape;
                void shape;
                """));
        Assert.Empty(typeOnly.Diagnostics);
    }

    [Fact]
    public void DeclarationFileConsumerStillReportsTs2846ButAllowsTypeOnlyImport()
    {
        var emittable = Compile(
            NodeConfig("nodenext", "nodenext", ["component.d.html.ts", "main.d.ts"]),
            ("component.d.html.ts", "export declare const value: number;\n"),
            ("main.d.ts", """
                import { value } from "./component.d.html.ts";
                export declare const result: typeof value;
                """));
        AssertDeclarationImportDiagnostic(emittable, "main.d.ts", 1, 23, "./component.d.html");

        var typeOnly = Compile(
            NodeConfig("nodenext", "nodenext", ["component.d.html.ts", "main.d.ts"]),
            ("component.d.html.ts", "export interface Shape { value: number; }\n"),
            ("main.d.ts", """
                import type { Shape } from "./component.d.html.ts";
                export declare const result: Shape;
                """));
        Assert.Empty(typeOnly.Diagnostics);
    }

    private static string SingleFileConfig(string fileName) =>
        $$"""
            {
              "compilerOptions": {
                "target": "es2020",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true,
                "skipDefaultLibCheck": true,
                "types": []
              },
              "files": ["{{fileName}}"]
            }
            """;

    private static string MultiFileConfig(params string[] files) =>
        $$"""
            {
              "compilerOptions": {
                "target": "es2020",
                "module": "commonjs",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true,
                "skipDefaultLibCheck": true,
                "types": []
              },
              "files": [{{string.Join(", ", files.Select(static file => "\"" + file + "\""))}}]
            }
            """;

    private static string NodeConfig(
        string module,
        string? moduleResolution,
        string[] files,
        bool allowImportingTsExtensions = false,
        bool rewriteRelativeImportExtensions = false,
        bool resolvePackageJsonExports = false)
    {
        var compilerOptions = new Dictionary<string, object?>
        {
            ["target"] = "es2020",
            ["module"] = module,
            ["strict"] = true,
            ["noEmit"] = true,
            ["noErrorTruncation"] = true,
            ["skipDefaultLibCheck"] = true,
            ["types"] = Array.Empty<string>(),
        };
        if (moduleResolution is not null)
        {
            compilerOptions["moduleResolution"] = moduleResolution;
        }

        if (allowImportingTsExtensions)
        {
            compilerOptions["allowImportingTsExtensions"] = true;
        }

        if (rewriteRelativeImportExtensions)
        {
            compilerOptions["rewriteRelativeImportExtensions"] = true;
        }

        if (resolvePackageJsonExports)
        {
            compilerOptions["resolvePackageJsonExports"] = true;
        }

        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = compilerOptions,
            ["files"] = files,
        });
    }

    private static void AssertDeclarationImportDiagnostic(
        CompilationResult result,
        string fileName,
        int line,
        int column,
        string suggestedPath)
    {
        var diagnostic = Assert.Single(result.Diagnostics);
        AssertDiagnostic(
            result,
            diagnostic,
            fileName,
            line,
            column,
            2846,
            $"A declaration file cannot be imported without 'import type'. Did you mean to import an implementation file '{suggestedPath}' instead?");
    }

    private static void AssertDiagnostic(
        CompilationResult result,
        Diagnostic diagnostic,
        string fileName,
        int line,
        int column,
        int code,
        string message)
    {
        var file = result.Files.Single(candidate => Path.GetFileName(candidate.Source.FilePath) == fileName);
        var position = file.Source.GetLinePosition(diagnostic.Span.Start);
        Assert.Equal(fileName, Path.GetFileName(diagnostic.FilePath));
        Assert.Equal((line, column, code, message), (position.Line + 1, position.Character + 1, diagnostic.Code, diagnostic.Message));
    }

    private static CompilationResult Compile(
        string config,
        params (string Path, string Content)[] files)
    {
        using var project = TemporaryProject.Create(config, files);
        return Compiler.CompileProject(ProjectLoader.Load(project.Directory), emit: false);
    }

    private sealed class TemporaryProject(string directory) : IDisposable
    {
        public string Directory { get; } = directory;

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-custom-declaration-file",
                Guid.NewGuid().ToString("N"));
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
