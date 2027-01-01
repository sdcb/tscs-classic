namespace TypeScriptCS.Session;

/// <summary>Requests the document outline for one snapshot-bound source file.</summary>
public sealed record DocumentSymbolRequest(string FilePath);

/// <summary>LSP SymbolKind numeric values used by document symbols.</summary>
public enum DocumentSymbolKind
{
    File = 1,
    Module = 2,
    Namespace = 3,
    Package = 4,
    Class = 5,
    Method = 6,
    Property = 7,
    Field = 8,
    Constructor = 9,
    Enum = 10,
    Interface = 11,
    Function = 12,
    Variable = 13,
    Constant = 14,
    String = 15,
    Number = 16,
    Boolean = 17,
    Array = 18,
    Object = 19,
    Key = 20,
    Null = 21,
    EnumMember = 22,
    Struct = 23,
    Event = 24,
    Operator = 25,
    TypeParameter = 26,
}

/// <summary>One immutable document symbol with UTF-16 ranges and hierarchical children.</summary>
public sealed record DocumentSymbolItem(
    string Name,
    DocumentSymbolKind Kind,
    QueryRange Range,
    QueryRange SelectionRange,
    IReadOnlyList<DocumentSymbolItem> Children);

public sealed record DocumentSymbolResult(IReadOnlyList<DocumentSymbolItem> Symbols);
