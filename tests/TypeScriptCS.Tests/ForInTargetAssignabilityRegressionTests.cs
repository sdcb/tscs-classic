using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class ForInTargetAssignabilityRegressionTests
{
    [Fact]
    public void ForInTargetAssignabilityUsesStringKeysOfRightHandSide()
    {
        const string source = """
            interface ParserOptions {
              decodeEntities?: boolean;
              whitespace?: "preserve" | "condense";
            }
            declare const options: ParserOptions;
            let key: keyof ParserOptions;
            for (key in options) {
              if (options[key] != null) {
                const value = options[key];
                void value;
              }
            }
            let literalKey: "decodeEntities" | "whitespace";
            for (literalKey in options) {
              const value = options[literalKey];
              void value;
            }
            declare const holder: { key: "decodeEntities" | "whitespace" };
            for (holder.key in options) {
              const value = options[holder.key];
              void value;
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2022",
            strict: true));
    }

    [Fact]
    public void ForInInvalidTargetStillGetsAssignedFlowWithoutCascade()
    {
        const string source = """
            declare const options: { decodeEntities?: boolean; whitespace?: string };
            let wrong: number;
            for (wrong in options) {
              const retained: number = wrong;
              void retained;
            }
            let narrow: "decodeEntities";
            for (narrow in options) {
              void narrow;
            }
            """;

        Assert.Equal(
            [
                (3, 6, 2405),
                (8, 6, 2405),
            ],
            TestCompiler.CompileDiagnosticsWithPositions(
                    source,
                    target: "es2022",
                    strict: true,
                    sortByFile: false)
                .Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code))
                .ToArray());
    }

    [Fact]
    public void ForInValidUnionTargetNarrowsToAssignedString()
    {
        const string source = """
            declare const options: { a: number; b: string };
            let nullable: string | undefined;
            for (nullable in options) {
              const narrowed: string = nullable;
              void narrowed;
            }
            let wider: string | number;
            for (wider in options) {
              const narrowed: string = wider;
              void narrowed;
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2022",
            strict: true));
    }

    [Fact]
    public void ForInMissingExtractFallsBackToStringTargetCheck()
    {
        const string source = """
            declare const obj: { a: number; b: string };
            let literal: "a" | "b";
            for (literal in obj) {}
            let text: string;
            for (text in obj) {}
            """;

        Assert.Equal([(3, 6, 2405)], CompileWithMinimalGlobalsWithoutExtract(source));
    }

    [Fact]
    public void ForInGenericIndexTypeUsesExtractConstraintRelations()
    {
        const string source = """
            function keyofTarget<T>(x: T, k: keyof T) {
              for (k in x) {}
            }
            function stringTarget<T>(x: T, k: string) {
              for (k in x) {}
            }
            function constrainedKeyofTarget<T extends { a: number }>(x: T, k: keyof T) {
              for (k in x) {}
            }
            function numericTarget<T>(x: T, k: number) {
              for (k in x) {}
            }
            function nullableKeyofTarget<T>(x: T | undefined, k: keyof T) {
              for (k in x) {}
            }
            function nullableStringTarget<T>(x: T | undefined, k: string) {
              for (k in x) {}
            }
            function constrainedNullableKeyofTarget<T extends { a: number } | undefined>(x: T, k: keyof T) {
              for (k in x) {}
            }
            """;

        Assert.Equal(
            [
                (11, 8, 2405),
                (14, 8, 2405),
                (20, 8, 2405),
            ],
            TestCompiler.CompileDiagnosticsWithPositions(
                    source,
                    target: "es2022",
                    strict: true,
                    sortByFile: false)
                .Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code))
                .ToArray());
    }

    [Fact]
    public void ForInIndexTypeUsesApparentKeysAndKeyofTargets()
    {
        const string source = """
            declare const fn: () => void;
            let fnKey: string;
            for (fnKey in fn) {}

            namespace N {
              export const a = 1;
              export const b = 2;
            }
            let nsKey: string;
            for (nsKey in N) {}
            let nsExact: keyof typeof N;
            for (nsExact in N) {}

            declare const mapped: { [K in "a" | "b"]: number };
            let mappedKey: keyof typeof mapped;
            for (mappedKey in mapped) {}

            declare const array: number[];
            let arrayExact: keyof typeof array;
            for (arrayExact in array) {}

            declare const tuple: [number, string];
            let tupleExact: keyof typeof tuple;
            for (tupleExact in tuple) {}

            declare const numericTarget: { 0: number };
            declare const stringSource: { "0": number };
            let precisionKey: keyof typeof numericTarget;
            for (precisionKey in stringSource) {}

            let arrayNarrow: "length";
            for (arrayNarrow in array) {}

            let tupleNarrow: "0" | "1" | "length";
            for (tupleNarrow in tuple) {}

            declare const numericSource: { 0: number };
            let numericNarrow: "0";
            for (numericNarrow in numericSource) {}
            """;

        Assert.Equal(
            [
                (29, 6, 2405),
                (32, 6, 2405),
                (35, 6, 2405),
                (39, 6, 2405),
            ],
            TestCompiler.CompileDiagnosticsWithPositions(
                    source,
                    target: "es2022",
                    strict: true,
                    sortByFile: false)
                .Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code))
                .ToArray());
    }

    [Fact]
    public void ForInPrimitiveRightHandSidePreservesNarrowTargetErrors()
    {
        const string source = """
            declare const text: string;
            let textKey: "length";
            for (textKey in text) {}
            declare const count: number;
            let numberKey: "toString";
            for (numberKey in count) {}
            """;

        Assert.Equal(
            [
                (3, 6, 2405),
                (3, 17, 2407),
                (6, 6, 2405),
                (6, 19, 2407),
            ],
            TestCompiler.CompileDiagnosticsWithPositions(
                    source,
                    target: "es2022",
                    strict: true,
                    sortByFile: false)
                .Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code))
                .ToArray());
    }

    private static (int Line, int Column, int Code)[] CompileWithMinimalGlobalsWithoutExtract(string source)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "tsconfig.json"),
                JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["compilerOptions"] = new Dictionary<string, object?>
                    {
                        ["target"] = "es2022",
                        ["noEmit"] = true,
                        ["noLib"] = true,
                        ["strict"] = true,
                        ["skipDefaultLibCheck"] = true,
                    },
                    ["files"] = new[] { "globals.d.ts", "index.ts" },
                }));
            File.WriteAllText(
                Path.Combine(directory, "globals.d.ts"),
                """
                interface Array<T> {}
                interface Boolean {}
                interface CallableFunction {}
                interface Function {}
                interface IArguments {}
                interface NewableFunction {}
                interface Number {}
                interface Object {}
                interface RegExp {}
                interface String {}
                """);
            File.WriteAllText(Path.Combine(directory, "index.ts"), source);
            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            return result.Diagnostics
                .Where(static diagnostic => diagnostic.FilePath.EndsWith("index.ts", StringComparison.OrdinalIgnoreCase))
                .OrderBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .Select(diagnostic =>
                {
                    var (line, column) = GetPosition(source, diagnostic.Span.Start);
                    return (line, column, diagnostic.Code);
                })
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static (int Line, int Column) GetPosition(string source, int offset)
    {
        var line = 1;
        var lastNewline = -1;
        var limit = Math.Clamp(offset, 0, source.Length);
        for (var i = 0; i < limit; i++)
        {
            if (source[i] == '\n')
            {
                line++;
                lastNewline = i;
            }
        }

        return (line, limit - lastNewline);
    }
}
