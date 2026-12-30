namespace TypeScriptCS.Tests;

// Regression coverage for pinned typescript-go 89d5d5b inferTypeArguments:
// receiver candidates and ordinary argument candidates share one priority and
// common-supertype collection before method type parameters are finalized.
public sealed class ExplicitThisReceiverInferenceRegressionTests
{
    [Fact]
    public void ExplicitThisReceiverAndArgumentCandidatesMerge()
    {
        const string source = """
            interface M {
              tag: string;
              f<T>(this: { tag: T }, x: T): T;
              callback<T>(this: { tag: T }, fn: (x: T) => string): T;
            }
            declare const m: M;
            declare const x: string | number;
            const result = m.f(x);
            const contextualReturn: string | number = m.f(x);
            m.callback((value) => value.toUpperCase());
            void result; void contextualReturn;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ExplicitThisReceiverMergesWithShapeAndArrayArguments()
    {
        const string source = """
            interface M {
              tag: string;
              same<T>(this: { tag: T }, x: T): T;
              shaped<T>(this: { tag: T }, x: { tag: T }): T;
              array<T>(this: { tag: T }, x: readonly T[]): T;
            }
            declare const m: M;
            declare const candidate: string | number;
            m.same(candidate);
            m.shaped({ tag: candidate });
            m.array([candidate]);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ExplicitThisReceiverStillRejectsConstrainedIncompatibleArgument()
    {
        const string source = """
            interface Constrained {
              tag: string;
              f<T extends string>(this: { tag: T }, x: T): T;
            }
            declare const constrained: Constrained;
            declare const num: number;
            constrained.f(num);
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((7, 15, 2345), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains("Argument of type 'number' is not assignable to parameter of type 'string'.", diagnostic.Message);
    }

    [Fact]
    public void OrdinaryGenericInferencePreservesHigherPriorityCandidate()
    {
        const string source = """
            declare function f<T>(x: T, y: string | T): T;
            declare const literal: "a";
            declare const wide: string;
            const r = f(literal, wide);
            const exact: "a" = r;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void OrdinaryGenericInferenceKeepsHighPriorityLiteralInMismatchDiagnostic()
    {
        const string source = """
            declare function f<T>(x: T, y: string | T): T;
            declare const literal: "a";
            declare const wide: string;
            const r = f(literal, wide);
            const mismatch: "b" = r;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((5, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains("Type '\"a\"' is not assignable to type '\"b\"'.", diagnostic.Message);
    }

    [Fact]
    public void ExplicitThisReceiverCandidateOutranksLowerPriorityUnionFallback()
    {
        const string source = """
            interface M {
              tag: "a";
              f<T>(this: { tag: T }, y: string | T): T;
            }
            declare const m: M;
            declare const wide: string;
            const r = m.f(wide);
            const exact: "a" = r;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ExplicitThisReceiverRecordsHigherPriorityReplacementAndKeepsCompatibleCallClean()
    {
        const string source = """
            interface M {
              a: string;
              b: [number, string];
              f<T, U>(this: { a: string | T; b: [T, U] }, x: T, u: U): void;
            }
            declare const m: M;
            m.f("b", "u");
            m.f(0, "u");
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((7, 5, 2345), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains("Argument of type 'string' is not assignable to parameter of type 'number'.", diagnostic.Message);
    }
}
