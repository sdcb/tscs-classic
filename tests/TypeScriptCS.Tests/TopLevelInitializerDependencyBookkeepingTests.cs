namespace TypeScriptCS.Tests;

public sealed class TopLevelInitializerDependencyBookkeepingTests
{
    [Fact]
    public void ProvisionalFunctionAndArrowInitializersPreserveFinalReturnChecks()
    {
        var provisionalArrow = TestCompiler.CompileDiagnosticsWithPositions(
            """
            const read = () => f("a");
            const n: number = read();
            function f(x: "a" | "b") {
              switch (true) {
                case x === "a": return 1;
                case x === "b": return 2;
              }
            }
            """,
            target: "es2022",
            strict: true,
            sortByFile: false);
        var diagnostic = Assert.Single(provisionalArrow);
        Assert.Equal((2, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Type 'number | undefined' is not assignable to type 'number'.\n" +
            "  Type 'undefined' is not assignable to type 'number'.",
            diagnostic.Message);

        var chained = TestCompiler.CompileDiagnosticsWithPositions(
            """
            const n: number = f("a");
            const m: 1 = n;
            function f(x: "a" | "b") { switch (true) { case x === "a": return 1; case x === "b": return 2; } }
            """,
            target: "es2022",
            strict: true,
            sortByFile: false);
        Assert.Equal(
            [(1, 7, 2322), (2, 7, 2322)],
            chained.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
    }

    [Fact]
    public void NestedAndRecursiveInitializerDependenciesStillUseStatementFlow()
    {
        var flowArrow = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(
            """
            let slot: number | undefined;
            const read = () => slot;
            slot = 7;
            const picked: number = read();
            """,
            target: "es2022",
            strict: true,
            sortByFile: false));
        Assert.Equal((4, 7, 2322), (flowArrow.Line, flowArrow.Column, flowArrow.Code));
        Assert.Equal(
            "Type 'number | undefined' is not assignable to type 'number'.\n" +
            "  Type 'undefined' is not assignable to type 'number'.",
            flowArrow.Message);

        var transitive = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(
            """
            let slot: number | undefined;
            const first = { value: slot };
            const second: number = first.value;
            slot = 7;
            """,
            target: "es2022",
            strict: true,
            sortByFile: false));
        Assert.Equal((3, 7, 2322), (transitive.Line, transitive.Column, transitive.Code));
        Assert.Equal(
            "Type 'number | undefined' is not assignable to type 'number'.\n" +
            "  Type 'undefined' is not assignable to type 'number'.",
            transitive.Message);

        var recursive = TestCompiler.CompileDiagnosticsWithPositions(
            """
            const a: number = b;
            const b: number = a;
            """,
            target: "es2022",
            strict: true,
            sortByFile: false);
        Assert.Equal(
            [(1, 19, 2448), (1, 19, 2454)],
            recursive.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            """
            let slot: number | undefined;
            const read = (): number | undefined => slot;
            slot = 7;
            const picked: number = read()!;
            """,
            target: "es2022",
            strict: true,
            sortByFile: false));
    }
}
