namespace TypeScriptCS.Tests;

public sealed class OverloadedUnionPredicateFlowRegressionTests
{
    [Fact]
    public void OverloadedUnionMembersMatchSignaturesByFullParameterList()
    {
        const string source = """
            interface A {
              (x: string | number): x is string;
              (x: string | number | boolean): x is number;
            }
            interface B {
              (x: string | number | boolean): x is string;
              (x: string | number): x is number;
            }
            declare const guard: A | B;
            export function f(x: string | number): string {
              if (guard(x)) {
                return x;
              }
              return "";
            }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(
            "Type 'string | number' is not assignable to type 'string'.\n  Type 'number' is not assignable to type 'string'.",
            diagnostic.Message);
    }

    [Fact]
    public void OverloadedUnionPredicateNarrowsAccordingToMatchedOverload()
    {
        const string source = """
            type Value = string | number | boolean
            interface A {
              (x: string | number): x is string
              (x: Value): x is number
            }
            interface B {
              (x: Value): x is string
              (x: string | number): x is number
            }
            declare const guard: A | B
            export function accept(x: Value): boolean {
              if (guard(x)) {
                const present: string | number = x
                void present
              } else {
                const remaining: boolean = x
                return remaining
              }
              return false
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
    }

    [Fact]
    public void GenericUnionSignaturesRequireExactMatchAndPreserveInference()
    {
        const string source = """
            type Left = <T>(x: T) => T
            type Right = <T>(x: T) => T
            declare const call: Left | Right
            export function accept(): string {
              const text: string = call('ok')
              return text.toUpperCase()
            }
            export function reject(): number {
              return call('ok')
            }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void OrdinaryGenericOverloadResolutionRemainsExact()
    {
        const string source = """
            declare function pick<T>(value: T): T
            declare function pick<T extends string>(value: T, strict: true): T
            export function accept(): string {
              const first: string = pick('ok')
              const second: string = pick('ok', true)
              return first + second
            }
            export function reject(): number {
              return pick('ok')
            }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostic.Message);
    }
}
