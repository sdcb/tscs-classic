using TypeScriptCS.Diagnostics;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class ScannerTests
{
    [Fact]
    public void ScansUnicodeIdentifiersLiteralsAndOperators()
    {
        var source = SourceText.FromString("const café: number = 42; // 世界 😀\nvalue ??= -1");
        var tokens = Scan(source);

        Assert.Equal(
            [
                SyntaxKind.ConstKeyword,
                SyntaxKind.Identifier,
                SyntaxKind.ColonToken,
                SyntaxKind.NumberKeyword,
                SyntaxKind.EqualsToken,
                SyntaxKind.NumericLiteral,
                SyntaxKind.SemicolonToken,
                SyntaxKind.Identifier,
                SyntaxKind.QuestionQuestionEqualsToken,
                SyntaxKind.MinusToken,
                SyntaxKind.NumericLiteral,
                SyntaxKind.EndOfFileToken,
            ],
            tokens.Select(static token => token.Kind));
        Assert.Equal("café", source.ToString(tokens[1].Span));
    }

    [Fact]
    public void ScansZeroNumericLiteralAtEndOfFileWithoutReadingPastBuffer()
    {
        var source = SourceText.FromString("// @target: es2015\n0");
        var diagnostics = new DiagnosticBag();
        var scanner = new Scanner(source, diagnostics);

        scanner.NextToken();

        Assert.Equal(SyntaxKind.NumericLiteral, scanner.Token.Kind);
        Assert.Equal("0", source.ToString(scanner.Token.Span));
        Assert.Empty(diagnostics.Diagnostics);

        scanner.NextToken();
        Assert.Equal(SyntaxKind.EndOfFileToken, scanner.Token.Kind);
    }

    [Fact]
    public void ReportsMalformedZeroExponentAtEndOfFileWithoutThrowing()
    {
        var source = SourceText.FromString("0e");
        var diagnostics = new DiagnosticBag();
        var scanner = new Scanner(source, diagnostics);

        scanner.NextToken();

        Assert.Equal(SyntaxKind.NumericLiteral, scanner.Token.Kind);
        Assert.Equal("0e", source.ToString(scanner.Token.Span));
        var diagnostic = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(1124, diagnostic.Code);
        Assert.Equal("Digit expected.", diagnostic.Message);
        Assert.Equal(new TextSpan(2, 0), diagnostic.Span);

        scanner.NextToken();
        Assert.Equal(SyntaxKind.EndOfFileToken, scanner.Token.Kind);
    }

    [Fact]
    public void ReportsUnterminatedStringWithoutConsumingFollowingLine()
    {
        var source = SourceText.FromString("const x = \"bad\nconst y = 1;");
        var diagnostics = new DiagnosticBag();
        var parser = Parser.ParseSourceFile(source, diagnostics);

        Assert.Contains(diagnostics.Diagnostics, static diagnostic => diagnostic.Code == 1002);
        Assert.Equal(2, parser.Statements.Count);
    }

    private static List<Token> Scan(SourceText source)
    {
        var diagnostics = new DiagnosticBag();
        var scanner = new Scanner(source, diagnostics);
        var tokens = new List<Token>();
        do
        {
            scanner.NextToken();
            tokens.Add(scanner.Token);
        }
        while (scanner.Token.Kind != SyntaxKind.EndOfFileToken);

        return tokens;
    }
}
