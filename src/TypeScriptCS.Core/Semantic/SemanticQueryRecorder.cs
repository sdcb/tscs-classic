using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Semantic;

internal enum SemanticQueryFactKind
{
    Declaration,
    Reference,
    ImportOccurrence,
}

/// <summary>
/// Collects immutable, generation-local query facts while the checker is running. The mutable
/// symbol-to-ordinal map exists only for the duration of one query-enabled compilation and is
/// never stored in a snapshot or in a static table.
/// </summary>
internal sealed class SemanticQueryRecorder
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly object _gate = new();
    private readonly Dictionary<string, MutableFileFacts> _files = new(PathComparer);
    private readonly Dictionary<string, DocumentSymbolItem[]> _documentSymbols = new(PathComparer);
    private readonly Dictionary<object, int> _symbolIds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MemberSymbolKey, int> _memberIds = [];
    private readonly HashSet<int> _unsupportedSymbolIds = [];
    private int _nextSymbolId;

    internal void RecordValue(
        SourceText source,
        TextSpan span,
        string displayName,
        ValueSymbol symbol,
        TsType type,
        bool isFunction,
        SemanticQueryFactKind kind,
        CompletionItemKind symbolKind,
        bool isTopLevel,
        bool isCompletionVisible,
        bool includeHoverText = true,
        TypeSymbol? typeDefinitionSymbol = null,
        object? definitionTargetSymbol = null,
        string? hoverTextOverride = null,
        bool suppressHoverText = false,
        bool markUnsupported = false,
        TextSpan? completionScopeSpan = null,
        int completionScopeDepth = 0,
        object? queryIdentity = null)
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

        string? plainText = null;
        if (includeHoverText && !suppressHoverText)
        {
            if (hoverTextOverride is not null)
            {
                plainText = hoverTextOverride;
            }
            else
            {
                var typeDisplay = TypeRelations.FormatTypeForDiagnostic(type);
                if (string.IsNullOrWhiteSpace(typeDisplay))
                {
                    return;
                }

                // Never expose a machine-dependent absolute module id in hover text.
                // Unknown namespace displays remain indexed for navigation but fail closed
                // for hover rather than leaking the host path.
                if (!ContainsAbsoluteModuleDisplay(typeDisplay))
                {
                    plainText = isFunction
                        ? $"function {displayName}: {typeDisplay}"
                        : $"{displayName}: {typeDisplay}";
                }
            }
        }

        var normalizedPath = Path.GetFullPath(path);
        lock (_gate)
        {
            var file = GetOrAddFileLocked(normalizedPath, source);
            var symbolId = queryIdentity is null
                ? GetOrAddValueSymbolIdLocked(symbol)
                : GetOrAddQueryIdentityIdLocked(queryIdentity);
            if (markUnsupported)
            {
                _unsupportedSymbolIds.Add(symbolId);
            }

            var typeDefinitionId = typeDefinitionSymbol is null
                ? (int?)null
                : GetOrAddTypeSymbolIdLocked(typeDefinitionSymbol);
            var definitionTargetId = GetOptionalSymbolIdLocked(definitionTargetSymbol);
            StoreFactLocked(
                file,
                new MutableFact(
                    span,
                    symbolId,
                    displayName,
                    plainText,
                    kind,
                    symbolKind,
                    definitionTargetId,
                    MemberOwnerSymbolId: null,
                    typeDefinitionId,
                    isTopLevel,
                    isCompletionVisible,
                    completionScopeSpan,
                    completionScopeDepth));
        }
    }

    internal void RecordType(
        SourceText source,
        TextSpan span,
        string displayName,
        TypeSymbol symbol,
        SemanticQueryFactKind kind,
        bool isTopLevel,
        bool isCompletionVisible,
        TypeSymbol? typeDefinitionSymbol = null,
        object? definitionTargetSymbol = null,
        bool markUnsupported = false,
        TextSpan? completionScopeSpan = null,
        int completionScopeDepth = 0,
        object? queryIdentity = null)
    {
        if (span.Length <= 0)
        {
            return;
        }

        var path = source.FilePath;
        if (string.IsNullOrEmpty(path) || path.StartsWith("<bundled>/", StringComparison.Ordinal))
        {
            return;
        }

        var normalizedPath = Path.GetFullPath(path);
        lock (_gate)
        {
            var file = GetOrAddFileLocked(normalizedPath, source);
            var symbolId = queryIdentity is null
                ? GetOrAddTypeSymbolIdLocked(symbol)
                : GetOrAddQueryIdentityIdLocked(queryIdentity);
            if (markUnsupported)
            {
                _unsupportedSymbolIds.Add(symbolId);
            }

            var typeDefinitionId = typeDefinitionSymbol is null
                ? (int?)null
                : GetOrAddTypeSymbolIdLocked(typeDefinitionSymbol);
            var definitionTargetId = GetOptionalSymbolIdLocked(definitionTargetSymbol);
            StoreFactLocked(
                file,
                new MutableFact(
                    span,
                    symbolId,
                    displayName,
                    PlainText: null,
                    kind,
                    GetTypeSymbolKind(symbol),
                    definitionTargetId,
                    MemberOwnerSymbolId: null,
                    typeDefinitionId,
                    isTopLevel,
                    isCompletionVisible,
                    completionScopeSpan,
                    completionScopeDepth));
        }
    }

    internal void RecordMember(
        SourceText source,
        TextSpan span,
        string memberName,
        TypeSymbol ownerSymbol,
        TsType type,
        SemanticQueryFactKind kind,
        CompletionItemKind symbolKind,
        bool markUnsupported = false)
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

        string? plainText = null;
        if (kind == SemanticQueryFactKind.Reference)
        {
            var typeDisplay = TypeRelations.FormatTypeForDiagnostic(type);
            if (!string.IsNullOrWhiteSpace(typeDisplay) && !ContainsAbsoluteModuleDisplay(typeDisplay))
            {
                plainText = $"{memberName}: {typeDisplay}";
            }
        }

        var normalizedPath = Path.GetFullPath(path);
        lock (_gate)
        {
            var file = GetOrAddFileLocked(normalizedPath, source);
            var key = new MemberSymbolKey(ownerSymbol, memberName);
            if (!_memberIds.TryGetValue(key, out var symbolId))
            {
                symbolId = ++_nextSymbolId;
                _memberIds.Add(key, symbolId);
            }

            if (markUnsupported)
            {
                _unsupportedSymbolIds.Add(symbolId);
            }

            var ownerId = GetOrAddTypeSymbolIdLocked(ownerSymbol);
            StoreFactLocked(
                file,
                new MutableFact(
                    span,
                    symbolId,
                    memberName,
                    plainText,
                    kind,
                    symbolKind,
                    DefinitionTargetSymbolId: null,
                    MemberOwnerSymbolId: ownerId,
                    TypeDefinitionSymbolId: null,
                    IsTopLevel: false,
                    IsCompletionVisible: false,
                    CompletionScopeSpan: null,
                    CompletionScopeDepth: 0));
        }
    }

    internal void RecordUnsupportedOccurrence(
        SourceText source,
        TextSpan span,
        string displayName,
        CompletionItemKind symbolKind,
        SemanticQueryFactKind kind = SemanticQueryFactKind.Declaration)
    {
        if (span.Length <= 0)
        {
            return;
        }

        var path = source.FilePath;
        if (string.IsNullOrEmpty(path) || path.StartsWith("<bundled>/", StringComparison.Ordinal))
        {
            return;
        }

        var normalizedPath = Path.GetFullPath(path);
        lock (_gate)
        {
            var file = GetOrAddFileLocked(normalizedPath, source);
            var symbolId = ++_nextSymbolId;
            _unsupportedSymbolIds.Add(symbolId);
            StoreFactLocked(
                file,
                new MutableFact(
                    span,
                    symbolId,
                    displayName,
                    PlainText: null,
                    kind,
                    symbolKind,
                    DefinitionTargetSymbolId: null,
                    MemberOwnerSymbolId: null,
                    TypeDefinitionSymbolId: null,
                    IsTopLevel: false,
                    IsCompletionVisible: false,
                    CompletionScopeSpan: null,
                    CompletionScopeDepth: 0));
        }
    }

    internal void MarkMemberUnsupported(TypeSymbol ownerSymbol, string memberName)
    {
        if (string.IsNullOrEmpty(memberName))
        {
            return;
        }

        lock (_gate)
        {
            var key = new MemberSymbolKey(ownerSymbol, memberName);
            if (!_memberIds.TryGetValue(key, out var symbolId))
            {
                symbolId = ++_nextSymbolId;
                _memberIds.Add(key, symbolId);
            }

            _unsupportedSymbolIds.Add(symbolId);
        }
    }

    internal void MarkQuerySymbolUnsupported(object symbol)
    {
        lock (_gate)
        {
            _unsupportedSymbolIds.Add(GetOrAddQueryIdentityIdLocked(symbol));
        }
    }

    internal bool QueryIdentitiesAreEquivalent(object first, object second)
    {
        if (ReferenceEquals(first, second))
        {
            return true;
        }

        lock (_gate)
        {
            return GetOrAddQueryIdentityIdLocked(first) == GetOrAddQueryIdentityIdLocked(second);
        }
    }

    internal void RecordUnsupportedMemberAccess(SourceText source, TextSpan span)
    {
        if (span.Length <= 0)
        {
            return;
        }

        var path = source.FilePath;
        if (string.IsNullOrEmpty(path) || path.StartsWith("<bundled>/", StringComparison.Ordinal))
        {
            return;
        }

        var normalizedPath = Path.GetFullPath(path);
        lock (_gate)
        {
            GetOrAddFileLocked(normalizedPath, source).UnsupportedMemberSpans.Add(span);
        }
    }

    internal void RecordMemberCompletion(
        SourceText source,
        TextSpan completionSpan,
        IReadOnlyList<SemanticQueryMemberCompletionItem> members)
    {
        var path = source.FilePath;
        if (string.IsNullOrEmpty(path) || path.StartsWith("<bundled>/", StringComparison.Ordinal))
        {
            return;
        }

        var copied = members
            .Where(static member => !string.IsNullOrWhiteSpace(member.Label))
            .GroupBy(static member => member.Label, StringComparer.Ordinal)
            .Select(static group => group.First())
            .OrderBy(static member => member.Label, StringComparer.Ordinal)
            .ToArray();
        var normalizedPath = Path.GetFullPath(path);
        lock (_gate)
        {
            GetOrAddFileLocked(normalizedPath, source).MemberCompletions.Add(
                new MutableMemberCompletion(completionSpan, copied));
        }
    }

    internal void RecordSignatureHelp(
        SourceText source,
        TextSpan callSpan,
        int openParenEnd,
        bool isTerminated,
        int activeSignatureIndex,
        IReadOnlyList<SemanticQuerySignature> signatures,
        IReadOnlyList<TextSpan> argumentSpans)
    {
        var path = source.FilePath;
        if (string.IsNullOrEmpty(path) || path.StartsWith("<bundled>/", StringComparison.Ordinal))
        {
            return;
        }

        var copiedSignatures = signatures
            .Where(static signature => !string.IsNullOrWhiteSpace(signature.Label))
            .Select(static signature => new SemanticQuerySignature(
                signature.Label,
                signature.Parameters.ToArray()))
            .ToArray();
        var normalizedPath = Path.GetFullPath(path);
        lock (_gate)
        {
            GetOrAddFileLocked(normalizedPath, source).SignatureHelpContexts.Add(
                new SemanticQuerySignatureHelpContext(
                    callSpan,
                    openParenEnd,
                    isTerminated,
                    activeSignatureIndex,
                    copiedSignatures,
                    argumentSpans.ToArray()));
        }
    }

    internal void RecordCompletionParameterScope(
        SourceText source,
        TextSpan scopeSpan,
        IReadOnlyList<TextSpan> parameterSpans)
    {
        var path = source.FilePath;
        if (string.IsNullOrEmpty(path) || path.StartsWith("<bundled>/", StringComparison.Ordinal))
        {
            return;
        }

        var normalizedPath = Path.GetFullPath(path);
        lock (_gate)
        {
            GetOrAddFileLocked(normalizedPath, source).ParameterScopes.Add(
                new SemanticQueryParameterScope(scopeSpan, parameterSpans.ToArray()));
        }
    }

    internal void RecordSourceFile(
        string filePath,
        SourceFileSyntax syntax,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(filePath) || filePath.StartsWith('<'))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var symbols = DocumentSymbolExtractor.Extract(syntax, cancellationToken);
        lock (_gate)
        {
            _documentSymbols[filePath] = symbols;
        }
    }

    internal SemanticQueryIndex BuildIndex(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var files = new Dictionary<string, SemanticQueryFile>(PathComparer);
            foreach (var pair in _files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var facts = pair.Value.Facts.Values
                    .OrderBy(static fact => fact.Span.Start)
                    .ThenBy(static fact => fact.Span.Length)
                    .Select(static fact => new SemanticQueryFact(
                        fact.Span,
                        fact.SymbolId,
                        fact.Name,
                        fact.PlainText,
                        fact.Kind,
                        fact.SymbolKind,
                        fact.DefinitionTargetSymbolId,
                        fact.MemberOwnerSymbolId,
                        fact.TypeDefinitionSymbolId,
                        fact.IsTopLevel,
                        fact.IsCompletionVisible,
                        fact.CompletionScopeSpan,
                        fact.CompletionScopeDepth))
                    .ToArray();
                var unsupportedSpans = pair.Value.UnsupportedMemberSpans
                    .OrderBy(static span => span.Start)
                    .ThenBy(static span => span.Length)
                    .ToArray();
                var memberCompletions = pair.Value.MemberCompletions
                    .OrderBy(static completion => completion.CompletionSpan.Start)
                    .ThenBy(static completion => completion.CompletionSpan.Length)
                    .Select(static completion => new SemanticQueryMemberCompletion(
                        completion.CompletionSpan,
                        completion.Members))
                    .ToArray();
                var signatureHelpContexts = pair.Value.SignatureHelpContexts
                    .OrderBy(static context => context.OpenParenEnd)
                    .ThenBy(static context => context.CallSpan.Start)
                    .ToArray();
                var parameterScopes = pair.Value.ParameterScopes.ToArray();
                files.Add(
                    pair.Key,
                    new SemanticQueryFile(
                        pair.Key,
                        pair.Value.Source,
                        facts,
                        unsupportedSpans,
                        memberCompletions,
                        signatureHelpContexts,
                        parameterScopes));
            }

            cancellationToken.ThrowIfCancellationRequested();
            var documentSymbols = new Dictionary<string, DocumentSymbolItem[]>(
                _documentSymbols,
                PathComparer);
            var index = new SemanticQueryIndex(
                files,
                new HashSet<int>(_unsupportedSymbolIds),
                documentSymbols);
            // The ordinal map and symbol objects are compilation-scoped scratch state. The
            // immutable index retains only ordinals, spans, SourceText, outlines, and copied strings.
            _symbolIds.Clear();
            _memberIds.Clear();
            _unsupportedSymbolIds.Clear();
            _files.Clear();
            _documentSymbols.Clear();
            _nextSymbolId = 0;
            return index;
        }
    }

    private MutableFileFacts GetOrAddFileLocked(string normalizedPath, SourceText source)
    {
        if (!_files.TryGetValue(normalizedPath, out var file))
        {
            file = new MutableFileFacts(source);
            _files.Add(normalizedPath, file);
        }

        return file;
    }

    private void StoreFactLocked(MutableFileFacts file, MutableFact fact)
    {
        if (file.Facts.TryGetValue(fact.Span, out var existing) &&
            existing.PlainText is not null &&
            fact.PlainText is null)
        {
            fact = fact with { PlainText = existing.PlainText };
        }

        file.Facts[fact.Span] = fact;
    }

    private int GetOrAddValueSymbolIdLocked(ValueSymbol symbol)
    {
        if (_symbolIds.TryGetValue(symbol, out var existingId))
        {
            return existingId;
        }

        var declarationType = symbol.DeclarationTypeSymbol;
        if (declarationType is not null && _symbolIds.TryGetValue(declarationType, out existingId))
        {
            _symbolIds.Add(symbol, existingId);
            return existingId;
        }

        var symbolId = ++_nextSymbolId;
        _symbolIds.Add(symbol, symbolId);
        if (declarationType is not null && !_symbolIds.ContainsKey(declarationType))
        {
            _symbolIds.Add(declarationType, symbolId);
        }

        return symbolId;
    }

    private int GetOrAddTypeSymbolIdLocked(TypeSymbol symbol)
    {
        if (_symbolIds.TryGetValue(symbol, out var existingId))
        {
            return existingId;
        }

        var symbolId = ++_nextSymbolId;
        _symbolIds.Add(symbol, symbolId);
        return symbolId;
    }

    private int GetOrAddQueryIdentityIdLocked(object identity) => identity switch
    {
        ValueSymbol valueSymbol => GetOrAddValueSymbolIdLocked(valueSymbol),
        TypeSymbol typeSymbol => GetOrAddTypeSymbolIdLocked(typeSymbol),
        _ => GetOrAddOpaqueQueryIdentityIdLocked(identity),
    };

    private int GetOrAddOpaqueQueryIdentityIdLocked(object identity)
    {
        if (_symbolIds.TryGetValue(identity, out var existingId))
        {
            return existingId;
        }

        var symbolId = ++_nextSymbolId;
        _symbolIds.Add(identity, symbolId);
        return symbolId;
    }

    private int? GetOptionalSymbolIdLocked(object? symbol) => symbol switch
    {
        null => null,
        ValueSymbol valueSymbol => GetOrAddValueSymbolIdLocked(valueSymbol),
        TypeSymbol typeSymbol => GetOrAddTypeSymbolIdLocked(typeSymbol),
        _ => throw new ArgumentException("Query target must be a compiler symbol.", nameof(symbol)),
    };

    internal static CompletionItemKind GetValueSymbolKind(ValueSymbol symbol, bool isFunction)
    {
        if (isFunction || symbol.IsFunction || symbol.FunctionDeclarations.Count > 0)
        {
            return CompletionItemKind.Function;
        }

        if (symbol.ClassDeclaration is not null || symbol.DeclarationTypeSymbol is ClassSymbol)
        {
            return CompletionItemKind.Class;
        }

        if (symbol.EnumDeclarations.Count > 0 || symbol.DeclarationTypeSymbol is EnumSymbol)
        {
            return CompletionItemKind.Enum;
        }

        if (symbol is NamespaceValueSymbol || symbol.HasMergedNamespaces)
        {
            return CompletionItemKind.Namespace;
        }

        return symbol.IsConst ? CompletionItemKind.Constant : CompletionItemKind.Variable;
    }

    internal static CompletionItemKind GetTypeSymbolKind(TypeSymbol symbol) => symbol switch
    {
        InterfaceSymbol => CompletionItemKind.Interface,
        ClassSymbol => CompletionItemKind.Class,
        TypeAliasSymbol => CompletionItemKind.TypeAlias,
        EnumSymbol => CompletionItemKind.Enum,
        _ => CompletionItemKind.TypeParameter,
    };

    internal static bool ContainsAbsoluteModuleDisplay(string display)
    {
        const string prefix = "typeof import(\"";
        var searchStart = 0;
        while (searchStart < display.Length)
        {
            var start = display.IndexOf(prefix, searchStart, StringComparison.Ordinal);
            if (start < 0)
            {
                return false;
            }

            var moduleIdStart = start + prefix.Length;
            var end = display.IndexOf('"', moduleIdStart);
            if (end < 0)
            {
                return true;
            }

            var moduleId = display[moduleIdStart..end];
            if (moduleId.Length > 0 &&
                (Path.IsPathRooted(moduleId) ||
                 moduleId[0] == '/' ||
                 moduleId[0] == '\\' ||
                 (moduleId.Length >= 2 && moduleId[1] == ':' && char.IsLetter(moduleId[0]))))
            {
                return true;
            }

            searchStart = end + 1;
        }

        return false;
    }

    private sealed class MutableFileFacts(SourceText source)
    {
        public SourceText Source { get; } = source;

        public Dictionary<TextSpan, MutableFact> Facts { get; } = [];

        public HashSet<TextSpan> UnsupportedMemberSpans { get; } = [];

        public List<MutableMemberCompletion> MemberCompletions { get; } = [];

        public List<SemanticQuerySignatureHelpContext> SignatureHelpContexts { get; } = [];

        public List<SemanticQueryParameterScope> ParameterScopes { get; } = [];
    }

    private sealed record MutableMemberCompletion(
        TextSpan CompletionSpan,
        SemanticQueryMemberCompletionItem[] Members);

    private sealed record MutableFact(
        TextSpan Span,
        int SymbolId,
        string Name,
        string? PlainText,
        SemanticQueryFactKind Kind,
        CompletionItemKind SymbolKind,
        int? DefinitionTargetSymbolId,
        int? MemberOwnerSymbolId,
        int? TypeDefinitionSymbolId,
        bool IsTopLevel,
        bool IsCompletionVisible,
        TextSpan? CompletionScopeSpan,
        int CompletionScopeDepth);

    private readonly record struct MemberSymbolKey(TypeSymbol Owner, string Name);
}

internal sealed class SemanticQueryIndex
{
    private const int CancellationCheckStride = 256;
    private static readonly HashSet<string> ReservedKeywords = new(StringComparer.Ordinal)
    {
        "await", "break", "case", "catch", "class", "const", "continue", "debugger",
        "default", "delete", "do", "else", "enum", "export", "extends", "false",
        "finally", "for", "function", "if", "implements", "import", "in", "instanceof",
        "interface", "let", "new", "null", "package", "private", "protected", "public",
        "return", "static", "super", "switch", "this", "throw", "true", "try", "typeof",
        "var", "void", "while", "with", "yield",
    };

    private readonly IReadOnlyDictionary<string, SemanticQueryFile> _files;
    private readonly IReadOnlyDictionary<string, DocumentSymbolItem[]> _documentSymbols;
    private readonly IReadOnlyDictionary<int, IndexedFact[]> _symbolFacts;
    private readonly HashSet<int> _unsupportedSymbolIds;
    private readonly int _factCount;
    private readonly int _symbolCount;

    internal SemanticQueryIndex(
        Dictionary<string, SemanticQueryFile> files,
        IReadOnlySet<int>? unsupportedSymbolIds = null,
        IReadOnlyDictionary<string, DocumentSymbolItem[]>? documentSymbols = null)
    {
        _files = files;
        _documentSymbols = documentSymbols ?? new Dictionary<string, DocumentSymbolItem[]>();
        _unsupportedSymbolIds = unsupportedSymbolIds is null
            ? []
            : new HashSet<int>(unsupportedSymbolIds);
        var allFacts = new List<IndexedFact>();
        foreach (var pair in files)
        {
            foreach (var fact in pair.Value.Facts)
            {
                allFacts.Add(new IndexedFact(pair.Value, fact));
            }
        }

        _factCount = allFacts.Count;
        var grouped = new Dictionary<int, List<IndexedFact>>();
        foreach (var indexed in allFacts)
        {
            if (!grouped.TryGetValue(indexed.Fact.SymbolId, out var list))
            {
                list = [];
                grouped.Add(indexed.Fact.SymbolId, list);
            }

            list.Add(indexed);
        }

        _symbolCount = grouped.Count;
        _symbolFacts = grouped.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value
                .OrderBy(static item => item.File.FilePath, StringComparer.Ordinal)
                .ThenBy(static item => item.Fact.Span.Start)
                .ThenBy(static item => item.Fact.Span.Length)
                .ToArray());

    }

    internal int FactCount => _factCount;

    internal int SymbolCount => _symbolCount;

    internal int HoverFactCount => _symbolFacts.Values
        .SelectMany(static facts => facts)
        .Count(static item => item.Fact.PlainText is not null);

    internal DocumentSymbolResult QueryDocumentSymbols(
        DocumentSymbolRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedPath;
        try
        {
            normalizedPath = Path.GetFullPath(request.FilePath);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new DocumentSymbolResult([]);
        }

        if (!_documentSymbols.TryGetValue(normalizedPath, out var symbols))
        {
            return new DocumentSymbolResult([]);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new DocumentSymbolResult(symbols);
    }

    internal HoverResult? QueryHover(HoverRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryLocate(request.FilePath, request.Line, request.Character, out var located) ||
            located.Fact.PlainText is null)
        {
            return null;
        }

        var range = ToHoverRange(located.File.Source, located.Fact.Span);
        return new HoverResult(range, located.Fact.PlainText);
    }

    internal DefinitionResult QueryDefinition(
        DefinitionRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryLocate(request.FilePath, request.Line, request.Character, out var located, out var gap))
        {
            return new DefinitionResult([], [gap!]);
        }

        var declarations = GetDeclarations(
            located.Fact.DefinitionTargetSymbolId ?? located.Fact.SymbolId,
            cancellationToken);
        if (declarations.Count == 0)
        {
            return new DefinitionResult(
                [],
                [new QueryGap(QueryGapKind.DeclarationUnavailable, "The indexed symbol has no project-local declaration.")]);
        }

        return new DefinitionResult(declarations, []);
    }

    internal TypeDefinitionResult QueryTypeDefinition(
        TypeDefinitionRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryLocate(request.FilePath, request.Line, request.Character, out var located, out var gap))
        {
            return new TypeDefinitionResult([], [gap!]);
        }

        if (located.Fact.TypeDefinitionSymbolId is not { } typeSymbolId)
        {
            return new TypeDefinitionResult(
                [],
                [new QueryGap(QueryGapKind.TypeDefinitionUnavailable, "The indexed symbol has no recorded type definition target.")]);
        }

        var declarations = GetDeclarations(typeSymbolId, cancellationToken);
        if (declarations.Count == 0)
        {
            return new TypeDefinitionResult(
                [],
                [new QueryGap(QueryGapKind.TypeDefinitionUnavailable, "The recorded type definition has no project-local declaration.")]);
        }

        return new TypeDefinitionResult(declarations, []);
    }

    internal ReferencesResult QueryReferences(
        ReferencesRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryLocate(request.FilePath, request.Line, request.Character, out var located, out var gap))
        {
            return new ReferencesResult([], [gap!]);
        }

        if (_unsupportedSymbolIds.Contains(located.Fact.SymbolId))
        {
            return new ReferencesResult(
                [],
                [new QueryGap(QueryGapKind.UnsupportedConstruct, "References are disabled for a symbol whose complete alias or member graph is not indexed.")]);
        }

        var facts = GetFacts(located.Fact.SymbolId, cancellationToken);
        var locations = new List<QueryLocation>(facts.Length);
        var seen = new HashSet<(string FilePath, QueryRange Range)>();
        for (var index = 0; index < facts.Length; index++)
        {
            ThrowIfCancellationRequestedPeriodically(index, cancellationToken);
            var item = facts[index];
            if (!request.IncludeDeclaration && item.Fact.Kind == SemanticQueryFactKind.Declaration)
            {
                continue;
            }

            var location = ToLocation(item);
            if (seen.Add((location.FilePath, location.Range)))
            {
                locations.Add(location);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new ReferencesResult(locations.ToArray(), []);
    }

    internal RenameResult QueryRename(
        RenameRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryLocate(request.FilePath, request.Line, request.Character, out var located, out var gap))
        {
            return new RenameResult([], [gap!]);
        }

        if (_unsupportedSymbolIds.Contains(located.Fact.SymbolId))
        {
            return new RenameResult(
                [],
                [new QueryGap(QueryGapKind.UnsupportedConstruct, "Rename is disabled for a symbol whose complete alias or member graph is not indexed.")]);
        }

        if (!IsValidIdentifier(request.NewName))
        {
            return new RenameResult(
                [],
                [new QueryGap(QueryGapKind.InvalidNewName, "Rename requires one valid TypeScript identifier.")]);
        }

        var facts = GetFacts(located.Fact.SymbolId, cancellationToken);
        var hasRenameRoot = false;
        for (var index = 0; index < facts.Length; index++)
        {
            ThrowIfCancellationRequestedPeriodically(index, cancellationToken);
            if (facts[index].Fact.Kind is SemanticQueryFactKind.Declaration or SemanticQueryFactKind.ImportOccurrence)
            {
                hasRenameRoot = true;
            }
        }

        if (!hasRenameRoot)
        {
            return new RenameResult(
                [],
                [new QueryGap(QueryGapKind.DeclarationUnavailable, "Rename requires a project-local declaration for the indexed symbol.")]);
        }

        var edits = new List<RenameEdit>(facts.Length);
        var seen = new HashSet<(string FilePath, QueryRange Range)>();
        for (var index = 0; index < facts.Length; index++)
        {
            ThrowIfCancellationRequestedPeriodically(index, cancellationToken);
            var item = facts[index];
            var edit = new RenameEdit(
                item.File.FilePath,
                ToQueryRange(item.File.Source, item.Fact.Span),
                request.NewName);
            if (seen.Add((edit.FilePath, edit.Range)))
            {
                edits.Add(edit);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new RenameResult(edits.ToArray(), []);
    }

    internal CompletionResult QueryCompletion(
        CompletionRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryResolveFileAndOffset(request.FilePath, request.Line, request.Character, out var file, out var byteOffset, out var gap))
        {
            return new CompletionResult([], [gap!]);
        }

        var lineStart = file.Source.GetLineStart(request.Line);
        var nextLineStart = request.Line + 1 < file.Source.LineCount
            ? file.Source.GetLineStart(request.Line + 1)
            : file.Source.Length;
        var lineEnd = TrimLineBreak(file.Source, lineStart, nextLineStart);
        var lineStartUtf16 = file.Source.Utf8OffsetToUtf16Offset(lineStart);
        var lineEndUtf16 = file.Source.Utf8OffsetToUtf16Offset(lineEnd);
        var lineText = file.Source.ToString(lineStart, lineEnd - lineStart);
        var cursorUtf16 = request.Character;
        if (cursorUtf16 < 0 || cursorUtf16 > lineEndUtf16 - lineStartUtf16)
        {
            return new CompletionResult([], [new QueryGap(QueryGapKind.InvalidPosition, "Completion position is outside the source line.")]);
        }

        if (SemanticQueryLexicalContext.IsCompletionBlocked(file.Source, byteOffset, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new CompletionResult(
                [],
                [new QueryGap(QueryGapKind.UnsupportedConstruct, "Completion is unavailable inside comments, string/template literals, or regular expressions.")]);
        }

        var parameterConstraint = file.FindCompletionParameterConstraint(byteOffset);

        var wordStart = cursorUtf16;
        while (wordStart > 0 && IsIdentifierPart(lineText[wordStart - 1]))
        {
            wordStart--;
        }

        var wordEnd = cursorUtf16;
        while (wordEnd < lineText.Length && IsIdentifierPart(lineText[wordEnd]))
        {
            wordEnd++;
        }

        var prefix = lineText.Substring(wordStart, cursorUtf16 - wordStart);
        var replacementRange = new QueryRange(
            request.Line,
            wordStart,
            request.Line,
            wordEnd);

        var unsupportedGap = new QueryGap(
            QueryGapKind.LocalScopeUnsupported,
            "Completion covers indexed value/type declarations, lexical scopes, and materialized object members only; JSDoc, JSX, auto-import, and unmaterialized member catalogs are not synthesized.");
        if (file.FindMemberCompletion(byteOffset) is { } memberCompletion)
        {
            var memberItems = new List<CompletionItem>(memberCompletion.Members.Count);
            var seenMemberLabels = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < memberCompletion.Members.Count; index++)
            {
                ThrowIfCancellationRequestedPeriodically(index, cancellationToken);
                var member = memberCompletion.Members[index];
                if (string.IsNullOrWhiteSpace(member.Label) ||
                    !member.Label.StartsWith(prefix, StringComparison.Ordinal) ||
                    !seenMemberLabels.Add(member.Label))
                {
                    continue;
                }

                memberItems.Add(new CompletionItem(
                    member.Label,
                    replacementRange,
                    member.Label,
                    member.Kind,
                    member.Detail));
            }

            cancellationToken.ThrowIfCancellationRequested();
            return new CompletionResult(memberItems.ToArray(), [unsupportedGap]);
        }

        var selected = new Dictionary<string, CompletionCandidate>(StringComparer.Ordinal);
        for (var index = 0; index < file.Facts.Length; index++)
        {
            ThrowIfCancellationRequestedPeriodically(index, cancellationToken);
            var fact = file.Facts[index];
            if (!fact.IsCompletionVisible ||
                fact.Kind is not (SemanticQueryFactKind.Declaration or SemanticQueryFactKind.ImportOccurrence) ||
                string.IsNullOrWhiteSpace(fact.Name) ||
                !fact.Name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            if (parameterConstraint is { } constraint &&
                fact.SymbolKind == CompletionItemKind.Parameter &&
                fact.CompletionScopeSpan is { } factScope &&
                factScope == constraint.ScopeSpan &&
                fact.Span.Start >= constraint.ParameterStart)
            {
                continue;
            }

            var depth = 0;
            var scopeLength = int.MaxValue;
            if (!fact.IsTopLevel)
            {
                if (fact.CompletionScopeSpan is not { } scope ||
                    byteOffset < scope.Start ||
                    byteOffset >= scope.End)
                {
                    continue;
                }

                depth = fact.CompletionScopeDepth;
                scopeLength = scope.Length;
            }

            if (selected.TryGetValue(fact.Name, out var existing) &&
                (existing.Depth > depth ||
                 existing.Depth == depth && existing.ScopeLength < scopeLength))
            {
                continue;
            }

            selected[fact.Name] = new CompletionCandidate(
                new CompletionItem(
                    fact.Name,
                    replacementRange,
                    fact.Name,
                    fact.SymbolKind,
                    fact.PlainText),
                fact.SymbolId,
                depth,
                scopeLength);
        }

        var ordered = selected.Values.ToArray();
        Array.Sort(ordered, static (left, right) =>
        {
            var comparison = string.CompareOrdinal(left.Item.Label, right.Item.Label);
            return comparison != 0 ? comparison : left.SymbolId.CompareTo(right.SymbolId);
        });
        cancellationToken.ThrowIfCancellationRequested();
        var items = ordered.Select(static entry => entry.Item).ToArray();
        return new CompletionResult(items, [unsupportedGap]);
    }

    internal SignatureHelpResult QuerySignatureHelp(
        SignatureHelpRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryResolveFileAndOffset(
                request.FilePath,
                request.Line,
                request.Character,
                out var file,
                out var byteOffset,
                out var gap))
        {
            return new SignatureHelpResult([], -1, -1, [gap!]);
        }

        if (request.RestrictToSyntacticOwners &&
            SemanticQueryLexicalContext.IsCompletionBlocked(file.Source, byteOffset, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new SignatureHelpResult(
                [],
                -1,
                -1,
                [new QueryGap(QueryGapKind.UnsupportedConstruct, "Signature help is unavailable inside comments or string/template literals for character-triggered requests.")]);
        }

        var context = file.FindSignatureHelpContext(file.Source.Bytes, byteOffset);
        if (context is null)
        {
            return new SignatureHelpResult(
                [],
                -1,
                -1,
                [new QueryGap(QueryGapKind.NoSymbol, "No indexed call expression occurs at the requested UTF-16 position.")]);
        }

        if (request.RestrictToSyntacticOwners &&
            !IsSignatureHelpSyntacticOwner(file.Source, context, byteOffset, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new SignatureHelpResult(
                [],
                -1,
                -1,
                [new QueryGap(QueryGapKind.UnsupportedConstruct, "Character-triggered signature help requires a preceding call-owned (, comma, or type-argument opener.")]);
        }

        if (context.Signatures.Length == 0)
        {
            return new SignatureHelpResult(
                [],
                -1,
                -1,
                [new QueryGap(QueryGapKind.UnsupportedConstruct, "The callee has no resolved callable signatures in this analysis.")]);
        }

        var activeParameter = ComputeActiveParameter(context.ArgumentSpans, byteOffset);
        var activeSignature = Math.Clamp(context.ActiveSignatureIndex, 0, context.Signatures.Length - 1);
        var signatures = new SignatureInformation[context.Signatures.Length];
        var resultActiveParameter = -1;
        for (var index = 0; index < context.Signatures.Length; index++)
        {
            ThrowIfCancellationRequestedPeriodically(index, cancellationToken);
            var signature = context.Signatures[index];
            var parameters = new SignatureParameterInformation[signature.Parameters.Length];
            for (var parameterIndex = 0; parameterIndex < signature.Parameters.Length; parameterIndex++)
            {
                parameters[parameterIndex] = new SignatureParameterInformation(signature.Parameters[parameterIndex]);
            }

            int? activeForSignature = signature.Parameters.Length == 0
                ? null
                : Math.Min(activeParameter, signature.Parameters.Length - 1);
            if (index == activeSignature)
            {
                resultActiveParameter = activeForSignature ?? -1;
            }

            signatures[index] = new SignatureInformation(
                signature.Label,
                Documentation: null,
                parameters,
                activeForSignature);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new SignatureHelpResult(signatures, activeSignature, resultActiveParameter, []);
    }

    private static int ComputeActiveParameter(IReadOnlyList<TextSpan> argumentSpans, int byteOffset)
    {
        for (var index = 0; index < argumentSpans.Count; index++)
        {
            var span = argumentSpans[index];
            if (byteOffset >= span.Start && byteOffset <= span.End)
            {
                return index;
            }
        }

        var completed = 0;
        foreach (var span in argumentSpans)
        {
            if (span.End < byteOffset)
            {
                completed++;
            }
        }

        return completed;
    }

    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    // internal/ls/signaturehelp.go isSyntacticOwner. Character-triggered requests are
    // accepted only when the preceding token is directly owned by the selected call
    // argument list (its opening paren or a direct separator comma).
    private static bool IsSignatureHelpSyntacticOwner(
        SourceText source,
        SemanticQuerySignatureHelpContext context,
        int byteOffset,
        CancellationToken cancellationToken)
    {
        var previousToken = GetPreviousSignificantToken(source, byteOffset, cancellationToken);
        if (previousToken is not { } token)
        {
            return false;
        }

        if (token.Kind == SyntaxKind.OpenParenToken)
        {
            return token.Start == context.OpenParenEnd - 1;
        }

        if (token.Kind != SyntaxKind.CommaToken ||
            token.Start < context.OpenParenEnd ||
            token.Start >= context.CallSpan.End)
        {
            return false;
        }

        foreach (var argumentSpan in context.ArgumentSpans)
        {
            if (token.Start >= argumentSpan.Start && token.End <= argumentSpan.End)
            {
                return false;
            }
        }

        return true;
    }

    private static Token? GetPreviousSignificantToken(
        SourceText source,
        int byteOffset,
        CancellationToken cancellationToken)
    {
        var scanner = new Scanner(source, new DiagnosticBag());
        Token? previous = null;
        var tokenCount = 0;
        while (true)
        {
            if ((++tokenCount & 255) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            scanner.NextToken();
            var token = scanner.Token;
            if (token.Kind == SyntaxKind.EndOfFileToken || token.Start >= byteOffset)
            {
                return previous;
            }

            if (token.End <= byteOffset)
            {
                previous = token;
                continue;
            }

            return token;
        }
    }

    private IReadOnlyList<QueryLocation> GetDeclarations(
        int symbolId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_symbolFacts.TryGetValue(symbolId, out var facts))
        {
            return [];
        }

        var locations = new List<QueryLocation>();
        var seen = new HashSet<(string FilePath, QueryRange Range)>();
        for (var index = 0; index < facts.Length; index++)
        {
            ThrowIfCancellationRequestedPeriodically(index, cancellationToken);
            if (facts[index].Fact.Kind != SemanticQueryFactKind.Declaration)
            {
                continue;
            }

            var location = ToLocation(facts[index]);
            if (seen.Add((location.FilePath, location.Range)))
            {
                locations.Add(location);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return locations.ToArray();
    }

    private IndexedFact[] GetFacts(int symbolId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _symbolFacts.TryGetValue(symbolId, out var facts) ? facts : [];
    }

    private static void ThrowIfCancellationRequestedPeriodically(
        int index,
        CancellationToken cancellationToken)
    {
        if ((index & (CancellationCheckStride - 1)) == 0)
        {
            SemanticQueryCancellationObserver.Observe(index);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private bool TryLocate(
        string filePath,
        int line,
        int character,
        out IndexedFact located)
    {
        return TryLocate(filePath, line, character, out located, out _);
    }

    private bool TryLocate(
        string filePath,
        int line,
        int character,
        out IndexedFact located,
        out QueryGap? gap)
    {
        located = default;
        if (!TryResolveFileAndOffset(filePath, line, character, out var file, out var byteOffset, out gap))
        {
            return false;
        }

        if (file.ContainsUnsupportedMemberSpan(byteOffset))
        {
            gap = new QueryGap(
                QueryGapKind.UnsupportedConstruct,
                "Module namespace member access is not indexed by this analysis.");
            return false;
        }

        var fact = file.FindContaining(byteOffset);
        if (fact is null)
        {
            gap = new QueryGap(QueryGapKind.NoSymbol, "No indexed identifier occurs at the requested UTF-16 position.");
            return false;
        }

        located = new IndexedFact(file, fact);
        gap = null;
        return true;
    }

    private bool TryResolveFileAndOffset(
        string filePath,
        int line,
        int character,
        out SemanticQueryFile file,
        out int byteOffset,
        out QueryGap? gap)
    {
        file = null!;
        byteOffset = -1;
        gap = null;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            gap = new QueryGap(QueryGapKind.InvalidPosition, "A source file path is required.");
            return false;
        }

        string normalizedPath;
        try
        {
            normalizedPath = Path.GetFullPath(filePath);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            gap = new QueryGap(QueryGapKind.InvalidPosition, "The source file path is invalid.");
            return false;
        }

        if (!_files.TryGetValue(normalizedPath, out file!))
        {
            gap = new QueryGap(QueryGapKind.NoSymbol, "The source file is not part of this analysis generation.");
            return false;
        }

        var resolvedOffset = TryGetByteOffset(file.Source, line, character);
        if (resolvedOffset is null)
        {
            gap = new QueryGap(QueryGapKind.InvalidPosition, "The UTF-16 position is outside the indexed source or splits a scalar.");
            return false;
        }

        byteOffset = resolvedOffset.Value;
        return true;
    }

    private static QueryLocation ToLocation(IndexedFact located) =>
        new(located.File.FilePath, ToQueryRange(located.File.Source, located.Fact.Span));

    private static QueryRange ToQueryRange(SourceText source, TextSpan span)
    {
        var start = source.GetLinePosition(span.Start);
        var end = source.GetLinePosition(span.End);
        return new QueryRange(start.Line, start.Character, end.Line, end.Character);
    }

    private static HoverRange ToHoverRange(SourceText source, TextSpan span)
    {
        var range = ToQueryRange(source, span);
        return new HoverRange(range.StartLine, range.StartCharacter, range.EndLine, range.EndCharacter);
    }

    private static bool IsValidIdentifier(string? name)
    {
        if (string.IsNullOrEmpty(name) || !IsIdentifierStart(name[0]))
        {
            return false;
        }

        if (ReservedKeywords.Contains(name))
        {
            return false;
        }

        for (var index = 1; index < name.Length; index++)
        {
            if (!IsIdentifierPart(name[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsIdentifierStart(char value) =>
        value == '_' || value == '$' || char.IsLetter(value);

    private static bool IsIdentifierPart(char value) =>
        IsIdentifierStart(value) || char.IsDigit(value);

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

    private readonly record struct CompletionCandidate(
        CompletionItem Item,
        int SymbolId,
        int Depth,
        int ScopeLength);

    private readonly record struct IndexedFact(SemanticQueryFile File, SemanticQueryFact Fact);
}

/// <summary>
/// Test-only execution-context observer for the periodic cancellation checks in long query scans.
/// With no active scope this is a no-op; it allows tests to hold a deterministic barrier immediately
/// before the product cancellation check.
/// </summary>
internal static class SemanticQueryCancellationObserver
{
    private static readonly AsyncLocal<Action<int>?> CurrentObserver = new();

    internal static Scope Use(Action<int>? observer)
    {
        var previous = CurrentObserver.Value;
        CurrentObserver.Value = observer;
        return new Scope(previous);
    }

    internal static void Observe(int index) => CurrentObserver.Value?.Invoke(index);

    internal readonly struct Scope : IDisposable
    {
        private readonly Action<int>? _previous;

        internal Scope(Action<int>? previous) => _previous = previous;

        public void Dispose() => CurrentObserver.Value = _previous;
    }
}

internal sealed class SemanticQueryFile(
    string filePath,
    SourceText source,
    SemanticQueryFact[] facts,
    TextSpan[] unsupportedMemberSpans,
    SemanticQueryMemberCompletion[] memberCompletions,
    SemanticQuerySignatureHelpContext[] signatureHelpContexts,
    SemanticQueryParameterScope[] parameterScopes)
{
    public string FilePath { get; } = filePath;

    public SourceText Source { get; } = source;

    public SemanticQueryFact[] Facts { get; } = facts;

    public bool ContainsUnsupportedMemberSpan(int byteOffset)
    {
        var low = 0;
        var high = unsupportedMemberSpans.Length;
        while (low < high)
        {
            var middle = low + ((high - low) >> 1);
            if (unsupportedMemberSpans[middle].Start <= byteOffset)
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
            return false;
        }

        var candidate = unsupportedMemberSpans[low - 1];
        return candidate.Start <= byteOffset && byteOffset < candidate.End;
    }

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

    public SemanticQueryMemberCompletion? FindMemberCompletion(int byteOffset)
    {
        var low = 0;
        var high = memberCompletions.Length;
        while (low < high)
        {
            var middle = low + ((high - low) >> 1);
            if (memberCompletions[middle].CompletionSpan.Start <= byteOffset)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        for (var index = low - 1; index >= 0; index--)
        {
            var completion = memberCompletions[index];
            if (byteOffset <= completion.CompletionSpan.End)
            {
                return completion;
            }
        }

        return null;
    }

    public SemanticQuerySignatureHelpContext? FindSignatureHelpContext(
        ReadOnlySpan<byte> sourceBytes,
        int byteOffset)
    {
        var low = 0;
        var high = signatureHelpContexts.Length;
        while (low < high)
        {
            var middle = low + ((high - low) >> 1);
            if (signatureHelpContexts[middle].OpenParenEnd <= byteOffset)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        for (var index = low - 1; index >= 0; index--)
        {
            var context = signatureHelpContexts[index];
            if (byteOffset < context.OpenParenEnd)
            {
                continue;
            }

            // Provenance: pinned typescript-go internal/ls/signaturehelp.go
            // getContainingArgumentInfo. A completed call owns positions strictly before its
            // closing parenthesis; at the position immediately after ')' the search climbs to
            // the enclosing call (or yields no result at top level). Unfinished calls still own
            // their EOF / trailing-trivia cursor position.
            if (context.IsTerminated)
            {
                if (byteOffset < context.CallSpan.End)
                {
                    return context;
                }

                continue;
            }

            if (byteOffset <= context.CallSpan.End ||
                IsSignatureHelpTrailingPadding(sourceBytes, context.CallSpan.End, byteOffset))
            {
                return context;
            }
        }

        return null;
    }

    public SemanticQueryParameterConstraint? FindCompletionParameterConstraint(int byteOffset)
    {
        SemanticQueryParameterConstraint? best = null;
        var bestLength = int.MaxValue;
        foreach (var scope in parameterScopes)
        {
            foreach (var parameterSpan in scope.ParameterSpans)
            {
                if (byteOffset >= parameterSpan.Start &&
                    byteOffset <= parameterSpan.End &&
                    parameterSpan.Length < bestLength)
                {
                    best = new SemanticQueryParameterConstraint(scope.ScopeSpan, parameterSpan.Start);
                    bestLength = parameterSpan.Length;
                }
            }
        }

        return best;
    }

    private static bool IsSignatureHelpTrailingPadding(
        ReadOnlySpan<byte> sourceBytes,
        int start,
        int end)
    {
        if (start < 0 || end > sourceBytes.Length || end < start)
        {
            return false;
        }

        for (var index = start; index < end; index++)
        {
            if (sourceBytes[index] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)','))
            {
                return false;
            }
        }

        return true;
    }
}

internal sealed record SemanticQueryFact(
    TextSpan Span,
    int SymbolId,
    string Name,
    string? PlainText,
    SemanticQueryFactKind Kind,
    CompletionItemKind SymbolKind,
    int? DefinitionTargetSymbolId,
    int? MemberOwnerSymbolId,
    int? TypeDefinitionSymbolId,
    bool IsTopLevel,
    bool IsCompletionVisible,
    TextSpan? CompletionScopeSpan,
    int CompletionScopeDepth);

internal sealed record SemanticQueryMemberCompletion(
    TextSpan CompletionSpan,
    IReadOnlyList<SemanticQueryMemberCompletionItem> Members);

internal sealed record SemanticQueryMemberCompletionItem(
    string Label,
    CompletionItemKind Kind,
    string? Detail);

internal sealed record SemanticQuerySignatureHelpContext(
    TextSpan CallSpan,
    int OpenParenEnd,
    bool IsTerminated,
    int ActiveSignatureIndex,
    SemanticQuerySignature[] Signatures,
    TextSpan[] ArgumentSpans);

internal sealed record SemanticQuerySignature(
    string Label,
    string[] Parameters);

internal sealed record SemanticQueryParameterScope(
    TextSpan ScopeSpan,
    TextSpan[] ParameterSpans);

internal readonly record struct SemanticQueryParameterConstraint(
    TextSpan ScopeSpan,
    int ParameterStart);
