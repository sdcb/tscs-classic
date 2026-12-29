using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class FilterBooleanUnionInferenceRegressionTests
{
    [Fact]
    public void FilterBooleanAcceptsFalseInStringUndefinedUnion()
    {
        const string source = """
            declare const values: (string | false | undefined)[];
            const filtered = values.filter(Boolean);
            export const used = filtered;
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void FilterBooleanAcceptsEveryUnionConstituentOrder()
    {
        const string source = """
            declare const a: (false | undefined | string)[];
            declare const b: (undefined | string | false)[];
            export const results = [a.filter(Boolean), b.filter(Boolean)];
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void FilterBooleanAcceptsHonoSseArrayLiteralShape()
    {
        const string source = """
            interface Message {
              event?: string;
              id?: string;
              retry?: number;
            }
            declare const message: Message;
            declare const dataLines: string;
            const values = [
              message.event && `event: ${message.event}`,
              dataLines,
              message.id !== undefined && `id: ${message.id}`,
              message.retry !== undefined && `retry: ${message.retry}`,
            ].filter(Boolean);
            export const used = values;
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void FilterBooleanAcceptsCallableObjectWithGenericOptionalParameter()
    {
        const string source = """
            declare const values: (string | false | undefined)[];
            declare const GenericBoolean: { <T>(value?: T): boolean };
            export const used = values.filter(GenericBoolean);
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void FilterBooleanStillRejectsNarrowNonGenericPredicate()
    {
        const string source = """
            declare const values: (string | false | undefined)[];
            declare const NarrowPredicate: (value?: string | undefined) => boolean;
            values.filter(NarrowPredicate);
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2769, diagnostic.Code);
        Assert.Contains("Types of parameters 'value'", diagnostic.Message);
        Assert.Contains("string | false | undefined", diagnostic.Message);
    }

    [Fact]
    public void FilterBooleanPositiveControlStillCompiles()
    {
        const string source = """
            declare const values: (string | undefined)[];
            declare const GenericBoolean: <T>(value?: T) => boolean;
            export const results = [values.filter(Boolean), values.filter(GenericBoolean)];
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void FilterBooleanResultRetainsFalseAndUndefined()
    {
        const string source = """
            declare const values: (string | false | undefined)[];
            const filtered = values.filter(Boolean);
            const wrong: string[] = filtered;
            export { wrong };
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("(string | false | undefined)[]", diagnostic.Message);
        Assert.Contains("not assignable to type 'string[]'", diagnostic.Message);
    }

    [Fact]
    public void CallableObjectGenericOptionalUnionWithoutUndefinedCompiles()
    {
        const string source = """
            declare function consume(cb: (value: string | false) => unknown): void;
            declare const cb: { <T>(value?: T): T };
            consume(cb);
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void CallableObjectGenericOptionalUnionReversedOrderCompiles()
    {
        const string source = """
            declare function consume(cb: (value: boolean | string[] | undefined) => void): void;
            declare const cb: { <T>(value?: T): T };
            consume(cb);
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void CallableObjectGenericOptionalUnionMatchesNumericLiteralsByValue()
    {
        const string source = """
            declare function consume(cb: (value: 1.0 | string) => string): void;
            declare const cb: { <T>(value: T | 1): T };
            consume(cb);
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void CallableObjectWithTwoUnboundParametersRejectsOverNarrowReturn()
    {
        const string source = """
            declare const cb: <T, U>(value: T | U) => [T, U];
            const bad: (value: string | number) => [string, string] = cb;
            export { bad };
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("not assignable to type", diagnostic.Message);
    }

    private static IReadOnlyList<Diagnostic> CompileCheck(string source)
    {
        var config = """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "lib": ["es5"],
                "strict": true,
                "noEmit": true,
                "skipLibCheck": true
              },
              "files": ["index.ts"]
            }
            """;
        var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-filter-boolean", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            File.WriteAllText(Path.Combine(directory, "index.ts"), source);
            var result = Compiler.CompileProject(ProjectLoader.Load(directory));
            return result.Diagnostics
                .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
