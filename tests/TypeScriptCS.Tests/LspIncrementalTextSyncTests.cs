using System.Text.Json.Nodes;
using TypeScriptCS.Lsp;

namespace TypeScriptCS.Tests;

public sealed class LspIncrementalTextSyncTests
{
    [Fact]
    public void TryApply_AppliesSequentialRangesInUtf16AcrossCrlf()
    {
        const string initial = "export const greeting = \"😀 old\";\r\nexport const count: number = 1;\r\n";
        const string insertedLine = "export const added = \"😀\";\r\n";
        var afterInsertion = insertedLine + initial;
        var countSearchStart = afterInsertion.IndexOf("count:", StringComparison.Ordinal);
        Assert.True(countSearchStart >= 0);

        var changes = Changes(
            Partial(RangeAt(initial, 0, 0), insertedLine),
            Partial(RangeForToken(afterInsertion, "1", countSearchStart), "\"bad\""),
            Partial(RangeForToken(afterInsertion, "old"), "new"));

        Assert.True(TextDocumentChangeApplier.TryApply(initial, changes, out var updated, out var error), error);
        Assert.Equal(
            "export const added = \"😀\";\r\n" +
            "export const greeting = \"😀 new\";\r\n" +
            "export const count: number = \"bad\";\r\n",
            updated);
    }

    [Fact]
    public void TryApply_MatchesGoLineClampingAndSurrogateRounding()
    {
        const string source = "a😀b\r\nc\rd";

        // Character 2 is between the UTF-16 surrogate halves of 😀. The pinned Go converter
        // stops before the supplementary rune, rounding the position down to its start.
        Assert.Equal(
            "aX😀b\r\nc\rd",
            Apply(source, Partial(ExplicitRange(0, 2, 0, 2), "X")));

        // Characters beyond the line clamp to the Go line-map end (after CRLF), and lines
        // beyond the document clamp to EOF.
        Assert.Equal(
            "a😀b\r\nYc\rd",
            Apply(source, Partial(ExplicitRange(0, 999, 0, 999), "Y")));
        Assert.Equal(
            "a😀b\r\nc\rdZ",
            Apply(source, Partial(ExplicitRange(99, 0, 99, 0), "Z")));

        // Lone CR is a line break in LSPLineMap. rangeLength is advisory and ignored by Go.
        var crChange = Partial(ExplicitRange(2, 0, 2, 1), "D");
        crChange["rangeLength"] = 99;
        Assert.Equal("a😀b\r\nc\rD", Apply(source, crChange));
    }

    [Fact]
    public void TryApply_SupportsWholeDocumentAndMixedChangesInOrder()
    {
        const string initial = "const value = 1;";
        const string whole = "const first = 1;";
        const string replacement = "const final = 3;";
        var changes = Changes(
            new JsonObject { ["text"] = whole },
            Partial(RangeForToken(whole, "1"), "2"),
            new JsonObject { ["text"] = replacement },
            Partial(RangeForToken(replacement, "3"), "4"));

        Assert.True(TextDocumentChangeApplier.TryApply(initial, changes, out var updated, out var error), error);
        Assert.Equal("const final = 4;", updated);
    }

    [Fact]
    public void TryApply_RejectsMalformedOrOutOfContractChangesAtomically()
    {
        const string initial = "export const value: number = 1;\r\n";

        AssertRejected(initial, ValidChange(initial), Partial(ExplicitRange(-1, 0, -1, 0), "x"));
        AssertRejected(initial, ValidChange(initial), Partial(ExplicitRange(0, -1, 0, -1), "x"));
        AssertRejected(initial, ValidChange(initial), Partial(ExplicitRange(1, 0, 0, 0), "x"));
        AssertRejected(initial, ValidChange(initial), Partial(ExplicitRange(0, 5, 0, 2), "x"));
        AssertRejected(initial, ValidChange(initial), new JsonObject
        {
            ["range"] = new JsonObject { ["start"] = Position(0, 0) },
            ["text"] = "x",
        });
        AssertRejected(initial, ValidChange(initial), new JsonObject
        {
            ["range"] = JsonValue.Create("not-an-object"),
            ["text"] = "x",
        });
        AssertRejected(initial, ValidChange(initial), new JsonObject
        {
            ["range"] = ExplicitRange(0, 0, 0, 0),
        });
        AssertRejected(initial, ValidChange(initial), new JsonObject
        {
            ["range"] = ExplicitRange(0, 0, 0, 0),
            ["text"] = JsonValue.Create(7),
        });

        var negativeRangeLength = Partial(ExplicitRange(0, 0, 0, 0), "x");
        negativeRangeLength["rangeLength"] = -1;
        AssertRejected(initial, ValidChange(initial), negativeRangeLength);
    }

    private static JsonObject ValidChange(string text) =>
        Partial(RangeForToken(text, "1"), "2");

    private static void AssertRejected(string initial, params JsonObject[] changes)
    {
        Assert.False(TextDocumentChangeApplier.TryApply(initial, Changes(changes), out var updated, out var error));
        Assert.Equal(initial, updated);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    private static string Apply(string initial, params JsonObject[] changes)
    {
        Assert.True(
            TextDocumentChangeApplier.TryApply(initial, Changes(changes), out var updated, out var error),
            error);
        return updated;
    }

    private static JsonArray Changes(params JsonObject[] changes)
    {
        var array = new JsonArray();
        foreach (var change in changes)
        {
            array.Add(change);
        }

        return array;
    }

    private static JsonObject Partial(JsonObject range, string text) => new()
    {
        ["range"] = range,
        ["text"] = text,
    };

    private static JsonObject ExplicitRange(
        int startLine,
        int startCharacter,
        int endLine,
        int endCharacter) => new()
    {
        ["start"] = Position(startLine, startCharacter),
        ["end"] = Position(endLine, endCharacter),
    };

    private static JsonObject Position(int line, int character) => new()
    {
        ["line"] = line,
        ["character"] = character,
    };

    private static JsonObject RangeForToken(string text, string token, int searchStart = 0)
    {
        var start = text.IndexOf(token, searchStart, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Token '{token}' was not found.");
        return RangeAt(text, start, start + token.Length);
    }

    private static JsonObject RangeAt(string text, int startOffset, int endOffset)
    {
        var start = OffsetToPosition(text, startOffset);
        var end = OffsetToPosition(text, endOffset);
        return ExplicitRange(start.Line, start.Character, end.Line, end.Character);
    }

    private static (int Line, int Character) OffsetToPosition(string text, int offset)
    {
        Assert.InRange(offset, 0, text.Length);
        var line = 0;
        var lineStart = 0;
        var index = 0;
        while (index < offset)
        {
            if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                if (index + 2 <= offset)
                {
                    index += 2;
                    line++;
                    lineStart = index;
                    continue;
                }

                index++;
                continue;
            }

            if (text[index] is '\r' or '\n')
            {
                index++;
                line++;
                lineStart = index;
                continue;
            }

            index++;
        }

        return (line, offset - lineStart);
    }
}
