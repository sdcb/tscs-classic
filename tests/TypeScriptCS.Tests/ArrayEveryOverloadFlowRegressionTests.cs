namespace TypeScriptCS.Tests;

public sealed class ArrayEveryOverloadFlowRegressionTests
{
    [Fact]
    public void BooleanEveryCallbackDoesNotEraseArrayAfterEarlyReturn()
    {
        const string source = """
            type HtmlEscapedString = string & { isEscaped: true; callbacks?: (() => void)[] }
            declare const values: HtmlEscapedString[]
            function inspect(): number[] {
              if (values.every((value) => !(value as HtmlEscapedString).callbacks?.length)) {
                return [values.length]
              }
              return values.map((value) => value.length)
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
    }

    [Fact]
    public void BooleanEveryCallbackDoesNotNarrowElementUnion()
    {
        const string source = """
            declare const values: (string | number)[]
            function inspect(): void {
              if (values.every((value) => typeof value === 'string')) {
                return
              }
              values[0].toUpperCase()
            }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal(
            "Property 'toUpperCase' does not exist on type 'string | number'.\n  Property 'toUpperCase' does not exist on type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void ExplicitEveryPredicateOverloadStillNarrowsTrueBranch()
    {
        const string source = """
            declare const values: (string | number)[]
            function inspect(): string[] {
              if (values.every((value): value is string => typeof value === 'string')) {
                return values.map((value) => value.toUpperCase())
              }
              return values.map((value) => typeof value === 'string' ? value.toUpperCase() : value.toFixed())
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
    }

    [Fact]
    public void CustomGenericTypePredicateOverloadUsesMatchingCallbackForm()
    {
        const string source = """
            declare function checkAll<T, S extends T>(
              input: T[],
              predicate: (value: T) => value is S
            ): input is S[]
            declare function checkAll<T>(input: T[], predicate: (value: T) => unknown): boolean
            function isNonNullish(value: string | number): boolean {
              return value !== null && value !== undefined
            }

            export function inspect(values: (string | number)[]): number[] {
              if (checkAll(values, isNonNullish)) {
                return [values.length]
              }
              if (checkAll(values, (value): value is string => typeof value === 'string')) {
                return values.map((value) => value.toUpperCase().length)
              }
              return values.map((value) => typeof value === 'string' ? value.toUpperCase().length : value.toFixed().length)
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
    }

    [Fact]
    public void CustomGenericTypePredicateOverloadStillRejectsWrongNarrowedType()
    {
        const string source = """
            declare function checkAll<T, S extends T>(
              input: T[],
              predicate: (value: T) => value is S
            ): input is S[]
            declare function checkAll<T>(input: T[], predicate: (value: T) => unknown): boolean

            export function inspect(values: (string | number)[]): void {
              if (checkAll(values, (value): value is string => typeof value === 'string')) {
                const wrong: number[] = values
                void wrong
              }
            }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(
            "Type 'string[]' is not assignable to type 'number[]'.\n  Type 'string' is not assignable to type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void NonNullAssertedArgumentStillSelectsNonGenericPredicateOverload()
    {
        const string source = """
            interface Node { type: string }
            interface ObjectProperty extends Node { shorthand: boolean }
            const isStaticProperty = (node: Node): node is ObjectProperty =>
              node.type === 'ObjectProperty'
            export function inspect(parent: Node | null): boolean {
              return isStaticProperty(parent!) && parent.shorthand
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
    }
}
