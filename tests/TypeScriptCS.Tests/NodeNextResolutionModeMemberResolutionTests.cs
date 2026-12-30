using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class NodeNextResolutionModeMemberResolutionTests
{
    private const string ConditionalPackageJson = """
        {
          "name": "pkg",
          "version": "1.0.0",
          "exports": {
            "import": "./import.js",
            "require": "./require.js"
          }
        }
        """;

    [Theory]
    [InlineData("node16")]
    [InlineData("node18")]
    [InlineData("node20")]
    [InlineData("nodenext")]
    public void TypeOnlyImportAndExportResolutionModeResolvesDeclarationMembers(string moduleKind)
    {
        var config = CreateConfig(moduleKind, """["index.ts", "consumer.ts"]""");
        var (diagnostics, exitCode, files) = CompileProject(
            config,
            ("node_modules/pkg/package.json", ConditionalPackageJson),
            ("node_modules/pkg/import.d.ts", "export interface ImportInterface { importOnly: number; }\n"),
            ("node_modules/pkg/require.d.ts", "export interface RequireInterface { requireOnly: string; }\n"),
            ("bridge.d.ts", """
                export type { ImportInterface } from "pkg" with { "resolution-mode": "import" };
                export type { RequireInterface } from "pkg" with { "resolution-mode": "require" };
                """),
            ("index.ts", """
                import type { ImportInterface } from "pkg" with { "resolution-mode": "import" };
                import type { RequireInterface } from "pkg" with { "resolution-mode": "require" };
                export type { ImportInterface as ReexportedImport } from "pkg" with { "resolution-mode": "import" };
                export type { RequireInterface as ReexportedRequire } from "pkg" with { "resolution-mode": "require" };
                import type { ImportInterface as BridgeImport, RequireInterface as BridgeRequire } from "./bridge";

                export type Combined = ImportInterface & RequireInterface & BridgeImport & BridgeRequire;
                export const value: Combined = { importOnly: 1, requireOnly: "ok" };
                """),
            ("consumer.ts", """
                import type { ReexportedImport, ReexportedRequire } from "./index";

                export type ReexportedCombined = ReexportedImport & ReexportedRequire;
                export const value: ReexportedCombined = { importOnly: 1, requireOnly: "ok" };
                """));

        Assert.Empty(diagnostics);
        Assert.Equal(0, exitCode);
        Assert.Contains("bridge.d.ts", files);
        Assert.Contains("node_modules/pkg/import.d.ts", files);
        Assert.Contains("node_modules/pkg/require.d.ts", files);
    }

    [Fact]
    public void NestedConditionalExportsSelectModeSpecificDeclarationFiles()
    {
        var config = CreateConfig("node16", """["index.ts"]""");
        var (diagnostics, exitCode, files) = CompileProject(
            config,
            ("node_modules/pkg/package.json", """
                {
                  "name": "pkg",
                  "version": "1.0.0",
                  "exports": {
                    ".": {
                      "types": {
                        "import": "./types/import.d.ts",
                        "require": "./types/require.d.ts"
                      },
                      "import": "./runtime/import.js",
                      "require": "./runtime/require.js"
                    }
                  }
                }
                """),
            ("node_modules/pkg/types/import.d.ts", "export interface ImportMember { fromImport: true; }\n"),
            ("node_modules/pkg/types/require.d.ts", "export interface RequireMember { fromRequire: true; }\n"),
            ("index.ts", """
                import type { RequireMember } from "pkg";
                import type { ImportMember as ImportOverride } from "pkg" with { "resolution-mode": "import" };
                export type { ImportMember } from "pkg" with { "resolution-mode": "import" };

                export type Combined = RequireMember & ImportOverride;
                export const value: Combined = { fromImport: true, fromRequire: true };
                """));

        Assert.Empty(diagnostics);
        Assert.Equal(0, exitCode);
        Assert.Contains("node_modules/pkg/types/import.d.ts", files);
        Assert.Contains("node_modules/pkg/types/require.d.ts", files);
    }

    [Theory]
    [InlineData("node16")]
    [InlineData("node18")]
    [InlineData("node20")]
    [InlineData("nodenext")]
    public void MultiFileModeSwitchingResolvesPackageScopeAndExtensionsIndependently(string moduleKind)
    {
        var config = CreateConfig(
            moduleKind,
            """["esm-package/index.ts", "cjs-package/index.ts", "extension/mixed.mts", "extension/mixed.cts"]""");
        var (diagnostics, exitCode, files) = CompileProject(
            config,
            ("node_modules/pkg/package.json", """
                {
                  "name": "pkg",
                  "version": "1.0.0",
                  "exports": {
                    ".": {
                      "types": {
                        "import": "./types/import.d.ts",
                        "require": "./types/require.d.ts"
                      },
                      "import": "./runtime/import.js",
                      "require": "./runtime/require.js"
                    }
                  }
                }
                """),
            ("node_modules/pkg/types/import.d.ts", "export interface ImportMember { fromImport: true; }\n"),
            ("node_modules/pkg/types/require.d.ts", "export interface RequireMember { fromRequire: true; }\n"),
            ("esm-package/package.json", "{\"private\": true, \"type\": \"module\"}\n"),
            ("esm-package/index.ts", """
                import type { ImportMember } from "pkg";
                import type { RequireMember as RequireOverride } from "pkg" with { "resolution-mode": "require" };
                export type Resolution = ImportMember & RequireOverride;
                """),
            ("cjs-package/package.json", "{\"private\": true, \"type\": \"commonjs\"}\n"),
            ("cjs-package/index.ts", """
                import type { RequireMember } from "pkg";
                import type { ImportMember as ImportOverride } from "pkg" with { "resolution-mode": "import" };
                export type Resolution = RequireMember & ImportOverride;
                """),
            ("extension/mixed.mts", """
                import type { ImportMember } from "pkg";
                import type { RequireMember as RequireOverride } from "pkg" with { "resolution-mode": "require" };
                export type Resolution = ImportMember & RequireOverride;
                """),
            ("extension/mixed.cts", """
                import type { RequireMember } from "pkg";
                import type { ImportMember as ImportOverride } from "pkg" with { "resolution-mode": "import" };
                export type Resolution = RequireMember & ImportOverride;
                """));

        Assert.Empty(diagnostics);
        Assert.Equal(0, exitCode);
        Assert.Contains("esm-package/index.ts", files);
        Assert.Contains("cjs-package/index.ts", files);
        Assert.Contains("extension/mixed.mts", files);
        Assert.Contains("extension/mixed.cts", files);
        Assert.Contains("node_modules/pkg/types/import.d.ts", files);
        Assert.Contains("node_modules/pkg/types/require.d.ts", files);
    }

    [Theory]
    [InlineData("node16", 2823)]
    [InlineData("node18", 2856)]
    [InlineData("node20", 2856)]
    [InlineData("nodenext", 2856)]
    public void ResolutionModeDoesNotOverrideNonExclusiveTypeSpecifiersOrMissingExports(
        string moduleKind,
        int attributeCode)
    {
        var config = CreateConfig(moduleKind, """["index.ts"]""");
        var attributeMessage = attributeCode == 2823
            ? "Import attributes are only supported when the '--module' option is set to 'esnext', 'node18', 'node20', 'nodenext', or 'preserve'."
            : "Import attributes are not allowed on statements that compile to CommonJS 'require' calls.";

        var (diagnostics, exitCode, _) = CompileProject(
            config,
            ("node_modules/pkg/package.json", ConditionalPackageJson),
            ("node_modules/pkg/import.d.ts", "export interface ImportInterface { importOnly: number; }\n"),
            ("node_modules/pkg/require.d.ts", "export interface RequireInterface { requireOnly: string; }\n"),
            ("index.ts", """
                import { type ImportInterface } from "pkg" with { "resolution-mode": "import" };
                export { ImportInterface } from "pkg" with { "resolution-mode": "import" };
                import { MissingFromPackage } from "pkg";
                """));

        Assert.Equal(2, exitCode);
        Assert.Equal(
            Normalize($$"""
                index.ts(1,15): error TS2305: Module '"pkg"' has no exported member 'ImportInterface'.
                index.ts(1,44): error TS{{attributeCode}}: {{attributeMessage}}
                index.ts(2,10): error TS2305: Module '"pkg"' has no exported member 'ImportInterface'.
                index.ts(2,39): error TS{{attributeCode}}: {{attributeMessage}}
                index.ts(3,10): error TS2305: Module '"pkg"' has no exported member 'MissingFromPackage'.
                """),
            FormatDiagnostics(diagnostics));
    }

    private static string CreateConfig(string moduleKind, string filesJson) => $$"""
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "{{moduleKind}}",
            "declaration": true,
            "noEmit": true,
            "noErrorTruncation": true,
            "skipDefaultLibCheck": true
          },
          "files": {{filesJson}}
        }
        """;

    private static string Normalize(string value) => value.Replace("\r\n", "\n").Trim();

    private static string FormatDiagnostics(IReadOnlyList<CompiledDiagnostic> diagnostics) =>
        string.Join("\n", diagnostics.Select(static diagnostic =>
        {
            var category = diagnostic.Severity switch
            {
                DiagnosticSeverity.Error => "error",
                DiagnosticSeverity.Warning => "warning",
                _ => "message",
            };
            return $"{diagnostic.File}({diagnostic.Line},{diagnostic.Column}): {category} TS{diagnostic.Code}: {diagnostic.Message}";
        }));

    private static (CompiledDiagnostic[] Diagnostics, int ExitCode, string[] Files) CompileProject(
        string config,
        params (string Path, string Content)[] files)
    {
        using var project = TemporaryProject.Create(config, files);
        var loaded = ProjectLoader.Load(project.Directory);
        var result = Compiler.CompileProject(loaded, emit: false);
        var diagnostics = result.Diagnostics
            .Select(diagnostic =>
            {
                var source = result.Files
                    .FirstOrDefault(file => string.Equals(
                        file.Source.FilePath,
                        diagnostic.FilePath,
                        StringComparison.OrdinalIgnoreCase))?.Source
                    ?? SourceText.FromFile(diagnostic.FilePath);
                var position = source.GetLinePosition(diagnostic.Span.Start);
                var file = Path.GetRelativePath(project.Directory, diagnostic.FilePath).Replace('\\', '/');
                return new CompiledDiagnostic(
                    file,
                    position.Line + 1,
                    position.Character + 1,
                    diagnostic.Severity,
                    diagnostic.Code,
                    diagnostic.Message);
            })
            .OrderBy(static diagnostic => diagnostic.File, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Line)
            .ThenBy(static diagnostic => diagnostic.Column)
            .ThenBy(static diagnostic => diagnostic.Severity)
            .ThenBy(static diagnostic => diagnostic.Code)
            .ThenBy(static diagnostic => diagnostic.Message, StringComparer.Ordinal)
            .ToArray();
        var relativeFiles = result.Files
            .Select(file => Path.GetRelativePath(project.Directory, file.Source.FilePath).Replace('\\', '/'))
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        return (diagnostics, CompilerExitCodes.FromResult(result, loaded.Options), relativeFiles);
    }

    private sealed record CompiledDiagnostic(
        string File,
        int Line,
        int Column,
        DiagnosticSeverity Severity,
        int Code,
        string Message);

    private sealed class TemporaryProject(string directory) : IDisposable
    {
        public string Directory { get; } = directory;

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-nodenext-resolution-mode",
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
