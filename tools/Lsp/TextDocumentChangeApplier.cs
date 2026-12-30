using System.Text.Json.Nodes;

namespace TypeScriptCS.Lsp;

internal static class TextDocumentChangeApplier
{
    // LSP TextDocumentContentChangeEvent union semantics and UTF-16 line mapping.
    // Translated from pinned ../typescript-go commit 89d5d5b2849a0db0957065889ca58536fa6d2e4a:
    // internal/ls/lsconv/linemap.go (ComputeLSPLineStarts),
    // internal/ls/lsconv/converters.go (lineAndCharacterToPosition), and
    // internal/project/overlayfs.go (processChanges), which apply each notification's changes
    // sequentially and replace the whole document when a change omits range.
    internal static bool TryApply(
        string currentText,
        JsonArray contentChanges,
        out string updatedText,
        out string error)
    {
        ArgumentNullException.ThrowIfNull(currentText);
        ArgumentNullException.ThrowIfNull(contentChanges);

        var text = currentText;
        for (var index = 0; index < contentChanges.Count; index++)
        {
            if (contentChanges[index] is not JsonObject change ||
                !TryGetString(change["text"], out var changeText))
            {
                return Fail(currentText, out updatedText, out error, $"change {index} is missing string text");
            }

            if (!change.ContainsKey("range"))
            {
                text = changeText;
                continue;
            }

            if (change.TryGetPropertyValue("rangeLength", out var rangeLengthNode) &&
                rangeLengthNode is not null &&
                !TryGetNonNegativeInt(rangeLengthNode, out _))
            {
                return Fail(currentText, out updatedText, out error, $"change {index} has invalid rangeLength");
            }

            if (change["range"] is not JsonObject rangeNode ||
                !TryParsePosition(rangeNode["start"], out var start) ||
                !TryParsePosition(rangeNode["end"], out var end))
            {
                return Fail(currentText, out updatedText, out error, $"change {index} has an invalid range");
            }

            if (start.Line > end.Line ||
                start.Line == end.Line && start.Character > end.Character)
            {
                return Fail(currentText, out updatedText, out error, $"change {index} has a reversed range");
            }

            var lineStarts = ComputeLineStarts(text);
            var startOffset = ResolveOffset(text, lineStarts, start);
            var endOffset = ResolveOffset(text, lineStarts, end);
            if (startOffset > endOffset)
            {
                return Fail(currentText, out updatedText, out error, $"change {index} range resolves in reverse order");
            }

            text = string.Concat(text.AsSpan(0, startOffset), changeText.AsSpan(), text.AsSpan(endOffset));
        }

        updatedText = text;
        error = string.Empty;
        return true;
    }

    private static List<int> ComputeLineStarts(string text)
    {
        var lineStarts = new List<int> { 0 };
        var position = 0;
        while (position < text.Length)
        {
            var current = text[position++];
            if (current == '\r')
            {
                if (position < text.Length && text[position] == '\n')
                {
                    position++;
                }

                lineStarts.Add(position);
            }
            else if (current == '\n')
            {
                lineStarts.Add(position);
            }
        }

        return lineStarts;
    }

    private static int ResolveOffset(string text, List<int> lineStarts, ChangePosition position)
    {
        if (position.Line >= lineStarts.Count)
        {
            return text.Length;
        }

        var lineStart = lineStarts[position.Line];
        var lineEnd = position.Line + 1 < lineStarts.Count
            ? lineStarts[position.Line + 1]
            : text.Length;
        if (position.Character >= lineEnd - lineStart)
        {
            return lineEnd;
        }

        var offset = lineStart + position.Character;
        // The pinned Go converter scans UTF-8 runes by UTF-16 width and stops before a
        // supplementary rune whose second code unit would pass the requested character.
        // Round a split surrogate position down to the start of the same code point.
        if (offset > lineStart &&
            offset < lineEnd &&
            char.IsLowSurrogate(text[offset]) &&
            char.IsHighSurrogate(text[offset - 1]))
        {
            offset--;
        }

        return offset;
    }

    private static bool TryParsePosition(JsonNode? node, out ChangePosition position)
    {
        if (node is not JsonObject json ||
            !TryGetNonNegativeInt(json["line"], out var line) ||
            !TryGetNonNegativeInt(json["character"], out var character))
        {
            position = default;
            return false;
        }

        position = new ChangePosition(line, character);
        return true;
    }

    private static bool TryGetString(JsonNode? node, out string value)
    {
        if (node is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var text))
        {
            value = text;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetNonNegativeInt(JsonNode? node, out int value)
    {
        if (node is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue<int>(out var intValue) && intValue >= 0)
            {
                value = intValue;
                return true;
            }

            if (jsonValue.TryGetValue<long>(out var longValue) &&
                longValue is >= 0 and <= int.MaxValue)
            {
                value = (int)longValue;
                return true;
            }
        }

        value = 0;
        return false;
    }

    private static bool Fail(string currentText, out string updatedText, out string error, string message)
    {
        updatedText = currentText;
        error = message;
        return false;
    }

    private readonly record struct ChangePosition(int Line, int Character);
}
