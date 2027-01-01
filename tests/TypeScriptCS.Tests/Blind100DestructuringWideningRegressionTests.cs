namespace TypeScriptCS.Tests;

public sealed class Blind100DestructuringWideningRegressionTests
{
    [Fact]
    public void AssignmentComputedDestructuringWidensFreshObjectLiteralProperties()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            let key = "bar";
            let value: any;
            ({[key]: value} = {bar: "bar", count: 1, enabled: true});
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((3, 4, 2537), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Type '{ bar: string; count: number; enabled: boolean; }' has no matching index signature for type 'string'.",
            diagnostic.Message);
    }

    [Fact]
    public void FunctionLocalAndNamespaceBindingPatternsUseWidenedFreshProperties()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            function local() {
                let key = "bar";
                let {[key]: value} = {bar: "bar"};
                return value;
            }
            namespace N {
                let key = "flag";
                let {[key]: value} = {flag: true};
                export const result = value;
            }
            """);

        Assert.Collection(
            diagnostics,
            diagnostic =>
            {
                Assert.Equal((3, 11, 2537), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
                Assert.Equal(
                    "Type '{ bar: string; }' has no matching index signature for type 'string'.",
                    diagnostic.Message);
            },
            diagnostic =>
            {
                Assert.Equal((8, 11, 2537), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
                Assert.Equal(
                    "Type '{ flag: boolean; }' has no matching index signature for type 'string'.",
                    diagnostic.Message);
            });
    }

    [Fact]
    public void NestedConditionalSpreadAndSatisfiesFreshValuesWidenBeforeDestructuring()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            let key = "bar";
            let value: any;
            ({[key]: value} = {bar: {inner: "text"}});
            ({[key]: value} = Math.random() ? {bar: "bar"} : {bar: "baz"});
            ({[key]: value} = {...{bar: "bar"}});
            ({[key]: value} = {bar: ("bar" satisfies string)});
            """);

        Assert.Collection(
            diagnostics,
            diagnostic => Assert.Equal(
                (3, 4, 2537, "Type '{ bar: { inner: string; }; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)),
            diagnostic => Assert.Equal(
                (4, 4, 2537, "Type '{ bar: string; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)),
            diagnostic => Assert.Equal(
                (5, 4, 2537, "Type '{ bar: string; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)),
            diagnostic => Assert.Equal(
                (6, 4, 2537, "Type '{ bar: string; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)));
    }

    [Fact]
    public void AssertionsNonFreshTypesAndArraysKeepTheirExistingDestructuringTypes()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            let key = "bar";
            let value: any;
            ({[key]: value} = {bar: "bar" as const});
            let source: {bar: "bar"} = {bar: "bar"};
            ({[key]: value} = source);
            ({[key]: value} = {bar: ["text"]});
            ({[key]: value} = {bar: "bar"} as const);
            """);

        Assert.Collection(
            diagnostics,
            diagnostic => Assert.Equal(
                (3, 4, 2537, "Type '{ bar: \"bar\"; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)),
            diagnostic => Assert.Equal(
                (5, 4, 2537, "Type '{ bar: \"bar\"; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)),
            diagnostic => Assert.Equal(
                (6, 4, 2537, "Type '{ bar: string[]; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)),
            diagnostic => Assert.Equal(
                (7, 4, 2537, "Type '{ readonly bar: \"bar\"; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)));
    }

    [Fact]
    public void ConditionalBranchesInsideConstAssertionStayMutableUnderContextualTargets()
    {
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions("""
            declare const cond: boolean;
            type MutableTagged = string[] & { tag?: string };
            type Shape = { bar: MutableTagged };
            let direct: { bar: string[] & { tag?: string } } =
              { bar: cond ? ["a"] : ["b"] } as const;
            let aliased: Shape = { bar: cond ? ["a"] : ["b"] } as const;
            let ordered: { first: number; bar: string[] & { tag?: string }; last: boolean } = {
              first: 1,
              bar: cond ? ["a"] : ["b"],
              last: true,
            } as const;
            let nestedArray: (string[] & { tag?: string })[] = [cond ? ["a"] : ["b"]] as const;
            let nestedProperty: { bar: (string[] & { tag?: string })[] } =
              { bar: [cond ? ["a"] : ["b"]] } as const;
            let objectBranch: { bar: { x: number } & { tag?: string } } =
              { bar: cond ? { x: 1 } : { x: 2 } } as const;
            void [direct, aliased, ordered, nestedArray, nestedProperty, objectBranch];
            """));
    }

    [Fact]
    public void ConditionalWrongElementDiagnosticKeepsMutableArrayDisplay()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            declare const cond: boolean;
            let bad: { bar: number[] } = { bar: cond ? ["a"] : ["b"] } as const;
            void bad;
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((2, 32, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Type 'string[]' is not assignable to type 'number[]'.\n  Type 'string' is not assignable to type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void DirectConstMembersKeepReadonlyDisplayWithoutLeakingIntoConditionalBranches()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            declare const cond: boolean;
            let key = "bar", value: any;
            ({[key]: value} = {bar: ["a"]} as const);
            ({[key]: value} = {bar: cond ? "a" : "b"} as const);
            ({[key]: value} = {bar: cond ? ["a"] : ["b"]} as const);
            """);

        Assert.Collection(
            diagnostics,
            diagnostic => Assert.Equal(
                (3, 4, 2537, "Type '{ readonly bar: readonly [\"a\"]; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)),
            diagnostic => Assert.Equal(
                (4, 4, 2537, "Type '{ readonly bar: \"a\" | \"b\"; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)),
            diagnostic => Assert.Equal(
                (5, 4, 2537, "Type '{ readonly bar: string[]; }' has no matching index signature for type 'string'."),
                (diagnostic.Line, diagnostic.Column, diagnostic.Code, diagnostic.Message)));
    }
}
