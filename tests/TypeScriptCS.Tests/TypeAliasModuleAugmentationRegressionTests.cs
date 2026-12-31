using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class TypeAliasModuleAugmentationRegressionTests
{
    [Fact]
    public void ExportedAugmentationTypeAliasesResolveWithinAugmentationScope()
    {
        var diagnostics = CompileCheck(new Dictionary<string, string>
        {
            ["index.d.ts"] = "export {};",
            ["a.d.ts"] = """
                import '.';
                declare module '.' {
                  type Inner = { x: number };
                  type C = Inner;
                }
                """,
            ["main.ts"] = """
                import { C, Inner } from '.';
                const c: C = { x: 1 };
                const i: Inner = c;
                """,
        });

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ReexportedInterfaceTypeAliasInstantiationReportsBothDuplicates()
    {
        var diagnostics = CompileCheck(new Dictionary<string, string>
        {
            ["main.ts"] = """
                import {Row2, C} from '.'
                const x: ((rowData: Row2<string>) => unknown) = (rowData: Row2<any>) => (null)
                const y : C = { s: '' }
                """,
            ["a.d.ts"] = """
                import '.'
                declare module '.' {
                  type Row2<T> = {}
                  type C = { s : string }
                }
                """,
            ["index.d.ts"] = "export type {Row2} from './common';",
            ["common.d.ts"] = "export interface Row2 {}",
        });

        Assert.Equal(
            [
                ("a.d.ts", 3, 8, 2300, "Duplicate identifier 'Row2'."),
                ("index.d.ts", 1, 14, 2300, "Duplicate identifier 'Row2'."),
            ],
            diagnostics);
    }

    [Fact]
    public void DirectInterfaceTypeAliasCollisionReportsBothDuplicates()
    {
        var diagnostics = CompileCheck(new Dictionary<string, string>
        {
            ["index.d.ts"] = "export interface Row2 {}",
            ["a.d.ts"] = """
                import '.';
                declare module '.' {
                  type Row2<T> = {};
                }
                """,
        });

        Assert.Equal(
            [
                ("a.d.ts", 3, 8, 2300, "Duplicate identifier 'Row2'."),
                ("index.d.ts", 1, 18, 2300, "Duplicate identifier 'Row2'."),
            ],
            diagnostics);
    }

    [Fact]
    public void DirectInterfaceConflictPreservesOriginalTargetForDownstreamUse()
    {
        var diagnostics = CompileCheck(new Dictionary<string, string>
        {
            ["index.d.ts"] = "export interface Row2 { x: string }",
            ["a.d.ts"] = """
                import '.';
                declare module '.' {
                  type Row2 = { y: number };
                }
                """,
            ["main.ts"] = """
                import { Row2 } from '.';
                declare const r: Row2;
                const value = r.x;
                """,
        });

        Assert.Equal(
            [
                ("a.d.ts", 3, 8, 2300, "Duplicate identifier 'Row2'."),
                ("index.d.ts", 1, 18, 2300, "Duplicate identifier 'Row2'."),
            ],
            diagnostics);
    }

    [Fact]
    public void MergedDirectInterfaceTargetReportsEveryDeclaration()
    {
        var diagnostics = CompileCheck(new Dictionary<string, string>
        {
            ["index.d.ts"] = """
                export interface Row2 { x: string }
                export interface Row2 { y: number }
                """,
            ["a.d.ts"] = """
                import '.';
                declare module '.' {
                  type Row2 = {};
                }
                """,
        });

        Assert.Equal(
            [
                ("a.d.ts", 3, 8, 2300, "Duplicate identifier 'Row2'."),
                ("index.d.ts", 1, 18, 2300, "Duplicate identifier 'Row2'."),
                ("index.d.ts", 2, 18, 2300, "Duplicate identifier 'Row2'."),
            ],
            diagnostics);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("star")]
    public void ExportAliasConflictsStillExposeAugmentationSource(string shape)
    {
        var files = shape == "local"
            ? new Dictionary<string, string>
            {
                ["index.d.ts"] = """
                    interface Row2 { x: string }
                    export { Row2 };
                    """,
                ["a.d.ts"] = """
                    import '.';
                    declare module '.' {
                      type Row2<T> = {};
                    }
                    """,
                ["main.ts"] = """
                    import { Row2 } from '.';
                    declare const r: Row2<string>;
                    """,
            }
            : new Dictionary<string, string>
            {
                ["index.d.ts"] = "export * from './common';",
                ["common.d.ts"] = "export interface Row2 { x: string }",
                ["a.d.ts"] = """
                    import '.';
                    declare module '.' {
                      type Row2<T> = {};
                    }
                    """,
                ["main.ts"] = """
                    import { Row2 } from '.';
                    declare const r: Row2<string>;
                    """,
            };

        var diagnostics = CompileCheck(files);

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2300, diagnostic.Code));
        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.File == "main.ts");
    }

    [Fact]
    public void ExportStarInterfaceTypeAliasCollisionReportsResolvedTarget()
    {
        var diagnostics = CompileCheck(new Dictionary<string, string>
        {
            ["index.d.ts"] = "export * from './common';",
            ["common.d.ts"] = "export interface Row2 {}",
            ["a.d.ts"] = """
                import '.';
                declare module '.' {
                  type Row2<T> = {};
                }
                """,
        });

        Assert.Equal(
            [
                ("a.d.ts", 3, 8, 2300, "Duplicate identifier 'Row2'."),
                ("common.d.ts", 1, 18, 2300, "Duplicate identifier 'Row2'."),
            ],
            diagnostics);
    }

    [Fact]
    public void ValueOnlyReexportLegallyMergesWithAugmentationTypeAlias()
    {
        var diagnostics = CompileCheck(new Dictionary<string, string>
        {
            ["index.d.ts"] = "export { value } from './common';",
            ["common.d.ts"] = "export declare const value: number;",
            ["a.d.ts"] = """
                import '.';
                declare module '.' {
                  type value = string;
                }
                """,
            ["main.ts"] = """
                import { value } from '.';
                const n: number = value;
                const s: value = 'x';
                """,
        });

        Assert.Empty(diagnostics);
    }

    private static (string File, int Line, int Column, int Code, string Message)[] CompileCheck(
        IReadOnlyDictionary<string, string> files)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-type-alias-augmentation",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var config = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["compilerOptions"] = new Dictionary<string, object?>
                {
                    ["target"] = "es2015",
                    ["moduleResolution"] = "bundler",
                    ["noEmit"] = true,
                    ["noErrorTruncation"] = true,
                    ["skipDefaultLibCheck"] = true,
                },
                ["files"] = files.Keys.ToArray(),
            });
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (name, content) in files)
            {
                File.WriteAllText(Path.Combine(directory, name), content);
            }

            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            return result.Diagnostics
                .OrderBy(static diagnostic => Path.GetFileName(diagnostic.FilePath), StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .Select(diagnostic =>
                {
                    var file = result.Files.First(candidate =>
                        candidate.Source.FilePath == diagnostic.FilePath);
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
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
