namespace TypeScriptCS.Tests;

public sealed class UnionTypePredicateFlowRegressionTests
{
    [Fact]
    public void CompositeUnionPredicateDoesNotSelectFirstMemberType()
    {
        const string source = """
            declare const guard:
              | ((x: string | number) => x is string)
              | ((x: string | number) => x is number);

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
    public void CompositeUnionPredicateNarrowsTrueAndFalseBranches()
    {
        const string source = """
            type Value = string | number | boolean
            declare const guard:
              | ((x: Value) => x is string)
              | ((x: Value) => x is number)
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
    public void CompositeUnionPredicateMatchesParameterIndexAndIgnoresFalseMember()
    {
        const string source = """
            type Value = string | number | boolean
            declare const byIndex:
              | ((left: Value) => left is string)
              | ((right: Value) => right is number)
            declare const withFalse:
              | ((x: string | number) => x is string)
              | ((x: string | number) => false)

            export function acceptIndexed(x: Value): boolean {
              if (byIndex(x)) {
                const present: string | number = x
                void present
              } else {
                return x
              }
              return false
            }

            export function acceptFalseMember(x: string | number): string {
              if (withFalse(x)) {
                return x
              }
              return ''
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022", strict: true));
    }
}
