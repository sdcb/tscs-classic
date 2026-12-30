using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class ParserDeepRecursionWaveTests
{
    [Fact]
    public void ParsesDeepPrefixTypeOperatorsIteratively()
    {
        const int depth = 25_000;
        var source = "type T = " + Repeat("keyof ", depth) + "X;";

        var (file, diagnostics) = Parse(source);

        Assert.Empty(diagnostics);
        var declaration = Assert.IsType<TypeAliasDeclarationSyntax>(Assert.Single(file.Statements));
        var type = declaration.Type;
        var count = 0;
        while (type is KeyOfTypeSyntax keyOf)
        {
            count++;
            type = keyOf.Type;
        }

        Assert.Equal(depth, count);
        Assert.Equal("X", Assert.IsType<TypeReferenceSyntax>(type).TypeName.Text);
    }

    [Fact]
    public void PreservesPrefixTypeOperatorNestingAndSpans()
    {
        const string source = "type T = keyof readonly unique symbol;";

        var (file, diagnostics) = Parse(source);

        Assert.Empty(diagnostics);
        var declaration = Assert.IsType<TypeAliasDeclarationSyntax>(Assert.Single(file.Statements));
        var keyOf = Assert.IsType<KeyOfTypeSyntax>(declaration.Type);
        var readOnly = Assert.IsType<TypeOperatorSyntax>(keyOf.Type);
        var unique = Assert.IsType<TypeOperatorSyntax>(readOnly.Type);
        var symbol = Assert.IsType<KeywordTypeSyntax>(unique.Type);

        Assert.Equal(SyntaxKind.ReadonlyKeyword, readOnly.OperatorToken);
        Assert.Equal(SyntaxKind.UniqueKeyword, unique.OperatorToken);
        Assert.Equal(SyntaxKind.SymbolKeyword, symbol.Keyword);
        Assert.Equal(source.IndexOf("keyof", StringComparison.Ordinal), keyOf.Span.Start);
        Assert.Equal(source.IndexOf("readonly", StringComparison.Ordinal), readOnly.Span.Start);
        Assert.Equal(source.IndexOf("unique", StringComparison.Ordinal), unique.Span.Start);
        var symbolEnd = source.IndexOf("symbol", StringComparison.Ordinal) + "symbol".Length;
        Assert.Equal(symbolEnd, keyOf.Span.End);
        Assert.Equal(symbolEnd, readOnly.Span.End);
        Assert.Equal(symbolEnd, unique.Span.End);
    }

    [Fact]
    public void ParsesDeepDottedNamespacesIteratively()
    {
        const int depth = 20_000;
        var source = "namespace " + string.Join('.', Enumerable.Repeat("A", depth)) + " { export const x = 1; }";

        var (file, diagnostics) = Parse(source);

        Assert.Empty(diagnostics);
        var outer = Assert.IsType<ModuleDeclarationSyntax>(Assert.Single(file.Statements));
        Assert.Equal(SyntaxKind.NamespaceKeyword, outer.Keyword);
        Assert.Equal(SyntaxModifiers.None, outer.Modifiers);
        Assert.Equal("A", outer.NameText);

        var current = outer;
        var count = 1;
        while (current.Body is ModuleDeclarationSyntax next)
        {
            Assert.Equal(SyntaxModifiers.Export, next.Modifiers);
            Assert.Equal("A", next.NameText);
            current = next;
            count++;
        }

        Assert.Equal(depth, count);
        Assert.Equal(SyntaxModifiers.Export, current.Modifiers);
        var block = Assert.IsType<ModuleBlockSyntax>(current.Body);
        var statement = Assert.IsType<VariableStatementSyntax>(Assert.Single(block.Statements));
        Assert.Equal(SyntaxModifiers.Export, statement.Modifiers);
        Assert.Equal(0, outer.Span.Start);
        Assert.Equal(source.Length, outer.Span.End);
    }

    [Fact]
    public void PreservesDottedNamespaceSpansAndModifiers()
    {
        const string source = "namespace A.B.C { export const x = 1; }";

        var (file, diagnostics) = Parse(source);

        Assert.Empty(diagnostics);
        var outer = Assert.IsType<ModuleDeclarationSyntax>(Assert.Single(file.Statements));
        var second = Assert.IsType<ModuleDeclarationSyntax>(outer.Body);
        var third = Assert.IsType<ModuleDeclarationSyntax>(second.Body);
        var block = Assert.IsType<ModuleBlockSyntax>(third.Body);

        Assert.Equal(SyntaxModifiers.None, outer.Modifiers);
        Assert.Equal(SyntaxModifiers.Export, second.Modifiers);
        Assert.Equal(SyntaxModifiers.Export, third.Modifiers);
        Assert.Equal("A", outer.NameText);
        Assert.Equal("B", second.NameText);
        Assert.Equal("C", third.NameText);
        Assert.Equal(source.IndexOf('A'), outer.Name.Span.Start);
        Assert.Equal(source.IndexOf('B'), second.Name.Span.Start);
        Assert.Equal(source.IndexOf('C'), third.Name.Span.Start);
        Assert.All(new[] { outer, second, third }, declaration => Assert.Equal(source.Length, declaration.Span.End));
        Assert.Single(block.Statements);
    }

    [Fact]
    public void ParsesDeepParenthesizedExpressionsWithoutRepeatedScanning()
    {
        const int depth = 25_000;
        var source = "const x = " + new string('(', depth) + "0" + new string(')', depth) + ";";

        var stopwatch = Stopwatch.StartNew();
        var (file, diagnostics) = Parse(source);
        stopwatch.Stop();

        Assert.Empty(diagnostics);
        var declaration = Assert.IsType<VariableStatementSyntax>(Assert.Single(file.Statements)).DeclarationList.Declarations[0];
        var expression = declaration.Initializer!;
        var wrappers = 0;
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            wrappers++;
            expression = parenthesized.Expression;
        }

        Assert.Equal(depth, wrappers);
        Assert.Equal(SyntaxKind.NumericLiteralExpression, expression.Kind);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(4),
            $"Parsing {depth} nested parentheses took {stopwatch.Elapsed.TotalMilliseconds:F0} ms.");
    }

    [Fact]
    public void RecoversFromDeepUnclosedParenthesesWithoutRepeatedScanning()
    {
        const int depth = 25_000;
        var source = "const x = " + new string('(', depth) + "0;";

        var stopwatch = Stopwatch.StartNew();
        var (file, diagnostics) = Parse(source);
        stopwatch.Stop();

        var declaration = Assert.IsType<VariableStatementSyntax>(Assert.Single(file.Statements)).DeclarationList.Declarations[0];
        var expression = declaration.Initializer!;
        var wrappers = 0;
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            wrappers++;
            expression = parenthesized.Expression;
        }

        Assert.Equal(depth, wrappers);
        Assert.Equal(SyntaxKind.NumericLiteralExpression, expression.Kind);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(1005, diagnostic.Code);
        Assert.Equal("')' expected.", diagnostic.Message);
        Assert.Equal(source.Length - 1, diagnostic.Span.Start);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(2),
            $"Recovering from {depth} unclosed parentheses took {stopwatch.Elapsed.TotalMilliseconds:F0} ms.");
    }

    [Fact]
    public void GuardsDeepNewExpressionChains() =>
        AssertDepthGuarded("const x = " + Repeat("new ", 50_000) + "Foo;");

    [Fact]
    public void GuardsDeepDecoratorChains() =>
        AssertDepthGuarded(Repeat("@ ", 50_000) + "class C {}");

    [Fact]
    public void GuardsDeepBindingPatterns()
    {
        AssertDepthGuarded("const " + new string('[', 50_000) + "x" + new string(']', 50_000) + " = y;");
        AssertDepthGuarded("const " + Repeat("{a:", 50_000) + "x" + new string('}', 50_000) + " = y;");
    }

    [Fact]
    public void GuardsDeepBindingPatternsOnLargeStack()
    {
        var arraySource = "const " + new string('[', 50_000) + "x" + new string(']', 50_000) + " = y;";
        var objectSource = "const " + Repeat("{a:", 50_000) + "x" + new string('}', 50_000) + " = y;";
        AssertDepthGuardedOnStack(arraySource, 64 * 1024 * 1024);
        AssertDepthGuardedOnStack(objectSource, 64 * 1024 * 1024);
    }

    [Fact]
    public void PreservesBindingPatternsUpToLogicalDepthLimit()
    {
        const int depth = 512;

        var arraySource = "const " + new string('[', depth) + "x" + new string(']', depth) + " = y;";
        var (arrayFile, arrayDiagnostics) = Parse(arraySource);
        Assert.Empty(arrayDiagnostics);
        var arrayDeclaration = Assert.IsType<VariableStatementSyntax>(Assert.Single(arrayFile.Statements)).DeclarationList.Declarations[0];
        NameSyntax arrayName = arrayDeclaration.Name;
        var arrayDepth = 0;
        while (arrayName is ArrayBindingPatternSyntax arrayPattern)
        {
            arrayDepth++;
            arrayName = Assert.Single(arrayPattern.Elements).Name;
        }

        Assert.Equal(depth, arrayDepth);
        Assert.Equal("x", Assert.IsType<IdentifierNameSyntax>(arrayName).Value);

        var objectSource = "const " + Repeat("{a:", depth) + "x" + new string('}', depth) + " = y;";
        var (objectFile, objectDiagnostics) = Parse(objectSource);
        Assert.Empty(objectDiagnostics);
        var objectDeclaration = Assert.IsType<VariableStatementSyntax>(Assert.Single(objectFile.Statements)).DeclarationList.Declarations[0];
        NameSyntax objectName = objectDeclaration.Name;
        var objectDepth = 0;
        while (objectName is ObjectBindingPatternSyntax objectPattern)
        {
            objectDepth++;
            var element = Assert.Single(objectPattern.Elements);
            Assert.Equal("a", Assert.IsType<IdentifierNameSyntax>(element.PropertyName).Value);
            objectName = element.Name;
        }

        Assert.Equal(depth, objectDepth);
        Assert.Equal("x", Assert.IsType<IdentifierNameSyntax>(objectName).Value);
    }

    [Fact]
    public void GuardsBindingPatternsBeyondLogicalDepthLimitAcrossStackSizes()
    {
        const int depth = 513;
        var arraySource = "const " + new string('[', depth) + "x" + new string(']', depth) + " = y;";
        var objectSource = "const " + Repeat("{a:", depth) + "x" + new string('}', depth) + " = y;";
        var expectedArrayStart = "const ".Length + depth - 1;
        var expectedObjectStart = "const ".Length + (depth - 1) * "{a:".Length;

        foreach (var stackBytes in new[] { 1024 * 1024, 64 * 1024 * 1024 })
        {
            var arrayDiagnostic = AssertDepthGuardedOnStack(arraySource, stackBytes);
            Assert.Equal(expectedArrayStart, arrayDiagnostic.Span.Start);
            var objectDiagnostic = AssertDepthGuardedOnStack(objectSource, stackBytes);
            Assert.Equal(expectedObjectStart, objectDiagnostic.Span.Start);
        }
    }

    [Fact]
    public void PreservesBindingPatternsInParametersAndFunctionTypesUpToLogicalDepthLimit()
    {
        const int depth = 512;
        var arrayPattern = new string('[', depth) + "x" + new string(']', depth);
        var objectPattern = Repeat("{a:", depth) + "x" + new string('}', depth);

        foreach (var pattern in new[] { arrayPattern, objectPattern })
        {
            var (_, parameterDiagnostics) = Parse("function f(" + pattern + ": any) {}");
            Assert.Empty(parameterDiagnostics);
            var (_, functionTypeDiagnostics) = Parse("type T = (" + pattern + ": any) => void;");
            Assert.Empty(functionTypeDiagnostics);
        }
    }

    [Fact]
    public void GuardsDeepBindingPatternsInParametersAndFunctionTypes()
    {
        const int depth = 513;
        var arrayPattern = new string('[', depth) + "x" + new string(']', depth);
        var objectPattern = Repeat("{a:", depth) + "x" + new string('}', depth);

        foreach (var pattern in new[] { arrayPattern, objectPattern })
        {
            AssertDepthGuardedOnStack("function f(" + pattern + ": any) {}", 64 * 1024 * 1024);
            AssertDepthGuardedOnStack("type T = (" + pattern + ": any) => void;", 64 * 1024 * 1024);
        }
    }

    [Fact]
    public void GuardsDeepClassHeritageExpressions()
    {
        var source = "class C extends " + Repeat("class extends ", 50_000) + "Base" +
            new string('{', 50_001) + new string('}', 50_001);
        AssertDepthGuarded(source);
    }

    private static (SourceFileSyntax File, IReadOnlyList<Diagnostic> Diagnostics) Parse(string source, string filePath = "index.ts")
    {
        var bag = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source, filePath), bag);
        return (file, bag.Diagnostics);
    }

    private static void AssertDepthGuarded(string source)
    {
        var (_, diagnostics) = Parse(source);
        Assert.Contains(diagnostics, static diagnostic => diagnostic.Code == 1109 && diagnostic.Message == "Expression expected.");
    }

    private static Diagnostic AssertDepthGuardedOnStack(string source, int stackBytes)
    {
        IReadOnlyList<Diagnostic>? diagnostics = null;
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    (_, diagnostics) = Parse(source);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            },
            stackBytes);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), $"Parsing did not finish on a {stackBytes}-byte stack.");
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        var captured = Assert.IsAssignableFrom<IReadOnlyList<Diagnostic>>(diagnostics);
        var diagnostic = Assert.Single(captured);
        Assert.Equal(1109, diagnostic.Code);
        Assert.Equal("Expression expected.", diagnostic.Message);
        return diagnostic;
    }

    private static string Repeat(string value, int count)
    {
        var builder = new StringBuilder(value.Length * count);
        for (var index = 0; index < count; index++)
        {
            builder.Append(value);
        }

        return builder.ToString();
    }
}
