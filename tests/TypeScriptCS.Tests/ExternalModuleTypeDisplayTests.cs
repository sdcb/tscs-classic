using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class ExternalModuleTypeDisplayTests
{
    [Fact]
    public void ReportsCrossModuleSameNamedClassesWithModuleQualifiedDisplays()
    {
        var files = new Dictionary<string, string>
        {
            ["a.ts"] = "export class A { p = 1; }\n",
            ["b.ts"] = "export class A { p = \"s\"; }\n",
            ["main.ts"] = """
                import { A as A1 } from "./a";
                import { A as A1Again } from "./a";
                import { A as A2 } from "./b";
                declare const a: A1;
                declare const b: A2;
                const toB: A2 = a;
                const toA: A1 = b;
                const same: A1Again = a;
                """,
        };

        var (root, diagnostics) = CompileProject(
            files,
            ["a.ts", "b.ts", "main.ts"]);
        var aDisplay = $"import(\"{root}/a\").A";
        var bDisplay = $"import(\"{root}/b\").A";

        Assert.Equal(
            [
                (
                    6,
                    7,
                    2322,
                    $"Type '{aDisplay}' is not assignable to type '{bDisplay}'.\n" +
                    "  Types of property 'p' are incompatible.\n" +
                    "    Type 'number' is not assignable to type 'string'."),
                (
                    7,
                    7,
                    2322,
                    $"Type '{bDisplay}' is not assignable to type '{aDisplay}'.\n" +
                    "  Types of property 'p' are incompatible.\n" +
                    "    Type 'string' is not assignable to type 'number'."),
            ],
            diagnostics);
    }

    [Fact]
    public void QualifiesCrossModuleTypesWhileKeepingSameModuleNamesShort()
    {
        var files = new Dictionary<string, string>
        {
            ["class-a.ts"] = "export class C { p = 1; }\n",
            ["interface-a.ts"] = "export interface I { p: number; }\n",
            ["interface-b.ts"] = "export interface I { p: string; }\n",
            ["alias-a.ts"] = "export type T = { p: number };\n",
            ["alias-b.ts"] = "export type T = { p: string };\n",
            ["nested-a.ts"] = "export namespace N { export class C { p = 1; } }\n",
            ["nested-b.ts"] = "export namespace N { export class C { p = \"s\"; } }\n",
            ["enum-a.ts"] = "export enum E { A = 1 }\n",
            ["main.ts"] = """
                import { I as I1 } from "./interface-a";
                import { I as I2 } from "./interface-b";
                import { T as T1 } from "./alias-a";
                import { T as T2 } from "./alias-b";
                import { N as N1 } from "./nested-a";
                import { N as N2 } from "./nested-b";
                import { E as ImportedE } from "./enum-a";
                import { C as ImportedC } from "./class-a";

                declare const i1: I1;
                const i2: I2 = i1;
                declare const t1: T1;
                const t2: T2 = t1;
                declare const n1: N1.C;
                const n2: N2.C = n1;

                class C { p = "s"; }
                declare const localC: C;
                const badC: ImportedC = localC;

                interface I { p: boolean; }
                declare const localI: I;
                const badI: I1 = localI;

                class Box<E> {
                    value!: E;
                    set(source: ImportedE) { this.value = source; }
                }
                """,
        };

        var (root, diagnostics) = CompileProject(
            files,
            [
                "class-a.ts", "interface-a.ts", "interface-b.ts", "alias-a.ts", "alias-b.ts",
                "nested-a.ts", "nested-b.ts", "enum-a.ts", "main.ts",
            ]);

        Assert.Equal(
            [
                (
                    11,
                    7,
                    2322,
                    $"Type 'import(\"{root}/interface-a\").I' is not assignable to type 'import(\"{root}/interface-b\").I'.\n" +
                    "  Types of property 'p' are incompatible.\n" +
                    "    Type 'number' is not assignable to type 'string'."),
                (
                    13,
                    7,
                    2322,
                    $"Type 'import(\"{root}/alias-a\").T' is not assignable to type 'import(\"{root}/alias-b\").T'.\n" +
                    "  Types of property 'p' are incompatible.\n" +
                    "    Type 'number' is not assignable to type 'string'."),
                (
                    15,
                    7,
                    2322,
                    $"Type 'import(\"{root}/nested-a\").N.C' is not assignable to type 'import(\"{root}/nested-b\").N.C'.\n" +
                    "  Types of property 'p' are incompatible.\n" +
                    "    Type 'number' is not assignable to type 'string'."),
                (
                    19,
                    7,
                    2322,
                    $"Type 'C' is not assignable to type 'import(\"{root}/class-a\").C'.\n" +
                    "  Types of property 'p' are incompatible.\n" +
                    "    Type 'string' is not assignable to type 'number'."),
                (
                    23,
                    7,
                    2322,
                    $"Type 'I' is not assignable to type 'import(\"{root}/interface-a\").I'.\n" +
                    "  Types of property 'p' are incompatible.\n" +
                    "    Type 'boolean' is not assignable to type 'number'."),
                (
                    27,
                    30,
                    2322,
                    $"Type 'import(\"{root}/enum-a\").E' is not assignable to type 'E'.\n" +
                    $"  'E' could be instantiated with an arbitrary type which could be unrelated to 'import(\"{root}/enum-a\").E'."),
            ],
            diagnostics);
    }

    [Fact]
    public void QualifiesCrossModuleCompositeContainersAndGenericAliases()
    {
        var files = new Dictionary<string, string>
        {
            ["a.ts"] = "export class A { p = 1; }\n",
            ["b.ts"] = "export class A { p = \"s\"; }\n",
            ["shared.ts"] = "export interface Box<T> { value: T; }\nexport type Pair<T> = [T, string];\nexport class Holder<T> { value!: T; }\n",
            ["main.ts"] = """
                import { A as A1 } from "./a";
                import { A as A2 } from "./b";
                import { Box, Holder, Pair } from "./shared";

                declare const arr1: A1[];
                const arr2: A2[] = arr1;
                declare const ro1: readonly A1[];
                const ro2: readonly A2[] = ro1;
                declare const tuple1: [A1, string];
                const tuple2: [A2, string] = tuple1;
                declare const nested1: [A1[], A1];
                const nested2: [A2[], A2] = nested1;
                declare const box1: Box<A1>;
                const box2: Box<A2> = box1;
                declare const boxArr1: Box<A1[]>;
                const boxArr2: Box<A2[]> = boxArr1;
                declare const pair1: Pair<A1>;
                const pair2: Pair<A2> = pair1;

                declare const holder1: Holder<A1>;
                const holder2: Holder<A2> = holder1;
                """,
        };

        var (root, diagnostics) = CompileProject(
            files,
            ["a.ts", "b.ts", "shared.ts", "main.ts"]);
        var a = $"import(\"{root}/a\").A";
        var b = $"import(\"{root}/b\").A";
        var box = $"import(\"{root}/shared\").Box";
        var holder = $"import(\"{root}/shared\").Holder";
        var pair = $"import(\"{root}/shared\").Pair";

        Assert.Equal(
            [
                (
                    6,
                    7,
                    2322,
                    $"Type '{a}[]' is not assignable to type '{b}[]'.\n" +
                    $"  Type '{a}' is not assignable to type '{b}'.\n" +
                    "    Types of property 'p' are incompatible.\n" +
                    "      Type 'number' is not assignable to type 'string'."),
                (
                    8,
                    7,
                    2322,
                    $"Type 'readonly {a}[]' is not assignable to type 'readonly {b}[]'.\n" +
                    $"  Type '{a}' is not assignable to type '{b}'.\n" +
                    "    Types of property 'p' are incompatible.\n" +
                    "      Type 'number' is not assignable to type 'string'."),
                (
                    10,
                    7,
                    2322,
                    $"Type '[{a}, string]' is not assignable to type '[{b}, string]'.\n" +
                    "  Type at position 0 in source is not compatible with type at position 0 in target.\n" +
                    $"    Type '{a}' is not assignable to type '{b}'.\n" +
                    "      Types of property 'p' are incompatible.\n" +
                    "        Type 'number' is not assignable to type 'string'."),
                (
                    12,
                    7,
                    2322,
                    $"Type '[{a}[], {a}]' is not assignable to type '[{b}[], {b}]'.\n" +
                    "  Type at position 0 in source is not compatible with type at position 0 in target.\n" +
                    $"    Type '{a}[]' is not assignable to type '{b}[]'.\n" +
                    $"      Type '{a}' is not assignable to type '{b}'.\n" +
                    "        Types of property 'p' are incompatible.\n" +
                    "          Type 'number' is not assignable to type 'string'."),
                (
                    14,
                    7,
                    2322,
                    $"Type '{box}<{a}>' is not assignable to type '{box}<{b}>'.\n" +
                    $"  Type '{a}' is not assignable to type '{b}'.\n" +
                    "    Types of property 'p' are incompatible.\n" +
                    "      Type 'number' is not assignable to type 'string'."),
                (
                    16,
                    7,
                    2322,
                    $"Type '{box}<{a}[]>' is not assignable to type '{box}<{b}[]>'.\n" +
                    $"  Type '{a}[]' is not assignable to type '{b}[]'.\n" +
                    $"    Type '{a}' is not assignable to type '{b}'.\n" +
                    "      Types of property 'p' are incompatible.\n" +
                    "        Type 'number' is not assignable to type 'string'."),
                (
                    18,
                    7,
                    2322,
                    $"Type '{pair}<{a}>' is not assignable to type '{pair}<{b}>'.\n" +
                    "  Type at position 0 in source is not compatible with type at position 0 in target.\n" +
                    $"    Type '{a}' is not assignable to type '{b}'.\n" +
                    "      Types of property 'p' are incompatible.\n" +
                    "        Type 'number' is not assignable to type 'string'."),
                (
                    21,
                    7,
                    2322,
                    $"Type '{holder}<{a}>' is not assignable to type '{holder}<{b}>'.\n" +
                    $"  Type '{a}' is not assignable to type '{b}'.\n" +
                    "    Types of property 'p' are incompatible.\n" +
                    "      Type 'number' is not assignable to type 'string'."),
            ],
            diagnostics);
    }

    [Fact]
    public void QualifiesCompositeDisplaysAcrossReverseOrderAliasAndDistinctNames()
    {
        var files = new Dictionary<string, string>
        {
            ["a.ts"] = "export class A { p = 1; }\n",
            ["b.ts"] = "export class A { p = \"s\"; }\n",
            ["c.ts"] = "export class B { p = true; }\n",
            ["class-a.ts"] = "export class C { p = 1; }\n",
            ["shared.ts"] = "export interface Box<T> { value: T; }\nexport type Pair<T> = [T, string];\n",
            ["main.ts"] = """
                import { A as A1 } from "./a";
                import { A as A2 } from "./b";
                import { B } from "./c";
                import { C as ImportedC } from "./class-a";
                import { Box, Pair } from "./shared";

                declare const arr2: A2[];
                const arrBack: A1[] = arr2;
                declare const tuple1: [string, A1];
                const tuple2: [string, A2] = tuple1;
                declare const box2: Box<A2>;
                const boxBack: Box<A1> = box2;
                declare const pair2: Pair<A2>;
                const pairBack: Pair<A1> = pair2;

                declare const distinctA: A1[];
                const distinctB: B[] = distinctA;
                declare const same1: A1[];
                const same2: A1[] = same1;

                class C { p = "s"; }
                declare const importedArr: ImportedC[];
                const localTarget: C[] = importedArr;
                """,
        };

        var (root, diagnostics) = CompileProject(
            files,
            ["a.ts", "b.ts", "c.ts", "class-a.ts", "shared.ts", "main.ts"]);
        var a = $"import(\"{root}/a\").A";
        var b = $"import(\"{root}/b\").A";
        var box = $"import(\"{root}/shared\").Box";
        var pair = $"import(\"{root}/shared\").Pair";
        var importedC = $"import(\"{root}/class-a\").C";

        Assert.Equal(
            [
                (
                    8,
                    7,
                    2322,
                    $"Type '{b}[]' is not assignable to type '{a}[]'.\n" +
                    $"  Type '{b}' is not assignable to type '{a}'.\n" +
                    "    Types of property 'p' are incompatible.\n" +
                    "      Type 'string' is not assignable to type 'number'."),
                (
                    10,
                    7,
                    2322,
                    $"Type '[string, {a}]' is not assignable to type '[string, {b}]'.\n" +
                    "  Type at position 1 in source is not compatible with type at position 1 in target.\n" +
                    $"    Type '{a}' is not assignable to type '{b}'.\n" +
                    "      Types of property 'p' are incompatible.\n" +
                    "        Type 'number' is not assignable to type 'string'."),
                (
                    12,
                    7,
                    2322,
                    $"Type '{box}<{b}>' is not assignable to type '{box}<{a}>'.\n" +
                    $"  Type '{b}' is not assignable to type '{a}'.\n" +
                    "    Types of property 'p' are incompatible.\n" +
                    "      Type 'string' is not assignable to type 'number'."),
                (
                    14,
                    7,
                    2322,
                    $"Type '{pair}<{b}>' is not assignable to type '{pair}<{a}>'.\n" +
                    "  Type at position 0 in source is not compatible with type at position 0 in target.\n" +
                    $"    Type '{b}' is not assignable to type '{a}'.\n" +
                    "      Types of property 'p' are incompatible.\n" +
                    "        Type 'string' is not assignable to type 'number'."),
                (
                    17,
                    7,
                    2322,
                    "Type 'A[]' is not assignable to type 'B[]'.\n" +
                    "  Type 'A' is not assignable to type 'B'.\n" +
                    "    Types of property 'p' are incompatible.\n" +
                    "      Type 'number' is not assignable to type 'boolean'."),
                (
                    23,
                    7,
                    2322,
                    $"Type '{importedC}[]' is not assignable to type 'C[]'.\n" +
                    $"  Type '{importedC}' is not assignable to type 'C'.\n" +
                    "    Types of property 'p' are incompatible.\n" +
                    "      Type 'number' is not assignable to type 'string'."),
            ],
            diagnostics);
    }

    [Fact]
    public void QualifiesAnonymousObjectAndUnionMembersButNotDistinctLocalNames()
    {
        var files = new Dictionary<string, string>
        {
            ["a.ts"] = "export class A { p = 1; }\n",
            ["b.ts"] = "export class A { p = \"s\"; }\n",
            ["main.ts"] = """
                import { A as A1 } from "./a";
                import { A as A2 } from "./b";

                declare const obj1: { value: A1 };
                const obj2: { value: A2 } = obj1;
                declare const union1: A1 | null;
                const union2: A2 | null = union1;
                class A { p = 1; }
                declare const localA: A;
                const localOk: A = localA;

                declare const promise1: Promise<A1>;
                const promise2: Promise<A2> = promise1;
                """,
        };

        var (root, diagnostics) = CompileProject(files, ["a.ts", "b.ts", "main.ts"]);
        var a = $"import(\"{root}/a\").A";
        var b = $"import(\"{root}/b\").A";

        Assert.Equal(
            [
                (
                    5,
                    7,
                    2322,
                    $"Type '{{ value: {a}; }}' is not assignable to type '{{ value: {b}; }}'.\n" +
                    "  The types of 'value.p' are incompatible between these types.\n" +
                    "    Type 'number' is not assignable to type 'string'."),
                (
                    7,
                    7,
                    2322,
                    $"Type '{a} | null' is not assignable to type '{b} | null'.\n" +
                    $"  Type '{a}' is not assignable to type '{b}'.\n" +
                    "    Types of property 'p' are incompatible.\n" +
                    "      Type 'number' is not assignable to type 'string'."),
                (
                    13,
                    7,
                    2322,
                    $"Type 'Promise<{a}>' is not assignable to type 'Promise<{b}>'.\n" +
                    $"  Type '{a}' is not assignable to type '{b}'.\n" +
                    "    Types of property 'p' are incompatible.\n" +
                    "      Type 'number' is not assignable to type 'string'."),
            ],
            diagnostics);
    }

    private static (string Root, (int Line, int Column, int Code, string Message)[] Diagnostics) CompileProject(
        IReadOnlyDictionary<string, string> files,
        string[] fileOrder)
    {
        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = new Dictionary<string, object?>
            {
                ["noEmit"] = true,
                ["strict"] = true,
                ["noErrorTruncation"] = true,
                ["skipDefaultLibCheck"] = true,
                ["target"] = "es2022",
                ["module"] = "esnext",
            },
            ["files"] = fileOrder,
        });
        var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-external-module-display", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (name, text) in files)
            {
                File.WriteAllText(Path.Combine(directory, name), text);
            }

            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            var mainFile = result.Files.First(static file => Path.GetFileName(file.Source.FilePath) == "main.ts");
            var root = Path.GetDirectoryName(mainFile.Source.FilePath)!.Replace('\\', '/');
            var diagnostics = result.Diagnostics
                .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .Select(diagnostic =>
                {
                    var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                    var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                    return (position.Line + 1, position.Character + 1, diagnostic.Code, diagnostic.Message);
                })
                .ToArray();
            return (root, diagnostics);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
