using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class AmbientRelativeImportExportRegressionTests
{
    [Fact]
    public void RelativeStarReExportInScriptAmbientModuleIsNotResolved()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  export * from \"./src/target\";\n}\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { value } from \"ambient-pkg\";\nexport const bad: number = value;\n",
            },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [("consumer.ts", 1, 10, 2305, "Module '\"ambient-pkg\"' has no exported member 'value'.")],
            diagnostics);
    }

    [Fact]
    public void RelativeStarReExportInSubdirectoryAmbientModuleIsNotResolved()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "// ambient declaration in src/types\n",
                ["src/types/ambient.d.ts"] = "declare module \"ambient-pkg\" {\n  export * from \"../target\";\n}\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { value } from \"ambient-pkg\";\nexport const bad: number = value;\n",
            },
            fileOrder: ["global.d.ts", "src/types/ambient.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [("consumer.ts", 1, 10, 2305, "Module '\"ambient-pkg\"' has no exported member 'value'.")],
            diagnostics);
    }

    [Fact]
    public void RelativeImportTypeInScriptAmbientModuleBindsUnknownAlias()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  import type { Value } from \"./src/target\";\n  export type Wrapped = Value;\n}\n",
                ["src/target.ts"] = "export type Value = string;\n",
                ["src/consumer.ts"] = "import type { Wrapped } from \"ambient-pkg\";\nexport const bad: Wrapped = 1;\n",
            },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void RelativeNamedReExportInScriptAmbientModuleBindsUnknownAlias()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  export { value } from \"./src/target\";\n}\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { value } from \"ambient-pkg\";\nexport const bad: number = value;\n",
            },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void RelativeImportQueryInScriptAmbientModuleResolvesFromDeclaringFile()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-query\" {\n  export interface Extra { label: string; }\n}\n",
                ["src/types/query.d.ts"] = "declare module \"ambient-query\" {\n  export type Wrapped = import(\"../nested/target\").Value;\n}\n",
                ["src/nested/target.ts"] = "export type Value = string;\n",
                ["src/consumer.ts"] = "import type { Wrapped, Extra } from \"ambient-query\";\nexport const bad: Wrapped = 1;\nexport const extra: Extra = { label: \"x\" };\n",
            },
            fileOrder: ["global.d.ts", "src/types/query.d.ts", "src/nested/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [("consumer.ts", 2, 14, 2322, "Type 'number' is not assignable to type 'string'.")],
            diagnostics);
    }

    [Fact]
    public void ExternalModuleAugmentationStillMergesRelativeTarget()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["src/target.ts"] = "export interface Box { base: number; }\n",
                ["src/augment.ts"] = "import type { Box } from \"./target\";\ndeclare module \"./target\" {\n  interface Box { extra: string; }\n}\n",
                ["src/consumer.ts"] = "import type { Box } from \"./target\";\nimport \"./augment\";\ndeclare const box: Box;\nexport const base: number = box.base;\nexport const extra: string = box.extra;\n",
            },
            fileOrder: ["src/target.ts", "src/augment.ts", "src/consumer.ts"]);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void PathMappedStarReExportInScriptAmbientModuleStillResolves()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  export * from \"@target\";\n}\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { value } from \"ambient-pkg\";\nexport const bad: number = value;\n",
            },
            extraOptions: new Dictionary<string, object?>
            {
                ["paths"] = new Dictionary<string, object?>
                {
                    ["@target"] = new[] { "./src/target.ts" },
                },
            },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [("consumer.ts", 2, 14, 2322, "Type 'string' is not assignable to type 'number'.")],
            diagnostics);
    }

    [Fact]
    public void PathMappedBridgeKeepsRelativeReExportInRealModule()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  export * from \"@bridge\";\n}\n",
                ["types/bridge.d.ts"] = "export * from \"../src/target\";\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { value } from \"ambient-pkg\";\nexport const bad: number = value;\n",
            },
            extraOptions: new Dictionary<string, object?>
            {
                ["paths"] = new Dictionary<string, object?>
                {
                    ["@bridge"] = new[] { "./types/bridge" },
                },
            },
            fileOrder: ["global.d.ts", "types/bridge.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [("consumer.ts", 2, 14, 2322, "Type 'string' is not assignable to type 'number'.")],
            diagnostics);
    }

    [Fact]
    public void CrossFileAmbientAliasStillResolves()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["types/value.d.ts"] = "declare module \"ambient-value\" {\n  export type Value = string;\n}\n",
                ["types/alias.d.ts"] = "declare module \"ambient-pkg\" {\n  import type { Value } from \"ambient-value\";\n  export type Copy = Value;\n}\n",
                ["src/consumer.ts"] = "import type { Copy } from \"ambient-pkg\";\nimport type { Value } from \"ambient-value\";\nexport const badCopy: Copy = 1;\nexport const badValue: Value = 1;\n",
            },
            fileOrder: ["types/value.d.ts", "types/alias.d.ts", "src/consumer.ts"]);

        Assert.Equal(
            [
                ("consumer.ts", 3, 14, 2322, "Type 'number' is not assignable to type 'string'."),
                ("consumer.ts", 4, 14, 2322, "Type 'number' is not assignable to type 'string'."),
            ],
            diagnostics);
    }

    [Fact]
    public void RelativeImportEqualsExportInScriptAmbientModuleBindsUnknownAlias()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  export import Target = require(\"./src/target\");\n}\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { Target } from \"ambient-pkg\";\nexport const use: number = Target;\n",
            },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void RelativeImportEqualsExportWithLibCheckReportsTs2439()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  export import Target = require(\"./src/target\");\n}\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { Target } from \"ambient-pkg\";\nexport const use: number = Target;\n",
            },
            extraOptions: new Dictionary<string, object?> { ["skipLibCheck"] = false },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [("global.d.ts", 2, 3, 2439, "Import or export declaration in an ambient module declaration cannot reference module through relative module name.")],
            diagnostics);
    }

    [Fact]
    public void RelativeStarReExportWithLibCheckReportsTs2439AndConsumerTs2305()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  export * from \"./src/target\";\n}\n",
                ["src/target.ts"] = "export const value: number = 1;\n",
                ["src/consumer.ts"] = "import { value } from \"ambient-pkg\";\nexport const bad: number = value;\n",
            },
            extraOptions: new Dictionary<string, object?> { ["skipLibCheck"] = false },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [
                ("consumer.ts", 1, 10, 2305, "Module '\"ambient-pkg\"' has no exported member 'value'."),
                ("global.d.ts", 2, 3, 2439, "Import or export declaration in an ambient module declaration cannot reference module through relative module name."),
            ],
            diagnostics);
    }

    [Fact]
    public void RelativeNamedReExportWithLibCheckReportsOnlyTs2439()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  export { value } from \"./src/target\";\n}\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { value } from \"ambient-pkg\";\nexport const use: number = value;\n",
            },
            extraOptions: new Dictionary<string, object?> { ["skipLibCheck"] = false },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [("global.d.ts", 2, 3, 2439, "Import or export declaration in an ambient module declaration cannot reference module through relative module name.")],
            diagnostics);
    }

    [Fact]
    public void RelativeImportTypeWithLibCheckReportsTs2439AndDeferredTs2307()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  import type { Value } from \"./src/target\";\n  export type Wrapped = Value;\n}\n",
                ["src/target.ts"] = "export type Value = string;\n",
                ["src/consumer.ts"] = "import type { Wrapped } from \"ambient-pkg\";\nexport const ok: Wrapped = 1;\n",
            },
            extraOptions: new Dictionary<string, object?> { ["skipLibCheck"] = false },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [
                ("global.d.ts", 2, 3, 2439, "Import or export declaration in an ambient module declaration cannot reference module through relative module name."),
                ("global.d.ts", 2, 30, 2307, "Cannot find module './src/target' or its corresponding type declarations."),
            ],
            diagnostics);
    }

    [Fact]
    public void NamespaceImportUseWithLibCheckReportsTs2439AndDeferredTs2307()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  import * as Target from \"./src/target\";\n  export const mirrored: typeof Target;\n}\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { mirrored } from \"ambient-pkg\";\nexport const ok: number = mirrored;\n",
            },
            extraOptions: new Dictionary<string, object?> { ["skipLibCheck"] = false },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [
                ("global.d.ts", 2, 3, 2439, "Import or export declaration in an ambient module declaration cannot reference module through relative module name."),
                ("global.d.ts", 2, 27, 2307, "Cannot find module './src/target' or its corresponding type declarations."),
            ],
            diagnostics);
    }

    [Fact]
    public void LocalImportEqualsUseWithLibCheckReportsTs2439AndDeferredTs2307()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  import Target = require(\"./src/target\");\n  export const mirrored: typeof Target;\n}\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { mirrored } from \"ambient-pkg\";\nexport const ok: number = mirrored;\n",
            },
            extraOptions: new Dictionary<string, object?> { ["skipLibCheck"] = false },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Equal(
            [
                ("global.d.ts", 2, 3, 2439, "Import or export declaration in an ambient module declaration cannot reference module through relative module name."),
                ("global.d.ts", 2, 27, 2307, "Cannot find module './src/target' or its corresponding type declarations."),
            ],
            diagnostics);
    }

    [Fact]
    public void NonRelativeImportEqualsExportStillResolves()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-other\" {\n  export const value: string;\n}\ndeclare module \"ambient-pkg\" {\n  export import Target = require(\"ambient-other\");\n}\n",
                ["src/consumer.ts"] = "import { Target } from \"ambient-pkg\";\nexport const use: string = Target.value;\n",
            },
            fileOrder: ["global.d.ts", "src/consumer.ts"]);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void PathMappedImportEqualsExportStillResolves()
    {
        var diagnostics = CompileCheck(
            new Dictionary<string, string>
            {
                ["global.d.ts"] = "declare module \"ambient-pkg\" {\n  export import Target = require(\"@target\");\n}\n",
                ["src/target.ts"] = "export const value: string = \"x\";\n",
                ["src/consumer.ts"] = "import { Target } from \"ambient-pkg\";\nexport const use: string = Target.value;\n",
            },
            extraOptions: new Dictionary<string, object?>
            {
                ["paths"] = new Dictionary<string, object?>
                {
                    ["@target"] = new[] { "./src/target.ts" },
                },
            },
            fileOrder: ["global.d.ts", "src/target.ts", "src/consumer.ts"]);

        Assert.Empty(diagnostics);
    }

    private static (string File, int Line, int Column, int Code, string Message)[] CompileCheck(
        IReadOnlyDictionary<string, string> files,
        IReadOnlyDictionary<string, object?>? extraOptions = null,
        IReadOnlyList<string>? fileOrder = null)
    {
        var compilerOptions = new Dictionary<string, object?>
        {
            ["target"] = "es2022",
            ["module"] = "es2020",
            ["moduleResolution"] = "bundler",
            ["strict"] = true,
            ["noEmit"] = true,
            ["skipLibCheck"] = true,
        };
        if (extraOptions is not null)
        {
            foreach (var pair in extraOptions)
            {
                compilerOptions[pair.Key] = pair.Value;
            }
        }

        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = compilerOptions,
            ["files"] = fileOrder ?? files.Keys.ToArray(),
        });
        using var project = TemporaryProject.Create(
            config,
            files.Select(static pair => (pair.Key, pair.Value)).ToArray());
        var result = Compiler.CompileProject(ProjectLoader.Load(project.Directory), emit: false);
        return result.Diagnostics
            .OrderBy(static diagnostic => Path.GetFileName(diagnostic.FilePath), StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ThenBy(static diagnostic => diagnostic.Code)
            .Select(diagnostic =>
            {
                var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                return (
                    Path.GetFileName(diagnostic.FilePath),
                    position.Line + 1,
                    position.Character + 1,
                    diagnostic.Code,
                    diagnostic.Message);
            })
            .ToArray();
    }

    private sealed class TemporaryProject : IDisposable
    {
        private TemporaryProject(string directory) => Directory = directory;

        public string Directory { get; }

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-ambient-relative-import-export",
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
