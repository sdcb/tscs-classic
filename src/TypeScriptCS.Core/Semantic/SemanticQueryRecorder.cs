using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.Semantic;

/// <summary>
/// Collects immutable, generation-local hover facts while the checker is running. The mutable
/// symbol-to-ordinal map exists only for the duration of one query-enabled compilation and is
/// never stored in a snapshot or in a static table.
/// </summary>
internal sealed class SemanticQueryRecorder
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly object _gate = new();
    private readonly Dictionary<string, MutableFileFacts> _files = new(PathComparer);
    private readonly Dictionary<ValueSymbol, int> _symbolIds = new(ReferenceEqualityComparer.Instance);
    private int _nextSymbolId;

    internal void RecordValue(
        SourceText source,
        TextSpan span,
        string displayName,
        ValueSymbol symbol,
        TsType type,
        bool isFunction)
    {
        if (type is ErrorType || span.Length <= 0)
        {
            return;
        }

        var path = source.FilePath;
        if (string.IsNullOrEmpty(path) || path.StartsWith("<bundled>/", StringComparison.Ordinal))
        {
            return;
        }

        var typeDisplay = TypeRelations.FormatTypeForDiagnostic(type);
        if (string.IsNullOrWhiteSpace(typeDisplay))
        {
            return;
        }

        var plainText = isFunction
            ? $"function {displayName}: {typeDisplay}"
            : $"{displayName}: {typeDisplay}";
        var normalizedPath = Path.GetFullPath(path);

        lock (_gate)
        {
            if (!_files.TryGetValue(normalizedPath, out var file))
            {
                file = new MutableFileFacts(source);
                _files.Add(normalizedPath, file);
            }

            if (!_symbolIds.TryGetValue(symbol, out var symbolId))
            {
                symbolId = ++_nextSymbolId;
                _symbolIds.Add(symbol, symbolId);
            }

            file.Facts[span] = new MutableFact(span, symbolId, plainText);
        }
    }

    internal SemanticQueryIndex BuildIndex()
    {
        lock (_gate)
        {
            var files = new Dictionary<string, SemanticQueryFile>(PathComparer);
            foreach (var pair in _files)
            {
                var facts = pair.Value.Facts.Values
                    .OrderBy(static fact => fact.Span.Start)
                    .ThenBy(static fact => fact.Span.Length)
                    .Select(static fact => new SemanticQueryFact(fact.Span, fact.SymbolId, fact.PlainText))
                    .ToArray();
                files.Add(pair.Key, new SemanticQueryFile(pair.Value.Source, facts));
            }

            var index = new SemanticQueryIndex(files);
            // The ordinal map and symbol objects are compilation-scoped scratch state. The
            // immutable index retains only ordinals, spans, SourceText, and copied strings.
            _symbolIds.Clear();
            _files.Clear();
            _nextSymbolId = 0;
            return index;
        }
    }

    private sealed class MutableFileFacts(SourceText source)
    {
        public SourceText Source { get; } = source;

        public Dictionary<TextSpan, MutableFact> Facts { get; } = [];
    }

    private sealed record MutableFact(TextSpan Span, int SymbolId, string PlainText);
}

internal sealed class SemanticQueryIndex
{
    private readonly IReadOnlyDictionary<string, SemanticQueryFile> _files;
    private readonly int _factCount;

    internal SemanticQueryIndex(Dictionary<string, SemanticQueryFile> files)
    {
        _files = files;
        _factCount = files.Values.Sum(static file => file.Facts.Length);
    }

    internal int FactCount => _factCount;

    internal HoverResult? QueryHover(HoverRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.FilePath))
        {
            return null;
        }

        string normalizedPath;
        try
        {
            normalizedPath = Path.GetFullPath(request.FilePath);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        if (!_files.TryGetValue(normalizedPath, out var file))
        {
            return null;
        }

        var byteOffset = TryGetByteOffset(file.Source, request.Line, request.Character);
        if (byteOffset is null)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var fact = file.FindContaining(byteOffset.Value);
        if (fact is null)
        {
            return null;
        }

        var start = file.Source.GetLinePosition(fact.Span.Start);
        var end = file.Source.GetLinePosition(fact.Span.End);
        return new HoverResult(
            new HoverRange(start.Line, start.Character, end.Line, end.Character),
            fact.PlainText);
    }

    private static int? TryGetByteOffset(SourceText source, int line, int character)
    {
        if (line < 0 || character < 0 || line >= source.LineCount)
        {
            return null;
        }

        var lineStart = source.GetLineStart(line);
        var nextLineStart = line + 1 < source.LineCount ? source.GetLineStart(line + 1) : source.Length;
        var lineEnd = TrimLineBreak(source, lineStart, nextLineStart);
        var lineStartUtf16 = source.Utf8OffsetToUtf16Offset(lineStart);
        var lineEndUtf16 = source.Utf8OffsetToUtf16Offset(lineEnd);
        if (character > lineEndUtf16 - lineStartUtf16)
        {
            return null;
        }

        var targetUtf16 = lineStartUtf16 + character;
        var byteOffset = source.Utf16OffsetToUtf8Offset(targetUtf16);
        if (byteOffset < 0 || byteOffset > source.Length)
        {
            return null;
        }

        // Reject positions that split a UTF-8 scalar (for example a lone surrogate half).
        if (byteOffset < source.Length && (source[byteOffset] & 0xC0) == 0x80)
        {
            return null;
        }

        return byteOffset;
    }

    private static int TrimLineBreak(SourceText source, int lineStart, int nextLineStart)
    {
        var end = nextLineStart;
        if (end - lineStart >= 2 && source[end - 2] == (byte)'\r' && source[end - 1] == (byte)'\n')
        {
            return end - 2;
        }

        if (end > lineStart && source[end - 1] is (byte)'\r' or (byte)'\n')
        {
            return end - 1;
        }

        if (end - lineStart >= 3 &&
            source[end - 3] == 0xE2 &&
            source[end - 2] == 0x80 &&
            source[end - 1] is 0xA8 or 0xA9)
        {
            return end - 3;
        }

        return end;
    }
}

internal sealed class SemanticQueryFile(SourceText source, SemanticQueryFact[] facts)
{
    public SourceText Source { get; } = source;

    public SemanticQueryFact[] Facts { get; } = facts;

    public SemanticQueryFact? FindContaining(int byteOffset)
    {
        var low = 0;
        var high = Facts.Length;
        while (low < high)
        {
            var middle = low + ((high - low) >> 1);
            if (Facts[middle].Span.Start <= byteOffset)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        if (low == 0)
        {
            return null;
        }

        var candidate = Facts[low - 1];
        return candidate.Span.Start <= byteOffset && byteOffset < candidate.Span.End
            ? candidate
            : null;
    }
}

internal sealed record SemanticQueryFact(TextSpan Span, int SymbolId, string PlainText);
