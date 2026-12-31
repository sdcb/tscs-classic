using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class InterfaceHeritageAssignabilityWaveTests
{
    [Fact]
    public void ResolvesRecursiveIndexedAccessHeritageWithoutCachingPartialMembers()
    {
        const string source = """
            interface $ZodTypeInternals<out O> {
              def: { type: string };
              output: O;
            }

            type SomeType = { _zod: $ZodTypeInternals<any> };

            type InferUnionOutput<T extends SomeType> = T extends { _zod: { output: any } }
              ? T["_zod"]["output"]
              : unknown;
            interface $ZodUnionInternals<T extends readonly SomeType[]> {
              def: { type: "union" };
              output: InferUnionOutput<T[number]>;
            }

            interface ZodType<out Output,
              out Internals extends $ZodTypeInternals<Output>> {
              _zod: Internals;
              type: Internals["def"]["type"];
            }

            interface ZodUnion<T extends readonly SomeType[]>
              extends ZodType<any, $ZodUnionInternals<T>> {}

            interface ZodString extends ZodType<string, $ZodTypeInternals<string>> {}
            interface ZodArrayInternals<T extends SomeType>
              extends $ZodTypeInternals<InferUnionOutput<T>[]> {}
            interface ZodArray<T extends SomeType> extends ZodType<any, ZodArrayInternals<T>> {}
            type JSONType = string | JSONType[];
            type _ZodJSONSchema = ZodUnion<[ZodString, ZodArray<ZodJSONSchema>]>;
            type _ZodJSONSchemaInternals = _ZodJSONSchema["_zod"];

            interface ZodJSONSchemaInternals extends _ZodJSONSchemaInternals {
              output: JSONType;
            }

            interface ZodJSONSchema extends _ZodJSONSchema {
              _zod: ZodJSONSchemaInternals;
            }
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void RejectsIncompatibleOutputOnRecursiveIndexedAccessHeritage()
    {
        const string source = """
            interface $ZodTypeInternals<out O> {
              def: { type: string };
              output: O;
            }

            type SomeType = { _zod: $ZodTypeInternals<any> };

            type InferUnionOutput<T extends SomeType> = T extends { _zod: { output: any } }
              ? T["_zod"]["output"]
              : unknown;
            interface $ZodUnionInternals<T extends readonly SomeType[]> {
              def: { type: "union" };
              output: InferUnionOutput<T[number]>;
            }

            interface ZodType<out Output,
              out Internals extends $ZodTypeInternals<Output>> {
              _zod: Internals;
              type: Internals["def"]["type"];
            }

            interface ZodUnion<T extends readonly SomeType[]>
              extends ZodType<any, $ZodUnionInternals<T>> {}

            interface ZodString extends ZodType<string, $ZodTypeInternals<string>> {}
            interface ZodArrayInternals<T extends SomeType>
              extends $ZodTypeInternals<InferUnionOutput<T>[]> {}
            interface ZodArray<T extends SomeType> extends ZodType<any, ZodArrayInternals<T>> {}
            type JSONType = string | JSONType[];
            type _ZodJSONSchema = ZodUnion<[ZodString, ZodArray<ZodJSONSchema>]>;
            type _ZodJSONSchemaInternals = _ZodJSONSchema["_zod"];

            interface ZodJSONSchemaInternals extends _ZodJSONSchemaInternals {
              output: number;
            }

            interface ZodJSONSchema extends _ZodJSONSchema {
              _zod: ZodJSONSchemaInternals;
            }
            """;

        Assert.Equal(
            [
                (
                    33,
                    11,
                    2430,
                    "Interface 'ZodJSONSchemaInternals' incorrectly extends interface '$ZodUnionInternals<[ZodString, ZodArray<ZodJSONSchema>]>'.\n" +
                    "  Types of property 'output' are incompatible.\n" +
                    "    Type 'number' is not assignable to type 'string | number[]'."),
                (
                    37,
                    11,
                    2430,
                    "Interface 'ZodJSONSchema' incorrectly extends interface 'ZodUnion<[ZodString, ZodArray<ZodJSONSchema>]>'.\n" +
                    "  The types of '_zod.output' are incompatible between these types.\n" +
                    "    Type 'number' is not assignable to type 'string | number[]'."),
            ],
            CompileCheck(source));
    }

    [Fact]
    public void ResolvesRecursiveIndexedAccessHeritageInsideNamespace()
    {
        Assert.Empty(CompileCheck(RecursiveIndexedHeritageSource(namespaced: true)));
    }

    [Fact]
    public void RejectsIncompatibleOutputOnRecursiveIndexedAccessHeritageInsideNamespace()
    {
        Assert.Equal(
            [
                (
                    34,
                    13,
                    2430,
                    "Interface 'ZodJSONSchemaInternals' incorrectly extends interface '$ZodUnionInternals<[ZodString, ZodArray<ZodJSONSchema>]>'.\n" +
                    "  Types of property 'output' are incompatible.\n" +
                    "    Type 'number' is not assignable to type 'string | number[]'."),
                (
                    38,
                    13,
                    2430,
                    "Interface 'ZodJSONSchema' incorrectly extends interface 'ZodUnion<[ZodString, ZodArray<ZodJSONSchema>]>'.\n" +
                    "  The types of '_zod.output' are incompatible between these types.\n" +
                    "    Type 'number' is not assignable to type 'string | number[]'."),
            ],
            CompileCheck(RecursiveIndexedHeritageSource(output: "number", namespaced: true)));
    }

    [Fact]
    public void ReportsMissingRequiredMemberAfterDeferredConstraintReplay()
    {
        var diagnostic = Assert.Single(CompileCheck(RecursiveIndexedHeritageSource(requireMarker: true)));
        Assert.Equal((30, 53, 2741), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Property 'z' is missing in type 'ZodJSONSchema' but required in type 'SomeType'.",
            diagnostic.Message);
    }

    [Fact]
    public void ReportsNonObjectDeferredHeritageAtHeritageExpression()
    {
        const string source = """
            type K<T> = keyof T;
            interface BadKey<T> extends K<T> {}
            type M<T> = { [P in keyof T]: T[P] };
            interface BadMap<T> extends M<T> {}
            type C<T> = T extends string ? { a: number } : { a: boolean };
            interface BadCond<T> extends C<T> {}
            type Get<T extends object, K extends keyof T> = T[K];
            interface BadIndex<T extends object, K extends keyof T> extends Get<T, K> {}
            interface BadDirect<T, K extends keyof T> extends T[K] {}
            """;
        const string message = "An interface can only extend an object type or intersection of object types with statically known members.";

        Assert.Equal(
            [
                (2, 29, 2312, message),
                (4, 29, 2312, message),
                (6, 30, 2312, message),
                (8, 65, 2312, message),
                (9, 51, 2499, "An interface can only extend an identifier/qualified-name with optional type arguments."),
            ],
            CompileCheck(source));
    }

    [Fact]
    public void ReportsCircularInterfaceHeritageAsTs2310()
    {
        const string source = """
            interface A<T> extends B<T> { a: T }
            interface B<T> extends A<T> { b: T }
            namespace N {
              interface C extends D { c: number }
              interface D extends C { d: number }
            }
            """;

        Assert.Equal(
            [
                (1, 11, 2310, "Type 'A<T>' recursively references itself as a base type."),
                (2, 11, 2310, "Type 'B<T>' recursively references itself as a base type."),
                (4, 13, 2310, "Type 'C' recursively references itself as a base type."),
                (5, 13, 2310, "Type 'D' recursively references itself as a base type."),
            ],
            CompileCheck(source));
    }

    [Fact]
    public void ReportsCircularHeritageAliasWithoutExtraTs2312()
    {
        const string source = """
            type A = B;
            type B = A;
            interface Bad extends A {}
            """;

        Assert.Equal(
            [
                (1, 6, 2456, "Type alias 'A' circularly references itself."),
                (2, 6, 2456, "Type alias 'B' circularly references itself."),
            ],
            CompileCheck(source));
    }

    [Fact]
    public void ReportsIncompatibleInterfaceHeritageWithContextualConstructorInstantiation()
    {
        const string source = """
            interface A {
              a2: new (x: number) => string[];
            }

            interface I extends A {
              a2: new <T, U>(x: T) => U[];
            }

            interface I2<T, U> extends A {
              a2: new (x: T) => U[];
            }

            namespace Models {
              class Base { foo = ""; }
              class Derived extends Base { bar = ""; }

              interface Factory {
                make: new (x: Base) => Derived;
              }

              interface BadFactory extends Factory {
                make: new <T extends Derived>(...x: T[]) => T;
              }
            }
            """;

        Assert.Equal(
            [
                (
                    9,
                    11,
                    2430,
                    "Interface 'I2<T, U>' incorrectly extends interface 'A'.\n" +
                    "  Types of property 'a2' are incompatible.\n" +
                    "    Type 'new (x: T) => U[]' is not assignable to type 'new (x: number) => string[]'.\n" +
                    "      Types of parameters 'x' and 'x' are incompatible.\n" +
                    "        Type 'number' is not assignable to type 'T'.\n" +
                    "          'T' could be instantiated with an arbitrary type which could be unrelated to 'number'."),
                (
                    21,
                    13,
                    2430,
                    "Interface 'BadFactory' incorrectly extends interface 'Factory'.\n" +
                    "  Types of property 'make' are incompatible.\n" +
                    "    Type 'new <T extends Derived>(...x: T[]) => T' is not assignable to type 'new (x: Base) => Derived'.\n" +
                    "      Types of parameters 'x' and 'x' are incompatible.\n" +
                    "        Property 'bar' is missing in type 'Base' but required in type 'Derived'."),
            ],
            CompileCheck(source));
    }

    private const string RecursiveIndexedHeritageTemplate = """
        interface $ZodTypeInternals<out O> {
          def: { type: string };
          output: O;
        }

        type SomeType = { _zod: $ZodTypeInternals<any>__SOME_TYPE_TAIL__ };

        type InferUnionOutput<T extends SomeType> = T extends { _zod: { output: any } }
          ? T["_zod"]["output"]
          : unknown;
        interface $ZodUnionInternals<T extends readonly SomeType[]> {
          def: { type: "union" };
          output: InferUnionOutput<T[number]>;
        }

        interface ZodType<out Output,
          out Internals extends $ZodTypeInternals<Output>> {
          _zod: Internals;
          type: Internals["def"]["type"];
        }

        interface ZodUnion<T extends readonly SomeType[]>
          extends ZodType<any, $ZodUnionInternals<T>> {}

        interface ZodString extends ZodType<string, $ZodTypeInternals<string>> {__STRING_MEMBERS__}
        interface ZodArrayInternals<T extends SomeType>
          extends $ZodTypeInternals<InferUnionOutput<T>[]> {}
        interface ZodArray<T extends SomeType> extends ZodType<any, ZodArrayInternals<T>> {__ARRAY_MEMBERS__}
        type JSONType = string | JSONType[];
        type _ZodJSONSchema = ZodUnion<[ZodString, ZodArray<ZodJSONSchema>]>;
        type _ZodJSONSchemaInternals = _ZodJSONSchema["_zod"];

        interface ZodJSONSchemaInternals extends _ZodJSONSchemaInternals {
          output: __OUTPUT__;
        }

        interface ZodJSONSchema extends _ZodJSONSchema {
          _zod: ZodJSONSchemaInternals;
        }
        """;

    private static string RecursiveIndexedHeritageSource(
        string output = "JSONType",
        bool requireMarker = false,
        bool namespaced = false)
    {
        var source = RecursiveIndexedHeritageTemplate
            .Replace("__OUTPUT__", output, StringComparison.Ordinal)
            .Replace("__SOME_TYPE_TAIL__", requireMarker ? "; z: number" : string.Empty, StringComparison.Ordinal)
            .Replace("__STRING_MEMBERS__", requireMarker ? " z: number " : string.Empty, StringComparison.Ordinal)
            .Replace("__ARRAY_MEMBERS__", requireMarker ? " z: number " : string.Empty, StringComparison.Ordinal);
        if (!namespaced)
        {
            return source;
        }

        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        return "namespace N {\n" + string.Join("\n", lines.Select(static line => "  " + line)) + "\n}";
    }

    private static IReadOnlyList<(int Line, int Column, int Code, string Message)> CompileCheck(string source)
    {
        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = new Dictionary<string, object?>
            {
                ["target"] = "es2015",
                ["strict"] = true,
                ["noEmit"] = true,
                ["skipDefaultLibCheck"] = true,
                ["noErrorTruncation"] = true,
            },
            ["files"] = new[] { "index.ts" },
        });
        var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-interface-heritage", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            File.WriteAllText(Path.Combine(directory, "index.ts"), source);
            var result = Compiler.CompileProject(ProjectLoader.Load(directory));
            var file = result.Files.First(static candidate => candidate.Source.FilePath.EndsWith("index.ts", StringComparison.Ordinal));
            return result.Diagnostics
                .OrderBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .Select(diagnostic =>
                {
                    var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                    return (position.Line + 1, position.Character + 1, diagnostic.Code, diagnostic.Message);
                })
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
