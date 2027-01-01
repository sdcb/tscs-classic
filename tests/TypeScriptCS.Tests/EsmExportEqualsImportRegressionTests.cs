using TypeScriptCS.Compilation;
using TypeScriptCS.Project;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class EsmExportEqualsImportRegressionTests
{
    private const string EsModuleExportEqualsMessage =
        "Export assignment cannot be used when targeting ECMAScript modules. Consider using 'export default' or another module format instead.";

    [Fact]
    public void ReportsEsModuleExportEqualsAndNamedImportGuidance()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts"),
            ("a.ts", """
                class Foo {}
                export = Foo;
                """),
            ("b.ts", """
                import { Foo } from './a';
                """));

        Assert.Equal(
            [
                Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage),
                Diag("b.ts", 1, 10, 2595, "'Foo' can only be imported by using a default import."),
            ],
            diagnostics);
    }

    [Fact]
    public void AcceptsDefaultImportFromExportEqualsWithOnlyEsModuleExportDiagnostic()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts"),
            ("a.ts", """
                class Foo {}
                export = Foo;
                """),
            ("b.ts", """
                import Foo from './a';
                const value = new Foo();
                """));

        Assert.Equal([Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage)], diagnostics);
    }

    [Fact]
    public void PreservesDefaultExportNamedImportSuggestion()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts"),
            ("a.ts", """
                class Foo {}
                export default Foo;
                """),
            ("b.ts", """
                import { Foo } from './a';
                """));

        Assert.Equal(
            [
                Diag(
                    "b.ts",
                    1,
                    10,
                    2614,
                    "Module '\"./a\"' has no exported member 'Foo'. Did you mean to use 'import Foo from \"./a\"' instead?"),
            ],
            diagnostics);
    }

    [Fact]
    public void ReportsCommonJsNamedImportFromExportEqualsAsTs2616()
    {
        var diagnostics = Compile(
            Config("commonjs", "a.ts", "b.ts"),
            ("a.ts", """
                class Foo {}
                export = Foo;
                """),
            ("b.ts", """
                import { Foo } from './a';
                """));

        Assert.Equal(
            [
                Diag(
                    "b.ts",
                    1,
                    10,
                    2616,
                    "'Foo' can only be imported by using 'import Foo = require(\"./a\")' or a default import."),
            ],
            diagnostics);
    }

    [Fact]
    public void ReportsDifferentLocalImportFromExportEqualsAsTs2305()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts"),
            ("a.ts", """
                class Foo {}
                class Bar {}
                export = Foo;
                """),
            ("b.ts", """
                import { Bar } from './a';
                """));

        Assert.Equal(
            [
                Diag("a.ts", 3, 1, 1203, EsModuleExportEqualsMessage),
                Diag("b.ts", 1, 10, 2305, "Module '\"./a\"' has no exported member 'Bar'."),
            ],
            diagnostics);
    }

    [Fact]
    public void TracksAliasIdentityForExportEqualsNamedImport()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts", "c.ts"),
            ("a.ts", """
                import { Foo as Alias, Foo } from './b';
                export = Alias;
                """),
            ("b.ts", """
                export class Foo {}
                """),
            ("c.ts", """
                import { Foo } from './a';
                """));

        Assert.Equal(
            [
                Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage),
                Diag("c.ts", 1, 10, 2595, "'Foo' can only be imported by using a default import."),
            ],
            diagnostics);
    }

    [Fact]
    public void DistinguishesSameNamedAliasesToDifferentDeclarations()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts", "c.ts", "d.ts"),
            ("a.ts", """
                import { Foo as Alias } from './b';
                import { Foo } from './d';
                export = Alias;
                """),
            ("b.ts", """
                export class Foo {}
                """),
            ("d.ts", """
                export class Foo {}
                """),
            ("c.ts", """
                import { Foo } from './a';
                """));

        Assert.Equal(
            [
                Diag("a.ts", 3, 1, 1203, EsModuleExportEqualsMessage),
                Diag("c.ts", 1, 10, 2305, "Module '\"./a\"' has no exported member 'Foo'."),
            ],
            diagnostics);
    }

    [Fact]
    public void ReportsInvalidNamedReExportFromExportEqualsOnce()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts", "c.ts"),
            ("a.ts", """
                class Foo {}
                export = Foo;
                """),
            ("b.ts", """
                export { Foo } from './a';
                """),
            ("c.ts", """
                import { Foo } from './b';
                """));

        Assert.Equal(
            [
                Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage),
                Diag("b.ts", 1, 10, 2595, "'Foo' can only be imported by using a default import."),
            ],
            diagnostics);
    }

    [Fact]
    public void KeepsValidAliasedReExportOfExportEqualsDefaultClean()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts", "c.ts"),
            ("a.ts", """
                class Foo {}
                export = Foo;
                """),
            ("b.ts", """
                import Foo from './a';
                export { Foo };
                """),
            ("c.ts", """
                import { Foo } from './b';
                const value = new Foo();
                """));

        Assert.Equal([Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage)], diagnostics);
    }

    [Fact]
    public void RejectsModuleAugmentationOfClassExportEquals()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "aug.ts", "c.ts"),
            ("a.ts", """
                class Foo {}
                export = Foo;
                """),
            ("aug.ts", """
                import Foo from './a';
                declare module './a' {
                  export interface Extra { value: number; }
                }
                """),
            ("c.ts", """
                import { Extra } from './a';
                const value: Extra = { value: 1 };
                """));

        Assert.Equal(
            [
                Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage),
                Diag("aug.ts", 2, 16, 2671, "Cannot augment module './a' because it resolves to a non-module entity."),
                Diag("c.ts", 1, 10, 2305, "Module '\"./a\"' has no exported member 'Extra'."),
            ],
            diagnostics);
    }

    [Fact]
    public void KeepsNamedImportGuidanceWhenClassExportEqualsAugmentationIsRejected()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "aug.ts", "c.ts"),
            ("a.ts", """
                class Foo {}
                export = Foo;
                """),
            ("aug.ts", """
                import Foo from './a';
                declare module './a' {
                  export interface Foo { tagged: number; }
                }
                """),
            ("c.ts", """
                import { Foo } from './a';
                """));

        Assert.Equal(
            [
                Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage),
                Diag("aug.ts", 2, 16, 2671, "Cannot augment module './a' because it resolves to a non-module entity."),
                Diag("c.ts", 1, 10, 2595, "'Foo' can only be imported by using a default import."),
            ],
            diagnostics);
    }

    [Fact]
    public void AllowsModuleAugmentationWhenExportEqualsTargetIsNamespace()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "aug.ts", "c.ts"),
            ("a.ts", """
                namespace N { export class Foo {} }
                export = N;
                """),
            ("aug.ts", """
                import N from './a';
                declare module './a' {
                  interface Extra { value: number; }
                }
                """),
            ("c.ts", """
                import { Extra } from './a';
                const value: Extra = { value: 1 };
                """));

        Assert.Equal([Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage)], diagnostics);
    }

    [Fact]
    public void SkipsExtraNamedImportDiagnosticForCyclicReExport()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts", "c.ts"),
            ("a.ts", """
                export { Foo } from './b';
                """),
            ("b.ts", """
                export { Foo } from './a';
                """),
            ("c.ts", """
                import { Foo } from './a';
                """));

        Assert.Equal(
            [
                Diag("a.ts", 1, 10, 2303, "Circular definition of import alias 'Foo'."),
                Diag("b.ts", 1, 10, 2303, "Circular definition of import alias 'Foo'."),
            ],
            diagnostics);
    }

    [Fact]
    public void PreservesMissingMemberDiagnosticThroughExportStarCycle()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts", "c.ts"),
            ("a.ts", """
                export * from './b';
                """),
            ("b.ts", """
                export * from './a';
                """),
            ("c.ts", """
                import { Foo } from './a';
                """));

        Assert.Equal(
            [Diag("c.ts", 1, 10, 2305, "Module '\"./a\"' has no exported member 'Foo'.")],
            diagnostics);
    }

    [Fact]
    public void KeepsExportedMemberVisibleThroughExportStarCycle()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts", "c.ts"),
            ("a.ts", """
                export * from './b';
                """),
            ("b.ts", """
                export const Foo = 1;
                export * from './a';
                """),
            ("c.ts", """
                import { Foo } from './a';
                const value: number = Foo;
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void KeepsMixedNamedAndStarReExportCycleWithoutExtraMissingMember()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "b.ts", "c.ts"),
            ("a.ts", """
                export { Foo } from './b';
                """),
            ("b.ts", """
                export * from './a';
                """),
            ("c.ts", """
                import { Foo } from './a';
                """));

        Assert.Equal(
            [Diag("a.ts", 1, 10, 2303, "Circular definition of import alias 'Foo'.")],
            diagnostics);
    }

    [Fact]
    public void AllowsModuleAugmentationOfQualifiedNamespaceExportEquals()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "aug.ts", "c.ts"),
            ("a.ts", """
                namespace N { export namespace M { export interface X {} } }
                export = N.M;
                """),
            ("aug.ts", """
                import Ns from './a';
                declare module './a' {
                  interface Extra { value: number; }
                }
                """),
            ("c.ts", """
                import { Extra } from './a';
                const value: Extra = { value: 1 };
                """));

        Assert.Equal([Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage)], diagnostics);
    }

    [Fact]
    public void AllowsModuleAugmentationOfOptionalQualifiedNamespaceExportEquals()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "aug.ts", "c.ts"),
            ("a.ts", """
                namespace N { export namespace M { export interface X {} } }
                export = N?.M;
                """),
            ("aug.ts", """
                import Ns from './a';
                declare module './a' {
                  interface Extra { value: number; }
                }
                """),
            ("c.ts", """
                import { Extra } from './a';
                const value: Extra = { value: 1 };
                """));

        Assert.Equal([Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage)], diagnostics);
    }

    [Fact]
    public void RejectsModuleAugmentationOfQualifiedClassExportEquals()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "aug.ts"),
            ("a.ts", """
                namespace N { export class Foo {} }
                export = N.Foo;
                """),
            ("aug.ts", """
                import Ns from './a';
                declare module './a' {
                  interface Extra { value: number; }
                }
                """));

        Assert.Equal(
            [
                Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage),
                Diag("aug.ts", 2, 16, 2671, "Cannot augment module './a' because it resolves to a non-module entity."),
            ],
            diagnostics);
    }

    [Fact]
    public void RejectsModuleAugmentationOfOptionalQualifiedClassExportEquals()
    {
        var diagnostics = Compile(
            Config("es2015", "a.ts", "aug.ts"),
            ("a.ts", """
                namespace N { export class Foo {} }
                export = N?.Foo;
                """),
            ("aug.ts", """
                import Ns from './a';
                declare module './a' {
                  interface Extra { value: number; }
                }
                """));

        Assert.Equal(
            [
                Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage),
                Diag("aug.ts", 2, 16, 2671, "Cannot augment module './a' because it resolves to a non-module entity."),
            ],
            diagnostics);
    }

    [Fact]
    public void AllowsModuleAugmentationOfImportedMergedClassNamespace()
    {
        var diagnostics = Compile(
            Config("commonjs", "lib.ts", "a.ts", "aug.ts"),
            ("lib.ts", """
                export class N {}
                export namespace N {
                  export namespace M { export const X = 1; }
                }
                """),
            ("a.ts", """
                import { N } from './lib';
                export = N.M;
                """),
            ("aug.ts", """
                import A from './a';
                declare module './a' {
                  interface Extra { value: number; }
                }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void RejectsModuleAugmentationOfImportedMergedClassNamespaceMemberClass()
    {
        var diagnostics = Compile(
            Config("commonjs", "lib.ts", "a.ts", "aug.ts"),
            ("lib.ts", """
                export class N {}
                export namespace N {
                  export class M {}
                }
                """),
            ("a.ts", """
                import { N } from './lib';
                export = N.M;
                """),
            ("aug.ts", """
                import A from './a';
                declare module './a' {
                  interface Extra { value: number; }
                }
                """));

        Assert.Equal(
            [Diag("aug.ts", 2, 16, 2671, "Cannot augment module './a' because it resolves to a non-module entity.")],
            diagnostics);
    }

    [Fact]
    public void AllowsModuleAugmentationOfQualifiedEnumExportEquals()
    {
        var diagnostics = Compile(
            Config("commonjs", "a.ts", "aug.ts"),
            ("a.ts", """
                namespace N { export enum M { A } }
                export = N.M;
                """),
            ("aug.ts", """
                import Ns from './a';
                declare module './a' {
                  interface Extra { value: number; }
                }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AllowsModuleAugmentationOfImportedRenamedEnumExportEquals()
    {
        var diagnostics = Compile(
            Config("commonjs", "lib.ts", "a.ts", "aug.ts"),
            ("lib.ts", """
                export namespace N { export enum M { A } }
                """),
            ("a.ts", """
                import { N as Alias } from './lib';
                export = Alias.M;
                """),
            ("aug.ts", """
                import Ns from './a';
                declare module "./a" {
                  interface Extra { value: number; }
                }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AllowsModuleAugmentationOfQualifiedEnumWhenExportComesFirst()
    {
        var diagnostics = Compile(
            Config("commonjs", "a.ts", "aug.ts"),
            ("a.ts", """
                export = N.M;
                namespace N { export enum M { A } }
                """),
            ("aug.ts", """
                import Ns from './a';
                declare module './a' {
                  interface Extra { value: number; }
                }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void RejectsModuleAugmentationOfQualifiedEnumMemberExportEquals()
    {
        var diagnostics = Compile(
            Config("commonjs", "a.ts", "aug.ts"),
            ("a.ts", """
                namespace N { export enum M { A } }
                export = N.M.A;
                """),
            ("aug.ts", """
                import Ns from './a';
                declare module './a' {
                  interface Extra { value: number; }
                }
                """));

        Assert.Equal(
            [Diag("aug.ts", 2, 16, 2671, "Cannot augment module './a' because it resolves to a non-module entity.")],
            diagnostics);
    }

    [Fact]
    public void KeepsImportGuidanceUnderPreserveAndEsNextModuleKinds()
    {
        var preserve = Compile(
            Config("preserve", "a.ts", "b.ts"),
            ("a.ts", """
                class Foo {}
                export = Foo;
                """),
            ("b.ts", """
                import { Foo } from './a';
                """));
        Assert.Equal(
            [Diag("b.ts", 1, 10, 2595, "'Foo' can only be imported by using a default import.")],
            preserve);

        var esNext = Compile(
            Config("esnext", "a.ts", "b.ts"),
            ("a.ts", """
                class Foo {}
                export = Foo;
                """),
            ("b.ts", """
                import { Foo } from './a';
                """));
        Assert.Equal(
            [
                Diag("a.ts", 2, 1, 1203, EsModuleExportEqualsMessage),
                Diag("b.ts", 1, 10, 2595, "'Foo' can only be imported by using a default import."),
            ],
            esNext);
    }

    private static string Config(string module, params string[] files)
    {
        var fileList = string.Join(", ", files.Select(static file => "\"" + file + "\""));
        return $$"""
            {
              "compilerOptions": {
                "noErrorTruncation": true,
                "skipDefaultLibCheck": true,
                "target": "es2015",
                "module": "{{module}}",
                "esModuleInterop": true,
                "noEmit": true
              },
              "files": [{{fileList}}]
            }
            """;
    }

    private static ObservedDiagnostic[] Compile(
        string config,
        params (string Path, string Content)[] files)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-esm-export-equals",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (relativePath, content) in files)
            {
                var fullPath = Path.Combine(directory, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllText(fullPath, content);
            }

            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            return result.Diagnostics
                .Select(diagnostic =>
                {
                    var source = result.Files
                        .FirstOrDefault(file => string.Equals(
                            file.Source.FilePath,
                            diagnostic.FilePath,
                            StringComparison.OrdinalIgnoreCase))?.Source
                        ?? SourceText.FromFile(diagnostic.FilePath);
                    var position = source.GetLinePosition(diagnostic.Span.Start);
                    var file = Path.GetRelativePath(directory, diagnostic.FilePath).Replace('\\', '/');
                    return Diag(
                        file,
                        position.Line + 1,
                        position.Character + 1,
                        diagnostic.Code,
                        diagnostic.Message);
                })
                .OrderBy(static diagnostic => diagnostic.File, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Line)
                .ThenBy(static diagnostic => diagnostic.Column)
                .ThenBy(static diagnostic => diagnostic.Code)
                .ThenBy(static diagnostic => diagnostic.Message, StringComparer.Ordinal)
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static ObservedDiagnostic Diag(
        string file,
        int line,
        int column,
        int code,
        string message) => new(file, line, column, code, message);

    private sealed record ObservedDiagnostic(
        string File,
        int Line,
        int Column,
        int Code,
        string Message);
}
