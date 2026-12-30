using TypeScriptCS.Diagnostics;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Semantic;

/// <summary>
/// Reconstructs the lexical context at a completion position from the immutable snapshot source.
/// This intentionally mirrors the pinned TypeScript-Go completion blockers: ordinary comments and
/// string/template/regex literal text do not receive identifier completion, while template
/// substitution expressions remain code.
/// Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
/// internal/ls/completions.go getCompletionData/isCompletionListBlocker and
/// internal/ls/format.go getRangeOfEnclosingComment. Regex boundaries use the repository scanner's
/// expression-position heuristic rather than a second parser.
/// </summary>
internal static class SemanticQueryLexicalContext
{
    internal static bool IsCompletionBlocked(
        SourceText source,
        int byteOffset,
        CancellationToken cancellationToken)
    {
        var scanner = new Scanner(source, new DiagnosticBag());
        var templateExpressionBraceDepths = new List<int>();
        var previousKind = SyntaxKind.Unknown;
        var tokenCount = 0;

        while (true)
        {
            if ((++tokenCount & 255) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            scanner.NextToken();
            var token = scanner.Token;

            if (token.Kind == SyntaxKind.TemplateHead)
            {
                templateExpressionBraceDepths.Add(0);
            }
            else if (templateExpressionBraceDepths.Count > 0)
            {
                if (token.Kind == SyntaxKind.OpenBraceToken)
                {
                    templateExpressionBraceDepths[^1]++;
                }
                else if (token.Kind == SyntaxKind.CloseBraceToken)
                {
                    if (templateExpressionBraceDepths[^1] > 0)
                    {
                        templateExpressionBraceDepths[^1]--;
                    }
                    else
                    {
                        scanner.ReScanTemplateToken(isTaggedTemplate: false);
                        token = scanner.Token;
                        if (token.Kind == SyntaxKind.TemplateTail)
                        {
                            templateExpressionBraceDepths.RemoveAt(templateExpressionBraceDepths.Count - 1);
                        }
                    }
                }
                else if (token.Kind == SyntaxKind.TemplateTail)
                {
                    templateExpressionBraceDepths.RemoveAt(templateExpressionBraceDepths.Count - 1);
                }
            }

            if (token.Kind is SyntaxKind.SlashToken or SyntaxKind.SlashEqualsToken &&
                CanStartRegularExpression(previousKind))
            {
                scanner.ReScanSlashToken(reportErrors: false);
                token = scanner.Token;
            }

            if (token.Kind == SyntaxKind.EndOfFileToken)
            {
                return byteOffset >= token.FullStart &&
                    byteOffset <= token.Start &&
                    IsInsideCommentTrivia(source.Bytes, token.FullStart, token.Start, byteOffset);
            }

            if (byteOffset < token.FullStart)
            {
                return false;
            }

            if (byteOffset < token.Start)
            {
                return IsInsideCommentTrivia(source.Bytes, token.FullStart, token.Start, byteOffset);
            }

            if (IsBlockedLiteralToken(token.Kind) &&
                ((byteOffset > token.Start && byteOffset < token.End) ||
                 (byteOffset == token.End &&
                  (token.Unterminated || token.Kind == SyntaxKind.RegularExpressionLiteral))))
            {
                return true;
            }

            if (byteOffset < token.End)
            {
                return false;
            }

            previousKind = token.Kind;
        }
    }

    private static bool IsBlockedLiteralToken(SyntaxKind kind) => kind is
        SyntaxKind.StringLiteral or
        SyntaxKind.NoSubstitutionTemplateLiteral or
        SyntaxKind.TemplateHead or
        SyntaxKind.TemplateMiddle or
        SyntaxKind.TemplateTail or
        SyntaxKind.RegularExpressionLiteral or
        SyntaxKind.JsxText or
        SyntaxKind.JsxTextAllWhiteSpaces;

    private static bool CanStartRegularExpression(SyntaxKind previousKind) => previousKind switch
    {
        SyntaxKind.Identifier or
        SyntaxKind.PrivateIdentifier or
        SyntaxKind.NumericLiteral or
        SyntaxKind.BigIntLiteral or
        SyntaxKind.StringLiteral or
        SyntaxKind.NoSubstitutionTemplateLiteral or
        SyntaxKind.TemplateTail or
        SyntaxKind.RegularExpressionLiteral or
        SyntaxKind.ThisKeyword or
        SyntaxKind.SuperKeyword or
        SyntaxKind.TrueKeyword or
        SyntaxKind.FalseKeyword or
        SyntaxKind.NullKeyword or
        SyntaxKind.CloseParenToken or
        SyntaxKind.CloseBracketToken or
        SyntaxKind.CloseBraceToken or
        SyntaxKind.PlusPlusToken or
        SyntaxKind.MinusMinusToken => false,
        _ => true,
    };

    private static bool IsInsideCommentTrivia(
        ReadOnlySpan<byte> bytes,
        int triviaStart,
        int triviaEnd,
        int position)
    {
        var index = triviaStart;
        while (index < triviaEnd)
        {
            if (index == 0 &&
                index + 1 < triviaEnd &&
                bytes[index] == (byte)'#' &&
                bytes[index + 1] == (byte)'!')
            {
                var commentEnd = SkipSingleLineComment(bytes, index + 2, triviaEnd);
                if (IsInsideSingleLineComment(index, commentEnd, position))
                {
                    return true;
                }

                index = commentEnd;
                continue;
            }

            if (bytes[index] == (byte)'/' && index + 1 < triviaEnd)
            {
                var next = bytes[index + 1];
                if (next == (byte)'/')
                {
                    var commentEnd = SkipSingleLineComment(bytes, index + 2, triviaEnd);
                    if (IsInsideSingleLineComment(index, commentEnd, position))
                    {
                        return true;
                    }

                    index = commentEnd;
                    continue;
                }

                if (next == (byte)'*')
                {
                    var close = FindBlockCommentEnd(bytes, index + 2, triviaEnd);
                    var commentEnd = close < 0 ? triviaEnd : close + 2;
                    if ((position > index && position < commentEnd) ||
                        (close < 0 && position == commentEnd))
                    {
                        return true;
                    }

                    index = commentEnd;
                    continue;
                }
            }

            index++;
        }

        return false;
    }

    private static bool IsInsideSingleLineComment(int start, int end, int position) =>
        position > start && position <= end;

    private static int SkipSingleLineComment(ReadOnlySpan<byte> bytes, int start, int end)
    {
        for (var index = start; index < end; index++)
        {
            var current = bytes[index];
            if (current is (byte)'\r' or (byte)'\n' ||
                current == 0xE2 &&
                index + 2 < end &&
                bytes[index + 1] == 0x80 &&
                bytes[index + 2] is 0xA8 or 0xA9)
            {
                return index;
            }
        }

        return end;
    }

    private static int FindBlockCommentEnd(ReadOnlySpan<byte> bytes, int start, int end)
    {
        for (var index = start; index + 1 < end; index++)
        {
            if (bytes[index] == (byte)'*' && bytes[index + 1] == (byte)'/')
            {
                return index;
            }
        }

        return -1;
    }
}
