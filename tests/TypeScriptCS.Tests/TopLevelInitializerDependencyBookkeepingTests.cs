using TypeScriptCS.Diagnostics;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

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

    [Fact]
    public void LazyObjectPropertiesResolveInsideActiveInitializerDependencyFrame()
    {
        // The initializers below use only literals and local parameters. Their dependency
        // on `slot` is discovered only by resolving `typeof slot` while materializing the
        // declared interface's lazy Properties inside the active initializer frame.
        var annotatedFunction = Assert.Single(Diagnostics("""
            let slot: number | undefined;
            interface Target { marker: typeof slot; fn: (x: number) => string; }
            const lazy: Target = { marker: 1, fn: (x: number): number => x };
            slot = 7;
            """));
        Assert.Equal((3, 35, 2322), (annotatedFunction.Line, annotatedFunction.Column, annotatedFunction.Code));
        Assert.Equal(
            "Type '(x: number) => number' is not assignable to type '(x: number) => string'.\n" +
            "  Type 'number' is not assignable to type 'string'.",
            annotatedFunction.Message);

        var nestedArrayItem = Assert.Single(Diagnostics("""
            let slot: number | undefined;
            interface Item { a: number; b: string; }
            interface Target { marker: typeof slot; items: Item[]; }
            const lazy: Target = { marker: 1, items: [{ a: "bad", b: "ok" }] };
            slot = 7;
            """));
        Assert.Equal((4, 45, 2322), (nestedArrayItem.Line, nestedArrayItem.Column, nestedArrayItem.Code));
        Assert.Equal("Type 'string' is not assignable to type 'number'.", nestedArrayItem.Message);

        var mismatchedAndExcess = Assert.Single(Diagnostics("""
            let slot: number | undefined;
            interface Target { marker: typeof slot; value: number; }
            const lazy: Target = { marker: 1, value: "bad", extra: 3 };
            slot = 7;
            """));
        Assert.Equal((3, 35, 2322), (mismatchedAndExcess.Line, mismatchedAndExcess.Column, mismatchedAndExcess.Code));
        Assert.Equal("Type 'string' is not assignable to type 'number'.", mismatchedAndExcess.Message);
    }

    [Fact]
    public void NestedMarkedAndUnmarkedFramesPreservePrefixAndResetAfterCompletion()
    {
        // Resolving `outer` marks its frame through `slot`, then re-enters for `inner`,
        // whose literal initializer stays unmarked. The final independent initializer has
        // no flow or provisional references and must not inherit residue from either frame.
        var diagnostics = Diagnostics("""
            let slot: number | undefined;
            slot = 7;
            interface InnerTarget { marker: number; get value(): string; }
            interface OuterTarget { marker: number; nested: InnerTarget; fn: (x: number) => string; }
            interface IndependentTarget { marker: number; get enabled(): boolean; }
            const outer: OuterTarget = {
              marker: slot as number,
              nested: inner,
              fn: (x: number): number => x
            };
            const inner: InnerTarget = {
              marker: 1,
              get value() { return 1 as number; }
            };
            const independent: IndependentTarget = {
              marker: 1,
              get enabled() { return 1 as number; }
            };
            """);
        Assert.Equal(
            [(8, 11, 2448), (8, 11, 2454), (9, 3, 2322), (13, 7, 2322), (17, 7, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            [
                "Block-scoped variable 'inner' used before its declaration.",
                "Variable 'inner' is used before being assigned.",
                "Type '(x: number) => number' is not assignable to type '(x: number) => string'.\n" +
                "  Type 'number' is not assignable to type 'string'.",
                "Type 'number' is not assignable to type 'string'.",
                "Type 'number' is not assignable to type 'boolean'.",
            ],
            diagnostics.Select(static diagnostic => diagnostic.Message).ToArray());
    }

    [Fact]
    public void ThrownInitializerUnwindsMarkedAndNestedFramesBeforeRetry()
    {
        var source = SourceText.FromString("""
            let slot: number | undefined;
            const bad: number = slot;
            const poison: number = boom;
            declare const boom: number;
            interface Target { marker: number; get value(): string; }
            const independent: Target = {
              marker: 1,
              get value() { return 1 as number; }
            };
            """, "index.ts");
        var parseDiagnostics = new DiagnosticBag();
        var parsed = Parser.ParseSourceFile(source, parseDiagnostics);
        Assert.Empty(parseDiagnostics.Diagnostics);

        var badStatement = FindVariableStatement(parsed, "bad");
        var boomStatement = FindVariableStatement(parsed, "boom");
        var badDeclaration = Assert.Single(badStatement.DeclarationList.Declarations);
        var poisonDeclaration = Assert.Single(FindVariableStatement(parsed, "poison").DeclarationList.Declarations);
        var boomDeclaration = Assert.Single(boomStatement.DeclarationList.Declarations);
        var slotIdentifier = Assert.IsType<IdentifierExpressionSyntax>(badDeclaration.Initializer);
        var poisonIdentifier = new IdentifierExpressionSyntax(source, poisonDeclaration.Name.Span);
        var initializer = new BinaryExpressionSyntax(
            source,
            slotIdentifier.Span,
            slotIdentifier,
            SyntaxKind.CommaToken,
            poisonIdentifier);
        var badDeclarationWithThrow = new VariableDeclarationSyntax(
            source,
            badDeclaration.Span,
            badDeclaration.Name,
            badDeclaration.HasExclamation,
            badDeclaration.Type,
            initializer);
        var badList = new VariableDeclarationListSyntax(
            source,
            badStatement.DeclarationList.Span,
            badStatement.DeclarationList.DeclarationKind,
            [badDeclarationWithThrow]);
        var badWithThrow = new VariableStatementSyntax(
            source,
            badStatement.Span,
            badStatement.Modifiers,
            badList);
        var malformedTypeSpan = new TextSpan(source.Length + 1, 1);
        var malformedType = new TypeReferenceSyntax(
            source,
            malformedTypeSpan,
            new IdentifierNameSyntax(source, malformedTypeSpan),
            []);
        var boomDeclarationWithThrow = new VariableDeclarationSyntax(
            source,
            boomDeclaration.Span,
            boomDeclaration.Name,
            boomDeclaration.HasExclamation,
            malformedType,
            boomDeclaration.Initializer);
        var boomList = new VariableDeclarationListSyntax(
            source,
            boomStatement.DeclarationList.Span,
            boomStatement.DeclarationList.DeclarationKind,
            [boomDeclarationWithThrow]);
        var boomWithThrow = new VariableStatementSyntax(
            source,
            boomStatement.Span,
            boomStatement.Modifiers,
            boomList);
        var statements = parsed.Statements
            .Select(statement => ReferenceEquals(statement, badStatement)
                ? badWithThrow
                : ReferenceEquals(statement, boomStatement)
                    ? boomWithThrow
                    : statement)
            .ToArray();
        var syntax = new SourceFileSyntax(source, statements, parsed.IsExternalModule, parsed.HasAnyExport);

        // Resolving the synthetic out-of-range type throws while `bad` has marked its frame
        // and `poison` is in an unmarked nested initializer frame. No checker fault hook is
        // needed: the checker resolves `boom` once, then retries on the same instance.
        var diagnostics = new DiagnosticBag();
        var checker = new Checker(syntax, diagnostics);
        Assert.Throws<ArgumentOutOfRangeException>(() => checker.Check());
        diagnostics.Truncate(0);
        Assert.Null(Record.Exception(() => checker.Check()));

        // Retrying re-registers the same declarations, so ignore duplicate-symbol reports.
        var remaining = diagnostics.Diagnostics
            .Where(static diagnostic => diagnostic.Code != 2300)
            .Select(diagnostic =>
            {
                var position = source.GetLinePosition(diagnostic.Span.Start);
                return (position.Line + 1, position.Character + 1, diagnostic.Code, diagnostic.Message);
            })
            .ToArray();
        var recovered = Assert.Single(remaining);
        Assert.Equal((8, 7, 2322), (recovered.Item1, recovered.Item2, recovered.Item3));
        Assert.Equal("Type 'number' is not assignable to type 'string'.", recovered.Item4);
    }

    private static (int Line, int Column, int Code, string Message)[] Diagnostics(string source) =>
        TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2022",
            strict: true,
            sortByFile: false);

    private static VariableStatementSyntax FindVariableStatement(SourceFileSyntax source, string name) =>
        Assert.Single(
            source.Statements.OfType<VariableStatementSyntax>(),
            statement => statement.DeclarationList.Declarations.Any(declaration => declaration.Name.Value == name));
}
