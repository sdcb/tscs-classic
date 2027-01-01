using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.StringUtil;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Semantic;

public abstract class TsType
{
    internal TypeInstantiationIdentity? InstantiationIdentity { get; set; }

    // 0 = unknown, 1 = no unresolved types, 2 = contains unresolved types.
    internal sbyte ContainsUnresolvedCache { get; set; }

    // 0 = unknown, 1 = no free/unresolved type parameter, 2 = contains one. This is kept
    // separate from ContainsUnresolvedCache because TypeOperations.ContainsUnresolved binds
    // generic parameters declared by function signatures while this query does not.
    internal sbyte ContainsUnresolvedTypeParameterCache { get; set; }

    // 0 = unknown, 1 = no unresolved inference type parameter, 2 = contains one. Polymorphic
    // this is excluded while FunctionType.ContextualThisType participates, so this result is
    // kept separate from ContainsUnresolvedTypeParameterCache.
    internal sbyte ContainsUnresolvedInferenceTypeParameterCache { get; set; }

    // 0 = unknown, 1 = no conditional types, 2 = contains conditional types.
    internal sbyte ContainsConditionalTypeCache { get; set; }

    internal string? InstantiationKeyCache { get; set; }

    internal virtual IReadOnlyList<string>? AliasNamespacePath { get; set; }

    internal virtual string? AliasExternalModuleSpecifier { get; set; }

    internal virtual IReadOnlyList<TsType>? AliasTypeArguments { get; set; }

    // Lazily assigned atomic identity hash for reference-keyed caches (zero means unassigned).
    internal int IdentityHashCode;

    private static int s_nextIdentityHashCode;

    internal int EnsureIdentityHashCode()
    {
        var hash = System.Threading.Volatile.Read(ref IdentityHashCode);
        if (hash != 0)
        {
            return hash;
        }

        while (true)
        {
            var candidate = System.Threading.Interlocked.Increment(ref s_nextIdentityHashCode);
            if (candidate == 0)
            {
                continue;
            }

            var existing = System.Threading.Interlocked.CompareExchange(
                ref IdentityHashCode,
                candidate,
                0);
            return existing == 0 ? candidate : existing;
        }
    }

    public abstract string DisplayName { get; }

    public virtual bool IsAny => false;

    public virtual bool IsNever => false;

    public virtual bool IsObjectLike => false;

    public override string ToString() => DisplayName;

    protected static object DistinctKey(TsType type) => type switch
    {
        TupleType => type,
        LiteralType { UniqueSymbolIdentity: not null } => type,
        ObjectType { GenericSymbol: not null } => type,
        ObjectType { InstantiationIdentity: not null } => type,
        // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
        // getIntersectionType preserves call signatures that differ by their leading `this`
        // parameter; signature this types are part of identity outside contextual-union checks.
        FunctionType { ContextualThisType: not null } function =>
            (function.DisplayName, function.ContextualThisType!.DisplayName),
        _ => type.DisplayName,
    };
}

/// <summary>
/// A type that still carries an unevaluated type-level computation. The pinned checker defers
/// conditional, mapped, indexed-access and keyof types until their type variables are fixed; this
/// marker lets relations and the checker materialize them on demand.
/// </summary>
public abstract class DeferredType : TsType
{
    internal abstract TsType Materialize();

    internal abstract TsType Substitute(TypeRelations.TypeSubstituter substituter);
}

public sealed class PrimitiveType : TsType
{
    public static readonly PrimitiveType Any = new("any", isAny: true);
    public static readonly PrimitiveType Unknown = new("unknown");
    public static readonly PrimitiveType Number = new("number");
    public static readonly PrimitiveType String = new("string");
    public static readonly PrimitiveType Boolean = new("boolean");
    public static readonly PrimitiveType Void = new("void");
    public static readonly PrimitiveType Undefined = new("undefined");
    public static readonly PrimitiveType Null = new("null");
    public static readonly PrimitiveType Never = new("never", isNever: true);
    public static readonly PrimitiveType BigInt = new("bigint");
    public static readonly PrimitiveType Symbol = new("symbol");
    public static readonly PrimitiveType Object = new("object");

    private PrimitiveType(string name, bool isAny = false, bool isNever = false)
    {
        DisplayName = name;
        IsAny = isAny;
        IsNever = isNever;
    }

    public override string DisplayName { get; }

    public override bool IsAny { get; }

    public override bool IsNever { get; }
}

public sealed class ErrorType : TsType
{
    public static readonly ErrorType Instance = new();

    private ErrorType()
    {
    }

    public override string DisplayName => "error";

    public override bool IsAny => true;
}

public sealed class LiteralType(
    ExpressionSyntaxValue value,
    PrimitiveType baseType,
    bool isFresh = false,
    string? underlyingValue = null) : TsType
{
    public string Value { get; } = value.Value;

    public PrimitiveType BaseType { get; } = baseType;

    internal string? UnderlyingValue { get; } = underlyingValue;

    internal IReadOnlyList<string> EnumNamespacePath { get; init; } = [];

    internal string? EnumExternalModuleSpecifier { get; init; }

    /// <summary>
    /// Stable declaration identity for unique symbol literal types. The display value remains
    /// <c>typeof name</c>, while this identity distinguishes same-named declarations and lets
    /// imported aliases refer back to the same declaration.
    /// </summary>
    internal string? UniqueSymbolIdentity { get; init; }

    /// <summary>
    /// Provenance: pinned typescript-go internal/checker/checker.go getWidenedType /
    /// isFreshLiteralType. Only literal types originating from literal expressions widen
    /// through getWidenedType; literals from declared types (including string-literal unions)
    /// remain regular literal types.
    /// </summary>
    public bool IsFresh { get; } = isFresh;

    public override string DisplayName => Value;
}

public readonly record struct ExpressionSyntaxValue(string Value);

internal readonly record struct UniqueSymbolDeclarationInfo(string Identity, string DisplayName);

// Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
// internal/checker/checker.go getESSymbolLikeTypeForNode/newUniqueESSymbolType. Upstream gives
// each unique symbol declaration a distinct internal name built from the symbol identity while
// retaining a separate display name. This model records the declaration identity separately so
// same-named declarations, imports, and string literals cannot collapse into one property key.
internal static class UniqueSymbolIdentity
{
    internal static bool HasUniqueSymbolAnnotation(VariableDeclarationSyntax declaration) =>
        declaration.Type is TypeOperatorSyntax { OperatorToken: SyntaxKind.UniqueKeyword };

    internal static bool IsUniqueSymbolDeclaration(VariableDeclarationSyntax declaration)
    {
        if (HasUniqueSymbolAnnotation(declaration))
        {
            return true;
        }

        if (declaration.Type is not null || declaration.Name is not IdentifierNameSyntax)
        {
            return false;
        }

        return IsSymbolOrSymbolForCall(declaration.Initializer);
    }

    private static bool IsSymbolOrSymbolForCall(ExpressionSyntax? rawInitializer)
    {
        if (rawInitializer is null)
        {
            return false;
        }

        var initializer = rawInitializer;
        while (initializer is ParenthesizedExpressionSyntax parenthesized)
        {
            initializer = parenthesized.Expression;
        }

        if (initializer is not CallExpressionSyntax call)
        {
            return false;
        }

        var callee = call.Expression;
        while (callee is ParenthesizedExpressionSyntax parenthesizedCallee)
        {
            callee = parenthesizedCallee.Expression;
        }

        return callee is IdentifierExpressionSyntax { Value: "Symbol" } ||
               callee is PropertyAccessExpressionSyntax
               {
                   Name.Value: "for",
                   Expression: IdentifierExpressionSyntax { Value: "Symbol" },
               };
    }

    internal static UniqueSymbolDeclarationInfo Mark(ValueSymbol symbol, VariableDeclarationSyntax declaration)
    {
        var info = FromDeclaration(declaration, symbol.Name);
        symbol.UniqueSymbolIdentity ??= info.Identity;
        symbol.UniqueSymbolDisplayName ??= info.DisplayName;
        return new UniqueSymbolDeclarationInfo(symbol.UniqueSymbolIdentity, symbol.UniqueSymbolDisplayName);
    }

    internal static UniqueSymbolDeclarationInfo FromDeclaration(
        VariableDeclarationSyntax declaration,
        string? fallbackDisplayName = null)
    {
        var identity = $"{declaration.Source.FilePath}:{declaration.Name.Span.Start}:{declaration.Name.Span.Length}";
        var displayName = declaration.Name is IdentifierNameSyntax identifier
            ? identifier.Value
            : fallbackDisplayName ?? declaration.Name.Value;
        return new UniqueSymbolDeclarationInfo(identity, displayName);
    }

    internal static bool TryGet(ValueSymbol? symbol, out UniqueSymbolDeclarationInfo info)
    {
        if (symbol?.UniqueSymbolIdentity is { } identity)
        {
            info = new UniqueSymbolDeclarationInfo(identity, symbol.UniqueSymbolDisplayName ?? symbol.Name);
            return true;
        }

        if (symbol?.IsConst == true &&
            symbol.VariableDeclaration is { } declaration &&
            HasUniqueSymbolAnnotation(declaration))
        {
            // Provenance: pinned typescript-go internal/checker/checker.go
            // isSymbolOrSymbolForCall requires the identifier Symbol to resolve to the global
            // ESSymbol constructor. Unannotated Symbol() declarations are marked only by the
            // checker/type resolver pass that can perform that global binding check, so a
            // shadowed local Symbol() must not be inferred as a unique symbol here.
            var identityFromDeclaration = Mark(symbol, declaration);
            info = identityFromDeclaration;
            return true;
        }

        if (symbol?.Type is LiteralType
            {
                BaseType.DisplayName: "symbol",
                UniqueSymbolIdentity: { } typeIdentity,
            } literal)
        {
            var displayName = literal.Value.StartsWith("typeof ", StringComparison.Ordinal)
                ? literal.Value["typeof ".Length..]
                : symbol.Name;
            info = new UniqueSymbolDeclarationInfo(typeIdentity, displayName);
            return true;
        }

        info = default;
        return false;
    }

    internal static LiteralType CreateLiteralType(UniqueSymbolDeclarationInfo info) =>
        new(new ExpressionSyntaxValue($"typeof {info.DisplayName}"), PrimitiveType.Symbol)
        {
            UniqueSymbolIdentity = info.Identity,
        };
}

internal enum TsPropertyKeyKind
{
    String,
    Symbol,
    UniqueSymbol,
}

/// <summary>
/// Internal property-key identity. <see cref="TsProperty.Name"/> remains the display-oriented
/// name used by existing callers; this key distinguishes string keys, well-known symbol keys,
/// and individual unique symbol declarations that may share a display name.
/// </summary>
internal readonly record struct TsPropertyKey(TsPropertyKeyKind Kind, string Value)
{
    internal static TsPropertyKey Named(string name) => new(TsPropertyKeyKind.String, name);

    internal static TsPropertyKey Symbol(string name) => new(TsPropertyKeyKind.Symbol, name);

    internal static TsPropertyKey UniqueSymbol(string identity) => new(TsPropertyKeyKind.UniqueSymbol, identity);

    internal static bool TryFromType(TsType? rawType, out TsPropertyKey key)
    {
        var type = rawType is null ? null : TypeRelations.Materialize(rawType);
        if (type is LiteralType literal)
        {
            if (literal.BaseType.DisplayName == "symbol")
            {
                if (literal.UniqueSymbolIdentity is { } identity)
                {
                    key = UniqueSymbol(identity);
                    return true;
                }

                key = default;
                return false;
            }

            if (literal.BaseType.DisplayName is "string" or "number")
            {
                var propertyName = literal.BaseType.DisplayName == "number"
                    ? TemplateLiteralFormatting.FormatNumberLiteral(
                        literal.UnderlyingValue ?? literal.Value)
                    : TypeOperations.Unquote(literal.UnderlyingValue ?? literal.Value);
                key = Named(propertyName);
                return true;
            }
        }

        key = default;
        return false;
    }
}

public sealed class ArrayType(TsType elementType, bool isReadonly = false) : TsType
{
    public TsType ElementType { get; } = elementType;

    public bool IsReadonly { get; } = isReadonly;

    internal int MissingMemberSummaryCount { get; init; } = 25;

    public override bool IsObjectLike => true;

    public override string DisplayName
    {
        get
        {
            var needsParentheses = ElementType switch
            {
                UnionType { AliasDisplayName: null } union => union.Types.Count > 1,
                IntersectionType { AliasDisplayName: null } intersection => intersection.Types.Count > 1,
                FunctionType { AliasDisplayName: null } => true,
                ConstructorType => true,
                _ => false,
            };
            var elementDisplay = ElementType.DisplayName;
            if (needsParentheses)
            {
                elementDisplay = $"({elementDisplay})";
            }

            return IsReadonly ? $"readonly {elementDisplay}[]" : $"{elementDisplay}[]";
        }
    }
}

public sealed class TupleType(
    IReadOnlyList<TsType> elementTypes,
    bool isReadonly = false,
    IReadOnlyList<bool>? optionalElements = null,
    IReadOnlyList<TsType>? declaredElementTypes = null,
    IReadOnlyList<bool>? restElements = null) : TsType
{
    public IReadOnlyList<TsType> ElementTypes { get; } = elementTypes;

    public bool IsReadonly { get; } = isReadonly;

    /// <summary>Per-element optional markers from tuple syntax such as <c>[number?]</c>.</summary>
    public IReadOnlyList<bool>? OptionalElements { get; } = optionalElements;

    /// <summary>Element types before the implicit <c>| undefined</c> added to optional elements.</summary>
    public IReadOnlyList<TsType>? DeclaredElementTypes { get; } = declaredElementTypes;

    /// <summary>Per-element rest markers from tuple syntax such as <c>[string, ...number[]]</c>.</summary>
    public IReadOnlyList<bool>? RestElements { get; } = restElements;

    public bool IsOptionalElement(int index) =>
        OptionalElements is not null && index >= 0 && index < OptionalElements.Count && OptionalElements[index];

    public bool IsRestElement(int index) =>
        RestElements is not null && index >= 0 && index < RestElements.Count && RestElements[index];

    public TupleType WithReadonly(bool isReadonly) =>
        new(ElementTypes, isReadonly, OptionalElements, DeclaredElementTypes, RestElements)
        {
            AliasDisplayName = AliasDisplayName,
        };

    public override bool IsObjectLike => true;

    public string? AliasDisplayName { get; internal set; }

    private string? _displayName;

    public override string DisplayName => AliasDisplayName ?? (_displayName ??=
        $"{(IsReadonly ? "readonly " : string.Empty)}[{string.Join(", ", ElementTypes.Select((type, index) =>
            (IsRestElement(index) ? "..." : string.Empty) + type.DisplayName))}]");
}

public sealed class UnionType : TsType
{
    private const int InsertionSortThreshold = 16;

    private static readonly IReadOnlyList<TsType> EmptyTypes = ImmutableArray<TsType>.Empty;
    private static readonly IReadOnlyList<TsType> AnyTypes = ImmutableArray.Create<TsType>(PrimitiveType.Any);
    private static readonly IReadOnlyList<TsType> UnknownTypes = ImmutableArray.Create<TsType>(PrimitiveType.Unknown);

    public UnionType(IEnumerable<TsType> types)
        : this(types, freshLiteralElements: null, reduceSubtypes: true)
    {
    }

    /// <summary>
    /// Array-literal checking creates its element union from a <see cref="TsType"/> array so that
    /// the syntactic element count and per-index element types remain available to relations.
    /// Ordinary type-level unions arrive through <see cref="IEnumerable{T}"/> and stay widened.
    /// </summary>
    public UnionType(TsType[] types)
        : this(types, types.ToArray(), reduceSubtypes: false)
    {
    }

    /// <summary>
    /// Constructs a type-level union from already-resolved syntax elements without marking
    /// array elements as fresh literals (which <see cref="UnionType(TsType[])"/> intentionally does).
    /// </summary>
    internal static UnionType CreateFromResolvedTypes(TsType[] types) =>
        new(types, freshLiteralElements: null, reduceSubtypes: false);

    /// <summary>
    /// Conditional default constraints use substitution intersections for relation checking while
    /// the pinned checker displays the unconstrained branch in a multi-constituent union (for
    /// example `number | any[]` for a substitution-backed `U & any[]`). Keep those views separate
    /// so relation semantics and diagnostic text both match upstream.
    /// </summary>
    internal static UnionType CreateWithDisplayTypes(TsType[] types, TsType[] displayTypes) =>
        new(types, freshLiteralElements: null, reduceSubtypes: false, displayTypes);

    private UnionType(
        IEnumerable<TsType> types,
        TsType[]? freshLiteralElements,
        bool reduceSubtypes,
        TsType[]? displayOverride = null)
    {
        FreshLiteralElements = freshLiteralElements;
        var inputTypes = types as IReadOnlyList<TsType> ?? types.ToArray();
        var inputCount = inputTypes.Count;
        AliasDisplayName = inputCount == 1 && inputTypes[0] is UnionType singleUnion
            ? singleUnion.AliasDisplayName
            : null;

        var aliasedUnionCount = 0;
        for (var i = 0; i < inputCount; i++)
        {
            if (inputTypes[i] is UnionType { AliasDisplayName: not null })
            {
                aliasedUnionCount++;
            }
        }

        var flattenAliasedUnions = aliasedUnionCount > 1;
        var flattenedCount = 0;
        var displayCount = 0;
        for (var i = 0; i < inputCount; i++)
        {
            var type = inputTypes[i];
            if (type is UnionType union)
            {
                if (union.AliasDisplayName is null || flattenAliasedUnions)
                {
                    flattenedCount += union.Types.Count;
                }
                else
                {
                    flattenedCount++;
                }

                if (flattenAliasedUnions)
                {
                    displayCount += union.AliasDisplayName is null ? union.Types.Count : 1;
                }
            }
            else if (type is not PrimitiveType { IsNever: true })
            {
                flattenedCount++;
                if (flattenAliasedUnions)
                {
                    displayCount++;
                }
            }
        }

        var flattened = new TsType[flattenedCount];
        var flattenedIndex = 0;
        for (var i = 0; i < inputCount; i++)
        {
            var type = inputTypes[i];
            if (type is UnionType union)
            {
                if (union.AliasDisplayName is null || flattenAliasedUnions)
                {
                    var members = union.Types;
                    for (var j = 0; j < members.Count; j++)
                    {
                        flattened[flattenedIndex++] = members[j];
                    }
                }
                else
                {
                    flattened[flattenedIndex++] = union;
                }
            }
            else if (type is not PrimitiveType { IsNever: true })
            {
                flattened[flattenedIndex++] = type;
            }
        }

        for (var i = 0; i < flattened.Length; i++)
        {
            if (!flattened[i].IsAny)
            {
                continue;
            }

            Types = AnyTypes;
            _displayTypes = Types;
            return;
        }

        for (var i = 0; i < flattened.Length; i++)
        {
            if (flattened[i] is not PrimitiveType { DisplayName: "unknown" })
            {
                continue;
            }

            Types = UnknownTypes;
            _displayTypes = Types;
            return;
        }

        if (reduceSubtypes && !flattenAliasedUnions)
        {
            // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
            // internal/checker/checker.go checkConditionalExpression uses
            // getUnionTypeEx(..., UnionReductionSubtype), and removeSubtypes drops a subtype
            // when another constituent subsumes it. Expression-level collapsed unions use
            // this IEnumerable construction path; explicit type-level unions use
            // CreateFromResolvedTypes and keep both forms.
            flattened = ReduceStructuralSubtypes(flattened);
        }

        if (displayOverride is not null)
        {
            Types = SortAndDeduplicate(flattened);
            _displayTypes = SortAndDeduplicate(displayOverride);
            return;
        }

        var preserveDistinctAnonymousDisplay = !reduceSubtypes &&
            FreshLiteralElements is null &&
            !flattenAliasedUnions &&
            flattened.Length > 1;
        TsType[]? distinctAnonymousDisplay = preserveDistinctAnonymousDisplay
            ? (TsType[])flattened.Clone()
            : null;

        // Mirrors formatUnionTypes / CompareTypes in the pinned checker: intrinsic and object
        // constituents follow TypeFlags order (for example `object | U`), named objects sort by
        // name ahead of anonymous object literals, and null/undefined print last.
        Types = SortAndDeduplicate(flattened);
        if (!flattenAliasedUnions)
        {
            _displayTypes = distinctAnonymousDisplay is not null
                ? SortAndDeduplicate(distinctAnonymousDisplay, preserveAnonymousObjectIdentity: true)
                : Types;
            return;
        }

        var displayFlattened = new TsType[displayCount];
        var displayIndex = 0;
        for (var i = 0; i < inputCount; i++)
        {
            var type = inputTypes[i];
            if (type is UnionType union)
            {
                if (union.AliasDisplayName is null)
                {
                    var members = union.Types;
                    for (var j = 0; j < members.Count; j++)
                    {
                        displayFlattened[displayIndex++] = members[j];
                    }
                }
                else
                {
                    displayFlattened[displayIndex++] = union;
                }
            }
            else if (type is not PrimitiveType { IsNever: true })
            {
                displayFlattened[displayIndex++] = type;
            }
        }

        _displayTypes = SortAndDeduplicate(displayFlattened);
    }

    public IReadOnlyList<TsType> Types { get; }

    private readonly IReadOnlyList<TsType> _displayTypes;

    internal IReadOnlyList<TsType>? FreshLiteralElements { get; }

    public string? AliasDisplayName { get; internal set; }

    public override string DisplayName => AliasDisplayName ?? string.Join(" | ", _displayTypes.Select(static type => FormatUnionMember(type)));

    private static string FormatUnionMember(TsType type) => type switch
    {
        FunctionType { AliasDisplayName: null } or
            ConstructorType or
            IntersectionType { AliasDisplayName: null } => "(" + type.DisplayName + ")",
        _ => type.DisplayName,
    };

    private static TsType[] ReduceStructuralSubtypes(TsType[] types)
    {
        if (types.Length < 2)
        {
            return types;
        }

        var remove = new bool[types.Length];
        var removedCount = 0;
        var emptyObjectIndex = -1;
        for (var i = 0; i < types.Length; i++)
        {
            if (IsResolvedEmptyObjectType(types[i]))
            {
                emptyObjectIndex = i;
                break;
            }
        }

        // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
        // removeSubtypes hasEmptyObject path. An empty object type is a subtype of every
        // definitely non-nullish type, so `x || {}` and `condition ? x : {}` keep only `{}`
        // (plus any nullish constituents, which remain outside `{}` under strict null checks).
        if (emptyObjectIndex >= 0)
        {
            var preserveFreshObjectUnion = types[emptyObjectIndex] is ObjectType { IsFreshLiteral: true };
            for (var i = types.Length - 1; i >= 0; i--)
            {
                if (i == emptyObjectIndex ||
                    preserveFreshObjectUnion && types[i] is ObjectType { IsFreshLiteral: true } ||
                    !IsDefinitelyNonNullishForEmptyObject(types[i]))
                {
                    continue;
                }

                remove[i] = true;
                removedCount++;
            }
        }

        for (var i = types.Length - 1; i >= 0; i--)
        {
            if (remove[i])
            {
                continue;
            }

            var source = types[i];
            if (!IsSubtypeReductionCandidate(source))
            {
                continue;
            }

            for (var j = 0; j < types.Length; j++)
            {
                if (i == j || remove[j] ||
                    !IsReducedSubtypeOf(source, types[j]))
                {
                    continue;
                }

                remove[i] = true;
                removedCount++;
                break;
            }
        }

        if (removedCount == 0)
        {
            return types;
        }

        var reduced = new TsType[types.Length - removedCount];
        var index = 0;
        for (var i = 0; i < types.Length; i++)
        {
            if (!remove[i])
            {
                reduced[index++] = types[i];
            }
        }

        return reduced;
    }

    private static bool IsSubtypeReductionCandidate(TsType type) => type switch
    {
        ArrayType { IsReadonly: false } or TupleType { IsReadonly: false } => true,
        FunctionType => true,
        ObjectType objectType => objectType.CallSignatures.Count > 0 ||
            objectType.Name is not null && !objectType.IsFreshLiteral,
        TypeParameterType => true,
        _ => false,
    };

    private static bool IsReducedSubtypeOf(TsType source, TsType target)
    {
        if (source is TypeParameterType sourceParameter &&
            target is TypeParameterType targetParameter &&
            ReferenceEquals(sourceParameter.Identity, targetParameter.Identity))
        {
            if (sourceParameter.IsNonNullAsserted != targetParameter.IsNonNullAsserted)
            {
                return false;
            }

            // Prefer the original parameter representation over a cloned truthiness-narrowed
            // representative. Otherwise the same generic T can appear twice with different
            // display names (for example `T | Record<string, any>`).
            return sourceParameter.DisplayConstraint == targetParameter.DisplayConstraint ||
                sourceParameter.DisplayConstraint;
        }

        if (target is TypeParameterType)
        {
            return false;
        }

        if (source is ArrayType { IsReadonly: false } or TupleType { IsReadonly: false })
        {
            return IsMutableCollectionSubtypeOf(source, target);
        }

        if (source is FunctionType or ObjectType { CallSignatures.Count: > 0 })
        {
            return TypeRelations.IsCallableStrictSubtypeOf(source, target);
        }

        if (source is ObjectType { IsFreshLiteral: false } sourceObject &&
            target is ObjectType { IsFreshLiteral: true, CallSignatures.Count: 0 } targetObject)
        {
            return TypeRelations.IsAssignableTo(sourceObject, targetObject);
        }

        if (source is DeferredType)
        {
            return false;
        }

        return source is TypeParameterType parameter &&
            parameter.Constraint is not null &&
            TypeRelations.IsAssignableTo(source, target);
    }

    private static bool IsResolvedEmptyObjectType(TsType type, int depth = 0)
    {
        if (depth < 16 && type is TypeAliasReference aliasReference)
        {
            var resolved = aliasReference.Materialize();
            if (!ReferenceEquals(resolved, type))
            {
                return IsResolvedEmptyObjectType(resolved, depth + 1);
            }
        }

        if (type is not ObjectType
        {
            Name: null,
            IndexValueType: null,
            ArrayElementType: null,
            IsArrayDerived: false,
            IsMaterializedMappedType: false,
            SourceMappedType: null,
            MappedIntersectionSource: null,
        } obj)
        {
            return false;
        }

        var properties = obj.Properties;
        if (ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance) ||
            properties.Count != 0)
        {
            return false;
        }

        var indexSignatures = obj.IndexSignatures;
        if (ReferenceEquals(indexSignatures, ProvisionalTypeList<IndexSignatureType>.Instance) ||
            indexSignatures.Count != 0)
        {
            return false;
        }

        var callSignatures = obj.CallSignatures;
        if (ReferenceEquals(callSignatures, ProvisionalTypeList<FunctionType>.Instance) ||
            callSignatures.Count != 0)
        {
            return false;
        }

        var constructSignatures = obj.ConstructSignatures;
        return !ReferenceEquals(constructSignatures, ProvisionalTypeList<ConstructorType>.Instance) &&
            constructSignatures.Count == 0;
    }

    private static bool IsDefinitelyNonNullishForEmptyObject(TsType rawType) =>
        IsDefinitelyNonNullishForEmptyObject(
            rawType,
            new HashSet<TsType>(ReferenceEqualityComparer.Instance),
            depth: 0);

    private static bool IsDefinitelyNonNullishForEmptyObject(
        TsType rawType,
        HashSet<TsType> active,
        int depth)
    {
        if (depth > 16 || !active.Add(rawType))
        {
            return false;
        }

        try
        {
            var type = TypeRelations.Materialize(rawType);
            if (!ReferenceEquals(type, rawType))
            {
                return IsDefinitelyNonNullishForEmptyObject(type, active, depth + 1);
            }

            return type switch
            {
                PrimitiveType { DisplayName: "string" or "number" or "bigint" or "boolean" or "symbol" or "object" } => true,
                LiteralType or EnumType or TemplateLiteralType or TypeResolver.StringMappingType => true,
                ArrayType or TupleType or ObjectType or FunctionType or ConstructorType or
                    ModuleNamespaceType or NamedObjectReference or MappedType => true,
                TypeParameterType parameter => parameter.Constraint is not null &&
                    IsDefinitelyNonNullishForEmptyObject(parameter.Constraint, active, depth + 1),
                UnionType union => union.Types.Count > 0 &&
                    union.Types.All(member => IsDefinitelyNonNullishForEmptyObject(member, active, depth + 1)),
                IntersectionType intersection => intersection.Types.Count > 0 &&
                    intersection.Types.All(member => IsDefinitelyNonNullishForEmptyObject(member, active, depth + 1)),
                ConditionalType conditional =>
                    IsDefinitelyNonNullishForEmptyObject(conditional.TrueType, active, depth + 1) &&
                    IsDefinitelyNonNullishForEmptyObject(conditional.FalseType, active, depth + 1),
                DistributedConditionalType distributed => distributed.Branches.Count > 0 &&
                    distributed.Branches.All(branch => IsDefinitelyNonNullishForEmptyObject(branch, active, depth + 1)),
                _ => false,
            };
        }
        finally
        {
            active.Remove(rawType);
        }
    }

    private static bool IsMutableCollectionSubtypeOf(TsType source, TsType target)
    {
        if (source is ArrayType sourceArray && target is ArrayType targetArray)
        {
            return IsElementSubtype(sourceArray.ElementType, targetArray.ElementType);
        }

        if (source is not TupleType sourceTuple ||
            target is not TupleType { IsReadonly: true } targetTuple ||
            sourceTuple.ElementTypes.Count != targetTuple.ElementTypes.Count)
        {
            return false;
        }

        for (var i = 0; i < sourceTuple.ElementTypes.Count; i++)
        {
            if (sourceTuple.IsOptionalElement(i) != targetTuple.IsOptionalElement(i))
            {
                return false;
            }

            var sourceElement = sourceTuple.ElementTypes[i];
            var targetElement = targetTuple.ElementTypes[i];
            if (i == sourceTuple.ElementTypes.Count - 1 &&
                sourceElement is ArrayType sourceRest &&
                targetElement is ArrayType targetRest)
            {
                sourceElement = sourceRest.ElementType;
                targetElement = targetRest.ElementType;
            }

            if (!IsElementSubtype(sourceElement, targetElement))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsElementSubtype(TsType source, TsType target) =>
        ReferenceEquals(source, target) ||
        TypeRelations.AreIdentical(source, target) ||
        TypeRelations.IsAssignableTo(source, target);

    private static IReadOnlyList<TsType> SortAndDeduplicate(
        TsType[] types,
        bool preserveAnonymousObjectIdentity = false)
    {
        if (types.Length == 0)
        {
            return EmptyTypes;
        }

        if (types.Length == 1)
        {
            return ImmutableCollectionsMarshal.AsImmutableArray(types);
        }

        var count = DeduplicateInPlace(types, preserveAnonymousObjectIdentity);
        if (count == 1)
        {
            var single = new[] { types[0] };
            return ImmutableCollectionsMarshal.AsImmutableArray(single);
        }

        SortInPlace(types, count);

        TsType[] result;
        if (count == types.Length)
        {
            result = types;
        }
        else
        {
            result = new TsType[count];
            Array.Copy(types, result, count);
        }

        return ImmutableCollectionsMarshal.AsImmutableArray(result);
    }

    private static int DeduplicateInPlace(TsType[] types, bool preserveAnonymousObjectIdentity = false)
    {
        var uniqueCount = 0;
        object? key0 = null;
        object? key1 = null;
        object? key2 = null;
        object? key3 = null;
        HashSet<object>? seen = null;
        var comparer = EqualityComparer<object>.Default;

        for (var i = 0; i < types.Length; i++)
        {
            var type = types[i];
            // Two explicit anonymous type literals are distinct constituents in the pinned
            // checker even when their structure prints identically. Keep that distinction for
            // diagnostic display without changing the semantic deduplicated Types list.
            var key = preserveAnonymousObjectIdentity &&
                type is ObjectType { Name: null, GenericSymbol: null, InstantiationIdentity: null }
                    ? type
                    : DistinctKey(type);
            if (seen is not null)
            {
                if (!seen.Add(key))
                {
                    continue;
                }
            }
            else
            {
                if ((uniqueCount >= 1 && comparer.Equals(key0, key)) ||
                    (uniqueCount >= 2 && comparer.Equals(key1, key)) ||
                    (uniqueCount >= 3 && comparer.Equals(key2, key)) ||
                    (uniqueCount >= 4 && comparer.Equals(key3, key)))
                {
                    continue;
                }

                switch (uniqueCount)
                {
                    case 0:
                        key0 = key;
                        break;
                    case 1:
                        key1 = key;
                        break;
                    case 2:
                        key2 = key;
                        break;
                    case 3:
                        key3 = key;
                        break;
                    default:
                        seen = new HashSet<object>(types.Length) { key0!, key1!, key2!, key3! };
                        seen.Add(key);
                        break;
                }
            }

            types[uniqueCount++] = type;
        }

        return uniqueCount;
    }

    private static void SortInPlace(TsType[] types, int count)
    {
        if (count <= InsertionSortThreshold)
        {
            Span<double> ranks = stackalloc double[count];
            for (var i = 0; i < count; i++)
            {
                ranks[i] = GetUnionRank(types[i]);
            }

            for (var i = 1; i < count; i++)
            {
                var current = types[i];
                var currentRank = ranks[i];
                var j = i - 1;
                while (j >= 0)
                {
                    var comparison = currentRank.CompareTo(ranks[j]);
                    if (comparison == 0)
                    {
                        comparison = CompareUnionTypesForSort(current, types[j]);
                    }

                    if (comparison >= 0)
                    {
                        break;
                    }

                    types[j + 1] = types[j];
                    ranks[j + 1] = ranks[j];
                    j--;
                }

                types[j + 1] = current;
                ranks[j + 1] = currentRank;
            }

            return;
        }

        var entries = new UnionSortEntry[count];
        for (var i = 0; i < count; i++)
        {
            var type = types[i];
            entries[i] = new UnionSortEntry(type, GetUnionRank(type), GetUnionSortName(type), i);
        }

        Array.Sort(entries);
        for (var i = 0; i < count; i++)
        {
            types[i] = entries[i].Type;
        }
    }

    private readonly struct UnionSortEntry(
        TsType type,
        double rank,
        string sortName,
        int order) : IComparable<UnionSortEntry>
    {
        public TsType Type { get; } = type;

        public double Rank { get; } = rank;

        public string SortName { get; } = sortName;

        public int Order { get; } = order;

        public int CompareTo(UnionSortEntry other)
        {
            var comparison = Rank.CompareTo(other.Rank);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = CompareUnionTypesForSort(Type, other.Type);
            return comparison != 0 ? comparison : Order.CompareTo(other.Order);
        }
    }

    // Provenance: pinned typescript-go internal/checker/utilities.go CompareTypes diagnostic order.
    // Arrays precede anonymous objects/callables/construct signatures, which share a stable tie
    // rank ahead of tuples.
    internal static double GetUnionRank(TsType type) => type switch
    {
        PrimitiveType primitive => GetPrimitiveUnionRank(primitive),
        LiteralType literal => GetLiteralUnionRank(literal.BaseType),
        EnumType => 5,
        TypeParameterType => 7,
        FunctionType { AliasDisplayName: not null } => 8,
        ObjectType obj when (obj.Name ?? obj.AliasDisplayName) is not null => 8,
        ArrayType => 9,
        ObjectType or FunctionType or ConstructorType => 10,
        TupleType => 11,
        IntersectionType => 13,
        UnionType { AliasDisplayName: not null } aliasedUnion => GetAliasedUnionRank(aliasedUnion),
        _ => 14,
    };

    private static double GetPrimitiveUnionRank(PrimitiveType type) => type.DisplayName switch
    {
        "any" or "unknown" => -2,
        "void" => -1,
        "string" => 0,
        "number" => 1,
        "bigint" => 2,
        "boolean" => 3,
        "symbol" => 4,
        "object" => 6,
        "null" => 30,
        "undefined" => 31,
        _ => 14,
    };

    private static double GetLiteralUnionRank(PrimitiveType baseType) => baseType.DisplayName switch
    {
        "string" => 0.1,
        "number" => 1.1,
        "bigint" => 2.1,
        "boolean" => 3.1,
        _ => 14,
    };

    private static double GetAliasedUnionRank(UnionType union)
    {
        var types = union.Types;
        var hasRank = false;
        var minRank = 0d;
        for (var i = 0; i < types.Count; i++)
        {
            var type = types[i];
            if (type is PrimitiveType { DisplayName: "null" or "undefined" })
            {
                continue;
            }

            var rank = GetUnionRank(type);
            if (!hasRank || rank < minRank)
            {
                minRank = rank;
                hasRank = true;
            }
        }

        return hasRank ? minRank : 7;
    }

    private static string GetUnionSortName(TsType type) => type switch
    {
        FunctionType { AliasDisplayName: not null } function => function.AliasDisplayName,
        ObjectType { Name: not null } obj => obj.Name,
        ObjectType { AliasDisplayName: not null } obj => obj.AliasDisplayName,
        TypeParameterType parameter => parameter.Name,
        EnumType enumType => enumType.Name,
        _ => string.Empty,
    };

    private static int CompareUnionTypesForSort(TsType left, TsType right)
    {
        if (left is LiteralType leftLiteral && right is LiteralType rightLiteral &&
            leftLiteral.BaseType.DisplayName == rightLiteral.BaseType.DisplayName)
        {
            if (leftLiteral.BaseType.DisplayName == "string" &&
                IsPlainStringLiteralValue(leftLiteral.Value) &&
                IsPlainStringLiteralValue(rightLiteral.Value))
            {
                var stringComparison = string.CompareOrdinal(
                    TypeOperations.Unquote(leftLiteral.Value),
                    TypeOperations.Unquote(rightLiteral.Value));
                if (stringComparison != 0)
                {
                    return stringComparison;
                }
            }
            else if (leftLiteral.BaseType.DisplayName == "number" &&
                     TemplateLiteralFormatting.TryParseNumberLiteral(leftLiteral.Value, out var leftNumber) &&
                     TemplateLiteralFormatting.TryParseNumberLiteral(rightLiteral.Value, out var rightNumber))
            {
                var numberComparison = leftNumber.CompareTo(rightNumber);
                if (numberComparison != 0)
                {
                    return numberComparison;
                }
            }
        }

        return string.CompareOrdinal(GetUnionSortName(left), GetUnionSortName(right));
    }

    private static bool IsPlainStringLiteralValue(string value) =>
        value.Length > 0 && value[0] is '\'' or '"' or '`';
}

public sealed class IntersectionType : TsType
{
    public IntersectionType(IReadOnlyList<TsType> types)
    {
        var normalized = Normalize(types);
        Types = normalized is IntersectionType { AliasDisplayName: null } intersection
            ? intersection.Types
            : [normalized];
    }

    private IntersectionType(IReadOnlyList<TsType> types, bool normalized)
    {
        _ = normalized;
        Types = types.DistinctBy(DistinctIntersectionKey).ToArray();
    }

    /// <summary>
    /// Constructs the normalized result as its actual runtime type. Substitution callers that
    /// return <see cref="TsType"/> must use this entry point because an intersection with
    /// <c>{}</c> can collapse to a union, a single constituent, or <c>never</c>.
    /// </summary>
    internal static TsType CreateNormalized(IReadOnlyList<TsType> types) => Normalize(types);

    /// <summary>
    /// Base branch of an intersection introduced by a conditional true-branch implied constraint.
    /// A standalone default constraint displays the intersection, while unions created from
    /// conditional branches use the base branch for display (pinned checker substitution view).
    /// </summary>
    internal TsType? SubstitutionBaseType { get; set; }

    private static TsType Normalize(IReadOnlyList<TsType> types)
    {
        var flattened = new List<TsType>();
        foreach (var type in types)
        {
            if (type is IntersectionType intersection && intersection.AliasDisplayName is null)
            {
                flattened.AddRange(intersection.Types);
            }
            else
            {
                flattened.Add(type);
            }
        }

        if (flattened.Count == 0)
        {
            return PrimitiveType.Unknown;
        }

        if (flattened.Any(static type => IsNeverType(type)))
        {
            return PrimitiveType.Never;
        }

        var dominant = flattened.FirstOrDefault(static type => type is ErrorType) ??
            (flattened.Any(static type => type.IsAny) ? PrimitiveType.Any : null);
        if (dominant is not null)
        {
            return dominant;
        }

        // Unknown is the identity element for intersection. Removing it here also matches the
        // pinned checker's observable normalization (`unknown & {}` is `{}` and `unknown & T` is T).
        var constituents = flattened.Where(static type => !IsUnknownType(type)).ToList();
        if (constituents.Count == 0)
        {
            return PrimitiveType.Unknown;
        }

        if (constituents.Count == 1)
        {
            return constituents[0];
        }

        return constituents.Any(static type => type is UnionType)
            ? Distribute(constituents)
            : NormalizeConstituents(constituents);
    }

    private const int MaxDistributedBranches = 1024;

    private static TsType Distribute(IReadOnlyList<TsType> types)
    {
        // Provenance: internal/checker/checker.go getCrossProductIntersections. An intersection
        // with a union is normalized into a union of intersections so union types remain at the
        // top level. This is the substitution-time counterpart to TypeResolver's syntactic
        // distribution pass.
        var branches = new List<TsType[]> { Array.Empty<TsType>() };
        foreach (var type in types)
        {
            IReadOnlyList<TsType> members = type is UnionType union ? union.Types : [type];
            if (members.Count == 0)
            {
                return PrimitiveType.Never;
            }

            if ((long)branches.Count * members.Count > MaxDistributedBranches)
            {
                return new IntersectionType(types, normalized: true);
            }

            var next = new List<TsType[]>(branches.Count * members.Count);
            foreach (var branch in branches)
            {
                foreach (var member in members)
                {
                    var expanded = new TsType[branch.Length + 1];
                    Array.Copy(branch, expanded, branch.Length);
                    expanded[^1] = member;
                    next.Add(expanded);
                }
            }

            branches = next;
        }

        var distributed = new List<TsType>(branches.Count);
        foreach (var branch in branches)
        {
            var normalized = Normalize(branch);
            if (IsNeverType(normalized))
            {
                continue;
            }

            if (normalized is UnionType normalizedUnion)
            {
                distributed.AddRange(normalizedUnion.Types);
            }
            else
            {
                distributed.Add(normalized);
            }
        }

        if (distributed.Count == 0)
        {
            return PrimitiveType.Never;
        }

        if (distributed.Count == 1)
        {
            return distributed[0];
        }

        var result = new UnionType(distributed);
        return result.Types.Count switch
        {
            0 => PrimitiveType.Never,
            1 => result.Types[0],
            _ => result,
        };
    }

    private static TsType NormalizeConstituents(IReadOnlyList<TsType> rawTypes)
    {
        var types = rawTypes.DistinctBy(DistinctIntersectionKey).ToList();
        if (types.Count == 0)
        {
            return PrimitiveType.Unknown;
        }

        if (types.Count == 1)
        {
            return types[0];
        }

        if (types.Any(static type => IsNeverType(type)))
        {
            return PrimitiveType.Never;
        }

        var includes = TypeFlags.None;
        var includesEmptyObject = false;
        var distinctUnitCount = 0;
        foreach (var type in types)
        {
            if (IsEmptyObjectType(type))
            {
                includesEmptyObject = true;
                continue;
            }

            var flags = GetClassificationFlags(type) & TypeFlags.IncludesMask;
            includes |= flags;
            if ((flags & TypeFlags.Unit) != TypeFlags.None)
            {
                distinctUnitCount++;
            }
        }

        // Provenance: pinned typescript-go internal/checker/checker.go
        // getIntersectionTypeEx observable empty-set checks. Disjoint primitive/non-primitive
        // domains (for example string & number or string & object) normalize to never.
        var disjointDomains = includes & TypeFlags.DisjointDomains;
        if ((disjointDomains & TypeFlags.NonPrimitive) != TypeFlags.None &&
                (disjointDomains & (TypeFlags.DisjointDomains & ~TypeFlags.NonPrimitive)) != TypeFlags.None ||
            (disjointDomains & TypeFlags.StringLike) != TypeFlags.None &&
                (disjointDomains & (TypeFlags.DisjointDomains & ~TypeFlags.StringLike)) != TypeFlags.None ||
            (disjointDomains & TypeFlags.NumberLike) != TypeFlags.None &&
                (disjointDomains & (TypeFlags.DisjointDomains & ~TypeFlags.NumberLike)) != TypeFlags.None ||
            (disjointDomains & TypeFlags.BigIntLike) != TypeFlags.None &&
                (disjointDomains & (TypeFlags.DisjointDomains & ~TypeFlags.BigIntLike)) != TypeFlags.None ||
            (disjointDomains & TypeFlags.ESSymbolLike) != TypeFlags.None &&
                (disjointDomains & (TypeFlags.DisjointDomains & ~TypeFlags.ESSymbolLike)) != TypeFlags.None ||
            (disjointDomains & TypeFlags.VoidLike) != TypeFlags.None &&
                (disjointDomains & (TypeFlags.DisjointDomains & ~TypeFlags.VoidLike)) != TypeFlags.None)
        {
            return PrimitiveType.Never;
        }

        if (distinctUnitCount > 1)
        {
            // Distinct unit types cannot overlap (for example `"a" & "b"` or `null & undefined`).
            return PrimitiveType.Never;
        }

        var includesNullable = includes & TypeFlags.Nullable;
        var includesDefinitelyNonNullable = includes & TypeFlags.DefinitelyNonNullable;
        if (includesEmptyObject && includesNullable != TypeFlags.None ||
            TypeRelations.StrictNullChecks &&
            includesNullable != TypeFlags.None &&
            includesDefinitelyNonNullable != TypeFlags.None)
        {
            // Provenance: internal/checker/checker.go getIntersectionTypeEx observable empty-set
            // check. Under strict null checks, null/undefined cannot intersect an object, empty
            // object, or another definitely non-nullable domain.
            return PrimitiveType.Never;
        }

        if (includesNullable != TypeFlags.None &&
            TypeRelations.StrictNullChecks &&
            (includes & (TypeFlags.Object | TypeFlags.NonPrimitive)) != TypeFlags.None)
        {
            return PrimitiveType.Never;
        }

        if (TypeRelations.StrictNullChecks &&
            (includes & TypeFlags.VoidLike) != TypeFlags.None &&
            (includes & TypeFlags.Null) != TypeFlags.None)
        {
            return PrimitiveType.Never;
        }

        var removeString = (includes & TypeFlags.String) != TypeFlags.None &&
            (includes & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != TypeFlags.None;
        var removeNumber = (includes & TypeFlags.Number) != TypeFlags.None &&
            (includes & TypeFlags.NumberLiteral) != TypeFlags.None;
        var removeBigInt = (includes & TypeFlags.BigInt) != TypeFlags.None &&
            (includes & TypeFlags.BigIntLiteral) != TypeFlags.None;
        var removeSymbol = (includes & TypeFlags.ESSymbol) != TypeFlags.None &&
            (includes & TypeFlags.UniqueESSymbol) != TypeFlags.None;
        var removeVoid = (includes & TypeFlags.Void) != TypeFlags.None &&
            (includes & TypeFlags.Undefined) != TypeFlags.None;
        var removeEmptyObject = includesEmptyObject && includesDefinitelyNonNullable != TypeFlags.None;

        var kept = new List<TsType>(types.Count);
        var keptEmptyObject = false;
        foreach (var type in types)
        {
            if (IsEmptyObjectType(type))
            {
                if (removeEmptyObject)
                {
                    continue;
                }

                if (keptEmptyObject)
                {
                    continue;
                }

                keptEmptyObject = true;
            }
            else
            {
                var flags = GetClassificationFlags(type);
                if (removeString && flags == TypeFlags.String ||
                    removeNumber && flags == TypeFlags.Number ||
                    removeBigInt && flags == TypeFlags.BigInt ||
                    removeSymbol && flags == TypeFlags.ESSymbol ||
                    removeVoid && flags == TypeFlags.Void)
                {
                    continue;
                }
            }

            kept.Add(type);
        }

        if (kept.Count == 0)
        {
            return PrimitiveType.Unknown;
        }

        return kept.Count == 1
            ? kept[0]
            : new IntersectionType(kept, normalized: true);
    }

    private static bool IsNeverType(TsType type) =>
        type.IsNever ||
        type is UnionType { Types.Count: 0 } ||
        type is IntersectionType intersection && intersection.Types.Count > 0 && intersection.Types.All(IsNeverType);

    private static bool IsUnknownType(TsType type) =>
        type is PrimitiveType { DisplayName: "unknown" };

    // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
    // getIntersectionType preserves call signatures whose leading `this` parameters differ.
    // Callable object types with no distinct properties share a DisplayName, so include the
    // contextual signature receivers in their intersection identity as well.
    private static object DistinctIntersectionKey(TsType type) =>
        type switch
        {
            ObjectType obj when obj.CallSignatures.Any(static signature => signature.ContextualThisType is not null) =>
                (DistinctKey(type), "callable", string.Join("\u001f", obj.CallSignatures.Select(
                    static signature => signature.ContextualThisType?.DisplayName ?? string.Empty))),
            _ => DistinctKey(type),
        };

    public IReadOnlyList<TsType> Types { get; }

    public string? AliasDisplayName { get; internal set; }

    // The cached key snapshots every mutable field it reads (constituent instantiation
    // identities and anonymous-object alias names), so it is reused only while those
    // snapshots still match. The entry itself is immutable and replaced atomically.
    internal object? ComparisonKeyCache;

    public override string DisplayName => AliasDisplayName ?? string.Join(" & ", Types.Select(static type => type.DisplayName));

    public override bool IsAny => Types.Count == 1 && Types[0].IsAny;

    public override bool IsNever => Types.Count == 1 && Types[0].IsNever;

    public override bool IsObjectLike => Types.Any(static type => type.IsObjectLike);

    private static bool IsEmptyObjectType(TsType type) =>
        type is ObjectType { Name: null, IndexValueType: null, ArrayElementType: null, IsArrayDerived: false } obj &&
        obj.IndexSignatures.Count == 0 && obj.CallSignatures.Count == 0 && obj.ConstructSignatures.Count == 0 && obj.Properties.Count == 0;

    private static TypeFlags GetClassificationFlags(TsType type) =>
        TypeFlagsClassifier.GetFlags(type is NoInferType noInfer ? noInfer.Inner : type);
}

public sealed record TsProperty(
    string Name,
    TsType Type,
    bool IsOptional,
    bool IsReadonly,
    string? DeclarationName = null,
    TextSpan? NameSpan = null,
    TextSpan? TypeSpan = null,
    CheckFlags CheckFlags = CheckFlags.None,
    SyntaxNode? Declaration = null,
    bool IsObjectLiteralDirectProperty = false,
    bool IsSymbolKey = false,
    bool IsMethod = false,
    TsType? WriteType = null,
    // Provenance: pinned typescript-go internal/checker/utilities.go compareSymbolsWorker
    // orders merged symbols by Symbol.Declarations[0]. Declaration stays the accessor-kind
    // source (a getter for a get/set pair), while FirstDeclaration preserves the earliest
    // source declaration for spread ordering when accessors merge.
    SyntaxNode? FirstDeclaration = null)
{
    private sealed record KeyStorage(TsPropertyKey Key, TsType? SymbolKeyType);

    // Most properties use their string Name as the key. Keep that hot case compact and store
    // symbol/unique-symbol identity only when it actually differs from the display name.
    private object? _keyStorage;

    internal TsPropertyKey Key
    {
        get => _keyStorage switch
        {
            string explicitName => TsPropertyKey.Named(explicitName),
            KeyStorage storage => storage.Key,
            _ => IsSymbolKey ? TsPropertyKey.Symbol(Name) : TsPropertyKey.Named(Name),
        };
        init
        {
            if (value.Kind == TsPropertyKeyKind.String)
            {
                _keyStorage = !IsSymbolKey && string.Equals(value.Value, Name, StringComparison.Ordinal)
                    ? null
                    : value.Value;
                return;
            }

            if (IsSymbolKey &&
                value.Kind == TsPropertyKeyKind.Symbol &&
                string.Equals(value.Value, Name, StringComparison.Ordinal))
            {
                _keyStorage = null;
                return;
            }

            _keyStorage = new KeyStorage(value, null);
        }
    }

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getPropertyOfTypeEx / getPropertyOfObjectType index resolved.members by symbol
    // name. TsProperty.Name is display-oriented (a unique-symbol property displays as
    // "[sym]"), so a name-based lookup only accepts string and well-known-symbol keys.
    internal bool MatchesName(string name) =>
        Name == name &&
        Key.Kind is TsPropertyKeyKind.String or TsPropertyKeyKind.Symbol;

    /// <summary>
    /// Evaluated key type for computed unique-symbol properties. Keeping this type lets
    /// <c>keyof</c> and mapped types project the original unique-symbol literal instead of a
    /// coarse <c>symbol</c> or a colliding string-literal name.
    /// </summary>
    internal TsType? SymbolKeyType
    {
        get => (_keyStorage as KeyStorage)?.SymbolKeyType;
        init
        {
            var key = Key;
            if (value is null && key.Kind == TsPropertyKeyKind.String)
            {
                _keyStorage = !IsSymbolKey && string.Equals(key.Value, Name, StringComparison.Ordinal)
                    ? null
                    : key.Value;
                return;
            }

            if (value is null &&
                IsSymbolKey &&
                key.Kind == TsPropertyKeyKind.Symbol &&
                string.Equals(key.Value, Name, StringComparison.Ordinal))
            {
                _keyStorage = null;
                return;
            }

            _keyStorage = new KeyStorage(key, value);
        }
    }

    /// <summary>
    /// Evaluated type of a computed property name when the property originates from a class
    /// member. Provenance: pinned typescript-go internal/checker/checker.go lateBindMember /
    /// hasLateBindableIndexSignature; the fallback checker uses this to distinguish resolved
    /// late-bound members from genuinely missing index accesses.
    /// </summary>
    internal TsType? ComputedNameType { get; init; }
}

public sealed record IndexSignatureType(
    TsType KeyType,
    TsType ValueType,
    bool IsReadonly = false,
    string ParameterName = "x")
{
    // Provenance: pinned TypeScript 5848bc5157b22ff7f4e3369f4645a514a433b15f,
    // src/compiler/checker.ts getIndexInfosOfIndexSymbol uses forEachType on the
    // index parameter type. Flatten union constituents into separate index signatures
    // while preserving the original value, readonly flag, and parameter name.
    internal void AddExpandedIndexSignatures(List<IndexSignatureType> target, int depth = 0)
    {
        var keyType = TypeRelations.Materialize(KeyType);
        if (depth < 16 && keyType is UnionType { Types.Count: > 0 } union)
        {
            foreach (var member in union.Types)
            {
                (this with { KeyType = member }).AddExpandedIndexSignatures(target, depth + 1);
            }

            return;
        }

        target.Add(depth == 0 ? this : this with { KeyType = keyType });
    }
}

public sealed class ObjectType : TsType
{
    private readonly Func<IReadOnlyList<TsProperty>>? _propertyResolver;
    private readonly Func<string, TsProperty?>? _propertyLookup;
    private readonly object? _dynamicPropertiesLock;
    private List<TsProperty>? _dynamicProperties;
    private IReadOnlyList<TsProperty>? _properties;
    [ThreadStatic]
    private static HashSet<ObjectType>? t_resolvingProperties;
    [ThreadStatic]
    private static HashSet<ObjectType>? t_displayingObjects;
    private readonly IReadOnlyDictionary<string, TsType>? _typeArguments;
    private IReadOnlyList<ConstructorType>? _constructSignatures;
    private IReadOnlyList<FunctionType>? _callSignatures;
    private IReadOnlyList<IndexSignatureType>? _indexSignatures;
    private readonly IReadOnlyList<IndexSignatureType>? _explicitIndexSignatures;
    private readonly Func<IReadOnlyList<IndexSignatureType>>? _indexSignatureResolver;
    private readonly Func<IReadOnlyList<FunctionType>>? _callSignatureResolver;
    private readonly Func<IReadOnlyList<ConstructorType>>? _constructSignatureResolver;
    private readonly Func<IReadOnlyList<TsType>>? _baseTypeResolver;
    private readonly Func<bool?>? _hasDeclaredMembersResolver;
    private readonly Func<bool?>? _classBaseConstructableResolver;
    private readonly Func<bool?>? _containsPolymorphicThisResolver;
    private object? _lazyInterfaceMemberResolver;
    private IReadOnlyList<TsType>? _baseTypes;
    private bool? _hasDeclaredMembers;
    private bool? _classBaseConstructable;
    private bool? _containsPolymorphicThis;

    internal sbyte RelationThisBindState { get; set; }

    internal Dictionary<string, TsType>? RelationBoundPropertyTypes { get; set; }

    // Synthetic polymorphic-this receivers are distinct ObjectType instances for each
    // interface resolution, but keys must use the owning interface instantiation so
    // semantically identical receivers do not create unbounded cache entries.
    internal (object Definition, string Name, IReadOnlyList<TsType> Arguments)? InstantiationKeyIdentity { get; set; }

    /// <summary>
    /// Synthetic callable object holding an overloaded method/property's signatures.
    /// Its name is the property name and it is not a receiver for polymorphic <c>this</c>.
    /// </summary>
    internal bool IsSyntheticOverloadHolder { get; init; }

    internal Func<TsType?>? ProvisionalKeyOfTypeResolver { get; init; }

    /// <summary>
    /// True for the constructor-side value type of a class declaration or class expression.
    /// Provenance: pinned typescript-go internal/binder/binder.go bindClassLikeDeclaration
    /// attaches an explicit <c>prototype</c> symbol to both class declarations and class
    /// expressions; ordinary object types with construct signatures (interfaces and type
    /// literals) do not receive that member and fall back to Function/NewableFunction instead.
    /// </summary>
    internal bool IsClassConstructorValue { get; init; }

    /// <summary>True for an object type produced directly from an object literal expression.</summary>
    internal bool IsFreshLiteral { get; init; }

    /// <summary>
    /// Mirrors pinned typescript-go <c>ObjectFlagsObjectLiteral</c>: true only while the type still
    /// denotes the object-literal result itself. Widening produces a new anonymous type and clears it.
    /// </summary>
    internal bool OriginatesFromObjectLiteral { get; init; }

    /// <summary>
    /// True for the anonymous shape synthesized from a destructuring binding pattern as its
    /// initializer's contextual type. Unspecified leaves are represented by <c>any</c>, matching
    /// pinned typescript-go <c>nonInferrableAnyType</c>, while the container has object-literal
    /// propagation flags. Keep this boundary separate from named interfaces whose members happen
    /// to contain <c>any</c>.
    /// </summary>
    internal bool IsBindingPatternContextualType { get; init; }

    /// <summary>True when a fresh object literal contains a spread assignment.</summary>
    internal bool ContainsSpread { get; init; }

    /// <summary>True for the synthesized type of a JSX attributes object.</summary>
    internal bool IsJsxAttributes { get; init; }

    /// <summary>
    /// True for the empty anonymous object produced when non-null asserting or removing
    /// nullishness from <c>unknown</c>. The pinned checker keeps a distinct
    /// unknownEmptyObjectType so the <c>in</c> RHS primitive check can emit TS2638 even
    /// though the type is structurally assignable to <c>object</c>.
    /// </summary>
    internal bool IsUnknownEmptyObject { get; init; }

    /// <summary>
    /// True when this object is the resolved form of a mapped type. The distinction matters for
    /// key-set relations under <c>NoIndexSignatures</c>: a mapped string index contributes its
    /// numeric key counterpart, while an explicit string index signature does not.
    /// </summary>
    internal bool IsMaterializedMappedType { get; init; }

    public ObjectType(
        string? name,
        Func<IReadOnlyList<TsProperty>>? propertyResolver = null,
        IReadOnlyDictionary<string, TsType>? typeArguments = null,
        TsType? indexValueType = null,
        IReadOnlyList<ConstructorType>? constructSignatures = null,
        IReadOnlyList<FunctionType>? callSignatures = null,
        TsType? arrayElementType = null,
        bool isArrayDerived = false,
        string? aliasDisplayName = null,
        IReadOnlyList<IndexSignatureType>? indexSignatures = null,
        Func<IReadOnlyList<IndexSignatureType>>? indexSignatureResolver = null,
        Func<IReadOnlyList<FunctionType>>? callSignatureResolver = null,
        Func<IReadOnlyList<ConstructorType>>? constructSignatureResolver = null,
        Func<string, TsProperty?>? propertyLookup = null,
        Func<IReadOnlyList<TsType>>? baseTypeResolver = null,
        Func<bool?>? hasDeclaredMembersResolver = null,
        Func<bool?>? classBaseConstructableResolver = null,
        Func<bool?>? containsPolymorphicThisResolver = null)
    {
        Name = name;
        _propertyResolver = propertyResolver;
        _propertyLookup = propertyLookup;
        _dynamicPropertiesLock = propertyLookup is null ? null : new object();
        _typeArguments = typeArguments;
        IndexValueType = indexValueType;
        _constructSignatures = constructSignatures;
        _callSignatures = callSignatures;
        ArrayElementType = arrayElementType;
        IsArrayDerived = isArrayDerived;
        AliasDisplayName = aliasDisplayName;
        _explicitIndexSignatures = indexSignatures;
        _indexSignatureResolver = indexSignatureResolver;
        _callSignatureResolver = callSignatureResolver;
        _constructSignatureResolver = constructSignatureResolver;
        _baseTypeResolver = baseTypeResolver;
        _hasDeclaredMembersResolver = hasDeclaredMembersResolver;
        _classBaseConstructableResolver = classBaseConstructableResolver;
        _containsPolymorphicThisResolver = containsPolymorphicThisResolver;
    }

    internal static ObjectType CreateWithResolvedProperties(IReadOnlyList<TsProperty> properties)
    {
        var result = new ObjectType(
            null,
            constructSignatures: [],
            callSignatures: [],
            indexSignatures: []);
        result._properties = properties;
        return result;
    }

    public string? Name { get; }

    internal bool HasDynamicPropertyLookup => _propertyLookup is not null;

    public string? AliasDisplayName { get; internal set; }

    public IReadOnlyDictionary<string, TsType>? TypeArguments => _typeArguments;

    private TypeSymbol? _genericSymbol;

    internal TypeSymbol? GenericSymbol
    {
        get => _genericSymbol;
        set
        {
            _genericSymbol = value;
            if (value is ClassSymbol classSymbol)
            {
                TypeRelations.RegisterClassSymbol(classSymbol);
            }
        }
    }

    internal IReadOnlyList<TsType>? GenericArguments { get; set; }

    // Lightweight lexical identity for class-expression instances. Unlike GenericSymbol,
    // this never registers the synthetic ClassSymbol or resolves its declaration Type, which
    // could not see type parameters captured from an outer function or class.
    internal ClassSymbol? ClassExpressionSymbol { get; init; }

    // Interfaces opt into one lazily materialized resolver instead of allocating a local
    // closure and seven delegates for every instantiated ObjectType.
    internal object? LazyInterfaceMemberResolver
    {
        get => _lazyInterfaceMemberResolver;
        init => _lazyInterfaceMemberResolver = value;
    }

    private IObjectMemberResolver? GetOrCreateMemberResolver()
    {
        var pending = _lazyInterfaceMemberResolver;
        if (pending is IObjectMemberResolver resolver)
        {
            return resolver;
        }

        if (pending is InterfaceSymbol owner)
        {
            resolver = owner.CreateObjectMemberResolver(this);
            _lazyInterfaceMemberResolver = resolver;
            return resolver;
        }

        return null;
    }

    internal IReadOnlyList<TsType>? GetBaseTypesForRelation()
    {
        if (_baseTypes is not null)
        {
            return _baseTypes;
        }

        var memberResolver = GetOrCreateMemberResolver();
        if (memberResolver is null && _baseTypeResolver is null)
        {
            return _baseTypes = [];
        }

        var resolved = memberResolver is not null
            ? memberResolver.BaseTypes
            : _baseTypeResolver!();
        if (ReferenceEquals(resolved, ProvisionalTypeList<TsType>.Instance))
        {
            return null;
        }

        return _baseTypes = resolved;
    }

    internal bool? HasDeclaredMembersForRelation()
    {
        if (_hasDeclaredMembers is { } known)
        {
            return known;
        }

        var memberResolver = GetOrCreateMemberResolver();
        if (memberResolver is null && _hasDeclaredMembersResolver is null)
        {
            return _hasDeclaredMembers = false;
        }

        var resolved = memberResolver is not null
            ? memberResolver.HasDeclaredMembers
            : _hasDeclaredMembersResolver!();
        if (resolved is not null)
        {
            _hasDeclaredMembers = resolved;
        }

        return resolved;
    }

    internal bool? HasConstructableClassBaseForRelation()
    {
        if (_classBaseConstructable is { } known)
        {
            return known;
        }

        if (_classBaseConstructableResolver is null)
        {
            return _classBaseConstructable = false;
        }

        var resolved = _classBaseConstructableResolver();
        if (resolved is not null)
        {
            _classBaseConstructable = resolved;
        }

        return resolved;
    }

    internal bool? ContainsPolymorphicThisForMembers()
    {
        if (_containsPolymorphicThis is { } known)
        {
            return known;
        }

        var memberResolver = GetOrCreateMemberResolver();
        if (memberResolver is null && _containsPolymorphicThisResolver is null)
        {
            return _containsPolymorphicThis = false;
        }

        var resolved = memberResolver is not null
            ? memberResolver.ContainsPolymorphicThis
            : _containsPolymorphicThisResolver!();
        if (resolved is not null)
        {
            _containsPolymorphicThis = resolved;
        }

        return resolved;
    }

    public TsType? IndexValueType { get; internal set; }

    /// <summary>Element type when a class extends Array&lt;T&gt; or ReadonlyArray&lt;T&gt;.</summary>
    public TsType? ArrayElementType { get; }

    public bool IsArrayDerived { get; }

    public IReadOnlyList<ConstructorType> ConstructSignatures =>
        GetOrCacheGuarded(
            ref _constructSignatures,
            _constructSignatureResolver,
            GetOrCreateMemberResolver(),
            static resolver => resolver.ConstructSignatures);

    internal IReadOnlyList<ConstructorType>? CachedConstructSignatures => _constructSignatures;

    public IReadOnlyList<FunctionType> CallSignatures =>
        GetOrCacheGuarded(
            ref _callSignatures,
            _callSignatureResolver,
            GetOrCreateMemberResolver(),
            static resolver => resolver.CallSignatures);

    public IReadOnlyList<IndexSignatureType> IndexSignatures
    {
        get
        {
            if (_indexSignatures is not null)
            {
                return _indexSignatures;
            }

            if (_explicitIndexSignatures is not null)
            {
                return _indexSignatures = NormalizeIndexSignatures(_explicitIndexSignatures);
            }

            var memberResolver = GetOrCreateMemberResolver();
            if (memberResolver is not null || _indexSignatureResolver is not null)
            {
                var resolved = GetOrCacheGuarded(
                    ref _indexSignatures,
                    _indexSignatureResolver,
                    memberResolver,
                    static resolver => resolver.IndexSignatures);
                if (ReferenceEquals(resolved, ProvisionalTypeList<IndexSignatureType>.Instance))
                {
                    return resolved;
                }

                var normalized = NormalizeIndexSignatures(resolved);
                return ReferenceEquals(normalized, resolved)
                    ? resolved
                    : _indexSignatures = normalized;
            }

            if (MappedIntersectionSource is null && IndexValueType is { } indexValueType)
            {
                return _indexSignatures = [new IndexSignatureType(PrimitiveType.String, indexValueType)];
            }

            return _indexSignatures = [];
        }
    }

    /// <summary>
    /// Returns the resolved index-signature table, or asks an interface symbol to resolve
    /// its declared index signatures when a recursive member query returned the provisional
    /// sentinel. A null result means the table is still genuinely unavailable and callers
    /// must defer the relation instead of treating it as an empty table.
    /// </summary>
    internal IReadOnlyList<IndexSignatureType>? GetProvisionalIndexSignatures()
    {
        var signatures = IndexSignatures;
        if (!ReferenceEquals(signatures, ProvisionalTypeList<IndexSignatureType>.Instance))
        {
            return signatures;
        }

        return GenericSymbol is InterfaceSymbol interfaceSymbol
            ? interfaceSymbol.TryGetProvisionalIndexSignatures(TypeArguments)
            : null;
    }

    /// <summary>
    /// Returns declared property shells while this object's full member table is being
    /// resolved reentrantly. The shells preserve names, keys and optionality; callers must
    /// use GetProperty when they need the resolved type of an existing member.
    /// </summary>
    internal IReadOnlyList<TsProperty>? GetProvisionalRelationProperties()
    {
        var properties = Properties;
        if (!ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
        {
            return properties;
        }

        return GenericSymbol is InterfaceSymbol interfaceSymbol
            ? interfaceSymbol.TryGetProvisionalRelationProperties(TypeArguments)
            : null;
    }

    internal TsType? GetProvisionalKeyOfType()
    {
        if (!ReferenceEquals(Properties, ProvisionalTypeList<TsProperty>.Instance))
        {
            return TypeOperations.ResolveKeyOf(new KeyOfType(this));
        }

        if (ProvisionalKeyOfTypeResolver is { } resolver)
        {
            return resolver();
        }

        return GenericSymbol is InterfaceSymbol interfaceSymbol
            ? interfaceSymbol.TryGetProvisionalKeyOfType(TypeArguments)
            : null;
    }

    /// <summary>
    /// Returns declared call signatures while this object's full member table is being
    /// resolved reentrantly, or null when no provisional interface table is available.
    /// </summary>
    internal IReadOnlyList<FunctionType>? GetProvisionalCallSignatures()
    {
        var signatures = CallSignatures;
        if (!ReferenceEquals(signatures, ProvisionalTypeList<FunctionType>.Instance))
        {
            return signatures;
        }

        return GenericSymbol is InterfaceSymbol interfaceSymbol
            ? interfaceSymbol.TryGetProvisionalCallSignatures(TypeArguments)
            : null;
    }

    /// <summary>
    /// Returns declared construct signatures while this object's full member table is being
    /// resolved reentrantly, or null when no provisional interface table is available.
    /// </summary>
    internal IReadOnlyList<ConstructorType>? GetProvisionalConstructSignatures()
    {
        var signatures = ConstructSignatures;
        if (!ReferenceEquals(signatures, ProvisionalTypeList<ConstructorType>.Instance))
        {
            return signatures;
        }

        return GenericSymbol is InterfaceSymbol interfaceSymbol
            ? interfaceSymbol.TryGetProvisionalConstructSignatures(TypeArguments)
            : null;
    }

    private static IReadOnlyList<IndexSignatureType> NormalizeIndexSignatures(
        IReadOnlyList<IndexSignatureType> signatures)
    {
        if (signatures.Count == 0 ||
            ReferenceEquals(signatures, ProvisionalTypeList<IndexSignatureType>.Instance))
        {
            return signatures;
        }

        List<IndexSignatureType>? normalized = null;
        for (var i = 0; i < signatures.Count; i++)
        {
            var signature = signatures[i];
            var materializedKeyType = TypeRelations.Materialize(signature.KeyType);
            if (normalized is null)
            {
                if (materializedKeyType is not UnionType { Types.Count: > 0 })
                {
                    continue;
                }

                normalized = new List<IndexSignatureType>(signatures.Count + 1);
                for (var previous = 0; previous < i; previous++)
                {
                    normalized.Add(signatures[previous]);
                }
            }

            signature.AddExpandedIndexSignatures(normalized);
        }

        return normalized ?? signatures;
    }

    public TsType? GetIndexValueType(TsType keyType)
    {
        if (IndexValueResolver is not null && IndexValueResolver(keyType) is { } resolved)
        {
            return resolved;
        }

        var indexSignatures = GetProvisionalIndexSignatures();
        if (indexSignatures is not null &&
            TypeRelations.FindApplicableIndexSignature(indexSignatures, keyType) is { } applicable)
        {
            return applicable.ValueType;
        }

        return MappedIntersectionSource is null ? IndexValueType : null;
    }

    internal bool HasIndexSignatureFor(TsType keyType)
    {
        var materializedKeyType = TypeRelations.Materialize(keyType);
        if (materializedKeyType is UnionType union)
        {
            return union.Types.Count > 0 &&
                union.Types.All(member => HasIndexSignatureFor(member));
        }

        foreach (var signature in IndexSignatures)
        {
            if (MatchesIndexKey(materializedKeyType, signature.KeyType))
            {
                return true;
            }
        }

        return false;
    }

    internal Func<TsType, TsType?>? IndexValueResolver { get; init; }

    internal bool IsUnresolvedMappedProxy { get; init; }

    /// <summary>
    /// True for the contextual object synthesized for an object literal from a generic
    /// homomorphic mapped type whose source is still an unfixed inference variable.
    /// </summary>
    internal bool IsContextualMappedObject { get; init; }

    internal TsType? UnresolvedMappedKeyConstraint { get; init; }

    /// <summary>
    /// Generic mapped type whose unresolved members this proxy stands for. Upstream resolves
    /// mapped members lazily on the mapped type itself, so relations must retain the original
    /// mapped declaration for key-constraint and template comparisons.
    /// </summary>
    internal MappedType? SourceMappedType { get; init; }

    /// <summary>
    /// Original intersection represented by an object view for a generic mapped intersection.
    /// The view supplies contextual property lookup and generic indexed access without
    /// changing the intersection's relation and display semantics.
    /// </summary>
    internal IntersectionType? MappedIntersectionSource { get; init; }

    private static bool MatchesIndexKey(TsType keyType, TsType indexKeyType)
        => TypeRelations.IsApplicableIndexType(keyType, indexKeyType);

    public override bool IsObjectLike => true;

    public IReadOnlyList<TsProperty> Properties
    {
        get
        {
            if (_properties is not null)
            {
                return _properties;
            }

            var resolving = t_resolvingProperties;
            if (resolving is not null && resolving.Contains(this))
            {
                return ProvisionalTypeList<TsProperty>.Instance;
            }

            resolving ??= t_resolvingProperties = new HashSet<ObjectType>(TypeRelations.TypeIdentityComparer.Instance);
            resolving.Add(this);
            try
            {
                var resolved = GetOrCreateMemberResolver() is { } memberResolver
                    ? memberResolver.Properties
                    : _propertyResolver?.Invoke() ?? [];
                if (ReferenceEquals(resolved, ProvisionalTypeList<TsProperty>.Instance))
                {
                    return resolved;
                }

                return _properties = IsArrayDerived && ArrayElementType is { } elementType
                    ? AddArrayDerivedMembers(resolved, elementType)
                    : resolved;
            }
            finally
            {
                resolving.Remove(this);
            }
        }
    }

    internal TsProperty? FindProperty(TsPropertyKey key)
    {
        var properties = Properties;
        if (!ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
        {
            for (var i = 0; i < properties.Count; i++)
            {
                if (properties[i].Key == key)
                {
                    return properties[i];
                }
            }
        }

        return null;
    }

    internal TsProperty? GetProperty(TsPropertyKey key)
    {
        var property = FindProperty(key);
        if (property is not null)
        {
            return property;
        }

        var isProvisional = ReferenceEquals(Properties, ProvisionalTypeList<TsProperty>.Instance);
        if (isProvisional &&
            GenericSymbol is InterfaceSymbol interfaceSymbol &&
            interfaceSymbol.TryGetProvisionalProperty(key, TypeArguments) is { } provisionalProperty)
        {
            return provisionalProperty;
        }

        if (key.Kind == TsPropertyKeyKind.UniqueSymbol)
        {
            return null;
        }

        if (_propertyLookup is null)
        {
            return null;
        }

        var found = _propertyLookup(key.Value);
        if (found is not null && found.Key == key)
        {
            if (!isProvisional)
            {
                AddDynamicProperty(found);
            }

            return found;
        }

        return null;
    }

    internal TsProperty? GetProperty(string name)
    {
        var properties = Properties;
        var isProvisional = ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance);
        TsProperty? wellKnownSymbol = null;
        if (!isProvisional)
        {
            for (var i = 0; i < properties.Count; i++)
            {
                var candidate = properties[i];
                if (candidate.Name != name)
                {
                    continue;
                }

                if (!candidate.IsSymbolKey)
                {
                    return candidate;
                }

                if (wellKnownSymbol is null && candidate.Key.Kind == TsPropertyKeyKind.Symbol)
                {
                    wellKnownSymbol = candidate;
                }
            }

            if (wellKnownSymbol is not null)
            {
                return wellKnownSymbol;
            }
        }
        else if (GenericSymbol is InterfaceSymbol interfaceSymbol &&
                 interfaceSymbol.TryGetProvisionalProperty(name, TypeArguments) is { } provisionalProperty &&
                 provisionalProperty.MatchesName(name))
        {
            // Provenance: pinned typescript-go internal/checker/checker.go
            // resolveObjectTypeMembers resolves member types lazily from the already-bound symbol
            // table.  A cyclic type query can inspect an interface while its members are still
            // resolving, so its declared and inherited member names remain visible without
            // caching placeholder types.  Genuine absent-property checks still fall through to
            // propertyLookup.
            return provisionalProperty;
        }

        if (_propertyLookup is null)
        {
            return null;
        }

        var property = _propertyLookup(name);
        if (property is not null &&
            (property.Key.Kind == TsPropertyKeyKind.String ||
             property.Key.Kind == TsPropertyKeyKind.Symbol) &&
            property.Name == name)
        {
            if (!isProvisional)
            {
                AddDynamicProperty(property);
            }

            return property;
        }

        return null;
    }

    private void AddDynamicProperty(TsProperty property)
    {
        lock (_dynamicPropertiesLock!)
        {
            var current = _properties ?? [];
            if (ReferenceEquals(current, ProvisionalTypeList<TsProperty>.Instance))
            {
                return;
            }

            for (var i = 0; i < current.Count; i++)
            {
                if (current[i].Key == property.Key)
                {
                    return;
                }
            }

            _dynamicProperties ??= new List<TsProperty>(current);
            _dynamicProperties.Add(property);
            _properties = _dynamicProperties.ToArray();
        }
    }

    private static IReadOnlyList<TsProperty> AddArrayDerivedMembers(
        IReadOnlyList<TsProperty> declared,
        TsType elementType) =>
        AddArrayDerivedMembers(declared, elementType, isReadonly: false);

    internal static IReadOnlyList<TsProperty> CreateArrayComparableProperties(
        TsType elementType,
        bool isReadonly) =>
        AddArrayDerivedMembers([], elementType, isReadonly);

    private static IReadOnlyList<TsProperty> AddArrayDerivedMembers(
        IReadOnlyList<TsProperty> declared,
        TsType elementType,
        bool isReadonly)
    {
        var names = declared.Select(static property => property.Name).ToHashSet(StringComparer.Ordinal);
        var properties = new List<TsProperty>(declared);
        var arrayType = new ArrayType(elementType, isReadonly);
        var optionalElement = new UnionType([elementType, PrimitiveType.Undefined]);

        void Add(string name, TsType type, bool isReadonly = false)
        {
            if (names.Add(name))
            {
                properties.Add(new TsProperty(name, type, false, isReadonly));
            }
        }

        FunctionType Callback(TsType resultType) => new(
            [
                new ParameterType("value", elementType, false, false),
                new ParameterType("index", PrimitiveType.Number, false, false),
                new ParameterType("array", arrayType, false, false),
            ],
            resultType);

        Add("length", PrimitiveType.Number, isReadonly: true);
        if (!isReadonly)
        {
            Add("push", new FunctionType(
                [new ParameterType("items", new ArrayType(elementType), false, true)],
                PrimitiveType.Number));
            Add("pop", new FunctionType([], optionalElement));
            Add("shift", new FunctionType([], optionalElement));
            Add("unshift", new FunctionType(
                [new ParameterType("items", new ArrayType(elementType), false, true)],
                PrimitiveType.Number));
        }

        Add("slice", new FunctionType(
            [
                new ParameterType("start", PrimitiveType.Number, true, false),
                new ParameterType("end", PrimitiveType.Number, true, false),
            ],
            new ArrayType(elementType)));
        Add("concat", new FunctionType(
            [new ParameterType("items", new ArrayType(PrimitiveType.Any), false, true)],
            new ArrayType(elementType)));
        if (!isReadonly)
        {
            Add("reverse", new FunctionType([], new ArrayType(elementType)));
            Add("sort", new FunctionType(
                [new ParameterType("compareFn", new FunctionType(
                    [
                        new ParameterType("a", elementType, false, false),
                        new ParameterType("b", elementType, false, false),
                    ],
                    PrimitiveType.Number), true, false)],
                new ArrayType(elementType)));
            Add("splice", new FunctionType(
                [
                    new ParameterType("start", PrimitiveType.Number, false, false),
                    new ParameterType("deleteCount", PrimitiveType.Number, true, false),
                    new ParameterType("items", new ArrayType(elementType), false, true),
                ],
                new ArrayType(elementType)));
        }

        Add("every", new FunctionType(
            [
                new ParameterType("predicate", Callback(PrimitiveType.Unknown), false, false),
                new ParameterType("thisArg", PrimitiveType.Any, true, false),
            ],
            PrimitiveType.Boolean));
        Add("some", new FunctionType(
            [
                new ParameterType("predicate", Callback(PrimitiveType.Unknown), false, false),
                new ParameterType("thisArg", PrimitiveType.Any, true, false),
            ],
            PrimitiveType.Boolean));
        Add("forEach", new FunctionType(
            [
                new ParameterType("callbackfn", Callback(PrimitiveType.Void), false, false),
                new ParameterType("thisArg", PrimitiveType.Any, true, false),
            ],
            PrimitiveType.Void));
        Add("filter", new FunctionType(
            [
                new ParameterType("predicate", Callback(PrimitiveType.Unknown), false, false),
                new ParameterType("thisArg", PrimitiveType.Any, true, false),
            ],
            new ArrayType(elementType)));
        Add("map", CreateArrayMapFunction(elementType, arrayType, "map"));
        Add("flatMap", CreateArrayMapFunction(elementType, arrayType, "flatMap"));
        Add("find", new FunctionType(
            [
                new ParameterType("predicate", Callback(PrimitiveType.Unknown), false, false),
                new ParameterType("thisArg", PrimitiveType.Any, true, false),
            ],
            optionalElement));
        Add("findIndex", new FunctionType(
            [
                new ParameterType("predicate", Callback(PrimitiveType.Unknown), false, false),
                new ParameterType("thisArg", PrimitiveType.Any, true, false),
            ],
            PrimitiveType.Number));
        Add("indexOf", new FunctionType(
            [
                new ParameterType("searchElement", elementType, false, false),
                new ParameterType("fromIndex", PrimitiveType.Number, true, false),
            ],
            PrimitiveType.Number));
        Add("includes", new FunctionType(
            [
                new ParameterType("searchElement", elementType, false, false),
                new ParameterType("fromIndex", PrimitiveType.Number, true, false),
            ],
            PrimitiveType.Boolean));
        Add("join", new FunctionType(
            [new ParameterType("separator", PrimitiveType.String, true, false)],
            PrimitiveType.String));
        Add("at", new FunctionType(
            [new ParameterType("index", PrimitiveType.Number, false, false)],
            optionalElement));
        Add("reduce", CreateArrayReduceFunction(elementType, arrayType, "reduce"));
        Add("reduceRight", CreateArrayReduceFunction(elementType, arrayType, "reduceRight"));

        return properties;
    }

    private static FunctionType CreateArrayMapFunction(TsType elementType, TsType arrayType, string name)
    {
        var resultParameter = new TypeParameterType("U");
        var callback = new FunctionType(
            [
                new ParameterType("value", elementType, false, false),
                new ParameterType("index", PrimitiveType.Number, false, false),
                new ParameterType("array", arrayType, false, false),
            ],
            resultParameter);
        return new FunctionType(
            [
                new ParameterType("callbackfn", callback, false, false),
                new ParameterType("thisArg", PrimitiveType.Any, true, false),
            ],
            new ArrayType(resultParameter),
            name,
            typeParameters: [resultParameter]);
    }

    private static FunctionType CreateArrayReduceFunction(TsType elementType, TsType arrayType, string name)
    {
        var accumulatorParameter = new TypeParameterType("U", elementType);
        var callback = new FunctionType(
            [
                new ParameterType("previousValue", accumulatorParameter, false, false),
                new ParameterType("currentValue", elementType, false, false),
                new ParameterType("currentIndex", PrimitiveType.Number, false, false),
                new ParameterType("array", arrayType, false, false),
            ],
            accumulatorParameter);
        return new FunctionType(
            [
                new ParameterType("callbackfn", callback, false, false),
                new ParameterType("initialValue", accumulatorParameter, true, false),
            ],
            accumulatorParameter,
            name,
            typeParameters: [accumulatorParameter]);
    }

    private static IReadOnlyList<T> GetOrCache<T>(ref IReadOnlyList<T>? cache, Func<IReadOnlyList<T>>? resolver)
    {
        if (cache is not null)
        {
            return cache;
        }

        var resolved = resolver?.Invoke() ?? [];
        if (ReferenceEquals(resolved, ProvisionalTypeList<T>.Instance))
        {
            return resolved;
        }

        return cache = resolved;
    }

    private IReadOnlyList<T> GetOrCacheGuarded<T>(ref IReadOnlyList<T>? cache, Func<IReadOnlyList<T>>? resolver)
    {
        if (cache is not null)
        {
            return cache;
        }

        if (resolver is null)
        {
            return cache = [];
        }

        // Share the thread-static per-object active set with Properties so a lookup that
        // reenters any of the four member tables returns its non-cacheable provisional list.
        var resolving = t_resolvingProperties;
        if (resolving is not null && resolving.Contains(this))
        {
            return ProvisionalTypeList<T>.Instance;
        }

        resolving ??= t_resolvingProperties = new HashSet<ObjectType>(TypeRelations.TypeIdentityComparer.Instance);
        resolving.Add(this);
        try
        {
            return GetOrCache(ref cache, resolver);
        }
        finally
        {
            resolving.Remove(this);
        }
    }

    private IReadOnlyList<T> GetOrCacheGuarded<T>(
        ref IReadOnlyList<T>? cache,
        Func<IReadOnlyList<T>>? resolver,
        IObjectMemberResolver? memberResolver,
        Func<IObjectMemberResolver, IReadOnlyList<T>> memberSelector)
    {
        if (cache is not null)
        {
            return cache;
        }

        if (resolver is null && memberResolver is null)
        {
            return cache = [];
        }

        var resolving = t_resolvingProperties;
        if (resolving is not null && resolving.Contains(this))
        {
            return ProvisionalTypeList<T>.Instance;
        }

        resolving ??= t_resolvingProperties = new HashSet<ObjectType>(TypeRelations.TypeIdentityComparer.Instance);
        resolving.Add(this);
        try
        {
            var resolved = memberResolver is not null
                ? memberSelector(memberResolver)
                : resolver!.Invoke();
            if (ReferenceEquals(resolved, ProvisionalTypeList<T>.Instance))
            {
                return resolved;
            }

            return cache = resolved;
        }
        finally
        {
            resolving.Remove(this);
        }
    }

    public override string DisplayName
    {
        get
        {
            if (AliasDisplayName is not null)
            {
                return AliasDisplayName;
            }

            if (Name is not null)
            {
                return Name;
            }

            var active = t_displayingObjects ??= new HashSet<ObjectType>(TypeRelations.TypeIdentityComparer.Instance);
            if (!active.Add(this))
            {
                return "{ ... }";
            }

            try
            {
                var properties = Properties;
                var signatures = IndexSignatures;
                if (properties.Count == 0)
                {
                    if (signatures.Count > 0)
                    {
                        return $"{{ {string.Join("; ", signatures.Select(static signature => FormatIndexSignature(signature)))}; }}";
                    }

                    if (IndexValueType is not null)
                    {
                        return $"{{ [x: string]: {IndexValueType.DisplayName}; }}";
                    }

                    if (CallSignatures.Count == 1 && ConstructSignatures.Count == 0)
                    {
                        return CallSignatures[0].DisplayName;
                    }

                    if (ConstructSignatures.Count == 1 && CallSignatures.Count == 0)
                    {
                        return FormatConstructSignature(ConstructSignatures[0]);
                    }

                    return "{}";
                }

                // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
                // internal/checker/nodebuilderimpl.go createTypeNodesFromResolvedType emits
                // index signatures before named properties in an anonymous type literal.
                var propertyText = string.Join("; ", properties.Select(static property => FormatProperty(property)));
                if (signatures.Count > 0)
                {
                    var signatureText = string.Join("; ", signatures.Select(static signature => FormatIndexSignature(signature)));
                    return $"{{ {signatureText}; {propertyText}; }}";
                }

                return $"{{ {propertyText}; }}";
            }
            finally
            {
                active.Remove(this);
            }
        }
    }

    private static string FormatIndexSignature(IndexSignatureType signature)
    {
        var parameterName = string.IsNullOrEmpty(signature.ParameterName) ? "x" : signature.ParameterName;
        return $"{(signature.IsReadonly ? "readonly " : string.Empty)}[{parameterName}: {signature.KeyType.DisplayName}]: {signature.ValueType.DisplayName}";
    }

    internal static string FormatConstructSignature(ConstructorType signature)
    {
        var typeParameters = signature.TypeParameters.Count == 0
            ? string.Empty
            : $"<{string.Join(", ", signature.TypeParameters.Select(static parameter => parameter.Name))}>";
        var parameters = string.Join(", ", signature.Parameters.Select(static parameter =>
            $"{(parameter.IsRest ? "..." : string.Empty)}{parameter.Name}{(parameter.IsOptional ? "?" : string.Empty)}: {parameter.Type.DisplayName}"));
        return $"new {typeParameters}({parameters}) => {signature.InstanceType.DisplayName}";
    }

    private static string FormatProperty(TsProperty property)
    {
        var typeName = property.Type.DisplayName;
        var readonlyPrefix = property.IsReadonly ? "readonly " : string.Empty;
        var propertyName = TypeRelations.FormatPropertyDisplayName(property);
        // Method declarations print as "m(): T", not as a function-valued property "m: () => T".
        if ((property.IsMethod || property.Declaration is MethodSignatureSyntax or MethodDeclarationSyntax) &&
            TypeRelations.Materialize(property.Type) is FunctionType method)
        {
            return $"{readonlyPrefix}{propertyName}{(property.IsOptional ? "?" : string.Empty)}{method.FormatMethodSignature()}";
        }

        if (!property.IsOptional)
        {
            return $"{readonlyPrefix}{propertyName}: {typeName}";
        }

        if (TypeRelations.StrictNullChecks &&
            !TypeRelations.ExactOptionalPropertyTypes &&
            !ContainsUndefined(property.Type, new HashSet<TsType>(ReferenceEqualityComparer.Instance)))
        {
            typeName += " | undefined";
        }

        return $"{readonlyPrefix}{propertyName}?: {typeName}";
    }

    private static bool ContainsUndefined(TsType rawType, HashSet<TsType> active)
    {
        var type = TypeRelations.Materialize(rawType);
        if (type is PrimitiveType { DisplayName: "undefined" or "any" or "unknown" })
        {
            return true;
        }

        if (!active.Add(type))
        {
            return false;
        }

        try
        {
            return type switch
            {
                UnionType union => union.Types.Any(member => ContainsUndefined(member, active)),
                _ => false,
            };
        }
        finally
        {
            active.Remove(type);
        }
    }
}

public enum TypePredicateKind
{
    This,
    Identifier,
    AssertsThis,
    AssertsIdentifier,
}

public sealed record TypePredicateInfo(
    string ParameterName,
    TsType AssertedType,
    TypePredicateKind Kind = TypePredicateKind.Identifier,
    bool HasAssertedType = true)
{
    public bool IsAsserts => Kind is TypePredicateKind.AssertsThis or TypePredicateKind.AssertsIdentifier;

    public bool IsAssertionCondition => IsAsserts && !HasAssertedType;

    public static TypePredicateInfo FromSyntax(TypePredicateSyntax predicate, TsType? assertedType)
    {
        var isThis = predicate.ParameterName.Value == "this";
        var kind = predicate.IsAsserts
            ? isThis ? TypePredicateKind.AssertsThis : TypePredicateKind.AssertsIdentifier
            : isThis ? TypePredicateKind.This : TypePredicateKind.Identifier;
        return new TypePredicateInfo(
            predicate.ParameterName.Value,
            assertedType ?? PrimitiveType.Unknown,
            kind,
            HasAssertedType: assertedType is not null);
    }
}

public sealed class FunctionType(
    IReadOnlyList<ParameterType> parameters,
    TsType returnType,
    string? name = null,
    IReadOnlyList<string>? typeParameterNames = null,
    IReadOnlyList<TypeParameterType>? typeParameters = null,
    TypePredicateInfo? typePredicate = null,
    string? aliasDisplayName = null,
    bool bivariantParameters = false,
    ParameterType? thisParameter = null,
    TsType? contextualThisType = null) : TsType
{
    public IReadOnlyList<ParameterType> Parameters { get; } = parameters;

    /// <summary>
    /// Optional signature-level `this` type. It is separate from the ordinary positional
    /// parameter list (upstream Signature.thisParameter) and does not participate in arity.
    /// </summary>
    public ParameterType? ThisParameter { get; } = thisParameter;

    /// <summary>
    /// Leading <c>this</c> parameter type declared by a contextual signature. Mirrors the
    /// receiver returned by pinned typescript-go <c>getContextualThisParameterType</c> before
    /// its <c>noImplicitThis || inJs</c> receiver fallback gate. Kept separate from
    /// <see cref="ThisParameter"/> so existing relation checks stay scoped to the already
    /// supported signature-relation path.
    /// </summary>
    public TsType? ContextualThisType { get; } = contextualThisType;

    public TsType ReturnType { get; } = returnType;

    public string? Name { get; } = name;

    public IReadOnlyList<TypeParameterType> TypeParameters { get; } = typeParameters ??
        (typeParameterNames ?? []).Select(static parameterName => new TypeParameterType(parameterName)).ToArray();

    public IReadOnlyList<string>? TypeParameterNames { get; } = typeParameterNames ??
        (typeParameters is null ? null : typeParameters.Select(static parameter => parameter.Name).ToArray());

    public TypePredicateInfo? TypePredicate { get; } = typePredicate;

    public string? AliasDisplayName { get; internal set; } = aliasDisplayName;

    /// <summary>
    /// True when this callable comes from method signature syntax (for example React's
    /// `EventHandler` indexed access). TypeScript compares method parameters bivariantly.
    /// </summary>
    public bool BivariantParameters { get; } = bivariantParameters;

    public override bool IsObjectLike => true;

    public override string DisplayName
    {
        get
        {
            if (AliasDisplayName is not null)
            {
                return AliasDisplayName;
            }

            return FormatSignature(" => ");
        }
    }

    internal string FormatMethodSignature() => FormatSignature(": ");

    private string FormatSignature(string separator)
    {
        IEnumerable<ParameterType> displayParameters = Parameters;
        if (ThisParameter is not null)
        {
            displayParameters = displayParameters.Prepend(ThisParameter);
        }

        var parameters = string.Join(", ", displayParameters.Select(static parameter =>
            $"{(parameter.IsRest ? "..." : string.Empty)}{parameter.Name}{(parameter.IsOptional ? "?" : string.Empty)}: {FormatParameterType(parameter)}"));
        var typeParameters = TypeParameters is { Count: > 0 }
            ? $"<{string.Join(", ", TypeParameters.Select(FormatTypeParameter))}>"
            : string.Empty;
        var returnDisplay = TypePredicate is { } predicate
            ? FormatTypePredicate(predicate)
            : ReturnType.DisplayName;
        return $"{typeParameters}({parameters}){separator}{returnDisplay}";
    }

    internal string FormatSignatureWith(Func<TsType, string> formatType, string separator)
    {
        IEnumerable<ParameterType> displayParameters = Parameters;
        if (ThisParameter is not null)
        {
            displayParameters = displayParameters.Prepend(ThisParameter);
        }

        var parameters = string.Join(", ", displayParameters.Select(parameter =>
            $"{(parameter.IsRest ? "..." : string.Empty)}{parameter.Name}{(parameter.IsOptional ? "?" : string.Empty)}: {FormatParameterType(parameter, formatType)}"));
        var typeParameters = TypeParameters is { Count: > 0 }
            ? $"<{string.Join(", ", TypeParameters.Select(parameter => FormatTypeParameter(parameter, formatType)))}>"
            : string.Empty;
        var returnDisplay = TypePredicate is { } predicate
            ? FormatTypePredicate(predicate, formatType)
            : formatType(ReturnType);
        return $"{typeParameters}({parameters}){separator}{returnDisplay}";
    }

    private static string FormatTypeParameter(
        TypeParameterType parameter,
        Func<TsType, string> formatType) =>
        parameter.ActualConstraint is null
            ? parameter.Name
            : $"{parameter.Name} extends {formatType(parameter.ActualConstraint)}";

    private static string FormatTypePredicate(
        TypePredicateInfo predicate,
        Func<TsType, string> formatType)
    {
        var name = predicate.Kind switch
        {
            TypePredicateKind.This or TypePredicateKind.AssertsThis => "this",
            _ => predicate.ParameterName,
        };
        var prefix = predicate.IsAsserts ? "asserts " : string.Empty;
        return predicate.HasAssertedType
            ? $"{prefix}{name} is {formatType(predicate.AssertedType)}"
            : $"{prefix}{name}";
    }

    private static string FormatParameterType(
        ParameterType parameter,
        Func<TsType, string> formatType)
    {
        if (parameter.IsOptional && TypeRelations.StrictNullChecks)
        {
            return formatType(parameter.ValueOptionalType);
        }

        if (parameter.IsOptional && parameter.Type is UnionType union &&
            union.Types.Any(static type => type is PrimitiveType { DisplayName: "undefined" }))
        {
            var nonUndefined = union.Types
                .Where(static type => type is not PrimitiveType { DisplayName: "undefined" })
                .ToArray();
            if (nonUndefined.Length == 1)
            {
                return formatType(nonUndefined[0]);
            }

            if (nonUndefined.Length > 1)
            {
                return formatType(new UnionType(nonUndefined.AsEnumerable()));
            }
        }

        return formatType(parameter.Type);
    }

    internal static string FormatTypePredicate(TypePredicateInfo predicate)
    {
        var name = predicate.Kind switch
        {
            TypePredicateKind.This or TypePredicateKind.AssertsThis => "this",
            _ => predicate.ParameterName,
        };
        var prefix = predicate.IsAsserts ? "asserts " : string.Empty;
        return predicate.HasAssertedType
            ? $"{prefix}{name} is {predicate.AssertedType.DisplayName}"
            : $"{prefix}{name}";
    }

    private static string FormatTypeParameter(TypeParameterType parameter) =>
        parameter.ActualConstraint is null ? parameter.Name : $"{parameter.Name} extends {parameter.ActualConstraint.DisplayName}";

    private static string FormatParameterType(ParameterType parameter)
    {
        if (parameter.IsOptional && TypeRelations.StrictNullChecks)
        {
            return parameter.ValueOptionalType.DisplayName;
        }

        if (parameter.IsOptional && parameter.Type is UnionType union &&
            union.Types.Any(static type => type is PrimitiveType { DisplayName: "undefined" }))
        {
            var nonUndefined = union.Types
                .Where(static type => type is not PrimitiveType { DisplayName: "undefined" })
                .ToArray();
            if (nonUndefined.Length == 1)
            {
                return nonUndefined[0].DisplayName;
            }

            if (nonUndefined.Length > 1)
            {
                return new UnionType(nonUndefined.AsEnumerable()).DisplayName;
            }
        }

        return parameter.Type.DisplayName;
    }
}

public sealed record ParameterType
{
    public ParameterType(string name, TsType type, bool isOptional, bool isRest)
    {
        Name = name;
        IsOptional = isOptional;
        IsRest = isRest;
        Type = isOptional && !isRest && IsValueOptionalParameterType(type) ? AddUndefined(type) : type;
    }

    public string Name { get; init; }

    public TsType Type { get; init; }

    public bool IsOptional { get; init; }

    public bool IsRest { get; init; }

    /// <summary>
    /// True when this parameter's declared type node is directly a literal type.
    /// Resolved-type checks misclassify type aliases and parenthesized literals, while
    /// pinned typescript-go getSignatureFromDeclaration sets SignatureFlagsHasLiteralTypes
    /// only when the parameter's syntax node kind is KindLiteralType.
    /// </summary>
    public bool HasLiteralTypeSyntax { get; init; }

    internal TsType ValueOptionalType =>
        IsOptional && !IsRest && IsValueOptionalParameterType(Type) ? AddUndefined(Type) : Type;

    private static bool IsValueOptionalParameterType(TsType type) => type switch
    {
        PrimitiveType => true,
        LiteralType or EnumType => true,
        UnionType union => union.Types.Any(IsValueOptionalParameterType) &&
            union.Types.All(static member => member is PrimitiveType or LiteralType or EnumType or ObjectType { Name: null }),
        _ => false,
    };

    private static TsType AddUndefined(TsType type)
    {
        if (type.IsAny || type is PrimitiveType { DisplayName: "unknown" or "undefined" } ||
            type is UnionType union && union.Types.Any(static member => member is PrimitiveType { DisplayName: "undefined" }))
        {
            return type;
        }

        return new UnionType(new[] { type, PrimitiveType.Undefined }.AsEnumerable());
    }
}

public sealed class ConstructorType(
    IReadOnlyList<ParameterType> parameters,
    TsType instanceType,
    string? name = null,
    IReadOnlyList<TypeParameterType>? typeParameters = null,
    bool isAbstract = false) : TsType
{
    public IReadOnlyList<ParameterType> Parameters { get; } = parameters;

    public TsType InstanceType { get; } = instanceType;

    public string? Name { get; } = name;

    public IReadOnlyList<TypeParameterType> TypeParameters { get; } = typeParameters ?? [];

    public bool IsAbstract { get; } = isAbstract;

    public override bool IsObjectLike => true;

    public override string DisplayName => $"new {(Name is null ? string.Empty : Name + " ")}({string.Join(", ", Parameters.Select(static parameter => $"{parameter.Name}: {parameter.Type.DisplayName}"))}) => {InstanceType.DisplayName}";
}

public sealed class TypeParameterType(
    string name,
    TsType? constraint = null,
    object? identity = null,
    bool displayConstraint = false,
    TsType? declaredConstraint = null,
    TsType? defaultType = null,
    TsType? displayedDeclaredConstraint = null,
    bool nonNullAsserted = false) : TsType
{
    public string Name { get; } = name;

    public TsType? Constraint { get; } = constraint;

    public object Identity { get; } = identity ?? new object();

    private object? _instantiationKeyIdentityOverride;

    // A substitution-like narrowing keeps the base parameter identity for type relations and
    // substitution, but must not share the base parameter's alias-instantiation cache key.
    // Provenance: pinned typescript-go internal/checker/checker.go getSubstitutionType gives
    // each (base, constraint) pair a distinct substitution type id.
    internal object GetInstantiationKeyIdentity() => _instantiationKeyIdentityOverride ?? Identity;

    private TypeParameterType PreserveInstantiationKeyIdentity(TypeParameterType copy)
    {
        copy._instantiationKeyIdentityOverride = _instantiationKeyIdentityOverride;
        return copy;
    }

    public bool DisplayConstraint { get; } = displayConstraint;

    public TsType? ActualConstraint { get; } = defaultType is not null ? declaredConstraint : declaredConstraint ?? constraint;

    public TsType? DeclaredConstraint { get; } = displayedDeclaredConstraint ?? (defaultType is not null ? declaredConstraint : declaredConstraint ?? constraint);

    public TsType? DefaultType { get; } = defaultType;

    /// <summary>
    /// Marks a type parameter whose value passed through a non-null assertion. The annotation must
    /// survive substitution: mapping <c>T</c> to <c>string | null</c> produces <c>string</c>,
    /// matching the checker's NonNullable&lt;T&gt; result rather than leaking the nullable mapping.
    /// </summary>
    public bool IsNonNullAsserted { get; } = nonNullAsserted;

    public override string DisplayName => IsNonNullAsserted
        ? $"NonNullable<{Name}>"
        : DisplayConstraint && Constraint is not null
            ? Constraint.DisplayName
            : Name;

    public TypeParameterType WithDeclaredConstraint(TsType? constraint) =>
        PreserveInstantiationKeyIdentity(new(Name, constraint, Identity, displayConstraint: false, declaredConstraint: constraint, nonNullAsserted: IsNonNullAsserted));

    public TypeParameterType WithDefaultMetadata(TsType? constraint, TsType? defaultType) =>
        PreserveInstantiationKeyIdentity(new(Name, constraint, Identity, displayConstraint: false, declaredConstraint: constraint, defaultType: defaultType, nonNullAsserted: IsNonNullAsserted));

    public TypeParameterType WithConstraintMetadata(TsType? constraint, TsType? actualConstraint, TsType? defaultType) =>
        PreserveInstantiationKeyIdentity(new(
            Name,
            constraint,
            Identity,
            displayConstraint: false,
            declaredConstraint: actualConstraint,
            defaultType: defaultType,
            displayedDeclaredConstraint: actualConstraint,
            nonNullAsserted: IsNonNullAsserted));

    public TypeParameterType WithConstraintParts(TsType? constraint, TsType? actualConstraint, TsType? defaultType, TsType? declaredConstraint = null) =>
        PreserveInstantiationKeyIdentity(new(Name, constraint, Identity, DisplayConstraint, actualConstraint, defaultType, declaredConstraint, IsNonNullAsserted));

    public TypeParameterType WithInferenceDefault() =>
        DefaultType is { } defaultType
            ? PreserveInstantiationKeyIdentity(new(Name, defaultType, Identity, displayConstraint: false, declaredConstraint: ActualConstraint, defaultType: defaultType, displayedDeclaredConstraint: DeclaredConstraint, nonNullAsserted: IsNonNullAsserted))
            : this;

    public TypeParameterType WithConstraint(TsType? constraint) =>
        PreserveInstantiationKeyIdentity(new(
            Name,
            constraint,
            Identity,
            DisplayConstraint && constraint is not null,
            constraint,
            DefaultType,
            DisplayConstraint ? DeclaredConstraint : constraint,
            IsNonNullAsserted));

    public TypeParameterType Narrow(TsType constraint)
    {
        if (ReferenceEquals(Constraint, constraint))
        {
            return this;
        }

        var narrowed = new TypeParameterType(
            Name,
            constraint,
            Identity,
            displayConstraint: true,
            declaredConstraint: constraint,
            defaultType: DefaultType,
            displayedDeclaredConstraint: DeclaredConstraint,
            nonNullAsserted: IsNonNullAsserted);
        narrowed._instantiationKeyIdentityOverride = new object();
        return narrowed;
    }

    public TypeParameterType WithNonNullAssertion() =>
        IsNonNullAsserted
            ? this
            : PreserveInstantiationKeyIdentity(new(Name, Constraint, Identity, DisplayConstraint, ActualConstraint, DefaultType, DeclaredConstraint, nonNullAsserted: true));
}

/// <summary>
/// Type target for a generic rest parameter whose declared type parameter is constrained
/// to an array, for example <c>...values: T</c> with <c>T extends any[]</c>. Before
/// inference it materializes as the original type parameter marked with a single-rest
/// tuple constraint so callers pack all supplied arguments into one tuple. After the
/// mapping is applied it becomes a fresh type parameter constrained by that inferred
/// tuple, allowing argument checking to select each positional element without mistaking
/// a fixed element whose type happens to be an array for a trailing rest element.
/// </summary>
internal sealed class GenericRestParameterType(
    TypeParameterType parameter,
    TypeParameterType materializedParameter) : DeferredType
{
    public TypeParameterType Parameter { get; } = parameter;

    public override string DisplayName => Parameter.Name;

    internal override TsType Materialize() => materializedParameter;

    internal override TsType Substitute(TypeRelations.TypeSubstituter substituter)
    {
        var substituted = substituter.Apply(Parameter);
        if (ReferenceEquals(substituted, Parameter))
        {
            return this;
        }

        var materialized = TypeRelations.Materialize(substituted);
        var constraint = materialized is TupleType tuple
            ? PreserveTrailingArrayElement(tuple)
            : substituted;
        return new TypeParameterType(
            Parameter.Name,
            constraint,
            identity: new object(),
            displayConstraint: false,
            declaredConstraint: Parameter.ActualConstraint,
            defaultType: Parameter.DefaultType,
            displayedDeclaredConstraint: Parameter.DeclaredConstraint);
    }

    private static TupleType PreserveTrailingArrayElement(TupleType tuple)
    {
        if (tuple.ElementTypes.Count == 0 ||
            tuple.IsRestElement(tuple.ElementTypes.Count - 1) ||
            tuple.ElementTypes[^1] is not ArrayType trailingArray)
        {
            return tuple;
        }

        // Generic rest positional lookup treats a trailing ArrayType as a rest carrier.
        // Wrap an actual fixed array-typed argument in a single-member union so the
        // constraint keeps the tuple position while the lookup returns the array itself.
        var elements = tuple.ElementTypes.ToArray();
        elements[^1] = new UnionType([trailingArray]);
        TsType[]? declared = null;
        if (tuple.DeclaredElementTypes is { } declaredElements)
        {
            declared = declaredElements.ToArray();
            if (declared.Length > 0 && declared[^1] is ArrayType declaredArray)
            {
                declared[^1] = new UnionType([declaredArray]);
            }
        }

        return new TupleType(
            elements,
            tuple.IsReadonly,
            tuple.OptionalElements,
            declared,
            tuple.RestElements);
    }
}

/// <summary>
/// Identifies an alias instantiation independently of when its result object was created. Repeated
/// resolutions of the same alias with the same type arguments can produce distinct structural
/// objects; retaining this key lets recursive relation checks cut off on the same instantiation
/// pair instead of walking an ever-growing chain of equivalent intersections or mapped types.
/// </summary>
internal sealed class TypeInstantiationIdentity(
    TypeSymbol symbol,
    IReadOnlyList<TypeParameterSyntax> parameters,
    IReadOnlyList<TsType> arguments)
{
    public TypeSymbol Symbol { get; } = symbol;

    public IReadOnlyList<TypeParameterSyntax> Parameters { get; } = parameters;

    public IReadOnlyList<TsType> Arguments { get; } = arguments;

    public bool TryGetEffectiveArgument(int index, out TsType type)
    {
        if (index < Arguments.Count)
        {
            type = Arguments[index];
            return true;
        }

        if (index < 0 || index >= Parameters.Count)
        {
            type = PrimitiveType.Unknown;
            return false;
        }

        var defaultType = Parameters[index].Default;
        if (defaultType is KeywordTypeSyntax keyword)
        {
            type = keyword.Kind switch
            {
                SyntaxKind.AnyType => PrimitiveType.Any,
                SyntaxKind.UnknownType => PrimitiveType.Unknown,
                SyntaxKind.NumberType => PrimitiveType.Number,
                SyntaxKind.StringType => PrimitiveType.String,
                SyntaxKind.BooleanType => PrimitiveType.Boolean,
                SyntaxKind.VoidType => PrimitiveType.Void,
                SyntaxKind.UndefinedType => PrimitiveType.Undefined,
                SyntaxKind.NullType => PrimitiveType.Null,
                SyntaxKind.NeverType => PrimitiveType.Never,
                SyntaxKind.ObjectKeywordType => PrimitiveType.Object,
                SyntaxKind.BigIntType => PrimitiveType.BigInt,
                SyntaxKind.SymbolType => PrimitiveType.Symbol,
                _ => PrimitiveType.Unknown,
            };
            return true;
        }

        if (defaultType is LiteralTypeSyntax { Literal: { } literal })
        {
            type = literal.Kind switch
            {
                SyntaxKind.StringLiteralExpression => new LiteralType(
                    new ExpressionSyntaxValue(JsStringCodec.Quote(literal is LiteralExpressionSyntax stringLiteral ? stringLiteral.CookedValue : literal.Text)),
                    PrimitiveType.String),
                SyntaxKind.NumericLiteralExpression => new LiteralType(new ExpressionSyntaxValue(literal.Text), PrimitiveType.Number),
                SyntaxKind.TrueLiteralExpression => new LiteralType(new ExpressionSyntaxValue("true"), PrimitiveType.Boolean),
                SyntaxKind.FalseLiteralExpression => new LiteralType(new ExpressionSyntaxValue("false"), PrimitiveType.Boolean),
                _ => PrimitiveType.Null,
            };
            return true;
        }

        if (defaultType is TypeReferenceSyntax { TypeArguments.Count: 0 } reference)
        {
            for (var i = index - 1; i >= 0; i--)
            {
                if (Parameters[i].Name.Value == reference.TypeName.Value)
                {
                    return TryGetEffectiveArgument(i, out type);
                }
            }
        }

        type = PrimitiveType.Unknown;
        return false;
    }

    public string FormatDisplayName()
    {
        if (Parameters.Count == 0)
        {
            return Symbol.Name;
        }

        var count = Math.Max(Parameters.Count, Arguments.Count);
        var names = new string[count];
        for (var i = 0; i < count; i++)
        {
            if (TryGetEffectiveArgument(i, out var argument))
            {
                names[i] = argument.DisplayName;
            }
            else if (i < Parameters.Count)
            {
                names[i] = Parameters[i].Default?.Text.Trim() ?? Parameters[i].Name.Value;
            }
            else
            {
                names[i] = Arguments[i].DisplayName;
            }
        }

        return $"{Symbol.Name}<{string.Join(", ", names)}>";
    }

    public TypeInstantiationIdentity Substitute(TypeRelations.TypeSubstituter substituter)
    {
        TsType[]? substituted = null;
        for (var i = 0; i < Arguments.Count; i++)
        {
            var replaced = substituter.Apply(Arguments[i]);
            if (!ReferenceEquals(replaced, Arguments[i]))
            {
                substituted ??= Arguments.ToArray();
                substituted[i] = replaced;
            }
        }

        return substituted is null ? this : new TypeInstantiationIdentity(Symbol, Parameters, substituted);
    }

    public override bool Equals(object? obj) =>
        obj is TypeInstantiationIdentity other && TypeRelations.InstantiationIdentitiesEqual(this, other);

    public override int GetHashCode() => Symbol.GetHashCode();
}

public readonly record struct EnumNumericMember(string Name, double Value);

/// <summary>
/// A resolved enum type. TypeScript models a numeric enum with known values as a union of enum
/// literal types; retaining the known member values here gives the same overlap behaviour for
/// equality checks and assignability, while computed members retain a distinct enum identity.
/// </summary>
public sealed class EnumType(
    string name,
    IReadOnlyList<double> knownNumericValues,
    bool hasUnknownValues,
    bool isNumeric = true,
    IReadOnlyDictionary<double, string>? numericMemberNames = null,
    string? memberName = null,
    IReadOnlyList<EnumNumericMember>? numericMembers = null,
    IReadOnlyList<string>? namespacePath = null,
    string? externalModuleSpecifier = null) : TsType
{
    public string Name { get; } = name;

    internal IReadOnlyList<string> NamespacePath { get; } = namespacePath ?? [];

    internal string? ExternalModuleSpecifier { get; } = externalModuleSpecifier;

    public IReadOnlyList<double> KnownNumericValues { get; } = knownNumericValues;

    public bool HasUnknownValues { get; } = hasUnknownValues;

    public bool IsNumeric { get; } = isNumeric;

    public IReadOnlyDictionary<double, string>? NumericMemberNames { get; } = numericMemberNames;

    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    // internal/checker/checker.go createComputedEnumType/getDeclaredTypeOfEnum.
    // Ambient non-const enum members without initializers are distinct computed enum
    // types; retaining the member name preserves their identity and nominal diagnostic name.
    public string? MemberName { get; } = memberName;

    public IReadOnlyList<EnumNumericMember>? NumericMembers { get; } = numericMembers;

    public override string DisplayName => MemberName is null ? Name : $"{Name}.{MemberName}";

    public bool ContainsNumber(double value) =>
        HasUnknownValues || KnownNumericValues.Any(known => Math.Abs(known - value) < double.Epsilon);

    public string? GetNumericMemberName(double value)
    {
        if (NumericMemberNames is null)
        {
            return null;
        }

        if (NumericMemberNames.TryGetValue(value, out var exactName))
        {
            return exactName;
        }

        foreach (var pair in NumericMemberNames)
        {
            if (Math.Abs(pair.Key - value) < double.Epsilon)
            {
                return pair.Value;
            }
        }

        return null;
    }
}

public sealed class OpaqueType(string displayName) : TsType
{
    public override string DisplayName { get; } = displayName;
}

/// <summary>
/// Detailed relation failure following the formatter used by the pinned checker. Chain entries
/// include their leading indentation relative to the diagnostic message.
/// </summary>
public sealed record RelationFailure(string Message, IReadOnlyList<string> Chain, int? PreferredCode = null)
{
    public static RelationFailure Simple(string message, int? preferredCode = null) => new(message, [], preferredCode);

    public RelationFailure Nest(string message) => new(
        message,
        new[] { "  " + Message }.Concat(Chain.Select(static line => "  " + line)).ToArray(),
        PreferredCode);

    public string Format() => Chain.Count == 0 ? Message : Message + "\n" + string.Join("\n", Chain);
}

public static class TypeRelations
{
    internal static string FormatPropertyDisplayName(TsProperty property) =>
        property.DeclarationName is { Length: > 0 } declarationName &&
        declarationName[0] is '\'' or '"' or '`'
            ? declarationName
            : property.Name;

    private readonly record struct ComparisonPair(object SourceKey, object TargetKey)
    {
        public override int GetHashCode()
        {
            // TsType keys in relation pairs are reference-identified. Reuse TsType's cached
            // identity hash instead of repeatedly entering the runtime identity-hash helper.
            var sourceHash = GetKeyHashCode(SourceKey);
            var targetHash = GetKeyHashCode(TargetKey);
            return unchecked((sourceHash * 397) ^ targetHash);
        }

        private static int GetKeyHashCode(object key) =>
            key is TsType type ? type.EnsureIdentityHashCode() : key.GetHashCode();
    }

    private sealed class IntersectionComparisonKey : IEquatable<IntersectionComparisonKey>
    {
        private readonly object[] _constituents;
        private readonly int _hashCode;

        internal IntersectionComparisonKey(object[] constituents)
        {
            _constituents = constituents;
            var hash = new HashCode();
            hash.Add(constituents.Length);
            foreach (var constituent in constituents)
            {
                hash.Add(constituent);
            }

            _hashCode = hash.ToHashCode();
        }

        public bool Equals(IntersectionComparisonKey? other)
        {
            if (other is null || _constituents.Length != other._constituents.Length)
            {
                return false;
            }

            for (var i = 0; i < _constituents.Length; i++)
            {
                if (!object.Equals(_constituents[i], other._constituents[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is IntersectionComparisonKey other && Equals(other);

        public override int GetHashCode() => _hashCode;
    }

    private readonly struct ComparisonKeyState(
        TsType type,
        TypeInstantiationIdentity? instantiationIdentity)
    {
        public TsType Type { get; } = type;

        public TypeInstantiationIdentity? InstantiationIdentity { get; } = instantiationIdentity;
    }

    private readonly struct SortableComparisonKeyConstituent(object value, string sortToken)
    {
        public object Value { get; } = value;

        public string SortToken { get; } = sortToken;
    }

    private sealed class ComparisonKeyConstituentComparer : IComparer<SortableComparisonKeyConstituent>
    {
        public static readonly ComparisonKeyConstituentComparer Instance = new();

        public int Compare(SortableComparisonKeyConstituent left, SortableComparisonKeyConstituent right)
        {
            var comparison = string.CompareOrdinal(left.SortToken, right.SortToken);
            if (comparison != 0)
            {
                return comparison;
            }

            return RuntimeHelpers.GetHashCode(left.Value).CompareTo(RuntimeHelpers.GetHashCode(right.Value));
        }
    }

    private sealed class IntersectionComparisonKeyCacheEntry(
        IntersectionComparisonKey key,
        ComparisonKeyState[] states,
        ObjectType[] aliasObjects,
        string?[] aliasDisplayNames)
    {
        public IntersectionComparisonKey Key { get; } = key;

        public bool IsValid()
        {
            for (var i = 0; i < states.Length; i++)
            {
                var state = states[i];
                if (!ReferenceEquals(state.Type.InstantiationIdentity, state.InstantiationIdentity))
                {
                    return false;
                }
            }

            for (var i = 0; i < aliasObjects.Length; i++)
            {
                if (!string.Equals(aliasObjects[i].AliasDisplayName, aliasDisplayNames[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }

    internal sealed class TypeIdentityComparer : IEqualityComparer<TsType>
    {
        public static readonly TypeIdentityComparer Instance = new();

        public bool Equals(TsType? left, TsType? right) => ReferenceEquals(left, right);

        public int GetHashCode(TsType type) => type.EnsureIdentityHashCode();
    }

    [ThreadStatic]
    private static bool t_exactOptionalPropertyTypes;

    [ThreadStatic]
    private static bool t_strictNullChecks;

    [ThreadStatic]
    private static TsType? t_directIntersectionTarget;

    [ThreadStatic]
    private static int t_targetIntersectionSignatureDepth;

    private readonly struct TargetIntersectionSignatureScope : IDisposable
    {
        private readonly bool _entered;

        private TargetIntersectionSignatureScope(bool entered)
        {
            _entered = entered;
            if (entered)
            {
                t_targetIntersectionSignatureDepth++;
            }
        }

        internal static TargetIntersectionSignatureScope Enter(bool enabled) => new(enabled);

        public void Dispose()
        {
            if (_entered)
            {
                t_targetIntersectionSignatureDepth--;
            }
        }
    }

    [ThreadStatic]
    private static SemanticDiagnosticContext? t_lastStrictFunctionTypesContext;

    [ThreadStatic]
    private static bool t_lastStrictFunctionTypes;

    /// <summary>
    /// The checker sets this for the duration of a semantic check. Standalone relation tests use
    /// the TypeScript default (non-exact optional properties).
    /// </summary>
    internal static bool ExactOptionalPropertyTypes
    {
        get => t_exactOptionalPropertyTypes;
        set => t_exactOptionalPropertyTypes = value;
    }

    /// <summary>
    /// Set by the checker for the duration of a semantic check. Optional-property printing and
    /// null/undefined error reductions follow the pinned checker's strictNullChecks setting.
    /// </summary>
    internal static bool StrictNullChecks
    {
        get => t_strictNullChecks;
        set => t_strictNullChecks = value;
    }

    /// <summary>
    /// Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    /// internal/checker/checker.go addOptionalityEx (checker.go:18747-18751) and
    /// getOptionalType (checker.go:18754-18761). Optional property reads gain an
    /// implicit undefined constituent only when strictNullChecks is enabled;
    /// non-strict reads keep the declared property type.
    /// </summary>
    internal static TsType AddOptionalPropertyUndefined(TsType type, bool isOptional)
    {
        if (!isOptional || !StrictNullChecks)
        {
            return type;
        }

        if (type.IsAny ||
            type is PrimitiveType { DisplayName: "unknown" or "undefined" })
        {
            return type;
        }

        if (type is UnionType union &&
            union.Types.Any(static member => member is PrimitiveType { DisplayName: "undefined" }))
        {
            if (union.AliasDisplayName is not null)
            {
                return union;
            }

            var deduplicated = UnionType.CreateFromResolvedTypes(union.Types.ToArray());
            return deduplicated.Types.Count == 1 ? deduplicated.Types[0] : deduplicated;
        }

        var combined = UnionType.CreateFromResolvedTypes([type, PrimitiveType.Undefined]);
        return combined.Types.Count == 1 ? combined.Types[0] : combined;
    }

    /// <summary>
    /// Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    /// internal/checker/checker.go getTypeForVariableLikeDeclaration (16768-16790) calls
    /// addOptionalityEx for the declaration symbol type, and checkVariableLikeDeclaration
    /// (5983-5989) validates declaration initializers against that complete type. Exact
    /// optional properties include the missing/undefined constituent for this check, while
    /// subsequent assignments use getWriteTypeOfSymbol (16528-16538).
    /// </summary>
    internal static TsType GetOptionalPropertyInitializerTargetType(TsType declaredType, bool isOptional)
    {
        if (!isOptional || !StrictNullChecks)
        {
            return declaredType;
        }

        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go getOptionalType (18754-18761) returns an existing
        // union unchanged when it already contains the missing/undefined constituent.
        // addTypesToUnion (25884-25932) deduplicates constituents by type identity, so
        // distinct anonymous object members retain their diagnostic display identity.
        // Declaration targets therefore keep the original union; relation views keep
        // their existing semantic deduplication through AddOptionalPropertyUndefined.
        if (declaredType is UnionType union &&
            union.Types.Any(static member => member is PrimitiveType { DisplayName: "undefined" }))
        {
            return declaredType;
        }

        return AddOptionalPropertyUndefined(declaredType, isOptional: true);
    }

    /// <summary>
    /// Relation checks build temporary optional-property views and never expose them as
    /// declared property types. Reuse those views inside the active semantic program while
    /// validating the mutable alias identity that the original path reads. Fresh-literal
    /// clearing, anonymous-object display order, and already-present undefined behavior stay
    /// defined by <see cref="AddOptionalPropertyUndefined"/> on the first call for each key.
    /// </summary>
    internal static TsType AddOptionalPropertyUndefinedForRelation(TsType type, bool isOptional)
    {
        if (!isOptional || !StrictNullChecks)
        {
            return type;
        }

        if (type.IsAny ||
            type is PrimitiveType { DisplayName: "unknown" or "undefined" })
        {
            return type;
        }

        return SemanticProgramContext.Current is { } context
            ? context.GetOrAddOptionalPropertyUndefined(type)
            : AddOptionalPropertyUndefined(type, isOptional: true);
    }

    internal sealed class OptionalPropertyUndefinedCacheEntry
    {
        private readonly string? _inputAliasDisplayName;
        private readonly bool _inputUsesReferenceKey;
        private readonly (int Index, UnionMemberCacheSnapshot Snapshot)[]? _memberSnapshots;

        internal OptionalPropertyUndefinedCacheEntry(TsType result, TsType input)
        {
            Result = result;
            _inputAliasDisplayName = GetCacheAliasDisplayName(input);
            _inputUsesReferenceKey = UsesReferenceDistinctKey(input);
            // Only unnamed unions flatten their members on this path. Aliased unions stay
            // atomic, so their original result and ordering do not depend on member aliases.
            // A flattened member can still derive its display order from aliases or lazy
            // properties nested below it, and an aliased union's rank can depend on nested
            // ranks. Snapshot that observable state rather than only the direct alias.
            if (input is UnionType { AliasDisplayName: null } union)
            {
                var members = union.Types;
                List<(int Index, UnionMemberCacheSnapshot Snapshot)>? snapshots = null;
                for (var i = 0; i < members.Count; i++)
                {
                    if (IsImmutableUnionMember(members[i]))
                    {
                        continue;
                    }

                    (snapshots ??= []).Add((i, new UnionMemberCacheSnapshot(members[i])));
                }

                _memberSnapshots = snapshots?.ToArray();
            }
        }

        internal TsType Result { get; }

        internal bool Matches(TsType input)
        {
            if (!string.Equals(_inputAliasDisplayName, GetCacheAliasDisplayName(input), StringComparison.Ordinal) ||
                _inputUsesReferenceKey != UsesReferenceDistinctKey(input))
            {
                return false;
            }

            var snapshots = _memberSnapshots;
            if (input is not UnionType { AliasDisplayName: null } union || snapshots is null)
            {
                return true;
            }

            var members = union.Types;
            if (snapshots.Length > members.Count)
            {
                return false;
            }

            foreach (var (index, snapshot) in snapshots)
            {
                if (index >= members.Count || !snapshot.Matches(members[index]))
                {
                    return false;
                }
            }

            return true;
        }

        private readonly struct UnionMemberCacheSnapshot
        {
            private readonly string? _aliasDisplayName;
            private readonly bool _usesReferenceKey;
            private readonly bool _tracksUnionRank;
            private readonly double _unionRank;
            private readonly string? _mutableDisplayName;
            private readonly string? _contextualThisDisplayName;

            internal UnionMemberCacheSnapshot(TsType member)
            {
                _aliasDisplayName = GetCacheAliasDisplayName(member);
                _usesReferenceKey = UsesReferenceDistinctKey(member);
                if (member is UnionType)
                {
                    _tracksUnionRank = true;
                    _unionRank = UnionType.GetUnionRank(member);
                }

                _mutableDisplayName = HasIndirectlyMutableDisplayName(member)
                    ? member.DisplayName
                    : null;
                // FunctionType identity includes ContextualThisType.DisplayName when present;
                // snapshot it so alias mutation invalidates the cached union view as well.
                _contextualThisDisplayName = GetContextualThisCacheDisplayName(member);
            }

            internal bool Matches(TsType member)
            {
                if (_usesReferenceKey != UsesReferenceDistinctKey(member) ||
                    !string.Equals(_aliasDisplayName, GetCacheAliasDisplayName(member), StringComparison.Ordinal) ||
                    !string.Equals(_contextualThisDisplayName, GetContextualThisCacheDisplayName(member), StringComparison.Ordinal))
                {
                    return false;
                }

                if (_tracksUnionRank &&
                    (member is not UnionType union || _unionRank != UnionType.GetUnionRank(union)))
                {
                    return false;
                }

                return _mutableDisplayName is null ||
                    string.Equals(_mutableDisplayName, member.DisplayName, StringComparison.Ordinal);
            }

            private static string? GetContextualThisCacheDisplayName(TsType member) =>
                member is FunctionType { ContextualThisType: { } contextualThis }
                    ? contextualThis.DisplayName
                    : null;
        }
    }

    internal static OptionalPropertyUndefinedCacheEntry CreateOptionalPropertyUndefinedCacheEntry(TsType type) =>
        new(AddOptionalPropertyUndefined(type, isOptional: true), type);

    private static string? GetCacheAliasDisplayName(TsType type) => type switch
    {
        UnionType union => union.AliasDisplayName,
        ObjectType obj => obj.AliasDisplayName,
        FunctionType function => function.AliasDisplayName,
        IntersectionType intersection => intersection.AliasDisplayName,
        TupleType tuple => tuple.AliasDisplayName,
        MappedType mapped => mapped.AliasDisplayName,
        _ => null,
    };

    private static bool HasIndirectlyMutableDisplayName(TsType type) => type switch
    {
        PrimitiveType or LiteralType or EnumType or OpaqueType => false,
        TypeParameterType { DisplayConstraint: false } => false,
        ObjectType { AliasDisplayName: null, Name: not null } => false,
        TupleType or
            ObjectType { GenericSymbol: not null } or
            ObjectType { InstantiationIdentity: not null } => false,
        UnionType { AliasDisplayName: not null } or
            ObjectType { AliasDisplayName: not null } or
            FunctionType { AliasDisplayName: not null } or
            IntersectionType { AliasDisplayName: not null } or
            TupleType { AliasDisplayName: not null } or
            MappedType { AliasDisplayName: not null } => false,
        _ => true,
    };

    private static bool IsImmutableUnionMember(TsType type) =>
        type is PrimitiveType or LiteralType or EnumType or OpaqueType or
            TypeParameterType { DisplayConstraint: false };

    private static bool UsesReferenceDistinctKey(TsType type) =>
        type is TupleType or
            ObjectType { GenericSymbol: not null } or
            ObjectType { InstantiationIdentity: not null };

    /// <summary>
    /// Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    /// internal/checker/checker.go getWriteTypeOfSymbol (16528-16544). Reading an optional
    /// property adds undefined in strict mode, while exactOptionalPropertyTypes writes use
    /// the declared property type without an implicit undefined constituent.
    /// </summary>
    internal static TsType GetOptionalPropertyWriteType(TsType declaredType, bool isOptional)
    {
        return ExactOptionalPropertyTypes && isOptional
            ? declaredType
            : AddOptionalPropertyUndefined(declaredType, isOptional);
    }

    /// <summary>
    /// Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    /// internal/checker/checker.go newChecker sets strictFunctionTypes from
    /// GetStrictOptionValue(StrictFunctionTypes), and internal/checker/relater.go
    /// compareSignaturesRelated derives strictVariance from that option. The active semantic
    /// diagnostic context isolates concurrent compilations; outside a Check() the TypeScript
    /// strict default is preserved for direct relation tests.
    /// </summary>
    internal static void SetStrictFunctionTypes(bool value)
    {
        if (SemanticDiagnosticContext.Current is not { } context)
        {
            return;
        }

        if (ReferenceEquals(context, t_lastStrictFunctionTypesContext) &&
            t_lastStrictFunctionTypes == value)
        {
            return;
        }

        context.StrictFunctionTypes = value;
        t_lastStrictFunctionTypesContext = context;
        t_lastStrictFunctionTypes = value;
    }

    // The per-check value lives on SemanticDiagnosticContext; only the one-entry thread-static
    // memo can pin an exited semantic context.
    internal static void ResetStrictFunctionTypesThreadCache()
    {
        t_lastStrictFunctionTypesContext = null;
        t_lastStrictFunctionTypes = false;
    }

    internal static bool StrictFunctionTypes
    {
        get
        {
            var context = SemanticDiagnosticContext.Current;
            if (context is null)
            {
                return true;
            }

            if (ReferenceEquals(context, t_lastStrictFunctionTypesContext))
            {
                return t_lastStrictFunctionTypes;
            }

            t_lastStrictFunctionTypesContext = context;
            t_lastStrictFunctionTypes = context.StrictFunctionTypes;
            return context.StrictFunctionTypes;
        }
    }

    [ThreadStatic]
    private static Stack<HashSet<ComparisonPair>>? t_activePool;

    [ThreadStatic]
    private static Dictionary<RelationFamilyKey, int>? t_relationFamilyCounts;

    [ThreadStatic]
    private static Stack<Dictionary<RelationFamilyKey, int>>? t_relationFamilyCountPool;

    [ThreadStatic]
    private static Dictionary<object, int>? t_conditionalRecursionCounts;

    [ThreadStatic]
    private static Stack<Dictionary<object, int>>? t_conditionalRecursionCountPool;

    [ThreadStatic]
    private static int t_relationDepth;

    [ThreadStatic]
    private static Func<bool, bool, string, TsType?>? t_functionLikePropertyResolver;

    internal static Func<bool, bool, string, TsType?>? FunctionLikePropertyResolver
    {
        get => t_functionLikePropertyResolver;
        set => t_functionLikePropertyResolver = value;
    }

    [ThreadStatic]
    private static Func<TsType, bool, TsType, string, TsType?>? t_arrayLikePropertyResolver;

    internal static Func<TsType, bool, TsType, string, TsType?>? ArrayLikePropertyResolver
    {
        get => t_arrayLikePropertyResolver;
        set => t_arrayLikePropertyResolver = value;
    }

    [ThreadStatic]
    private static Func<string, TsType?>? t_stringApparentPropertyResolver;

    internal static Func<string, TsType?>? StringApparentPropertyResolver
    {
        get => t_stringApparentPropertyResolver;
        set => t_stringApparentPropertyResolver = value;
    }

    [ThreadStatic]
    private static Func<PrimitiveType, string, TsType?>? t_primitiveWrapperPropertyResolver;

    internal static Func<PrimitiveType, string, TsType?>? PrimitiveWrapperPropertyResolver
    {
        get => t_primitiveWrapperPropertyResolver;
        set => t_primitiveWrapperPropertyResolver = value;
    }

    [ThreadStatic]
    private static Stack<HashSet<TsType>>? t_thisIdentityActivePool;

    internal sealed class GenericVarianceCacheEntry
    {
        public readonly object Gate = new();
        public VarianceCacheValue?[]? Variances;
    }

    internal readonly record struct VarianceCacheValue(bool Succeeded, InferredVariance Variance);

    [ThreadStatic]
    private static HashSet<TypeSymbol>? t_activeDeclarationVarianceSymbols;

    [ThreadStatic]
    private static int t_varianceCycleHits;

    [ThreadStatic]
    private static HashSet<TsType>? t_varianceMarkerRootTypes;

    [ThreadStatic]
    private static int t_varianceProbeDepth;

    [ThreadStatic]
    private static InferredVariance t_varianceProbeReliability;

    private const int MaxRelationFamilyDepth = 5;
    private const int MaxConditionalRecursionDepth = 10;
    private const int MaxRelationRecursionDepth = 100;

    private enum RelationFamilySide : byte
    {
        Source,
        Target,
    }

    private readonly record struct RelationFamilyKey(object Family, RelationFamilySide Side)
    {
        public override int GetHashCode() => HashCode.Combine(Family, Side);
    }

    private readonly struct RelationFamilyScope(
        Dictionary<RelationFamilyKey, int>? counts,
        RelationFamilyKey? key,
        bool exceeded) : IDisposable
    {
        public bool Exceeded { get; } = exceeded;

        public void Dispose()
        {
            if (counts is null || key is not { } relationKey)
            {
                return;
            }

            var remaining = counts[relationKey] - 1;
            if (remaining == 0)
            {
                counts.Remove(relationKey);
            }
            else
            {
                counts[relationKey] = remaining;
            }
        }
    }

    private readonly struct ConditionalRecursionScope(
        Dictionary<object, int>? counts,
        object? identity) : IDisposable
    {
        public void Dispose()
        {
            if (counts is null || identity is null)
            {
                return;
            }

            var remaining = counts[identity] - 1;
            if (remaining == 0)
            {
                counts.Remove(identity);
            }
            else
            {
                counts[identity] = remaining;
            }
        }
    }

    private sealed record ExpandedTupleInfo(
        IReadOnlyList<TsType> Elements,
        IReadOnlyList<bool> Optional,
        int RestArrayIndex);

    /// <summary>
    /// Projects the element type contributed by a tuple rest carrier. TypeScript permits
    /// tuple and union-of-array carriers in addition to a plain array, so relation and
    /// inference consumers must use the carrier's element projection rather than testing
    /// the carrier object itself against the target element type.
    /// </summary>
    internal static TsType ProjectTupleRestCarrierElementType(TsType rawRestType, int depth = 0)
    {
        if (depth > 16)
        {
            return rawRestType;
        }

        var restType = TypeRelations.Materialize(rawRestType);
        if (restType is TypeParameterType parameter &&
            (parameter.ActualConstraint ?? parameter.Constraint) is { } constraint)
        {
            return ProjectTupleRestCarrierElementType(constraint, depth + 1);
        }

        switch (restType)
        {
            case ArrayType array:
                return array.ElementType;
            case ObjectType { ArrayElementType: { } arrayElementType }:
                return arrayElementType;
            case UnionType union:
            {
                var members = union.Types
                    .Select(member => ProjectTupleRestCarrierElementType(member, depth + 1))
                    .ToArray();
                return members.Length switch
                {
                    0 => PrimitiveType.Never,
                    1 => members[0],
                    _ => UnionType.CreateFromResolvedTypes(members),
                };
            }
            case IntersectionType intersection:
            {
                var members = intersection.Types
                    .Select(member => ProjectTupleRestCarrierElementType(member, depth + 1))
                    .ToArray();
                return members.Length switch
                {
                    0 => PrimitiveType.Unknown,
                    1 => members[0],
                    _ => new IntersectionType(members),
                };
            }
            case TupleType tuple:
            {
                var elements = new List<TsType>(tuple.ElementTypes.Count);
                for (var i = 0; i < tuple.ElementTypes.Count; i++)
                {
                    var element = tuple.ElementTypes[i];
                    elements.Add(tuple.IsRestElement(i)
                        ? ProjectTupleRestCarrierElementType(element, depth + 1)
                        : element);
                }

                return elements.Count switch
                {
                    0 => PrimitiveType.Undefined,
                    1 => elements[0],
                    _ => UnionType.CreateFromResolvedTypes(elements.ToArray()),
                };
            }
            default:
                return restType;
        }
    }

    private static ExpandedTupleInfo ExpandTupleRestElements(TupleType tuple, int depth = 0)
    {
        var elements = new List<TsType>();
        var optional = new List<bool>();
        var restArrayIndex = -1;
        Append(tuple, depth);
        return new ExpandedTupleInfo(elements, optional, restArrayIndex);

        void Append(TupleType current, int currentDepth)
        {
            if (currentDepth > 16)
            {
                for (var i = 0; i < current.ElementTypes.Count; i++)
                {
                    elements.Add(current.ElementTypes[i]);
                    optional.Add(current.IsOptionalElement(i));
                }

                return;
            }

            for (var i = 0; i < current.ElementTypes.Count; i++)
            {
                var element = current.ElementTypes[i];
                if (current.IsRestElement(i) && Materialize(element) is TupleType nested)
                {
                    Append(nested, currentDepth + 1);
                    continue;
                }

                if (current.IsRestElement(i) && Materialize(element) is ArrayType)
                {
                    restArrayIndex = elements.Count;
                }

                elements.Add(element);
                optional.Add(current.IsOptionalElement(i));
            }
        }
    }

    public static bool IsAssignableTo(TsType source, TsType target) =>
        CheckAssignable(source, target, out _);

    public static bool TryCheckAssignable(TsType source, TsType target, out RelationFailure failure) =>
        CheckAssignable(source, target, out failure!);

    internal static TsType GetBoundMemberTypeForRelation(ObjectType owner, TsProperty property) =>
        GetRelationPropertyType(owner, property, CanBindReceiverThis(owner));

    internal static bool HasNonAugmentingSingleBase(ObjectType objectType) =>
        GetSingleBaseForNonAugmentingSubtype(objectType) is not null;

    /// <summary>
    /// Conservative callable subset check for union subtype reduction. The pinned checker uses
    /// its strict subtype relation here; that relation differs from ordinary assignability for
    /// <c>any</c>, strict arity, and inferred index signatures. This helper covers the concrete
    /// callable signatures needed for reduction and returns false for unresolved or structurally
    /// complex cases so genuine function unions are not erased.
    /// </summary>
    internal static bool IsCallableStrictSubtypeOf(TsType rawSource, TsType rawTarget) =>
        TryGetStrictCallableSignature(rawSource, out var source) &&
        TryGetStrictCallableSignature(rawTarget, out var target) &&
        IsFunctionStrictSubtypeOf(source, target, 0, new StrictSubtypeContext());

    private sealed class StrictSubtypeContext
    {
        public Dictionary<StrictSubtypeKey, bool> Memo { get; } = new();
    }

    private readonly struct StrictSubtypeKey(
        TsType source,
        TsType target,
        int depth) : IEquatable<StrictSubtypeKey>
    {
        private readonly TsType _source = source;
        private readonly TsType _target = target;
        private readonly int _depth = depth;

        public bool Equals(StrictSubtypeKey other) =>
            _depth == other._depth &&
            ReferenceEquals(_source, other._source) &&
            ReferenceEquals(_target, other._target);

        public override bool Equals(object? obj) => obj is StrictSubtypeKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = _source.EnsureIdentityHashCode();
            hash = unchecked(hash * 397) ^ _target.EnsureIdentityHashCode();
            return unchecked(hash * 31) ^ _depth;
        }
    }

    private static bool TryGetStrictCallableSignature(TsType rawType, out FunctionType signature)
    {
        var type = Materialize(rawType);
        switch (type)
        {
            case FunctionType { TypeParameters.Count: 0, TypePredicate: null } function:
                signature = function;
                return true;
            case ObjectType
                {
                    Properties.Count: 0,
                    IndexSignatures.Count: 0,
                    CallSignatures.Count: 1,
                    ConstructSignatures.Count: 0,
                } callable when callable.CallSignatures[0] is
                { TypeParameters.Count: 0, TypePredicate: null } callSignature:
                signature = callSignature;
                return true;
            default:
                signature = null!;
                return false;
        }
    }

    private static bool IsFunctionStrictSubtypeOf(
        FunctionType source,
        FunctionType target,
        int depth,
        StrictSubtypeContext context)
    {
        if (ReferenceEquals(source, target))
        {
            return true;
        }

        if (source.TypeParameters.Count != 0 || target.TypeParameters.Count != 0 ||
            source.TypePredicate is not null || target.TypePredicate is not null ||
            HasSignatureRestParameter(source) || HasSignatureRestParameter(target))
        {
            return false;
        }

        var sourceCount = source.Parameters.Count;
        var targetCount = target.Parameters.Count;
        if (sourceCount > targetCount)
        {
            return false;
        }

        var sourceMinimum = GetSignatureMinArgumentCount(source);
        var targetMinimum = GetSignatureMinArgumentCount(target);
        for (var i = 0; i < sourceCount; i++)
        {
            var sourceParameter = source.Parameters[i].Type;
            var targetParameter = target.Parameters[i].Type;
            if (!IsStrictSubtypeCore(targetParameter, sourceParameter, depth + 1, context))
            {
                return false;
            }

            // Provenance: pinned typescript-go internal/checker/relater.go
            // compareSignaturesRelated strict-arity rule for optional/required positions.
            if (i >= sourceMinimum && i < targetMinimum &&
                IsStrictSubtypeCore(sourceParameter, targetParameter, depth + 1, context))
            {
                return false;
            }
        }

        if (IsVoidReturnType(target.ReturnType) || target.ReturnType.IsAny)
        {
            return true;
        }

        return !source.ReturnType.IsAny &&
            IsStrictSubtypeCore(source.ReturnType, target.ReturnType, depth + 1, context);
    }

    private static bool IsStrictSubtypeCore(
        TsType rawSource,
        TsType rawTarget,
        int depth,
        StrictSubtypeContext context)
    {
        if (ReferenceEquals(rawSource, rawTarget))
        {
            return true;
        }

        var key = new StrictSubtypeKey(rawSource, rawTarget, depth);
        if (context.Memo.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var result = IsStrictSubtypeCoreCore(rawSource, rawTarget, depth, context);
        context.Memo[key] = result;
        return result;
    }

    private static bool IsStrictSubtypeCoreCore(
        TsType rawSource,
        TsType rawTarget,
        int depth,
        StrictSubtypeContext context)
    {
        if (depth > 16)
        {
            return false;
        }

        var source = Materialize(rawSource);
        var target = Materialize(rawTarget);
        if (ReferenceEquals(source, target))
        {
            return true;
        }

        if (source is ErrorType || target is ErrorType ||
            source is DeferredType or InferTypePlaceholder or TypeParameterType ||
            target is DeferredType or InferTypePlaceholder or TypeParameterType)
        {
            return false;
        }

        if (source.IsAny)
        {
            return target.IsAny;
        }

        if (target.IsAny || target is PrimitiveType { DisplayName: "unknown" })
        {
            return true;
        }

        if (source is PrimitiveType { IsNever: true })
        {
            return true;
        }

        if (target is PrimitiveType { IsNever: true })
        {
            return false;
        }

        if (source is UnionType sourceUnion)
        {
            return sourceUnion.Types.All(member => IsStrictSubtypeCore(member, target, depth + 1, context));
        }

        if (target is UnionType targetUnion)
        {
            return targetUnion.Types.Any(member => IsStrictSubtypeCore(source, member, depth + 1, context));
        }

        if (source is IntersectionType)
        {
            return false;
        }

        if (target is IntersectionType targetIntersection)
        {
            return targetIntersection.Types.All(member =>
                IsStrictSubtypeCore(source, member, depth + 1, context));
        }

        if (source is PrimitiveType sourcePrimitive && target is PrimitiveType targetPrimitive)
        {
            return sourcePrimitive.DisplayName == targetPrimitive.DisplayName ||
                sourcePrimitive.DisplayName == "undefined" && targetPrimitive.DisplayName == "void";
        }

        if (source is LiteralType sourceLiteral)
        {
            return target switch
            {
                LiteralType targetLiteral => sourceLiteral.Value == targetLiteral.Value &&
                    ReferenceEquals(sourceLiteral.BaseType, targetLiteral.BaseType) &&
                    LiteralsHaveCompatibleIdentity(sourceLiteral, targetLiteral),
                PrimitiveType targetLiteralBase =>
                    ReferenceEquals(sourceLiteral.BaseType, targetLiteralBase),
                _ => false,
            };
        }

        if (target is PrimitiveType { DisplayName: "object" })
        {
            return source.IsObjectLike || source is PrimitiveType { DisplayName: "object" };
        }

        if (source is FunctionType or ObjectType { CallSignatures.Count: > 0 } ||
            target is FunctionType or ObjectType { CallSignatures.Count: > 0 })
        {
            return TryGetStrictCallableSignature(source, out var sourceSignature) &&
                TryGetStrictCallableSignature(target, out var targetSignature) &&
                IsFunctionStrictSubtypeOf(sourceSignature, targetSignature, depth + 1, context);
        }

        if ((source is ObjectType or FunctionType or ConstructorType) !=
            (target is ObjectType or FunctionType or ConstructorType))
        {
            return false;
        }

        if (source is not (ObjectType or FunctionType or ConstructorType) &&
            source.GetType() != target.GetType())
        {
            return false;
        }

        if (!AreIdentical(source, target))
        {
            return false;
        }

        return !TypeOperations.ContainsUnresolved(source) &&
            !TypeOperations.ContainsUnresolved(target);
    }

    private static TsType MaterializeIfDeferred(TsType type) =>
        type is DeferredType or NoInferType ? Materialize(type) : type;

    private static bool CheckAssignable(TsType source, TsType target, out RelationFailure? failure)
    {
        var active = t_activePool is { Count: > 0 } activePool
            ? activePool.Pop()
            : new HashSet<ComparisonPair>(16);
        var families = t_relationFamilyCountPool is { Count: > 0 } familyPool
            ? familyPool.Pop()
            : new Dictionary<RelationFamilyKey, int>();
        var conditionalRecursions = t_conditionalRecursionCountPool is { Count: > 0 } conditionalPool
            ? conditionalPool.Pop()
            : new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var previousFamilies = t_relationFamilyCounts;
        var previousConditionalRecursions = t_conditionalRecursionCounts;
        var previousDepth = t_relationDepth;
        t_relationFamilyCounts = families;
        t_conditionalRecursionCounts = conditionalRecursions;
        t_relationDepth = 0;
        try
        {
            return IsAssignableTo(source, target, active, out failure);
        }
        finally
        {
            t_relationDepth = previousDepth;
            t_relationFamilyCounts = previousFamilies;
            t_conditionalRecursionCounts = previousConditionalRecursions;
            active.Clear();
            (t_activePool ??= new Stack<HashSet<ComparisonPair>>()).Push(active);
            families.Clear();
            (t_relationFamilyCountPool ??= new Stack<Dictionary<RelationFamilyKey, int>>()).Push(families);
            conditionalRecursions.Clear();
            (t_conditionalRecursionCountPool ??= new Stack<Dictionary<object, int>>()).Push(conditionalRecursions);
        }
    }

    private static HashSet<TsType> AcquireThisIdentityActiveSet()
    {
        var pool = t_thisIdentityActivePool;
        return pool is { Count: > 0 }
            ? pool.Pop()
            : new HashSet<TsType>(TypeIdentityComparer.Instance);
    }

    private static void ReleaseThisIdentityActiveSet(HashSet<TsType> active)
    {
        active.Clear();
        (t_thisIdentityActivePool ??= new Stack<HashSet<TsType>>()).Push(active);
    }

    private static object? GetRelationFamilyKey(TsType type)
    {
        if (type.InstantiationIdentity is { } instantiationIdentity)
        {
            return instantiationIdentity.Symbol;
        }

        return type switch
        {
            TypeAliasReference aliasReference => aliasReference.Alias,
            ObjectType { GenericSymbol: { } genericSymbol } => genericSymbol,
            NamedObjectReference { Target.GenericSymbol: { } genericSymbol } => genericSymbol,
            DeferredTypeReference deferredReference => GetRelationFamilyKey(deferredReference.Target),
            IntersectionType { AliasDisplayName: not null } intersection => "intersection:" + BaseGenericName(intersection.AliasDisplayName),
            UnionType { AliasDisplayName: not null } union => "union:" + BaseGenericName(union.AliasDisplayName),
            _ => null,
        };
    }

    private static object? GetConditionalRecursionIdentity(TsType type) => type switch
    {
        ConditionalType conditional =>
            conditional.RecursionIdentity ?? (object?)conditional.InstantiationIdentity?.Symbol ?? conditional,
        InferenceConditionalType inference =>
            inference.RecursionIdentity ?? (object?)inference.InstantiationIdentity?.Symbol ?? inference,
        IndexedAccessType indexedAccess => GetConditionalRecursionIdentity(indexedAccess.ObjectType),
        IntersectionAwareIndexedAccess indexedAccess => GetConditionalRecursionIdentity(indexedAccess.ObjectType),
        NoInferType noInfer => GetConditionalRecursionIdentity(noInfer.Inner),
        DeferredTypeReference deferredReference => GetConditionalRecursionIdentity(deferredReference.Target),
        _ => null,
    };

    private static ConditionalRecursionScope EnterConditionalRecursion(TsType type)
    {
        var identity = GetConditionalRecursionIdentity(type);
        var counts = t_conditionalRecursionCounts;
        if (identity is null || counts is null)
        {
            return default;
        }

        counts.TryGetValue(identity, out var count);
        counts[identity] = count + 1;
        return new ConditionalRecursionScope(counts, identity);
    }

    private static bool IsDeeplyNestedConditionalSource(TsType type)
    {
        if (GetConditionalRecursionIdentity(type) is not { } identity ||
            t_conditionalRecursionCounts is not { } counts)
        {
            return false;
        }

        return counts.TryGetValue(identity, out var count) &&
            count >= MaxConditionalRecursionDepth;
    }

    private static RelationFamilyScope EnterRelationFamily(object? family, RelationFamilySide side)
    {
        if (family is null || t_relationFamilyCounts is null)
        {
            return default;
        }

        var key = new RelationFamilyKey(family, side);
        t_relationFamilyCounts.TryGetValue(key, out var count);
        count++;
        t_relationFamilyCounts[key] = count;
        return new RelationFamilyScope(t_relationFamilyCounts, key, count > MaxRelationFamilyDepth);
    }

    private static bool IsAssignableTo(TsType rawSource, TsType rawTarget, HashSet<ComparisonPair> active, out RelationFailure? failure)
    {
        failure = null;
        if (t_relationDepth >= MaxRelationRecursionDepth)
        {
            var depthLimitedSource = MaterializeIfDeferred(rawSource);
            var depthLimitedTarget = MaterializeIfDeferred(rawTarget);
            if (IsDepthLimitLeafRelationType(depthLimitedSource) &&
                IsDepthLimitLeafRelationType(depthLimitedTarget))
            {
                return IsAssignableToCore(rawSource, rawTarget, active, out failure);
            }

            return true;
        }

        t_relationDepth++;
        try
        {
            var sourceFamilyScope = EnterRelationFamily(GetRelationFamilyKey(rawSource), RelationFamilySide.Source);
            var targetFamilyScope = EnterRelationFamily(GetRelationFamilyKey(rawTarget), RelationFamilySide.Target);
            using (sourceFamilyScope)
            using (targetFamilyScope)
            {
                if (sourceFamilyScope.Exceeded && targetFamilyScope.Exceeded)
                {
                    return true;
                }

                return IsAssignableToCore(rawSource, rawTarget, active, out failure);
            }
        }
        finally
        {
            t_relationDepth--;
        }
    }

    private static bool IsDepthLimitLeafRelationType(TsType type) =>
        type is PrimitiveType or LiteralType or EnumType or ErrorType;

    /// <summary>
    /// Constraint relations of a source conditional mirror upstream
    /// <c>isRelatedTo(..., RecursionFlagsSource, reportErrors)</c>: only the source recursion
    /// stack grows, so a repeated concrete target (for example the object type in the blind
    /// <c>ReturnType&lt;T[M]&gt; -&gt; A</c> chain) does not trip the family-depth shortcut.
    /// </summary>
    private static bool IsAssignableToFromConditionalConstraint(
        TsType rawSource,
        TsType rawTarget,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        if (t_relationDepth >= MaxRelationRecursionDepth)
        {
            var depthLimitedSource = MaterializeIfDeferred(rawSource);
            var depthLimitedTarget = MaterializeIfDeferred(rawTarget);
            if (IsDepthLimitLeafRelationType(depthLimitedSource) &&
                IsDepthLimitLeafRelationType(depthLimitedTarget))
            {
                return IsAssignableToCore(rawSource, rawTarget, active, out failure);
            }

            return true;
        }

        t_relationDepth++;
        try
        {
            var sourceFamilyScope = EnterRelationFamily(GetRelationFamilyKey(rawSource), RelationFamilySide.Source);
            using (sourceFamilyScope)
            {
                return IsAssignableToCore(rawSource, rawTarget, active, out failure);
            }
        }
        finally
        {
            t_relationDepth--;
        }
    }

    private static bool IsAssignableToCore(TsType rawSource, TsType rawTarget, HashSet<ComparisonPair> active, out RelationFailure? failure)
    {
        var source = MaterializeIfDeferred(rawSource);
        var conditionalScope = EnterConditionalRecursion(source);
        try
        {
            return IsAssignableToCoreWorker(rawSource, rawTarget, source, active, out failure);
        }
        finally
        {
            conditionalScope.Dispose();
        }
    }

    private static bool IsAssignableToCoreWorker(
        TsType rawSource,
        TsType rawTarget,
        TsType source,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        var target = MaterializeIfDeferred(rawTarget);
        // Only the immediately related constituent of a target intersection suppresses
        // the weak-type common-property gate. Clear the direct marker before descending so
        // nested property and array-element comparisons use normal semantics; signature
        // relations and primitive apparent-type re-entry explicitly propagate the scoped
        // target-intersection state below.
        var isTargetIntersectionMember = ReferenceEquals(target, t_directIntersectionTarget);
        if (isTargetIntersectionMember)
        {
            t_directIntersectionTarget = null;
        }
        var isDirectTargetIntersectionMember =
            isTargetIntersectionMember || t_targetIntersectionSignatureDepth > 0;
        // Compare identities before UnwrapMappedIntersectionObject below drops the mapped
        // intersection view that carries them. Independently resolved instances of the same
        // recursive alias can retain different deferred or defaulted argument shapes, so the
        // structural fallback must not replace the identical-instantiation shortcut.
        if (source.InstantiationIdentity is { } sourceIdentityBeforeUnwrap &&
            target.InstantiationIdentity is { } targetIdentityBeforeUnwrap &&
            InstantiationIdentitiesEqual(sourceIdentityBeforeUnwrap, targetIdentityBeforeUnwrap))
        {
            return true;
        }
        // UnwrapMappedIntersectionObject drops the alias wrapper that carries the generic
        // instantiation identity. Keep the original target for union-member short-circuiting so
        // a constituent that is the same generic alias instantiation as the target still matches
        // by identity, just as the direct target comparison does.
        var unionRelationTarget = target;
        source = UnwrapMappedIntersectionObject(source);
        target = UnwrapMappedIntersectionObject(target);

        if (source is IntersectionType deferredIntersection &&
            deferredIntersection.Types.Any(static type => type is DeferredType) &&
            deferredIntersection.Types.Any(static type => IsEmptyObjectType(type)))
        {
            var resolvedMembers = new TsType[deferredIntersection.Types.Count];
            var changed = false;
            for (var i = 0; i < resolvedMembers.Length; i++)
            {
                var member = deferredIntersection.Types[i];
                resolvedMembers[i] = member is DeferredType ? Materialize(member) : member;
                changed |= !ReferenceEquals(member, resolvedMembers[i]);
            }

            if (changed)
            {
                var resolvedSource = IntersectionType.CreateNormalized(resolvedMembers);
                return IsAssignableTo(resolvedSource, rawTarget, active, out failure);
            }
        }

        if (target is IntersectionType deferredTargetIntersection &&
            deferredTargetIntersection.Types.Any(static type => type is DeferredType) &&
            deferredTargetIntersection.Types.Any(static type => IsEmptyObjectType(type)))
        {
            var resolvedMembers = new TsType[deferredTargetIntersection.Types.Count];
            var changed = false;
            for (var i = 0; i < resolvedMembers.Length; i++)
            {
                var member = deferredTargetIntersection.Types[i];
                resolvedMembers[i] = member is DeferredType ? Materialize(member) : member;
                changed |= !ReferenceEquals(member, resolvedMembers[i]);
            }

            if (changed)
            {
                var resolvedTarget = IntersectionType.CreateNormalized(resolvedMembers);
                return IsAssignableTo(rawSource, resolvedTarget, active, out failure);
            }
        }

        if (ReferenceEquals(source, target))
        {
            return true;
        }

        if (source is IntersectionType { Types.Count: 1 } sourceSingletonIntersection &&
            !ReferenceEquals(sourceSingletonIntersection.Types[0], sourceSingletonIntersection))
        {
            return IsAssignableTo(sourceSingletonIntersection.Types[0], target, active, out failure);
        }

        if (target is IntersectionType { Types.Count: 1 } targetSingletonIntersection &&
            !ReferenceEquals(targetSingletonIntersection.Types[0], targetSingletonIntersection))
        {
            return IsAssignableTo(source, targetSingletonIntersection.Types[0], active, out failure);
        }

        // Provenance: pinned typescript-go internal/checker/checker.go
        // getSimplifiedIndexedAccessTypeWorker/substituteIndexedMappedType. Generic
        // homomorphic mapped accesses normalize through their mapped template before
        // relation, so Partial<T>[K] participates as T[K] | undefined like the pinned
        // checker instead of retaining a mapped-object comparison.
        if (TryResolveGenericMappedSourceForRelation(source, out var resolvedMappedSource) &&
            !ReferenceEquals(resolvedMappedSource, source))
        {
            return IsAssignableTo(resolvedMappedSource, target, active, out failure);
        }

        if (source.IsAny || target.IsAny || source.IsNever || target is PrimitiveType { DisplayName: "unknown" })
        {
            // Provenance: pinned typescript-go internal/checker/relater.go isSimpleTypeRelatedTo
            // rejects any-to-never (unless the source is an error type, which suppresses cascades).
            if (target is PrimitiveType { IsNever: true } &&
                source is not (ErrorType or PrimitiveType { IsNever: true }))
            {
                failure = Mismatch(source, target);
                return false;
            }

            return true;
        }

        // Provenance: relater.go isRelatedToEx / unionOrIntersectionRelatedTo dispatch on
        // TypeFlags before structural fallback. Only classify union/intersection envelopes here
        // so primitive and object relations keep their allocation-free hot path.
        var sourceFlags = source is UnionType or IntersectionType
            ? TypeFlagsClassifier.GetFlags(source)
            : TypeFlags.None;

        // With strictNullChecks disabled, null and undefined relate to every type except never.
        if (!StrictNullChecks && source is PrimitiveType { DisplayName: "null" or "undefined" } && !target.IsNever)
        {
            return true;
        }

        // See isTypeRelatedTo in the pinned relater: a definitely non-nullable source only needs
        // to relate to the single non-nullable constituent of a nullable union, and errors use
        // that constituent for display (for example string vs number | null | undefined).
        if (target is UnionType { Types.Count: >= 2 } nullableTarget &&
            (TypeFlagsClassifier.GetFlags(target) & TypeFlags.Union) != 0 &&
            IsDefinitelyNonNullable(source))
        {
            TsType? nonNullish = null;
            if (CountNonNullableUnionConstituents(nullableTarget, ref nonNullish) == 1 && nonNullish is not null)
            {
                target = nonNullish;
            }
        }

        if (source is InferTypePlaceholder || target is InferTypePlaceholder)
        {
            return true;
        }

        if (source is PrimitiveType { DisplayName: "unknown" })
        {
            if (target is PrimitiveType { DisplayName: "unknown" or "any" } ||
                target is UnionType targetUnknownUnion &&
                targetUnknownUnion.Types.Any(type =>
                    type.IsAny ||
                    type is PrimitiveType { DisplayName: "unknown" } ||
                    IsAssignableTo(source, type, active, out _)) ||
                target is ConditionalType targetConditional && ConditionalAcceptsUnknown(targetConditional))
            {
                return true;
            }

            failure = Mismatch(source, target);
            return false;
        }

        if (source.InstantiationIdentity is { } sourceIdentity &&
            target.InstantiationIdentity is { } targetIdentity &&
            sourceIdentity.Equals(targetIdentity))
        {
            return true;
        }

        if (source is PrimitiveType sourcePrimitive && target is PrimitiveType targetPrimitive &&
            sourcePrimitive.DisplayName == targetPrimitive.DisplayName)
        {
            return true;
        }

        if (source is PrimitiveType { DisplayName: "undefined" } && target is PrimitiveType { DisplayName: "void" })
        {
            return true;
        }

        // Provenance: pinned typescript-go internal/checker/relater.go isRelatedTo /
        // isWeakType / hasCommonProperties. A weak target has only optional properties and no
        // index or call/construct signatures; sources with apparent properties or signatures
        // must share a known property with it.
        if (TryCheckWeakTypeFailure(source, target, isDirectTargetIntersectionMember, out failure))
        {
            return false;
        }

        if (source is PrimitiveType boxablePrimitive &&
            target is ObjectType boxedTarget)
        {
            if (IsAssignableToBoxedPrimitive(boxablePrimitive, boxedTarget))
            {
                return true;
            }

            if (boxedTarget.IndexSignatures.Count == 0 &&
                boxedTarget.IndexValueType is null &&
                TryGetPrimitiveApparentType(boxablePrimitive, out var apparentPrimitive) &&
                !ReferenceEquals(apparentPrimitive, boxedTarget))
            {
                // Provenance: pinned typescript-go internal/checker/relater.go
                // structuredTypeRelatedToWorker default branch. Replacing a primitive
                // source with its apparent type preserves IntersectionStateTarget, so a
                // target intersection's weak-type gate stays suppressed throughout the
                // apparent-type relation, including its nested property and signature checks.
                using (TargetIntersectionSignatureScope.Enter(
                           isDirectTargetIntersectionMember && IsWeakObjectType(boxedTarget)))
                {
                    if (IsAssignableTo(apparentPrimitive, boxedTarget, active, out _))
                    {
                        return true;
                    }
                }
            }
        }

        // `object` is a non-primitive structured type with no known properties. Upstream only
        // performs the weak-type common-property check when the source itself has properties
        // (or call/construct signatures), so `object` (and `T extends object` through its
        // constraint) satisfies a weak target that has only optional properties.
        if (source is PrimitiveType { DisplayName: "object" } &&
            target is ObjectType weakTarget &&
            weakTarget.Properties.Count > 0 &&
            weakTarget.IndexSignatures.Count == 0 &&
            weakTarget.CallSignatures.Count == 0 &&
            weakTarget.ConstructSignatures.Count == 0 &&
            weakTarget.Properties.All(static property => property.IsOptional))
        {
            return true;
        }

        if (source is KeyOfType sourceKeyOfBeforeUnion)
        {
            return RelateKeyOfSource(sourceKeyOfBeforeUnion, target, active, out failure);
        }

        if (target is KeyOfType targetKeyOfBeforeUnion)
        {
            return RelateKeyOfTarget(source, targetKeyOfBeforeUnion, active, out failure);
        }

        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/relater.go reportRelationError. A target indexed access over an
        // unconstrained type parameter reports the arbitrary-instantiation message when the
        // source is not itself an indexed access.
        if (target is IndexedAccessType targetIndexedAccessForSource &&
            source is not (IndexedAccessType or IntersectionAwareIndexedAccess) &&
            targetIndexedAccessForSource.ObjectType is TypeParameterType targetIndexedParameter &&
            GetBaseConstraintOfTypeForRelation(targetIndexedParameter) is null)
        {
            failure = new RelationFailure(
                $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.",
                [$"  '{target.DisplayName}' could be instantiated with an arbitrary type which could be unrelated to '{source.DisplayName}'."]);
            return false;
        }

        // Provenance: pinned typescript-go internal/checker/relater.go target
        // TypeFlagsIndexedAccess branch (3490-3516). A concrete source first checks the
        // writing constraint derived from the base constraints of the object and index
        // (for example `K & string` constrains to `string`). If no concrete writing
        // constraint exists, the target still defers: T[K] may be instantiated with a
        // narrower member even when T has a base constraint.
        if (target is IndexedAccessType { IsWriteTarget: true } writeIndexedAccessTarget &&
            source is not (IndexedAccessType or IntersectionAwareIndexedAccess))
        {
            if (TryResolveIndexedAccessWriteConstraintForRelation(
                    writeIndexedAccessTarget,
                    out var indexedAccessWriteConstraint))
            {
                if (IsAssignableTo(
                        source,
                        indexedAccessWriteConstraint,
                        active,
                        out var indexedAccessWriteFailure))
                {
                    return true;
                }

                failure = indexedAccessWriteFailure ??
                    Mismatch(source, indexedAccessWriteConstraint);
                return false;
            }

            var outer = Mismatch(source, writeIndexedAccessTarget);
            failure = writeIndexedAccessTarget.ObjectType is TypeParameterType
                ? new RelationFailure(
                    outer.Message,
                    [$"  '{writeIndexedAccessTarget.DisplayName}' could be instantiated with an arbitrary type which could be unrelated to '{source.DisplayName}'."],
                    outer.PreferredCode)
                : outer;
            return false;
        }

        if (target is IntersectionAwareIndexedAccess targetMappedIndexedAccess &&
            source is not (IndexedAccessType or IntersectionAwareIndexedAccess) &&
            IsMappedIntersectionObject(targetMappedIndexedAccess.ObjectType))
        {
            failure = Mismatch(source, target);
            return false;
        }

        if (source is IntersectionAwareIndexedAccess sourceMappedIndexedAccess &&
            target is not (IndexedAccessType or IntersectionAwareIndexedAccess) &&
            IsMappedIntersectionObject(sourceMappedIndexedAccess.ObjectType) &&
            TypeOperations.GetMappedIntersectionIndexedAccessConstraint(sourceMappedIndexedAccess) is { } sourceIndexedConstraint &&
            !ReferenceEquals(sourceIndexedConstraint, sourceMappedIndexedAccess))
        {
            return IsAssignableTo(sourceIndexedConstraint, target, active, out failure);
        }

        if (source is UnionType unionToTypeParameter && target is TypeParameterType targetTypeParameterForUnion)
        {
            var allMembersRelated = true;
            foreach (var member in unionToTypeParameter.Types)
            {
                if (!IsAssignableTo(member, targetTypeParameterForUnion, active, out _))
                {
                    allMembersRelated = false;
                    break;
                }
            }

            if (allMembersRelated)
            {
                return true;
            }

            failure = TypeParameterTargetFailure(unionToTypeParameter, targetTypeParameterForUnion, active);
            return false;
        }

        if ((sourceFlags & TypeFlags.Union) != 0 && source is UnionType sourceUnion)
        {
            RelationFailure? firstFailure = null;
            uint firstFailureRank = uint.MaxValue;
            foreach (var type in sourceUnion.Types)
            {
                // Provenance: pinned typescript-go internal/checker/relater.go
                // isRelatedToEx. Identical generic instantiations relate before their
                // structural intersection views are compared.
                if (type.InstantiationIdentity is { } memberInstantiationIdentity &&
                    unionRelationTarget.InstantiationIdentity is { } targetInstantiationIdentity &&
                    InstantiationIdentitiesEqual(memberInstantiationIdentity, targetInstantiationIdentity))
                {
                    continue;
                }

                if (!IsAssignableTo(type, target, active, out var itemFailure))
                {
                    // Pinned typescript-go orders union constituents by intrinsic TypeFlags
                    // (undefined/null before primitives, type parameters before objects), so
                    // the first flagged constituent supplies the nested relation error.
                    var rank = (uint)TypeFlagsClassifier.GetFlags(type);
                    if (firstFailure is null || rank < firstFailureRank)
                    {
                        firstFailure = itemFailure ?? Mismatch(type, target);
                        firstFailureRank = rank;
                    }
                }
            }

            if (firstFailure is null)
            {
                return true;
            }

            var unionMismatch = Mismatch(source, target);
            failure = new RelationFailure(
                unionMismatch.Message,
                new[] { "  " + firstFailure.Message }.Concat(firstFailure.Chain.Select(static line => "  " + line)).ToArray(),
                unionMismatch.PreferredCode);
            return false;
        }

        // TypeFlagsClassifier normalizes empty and singleton unions to Never and their sole
        // constituent. Preserve the C# envelope behavior those callers already depend on.
        if (source is UnionType { Types.Count: 0 })
        {
            return true;
        }

        if (source is UnionType { Types.Count: 1 } singletonSourceUnion)
        {
            return IsAssignableTo(singletonSourceUnion.Types[0], target, active, out failure);
        }

        if (target is UnionType targetUnion)
        {
            if (source is ObjectType discriminatedSource &&
                IsObjectAssignableToDiscriminatedUnion(discriminatedSource, targetUnion, active))
            {
                return true;
            }

            if (source is TypeParameterType sourceParameterWithConstraint && sourceParameterWithConstraint.ActualConstraint is not null &&
                IsAssignableTo(sourceParameterWithConstraint.ActualConstraint, targetUnion, active, out _))
            {
                return true;
            }

            RelationFailure? bestSpecializedFailure = null;
            TsType? bestSpecializedTarget = null;
            RelationFailure? bestNestedFailure = null;
            var bestNestedScore = -1;
            foreach (var type in targetUnion.Types)
            {
                if (IsAssignableTo(source, type, active, out var targetMemberFailure))
                {
                    return true;
                }

                if (targetMemberFailure is not null &&
                    ((source is FunctionType &&
                      (type is FunctionType || type is ObjectType { CallSignatures.Count: > 0 })) ||
                     (source is ConstructorType &&
                      (type is ConstructorType || type is ObjectType { ConstructSignatures.Count: > 0 }))))
                {
                    var plainNestedFailure = Mismatch(source, type);
                    if (targetMemberFailure.Chain.Count > 0 ||
                        !string.Equals(targetMemberFailure.Message, plainNestedFailure.Message, StringComparison.Ordinal))
                    {
                        var score = targetMemberFailure.Chain.Count;
                        if (score > bestNestedScore)
                        {
                            bestNestedScore = score;
                            bestNestedFailure = targetMemberFailure;
                        }
                    }
                }

                if (targetMemberFailure is not null)
                {
                    var plainFailure = Mismatch(source, type);
                    if (targetMemberFailure.Chain.Count > 0 ||
                        !string.Equals(targetMemberFailure.Message, plainFailure.Message, StringComparison.Ordinal))
                    {
                        // Keep the most recent informative constituent mismatch. For example,
                        // `T | T[]` elaborates against `T[]` when a record is not assignable to
                        // either member, while primitive unions keep the concise union message.
                        bestSpecializedFailure = targetMemberFailure;
                        bestSpecializedTarget = type;
                    }
                }
            }

            if (source is IndexedAccessType sourceIndexedInUnion &&
                IsUnconstrainedIndexedAccessObject(sourceIndexedInUnion.ObjectType))
            {
                return RelateSourceIndexedAccessToTarget(sourceIndexedInUnion, targetUnion, active, out failure);
            }

            if (source is TypeParameterType { ActualConstraint: { } actualConstraint } constrainedSource &&
                !ReferenceEquals(actualConstraint, constrainedSource) &&
                !IsAssignableTo(actualConstraint, targetUnion, active, out var constraintUnionFailure))
            {
                var mismatch = Mismatch(source, target);
                failure = constraintUnionFailure is null || constraintUnionFailure.Message == mismatch.Message
                    ? mismatch
                    : new RelationFailure(
                        mismatch.Message,
                        new[] { "  " + constraintUnionFailure.Message }
                            .Concat(constraintUnionFailure.Chain.Select(static line => "  " + line))
                            .ToArray(),
                        mismatch.PreferredCode);
                return false;
            }

            if (source is IntersectionType sourceIntersectionInUnion &&
                TryRelateEffectiveIntersectionConstraint(sourceIntersectionInUnion, targetUnion, active))
            {
                return true;
            }

            if (source is not (ConditionalType or InferenceConditionalType))
            {
                var unionMismatch = Mismatch(source, target);
                if (bestNestedFailure is not null)
                {
                    failure = new RelationFailure(
                        unionMismatch.Message,
                        new[] { "  " + bestNestedFailure.Message }
                            .Concat(bestNestedFailure.Chain.Select(static line => "  " + line))
                            .ToArray(),
                        unionMismatch.PreferredCode);
                    return false;
                }

                if (bestSpecializedFailure is not null && bestSpecializedTarget is ArrayType)
                {
                    var chain = new List<string>();
                    if (!string.Equals(bestSpecializedFailure.Message, unionMismatch.Message, StringComparison.Ordinal))
                    {
                        chain.Add("  " + bestSpecializedFailure.Message);
                    }

                    chain.AddRange(bestSpecializedFailure.Chain.Select(static line => "  " + line));
                    if (chain.Count > 0)
                    {
                        failure = new RelationFailure(unionMismatch.Message, chain.ToArray(), unionMismatch.PreferredCode);
                        return false;
                    }
                }

                failure = unionMismatch;
                return false;
            }
        }

        // Provenance: relater.go unionOrIntersectionRelatedTo deconstructs a source
        // intersection with someTypeRelatedToType before structured and primitive fallback.
        // The C# representation retains intersections as envelopes, so TypeFlagsClassifier
        // supplies the upstream kind when a constituent satisfies a primitive or unit target.
        if ((sourceFlags & TypeFlags.Intersection) != 0 &&
            source is IntersectionType sourceIntersectionForPrimitive &&
            (TypeFlagsClassifier.GetFlags(target) & TypeFlags.Primitive) != 0)
        {
            foreach (var constituent in sourceIntersectionForPrimitive.Types)
            {
                if (IsAssignableTo(constituent, target, active, out _))
                {
                    return true;
                }
            }

            if (TryRelateEffectiveIntersectionConstraint(sourceIntersectionForPrimitive, target, active))
            {
                return true;
            }

            failure = Mismatch(source, target);
            return false;
        }

        if (source is MappedIndexedAccessType mappedAccess)
        {
            return RelateMappedIndexedAccess(mappedAccess, target, out failure);
        }

        var sourceMapped = source as MappedType ?? (source as ObjectType)?.SourceMappedType;
        var targetMapped = target as MappedType ?? (target as ObjectType)?.SourceMappedType;
        if (t_varianceProbeDepth > 0)
        {
            var mappedReliability = InferredVariance.Invariant;
            if (sourceMapped is not null)
            {
                mappedReliability |= GetCombinedMappedTypeOptionality(sourceMapped) < 0
                    ? InferredVariance.Unmeasurable
                    : InferredVariance.Unreliable;
            }

            if (targetMapped is not null)
            {
                mappedReliability |= GetCombinedMappedTypeOptionality(targetMapped) < 0
                    ? InferredVariance.Unmeasurable
                    : InferredVariance.Unreliable;
            }

            if ((sourceMapped is null && source is ObjectType { IsMaterializedMappedType: true }) ||
                (targetMapped is null && target is ObjectType { IsMaterializedMappedType: true }))
            {
                mappedReliability |= InferredVariance.Unreliable;
            }

            if (mappedReliability != InferredVariance.Invariant)
            {
                // Provenance: pinned typescript-go internal/checker/relater.go mappedTypeRelatedTo
                // reports -? mapped constraints through reportUnmeasurableMapper and ordinary
                // mapped constraints through reportUnreliableMapper.
                t_varianceProbeReliability |= mappedReliability;
            }
        }

        if (sourceMapped is not null && targetMapped is not null)
        {
            if (TryRelateHomomorphicMappedTypes(sourceMapped, targetMapped, active, out var related, out failure))
            {
                return related;
            }

            return RelateGenericMappedTypes(sourceMapped, targetMapped, active, out failure);
        }

        if (sourceMapped is not null && target is TypeParameterType mappedTargetParameter &&
            IsHomomorphicMappedOver(sourceMapped, mappedTargetParameter) &&
            IsMappedTemplateDirectlyBasedOnProjection(sourceMapped))
        {
            return RelateMappedTypeToTypeParameter(
                sourceMapped,
                mappedTargetParameter,
                active,
                out failure);
        }

        if (target is MappedType targetRawMapped && sourceMapped is null &&
            source is not TypeParameterType && source is not MappedType &&
            IsGenericMappedTargetOverTypeParameter(targetRawMapped) &&
            !IsEmptyObjectType(source))
        {
            return RelateSourceToGenericMappedTarget(source, targetRawMapped, active, out failure);
        }

        if (source is IndexedAccessType or IntersectionAwareIndexedAccess &&
            target is IndexedAccessType or IntersectionAwareIndexedAccess)
        {
            TryGetIndexedAccessParts(source, out var sourceIndexedObject, out var sourceIndexedType);
            TryGetIndexedAccessParts(target, out var targetIndexedObject, out var targetIndexedType);
            return RelateIndexedAccessParts(
                source,
                target,
                sourceIndexedObject,
                sourceIndexedType,
                targetIndexedObject,
                targetIndexedType,
                active,
                out failure);
        }

        if (source is TypeParameterType sourceParameterForMapped &&
            target is MappedType mappedFromParameter &&
            IsHomomorphicMappedOver(mappedFromParameter, sourceParameterForMapped) &&
            IsMappedTemplateDirectlyBasedOnProjection(mappedFromParameter))
        {
            if (IsSimpleMappedProjectionOf(mappedFromParameter, sourceParameterForMapped))
            {
                return true;
            }

            if (GetCombinedMappedTypeOptionality(mappedFromParameter) < 0)
            {
                failure = Mismatch(source, target);
                return false;
            }
        }

        if (target is MappedType targetMappedFromEmpty &&
            TryGetHomomorphicMappedBase(targetMappedFromEmpty, out var emptyBase) &&
            emptyBase is TypeParameterType &&
            IsEmptyObjectType(source) &&
            IsMappedTemplateDirectlyBasedOnProjection(targetMappedFromEmpty))
        {
            var emptyTargetOptionality = GetCombinedMappedTypeOptionality(targetMappedFromEmpty);
            if (emptyTargetOptionality > 0)
            {
                return true;
            }

            if (emptyTargetOptionality < 0)
            {
                failure = Mismatch(source, target);
                return false;
            }
        }

        if (StrictNullChecks &&
            IsUnconstrainedTypeParameterIndexedAccess(source) &&
            IsEmptyObjectType(target))
        {
            failure = Mismatch(source, target);
            return false;
        }

        if (IsUnconstrainedTypeParameterIndexedAccess(source) &&
            target is IntersectionType sourceDeferredTargetIntersection)
        {
            foreach (var constituent in sourceDeferredTargetIntersection.Types)
            {
                if (!IsAssignableTo(source, constituent, active, out var constituentFailure))
                {
                    failure = WrapIntersectionFailure(
                        source,
                        target,
                        constituentFailure ?? Mismatch(source, target));
                    return false;
                }
            }

            return true;
        }

        if (target is ObjectType
            {
                IsUnresolvedMappedProxy: true,
                UnresolvedMappedKeyConstraint: var mappedKeyConstraint,
            } &&
            IsBroadPropertyKeyConstraint(mappedKeyConstraint) &&
            (source.IsObjectLike || source is PrimitiveType { DisplayName: "object" }) &&
            source is not PrimitiveType { DisplayName: "null" or "undefined" })
        {
            // A generic Record<K, T> with K still constrained only to keyof any can accept an
            // object while K/T are being inferred; concrete or narrower key constraints still
            // go through normal mapped-type checking.
            return true;
        }

        // Unresolved computations have no concrete structure yet. Do not treat them as
        // universally compatible: that masks rejected overloads and creates unrelated
        // type-parameter identities downstream. Structurally equivalent deferred types
        // still relate coinductively.
        // Provenance: pinned typescript-go internal/checker/relater.go
        // structuredTypeRelatedToWorker source TypeFlagsIndexedAccess constraint fallback.
        // A deferred indexed access over an unconstrained type parameter relates to its
        // base constraint (for example T[keyof T] -> T[string] | T[number] | T[symbol]).
        if (source is IndexedAccessType sourceIndexedDeferred &&
            IsUnconstrainedIndexedAccessObject(sourceIndexedDeferred.ObjectType))
        {
            return RelateSourceIndexedAccessToTarget(sourceIndexedDeferred, target, active, out failure);
        }

        // Provenance: pinned typescript-go internal/checker/relater.go
        // structuredTypeRelatedToWorker source TypeFlagsConditional fallback. Upstream relates a
        // deferred source conditional through its default constraint first (eliding an `any`
        // branch) and then through its distributive constraint for a non-conditional target.
        // Falling through to the generic deferred-compatible shortcut here masks concrete
        // targets such as `ReturnType<T[M]> -> A` when the conditional's constraint is `unknown`.
        if (source is ConditionalType or InferenceConditionalType &&
            IsDeeplyNestedConditionalSource(source))
        {
            // Provenance: pinned typescript-go internal/checker/relater.go
            // structuredTypeRelatedToWorker TypeFlagsConditional deep-nesting bailout. Upstream
            // returns Maybe when the source stack contains 10 conditionals with the same
            // recursion identity; distinct aliases therefore keep their own source count.
            return true;
        }

        if (source is ConditionalType or InferenceConditionalType &&
            target is not DeferredType &&
            IsDeferredConditionalCheckType(
                GetConditionalCheckType(source),
                GetConditionalExtendsType(source)))
        {
            var defaultConstraint = source is ConditionalType conditionalSource
                ? conditionalSource.GetDefaultConstraint()
                : ((InferenceConditionalType)source).GetDefaultConstraint();
            if (defaultConstraint is not null)
            {
                if (IsAssignableToFromConditionalConstraint(defaultConstraint, target, active, out var defaultFailure))
                {
                    return true;
                }

                var distributiveConstraint = source is ConditionalType distributiveConditional
                    ? distributiveConditional.GetDistributiveConstraint()
                    : ((InferenceConditionalType)source).GetDistributiveConstraint();
                if (distributiveConstraint is not null)
                {
                    if (IsAssignableToFromConditionalConstraint(distributiveConstraint, target, active, out var distributiveFailure))
                    {
                        return true;
                    }

                    failure = NestFailure(
                        Mismatch(source, target),
                        distributiveFailure ?? Mismatch(distributiveConstraint, target));
                    return false;
                }

                failure = NestFailure(
                    Mismatch(source, target),
                    defaultFailure ?? Mismatch(defaultConstraint, target));
                return false;
            }

            // Constraint resolution could not complete (recursive/guarded); retain the
            // existing deferred-compatible behavior below.
        }

        if ((source is DeferredType && source is not TemplateLiteralType) ||
            (target is DeferredType && target is not TemplateLiteralType))
        {
            if (source is DeferredType && target is DeferredType &&
                AreStructurallyEquivalent(source, target))
            {
                return true;
            }

            if ((source is IndexedAccessType { ObjectType: TypeParameterType sourceDeferredParameter } &&
                 GetBaseConstraintOfTypeForRelation(sourceDeferredParameter) is null) ||
                (target is IndexedAccessType { ObjectType: TypeParameterType targetDeferredParameter } &&
                 GetBaseConstraintOfTypeForRelation(targetDeferredParameter) is null))
            {
                failure = Mismatch(source, target);
                return false;
            }

            return true;
        }

        if (source is LiteralType literal)
        {
            if (target is LiteralType targetLiteral)
            {
                if (literal.BaseType == targetLiteral.BaseType &&
                    LiteralsHaveCompatibleIdentity(literal, targetLiteral) &&
                    (literal.Value == targetLiteral.Value ||
                     literal.UnderlyingValue is { } underlying &&
                     underlying == targetLiteral.Value ||
                     ShareNominalStringEnumUnderlyingValue(literal, targetLiteral) ||
                     literal.BaseType == PrimitiveType.Number &&
                     targetLiteral.UnderlyingValue is { } targetUnderlying &&
                     literal.Value == targetUnderlying ||
                     literal.BaseType == PrimitiveType.Number &&
                     TryGetNumber(literal, out var sourceNumber) &&
                     TryGetNumber(targetLiteral, out var targetNumber) &&
                     sourceNumber == targetNumber))
                {
                    return true;
                }

                failure = Mismatch(source, target);
                return false;
            }

            if (target is TemplateLiteralType targetTemplateLiteral)
            {
                if (literal.BaseType == PrimitiveType.String &&
                    TemplateLiteralTypes.IsTypeMatchedByTemplateLiteralType(
                        literal,
                        targetTemplateLiteral,
                        (sourceType, targetType) => IsAssignableTo(sourceType, targetType, active, out _)))
                {
                    return true;
                }

                failure = Mismatch(source, target);
                return false;
            }

            if (target is EnumType targetEnum)
            {
                if (targetEnum.IsNumeric &&
                    literal.BaseType == PrimitiveType.Number &&
                    (IsNumericEnumMemberValue(targetEnum, literal) ||
                     TryGetNumber(literal, out var value) && targetEnum.ContainsNumber(value)))
                {
                    return true;
                }

                failure = Mismatch(source, target);
                return false;
            }

            if (target is TypeResolver.StringMappingType targetStringMapping &&
                IsMemberOfStringMapping(literal, targetStringMapping, active))
            {
                return true;
            }

            if (IsAssignableTo(literal.BaseType, target, active, out _))
            {
                return true;
            }

            failure = Mismatch(source, target);
            return false;
        }

        if (target is LiteralType)
        {
            if (source is TypeParameterType { ActualConstraint: not null } constrainedSource)
            {
                return IsAssignableTo(constrainedSource.ActualConstraint, target, active, out failure);
            }

            if (source is TemplateLiteralType)
            {
                var sourceConstraint = GetBaseConstraintOfTypeForRelation(source);
                if (sourceConstraint is not null &&
                    !ReferenceEquals(sourceConstraint, source) &&
                    !AreStructurallyEquivalent(sourceConstraint, source))
                {
                    if (IsAssignableTo(sourceConstraint, target, active, out var constraintFailure))
                    {
                        return true;
                    }

                    failure = constraintFailure is null
                        ? Mismatch(source, target)
                        : NestFailure(Mismatch(source, target), constraintFailure);
                    return false;
                }
            }

            if (source is EnumType sourceEnum &&
                target is LiteralType { BaseType.DisplayName: "number" } numberLiteral &&
                !sourceEnum.HasUnknownValues &&
                sourceEnum.KnownNumericValues.Count > 0 &&
                TryGetEnumMemberNumericTargetValue(sourceEnum, numberLiteral, out var literalValue) &&
                sourceEnum.KnownNumericValues.All(v => Math.Abs(v - literalValue) < double.Epsilon))
            {
                return true;
            }

            failure = Mismatch(source, target);
            return false;
        }

        if (source is EnumType sourceEnumType && target is EnumType targetEnumType)
        {
            if (ReferenceEquals(sourceEnumType, targetEnumType) ||
                sourceEnumType.Name == targetEnumType.Name &&
                (string.Equals(sourceEnumType.MemberName, targetEnumType.MemberName, StringComparison.Ordinal) ||
                 sourceEnumType.MemberName is not null && targetEnumType.MemberName is null))
            {
                return true;
            }

            failure = Mismatch(source, target);
            return false;
        }

        if (source is EnumType numericEnum)
        {
            if (numericEnum.IsNumeric && target is PrimitiveType { DisplayName: "number" })
            {
                return true;
            }

            if (target is PrimitiveType { DisplayName: "object" })
            {
                failure = Mismatch(source, target);
                return false;
            }
        }

        if (target is EnumType enumTarget)
        {
            if (source is PrimitiveType { DisplayName: "number" } && enumTarget.IsNumeric)
            {
                return true;
            }

            if (source is PrimitiveType { DisplayName: "number" })
            {
                return true;
            }
        }

        if (source is PrimitiveType { DisplayName: "number" } && target is PrimitiveType { DisplayName: "number" } ||
            source is PrimitiveType { DisplayName: "string" } && target is PrimitiveType { DisplayName: "string" } ||
            source is PrimitiveType { DisplayName: "boolean" } && target is PrimitiveType { DisplayName: "boolean" } ||
            source is PrimitiveType { DisplayName: "bigint" } && target is PrimitiveType { DisplayName: "bigint" } ||
            source is PrimitiveType { DisplayName: "symbol" } && target is PrimitiveType { DisplayName: "symbol" } ||
            source is PrimitiveType { DisplayName: "void" } && target is PrimitiveType { DisplayName: "void" } ||
            source is PrimitiveType { DisplayName: "null" } && target is PrimitiveType { DisplayName: "null" } ||
            source is PrimitiveType { DisplayName: "undefined" } && target is PrimitiveType { DisplayName: "undefined" })
        {
            return true;
        }

        if (source is TypeParameterType sourceParameter)
        {
            if (target is TypeParameterType targetParameter && ReferenceEquals(sourceParameter.Identity, targetParameter.Identity))
            {
                return true;
            }

            if (target is UnionType unionTarget && unionTarget.Types.Any(item => item is TypeParameterType p && ReferenceEquals(p.Identity, sourceParameter.Identity)))
            {
                return true;
            }

            if (target is IntersectionType parameterTargetIntersection &&
                parameterTargetIntersection.Types.Any(type =>
                    type is TypeParameterType { Identity: var identity } &&
                    ReferenceEquals(identity, sourceParameter.Identity)))
            {
                foreach (var constituent in parameterTargetIntersection.Types)
                {
                    if (!IsAssignableTo(sourceParameter, constituent, active, out var constituentFailure))
                    {
                        failure = WrapIntersectionFailure(
                            source,
                            target,
                            constituentFailure ?? Mismatch(source, target));
                        return false;
                    }
                }

                return true;
            }

            if (sourceParameter.ActualConstraint is not null)
            {
                if (AreStructurallyEquivalent(sourceParameter.ActualConstraint, target))
                {
                    return true;
                }

                if (IsAssignableTo(sourceParameter.ActualConstraint, target, active, out var constraintFailure))
                {
                    return true;
                }

                // Provenance: pinned typescript-go internal/checker/relater.go
                // structuredTypeRelatedToWorker. A failed source type-variable constraint is not
                // reported when the target is also a type parameter; the target type-parameter
                // branch below supplies reportRelationError's explanation instead.
                if (target is not TypeParameterType)
                {
                    var mismatch = Mismatch(source, target);
                    if (constraintFailure is null)
                    {
                        failure = mismatch;
                    }
                    else if (constraintFailure.Message == mismatch.Message)
                    {
                        failure = constraintFailure.Chain.Count == 0
                            ? mismatch
                            : new RelationFailure(mismatch.Message, constraintFailure.Chain, mismatch.PreferredCode);
                    }
                    else
                    {
                        failure = new RelationFailure(
                            mismatch.Message,
                            new[] { "  " + constraintFailure.Message }
                                .Concat(constraintFailure.Chain.Select(static line => "  " + line))
                                .ToArray(),
                            mismatch.PreferredCode);
                    }
                    return false;
                }
            }

            if (target is TypeParameterType differentTarget)
            {
                var targetFailure = TypeParameterTargetFailure(source, differentTarget, active);
                if (sourceParameter.DisplayName == differentTarget.DisplayName)
                {
                    // Provenance: pinned typescript-go internal/checker/relater.go
                    // reportRelationError emits the target type-parameter explanation before
                    // selecting the same-name TS2719 message.
                    failure = new RelationFailure(
                        $"Type '{source.DisplayName}' is not assignable to type '{differentTarget.DisplayName}'. " +
                        "Two different types with this name exist, but they are unrelated.",
                        targetFailure.Chain,
                        2719);
                    return false;
                }

                failure = targetFailure;
                return false;
            }

            failure = Mismatch(source, target);
            return false;
        }

        if (target is TypeParameterType nakedTarget)
        {
            if (source is IntersectionType sourceIntersectionWithParameter &&
                sourceIntersectionWithParameter.Types.Any(type => IsAssignableTo(type, nakedTarget, active, out _)))
            {
                return true;
            }

            failure = TypeParameterTargetFailure(source, nakedTarget, active);
            return false;
        }

        if (source is TypeResolver.StringMappingType sourceMapping)
        {
            if (target is TypeResolver.StringMappingType targetMapping)
            {
                if (sourceMapping.Kind != targetMapping.Kind)
                {
                    failure = Mismatch(source, target);
                    return false;
                }

                if (IsAssignableTo(sourceMapping.Target, targetMapping.Target, active, out var mappingFailure))
                {
                    return true;
                }

                failure = mappingFailure is null
                    ? Mismatch(source, target)
                    : NestFailure(Mismatch(source, target), mappingFailure);
                return false;
            }

            var sourceConstraint = GetBaseConstraintOfTypeForRelation(sourceMapping);
            if (sourceConstraint is not null &&
                !ReferenceEquals(sourceConstraint, sourceMapping) &&
                !AreStructurallyEquivalent(sourceConstraint, sourceMapping))
            {
                if (IsAssignableTo(sourceConstraint, target, active, out var constraintFailure))
                {
                    return true;
                }

                failure = constraintFailure is null
                    ? Mismatch(source, target)
                    : NestFailure(Mismatch(source, target), constraintFailure);
                return false;
            }

            failure = Mismatch(source, target);
            return false;
        }

        if (target is TypeResolver.StringMappingType targetMappingForNonMappingSource)
        {
            if (IsMemberOfStringMapping(source, targetMappingForNonMappingSource, active))
            {
                return true;
            }

            failure = Mismatch(source, target);
            return false;
        }

        if (target is ObjectType emptyTarget &&
            !IsProvisional(emptyTarget.Properties) &&
            !IsProvisional(emptyTarget.IndexSignatures) &&
            !IsProvisional(emptyTarget.CallSignatures) &&
            !IsProvisional(emptyTarget.ConstructSignatures) &&
            emptyTarget.Properties.Count == 0 &&
            emptyTarget.IndexSignatures.Count == 0 &&
            emptyTarget.CallSignatures.Count == 0 &&
            emptyTarget.ConstructSignatures.Count == 0 &&
            source is not PrimitiveType { DisplayName: "null" or "undefined" or "unknown" or "void" })
        {
            return true;
        }

        // Every structured value is assignable to the global Object interface. The comparable
        // relation builds on assignability, so this also keeps object values comparable with
        // `Object.prototype` instead of reporting TS2367 or TS2740 for ordinary interfaces/classes.
        if (target is ObjectType globalObjectTarget &&
            IsGlobalObjectType(globalObjectTarget) &&
            source.IsObjectLike)
        {
            return true;
        }

        if (target is PrimitiveType { DisplayName: "object" })
        {
            if (source.IsObjectLike)
            {
                return true;
            }

            failure = Mismatch(source, target);
            return false;
        }

        if (source is TemplateLiteralType && target is PrimitiveType { DisplayName: "string" })
        {
            return true;
        }

        if (target is PrimitiveType)
        {
            failure = Mismatch(source, target);
            return false;
        }

        var (sourceComparisonKey, targetComparisonKey) = GetComparisonPairKeys(source, target);
        var comparison = new ComparisonPair(sourceComparisonKey, targetComparisonKey);
        if (!active.Add(comparison))
        {
            // Recursive generic/object structures are checked coinductively: a pair already
            // being compared is assumed compatible unless a finite path finds a mismatch.
            return true;
        }

        try
        {
            if (target is IntersectionType targetIntersection)
            {
                foreach (var type in targetIntersection.Types)
                {
                    var previousDirectTarget = t_directIntersectionTarget;
                    t_directIntersectionTarget = Materialize(type);
                    try
                    {
                        if (!IsAssignableTo(source, type, active, out var itemFailure))
                        {
                            failure = WrapIntersectionFailure(source, target, itemFailure ?? Mismatch(source, target));
                            return false;
                        }
                    }
                    finally
                    {
                        t_directIntersectionTarget = previousDirectTarget;
                    }
                }

                return true;
            }

            if (source is IntersectionType sourceIntersection)
            {
                if (target is ObjectType targetIntersectionObject)
                {
                    if (IsIntersectionAssignableToObject(
                            sourceIntersection,
                            targetIntersectionObject,
                            active,
                            out var intersectionObjectFailure))
                    {
                        return true;
                    }

                    if (TryRelateEffectiveIntersectionConstraint(sourceIntersection, target, active))
                    {
                        return true;
                    }

                    failure = intersectionObjectFailure ?? Mismatch(source, target);
                    return false;
                }

                foreach (var type in sourceIntersection.Types)
                {
                    if (IsAssignableTo(type, target, active, out _))
                    {
                        return true;
                    }
                }

                if (TryRelateEffectiveIntersectionConstraint(sourceIntersection, target, active))
                {
                    return true;
                }

                failure = Mismatch(source, target);
                return false;
            }

            if (target is TemplateLiteralType targetTemplateLiteral)
            {
                if (t_varianceProbeDepth > 0 && source is TemplateLiteralType)
                {
                    // Provenance: pinned typescript-go internal/checker/relater.go
                    // relater reports markers reached through template placeholders as unreliable.
                    t_varianceProbeReliability |= InferredVariance.Unreliable;
                }

                if (source is TemplateLiteralType or LiteralType &&
                    TemplateLiteralTypes.IsTypeMatchedByTemplateLiteralType(
                        source,
                        targetTemplateLiteral,
                        (sourceType, targetType) => IsAssignableTo(sourceType, targetType, active, out _)))
                {
                    return true;
                }

                failure = Mismatch(source, target);
                return false;
            }

            if (source is ArrayType sourceArray)
            {
                if (target is ArrayType targetArray)
                {
                    if (sourceArray.IsReadonly && !targetArray.IsReadonly)
                    {
                        failure = new RelationFailure(
                            $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.",
                            [$"  The type '{source.DisplayName}' is 'readonly' and cannot be assigned to the mutable type '{target.DisplayName}'."],
                            4104);
                        return false;
                    }

                    if (IsAssignableTo(sourceArray.ElementType, targetArray.ElementType, active, out var elementFailure))
                    {
                        return true;
                    }

                    failure = ArrayFailure(source, target, elementFailure);
                    return false;
                }

                if (target is TupleType targetTuple)
                {
                    if (sourceArray.IsReadonly && !targetTuple.IsReadonly)
                    {
                        failure = new RelationFailure(
                            $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.",
                            [$"  The type '{source.DisplayName}' is 'readonly' and cannot be assigned to the mutable type '{target.DisplayName}'."],
                            4104);
                        return false;
                    }

                    if (sourceArray.ElementType is UnionType { FreshLiteralElements: { } literalElements })
                    {
                        var missingRequiredElement = false;
                        for (var missingIndex = literalElements.Count; missingIndex < targetTuple.ElementTypes.Count; missingIndex++)
                        {
                            if (!targetTuple.IsOptionalElement(missingIndex) &&
                                !(missingIndex == targetTuple.ElementTypes.Count - 1 && targetTuple.ElementTypes[missingIndex] is ArrayType))
                            {
                                missingRequiredElement = true;
                                break;
                            }
                        }

                        if (literalElements.Count > targetTuple.ElementTypes.Count || missingRequiredElement)
                        {
                            failure = literalElements.Count < targetTuple.ElementTypes.Count
                                ? new RelationFailure(
                                    Mismatch(source, target).Message,
                                    [$"  Target requires {targetTuple.ElementTypes.Count} element(s) but source may have fewer."])
                                : new RelationFailure(
                                    Mismatch(source, target).Message,
                                    [$"  Source has {literalElements.Count} element(s) but target allows only {targetTuple.ElementTypes.Count}."]);
                            return false;
                        }

                        for (var i = 0; i < literalElements.Count; i++)
                        {
                            var targetElement = targetTuple.IsRestElement(i) &&
                                targetTuple.ElementTypes[i] is ArrayType targetRestElement
                                    ? targetRestElement.ElementType
                                    : targetTuple.ElementTypes[i];
                            if (!IsAssignableTo(literalElements[i], targetElement, active, out var literalElementFailure))
                            {
                                failure = literalElementFailure is null
                                    ? Mismatch(source, target)
                                    : new RelationFailure(
                                        Mismatch(source, target).Message,
                                        new[] { "  " + literalElementFailure.Message }
                                            .Concat(literalElementFailure.Chain.Select(static line => "  " + line))
                                            .ToArray());
                                return false;
                            }
                        }

                        return true;
                    }

                    if (targetTuple.ElementTypes.Count == 1 &&
                        targetTuple.IsRestElement(0) &&
                        targetTuple.ElementTypes[0] is ArrayType targetRest)
                    {
                        if (IsAssignableTo(sourceArray.ElementType, targetRest.ElementType, active, out var restFailure))
                        {
                            return true;
                        }

                        failure = ArrayFailure(source, target, restFailure);
                        return false;
                    }

                    var requiredTargetElementCount = 0;
                    var targetRestIndex = -1;
                    for (var requiredIndex = 0; requiredIndex < targetTuple.ElementTypes.Count; requiredIndex++)
                    {
                        if (targetRestIndex < 0 && targetTuple.IsRestElement(requiredIndex))
                        {
                            targetRestIndex = requiredIndex;
                        }

                        if (!targetTuple.IsOptionalElement(requiredIndex) && !targetTuple.IsRestElement(requiredIndex))
                        {
                            requiredTargetElementCount++;
                        }
                    }

                    if (requiredTargetElementCount > 0)
                    {
                        if (targetRestIndex >= 0)
                        {
                            // Provenance: pinned typescript-go internal/checker/relater.go
                            // propertiesRelatedTo: an array source has one implicit rest position.
                            // When the target has a rest element it maps over the rest segment and
                            // reports the required target element that cannot be supplied.
                            var targetPosition = targetRestIndex == 0
                                ? targetTuple.ElementTypes.Count - 1
                                : 0;
                            if (!targetTuple.IsOptionalElement(targetPosition) &&
                                !targetTuple.IsRestElement(targetPosition))
                            {
                                failure = new RelationFailure(
                                    Mismatch(source, target).Message,
                                    [$"  Source provides no match for required element at position {targetPosition} in target."]);
                                return false;
                            }
                        }

                        failure = new RelationFailure(
                            Mismatch(source, target).Message,
                            [$"  Target requires {requiredTargetElementCount} element(s) but source may have fewer."]);
                        return false;
                    }

                    foreach (var element in targetTuple.ElementTypes)
                    {
                        if (!IsAssignableTo(sourceArray.ElementType, element, active, out var elementFailure))
                        {
                            failure = elementFailure is null
                                ? Mismatch(source, target)
                                : new RelationFailure(
                                    Mismatch(source, target).Message,
                                    new[] { "  " + elementFailure.Message }.Concat(elementFailure.Chain.Select(static line => "  " + line)).ToArray());
                            return false;
                        }
                    }

                    failure = new RelationFailure(
                        Mismatch(source, target).Message,
                        [$"  Target requires {targetTuple.ElementTypes.Count} element(s) but source may have fewer."]);
                    return false;
                }

                if (target is ObjectType targetArrayObject)
                {
                    if (isDirectTargetIntersectionMember &&
                        IsWeakObjectType(targetArrayObject))
                    {
                        return IsArrayOrTupleAssignableToWeakObject(sourceArray, targetArrayObject, active);
                    }

                    if (IsArrayLikeTargetAssignableTo(sourceArray, targetArrayObject, active))
                    {
                        return true;
                    }
                }
            }

            if (source is TupleType sourceTuple)
            {
                if (target is ArrayType targetArray)
                {
                    if (sourceTuple.IsReadonly && !targetArray.IsReadonly)
                    {
                        failure = new RelationFailure(
                            $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.",
                            [$"  The type '{source.DisplayName}' is 'readonly' and cannot be assigned to the mutable type '{target.DisplayName}'."],
                            4104);
                        return false;
                    }

                    for (var i = 0; i < sourceTuple.ElementTypes.Count; i++)
                    {
                        var element = sourceTuple.IsRestElement(i)
                            ? ProjectTupleRestCarrierElementType(sourceTuple.ElementTypes[i])
                            : sourceTuple.ElementTypes[i];
                        if (!IsAssignableTo(element, targetArray.ElementType, active, out var elementFailure))
                        {
                            failure = ArrayFailure(source, target, elementFailure);
                            return false;
                        }
                    }

                    return true;
                }

                if (target is TupleType targetTuple)
                {
                    if (sourceTuple.IsReadonly && !targetTuple.IsReadonly)
                    {
                        failure = new RelationFailure(
                            $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.",
                            [$"  The type '{source.DisplayName}' is 'readonly' and cannot be assigned to the mutable type '{target.DisplayName}'."],
                            4104);
                        return false;
                    }

                    var sourceTupleInfo = ExpandTupleRestElements(sourceTuple);
                    var targetTupleInfo = ExpandTupleRestElements(targetTuple);
                    if (targetTupleInfo.RestArrayIndex >= 0)
                    {
                        var targetRestIndex = targetTupleInfo.RestArrayIndex;
                        if (targetTupleInfo.Elements[targetRestIndex] is not ArrayType targetRestArray)
                        {
                            failure = new RelationFailure(
                                Mismatch(source, target).Message,
                                [$"  Target requires {targetTuple.ElementTypes.Count} element(s) but source may have fewer."]);
                            return false;
                        }

                        var targetArity = targetTupleInfo.Elements.Count;
                        var targetEndCount = targetArity - targetRestIndex - 1;
                        var requiredRestTargetCount = 0;
                        for (var requiredIndex = 0; requiredIndex < targetArity; requiredIndex++)
                        {
                            if (requiredIndex != targetRestIndex && !targetTupleInfo.Optional[requiredIndex])
                            {
                                requiredRestTargetCount++;
                            }
                        }

                        if (sourceTupleInfo.RestArrayIndex < 0 &&
                            sourceTupleInfo.Elements.Count < requiredRestTargetCount)
                        {
                            failure = new RelationFailure(
                                Mismatch(source, target).Message,
                                [$"  Target requires {targetTuple.ElementTypes.Count} element(s) but source may have fewer."]);
                            return false;
                        }

                        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
                        // internal/checker/relater.go propertiesRelatedTo (tuple target loop).
                        // Align leading elements from the front and trailing fixed elements
                        // from the end; positions between them are checked against the rest
                        // element. This permits omitted optional elements before a rest element
                        // while still rejecting incompatible fixed and rest payloads.
                        for (var sourcePosition = 0; sourcePosition < sourceTupleInfo.Elements.Count; sourcePosition++)
                        {
                            var sourcePositionFromEnd = sourceTupleInfo.Elements.Count - 1 - sourcePosition;
                            int targetPosition;
                            if (sourcePosition >= targetRestIndex)
                            {
                                targetPosition = targetArity - 1 - Math.Min(sourcePositionFromEnd, targetEndCount);
                            }
                            else
                            {
                                if (sourcePosition >= targetArity)
                                {
                                    failure = new RelationFailure(
                                        Mismatch(source, target).Message,
                                        [$"  Source may have more elements than target allows at position {sourcePosition}."]);
                                    return false;
                                }

                                targetPosition = sourcePosition;
                            }

                            if (!targetTupleInfo.Optional[targetPosition] && sourceTupleInfo.Optional[sourcePosition])
                            {
                                failure = new RelationFailure(
                                    Mismatch(source, target).Message,
                                    [$"  Source provides no match for required element at position {targetPosition} in target."]);
                                return false;
                            }

                            var sourceIsRest = sourcePosition == sourceTupleInfo.RestArrayIndex;
                            var sourceElement = sourceIsRest &&
                                sourceTupleInfo.Elements[sourcePosition] is ArrayType sourceRestArray
                                    ? sourceRestArray.ElementType
                                    : sourceTupleInfo.Elements[sourcePosition];
                            var targetIsRest = targetPosition == targetRestIndex;
                            var targetElement = targetIsRest
                                ? targetRestArray.ElementType
                                : targetTupleInfo.Elements[targetPosition];
                            if (!IsAssignableTo(sourceElement, targetElement, active, out var elementFailure))
                            {
                                failure = elementFailure is null
                                    ? Mismatch(source, target)
                                    : new RelationFailure(
                                        Mismatch(source, target).Message,
                                        new[] { "  " + elementFailure.Message }
                                            .Concat(elementFailure.Chain.Select(static line => "  " + line))
                                            .ToArray());
                                return false;
                            }
                        }

                        return true;
                    }

                    var requiredTargetCount = 0;
                    for (var requiredIndex = 0; requiredIndex < targetTupleInfo.Elements.Count; requiredIndex++)
                    {
                        if (!targetTupleInfo.Optional[requiredIndex])
                        {
                            requiredTargetCount++;
                        }
                    }

                    if (sourceTupleInfo.Elements.Count < requiredTargetCount)
                    {
                        failure = new RelationFailure(
                            Mismatch(source, target).Message,
                            [$"  Target requires {targetTupleInfo.Elements.Count} element(s) but source may have fewer."]);
                        return false;
                    }

                    if (sourceTupleInfo.Elements.Count > targetTupleInfo.Elements.Count)
                    {
                        failure = new RelationFailure(
                            Mismatch(source, target).Message,
                            [$"  Source has {sourceTupleInfo.Elements.Count} element(s) but target allows only {targetTupleInfo.Elements.Count}."]);
                        return false;
                    }

                    for (var i = 0; i < sourceTupleInfo.Elements.Count; i++)
                    {
                        if (!targetTupleInfo.Optional[i] && sourceTupleInfo.Optional[i])
                        {
                            failure = new RelationFailure(
                                Mismatch(source, target).Message,
                                [$"  Source provides no match for required element at position {i} in target."]);
                            return false;
                        }

                        if (!IsAssignableTo(sourceTupleInfo.Elements[i], targetTupleInfo.Elements[i], active, out var elementFailure))
                        {
                            if (elementFailure is null)
                            {
                                failure = Mismatch(source, target);
                            }
                            else
                            {
                                RelationFailure nestedFailure;
                                if (sourceTupleInfo.Elements.Count > 1 || targetTupleInfo.Elements.Count > 1)
                                {
                                    var positionMessage = $"Type at position {i} in source is not compatible with type at position {i} in target.";
                                    nestedFailure = new RelationFailure(
                                        positionMessage,
                                        new[] { "  " + elementFailure.Message }
                                            .Concat(elementFailure.Chain.Select(static line => "  " + line))
                                            .ToArray());
                                }
                                else
                                {
                                    nestedFailure = elementFailure;
                                }

                                failure = new RelationFailure(
                                    Mismatch(source, target).Message,
                                    new[] { "  " + nestedFailure.Message }
                                        .Concat(nestedFailure.Chain.Select(static line => "  " + line))
                                        .ToArray());
                            }

                            return false;
                        }
                    }

                    return true;
                }

                if (target is ObjectType targetTupleObject)
                {
                    if (isDirectTargetIntersectionMember &&
                        IsWeakObjectType(targetTupleObject))
                    {
                        return IsArrayOrTupleAssignableToWeakObject(sourceTuple, targetTupleObject, active);
                    }

                    TsType tupleElementType = sourceTuple.ElementTypes.Count == 0
                        ? PrimitiveType.Never
                        : new UnionType(sourceTuple.ElementTypes.Select((element, index) =>
                            sourceTuple.IsRestElement(index)
                                ? ProjectTupleRestCarrierElementType(element)
                                : element));
                    if (IsArrayLikeTargetAssignableTo(sourceTuple, tupleElementType, targetTupleObject, active))
                    {
                        return true;
                    }
                }
            }

            if (source is ObjectType sourceObject && target is ArrayType arrayTarget)
            {
                if (sourceObject.ArrayElementType is { } sourceElement)
                {
                    if (IsAssignableTo(sourceElement, arrayTarget.ElementType, active, out var elementFailure))
                    {
                        return true;
                    }

                    if (sourceObject.IsArrayDerived)
                    {
                        var innerDetail = elementFailure ?? Mismatch(sourceElement, arrayTarget.ElementType);
                        var innerArrayMessage = new ArrayType(sourceElement).DisplayName;
                        var targetArrayMessage = new ArrayType(arrayTarget.ElementType).DisplayName;
                        var derivedArrayFailure = new RelationFailure(
                            $"Type '{innerArrayMessage}' is not assignable to type '{targetArrayMessage}'.",
                            new[] { "  " + innerDetail.Message }.Concat(innerDetail.Chain.Select(static line => "  " + line)).ToArray());
                        var concatFailure = derivedArrayFailure.Nest("The types returned by 'concat(...)' are incompatible between these types.");
                        failure = concatFailure.Nest(Mismatch(source, target).Message);
                        return false;
                    }

                    var detail = elementFailure ?? Mismatch(sourceElement, arrayTarget.ElementType);
                    var innerArray = new RelationFailure(
                        $"Type '{new ArrayType(sourceElement).DisplayName}' is not assignable to type '{new ArrayType(arrayTarget.ElementType).DisplayName}'.",
                        new[] { "  " + detail.Message }.Concat(detail.Chain.Select(static line => "  " + line)).ToArray());
                    var concat = innerArray.Nest("The types returned by 'concat(...)' are incompatible between these types.");
                    failure = concat.Nest(Mismatch(source, target).Message);
                    return false;
                }

                if (!arrayTarget.IsReadonly && sourceObject.ConstructSignatures.Count == 0 && sourceObject.CallSignatures.Count == 0)
                {
                    var remainingMembers = arrayTarget.MissingMemberSummaryCount;
                    failure = RelationFailure.Simple(
                        $"Type '{source.DisplayName}' is missing the following properties from type '{arrayTarget.DisplayName}': length, pop, push, concat, and {remainingMembers} more.",
                        2740);
                    return false;
                }

                failure = Mismatch(source, target);
                return false;
            }

            if (source is ObjectType sourceObj && target is ObjectType targetObj)
            {
                if (targetObj.Name == "Function" &&
                    (source.IsObjectLike && (source is FunctionType or ConstructorType ||
                        sourceObj.CallSignatures.Count > 0 || sourceObj.ConstructSignatures.Count > 0)))
                {
                    return true;
                }

                if (IsGlobalObjectType(targetObj) &&
                    (sourceObj.CallSignatures.Count > 0 || sourceObj.ConstructSignatures.Count > 0))
                {
                    return true;
                }

                if (sourceObj.IndexSignatures.Count > 0 && targetObj.IndexSignatures.Count > 0)
                {
                    foreach (var targetSignature in targetObj.IndexSignatures)
                    {
                        var sourceSignature = FindIndexSignature(
                            sourceObj.IndexSignatures,
                            targetSignature.KeyType.DisplayName,
                            allowNumericSourceForString: false);
                        if (sourceSignature is not null &&
                            !IsAssignableTo(
                                BindMemberThis(sourceSignature.ValueType, sourceObj, CanBindReceiverThis(sourceObj)),
                                BindMemberThis(targetSignature.ValueType, targetObj, CanBindReceiverThis(targetObj)),
                                active,
                                out var indexFailure))
                        {
                            var lines = new List<string>
                            {
                                $"  '{targetSignature.KeyType.DisplayName}' index signatures are incompatible.",
                            };
                            if (indexFailure is not null)
                            {
                                lines.Add("    " + indexFailure.Message);
                                lines.AddRange(indexFailure.Chain.Select(static line => "    " + line));
                            }

                            failure = new RelationFailure(
                                Mismatch(source, target).Message,
                                lines,
                                2322);
                            return false;
                        }
                    }
                }

                if (IsObjectAssignableTo(
                        sourceObj,
                        targetObj,
                        active,
                        out failure,
                        propagateTargetIntersectionSignatureState: isDirectTargetIntersectionMember))
                {
                    return true;
                }

                failure = PreferArgumentWiseGenericFailure(sourceObj, targetObj, failure, active);
                return false;
            }

            if (source is FunctionType sourceFunction && target is FunctionType targetFunction)
            {
                using var signatureScope = TargetIntersectionSignatureScope.Enter(isDirectTargetIntersectionMember);
                return IsFunctionAssignableTo(
                    sourceFunction,
                    targetFunction,
                    active,
                    out failure,
                    bivariantParameters: sourceFunction.BivariantParameters || targetFunction.BivariantParameters);
            }

            if (source is ConstructorType sourceConstructor && target is ConstructorType directTargetConstructor)
            {
                using var signatureScope = TargetIntersectionSignatureScope.Enter(isDirectTargetIntersectionMember);
                return IsConstructorAssignableTo(sourceConstructor, directTargetConstructor, active, out failure);
            }

            if (source is FunctionType && target is ConstructorType directConstructTarget)
            {
                // Provenance: internal/checker/relater.go signaturesRelatedTo. A callable-only
                // source has no construct signatures to relate to a direct constructor type.
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Type '{FormatDiagnosticTypeDisplay(source)}' provides no match for the signature '{FormatNoMatchConstructSignature(directConstructTarget)}'."]);
                return false;
            }

            if (source is FunctionType or ConstructorType &&
                target is ObjectType targetIndexOnly &&
                targetIndexOnly.Name != "Function" &&
                !IsGlobalObjectType(targetIndexOnly) &&
                targetIndexOnly.Properties.Count == 0 &&
                targetIndexOnly.CallSignatures.Count == 0 &&
                targetIndexOnly.ConstructSignatures.Count == 0 &&
                targetIndexOnly.IndexSignatures.Count > 0)
            {
                return RelateSignatureToTargetIndexSignatures(source, targetIndexOnly, out failure);
            }

            if (source is ObjectType constructable && target is ConstructorType targetConstructor &&
                constructable.ConstructSignatures.Count > 0)
            {
                var sourceConstructSignatures = BindConstructSignaturesForRelation(
                    constructable.ConstructSignatures,
                    constructable,
                    CanBindReceiverThis(constructable));
                using var signatureScope = TargetIntersectionSignatureScope.Enter(isDirectTargetIntersectionMember);
                return AreConstructSignaturesAssignableTo(
                    sourceConstructSignatures,
                    [targetConstructor],
                    source,
                    targetConstructor,
                    active,
                    out failure);
            }

            if (source is FunctionType &&
                target is ObjectType targetConstructable &&
                targetConstructable.ConstructSignatures.Count > 0 &&
                targetConstructable.Properties.Count == 0 &&
                targetConstructable.IndexSignatures.Count == 0 &&
                targetConstructable.CallSignatures.Count == 0)
            {
                // Provenance: internal/checker/relater.go signaturesRelatedTo. A callable-only
                // source provides no construct signature for a pure constructable object target.
                var targetSignature = targetConstructable.ConstructSignatures[0];
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Type '{FormatDiagnosticTypeDisplay(source)}' provides no match for the signature '{FormatNoMatchConstructSignature(targetSignature)}'."]);
                return false;
            }

            if (source is ConstructorType sourceConstructorType &&
                target is ObjectType targetConstructableObject &&
                targetConstructableObject.ConstructSignatures.Count > 0 &&
                targetConstructableObject.CallSignatures.Count == 0 &&
                targetConstructableObject.Properties.Count == 0 &&
                targetConstructableObject.IndexSignatures.Count == 0)
            {
                using var signatureScope = TargetIntersectionSignatureScope.Enter(isDirectTargetIntersectionMember);
                return AreConstructSignaturesAssignableTo(
                    [sourceConstructorType],
                    targetConstructableObject.ConstructSignatures,
                    source,
                    targetConstructableObject,
                    active,
                    out failure);
            }

            if (source is ConstructorType mixedConstructorSource &&
                target is ObjectType mixedConstructorTarget &&
                mixedConstructorTarget.ConstructSignatures.Count > 0 &&
                (mixedConstructorTarget.CallSignatures.Count > 0 ||
                 mixedConstructorTarget.Properties.Count > 0 ||
                 mixedConstructorTarget.IndexSignatures.Count > 0))
            {
                var sourceView = CreateFunctionLikeRelationView(null, mixedConstructorSource);
                return IsObjectAssignableTo(
                    sourceView,
                    mixedConstructorTarget,
                    active,
                    out failure,
                    enforceLoneConstructSignature: true);
            }

            // A function type is structurally related to object targets through its apparent
            // Function/CallableFunction/NewableFunction members. Route direct function sources
            // through the same property-origin augmentation used for callable object sources.
            if (source is FunctionType directFunctionSource &&
                target is ObjectType directFunctionTarget &&
                directFunctionTarget.Name != "Function" &&
                !IsGlobalObjectType(directFunctionTarget) &&
                directFunctionTarget.Properties.Count > 0)
            {
                var sourceView = CreateFunctionLikeRelationView(directFunctionSource, null);
                return IsObjectAssignableTo(
                    sourceView,
                    directFunctionTarget,
                    active,
                    out failure,
                    enforceLoneConstructSignature: true);
            }

            if (source is ConstructorType directConstructorSource &&
                target is ObjectType directConstructorTarget &&
                directConstructorTarget.Name != "Function" &&
                !IsGlobalObjectType(directConstructorTarget) &&
                directConstructorTarget.Properties.Count > 0)
            {
                var sourceView = CreateFunctionLikeRelationView(null, directConstructorSource);
                return IsObjectAssignableTo(
                    sourceView,
                    directConstructorTarget,
                    active,
                    out failure,
                    enforceLoneConstructSignature: true);
            }

            if (source is FunctionType sourceCallableFunction &&
                target is ObjectType targetCallableObject &&
                (targetCallableObject.CallSignatures.Count > 0 || targetCallableObject.Name == "Function"))
            {
                if (targetCallableObject.Name == "Function")
                {
                    return true;
                }

                if (targetCallableObject.ConstructSignatures.Count > 0)
                {
                    var sourceView = CreateFunctionLikeRelationView(sourceCallableFunction, null);
                    return IsObjectAssignableTo(
                        sourceView,
                        targetCallableObject,
                        active,
                        out failure,
                        enforceLoneConstructSignature: true,
                        propagateTargetIntersectionSignatureState: isDirectTargetIntersectionMember);
                }

                // Provenance: pinned typescript-go internal/checker/relater.go
                // signaturesRelatedTo. Mixed generic/non-generic overload sets require
                // every target signature to match at least one source signature; both sides
                // erase signature generics for that overload matrix. All-generic target sets
                // retain the pre-existing single-match path to avoid regressing existing
                // generic-overload inference (notably Hono's respond interfaces).
                var requireAllTargetSignatures = targetCallableObject.CallSignatures.Count > 1 &&
                    targetCallableObject.CallSignatures.Any(static signature => signature.TypeParameters.Count == 0);
                RelationFailure? allTargetFailure = null;
                var allTargetFailureIndex = -1;
                if (requireAllTargetSignatures)
                {
                    var comparedSource = EraseCallSignatureGenericsCore(sourceCallableFunction);
                    for (var targetIndex = 0; targetIndex < targetCallableObject.CallSignatures.Count; targetIndex++)
                    {
                        var callSignature = targetCallableObject.CallSignatures[targetIndex];
                        var boundSignature = CanBindReceiverThis(targetCallableObject)
                            ? (FunctionType)SubstituteThis(callSignature, targetCallableObject)
                            : callSignature;
                        var comparedTarget = EraseCallSignatureGenericsCore(boundSignature);
                        bool related;
                        RelationFailure? signatureFailure;
                        using (TargetIntersectionSignatureScope.Enter(isDirectTargetIntersectionMember))
                        {
                            related = IsFunctionAssignableTo(comparedSource, comparedTarget, active, out signatureFailure);
                        }
                        if (related)
                        {
                            continue;
                        }

                        var outerFailure = Mismatch(sourceCallableFunction, targetCallableObject);
                        allTargetFailure = signatureFailure is null
                            ? outerFailure
                            : new RelationFailure(outerFailure.Message, signatureFailure.Chain, outerFailure.PreferredCode);
                        allTargetFailureIndex = targetIndex;
                        break;
                    }

                    if (allTargetFailure is null)
                    {
                        if (targetCallableObject.Properties.Count == 0 &&
                            targetCallableObject.ConstructSignatures.Count == 0 &&
                            targetCallableObject.IndexSignatures.Count > 0)
                        {
                            return RelateSignatureToTargetIndexSignatures(sourceCallableFunction, targetCallableObject, out failure);
                        }

                        return true;
                    }
                }

                RelationFailure? callableFailure = null;
                foreach (var callSignature in targetCallableObject.CallSignatures)
                {
                    var boundSignature = CanBindReceiverThis(targetCallableObject)
                        ? (FunctionType)SubstituteThis(callSignature, targetCallableObject)
                        : callSignature;
                    bool related;
                    RelationFailure? signatureFailure;
                    using (TargetIntersectionSignatureScope.Enter(isDirectTargetIntersectionMember))
                    {
                        related = IsFunctionAssignableTo(sourceCallableFunction, boundSignature, active, out signatureFailure);
                    }
                    if (related)
                    {
                        if (allTargetFailure is not null)
                        {
                            failure = allTargetFailure;
                            return false;
                        }

                        if (targetCallableObject.Properties.Count == 0 &&
                            targetCallableObject.ConstructSignatures.Count == 0 &&
                            targetCallableObject.IndexSignatures.Count > 0)
                        {
                            return RelateSignatureToTargetIndexSignatures(sourceCallableFunction, targetCallableObject, out failure);
                        }

                        return true;
                    }

                    callableFailure ??= signatureFailure;
                }

                failure = allTargetFailure is not null && allTargetFailureIndex == 0
                    ? allTargetFailure
                    : callableFailure ?? Mismatch(source, target);
                return false;
            }

            if (source is FunctionType or ConstructorType &&
                (target is PrimitiveType { DisplayName: "object" } ||
                 target is ObjectType { Name: "Function" } ||
                 target is ObjectType functionObjectTarget && IsGlobalObjectType(functionObjectTarget)))
            {
                return true;
            }

            if (source is ObjectType sourceCallable && target is FunctionType && sourceCallable.CallSignatures.Count > 0)
            {
                var targetSignatureType = (FunctionType)target;
                var sourceCallSignatures = BindCallSignaturesForRelation(
                    sourceCallable.CallSignatures,
                    sourceCallable,
                    CanBindReceiverThis(sourceCallable));
                using var signatureScope = TargetIntersectionSignatureScope.Enter(isDirectTargetIntersectionMember);
                return AreCallSignaturesAssignableTo(
                    sourceCallSignatures,
                    [targetSignatureType],
                    source,
                    targetSignatureType,
                    active,
                    out failure);
            }

            // Provenance: pinned internal/checker/relater.go signaturesRelatedTo. A source
            // without matching call/construct signatures reports the target signature it could
            // not match. `object` is represented by its apparent empty object type in the
            // explanation, matching the pinned checker's diagnostic chain.
            if (source is ObjectType sourceNonCallable && target is FunctionType targetCallableSignature &&
                sourceNonCallable.CallSignatures.Count == 0)
            {
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Type '{FormatDiagnosticTypeDisplay(source)}' provides no match for the signature '{FormatNoMatchCallSignature(targetCallableSignature)}'."]);
                return false;
            }

            if (source is ConstructorType constructorSource && target is FunctionType targetCallableForConstructor)
            {
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Type '{FormatDiagnosticTypeDisplay(source)}' provides no match for the signature '{FormatNoMatchCallSignature(targetCallableForConstructor)}'."]);
                return false;
            }

            if (source is ObjectType sourceNonConstructable && target is ConstructorType targetConstructSignature &&
                sourceNonConstructable.ConstructSignatures.Count == 0)
            {
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Type '{FormatDiagnosticTypeDisplay(source)}' provides no match for the signature '{FormatNoMatchConstructSignature(targetConstructSignature)}'."]);
                return false;
            }

            if (target is FunctionType targetCallableForComposite &&
                source is ArrayType or TupleType or MappedType)
            {
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Type '{FormatDiagnosticTypeDisplay(source)}' provides no match for the signature '{FormatNoMatchCallSignature(targetCallableForComposite)}'."]);
                return false;
            }

            if (target is ConstructorType targetConstructForComposite &&
                source is ArrayType or TupleType or MappedType)
            {
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Type '{FormatDiagnosticTypeDisplay(source)}' provides no match for the signature '{FormatNoMatchConstructSignature(targetConstructForComposite)}'."]);
                return false;
            }

            if (source is PrimitiveType { DisplayName: "object" } && target is FunctionType targetCallableForObject)
            {
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Type '{{}}' provides no match for the signature '{FormatNoMatchCallSignature(targetCallableForObject)}'."]);
                return false;
            }

            if (source is PrimitiveType { DisplayName: "object" } && target is ConstructorType targetConstructForObject)
            {
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Type '{{}}' provides no match for the signature '{FormatNoMatchConstructSignature(targetConstructForObject)}'."]);
                return false;
            }

            if (ReferenceEquals(source, target) || source.GetType() == target.GetType() && source.DisplayName == target.DisplayName)
            {
                return true;
            }

            failure = Mismatch(source, target);
            return false;
        }
        finally
        {
            active.Remove(comparison);
        }
    }

    private static bool IsIntersectionAssignableToObject(
        IntersectionType source,
        ObjectType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        var bindTargetThis = CanBindReceiverThis(target);
        var sources = new List<TsType>();
        var pending = new Stack<TsType>(source.Types);
        while (pending.Count > 0)
        {
            var member = Materialize(pending.Pop());
            if (member is IntersectionType nested)
            {
                foreach (var nestedMember in nested.Types)
                {
                    pending.Push(nestedMember);
                }
            }
            else
            {
                sources.Add(member);
            }
        }

        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/relater.go unionOrIntersectionRelatedTo/someTypeRelatedToType.
        // Array/Tuple constituents contribute apparent members such as length and
        // [Symbol.iterator], but are not represented as ObjectType for the combined
        // property pass below. Other constituents remain checked after that pass so
        // explicit and optional property conflicts are still surfaced before acceptance.
        foreach (var member in sources)
        {
            if (member is ArrayType or TupleType &&
                IsAssignableTo(member, target, active, out _))
            {
                return true;
            }
        }

        var rawTargetProperties = target.Properties;
        var targetPropertiesAreProvisional = IsProvisional(rawTargetProperties);
        var targetProperties = targetPropertiesAreProvisional
            ? target.GetProvisionalRelationProperties() ?? rawTargetProperties
            : rawTargetProperties;
        var resolvedTargetProperties = new List<TsProperty>(targetProperties.Count);
        for (var propertyIndex = 0; propertyIndex < targetProperties.Count; propertyIndex++)
        {
            var candidate = targetProperties[propertyIndex];
            if (targetPropertiesAreProvisional &&
                target.GetProperty(candidate.Key) is { } resolvedCandidate)
            {
                candidate = resolvedCandidate;
            }

            resolvedTargetProperties.Add(candidate);
        }

        bool IntersectionProvidesProperty(TsProperty property)
        {
            foreach (var member in sources)
            {
                if (member is ObjectType obj &&
                    (FindPropertyByKey(obj.Properties, property.Key) is not null ||
                     obj.GetProperty(property.Key) is not null))
                {
                    return true;
                }

                // Provenance: pinned typescript-go internal/checker/checker.go
                // getPropertiesOfUnionOrIntersectionType resolves every constituent through
                // getPropertiesOfType -> getReducedApparentType; primitive members therefore
                // supply apparent properties such as string.length during the missing-property
                // pre-scan.
                if (TryGetPrimitiveLikeApparentPropertyTypeForRelation(member, property, out _, out _))
                {
                    return true;
                }

                if (TryGetArrayOrTuplePropertyTypeForRelation(member, property, out _, out _) ||
                    TryGetFunctionLikeSyntheticPropertyTypeForRelation(member, property.Name, out _))
                {
                    return true;
                }
            }

            return false;
        }

        // Provenance: pinned typescript-go relater.go propertiesRelatedTo computes
        // getUnmatchedProperty for the whole target before comparing present property types.
        var missingProperties = new List<TsProperty>(5);
        var missingPropertyCount = 0;
        for (var propertyIndex = 0; propertyIndex < resolvedTargetProperties.Count; propertyIndex++)
        {
            var candidate = resolvedTargetProperties[propertyIndex];
            if (candidate.IsOptional || IntersectionProvidesProperty(candidate))
            {
                continue;
            }

            missingPropertyCount++;
            if (missingProperties.Count < 5)
            {
                missingProperties.Add(candidate);
            }
        }

        if (missingPropertyCount > 0)
        {
            var (sourceDisplay, targetDisplay) = GetTypeNamesForErrorDisplay(source, target);
            if (missingPropertyCount == 1)
            {
                failure = RelationFailure.Simple(
                    $"Property '{FormatPropertyDisplayName(missingProperties[0])}' is missing in type '{sourceDisplay}' but required in type '{targetDisplay}'.",
                    2741);
                return false;
            }

            // Provenance: pinned typescript-go relater.go reportUnmatchedProperty lists
            // every missing property when there are at most five, and truncates to the
            // first four only when more than five are missing.
            var shownCount = missingPropertyCount > 5 ? 4 : missingPropertyCount;
            var names = string.Join(
                ", ",
                missingProperties.Take(shownCount).Select(static property => FormatPropertyDisplayName(property)));
            failure = missingPropertyCount > 5
                ? RelationFailure.Simple(
                    $"Type '{sourceDisplay}' is missing the following properties from type '{targetDisplay}': {names}, and {missingPropertyCount - 4} more.",
                    2740)
                : RelationFailure.Simple(
                    $"Type '{sourceDisplay}' is missing the following properties from type '{targetDisplay}': {names}",
                    2739);
            return false;
        }

        for (var targetPropertyIndex = 0; targetPropertyIndex < resolvedTargetProperties.Count; targetPropertyIndex++)
        {
            var targetProperty = resolvedTargetProperties[targetPropertyIndex];

            var matchingProperties = new List<(ObjectType Owner, TsProperty Property)>();
            foreach (var member in sources)
            {
                if (member is ObjectType obj &&
                    FindPropertyByKey(obj.Properties, targetProperty.Key) is { } property)
                {
                    matchingProperties.Add((obj, property));
                }
            }

            if (matchingProperties.Count == 0)
            {
                foreach (var member in sources)
                {
                    if (member is ObjectType obj &&
                        obj.GetProperty(targetProperty.Key) is { } property)
                    {
                        matchingProperties.Add((obj, property));
                    }
                }
            }

            // Provenance: pinned typescript-go internal/checker/relater.go
            // propertiesRelatedTo resolves getPropertyOfType on the intersection. Arrays and
            // tuples contribute their apparent members (length, tuple elements, array methods)
            // even though this model does not represent them as ObjectType constituents.
            List<TsType>? apparentPropertyTypes = null;
            var apparentPropertyIsOptional = true;
            foreach (var member in sources)
            {
                if (TryGetArrayOrTuplePropertyTypeForRelation(
                        member,
                        targetProperty,
                        out var apparentType,
                        out var apparentIsOptional))
                {
                    (apparentPropertyTypes ??= []).Add(apparentType);
                    apparentPropertyIsOptional &= apparentIsOptional;
                }

                if (TryGetPrimitiveLikeApparentPropertyTypeForRelation(
                        member,
                        targetProperty,
                        out var primitiveApparentType,
                        out var primitiveApparentIsOptional))
                {
                    (apparentPropertyTypes ??= []).Add(primitiveApparentType);
                    apparentPropertyIsOptional &= primitiveApparentIsOptional;
                }
            }

            List<TsType>? syntheticPropertyTypes = null;
            if (matchingProperties.Count == 0 && apparentPropertyTypes is null)
            {
                foreach (var member in sources)
                {
                    if (TryGetFunctionLikeSyntheticPropertyTypeForRelation(member, targetProperty.Name, out var syntheticType))
                    {
                        (syntheticPropertyTypes ??= []).Add(syntheticType);
                    }
                }
            }

            if (matchingProperties.Count == 0 && apparentPropertyTypes is null && syntheticPropertyTypes is null)
            {
                // Required missing properties were reported by the complete pre-scan above.
                continue;
            }

            TsType sourcePropertyType;
            var sourcePropertyIsOptional = false;
            if (matchingProperties.Count > 0 || apparentPropertyTypes is not null)
            {
                var boundSourcePropertyTypes = new List<TsType>(
                    matchingProperties.Count + (apparentPropertyTypes?.Count ?? 0));
                foreach (var item in matchingProperties)
                {
                    boundSourcePropertyTypes.Add(GetRelationPropertyType(
                        item.Owner,
                        item.Property,
                        CanBindReceiverThis(item.Owner)));
                }

                if (apparentPropertyTypes is not null)
                {
                    boundSourcePropertyTypes.AddRange(apparentPropertyTypes);
                }

                sourcePropertyType = boundSourcePropertyTypes.Count == 1
                    ? boundSourcePropertyTypes[0]
                    : new IntersectionType(boundSourcePropertyTypes);
                sourcePropertyIsOptional = matchingProperties.All(static item => item.Property.IsOptional) &&
                    (apparentPropertyTypes is null || apparentPropertyIsOptional);
            }
            else
            {
                sourcePropertyType = syntheticPropertyTypes!.Count == 1
                    ? syntheticPropertyTypes[0]
                    : new IntersectionType(syntheticPropertyTypes!);
            }

            var targetPropertyTypeBound = GetRelationPropertyType(target, targetProperty, bindTargetThis);
            // Provenance: pinned typescript-go internal/checker/relater.go
            // isPropertySymbolTypeRelated / getNonMissingTypeOfSymbol. Non-exact strict
            // relations compare implicit undefined on optional properties; non-strict reads
            // keep the declared type; exact relations compare the non-missing type.
            var targetPropertyType = AddOptionalPropertyUndefinedForRelation(
                targetPropertyTypeBound,
                targetProperty.IsOptional && !ExactOptionalPropertyTypes);
            if (sourcePropertyIsOptional && !ExactOptionalPropertyTypes)
            {
                sourcePropertyType = AddOptionalPropertyUndefinedForRelation(sourcePropertyType, isOptional: true);
            }

            if (!IsAssignableTo(sourcePropertyType, targetPropertyType, active, out var propertyFailure))
            {
                var outer = Mismatch(source, target);
                var lines = new List<string>
                {
                    $"  Types of property '{targetProperty.Name}' are incompatible.",
                };
                if (propertyFailure is not null)
                {
                    lines.Add("    " + propertyFailure.Message);
                    lines.AddRange(propertyFailure.Chain.Select(static line => "    " + line));
                }

                failure = new RelationFailure(outer.Message, lines, outer.PreferredCode);
                return false;
            }

            // Provenance: pinned typescript-go internal/checker/relater.go propertyRelatedTo.
            // The optional-to-required presence check is independent of strictNullChecks:
            // non-strict reads omit implicit undefined, but a required target property still
            // requires a non-optional source property.
            if (sourcePropertyIsOptional && !targetProperty.IsOptional)
            {
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Property '{targetProperty.Name}' is optional in type '{source.DisplayName}' but required in type '{target.DisplayName}'."],
                    2322);
                return false;
            }
        }

        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/relater.go unionOrIntersectionRelatedTo and structuredTypeRelatedTo.
        // A & B is assignable to T when either constituent is assignable to T, but the
        // source-intersection property pass above must surface explicit/optional property
        // conflicts across the combined constituents before the constituent fast path.
        foreach (var member in sources)
        {
            if (CanRelateIntersectionConstituentWithInferredIndexes(member, target) &&
                IsAssignableTo(member, target, active, out _))
            {
                return true;
            }
        }

        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go resolveIntersectionTypeMembers/appendIndexInfo and
        // internal/checker/relater.go indexSignaturesRelatedTo/typeRelatedToIndexInfo.
        // An intersection aggregates index signatures by intersecting values for equal key
        // types; distinct key types remain separate. The aggregate participates in the
        // relation as one source surface, matching the checker's resolved intersection members.
        var targetIndexSignatures = target.GetProvisionalIndexSignatures() ?? target.IndexSignatures;
        var targetHasStringIndex = targetIndexSignatures.Any(static signature =>
            Materialize(signature.KeyType) is PrimitiveType { DisplayName: "string" });
        var aggregateSourceSignatures = GetIntersectionIndexSignatures(sources);
        var allSourcesAllowInferredIndex = sources.Count > 0 && sources.All(static member =>
            member is ObjectType sourceObject && !IsNonInferableIndexSource(sourceObject));
        for (var targetSignatureIndex = 0; targetSignatureIndex < targetIndexSignatures.Count; targetSignatureIndex++)
        {
            var targetSignature = targetIndexSignatures[targetSignatureIndex];
            var duplicateTargetSignature = false;
            for (var previousIndex = 0; previousIndex < targetSignatureIndex; previousIndex++)
            {
                if (Materialize(targetIndexSignatures[previousIndex].KeyType).DisplayName ==
                    Materialize(targetSignature.KeyType).DisplayName)
                {
                    duplicateTargetSignature = true;
                    break;
                }
            }

            if (duplicateTargetSignature)
            {
                continue;
            }

            if (targetHasStringIndex && Materialize(targetSignature.ValueType).IsAny)
            {
                continue;
            }

            var targetIndexType = BindMemberThis(targetSignature.ValueType, target, bindTargetThis);
            var sourceSignature = FindApplicableIndexSignature(
                aggregateSourceSignatures,
                targetSignature.KeyType);
            if (sourceSignature is not null)
            {
                if (!IsAssignableTo(sourceSignature.ValueType, targetIndexType, active, out var indexFailure))
                {
                    var sourceKeyName = Materialize(sourceSignature.KeyType).DisplayName;
                    var targetKeyName = Materialize(targetSignature.KeyType).DisplayName;
                    var lines = new List<string>
                    {
                        sourceKeyName == targetKeyName
                            ? $"  '{targetKeyName}' index signatures are incompatible."
                            : $"  '{sourceKeyName}' and '{targetKeyName}' index signatures are incompatible.",
                    };
                    if (indexFailure is not null)
                    {
                        lines.Add("    " + indexFailure.Message);
                        lines.AddRange(indexFailure.Chain.Select(static line => "    " + line));
                    }

                    failure = new RelationFailure(Mismatch(source, target).Message, lines);
                    return false;
                }

                continue;
            }

            if (!allSourcesAllowInferredIndex)
            {
                failure = MissingIndexSignatureFailure(source, target, targetSignature);
                return false;
            }

            // When no constituent index applies, an inferable intersection is checked through
            // all combined applicable properties, just like membersRelatedToIndexInfo.
            foreach (var sourceObject in sources.OfType<ObjectType>())
            {
                foreach (var sourceProperty in sourceObject.Properties)
                {
                    if (!IsApplicableIndexProperty(sourceProperty, targetSignature.KeyType))
                    {
                        continue;
                    }

                    var sourcePropertyType = GetRelationPropertyType(
                        sourceObject,
                        sourceProperty,
                        CanBindReceiverThis(sourceObject));
                    if (!IsAssignableTo(sourcePropertyType, targetIndexType, active, out var propertyFailure))
                    {
                        var outer = Mismatch(source, target);
                        var lines = new List<string>
                        {
                            $"  Property '{FormatPropertyDisplayName(sourceProperty)}' is incompatible with index signature.",
                        };
                        if (propertyFailure is not null)
                        {
                            lines.Add("    " + propertyFailure.Message);
                            lines.AddRange(propertyFailure.Chain.Select(static line => "    " + line));
                        }

                        failure = new RelationFailure(outer.Message, lines, outer.PreferredCode);
                        return false;
                    }
                }
            }
        }

        return AreIntersectionSignaturesAssignableToObject(source, sources, target, active, out failure);
    }

    private static bool IsApplicableIndexKey(
        TsType sourceKey,
        TsType targetKey,
        HashSet<ComparisonPair> active)
    {
        var sourceName = Materialize(sourceKey).DisplayName;
        var targetName = Materialize(targetKey).DisplayName;
        if (targetName == "string")
        {
            return sourceName is "string" or "number";
        }

        if (targetName == "number")
        {
            return sourceName == "number";
        }

        return IsAssignableTo(sourceKey, targetKey, active, out _);
    }

    private static bool IsNonInferableIndexSource(ObjectType source) =>
        source.GenericSymbol is InterfaceSymbol or ClassSymbol ||
        source.CallSignatures.Count > 0 ||
        source.ConstructSignatures.Count > 0;

    // Provenance: pinned typescript-go internal/checker/relater.go
    // unionOrIntersectionRelatedTo evaluates constituents with IntersectionStateSource, and
    // typeRelatedToIndexInfo disables inferred index signatures in that state. Explicit or
    // applicable declared source index signatures remain valid.
    private static bool CanRelateIntersectionConstituentWithInferredIndexes(
        TsType member,
        ObjectType target)
    {
        if (member is not ObjectType sourceObject || target.IndexSignatures.Count == 0)
        {
            return true;
        }

        var targetHasStringIndex = target.IndexSignatures.Any(static signature =>
            Materialize(signature.KeyType) is PrimitiveType { DisplayName: "string" });
        foreach (var targetSignature in target.IndexSignatures)
        {
            if (targetHasStringIndex && Materialize(targetSignature.ValueType).IsAny)
            {
                continue;
            }

            var sourceSignatures = sourceObject.GetProvisionalIndexSignatures();
            if (sourceSignatures is null)
            {
                return true;
            }

            if (FindApplicableIndexSignature(sourceSignatures, targetSignature.KeyType) is null)
            {
                return false;
            }
        }

        return true;
    }

    private static RelationFailure MissingIndexSignatureFailure(
        TsType source,
        ObjectType target,
        IndexSignatureType targetSignature)
    {
        var targetKeyName = Materialize(targetSignature.KeyType).DisplayName;
        return new RelationFailure(
            Mismatch(source, target).Message,
            [$"  Index signature for type '{targetKeyName}' is missing in type '{source.DisplayName}'."]);
    }

    private static IReadOnlyList<IndexSignatureType> GetIntersectionIndexSignatures(IReadOnlyList<TsType> sources)
    {
        List<IndexSignatureType>? combined = null;
        for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
        {
            var source = sources[sourceIndex];
            if (source is ArrayType or TupleType)
            {
                if (TryGetArrayOrTupleIndexSignature(source, out var arrayOrTupleSignature))
                {
                    combined ??= new List<IndexSignatureType>(1);
                    AddIntersectionIndexSignature(combined, arrayOrTupleSignature);
                }

                continue;
            }

            if (source is not ObjectType sourceObject)
            {
                continue;
            }

            var indexSignatures = sourceObject.GetProvisionalIndexSignatures() ??
                Array.Empty<IndexSignatureType>();
            for (var signatureIndex = 0; signatureIndex < indexSignatures.Count; signatureIndex++)
            {
                var signature = indexSignatures[signatureIndex];
                var boundSignature = signature with
                {
                    ValueType = BindMemberThis(
                        signature.ValueType,
                        sourceObject,
                        CanBindReceiverThis(sourceObject)),
                };
                combined ??= new List<IndexSignatureType>(indexSignatures.Count);
                AddIntersectionIndexSignature(combined, boundSignature);
            }
        }

        return combined is null ? Array.Empty<IndexSignatureType>() : combined;
    }

    private static bool TryGetArrayOrTupleIndexSignature(
        TsType source,
        out IndexSignatureType signature)
    {
        switch (source)
        {
            case ArrayType array:
                signature = new IndexSignatureType(
                    PrimitiveType.Number,
                    array.ElementType,
                    array.IsReadonly,
                    "n");
                return true;
            case TupleType tuple:
                signature = new IndexSignatureType(
                    PrimitiveType.Number,
                    GetArrayOrTupleElementType(tuple),
                    tuple.IsReadonly,
                    "n");
                return true;
            default:
                signature = null!;
                return false;
        }
    }

    private static void AddIntersectionIndexSignature(
        List<IndexSignatureType> combined,
        IndexSignatureType signature)
    {
        var existingIndex = -1;
        for (var candidate = 0; candidate < combined.Count; candidate++)
        {
            if (AreIdentical(combined[candidate].KeyType, signature.KeyType))
            {
                existingIndex = candidate;
                break;
            }
        }

        if (existingIndex < 0)
        {
            combined.Add(signature);
            return;
        }

        var existing = combined[existingIndex];
        combined[existingIndex] = existing with
        {
            ValueType = IntersectionType.CreateNormalized([existing.ValueType, signature.ValueType]),
            IsReadonly = existing.IsReadonly && signature.IsReadonly,
        };
    }

    // Provenance: pinned typescript-go internal/checker/relater.go
    // membersRelatedToIndexInfo applies getLiteralTypeFromProperty(...) through
    // isApplicableIndexType, so template-literal and symbol index signatures use the same
    // key-type relation as string and number indexes.
    private static bool IsApplicableIndexProperty(TsProperty property, TsType targetKey) =>
        IsApplicableIndexType(TypeOperations.GetPropertyKeyType(property), targetKey);

    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    // internal/checker/checker.go findApplicableIndexInfo / isApplicableIndexType.
    internal static IndexSignatureType? FindApplicableIndexSignature(
        IReadOnlyList<IndexSignatureType> indexSignatures,
        TsType keyType)
    {
        var materializedKeyType = Materialize(keyType);
        if (materializedKeyType is UnionType union)
        {
            return FindApplicableIndexSignatureForUnionKey(indexSignatures, union);
        }

        IndexSignatureType? stringIndexSignature = null;
        IndexSignatureType? singleApplicable = null;
        List<IndexSignatureType>? applicable = null;
        for (var i = 0; i < indexSignatures.Count; i++)
        {
            var signature = indexSignatures[i];
            var signatureKeyType = Materialize(signature.KeyType);
            if (signatureKeyType is PrimitiveType { DisplayName: "string" })
            {
                stringIndexSignature = signature;
                continue;
            }

            if (!IsApplicableIndexType(materializedKeyType, signatureKeyType))
            {
                continue;
            }

            if (singleApplicable is null)
            {
                singleApplicable = signature;
            }
            else
            {
                applicable ??= [singleApplicable];
                applicable.Add(signature);
            }
        }

        if (singleApplicable is null)
        {
            return stringIndexSignature is not null &&
                IsApplicableIndexType(materializedKeyType, PrimitiveType.String)
                    ? stringIndexSignature
                    : null;
        }

        if (applicable is null)
        {
            return singleApplicable;
        }

        var valueTypes = new TsType[applicable.Count];
        var isReadonly = true;
        for (var i = 0; i < applicable.Count; i++)
        {
            valueTypes[i] = applicable[i].ValueType;
            isReadonly &= applicable[i].IsReadonly;
        }

        return new IndexSignatureType(
            PrimitiveType.Unknown,
            IntersectionType.CreateNormalized(valueTypes),
            isReadonly);
    }

    private static IndexSignatureType? FindApplicableIndexSignatureForUnionKey(
        IReadOnlyList<IndexSignatureType> indexSignatures,
        UnionType union)
    {
        if (union.Types.Count == 0)
        {
            return null;
        }

        List<IndexSignatureType>? selected = null;
        foreach (var member in union.Types)
        {
            var memberSelection = FindApplicableIndexSignature(indexSignatures, member);
            if (memberSelection is null)
            {
                return null;
            }

            selected ??= new List<IndexSignatureType>(union.Types.Count);
            selected.Add(memberSelection);
        }

        if (selected is null || selected.Count == 0)
        {
            return null;
        }

        if (selected.Count == 1)
        {
            return selected[0];
        }

        var first = selected[0];
        var allSameValue = true;
        var isReadonly = first.IsReadonly;
        for (var i = 1; i < selected.Count; i++)
        {
            allSameValue &= ReferenceEquals(first.ValueType, selected[i].ValueType);
            isReadonly |= selected[i].IsReadonly;
        }

        TsType valueType;
        if (allSameValue)
        {
            valueType = first.ValueType;
        }
        else
        {
            var valueTypes = new TsType[selected.Count];
            for (var i = 0; i < selected.Count; i++)
            {
                valueTypes[i] = selected[i].ValueType;
            }

            valueType = UnionType.CreateFromResolvedTypes(valueTypes);
        }

        return new IndexSignatureType(PrimitiveType.Unknown, valueType, isReadonly, first.ParameterName);
    }

    internal static bool IsApplicableIndexType(TsType rawKeyType, TsType rawIndexKeyType)
    {
        var keyType = Materialize(rawKeyType);
        if (keyType is UnionType union)
        {
            return union.Types.Count > 0 &&
                union.Types.All(member => IsApplicableIndexType(member, rawIndexKeyType));
        }

        if (keyType.IsAny || keyType.IsNever)
        {
            return true;
        }

        var indexKeyType = Materialize(rawIndexKeyType);
        if (keyType is TypeParameterType &&
            indexKeyType is not PrimitiveType { DisplayName: "string" })
        {
            // Open generic keys do not select number/symbol/template index signatures
            // eagerly; the string index remains the fallback in the checker.
            return false;
        }

        switch (indexKeyType)
        {
            case PrimitiveType { DisplayName: "string" }:
                if (keyType is PrimitiveType { DisplayName: "string" or "number" } or
                    LiteralType { BaseType.DisplayName: "string" or "number" } or
                    EnumType { IsNumeric: true } or
                    TemplateLiteralType)
                {
                    return true;
                }

                return IsAssignableTo(keyType, PrimitiveType.String) ||
                    IsAssignableTo(keyType, PrimitiveType.Number);
            case PrimitiveType { DisplayName: "number" }:
                if (keyType is PrimitiveType { DisplayName: "number" } or
                    LiteralType { BaseType.DisplayName: "number" } or
                    EnumType { IsNumeric: true })
                {
                    return true;
                }

                if (keyType is LiteralType { BaseType.DisplayName: "string" } stringLiteral &&
                    TypeOperations.TryGetLiteralKey(stringLiteral, out var literalName) &&
                    IsCanonicalNumericLiteralName(literalName))
                {
                    return true;
                }

                if (keyType is TemplateLiteralType templateLiteral &&
                    IsNumericStringTemplateLiteral(templateLiteral))
                {
                    return true;
                }

                return IsAssignableTo(keyType, PrimitiveType.Number);
            case PrimitiveType { DisplayName: "symbol" }:
                if (keyType is PrimitiveType { DisplayName: "symbol" } or
                    LiteralType { BaseType.DisplayName: "symbol" })
                {
                    return true;
                }

                return IsAssignableTo(keyType, PrimitiveType.Symbol);
            default:
                return IsAssignableTo(keyType, indexKeyType);
        }
    }

    private static bool IsNumericStringTemplateLiteral(TemplateLiteralType templateLiteral) =>
        templateLiteral.Texts.Count == 2 &&
        templateLiteral.Types.Count == 1 &&
        templateLiteral.Texts[0].Length == 0 &&
        templateLiteral.Texts[1].Length == 0 &&
        Materialize(templateLiteral.Types[0]) is PrimitiveType { DisplayName: "number" };

    internal static bool IsCanonicalNumericLiteralName(string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        if (name is "Infinity" or "-Infinity" or "NaN")
        {
            return true;
        }

        return double.TryParse(
                name,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var number) &&
            !double.IsNaN(number) &&
            !double.IsInfinity(number) &&
            string.Equals(name, TemplateLiteralFormatting.FormatJsNumber(number), StringComparison.Ordinal);
    }

    internal static TsType Materialize(TsType type)
    {
        if (type is not DeferredType && type is not NoInferType)
        {
            return type;
        }

        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var topLevel = t_materializeDepth == 0;
        if (topLevel)
        {
            t_materializeSteps = 0;
        }

        if (t_materializeDepth > 16 || ++t_materializeSteps > 512)
        {
            return type;
        }

        t_materializeDepth++;
        try
        {
            var activeDeferred = t_activeDeferredMaterializations ??=
                new HashSet<TsType>(TypeIdentityComparer.Instance);
            for (var i = 0; i < 32 && type is DeferredType or NoInferType; i++)
            {
                TsType next;
                if (type is NoInferType noInfer)
                {
                    next = noInfer.Inner;
                }
                else
                {
                    var deferred = (DeferredType)type;
                    if (!activeDeferred.Add(deferred))
                    {
                        // A nested MaterializeFresh resets the depth/step budget. Track the
                        // exact deferred instance across those resets so a re-entrant
                        // materialization cannot recurse without progress. Keep the deferred
                        // type unresolved for this edge and let the outer evaluation settle.
                        break;
                    }

                    try
                    {
                        next = deferred.Materialize();
                    }
                    finally
                    {
                        activeDeferred.Remove(deferred);
                    }
                }

                if (ReferenceEquals(next, type))
                {
                    break;
                }

                if (type.InstantiationIdentity is { } instantiationIdentity &&
                    next.InstantiationIdentity is null &&
                    CanTransferInstantiationIdentity(next))
                {
                    next.InstantiationIdentity = instantiationIdentity;
                }

                type = next;
            }

            return type;
        }
        finally
        {
            t_materializeDepth--;
            if (t_materializeDepth == 0)
            {
                t_materializeSteps = 0;
            }
        }
    }

    /// <summary>
    /// Materializes a deferred type with a fresh recursion/step budget. Nested evaluators
    /// (conditional branch resolution, indexed-access over intersections) can legitimately run
    /// hundreds of intermediate materializations inside one outer request; without a fresh
    /// budget the safety limit would return an unresolved deferred type instead of evaluating it.
    /// </summary>
    internal static TsType MaterializeFresh(TsType type)
    {
        var depth = t_materializeDepth;
        var steps = t_materializeSteps;
        t_materializeDepth = 0;
        t_materializeSteps = 0;
        try
        {
            return Materialize(type);
        }
        finally
        {
            t_materializeDepth = depth;
            t_materializeSteps = steps;
        }
    }

    [ThreadStatic]
    private static int t_materializeDepth;

    [ThreadStatic]
    private static int t_materializeSteps;

    [ThreadStatic]
    private static HashSet<TsType>? t_activeDeferredMaterializations;

    [ThreadStatic]
    private static HashSet<ObjectType>? t_qualifiedDisplayingObjects;

    [ThreadStatic]
    private static HashSet<TsType>? t_qualifiedDisplayingTypes;

    internal static string FormatTypeForDiagnostic(TsType type) => FormatDiagnosticTypeDisplay(type);

    private static TsType UnwrapMappedIntersectionObject(TsType type) =>
        type is ObjectType { MappedIntersectionSource: { } sourceIntersection }
            ? sourceIntersection
            : type;

    private static bool IsMappedIntersectionObject(TsType rawObject)
    {
        var obj = UnwrapMappedIntersectionObject(Materialize(rawObject));
        return obj is IntersectionType intersection &&
            intersection.Types.Any(member => Materialize(member) is MappedType);
    }

    private static string FormatDiagnosticTypeDisplay(TsType type) =>
        type is ConstructorType { Name: null or "anonymous" } anonymousConstructor
            ? FormatConstructorSignatureDisplay(anonymousConstructor)
            : type.DisplayName;

    // Provenance: pinned typescript-go internal/checker/relater.go getTypeNamesForErrorDisplay.
    // A pair of distinct types with the same short display is re-rendered with fully qualified
    // class names. This avoids mutating shared ObjectType display caches while preserving the
    // oracle's collision-only qualification.
    private static (string Source, string Target) GetTypeNamesForErrorDisplay(TsType source, TsType target)
    {
        var sourceDisplay = FormatMismatchSourceDisplay(source, target);
        var targetDisplay = FormatDiagnosticTypeDisplay(target);
        if (!string.Equals(sourceDisplay, targetDisplay, StringComparison.Ordinal))
        {
            return (sourceDisplay, targetDisplay);
        }

        return (
            FormatFullyQualifiedDiagnosticTypeDisplay(source),
            FormatFullyQualifiedDiagnosticTypeDisplay(target));
    }

    private static string FormatFullyQualifiedDiagnosticTypeDisplay(TsType type)
    {
        var active = t_qualifiedDisplayingTypes ??= new HashSet<TsType>(TypeIdentityComparer.Instance);
        if (!active.Add(type))
        {
            return "{ ... }";
        }

        try
        {
            return FormatFullyQualifiedDiagnosticTypeDisplayCore(type);
        }
        finally
        {
            active.Remove(type);
        }
    }

    private static string FormatFullyQualifiedDiagnosticTypeDisplayCore(TsType type)
    {
        if (type.AliasNamespacePath is { Count: > 0 } ||
            type.AliasExternalModuleSpecifier is not null)
        {
            return QualifyDiagnosticDisplay(
                type,
                type.AliasNamespacePath,
                type.AliasExternalModuleSpecifier,
                type.AliasTypeArguments);
        }

        var materialized = Materialize(type);
        switch (materialized)
        {
            case { AliasNamespacePath: { Count: > 0 } aliasNamespacePath }:
                return QualifyDiagnosticDisplay(
                    type,
                    aliasNamespacePath,
                    materialized.AliasExternalModuleSpecifier,
                    materialized.AliasTypeArguments);

            case { AliasExternalModuleSpecifier: { } aliasExternalModuleSpecifier }:
                return QualifyDiagnosticDisplay(
                    type,
                    null,
                    aliasExternalModuleSpecifier,
                    materialized.AliasTypeArguments);

            case ObjectType { GenericSymbol: ClassSymbol classSymbol } classObject
                when classSymbol.NamespacePath.Count > 0 ||
                     classSymbol.ExternalModuleSpecifier is not null ||
                     classObject.GenericArguments is { Count: > 0 }:
                return QualifyDiagnosticDisplay(
                    type,
                    classSymbol.NamespacePath,
                    classSymbol.ExternalModuleSpecifier,
                    classObject.GenericArguments);

            case ObjectType { GenericSymbol: InterfaceSymbol interfaceSymbol } interfaceObject
                when interfaceSymbol.NamespacePath.Count > 0 ||
                     interfaceSymbol.ExternalModuleSpecifier is not null ||
                     interfaceObject.GenericArguments is { Count: > 0 }:
                return QualifyDiagnosticDisplay(
                    type,
                    interfaceSymbol.NamespacePath,
                    interfaceSymbol.ExternalModuleSpecifier,
                    interfaceObject.GenericArguments);

            case EnumType enumType
                when enumType.NamespacePath.Count > 0 || enumType.ExternalModuleSpecifier is not null:
                return QualifyDiagnosticDisplay(type, enumType.NamespacePath, enumType.ExternalModuleSpecifier);

            case ArrayType arrayType:
                var elementDisplay = FormatFullyQualifiedDiagnosticTypeDisplay(arrayType.ElementType);
                var elementMaterialized = Materialize(arrayType.ElementType);
                if (elementMaterialized is UnionType { AliasDisplayName: null } unionElement && unionElement.Types.Count > 1 ||
                    elementMaterialized is IntersectionType { AliasDisplayName: null } intersectionElement && intersectionElement.Types.Count > 1 ||
                    elementMaterialized is FunctionType { AliasDisplayName: null } or ConstructorType)
                {
                    elementDisplay = $"({elementDisplay})";
                }

                return arrayType.IsReadonly
                    ? $"readonly {elementDisplay}[]"
                    : $"{elementDisplay}[]";

            case TupleType { AliasDisplayName: null } tuple:
                return FormatFullyQualifiedTupleDisplay(tuple);

            case FunctionType { AliasDisplayName: null } function:
                return function.FormatSignatureWith(FormatFullyQualifiedDiagnosticTypeDisplay, " => ");

            case ConstructorType { Name: null or "anonymous" } constructor:
                return FormatFullyQualifiedConstructorDisplay(constructor);

            case ObjectType { AliasDisplayName: null, Name: null } anonymousObject:
                return FormatFullyQualifiedAnonymousObject(anonymousObject);

            case UnionType { AliasDisplayName: null } union:
                return string.Join(" | ", union.Types.Select(static member => member switch
                {
                    FunctionType { AliasDisplayName: null } or ConstructorType or IntersectionType { AliasDisplayName: null } =>
                        "(" + FormatFullyQualifiedDiagnosticTypeDisplay(member) + ")",
                    _ => FormatFullyQualifiedDiagnosticTypeDisplay(member),
                }));

            case IntersectionType { AliasDisplayName: null } intersection:
                return string.Join(" & ", intersection.Types.Select(FormatFullyQualifiedDiagnosticTypeDisplay));

            default:
                return FormatDiagnosticTypeDisplay(type);
        }
    }

    private static string FormatFullyQualifiedTupleDisplay(TupleType tuple)
    {
        var elements = tuple.ElementTypes.Select((element, index) =>
            (tuple.IsRestElement(index) ? "..." : string.Empty) +
            FormatFullyQualifiedDiagnosticTypeDisplay(element));
        return $"{(tuple.IsReadonly ? "readonly " : string.Empty)}[{string.Join(", ", elements)}]";
    }

    private static string FormatFullyQualifiedConstructorDisplay(ConstructorType signature)
    {
        var typeParameters = signature.TypeParameters.Count == 0
            ? string.Empty
            : $"<{string.Join(", ", signature.TypeParameters.Select(parameter => parameter.ActualConstraint is null ? parameter.Name : $"{parameter.Name} extends {FormatFullyQualifiedDiagnosticTypeDisplay(parameter.ActualConstraint)}"))}>";
        var parameters = string.Join(", ", signature.Parameters.Select(parameter =>
            $"{(parameter.IsRest ? "..." : string.Empty)}{parameter.Name}{(parameter.IsOptional ? "?" : string.Empty)}: {FormatFullyQualifiedDiagnosticTypeDisplay(parameter.Type)}"));
        var name = signature.Name is { Length: > 0 } constructorName && constructorName != "anonymous"
            ? constructorName + typeParameters
            : typeParameters;
        var abstractPrefix = signature.IsAbstract ? "abstract " : string.Empty;
        return $"{abstractPrefix}new {name}({parameters}) => {FormatFullyQualifiedDiagnosticTypeDisplay(signature.InstanceType)}";
    }

    private static string FormatFullyQualifiedAnonymousObject(ObjectType obj)
    {
        var active = t_qualifiedDisplayingObjects ??= new HashSet<ObjectType>(TypeIdentityComparer.Instance);
        if (!active.Add(obj))
        {
            return "{ ... }";
        }

        try
        {
            var properties = obj.Properties;
            if (properties.Count == 0)
            {
                var signatures = obj.IndexSignatures;
                if (signatures.Count > 0)
                {
                    return $"{{ {string.Join("; ", signatures.Select(FormatFullyQualifiedIndexSignature))}; }}";
                }

                if (obj.IndexValueType is not null)
                {
                    return $"{{ [x: string]: {FormatFullyQualifiedDiagnosticTypeDisplay(obj.IndexValueType)}; }}";
                }

                if (obj.CallSignatures.Count == 1 && obj.ConstructSignatures.Count == 0)
                {
                    return FormatFullyQualifiedDiagnosticTypeDisplay(obj.CallSignatures[0]);
                }

                if (obj.ConstructSignatures.Count == 1 && obj.CallSignatures.Count == 0)
                {
                    return FormatFullyQualifiedConstructorDisplay(obj.ConstructSignatures[0]);
                }

                return "{}";
            }

            return $"{{ {string.Join("; ", properties.Select(FormatFullyQualifiedProperty))}; }}";
        }
        finally
        {
            active.Remove(obj);
        }
    }

    private static string FormatFullyQualifiedIndexSignature(IndexSignatureType signature)
    {
        var parameterName = string.IsNullOrEmpty(signature.ParameterName) ? "x" : signature.ParameterName;
        return $"{(signature.IsReadonly ? "readonly " : string.Empty)}[{parameterName}: {FormatFullyQualifiedDiagnosticTypeDisplay(signature.KeyType)}]: {FormatFullyQualifiedDiagnosticTypeDisplay(signature.ValueType)}";
    }

    private static string FormatFullyQualifiedProperty(TsProperty property)
    {
        var typeName = FormatFullyQualifiedDiagnosticTypeDisplay(property.Type);
        var readonlyPrefix = property.IsReadonly ? "readonly " : string.Empty;
        var propertyName = FormatPropertyDisplayName(property);
        if ((property.IsMethod || property.Declaration is MethodSignatureSyntax or MethodDeclarationSyntax) &&
            Materialize(property.Type) is FunctionType method)
        {
            var methodDisplay = method.FormatSignatureWith(FormatFullyQualifiedDiagnosticTypeDisplay, ": ");
            return $"{readonlyPrefix}{propertyName}{(property.IsOptional ? "?" : string.Empty)}{methodDisplay}";
        }

        if (!property.IsOptional)
        {
            return $"{readonlyPrefix}{propertyName}: {typeName}";
        }

        if (StrictNullChecks &&
            !ExactOptionalPropertyTypes &&
            !ContainsUndefinedForQualifiedDisplay(property.Type, new HashSet<TsType>(ReferenceEqualityComparer.Instance)))
        {
            typeName += " | undefined";
        }

        return $"{readonlyPrefix}{propertyName}?: {typeName}";
    }

    private static bool ContainsUndefinedForQualifiedDisplay(TsType rawType, HashSet<TsType> active)
    {
        var type = Materialize(rawType);
        if (type is PrimitiveType { DisplayName: "undefined" or "any" or "unknown" })
        {
            return true;
        }

        if (!active.Add(type))
        {
            return false;
        }

        try
        {
            return type is UnionType union && union.Types.Any(member => ContainsUndefinedForQualifiedDisplay(member, active));
        }
        finally
        {
            active.Remove(type);
        }
    }

    private static string QualifyDiagnosticDisplay(
        TsType type,
        IReadOnlyList<string>? namespacePath,
        string? externalModuleSpecifier = null,
        IReadOnlyList<TsType>? typeArguments = null)
    {
        var display = FormatDiagnosticTypeDisplay(type);
        if (typeArguments is { Count: > 0 })
        {
            var openAngle = display.IndexOf('<');
            if (openAngle >= 0 && display.EndsWith(">", StringComparison.Ordinal))
            {
                var formattedArguments = string.Join(", ", typeArguments.Select(FormatFullyQualifiedDiagnosticTypeDisplay));
                display = $"{display[..openAngle]}<{formattedArguments}>";
            }
        }

        if (namespacePath is { Count: > 0 })
        {
            var prefix = string.Join('.', namespacePath) + ".";
            if (!display.StartsWith(prefix, StringComparison.Ordinal))
            {
                display = prefix + display;
            }
        }

        if (!string.IsNullOrEmpty(externalModuleSpecifier) &&
            !string.Equals(
                externalModuleSpecifier,
                SemanticDiagnosticContext.Current?.ExternalModuleSpecifier,
                StringComparison.Ordinal) &&
            !display.StartsWith("import(\"", StringComparison.Ordinal))
        {
            display = $"import(\"{externalModuleSpecifier}\").{display}";
        }

        return display;
    }

    private static RelationFailure Mismatch(TsType source, TsType target)
    {
        var description = GetMismatchDescription(source, target);
        return RelationFailure.Simple(description.Message, description.PreferredCode ?? 2322);
    }

    private static (string SourceDisplay, string TargetDisplay, string Message, int? PreferredCode) GetMismatchDescription(
        TsType source,
        TsType target)
    {
        var (sourceDisplay, targetDisplay) = GetTypeNamesForErrorDisplay(source, target);
        // Provenance: pinned typescript-go internal/checker/relater.go reportRelationError.
        // Equal error-display names (after namespace qualification) select TS2719 while the
        // surrounding relation logic keeps its structural explanation chain.
        if (sourceDisplay == targetDisplay)
        {
            return (
                sourceDisplay,
                targetDisplay,
                $"Type '{sourceDisplay}' is not assignable to type '{targetDisplay}'. " +
                "Two different types with this name exist, but they are unrelated.",
                2719);
        }

        return (
            sourceDisplay,
            targetDisplay,
            $"Type '{sourceDisplay}' is not assignable to type '{targetDisplay}'.",
            null);
    }

    // Provenance: pinned typescript-go internal/checker/relater.go indexSignaturesRelatedTo /
    // typeRelatedToIndexInfo. Callable and constructable signatures have no applicable index
    // signature of their own, so a target index signature is missing unless the target also has
    // a string index signature and the current target value type is `any`.
    private static bool RelateSignatureToTargetIndexSignatures(
        TsType source,
        ObjectType target,
        out RelationFailure? failure)
    {
        failure = null;
        var targetIndexSignatures = target.IndexSignatures;
        var targetHasStringIndex = false;
        for (var i = 0; i < targetIndexSignatures.Count; i++)
        {
            if (targetIndexSignatures[i].KeyType.DisplayName == "string")
            {
                targetHasStringIndex = true;
                break;
            }
        }

        for (var i = 0; i < targetIndexSignatures.Count; i++)
        {
            var targetSignature = targetIndexSignatures[i];
            if (targetHasStringIndex && Materialize(targetSignature.ValueType).IsAny)
            {
                continue;
            }

            var mismatch = Mismatch(source, target);
            failure = new RelationFailure(
                mismatch.Message,
                [$"  Index signature for type '{targetSignature.KeyType.DisplayName}' is missing in type '{FormatDiagnosticTypeDisplay(source)}'."],
                mismatch.PreferredCode);
            return false;
        }

        return true;
    }

    private static string FormatMismatchSourceDisplay(TsType source, TsType target)
    {
        // Fresh literals widen when the target cannot supply a literal-return context;
        // relation diagnostics mirror that widening for mapped indexed targets and arrows.
        if (source is LiteralType { IsFresh: true } freshLiteral &&
            target is IntersectionAwareIndexedAccess indexedTarget &&
            IsMappedIntersectionObject(indexedTarget.ObjectType))
        {
            return FormatDiagnosticTypeDisplay(freshLiteral.BaseType);
        }

        if (source is LiteralType { IsFresh: true } stringMappingLiteral &&
            target is TypeResolver.StringMappingType)
        {
            // Provenance: pinned typescript-go relater.go typeCouldHaveTopLevelSingletonTypes
            // follows the base constraint of an instantiable StringMapping before deciding
            // whether a fresh literal source should be generalized for error display.
            return FormatDiagnosticTypeDisplay(stringMappingLiteral.BaseType);
        }

        if (source is FunctionType { ReturnType: LiteralType { IsFresh: true } literal } function &&
            target is not FunctionType and not ObjectType { CallSignatures.Count: > 0 })
        {
            return new FunctionType(
                function.Parameters,
                literal.BaseType,
                function.Name,
                typeParameterNames: function.TypeParameterNames,
                typeParameters: function.TypeParameters,
                typePredicate: function.TypePredicate,
                aliasDisplayName: function.AliasDisplayName).DisplayName;
        }

        return FormatDiagnosticTypeDisplay(source);
    }

    private static bool IsBroadPropertyKeyConstraint(TsType? constraint) =>
        constraint is PrimitiveType { IsAny: true } or KeyOfType { Target: PrimitiveType { IsAny: true } } ||
        constraint is UnionType union && union.Types.All(static type =>
            type is PrimitiveType { DisplayName: "string" or "number" or "symbol" });

    private static bool RelateMappedIndexedAccess(
        MappedIndexedAccessType source,
        TsType target,
        out RelationFailure? failure)
    {
        failure = null;
        if (target is PrimitiveType { DisplayName: "any" or "unknown" })
        {
            return true;
        }

        if (target is ObjectType { Properties.Count: 0, IndexSignatures.Count: 0, CallSignatures.Count: 0, ConstructSignatures.Count: 0 })
        {
            return true;
        }

        if (target is PrimitiveType { DisplayName: "string" } || target is TemplateLiteralType)
        {
            if (source.UsesKeyOfFallback && source.TemplateTargetDisplay is not null)
            {
                var outerDisplay = target is TemplateLiteralType
                    ? $"{source.Mapped.DisplayName}[keyof {source.Mapped.DisplayName}]"
                    : null;
                failure = MappedAccessFailure(source, target, source.TemplateTargetDisplay, outerDisplay);
                return false;
            }

            if (target is PrimitiveType { DisplayName: "string" })
            {
                return true;
            }

            failure = Mismatch(source, target);
            return false;
        }

        if (target is TypeParameterType targetParameter)
        {
            failure = new RelationFailure(
                $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.",
                [$"  '{targetParameter.DisplayName}' could be instantiated with an arbitrary type which could be unrelated to '{source.DisplayName}'."]);
            return false;
        }

        if (target is ObjectType or LiteralType)
        {
            failure = MappedAccessFailure(source, target, target.DisplayName);
            return false;
        }

        failure = Mismatch(source, target);
        return false;
    }

    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    // internal/checker/relater.go mappedTypeRelatedTo. Generic mapped types compare their key
    // constraints contravariantly and their templates covariantly after aligning the mapped
    // parameters.
    private static bool RelateGenericMappedTypes(
        MappedType source,
        MappedType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        if (GetCombinedMappedTypeOptionality(source) > GetCombinedMappedTypeOptionality(target))
        {
            failure = Mismatch(source, target);
            return false;
        }

        if (!IsAssignableTo(target.Constraint, source.Constraint, active, out var constraintFailure))
        {
            failure = constraintFailure is null
                ? Mismatch(source, target)
                : NestFailure(Mismatch(source, target), constraintFailure);
            return false;
        }

        // Provenance: pinned typescript-go internal/checker/relater.go
        // mappedTypeRelatedTo. Key remapping expressions must align exactly after
        // substituting the source mapped parameter with the target parameter.
        if (source.NameType is not null || target.NameType is not null)
        {
            if (source.NameType is null || target.NameType is null)
            {
                failure = Mismatch(source, target);
                return false;
            }

            var nameMapper = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance)
            {
                [source.Parameter.Identity] = target.Parameter,
            };
            var alignedSourceName = Substitute(source.NameType, nameMapper);
            var alignedTargetName = Substitute(target.NameType, nameMapper);
            if (!AreIdentical(alignedSourceName, alignedTargetName))
            {
                failure = Mismatch(source, target);
                return false;
            }
        }

        var sourceValue = source.ValueType ?? PrimitiveType.Any;
        var targetValue = target.ValueType ?? PrimitiveType.Any;
        var alignedSourceValue = Substitute(
            sourceValue,
            new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance)
            {
                [source.Parameter.Identity] = target.Parameter,
            });
        if (!IsAssignableTo(alignedSourceValue, targetValue, active, out var valueFailure))
        {
            failure = valueFailure is null
                ? Mismatch(source, target)
                : NestFailure(Mismatch(source, target), valueFailure);
            return false;
        }

        return true;
    }

    // Provenance: pinned typescript-go internal/checker/relater.go structuredTypeRelatedTo
    // generic mapped target case. A concrete source S is related to { [P in Q]: Obj[P] } when
    // Q is applicable to source keys and S is related to Obj; the optionality modifier filters
    // applicability to the keys shared with the source.
    private static bool RelateSourceToGenericMappedTarget(
        TsType source,
        MappedType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        // Provenance: pinned typescript-go internal/checker/relater.go
        // unionOrIntersectionRelatedTo and structuredTypeRelatedTo generic mapped target case.
        if (source is IntersectionType genericSourceIntersection &&
            GetCombinedMappedTypeOptionality(target) > 0 &&
            Materialize(target.Constraint) is KeyOfType { Target: var concreteTargetKeySource } &&
            !MappedKeyConstraintHasFreeTypeParameter(concreteTargetKeySource) &&
            MappedKeyConstraintHasFreeTypeParameter(genericSourceIntersection))
        {
            // When the target key schema is concrete, a generic mapped intersection can be
            // related through its constituents without forcing its symbolic key set to expand.
            foreach (var constituent in genericSourceIntersection.Types)
            {
                if (IsAssignableTo(constituent, target, active, out _))
                {
                    return true;
                }
            }
        }

        var includeOptional = GetCombinedMappedTypeOptionality(target) > 0;
        var sourceKeys = GetKeyOfTypeWithoutIndexSignatures(source);
        if (target.NameType is null &&
            TryGetIndexedAccessParts(target.ValueType, out var templateObject, out var templateIndex) &&
            templateIndex is TypeParameterType indexParameter &&
            ReferenceEquals(indexParameter.Identity, target.Parameter.Identity))
        {
            if ((includeOptional
                    ? KeyTypesOverlap(target.Constraint, sourceKeys, active)
                    : IsAssignableTo(target.Constraint, sourceKeys, active, out _)) &&
                IsAssignableTo(source, ResolveMappedTemplateObject(target, templateObject), active, out _))
            {
                return true;
            }

            if (includeOptional &&
                source is ObjectType { Properties.Count: 0, IndexSignatures.Count: > 0 } indexOnlySource &&
                Materialize(target.Constraint) is KeyOfType { Target: var targetKeySource } &&
                !MappedKeyConstraintHasFreeTypeParameter(targetKeySource) &&
                indexOnlySource.IndexSignatures.All(static signature =>
                    Materialize(signature.ValueType) is PrimitiveType { DisplayName: "never" }))
            {
                // A never-valued index-only source carries no values that could violate an
                // optional mapped target once its key constraint is concrete. Keep this guarded
                // to concrete key constraints; generic key schemas remain deferred.
                return true;
            }
        }
        else if (target.NameType is null &&
                 source is ObjectType sourceObject &&
                 includeOptional &&
                 target.ValueType is { } templateValue &&
                 KeyTypesOverlap(target.Constraint, sourceKeys, active))
        {
            // General generic mapped target case: { [P in Q]?: T }. Every source value whose
            // key can occur in Q must be assignable to the template type. Include applicable
            // index signatures here; an index-only source has no concrete properties to visit.
            var constraint = Materialize(target.Constraint);
            var allValuesMatch = true;
            foreach (var property in sourceObject.Properties)
            {
                var keyType = TypeOperations.StringLiteral(property.Name);
                if (constraint is not (DeferredType or TypeParameterType) &&
                    !IsAssignableTo(keyType, constraint, active, out _))
                {
                    continue;
                }

                var propertyTemplate = Substitute(
                    templateValue,
                    TypeMapper.Simple(target.Parameter, keyType));
                if (!IsAssignableToMappedTemplateValue(property.Type, propertyTemplate, active))
                {
                    allValuesMatch = false;
                    break;
                }
            }

            if (allValuesMatch)
            {
                foreach (var signature in sourceObject.IndexSignatures)
                {
                    if (!IndexSignatureMayApplyToMappedConstraint(signature.KeyType, constraint) ||
                        IsAssignableToMappedTemplateValue(signature.ValueType, templateValue, active))
                    {
                        continue;
                    }

                    allValuesMatch = false;
                    break;
                }
            }

            if (allValuesMatch)
            {
                return true;
            }
        }

        failure = Mismatch(source, target);
        return false;
    }

    /// <summary>
    /// Determines whether a mapped key constraint still depends on an unbound type parameter after
    /// unwrapping mapped/intersection views. Concrete key schemas can use the direct index-only and
    /// intersection shortcuts without forcing symbolic recursive mapped types to expand.
    /// </summary>
    private static bool MappedKeyConstraintHasFreeTypeParameter(TsType rawType)
    {
        var active = new HashSet<TsType>(ReferenceEqualityComparer.Instance);
        var bound = new HashSet<object>(ReferenceEqualityComparer.Instance);
        return Check(rawType, active, bound, depth: 0);

        static bool Check(
            TsType rawType,
            HashSet<TsType> active,
            HashSet<object> boundTypeParameters,
            int depth)
        {
            if (depth > 24)
            {
                return true;
            }

            var type = Materialize(rawType);
            switch (type)
            {
                case TypeParameterType parameter:
                    return !boundTypeParameters.Contains(parameter.Identity);
                case InferTypePlaceholder:
                    return true;
                case PrimitiveType or LiteralType or EnumType or OpaqueType or ErrorType:
                    return false;
            }

            if (!active.Add(type))
            {
                return false;
            }

            try
            {
                switch (type)
                {
                    case NoInferType noInfer:
                        return Check(noInfer.Inner, active, boundTypeParameters, depth + 1);
                    case KeyOfType keyOf:
                        return Check(keyOf.Target, active, boundTypeParameters, depth + 1);
                    case MappedType mapped:
                    {
                        var innerBound = new HashSet<object>(boundTypeParameters, ReferenceEqualityComparer.Instance)
                        {
                            mapped.Parameter.Identity,
                        };
                        if (mapped.RebindableSourceParameter is { } rebindable)
                        {
                            innerBound.Add(rebindable.Identity);
                        }

                        return Check(mapped.Constraint, active, innerBound, depth + 1) ||
                            mapped.NameType is not null &&
                            Check(mapped.NameType, active, innerBound, depth + 1);
                    }
                    case ObjectType { MappedIntersectionSource: { } intersection }:
                        return Check(intersection, active, boundTypeParameters, depth + 1);
                    case ObjectType { SourceMappedType: { } sourceMapped }:
                        return Check(sourceMapped, active, boundTypeParameters, depth + 1);
                    case ObjectType obj:
                        return (obj.GenericArguments is { Count: > 0 } genericArguments &&
                                genericArguments.Any(argument => Check(argument, active, boundTypeParameters, depth + 1))) ||
                            (obj.TypeArguments is { Count: > 0 } typeArguments &&
                             typeArguments.Values.Any(argument => Check(argument, active, boundTypeParameters, depth + 1))) ||
                            obj.IndexSignatures.Any(signature =>
                                Check(signature.KeyType, active, boundTypeParameters, depth + 1));
                    case ConditionalType conditional:
                        return Check(conditional.CheckType, active, boundTypeParameters, depth + 1) ||
                            Check(conditional.ExtendsType, active, boundTypeParameters, depth + 1) ||
                            conditional.ResolvedTrueType is { } trueType &&
                            Check(trueType, active, boundTypeParameters, depth + 1) ||
                            conditional.ResolvedFalseType is { } falseType &&
                            Check(falseType, active, boundTypeParameters, depth + 1) ||
                            conditional.HasLazyTrueType ||
                            conditional.HasLazyFalseType;
                    case UnionType union:
                        return union.Types.Any(member => Check(member, active, boundTypeParameters, depth + 1));
                    case IntersectionType intersection:
                        return intersection.Types.Any(member => Check(member, active, boundTypeParameters, depth + 1));
                    case IndexedAccessType indexed:
                        return Check(indexed.ObjectType, active, boundTypeParameters, depth + 1) ||
                            Check(indexed.IndexType, active, boundTypeParameters, depth + 1);
                    case IntersectionAwareIndexedAccess indexed:
                        return Check(indexed.ObjectType, active, boundTypeParameters, depth + 1) ||
                            Check(indexed.IndexType, active, boundTypeParameters, depth + 1);
                    case DeferredType:
                        return true;
                    default:
                        return false;
                }
            }
            finally
            {
                active.Remove(type);
            }
        }
    }

    private static bool IsGenericMappedTargetOverTypeParameter(MappedType mapped) =>
        Materialize(mapped.Constraint) is KeyOfType { Target: TypeParameterType or DeferredType };

    private static TsType GetKeyOfTypeWithoutIndexSignatures(TsType source)
    {
        var materialized = Materialize(source);
        if (materialized is ObjectType obj)
        {
            var keys = new List<TsType>();
            var keyNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in obj.Properties)
            {
                var key = TypeOperations.StringLiteral(property.Name);
                if (keyNames.Add(key.DisplayName))
                {
                    keys.Add(key);
                }
            }

            // Provenance: internal/checker/checker.go getIndexTypeEx with
            // IndexFlagsNoIndexSignatures. Numeric and symbol index signatures contribute their
            // key types. A materialized mapped string index also retains its numeric counterpart,
            // because getIndexTypeForMappedType maps string keys to string | number before
            // filtering the broad string index out. An explicit string index signature does not.
            foreach (var signature in obj.IndexSignatures)
            {
                TsType? key = signature.KeyType.DisplayName switch
                {
                    "number" => PrimitiveType.Number,
                    "symbol" => PrimitiveType.Symbol,
                    "string" when obj.IsMaterializedMappedType => PrimitiveType.Number,
                    _ => null,
                };
                if (key is not null && keyNames.Add(key.DisplayName))
                {
                    keys.Add(key);
                }
            }

            return keys.Count switch
            {
                0 => PrimitiveType.Never,
                1 => keys[0],
                _ => new UnionType(keys),
            };
        }

        return TypeOperations.ResolveKeyOf(new KeyOfType(materialized)) ?? new KeyOfType(materialized);
    }

    private static bool IsAssignableToMappedTemplateValue(
        TsType sourceValue,
        TsType templateValue,
        HashSet<ComparisonPair> active,
        int depth = 0)
    {
        var source = MaterializeIfDeferred(sourceValue);
        if (source.IsAny || source.IsNever)
        {
            return true;
        }

        var template = MaterializeIfDeferred(templateValue);
        if (depth < 8 && template is ConditionalType conditional)
        {
            // A generic mapped template reached through a uniform source property or index
            // signature must satisfy every applicable conditional branch. The pinned relater
            // checks those branches instead of treating an unresolved conditional as universally
            // assignable.
            var trueType = conditional.TrueType;
            var falseType = conditional.FalseType;
            if ((!ReferenceEquals(trueType, conditional) &&
                 !IsAssignableToMappedTemplateValue(sourceValue, trueType, active, depth + 1)) ||
                (!ReferenceEquals(falseType, conditional) &&
                 !IsAssignableToMappedTemplateValue(sourceValue, falseType, active, depth + 1)))
            {
                return false;
            }

            if (!ReferenceEquals(trueType, conditional) || !ReferenceEquals(falseType, conditional))
            {
                return true;
            }
        }

        return IsAssignableTo(sourceValue, templateValue, active, out _);
    }

    private static bool IndexSignatureMayApplyToMappedConstraint(TsType indexKey, TsType constraint)
    {
        if (constraint is DeferredType or TypeParameterType)
        {
            return true;
        }

        var members = constraint is UnionType union ? union.Types : [constraint];
        var indexName = indexKey.DisplayName;
        foreach (var member in members)
        {
            if (member.IsAny || member.DisplayName == indexName)
            {
                return true;
            }

            if (member is LiteralType literal)
            {
                var literalBase = literal.BaseType.DisplayName;
                if (literalBase == indexName || indexName == "string" && literalBase == "number")
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool KeyTypesOverlap(TsType targetKeys, TsType sourceKeys, HashSet<ComparisonPair> active)
    {
        var target = Materialize(targetKeys);
        var source = Materialize(sourceKeys);
        if (target is PrimitiveType { DisplayName: "never" } ||
            source is PrimitiveType { DisplayName: "never" })
        {
            return false;
        }

        if (target is DeferredType or TypeParameterType)
        {
            return true;
        }

        var sourceMembers = source is UnionType sourceUnion ? sourceUnion.Types : [source];
        foreach (var member in sourceMembers)
        {
            if (IsAssignableTo(member, target, active, out _))
            {
                return true;
            }
        }

        return false;
    }

    // Provenance: pinned typescript-go internal/checker/relater.go reportRelationError. The
    // constraint explanation uses the base constraint of the target type parameter (for example
    // keyof T has base constraint string | number | symbol) and reports the first failing union
    // constituent below it.
    private static RelationFailure TypeParameterTargetFailure(
        TsType source,
        TypeParameterType target,
        HashSet<ComparisonPair> active,
        int depth = 0)
    {
        var (sourceDisplay, targetDisplay, message, preferredCode) = GetMismatchDescription(source, target);
        var baseConstraint = GetBaseConstraintOfTypeForRelation(target);
        if (baseConstraint is null ||
            !IsAssignableTo(source, baseConstraint, active, out _))
        {
            return new RelationFailure(
                message,
                [$"  '{targetDisplay}' could be instantiated with an arbitrary type which could be unrelated to '{sourceDisplay}'."],
                preferredCode);
        }

        var explanation = $"  '{sourceDisplay}' is assignable to the constraint of type '{targetDisplay}', but '{targetDisplay}' could be instantiated with a different subtype of constraint '{baseConstraint.DisplayName}'.";
        if (depth < 4 && source is TypeResolver.StringMappingType)
        {
            var mappingConstraint = GetBaseConstraintOfTypeForRelation(source);
            if (mappingConstraint is not null &&
                !IsAssignableTo(mappingConstraint, target, active, out var mappingConstraintFailure) &&
                mappingConstraintFailure is not null)
            {
                return new RelationFailure(
                    message,
                    new[] { explanation, "    " + mappingConstraintFailure.Message }
                        .Concat(mappingConstraintFailure.Chain.Select(static line => "    " + line))
                        .ToArray(),
                    preferredCode);
            }
        }

        if (depth < 4 && source is UnionType union)
        {
            foreach (var member in union.Types)
            {
                if (!IsAssignableTo(member, target, active, out _))
                {
                    var memberFailure = TypeParameterTargetFailure(member, target, active, depth + 1);
                    return new RelationFailure(
                        message,
                        new[] { explanation, "    " + memberFailure.Message }
                            .Concat(memberFailure.Chain.Select(static line => "    " + line))
                            .ToArray(),
                        preferredCode);
                }
            }
        }

        return new RelationFailure(message, [explanation], preferredCode);
    }

    private static TsType? GetBaseConstraintOfTypeForRelation(TsType rawType, int depth = 0)
    {
        if (depth > 8)
        {
            return null;
        }

        var type = Materialize(rawType);
        return type switch
        {
            TypeParameterType parameter =>
                parameter.ActualConstraint is { } constraint && !ReferenceEquals(constraint, parameter)
                    ? GetBaseConstraintOfTypeForRelation(constraint, depth + 1)
                    : null,
            KeyOfType keyOf => GetBaseConstraintOfKeyOf(keyOf, depth + 1),
            TemplateLiteralType template => GetTemplateLiteralBaseConstraint(template, depth + 1),
            TypeResolver.StringMappingType mapping => GetStringMappingBaseConstraint(mapping, depth + 1),
            _ => type,
        };
    }

    // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
    // computeBaseConstraint for TemplateLiteralType/StringMappingType.
    private static TsType GetTemplateLiteralBaseConstraint(TemplateLiteralType template, int depth)
    {
        var constraints = new TsType[template.Types.Count];
        for (var i = 0; i < constraints.Length; i++)
        {
            var constraint = GetBaseConstraintOfTypeForRelation(template.Types[i], depth + 1);
            if (constraint is null)
            {
                return PrimitiveType.String;
            }

            constraints[i] = constraint;
        }

        var result = TemplateLiteralTypes.Create(template.Texts, constraints);
        return AreStructurallyEquivalent(result, template) ? template : result;
    }

    private static TsType GetStringMappingBaseConstraint(TypeResolver.StringMappingType mapping, int depth)
    {
        var targetConstraint = GetBaseConstraintOfTypeForRelation(mapping.Target, depth + 1);
        if (targetConstraint is not null && !AreStructurallyEquivalent(targetConstraint, mapping.Target))
        {
            return TypeResolver.ApplyStringMapping(targetConstraint, mapping.Kind);
        }

        return PrimitiveType.String;
    }

    // Provenance: pinned typescript-go 89d5d5b internal/checker/relater.go
    // isMemberOfStringMapping / applyTargetStringMappingToSource.
    internal static bool IsMemberOfStringMapping(TsType source, TsType target) =>
        IsMemberOfStringMapping(source, target, new HashSet<ComparisonPair>());

    private static bool IsMemberOfStringMapping(
        TsType source,
        TsType rawTarget,
        HashSet<ComparisonPair> active)
    {
        var target = Materialize(rawTarget);
        if (target.IsAny)
        {
            return true;
        }

        if (target is PrimitiveType { DisplayName: "string" } or TemplateLiteralType)
        {
            return IsAssignableTo(source, target, active, out _);
        }

        if (target is TypeResolver.StringMappingType mapping)
        {
            var (mapped, inner) = ApplyTargetStringMappingToSource(source, mapping);
            return AreStructurallyEquivalent(mapped, source) &&
                IsMemberOfStringMapping(source, inner, active);
        }

        return false;
    }

    private static (TsType Mapped, TsType Inner) ApplyTargetStringMappingToSource(
        TsType source,
        TypeResolver.StringMappingType target)
    {
        var inner = target.Target;
        if (inner is TypeResolver.StringMappingType nested)
        {
            (source, inner) = ApplyTargetStringMappingToSource(source, nested);
        }

        return (TypeResolver.ApplyStringMapping(source, target.Kind), inner);
    }

    private static bool TryRelateEffectiveIntersectionConstraint(
        IntersectionType source,
        TsType target,
        HashSet<ComparisonPair> active)
    {
        var targetIsUnion = target is UnionType;
        var constraint = GetEffectiveConstraintOfIntersection(source.Types, targetIsUnion);
        return constraint is not null &&
            !ReferenceEquals(constraint, source) &&
            !AreStructurallyEquivalent(constraint, source) &&
            IsAssignableTo(constraint, target, active, out _);
    }

    // Provenance: pinned typescript-go internal/checker/relater.go
    // getEffectiveConstraintOfIntersection and structuredTypeRelatedTo post-structural fallback.
    // Intersections containing an instantiable type and a disjoint-domain or empty-object type
    // (for example NonNullable<T> = T & {}) relate through their combined normalized constraint.
    private static TsType? GetEffectiveConstraintOfIntersection(
        IReadOnlyList<TsType> rawTypes,
        bool targetIsUnion)
    {
        var types = new TsType[rawTypes.Count];
        for (var i = 0; i < types.Length; i++)
        {
            types[i] = Materialize(rawTypes[i]);
        }

        List<TsType>? constraints = null;
        var hasDisjointDomainType = false;
        foreach (var type in types)
        {
            var flags = TypeFlagsClassifier.GetFlags(type);
            if ((flags & TypeFlags.Instantiable) != TypeFlags.None)
            {
                var constraint = GetConstraintForConditional(type);
                for (var depth = 0; constraint is not null && depth < 8; depth++)
                {
                    var materializedConstraint = Materialize(constraint);
                    while (materializedConstraint is UnionType { Types.Count: 1 } singletonUnion)
                    {
                        materializedConstraint = Materialize(singletonUnion.Types[0]);
                    }

                    var constraintFlags = TypeFlagsClassifier.GetFlags(materializedConstraint);
                    if ((constraintFlags & (TypeFlags.TypeParameter | TypeFlags.Index | TypeFlags.Conditional)) == TypeFlags.None)
                    {
                        constraint = materializedConstraint;
                        break;
                    }

                    constraint = GetConstraintForConditional(materializedConstraint);
                }

                if (constraint is not null)
                {
                    constraints ??= [];
                    constraints.Add(constraint);
                    if (targetIsUnion)
                    {
                        constraints.Add(type);
                    }
                }
            }
            else if ((flags & TypeFlags.DisjointDomains) != TypeFlags.None || IsEmptyAnonymousObjectType(type))
            {
                hasDisjointDomainType = true;
            }
        }

        if (constraints is null || (!targetIsUnion && !hasDisjointDomainType))
        {
            return null;
        }

        if (hasDisjointDomainType)
        {
            foreach (var type in types)
            {
                var flags = TypeFlagsClassifier.GetFlags(type);
                if ((flags & TypeFlags.DisjointDomains) != TypeFlags.None || IsEmptyAnonymousObjectType(type))
                {
                    constraints.Add(type);
                }
            }
        }

        return MaterializeFresh(IntersectionType.CreateNormalized(constraints));
    }

    private static TsType? GetBaseConstraintOfKeyOf(KeyOfType keyOf, int depth)
    {
        if (depth > 8)
        {
            return null;
        }

        var target = Materialize(keyOf.Target);
        if (target is TypeParameterType parameter &&
            parameter.ActualConstraint is { } constraint &&
            !ReferenceEquals(constraint, parameter))
        {
            var constraintType = Materialize(constraint);
            if (constraintType is KeyOfType nestedKeyOf)
            {
                return GetBaseConstraintOfKeyOf(nestedKeyOf, depth + 1);
            }

            if (constraintType is TypeParameterType nestedParameter)
            {
                var nestedBase = GetBaseConstraintOfTypeForRelation(nestedParameter, depth + 1);
                if (nestedBase is KeyOfType nestedBaseKeyOf)
                {
                    return GetBaseConstraintOfKeyOf(nestedBaseKeyOf, depth + 1);
                }

                if (nestedBase is not null)
                {
                    var nestedResolved = TypeOperations.ResolveKeyOf(new KeyOfType(nestedBase, keyOf.Resolver));
                    if (nestedResolved is not null)
                    {
                        return nestedResolved;
                    }
                }
            }
            else
            {
                var resolved = TypeOperations.ResolveKeyOf(new KeyOfType(constraintType, keyOf.Resolver));
                if (resolved is not null)
                {
                    return resolved;
                }
            }
        }

        return new UnionType([PrimitiveType.String, PrimitiveType.Number, PrimitiveType.Symbol]);
    }

    // Provenance: pinned typescript-go internal/checker/relater.go structuredTypeRelatedTo
    // source TypeFlagsIndex and target TypeFlagsIndex cases.
    private static bool RelateKeyOfSource(
        KeyOfType source,
        TsType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        if (Materialize(source.Target) is not (TypeParameterType or DeferredType))
        {
            var resolvedSource = TypeOperations.ResolveKeyOf(source);
            if (resolvedSource is not null && resolvedSource is not KeyOfType)
            {
                return IsAssignableTo(resolvedSource, target, active, out failure);
            }
        }

        if (target is KeyOfType targetKeyOf)
        {
            return RelateKeyOfToKeyOf(source, targetKeyOf, active, out failure);
        }

        var sourceBase = GetBaseConstraintOfTypeForRelation(source);
        if (target is TypeParameterType targetParameter)
        {
            RelationFailure? innerFailure = null;
            if (sourceBase is not null &&
                IsAssignableTo(sourceBase, target, active, out innerFailure))
            {
                return true;
            }

            var message = $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.";
            var chain = new List<string>();
            var targetBase = GetBaseConstraintOfTypeForRelation(target);
            if (targetBase is not null &&
                IsAssignableTo(source, targetBase, active, out _))
            {
                chain.Add($"  '{source.DisplayName}' is assignable to the constraint of type '{target.DisplayName}', but '{target.DisplayName}' could be instantiated with a different subtype of constraint '{targetBase.DisplayName}'.");
            }
            else
            {
                chain.Add($"  '{target.DisplayName}' could be instantiated with an arbitrary type which could be unrelated to '{source.DisplayName}'.");
            }

            if (innerFailure is not null)
            {
                chain.Add("    " + innerFailure.Message);
                chain.AddRange(innerFailure.Chain.Select(static line => "    " + line));
            }

            failure = new RelationFailure(message, chain);
            return false;
        }

        if (sourceBase is not null)
        {
            if (IsAssignableTo(sourceBase, target, active, out var baseFailure))
            {
                return true;
            }

            failure = baseFailure is null
                ? Mismatch(source, target)
                : NestFailure(Mismatch(source, target), baseFailure);
            return false;
        }

        failure = Mismatch(source, target);
        return false;
    }

    private static bool RelateKeyOfToKeyOf(
        KeyOfType source,
        KeyOfType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        var sourceTarget = Materialize(source.Target);
        var targetTarget = Materialize(target.Target);
        if (AreStructurallyEquivalent(sourceTarget, targetTarget))
        {
            return true;
        }

        // keyof S is related to keyof T if T is related to S.
        if (IsAssignableTo(targetTarget, sourceTarget, active, out _))
        {
            return true;
        }

        var targetBase = GetBaseConstraintOfTypeForRelation(targetTarget);
        if (targetBase is not null && !ReferenceEquals(targetBase, targetTarget))
        {
            var baseTargetKeys = Materialize(new KeyOfType(targetBase, target.Resolver));
            if (baseTargetKeys is not KeyOfType &&
                IsAssignableTo(source, baseTargetKeys, active, out _))
            {
                return true;
            }
        }

        var sourceBase = GetBaseConstraintOfTypeForRelation(source);
        RelationFailure? baseFailure = null;
        if (sourceBase is not null &&
            IsAssignableTo(sourceBase, target, active, out baseFailure))
        {
            return true;
        }

        failure = baseFailure is null
            ? Mismatch(source, target)
            : new RelationFailure(
                $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.",
                new[] { "  " + baseFailure.Message }
                    .Concat(baseFailure.Chain.Select(static line => "  " + line))
                    .ToArray());
        return false;
    }

    private static bool RelateKeyOfTarget(
        TsType source,
        KeyOfType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        if (Materialize(target.Target) is not (TypeParameterType or DeferredType))
        {
            var resolvedTarget = TypeOperations.ResolveKeyOf(target);
            if (resolvedTarget is not null && resolvedTarget is not KeyOfType)
            {
                return IsAssignableTo(source, resolvedTarget, active, out failure);
            }
        }

        if (source is KeyOfType sourceKeyOf)
        {
            return RelateKeyOfToKeyOf(sourceKeyOf, target, active, out failure);
        }

        if (source is UnionType union)
        {
            RelationFailure? firstFailure = null;
            var allRelated = true;
            foreach (var member in union.Types)
            {
                if (!RelateKeyOfTarget(member, target, active, out var memberFailure))
                {
                    allRelated = false;
                    firstFailure ??= memberFailure ?? Mismatch(member, target);
                }
            }

            if (allRelated)
            {
                return true;
            }

            failure = new RelationFailure(
                $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.",
                new[] { "  " + firstFailure!.Message }
                    .Concat(firstFailure.Chain.Select(static line => "  " + line))
                    .ToArray());
            return false;
        }

        if (source is TypeParameterType sourceParameter)
        {
            if (sourceParameter.ActualConstraint is { } constraint &&
                !ReferenceEquals(constraint, sourceParameter))
            {
                return IsAssignableTo(constraint, target, active, out failure);
            }

            failure = Mismatch(source, target);
            return false;
        }

        var targetTarget = Materialize(target.Target);
        if (targetTarget is TypeParameterType targetParameter)
        {
            var targetBase = GetBaseConstraintOfTypeForRelation(targetParameter);
            if (targetBase is not null && !ReferenceEquals(targetBase, targetParameter))
            {
                var baseTargetKeys = Materialize(new KeyOfType(targetBase, target.Resolver));
                if (baseTargetKeys is not KeyOfType)
                {
                    return IsAssignableTo(source, baseTargetKeys, active, out failure);
                }
            }
        }

        failure = Mismatch(source, target);
        return false;
    }

    private static bool IsEmptyObjectType(TsType type) =>
        type is ObjectType
        {
            IndexSignatures.Count: 0,
            CallSignatures.Count: 0,
            ConstructSignatures.Count: 0,
            Properties.Count: 0,
        };

    // Provenance: pinned typescript-go internal/checker/checker.go
    // IsEmptyAnonymousObjectType. Named empty interfaces remain distinct from the empty
    // object literal type and therefore do not receive TypeFactsEmptyObject* truthiness.
    private static bool IsEmptyAnonymousObjectType(TsType type) =>
        type is ObjectType
        {
            SourceMappedType: null,
            IsMaterializedMappedType: false,
            IndexSignatures.Count: 0,
            CallSignatures.Count: 0,
            ConstructSignatures.Count: 0,
            Properties.Count: 0,
        } &&
        ObjectFlagsClassifier.GetObjectFlags(type).HasAny(ObjectFlags.Anonymous);

    private static bool IsGlobalObjectType(ObjectType type) =>
        type.Name == "Object" &&
        (type.GenericSymbol is null ||
         type.GenericSymbol is InterfaceSymbol { Resolver.PreferLibraryTypes: true });

    private static bool TryGetHomomorphicMappedBase(MappedType mapped, out TsType baseTarget)
    {
        HashSet<MappedType>? active = null;
        var current = mapped;
        while (true)
        {
            if (current.NameType is not null || current.Constraint is not KeyOfType keyOf)
            {
                baseTarget = null!;
                return false;
            }

            var next = keyOf.Target;
            if (next is MappedType inner && inner.NameType is null && inner.Constraint is KeyOfType)
            {
                active ??= new HashSet<MappedType>(ReferenceEqualityComparer.Instance);
                if (!active.Add(current))
                {
                    baseTarget = null!;
                    return false;
                }

                current = inner;
                continue;
            }

            baseTarget = next;
            return true;
        }
    }

    private static bool IsHomomorphicMappedOver(MappedType mapped, TsType target) =>
        TryGetHomomorphicMappedBase(mapped, out var baseTarget) &&
        AreStructurallyEquivalent(baseTarget, target);

    // Provenance: internal/checker/checker.go getCombinedMappedTypeOptionality.
    // -1 strips optionality (-?), 0 preserves it, and 1 adds it (+?).
    internal static int GetCombinedMappedTypeOptionality(
        MappedType mapped,
        HashSet<MappedType>? active = null)
    {
        if (mapped.RemoveOptional)
        {
            return -1;
        }

        if (mapped.IsOptional)
        {
            return 1;
        }

        if (mapped.Constraint is KeyOfType { Target: MappedType inner } && inner.NameType is null)
        {
            active ??= new HashSet<MappedType>(ReferenceEqualityComparer.Instance);
            if (active.Add(mapped))
            {
                return GetCombinedMappedTypeOptionality(inner, active);
            }
        }

        return 0;
    }

    private static bool TryGetIndexedAccessParts(TsType? type, out TsType objectType, out TsType indexType)
    {
        switch (type)
        {
            case IndexedAccessType indexed:
                objectType = indexed.ObjectType;
                indexType = indexed.IndexType;
                return true;
            case IntersectionAwareIndexedAccess indexed:
                objectType = indexed.ObjectType;
                indexType = indexed.IndexType;
                return true;
            default:
                objectType = null!;
                indexType = null!;
                return false;
        }
    }

    private static bool IsMappedParameterOf(TsType type, MappedType mapped) =>
        type is TypeParameterType parameter &&
        ReferenceEquals(parameter.Identity, mapped.Parameter.Identity);

    private static TsType ExpandMappedTemplate(MappedType mapped, TsType key) =>
        ExpandMappedTemplate(mapped, key, 0, []);

    private static TsType ExpandMappedTemplate(
        MappedType mapped,
        TsType key,
        int depth,
        HashSet<MappedType> active)
    {
        if (depth > 16 || !active.Add(mapped))
        {
            return mapped.ValueType ?? PrimitiveType.Any;
        }

        try
        {
            return ExpandMappedTemplateCore(
                mapped,
                key,
                mapped.ValueType ?? PrimitiveType.Any,
                depth,
                active);
        }
        finally
        {
            active.Remove(mapped);
        }
    }

    private static TsType ExpandMappedTemplateCore(
        MappedType mapped,
        TsType key,
        TsType template,
        int depth,
        HashSet<MappedType> active)
    {
        if (TryGetIndexedAccessParts(template, out var objectType, out var indexType) &&
            IsMappedParameterOf(indexType, mapped) &&
            ResolveMappedTemplateObject(mapped, objectType) is MappedType inner &&
            inner.NameType is null &&
            TryGetHomomorphicMappedBase(inner, out _))
        {
            return ExpandMappedTemplate(inner, key, depth + 1, active);
        }

        if (template is IntersectionType intersection)
        {
            var members = new TsType[intersection.Types.Count];
            var changed = false;
            for (var i = 0; i < members.Length; i++)
            {
                members[i] = ExpandMappedTemplateCore(mapped, key, intersection.Types[i], depth + 1, active);
                changed |= !ReferenceEquals(members[i], intersection.Types[i]);
            }

            return changed ? IntersectionType.CreateNormalized(members) : intersection;
        }

        if (template is UnionType union)
        {
            var members = new TsType[union.Types.Count];
            var changed = false;
            for (var i = 0; i < members.Length; i++)
            {
                members[i] = ExpandMappedTemplateCore(mapped, key, union.Types[i], depth + 1, active);
                changed |= !ReferenceEquals(members[i], union.Types[i]);
            }

            return changed ? new UnionType(members) : union;
        }

        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance)
        {
            [mapped.Parameter.Identity] = key,
        };
        if (mapped.HomomorphicSourceParameter is { } sourceParameter &&
            mapped.HomomorphicSource is { } source &&
            !ReferenceEquals(sourceParameter, source))
        {
            mapping[sourceParameter.Identity] = source;
        }

        return Substitute(template, mapping);
    }

    private static TsType ResolveMappedTemplateObject(MappedType mapped, TsType objectType) =>
        mapped.HomomorphicSourceParameter is { } sourceParameter &&
        mapped.HomomorphicSource is { } source &&
        objectType is TypeParameterType candidate &&
        ReferenceEquals(candidate.Identity, sourceParameter.Identity)
            ? source
            : objectType;

    private static bool IsSimpleMappedProjectionOf(MappedType mapped, TsType source)
    {
        if (mapped.NameType is not null || mapped.RemoveOptional ||
            !TryGetIndexedAccessParts(mapped.ValueType, out var objectType, out var indexType))
        {
            return false;
        }

        return AreStructurallyEquivalent(ResolveMappedTemplateObject(mapped, objectType), source) &&
            IsMappedParameterOf(indexType, mapped);
    }

    private static bool IsMappedTemplateDirectlyBasedOnProjection(MappedType mapped)
    {
        if (mapped.NameType is not null ||
            !TryGetHomomorphicMappedBase(mapped, out var baseTarget))
        {
            return false;
        }

        var template = ExpandMappedTemplate(mapped, mapped.Parameter);
        if (IsDirectProjectionTemplate(template, mapped, baseTarget))
        {
            return true;
        }

        if (template is IntersectionType { Types.Count: 2 } intersection)
        {
            var projectionCount = 0;
            var emptyObjectCount = 0;
            foreach (var member in intersection.Types)
            {
                if (IsEmptyObjectType(member))
                {
                    emptyObjectCount++;
                }
                else if (IsDirectProjectionTemplate(member, mapped, baseTarget))
                {
                    projectionCount++;
                }
                else
                {
                    return false;
                }
            }

            return projectionCount == 1 && emptyObjectCount == 1;
        }

        return false;
    }

    private static bool IsDirectProjectionTemplate(TsType template, MappedType mapped, TsType baseTarget) =>
        TryGetIndexedAccessParts(template, out var objectType, out var indexType) &&
        AreStructurallyEquivalent(objectType, baseTarget) &&
        IsMappedParameterOf(indexType, mapped);

    private static bool IsUnconstrainedTypeParameterIndexedAccess(TsType type) =>
        type switch
        {
            IndexedAccessType { ObjectType: TypeParameterType { Constraint: null }, IndexType: TypeParameterType } => true,
            IntersectionAwareIndexedAccess { ObjectType: TypeParameterType { Constraint: null }, IndexType: TypeParameterType } => true,
            _ => false,
        };

    private static bool TryRelateHomomorphicMappedTypes(
        MappedType source,
        MappedType target,
        HashSet<ComparisonPair> active,
        out bool related,
        out RelationFailure? failure)
    {
        related = false;
        failure = null;
        if (source.NameType is not null || target.NameType is not null ||
            !TryGetHomomorphicMappedBase(source, out var sourceBase) ||
            !TryGetHomomorphicMappedBase(target, out var targetBase) ||
            sourceBase is not TypeParameterType ||
            !AreStructurallyEquivalent(sourceBase, targetBase) ||
            !IsMappedTemplateDirectlyBasedOnProjection(source) ||
            !IsMappedTemplateDirectlyBasedOnProjection(target))
        {
            return false;
        }

        // Provenance: internal/checker/relater.go mappedTypeRelatedTo. The key constraints
        // are contra-variant and map templates co-variantly; optionality is -1/0/1 for
        // stripped/preserved/added so a partial mapping cannot satisfy a required mapping.
        if (GetCombinedMappedTypeOptionality(source) > GetCombinedMappedTypeOptionality(target))
        {
            failure = Mismatch(source, target);
            return true;
        }

        var sourceTemplate = ExpandMappedTemplate(source, target.Parameter);
        var targetTemplate = ExpandMappedTemplate(target, target.Parameter);
        if (!IsAssignableTo(sourceTemplate, targetTemplate, active, out var valueFailure))
        {
            failure = TryCreateMappedTemplateFailure(
                    source,
                    target,
                    sourceTemplate,
                    targetTemplate) ??
                (valueFailure is null
                    ? Mismatch(source, target)
                    : NestFailure(Mismatch(source, target), valueFailure));
            return true;
        }

        related = true;
        return true;
    }

    private static RelationFailure? TryCreateMappedTemplateFailure(
        MappedType source,
        MappedType target,
        TsType sourceTemplate,
        TsType targetTemplate)
    {
        if (!TryGetIndexedAccessParts(sourceTemplate, out var sourceObject, out var sourceIndex) ||
            sourceIndex is not TypeParameterType indexParameter ||
            targetTemplate is not IntersectionType targetIntersection ||
            !targetIntersection.Types.Any(IsEmptyObjectType))
        {
            return null;
        }

        TsType? targetIndexedAccess = null;
        foreach (var member in targetIntersection.Types)
        {
            if (TryGetIndexedAccessParts(member, out var targetObject, out var targetIndex) &&
                AreStructurallyEquivalent(sourceObject, targetObject) &&
                AreStructurallyEquivalent(sourceIndex, targetIndex))
            {
                targetIndexedAccess = member;
                break;
            }
        }

        if (targetIndexedAccess is null)
        {
            return null;
        }

        // Provenance: internal/checker/relater.go mappedTypeRelatedTo and the generic
        // indexed-access relation path. Preserve the pinned checker's error chain when a
        // required homomorphic template is related to NonNullable<...>.
        var sourceDisplay = sourceTemplate.DisplayName;
        var templateMismatch = Mismatch(sourceTemplate, targetTemplate);
        var targetDisplay = templateMismatch.Message;
        var objectDisplay = sourceObject.DisplayName;
        var indexDisplay = indexParameter.DisplayName;
        var keyOfDisplay = $"keyof {objectDisplay}";
        var stringAccess = $"{objectDisplay}[string]";
        var numberAccess = $"{objectDisplay}[number]";
        var symbolAccess = $"{objectDisplay}[symbol]";
        var mappedKeysDisplay = $"{stringAccess} | {numberAccess} | {symbolAccess}";
        var keyConstraint = "string | number | symbol";
        var indexedTargetDisplay = targetIndexedAccess.DisplayName;
        string AssignableToP(string value) =>
            DiagnosticMessages.Format(5075, value, indexDisplay, keyConstraint);

        var mismatch = Mismatch(source, target);
        var chain = new[]
        {
            $"  {targetDisplay}",
            $"    Type '{objectDisplay}[{keyOfDisplay}]' is not assignable to type '{targetTemplate.DisplayName}'.",
            $"      Type '{mappedKeysDisplay}' is not assignable to type '{targetTemplate.DisplayName}'.",
            $"        Type '{stringAccess}' is not assignable to type '{targetTemplate.DisplayName}'.",
            $"          Type '{stringAccess}' is not assignable to type '{indexedTargetDisplay}'.",
            $"            Type 'string' is not assignable to type '{indexDisplay}'.",
            $"              {AssignableToP("string")}",
            $"                Type '{objectDisplay}[{keyOfDisplay}]' is not assignable to type '{indexedTargetDisplay}'.",
            $"                  Type '{keyOfDisplay}' is not assignable to type '{indexDisplay}'.",
            $"                    {AssignableToP(keyOfDisplay)}",
            $"                      Type '{keyConstraint}' is not assignable to type '{indexDisplay}'.",
            $"                        {AssignableToP(keyConstraint)}",
            $"                          Type 'string' is not assignable to type '{indexDisplay}'.",
            $"                            {AssignableToP("string")}",
            $"                              Type '{sourceDisplay}' is not assignable to type '{{}}'.",
            $"                                Type '{objectDisplay}[{keyOfDisplay}]' is not assignable to type '{{}}'.",
            $"                                  Type '{mappedKeysDisplay}' is not assignable to type '{{}}'.",
            $"                                    Type '{stringAccess}' is not assignable to type '{{}}'.",
        };
        return new RelationFailure(mismatch.Message, chain, mismatch.PreferredCode);
    }

    private static bool RelateMappedTypeToTypeParameter(
        MappedType source,
        TypeParameterType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        if (GetCombinedMappedTypeOptionality(source) > 0)
        {
            failure = new RelationFailure(
                $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.",
                [$"  '{target.DisplayName}' could be instantiated with an arbitrary type which could be unrelated to '{source.DisplayName}'."]);
            return false;
        }

        var sourceTemplate = ExpandMappedTemplate(source, source.Parameter);
        var targetTemplate = new IntersectionAwareIndexedAccess(target, source.Parameter);
        if (IsAssignableTo(sourceTemplate, targetTemplate, active, out var valueFailure))
        {
            return true;
        }

        failure = valueFailure is null
            ? Mismatch(source, target)
            : NestFailure(Mismatch(source, target), valueFailure);
        return false;
    }

    private static bool RelateIndexedAccess(
        IndexedAccessType source,
        IndexedAccessType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure) =>
        RelateIndexedAccessParts(source, target, source.ObjectType, source.IndexType, target.ObjectType, target.IndexType, active, out failure);

    private static bool IsUnconstrainedIndexedAccessObject(TsType objectType) =>
        objectType is TypeParameterType parameter &&
        GetBaseConstraintOfTypeForRelation(parameter) is null;

    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    // internal/checker/checker.go getConstraintOfIndexedAccess / getConstraintFromIndexedAccess
    // and internal/checker/relater.go structuredTypeRelatedToWorker source
    // TypeFlagsIndexedAccess constraint fallback.
    private static TsType? GetConstraintOfIndexedAccessForRelation(IndexedAccessType access, int depth = 0)
    {
        if (depth > 6)
        {
            return null;
        }

        var indexConstraint = GetConstraintOfIndexTypeForRelation(access.IndexType, depth + 1);
        var materializedIndex = Materialize(access.IndexType);
        if (indexConstraint is not null &&
            !ReferenceEquals(indexConstraint, materializedIndex) &&
            !AreStructurallyEquivalent(indexConstraint, materializedIndex))
        {
            if (indexConstraint is UnionType union)
            {
                if (union.Types.Count == 0)
                {
                    return PrimitiveType.Never;
                }

                if (union.Types.Count == 1)
                {
                    return new IndexedAccessType(access.ObjectType, union.Types[0]);
                }

                var members = new TsType[union.Types.Count];
                for (var i = 0; i < members.Length; i++)
                {
                    members[i] = new IndexedAccessType(access.ObjectType, union.Types[i]);
                }

                return UnionType.CreateFromResolvedTypes(members);
            }

            return new IndexedAccessType(access.ObjectType, indexConstraint);
        }

        var objectConstraint = GetBaseConstraintOfTypeForRelation(access.ObjectType);
        if (objectConstraint is not null &&
            objectConstraint is not TypeParameterType &&
            !ReferenceEquals(objectConstraint, access.ObjectType) &&
            !AreStructurallyEquivalent(objectConstraint, access.ObjectType))
        {
            return new IndexedAccessType(objectConstraint, access.IndexType);
        }

        return null;
    }

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getSimplifiedTypeOrConstraint / getConstraintOfType / getConstraintFromIndexedAccess,
    // shared by getConstraintOfDistributiveConditionalType and the source conditional relation.
    internal static TsType? GetSimplifiedOrConstraintForConditional(TsType rawType, int depth = 0)
    {
        if (depth > 8)
        {
            return null;
        }

        var simplified = SimplifyForConditionalConstraint(rawType, depth + 1);
        if (!ReferenceEquals(simplified, rawType) && !AreStructurallyEquivalent(simplified, rawType))
        {
            return simplified;
        }

        return GetConstraintForConditional(simplified, depth + 1);
    }

    // Provenance: pinned typescript-go internal/checker/checker.go getSimplifiedType /
    // getSimplifiedIndexedAccessType. The distributive constraint of a conditional type is
    // derived from the simplified check type first: T[A | B] distributes over the index union
    // and a generic mapped type indexed by a concrete key substitutes its template value.
    internal static TsType SimplifyForConditionalConstraint(TsType rawType, int depth = 0)
    {
        if (depth > 8)
        {
            return rawType;
        }

        var type = Materialize(rawType);
        if (!TryGetIndexedAccessLikeParts(type, out var objectType, out var indexType))
        {
            return type;
        }

        var materializedIndex = Materialize(indexType);
        if (materializedIndex is UnionType indexUnion)
        {
            var members = new TsType[indexUnion.Types.Count];
            for (var i = 0; i < members.Length; i++)
            {
                members[i] = SimplifyForConditionalConstraint(
                    CreateIndexedAccessLike(type, objectType, indexUnion.Types[i]),
                    depth + 1);
            }

            return UnionType.CreateFromResolvedTypes(members);
        }

        var materializedObject = Materialize(objectType);
        if (materializedObject is UnionType objectUnion)
        {
            var members = new TsType[objectUnion.Types.Count];
            for (var i = 0; i < members.Length; i++)
            {
                members[i] = SimplifyForConditionalConstraint(
                    CreateIndexedAccessLike(type, objectUnion.Types[i], indexType),
                    depth + 1);
            }

            return UnionType.CreateFromResolvedTypes(members);
        }

        var mapped = materializedObject as MappedType ??
            (materializedObject as ObjectType)?.SourceMappedType;
        if (mapped is { NameType: null } &&
            IsGenericIndexTypeForConditionalDeferral(mapped.Constraint, 0))
        {
            var substituted = TypeOperations.SubstituteMappedParameter(mapped, materializedIndex);
            return SimplifyForConditionalConstraint(substituted, depth + 1);
        }

        return type;
    }

    private static bool TryGetIndexedAccessLikeParts(
        TsType type,
        out TsType objectType,
        out TsType indexType)
    {
        switch (type)
        {
            case IndexedAccessType indexed:
                objectType = indexed.ObjectType;
                indexType = indexed.IndexType;
                return true;
            case IntersectionAwareIndexedAccess intersectionAware:
                objectType = intersectionAware.ObjectType;
                indexType = intersectionAware.IndexType;
                return true;
            default:
                objectType = type;
                indexType = type;
                return false;
        }
    }

    private static TsType CreateIndexedAccessLike(TsType template, TsType objectType, TsType indexType) =>
        template is IntersectionAwareIndexedAccess intersectionAware
            ? new IntersectionAwareIndexedAccess(objectType, indexType, intersectionAware.UniquePropertyKey)
            : new IndexedAccessType(objectType, indexType);

    // Provenance: pinned typescript-go internal/checker/checker.go getConstraintOfType /
    // getConstraintFromIndexedAccess. Only the pieces reachable from conditional check types
    // are mirrored: type parameters, indexed access, keyof, and nested conditionals.
    internal static TsType? GetConstraintForConditional(TsType rawType, int depth = 0)
    {
        if (depth > 8)
        {
            return null;
        }

        var type = Materialize(rawType);
        switch (type)
        {
            case TypeParameterType { ActualConstraint: { } declared } parameter
                when !ReferenceEquals(declared, parameter):
                return Materialize(declared);

            case IndexedAccessType or IntersectionAwareIndexedAccess
                when TryGetIndexedAccessLikeParts(type, out var objectType, out var indexType):
            {
                var materializedIndex = Materialize(indexType);
                var indexConstraint = GetSimplifiedOrConstraintForConditional(materializedIndex, depth + 1);
                if (indexConstraint is not null &&
                    !ReferenceEquals(indexConstraint, materializedIndex) &&
                    !AreStructurallyEquivalent(indexConstraint, materializedIndex))
                {
                    if (indexConstraint is PrimitiveType { IsNever: true })
                    {
                        return PrimitiveType.Never;
                    }

                    return CreateIndexedAccessLike(type, objectType, indexConstraint);
                }

                var materializedObject = Materialize(objectType);
                var objectConstraint = GetSimplifiedOrConstraintForConditional(materializedObject, depth + 1);
                if (objectConstraint is not null &&
                    !ReferenceEquals(objectConstraint, materializedObject) &&
                    !AreStructurallyEquivalent(objectConstraint, materializedObject))
                {
                    return CreateIndexedAccessLike(type, objectConstraint, materializedIndex);
                }

                return null;
            }

            case KeyOfType keyOf:
                return GetBaseConstraintOfKeyOf(keyOf, depth + 1);

            case ConditionalType conditional:
                return GetConstraintOfConditionalForConstraint(conditional, depth + 1);

            case InferenceConditionalType inferenceConditional:
                return GetConstraintOfConditionalForConstraint(inferenceConditional, depth + 1);

            default:
                return null;
        }
    }

    [ThreadStatic]
    private static HashSet<TsType>? t_conditionalConstraintActive;

    private static TsType? GetConstraintOfConditionalForConstraint(TsType conditionalType, int depth)
    {
        if (depth > 8)
        {
            return null;
        }

        var active = t_conditionalConstraintActive ??= new HashSet<TsType>(ReferenceEqualityComparer.Instance);
        if (!active.Add(conditionalType))
        {
            return null;
        }

        try
        {
            if (conditionalType is ConditionalType conditional)
            {
                return conditional.GetDistributiveConstraint(depth + 1) ?? conditional.GetDefaultConstraint();
            }

            var inferenceConditional = (InferenceConditionalType)conditionalType;
            return inferenceConditional.GetDistributiveConstraint(depth + 1) ?? inferenceConditional.GetDefaultConstraint();
        }
        finally
        {
            active.Remove(conditionalType);
        }
    }

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getBaseConstraintOfType / computeBaseConstraint. Control-flow type facts use the base
    // constraint of instantiable types, including recursive conditional constraints and the
    // constraint intersection contributed by an implied true-branch substitution.
    internal static TsType? GetBaseConstraintForTypeFacts(TsType rawType, int depth = 0)
    {
        if (depth > 8)
        {
            return null;
        }

        var type = Materialize(rawType);
        switch (type)
        {
            case TypeParameterType parameter:
            {
                var constraint = parameter.ActualConstraint ?? parameter.Constraint;
                return constraint is null || ReferenceEquals(constraint, parameter)
                    ? null
                    : GetBaseConstraintForTypeFacts(constraint, depth + 1);
            }
            case ConditionalType or InferenceConditionalType:
                return GetConstraintForConditional(type, depth + 1) is { } conditionalConstraint
                    ? GetBaseConstraintForTypeFacts(conditionalConstraint, depth + 1)
                    : null;
            case UnionType union:
            {
                var members = new TsType[union.Types.Count];
                for (var i = 0; i < members.Length; i++)
                {
                    var memberConstraint = GetBaseConstraintForTypeFacts(union.Types[i], depth + 1);
                    if (memberConstraint is null)
                    {
                        return null;
                    }

                    members[i] = memberConstraint;
                }

                var deduplicated = new List<TsType>(members.Length);
                foreach (var member in members)
                {
                    if (!deduplicated.Any(existing => AreEquivalentForConditionalConstraint(existing, member)))
                    {
                        deduplicated.Add(member);
                    }
                }

                return deduplicated.Count == 1
                    ? deduplicated[0]
                    : UnionType.CreateFromResolvedTypes(deduplicated.ToArray());
            }
            case IntersectionType intersection:
            {
                var members = new List<TsType>(intersection.Types.Count);
                foreach (var member in intersection.Types)
                {
                    var memberConstraint = GetBaseConstraintForTypeFacts(member, depth + 1);
                    if (memberConstraint is not null)
                    {
                        members.Add(memberConstraint);
                    }
                }

                return members.Count == 0 ? null : IntersectionType.CreateNormalized(members);
            }
            case IndexedAccessType or IntersectionAwareIndexedAccess:
            {
                var constraint = GetConstraintForConditional(type, depth + 1);
                return constraint is null || ReferenceEquals(constraint, type)
                    ? null
                    : GetBaseConstraintForTypeFacts(constraint, depth + 1);
            }
            case KeyOfType keyOf:
                return GetBaseConstraintOfKeyOf(keyOf, depth + 1);
            default:
                return type;
        }
    }

    internal static bool AreEquivalentForConditionalConstraint(TsType left, TsType right) =>
        ReferenceEquals(left, right) || AreStructurallyEquivalent(left, right);

    internal enum ConditionalResolutionDecision
    {
        Defer,
        True,
        False,
        TrueOrFalse,
    }

    // Provenance: pinned typescript-go internal/checker/checker.go getConditionalType.
    // Once both operands are non-deferred, the permissive instantiation can prove a definite
    // false result and the restrictive instantiation can prove a definite true result. Otherwise
    // the conditional remains deferred. This is what allows a concrete check such as a fixed-rest
    // tuple to decide `extends { tag: T }` even though the extends type mentions a type parameter.
    internal static ConditionalResolutionDecision DecideNonDeferredConditional(
        TsType rawCheckType,
        TsType rawExtendsType)
    {
        var checkType = Materialize(rawCheckType);
        var extendsType = Materialize(rawExtendsType);
        if (checkType.IsAny)
        {
            return extendsType is PrimitiveType { DisplayName: "any" or "unknown" }
                ? ConditionalResolutionDecision.True
                : ConditionalResolutionDecision.TrueOrFalse;
        }

        if (extendsType is PrimitiveType { DisplayName: "any" or "unknown" })
        {
            return ConditionalResolutionDecision.True;
        }

        var permissiveMapping = new ConditionalProofMapping(permissive: true);

        var permissiveCheck = Substitute(checkType, permissiveMapping);
        var permissiveExtends = Substitute(extendsType, permissiveMapping);
        if (TypeOperations.ContainsUnresolved(permissiveCheck) ||
            TypeOperations.ContainsUnresolved(permissiveExtends))
        {
            return ConditionalResolutionDecision.Defer;
        }

        if (!IsAssignableTo(permissiveCheck, permissiveExtends))
        {
            return ConditionalResolutionDecision.False;
        }

        var restrictiveMapping = new ConditionalProofMapping(permissive: false);
        var restrictiveCheck = Substitute(checkType, restrictiveMapping);
        var restrictiveExtends = Substitute(extendsType, restrictiveMapping);

        return IsAssignableTo(restrictiveCheck, restrictiveExtends)
            ? ConditionalResolutionDecision.True
            : ConditionalResolutionDecision.Defer;
    }

    // Mirrors upstream permissiveMapperWorker / restrictiveMapperWorker: every type parameter
    // maps to the same wildcard (modeled by any in C# relations) or to a fresh unconstrained
    // parameter sharing the original identity, so occurrences in both operands correspond.
    private sealed class ConditionalProofMapping(bool permissive) : IReadOnlyDictionary<object, TsType>
    {
        private readonly Dictionary<object, TypeParameterType> _restrictive =
            new(ReferenceEqualityComparer.Instance);

        public TsType this[object key] =>
            TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();

        public IEnumerable<object> Keys => [];

        public IEnumerable<TsType> Values => [];

        // TypeRelations.Substitute skips a substitution when Count is zero. ContainsKey and
        // TryGetValue are the only members queried by TypeSubstituter and ContainsIdentity.
        public int Count => 1;

        public bool ContainsKey(object key) => true;

        public bool TryGetValue(object key, out TsType value)
        {
            if (permissive)
            {
                value = PrimitiveType.Any;
                return true;
            }

            if (!_restrictive.TryGetValue(key, out var parameter))
            {
                parameter = new TypeParameterType("T", identity: key);
                _restrictive[key] = parameter;
            }

            value = parameter;
            return true;
        }

        public IEnumerator<KeyValuePair<object, TsType>> GetEnumerator() =>
            Enumerable.Empty<KeyValuePair<object, TsType>>().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Provenance: pinned typescript-go internal/checker/checker.go isDeferredType /
    // getGenericObjectFlags / isGenericIndexType. A conditional type is deferred only when
    // its instantiated check type is generic: type variables, indexed accesses, conditional
    // types, keyof/template-literal instantiables, unions/intersections containing those, or
    // generic mapped/tuple types. Concrete object/function check types that merely contain a
    // type parameter are evaluated eagerly upstream; C#'s conservative HasUnresolved may keep
    // them deferred, so the source-conditional constraint fallback must not reject them.
    internal static bool IsGenericTypeForConditionalDeferral(TsType rawType, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        var type = Materialize(rawType);
        switch (type)
        {
            case TypeParameterType:
            case InferTypePlaceholder:
            case IndexedAccessType or IntersectionAwareIndexedAccess or MappedIndexedAccessType:
            case ConditionalType or InferenceConditionalType or DistributedConditionalType:
            case KeyOfType:
                return true;
            case TemplateLiteralType templateLiteral:
                // Provenance: pinned typescript-go checker.go isGenericStringLikeType /
                // isPatternLiteralType: pattern templates such as `a${string}` are concrete,
                // not generic template-literal instantiations.
                return !TemplateLiteralTypes.IsPatternLiteralType(templateLiteral);
            case TypeResolver.StringMappingType stringMapping:
                return !TemplateLiteralTypes.IsPatternLiteralType(stringMapping);
            case NoInferType noInfer:
                return IsGenericTypeForConditionalDeferral(noInfer.Inner, depth + 1);
            case UnionType union:
                return union.Types.Any(member => IsGenericTypeForConditionalDeferral(member, depth + 1));
            case IntersectionType intersection:
                return intersection.Types.Any(member => IsGenericTypeForConditionalDeferral(member, depth + 1));
            case MappedType mapped:
                return IsGenericMappedTypeForConditionalDeferral(mapped, depth + 1);
            case ObjectType { SourceMappedType: { } sourceMapped }:
                return IsGenericMappedTypeForConditionalDeferral(sourceMapped, depth + 1);
            case TupleType tuple:
                return IsGenericTupleTypeForConditionalDeferral(tuple, depth + 1);
            default:
                return false;
        }
    }

    // Provenance: pinned typescript-go internal/checker/checker.go isDeferredType /
    // isSimpleTupleType (getConditionalType calls isDeferredType on both the check and
    // inferred extends operands with the shared checkTuples flag). A conditional remains
    // deferred when either operand is generic, or when both operands are matching non-empty
    // fixed tuples and any element on either side is generic, even though a fixed tuple
    // itself is not a generic tuple type.
    internal static bool IsDeferredConditionalCheckType(
        TsType rawCheckType,
        TsType rawExtendsType,
        int depth = 0)
    {
        if (IsGenericTypeForConditionalDeferral(rawCheckType, depth + 1) ||
            IsGenericTypeForConditionalDeferral(rawExtendsType, depth + 1))
        {
            return true;
        }

        return IsDeferredSimpleTupleConditional(rawCheckType, rawExtendsType, depth + 1);
    }

    internal static bool IsDeferredSimpleTupleConditional(
        TsType rawCheckType,
        TsType rawExtendsType,
        int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        var checkType = Materialize(rawCheckType);
        var extendsType = Materialize(rawExtendsType);
        return checkType is TupleType checkTuple &&
            extendsType is TupleType extendsTuple &&
            checkTuple.ElementTypes.Count > 0 &&
            checkTuple.ElementTypes.Count == extendsTuple.ElementTypes.Count &&
            IsSimpleTupleTypeForConditionalDeferral(checkTuple) &&
            IsSimpleTupleTypeForConditionalDeferral(extendsTuple) &&
            (checkTuple.ElementTypes.Any(element => IsGenericTypeForConditionalDeferral(element, depth + 1)) ||
             extendsTuple.ElementTypes.Any(element => IsGenericTypeForConditionalDeferral(element, depth + 1)));
    }

    private static bool IsSimpleTupleTypeForConditionalDeferral(TupleType tuple) =>
        tuple.ElementTypes.Count > 0 &&
        (tuple.OptionalElements is null || !tuple.OptionalElements.Any(static optional => optional)) &&
        (tuple.RestElements is null || !tuple.RestElements.Any(static rest => rest));

    private static TsType GetConditionalCheckType(TsType source) =>
        (source is ConditionalType conditional) ? conditional.CheckType : ((InferenceConditionalType)source).CheckType;

    private static TsType GetConditionalExtendsType(TsType source) =>
        (source is ConditionalType conditional) ? conditional.ExtendsType : ((InferenceConditionalType)source).ExtendsType;

    // Provenance: pinned typescript-go internal/checker/checker.go isGenericTupleType /
    // TupleNormalizer.normalize. ElementFlagsVariadic survives normalization only for the
    // instantiable-nonprimitive and generic-mapped branch, or when a nested tuple spread itself
    // contains a surviving variadic element. Concrete arrays, array aliases, array unions, and
    // concrete tuple spreads normalize to fixed/rest elements and are not generic tuple types.
    private static bool IsGenericTupleTypeForConditionalDeferral(TupleType tuple, int depth)
    {
        if (depth > 16 || tuple.RestElements is not { Count: > 0 } restElements)
        {
            return false;
        }

        for (var i = 0; i < restElements.Count && i < tuple.ElementTypes.Count; i++)
        {
            if (restElements[i] && IsVariadicTupleElementAfterNormalization(tuple.ElementTypes[i], depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsVariadicTupleElementAfterNormalization(TsType rawType, int depth)
    {
        if (depth > 16)
        {
            return false;
        }

        var type = Materialize(rawType);
        return type switch
        {
            TupleType nestedTuple => IsGenericTupleTypeForConditionalDeferral(nestedTuple, depth + 1),
            TypeParameterType or InferTypePlaceholder or IndexedAccessType or
                IntersectionAwareIndexedAccess or MappedIndexedAccessType or ConditionalType or
                InferenceConditionalType => true,
            MappedType mapped => IsGenericMappedTypeForConditionalDeferral(mapped, depth + 1),
            ObjectType { SourceMappedType: { } sourceMapped } =>
                IsGenericMappedTypeForConditionalDeferral(sourceMapped, depth + 1),
            _ => false,
        };
    }

    private static bool IsGenericMappedTypeForConditionalDeferral(MappedType mapped, int depth)
    {
        if (depth > 16)
        {
            return false;
        }

        if (IsGenericIndexTypeForConditionalDeferral(mapped.Constraint, depth + 1))
        {
            return true;
        }

        if (mapped.NameType is null)
        {
            return false;
        }

        var instantiatedNameType = Substitute(
            mapped.NameType,
            TypeMapper.Simple(mapped.Parameter, Materialize(mapped.Constraint)));
        return IsGenericIndexTypeForConditionalDeferral(instantiatedNameType, depth + 1);
    }

    private static bool IsGenericIndexTypeForConditionalDeferral(TsType rawType, int depth)
    {
        if (depth > 16)
        {
            return false;
        }

        var type = Materialize(rawType);
        return type switch
        {
            TypeParameterType or InferTypePlaceholder or KeyOfType => true,
            IndexedAccessType or IntersectionAwareIndexedAccess or MappedIndexedAccessType => true,
            ConditionalType or InferenceConditionalType or DistributedConditionalType => true,
            TemplateLiteralType templateLiteral => !TemplateLiteralTypes.IsPatternLiteralType(templateLiteral),
            TypeResolver.StringMappingType stringMapping => !TemplateLiteralTypes.IsPatternLiteralType(stringMapping),
            NoInferType noInfer => IsGenericIndexTypeForConditionalDeferral(noInfer.Inner, depth + 1),
            UnionType union => union.Types.Any(member => IsGenericIndexTypeForConditionalDeferral(member, depth + 1)),
            IntersectionType intersection => intersection.Types.Any(member => IsGenericIndexTypeForConditionalDeferral(member, depth + 1)),
            _ => false,
        };
    }

    private static TsType? GetConstraintOfIndexTypeForRelation(TsType rawIndexType, int depth)
    {
        if (depth > 6)
        {
            return null;
        }

        var indexType = Materialize(rawIndexType);
        if (indexType is TypeParameterType { ActualConstraint: { } declared } parameter &&
            !ReferenceEquals(declared, parameter))
        {
            return Materialize(declared);
        }

        if (indexType is KeyOfType keyOf)
        {
            return GetBaseConstraintOfTypeForRelation(keyOf) ??
                new UnionType([PrimitiveType.String, PrimitiveType.Number, PrimitiveType.Symbol]);
        }

        return GetBaseConstraintOfTypeForRelation(indexType);
    }

    private static bool RelateSourceIndexedAccessToTarget(
        IndexedAccessType source,
        TsType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        var constraint = GetConstraintOfIndexedAccessForRelation(source);
        if (constraint is not null)
        {
            if (RelateIndexedAccessConstraintToTarget(constraint, target, active, out var constraintFailure))
            {
                return true;
            }

            var outer = Mismatch(source, target);
            failure = constraintFailure is null ? outer : NestFailure(outer, constraintFailure);
            return false;
        }

        if (target is TypeParameterType targetParameter)
        {
            failure = TypeParameterTargetFailure(source, targetParameter, active);
            return false;
        }

        failure = Mismatch(source, target);
        return false;
    }

    // Provenance: pinned typescript-go internal/checker/relater.go
    // structuredTypeRelatedToWorker target TypeFlagsIndexedAccess constraint fallback
    // (3490-3516), internal/checker/checker.go getBaseConstraintOfType /
    // computeBaseConstraint (27551-27724), and getIndexedAccessTypeOrUndefined
    // writing distribution (27098-27118). The helper only computes a fallback for an
    // already-deferred write target; it does not replace the deferred target itself.
    private static bool TryResolveIndexedAccessWriteConstraintForRelation(
        IndexedAccessType access,
        out TsType constraint)
    {
        constraint = null!;
        var baseObjectType = GetBaseConstraintOrTypeForIndexedAccessRelation(access.ObjectType);
        var baseIndexType = GetBaseConstraintOrTypeForIndexedAccessRelation(access.IndexType);
        if (IsGenericObjectTypeForRelation(baseObjectType) ||
            IsGenericIndexTypeForRelation(baseIndexType))
        {
            return false;
        }

        var noIndexSignatures = !ReferenceEquals(
            Materialize(baseObjectType),
            Materialize(access.ObjectType));
        return TryResolveIndexedAccessWriteConstraintForRelation(
            baseObjectType,
            baseIndexType,
            noIndexSignatures,
            out constraint,
            depth: 0);
    }

    private static TsType GetBaseConstraintOrTypeForIndexedAccessRelation(TsType rawType) =>
        GetBaseConstraintForIndexedAccessRelation(rawType) ?? rawType;

    private static TsType? GetBaseConstraintForIndexedAccessRelation(TsType rawType, int depth = 0)
    {
        if (depth > 8)
        {
            return null;
        }

        var type = Materialize(rawType);
        switch (type)
        {
            case TypeParameterType parameter:
                if (parameter.ActualConstraint is null ||
                    ReferenceEquals(parameter.ActualConstraint, parameter))
                {
                    return null;
                }

                return GetBaseConstraintForIndexedAccessRelation(
                    parameter.ActualConstraint,
                    depth + 1);

            case KeyOfType:
                // computeBaseConstraint returns string | number | symbol for a deferred
                // generic keyof index. Concrete keyof types are materialized above.
                return UnionType.CreateFromResolvedTypes(
                    [PrimitiveType.String, PrimitiveType.Number, PrimitiveType.Symbol]);

            case UnionType union:
            {
                var constraints = new TsType[union.Types.Count];
                var different = false;
                for (var i = 0; i < union.Types.Count; i++)
                {
                    var member = union.Types[i];
                    var constraint = GetBaseConstraintForIndexedAccessRelation(member, depth + 1);
                    if (constraint is null)
                    {
                        return null;
                    }

                    constraints[i] = constraint;
                    different |= !IsSameRelationBaseConstraint(member, constraint);
                }

                return different ? UnionType.CreateFromResolvedTypes(constraints) : union;
            }

            case IntersectionType intersection:
            {
                var constraints = new List<TsType>(intersection.Types.Count);
                var different = false;
                foreach (var member in intersection.Types)
                {
                    var constraint = GetBaseConstraintForIndexedAccessRelation(member, depth + 1);
                    if (constraint is null)
                    {
                        different = true;
                        continue;
                    }

                    constraints.Add(constraint);
                    different |= !IsSameRelationBaseConstraint(member, constraint);
                }

                if (constraints.Count == 0)
                {
                    return null;
                }

                if (!different && constraints.Count == intersection.Types.Count)
                {
                    return intersection;
                }

                return IntersectionType.CreateNormalized(constraints);
            }

            default:
                return type;
        }
    }

    internal static TsType ResolveGenericMappedElementAccessForWrite(
        MappedType mapped,
        TsType indexType) =>
        ResolveGenericMappedIndexedAccess(mapped, indexType, markWriteTargets: true);

    private static bool TryResolveGenericMappedSourceForRelation(
        TsType source,
        out TsType resolved)
    {
        resolved = null!;
        if (!TryGetIndexedAccessParts(source, out var objectType, out var indexType))
        {
            return false;
        }

        var mapped = objectType as MappedType ?? Materialize(objectType);
        if (mapped is not MappedType mappedType ||
            !IsGenericMappedAccessShape(mappedType, indexType))
        {
            return false;
        }

        resolved = ResolveGenericMappedIndexedAccess(
            mappedType,
            indexType,
            markWriteTargets: false);
        return !ReferenceEquals(resolved, source);
    }

    private static bool IsGenericMappedAccessShape(MappedType mapped, TsType rawIndexType)
    {
        if (mapped.NameType is not null ||
            mapped.ValueType is null ||
            !IsGenericIndexTypeForRelation(rawIndexType))
        {
            return false;
        }

        return mapped.HomomorphicSource is TypeParameterType ||
            TryGetHomomorphicMappedBase(mapped, out _);
    }

    private static TsType ResolveGenericMappedIndexedAccess(
        MappedType mapped,
        TsType indexType,
        bool markWriteTargets)
    {
        var substituted = Substitute(
            mapped.ValueType ?? PrimitiveType.Any,
            TypeMapper.Simple(mapped.Parameter, indexType));
        var materialized = Materialize(substituted);
        if (markWriteTargets)
        {
            materialized = MarkIndexedAccessWriteTargets(materialized);
        }

        return AddOptionalPropertyUndefined(
            materialized,
            mapped.IsOptional && !mapped.RemoveOptional);
    }

    private static TsType MarkIndexedAccessWriteTargets(TsType type, int depth = 0)
    {
        if (depth > 16)
        {
            return type;
        }

        switch (type)
        {
            case IndexedAccessType indexed:
                return indexed.IsWriteTarget
                    ? indexed
                    : new IndexedAccessType(indexed.ObjectType, indexed.IndexType, isWriteTarget: true);

            case IntersectionAwareIndexedAccess indexed:
                // Generic mapped templates resolve T[P] syntax to the intersection-aware
                // wrapper even when T is a plain type parameter. Writing needs the deferred
                // indexed target branch to enforce the base write constraint.
                return new IndexedAccessType(
                    indexed.ObjectType,
                    indexed.IndexType,
                    isWriteTarget: true);

            case UnionType union:
            {
                var members = new TsType[union.Types.Count];
                var changed = false;
                for (var i = 0; i < members.Length; i++)
                {
                    members[i] = MarkIndexedAccessWriteTargets(union.Types[i], depth + 1);
                    changed |= !ReferenceEquals(members[i], union.Types[i]);
                }

                if (!changed)
                {
                    return union;
                }

                var markedUnion = UnionType.CreateFromResolvedTypes(members);
                markedUnion.AliasDisplayName = union.AliasDisplayName;
                return markedUnion;
            }

            case IntersectionType intersection:
            {
                var members = new TsType[intersection.Types.Count];
                var changed = false;
                for (var i = 0; i < members.Length; i++)
                {
                    members[i] = MarkIndexedAccessWriteTargets(intersection.Types[i], depth + 1);
                    changed |= !ReferenceEquals(members[i], intersection.Types[i]);
                }

                if (!changed)
                {
                    return intersection;
                }

                var markedIntersection = IntersectionType.CreateNormalized(members);
                if (markedIntersection is IntersectionType markedIntersectionType)
                {
                    markedIntersectionType.AliasDisplayName = intersection.AliasDisplayName;
                }

                return markedIntersection;
            }

            default:
                return type;
        }
    }

    private static bool IsSameRelationBaseConstraint(TsType original, TsType constraint)
    {
        var materializedOriginal = Materialize(original);
        var materializedConstraint = Materialize(constraint);
        return ReferenceEquals(materializedOriginal, materializedConstraint) ||
            AreStructurallyEquivalent(materializedOriginal, materializedConstraint);
    }

    private static bool IsGenericObjectTypeForRelation(TsType rawType, int depth = 0)
    {
        if (depth > 8)
        {
            return true;
        }

        return Materialize(rawType) switch
        {
            TypeParameterType or DeferredType => true,
            UnionType union => union.Types.Any(member =>
                IsGenericObjectTypeForRelation(member, depth + 1)),
            IntersectionType intersection => intersection.Types.Any(member =>
                IsGenericObjectTypeForRelation(member, depth + 1)),
            _ => false,
        };
    }

    private static bool IsGenericIndexTypeForRelation(TsType rawType, int depth = 0)
    {
        if (depth > 8)
        {
            return true;
        }

        return Materialize(rawType) switch
        {
            TypeParameterType or KeyOfType or DeferredType => true,
            TypeResolver.StringMappingType stringMapping => !TemplateLiteralTypes.IsPatternLiteralType(stringMapping),
            UnionType union => union.Types.Any(member =>
                IsGenericIndexTypeForRelation(member, depth + 1)),
            IntersectionType intersection => intersection.Types.Any(member =>
                IsGenericIndexTypeForRelation(member, depth + 1)),
            _ => false,
        };
    }

    private static bool TryResolveIndexedAccessWriteConstraintForRelation(
        TsType rawBaseType,
        TsType rawIndexType,
        bool noIndexSignatures,
        out TsType constraint,
        int depth)
    {
        constraint = null!;
        if (depth > 8)
        {
            return false;
        }

        var baseType = Materialize(rawBaseType);
        var indexType = Materialize(rawIndexType);
        if (indexType is UnionType indexUnion)
        {
            if (indexUnion.Types.Count == 0)
            {
                return false;
            }

            var constraints = new List<TsType>(indexUnion.Types.Count);
            foreach (var member in indexUnion.Types)
            {
                if (!TryResolveIndexedAccessWriteConstraintForRelation(
                        baseType,
                        member,
                        noIndexSignatures,
                        out var memberConstraint,
                        depth + 1))
                {
                    return false;
                }

                constraints.Add(memberConstraint);
            }

            // A writing union index intersects the selected property write types.
            constraint = IntersectionType.CreateNormalized(constraints);
            return true;
        }

        if (baseType is UnionType baseUnion)
        {
            if (baseUnion.Types.Count == 0)
            {
                return false;
            }

            var constraints = new List<TsType>(baseUnion.Types.Count);
            foreach (var member in baseUnion.Types)
            {
                if (!TryResolveIndexedAccessWriteConstraintForRelation(
                        member,
                        indexType,
                        noIndexSignatures,
                        out var memberConstraint,
                        depth + 1))
                {
                    return false;
                }

                constraints.Add(memberConstraint);
            }

            // Writing distributes over a union object and intersects the member writes.
            constraint = IntersectionType.CreateNormalized(constraints);
            return true;
        }

        if (baseType is IntersectionType baseIntersection)
        {
            if (baseIntersection.Types.Count == 0)
            {
                return false;
            }

            var constraints = new List<TsType>(baseIntersection.Types.Count);
            foreach (var member in baseIntersection.Types)
            {
                if (!TryResolveIndexedAccessWriteConstraintForRelation(
                        member,
                        indexType,
                        noIndexSignatures,
                        out var memberConstraint,
                        depth + 1))
                {
                    return false;
                }

                constraints.Add(memberConstraint);
            }

            // The pinned checker distributes a writing indexed access over an
            // intersection as well, so every member must provide a write type.
            constraint = IntersectionType.CreateNormalized(constraints);
            return true;
        }

        if (baseType is ArrayType arrayType)
        {
            if (IsApplicableIndexType(indexType, PrimitiveType.Number))
            {
                constraint = arrayType.ElementType;
                return true;
            }

            if (TypeOperations.TryGetLiteralKey(indexType, out var arrayKey) && arrayKey == "length")
            {
                constraint = PrimitiveType.Number;
                return true;
            }

            return false;
        }

        if (baseType is TupleType tupleType)
        {
            if (TypeOperations.TryGetLiteralKey(indexType, out var tupleKey))
            {
                if (tupleKey == "length")
                {
                    constraint = PrimitiveType.Number;
                    return true;
                }

                if (TryGetNumericPropertyIndex(tupleKey, out var tupleIndex))
                {
                    if (tupleIndex >= 0 && tupleIndex < tupleType.ElementTypes.Count)
                    {
                        var elementType = tupleType.IsOptionalElement(tupleIndex) &&
                            tupleType.DeclaredElementTypes is { } declaredElements &&
                            tupleIndex < declaredElements.Count
                            ? declaredElements[tupleIndex]
                            : tupleType.ElementTypes[tupleIndex];
                        if (tupleType.IsRestElement(tupleIndex))
                        {
                            elementType = ProjectTupleRestCarrierElementType(elementType);
                        }

                        constraint = GetOptionalPropertyWriteType(
                            elementType,
                            tupleType.IsOptionalElement(tupleIndex));
                        return true;
                    }

                    for (var i = tupleType.ElementTypes.Count - 1; i >= 0; i--)
                    {
                        if (!tupleType.IsRestElement(i))
                        {
                            continue;
                        }

                        constraint = ProjectTupleRestCarrierElementType(tupleType.ElementTypes[i]);
                        return true;
                    }

                    constraint = PrimitiveType.Undefined;
                    return true;
                }
            }

            if (!IsApplicableIndexType(indexType, PrimitiveType.Number))
            {
                return false;
            }

            var tupleMembers = new List<TsType>(tupleType.ElementTypes.Count);
            for (var i = 0; i < tupleType.ElementTypes.Count; i++)
            {
                var elementType = tupleType.ElementTypes[i];
                if (tupleType.IsRestElement(i))
                {
                    elementType = ProjectTupleRestCarrierElementType(elementType);
                }

                tupleMembers.Add(elementType);
            }

            constraint = tupleMembers.Count == 0
                ? PrimitiveType.Never
                : tupleMembers.Count == 1
                    ? tupleMembers[0]
                    : UnionType.CreateFromResolvedTypes(tupleMembers.ToArray());
            return true;
        }

        TsPropertyKey? indexedPropertyKey = null;
        if (TsPropertyKey.TryFromType(indexType, out var typedIndexKey))
        {
            indexedPropertyKey = typedIndexKey;
        }
        else if (TypeOperations.TryGetLiteralKey(indexType, out var literalKeyName))
        {
            indexedPropertyKey = TsPropertyKey.Named(literalKeyName);
        }

        if (indexedPropertyKey is { } propertyKey)
        {
            switch (baseType)
            {
                case ObjectType objectType:
                    if (objectType.GetProperty(propertyKey) is { } property)
                    {
                        constraint = GetIndexedAccessWritePropertyType(property);
                        return true;
                    }

                    break;

                case MappedType mappedType when propertyKey.Kind == TsPropertyKeyKind.String:
                    if (TypeOperations.TryResolveMappedProperty(mappedType, propertyKey.Value, out var mappedProperty))
                    {
                        constraint = GetIndexedAccessWritePropertyType(mappedProperty);
                        return true;
                    }

                    break;
            }
        }

        if (baseType is ObjectType indexableObject &&
            FindApplicableIndexSignature(indexableObject.IndexSignatures, indexType) is { } signature)
        {
            if (noIndexSignatures &&
                Materialize(signature.KeyType) is not PrimitiveType { DisplayName: "number" })
            {
                return false;
            }

            constraint = signature.ValueType;
            return true;
        }

        return false;
    }

    private static TsType GetIndexedAccessWritePropertyType(TsProperty property)
    {
        var declaredType = Materialize(property.WriteType ?? property.Type);
        return GetOptionalPropertyWriteType(declaredType, property.IsOptional);
    }

    private static bool RelateIndexedAccessConstraintToTarget(
        TsType constraint,
        TsType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        if (constraint is UnionType union)
        {
            foreach (var member in union.Types)
            {
                if (!IsAssignableTo(member, target, active, out var memberFailure))
                {
                    var outer = Mismatch(constraint, target);
                    failure = memberFailure is null ? outer : NestFailure(outer, memberFailure);
                    return false;
                }
            }

            return true;
        }

        if (IsAssignableTo(constraint, target, active, out var singleFailure))
        {
            return true;
        }

        failure = singleFailure;
        return false;
    }

    private static bool RelateIndexedAccessParts(
        TsType sourceDisplay,
        TsType targetDisplay,
        TsType sourceObject,
        TsType sourceIndex,
        TsType targetObject,
        TsType targetIndex,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        if (TryResolveMappedPropertyType(sourceObject, sourceIndex, out var sourceResolved) &&
            TryResolveMappedPropertyType(targetObject, targetIndex, out var targetResolved))
        {
            if (IsAssignableTo(sourceResolved, targetResolved, active, out var propertyFailure))
            {
                return true;
            }

            failure = propertyFailure is null
                ? Mismatch(sourceDisplay, targetDisplay)
                : NestFailure(Mismatch(sourceDisplay, targetDisplay), propertyFailure);
            return false;
        }

        if (TryResolveIndexedAccessThroughConstraint(sourceObject, sourceIndex, out sourceResolved) &&
            TryResolveIndexedAccessThroughConstraint(targetObject, targetIndex, out targetResolved))
        {
            if (IsAssignableTo(sourceResolved, targetResolved, active, out var constraintPropertyFailure))
            {
                return true;
            }

            failure = constraintPropertyFailure is null
                ? Mismatch(sourceDisplay, targetDisplay)
                : NestFailure(Mismatch(sourceDisplay, targetDisplay), constraintPropertyFailure);
            return false;
        }

        if (!IsAssignableTo(sourceIndex, targetIndex, active, out var indexFailure))
        {
            failure = indexFailure is null
                ? Mismatch(sourceDisplay, targetDisplay)
                : NestFailure(Mismatch(sourceDisplay, targetDisplay), indexFailure);
            return false;
        }

        if (!IsAssignableTo(sourceObject, targetObject, active, out var objectFailure))
        {
            failure = objectFailure is null
                ? Mismatch(sourceDisplay, targetDisplay)
                : NestFailure(Mismatch(sourceDisplay, targetDisplay), objectFailure);
            return false;
        }

        return true;
    }

    private static bool TryResolveIndexedAccessThroughConstraint(
        TsType rawObject,
        TsType index,
        out TsType resolved)
    {
        resolved = null!;
        if (rawObject is not TypeParameterType parameter ||
            ReferenceEquals(parameter.Identity, TypeResolver.ThisTypeIdentity) ||
            GetBaseConstraintOfTypeForRelation(parameter) is not { } constraint)
        {
            return false;
        }

        var candidate = TypeOperations.ResolveIndexedAccess(new IndexedAccessType(constraint, index));
        if (candidate is null)
        {
            return false;
        }

        resolved = Materialize(candidate);
        return resolved is not DeferredType;
    }

    [ThreadStatic]
    private static HashSet<(TsType Object, TsType Index)>? t_mappedPropertyActive;

    /// <summary>
    /// Mirrors upstream <c>getIndexedAccessType</c>'s per-property projection for homomorphic
    /// mapped types. Materializing the whole mapped type is blocked when an unrelated member of
    /// the source interface still contains <c>this</c> or a type parameter, so a known literal
    /// key is resolved directly through the mapped type's value template.
    /// </summary>
    private static bool TryResolveMappedPropertyType(TsType rawObject, TsType rawIndex, out TsType resolved)
    {
        resolved = null!;
        var mapped = rawObject is MappedType ? rawObject : Materialize(rawObject);
        if (mapped is not MappedType { NameType: null, Constraint: KeyOfType keyOf } mappedType)
        {
            return false;
        }

        var index = rawIndex is DeferredType ? Materialize(rawIndex) : rawIndex;
        if (index is DeferredType)
        {
            return false;
        }

        if (!TsPropertyKey.TryFromType(index, out var propertyKey))
        {
            if (!TypeOperations.TryGetLiteralKey(index, out var keyName))
            {
                return false;
            }

            propertyKey = TsPropertyKey.Named(keyName);
        }

        var source = keyOf.Target is ObjectType targetObject ? targetObject : Materialize(keyOf.Target);
        if (source is not ObjectType sourceObject)
        {
            return false;
        }

        var hasProperty = sourceObject.GetProperty(propertyKey) is not null;
        if (!hasProperty && sourceObject.GetIndexValueType(PrimitiveType.String) is null)
        {
            return false;
        }

        var active = t_mappedPropertyActive ??= [];
        if (!active.Add((rawObject, rawIndex)))
        {
            return false;
        }

        try
        {
            var valueType = mappedType.ValueType ?? PrimitiveType.Any;
            // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
            // internal/checker/checker.go instantiateMappedTypeTemplate appends the mapped
            // parameter to the active mapper before instantiating the template.
            var templateMapper = TypeMapper.Simple(mappedType.Parameter, index);
            var substituted = Substitute(
                valueType,
                templateMapper);
            var result = Materialize(substituted);
            if (result is DeferredType)
            {
                return false;
            }

            resolved = AddOptionalPropertyUndefinedForRelation(
                result,
                mappedType.IsOptional && !mappedType.RemoveOptional);
            return true;
        }
        finally
        {
            active.Remove((rawObject, rawIndex));
        }
    }

    /// <summary>
    /// Upstream relates <c>unknown</c> to a deferred conditional through its constraint and
    /// possible branches. The bootstrap checker leaves a conditional deferred when its check
    /// type is a type parameter, so evaluate the branches for the parameter's actual constraint
    /// (distributing over a union constraint) instead of rejecting every deferred conditional.
    /// </summary>
    [ThreadStatic]
    private static HashSet<ConditionalType>? t_conditionalUnknownActive;

    private static bool ConditionalAcceptsUnknown(ConditionalType conditional, int depth = 0)
    {
        if (depth > 8)
        {
            return true;
        }

        var active = t_conditionalUnknownActive ??= new HashSet<ConditionalType>(ReferenceEqualityComparer.Instance);
        if (!active.Add(conditional))
        {
            return true;
        }

        try
        {
            return ConditionalAcceptsUnknownCore(conditional, depth);
        }
        finally
        {
            active.Remove(conditional);
        }
    }

    private static bool ConditionalAcceptsUnknownCore(ConditionalType conditional, int depth)
    {

        if (conditional.CheckType is not TypeParameterType checkParameter)
        {
            return false;
        }

        TsType constraint;
        if (TypeMapper.IsThisTypeParameter(checkParameter))
        {
            constraint = PrimitiveType.Unknown;
        }
        else if (checkParameter.ActualConstraint is { } actualConstraint)
        {
            constraint = Materialize(actualConstraint);
            if (constraint is DeferredType)
            {
                return true;
            }
        }
        else
        {
            return false;
        }

        if (conditional.CheckParameterIdentity is not null && constraint is UnionType unionConstraint)
        {
            return unionConstraint.Types.Any(candidate =>
                ConditionalCandidateAcceptsUnknown(conditional, checkParameter, candidate, depth + 1));
        }

        return ConditionalCandidateAcceptsUnknown(conditional, checkParameter, constraint, depth + 1);
    }

    private static bool ConditionalCandidateAcceptsUnknown(
        ConditionalType conditional,
        TypeParameterType checkParameter,
        TsType candidate,
        int depth)
    {
        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go getConditionalType prepends the checked type parameter
        // to the conditional mapper before instantiating each branch.
        var mapper = TypeMapper.Simple(checkParameter, candidate);
        var extendsType = Materialize(Substitute(conditional.ExtendsType, mapper));
        if (extendsType is DeferredType)
        {
            return true;
        }

        var branch = IsAssignableTo(candidate, extendsType)
            ? Substitute(conditional.TrueType, mapper)
            : Substitute(conditional.FalseType, mapper);
        return BranchAcceptsUnknown(branch, depth);
    }

    private static bool BranchAcceptsUnknown(TsType type, int depth)
    {
        if (depth > 8)
        {
            return true;
        }

        var materialized = Materialize(type);
        if (materialized.IsAny || materialized is PrimitiveType { DisplayName: "unknown" or "any" })
        {
            return true;
        }

        if (materialized is UnionType union)
        {
            return union.Types.Any(member => BranchAcceptsUnknown(member, depth + 1));
        }

        if (materialized is DistributedConditionalType distributed)
        {
            return distributed.Branches.Any(branch => BranchAcceptsUnknown(branch, depth + 1));
        }

        if (materialized is ConditionalType conditional)
        {
            return ConditionalAcceptsUnknown(conditional, depth + 1);
        }

        if (materialized is IndexedAccessType indexed &&
            TryResolveMappedPropertyType(indexed.ObjectType, indexed.IndexType, out var indexedResolved))
        {
            return BranchAcceptsUnknown(indexedResolved, depth + 1);
        }

        if (materialized is IntersectionAwareIndexedAccess intersection &&
            TryResolveMappedPropertyType(intersection.ObjectType, intersection.IndexType, out var intersectionResolved))
        {
            return BranchAcceptsUnknown(intersectionResolved, depth + 1);
        }

        return materialized is DeferredType;
    }

    private static RelationFailure NestFailure(RelationFailure outer, RelationFailure inner) =>
        new(
            outer.Message,
            new[] { "  " + inner.Message }.Concat(inner.Chain.Select(static line => "  " + line)).ToArray(),
            outer.PreferredCode);

    private static RelationFailure MappedAccessFailure(
        MappedIndexedAccessType source,
        TsType target,
        string targetDisplay,
        string? outerDisplay = null)
    {
        var outer = $"Type '{outerDisplay ?? source.DisplayName}' is not assignable to type '{targetDisplay}'.";
        var chain = new List<string>
        {
            $"  Type '{source.ApparentDisplayName}' is not assignable to type '{targetDisplay}'.",
        };
        if (source.ReducedDisplayName is { } reduced)
        {
            chain.Add($"    Type '{reduced}' is not assignable to type '{targetDisplay}'.");
        }

        return new RelationFailure(outer, chain, target is LiteralType ? 2322 : null);
    }

    private static bool IsDefinitelyNonNullable(TsType rawType)
    {
        var type = MaterializeIfDeferred(rawType);
        return type switch
        {
            PrimitiveType { DisplayName: "string" or "number" or "bigint" or "boolean" or "symbol" or "object" } => true,
            LiteralType => true,
            EnumType => true,
            TemplateLiteralType or TypeResolver.StringMappingType => true,
            ArrayType or TupleType or ObjectType or FunctionType or ConstructorType => true,
            _ => false,
        };
    }

    private static int CountNonNullableUnionConstituents(
        TsType rawType,
        ref TsType? onlyConstituent,
        int depth = 0)
    {
        if (depth > 16)
        {
            return 2;
        }

        var type = MaterializeIfDeferred(rawType);
        if (type is PrimitiveType { DisplayName: "null" or "undefined" })
        {
            return 0;
        }

        if (type is UnionType union)
        {
            var count = 0;
            foreach (var member in union.Types)
            {
                count += CountNonNullableUnionConstituents(member, ref onlyConstituent, depth + 1);
                if (count > 1)
                {
                    return 2;
                }
            }

            return count;
        }

        onlyConstituent ??= type;
        return 1;
    }

    private static RelationFailure WrapIntersectionFailure(TsType source, TsType target, RelationFailure itemFailure)
    {
        var outer = Mismatch(source, target);
        var chain = new List<string>();
        if (itemFailure.PreferredCode is 2739 or 2740 or 2741 || !itemFailure.Message.StartsWith("Type '", StringComparison.Ordinal))
        {
            chain.Add("  " + itemFailure.Message);
            chain.AddRange(itemFailure.Chain.Select(static line => "  " + line));
        }
        else if (itemFailure.Chain.Count > 0)
        {
            chain.AddRange(itemFailure.Chain);
        }
        else
        {
            chain.Add("  " + itemFailure.Message);
        }

        return new RelationFailure(outer.Message, chain, 2322);
    }

    private static RelationFailure ArrayFailure(TsType source, TsType target, RelationFailure? elementFailure)
    {
        var fail = Mismatch(source, target);
        if (elementFailure is null)
        {
            return fail;
        }

        if (elementFailure.PreferredCode == 2741 && elementFailure.Chain.Count == 0)
        {
            // The pinned relater reports a missing object property directly beneath the array
            // mismatch rather than wrapping it in an extra "Type 'A' is not assignable" line.
            return new RelationFailure(fail.Message, ["  " + elementFailure.Message]);
        }

        return new RelationFailure(
            fail.Message,
            new[] { "  " + elementFailure.Message }.Concat(elementFailure.Chain.Select(static line => "  " + line)).ToArray(),
            fail.PreferredCode);
    }

    private static bool IsObjectAssignableToDiscriminatedUnion(
        ObjectType source,
        UnionType targetUnion,
        HashSet<ComparisonPair> active)
    {
        if (targetUnion.Types.Count < 2 || targetUnion.Types.Any(static member => member is not ObjectType))
        {
            return false;
        }

        var targets = targetUnion.Types.Cast<ObjectType>().ToArray();
        var bindSourceThis = CanBindReceiverThis(source);
        foreach (var sourceProperty in source.Properties)
        {
            var sourcePropertyType = Materialize(GetRelationPropertyType(source, sourceProperty, bindSourceThis));
            if (sourcePropertyType is not UnionType sourceLiteralUnion ||
                sourceLiteralUnion.Types.Count < 2 ||
                sourceLiteralUnion.Types.Any(static member => member is not LiteralType))
            {
                continue;
            }

            var targetProperties = new TsProperty?[targets.Length];
            var usable = true;
            for (var i = 0; i < targets.Length; i++)
            {
                targetProperties[i] = targets[i].Properties.FirstOrDefault(property => property.Key == sourceProperty.Key);
                if (targetProperties[i] is null)
                {
                    usable = false;
                    break;
                }
            }

            if (!usable)
            {
                continue;
            }

            var branches = new List<(LiteralType Literal, List<ObjectType> Matches)>();
            foreach (var literal in sourceLiteralUnion.Types.Cast<LiteralType>())
            {
                var matches = new List<ObjectType>();
                for (var i = 0; i < targets.Length; i++)
                {
                    if (IsAssignableTo(
                            literal,
                            GetRelationPropertyType(targets[i], targetProperties[i]!, CanBindReceiverThis(targets[i])),
                            active,
                            out _))
                    {
                        matches.Add(targets[i]);
                    }
                }

                if (matches.Count == 0)
                {
                    branches = null;
                    break;
                }

                branches.Add((literal, matches));
            }

            if (branches is null)
            {
                continue;
            }

            var allMatched = true;
            foreach (var (literal, matches) in branches)
            {
                var narrowedProperties = source.Properties
                    .Select(property => property.Key == sourceProperty.Key
                        ? property with { Type = literal }
                        : property with { Type = GetRelationPropertyType(source, property, bindSourceThis) })
                    .ToArray();
                var narrowed = new ObjectType(
                    source.Name,
                    () => narrowedProperties,
                    source.TypeArguments,
                    source.IndexValueType,
                    source.ConstructSignatures,
                    source.CallSignatures,
                    source.ArrayElementType,
                    source.IsArrayDerived,
                    source.AliasDisplayName,
                    source.IndexSignatures)
                {
                    IsClassConstructorValue = source.IsClassConstructorValue,
                    InstantiationKeyIdentity = source.InstantiationKeyIdentity,
                };
                if (!matches.Any(candidate => IsAssignableTo(narrowed, candidate, active, out _)))
                {
                    allMatched = false;
                    break;
                }
            }

            if (allMatched)
            {
                return true;
            }
        }

        return false;
    }

    private static readonly Dictionary<object, TsType> ThisIdentityProbe =
        new(ReferenceEqualityComparer.Instance) { [TypeResolver.ThisTypeIdentity] = PrimitiveType.Any };

    [ThreadStatic]
    private static HashSet<TsType>? t_thisIdentityProbeActive;

    private static bool ContainsThisTypeIdentity(TsType type)
    {
        if (type is PrimitiveType or LiteralType or EnumType or OpaqueType or ErrorType or InferTypePlaceholder)
        {
            return false;
        }

        if (type is TypeParameterType parameter)
        {
            return TypeMapper.IsThisTypeParameter(parameter);
        }

        var active = t_thisIdentityProbeActive ??= new HashSet<TsType>(TypeIdentityComparer.Instance);
        return TypeSubstitutionHelpers.ContainsIdentity(type, ThisIdentityProbe, active, 0);
    }

    /// <summary>
    /// A free <c>this</c> in an object's type arguments belongs to an enclosing class or method
    /// context (for example <c>OK&lt;this["_output"]&gt;</c> in a method body), not to the
    /// instantiated object itself. The C# model uses one synthetic <c>this</c> identity, so binding
    /// such an object's members to itself would retarget the enclosing receiver incorrectly.
    /// </summary>
    private static bool HasFreeThisTypeArgument(ObjectType type)
    {
        if (type.GenericArguments is { Count: > 0 } genericArguments &&
            genericArguments.Any(ContainsThisTypeIdentity))
        {
            return true;
        }

        return type.TypeArguments is { Count: > 0 } typeArguments &&
            typeArguments.Values.Any(ContainsThisTypeIdentity);
    }

    private static bool CanBindReceiverThis(ObjectType receiver)
    {
        var state = receiver.RelationThisBindState;
        if (state != 0)
        {
            return state == 2;
        }

        var bind = receiver.Name is not null &&
            !receiver.IsSyntheticOverloadHolder &&
            !HasFreeThisTypeArgument(receiver);
        receiver.RelationThisBindState = (sbyte)(bind ? 2 : 1);
        return bind;
    }

    /// <summary>
    /// The C# type model has one synthetic <c>this</c> identity. Indexed accesses such as
    /// <c>this["Out1"]</c> resolved from another named interface (for example fp-ts's
    /// <c>EitherTypeLambda.type</c> used through <c>Kind&lt;F, ...&gt;</c>) retain that interface's
    /// receiver, not the receiver of the member currently being related. Keep those accesses
    /// opaque to relation-time <c>this</c> substitution so they continue through the deferred
    /// relation path instead of being retargeted to the enclosing member's owner.
    /// </summary>
    [ThreadStatic]
    private static HashSet<TsType>? t_thisOutsideIndexedActive;

    private static bool HasThisOutsideIndexedAccess(TsType rawType)
    {
        if (rawType is PrimitiveType or LiteralType or EnumType or OpaqueType or ErrorType or InferTypePlaceholder)
        {
            return false;
        }

        if (rawType is TypeParameterType parameter)
        {
            return TypeMapper.IsThisTypeParameter(parameter);
        }

        if (rawType is IndexedAccessType or IntersectionAwareIndexedAccess or MappedIndexedAccessType)
        {
            return false;
        }

        var active = t_thisOutsideIndexedActive ??= new HashSet<TsType>(TypeIdentityComparer.Instance);
        return HasThisOutsideIndexedAccessCore(rawType, active, 0);
    }

    private static bool HasThisOutsideIndexedAccessCore(
        TsType rawType,
        HashSet<TsType> active,
        int depth)
    {
        if (depth > 16)
        {
            return false;
        }

        if (rawType is TypeParameterType parameter)
        {
            return TypeMapper.IsThisTypeParameter(parameter);
        }

        if (rawType is PrimitiveType or LiteralType or EnumType or OpaqueType or ErrorType or InferTypePlaceholder or
            IndexedAccessType or IntersectionAwareIndexedAccess or MappedIndexedAccessType)
        {
            return false;
        }

        if (!active.Add(rawType))
        {
            return false;
        }

        try
        {
            if (rawType.InstantiationIdentity is { } instantiationIdentity &&
                HasThisOutsideIndexedAccessInTypes(instantiationIdentity.Arguments, active, depth))
            {
                return true;
            }

            return rawType switch
            {
                NoInferType noInfer =>
                    HasThisOutsideIndexedAccessCore(noInfer.Inner, active, depth + 1),
                NamedObjectReference reference =>
                    HasThisOutsideIndexedAccessCore(reference.Target, active, depth + 1),
                DeferredTypeReference reference =>
                    HasThisOutsideIndexedAccessCore(reference.Target, active, depth + 1),
                KeyOfType keyOf =>
                    HasThisOutsideIndexedAccessCore(keyOf.Target, active, depth + 1),
                ConditionalType conditional =>
                    HasThisOutsideIndexedAccessCore(conditional.CheckType, active, depth + 1) ||
                    HasThisOutsideIndexedAccessCore(conditional.ExtendsType, active, depth + 1) ||
                    (conditional.ResolvedTrueType is { } resolvedTrue &&
                        HasThisOutsideIndexedAccessCore(resolvedTrue, active, depth + 1)) ||
                    (conditional.ResolvedFalseType is { } resolvedFalse &&
                        HasThisOutsideIndexedAccessCore(resolvedFalse, active, depth + 1)),
                DistributedConditionalType distributed =>
                    HasThisOutsideIndexedAccessInTypes(distributed.Branches, active, depth),
                InferenceConditionalType inferenceConditional =>
                    HasThisOutsideIndexedAccessCore(inferenceConditional.CheckType, active, depth + 1) ||
                    HasThisOutsideIndexedAccessCore(inferenceConditional.ExtendsType, active, depth + 1) ||
                    HasThisOutsideIndexedAccessInValues(inferenceConditional.Environment.Values, active, depth),
                MappedType mapped =>
                    HasThisOutsideIndexedAccessCore(mapped.Constraint, active, depth + 1) ||
                    (mapped.NameType is not null &&
                        HasThisOutsideIndexedAccessCore(mapped.NameType, active, depth + 1)) ||
                    (mapped.ValueType is not null &&
                        HasThisOutsideIndexedAccessCore(mapped.ValueType, active, depth + 1)) ||
                    (mapped.HomomorphicSource is not null &&
                        HasThisOutsideIndexedAccessCore(mapped.HomomorphicSource, active, depth + 1)) ||
                    (mapped.HomomorphicConstraint is not null &&
                        HasThisOutsideIndexedAccessCore(mapped.HomomorphicConstraint, active, depth + 1)),
                TypeAliasReference aliasReference =>
                    HasThisOutsideIndexedAccessInTypes(aliasReference.Arguments, active, depth),
                ArrayType array =>
                    HasThisOutsideIndexedAccessCore(array.ElementType, active, depth + 1),
                TupleType tuple =>
                    HasThisOutsideIndexedAccessInTypes(tuple.ElementTypes, active, depth),
                UnionType union =>
                    HasThisOutsideIndexedAccessInTypes(union.Types, active, depth),
                IntersectionType intersection =>
                    HasThisOutsideIndexedAccessInTypes(intersection.Types, active, depth),
                FunctionType function =>
                    HasThisOutsideIndexedAccessCore(function.ReturnType, active, depth + 1) ||
                    HasThisOutsideIndexedAccessInParameters(function.Parameters, active, depth) ||
                    (function.ContextualThisType is not null &&
                        HasThisOutsideIndexedAccessCore(function.ContextualThisType, active, depth + 1)) ||
                    (function.TypePredicate is { } predicate &&
                        HasThisOutsideIndexedAccessCore(predicate.AssertedType, active, depth + 1)),
                ConstructorType constructor =>
                    HasThisOutsideIndexedAccessCore(constructor.InstanceType, active, depth + 1) ||
                    HasThisOutsideIndexedAccessInParameters(constructor.Parameters, active, depth),
                ObjectType obj =>
                    obj.GenericArguments is { Count: > 0 } genericArguments
                        ? HasThisOutsideIndexedAccessInTypes(genericArguments, active, depth)
                        : obj.TypeArguments is { Count: > 0 } typeArguments
                            ? HasThisOutsideIndexedAccessInValues(typeArguments.Values, active, depth)
                            : (obj.Name is null || obj.IsSyntheticOverloadHolder) &&
                                (HasThisOutsideIndexedAccessInProperties(obj.Properties, active, depth) ||
                                 HasThisOutsideIndexedAccessInIndexSignatures(obj.IndexSignatures, active, depth) ||
                                 HasThisOutsideIndexedAccessInCallSignatures(obj.CallSignatures, active, depth) ||
                                 HasThisOutsideIndexedAccessInConstructSignatures(
                                     obj.ConstructSignatures,
                                     active,
                                     depth)),
                _ => false,
            };
        }
        finally
        {
            active.Remove(rawType);
        }
    }

    private static bool HasThisOutsideIndexedAccessInTypes(
        IReadOnlyList<TsType> types,
        HashSet<TsType> active,
        int depth)
    {
        for (var i = 0; i < types.Count; i++)
        {
            if (HasThisOutsideIndexedAccessCore(types[i], active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasThisOutsideIndexedAccessInValues(
        IEnumerable<TsType> types,
        HashSet<TsType> active,
        int depth)
    {
        foreach (var type in types)
        {
            if (HasThisOutsideIndexedAccessCore(type, active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasThisOutsideIndexedAccessInParameters(
        IReadOnlyList<ParameterType> parameters,
        HashSet<TsType> active,
        int depth)
    {
        for (var i = 0; i < parameters.Count; i++)
        {
            if (HasThisOutsideIndexedAccessCore(parameters[i].Type, active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasThisOutsideIndexedAccessInProperties(
        IReadOnlyList<TsProperty> properties,
        HashSet<TsType> active,
        int depth)
    {
        for (var i = 0; i < properties.Count; i++)
        {
            if (HasThisOutsideIndexedAccessCore(properties[i].Type, active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasThisOutsideIndexedAccessInIndexSignatures(
        IReadOnlyList<IndexSignatureType> signatures,
        HashSet<TsType> active,
        int depth)
    {
        for (var i = 0; i < signatures.Count; i++)
        {
            if (HasThisOutsideIndexedAccessCore(signatures[i].ValueType, active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasThisOutsideIndexedAccessInCallSignatures(
        IReadOnlyList<FunctionType> signatures,
        HashSet<TsType> active,
        int depth)
    {
        for (var i = 0; i < signatures.Count; i++)
        {
            var signature = signatures[i];
            if (HasThisOutsideIndexedAccessCore(signature.ReturnType, active, depth + 1) ||
                HasThisOutsideIndexedAccessInParameters(signature.Parameters, active, depth) ||
                (signature.ContextualThisType is not null &&
                 HasThisOutsideIndexedAccessCore(signature.ContextualThisType, active, depth + 1)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasThisOutsideIndexedAccessInConstructSignatures(
        IReadOnlyList<ConstructorType> signatures,
        HashSet<TsType> active,
        int depth)
    {
        for (var i = 0; i < signatures.Count; i++)
        {
            var signature = signatures[i];
            if (HasThisOutsideIndexedAccessCore(signature.InstanceType, active, depth + 1) ||
                HasThisOutsideIndexedAccessInParameters(signature.Parameters, active, depth))
            {
                return true;
            }
        }

        return false;
    }

    private static TsType BindMemberThis(TsType type, ObjectType receiver, bool bind) =>
        bind && HasThisOutsideIndexedAccess(type) ? SubstituteThisAfterProbe(type, receiver) : type;

    private static TsType GetRelationPropertyType(
        ObjectType owner,
        TsProperty property,
        bool bind,
        bool cacheUnbound = false)
    {
        if (!bind)
        {
            return property.Type;
        }

        var cache = owner.RelationBoundPropertyTypes;
        if (cache is not null && cache.TryGetValue(property.Name, out var cached))
        {
            return cached;
        }

        var hasThis = HasThisOutsideIndexedAccess(property.Type);
        if (!hasThis && !cacheUnbound)
        {
            return property.Type;
        }

        cache ??= owner.RelationBoundPropertyTypes ??=
            new Dictionary<string, TsType>(StringComparer.Ordinal);
        var bound = hasThis ? SubstituteThisAfterProbe(property.Type, owner) : property.Type;
        cache[property.Name] = bound;
        return bound;
    }

    /// <summary>
    /// Materializes an object type's relation-layer mutable caches while the caller holds the
    /// serialized parallel-preparation lock. Parallel module checking must only read these
    /// fields afterwards; warming a target with no matching properties does not populate them.
    /// </summary>
    internal static void PrepareSharedObjectTypeForParallelRelation(ObjectType owner)
    {
        var bind = CanBindReceiverThis(owner);
        foreach (var property in owner.Properties)
        {
            _ = GetRelationPropertyType(owner, property, bind, cacheUnbound: true);
        }
    }

    private static ObjectType CreateFunctionLikeRelationView(FunctionType? function, ConstructorType? constructor)
    {
        var view = new ObjectType(
            null,
            constructSignatures: constructor is null ? null : [constructor],
            callSignatures: function is null ? null : [function]);
        if (constructor is not null)
        {
            view.AliasDisplayName = FormatDiagnosticTypeDisplay(constructor);
        }

        return view;
    }

    private static bool IsObjectAssignableTo(
        ObjectType source,
        ObjectType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure,
        bool enforceLoneConstructSignature = false,
        bool skipGenericVariance = false,
        bool propagateTargetIntersectionSignatureState = false)
    {
        failure = null;
        if (source.GenericSymbol is InterfaceSymbol sourceGeneric &&
            target.GenericSymbol is InterfaceSymbol targetGeneric &&
            !ReferenceEquals(sourceGeneric, targetGeneric) &&
            (!SatisfiesDefinitiveGenericConstraints(source) ||
             !SatisfiesDefinitiveGenericConstraints(target)))
        {
            failure = Mismatch(source, target);
            return false;
        }

        if (source.GenericSymbol is InterfaceSymbol &&
            target.GenericSymbol is InterfaceSymbol &&
            !ReferenceEquals(source.GenericSymbol, target.GenericSymbol) &&
            HasSameGenericFunctionSurface(source, target) &&
            (ContainsConditionalType(source) || ContainsConditionalType(target)))
        {
            failure = Mismatch(source, target);
            return false;
        }

        if (!skipGenericVariance &&
            TryRelateGenericInstantiations(
                source,
                target,
                active,
                out var genericFailure,
                out var hasInvariantVariance))
        {
            if (genericFailure is null)
            {
                return true;
            }

            if (!hasInvariantVariance)
            {
                failure = genericFailure;
                return false;
            }

            // Provenance: pinned typescript-go internal/checker/relater.go
            // structuredTypeRelatedToWorker restores the structural pass when an invariant
            // parameter causes the variance check to fail so diagnostics explain the member's
            // incompatibility. The variance failure remains authoritative for assignability.
            if (IsObjectAssignableTo(
                    source,
                    target,
                    active,
                    out var structuralFailure,
                    enforceLoneConstructSignature,
                    skipGenericVariance: true,
                    propagateTargetIntersectionSignatureState: propagateTargetIntersectionSignatureState))
            {
                failure = genericFailure;
            }
            else
            {
                failure = structuralFailure ?? genericFailure;
            }

            return false;
        }

        var bindSourceThis = CanBindReceiverThis(source);
        var bindTargetThis = CanBindReceiverThis(target);
        var rawTargetProperties = target.Properties;
        var targetPropertiesAreProvisional = IsProvisional(rawTargetProperties);
        var targetProperties = targetPropertiesAreProvisional
            ? target.GetProvisionalRelationProperties() ?? rawTargetProperties
            : rawTargetProperties;
        IReadOnlyList<TsProperty>? sourceProperties = null;
        var missingCount = 0;
        for (var i = 0; i < targetProperties.Count; i++)
        {
            var targetProperty = targetProperties[i];
            if (targetProperty.IsOptional)
            {
                continue;
            }

            sourceProperties ??= source.Properties;
            if (FindPropertyByKey(source, sourceProperties, targetProperty.Key) is null &&
                !TryGetStringApparentPropertyTypeForRelation(source, targetProperty, out _) &&
                !TryGetFunctionLikeSyntheticPropertyType(source, targetProperty.Name, out _))
            {
                missingCount++;
            }
        }

        if (missingCount > 0)
        {
            if (!ShouldReportUnmatchedPropertyError(source, target))
            {
                failure = Mismatch(source, target);
                return false;
            }

            var missing = new TsProperty[Math.Min(missingCount, 4)];
            var captured = 0;
            for (var i = 0; i < targetProperties.Count; i++)
            {
                var targetProperty = targetProperties[i];
                if (targetProperty.IsOptional ||
                    FindPropertyByKey(source, sourceProperties!, targetProperty.Key) is not null ||
                    TryGetStringApparentPropertyTypeForRelation(source, targetProperty, out _) ||
                    TryGetFunctionLikeSyntheticPropertyType(source, targetProperty.Name, out _))
                {
                    continue;
                }

                if (captured < missing.Length)
                {
                    missing[captured++] = targetProperty;
                }
            }

            if (missingCount == 1)
            {
                var (sourceDisplay, targetDisplay) = GetTypeNamesForErrorDisplay(source, target);
                failure = RelationFailure.Simple(
                    $"Property '{FormatPropertyDisplayName(missing[0])}' is missing in type '{sourceDisplay}' but required in type '{targetDisplay}'.",
                    2741);
                return false;
            }

            var names = missing.Length == 2
                ? FormatPropertyDisplayName(missing[0]) + ", " + FormatPropertyDisplayName(missing[1])
                : missing.Length == 3
                    ? FormatPropertyDisplayName(missing[0]) + ", " + FormatPropertyDisplayName(missing[1]) + ", " + FormatPropertyDisplayName(missing[2])
                    : FormatPropertyDisplayName(missing[0]) + ", " + FormatPropertyDisplayName(missing[1]) + ", " + FormatPropertyDisplayName(missing[2]) + ", " + FormatPropertyDisplayName(missing[3]);
            var (missingSourceDisplay, missingTargetDisplay) = GetTypeNamesForErrorDisplay(source, target);
            failure = missingCount > 5
                ? RelationFailure.Simple(
                    $"Type '{missingSourceDisplay}' is missing the following properties from type '{missingTargetDisplay}': {names}, and {missingCount - 4} more.",
                    2740)
                : RelationFailure.Simple(
                    $"Type '{missingSourceDisplay}' is missing the following properties from type '{missingTargetDisplay}': {names}",
                    2739);
            return false;
        }

        var targetIndexSignatures = target.GetProvisionalIndexSignatures() ?? target.IndexSignatures;
        var targetHasStringIndex = targetIndexSignatures.Any(static signature =>
            Materialize(signature.KeyType) is PrimitiveType { DisplayName: "string" });
        for (var targetSignatureIndex = 0; targetSignatureIndex < targetIndexSignatures.Count; targetSignatureIndex++)
        {
            var targetSignature = targetIndexSignatures[targetSignatureIndex];
            var duplicateTargetSignature = false;
            for (var previousIndex = 0; previousIndex < targetSignatureIndex; previousIndex++)
            {
                if (targetIndexSignatures[previousIndex].KeyType.DisplayName == targetSignature.KeyType.DisplayName)
                {
                    duplicateTargetSignature = true;
                    break;
                }
            }

            if (duplicateTargetSignature)
            {
                continue;
            }

            // Provenance: pinned typescript-go internal/checker/relater.go
            // indexSignaturesRelatedTo. A non-primitive source is related to every target
            // index whose value is any whenever the target also has a string index.
            if (targetHasStringIndex && Materialize(targetSignature.ValueType).IsAny)
            {
                continue;
            }

            var targetIndexType = BindMemberThis(targetSignature.ValueType, target, bindTargetThis);
            var sourceIndexSignatures = source.GetProvisionalIndexSignatures();
            if (sourceIndexSignatures is null)
            {
                // Provenance: pinned typescript-go internal/checker/relater.go
                // typeRelatedToIndexInfo queries the source's resolved index infos first.
                // Our recursive interface/class member resolver returns a provisional sentinel
                // while the same object is still being resolved. Declared interface indexes
                // are recovered above through the provisional member path; only genuinely
                // unavailable tables are deferred instead of being treated as empty.
                continue;
            }

            // Provenance: pinned typescript-go internal/checker/relater.go
            // indexSignaturesRelatedTo/typeRelatedToIndexInfo. When the source has an
            // applicable declared index signature, relation is decided by that index type;
            // source properties are already constrained by the source index signature.
            var sourceSignature = FindApplicableIndexSignature(
                sourceIndexSignatures,
                targetSignature.KeyType);
            if (sourceSignature is not null)
            {
                if (!IsAssignableTo(BindMemberThis(sourceSignature.ValueType, source, bindSourceThis), targetIndexType, active, out var sourceIndexFailure))
                {
                    failure = sourceIndexFailure is null
                        ? Mismatch(source, target)
                        : new RelationFailure(
                            Mismatch(source, target).Message,
                            new[] { $"  Index signature for type '{targetSignature.KeyType.DisplayName}' is incompatible." }
                                .Concat(sourceIndexFailure.Chain.Select(static line => "  " + line)).ToArray(),
                            2322);
                    return false;
                }

                continue;
            }

            var currentSourceProperties = sourceProperties ??= source.Properties;
            for (var propertyIndex = 0; propertyIndex < currentSourceProperties.Count; propertyIndex++)
            {
                var property = currentSourceProperties[propertyIndex];
                if (!IsApplicableIndexProperty(property, targetSignature.KeyType))
                {
                    continue;
                }

                var propertyType = BindMemberThis(property.Type, source, bindSourceThis);
                if (StrictNullChecks && property.IsOptional && !ExactOptionalPropertyTypes)
                {
                    if (targetSignature.KeyType.DisplayName == "number")
                    {
                        if (!ContainsUndefinedForRelation(propertyType))
                        {
                            propertyType = new UnionType([propertyType, PrimitiveType.Undefined]);
                        }
                    }
                    else
                    {
                        propertyType = RemoveUndefinedForRelation(propertyType);
                    }
                }

                if (!IsAssignableTo(propertyType, targetIndexType, active, out var indexFailure))
                {
                    if (indexFailure is null)
                    {
                        failure = Mismatch(source, target);
                        return false;
                    }

                    var indexChain = new List<string>
                    {
                        $"  Property '{FormatPropertyDisplayName(property)}' is incompatible with index signature.",
                        $"    Type '{propertyType.DisplayName}' is not assignable to type '{targetIndexType.DisplayName}'.",
                    };
                    indexChain.AddRange(indexFailure.Chain.Select(static line => "    " + line));
                    failure = new RelationFailure(Mismatch(source, target).Message, indexChain.ToArray(), 2322);
                    return false;
                }
            }

            // Provenance: pinned typescript-go internal/checker/relater.go
            // typeRelatedToIndexInfo. Interfaces and classes are non-inferable: without an
            // applicable declared index signature they cannot manufacture one from members.
            // Inferable object/type literals retain the property checks above and below.
            if (IsNonInferableIndexSource(source))
            {
                failure = MissingIndexSignatureFailure(source, target, targetSignature);
                return false;
            }

            if (sourceSignature is null)
            {
                // Provenance: pinned typescript-go internal/checker/relater.go
                // membersRelatedToIndexInfo. An inferable object still checks every source
                // index applicable in member direction; numeric source indexes apply to a
                // string target key and can reject an incompatible value or value type.
                foreach (var memberSignature in source.IndexSignatures)
                {
                    if (!IsApplicableIndexKey(memberSignature.KeyType, targetSignature.KeyType, active))
                    {
                        continue;
                    }

                    var memberIndexType = BindMemberThis(
                        memberSignature.ValueType,
                        source,
                        bindSourceThis);
                    if (IsAssignableTo(memberIndexType, targetIndexType, active, out var memberIndexFailure))
                    {
                        continue;
                    }

                    var sourceKeyName = Materialize(memberSignature.KeyType).DisplayName;
                    var targetKeyName = Materialize(targetSignature.KeyType).DisplayName;
                    var lines = new List<string>();
                    if (sourceKeyName == targetKeyName)
                    {
                        lines.Add($"  '{targetKeyName}' index signatures are incompatible.");
                    }
                    else
                    {
                        lines.Add($"  '{sourceKeyName}' and '{targetKeyName}' index signatures are incompatible.");
                    }

                    if (memberIndexFailure is not null)
                    {
                        lines.Add("    " + memberIndexFailure.Message);
                        lines.AddRange(memberIndexFailure.Chain.Select(static line => "    " + line));
                    }

                    failure = new RelationFailure(Mismatch(source, target).Message, lines);
                    return false;
                }
            }
        }

        if (targetProperties.Count > 0)
        {
            sourceProperties ??= source.Properties;
        }

        for (var targetPropertyIndex = 0; targetPropertyIndex < targetProperties.Count; targetPropertyIndex++)
        {
            var targetProperty = targetProperties[targetPropertyIndex];
            if (targetPropertiesAreProvisional &&
                target.GetProperty(targetProperty.Key) is { } resolvedTargetProperty)
            {
                targetProperty = resolvedTargetProperty;
            }

            var sourceProperty = FindPropertyByKey(source, sourceProperties!, targetProperty.Key);
            TsType sourcePropertyTypeBound;
            if (sourceProperty is null)
            {
                if (TryGetStringApparentPropertyTypeForRelation(source, targetProperty, out var stringApparentPropertyType))
                {
                    sourcePropertyTypeBound = stringApparentPropertyType;
                }
                else if (TryGetFunctionLikeSyntheticPropertyType(source, targetProperty.Name, out var syntheticPropertyType))
                {
                    sourcePropertyTypeBound = syntheticPropertyType;
                }
                else
                {
                    continue;
                }
            }
            else
            {
                sourcePropertyTypeBound = GetRelationPropertyType(source, sourceProperty, bindSourceThis);
            }

            if (CheckPropertyVisibility(source, target, sourceProperty, targetProperty) is { } visibilityFailure)
            {
                failure = visibilityFailure;
                return false;
            }

            // Provenance: pinned typescript-go internal/checker/relater.go
            // isPropertySymbolTypeRelated / getNonMissingTypeOfSymbol. Non-exact strict
            // relations compare implicit undefined on optional properties; non-strict reads
            // keep the declared type; exact relations compare the non-missing type.
            if (sourceProperty is { IsOptional: true } && !ExactOptionalPropertyTypes)
            {
                sourcePropertyTypeBound = AddOptionalPropertyUndefinedForRelation(sourcePropertyTypeBound, isOptional: true);
            }

            var targetPropertyTypeBound = GetRelationPropertyType(target, targetProperty, bindTargetThis);
            var targetPropertyType = AddOptionalPropertyUndefinedForRelation(
                targetPropertyTypeBound,
                targetProperty.IsOptional && !ExactOptionalPropertyTypes);
            var methodLikePair = IsMethodLikeProperty(targetProperty) ||
                Materialize(targetPropertyTypeBound) is FunctionType { BivariantParameters: true };
            RelationFailure? methodFailure;
            bool propertyAssignable;
            var sourcePropertyType = Materialize(sourcePropertyTypeBound);
            var targetPropertyTypeForMethod = Materialize(targetPropertyTypeBound);
            if (methodLikePair &&
                !(sourceProperty is { IsOptional: true } && StrictNullChecks && !ExactOptionalPropertyTypes) &&
                sourcePropertyType is FunctionType sourceMethod &&
                targetPropertyTypeForMethod is FunctionType targetMethod)
            {
                propertyAssignable = IsFunctionAssignableTo(
                    sourceMethod,
                    targetMethod,
                    active,
                    out methodFailure,
                    bivariantParameters: true);
            }
            else
            {
                propertyAssignable = IsAssignableTo(sourcePropertyTypeBound, targetPropertyType, active, out methodFailure);
            }

            if (!propertyAssignable)
            {
                var propertyFailure = methodFailure;
                var outer = Mismatch(source, target);
                if (propertyFailure is not null &&
                    propertyFailure.Chain.Count > 0 &&
                    propertyFailure.Chain[0].StartsWith("  Types of property '", StringComparison.Ordinal))
                {
                    const string prefix = "  Types of property '";
                    var first = propertyFailure.Chain[0];
                    var nameStart = prefix.Length;
                    var nameEnd = first.IndexOf('\'', nameStart);
                    if (nameEnd > nameStart)
                    {
                        var nestedName = first[nameStart..nameEnd];
                        var collapsed = new List<string>
                        {
                            $"  The types of '{targetProperty.Name}.{nestedName}' are incompatible between these types.",
                        };
                        collapsed.AddRange(propertyFailure.Chain.Skip(1));
                        failure = new RelationFailure(outer.Message, collapsed, outer.PreferredCode);
                        return false;
                    }
                }

                var lines = new List<string> { $"  Types of property '{targetProperty.Name}' are incompatible." };
                if (propertyFailure is not null)
                {
                    lines.Add("    " + propertyFailure.Message);
                    lines.AddRange(propertyFailure.Chain.Select(static line => "    " + line));
                }

                failure = new RelationFailure(outer.Message, lines, outer.PreferredCode);
                return false;
            }

            // Provenance: pinned typescript-go internal/checker/relater.go propertyRelatedTo.
            // Presence is checked after property type compatibility and is not gated by
            // strictNullChecks, so optional sources cannot satisfy required targets in
            // non-strict mode.
            if (sourceProperty is { IsOptional: true } && !targetProperty.IsOptional)
            {
                failure = new RelationFailure(
                    Mismatch(source, target).Message,
                    [$"  Property '{targetProperty.Name}' is optional in type '{source.DisplayName}' but required in type '{target.DisplayName}'."],
                    2322);
                return false;
            }
        }

        if (target.CallSignatures.Count > 0)
        {
            var sourceCallSignatures = BindCallSignaturesForRelation(source.CallSignatures, source, bindSourceThis);
            var targetCallSignatures = BindCallSignaturesForRelation(target.CallSignatures, target, bindTargetThis);
            bool callableRelated;
            RelationFailure? callableFailure;
            using (TargetIntersectionSignatureScope.Enter(propagateTargetIntersectionSignatureState))
            {
                callableRelated = AreCallSignaturesAssignableTo(
                    sourceCallSignatures,
                    targetCallSignatures,
                    source,
                    target,
                    active,
                    out callableFailure);
            }

            if (!callableRelated)
            {
                failure = callableFailure;
                return false;
            }
        }

        var checkConstructSignatures = target.ConstructSignatures.Count > 0;
        if (checkConstructSignatures)
        {
            var sourceConstructSignatures = BindConstructSignaturesForRelation(source.ConstructSignatures, source, bindSourceThis);
            var targetConstructSignatures = BindConstructSignaturesForRelation(target.ConstructSignatures, target, bindTargetThis);
            bool constructorRelated;
            RelationFailure? constructorFailure;
            using (TargetIntersectionSignatureScope.Enter(propagateTargetIntersectionSignatureState))
            {
                constructorRelated = AreConstructSignaturesAssignableTo(
                    sourceConstructSignatures,
                    targetConstructSignatures,
                    source,
                    target,
                    active,
                    out constructorFailure);
            }

            if (!constructorRelated)
            {
                failure = constructorFailure;
                return false;
            }
        }

        return true;
    }

    private static TsType RemoveUndefinedForRelation(TsType rawType)
    {
        var type = Materialize(rawType);
        if (type is PrimitiveType { DisplayName: "undefined" })
        {
            return PrimitiveType.Never;
        }

        if (type is not UnionType union)
        {
            return type;
        }

        var remaining = union.Types
            .Where(static member => Materialize(member) is not PrimitiveType { DisplayName: "undefined" })
            .ToArray();
        return remaining.Length switch
        {
            0 => PrimitiveType.Never,
            1 => remaining[0],
            _ => UnionType.CreateFromResolvedTypes(remaining),
        };
    }

    // Provenance: pinned typescript-go internal/checker/relater.go compareSignaturesRelated.
    // Callback parameter detection strips nullish wrapper members before looking for a single
    // call signature, but only when both source and target parameters have the same
    // undefined-or-null facts; otherwise optional and required callbacks must relate through
    // their declared union types.
    private static TsType RemoveNullishForCallbackRelation(TsType rawType)
    {
        var type = Materialize(rawType);
        if (type is PrimitiveType { DisplayName: "undefined" or "null" })
        {
            return PrimitiveType.Never;
        }

        if (type is not UnionType union)
        {
            return type;
        }

        var remaining = union.Types
            .Where(static member => Materialize(member) is not PrimitiveType { DisplayName: "undefined" or "null" })
            .ToArray();
        return remaining.Length switch
        {
            0 => PrimitiveType.Never,
            1 => remaining[0],
            _ => UnionType.CreateFromResolvedTypes(remaining),
        };
    }

    private static bool ContainsUndefinedOrNullForRelation(TsType rawType)
    {
        var type = Materialize(rawType);
        return type switch
        {
            PrimitiveType { DisplayName: "undefined" or "null" } => true,
            UnionType union => union.Types.Any(ContainsUndefinedOrNullForRelation),
            _ => false,
        };
    }

    private static bool ContainsUndefinedForRelation(TsType rawType)
    {
        var type = Materialize(rawType);
        return type switch
        {
            PrimitiveType { DisplayName: "undefined" } => true,
            UnionType union => union.Types.Any(ContainsUndefinedForRelation),
            _ => false,
        };
    }

    private static bool ShouldReportUnmatchedPropertyError(ObjectType source, ObjectType target)
    {
        // Provenance: pinned internal/checker/relater.go shouldReportUnmatchedPropertyError.
        // A callable/constructable source with no own properties reports only the outer
        // mismatch unless the target requires the same kind of signature.
        var hasCallSignatures = source.CallSignatures.Count > 0;
        var hasConstructSignatures = source.ConstructSignatures.Count > 0;
        if ((hasCallSignatures || hasConstructSignatures) && source.Properties.Count == 0)
        {
            return hasCallSignatures && target.CallSignatures.Count > 0 ||
                hasConstructSignatures && target.ConstructSignatures.Count > 0;
        }

        return true;
    }

    private enum MemberAccessibility
    {
        Public,
        Protected,
        Private,
    }

    // Provenance: pinned typescript-go internal/checker/utilities.go
    // getDeclarationModifierFlagsFromSymbol and relater.go propertyRelatedTo. Upstream derives
    // these modifiers from declarations for class members and from CheckFlags for synthetic
    // union/intersection members, with private taking precedence over public and public over
    // protected. Anonymous and mapped members have no non-public visibility.
    private static MemberAccessibility GetMemberAccessibility(TsProperty property)
    {
        if (property.CheckFlags.HasAny(CheckFlags.ContainsPrivate))
        {
            return MemberAccessibility.Private;
        }

        if (property.CheckFlags.HasAny(CheckFlags.ContainsPublic))
        {
            return MemberAccessibility.Public;
        }

        return property.CheckFlags.HasAny(CheckFlags.ContainsProtected)
            ? MemberAccessibility.Protected
            : MemberAccessibility.Public;
    }

    private static RelationFailure? CheckPropertyVisibility(
        ObjectType source,
        ObjectType target,
        TsProperty? sourceProperty,
        TsProperty targetProperty)
    {
        var targetAccessibility = GetMemberAccessibility(targetProperty);
        var sourceAccessibility = sourceProperty is null
            ? MemberAccessibility.Public
            : GetMemberAccessibility(sourceProperty);

        if (sourceAccessibility == MemberAccessibility.Public &&
            targetAccessibility == MemberAccessibility.Public)
        {
            return null;
        }

        if (targetAccessibility == MemberAccessibility.Public &&
            sourceProperty is not null &&
            MappedTargetOmitsNonPublicDeclaration(target, sourceProperty))
        {
            return null;
        }

        var outer = Mismatch(source, target);
        var propertyName = targetProperty.DeclarationName ?? targetProperty.Name;
        if (sourceAccessibility == MemberAccessibility.Private ||
            targetAccessibility == MemberAccessibility.Private)
        {
            if (sourceProperty is not null &&
                sourceAccessibility == MemberAccessibility.Private &&
                targetAccessibility == MemberAccessibility.Private &&
                SameMemberDeclaration(sourceProperty, targetProperty))
            {
                return null;
            }

            string message;
            if (sourceAccessibility == MemberAccessibility.Private &&
                targetAccessibility == MemberAccessibility.Private)
            {
                message = DiagnosticMessages.Format(2442, propertyName);
            }
            else
            {
                var privateType = sourceAccessibility == MemberAccessibility.Private ? source : target;
                var otherType = sourceAccessibility == MemberAccessibility.Private ? target : source;
                message = DiagnosticMessages.Format(
                    2325,
                    propertyName,
                    FormatDiagnosticTypeDisplay(GetRelationErrorType(privateType)),
                    FormatDiagnosticTypeDisplay(GetRelationErrorType(otherType)));
            }

            return new RelationFailure(outer.Message, ["  " + message], outer.PreferredCode);
        }

        if (targetAccessibility == MemberAccessibility.Protected)
        {
            if (IsValidProtectedOverride(source, target, sourceProperty, targetProperty))
            {
                return null;
            }

            var message = DiagnosticMessages.Format(
                2443,
                propertyName,
                GetDeclaringClassDisplayName(source, sourceProperty),
                GetDeclaringClassDisplayName(target, targetProperty));
            return new RelationFailure(outer.Message, ["  " + message], outer.PreferredCode);
        }

        if (sourceAccessibility == MemberAccessibility.Protected)
        {
            var message = DiagnosticMessages.Format(
                2444,
                propertyName,
                FormatDiagnosticTypeDisplay(GetRelationErrorType(source)),
                FormatDiagnosticTypeDisplay(GetRelationErrorType(target)));
            return new RelationFailure(outer.Message, ["  " + message], outer.PreferredCode);
        }

        return null;
    }

    private static ObjectType GetRelationErrorType(ObjectType objectType)
    {
        var current = objectType;
        HashSet<ObjectType>? active = null;
        while (GetSingleBaseForNonAugmentingSubtype(current) is ObjectType baseType)
        {
            active ??= new HashSet<ObjectType>(ReferenceEqualityComparer.Instance);
            if (!active.Add(current))
            {
                break;
            }

            current = baseType;
        }

        return current;
    }

    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    // internal/checker/checker.go getSingleBaseForNonAugmentingSubtype. The base list and declared
    // member table come from the merged class/interface symbol view; class bases must be simple
    // entity-name expressions and thisless interfaces are not TypeReferences.
    private static TsType? GetSingleBaseForNonAugmentingSubtype(ObjectType objectType)
    {
        if (objectType.GenericSymbol is not ClassSymbol &&
            objectType.GenericSymbol is not InterfaceSymbol)
        {
            return null;
        }

        if (objectType.GenericSymbol is ClassSymbol classSymbol &&
            !HasSimpleClassBaseExpressions(classSymbol.Declaration))
        {
            return null;
        }

        var baseTypes = objectType.GetBaseTypesForRelation();
        if (baseTypes is null)
        {
            return null;
        }

        if (objectType.GenericSymbol is InterfaceSymbol interfaceSymbol &&
            !IsGoReferenceInterface(
                interfaceSymbol,
                baseTypes,
                new HashSet<InterfaceSymbol>(ReferenceEqualityComparer.Instance)))
        {
            return null;
        }

        if (baseTypes.Count != 1 ||
            objectType.HasDeclaredMembersForRelation() is not false)
        {
            return null;
        }

        var baseType = Materialize(baseTypes[0]);
        return baseType is ErrorType ? null : baseType;
    }

    private static bool HasSimpleClassBaseExpressions(ClassDeclarationSyntax declaration)
    {
        foreach (var clause in declaration.HeritageClauses)
        {
            if (clause.Token != SyntaxKind.ExtendsKeyword)
            {
                continue;
            }

            foreach (var heritage in clause.Types)
            {
                if (heritage.Expression is not IdentifierExpressionSyntax and not PropertyAccessExpressionSyntax { IsOptional: false })
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsGoReferenceInterface(
        InterfaceSymbol symbol,
        IReadOnlyList<TsType> directBases,
        HashSet<InterfaceSymbol> active)
    {
        // Provenance: pinned typescript-go internal/checker/checker.go
        // getDeclaredTypeOfClassOrInterface and isThislessInterface. An interface is a
        // TypeReference only when it has type parameters, a `this` reference, or a base that is
        // not itself a thisless interface; otherwise getSingleBaseForNonAugmentingSubtype returns nil.
        if (symbol.EffectiveTypeParameters.Count > 0)
        {
            return true;
        }

        foreach (var (declaration, _) in symbol.AllDeclarations)
        {
            if (ContainsThisKeyword(declaration))
            {
                return true;
            }
        }

        if (!active.Add(symbol))
        {
            return true;
        }

        try
        {
            foreach (var rawBase in directBases)
            {
                if (Materialize(rawBase) is not ObjectType
                    {
                        GenericSymbol: InterfaceSymbol baseSymbol,
                    } baseObject)
                {
                    return true;
                }

                var baseBases = baseObject.GetBaseTypesForRelation();
                if (baseBases is null || IsGoReferenceInterface(baseSymbol, baseBases, active))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            active.Remove(symbol);
        }
    }

    private static bool ContainsThisKeyword(InterfaceDeclarationSyntax declaration)
    {
        var scanner = new Scanner(declaration.Source, new DiagnosticBag(), declaration.Span.Start);
        while (true)
        {
            scanner.NextToken();
            var token = scanner.Token;
            if (token.Kind == SyntaxKind.ThisKeyword &&
                token.Start >= declaration.Span.Start &&
                token.End <= declaration.Span.End)
            {
                return true;
            }

            if (token.Kind == SyntaxKind.EndOfFileToken || token.End > declaration.Span.End)
            {
                return false;
            }
        }
    }

    private static bool TryCheckWeakTypeFailure(
        TsType source,
        TsType target,
        bool isDirectTargetIntersectionMember,
        out RelationFailure? failure)
    {
        failure = null;
        if (isDirectTargetIntersectionMember)
        {
            return false;
        }

        if (target is not ObjectType targetObject)
        {
            return false;
        }

        if (!IsWeakObjectType(targetObject))
        {
            return false;
        }

        if (source is IntersectionType intersectionSource)
        {
            return TryCheckIntersectionWeakTypeFailure(intersectionSource, targetObject, out failure);
        }

        if (source is UnionType or TypeParameterType or EnumType or ConditionalType or
            DeferredType or KeyOfType or IndexedAccessType or
            PrimitiveType { DisplayName: "object" or "null" or "undefined" or "void" or "never" })
        {
            return false;
        }

        IReadOnlyList<TsProperty>? sourceProperties = null;
        var hasCallableSignature = false;
        switch (source)
        {
            case ObjectType sourceObject:
                sourceProperties = sourceObject.Properties;
                hasCallableSignature =
                    sourceObject.CallSignatures.Count > 0 ||
                    sourceObject.ConstructSignatures.Count > 0;
                if (sourceObject.IsJsxAttributes && sourceProperties.Any(static property => property.Name.Contains('-')))
                {
                    return false;
                }

                break;
            case FunctionType or ConstructorType:
                hasCallableSignature = true;
                break;
            case LiteralType literal:
                if (TryGetPrimitiveApparentType(literal.BaseType, out var literalApparent))
                {
                    sourceProperties = literalApparent.Properties;
                }

                break;
            case PrimitiveType primitive:
                if (TryGetPrimitiveApparentType(primitive, out var primitiveApparent))
                {
                    sourceProperties = primitiveApparent.Properties;
                }

                break;
            default:
                return false;
        }

        var hasProperties = sourceProperties is { Count: > 0 };
        if (!hasProperties && !hasCallableSignature)
        {
            return false;
        }

        if (hasProperties && SharesWeakProperty(sourceProperties!, targetObject.Properties))
        {
            return false;
        }

        if (hasCallableSignature && TargetHasCallableProperty(targetObject.Properties))
        {
            return false;
        }

        failure = new RelationFailure(
            DiagnosticMessages.Format(2559, source.DisplayName, targetObject.DisplayName),
            [],
            2559);
        return true;
    }

    private static bool TryCheckIntersectionWeakTypeFailure(
        IntersectionType source,
        ObjectType targetObject,
        out RelationFailure? failure)
    {
        // Provenance: pinned typescript-go internal/checker/relater.go
        // isRelatedTo/isWeakType/hasCommonProperties. A source intersection collects
        // apparent properties from its constituents before deciding whether the weak-type
        // common-property gate applies; unresolved constituent kinds retain the prior
        // conservative fallback instead of manufacturing a TS2559.
        failure = null;
        var hasProperties = false;
        var hasCallableSignature = false;
        var pending = new Stack<TsType>(source.Types);
        while (pending.Count > 0)
        {
            var member = Materialize(pending.Pop());
            switch (member)
            {
                case IntersectionType nestedIntersection:
                    foreach (var nestedMember in nestedIntersection.Types)
                    {
                        pending.Push(nestedMember);
                    }

                    break;
                case ObjectType memberObject:
                    if (memberObject.IsJsxAttributes && memberObject.Properties.Any(static property => property.Name.Contains('-')))
                    {
                        return false;
                    }

                    if (memberObject.Properties.Count > 0)
                    {
                        hasProperties = true;
                        if (SharesWeakProperty(memberObject.Properties, targetObject.Properties))
                        {
                            return false;
                        }
                    }

                    hasCallableSignature |=
                        memberObject.CallSignatures.Count > 0 ||
                        memberObject.ConstructSignatures.Count > 0;
                    break;
                case FunctionType or ConstructorType:
                    hasCallableSignature = true;
                    break;
                case LiteralType literal:
                    if (TryGetPrimitiveApparentType(literal.BaseType, out var literalApparent) &&
                        literalApparent.Properties.Count > 0)
                    {
                        hasProperties = true;
                        if (SharesPrimitiveApparentWeakProperty(
                                literal.BaseType,
                                literalApparent.Properties,
                                targetObject.Properties))
                        {
                            return false;
                        }
                    }

                    break;
                case PrimitiveType primitive:
                    if (primitive.DisplayName is "object" or "null" or "undefined" or "void" or "never")
                    {
                        break;
                    }

                    if (TryGetPrimitiveApparentType(primitive, out var primitiveApparent) &&
                        primitiveApparent.Properties.Count > 0)
                    {
                        hasProperties = true;
                        if (SharesPrimitiveApparentWeakProperty(
                                primitive,
                                primitiveApparent.Properties,
                                targetObject.Properties))
                        {
                            return false;
                        }
                    }

                    break;
                case ArrayType or TupleType:
                    hasProperties = true;
                    foreach (var targetProperty in targetObject.Properties)
                    {
                        if (TryGetArrayOrTuplePropertyTypeForRelation(member, targetProperty, out _, out _))
                        {
                            return false;
                        }
                    }

                    break;
                default:
                    return false;
            }
        }

        if (!hasProperties && !hasCallableSignature)
        {
            return false;
        }

        if (hasCallableSignature && TargetHasCallableProperty(targetObject.Properties))
        {
            return false;
        }

        failure = new RelationFailure(
            DiagnosticMessages.Format(2559, source.DisplayName, targetObject.DisplayName),
            [],
            2559);
        return true;
    }

    private static bool SharesPrimitiveApparentWeakProperty(
        PrimitiveType primitive,
        IReadOnlyList<TsProperty> sourceProperties,
        IReadOnlyList<TsProperty> targetProperties)
    {
        if (SharesWeakProperty(sourceProperties, targetProperties))
        {
            return true;
        }

        if (t_primitiveWrapperPropertyResolver is null)
        {
            return false;
        }

        for (var i = 0; i < targetProperties.Count; i++)
        {
            if (t_primitiveWrapperPropertyResolver(primitive, targetProperties[i].Name) is not null)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsWeakType(TsType type) =>
        Materialize(type) is ObjectType objectType && IsWeakObjectType(objectType);

    private static bool IsWeakObjectType(ObjectType type)
    {
        if (type.IndexSignatures.Count != 0 ||
            type.CallSignatures.Count != 0 ||
            type.ConstructSignatures.Count != 0)
        {
            return false;
        }

        var properties = type.Properties;
        if (properties.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < properties.Count; i++)
        {
            if (!properties[i].IsOptional)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SharesWeakProperty(
        IReadOnlyList<TsProperty> sourceProperties,
        IReadOnlyList<TsProperty> targetProperties)
    {
        for (var i = 0; i < sourceProperties.Count; i++)
        {
            var key = sourceProperties[i].Key;
            for (var j = 0; j < targetProperties.Count; j++)
            {
                if (targetProperties[j].Key == key)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TargetHasCallableProperty(IReadOnlyList<TsProperty> targetProperties)
    {
        for (var i = 0; i < targetProperties.Count; i++)
        {
            switch (targetProperties[i].Name)
            {
                case "apply":
                case "call":
                case "bind":
                case "toString":
                case "prototype":
                case "length":
                case "name":
                case "arguments":
                case "caller":
                    return true;
            }
        }

        return false;
    }

    private static bool MappedTargetOmitsNonPublicDeclaration(ObjectType target, TsProperty sourceProperty)
    {
        // Homomorphic mapped types derive their keys from keyof, which omits non-public class
        // members. The resolver currently carries those source properties through a mapped
        // object, so keep the oracle's absent-member behavior when the mapped source is the
        // same declaring class as the non-public property being related.
        if (!target.IsMaterializedMappedType ||
            target.GenericSymbol is not TypeAliasSymbol ||
            target.GenericArguments is not { Count: > 0 } genericArguments ||
            genericArguments[0] is not ObjectType mappedSource ||
            mappedSource.GenericSymbol is not ClassSymbol mappedClass)
        {
            return false;
        }

        if (sourceProperty.Declaration is not null &&
            IsMemberDeclarationOfClass(mappedClass.Declaration, sourceProperty.Declaration))
        {
            return true;
        }

        if (sourceProperty.Declaration is not null)
        {
            return false;
        }

        var mappedProperty = FindPropertyByKey(mappedSource, mappedSource.Properties, sourceProperty.Key);
        return mappedProperty is not null &&
            GetMemberAccessibility(mappedProperty) != MemberAccessibility.Public &&
            SameMemberDeclaration(sourceProperty, mappedProperty);
    }

    internal static void RegisterClassSymbol(ClassSymbol symbol) =>
        symbol.Resolver.ProgramContext.RegisterClassSymbol(symbol);

    private static bool IsValidProtectedOverride(
        ObjectType source,
        ObjectType target,
        TsProperty? sourceProperty,
        TsProperty targetProperty)
    {
        if (sourceProperty is null)
        {
            return false;
        }

        if (GetMemberAccessibility(sourceProperty) == MemberAccessibility.Protected &&
            SameMemberDeclaration(sourceProperty, targetProperty))
        {
            return true;
        }

        var sourceDeclaringClass = GetDeclaringClassSymbol(source, sourceProperty);
        var targetDeclaringClass = GetDeclaringClassSymbol(target, targetProperty);
        if (sourceDeclaringClass is not null &&
            targetDeclaringClass is not null &&
            IsClassDerivedFrom(sourceDeclaringClass, targetDeclaringClass))
        {
            return true;
        }

        var sourceClass = sourceDeclaringClass ?? source.GenericSymbol as ClassSymbol;
        var targetClass = targetDeclaringClass ?? target.GenericSymbol as ClassSymbol;
        if (sourceClass is null || targetClass is null)
        {
            return false;
        }

        if (IsClassDerivedFrom(sourceClass, targetClass))
        {
            return true;
        }

        if (targetDeclaringClass is null)
        {
            return false;
        }

        foreach (var sourceMember in source.Properties)
        {
            if (sourceMember.Declaration is not null &&
                IsMemberDeclarationOfClass(targetDeclaringClass.Declaration, sourceMember.Declaration))
            {
                return true;
            }
        }

        return false;
    }

    internal static ClassSymbol? GetDeclaringClassSymbol(
        SemanticProgramContext? programContext,
        ObjectType objectType,
        TsProperty property)
    {
        if (property.Declaration is not null)
        {
            var context = programContext ?? GetProgramContext(objectType) ?? SemanticProgramContext.Current;
            if (context is not null &&
                context.TryGetDeclaringClass(property.Declaration, out var declaringClass))
            {
                return declaringClass;
            }
        }

        return objectType.GenericSymbol is ClassSymbol classSymbol &&
            property.Declaration is not null &&
            IsMemberDeclarationOfClass(classSymbol.Declaration, property.Declaration)
                ? classSymbol
                : null;
    }

    internal static ClassSymbol? GetDeclaringClassSymbol(ObjectType objectType, TsProperty property) =>
        GetDeclaringClassSymbol(programContext: null, objectType, property);

    private static SemanticProgramContext? GetProgramContext(TypeSymbol? symbol) => symbol switch
    {
        InterfaceSymbol interfaceSymbol => interfaceSymbol.Resolver.ProgramContext,
        ClassSymbol classSymbol => classSymbol.Resolver.ProgramContext,
        TypeAliasSymbol aliasSymbol => aliasSymbol.Resolver.ProgramContext,
        _ => null,
    };

    private static SemanticProgramContext? GetProgramContext(ObjectType objectType)
    {
        if (GetProgramContext(objectType.GenericSymbol) is { } direct)
        {
            return direct;
        }

        if (objectType.IsClassConstructorValue &&
            objectType.CachedConstructSignatures is { } constructSignatures)
        {
            for (var i = 0; i < constructSignatures.Count; i++)
            {
                if (constructSignatures[i].InstanceType is ObjectType instanceType &&
                    GetProgramContext(instanceType.GenericSymbol) is { } instanceContext)
                {
                    return instanceContext;
                }
            }
        }

        return null;
    }

    private static string GetDeclaringClassDisplayName(ObjectType objectType, TsProperty? property)
    {
        if (property is not null &&
            GetDeclaringClassSymbol(objectType, property) is { } declaringClass)
        {
            return objectType.GenericSymbol is ClassSymbol owner && ReferenceEquals(owner, declaringClass)
                ? FormatDiagnosticTypeDisplay(objectType)
                : declaringClass.Type.DisplayName;
        }

        if (objectType.GenericSymbol is ClassSymbol classSymbol &&
            GetSingleDeclaredBaseClassName(classSymbol.Declaration) is { } baseClassName)
        {
            return baseClassName;
        }

        return FormatDiagnosticTypeDisplay(objectType);
    }

    internal static bool IsClassDerivedFrom(ClassSymbol sourceClass, ClassSymbol targetClass) =>
        IsClassDerivedFrom(
            sourceClass,
            targetClass,
            new HashSet<ClassSymbol>(ReferenceEqualityComparer.Instance));

    private static bool IsClassDerivedFrom(
        ClassSymbol sourceClass,
        ClassSymbol targetClass,
        HashSet<ClassSymbol> active)
    {
        if (!ReferenceEquals(
                sourceClass.Resolver.ProgramContext,
                targetClass.Resolver.ProgramContext))
        {
            return false;
        }

        if (ReferenceEquals(sourceClass, targetClass))
        {
            return true;
        }

        if (!active.Add(sourceClass))
        {
            return false;
        }

        foreach (var clause in sourceClass.Declaration.HeritageClauses)
        {
            if (clause.Token != SyntaxKind.ExtendsKeyword)
            {
                continue;
            }

            foreach (var heritage in clause.Types)
            {
                if (GetHeritageEntityName(heritage.Expression) is not { } name)
                {
                    continue;
                }

                if (ResolveClassSymbolByName(sourceClass, name) is { } baseClass)
                {
                    if (IsClassDerivedFrom(baseClass, targetClass, active))
                    {
                        return true;
                    }

                    continue;
                }

                if (string.Equals(name, targetClass.Name, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ClassSymbol? ResolveClassSymbolByName(ClassSymbol sourceClass, string name) =>
        sourceClass.Resolver.ProgramContext.ResolveClassSymbolByName(
            sourceClass.Declaration.Source,
            name);

    private static string? GetSingleDeclaredBaseClassName(ClassDeclarationSyntax declaration)
    {
        string? baseName = null;
        foreach (var clause in declaration.HeritageClauses)
        {
            if (clause.Token != SyntaxKind.ExtendsKeyword)
            {
                continue;
            }

            foreach (var heritage in clause.Types)
            {
                if (baseName is not null || GetHeritageEntityName(heritage.Expression) is not { } name)
                {
                    return null;
                }

                baseName = name;
            }
        }

        return baseName;
    }

    private static string? GetHeritageEntityName(ExpressionSyntax expression) => expression switch
    {
        IdentifierExpressionSyntax identifier => identifier.Value,
        PropertyAccessExpressionSyntax propertyAccess => propertyAccess.Name.Value,
        _ => null,
    };

    private static bool IsMemberDeclarationOfClass(ClassDeclarationSyntax declaration, SyntaxNode member)
    {
        if (!ReferenceEquals(declaration.Source, member.Source))
        {
            return false;
        }

        foreach (var classMember in declaration.Members)
        {
            if (ReferenceEquals(classMember, member))
            {
                return true;
            }

            if (classMember is ConstructorDeclarationSyntax constructor && member is ParameterSyntax parameter)
            {
                foreach (var constructorParameter in constructor.Parameters)
                {
                    if (ReferenceEquals(constructorParameter, parameter))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool SameMemberDeclaration(TsProperty left, TsProperty right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.Declaration is not null && right.Declaration is not null)
        {
            return ReferenceEquals(left.Declaration, right.Declaration);
        }

        if (left.Declaration is null && right.Declaration is null)
        {
            return true;
        }

        var synthetic = left.Declaration is null ? left : right;
        var concrete = left.Declaration is null ? right : left;
        return string.Equals(synthetic.DeclarationName, concrete.DeclarationName, StringComparison.Ordinal) &&
            synthetic.NameSpan is { } nameSpan &&
            concrete.NameSpan == nameSpan &&
            synthetic.TypeSpan == concrete.TypeSpan;
    }

    private static IReadOnlyList<FunctionType> BindCallSignaturesForRelation(
        IReadOnlyList<FunctionType> signatures,
        ObjectType owner,
        bool bind) =>
        BindSignaturesForRelation(signatures, owner, bind);

    private static IReadOnlyList<ConstructorType> BindConstructSignaturesForRelation(
        IReadOnlyList<ConstructorType> signatures,
        ObjectType owner,
        bool bind) =>
        BindSignaturesForRelation(signatures, owner, bind);

    private static IReadOnlyList<TSignature> BindSignaturesForRelation<TSignature>(
        IReadOnlyList<TSignature> signatures,
        ObjectType owner,
        bool bind)
        where TSignature : TsType
    {
        if (!bind || signatures.Count == 0)
        {
            return signatures;
        }

        TSignature[]? bound = null;
        Dictionary<object, TsType>? mapping = null;
        TypeSubstituter? substituter = null;
        HashSet<TsType>? active = null;
        try
        {
            for (var i = 0; i < signatures.Count; i++)
            {
                var signature = signatures[i];
                TSignature substituted;
                if (substituter is not null)
                {
                    substituted = (TSignature)substituter.Apply(signature);
                }
                else
                {
                    mapping ??= CreateThisMapping(owner);
                    active ??= AcquireThisIdentityActiveSet();
                    if (!TypeSubstitutionHelpers.ContainsIdentity(signature, mapping, active, 0))
                    {
                        continue;
                    }

                    substituter = new TypeSubstituter(mapping);
                    substituted = (TSignature)substituter.ApplyKnownAffected(signature);
                }

                if (ReferenceEquals(substituted, signature))
                {
                    continue;
                }

                bound ??= signatures.ToArray();
                bound[i] = substituted;
            }
        }
        finally
        {
            if (active is not null)
            {
                ReleaseThisIdentityActiveSet(active);
            }
        }

        return bound ?? signatures;
    }

    private static IReadOnlyList<FunctionType> EraseCallSignatureGenerics(IReadOnlyList<FunctionType> signatures)
    {
        FunctionType[]? erased = null;
        for (var i = 0; i < signatures.Count; i++)
        {
            var signature = signatures[i];
            var replacement = EraseCallSignatureGenericsCore(signature);
            if (ReferenceEquals(replacement, signature))
            {
                continue;
            }

            erased ??= signatures.ToArray();
            erased[i] = replacement;
        }

        return erased ?? signatures;
    }

    private static FunctionType EraseCallSignatureGenericsCore(FunctionType signature)
    {
        if (signature.TypeParameters.Count == 0)
        {
            return signature;
        }

        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        foreach (var typeParameter in signature.TypeParameters)
        {
            mapping[typeParameter.Identity] = PrimitiveType.Any;
        }

        var substituter = new TypeSubstituter(mapping);
        var parameters = new ParameterType[signature.Parameters.Count];
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = signature.Parameters[i];
            parameters[i] = parameter with { Type = substituter.Apply(parameter.Type) };
        }

        var returnType = substituter.Apply(signature.ReturnType);
        var contextualThisType = signature.ContextualThisType is null
            ? null
            : substituter.Apply(signature.ContextualThisType);
        var typePredicate = signature.TypePredicate is { } predicate
            ? predicate with { AssertedType = substituter.Apply(predicate.AssertedType) }
            : null;
        return new FunctionType(
            parameters,
            returnType,
            name: signature.Name,
            typeParameters: [],
            typePredicate: typePredicate,
            aliasDisplayName: signature.AliasDisplayName,
            bivariantParameters: signature.BivariantParameters,
            contextualThisType: contextualThisType);
    }

    private static IReadOnlyList<ConstructorType> EraseConstructSignatureGenerics(IReadOnlyList<ConstructorType> signatures)
    {
        ConstructorType[]? erased = null;
        for (var i = 0; i < signatures.Count; i++)
        {
            var signature = signatures[i];
            var replacement = EraseConstructSignatureGenericsCore(signature);
            if (ReferenceEquals(replacement, signature))
            {
                continue;
            }

            erased ??= signatures.ToArray();
            erased[i] = replacement;
        }

        return erased ?? signatures;
    }

    private static ConstructorType EraseConstructSignatureGenericsCore(ConstructorType signature)
    {
        if (signature.TypeParameters.Count == 0)
        {
            return signature;
        }

        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        foreach (var typeParameter in signature.TypeParameters)
        {
            mapping[typeParameter.Identity] = PrimitiveType.Any;
        }

        var substituter = new TypeSubstituter(mapping);
        var parameters = new ParameterType[signature.Parameters.Count];
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = signature.Parameters[i];
            parameters[i] = parameter with { Type = substituter.Apply(parameter.Type) };
        }

        var instanceType = substituter.Apply(signature.InstanceType);
        return new ConstructorType(parameters, instanceType, signature.Name, [], signature.IsAbstract);
    }

    private static bool AreCallSignaturesAssignableTo(
        IReadOnlyList<FunctionType> sourceSignatures,
        IReadOnlyList<FunctionType> targetSignatures,
        TsType sourceDisplay,
        TsType targetDisplay,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        // Provenance: pinned internal/checker/relater.go signaturesRelatedTo. Each target
        // signature must match at least one source signature. A single-to-single relation uses
        // inference, while overload relations erase signature type parameters.
        failure = null;
        if (targetSignatures.Count == 0)
        {
            return true;
        }

        // Provenance: pinned internal/checker/relater.go signaturesRelatedTo. Instantiations of
        // the same anonymous/reference type compare corresponding signatures pairwise and erase
        // type parameters, avoiding the quadratic overload matrix for generic interfaces such as
        // Hono's HandlerInterface.
        if (sourceSignatures.Count > 1 &&
            sourceSignatures.Count == targetSignatures.Count &&
            SameRelationInstantiation(sourceDisplay, targetDisplay))
        {
            for (var i = 0; i < targetSignatures.Count; i++)
            {
                var sourceSignature = EraseCallSignatureGenericsCore(sourceSignatures[i]);
                var targetSignature = EraseCallSignatureGenericsCore(targetSignatures[i]);
                if (!IsFunctionAssignableTo(
                        sourceSignature,
                        targetSignature,
                        active,
                        out var signatureFailure,
                        bivariantParameters: sourceSignature.BivariantParameters || targetSignature.BivariantParameters))
                {
                    failure = signatureFailure ?? Mismatch(sourceDisplay, targetDisplay);
                    return false;
                }
            }

            return true;
        }

        var displayTargetSignatures = targetSignatures;
        if (sourceSignatures.Count != 1 || targetSignatures.Count != 1)
        {
            sourceSignatures = EraseCallSignatureGenerics(sourceSignatures);
            targetSignatures = EraseCallSignatureGenerics(targetSignatures);
        }

        for (var targetIndex = 0; targetIndex < targetSignatures.Count; targetIndex++)
        {
            var targetSignature = targetSignatures[targetIndex];
            var displayTargetSignature = targetIndex < displayTargetSignatures.Count
                ? displayTargetSignatures[targetIndex]
                : targetSignature;
            RelationFailure? matchFailure = null;
            var matched = false;
            foreach (var sourceSignature in sourceSignatures)
            {
                if (IsFunctionAssignableTo(
                        sourceSignature,
                        targetSignature,
                        active,
                        out var signatureFailure,
                        bivariantParameters: sourceSignature.BivariantParameters || targetSignature.BivariantParameters))
                {
                    matched = true;
                    break;
                }

                matchFailure ??= signatureFailure;
            }

            if (!matched)
            {
                failure = matchFailure ?? Mismatch(sourceDisplay, targetDisplay);
                if (sourceSignatures.Count == 0)
                {
                    failure = new RelationFailure(
                        Mismatch(sourceDisplay, targetDisplay).Message,
                        [$"  Type '{FormatDiagnosticTypeDisplay(sourceDisplay)}' provides no match for the signature '{FormatNoMatchCallSignature(displayTargetSignature)}'."]);
                }

                return false;
            }
        }

        return true;
    }

    private static bool AreConstructSignaturesAssignableTo(
        IReadOnlyList<ConstructorType> sourceSignatures,
        IReadOnlyList<ConstructorType> targetSignatures,
        TsType sourceDisplay,
        TsType targetDisplay,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        // Provenance: pinned internal/checker/relater.go signaturesRelatedTo. Match every
        // target signature and erase signature type parameters for overload relations.
        failure = null;
        if (targetSignatures.Count == 0)
        {
            return true;
        }

        if (sourceSignatures.Count > 1 &&
            sourceSignatures.Count == targetSignatures.Count &&
            SameRelationInstantiation(sourceDisplay, targetDisplay))
        {
            for (var i = 0; i < targetSignatures.Count; i++)
            {
                var sourceSignature = EraseConstructSignatureGenericsCore(sourceSignatures[i]);
                var targetSignature = EraseConstructSignatureGenericsCore(targetSignatures[i]);
                if (!IsConstructorAssignableTo(
                        sourceSignature,
                        targetSignature,
                        active,
                        out var signatureFailure))
                {
                    failure = signatureFailure ?? Mismatch(sourceDisplay, targetDisplay);
                    return false;
                }
            }

            return true;
        }

        var displayTargetSignatures = targetSignatures;
        if (sourceSignatures.Count != 1 || targetSignatures.Count != 1)
        {
            sourceSignatures = EraseConstructSignatureGenerics(sourceSignatures);
            targetSignatures = EraseConstructSignatureGenerics(targetSignatures);
        }

        for (var targetIndex = 0; targetIndex < targetSignatures.Count; targetIndex++)
        {
            var targetSignature = targetSignatures[targetIndex];
            var displayTargetSignature = targetIndex < displayTargetSignatures.Count
                ? displayTargetSignatures[targetIndex]
                : targetSignature;
            RelationFailure? matchFailure = null;
            var matched = false;
            foreach (var sourceSignature in sourceSignatures)
            {
                if (IsConstructorAssignableTo(sourceSignature, targetSignature, active, out var signatureFailure))
                {
                    matched = true;
                    break;
                }

                matchFailure ??= signatureFailure;
            }

            if (!matched)
            {
                failure = matchFailure ?? Mismatch(sourceDisplay, targetDisplay);
                if (sourceSignatures.Count == 0)
                {
                    failure = new RelationFailure(
                        Mismatch(sourceDisplay, targetDisplay).Message,
                        [$"  Type '{FormatDiagnosticTypeDisplay(sourceDisplay)}' provides no match for the signature '{FormatNoMatchConstructSignature(displayTargetSignature)}'."]);
                }

                return false;
            }
        }

        return true;
    }

    private static bool SameRelationInstantiation(TsType sourceDisplay, TsType targetDisplay)
    {
        if (sourceDisplay is not ObjectType source || targetDisplay is not ObjectType target)
        {
            return false;
        }

        if (source.GenericSymbol is { } sourceGenericSymbol &&
            ReferenceEquals(sourceGenericSymbol, target.GenericSymbol))
        {
            return true;
        }

        return source.InstantiationIdentity?.Symbol is { } sourceSymbol &&
            ReferenceEquals(sourceSymbol, target.InstantiationIdentity?.Symbol);
    }

    private static string FormatNoMatchCallSignature(FunctionType signature)
    {
        var typeParameters = signature.TypeParameters.Count == 0
            ? string.Empty
            : $"<{string.Join(", ", signature.TypeParameters.Select(static parameter => parameter.Name))}>";
        var parameters = string.Join(", ", signature.Parameters.Select(static parameter =>
            $"{(parameter.IsRest ? "..." : string.Empty)}{parameter.Name}{(parameter.IsOptional ? "?" : string.Empty)}: {parameter.Type.DisplayName}"));
        return $"{typeParameters}({parameters}): {signature.ReturnType.DisplayName}";
    }

    private static string FormatNoMatchConstructSignature(ConstructorType signature)
    {
        var typeParameters = signature.TypeParameters.Count == 0
            ? string.Empty
            : $"<{string.Join(", ", signature.TypeParameters.Select(static parameter => parameter.Name))}>";
        var parameters = string.Join(", ", signature.Parameters.Select(static parameter =>
            $"{(parameter.IsRest ? "..." : string.Empty)}{parameter.Name}{(parameter.IsOptional ? "?" : string.Empty)}: {parameter.Type.DisplayName}"));
        return $"new {typeParameters}({parameters}): {signature.InstanceType.DisplayName}";
    }

    private static bool AreIntersectionSignaturesAssignableToObject(
        IntersectionType source,
        IReadOnlyList<TsType> sources,
        ObjectType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        // Provenance: checker.go resolveIntersectionTypeMembers combines call and construct
        // signatures from every constituent; relater.go then relates that combined source
        // signature set against every target signature.
        failure = null;
        var bindTargetThis = CanBindReceiverThis(target);
        if (target.CallSignatures.Count > 0)
        {
            var sourceCallSignatures = new List<FunctionType>();
            foreach (var member in sources)
            {
                if (member is FunctionType function)
                {
                    sourceCallSignatures.Add(function);
                }
                else if (member is ObjectType obj)
                {
                    sourceCallSignatures.AddRange(
                        BindCallSignaturesForRelation(obj.CallSignatures, obj, CanBindReceiverThis(obj)));
                }
            }

            var targetCallSignatures = BindCallSignaturesForRelation(target.CallSignatures, target, bindTargetThis);
            if (!AreCallSignaturesAssignableTo(
                    sourceCallSignatures,
                    targetCallSignatures,
                    source,
                    target,
                    active,
                    out failure))
            {
                return false;
            }
        }

        if (target.ConstructSignatures.Count > 0)
        {
            var sourceConstructSignatures = new List<ConstructorType>();
            foreach (var member in sources)
            {
                if (member is ConstructorType constructor)
                {
                    sourceConstructSignatures.Add(constructor);
                }
                else if (member is ObjectType obj)
                {
                    sourceConstructSignatures.AddRange(
                        BindConstructSignaturesForRelation(obj.ConstructSignatures, obj, CanBindReceiverThis(obj)));
                }
            }

            var targetConstructSignatures = BindConstructSignaturesForRelation(target.ConstructSignatures, target, bindTargetThis);
            if (!AreConstructSignaturesAssignableTo(
                    sourceConstructSignatures,
                    targetConstructSignatures,
                    source,
                    target,
                    active,
                    out failure))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsMethodLikeProperty(TsProperty property) =>
        property.Declaration is MethodSignatureSyntax or MethodDeclarationSyntax ||
        (property.Declaration is null && property.DeclarationName is null && property.NameSpan is null);

    internal static bool IsAssignableToPropertyValue(TsType source, TsProperty targetProperty, TsType targetType)
    {
        if ((IsMethodLikeProperty(targetProperty) || Materialize(targetType) is FunctionType { BivariantParameters: true }) &&
            Materialize(source) is FunctionType sourceFunction &&
            Materialize(targetType) is FunctionType targetFunction)
        {
            var active = t_activePool is { Count: > 0 } activePool
                ? activePool.Pop()
                : new HashSet<ComparisonPair>(16);
            try
            {
                if (IsFunctionAssignableTo(
                        sourceFunction,
                        targetFunction,
                        active,
                        out _,
                        bivariantParameters: true))
                {
                    return true;
                }
            }
            finally
            {
                active.Clear();
                (t_activePool ??= new Stack<HashSet<ComparisonPair>>()).Push(active);
            }
        }

        return IsAssignableTo(source, targetType);
    }

    private static bool HasPropertyNamed(IReadOnlyList<TsProperty> properties, string name)
    {
        for (var i = 0; i < properties.Count; i++)
        {
            if (properties[i].Name == name)
            {
                return true;
            }
        }

        return false;
    }

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getTypeOfPropertyOfType / apparent type of function and constructor objects. Callable and
    // constructable object types satisfy the intrinsic Function name/length/prototype members
    // even when those members are not listed in the object's own property table.
    private static bool TryGetFunctionLikeSyntheticPropertyType(
        ObjectType source,
        string propertyName,
        out TsType propertyType) =>
        TryGetFunctionLikeSyntheticPropertyType(
            source.CallSignatures.Count > 0,
            source.ConstructSignatures.Count > 0,
            source.ConstructSignatures.Count > 0 ? source.ConstructSignatures[0].InstanceType : null,
            propertyName,
            out propertyType);

    private static bool TryGetFunctionLikeSyntheticPropertyTypeForRelation(
        TsType source,
        string propertyName,
        out TsType propertyType)
    {
        switch (source)
        {
            case FunctionType:
                return TryGetFunctionLikeSyntheticPropertyType(
                    hasCallSignatures: true,
                    hasConstructSignatures: false,
                    constructPrototypeType: null,
                    propertyName,
                    out propertyType);
            case ConstructorType constructor:
                return TryGetFunctionLikeSyntheticPropertyType(
                    hasCallSignatures: false,
                    hasConstructSignatures: true,
                    constructor.InstanceType,
                    propertyName,
                    out propertyType);
            case ObjectType sourceObject when sourceObject.CallSignatures.Count > 0 || sourceObject.ConstructSignatures.Count > 0:
                return TryGetFunctionLikeSyntheticPropertyType(sourceObject, propertyName, out propertyType);
            default:
                propertyType = PrimitiveType.Any;
                return false;
        }
    }

    private static bool TryGetPrimitiveLikeApparentPropertyTypeForRelation(
        TsType member,
        TsProperty targetProperty,
        out TsType propertyType,
        out bool isOptional)
    {
        // Provenance: pinned typescript-go internal/checker/checker.go getApparentType maps
        // StringLike, NumberLike, BigIntLike, BooleanLike, and ESSymbolLike constituents to
        // their global wrapper types; relater.go resolves target properties on each apparent
        // constituent of a source intersection.
        propertyType = null!;
        isOptional = false;
        ObjectType? apparentType = null;
        if (member is PrimitiveType primitive &&
            TryGetPrimitiveApparentType(primitive, out var primitiveApparentType))
        {
            apparentType = primitiveApparentType;
        }
        else
        {
            var flags = TypeFlagsClassifier.GetFlags(member);
            if ((flags & TypeFlags.StringLike) != 0)
            {
                apparentType = t_stringApparentType.Value;
            }
            else if ((flags & TypeFlags.NumberLike) != 0 || member is EnumType { IsNumeric: true })
            {
                apparentType = t_numberApparentType.Value;
            }
            else if ((flags & TypeFlags.BigIntLike) != 0)
            {
                apparentType = t_bigIntApparentType.Value;
            }
            else if ((flags & TypeFlags.BooleanLike) != 0)
            {
                apparentType = t_booleanApparentType.Value;
            }
            else if ((flags & TypeFlags.ESSymbolLike) != 0)
            {
                apparentType = t_symbolApparentType.Value;
            }
        }

        if (apparentType is null)
        {
            return false;
        }

        if (TryGetStringApparentPropertyTypeForRelation(apparentType, targetProperty, out propertyType))
        {
            return true;
        }

        if (apparentType.GetProperty(targetProperty.Key) is not { } apparentProperty)
        {
            return false;
        }

        propertyType = apparentProperty.Type;
        isOptional = apparentProperty.IsOptional;
        return true;
    }

    private static bool TryGetStringApparentPropertyTypeForRelation(
        ObjectType source,
        TsProperty targetProperty,
        out TsType propertyType)
    {
        // Provenance: pinned typescript-go internal/checker/relater.go resolves primitive
        // apparent members through the active checker's merged global String/Object
        // interfaces. Only the synthetic primitive `string` apparent type participates so
        // ordinary interfaces named String keep their own property tables.
        if (ReferenceEquals(source, t_stringApparentType.Value) &&
            t_stringApparentPropertyResolver?.Invoke(targetProperty.Name) is { } resolvedPropertyType)
        {
            propertyType = resolvedPropertyType;
            return true;
        }

        propertyType = null!;
        return false;
    }

    private static bool TryGetFunctionLikeSyntheticPropertyType(
        bool hasCallSignatures,
        bool hasConstructSignatures,
        TsType? constructPrototypeType,
        string propertyName,
        out TsType propertyType)
    {
        if (!hasCallSignatures && !hasConstructSignatures)
        {
            propertyType = PrimitiveType.Any;
            return false;
        }

        if (hasConstructSignatures && propertyName == "prototype")
        {
            propertyType = constructPrototypeType ?? PrimitiveType.Any;
            return true;
        }

        if (t_functionLikePropertyResolver?.Invoke(hasCallSignatures, hasConstructSignatures, propertyName) is { } resolvedPropertyType)
        {
            propertyType = resolvedPropertyType;
            return true;
        }

        switch (propertyName)
        {
            case "name":
                propertyType = PrimitiveType.String;
                return true;
            case "length":
                propertyType = PrimitiveType.Number;
                return true;
            default:
                propertyType = PrimitiveType.Any;
                return false;
        }
    }

    private static TsProperty? FindPropertyByKey(
        ObjectType owner,
        IReadOnlyList<TsProperty> properties,
        TsPropertyKey key)
    {
        var property = FindPropertyByKey(properties, key);
        return property ?? owner.GetProperty(key);
    }

    private static TsProperty? FindPropertyByKey(IReadOnlyList<TsProperty> properties, TsPropertyKey key)
    {
        if (key.Kind == TsPropertyKeyKind.String)
        {
            for (var i = 0; i < properties.Count; i++)
            {
                var property = properties[i];
                if (!property.IsSymbolKey && property.Name == key.Value)
                {
                    return property;
                }
            }

            return null;
        }

        for (var i = 0; i < properties.Count; i++)
        {
            var property = properties[i];
            if (property.Key == key)
            {
                return property;
            }
        }

        return null;
    }

    private static IndexSignatureType? FindIndexSignature(
        IReadOnlyList<IndexSignatureType> signatures,
        string targetKeyName,
        bool allowNumericSourceForString)
    {
        for (var i = 0; i < signatures.Count; i++)
        {
            var signature = signatures[i];
            var sourceKeyName = signature.KeyType.DisplayName;
            if (sourceKeyName == targetKeyName ||
                allowNumericSourceForString && targetKeyName == "string" && sourceKeyName == "number")
            {
                return signature;
            }
        }

        return null;
    }

    private static bool IsNumericPropertyName(string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        var start = name[0] == '-' ? 1 : 0;
        if (start == name.Length)
        {
            return false;
        }

        for (var i = start; i < name.Length; i++)
        {
            if (!char.IsDigit(name[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryRelateGenericInstantiations(
        ObjectType source,
        ObjectType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure,
        out bool hasInvariantVariance)
    {
        failure = null;
        hasInvariantVariance = false;
        if (source.GenericSymbol is not (InterfaceSymbol or ClassSymbol) ||
            !ReferenceEquals(source.GenericSymbol, target.GenericSymbol) ||
            !TryGetGenericTypeParameters(source.GenericSymbol, out var parameters) ||
            parameters.Count == 0)
        {
            return false;
        }

        var sourceArguments = GetOrderedTypeArguments(source, parameters);
        var targetArguments = GetOrderedTypeArguments(target, parameters);
        if (sourceArguments is null || targetArguments is null)
        {
            return false;
        }

        if (t_varianceMarkerRootTypes is { } markerRoots &&
            (markerRoots.Contains(source) || markerRoots.Contains(target)))
        {
            // Provenance: pinned typescript-go internal/checker/relater.go
            // structuredTypeRelatedTo skips variance for marker instantiations so getVariancesWorker
            // can measure their structural relation without recursing into the same variance query.
            return false;
        }

        if (t_varianceProbeDepth > 0 &&
            t_activeDeclarationVarianceSymbols?.Contains(source.GenericSymbol!) == true)
        {
            // A variance query that reaches a symbol already on the variance stack has no usable
            // result yet. Upstream returns TernaryUnknown for that nested variance check, which
            // relation consumers treat as compatible while the outer probe determines the digest.
            return true;
        }

        // Provenance: pinned typescript-go internal/checker/relater.go
        // structuredTypeRelatedTo + typeArgumentsRelatedTo. Only references to the
        // same generic target use variance. Explicit in/out annotations win for their
        // parameter; remaining parameters use inferred variance. If any inferred
        // variance is unavailable, fall through to the structural object relation.
        var cycleHitsBefore = t_varianceCycleHits;
        var variances = new InferredVariance[parameters.Count];
        var allowsStructuralFallback = false;
        for (var index = 0; index < parameters.Count; index++)
        {
            var modifiers = parameters[index].Modifiers &
                (SyntaxModifiers.In | SyntaxModifiers.Out);
            if (modifiers != SyntaxModifiers.None)
            {
                variances[index] =
                    (modifiers & SyntaxModifiers.In) != 0 &&
                    (modifiers & SyntaxModifiers.Out) != 0
                        ? InferredVariance.Invariant
                        : (modifiers & SyntaxModifiers.In) != 0
                            ? InferredVariance.Contravariant
                            : InferredVariance.Covariant;
                hasInvariantVariance |=
                    (variances[index] & InferredVariance.VarianceMask) == InferredVariance.Invariant;
                continue;
            }

            // `any` is both assignable to and assignable from every type, so an any
            // argument satisfies the relation for any variance. In particular,
            // Option<string> is assignable to Option<any> even when variance inference
            // cannot classify a recursive method's type parameter.
            if (TypeRelations.Materialize(sourceArguments[index]) is PrimitiveType { IsAny: true } ||
                TypeRelations.Materialize(targetArguments[index]) is PrimitiveType { IsAny: true })
            {
                variances[index] = InferredVariance.Covariant;
                continue;
            }

            if (!TryInferArgumentVariance(
                    source,
                    target,
                    index,
                    sourceArguments[index],
                    targetArguments[index],
                    out variances[index]) ||
                variances[index] == InferredVariance.Unknown)
            {
                if (t_varianceProbeDepth > 0 && t_varianceCycleHits > cycleHitsBefore)
                {
                    return true;
                }

                return false;
            }

            var normalizedVariance = variances[index] & InferredVariance.VarianceMask;
            hasInvariantVariance |= normalizedVariance == InferredVariance.Invariant;
            var reliability = variances[index] & InferredVariance.AllowsStructuralFallback;
            allowsStructuralFallback |= reliability != 0;
            if (t_varianceProbeDepth > 0 && reliability != 0)
            {
                // Reliability flags propagate through nested marker probes, matching the pinned
                // checker's varianceStack reliability propagation.
                t_varianceProbeReliability |= reliability;
            }
        }

        for (var index = 0; index < parameters.Count; index++)
        {
            var sourceArgument = sourceArguments[index];
            var targetArgument = targetArguments[index];
            if ((variances[index] & InferredVariance.Unmeasurable) != 0)
            {
                // Provenance: pinned typescript-go internal/checker/relater.go
                // typeArgumentsRelatedTo uses compareTypesIdentical for Unmeasurable variance
                // and otherwise falls through to the structural relation.
                if (!AreIdentical(sourceArgument, targetArgument))
                {
                    return false;
                }

                continue;
            }

            RelationFailure? argumentFailure;
            switch (variances[index] & InferredVariance.VarianceMask)
            {
                case InferredVariance.Independent:
                    break;
                case InferredVariance.Covariant:
                    if (!IsAssignableTo(sourceArgument, targetArgument, active, out argumentFailure))
                    {
                        if (allowsStructuralFallback)
                        {
                            return false;
                        }

                        failure = CreateVarianceFailure(source, target, argumentFailure);
                        return true;
                    }

                    break;
                case InferredVariance.Contravariant:
                    if (!IsAssignableTo(targetArgument, sourceArgument, active, out argumentFailure))
                    {
                        if (allowsStructuralFallback)
                        {
                            return false;
                        }

                        failure = CreateVarianceFailure(source, target, argumentFailure);
                        return true;
                    }

                    break;
                case InferredVariance.Bivariant:
                    if (!IsAssignableTo(targetArgument, sourceArgument, active, out _) &&
                        !IsAssignableTo(sourceArgument, targetArgument, active, out argumentFailure))
                    {
                        if (allowsStructuralFallback)
                        {
                            return false;
                        }

                        failure = CreateVarianceFailure(source, target, argumentFailure);
                        return true;
                    }

                    break;
                case InferredVariance.Invariant:
                    if (!IsAssignableTo(sourceArgument, targetArgument, active, out argumentFailure) ||
                        !IsAssignableTo(targetArgument, sourceArgument, active, out argumentFailure))
                    {
                        if (allowsStructuralFallback)
                        {
                            return false;
                        }

                        failure = CreateVarianceFailure(source, target, argumentFailure);
                        return true;
                    }

                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    private static bool TryRelateExplicitVariance(
        ObjectType source,
        ObjectType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        if (!TryGetGenericTypeParameters(source.GenericSymbol, out var parameters) ||
            parameters.Count != source.TypeArguments!.Count ||
            parameters.Count != target.TypeArguments!.Count ||
            !parameters.Any(static parameter =>
                (parameter.Modifiers & (SyntaxModifiers.In | SyntaxModifiers.Out)) != 0))
        {
            return false;
        }

        var sourceArguments = GetOrderedTypeArguments(source, parameters);
        var targetArguments = GetOrderedTypeArguments(target, parameters);
        if (sourceArguments is null || targetArguments is null)
        {
            return false;
        }

        for (var i = 0; i < parameters.Count; i++)
        {
            var modifiers = parameters[i].Modifiers & (SyntaxModifiers.In | SyntaxModifiers.Out);
            if (modifiers == SyntaxModifiers.None)
            {
                continue;
            }

            var sourceArgument = sourceArguments[i];
            var targetArgument = targetArguments[i];
            var requiresSourceToTarget = (modifiers & SyntaxModifiers.Out) != 0;
            var requiresTargetToSource = (modifiers & SyntaxModifiers.In) != 0;
            RelationFailure? argumentFailure = null;
            if (requiresSourceToTarget &&
                !IsAssignableTo(sourceArgument, targetArgument, active, out argumentFailure))
            {
                failure = CreateVarianceFailure(source, target, argumentFailure);
                return true;
            }

            if (requiresTargetToSource &&
                !IsAssignableTo(targetArgument, sourceArgument, active, out argumentFailure))
            {
                failure = CreateVarianceFailure(source, target, argumentFailure);
                return true;
            }
        }

        return false;
    }

    private static RelationFailure CreateVarianceFailure(
        ObjectType source,
        ObjectType target,
        RelationFailure? argumentFailure)
    {
        var outer = Mismatch(source, target);
        if (argumentFailure is null)
        {
            return outer;
        }

        return new RelationFailure(
            outer.Message,
            new[] { "  " + argumentFailure.Message }
                .Concat(argumentFailure.Chain.Select(static line => "  " + line))
                .ToArray(),
            2322);
    }

    internal enum InferredVariance : byte
    {
        Invariant = 0,
        Covariant = 1,
        Contravariant = 2,
        Bivariant = Covariant | Contravariant,
        Independent = 4,
        Unknown = 8,
        Unreliable = 16,
        Unmeasurable = 32,
        VarianceMask = Covariant | Contravariant | Independent,
        AllowsStructuralFallback = Unreliable | Unmeasurable,
    }

    private enum VariancePolarity : byte
    {
        Positive,
        Negative,
        Bivariant,
    }

    /// <summary>
    /// Preserve the structural relation result while matching the pinned checker's variance-based
    /// diagnostic for same-symbol generic interface references. The structural check remains the
    /// authority for assignability; this only chooses a more accurate failure explanation after the
    /// structural comparison has already failed.
    /// </summary>
    private static RelationFailure? PreferArgumentWiseGenericFailure(
        ObjectType source,
        ObjectType target,
        RelationFailure? structuralFailure,
        HashSet<ComparisonPair> active)
    {
        if (structuralFailure is null ||
            source.GenericSymbol is not InterfaceSymbol ||
            !ReferenceEquals(source.GenericSymbol, target.GenericSymbol) ||
            !TryGetGenericTypeParameters(source.GenericSymbol, out var parameters) ||
            parameters.Count == 0)
        {
            return structuralFailure;
        }

        var sourceArguments = GetOrderedTypeArguments(source, parameters);
        var targetArguments = GetOrderedTypeArguments(target, parameters);
        if (sourceArguments is null || targetArguments is null ||
            sourceArguments.Count != parameters.Count ||
            targetArguments.Count != parameters.Count)
        {
            return structuralFailure;
        }

        // Explicit variance annotations are already handled by TryRelateExplicitVariance with
        // authoritative semantics. Keep this diagnostic fidelity path only for inferred variance.
        for (var i = 0; i < parameters.Count; i++)
        {
            if ((parameters[i].Modifiers & (SyntaxModifiers.In | SyntaxModifiers.Out)) != 0)
            {
                return structuralFailure;
            }
        }

        var variances = new InferredVariance[parameters.Count];
        for (var i = 0; i < parameters.Count; i++)
        {
            if (!TryInferArgumentVariance(
                    source,
                    target,
                    i,
                    sourceArguments[i],
                    targetArguments[i],
                    out variances[i]))
            {
                return structuralFailure;
            }

            // The pinned checker restores the structural error chain whenever an invariant or
            // unmeasurable parameter makes the variance result unsuitable for error reporting.
            if ((variances[i] & InferredVariance.VarianceMask) == InferredVariance.Invariant ||
                variances[i] == InferredVariance.Unknown ||
                (variances[i] & InferredVariance.AllowsStructuralFallback) != 0)
            {
                return structuralFailure;
            }
        }

        for (var i = 0; i < parameters.Count; i++)
        {
            var sourceArgument = sourceArguments[i];
            var targetArgument = targetArguments[i];
            switch (variances[i] & InferredVariance.VarianceMask)
            {
                case InferredVariance.Covariant:
                    if (!IsAssignableTo(sourceArgument, targetArgument, active, out var covariantFailure))
                    {
                        return CreateVarianceFailure(source, target, covariantFailure);
                    }

                    break;
                case InferredVariance.Contravariant:
                    if (!IsAssignableTo(targetArgument, sourceArgument, active, out var contravariantFailure))
                    {
                        return CreateVarianceFailure(source, target, contravariantFailure);
                    }

                    break;
                case InferredVariance.Bivariant:
                    if (!IsAssignableTo(targetArgument, sourceArgument, active, out _) &&
                        !IsAssignableTo(sourceArgument, targetArgument, active, out var bivariantFailure))
                    {
                        return CreateVarianceFailure(source, target, bivariantFailure);
                    }

                    break;
            }
        }

        return structuralFailure;
    }

    private static bool TryInferArgumentVariance(
        ObjectType source,
        ObjectType target,
        int argumentIndex,
        TsType sourceArgument,
        TsType targetArgument,
        out InferredVariance variance)
    {
        variance = InferredVariance.Unknown;
        var cacheSymbol = ReferenceEquals(source.GenericSymbol, target.GenericSymbol)
            ? source.GenericSymbol
            : null;
        GenericVarianceCacheEntry? cacheEntry = null;
        if (cacheSymbol is not null)
        {
            var programContext = SemanticProgramContext.Current ?? GetProgramContext(cacheSymbol);
            cacheEntry = programContext?.GetGenericVarianceCacheEntry(cacheSymbol);
            if (cacheEntry is not null)
            {
                lock (cacheEntry.Gate)
                {
                    if (cacheEntry.Variances is { } cachedVariances &&
                        argumentIndex < cachedVariances.Length &&
                        cachedVariances[argumentIndex] is { } cachedVariance)
                    {
                        variance = cachedVariance.Variance;
                        return cachedVariance.Succeeded;
                    }
                }
            }

            if (t_activeDeclarationVarianceSymbols?.Contains(cacheSymbol) == true)
            {
                return false;
            }
        }
        var cycleHitsBeforeCore = t_varianceCycleHits;
        var succeeded = TryInferArgumentVarianceCore(
            source,
            target,
            argumentIndex,
            sourceArgument,
            targetArgument,
            out variance);
        if (cacheEntry is not null &&
            !IsProvisional(source.Properties) &&
            !IsProvisional(target.Properties) &&
            !(t_varianceProbeDepth > 0 && t_varianceCycleHits > cycleHitsBeforeCore))
        {
            lock (cacheEntry.Gate)
            {
                cacheEntry.Variances ??= new VarianceCacheValue?[argumentIndex + 1];
                if (cacheEntry.Variances.Length <= argumentIndex)
                {
                    Array.Resize(ref cacheEntry.Variances, argumentIndex + 1);
                }

                cacheEntry.Variances[argumentIndex] = new VarianceCacheValue(succeeded, variance);
            }
        }

        return succeeded;
    }

    private static bool TryInferArgumentVarianceCore(
        ObjectType source,
        ObjectType target,
        int argumentIndex,
        TsType sourceArgument,
        TsType targetArgument,
        out InferredVariance variance)
    {
        if (TryInferDeclarationVariance(source, argumentIndex, out variance))
        {
            return true;
        }

        if (TryInferArgumentVarianceByOccurrences(
                source,
                target,
                argumentIndex,
                sourceArgument,
                targetArgument,
                out variance))
        {
            return true;
        }

        return false;
    }

    private static bool TryInferDeclarationVariance(
        ObjectType source,
        int argumentIndex,
        out InferredVariance variance)
    {
        variance = InferredVariance.Unknown;
        if (source.GenericSymbol is not { } symbol ||
            !TryGetGenericTypeParameters(symbol, out var parameters) ||
            argumentIndex < 0 ||
            argumentIndex >= parameters.Count)
        {
            return false;
        }

        var activeSymbols = t_activeDeclarationVarianceSymbols ??= new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance);
        if (!activeSymbols.Add(symbol))
        {
            return false;
        }

        try
        {
            var cycleHitsBefore = t_varianceCycleHits;
            var declaredType = symbol switch
            {
                InterfaceSymbol interfaceSymbol => interfaceSymbol.Type as ObjectType,
                ClassSymbol classSymbol => classSymbol.Type as ObjectType,
                _ => null,
            };
            if (declaredType is null)
            {
                return false;
            }

            if (declaredType.CallSignatures.Count != 0 ||
                declaredType.ConstructSignatures.Count != 0)
            {
                // Provenance: pinned typescript-go internal/checker/relater.go getVariancesWorker.
                // Signature lists have overload, generic-erasure, and method-callback variance
                // rules that cannot be reduced to a property occurrence walk.
                if (!TryInferCallableDeclarationVariance(
                        parameters,
                        declaredType,
                        argumentIndex,
                        out variance))
                {
                    return false;
                }

                return true;
            }

            var declaredArguments = GetOrderedTypeArguments(declaredType, parameters);
            if (declaredArguments is null || argumentIndex >= declaredArguments.Count)
            {
                return false;
            }

            var argument = declaredArguments[argumentIndex];
            var allowed = InferredVariance.Bivariant;
            var hasOccurrence = false;
            foreach (var property in declaredType.Properties)
            {
                if (!TryCollectVarianceOccurrences(
                        property.Type,
                        property.Type,
                        argument,
                        argument,
                        symbol,
                        argumentIndex,
                        VariancePolarity.Positive,
                        0,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            foreach (var signature in declaredType.IndexSignatures)
            {
                if (!TryCollectVarianceOccurrences(
                        signature.ValueType,
                        signature.ValueType,
                        argument,
                        argument,
                        symbol,
                        argumentIndex,
                        VariancePolarity.Positive,
                        0,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            foreach (var signature in declaredType.CallSignatures)
            {
                if (!TryCollectVarianceOccurrences(
                        signature,
                        signature,
                        argument,
                        argument,
                        symbol,
                        argumentIndex,
                        VariancePolarity.Positive,
                        0,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            foreach (var signature in declaredType.ConstructSignatures)
            {
                if (!TryCollectVarianceOccurrences(
                        signature,
                        signature,
                        argument,
                        argument,
                        symbol,
                        argumentIndex,
                        VariancePolarity.Positive,
                        0,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            if (allowed == InferredVariance.Bivariant &&
                t_varianceCycleHits > cycleHitsBefore)
            {
                return false;
            }

            variance = hasOccurrence ? allowed : InferredVariance.Independent;
            return true;
        }
        finally
        {
            activeSymbols.Remove(symbol);
        }
    }

    private static bool TryInferCallableDeclarationVariance(
        IReadOnlyList<TypeParameterSyntax> parameters,
        ObjectType declaredType,
        int argumentIndex,
        out InferredVariance variance)
    {
        // Provenance: pinned typescript-go internal/checker/relater.go getVariancesWorker.
        // Compare instantiations whose selected type parameter is replaced with markers having a
        // known sub/super/other relation. Marker instantiations are structurally compared instead
        // of re-entering variance, matching the upstream markerTypes guard.
        variance = InferredVariance.Unknown;
        var declaredArguments = GetOrderedTypeArguments(declaredType, parameters);
        if (declaredArguments is null || argumentIndex < 0 || argumentIndex >= declaredArguments.Count)
        {
            return false;
        }

        if (declaredArguments[argumentIndex] is not TypeParameterType declaredParameter)
        {
            return false;
        }

        var superMarker = new TypeParameterType("<variance-super>");
        var subMarker = new TypeParameterType("<variance-sub>", superMarker);
        var otherMarker = new TypeParameterType("<variance-other>");
        var markerRoots = t_varianceMarkerRootTypes ??= new HashSet<TsType>(ReferenceEqualityComparer.Instance);

        ObjectType? InstantiateMarker(TsType marker)
        {
            var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance)
            {
                [declaredParameter.Identity] = marker,
            };
            return Substitute(declaredType, mapping) as ObjectType;
        }

        using var diagnosticSuppression = DiagnosticBag.SuppressOnCurrentThread();
        var superInstantiation = InstantiateMarker(superMarker);
        var subInstantiation = InstantiateMarker(subMarker);
        if (superInstantiation is null || subInstantiation is null)
        {
            return false;
        }

        markerRoots.Add(superInstantiation);
        markerRoots.Add(subInstantiation);
        ObjectType? otherInstantiation = null;
        var topLevelProbe = t_varianceProbeDepth == 0;
        var previousReliability = t_varianceProbeReliability;
        if (topLevelProbe)
        {
            t_varianceProbeReliability = InferredVariance.Invariant;
        }

        t_varianceProbeDepth++;
        try
        {
            var covariant = CheckAssignable(subInstantiation, superInstantiation, out _);
            var contravariant = CheckAssignable(superInstantiation, subInstantiation, out _);
            var measured = (covariant ? InferredVariance.Covariant : InferredVariance.Invariant) |
                (contravariant ? InferredVariance.Contravariant : InferredVariance.Invariant);
            if (measured == InferredVariance.Bivariant)
            {
                otherInstantiation = InstantiateMarker(otherMarker);
                if (otherInstantiation is null)
                {
                    return false;
                }

                markerRoots.Add(otherInstantiation);
                if (CheckAssignable(otherInstantiation, superInstantiation, out _))
                {
                    measured = InferredVariance.Independent;
                }
            }

            if (t_varianceProbeReliability != InferredVariance.Invariant)
            {
                measured |= t_varianceProbeReliability & InferredVariance.AllowsStructuralFallback;
            }

            variance = measured;
            return true;
        }
        finally
        {
            t_varianceProbeDepth--;
            if (topLevelProbe)
            {
                t_varianceProbeReliability = previousReliability;
            }

            markerRoots.Remove(superInstantiation);
            markerRoots.Remove(subInstantiation);
            if (otherInstantiation is not null)
            {
                markerRoots.Remove(otherInstantiation);
            }
        }
    }

    private static bool TryInferArgumentVarianceByOccurrences(
        ObjectType source,
        ObjectType target,
        int argumentIndex,
        TsType sourceArgument,
        TsType targetArgument,
        out InferredVariance variance)
    {
        variance = InferredVariance.Unknown;
        if (source.CallSignatures.Count != 0 || target.CallSignatures.Count != 0 ||
            source.ConstructSignatures.Count != 0 || target.ConstructSignatures.Count != 0 ||
            source.IndexSignatures.Count != 0 || target.IndexSignatures.Count != 0 ||
            source.MappedIntersectionSource is not null || target.MappedIntersectionSource is not null)
        {
            return false;
        }

        var sourceProperties = source.Properties;
        var targetProperties = target.Properties;
        if (IsProvisional(sourceProperties) || IsProvisional(targetProperties) ||
            sourceProperties.Count != targetProperties.Count)
        {
            return false;
        }

        var allowed = InferredVariance.Bivariant;
        var hasOccurrence = false;
        for (var i = 0; i < targetProperties.Count; i++)
        {
            var targetProperty = targetProperties[i];
            var sourceProperty = FindPropertyByKey(sourceProperties, targetProperty.Key);
            if (sourceProperty is null ||
                sourceProperty.Declaration is MethodSignatureSyntax { AccessorKind: not AccessorKind.None } ||
                targetProperty.Declaration is MethodSignatureSyntax { AccessorKind: not AccessorKind.None })
            {
                return false;
            }

            if (!TryCollectVarianceOccurrences(
                    sourceProperty.Type,
                    targetProperty.Type,
                    sourceArgument,
                    targetArgument,
                    source.GenericSymbol,
                    argumentIndex,
                    VariancePolarity.Positive,
                    0,
                    ref allowed,
                    ref hasOccurrence))
            {
                return false;
            }
        }

        variance = hasOccurrence ? allowed : InferredVariance.Independent;
        return true;
    }

    private static bool TryCollectVarianceOccurrences(
        TsType rawSource,
        TsType rawTarget,
        TsType sourceArgument,
        TsType targetArgument,
        TypeSymbol? currentGenericSymbol,
        int argumentIndex,
        VariancePolarity polarity,
        int depth,
        ref InferredVariance allowed,
        ref bool hasOccurrence)
    {
        return TryCollectVarianceOccurrencesCore(
            rawSource,
            rawTarget,
            sourceArgument,
            targetArgument,
            currentGenericSymbol,
            argumentIndex,
            polarity,
            depth,
            ref allowed,
            ref hasOccurrence);
    }

    private static bool TryCollectVarianceOccurrencesCore(
        TsType rawSource,
        TsType rawTarget,
        TsType sourceArgument,
        TsType targetArgument,
        TypeSymbol? currentGenericSymbol,
        int argumentIndex,
        VariancePolarity polarity,
        int depth,
        ref InferredVariance allowed,
        ref bool hasOccurrence)
    {
        if (depth > 8)
        {
            return false;
        }

        if (MatchesVarianceArgument(rawSource, sourceArgument) &&
            MatchesVarianceArgument(rawTarget, targetArgument))
        {
            hasOccurrence = true;
            allowed &= polarity switch
            {
                VariancePolarity.Positive => InferredVariance.Covariant,
                VariancePolarity.Negative => InferredVariance.Contravariant,
                VariancePolarity.Bivariant => InferredVariance.Bivariant,
                _ => InferredVariance.Unknown,
            };
            return true;
        }

        if (TryGetIndexedAccessParts(rawSource, out var rawSourceObject, out var rawSourceIndex) &&
            TryGetIndexedAccessParts(rawTarget, out var rawTargetObject, out var rawTargetIndex))
        {
            if (MatchesVarianceArgument(rawSourceObject, sourceArgument) &&
                MatchesVarianceArgument(rawTargetObject, targetArgument))
            {
                hasOccurrence = true;
                allowed &= polarity switch
                {
                    VariancePolarity.Positive => InferredVariance.Covariant,
                    VariancePolarity.Negative => InferredVariance.Contravariant,
                    VariancePolarity.Bivariant => InferredVariance.Bivariant,
                    _ => InferredVariance.Unknown,
                };
                return true;
            }

            return TryCollectVarianceOccurrences(
                    rawSourceObject,
                    rawTargetObject,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    polarity,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence) &&
                TryCollectVarianceOccurrences(
                    rawSourceIndex,
                    rawTargetIndex,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    polarity,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence);
        }

        var source = Materialize(rawSource);
        var target = Materialize(rawTarget);
        if (MatchesVarianceArgument(source, sourceArgument) &&
            MatchesVarianceArgument(target, targetArgument))
        {
            hasOccurrence = true;
            allowed &= polarity switch
            {
                VariancePolarity.Positive => InferredVariance.Covariant,
                VariancePolarity.Negative => InferredVariance.Contravariant,
                VariancePolarity.Bivariant => InferredVariance.Bivariant,
                _ => InferredVariance.Unknown,
            };
            return true;
        }

        if (!MayContainVarianceArgument(source, sourceArgument) &&
            !MayContainVarianceArgument(target, targetArgument))
        {
            return true;
        }

        if (TryGetIndexedAccessParts(source, out var sourceIndexedObject, out var sourceIndexedType) &&
            TryGetIndexedAccessParts(target, out var targetIndexedObject, out var targetIndexedType))
        {
            if (MatchesVarianceArgument(sourceIndexedObject, sourceArgument) &&
                MatchesVarianceArgument(targetIndexedObject, targetArgument))
            {
                hasOccurrence = true;
                allowed &= polarity switch
                {
                    VariancePolarity.Positive => InferredVariance.Covariant,
                    VariancePolarity.Negative => InferredVariance.Contravariant,
                    VariancePolarity.Bivariant => InferredVariance.Bivariant,
                    _ => InferredVariance.Unknown,
                };
                return true;
            }

            return TryCollectVarianceOccurrences(
                    sourceIndexedObject,
                    targetIndexedObject,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    polarity,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence) &&
                TryCollectVarianceOccurrences(
                    sourceIndexedType,
                    targetIndexedType,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    polarity,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence);
        }

        if (TryGetIndexedAccessParts(source, out _, out _) ||
            TryGetIndexedAccessParts(target, out _, out _))
        {
            return false;
        }

        if (source is TypeAliasReference sourceAlias && target is TypeAliasReference targetAlias)
        {
            if (sourceAlias.Arguments.Count != targetAlias.Arguments.Count)
            {
                return false;
            }

            for (var i = 0; i < sourceAlias.Arguments.Count; i++)
            {
                if (!TryCollectVarianceOccurrences(
                        sourceAlias.Arguments[i],
                        targetAlias.Arguments[i],
                        sourceArgument,
                        targetArgument,
                        currentGenericSymbol,
                        argumentIndex,
                        polarity,
                        depth + 1,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            return true;
        }

        if (source is ConditionalType sourceConditional && target is ConditionalType targetConditional)
        {
            if (!TryCollectVarianceOccurrences(
                    sourceConditional.CheckType,
                    targetConditional.CheckType,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    VariancePolarity.Bivariant,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence) ||
                !TryCollectVarianceOccurrences(
                    sourceConditional.ExtendsType,
                    targetConditional.ExtendsType,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    VariancePolarity.Bivariant,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence))
            {
                return false;
            }

            if (sourceConditional.ResolvedTrueType is { } sourceTrue &&
                targetConditional.ResolvedTrueType is { } targetTrue &&
                !TryCollectVarianceOccurrences(
                    sourceTrue,
                    targetTrue,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    polarity,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence))
            {
                return false;
            }

            return sourceConditional.ResolvedFalseType is not { } sourceFalse ||
                targetConditional.ResolvedFalseType is not { } targetFalse ||
                TryCollectVarianceOccurrences(
                    sourceFalse,
                    targetFalse,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    polarity,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence);
        }

        if (source is KeyOfType sourceKeyOf && target is KeyOfType targetKeyOf)
        {
            return TryCollectVarianceOccurrences(
                sourceKeyOf.Target,
                targetKeyOf.Target,
                sourceArgument,
                targetArgument,
                currentGenericSymbol,
                argumentIndex,
                VariancePolarity.Bivariant,
                depth + 1,
                ref allowed,
                ref hasOccurrence);
        }

        if (source is InferenceConditionalType sourceInferenceConditional &&
            target is InferenceConditionalType targetInferenceConditional)
        {
            if (!TryCollectVarianceOccurrences(
                    sourceInferenceConditional.CheckType,
                    targetInferenceConditional.CheckType,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    VariancePolarity.Bivariant,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence) ||
                !TryCollectVarianceOccurrences(
                    sourceInferenceConditional.ExtendsType,
                    targetInferenceConditional.ExtendsType,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    VariancePolarity.Bivariant,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence))
            {
                return false;
            }

            foreach (var pair in sourceInferenceConditional.Environment)
            {
                if (targetInferenceConditional.Environment.TryGetValue(pair.Key, out var targetValue) &&
                    !TryCollectVarianceOccurrences(
                        pair.Value,
                        targetValue,
                        sourceArgument,
                        targetArgument,
                        currentGenericSymbol,
                        argumentIndex,
                        VariancePolarity.Bivariant,
                        depth + 1,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            return true;
        }

        if (source is MappedType sourceMappedType && target is MappedType targetMappedType)
        {
            if (sourceMappedType.ValueType is { } sourceMappedValue &&
                targetMappedType.ValueType is { } targetMappedValue &&
                !TryCollectVarianceOccurrences(
                    sourceMappedValue,
                    targetMappedValue,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    polarity,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence))
            {
                return false;
            }

            return TryCollectVarianceOccurrences(
                sourceMappedType.Constraint,
                targetMappedType.Constraint,
                sourceArgument,
                targetArgument,
                currentGenericSymbol,
                argumentIndex,
                VariancePolarity.Bivariant,
                depth + 1,
                ref allowed,
                ref hasOccurrence);
        }

        if (source is ErrorType || target is ErrorType ||
            source is DeferredType or NoInferType ||
            target is DeferredType or NoInferType)
        {
            return false;
        }

        if (source is UnionType sourceUnion && target is UnionType targetUnion)
        {
            if (sourceUnion.Types.Count != targetUnion.Types.Count)
            {
                return false;
            }

            for (var i = 0; i < sourceUnion.Types.Count; i++)
            {
                if (!TryCollectVarianceOccurrences(
                        sourceUnion.Types[i],
                        targetUnion.Types[i],
                        sourceArgument,
                        targetArgument,
                        currentGenericSymbol,
                        argumentIndex,
                        polarity,
                        depth + 1,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            return true;
        }

        if (source is UnionType || target is UnionType)
        {
            return false;
        }

        if (source is IntersectionType sourceIntersection && target is IntersectionType targetIntersection)
        {
            if (sourceIntersection.Types.Count != targetIntersection.Types.Count)
            {
                return false;
            }

            for (var i = 0; i < sourceIntersection.Types.Count; i++)
            {
                if (!TryCollectVarianceOccurrences(
                        sourceIntersection.Types[i],
                        targetIntersection.Types[i],
                        sourceArgument,
                        targetArgument,
                        currentGenericSymbol,
                        argumentIndex,
                        polarity,
                        depth + 1,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            return true;
        }

        if (source is IntersectionType || target is IntersectionType)
        {
            return false;
        }

        if (source is FunctionType sourceFunction && target is FunctionType targetFunction)
        {
            if (sourceFunction.TypePredicate is not null ||
                targetFunction.TypePredicate is not null ||
                sourceFunction.Parameters.Count != targetFunction.Parameters.Count)
            {
                return false;
            }

            VariancePolarity parameterPolarity;
            if (sourceFunction.BivariantParameters || targetFunction.BivariantParameters)
            {
                if (polarity != VariancePolarity.Positive)
                {
                    return false;
                }

                parameterPolarity = VariancePolarity.Bivariant;
            }
            else
            {
                parameterPolarity = polarity == VariancePolarity.Positive
                    ? VariancePolarity.Negative
                    : polarity == VariancePolarity.Negative
                        ? VariancePolarity.Positive
                        : VariancePolarity.Bivariant;
            }

            for (var i = 0; i < sourceFunction.Parameters.Count; i++)
            {
                if (sourceFunction.BivariantParameters || targetFunction.BivariantParameters)
                {
                    var sourceParameterType = sourceFunction.Parameters[i].Type;
                    var targetParameterType = targetFunction.Parameters[i].Type;
                    var sourceCallbackType = RemoveNullishForCallbackRelation(sourceParameterType);
                    var targetCallbackType = RemoveNullishForCallbackRelation(targetParameterType);
                    if (ContainsUndefinedOrNullForRelation(sourceParameterType) ==
                            ContainsUndefinedOrNullForRelation(targetParameterType) &&
                        sourceCallbackType is FunctionType sourceCallback &&
                        targetCallbackType is FunctionType targetCallback &&
                        sourceCallback.TypePredicate is null &&
                        targetCallback.TypePredicate is null &&
                        sourceCallback.Parameters.Count == targetCallback.Parameters.Count)
                    {
                        // Provenance: pinned typescript-go internal/checker/relater.go
                        // compareSignaturesRelated callback path. Callback parameters are compared in
                        // reverse signature order with SignatureCheckModeBivariantCallback, which makes
                        // the callback's own parameters covariant and its return type bivariant relative
                        // to the enclosing method parameter.
                        for (var callbackIndex = 0; callbackIndex < sourceCallback.Parameters.Count; callbackIndex++)
                        {
                            if (!TryCollectVarianceOccurrences(
                                    sourceCallback.Parameters[callbackIndex].Type,
                                    targetCallback.Parameters[callbackIndex].Type,
                                    sourceArgument,
                                    targetArgument,
                                    currentGenericSymbol,
                                    argumentIndex,
                                    VariancePolarity.Positive,
                                    depth + 2,
                                    ref allowed,
                                    ref hasOccurrence))
                            {
                                return false;
                            }
                        }

                        if (!TryCollectVarianceOccurrences(
                                sourceCallback.ReturnType,
                                targetCallback.ReturnType,
                                sourceArgument,
                                targetArgument,
                                currentGenericSymbol,
                                argumentIndex,
                                VariancePolarity.Bivariant,
                                depth + 2,
                                ref allowed,
                                ref hasOccurrence))
                        {
                            return false;
                        }

                        continue;
                    }
                }

                if (!TryCollectVarianceOccurrences(
                        sourceFunction.Parameters[i].Type,
                        targetFunction.Parameters[i].Type,
                        sourceArgument,
                        targetArgument,
                        currentGenericSymbol,
                        argumentIndex,
                        parameterPolarity,
                        depth + 1,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            return TryCollectVarianceOccurrences(
                sourceFunction.ReturnType,
                targetFunction.ReturnType,
                sourceArgument,
                targetArgument,
                currentGenericSymbol,
                argumentIndex,
                polarity,
                depth + 1,
                ref allowed,
                ref hasOccurrence);
        }

        if (source is FunctionType || target is FunctionType)
        {
            return false;
        }

        if (source is ConstructorType sourceConstructor && target is ConstructorType targetConstructor)
        {
            if (sourceConstructor.Parameters.Count != targetConstructor.Parameters.Count)
            {
                return false;
            }

            for (var i = 0; i < sourceConstructor.Parameters.Count; i++)
            {
                if (!TryCollectVarianceOccurrences(
                        sourceConstructor.Parameters[i].Type,
                        targetConstructor.Parameters[i].Type,
                        sourceArgument,
                        targetArgument,
                        currentGenericSymbol,
                        argumentIndex,
                        VariancePolarity.Bivariant,
                        depth + 1,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            return TryCollectVarianceOccurrences(
                sourceConstructor.InstanceType,
                targetConstructor.InstanceType,
                sourceArgument,
                targetArgument,
                currentGenericSymbol,
                argumentIndex,
                polarity,
                depth + 1,
                ref allowed,
                ref hasOccurrence);
        }

        if (source is ConstructorType || target is ConstructorType)
        {
            return false;
        }

        if (source is ArrayType sourceArray && target is ArrayType targetArray)
        {
            return TryCollectVarianceOccurrences(
                sourceArray.ElementType,
                targetArray.ElementType,
                sourceArgument,
                targetArgument,
                currentGenericSymbol,
                argumentIndex,
                polarity,
                depth + 1,
                ref allowed,
                ref hasOccurrence);
        }

        if (source is ArrayType || target is ArrayType)
        {
            return false;
        }

        if (source is TupleType sourceTuple && target is TupleType targetTuple)
        {
            if (sourceTuple.ElementTypes.Count != targetTuple.ElementTypes.Count ||
                sourceTuple.IsReadonly != targetTuple.IsReadonly)
            {
                return false;
            }

            for (var i = 0; i < sourceTuple.ElementTypes.Count; i++)
            {
                if (sourceTuple.IsOptionalElement(i) != targetTuple.IsOptionalElement(i) ||
                    sourceTuple.IsRestElement(i) != targetTuple.IsRestElement(i) ||
                    !TryCollectVarianceOccurrences(
                        sourceTuple.ElementTypes[i],
                        targetTuple.ElementTypes[i],
                        sourceArgument,
                        targetArgument,
                        currentGenericSymbol,
                        argumentIndex,
                        polarity,
                        depth + 1,
                        ref allowed,
                        ref hasOccurrence))
                {
                    return false;
                }
            }

            return true;
        }

        if (source is TupleType || target is TupleType)
        {
            return false;
        }

        if (source is ObjectType sourceObject && target is ObjectType targetObject)
        {
            if (sourceObject.GenericSymbol is { } sourceGenericSymbol &&
                targetObject.GenericSymbol is { } targetGenericSymbol &&
                ReferenceEquals(sourceGenericSymbol, targetGenericSymbol))
            {
                if (ReferenceEquals(sourceGenericSymbol, currentGenericSymbol))
                {
                    // Provenance: pinned typescript-go internal/checker/relater.go
                    // getVariancesWorker returns an empty digest for a generic that re-enters its
                    // own variance query. The recursive relation is therefore unknown rather than
                    // an observable covariance/contravariance contribution.
                    return true;
                }

                var sourceNestedArguments = GetTypeArgumentValues(sourceObject);
                var targetNestedArguments = GetTypeArgumentValues(targetObject);
                if (sourceNestedArguments.Count != targetNestedArguments.Count)
                {
                    return false;
                }

                for (var i = 0; i < sourceNestedArguments.Count; i++)
                {
                    if (!MayContainVarianceArgument(sourceNestedArguments[i], sourceArgument) &&
                        !MayContainVarianceArgument(targetNestedArguments[i], targetArgument))
                    {
                        continue;
                    }

                    var nestedPolarity = polarity;
                    if (sourceGenericSymbol is InterfaceSymbol or ClassSymbol &&
                        TryInferArgumentVariance(
                            sourceObject,
                            targetObject,
                            i,
                            sourceNestedArguments[i],
                            targetNestedArguments[i],
                            out var nestedVariance))
                    {
                        if ((nestedVariance & InferredVariance.AllowsStructuralFallback) != 0 &&
                            t_varianceProbeDepth > 0)
                        {
                            t_varianceProbeReliability |=
                                nestedVariance & InferredVariance.AllowsStructuralFallback;
                        }

                        switch (nestedVariance & InferredVariance.VarianceMask)
                        {
                            case InferredVariance.Independent:
                                continue;
                            case InferredVariance.Covariant:
                                break;
                            case InferredVariance.Contravariant:
                                nestedPolarity = polarity switch
                                {
                                    VariancePolarity.Positive => VariancePolarity.Negative,
                                    VariancePolarity.Negative => VariancePolarity.Positive,
                                    _ => VariancePolarity.Bivariant,
                                };
                                break;
                            case InferredVariance.Bivariant:
                                nestedPolarity = VariancePolarity.Bivariant;
                                break;
                            default:
                                hasOccurrence = true;
                                allowed = InferredVariance.Invariant;
                                continue;
                        }
                    }
                    else if (sourceGenericSymbol is InterfaceSymbol or ClassSymbol)
                    {
                        if (t_activeDeclarationVarianceSymbols?.Contains(sourceGenericSymbol) == true)
                        {
                            t_varianceCycleHits++;
                            nestedPolarity = VariancePolarity.Bivariant;
                        }
                        else
                        {
                            return false;
                        }
                    }

                    if (!TryCollectVarianceOccurrences(
                            sourceNestedArguments[i],
                            targetNestedArguments[i],
                            sourceArgument,
                            targetArgument,
                            currentGenericSymbol,
                            argumentIndex,
                            nestedPolarity,
                            depth + 1,
                            ref allowed,
                            ref hasOccurrence))
                    {
                        return false;
                    }
                }

                return true;
            }

            if (sourceObject.GenericSymbol is null && targetObject.GenericSymbol is null)
            {
                if (sourceObject.TypeArguments is { Count: > 0 } sourceTypeArguments &&
                    targetObject.TypeArguments is { Count: > 0 } targetTypeArguments)
                {
                    foreach (var pair in sourceTypeArguments)
                    {
                        if (string.Equals(pair.Key, "this", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (targetTypeArguments.TryGetValue(pair.Key, out var targetTypeArgument) &&
                            !TryCollectVarianceOccurrences(
                                pair.Value,
                                targetTypeArgument,
                                sourceArgument,
                                targetArgument,
                                currentGenericSymbol,
                                argumentIndex,
                                polarity,
                                depth + 1,
                                ref allowed,
                                ref hasOccurrence))
                        {
                            return false;
                        }
                    }
                }

                var sourceProperties = sourceObject.Properties;
                var targetProperties = targetObject.Properties;
                if (sourceProperties.Count != targetProperties.Count)
                {
                    return false;
                }

                for (var i = 0; i < targetProperties.Count; i++)
                {
                    var targetProperty = targetProperties[i];
                    var sourceProperty = FindPropertyByKey(sourceProperties, targetProperty.Key);
                    if (sourceProperty is null ||
                        !TryCollectVarianceOccurrences(
                            sourceProperty.Type,
                            targetProperty.Type,
                            sourceArgument,
                            targetArgument,
                            currentGenericSymbol,
                            argumentIndex,
                            polarity,
                            depth + 1,
                            ref allowed,
                            ref hasOccurrence))
                    {
                        return false;
                    }
                }

                return true;
            }

            // Both sides are object types from unrelated generic symbols (for example a
            // tuple's value element reached while measuring the key parameter). Treat
            // such subtrees as neutral rather than aborting variance inference.
            return true;
        }

        if (source is TypeParameterType sourceParameterWithConstraint &&
            target is TypeParameterType targetParameterWithConstraint)
        {
            var sourceConstraint = sourceParameterWithConstraint.ActualConstraint ??
                sourceParameterWithConstraint.Constraint;
            var targetConstraint = targetParameterWithConstraint.ActualConstraint ??
                targetParameterWithConstraint.Constraint;
            if (sourceConstraint is null || targetConstraint is null)
            {
                return false;
            }

            if (ReferenceEquals(sourceParameterWithConstraint.Identity, TypeResolver.ThisTypeIdentity) &&
                ReferenceEquals(targetParameterWithConstraint.Identity, TypeResolver.ThisTypeIdentity) &&
                Materialize(sourceConstraint) is ObjectType sourceThisObject &&
                Materialize(targetConstraint) is ObjectType targetThisObject &&
                sourceThisObject.TypeArguments is { Count: > 0 } sourceThisArguments &&
                targetThisObject.TypeArguments is { Count: > 0 } targetThisArguments)
            {
                foreach (var pair in sourceThisArguments)
                {
                    if (string.Equals(pair.Key, "this", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (targetThisArguments.TryGetValue(pair.Key, out var targetThisArgument) &&
                        !TryCollectVarianceOccurrences(
                            pair.Value,
                            targetThisArgument,
                            sourceArgument,
                            targetArgument,
                            currentGenericSymbol,
                            argumentIndex,
                            polarity,
                            depth + 1,
                            ref allowed,
                            ref hasOccurrence))
                    {
                        return false;
                    }
                }

                return true;
            }

            if (ReferenceEquals(sourceParameterWithConstraint.Identity, TypeResolver.ThisTypeIdentity) &&
                ReferenceEquals(targetParameterWithConstraint.Identity, TypeResolver.ThisTypeIdentity))
            {
                return TryCollectVarianceOccurrences(
                    sourceConstraint,
                    targetConstraint,
                    sourceArgument,
                    targetArgument,
                    currentGenericSymbol,
                    argumentIndex,
                    polarity,
                    depth + 1,
                    ref allowed,
                    ref hasOccurrence);
            }

            return !ReferenceEquals(sourceParameterWithConstraint.Identity, TypeResolver.ThisTypeIdentity) &&
                !ReferenceEquals(targetParameterWithConstraint.Identity, TypeResolver.ThisTypeIdentity);
        }

        if (source is TypeParameterType || target is TypeParameterType)
        {
            return false;
        }

        if (source is ObjectType || target is ObjectType)
        {
            // One side is a non-object type and cannot carry the measured variance.
            return false;
        }

        return source is PrimitiveType or LiteralType or EnumType or TypeParameterType or
            InferTypePlaceholder or OpaqueType &&
            target is PrimitiveType or LiteralType or EnumType or TypeParameterType or
            InferTypePlaceholder or OpaqueType;
    }

    private static bool MatchesVarianceArgument(TsType candidate, TsType argument) =>
        ReferenceEquals(candidate, argument) ||
        candidate is TypeParameterType candidateParameter &&
        argument is TypeParameterType argumentParameter &&
        ReferenceEquals(candidateParameter.Identity, argumentParameter.Identity);

    private static bool MayContainVarianceArgument(
        TsType rawType,
        TsType rawArgument,
        int depth = 0) =>
        MayContainVarianceArgument(
            rawType,
            rawArgument,
            new HashSet<TsType>(ReferenceEqualityComparer.Instance),
            depth);

    private static bool MayContainVarianceArgument(
        TsType rawType,
        TsType rawArgument,
        HashSet<TsType> active,
        int depth)
    {
        var type = Materialize(rawType);
        if (MatchesVarianceArgument(type, rawArgument))
        {
            return true;
        }

        if (depth > 16)
        {
            return true;
        }

        if (type is PrimitiveType or LiteralType or EnumType or OpaqueType or ErrorType or
            InferTypePlaceholder)
        {
            return false;
        }

        if (!active.Add(type))
        {
            return false;
        }

        try
        {
            return type switch
            {
                NoInferType noInfer => MayContainVarianceArgument(noInfer.Inner, rawArgument, active, depth + 1),
                TypeParameterType parameter =>
                    ReferenceEquals(parameter.Identity, TypeResolver.ThisTypeIdentity) &&
                    ((parameter.ActualConstraint is { } actual &&
                      MayContainVarianceArgument(actual, rawArgument, active, depth + 1)) ||
                     (parameter.Constraint is { } constraint &&
                      MayContainVarianceArgument(constraint, rawArgument, active, depth + 1))),
                ArrayType array => MayContainVarianceArgument(array.ElementType, rawArgument, active, depth + 1),
                TupleType tuple => tuple.ElementTypes.Any(element =>
                    MayContainVarianceArgument(element, rawArgument, active, depth + 1)),
                UnionType union => union.Types.Any(member =>
                    MayContainVarianceArgument(member, rawArgument, active, depth + 1)),
                IntersectionType intersection => intersection.Types.Any(member =>
                    MayContainVarianceArgument(member, rawArgument, active, depth + 1)),
                FunctionType function =>
                    MayContainVarianceArgument(function.ReturnType, rawArgument, active, depth + 1) ||
                    function.Parameters.Any(parameter =>
                        MayContainVarianceArgument(parameter.Type, rawArgument, active, depth + 1)) ||
                    (function.ContextualThisType is not null &&
                        MayContainVarianceArgument(function.ContextualThisType, rawArgument, active, depth + 1)) ||
                    function.TypeParameters.Any(parameter =>
                        parameter.ActualConstraint is { } typeParameterConstraint &&
                        MayContainVarianceArgument(typeParameterConstraint, rawArgument, active, depth + 1)),
                ConstructorType constructor =>
                    MayContainVarianceArgument(constructor.InstanceType, rawArgument, active, depth + 1) ||
                    constructor.Parameters.Any(parameter =>
                        MayContainVarianceArgument(parameter.Type, rawArgument, active, depth + 1)),
                TypeAliasReference aliasReference => aliasReference.Arguments.Any(argument =>
                    MayContainVarianceArgument(argument, rawArgument, active, depth + 1)),
                ConditionalType conditional =>
                    MayContainVarianceArgument(conditional.CheckType, rawArgument, active, depth + 1) ||
                    MayContainVarianceArgument(conditional.ExtendsType, rawArgument, active, depth + 1) ||
                    conditional.HasLazyTrueType ||
                    conditional.HasLazyFalseType ||
                    conditional.ResolvedTrueType is { } trueType &&
                    MayContainVarianceArgument(trueType, rawArgument, active, depth + 1) ||
                    conditional.ResolvedFalseType is { } falseType &&
                    MayContainVarianceArgument(falseType, rawArgument, active, depth + 1),
                InferenceConditionalType inferenceConditional =>
                    MayContainVarianceArgument(inferenceConditional.CheckType, rawArgument, active, depth + 1) ||
                    MayContainVarianceArgument(inferenceConditional.ExtendsType, rawArgument, active, depth + 1) ||
                    inferenceConditional.Environment.Values.Any(value =>
                        MayContainVarianceArgument(value, rawArgument, active, depth + 1)),
                DeferredTypeReference deferredReference =>
                    MayContainVarianceArgument(deferredReference.Target, rawArgument, active, depth + 1),
                MappedType mapped =>
                    (mapped.ValueType is { } mappedValue &&
                     MayContainVarianceArgument(mappedValue, rawArgument, active, depth + 1)) ||
                    MayContainVarianceArgument(mapped.Constraint, rawArgument, active, depth + 1),
                ObjectType { GenericSymbol: not null } obj =>
                    GetTypeArgumentValues(obj).Any(argument =>
                        MayContainVarianceArgument(argument, rawArgument, active, depth + 1)),
                ObjectType obj =>
                    (GetTypeArgumentValues(obj) is { Count: > 0 } typeArguments &&
                     typeArguments.Any(argument =>
                         MayContainVarianceArgument(argument, rawArgument, active, depth + 1))) ||
                    obj.Properties.Any(property =>
                        MayContainVarianceArgument(property.Type, rawArgument, active, depth + 1)) ||
                    obj.IndexSignatures.Any(signature =>
                        MayContainVarianceArgument(signature.ValueType, rawArgument, active, depth + 1)) ||
                    obj.CallSignatures.Any(signature =>
                        MayContainVarianceArgument(signature.ReturnType, rawArgument, active, depth + 1) ||
                        (signature.ContextualThisType is not null &&
                         MayContainVarianceArgument(signature.ContextualThisType, rawArgument, active, depth + 1))) ||
                    obj.ConstructSignatures.Any(signature =>
                        MayContainVarianceArgument(signature.InstanceType, rawArgument, active, depth + 1)),
                DeferredType when TryGetIndexedAccessParts(type, out var deferredObject, out var deferredType) =>
                    MayContainVarianceArgument(deferredObject, rawArgument, active, depth + 1) ||
                    MayContainVarianceArgument(deferredType, rawArgument, active, depth + 1),
                DeferredType => true,
                _ => true,
            };
        }
        finally
        {
            active.Remove(type);
        }
    }

    private static IReadOnlyList<TsType>? GetOrderedTypeArguments(
        ObjectType instance,
        IReadOnlyList<TypeParameterSyntax> parameters)
    {
        if (instance.GenericArguments is { Count: > 0 } genericArguments &&
            genericArguments.Count == parameters.Count)
        {
            return genericArguments;
        }

        if (instance.TypeArguments is not { } typeArguments)
        {
            return null;
        }

        var ordered = new TsType[parameters.Count];
        for (var i = 0; i < parameters.Count; i++)
        {
            if (!typeArguments.TryGetValue(parameters[i].Name.Value, out var argument))
            {
                return null;
            }

            ordered[i] = argument;
        }

        return ordered;
    }

    internal static IReadOnlyList<TsType> GetTypeArgumentValues(
        ObjectType instance,
        IReadOnlyDictionary<string, TsType>? suppliedArguments = null)
    {
        var typeArguments = suppliedArguments ?? instance.TypeArguments;
        if (suppliedArguments is null &&
            instance.GenericArguments is { Count: > 0 } genericArguments)
        {
            return genericArguments;
        }

        if (typeArguments is { Count: > 0 } &&
            instance.GenericSymbol is { } genericSymbol &&
            TryGetGenericTypeParameters(genericSymbol, out var parameters) &&
            parameters.Count == typeArguments.Count)
        {
            var ordered = new TsType[parameters.Count];
            var complete = true;
            for (var i = 0; i < parameters.Count; i++)
            {
                if (!typeArguments.TryGetValue(parameters[i].Name.Value, out ordered[i]!))
                {
                    complete = false;
                    break;
                }
            }

            if (complete)
            {
                return ordered;
            }
        }

        return typeArguments?.Values.ToArray() ?? [];
    }

    private static bool TryGetGenericTypeParameters(
        TypeSymbol? symbol,
        out IReadOnlyList<TypeParameterSyntax> parameters)
    {
        switch (symbol)
        {
            case InterfaceSymbol interfaceSymbol:
                parameters = interfaceSymbol.EffectiveTypeParameters;
                return true;
            case TypeAliasSymbol aliasSymbol:
                parameters = aliasSymbol.Declaration.TypeParameters;
                return true;
            case ClassSymbol classSymbol:
                parameters = classSymbol.Declaration.TypeParameters;
                return true;
            default:
                parameters = [];
                return false;
        }
    }

    private static bool IsArrayLikeTargetAssignableTo(
        ArrayType source,
        ObjectType target,
        HashSet<ComparisonPair> active)
    {
        var freshElements = source.ElementType is UnionType { FreshLiteralElements: { Count: > 0 } elements }
            ? elements
            : null;
        return IsArrayLikeTargetAssignableTo(
            source.ElementType,
            target,
            active,
            source.IsReadonly,
            freshElements?.Count,
            freshElements is null ? null : index => freshElements[index]);
    }

    // Provenance: pinned typescript-go internal/checker/relater.go
    // isRelatedTo / unionOrIntersectionRelatedTo / propertiesRelatedTo. A weak target
    // suppresses its common-property check while relating a constituent of a target
    // intersection; the array or tuple then relates its apparent members to any matching
    // optional properties. Missing optional properties are valid, but overlapping members
    // such as length or push must still be checked by type.
    private static bool IsArrayOrTupleAssignableToWeakObject(
        TsType source,
        ObjectType target,
        HashSet<ComparisonPair> active)
    {
        foreach (var targetProperty in target.Properties)
        {
            if (TryGetArrayOrTuplePropertyTypeForRelation(
                    source,
                    targetProperty,
                    out var sourcePropertyType,
                    out var sourcePropertyIsOptional))
            {
                var targetPropertyType = AddOptionalPropertyUndefinedForRelation(
                    targetProperty.Type,
                    targetProperty.IsOptional && !ExactOptionalPropertyTypes);
                if (sourcePropertyIsOptional && !ExactOptionalPropertyTypes)
                {
                    sourcePropertyType = AddOptionalPropertyUndefinedForRelation(sourcePropertyType, isOptional: true);
                }

                if (!IsAssignableTo(sourcePropertyType, targetPropertyType, active, out _))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsArrayLikeTargetAssignableTo(
        TupleType source,
        TsType elementType,
        ObjectType target,
        HashSet<ComparisonPair> active)
    {
        var minimumLength = source.ElementTypes.Count;
        for (var i = 0; i < source.ElementTypes.Count; i++)
        {
            if (source.IsOptionalElement(i))
            {
                minimumLength = i;
                break;
            }
        }

        return IsArrayLikeTargetAssignableTo(
            elementType,
            target,
            active,
            source.IsReadonly,
            minimumLength,
            index => index < source.ElementTypes.Count ? source.ElementTypes[index] : elementType);
    }

    private static bool IsArrayLikeTargetAssignableTo(
        TsType elementType,
        ObjectType target,
        HashSet<ComparisonPair> active,
        bool sourceIsReadonly,
        int? knownMinimumLength,
        Func<int, TsType>? knownElementAt)
    {
        var targetName = target.Name ?? target.AliasDisplayName;
        var baseName = targetName is null ? null : BaseGenericName(targetName);
        var isBuiltInArrayLike = baseName is "Iterable" or "IterableIterator" or "ArrayLike" or "ConcatArray" or "Array" or "ReadonlyArray";
        var isDerivedArray = target.IsArrayDerived && target.ArrayElementType is not null;
        var numericProperties = target.Properties
            .Where(static property => TryGetNumericPropertyIndex(property.Name, out _))
            .ToArray();
        var numericIndex = target.IndexSignatures.FirstOrDefault(static signature => signature.KeyType.DisplayName == "number");
        var stringIndex = target.IndexSignatures.FirstOrDefault(static signature => signature.KeyType.DisplayName == "string");
        var hasAnyStringIndex = stringIndex is not null && Materialize(stringIndex.ValueType).IsAny;
        var hasStructuralLength = target.Properties.Any(static property => property.Name == "length");
        if (!isBuiltInArrayLike && !isDerivedArray && numericProperties.Length == 0 && numericIndex is null &&
            !hasStructuralLength && !hasAnyStringIndex)
        {
            return false;
        }

        if (sourceIsReadonly &&
            (baseName == "Array" ||
             isDerivedArray && target.Properties.Any(static property => property.Name is "push" or "pop" or "shift" or "unshift" or "splice" or "sort" or "reverse")))
        {
            return false;
        }

        if (isDerivedArray && !IsAssignableTo(elementType, target.ArrayElementType!, active, out _))
        {
            return false;
        }

        if (numericIndex is not null && !IsAssignableTo(elementType, numericIndex.ValueType, active, out _))
        {
            return false;
        }

        if (!isBuiltInArrayLike)
        {
            foreach (var property in target.Properties)
            {
                if (property.IsOptional)
                {
                    continue;
                }

                if (TryGetNumericPropertyIndex(property.Name, out var index))
                {
                    if (!knownMinimumLength.HasValue || index >= knownMinimumLength.Value || knownElementAt is null)
                    {
                        return false;
                    }

                    var elementAt = knownElementAt(index);
                    if (!IsAssignableTo(elementAt, property.Type, active, out _))
                    {
                        return false;
                    }

                    continue;
                }

                if (property.Name == "length" && IsAssignableTo(PrimitiveType.Number, property.Type, active, out _))
                {
                    continue;
                }

                if (!isDerivedArray)
                {
                    return false;
                }
            }
        }

        if (isBuiltInArrayLike && target.TypeArguments is { Count: > 0 } arguments)
        {
            foreach (var argument in arguments.Values)
            {
                if (!IsAssignableTo(elementType, argument, active, out _))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool TryGetNumericPropertyIndex(string name, out int index)
    {
        if (name.Length > 0 &&
            name.All(static character => character is >= '0' and <= '9') &&
            int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out index))
        {
            return true;
        }

        index = -1;
        return false;
    }

    private static string BaseGenericName(string name)
    {
        var angle = name.IndexOf('<');
        return angle >= 0 ? name[..angle] : name;
    }

    private static bool IsConstructorAssignableTo(
        ConstructorType source,
        ConstructorType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        failure = null;
        if (source.IsAbstract && !target.IsAbstract)
        {
            failure = new RelationFailure(
                $"Type '{FormatConstructorSignatureDisplay(source)}' is not assignable to type '{FormatConstructorSignatureDisplay(target)}'.",
                ["  Cannot assign an abstract constructor type to a non-abstract constructor type."]);
            return false;
        }

        var sourceAccessibility = ClassConstructSignatureMetadataStore.GetAccessibility(source);
        var targetAccessibility = ClassConstructSignatureMetadataStore.GetAccessibility(target);
        if (sourceAccessibility > targetAccessibility)
        {
            failure = new RelationFailure(
                $"Type '{FormatConstructorSignatureDisplay(source)}' is not assignable to type '{FormatConstructorSignatureDisplay(target)}'.",
                [
                    $"  Cannot assign a '{AccessibilityDisplayName(sourceAccessibility)}' constructor type to a '{AccessibilityDisplayName(targetAccessibility)}' constructor type.",
                ]);
            return false;
        }

        if (IsFunctionAssignableTo(
                new FunctionType(
                    source.Parameters,
                    source.InstanceType,
                    source.Name,
                    typeParameters: source.TypeParameters),
                new FunctionType(
                    target.Parameters,
                    target.InstanceType,
                    target.Name,
                    typeParameters: target.TypeParameters),
                active,
                out _,
                bivariantParameters: false))
        {
            return true;
        }

        var sourceDisplay = FormatConstructorSignatureDisplay(source);
        var targetDisplay = FormatConstructorSignatureDisplay(target);
        var sourceParameters = source.Parameters;
        var sourceInstanceType = source.InstanceType;
        if (source.TypeParameters.Count > 0)
        {
            var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
            var sourceFunction = new FunctionType(
                source.Parameters,
                source.InstanceType,
                source.Name,
                typeParameters: source.TypeParameters);
            var targetFunction = new FunctionType(
                target.Parameters,
                target.InstanceType,
                target.Name,
                typeParameters: target.TypeParameters);
            InferFunctionTypeParameters(sourceFunction, targetFunction, mapping);

            if (target.TypeParameters.Count > 0)
            {
                var usedTargetParameters = new HashSet<object>(ReferenceEqualityComparer.Instance);
                foreach (var inferred in mapping.Values)
                {
                    if (inferred is TypeParameterType inferredParameter &&
                        target.TypeParameters.Any(parameter => ReferenceEquals(parameter.Identity, inferredParameter.Identity)))
                    {
                        usedTargetParameters.Add(inferredParameter.Identity);
                    }
                }

                foreach (var sourceParameter in source.TypeParameters)
                {
                    if (mapping.ContainsKey(sourceParameter.Identity))
                    {
                        continue;
                    }

                    var fallback = target.TypeParameters.FirstOrDefault(parameter =>
                            parameter.Name == sourceParameter.Name && !usedTargetParameters.Contains(parameter.Identity)) ??
                        target.TypeParameters.FirstOrDefault(parameter => !usedTargetParameters.Contains(parameter.Identity));
                    if (fallback is not null)
                    {
                        mapping[sourceParameter.Identity] = fallback;
                        usedTargetParameters.Add(fallback.Identity);
                    }
                }
            }

            ResolveSignatureTypeParameterConstraints(
                source.TypeParameters,
                mapping,
                active,
                PrimitiveType.Unknown);

            sourceParameters = source.Parameters
                .Select(parameter => parameter with { Type = Substitute(parameter.Type, mapping) })
                .ToArray();
            sourceInstanceType = Substitute(source.InstanceType, mapping);
        }

        var targetHasRest = target.Parameters.LastOrDefault()?.IsRest == true;
        var sourceRequired = sourceParameters.Count(static parameter => !parameter.IsOptional && !parameter.IsRest);
        if (!targetHasRest && sourceRequired > target.Parameters.Count)
        {
            failure = new RelationFailure(
                $"Type '{sourceDisplay}' is not assignable to type '{targetDisplay}'.",
                [$"  Target signature provides too few arguments. Expected {target.Parameters.Count} or more, but got {sourceRequired}."]);
            return false;
        }

        var count = Math.Min(sourceParameters.Count, target.Parameters.Count);
        for (var i = 0; i < count; i++)
        {
            var sourceParameter = sourceParameters[i];
            var targetParameter = target.Parameters[i];
            var targetParameterType = GetParameterRelationType(targetParameter);
            var sourceParameterType = GetParameterRelationType(sourceParameter);
            if (!sourceParameter.IsRest &&
                !targetParameter.IsRest &&
                sourceParameterType is FunctionType sourceCallback &&
                targetParameterType is FunctionType targetCallback &&
                sourceCallback.TypePredicate is null &&
                targetCallback.TypePredicate is null)
            {
                if (!IsCallbackAssignableTo(
                        sourceCallback,
                        targetCallback,
                        bivariantReturn: false,
                        active,
                        out var callbackFailure))
                {
                    var detail = callbackFailure ?? Mismatch(sourceCallback, targetCallback);
                    failure = detail
                        .Nest($"Types of parameters '{sourceParameter.Name}' and '{targetParameter.Name}' are incompatible.")
                        .Nest($"Type '{sourceDisplay}' is not assignable to type '{targetDisplay}'.");
                    return false;
                }

                continue;
            }

            if (!IsAssignableTo(targetParameterType, sourceParameterType, active, out var parameterFailure))
            {
                failure = (parameterFailure ?? Mismatch(targetParameterType, sourceParameterType))
                    .Nest($"Types of parameters '{sourceParameter.Name}' and '{targetParameter.Name}' are incompatible.")
                    .Nest($"Type '{sourceDisplay}' is not assignable to type '{targetDisplay}'.");
                return false;
            }
        }

        if (target.InstanceType is not PrimitiveType { DisplayName: "void" } &&
            !IsAssignableTo(sourceInstanceType, target.InstanceType, active, out var instanceFailure))
        {
            failure = (instanceFailure ?? Mismatch(sourceInstanceType, target.InstanceType))
                .Nest($"Type '{sourceDisplay}' is not assignable to type '{targetDisplay}'.");
            return false;
        }

        // `new (...args: any[]) => T` accepts any constructor whose instance type is T; each
        // concrete argument is checked against `any` by the callee. This is how wrapper types
        // such as built-in ErrorConstructor are stored in a generic base-class slot.
        if (target.Parameters.Count == 1 && target.Parameters[0].IsRest &&
            Materialize(target.Parameters[0].Type) is ArrayType { ElementType: var arbitraryElement } &&
            (arbitraryElement.IsAny || arbitraryElement is PrimitiveType { DisplayName: "unknown" }))
        {
            return true;
        }

        return true;
    }

    private static string AccessibilityDisplayName(
        ClassConstructSignatureMetadataStore.ConstructorAccessibility accessibility) =>
        accessibility switch
        {
            ClassConstructSignatureMetadataStore.ConstructorAccessibility.Private => "private",
            ClassConstructSignatureMetadataStore.ConstructorAccessibility.Protected => "protected",
            _ => "public",
        };

    private static string FormatConstructorSignatureDisplay(ConstructorType signature)
    {
        var typeParameters = signature.TypeParameters.Count == 0
            ? string.Empty
            : $"<{string.Join(", ", signature.TypeParameters.Select(static parameter => parameter.ActualConstraint is null ? parameter.Name : $"{parameter.Name} extends {parameter.ActualConstraint.DisplayName}"))}>";
        var parameters = string.Join(", ", signature.Parameters.Select(static parameter =>
            $"{(parameter.IsRest ? "..." : string.Empty)}{parameter.Name}{(parameter.IsOptional ? "?" : string.Empty)}: {parameter.Type.DisplayName}"));
        var name = signature.Name is { Length: > 0 } constructorName && constructorName != "anonymous"
            ? constructorName + typeParameters
            : typeParameters;
        var abstractPrefix = signature.IsAbstract ? "abstract " : string.Empty;
        return $"{abstractPrefix}new {name}({parameters}) => {signature.InstanceType.DisplayName}";
    }

    private static bool SameTypeParameterDeclaration(
        IReadOnlyList<TypeParameterType> source,
        IReadOnlyList<TypeParameterType> target)
    {
        for (var i = 0; i < source.Count; i++)
        {
            if (!ReferenceEquals(source[i].Identity, target[i].Identity))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsFunctionAssignableTo(
        FunctionType source,
        FunctionType target,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure,
        bool bivariantParameters = false,
        bool bivariantReturn = false,
        bool callbackParameterMode = false)
    {
        failure = null;
        if (IsTopSignature(target))
        {
            // Provenance: pinned typescript-go internal/checker/relater.go
            // compareSignaturesRelated/isTopSignature accepts a target rest signature whose
            // rest element is any/never and whose return is any/unknown before relating
            // individual parameters.
            return true;
        }

        string? top = null;
        string Top() => top ??= $"Type '{source.DisplayName}' is not assignable to type '{target.DisplayName}'.";
        // Provenance: pinned typescript-go internal/checker/relater.go compareSignaturesRelated.
        // strictVariance is disabled for method/constructor targets, callback-mode comparisons,
        // and configurations with strictFunctionTypes disabled; in those cases parameters are
        // related bivariantly (contravariant failure falls back to the covariant direction) and
        // nested callbacks use SignatureCheckModeBivariantCallback.
        var strictVariance = !callbackParameterMode && !bivariantParameters && StrictFunctionTypes;
        // Provenance: pinned typescript-go internal/checker/relater.go compareSignaturesRelated.
        // A signature-level this parameter is compared only when the source has a non-void this
        // type and the target has a this type; a missing source this is compatible.
        if (source.ThisParameter is { } sourceThisParameter &&
            sourceThisParameter.Type is not PrimitiveType { DisplayName: "void" } &&
            target.ThisParameter is { } targetThisParameter)
        {
            var thisRelated = IsAssignableTo(
                targetThisParameter.Type,
                sourceThisParameter.Type,
                active,
                out _);
            if (!thisRelated && !strictVariance)
            {
                thisRelated = IsAssignableTo(
                    sourceThisParameter.Type,
                    targetThisParameter.Type,
                    active,
                    out _);
            }

            if (!thisRelated)
            {
                failure = new RelationFailure(
                    DiagnosticMessages.Format(2685),
                    []).Nest(Top());
                return false;
            }
        }

        var hasSourceParameters = source.TypeParameters.Count > 0;
        Dictionary<object, TsType>? mapping = null;
        var sameMethodDeclaration = hasSourceParameters &&
            source.TypeParameters.Count == target.TypeParameters.Count &&
            SameTypeParameterDeclaration(source.TypeParameters, target.TypeParameters);
        if (hasSourceParameters)
        {
            mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
            // Relate a generic source signature by instantiating its type parameters in the
            // context of the target signature (TypeScript's instantiateSignatureInContextOf).
            // Mapping type parameters by spelling/position fails for renamed or reordered
            // parameters and for signatures such as `<T>(x: T) => T` assigned to
            // `<A>(x: Box<A>) => Box<A>`, where T is inferred as the whole parameter type.
            InferFunctionTypeParameters(source, target, mapping);
            if (target.TypeParameters.Count > 0)
            {
                var usedTargetParameters = new HashSet<object>(ReferenceEqualityComparer.Instance);
                foreach (var inferred in mapping.Values)
                {
                    if (inferred is TypeParameterType inferredParameter &&
                        target.TypeParameters.Any(parameter => ReferenceEquals(parameter.Identity, inferredParameter.Identity)))
                    {
                        usedTargetParameters.Add(inferredParameter.Identity);
                    }
                }

                foreach (var sourceParameter in source.TypeParameters)
                {
                    if (mapping.ContainsKey(sourceParameter.Identity))
                    {
                        continue;
                    }

                    var fallback = target.TypeParameters.FirstOrDefault(parameter =>
                            parameter.Name == sourceParameter.Name && !usedTargetParameters.Contains(parameter.Identity)) ??
                        target.TypeParameters.FirstOrDefault(parameter => !usedTargetParameters.Contains(parameter.Identity));
                    if (fallback is not null)
                    {
                        mapping[sourceParameter.Identity] = fallback;
                        usedTargetParameters.Add(fallback.Identity);
                    }
                }
            }

            ResolveSignatureTypeParameterConstraints(
                source.TypeParameters,
                mapping,
                active,
                PrimitiveType.Any);

            for (var i = 0; i < source.TypeParameters.Count && !sameMethodDeclaration; i++)
            {
                var sourceParameter = source.TypeParameters[i];
                if (sourceParameter.ActualConstraint is null ||
                    mapping[sourceParameter.Identity] is not TypeParameterType inferredType)
                {
                    continue;
                }

                var mappedConstraint = Substitute(sourceParameter.ActualConstraint, mapping);
                if (mappedConstraint is PrimitiveType { DisplayName: "unknown" } or PrimitiveType { DisplayName: "any" })
                {
                    continue;
                }

                if (inferredType.ActualConstraint is not null && AreStructurallyEquivalent(inferredType.ActualConstraint, mappedConstraint))
                {
                    continue;
                }

                if (!IsAssignableTo(inferredType, mappedConstraint, active, out var constraintFailure))
                {
                    var parameterIndex = FindParameterReferencing(source.Parameters, sourceParameter.Identity);
                    var detail = constraintFailure ?? new RelationFailure(
                        $"Type '{inferredType.DisplayName}' is not assignable to type '{mappedConstraint.DisplayName}'.",
                        []);
                    if (parameterIndex >= 0 && parameterIndex < target.Parameters.Count)
                    {
                        detail = detail.Nest(
                            $"Types of parameters '{source.Parameters[parameterIndex].Name}' and '{target.Parameters[parameterIndex].Name}' are incompatible.");
                    }

                    failure = detail.Nest(Top());
                    return false;
                }
            }
        }

        var substitutedSource = hasSourceParameters ? SubstituteFunction(source, mapping!, eraseTypeParameters: true) : source;
        if (hasSourceParameters)
        {
            // Contextual typing may reuse a target parameter type instance directly. Avoid
            // invalidating that identity when the conservative substitution reachability check
            // descends through a recursive mapped alias without finding any mapped occurrence.
            ParameterType[]? preservedParameters = null;
            var sharedParameterCount = Math.Min(
                Math.Min(source.Parameters.Count, target.Parameters.Count),
                substitutedSource.Parameters.Count);
            for (var i = 0; i < sharedParameterCount; i++)
            {
                if (!ReferenceEquals(source.Parameters[i].Type, target.Parameters[i].Type))
                {
                    continue;
                }

                preservedParameters ??= substitutedSource.Parameters.ToArray();
                preservedParameters[i] = substitutedSource.Parameters[i] with { Type = source.Parameters[i].Type };
            }

            if (preservedParameters is not null)
            {
                substitutedSource = new FunctionType(
                    preservedParameters,
                    substitutedSource.ReturnType,
                    substitutedSource.Name,
                    typeParameterNames: substitutedSource.TypeParameterNames,
                    typeParameters: substitutedSource.TypeParameters,
                    typePredicate: substitutedSource.TypePredicate,
                    aliasDisplayName: substitutedSource.AliasDisplayName,
                    bivariantParameters: substitutedSource.BivariantParameters);
            }
        }
        // Provenance: pinned typescript-go internal/checker/relater.go compareSignaturesRelated.
        // Parameter counts and positional lookups expand tuple rest parameters, and a fixed
        // tuple rest (without a variable rest element) does not make the target variadic.
        var targetCount = GetSignatureParameterCount(target);
        var sourceRequired = GetSignatureMinArgumentCount(substitutedSource);
        if (!HasEffectiveRestParameter(target) && sourceRequired > targetCount)
        {
            failure = new RelationFailure(
                Top(),
                [$"  Target signature provides too few arguments. Expected {sourceRequired} or more, but got {targetCount}."]);
            return false;
        }

        var sourceCount = GetSignatureParameterCount(substitutedSource);
        var count = HasNonArrayRestType(substitutedSource) || HasNonArrayRestType(target)
            ? Math.Min(sourceCount, targetCount)
            : Math.Max(sourceCount, targetCount);
        var sourceHasRest = HasSignatureRestParameter(substitutedSource);
        var targetHasRest = HasSignatureRestParameter(target);
        var sourceNonRestCount = substitutedSource.Parameters.Count - (sourceHasRest ? 1 : 0);
        var targetNonRestCount = target.Parameters.Count - (targetHasRest ? 1 : 0);
        for (var i = 0; i < count; i++)
        {
            var sourceParameterType = TryGetSignatureParameterTypeAtPosition(substitutedSource, i);
            var targetParameterType = TryGetSignatureParameterTypeAtPosition(target, i);
            if (sourceParameterType is null || targetParameterType is null)
            {
                continue;
            }

            var sourceParameterIsRest = sourceHasRest && i >= sourceNonRestCount;
            var targetParameterIsRest = targetHasRest && i >= targetNonRestCount;
            var sourceCallbackType = RemoveNullishForCallbackRelation(sourceParameterType);
            var targetCallbackType = RemoveNullishForCallbackRelation(targetParameterType);
            if (!callbackParameterMode &&
                !sourceParameterIsRest &&
                !targetParameterIsRest &&
                ContainsUndefinedOrNullForRelation(sourceParameterType) ==
                    ContainsUndefinedOrNullForRelation(targetParameterType) &&
                sourceCallbackType is FunctionType sourceCallback &&
                targetCallbackType is FunctionType targetCallback &&
                sourceCallback.TypePredicate is null &&
                targetCallback.TypePredicate is null)
            {
                if (!IsCallbackAssignableTo(
                        sourceCallback,
                        targetCallback,
                        bivariantReturn: !strictVariance,
                        active,
                        out var callbackFailure))
                {
                    var detail = callbackFailure ?? Mismatch(sourceCallback, targetCallback);
                    failure = detail
                        .Nest($"Types of parameters '{GetSignatureParameterNameAtPosition(substitutedSource, i)}' and '{GetSignatureParameterNameAtPosition(target, i)}' are incompatible.")
                        .Nest(Top());
                    return false;
                }

                continue;
            }

            if (!IsAssignableTo(targetParameterType, sourceParameterType, active, out var parameterFailure) &&
                !(!strictVariance && IsAssignableTo(sourceParameterType, targetParameterType, active, out _)))
            {
                var detail = parameterFailure ?? new RelationFailure(
                    $"Type '{targetParameterType.DisplayName}' is not assignable to type '{sourceParameterType.DisplayName}'.",
                    []);
                failure = detail
                    .Nest($"Types of parameters '{GetSignatureParameterNameAtPosition(substitutedSource, i)}' and '{GetSignatureParameterNameAtPosition(target, i)}' are incompatible.")
                    .Nest(Top());
                return false;
            }
        }

        if (!IsVoidReturnType(target.ReturnType))
        {
            var returnAssignable = IsAssignableTo(
                substitutedSource.ReturnType,
                target.ReturnType,
                active,
                out var returnFailure);
            if (!returnAssignable && bivariantReturn && !IsVoidReturnType(substitutedSource.ReturnType))
            {
                var reverseAssignable = IsAssignableTo(
                    target.ReturnType,
                    substitutedSource.ReturnType,
                    active,
                    out var reverseFailure);
                if (reverseAssignable)
                {
                    returnAssignable = true;
                    returnFailure = null;
                }
                else
                {
                    returnFailure ??= reverseFailure;
                }
            }

            if (!returnAssignable)
            {
                failure = (returnFailure ?? new RelationFailure(
                        $"Type '{substitutedSource.ReturnType.DisplayName}' is not assignable to type '{target.ReturnType.DisplayName}'.",
                        []))
                    .Nest(Top());
                return false;
            }
        }

        if (target.TypePredicate is { } targetPredicate)
        {
            RelationFailure? predicateFailure = null;
            if (substitutedSource.TypePredicate is not { } sourcePredicate ||
                !IsAssignableTo(sourcePredicate.AssertedType, targetPredicate.AssertedType, active, out predicateFailure))
            {
                if (substitutedSource.TypePredicate is { } sourcePredicateForDisplay)
                {
                    var predicateHead = $"Type predicate '{FunctionType.FormatTypePredicate(sourcePredicateForDisplay)}' " +
                        $"is not assignable to '{FunctionType.FormatTypePredicate(targetPredicate)}'.";
                    var predicateDetail = predicateFailure is null
                        ? new RelationFailure(predicateHead, [])
                        : predicateFailure.Nest(predicateHead) with { PreferredCode = null };
                    failure = predicateDetail.Nest(Top());
                }
                else
                {
                    failure = new RelationFailure(Top(), []);
                }

                return false;
            }
        }

        return true;
    }

    private static TsType GetParameterRelationType(ParameterType parameter)
    {
        if (!parameter.IsRest)
        {
            return parameter.Type;
        }

        return Materialize(parameter.Type) is ArrayType array
            ? array.ElementType
            : parameter.Type;
    }

    private static bool HasSignatureRestParameter(FunctionType signature) =>
        signature.Parameters.Count > 0 && signature.Parameters[^1].IsRest;

    private static int FindTupleVariableRestIndex(TupleType tuple)
    {
        if (tuple.RestElements is { } restElements)
        {
            var count = Math.Min(restElements.Count, tuple.ElementTypes.Count);
            for (var i = 0; i < count; i++)
            {
                if (restElements[i])
                {
                    return i;
                }
            }

            return -1;
        }

        for (var i = 0; i < tuple.ElementTypes.Count; i++)
        {
            if (tuple.ElementTypes[i] is ArrayType)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool HasEffectiveRestParameter(FunctionType signature)
    {
        if (!HasSignatureRestParameter(signature))
        {
            return false;
        }

        return Materialize(signature.Parameters[^1].Type) is not TupleType tuple ||
            FindTupleVariableRestIndex(tuple) >= 0;
    }

    private static bool HasNonArrayRestType(FunctionType signature)
    {
        if (!HasSignatureRestParameter(signature))
        {
            return false;
        }

        var restType = Materialize(signature.Parameters[^1].Type);
        if (restType is TupleType tuple)
        {
            return FindTupleVariableRestIndex(tuple) >= 0;
        }

        return !restType.IsAny && restType is not ArrayType;
    }

    private static int GetSignatureParameterCount(FunctionType signature)
    {
        var count = signature.Parameters.Count;
        if (count > 0 &&
            signature.Parameters[^1] is { IsRest: true } rest &&
            Materialize(rest.Type) is TupleType tuple)
        {
            var restIndex = FindTupleVariableRestIndex(tuple);
            return restIndex >= 0
                ? count + restIndex
                : count + tuple.ElementTypes.Count - 1;
        }

        return count;
    }

    private static int GetSignatureMinArgumentCount(FunctionType signature)
    {
        var parameters = signature.Parameters;
        if (parameters.Count == 0)
        {
            return 0;
        }

        var hasRest = parameters[^1].IsRest;
        var nonRestCount = parameters.Count - (hasRest ? 1 : 0);
        var minimum = 0;
        for (var i = 0; i < nonRestCount; i++)
        {
            if (!parameters[i].IsOptional)
            {
                minimum++;
            }
        }

        if (hasRest && Materialize(parameters[^1].Type) is TupleType tuple)
        {
            var firstOptionalIndex = -1;
            for (var i = 0; i < tuple.ElementTypes.Count; i++)
            {
                if (tuple.IsOptionalElement(i))
                {
                    firstOptionalIndex = i;
                    break;
                }
            }

            var restIndex = FindTupleVariableRestIndex(tuple);
            var fixedLength = restIndex >= 0 ? restIndex : tuple.ElementTypes.Count;
            var requiredCount = firstOptionalIndex >= 0 ? firstOptionalIndex : fixedLength;
            if (requiredCount > 0)
            {
                minimum = nonRestCount + requiredCount;
            }
        }

        // Provenance: pinned typescript-go internal/checker/relater.go getMinArgumentCountEx.
        // Trailing parameters whose type includes void are optional for arity compatibility
        // (for example Promise<void> executor resolve is assignable to () => void).
        for (var i = minimum - 1; i >= 0; i--)
        {
            var parameterType = TryGetSignatureParameterTypeAtPosition(signature, i);
            if (parameterType is null || !ContainsVoidType(parameterType))
            {
                break;
            }

            minimum = i;
        }

        return minimum;
    }

    private static bool ContainsVoidType(TsType rawType)
    {
        var type = Materialize(rawType);
        return type switch
        {
            PrimitiveType { DisplayName: "void" } => true,
            UnionType union => union.Types.Any(ContainsVoidType),
            IntersectionType intersection => intersection.Types.Any(ContainsVoidType),
            TypeParameterType { ActualConstraint: { } constraint } => ContainsVoidType(constraint),
            _ => false,
        };
    }

    private static TsType? TryGetSignatureParameterTypeAtPosition(FunctionType signature, int position)
    {
        var parameters = signature.Parameters;
        if (position < 0 || parameters.Count == 0)
        {
            return null;
        }

        var hasRest = parameters[^1].IsRest;
        var nonRestCount = parameters.Count - (hasRest ? 1 : 0);
        if (position < nonRestCount)
        {
            return GetTypeOfParameter(parameters[position]);
        }

        if (!hasRest)
        {
            return null;
        }

        var restType = Materialize(parameters[^1].Type);
        var restPosition = position - nonRestCount;
        if (restType is TupleType tuple)
        {
            var restIndex = FindTupleVariableRestIndex(tuple);
            if (restPosition < tuple.ElementTypes.Count)
            {
                var element = tuple.ElementTypes[restPosition];
                var elementType = restPosition == restIndex && element is ArrayType restElement
                    ? restElement.ElementType
                    : element;
                // Provenance: pinned typescript-go internal/checker/relater.go
                // tryGetTypeAtPosition reads tuple rest positions through indexed access.
                return tuple.IsOptionalElement(restPosition)
                    ? AddOptionalityForRelation(elementType)
                    : elementType;
            }

            return restIndex >= 0 && tuple.ElementTypes[restIndex] is ArrayType variableRest
                ? variableRest.ElementType
                : null;
        }

        return restType is ArrayType array ? array.ElementType : restType;
    }

    private static TsType GetTypeOfParameter(ParameterType parameter)
    {
        // Provenance: pinned typescript-go internal/checker/checker.go getTypeOfParameter/
        // addOptionalityEx and internal/checker/relater.go tryGetTypeAtPosition. Under
        // strictNullChecks an optional non-rest parameter relates as T | undefined after
        // generic substitution, while ParameterType.Type keeps the declared type for
        // control-flow narrowing and call diagnostics.
        if (!parameter.IsOptional || parameter.IsRest)
        {
            return parameter.Type;
        }

        return AddOptionalityForRelation(parameter.Type);
    }

    private static TsType AddOptionalityForRelation(TsType type)
    {
        if (!StrictNullChecks || type.IsAny || type is PrimitiveType { DisplayName: "unknown" or "undefined" } ||
            ContainsUndefinedForRelation(type))
        {
            return type;
        }

        return new UnionType(new[] { type, PrimitiveType.Undefined }.AsEnumerable());
    }

    private static string GetSignatureParameterNameAtPosition(FunctionType signature, int position)
    {
        var parameters = signature.Parameters;
        if (position < 0 || parameters.Count == 0)
        {
            return string.Empty;
        }

        var hasRest = parameters[^1].IsRest;
        var nonRestCount = parameters.Count - (hasRest ? 1 : 0);
        if (position < nonRestCount)
        {
            return parameters[position].Name;
        }

        if (!hasRest)
        {
            return string.Empty;
        }

        var restParameter = parameters[^1];
        var restType = Materialize(restParameter.Type);
        var restPosition = position - nonRestCount;
        if (restType is TupleType tuple)
        {
            if (restPosition < tuple.ElementTypes.Count ||
                FindTupleVariableRestIndex(tuple) >= 0)
            {
                return $"{restParameter.Name}_{restPosition}";
            }

            return string.Empty;
        }

        return restParameter.Name;
    }

    private static bool IsCallbackAssignableTo(
        FunctionType source,
        FunctionType target,
        bool bivariantReturn,
        HashSet<ComparisonPair> active,
        out RelationFailure? failure)
    {
        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/relater.go compareSignaturesRelated. Callback parameters are related
        // in reverse signature order with callback mode, which compares the callback's own
        // parameters bivariantly and its return type strictly (or bivariantly for methods).
        if (IsFunctionAssignableTo(
                target,
                source,
                active,
                out var swappedFailure,
                bivariantParameters: true,
                bivariantReturn: bivariantReturn,
                callbackParameterMode: true))
        {
            failure = null;
            return true;
        }

        failure = swappedFailure is null ? null : StripTopFailure(swappedFailure);
        return false;
    }

    private static bool IsTopSignature(FunctionType signature)
    {
        if (signature.TypeParameters.Count != 0 ||
            signature.Parameters.Count != 1 ||
            !signature.Parameters[0].IsRest ||
            signature.ThisParameter is { } thisParameter && !Materialize(thisParameter.Type).IsAny)
        {
            return false;
        }

        var parameterType = Materialize(signature.Parameters[0].Type);
        var restType = parameterType is ArrayType arrayType
            ? Materialize(arrayType.ElementType)
            : parameterType;
        var returnType = Materialize(signature.ReturnType);
        return (restType.IsAny || restType.IsNever) &&
            (returnType.IsAny || returnType is PrimitiveType { DisplayName: "unknown" });
    }

    private static RelationFailure StripTopFailure(RelationFailure failure)
    {
        if (failure.Chain.Count == 0)
        {
            return failure;
        }

        static string RemoveIndent(string line) =>
            line.StartsWith("  ", StringComparison.Ordinal) ? line[2..] : line;
        return new RelationFailure(
            RemoveIndent(failure.Chain[0]),
            failure.Chain.Skip(1).Select(RemoveIndent).ToArray(),
            failure.PreferredCode);
    }

    private static bool IsVoidReturnType(TsType type)
    {
        if (type is PrimitiveType { DisplayName: "void" })
        {
            return true;
        }

        // Only unwrap cheap alias references here. Materializing an arbitrary recursive
        // intersection/mapped alias merely to test for `void` is a major inference hotspot.
        return type is TypeAliasReference { Arguments.Count: 0 } aliasReference &&
            Materialize(aliasReference) is PrimitiveType { DisplayName: "void" };
    }

    /// <summary>
    /// Conservative, non-materializing structural equivalence used to avoid expanding large
    /// recursive conditional/mapped constraints merely to prove that two generic signatures carry
    /// the same constraint after type-parameter substitution. Returns false when unsure so the
    /// regular relation still decides.
    /// </summary>
    private static bool AreStructurallyEquivalent(TsType left, TsType right)
    {
        var active = new HashSet<(TsType Left, TsType Right)>();
        var steps = 96;
        return AreStructurallyEquivalent(left, right, active, 0, ref steps);
    }

    private static bool AreStructurallyEquivalent(
        TsType left,
        TsType right,
        HashSet<(TsType Left, TsType Right)> active,
        int depth,
        ref int steps)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is NoInferType leftNoInfer)
        {
            return AreStructurallyEquivalent(leftNoInfer.Inner, right, active, depth, ref steps);
        }

        if (right is NoInferType rightNoInfer)
        {
            return AreStructurallyEquivalent(left, rightNoInfer.Inner, active, depth, ref steps);
        }

        if (left is IntersectionType { Types.Count: 1 } leftSingletonIntersection &&
            !ReferenceEquals(leftSingletonIntersection.Types[0], leftSingletonIntersection))
        {
            return AreStructurallyEquivalent(leftSingletonIntersection.Types[0], right, active, depth, ref steps);
        }

        if (right is IntersectionType { Types.Count: 1 } rightSingletonIntersection &&
            !ReferenceEquals(rightSingletonIntersection.Types[0], rightSingletonIntersection))
        {
            return AreStructurallyEquivalent(left, rightSingletonIntersection.Types[0], active, depth, ref steps);
        }

        if (depth > 24 || steps-- <= 0)
        {
            return false;
        }

        if (!active.Add((left, right)))
        {
            return true;
        }

        try
        {
            return (left, right) switch
            {
                (PrimitiveType l, PrimitiveType r) => l.DisplayName == r.DisplayName,
                (LiteralType l, LiteralType r) => l.Value == r.Value &&
                    ReferenceEquals(l.BaseType, r.BaseType) &&
                    LiteralsHaveCompatibleIdentity(l, r),
                (EnumType l, EnumType r) => ReferenceEquals(l, r),
                (TypeParameterType l, TypeParameterType r) =>
                    ReferenceEquals(l.Identity, r.Identity) && l.IsNonNullAsserted == r.IsNonNullAsserted,
                (InferTypePlaceholder l, InferTypePlaceholder r) => ReferenceEquals(l.Identity, r.Identity),
                (ArrayType l, ArrayType r) => l.IsReadonly == r.IsReadonly &&
                    AreStructurallyEquivalent(l.ElementType, r.ElementType, active, depth + 1, ref steps),
                (TupleType l, TupleType r) => l.IsReadonly == r.IsReadonly &&
                    SequenceEquivalent(l.ElementTypes, r.ElementTypes, active, depth + 1, ref steps) &&
                    OptionalFlagsEquivalent(l, r) &&
                    BooleanFlagsEquivalent(l.RestElements, r.RestElements) &&
                    SequenceEquivalent(l.DeclaredElementTypes, r.DeclaredElementTypes, active, depth + 1, ref steps),
                (UnionType l, UnionType r) => SequenceEquivalent(l.Types, r.Types, active, depth + 1, ref steps),
                (IntersectionType l, IntersectionType r) => SequenceEquivalent(l.Types, r.Types, active, depth + 1, ref steps),
                (TemplateLiteralType l, TemplateLiteralType r) =>
                    TemplateLiteralTypes.TextsEqual(l.Texts, r.Texts) &&
                    SequenceEquivalent(l.Types, r.Types, active, depth + 1, ref steps),
                (TypeResolver.StringMappingType l, TypeResolver.StringMappingType r) =>
                    l.Kind == r.Kind &&
                    AreStructurallyEquivalent(l.Target, r.Target, active, depth + 1, ref steps),
                (TypeAliasReference l, TypeAliasReference r) => ReferenceEquals(l.Alias, r.Alias) &&
                    SequenceEquivalent(l.Arguments, r.Arguments, active, depth + 1, ref steps),
                (NamedObjectReference l, NamedObjectReference r) =>
                    AreStructurallyEquivalent(l.Target, r.Target, active, depth + 1, ref steps),
                (DeferredTypeReference l, DeferredTypeReference r) =>
                    AreStructurallyEquivalent(l.Target, r.Target, active, depth + 1, ref steps),
                (KeyOfType l, KeyOfType r) =>
                    AreStructurallyEquivalent(l.Target, r.Target, active, depth + 1, ref steps),
                (IndexedAccessType l, IndexedAccessType r) =>
                    AreStructurallyEquivalent(l.ObjectType, r.ObjectType, active, depth + 1, ref steps) &&
                    AreStructurallyEquivalent(l.IndexType, r.IndexType, active, depth + 1, ref steps),
                (IntersectionAwareIndexedAccess l, IntersectionAwareIndexedAccess r) =>
                    AreStructurallyEquivalent(l.ObjectType, r.ObjectType, active, depth + 1, ref steps) &&
                    AreStructurallyEquivalent(l.IndexType, r.IndexType, active, depth + 1, ref steps),
                (ConditionalType l, ConditionalType r) => ConditionalEquivalent(l, r, active, depth, ref steps),
                (DistributedConditionalType l, DistributedConditionalType r) =>
                    SequenceEquivalent(l.Branches, r.Branches, active, depth + 1, ref steps),
                (FunctionType l, FunctionType r) => l.TypeParameters.Count == r.TypeParameters.Count &&
                    ParameterSequenceEquivalent(l.Parameters, r.Parameters, active, depth + 1, ref steps) &&
                    AreStructurallyEquivalent(l.ReturnType, r.ReturnType, active, depth + 1, ref steps) &&
                    PredicateEquivalent(l.TypePredicate, r.TypePredicate, active, depth + 1, ref steps),
                (ConstructorType l, ConstructorType r) => l.TypeParameters.Count == r.TypeParameters.Count &&
                    ParameterSequenceEquivalent(l.Parameters, r.Parameters, active, depth + 1, ref steps) &&
                    AreStructurallyEquivalent(l.InstanceType, r.InstanceType, active, depth + 1, ref steps),
                (ObjectType l, ObjectType r) => l.GenericSymbol is not null &&
                    r.GenericSymbol is not null &&
                    ReferenceEquals(l.GenericSymbol, r.GenericSymbol) &&
                    SequenceEquivalent(l.GenericArguments, r.GenericArguments, active, depth + 1, ref steps),
                _ => false,
            };
        }
        finally
        {
            active.Remove((left, right));
        }
    }

    private static bool SatisfiesDefinitiveGenericConstraints(ObjectType instance)
    {
        if (instance.GenericSymbol is not InterfaceSymbol symbol ||
            instance.GenericArguments is not { Count: > 0 } arguments)
        {
            return true;
        }

        var constraints = symbol.GetInstantiationConstraints(instance);
        if (constraints.Count == 0 || constraints.Count != arguments.Count)
        {
            return true;
        }

        for (var i = 0; i < constraints.Count; i++)
        {
            // Only reject a constraint that is definitely impossible for a free, unconstrained
            // type parameter. More complex inferred arguments can still be in the middle of
            // unification and must keep their normal structural relation path.
            if (constraints[i] is { } constraint &&
                arguments[i] is TypeParameterType { Constraint: null } or PrimitiveType { DisplayName: "unknown" } &&
                !IsAssignableTo(arguments[i], constraint))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ConditionalEquivalent(
        ConditionalType left,
        ConditionalType right,
        HashSet<(TsType Left, TsType Right)> active,
        int depth,
        ref int steps)
    {
        if (!AreStructurallyEquivalent(left.CheckType, right.CheckType, active, depth + 1, ref steps) ||
            !AreStructurallyEquivalent(left.ExtendsType, right.ExtendsType, active, depth + 1, ref steps))
        {
            return false;
        }

        if (left.DisplayText is not null && right.DisplayText is not null && left.DisplayText != right.DisplayText)
        {
            return false;
        }

        if (!ConditionalBranchEquivalent(
                left.ResolvedTrueType,
                right.ResolvedTrueType,
                left.HasLazyTrueType,
                right.HasLazyTrueType,
                left.TrueDisplayText,
                right.TrueDisplayText,
                active,
                depth,
                ref steps) ||
            !ConditionalBranchEquivalent(
                left.ResolvedFalseType,
                right.ResolvedFalseType,
                left.HasLazyFalseType,
                right.HasLazyFalseType,
                left.FalseDisplayText,
                right.FalseDisplayText,
                active,
                depth,
                ref steps))
        {
            return false;
        }

        return true;
    }

    private static bool ConditionalBranchEquivalent(
        TsType? leftResolved,
        TsType? rightResolved,
        bool leftLazy,
        bool rightLazy,
        string? leftDisplayText,
        string? rightDisplayText,
        HashSet<(TsType Left, TsType Right)> active,
        int depth,
        ref int steps)
    {
        if (leftResolved is not null || rightResolved is not null)
        {
            return leftResolved is not null &&
                rightResolved is not null &&
                AreStructurallyEquivalent(leftResolved, rightResolved, active, depth + 1, ref steps);
        }

        if (leftLazy != rightLazy)
        {
            return false;
        }

        return !leftLazy || leftDisplayText == rightDisplayText;
    }

    private static bool SequenceEquivalent(
        IReadOnlyList<TsType>? left,
        IReadOnlyList<TsType>? right,
        HashSet<(TsType Left, TsType Right)> active,
        int depth,
        ref int steps)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (!AreStructurallyEquivalent(left[i], right[i], active, depth, ref steps))
            {
                return false;
            }
        }

        return true;
    }

    private static bool OptionalFlagsEquivalent(TupleType left, TupleType right)
    {
        return BooleanFlagsEquivalent(left.OptionalElements, right.OptionalElements);
    }

    private static bool BooleanFlagsEquivalent(IReadOnlyList<bool>? left, IReadOnlyList<bool>? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        return left.Count == right.Count && left.SequenceEqual(right);
    }

    private static bool ParameterSequenceEquivalent(
        IReadOnlyList<ParameterType> left,
        IReadOnlyList<ParameterType> right,
        HashSet<(TsType Left, TsType Right)> active,
        int depth,
        ref int steps)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (left[i].IsOptional != right[i].IsOptional ||
                left[i].IsRest != right[i].IsRest ||
                !AreStructurallyEquivalent(left[i].Type, right[i].Type, active, depth, ref steps))
            {
                return false;
            }
        }

        return true;
    }

    private static bool PredicateEquivalent(
        TypePredicateInfo? left,
        TypePredicateInfo? right,
        HashSet<(TsType Left, TsType Right)> active,
        int depth,
        ref int steps)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        return AreStructurallyEquivalent(left.AssertedType, right.AssertedType, active, depth, ref steps);
    }

    private static int FindParameterReferencing(IReadOnlyList<ParameterType> parameters, object identity)
    {
        for (var i = 0; i < parameters.Count; i++)
        {
            if (ContainsTypeParameter(parameters[i].Type, identity))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool ContainsTypeParameter(TsType type, object identity)
    {
        var pending = new Stack<TsType>();
        var visited = new HashSet<TsType>(ReferenceEqualityComparer.Instance);
        pending.Push(type);
        while (pending.TryPop(out var current))
        {
            if (current is TypeParameterType parameter)
            {
                if (ReferenceEquals(parameter.Identity, identity))
                {
                    return true;
                }

                continue;
            }

            if (!visited.Add(current))
            {
                continue;
            }

            switch (current)
            {
                case ArrayType array:
                    pending.Push(array.ElementType);
                    break;
                case TupleType tuple:
                    for (var i = tuple.ElementTypes.Count - 1; i >= 0; i--)
                    {
                        pending.Push(tuple.ElementTypes[i]);
                    }
                    break;
                case UnionType union:
                    for (var i = union.Types.Count - 1; i >= 0; i--)
                    {
                        pending.Push(union.Types[i]);
                    }
                    break;
                case IntersectionType intersection:
                    for (var i = intersection.Types.Count - 1; i >= 0; i--)
                    {
                        pending.Push(intersection.Types[i]);
                    }
                    break;
                case FunctionType function:
                    for (var i = function.Parameters.Count - 1; i >= 0; i--)
                    {
                        pending.Push(function.Parameters[i].Type);
                    }
                    pending.Push(function.ReturnType);
                    if (function.ContextualThisType is not null)
                    {
                        pending.Push(function.ContextualThisType);
                    }
                    break;
                case ConstructorType constructor:
                    for (var i = constructor.Parameters.Count - 1; i >= 0; i--)
                    {
                        pending.Push(constructor.Parameters[i].Type);
                    }
                    pending.Push(constructor.InstanceType);
                    break;
                case ObjectType obj:
                    if (obj.IndexValueType is not null)
                    {
                        pending.Push(obj.IndexValueType);
                    }
                    for (var i = obj.Properties.Count - 1; i >= 0; i--)
                    {
                        pending.Push(obj.Properties[i].Type);
                    }
                    break;
            }
        }

        return false;
    }

    private static void InferFunctionTypeParameters(
        FunctionType source,
        FunctionType target,
        Dictionary<object, TsType> mapping)
    {
        if (source.TypeParameters.Count == 0)
        {
            return;
        }

        var targetIdentities = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var parameter in source.TypeParameters)
        {
            targetIdentities.Add(parameter.Identity);
        }

        if (AllTargetsMapped(targetIdentities, mapping))
        {
            return;
        }

        var continuation = new InferenceContinuation();
        // Provenance: internal/checker/checker.go instantiateSignatureInContextOf uses
        // applyToParameterTypes, so a rest tuple contributes its element types positionally
        // rather than one aggregate tuple type. For example, assigning `<T>(x: T) => T`
        // to `(...args: [1]) => unknown` must infer `T = 1`, not `T = [1]`.
        if (source.ContextualThisType is not null && target.ContextualThisType is not null)
        {
            // Provenance: pinned typescript-go internal/checker/inference.go
            // applyToParameterTypes compares leading this types before runtime parameters.
            InferFromType(
                target.ContextualThisType,
                source.ContextualThisType,
                mapping,
                targetIdentities,
                continuation,
                0);
        }

        var count = Math.Max(
            GetSignatureParameterCount(source),
            GetSignatureParameterCount(target));
        for (var i = 0; i < count && !AllTargetsMapped(targetIdentities, mapping); i++)
        {
            var sourceParameterType = TryGetSignatureParameterTypeAtPosition(source, i);
            var targetParameterType = TryGetSignatureParameterTypeAtPosition(target, i);
            if (sourceParameterType is null || targetParameterType is null)
            {
                continue;
            }

            InferFromType(
                targetParameterType,
                sourceParameterType,
                mapping,
                targetIdentities,
                continuation,
                0);
        }

        if (!AllTargetsMapped(targetIdentities, mapping))
        {
            InferFromType(
                target.ReturnType,
                source.ReturnType,
                mapping,
                targetIdentities,
                continuation,
                0);
        }
    }

    /// <summary>
    /// Resolves the type arguments inferred for a generic signature in the context of a target
    /// signature. Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    /// internal/checker/inference.go getInferredType and instantiateSignatureInContextOf. When an
    /// inferred type argument does not satisfy its type parameter constraint, the constraint is
    /// used instead; constraints are re-evaluated to a fixed point so parameters such as
    /// U extends T observe the resolved argument for T.
    /// </summary>
    private static void ResolveSignatureTypeParameterConstraints(
        IReadOnlyList<TypeParameterType> typeParameters,
        Dictionary<object, TsType> mapping,
        HashSet<ComparisonPair> active,
        TsType unconstrainedFallback)
    {
        var maxPasses = typeParameters.Count + 1;
        for (var pass = 0; pass < maxPasses; pass++)
        {
            var changed = false;
            for (var i = 0; i < typeParameters.Count; i++)
            {
                var parameter = typeParameters[i];
                if (!mapping.TryGetValue(parameter.Identity, out var inferred))
                {
                    var fallback = parameter.DefaultType is not null
                        ? Substitute(parameter.DefaultType, mapping)
                        : parameter.ActualConstraint is not null
                            ? Substitute(parameter.ActualConstraint, mapping)
                            : unconstrainedFallback;
                    mapping[parameter.Identity] = fallback;
                    changed = true;
                    continue;
                }

                var resolved = ResolveMappedSignatureTypeParameter(inferred, mapping);
                if (!ReferenceEquals(resolved, inferred))
                {
                    mapping[parameter.Identity] = resolved;
                    inferred = resolved;
                    changed = true;
                }

                if (inferred is TypeParameterType || parameter.ActualConstraint is null)
                {
                    continue;
                }

                var mappedConstraint = Substitute(parameter.ActualConstraint, mapping);
                if (mappedConstraint is PrimitiveType { DisplayName: "any" or "unknown" })
                {
                    continue;
                }

                if (!IsAssignableTo(inferred, mappedConstraint, active, out _))
                {
                    mapping[parameter.Identity] = mappedConstraint;
                    changed = true;
                }
            }

            if (!changed)
            {
                return;
            }
        }
    }

    private static TsType ResolveMappedSignatureTypeParameter(
        TsType inferred,
        IReadOnlyDictionary<object, TsType> mapping)
    {
        HashSet<object>? visited = null;
        while (inferred is TypeParameterType parameter &&
               mapping.TryGetValue(parameter.Identity, out var replacement) &&
               !ReferenceEquals(replacement, inferred))
        {
            visited ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
            if (!visited.Add(parameter.Identity))
            {
                break;
            }

            inferred = replacement;
        }

        return inferred;
    }

    private sealed class InferenceContinuation
    {
        public int RemainingSteps { get; set; } = 1024;

        public HashSet<TsType> ActiveChecks { get; } = new(ReferenceEqualityComparer.Instance);

        public HashSet<(TsType Contextual, TsType Source)> Visited { get; } = [];
    }

    private static bool AllTargetsMapped(
        HashSet<object> targetIdentities,
        IReadOnlyDictionary<object, TsType> mapping)
    {
        foreach (var identity in targetIdentities)
        {
            if (!mapping.ContainsKey(identity))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Cheap, non-expanding reachability check used to keep signature/type-argument inference out
    /// of recursive aliases and mapped/intersection structures that cannot contribute a mapping for
    /// one of the currently unbound type parameters. Type aliases are inspected through their
    /// argument list first so comparing generic aliases never forces recursive instantiation.
    /// </summary>
    internal static bool MayContainUnmappedTypeParameter(
        TsType rawType,
        HashSet<object> targetIdentities,
        IReadOnlyDictionary<object, TsType> mapping,
        HashSet<TsType> active,
        int depth = 0)
    {
        if (targetIdentities.Count == 0)
        {
            return false;
        }

        if (rawType is TypeParameterType parameter)
        {
            return targetIdentities.Contains(parameter.Identity) && !mapping.ContainsKey(parameter.Identity);
        }

        if (rawType is PrimitiveType or LiteralType or EnumType or OpaqueType or ErrorType or InferTypePlaceholder)
        {
            return false;
        }

        if (depth > 24)
        {
            return true;
        }

        if (!active.Add(rawType))
        {
            return false;
        }

        try
        {
            switch (rawType)
            {
                case NoInferType noInfer:
                    return MayContainUnmappedTypeParameter(noInfer.Inner, targetIdentities, mapping, active, depth + 1);
                case TypeAliasReference aliasReference:
                    if (aliasReference.Arguments.Count == 0)
                    {
                        return aliasReference.Alias.Declaration.TypeParameters.Count > 0;
                    }

                    foreach (var argument in aliasReference.Arguments)
                    {
                        if (MayContainUnmappedTypeParameter(argument, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                case NamedObjectReference namedReference:
                    if (namedReference.Target.TypeArguments is { Count: > 0 } namedArguments)
                    {
                        foreach (var argument in namedArguments.Values)
                        {
                            if (MayContainUnmappedTypeParameter(argument, targetIdentities, mapping, active, depth + 1))
                            {
                                return true;
                            }
                        }

                        return false;
                    }

                    return MayContainUnmappedTypeParameter(namedReference.Target, targetIdentities, mapping, active, depth + 1);
                case DeferredTypeReference deferredReference:
                    return MayContainUnmappedTypeParameter(deferredReference.Target, targetIdentities, mapping, active, depth + 1);
                case KeyOfType keyOf:
                    return MayContainUnmappedTypeParameter(keyOf.Target, targetIdentities, mapping, active, depth + 1);
                case IndexedAccessType indexed:
                    return MayContainUnmappedTypeParameter(indexed.ObjectType, targetIdentities, mapping, active, depth + 1) ||
                        MayContainUnmappedTypeParameter(indexed.IndexType, targetIdentities, mapping, active, depth + 1);
                case IntersectionAwareIndexedAccess intersectionIndexed:
                    return MayContainUnmappedTypeParameter(intersectionIndexed.ObjectType, targetIdentities, mapping, active, depth + 1) ||
                        MayContainUnmappedTypeParameter(intersectionIndexed.IndexType, targetIdentities, mapping, active, depth + 1);
                case ConditionalType conditional:
                    if (MayContainUnmappedTypeParameter(conditional.CheckType, targetIdentities, mapping, active, depth + 1) ||
                        MayContainUnmappedTypeParameter(conditional.ExtendsType, targetIdentities, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    if (conditional.ResolvedTrueType is { } resolvedTrue &&
                        MayContainUnmappedTypeParameter(resolvedTrue, targetIdentities, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    if (conditional.ResolvedFalseType is { } resolvedFalse &&
                        MayContainUnmappedTypeParameter(resolvedFalse, targetIdentities, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    return conditional.HasLazyTrueType || conditional.HasLazyFalseType;
                case MappedType mapped:
                    return MayContainUnmappedTypeParameter(mapped.Constraint, targetIdentities, mapping, active, depth + 1) ||
                        (mapped.NameType is not null && MayContainUnmappedTypeParameter(mapped.NameType, targetIdentities, mapping, active, depth + 1)) ||
                        (mapped.ValueType is not null && MayContainUnmappedTypeParameter(mapped.ValueType, targetIdentities, mapping, active, depth + 1)) ||
                        (mapped.HomomorphicSource is not null && MayContainUnmappedTypeParameter(mapped.HomomorphicSource, targetIdentities, mapping, active, depth + 1)) ||
                        (mapped.HomomorphicConstraint is not null && MayContainUnmappedTypeParameter(mapped.HomomorphicConstraint, targetIdentities, mapping, active, depth + 1));
                case DistributedConditionalType distributed:
                    foreach (var branch in distributed.Branches)
                    {
                        if (MayContainUnmappedTypeParameter(branch, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                case InferenceConditionalType inferenceConditional:
                    if (MayContainUnmappedTypeParameter(inferenceConditional.CheckType, targetIdentities, mapping, active, depth + 1) ||
                        MayContainUnmappedTypeParameter(inferenceConditional.ExtendsType, targetIdentities, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    foreach (var value in inferenceConditional.Environment.Values)
                    {
                        if (MayContainUnmappedTypeParameter(value, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                case TemplateLiteralType templateLiteral:
                    foreach (var member in templateLiteral.Types)
                    {
                        if (MayContainUnmappedTypeParameter(member, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                case TypeResolver.StringMappingType stringMapping:
                    return MayContainUnmappedTypeParameter(
                        stringMapping.Target,
                        targetIdentities,
                        mapping,
                        active,
                        depth + 1);
                case ArrayType array:
                    return MayContainUnmappedTypeParameter(array.ElementType, targetIdentities, mapping, active, depth + 1);
                case TupleType tuple:
                    foreach (var element in tuple.ElementTypes)
                    {
                        if (MayContainUnmappedTypeParameter(element, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                case UnionType union:
                    foreach (var member in union.Types)
                    {
                        if (MayContainUnmappedTypeParameter(member, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                case IntersectionType intersection:
                    foreach (var member in intersection.Types)
                    {
                        if (MayContainUnmappedTypeParameter(member, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                case FunctionType function:
                    if (MayContainUnmappedTypeParameter(function.ReturnType, targetIdentities, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    if (function.ContextualThisType is not null &&
                        MayContainUnmappedTypeParameter(function.ContextualThisType, targetIdentities, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    foreach (var functionParameter in function.Parameters)
                    {
                        if (MayContainUnmappedTypeParameter(functionParameter.Type, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    if (function.TypePredicate is { } predicate &&
                        MayContainUnmappedTypeParameter(predicate.AssertedType, targetIdentities, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    foreach (var typeParameter in function.TypeParameters)
                    {
                        if (typeParameter.ActualConstraint is not null &&
                            MayContainUnmappedTypeParameter(typeParameter.ActualConstraint, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                case ConstructorType constructor:
                    if (MayContainUnmappedTypeParameter(constructor.InstanceType, targetIdentities, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    foreach (var constructorParameter in constructor.Parameters)
                    {
                        if (MayContainUnmappedTypeParameter(constructorParameter.Type, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    foreach (var typeParameter in constructor.TypeParameters)
                    {
                        if (typeParameter.ActualConstraint is not null &&
                            MayContainUnmappedTypeParameter(typeParameter.ActualConstraint, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                case ObjectType obj:
                    if (obj.MappedIntersectionSource is { } mappedIntersectionSource)
                    {
                        return MayContainUnmappedTypeParameter(
                            mappedIntersectionSource,
                            targetIdentities,
                            mapping,
                            active,
                            depth + 1);
                    }

                    if (obj.GenericSymbol is not null && obj.GenericArguments is { Count: > 0 } genericArguments)
                    {
                        foreach (var argument in genericArguments)
                        {
                            if (MayContainUnmappedTypeParameter(argument, targetIdentities, mapping, active, depth + 1))
                            {
                                return true;
                            }
                        }

                        return false;
                    }

                    if (obj.TypeArguments is { Count: > 0 } objectArguments)
                    {
                        foreach (var argument in objectArguments.Values)
                        {
                            if (MayContainUnmappedTypeParameter(argument, targetIdentities, mapping, active, depth + 1))
                            {
                                return true;
                            }
                        }

                        return false;
                    }

                    if (obj.Name is not null)
                    {
                        return false;
                    }

                    if (depth >= 8)
                    {
                        return true;
                    }

                    if (obj.IndexValueType is { } indexValue &&
                        MayContainUnmappedTypeParameter(indexValue, targetIdentities, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    if (obj.ArrayElementType is { } arrayElement &&
                        MayContainUnmappedTypeParameter(arrayElement, targetIdentities, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    foreach (var property in obj.Properties)
                    {
                        if (MayContainUnmappedTypeParameter(property.Type, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    foreach (var signature in obj.IndexSignatures)
                    {
                        if (MayContainUnmappedTypeParameter(signature.ValueType, targetIdentities, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    foreach (var callSignature in obj.CallSignatures)
                    {
                        if (MayContainUnmappedTypeParameter(callSignature.ReturnType, targetIdentities, mapping, active, depth + 1) ||
                            (callSignature.ContextualThisType is not null &&
                             MayContainUnmappedTypeParameter(callSignature.ContextualThisType, targetIdentities, mapping, active, depth + 1)) ||
                            callSignature.Parameters.Any(parameter =>
                                MayContainUnmappedTypeParameter(parameter.Type, targetIdentities, mapping, active, depth + 1)))
                        {
                            return true;
                        }
                    }

                    foreach (var constructSignature in obj.ConstructSignatures)
                    {
                        if (MayContainUnmappedTypeParameter(constructSignature.InstanceType, targetIdentities, mapping, active, depth + 1) ||
                            constructSignature.Parameters.Any(parameter =>
                                MayContainUnmappedTypeParameter(parameter.Type, targetIdentities, mapping, active, depth + 1)))
                        {
                            return true;
                        }
                    }

                    return false;
                case DeferredType:
                    return true;
                default:
                    return false;
            }
        }
        finally
        {
            active.Remove(rawType);
        }
    }

    private static bool TryInferAliasArguments(
        TsType contextualType,
        TsType sourceType,
        Dictionary<object, TsType> mapping,
        HashSet<object> targetIdentities,
        InferenceContinuation continuation,
        int depth)
    {
        if (sourceType is not TypeAliasReference sourceAlias ||
            contextualType is not TypeAliasReference contextualAlias ||
            !ReferenceEquals(sourceAlias.Alias, contextualAlias.Alias) ||
            sourceAlias.Arguments.Count != contextualAlias.Arguments.Count)
        {
            return false;
        }

        for (var i = 0; i < sourceAlias.Arguments.Count && !AllTargetsMapped(targetIdentities, mapping); i++)
        {
            InferFromType(
                contextualAlias.Arguments[i],
                sourceAlias.Arguments[i],
                mapping,
                targetIdentities,
                continuation,
                depth + 1);
        }

        return true;
    }

    private static void InferFromType(
        TsType contextualType,
        TsType sourceType,
        Dictionary<object, TsType> mapping,
        HashSet<object> targetIdentities,
        InferenceContinuation continuation,
        int depth = 0)
    {
        if (depth > 64 || continuation.RemainingSteps <= 0 || AllTargetsMapped(targetIdentities, mapping))
        {
            return;
        }

        // Provenance: pinned typescript-go internal/checker/inference.go inferFromTypes skips
        // NoInfer targets before materializing their substitution base type.
        if (contextualType is NoInferType || contextualType is KeyOfType { Target: NoInferType })
        {
            return;
        }

        if (sourceType is TypeParameterType parameter)
        {
            if (targetIdentities.Contains(parameter.Identity))
            {
                mapping.TryAdd(parameter.Identity, contextualType);
            }

            return;
        }

        if (!MayContainUnmappedTypeParameter(sourceType, targetIdentities, mapping, continuation.ActiveChecks))
        {
            return;
        }

        if (TryInferAliasArguments(contextualType, sourceType, mapping, targetIdentities, continuation, depth))
        {
            return;
        }

        continuation.RemainingSteps--;
        contextualType = Materialize(contextualType);
        sourceType = Materialize(sourceType);
        if (ReferenceEquals(contextualType, sourceType))
        {
            return;
        }

        if (sourceType is TypeParameterType materializedParameter)
        {
            if (targetIdentities.Contains(materializedParameter.Identity))
            {
                mapping.TryAdd(materializedParameter.Identity, contextualType);
            }

            return;
        }

        if (!MayContainUnmappedTypeParameter(sourceType, targetIdentities, mapping, continuation.ActiveChecks))
        {
            return;
        }

        if (TryInferAliasArguments(contextualType, sourceType, mapping, targetIdentities, continuation, depth))
        {
            return;
        }

        if (!continuation.Visited.Add((contextualType, sourceType)))
        {
            return;
        }

        // Provenance: internal/checker/inference.go inferToMappedType. A homomorphic mapped
        // type with a direct projection template (Readonly<T>, Required<T>, ...) infers
        // through to its underlying object type, so Readonly<Record<K, V>> against
        // Record<string, V> still produces candidates for K.
        if (sourceType is MappedType sourceMapped &&
            TryGetHomomorphicMappedBase(sourceMapped, out var mappedBase) &&
            IsMappedTemplateDirectlyBasedOnProjection(sourceMapped) &&
            !ReferenceEquals(mappedBase, sourceMapped) &&
            CanInferHomomorphicMappedBase(contextualType))
        {
            InferFromType(contextualType, mappedBase, mapping, targetIdentities, continuation, depth + 1);
            return;
        }

        // Homomorphic mapped aliases (Readonly<T>, Required<T>, ...) may already be
        // materialized into alias-tagged object types. Relate their base type argument so
        // Readonly<Record<K, V>> against Record<string, V> infers K from the base object.
        if (sourceType is ObjectType
            {
                GenericSymbol: TypeAliasSymbol sourceAliasSymbol,
                GenericArguments: { Count: 1 } sourceAliasArguments,
            } &&
            IsHomomorphicMappedAlias(sourceAliasSymbol))
        {
            if (contextualType is ObjectType contextualAliasObject &&
                ReferenceEquals(contextualAliasObject.GenericSymbol, sourceAliasSymbol) &&
                contextualAliasObject.GenericArguments is { Count: 1 } contextualAliasArguments)
            {
                InferFromType(
                    contextualAliasArguments[0],
                    sourceAliasArguments[0],
                    mapping,
                    targetIdentities,
                    continuation,
                    depth + 1);
                return;
            }

            if (CanInferHomomorphicMappedBase(contextualType))
            {
                InferFromType(
                    contextualType,
                    sourceAliasArguments[0],
                    mapping,
                    targetIdentities,
                    continuation,
                    depth + 1);
                return;
            }
        }

        if (sourceType is ArrayType sourceArray && contextualType is ArrayType contextualArray)
        {
            InferFromType(contextualArray.ElementType, sourceArray.ElementType, mapping, targetIdentities, continuation, depth + 1);
            return;
        }

        if (sourceType is TupleType sourceTuple && contextualType is TupleType contextualTuple &&
            sourceTuple.ElementTypes.Count == contextualTuple.ElementTypes.Count)
        {
            for (var i = 0; i < sourceTuple.ElementTypes.Count && !AllTargetsMapped(targetIdentities, mapping); i++)
            {
                InferFromType(contextualTuple.ElementTypes[i], sourceTuple.ElementTypes[i], mapping, targetIdentities, continuation, depth + 1);
            }

            return;
        }

        if (sourceType is UnionType sourceUnion && contextualType is UnionType contextualUnion)
        {
            // Provenance: pinned typescript-go internal/checker/inference.go
            // inferFromTypes/inferToMultipleTypes. Narrow residual handling for optional/generic
            // callback parameters: peel exact primitive/literal fixed constituents before
            // binding a single remaining naked type variable. Other union shapes retain the
            // existing one-to-one fallback unchanged.
            static bool IsSimpleFixedUnionMemberIdentical(TsType fixedMember, TsType contextualMember)
            {
                if (fixedMember is LiteralType sourceLiteral &&
                    contextualMember is LiteralType contextualLiteral)
                {
                    if (!ReferenceEquals(sourceLiteral.BaseType, contextualLiteral.BaseType))
                    {
                        return false;
                    }

                    if (sourceLiteral.Value == contextualLiteral.Value)
                    {
                        return LiteralsHaveCompatibleIdentity(sourceLiteral, contextualLiteral);
                    }

                    return sourceLiteral.BaseType == PrimitiveType.Number &&
                        TryGetNumber(sourceLiteral, out var sourceNumber) &&
                        TryGetNumber(contextualLiteral, out var contextualNumber) &&
                        sourceNumber == contextualNumber;
                }

                return (fixedMember, contextualMember) switch
                {
                    (PrimitiveType sourcePrimitive, PrimitiveType contextualPrimitive) =>
                        sourcePrimitive.DisplayName == contextualPrimitive.DisplayName,
                    (PrimitiveType { DisplayName: "string" }, LiteralType { BaseType.DisplayName: "string" }) => true,
                    (PrimitiveType { DisplayName: "number" }, LiteralType { BaseType.DisplayName: "number" }) => true,
                    _ => false,
                };
            }

            var targetMembers = new List<TsType>();
            foreach (var sourceMember in sourceUnion.Types)
            {
                if (MayContainUnmappedTypeParameter(
                        sourceMember,
                        targetIdentities,
                        mapping,
                        continuation.ActiveChecks))
                {
                    targetMembers.Add(sourceMember);
                }
            }

            if (targetMembers.Count == 1 &&
                targetMembers[0] is TypeParameterType nakedParameter &&
                targetIdentities.Contains(nakedParameter.Identity) &&
                !mapping.ContainsKey(nakedParameter.Identity) &&
                sourceUnion.Types.All(sourceMember =>
                    ReferenceEquals(sourceMember, nakedParameter) ||
                    sourceMember is PrimitiveType or LiteralType))
            {
                var fixedMembers = sourceUnion.Types
                    .Where(sourceMember => !ReferenceEquals(sourceMember, nakedParameter))
                    .ToList();
                var residualContextual = contextualUnion.Types
                    .Where(contextualMember => !fixedMembers.Any(fixedMember =>
                        IsSimpleFixedUnionMemberIdentical(fixedMember, contextualMember)))
                    .ToList();
                var residualType = residualContextual.Count switch
                {
                    0 => contextualUnion,
                    1 => residualContextual[0],
                    _ => new UnionType(residualContextual),
                };
                InferFromType(
                    residualType,
                    nakedParameter,
                    mapping,
                    targetIdentities,
                    continuation,
                    depth + 1);
                return;
            }

            var remaining = contextualUnion.Types.ToList();
            foreach (var sourceMember in sourceUnion.Types)
            {
                if (AllTargetsMapped(targetIdentities, mapping) || IsBudgetExhausted(continuation))
                {
                    break;
                }

                if (!MayContainUnmappedTypeParameter(sourceMember, targetIdentities, mapping, continuation.ActiveChecks))
                {
                    continue;
                }

                var match = remaining.FirstOrDefault(contextualMember =>
                    InferenceTypeKey(contextualMember) == InferenceTypeKey(sourceMember));
                if (match is null && remaining.Count > 0)
                {
                    match = remaining[0];
                }

                if (match is null)
                {
                    continue;
                }

                remaining.Remove(match);
                InferFromType(match, sourceMember, mapping, targetIdentities, continuation, depth + 1);
            }

            return;
        }

        if (sourceType is IntersectionType sourceIntersection && contextualType is IntersectionType contextualIntersection)
        {
            var remaining = contextualIntersection.Types.ToList();
            foreach (var sourceMember in sourceIntersection.Types)
            {
                if (AllTargetsMapped(targetIdentities, mapping) || IsBudgetExhausted(continuation))
                {
                    break;
                }

                if (!MayContainUnmappedTypeParameter(sourceMember, targetIdentities, mapping, continuation.ActiveChecks))
                {
                    continue;
                }

                var match = remaining.FirstOrDefault(contextualMember =>
                    InferenceTypeKey(contextualMember) == InferenceTypeKey(sourceMember));
                if (match is null && remaining.Count > 0)
                {
                    match = remaining[0];
                }

                if (match is null)
                {
                    continue;
                }

                remaining.Remove(match);
                InferFromType(match, sourceMember, mapping, targetIdentities, continuation, depth + 1);
            }

            return;
        }

        if (sourceType is FunctionType sourceFunction && contextualType is FunctionType contextualFunction)
        {
            if (sourceFunction.ContextualThisType is not null &&
                contextualFunction.ContextualThisType is not null)
            {
                // Provenance: pinned typescript-go internal/checker/inference.go
                // applyToParameterTypes compares leading this parameters before runtime ones.
                InferFromType(
                    contextualFunction.ContextualThisType,
                    sourceFunction.ContextualThisType,
                    mapping,
                    targetIdentities,
                    continuation,
                    depth + 1);
                if (AllTargetsMapped(targetIdentities, mapping))
                {
                    return;
                }
            }

            var count = Math.Min(sourceFunction.Parameters.Count, contextualFunction.Parameters.Count);
            for (var i = 0; i < count; i++)
            {
                if (AllTargetsMapped(targetIdentities, mapping))
                {
                    return;
                }

                InferFromType(
                    contextualFunction.Parameters[i].Type,
                    sourceFunction.Parameters[i].Type,
                    mapping,
                    targetIdentities,
                    continuation,
                    depth + 1);
            }

            if (!AllTargetsMapped(targetIdentities, mapping))
            {
                InferFromType(contextualFunction.ReturnType, sourceFunction.ReturnType, mapping, targetIdentities, continuation, depth + 1);
            }

            return;
        }

        if (sourceType is ConstructorType sourceConstructor && contextualType is ConstructorType contextualConstructor)
        {
            InferFromType(contextualConstructor.InstanceType, sourceConstructor.InstanceType, mapping, targetIdentities, continuation, depth + 1);
            var count = Math.Min(sourceConstructor.Parameters.Count, contextualConstructor.Parameters.Count);
            for (var i = 0; i < count; i++)
            {
                if (AllTargetsMapped(targetIdentities, mapping))
                {
                    return;
                }

                InferFromType(
                    contextualConstructor.Parameters[i].Type,
                    sourceConstructor.Parameters[i].Type,
                    mapping,
                    targetIdentities,
                    continuation,
                    depth + 1);
            }

            return;
        }

        if (sourceType is ObjectType sourceObject && contextualType is ObjectType contextualObject)
        {
            if (sourceObject.GenericSymbol is not null &&
                ReferenceEquals(sourceObject.GenericSymbol, contextualObject.GenericSymbol) &&
                sourceObject.GenericArguments is { Count: > 0 } sourceGenericArguments &&
                contextualObject.GenericArguments is { Count: > 0 } contextualGenericArguments &&
                sourceGenericArguments.Count == contextualGenericArguments.Count)
            {
                for (var i = 0; i < sourceGenericArguments.Count; i++)
                {
                    if (AllTargetsMapped(targetIdentities, mapping))
                    {
                        return;
                    }

                    InferFromType(contextualGenericArguments[i], sourceGenericArguments[i], mapping, targetIdentities, continuation, depth + 1);
                }

                return;
            }

            if (sourceObject.TypeArguments is { Count: > 0 } sourceArguments &&
                contextualObject.TypeArguments is { Count: > 0 } contextualArguments &&
                sourceArguments.Count == contextualArguments.Count &&
                sourceObject.Name is not null && contextualObject.Name is not null &&
                BaseGenericName(sourceObject.Name) == BaseGenericName(contextualObject.Name))
            {
                var sourceValues = GetTypeArgumentValues(sourceObject, sourceArguments);
                var contextualValues = GetTypeArgumentValues(contextualObject, contextualArguments);
                for (var i = 0; i < sourceValues.Count; i++)
                {
                    if (AllTargetsMapped(targetIdentities, mapping))
                    {
                        return;
                    }

                    InferFromType(contextualValues[i], sourceValues[i], mapping, targetIdentities, continuation, depth + 1);
                }

                return;
            }

            foreach (var sourceProperty in sourceObject.Properties)
            {
                if (AllTargetsMapped(targetIdentities, mapping))
                {
                    return;
                }

                if (!MayContainUnmappedTypeParameter(sourceProperty.Type, targetIdentities, mapping, continuation.ActiveChecks))
                {
                    continue;
                }

                var contextualProperty = contextualObject.Properties.FirstOrDefault(
                    property => property.Key == sourceProperty.Key);
                if (contextualProperty is not null)
                {
                    InferFromType(
                        contextualProperty.Type,
                        sourceProperty.Type,
                        mapping,
                        targetIdentities,
                        continuation,
                        depth + 1);
                }
            }

            var callCount = Math.Min(sourceObject.CallSignatures.Count, contextualObject.CallSignatures.Count);
            for (var i = 0; i < callCount; i++)
            {
                if (AllTargetsMapped(targetIdentities, mapping))
                {
                    return;
                }

                var sourceSignature = sourceObject.CallSignatures[i];
                var contextualSignature = contextualObject.CallSignatures[i];
                if (!SignatureMayContainUnmappedTypeParameter(sourceSignature, targetIdentities, mapping, continuation.ActiveChecks))
                {
                    continue;
                }

                InferFromType(
                    new FunctionType(
                        contextualSignature.Parameters,
                        contextualSignature.ReturnType),
                    new FunctionType(
                        sourceSignature.Parameters,
                        sourceSignature.ReturnType),
                    mapping,
                    targetIdentities,
                    continuation,
                    depth + 1);
            }

            var constructCount = Math.Min(sourceObject.ConstructSignatures.Count, contextualObject.ConstructSignatures.Count);
            for (var i = 0; i < constructCount; i++)
            {
                if (AllTargetsMapped(targetIdentities, mapping))
                {
                    return;
                }

                var sourceConstructorSignature = sourceObject.ConstructSignatures[i];
                var contextualConstructorSignature = contextualObject.ConstructSignatures[i];
                if (!ConstructorMayContainUnmappedTypeParameter(sourceConstructorSignature, targetIdentities, mapping, continuation.ActiveChecks))
                {
                    continue;
                }

                InferFromType(
                    new ConstructorType(
                        contextualConstructorSignature.Parameters,
                        contextualConstructorSignature.InstanceType),
                    new ConstructorType(
                        sourceConstructorSignature.Parameters,
                        sourceConstructorSignature.InstanceType),
                    mapping,
                    targetIdentities,
                    continuation,
                    depth + 1);
            }

            if (!AllTargetsMapped(targetIdentities, mapping))
            {
                InferFromObjectIndexTypes(
                    contextualObject,
                    sourceObject,
                    mapping,
                    targetIdentities,
                    continuation,
                    depth + 1);
            }
        }
    }

    private static void InferFromObjectIndexTypes(
        ObjectType contextualObject,
        ObjectType sourceObject,
        Dictionary<object, TsType> mapping,
        HashSet<object> targetIdentities,
        InferenceContinuation continuation,
        int depth)
    {
        if (contextualObject.IndexSignatures.Count == 0)
        {
            return;
        }

        foreach (var targetSignature in contextualObject.IndexSignatures)
        {
            if (AllTargetsMapped(targetIdentities, mapping))
            {
                return;
            }

            if (!MayContainUnmappedTypeParameter(
                    targetSignature.ValueType,
                    targetIdentities,
                    mapping,
                    continuation.ActiveChecks))
            {
                continue;
            }

            var isNumericTarget = targetSignature.KeyType.DisplayName == "number";
            List<TsType>? candidates = null;
            foreach (var property in sourceObject.Properties)
            {
                if ((isNumericTarget && !IsNumericPropertyName(property.Name)) ||
                    property.Type is DeferredType)
                {
                    continue;
                }

                (candidates ??= []).Add(property.Type);
            }

            foreach (var sourceSignature in sourceObject.IndexSignatures)
            {
                var sourceKeyName = sourceSignature.KeyType.DisplayName;
                if (isNumericTarget
                        ? sourceKeyName != "number"
                        : sourceKeyName is not ("string" or "number"))
                {
                    continue;
                }

                (candidates ??= []).Add(sourceSignature.ValueType);
            }

            if (candidates is { Count: > 0 })
            {
                var candidateType = candidates.Count == 1
                    ? candidates[0]
                    : new UnionType(candidates);
                InferFromType(
                    targetSignature.ValueType,
                    candidateType,
                    mapping,
                    targetIdentities,
                    continuation,
                    depth);
            }
        }
    }

    private static bool IsBudgetExhausted(InferenceContinuation continuation) =>
        continuation.RemainingSteps <= 0;

    private static bool IsHomomorphicMappedAlias(TypeAliasSymbol alias)
    {
        if (alias.Declaration.TypeParameters.Count != 1)
        {
            return false;
        }

        var parameterName = alias.Declaration.TypeParameters[0].Name.Value;
        var declarationType = alias.Declaration.Type;
        while (declarationType is ParenthesizedTypeSyntax parenthesized)
        {
            declarationType = parenthesized.Type;
        }

        if (declarationType is not MappedTypeSyntax { NameType: null } mapped)
        {
            return false;
        }

        var constraint = mapped.Constraint;
        while (constraint is ParenthesizedTypeSyntax parenthesizedConstraint)
        {
            constraint = parenthesizedConstraint.Type;
        }

        return constraint is KeyOfTypeSyntax
            {
                Type: TypeReferenceSyntax { TypeArguments.Count: 0 } keyReference,
            } &&
            keyReference.TypeName.Value == parameterName;
    }

    private static bool CanInferHomomorphicMappedBase(TsType rawContextualType)
    {
        var contextualType = Materialize(rawContextualType);
        return contextualType switch
        {
            ArrayType or TupleType => true,
            ObjectType obj => obj.Properties.Count > 0 ||
                obj.IndexSignatures.Count > 0 ||
                obj.IndexValueType is not null ||
                obj.CallSignatures.Count > 0 ||
                obj.ConstructSignatures.Count > 0,
            UnionType union => union.Types.Any(CanInferHomomorphicMappedBase),
            IntersectionType intersection => intersection.Types.Any(CanInferHomomorphicMappedBase),
            _ => false,
        };
    }

    private static bool SignatureMayContainUnmappedTypeParameter(
        FunctionType signature,
        HashSet<object> targetIdentities,
        IReadOnlyDictionary<object, TsType> mapping,
        HashSet<TsType> active)
    {
        if (MayContainUnmappedTypeParameter(signature.ReturnType, targetIdentities, mapping, active))
        {
            return true;
        }

        foreach (var parameter in signature.Parameters)
        {
            if (MayContainUnmappedTypeParameter(parameter.Type, targetIdentities, mapping, active))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ConstructorMayContainUnmappedTypeParameter(
        ConstructorType signature,
        HashSet<object> targetIdentities,
        IReadOnlyDictionary<object, TsType> mapping,
        HashSet<TsType> active)
    {
        if (MayContainUnmappedTypeParameter(signature.InstanceType, targetIdentities, mapping, active))
        {
            return true;
        }

        foreach (var parameter in signature.Parameters)
        {
            if (MayContainUnmappedTypeParameter(parameter.Type, targetIdentities, mapping, active))
            {
                return true;
            }
        }

        return false;
    }

    internal static string InferenceTypeKey(TsType type)
    {
        return type switch
        {
            PrimitiveType primitive => "primitive:" + primitive.DisplayName,
            LiteralType literal => literal.UniqueSymbolIdentity is { } identity
                ? "symbol:" + identity
                : "literal:" + literal.Value,
            TypeParameterType parameter => "parameter:" + parameter.Name,
            ObjectType { Name: not null } obj => "object:" + BaseGenericName(obj.Name),
            ObjectType { AliasDisplayName: not null } obj => "object:" + BaseGenericName(obj.AliasDisplayName),
            ArrayType => "array",
            TupleType => "tuple",
            FunctionType => "function",
            ConstructorType => "constructor",
            TypeAliasReference aliasReference => aliasReference.Arguments.Count == 0
                ? "alias:" + aliasReference.Alias.Name
                : "alias:" + aliasReference.Alias.Name + "<" + aliasReference.Arguments.Count + ">",
            NamedObjectReference namedReference when namedReference.Target.Name is not null =>
                "object:" + BaseGenericName(namedReference.Target.Name),
            DeferredTypeReference deferredReference when deferredReference.Target is ObjectType { Name: not null } deferredObject =>
                "object:" + BaseGenericName(deferredObject.Name),
            UnionType { AliasDisplayName: not null } union => "union:" + union.AliasDisplayName,
            IntersectionType { AliasDisplayName: not null } intersection => "intersection:" + intersection.AliasDisplayName,
            _ => type.GetType().Name,
        };
    }

    private static FunctionType SubstituteFunction(FunctionType function, IReadOnlyDictionary<object, TsType> mapping, bool eraseTypeParameters)
    {
        var substituter = new TypeSubstituter(mapping);
        var parameters = function.Parameters
            .Select(parameter => parameter with { Type = substituter.Apply(parameter.Type) })
            .ToArray();
        var returnType = substituter.Apply(function.ReturnType);
        var typeParameters = eraseTypeParameters
            ? []
            : function.TypeParameters
                .Select(parameter =>
                {
                    var constraint = parameter.Constraint is null ? null : substituter.Apply(parameter.Constraint);
                    var actualConstraint = parameter.ActualConstraint is null ? null : substituter.Apply(parameter.ActualConstraint);
                    var declaredConstraint = parameter.DeclaredConstraint is null ? null : substituter.Apply(parameter.DeclaredConstraint);
                    var defaultType = parameter.DefaultType is null ? null : substituter.Apply(parameter.DefaultType);
                    return ReferenceEquals(constraint, parameter.Constraint) &&
                           ReferenceEquals(actualConstraint, parameter.ActualConstraint) &&
                           ReferenceEquals(declaredConstraint, parameter.DeclaredConstraint) &&
                           ReferenceEquals(defaultType, parameter.DefaultType)
                        ? parameter
                        : parameter.WithConstraintParts(constraint, actualConstraint, defaultType, declaredConstraint);
                })
                .ToArray();
        return new FunctionType(
            parameters,
            returnType,
            function.Name,
            typeParameterNames: typeParameters.Select(static parameter => parameter.Name).ToArray(),
            typeParameters: typeParameters,
            typePredicate: function.TypePredicate is null
                ? null
                : function.TypePredicate with { AssertedType = substituter.Apply(function.TypePredicate.AssertedType) },
            aliasDisplayName: function.AliasDisplayName,
            contextualThisType: function.ContextualThisType is null
                ? null
                : substituter.Apply(function.ContextualThisType));
    }

    internal static FunctionType InstantiateFunctionSignatureInContext(FunctionType source, FunctionType target)
    {
        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        InferFunctionTypeParameters(source, target, mapping);
        foreach (var parameter in source.TypeParameters)
        {
            if (!mapping.ContainsKey(parameter.Identity))
            {
                mapping[parameter.Identity] = parameter.Constraint is null
                    ? PrimitiveType.Unknown
                    : Substitute(parameter.Constraint, mapping);
            }
        }

        return SubstituteFunction(source, mapping, eraseTypeParameters: true);
    }

    internal static TsType WithInstantiationIdentity(
        TsType type,
        TypeSymbol symbol,
        IReadOnlyList<TypeParameterSyntax> typeParameters,
        IReadOnlyList<TsType> arguments)
    {
        if (typeParameters.Count > 0 &&
            type.InstantiationIdentity is null &&
            (symbol is TypeAliasSymbol
                ? CanTransferInstantiationIdentity(type)
                : CanAttachInstantiationIdentity(type)))
        {
            type.InstantiationIdentity = new TypeInstantiationIdentity(symbol, typeParameters, arguments);
        }

        return type;
    }

    private static bool CanAttachInstantiationIdentity(TsType type) => type switch
    {
        IntersectionType or UnionType or MappedType or NoInferType or DeferredType => true,
        ObjectType => true,
        ArrayType or TupleType => true,
        _ => false,
    };

    // Non-generic named objects are owned by their declaration symbol and reused across unrelated
    // aliases. Stamping an alias instantiation identity onto one would make every later occurrence
    // look like that first instantiation during inference and relation checking. Generic interface
    // and class instantiations already receive their own identity from TypeResolver.
    private static bool CanTransferInstantiationIdentity(TsType type) =>
        (type is FunctionType || CanAttachInstantiationIdentity(type)) &&
        type is not ObjectType
        {
            Name: not null,
            GenericSymbol: not null,
            GenericArguments: null or { Count: 0 },
        };

    internal static TsType Substitute(TsType type, IReadOnlyDictionary<object, TsType> mapping)
    {
        if (mapping.Count == 0)
        {
            return type;
        }

        var substituter = new TypeSubstituter(mapping);
        return substituter.Apply(type);
    }

    /// <summary>
    /// Instantiation entry point backed by the upstream-shaped
    /// <see cref="TypeMapper"/> model (provenance: internal/checker/types.go
    /// instantiateType / internal/checker/mapper.go).</summary>
    public static TsType Substitute(TsType type, TypeMapper mapper)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(mapper);
        return TypeMapper.InstantiateWithMapper(type, mapper);
    }

    internal static bool ContainsPolymorphicThis(TsType type) =>
        TypeSubstitutionHelpers.ContainsIdentity(type, TypeResolver.PolymorphicThisProbeMapping);

    internal static TsType SubstituteThis(TsType type, TsType receiver) =>
        ContainsPolymorphicThis(type)
            ? SubstituteThisKnownAffected(type, receiver)
            : type;

    // Callers probe first so GetDerivedThisType stays lazy; a positive probe guarantees the
    // exact ContainsIdentity traversal has already succeeded for this instance.
    internal static TsType SubstituteThisKnownAffected(TsType type, TsType receiver) =>
        new TypeSubstituter(CreateThisMapping(receiver)).ApplyKnownAffected(type);

    // HasThisOutsideIndexedAccess is only a negative gate. Apply still performs the exact
    // ContainsIdentity check because indexed-access and depth boundaries differ.
    private static TsType SubstituteThisAfterProbe(TsType type, TsType receiver) =>
        new TypeSubstituter(CreateThisMapping(receiver)).Apply(type);

    private static Dictionary<object, TsType> CreateThisMapping(TsType receiver) =>
        new(ReferenceEqualityComparer.Instance)
        {
            [TypeResolver.ThisTypeIdentity] = receiver,
        };

    internal sealed class TypeSubstituter(IReadOnlyDictionary<object, TsType> mapping)
    {
        private Dictionary<ObjectType, ObjectType>? _objects;
        private Dictionary<FunctionType, FunctionType>? _functions;
        private Dictionary<ConstructorType, ConstructorType>? _constructors;
        private Dictionary<DeferredType, TsType>? _deferred;
        private HashSet<DeferredType>? _activeDeferred;
        private HashSet<TsType>? _identityActive;
        private HashSet<TypeInstantiationIdentity>? _activeInstantiationIdentities;
        private HashSet<ObjectType>? _activeObjects;
        private Dictionary<TsType, bool>? _identityPresence;
        private int _applyDepth;

        private Dictionary<ObjectType, ObjectType> Objects =>
            _objects ??= new Dictionary<ObjectType, ObjectType>(TypeIdentityComparer.Instance);

        private Dictionary<FunctionType, FunctionType> Functions =>
            _functions ??= new Dictionary<FunctionType, FunctionType>(TypeIdentityComparer.Instance);

        private Dictionary<ConstructorType, ConstructorType> Constructors =>
            _constructors ??= new Dictionary<ConstructorType, ConstructorType>(TypeIdentityComparer.Instance);

        private Dictionary<DeferredType, TsType> Deferred =>
            _deferred ??= new Dictionary<DeferredType, TsType>(TypeIdentityComparer.Instance);

        private HashSet<DeferredType> ActiveDeferred =>
            _activeDeferred ??= new HashSet<DeferredType>(TypeIdentityComparer.Instance);

        private HashSet<TsType> IdentityActive =>
            _identityActive ??= new HashSet<TsType>(TypeIdentityComparer.Instance);

        private HashSet<TypeInstantiationIdentity> ActiveInstantiationIdentities =>
            _activeInstantiationIdentities ??= new HashSet<TypeInstantiationIdentity>(ReferenceEqualityComparer.Instance);

        private HashSet<ObjectType> ActiveObjects =>
            _activeObjects ??= new HashSet<ObjectType>(TypeIdentityComparer.Instance);

        private void ResetTransientState()
        {
            // Active recursion guards and the contains-identity memo only describe one
            // substitution traversal. Result caches stay intact so repeated Apply calls on a
            // substituter retained by a deferred branch preserve exact reference identity.
            _activeDeferred = null;
            _identityActive = null;
            _activeInstantiationIdentities = null;
            _activeObjects = null;
            _identityPresence = null;
        }

        internal TsType[] ApplyAll(IReadOnlyList<TsType> types)
        {
            if (types.Count == 0)
            {
                return [];
            }

            _applyDepth++;
            try
            {
                var substituted = new TsType[types.Count];
                for (var i = 0; i < substituted.Length; i++)
                {
                    substituted[i] = Apply(types[i]);
                }

                return substituted;
            }
            finally
            {
                _applyDepth--;
                if (_applyDepth == 0)
                {
                    ResetTransientState();
                }
            }
        }

        /// <summary>
        /// Applies this substitution while replacing one source identity with an explicit
        /// placeholder. Used when an instantiated homomorphic mapped type must keep its source
        /// parameter rebindable per union/intersection constituent.
        /// </summary>
        internal TsType ApplyWithOverride(TsType type, object identity, TsType replacement) =>
            new TypeSubstituter(new OverrideMapping(mapping, identity, replacement)).Apply(type);

        private sealed class OverrideMapping(
            IReadOnlyDictionary<object, TsType> inner,
            object identity,
            TsType replacement) : IReadOnlyDictionary<object, TsType>
        {
            public TsType this[object key] =>
                TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();

            public IEnumerable<object> Keys
            {
                get
                {
                    foreach (var key in inner.Keys)
                    {
                        if (!ReferenceEquals(key, identity))
                        {
                            yield return key;
                        }
                    }

                    yield return identity;
                }
            }

            public IEnumerable<TsType> Values => Keys.Select(Resolve);

            public int Count => inner.ContainsKey(identity) ? inner.Count : inner.Count + 1;

            public bool ContainsKey(object key) => ReferenceEquals(key, identity) || inner.ContainsKey(key);

            public bool TryGetValue(object key, out TsType value)
            {
                if (ReferenceEquals(key, identity))
                {
                    value = replacement;
                    return true;
                }

                return inner.TryGetValue(key, out value!);
            }

            public IEnumerator<KeyValuePair<object, TsType>> GetEnumerator()
            {
                foreach (var key in Keys)
                {
                    yield return new KeyValuePair<object, TsType>(key, Resolve(key));
                }
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            private TsType Resolve(object key) => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
        }

        public TsType Apply(TsType type) => Apply(type, skipIdentityPresenceCheck: false);

        internal TsType ApplyKnownAffected(TsType type) =>
            Apply(type, skipIdentityPresenceCheck: true);

        private TsType Apply(TsType type, bool skipIdentityPresenceCheck)
        {
            _applyDepth++;
            try
            {
                var substituted = ApplyCore(type, skipIdentityPresenceCheck);
                if (ReferenceEquals(substituted, type) ||
                    type.InstantiationIdentity is not { } instantiationIdentity ||
                    substituted.InstantiationIdentity is not null ||
                    !CanTransferInstantiationIdentity(substituted))
                {
                    return substituted;
                }

                var activeInstantiationIdentities = ActiveInstantiationIdentities;
                if (!activeInstantiationIdentities.Add(instantiationIdentity))
                {
                    return substituted;
                }

                try
                {
                    var substitutedIdentity = instantiationIdentity.Substitute(this);
                    substituted.InstantiationIdentity = substitutedIdentity;
                    UpdateAliasDisplayName(substituted, substitutedIdentity);
                    return substituted;
                }
                finally
                {
                    activeInstantiationIdentities.Remove(instantiationIdentity);
                }
            }
            finally
            {
                _applyDepth--;
                if (_applyDepth == 0)
                {
                    ResetTransientState();
                }
            }
        }

        private TsType ApplyCore(TsType type, bool skipIdentityPresenceCheck)
        {
            if (type is not TypeParameterType && type is not InferTypePlaceholder)
            {
                var identityPresence = _identityPresence ??=
                    new Dictionary<TsType, bool>(TypeIdentityComparer.Instance);
                if (skipIdentityPresenceCheck)
                {
                    identityPresence[type] = true;
                }
                else
                {
                    if (!identityPresence.TryGetValue(type, out var containsIdentity))
                    {
                        containsIdentity = TypeSubstitutionHelpers.ContainsIdentity(type, mapping, IdentityActive, 0);
                        identityPresence[type] = containsIdentity;
                    }

                    if (!containsIdentity)
                    {
                        return type;
                    }
                }
            }

            switch (type)
            {
                case TypeParameterType parameter:
                    if (mapping.TryGetValue(parameter.Identity, out var replacement))
                    {
                        return parameter.IsNonNullAsserted
                            ? RemoveNullishForNonNullAssertion(replacement)
                            : replacement;
                    }

                    return ApplyTypeParameter(parameter);
                case InferTypePlaceholder infer:
                    return mapping.TryGetValue(infer.Identity, out var inferReplacement) ? inferReplacement : infer;
                case ArrayType array:
                    var substitutedElement = Apply(array.ElementType);
                    return ReferenceEquals(substitutedElement, array.ElementType)
                        ? array
                        : new ArrayType(substitutedElement, array.IsReadonly);
                case TupleType tuple:
                    var tupleChanged = false;
                    var substitutedTupleElements = new TsType[tuple.ElementTypes.Count];
                    for (var i = 0; i < substitutedTupleElements.Length; i++)
                    {
                        substitutedTupleElements[i] = Apply(tuple.ElementTypes[i]);
                        tupleChanged |= !ReferenceEquals(substitutedTupleElements[i], tuple.ElementTypes[i]);
                    }

                    TsType[]? substitutedDeclaredElements = null;
                    if (tuple.DeclaredElementTypes is { } declaredElements)
                    {
                        substitutedDeclaredElements = new TsType[declaredElements.Count];
                        for (var i = 0; i < substitutedDeclaredElements.Length; i++)
                        {
                            substitutedDeclaredElements[i] = Apply(declaredElements[i]);
                            tupleChanged |= !ReferenceEquals(substitutedDeclaredElements[i], declaredElements[i]);
                        }
                    }

                    if (!tupleChanged)
                    {
                        return tuple;
                    }

                    var substitutedTuple = new TupleType(
                        substitutedTupleElements,
                        tuple.IsReadonly,
                        tuple.OptionalElements,
                        substitutedDeclaredElements,
                        tuple.RestElements);
                    substitutedTuple.AliasDisplayName = tuple.AliasDisplayName;
                    return substitutedTuple;
                case UnionType union:
                    var unionChanged = false;
                    var substitutedUnionTypes = new TsType[union.Types.Count];
                    for (var i = 0; i < substitutedUnionTypes.Length; i++)
                    {
                        substitutedUnionTypes[i] = Apply(union.Types[i]);
                        unionChanged |= !ReferenceEquals(substitutedUnionTypes[i], union.Types[i]);
                    }

                    if (!unionChanged)
                    {
                        return union;
                    }

                    var substitutedUnion = new UnionType(substitutedUnionTypes);
                    substitutedUnion.AliasDisplayName = union.AliasDisplayName;
                    return substitutedUnion;
                case IntersectionType intersection:
                    var intersectionChanged = false;
                    var substitutedIntersectionTypes = new TsType[intersection.Types.Count];
                    for (var i = 0; i < substitutedIntersectionTypes.Length; i++)
                    {
                        substitutedIntersectionTypes[i] = Apply(intersection.Types[i]);
                        intersectionChanged |= !ReferenceEquals(substitutedIntersectionTypes[i], intersection.Types[i]);
                    }

                    if (!intersectionChanged)
                    {
                        return intersection;
                    }

                    var substitutedIntersection = IntersectionType.CreateNormalized(substitutedIntersectionTypes);
                    if (intersection.AliasDisplayName is not null)
                    {
                        switch (substitutedIntersection)
                        {
                            case IntersectionType normalizedIntersection:
                                normalizedIntersection.AliasDisplayName = intersection.AliasDisplayName;
                                break;
                            case UnionType normalizedUnion:
                                normalizedUnion.AliasDisplayName = intersection.AliasDisplayName;
                                break;
                        }
                    }

                    return substitutedIntersection;
                case TemplateLiteralType templateLiteral:
                    var templateChanged = false;
                    var substitutedTemplateTypes = new TsType[templateLiteral.Types.Count];
                    for (var i = 0; i < substitutedTemplateTypes.Length; i++)
                    {
                        substitutedTemplateTypes[i] = Apply(templateLiteral.Types[i]);
                        templateChanged |= !ReferenceEquals(substitutedTemplateTypes[i], templateLiteral.Types[i]);
                    }

                    return templateChanged
                        ? TemplateLiteralTypes.Create(templateLiteral.Texts, substitutedTemplateTypes)
                        : templateLiteral;
                case TypeResolver.StringMappingType stringMapping:
                    var substitutedMappingTarget = Apply(stringMapping.Target);
                    return ReferenceEquals(substitutedMappingTarget, stringMapping.Target)
                        ? stringMapping
                        : TypeResolver.ApplyStringMapping(substitutedMappingTarget, stringMapping.Kind);
                case NoInferType noInfer:
                    return noInfer.Substitute(this);
                case DeferredType deferred:
                    var deferredCache = Deferred;
                    if (deferredCache.TryGetValue(deferred, out var substitutedDeferred))
                    {
                        return substitutedDeferred;
                    }

                    var activeDeferred = ActiveDeferred;
                    if (!activeDeferred.Add(deferred))
                    {
                        // Recursive deferred types (for example an indexed access whose object
                        // recursively contains the same access) are coinductive under a finite
                        // substitution. Keep the original edge instead of recursing forever.
                        return deferred;
                    }

                    RecursiveAliasInstantiation? recursiveProvisional = null;
                    if (deferred is RecursiveAliasInstantiation recursiveSlot)
                    {
                        recursiveProvisional = new RecursiveAliasInstantiation(recursiveSlot.DisplayName);
                        deferredCache[deferred] = recursiveProvisional;
                    }

                    try
                    {
                        substitutedDeferred = deferred.Substitute(this);
                        if (recursiveProvisional is not null &&
                            !ReferenceEquals(substitutedDeferred, deferred))
                        {
                            recursiveProvisional.Resolve(substitutedDeferred);
                        }
                        deferredCache[deferred] = substitutedDeferred;
                        return substitutedDeferred;
                    }
                    catch
                    {
                        if (recursiveProvisional is not null)
                        {
                            deferredCache.Remove(deferred);
                        }

                        throw;
                    }
                    finally
                    {
                        activeDeferred.Remove(deferred);
                    }
                case ObjectType { MappedIntersectionSource: { } sourceIntersection } obj:
                    var substitutedSource = Apply(sourceIntersection);
                    if (ReferenceEquals(substitutedSource, sourceIntersection))
                    {
                        return obj;
                    }

                    if (substitutedSource is IntersectionType mappedSourceIntersection &&
                        TypeOperations.TryCreateMappedIntersectionObjectView(
                            mappedSourceIntersection,
                            obj.AliasDisplayName ?? mappedSourceIntersection.DisplayName,
                            out var rebuiltView))
                    {
                        rebuiltView.GenericSymbol = obj.GenericSymbol;
                        rebuiltView.InstantiationKeyIdentity = obj.InstantiationKeyIdentity;
                        if (obj.GenericArguments is { Count: > 0 } genericArguments)
                        {
                            rebuiltView.GenericArguments = genericArguments.Select(Apply).ToArray();
                        }

                        return rebuiltView;
                    }

                    return substitutedSource;
                case ObjectType obj:
                    return ApplyObject(obj);
                case FunctionType function:
                    return ApplyFunction(function);
                case ConstructorType constructor:
                    return ApplyConstructor(constructor);
                default:
                    return type;
            }
        }

        private TypeParameterType ApplyTypeParameter(TypeParameterType parameter)
        {
            var constraint = parameter.Constraint is null ? null : Apply(parameter.Constraint);
            var actualConstraint = parameter.ActualConstraint is null ? null : Apply(parameter.ActualConstraint);
            var declaredConstraint = parameter.DeclaredConstraint is null ? null : Apply(parameter.DeclaredConstraint);
            var defaultType = parameter.DefaultType is null ? null : Apply(parameter.DefaultType);
            if (ReferenceEquals(constraint, parameter.Constraint) &&
                ReferenceEquals(actualConstraint, parameter.ActualConstraint) &&
                ReferenceEquals(declaredConstraint, parameter.DeclaredConstraint) &&
                ReferenceEquals(defaultType, parameter.DefaultType))
            {
                return parameter;
            }

            return parameter.WithConstraintParts(constraint, actualConstraint, defaultType, declaredConstraint);
        }

        private static TsType RemoveNullishForNonNullAssertion(TsType rawType)
        {
            var type = TypeRelations.Materialize(rawType);
            if (type is UnionType union)
            {
                var kept = new List<TsType>(union.Types.Count);
                foreach (var member in union.Types)
                {
                    var narrowed = RemoveNullishForNonNullAssertion(member);
                    if (!narrowed.IsNever)
                    {
                        kept.Add(narrowed);
                    }
                }

                return kept.Count switch
                {
                    0 => PrimitiveType.Never,
                    1 => kept[0],
                    _ => UnionType.CreateFromResolvedTypes(kept.ToArray()),
                };
            }

            if (type is PrimitiveType { DisplayName: "null" or "undefined" or "void" })
            {
                return PrimitiveType.Never;
            }

            if (type is TypeParameterType parameter)
            {
                if (parameter.Constraint is null)
                {
                    return parameter.WithNonNullAssertion();
                }

                var constraint = RemoveNullishForNonNullAssertion(parameter.Constraint);
                return constraint.IsNever
                    ? PrimitiveType.Never
                    : parameter.Narrow(constraint).WithNonNullAssertion();
            }

            return type;
        }

        private static void UpdateAliasDisplayName(TsType type, TypeInstantiationIdentity instantiationIdentity)
        {
            var displayName = instantiationIdentity.FormatDisplayName();
            switch (type)
            {
                case IntersectionType { AliasDisplayName: not null } intersection:
                    intersection.AliasDisplayName = displayName;
                    break;
                case UnionType { AliasDisplayName: not null } union:
                    union.AliasDisplayName = displayName;
                    break;
                case TupleType { AliasDisplayName: not null } tuple:
                    tuple.AliasDisplayName = displayName;
                    break;
                case FunctionType { AliasDisplayName: not null } function:
                    function.AliasDisplayName = displayName;
                    break;
                case ObjectType { Name: null, AliasDisplayName: not null } obj:
                    obj.AliasDisplayName = displayName;
                    break;
                case MappedType { AliasDisplayName: not null } mapped:
                    mapped.AliasDisplayName = displayName;
                    break;
                case ConditionalType { AliasDisplayName: not null } conditional:
                    conditional.AliasDisplayName = displayName;
                    break;
                case InferenceConditionalType { AliasDisplayName: not null } inferenceConditional:
                    inferenceConditional.AliasDisplayName = displayName;
                    break;
            }
        }

        private TsType[] ApplyArray(IReadOnlyList<TsType> types, ref bool changed)
        {
            var result = new TsType[types.Count];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = Apply(types[i]);
                changed |= !ReferenceEquals(result[i], types[i]);
            }

            return result;
        }

        private ObjectType ApplyObject(ObjectType obj)
        {
            var objectCache = Objects;
            if (objectCache.TryGetValue(obj, out var existing))
            {
                return existing;
            }

            var activeObjects = ActiveObjects;
            if (!activeObjects.Add(obj))
            {
                // Recursive generic aliases can contain the object being substituted in their
                // own type arguments (for example a conditional alias whose branch is one of its
                // arguments). Keep the original coinductive edge until the substituted object is
                // cached instead of recursing through the cycle forever.
                return obj;
            }

            try
            {
                ObjectType? result = null;
                var typeArguments = obj.TypeArguments?.ToDictionary(pair => pair.Key, pair => Apply(pair.Value));
                if (obj.GenericSymbol is { } genericSymbol &&
                    obj.GenericArguments is { Count: > 0 } genericArguments)
                {
                    var substitutedArguments = new TsType[genericArguments.Count];
                    var argumentsChanged = false;
                    for (var i = 0; i < genericArguments.Count; i++)
                    {
                        substitutedArguments[i] = Apply(genericArguments[i]);
                        argumentsChanged |= !ReferenceEquals(substitutedArguments[i], genericArguments[i]);
                    }

                    if (argumentsChanged)
                    {
                        var canonical = genericSymbol switch
                        {
                            InterfaceSymbol interfaceSymbol => interfaceSymbol.Instantiate(substitutedArguments),
                            TypeAliasSymbol aliasSymbol => aliasSymbol.Instantiate(substitutedArguments),
                            ClassSymbol classSymbol => classSymbol.Instantiate(substitutedArguments),
                            _ => null,
                        };
                        if (canonical is ObjectType canonicalObject)
                        {
                            if (TryPreserveBroadMappedProxy(
                                    obj,
                                    genericSymbol,
                                    genericArguments,
                                    substitutedArguments,
                                    canonicalObject,
                                    out var preservedProxy))
                            {
                                objectCache[obj] = preservedProxy;
                                return preservedProxy;
                            }

                            objectCache[obj] = canonicalObject;
                            return canonicalObject;
                        }
                    }
                }

                var displayName = obj.Name;
                if (displayName is not null && displayName.Contains('<') && typeArguments is { Count: > 0 })
                {
                    var orderedArguments = GetTypeArgumentValues(obj, typeArguments);
                    displayName = $"{BaseGenericName(displayName)}<{string.Join(", ", orderedArguments.Select(static argument => argument.DisplayName))}>";
                }

                IReadOnlyList<TsProperty> ResolveProperties()
                {
                    var properties = obj.Properties;
                    if (ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
                    {
                        return properties;
                    }

                    TsProperty[]? substitutedProperties = null;
                    for (var i = 0; i < properties.Count; i++)
                    {
                        var property = properties[i];
                        var substitutedType = Apply(property.Type);
                        var substitutedWriteType = property.WriteType is null
                            ? null
                            : Apply(property.WriteType);
                        if (ReferenceEquals(substitutedType, property.Type) &&
                            ReferenceEquals(substitutedWriteType, property.WriteType))
                        {
                            if (substitutedProperties is not null)
                            {
                                substitutedProperties[i] = property;
                            }

                            continue;
                        }

                        if (substitutedProperties is null)
                        {
                            substitutedProperties = new TsProperty[properties.Count];
                            for (var previous = 0; previous < i; previous++)
                            {
                                substitutedProperties[previous] = properties[previous];
                            }
                        }

                        substitutedProperties[i] = property with
                        {
                            Type = substitutedType,
                            WriteType = substitutedWriteType,
                        };
                    }

                    return substitutedProperties ?? properties;
                }

                IReadOnlyList<ConstructorType> ResolveConstructSignatures()
                {
                    var signatures = obj.ConstructSignatures;
                    if (ReferenceEquals(signatures, ProvisionalTypeList<ConstructorType>.Instance))
                    {
                        return signatures;
                    }

                    var changed = false;
                    var substituted = new ConstructorType[signatures.Count];
                    for (var i = 0; i < substituted.Length; i++)
                    {
                        substituted[i] = ApplyConstructor(signatures[i]);
                        changed |= !ReferenceEquals(substituted[i], signatures[i]);
                    }

                    return changed ? substituted : signatures;
                }

                IReadOnlyList<FunctionType> ResolveCallSignatures()
                {
                    var signatures = obj.CallSignatures;
                    if (ReferenceEquals(signatures, ProvisionalTypeList<FunctionType>.Instance))
                    {
                        return signatures;
                    }

                    var changed = false;
                    var substituted = new FunctionType[signatures.Count];
                    for (var i = 0; i < substituted.Length; i++)
                    {
                        substituted[i] = ApplyFunction(signatures[i]);
                        changed |= !ReferenceEquals(substituted[i], signatures[i]);
                    }

                    return changed ? substituted : signatures;
                }

                IReadOnlyList<IndexSignatureType> ResolveIndexSignatures()
                {
                    var signatures = obj.IndexSignatures;
                    if (ReferenceEquals(signatures, ProvisionalTypeList<IndexSignatureType>.Instance))
                    {
                        return signatures;
                    }

                    var changed = false;
                    var substituted = new IndexSignatureType[signatures.Count];
                    for (var i = 0; i < substituted.Length; i++)
                    {
                        var signature = signatures[i];
                        var keyType = Apply(signature.KeyType);
                        var valueType = Apply(signature.ValueType);
                        var signatureChanged = !ReferenceEquals(keyType, signature.KeyType) ||
                            !ReferenceEquals(valueType, signature.ValueType);
                        changed |= signatureChanged;
                        substituted[i] = signatureChanged
                            ? new IndexSignatureType(keyType, valueType, signature.IsReadonly, signature.ParameterName)
                            : signature;
                    }

                    return changed ? substituted : signatures;
                }

                result = new ObjectType(
                    displayName,
                    ResolveProperties,
                    typeArguments,
                    obj.IndexValueType is null ? null : Apply(obj.IndexValueType),
                    arrayElementType: obj.ArrayElementType is null ? null : Apply(obj.ArrayElementType),
                    isArrayDerived: obj.IsArrayDerived,
                    aliasDisplayName: obj.AliasDisplayName,
                    indexSignatureResolver: ResolveIndexSignatures,
                    callSignatureResolver: ResolveCallSignatures,
                    constructSignatureResolver: ResolveConstructSignatures)
                {
                    GenericSymbol = obj.GenericSymbol,
                    ClassExpressionSymbol = obj.ClassExpressionSymbol,
                    IsSyntheticOverloadHolder = obj.IsSyntheticOverloadHolder,
                    InstantiationKeyIdentity = obj.InstantiationKeyIdentity,
                    IndexValueResolver = obj.IndexValueResolver,
                    IsUnresolvedMappedProxy = obj.IsUnresolvedMappedProxy,
                    UnresolvedMappedKeyConstraint = obj.UnresolvedMappedKeyConstraint,
                    SourceMappedType = obj.SourceMappedType,
                    IsContextualMappedObject = obj.IsContextualMappedObject,
                    IsMaterializedMappedType = obj.IsMaterializedMappedType,
                    IsClassConstructorValue = obj.IsClassConstructorValue,
                };
                objectCache[obj] = result;
                return result;
            }
            finally
            {
                activeObjects.Remove(obj);
            }
        }

        private bool TryPreserveBroadMappedProxy(
            ObjectType sourceProxy,
            TypeSymbol genericSymbol,
            IReadOnlyList<TsType> originalArguments,
            IReadOnlyList<TsType> substitutedArguments,
            ObjectType canonicalObject,
            out ObjectType preservedProxy)
        {
            preservedProxy = null!;
            if (!sourceProxy.IsUnresolvedMappedProxy ||
                genericSymbol is not TypeAliasSymbol ||
                originalArguments.Count == 0 ||
                substitutedArguments.Count != originalArguments.Count ||
                originalArguments[0] is not TypeParameterType keyParameter ||
                keyParameter.Constraint is not { } keyConstraint ||
                !IsBroadPropertyKeyConstraint(keyConstraint) ||
                !IsAssignableTo(substitutedArguments[0], keyConstraint) ||
                !IsAssignableTo(keyConstraint, substitutedArguments[0]) ||
                canonicalObject.IndexSignatures.Count == 0 ||
                canonicalObject.IndexSignatures.Any(signature =>
                    signature.ValueType is not PrimitiveType { DisplayName: "unknown" or "any" }))
            {
                return false;
            }

            preservedProxy = new ObjectType(
                canonicalObject.Name,
                () => canonicalObject.Properties,
                canonicalObject.TypeArguments,
                indexValueType: canonicalObject.IndexValueType,
                arrayElementType: canonicalObject.ArrayElementType,
                isArrayDerived: canonicalObject.IsArrayDerived,
                aliasDisplayName: canonicalObject.AliasDisplayName,
                indexSignatureResolver: () => canonicalObject.IndexSignatures,
                callSignatureResolver: () => canonicalObject.CallSignatures,
                constructSignatureResolver: () => canonicalObject.ConstructSignatures)
            {
                IsUnresolvedMappedProxy = true,
                UnresolvedMappedKeyConstraint = keyConstraint,
                SourceMappedType = sourceProxy.SourceMappedType,
                IsClassConstructorValue = canonicalObject.IsClassConstructorValue,
                ClassExpressionSymbol = canonicalObject.ClassExpressionSymbol,
                InstantiationKeyIdentity = canonicalObject.InstantiationKeyIdentity,
            };
            return true;
        }

        private FunctionType ApplyFunction(FunctionType function)
        {
            var functionCache = Functions;
            if (functionCache.TryGetValue(function, out var existing))
            {
                return existing;
            }

            var changed = false;
            var originalTypeParameters = function.TypeParameters;
            TypeParameterType[]? typeParameters = null;
            var typeParameterCount = 0;
            for (var i = 0; i < originalTypeParameters.Count; i++)
            {
                var parameter = originalTypeParameters[i];
                var removed = mapping.ContainsKey(parameter.Identity);
                var substitutedParameter = parameter;
                if (!removed &&
                    (parameter.Constraint is not null || parameter.ActualConstraint is not null || parameter.DefaultType is not null))
                {
                    substitutedParameter = ApplyTypeParameter(parameter);
                }

                if (removed || !ReferenceEquals(substitutedParameter, parameter))
                {
                    if (typeParameters is null)
                    {
                        typeParameters = new TypeParameterType[originalTypeParameters.Count];
                        for (var previous = 0; previous < i; previous++)
                        {
                            typeParameters[previous] = originalTypeParameters[previous];
                        }

                        typeParameterCount = i;
                    }

                    changed = true;
                }

                if (removed)
                {
                    continue;
                }

                if (typeParameters is not null)
                {
                    typeParameters[typeParameterCount++] = substitutedParameter;
                }
            }

            IReadOnlyList<TypeParameterType> effectiveTypeParameters = originalTypeParameters;
            if (typeParameters is not null)
            {
                if (typeParameterCount != typeParameters.Length)
                {
                    var trimmed = new TypeParameterType[typeParameterCount];
                    Array.Copy(typeParameters, trimmed, typeParameterCount);
                    typeParameters = trimmed;
                }

                effectiveTypeParameters = typeParameters;
            }

            var parameters = new ParameterType[function.Parameters.Count];
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = function.Parameters[i];
                var parameterType = Apply(parameter.Type);
                parameters[i] = ReferenceEquals(parameterType, parameter.Type)
                    ? parameter
                    : parameter with { Type = parameterType };
                changed |= !ReferenceEquals(parameters[i], parameter);
            }

            var returnType = Apply(function.ReturnType);
            changed |= !ReferenceEquals(returnType, function.ReturnType);
            var contextualThisType = function.ContextualThisType is null
                ? null
                : Apply(function.ContextualThisType);
            changed |= !ReferenceEquals(contextualThisType, function.ContextualThisType);
            TypePredicateInfo? typePredicate = function.TypePredicate;
            if (typePredicate is not null)
            {
                var assertedType = Apply(typePredicate.AssertedType);
                if (!ReferenceEquals(assertedType, typePredicate.AssertedType))
                {
                    typePredicate = typePredicate with { AssertedType = assertedType };
                    changed = true;
                }
            }

            var result = changed
                ? new FunctionType(
                    parameters,
                    returnType,
                    function.Name,
                    typeParameterNames: effectiveTypeParameters.Select(static parameter => parameter.Name).ToArray(),
                    typeParameters: effectiveTypeParameters,
                    typePredicate: typePredicate,
                    aliasDisplayName: function.AliasDisplayName,
                    bivariantParameters: function.BivariantParameters,
                    contextualThisType: contextualThisType)
                : function;
            functionCache[function] = result;
            return result;
        }

        private ConstructorType ApplyConstructor(ConstructorType constructor)
        {
            var constructorCache = Constructors;
            if (constructorCache.TryGetValue(constructor, out var existing))
            {
                return existing;
            }

            var changed = false;
            var parameters = new ParameterType[constructor.Parameters.Count];
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = constructor.Parameters[i];
                var parameterType = Apply(parameter.Type);
                parameters[i] = ReferenceEquals(parameterType, parameter.Type)
                    ? parameter
                    : parameter with { Type = parameterType };
                changed |= !ReferenceEquals(parameters[i], parameter);
            }

            var originalTypeParameters = constructor.TypeParameters;
            TypeParameterType[]? typeParameters = null;
            var typeParameterCount = 0;
            for (var i = 0; i < originalTypeParameters.Count; i++)
            {
                var parameter = originalTypeParameters[i];
                var removed = mapping.ContainsKey(parameter.Identity);
                var substitutedParameter = parameter;
                if (!removed &&
                    (parameter.Constraint is not null || parameter.ActualConstraint is not null || parameter.DefaultType is not null))
                {
                    substitutedParameter = ApplyTypeParameter(parameter);
                }

                if (removed || !ReferenceEquals(substitutedParameter, parameter))
                {
                    if (typeParameters is null)
                    {
                        typeParameters = new TypeParameterType[originalTypeParameters.Count];
                        for (var previous = 0; previous < i; previous++)
                        {
                            typeParameters[previous] = originalTypeParameters[previous];
                        }

                        typeParameterCount = i;
                    }

                    changed = true;
                }

                if (removed)
                {
                    continue;
                }

                if (typeParameters is not null)
                {
                    typeParameters[typeParameterCount++] = substitutedParameter;
                }
            }

            IReadOnlyList<TypeParameterType> effectiveTypeParameters = originalTypeParameters;
            if (typeParameters is not null)
            {
                if (typeParameterCount != typeParameters.Length)
                {
                    var trimmed = new TypeParameterType[typeParameterCount];
                    Array.Copy(typeParameters, trimmed, typeParameterCount);
                    typeParameters = trimmed;
                }

                effectiveTypeParameters = typeParameters;
            }

            var instanceType = Apply(constructor.InstanceType);
            changed |= !ReferenceEquals(instanceType, constructor.InstanceType);
            var result = changed
                ? new ConstructorType(parameters, instanceType, constructor.Name, effectiveTypeParameters, constructor.IsAbstract)
                : constructor;
            constructorCache[constructor] = result;
            return result;
        }
    }

    internal static FunctionType SubstituteFunctionErasingTypeParameters(FunctionType function, IReadOnlyDictionary<object, TsType> mapping) =>
        SubstituteFunction(function, mapping, eraseTypeParameters: true);

    public static bool AreEqual(TsType left, TsType right) => IsAssignableTo(left, right) && IsAssignableTo(right, left);

    /// <summary>
    /// Type identity used by interface inheritance checks. Bidirectional assignability is not
    /// sufficient here because any/unknown and optional members can be assignable in both
    /// directions without being identical. Recursive object and generic-method comparisons are
    /// coinductive and bounded so recursive interface graphs cannot cause runaway work.
    /// </summary>
    internal static bool AreIdentical(TsType left, TsType right)
    {
        var materializedLeft = MaterializeIfDeferred(left);
        var materializedRight = MaterializeIfDeferred(right);
        if (materializedLeft is ObjectType { GenericSymbol: not null } leftObject &&
            materializedRight is ObjectType { GenericSymbol: not null } rightObject &&
            !ReferenceEquals(leftObject.GenericSymbol, rightObject.GenericSymbol) &&
            HasSameGenericFunctionSurface(leftObject, rightObject) &&
            (ContainsConditionalType(leftObject) || ContainsConditionalType(rightObject)))
        {
            // Different generic declarations whose members still contain an unevaluated conditional
            // are not known identical. In particular, HKT<F, A> and Kind<F, A> must not be folded
            // together while selecting overloads for an unconstrained higher-kinded parameter.
            return false;
        }

        var context = new IdentityComparisonContext();
        return AreIdenticalCore(left, right, context, depth: 0);
    }

    private static bool HasSameGenericFunctionSurface(ObjectType left, ObjectType right)
    {
        var leftProperties = left.Properties;
        var rightProperties = right.Properties;
        if (leftProperties.Count == 0 || leftProperties.Count != rightProperties.Count)
        {
            return false;
        }

        var genericFunctionCount = 0;
        foreach (var leftProperty in leftProperties)
        {
            var rightProperty = rightProperties.FirstOrDefault(property => property.Key == leftProperty.Key);
            if (rightProperty is null)
            {
                return false;
            }

            var leftFunction = Materialize(leftProperty.Type) as FunctionType;
            var rightFunction = Materialize(rightProperty.Type) as FunctionType;
            if (leftFunction is not null || rightFunction is not null)
            {
                if (leftFunction is null || rightFunction is null ||
                    leftFunction.Parameters.Count != rightFunction.Parameters.Count ||
                    leftFunction.TypeParameters.Count < 2 || rightFunction.TypeParameters.Count < 2)
                {
                    return false;
                }

                genericFunctionCount++;
            }
        }

        return genericFunctionCount > 0;
    }

    [ThreadStatic]
    private static HashSet<TsType>? t_containsConditionalActive;

    private static bool ContainsConditionalType(TsType rawType)
    {
        var type = MaterializeIfDeferred(rawType);
        var cached = type.ContainsConditionalTypeCache;
        if (cached != 0)
        {
            return cached == 2;
        }

        var pooled = t_containsConditionalActive ??= new HashSet<TsType>(TypeIdentityComparer.Instance);
        var active = pooled.Count == 0
            ? pooled
            : new HashSet<TsType>(TypeIdentityComparer.Instance);
        bool result;
        try
        {
            result = ContainsConditionalTypeCore(type, active, 0);
        }
        finally
        {
            if (ReferenceEquals(active, pooled))
            {
                active.Clear();
            }
        }

        if (type is not DeferredType)
        {
            type.ContainsConditionalTypeCache = result ? (sbyte)2 : (sbyte)1;
        }

        return result;
    }

    private static bool ContainsConditionalTypeCore(
        TsType rawType,
        HashSet<TsType> active,
        int depth)
    {
        if (depth > 16)
        {
            return false;
        }

        var type = MaterializeIfDeferred(rawType);
        var cached = type.ContainsConditionalTypeCache;
        if (cached != 0)
        {
            return cached == 2;
        }

        if (type is ConditionalType or InferenceConditionalType or DistributedConditionalType)
        {
            type.ContainsConditionalTypeCache = 2;
            return true;
        }

        if (type is not (ObjectType or FunctionType or ConstructorType or ArrayType or TupleType or UnionType or IntersectionType))
        {
            return false;
        }

        if (!active.Add(type))
        {
            return false;
        }

        try
        {
            var result = type switch
            {
                ObjectType obj => ContainsConditionalTypeInObject(obj, active, depth),
                FunctionType function => ContainsConditionalTypeCore(function.ReturnType, active, depth + 1) ||
                    ContainsConditionalTypeInParameters(function.Parameters, active, depth) ||
                    (function.ContextualThisType is not null &&
                        ContainsConditionalTypeCore(function.ContextualThisType, active, depth + 1)),
                ConstructorType constructor => ContainsConditionalTypeCore(constructor.InstanceType, active, depth + 1) ||
                    ContainsConditionalTypeInParameters(constructor.Parameters, active, depth),
                ArrayType array => ContainsConditionalTypeCore(array.ElementType, active, depth + 1),
                TupleType tuple => ContainsConditionalTypeInTypes(tuple.ElementTypes, active, depth),
                UnionType union => ContainsConditionalTypeInTypes(union.Types, active, depth),
                IntersectionType intersection => ContainsConditionalTypeInTypes(intersection.Types, active, depth),
                _ => false,
            };
            if (result && type is not DeferredType)
            {
                type.ContainsConditionalTypeCache = 2;
            }

            return result;
        }
        finally
        {
            active.Remove(type);
        }
    }

    private static bool ContainsConditionalTypeInObject(ObjectType obj, HashSet<TsType> active, int depth)
    {
        var properties = obj.Properties;
        for (var i = 0; i < properties.Count; i++)
        {
            if (ContainsConditionalTypeCore(properties[i].Type, active, depth + 1))
            {
                return true;
            }
        }

        var indexSignatures = obj.IndexSignatures;
        for (var i = 0; i < indexSignatures.Count; i++)
        {
            if (ContainsConditionalTypeCore(indexSignatures[i].ValueType, active, depth + 1))
            {
                return true;
            }
        }

        var callSignatures = obj.CallSignatures;
        for (var i = 0; i < callSignatures.Count; i++)
        {
            if (ContainsConditionalTypeCore(callSignatures[i], active, depth + 1))
            {
                return true;
            }
        }

        var constructSignatures = obj.ConstructSignatures;
        for (var i = 0; i < constructSignatures.Count; i++)
        {
            if (ContainsConditionalTypeCore(constructSignatures[i], active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsConditionalTypeInParameters(
        IReadOnlyList<ParameterType> parameters,
        HashSet<TsType> active,
        int depth)
    {
        for (var i = 0; i < parameters.Count; i++)
        {
            if (ContainsConditionalTypeCore(parameters[i].Type, active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsConditionalTypeInTypes(
        IReadOnlyList<TsType> types,
        HashSet<TsType> active,
        int depth)
    {
        for (var i = 0; i < types.Count; i++)
        {
            if (ContainsConditionalTypeCore(types[i], active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class IdentityComparisonContext
    {
        public const int MaxDepth = 64;
        public const int MaxSteps = 4096;

        public HashSet<ComparisonPair> Active { get; } = [];

        public Dictionary<ComparisonPair, bool> Memo { get; } = [];

        public int Steps { get; set; }
    }

    private static bool AreIdenticalCore(
        TsType rawLeft,
        TsType rawRight,
        IdentityComparisonContext context,
        int depth)
    {
        var left = MaterializeIfDeferred(rawLeft);
        var right = MaterializeIfDeferred(rawRight);
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is IntersectionType { Types.Count: 1 } leftSingletonIntersection &&
            !ReferenceEquals(leftSingletonIntersection.Types[0], leftSingletonIntersection))
        {
            return AreIdenticalCore(leftSingletonIntersection.Types[0], right, context, depth);
        }

        if (right is IntersectionType { Types.Count: 1 } rightSingletonIntersection &&
            !ReferenceEquals(rightSingletonIntersection.Types[0], rightSingletonIntersection))
        {
            return AreIdenticalCore(left, rightSingletonIntersection.Types[0], context, depth);
        }

        if (depth > IdentityComparisonContext.MaxDepth || context.Steps >= IdentityComparisonContext.MaxSteps)
        {
            // Relations in the pinned checker also stop conservatively at recursion limits.
            // Treating an over-budget edge as identical avoids manufacturing TS2320.
            return true;
        }

        context.Steps++;

        if (left is ErrorType or InferTypePlaceholder || right is ErrorType or InferTypePlaceholder)
        {
            return true;
        }

        if ((left is DeferredType && left is not TemplateLiteralType) ||
            (right is DeferredType && right is not TemplateLiteralType))
        {
            // Concrete instantiations materialize above. Remaining unevaluated computations
            // are opaque to this bootstrap identity relation; overload disambiguation for
            // different named generic declarations is handled explicitly in AreIdentical.
            return true;
        }

        switch (left)
        {
            case PrimitiveType leftPrimitive:
                return right is PrimitiveType rightPrimitive && leftPrimitive.DisplayName == rightPrimitive.DisplayName;
            case LiteralType leftLiteral:
                return right is LiteralType rightLiteral &&
                    leftLiteral.Value == rightLiteral.Value &&
                    ReferenceEquals(leftLiteral.BaseType, rightLiteral.BaseType) &&
                    LiteralsHaveCompatibleIdentity(leftLiteral, rightLiteral);
            case TemplateLiteralType leftTemplateLiteral:
                if (right is not TemplateLiteralType rightTemplateLiteral ||
                    !TemplateLiteralTypes.TextsEqual(leftTemplateLiteral.Texts, rightTemplateLiteral.Texts) ||
                    leftTemplateLiteral.Types.Count != rightTemplateLiteral.Types.Count)
                {
                    return false;
                }

                for (var i = 0; i < leftTemplateLiteral.Types.Count; i++)
                {
                    if (!AreIdenticalCore(leftTemplateLiteral.Types[i], rightTemplateLiteral.Types[i], context, depth + 1))
                    {
                        return false;
                    }
                }

                return true;
            case TypeResolver.StringMappingType leftStringMapping:
                return right is TypeResolver.StringMappingType rightStringMapping &&
                    leftStringMapping.Kind == rightStringMapping.Kind &&
                    AreIdenticalCore(leftStringMapping.Target, rightStringMapping.Target, context, depth + 1);
            case ArrayType leftArray:
                return right is ArrayType rightArray &&
                    leftArray.IsReadonly == rightArray.IsReadonly &&
                    AreIdenticalCore(leftArray.ElementType, rightArray.ElementType, context, depth + 1);
            case TupleType leftTuple:
                return right is TupleType rightTuple && TuplesIdentical(leftTuple, rightTuple, context, depth + 1);
            case TypeParameterType leftParameter:
                return right is TypeParameterType rightParameter &&
                    ReferenceEquals(leftParameter.Identity, rightParameter.Identity) &&
                    leftParameter.IsNonNullAsserted == rightParameter.IsNonNullAsserted;
            case EnumType leftEnum:
                return right is EnumType rightEnum && EnumsIdentical(leftEnum, rightEnum);
            case OpaqueType leftOpaque:
                return right is OpaqueType rightOpaque && leftOpaque.DisplayName == rightOpaque.DisplayName;
            case UnionType leftUnion:
                return right is UnionType rightUnion && CompareTypeSets(leftUnion.Types, rightUnion.Types, context, depth + 1);
            case IntersectionType leftIntersection:
                return right is IntersectionType rightIntersection && CompareTypeSets(leftIntersection.Types, rightIntersection.Types, context, depth + 1);
            case ObjectType or FunctionType or ConstructorType when right is ObjectType or FunctionType or ConstructorType:
                return CompareStructuralIdentity(left, right, context, depth + 1);
            default:
                return left.GetType() == right.GetType() && left.DisplayName == right.DisplayName;
        }
    }

    private static bool TuplesIdentical(
        TupleType left,
        TupleType right,
        IdentityComparisonContext context,
        int depth)
    {
        if (left.IsReadonly != right.IsReadonly || left.ElementTypes.Count != right.ElementTypes.Count)
        {
            return false;
        }

        var leftOptional = left.OptionalElements;
        var rightOptional = right.OptionalElements;
        if ((leftOptional is null) != (rightOptional is null))
        {
            return false;
        }

        if (leftOptional is not null && rightOptional is not null)
        {
            if (leftOptional.Count != rightOptional.Count)
            {
                return false;
            }

            for (var i = 0; i < leftOptional.Count; i++)
            {
                if (leftOptional[i] != rightOptional[i])
                {
                    return false;
                }
            }
        }

        if (!BooleanFlagsEquivalent(left.RestElements, right.RestElements))
        {
            return false;
        }

        for (var i = 0; i < left.ElementTypes.Count; i++)
        {
            if (!AreIdenticalCore(left.ElementTypes[i], right.ElementTypes[i], context, depth + 1))
            {
                return false;
            }
        }

        return true;
    }

    private static bool EnumsIdentical(EnumType left, EnumType right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.Name != right.Name ||
            !string.Equals(left.MemberName, right.MemberName, StringComparison.Ordinal) ||
            left.IsNumeric != right.IsNumeric ||
            left.HasUnknownValues != right.HasUnknownValues ||
            left.KnownNumericValues.Count != right.KnownNumericValues.Count)
        {
            return false;
        }

        for (var i = 0; i < left.KnownNumericValues.Count; i++)
        {
            if (Math.Abs(left.KnownNumericValues[i] - right.KnownNumericValues[i]) >= double.Epsilon)
            {
                return false;
            }
        }

        return true;
    }

    private static bool CompareTypeSets(
        IReadOnlyList<TsType> left,
        IReadOnlyList<TsType> right,
        IdentityComparisonContext context,
        int depth)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        var matched = new bool[right.Count];
        for (var i = 0; i < left.Count; i++)
        {
            var found = false;
            for (var j = 0; j < right.Count; j++)
            {
                if (!matched[j] && AreIdenticalCore(left[i], right[j], context, depth + 1))
                {
                    matched[j] = true;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool CompareStructuralIdentity(
        TsType left,
        TsType right,
        IdentityComparisonContext context,
        int depth)
    {
        var pair = new ComparisonPair(GetIdentityComparisonKey(left), GetIdentityComparisonKey(right));
        if (context.Memo.TryGetValue(pair, out var cached))
        {
            return cached;
        }

        if (!context.Active.Add(pair))
        {
            return true;
        }

        try
        {
            var result = CompareStructuralIdentityCore(left, right, context, depth);
            context.Memo[pair] = result;
            return result;
        }
        finally
        {
            context.Active.Remove(pair);
        }
    }

    private static bool CompareStructuralIdentityCore(
        TsType left,
        TsType right,
        IdentityComparisonContext context,
        int depth)
    {
        var leftObject = left as ObjectType;
        var rightObject = right as ObjectType;
        // Provenance: pinned typescript-go internal/checker/relater.go
        // structuredTypeRelatedToWorker only takes the type-reference argument fast path when
        // both references target the same generic declaration. Distinct declarations that
        // happen to share a leaf name still fall through to structural member identity.
        if (leftObject?.Name is not null && rightObject?.Name is not null &&
            leftObject.GenericSymbol is not null &&
            ReferenceEquals(leftObject.GenericSymbol, rightObject.GenericSymbol) &&
            leftObject.TypeArguments is { Count: > 0 } leftArguments &&
            rightObject.TypeArguments is { Count: > 0 } rightArguments &&
            leftArguments.Count == rightArguments.Count &&
            BaseGenericName(leftObject.Name) == BaseGenericName(rightObject.Name))
        {
            // Same generic target: compare its arguments before expanding members. Besides
            // matching the checker's type-reference fast path, this prevents nested recursive
            // library interfaces (Promise/PromiseLike, Array-like helpers) from expanding into
            // large structural graphs merely to prove identical instantiations identical.
            var argumentsIdentical = true;
            foreach (var pair in leftArguments)
            {
                if (!rightArguments.TryGetValue(pair.Key, out var rightArgument) ||
                    !AreIdenticalCore(pair.Value, rightArgument, context, depth + 1))
                {
                    argumentsIdentical = false;
                    break;
                }
            }

            if (argumentsIdentical)
            {
                return true;
            }
        }

        var leftProperties = leftObject?.Properties ?? Array.Empty<TsProperty>();
        var rightProperties = rightObject?.Properties ?? Array.Empty<TsProperty>();
        var leftCalls = GetIdentityCallSignatures(left);
        var rightCalls = GetIdentityCallSignatures(right);
        var leftConstructs = GetIdentityConstructSignatures(left);
        var rightConstructs = GetIdentityConstructSignatures(right);
        var leftIndexes = leftObject?.IndexSignatures ?? Array.Empty<IndexSignatureType>();
        var rightIndexes = rightObject?.IndexSignatures ?? Array.Empty<IndexSignatureType>();

        if (IsProvisional(leftProperties) || IsProvisional(rightProperties) ||
            IsProvisional(leftCalls) || IsProvisional(rightCalls) ||
            IsProvisional(leftConstructs) || IsProvisional(rightConstructs) ||
            IsProvisional(leftIndexes) || IsProvisional(rightIndexes))
        {
            return true;
        }

        if (leftObject is not null && rightObject is not null)
        {
            if (leftObject.IsArrayDerived != rightObject.IsArrayDerived ||
                (leftObject.ArrayElementType is null) != (rightObject.ArrayElementType is null))
            {
                return false;
            }

            if (leftObject.ArrayElementType is { } leftElement && rightObject.ArrayElementType is { } rightElement &&
                !AreIdenticalCore(leftElement, rightElement, context, depth + 1))
            {
                return false;
            }
        }

        if (leftProperties.Count != rightProperties.Count)
        {
            return false;
        }

        var rightPropertiesByKey = new Dictionary<TsPropertyKey, TsProperty>(rightProperties.Count);
        foreach (var property in rightProperties)
        {
            if (!rightPropertiesByKey.TryAdd(property.Key, property))
            {
                return false;
            }
        }

        foreach (var leftProperty in leftProperties)
        {
            if (!rightPropertiesByKey.TryGetValue(leftProperty.Key, out var rightProperty) ||
                leftProperty.IsOptional != rightProperty.IsOptional ||
                leftProperty.IsReadonly != rightProperty.IsReadonly ||
                !AreIdenticalCore(leftProperty.Type, rightProperty.Type, context, depth + 1))
            {
                return false;
            }
        }

        if (leftCalls.Count != rightCalls.Count)
        {
            return false;
        }

        for (var i = 0; i < leftCalls.Count; i++)
        {
            if (!FunctionsIdentical(leftCalls[i], rightCalls[i], context, depth + 1))
            {
                return false;
            }
        }

        if (leftConstructs.Count != rightConstructs.Count)
        {
            return false;
        }

        for (var i = 0; i < leftConstructs.Count; i++)
        {
            if (!ConstructorsIdentical(leftConstructs[i], rightConstructs[i], context, depth + 1))
            {
                return false;
            }
        }

        if (leftIndexes.Count != rightIndexes.Count)
        {
            return false;
        }

        var matchedIndexes = new bool[rightIndexes.Count];
        foreach (var leftIndex in leftIndexes)
        {
            var found = false;
            for (var i = 0; i < rightIndexes.Count; i++)
            {
                if (!matchedIndexes[i] &&
                    AreIdenticalCore(leftIndex.KeyType, rightIndexes[i].KeyType, context, depth + 1) &&
                    AreIdenticalCore(leftIndex.ValueType, rightIndexes[i].ValueType, context, depth + 1))
                {
                    matchedIndexes[i] = true;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool FunctionsIdentical(
        FunctionType left,
        FunctionType right,
        IdentityComparisonContext context,
        int depth)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.TypeParameters.Count != right.TypeParameters.Count || left.Parameters.Count != right.Parameters.Count)
        {
            return false;
        }

        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < left.TypeParameters.Count; i++)
        {
            mapping[left.TypeParameters[i].Identity] = right.TypeParameters[i];
        }

        var substituter = mapping.Count == 0 ? null : new TypeSubstituter(mapping);
        TsType MapLeft(TsType type) => substituter is null ? type : substituter.Apply(type);

        for (var i = 0; i < left.TypeParameters.Count; i++)
        {
            var leftConstraint = MapLeft(left.TypeParameters[i].ActualConstraint ?? PrimitiveType.Unknown);
            var rightConstraint = right.TypeParameters[i].ActualConstraint ?? PrimitiveType.Unknown;
            if (!AreIdenticalCore(leftConstraint, rightConstraint, context, depth + 1))
            {
                return false;
            }
        }

        for (var i = 0; i < left.Parameters.Count; i++)
        {
            var leftParameter = left.Parameters[i];
            var rightParameter = right.Parameters[i];
            if (leftParameter.IsOptional != rightParameter.IsOptional ||
                leftParameter.IsRest != rightParameter.IsRest ||
                !AreIdenticalCore(MapLeft(leftParameter.Type), rightParameter.Type, context, depth + 1))
            {
                return false;
            }
        }

        var leftPredicate = left.TypePredicate;
        var rightPredicate = right.TypePredicate;
        if (leftPredicate is null || rightPredicate is null)
        {
            return leftPredicate is null && rightPredicate is null &&
                AreIdenticalCore(MapLeft(left.ReturnType), right.ReturnType, context, depth + 1);
        }

        if (FindPredicateParameterIndex(left) != FindPredicateParameterIndex(right))
        {
            return false;
        }

        if (FindPredicateParameterIndex(left) < 0 && leftPredicate.ParameterName != rightPredicate.ParameterName)
        {
            return false;
        }

        return AreIdenticalCore(MapLeft(leftPredicate.AssertedType), rightPredicate.AssertedType, context, depth + 1);
    }

    private static bool ConstructorsIdentical(
        ConstructorType left,
        ConstructorType right,
        IdentityComparisonContext context,
        int depth)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.TypeParameters.Count != right.TypeParameters.Count || left.Parameters.Count != right.Parameters.Count)
        {
            return false;
        }

        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < left.TypeParameters.Count; i++)
        {
            mapping[left.TypeParameters[i].Identity] = right.TypeParameters[i];
        }

        var substituter = mapping.Count == 0 ? null : new TypeSubstituter(mapping);
        TsType MapLeft(TsType type) => substituter is null ? type : substituter.Apply(type);

        for (var i = 0; i < left.TypeParameters.Count; i++)
        {
            var leftConstraint = MapLeft(left.TypeParameters[i].ActualConstraint ?? PrimitiveType.Unknown);
            var rightConstraint = right.TypeParameters[i].ActualConstraint ?? PrimitiveType.Unknown;
            if (!AreIdenticalCore(leftConstraint, rightConstraint, context, depth + 1))
            {
                return false;
            }
        }

        for (var i = 0; i < left.Parameters.Count; i++)
        {
            var leftParameter = left.Parameters[i];
            var rightParameter = right.Parameters[i];
            if (leftParameter.IsOptional != rightParameter.IsOptional ||
                leftParameter.IsRest != rightParameter.IsRest ||
                !AreIdenticalCore(MapLeft(leftParameter.Type), rightParameter.Type, context, depth + 1))
            {
                return false;
            }
        }

        return AreIdenticalCore(MapLeft(left.InstanceType), right.InstanceType, context, depth + 1);
    }

    private static int FindPredicateParameterIndex(FunctionType function)
    {
        if (function.TypePredicate is null)
        {
            return -1;
        }

        for (var i = 0; i < function.Parameters.Count; i++)
        {
            if (function.Parameters[i].Name == function.TypePredicate.ParameterName)
            {
                return i;
            }
        }

        return -1;
    }

    private static IReadOnlyList<FunctionType> GetIdentityCallSignatures(TsType type) => type switch
    {
        FunctionType function => [function],
        ObjectType obj => obj.CallSignatures,
        _ => Array.Empty<FunctionType>(),
    };

    private static IReadOnlyList<ConstructorType> GetIdentityConstructSignatures(TsType type) => type switch
    {
        ConstructorType constructor => [constructor],
        ObjectType obj => obj.ConstructSignatures,
        _ => Array.Empty<ConstructorType>(),
    };

    private static bool IsProvisional<T>(IReadOnlyList<T> types) =>
        ReferenceEquals(types, ProvisionalTypeList<T>.Instance);

    private static object GetIdentityComparisonKey(TsType type) => type switch
    {
        TypeParameterType parameter => parameter.Identity,
        InferTypePlaceholder infer => infer.Identity,
        _ => type,
    };

    internal static bool InstantiationIdentitiesEqual(TypeInstantiationIdentity left, TypeInstantiationIdentity right)
    {
        if (!ReferenceEquals(left.Symbol, right.Symbol))
        {
            return false;
        }

        var parameterCount = left.Parameters.Count;
        for (var i = 0; i < parameterCount; i++)
        {
            var hasLeft = left.TryGetEffectiveArgument(i, out var leftArgument);
            var hasRight = right.TryGetEffectiveArgument(i, out var rightArgument);
            if (hasLeft != hasRight)
            {
                return false;
            }

            if (hasLeft && !TypeArgumentKeyEquals(leftArgument, rightArgument, 0))
            {
                return false;
            }
        }

        return left.Arguments.Count == right.Arguments.Count || parameterCount >= Math.Max(left.Arguments.Count, right.Arguments.Count);
    }

    private static bool TypeArgumentKeyEquals(TsType left, TsType right, int depth)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (depth > 16)
        {
            return false;
        }

        if (left.InstantiationIdentity is not null || right.InstantiationIdentity is not null)
        {
            return left.InstantiationIdentity is not null &&
                right.InstantiationIdentity is not null &&
                InstantiationIdentitiesEqualCore(left.InstantiationIdentity, right.InstantiationIdentity, depth + 1);
        }

        return (left, right) switch
        {
            (TypeParameterType leftParameter, TypeParameterType rightParameter) =>
                ReferenceEquals(leftParameter.Identity, rightParameter.Identity) &&
                leftParameter.IsNonNullAsserted == rightParameter.IsNonNullAsserted,
            (InferTypePlaceholder leftInfer, InferTypePlaceholder rightInfer) =>
                ReferenceEquals(leftInfer.Identity, rightInfer.Identity),
            (PrimitiveType leftPrimitive, PrimitiveType rightPrimitive) =>
                leftPrimitive.DisplayName == rightPrimitive.DisplayName,
            (LiteralType leftLiteral, LiteralType rightLiteral) =>
                leftLiteral.BaseType.DisplayName == rightLiteral.BaseType.DisplayName &&
                leftLiteral.Value == rightLiteral.Value &&
                LiteralsHaveCompatibleIdentity(leftLiteral, rightLiteral),
            (ArrayType leftArray, ArrayType rightArray) =>
                leftArray.IsReadonly == rightArray.IsReadonly &&
                TypeArgumentKeyEquals(leftArray.ElementType, rightArray.ElementType, depth + 1),
            (TupleType leftTuple, TupleType rightTuple) =>
                leftTuple.IsReadonly == rightTuple.IsReadonly &&
                leftTuple.ElementTypes.Count == rightTuple.ElementTypes.Count &&
                BooleanFlagsEquivalent(leftTuple.OptionalElements, rightTuple.OptionalElements) &&
                BooleanFlagsEquivalent(leftTuple.RestElements, rightTuple.RestElements) &&
                leftTuple.ElementTypes.Zip(rightTuple.ElementTypes).All(pair =>
                    TypeArgumentKeyEquals(pair.First, pair.Second, depth + 1)),
            (UnionType leftUnion, UnionType rightUnion) =>
                leftUnion.Types.Count == rightUnion.Types.Count &&
                leftUnion.Types.Zip(rightUnion.Types).All(pair =>
                    TypeArgumentKeyEquals(pair.First, pair.Second, depth + 1)),
            (IntersectionType leftIntersection, IntersectionType rightIntersection) =>
                leftIntersection.Types.Count == rightIntersection.Types.Count &&
                leftIntersection.Types.Zip(rightIntersection.Types).All(pair =>
                    TypeArgumentKeyEquals(pair.First, pair.Second, depth + 1)),
            (ObjectType leftObject, ObjectType rightObject) =>
                AnonymousObjectKeysEqual(leftObject, rightObject, depth + 1),
            _ => false,
        };
    }

    private static bool AnonymousObjectKeysEqual(ObjectType left, ObjectType right, int depth)
    {
        if (left.Name is not null || right.Name is not null)
        {
            return false;
        }

        if (left.TypeArguments is not null || right.TypeArguments is not null)
        {
            if (left.TypeArguments is null || right.TypeArguments is null ||
                left.TypeArguments.Count != right.TypeArguments.Count)
            {
                return false;
            }

            foreach (var pair in left.TypeArguments)
            {
                if (!right.TypeArguments.TryGetValue(pair.Key, out var rightArgument) ||
                    !TypeArgumentKeyEquals(pair.Value, rightArgument, depth + 1))
                {
                    return false;
                }
            }
        }

        if (left.Properties.Count != right.Properties.Count ||
            left.IndexSignatures.Count != right.IndexSignatures.Count ||
            left.CallSignatures.Count != 0 || right.CallSignatures.Count != 0 ||
            left.ConstructSignatures.Count != 0 || right.ConstructSignatures.Count != 0)
        {
            return false;
        }

        for (var i = 0; i < left.Properties.Count; i++)
        {
            var leftProperty = left.Properties[i];
            var rightProperty = right.Properties[i];
            if (leftProperty.Name != rightProperty.Name ||
                leftProperty.IsOptional != rightProperty.IsOptional ||
                leftProperty.IsReadonly != rightProperty.IsReadonly ||
                !TypeArgumentKeyEquals(leftProperty.Type, rightProperty.Type, depth + 1))
            {
                return false;
            }
        }

        for (var i = 0; i < left.IndexSignatures.Count; i++)
        {
            var leftSignature = left.IndexSignatures[i];
            var rightSignature = right.IndexSignatures[i];
            if (!TypeArgumentKeyEquals(leftSignature.KeyType, rightSignature.KeyType, depth + 1) ||
                !TypeArgumentKeyEquals(leftSignature.ValueType, rightSignature.ValueType, depth + 1))
            {
                return false;
            }
        }

        return (left.IndexValueType is null) == (right.IndexValueType is null) &&
            (left.IndexValueType is null || TypeArgumentKeyEquals(left.IndexValueType, right.IndexValueType!, depth + 1));
    }

    private static bool InstantiationIdentitiesEqualCore(
        TypeInstantiationIdentity left,
        TypeInstantiationIdentity right,
        int depth)
    {
        if (!ReferenceEquals(left.Symbol, right.Symbol))
        {
            return false;
        }

        var parameterCount = left.Parameters.Count;
        for (var i = 0; i < parameterCount; i++)
        {
            var hasLeft = left.TryGetEffectiveArgument(i, out var leftArgument);
            var hasRight = right.TryGetEffectiveArgument(i, out var rightArgument);
            if (hasLeft != hasRight)
            {
                return false;
            }

            if (hasLeft && !TypeArgumentKeyEquals(leftArgument, rightArgument, depth + 1))
            {
                return false;
            }
        }

        return left.Arguments.Count == right.Arguments.Count || parameterCount >= Math.Max(left.Arguments.Count, right.Arguments.Count);
    }

    public static bool AreComparable(TsType left, TsType right)
    {
        if (IsFreshEmptyObjectLiteral(left) && CannotOverlapFreshEmptyObject(right) ||
            IsFreshEmptyObjectLiteral(right) && CannotOverlapFreshEmptyObject(left))
        {
            return false;
        }

        var active = new HashSet<(TsType Source, TsType Target)>();
        return AreComparableDirectional(left, right, active, 0) ||
            AreComparableDirectional(right, left, active, 0);
    }

    private static bool IsFreshEmptyObjectLiteral(TsType rawType) =>
        Materialize(rawType) is ObjectType
        {
            IsFreshLiteral: true,
            OriginatesFromObjectLiteral: true,
            Properties.Count: 0,
            CallSignatures.Count: 0,
            ConstructSignatures.Count: 0,
            IndexSignatures.Count: 0,
        };

    private static bool CannotOverlapFreshEmptyObject(TsType rawType)
    {
        var type = Materialize(rawType);
        return type switch
        {
            ArrayType or TupleType => true,
            ObjectType obj => obj.Properties.Any(static property => !property.IsOptional),
            _ => false,
        };
    }

    private static bool AreComparableDirectional(
        TsType rawSource,
        TsType rawTarget,
        HashSet<(TsType Source, TsType Target)> active,
        int depth,
        bool eraseSignatureTypeParameters = true)
    {
        if (depth > 48)
        {
            return true;
        }

        var source = MaterializeIfDeferred(rawSource);
        var target = MaterializeIfDeferred(rawTarget);
        if (ReferenceEquals(source, target) ||
            source.IsAny || target.IsAny ||
            source is PrimitiveType { DisplayName: "unknown" or "never" } ||
            target is PrimitiveType { DisplayName: "unknown" or "never" })
        {
            return true;
        }

        if (source is PrimitiveType { DisplayName: "null" or "undefined" } || target is PrimitiveType { DisplayName: "null" or "undefined" })
        {
            return true;
        }

        if (source is TypeParameterType sourceParameter && target is TypeParameterType targetParameter)
        {
            if (ReferenceEquals(sourceParameter.Identity, targetParameter.Identity))
            {
                return true;
            }

            if (sourceParameter.ActualConstraint is not null &&
                AreComparableDirectional(sourceParameter.ActualConstraint, target, active, depth + 1))
            {
                return true;
            }

            return targetParameter.ActualConstraint is not null &&
                AreComparableDirectional(source, targetParameter.ActualConstraint, active, depth + 1);
        }

        if (source is TypeParameterType constrainedSourceParameter)
        {
            // Provenance: pinned typescript-go internal/checker/relater.go
            // isRelatedToEx source TypeVariable case. Under the comparable relation an
            // unconstrained source type parameter is related through `unknown`, just
            // like one constrained explicitly to `unknown`.
            var sourceConstraint = constrainedSourceParameter.ActualConstraint ?? PrimitiveType.Unknown;
            return AreComparableDirectional(sourceConstraint, target, active, depth + 1);
        }

        if (target is TypeParameterType constrainedTargetParameter)
        {
            return constrainedTargetParameter.ActualConstraint is null ||
                AreComparableDirectional(source, constrainedTargetParameter.ActualConstraint, active, depth + 1);
        }

        // Provenance: pinned typescript-go internal/checker/checker.go getApparentType
        // (21843-21871) maps an unresolved index type to string | number | symbol in the
        // comparable relation. Reflect that base constraint here so generic `keyof T`
        // assertions remain comparable to string/string[] without widening assignability.
        if (source is KeyOfType sourceKeyOf &&
            GetBaseConstraintOfKeyOf(sourceKeyOf, 0) is { } sourceKeyConstraint &&
            !ReferenceEquals(sourceKeyConstraint, sourceKeyOf))
        {
            return AreComparableDirectional(sourceKeyConstraint, target, active, depth + 1);
        }

        if (target is KeyOfType targetKeyOf &&
            GetBaseConstraintOfKeyOf(targetKeyOf, 0) is { } targetKeyConstraint &&
            !ReferenceEquals(targetKeyConstraint, targetKeyOf))
        {
            return AreComparableDirectional(source, targetKeyConstraint, active, depth + 1);
        }

        if (source is UnionType sourceUnion)
        {
            return sourceUnion.Types.Any(item => AreComparableDirectional(item, target, active, depth + 1));
        }

        if (target is UnionType targetUnion)
        {
            return targetUnion.Types.Any(item => AreComparableDirectional(source, item, active, depth + 1));
        }

        if (source is IntersectionType sourceIntersection)
        {
            foreach (var member in sourceIntersection.Types)
            {
                if (AreComparableDirectional(member, target, active, depth + 1))
                {
                    return true;
                }
            }
        }

        if (target is IntersectionType targetIntersection)
        {
            return targetIntersection.Types.All(member =>
                AreComparableDirectional(source, member, active, depth + 1));
        }

        if (source is EnumType sourceEnum && target is LiteralType targetLiteral && targetLiteral.BaseType == PrimitiveType.Number)
        {
            return IsNumericEnumMemberValue(sourceEnum, targetLiteral) ||
                TryGetNumber(targetLiteral, out var value) && sourceEnum.ContainsNumber(value);
        }

        if (target is EnumType targetEnum && source is LiteralType sourceLiteral && sourceLiteral.BaseType == PrimitiveType.Number)
        {
            return IsNumericEnumMemberValue(targetEnum, sourceLiteral) ||
                TryGetNumber(sourceLiteral, out var value) && targetEnum.ContainsNumber(value);
        }

        if (source is EnumType && target is PrimitiveType { DisplayName: "number" } ||
            target is EnumType && source is PrimitiveType { DisplayName: "number" })
        {
            return true;
        }

        if (source is PrimitiveType && target is PrimitiveType)
        {
            return source.DisplayName == target.DisplayName;
        }

        if (IsAssignableTo(source, target))
        {
            return true;
        }

        if (source is LiteralType sourceLiteralType && target is LiteralType targetLiteralType)
        {
            return sourceLiteralType.Value == targetLiteralType.Value &&
                sourceLiteralType.BaseType == targetLiteralType.BaseType &&
                LiteralsHaveCompatibleIdentity(sourceLiteralType, targetLiteralType);
        }

        if (source is ArrayType sourceArray && target is ArrayType targetArray)
        {
            return AreComparableDirectional(sourceArray.ElementType, targetArray.ElementType, active, depth + 1);
        }

        if (source is TupleType sourceTuple && target is TupleType targetTuple)
        {
            if (sourceTuple.ElementTypes.Count != targetTuple.ElementTypes.Count)
            {
                return false;
            }

            for (var i = 0; i < sourceTuple.ElementTypes.Count; i++)
            {
                if (!AreComparableDirectional(sourceTuple.ElementTypes[i], targetTuple.ElementTypes[i], active, depth + 1))
                {
                    return false;
                }
            }

            return true;
        }

        var comparison = (source, target);
        if (!active.Add(comparison))
        {
            return true;
        }

        try
        {
            if (source is FunctionType sourceFunction && target is FunctionType targetFunction)
            {
                return AreFunctionsComparable(
                    sourceFunction,
                    targetFunction,
                    active,
                    depth + 1,
                    eraseSignatureTypeParameters);
            }

            if (source is ConstructorType sourceConstructor && target is ConstructorType targetConstructor)
            {
                return AreFunctionsComparable(
                    new FunctionType(sourceConstructor.Parameters, sourceConstructor.InstanceType),
                    new FunctionType(targetConstructor.Parameters, targetConstructor.InstanceType),
                    active,
                    depth + 1,
                    eraseSignatureTypeParameters);
            }

            if ((source is ArrayType or TupleType) && target is ObjectType targetArrayObject)
            {
                return AreArrayOrTupleComparableToObject(source, targetArrayObject, active, depth);
            }

            if (source is ObjectType sourceObject && target is ObjectType targetObject)
            {
                foreach (var targetProperty in targetObject.Properties)
                {
                    var sourceProperty = sourceObject.GetProperty(targetProperty.Key);
                    if (sourceProperty is null)
                    {
                        if (!targetProperty.IsOptional)
                        {
                            return false;
                        }

                        continue;
                    }

                    if (!AreComparableDirectional(sourceProperty.Type, targetProperty.Type, active, depth + 1))
                    {
                        return false;
                    }
                }

                foreach (var targetSignature in targetObject.CallSignatures)
                {
                    if (!sourceObject.CallSignatures.Any(sourceSignature =>
                            AreFunctionsComparable(sourceSignature, targetSignature, active, depth + 1)))
                    {
                        return false;
                    }
                }

                foreach (var targetSignature in targetObject.ConstructSignatures)
                {
                    if (!sourceObject.ConstructSignatures.Any(sourceSignature =>
                            AreFunctionsComparable(
                                new FunctionType(sourceSignature.Parameters, sourceSignature.InstanceType),
                                new FunctionType(targetSignature.Parameters, targetSignature.InstanceType),
                                active,
                                depth + 1)))
                    {
                        return false;
                    }
                }

                foreach (var targetSignature in targetObject.IndexSignatures)
                {
                    var sourceSignature = sourceObject.IndexSignatures.FirstOrDefault(signature =>
                        signature.KeyType.DisplayName == targetSignature.KeyType.DisplayName);
                    var sourceValueType = sourceSignature?.ValueType ??
                        sourceObject.GetIndexValueType(targetSignature.KeyType);
                    if (sourceValueType is not null &&
                        !AreComparableDirectional(sourceValueType, targetSignature.ValueType, active, depth + 1))
                    {
                        return false;
                    }
                }

                return true;
            }

            if (source is FunctionType sourceCallable && target is ObjectType targetCallable &&
                targetCallable.CallSignatures.Count > 0)
            {
                return targetCallable.CallSignatures.All(targetSignature =>
                    AreFunctionsComparable(sourceCallable, targetSignature, active, depth + 1));
            }

            if (source is ObjectType sourceCallableObject && sourceCallableObject.CallSignatures.Count > 0 &&
                target is FunctionType targetCallableFunction)
            {
                return sourceCallableObject.CallSignatures.Any(sourceSignature =>
                    AreFunctionsComparable(sourceSignature, targetCallableFunction, active, depth + 1));
            }

            if (source is ConstructorType sourceConstructable && target is ObjectType targetConstructable &&
                targetConstructable.ConstructSignatures.Count > 0)
            {
                var sourceConstructableFunction = new FunctionType(sourceConstructable.Parameters, sourceConstructable.InstanceType);
                return targetConstructable.ConstructSignatures.All(targetSignature =>
                    AreFunctionsComparable(
                        sourceConstructableFunction,
                        new FunctionType(targetSignature.Parameters, targetSignature.InstanceType),
                        active,
                        depth + 1));
            }

            if (source is ObjectType sourceConstructableObject && sourceConstructableObject.ConstructSignatures.Count > 0 &&
                target is ConstructorType targetConstructableSignature)
            {
                var targetConstructableFunction = new FunctionType(targetConstructableSignature.Parameters, targetConstructableSignature.InstanceType);
                return sourceConstructableObject.ConstructSignatures.Any(sourceSignature =>
                    AreFunctionsComparable(
                        new FunctionType(sourceSignature.Parameters, sourceSignature.InstanceType),
                        targetConstructableFunction,
                        active,
                        depth + 1));
            }

            return false;
        }
        finally
        {
            active.Remove(comparison);
        }
    }

    private static bool AreArrayOrTupleComparableToObject(
        TsType source,
        ObjectType target,
        HashSet<(TsType Source, TsType Target)> active,
        int depth)
    {
        // Provenance: pinned typescript-go internal/checker/relater.go
        // propertiesRelatedTo/indexSignaturesRelatedTo. Array and tuple shorthand types
        // carry the same apparent object surface as their Array<T>/ReadonlyArray<T>
        // library representations, so comparable relation must expose those members.
        if (target.CallSignatures.Count > 0 || target.ConstructSignatures.Count > 0)
        {
            return false;
        }

        foreach (var targetSignature in target.IndexSignatures)
        {
            if (targetSignature.KeyType.DisplayName != "number")
            {
                return false;
            }

            if (source is ArrayType sourceArray)
            {
                if (!AreComparableDirectional(sourceArray.ElementType, targetSignature.ValueType, active, depth + 1))
                {
                    return false;
                }
            }
            else if (source is TupleType sourceTuple &&
                !AreTupleElementsComparableTo(sourceTuple, targetSignature.ValueType, active, depth + 1))
            {
                return false;
            }
        }

        IReadOnlyList<TsProperty>? arrayProperties = null;
        foreach (var targetProperty in target.Properties)
        {
            TsType? sourcePropertyType = null;
            if (source is TupleType tuple &&
                TryGetTupleElementType(tuple, targetProperty.Name, out var tupleElementType))
            {
                sourcePropertyType = tupleElementType;
            }
            else if (IsArrayComparableMemberName(targetProperty.Name))
            {
                arrayProperties ??= ObjectType.CreateArrayComparableProperties(
                    GetArrayOrTupleElementType(source),
                    source is ArrayType { IsReadonly: true } or TupleType { IsReadonly: true });
                sourcePropertyType = arrayProperties
                    .FirstOrDefault(property => property.Key == targetProperty.Key)?.Type;
            }

            if (sourcePropertyType is null)
            {
                if (!targetProperty.IsOptional)
                {
                    return false;
                }

                continue;
            }

            if (!AreComparableDirectional(sourcePropertyType, targetProperty.Type, active, depth + 1))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsArrayComparableMemberName(string name) => name is
        "length" or "push" or "pop" or "shift" or "unshift" or "slice" or "concat" or
        "reverse" or "sort" or "splice" or "every" or "some" or "forEach" or "filter" or
        "map" or "flatMap" or "find" or "findIndex" or "indexOf" or "includes" or "join" or
        "at" or "reduce" or "reduceRight";

    private static bool AreTupleElementsComparableTo(
        TupleType tuple,
        TsType target,
        HashSet<(TsType Source, TsType Target)> active,
        int depth)
    {
        for (var i = 0; i < tuple.ElementTypes.Count; i++)
        {
            var elementType = tuple.IsRestElement(i)
                ? ProjectTupleRestCarrierElementType(tuple.ElementTypes[i])
                : tuple.ElementTypes[i];
            if (!AreComparableDirectional(elementType, target, active, depth + 1))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryGetTupleElementType(TupleType tuple, string name, out TsType elementType)
    {
        if (!TryGetNumericPropertyIndex(name, out var index))
        {
            elementType = null!;
            return false;
        }

        if (index < tuple.ElementTypes.Count)
        {
            var element = tuple.ElementTypes[index];
            elementType = tuple.IsRestElement(index)
                ? ProjectTupleRestCarrierElementType(element)
                : element;
            return true;
        }

        for (var i = tuple.ElementTypes.Count - 1; i >= 0; i--)
        {
            if (tuple.IsRestElement(i))
            {
                elementType = ProjectTupleRestCarrierElementType(tuple.ElementTypes[i]);
                return true;
            }
        }

        elementType = null!;
        return false;
    }

    private static TsType GetArrayOrTupleElementType(TsType source)
    {
        if (source is ArrayType array)
        {
            return array.ElementType;
        }

        var tuple = (TupleType)source;
        if (tuple.ElementTypes.Count == 0)
        {
            return PrimitiveType.Never;
        }

        var elementTypes = new List<TsType>(tuple.ElementTypes.Count);
        for (var i = 0; i < tuple.ElementTypes.Count; i++)
        {
            var element = tuple.ElementTypes[i];
            elementTypes.Add(tuple.IsRestElement(i)
                ? ProjectTupleRestCarrierElementType(element)
                : element);
        }

        return elementTypes.Count == 1 ? elementTypes[0] : new UnionType(elementTypes);
    }

    // Provenance: pinned typescript-go internal/checker/relater.go propertiesRelatedTo
    // resolves intersection members through getPropertyOfType. Array and tuple constituents
    // therefore contribute their apparent members when an object constituent supplies the
    // remaining target properties.
    private static bool TryGetArrayOrTuplePropertyTypeForRelation(
        TsType source,
        TsProperty targetProperty,
        out TsType propertyType,
        out bool isOptional)
    {
        isOptional = false;
        switch (source)
        {
            case ArrayType array:
                if (targetProperty.Name == "length")
                {
                    propertyType = PrimitiveType.Number;
                    return true;
                }

                if (TryGetResolvedArrayLikeProperty(
                        array,
                        array.ElementType,
                        array.IsReadonly,
                        targetProperty.Name,
                        out propertyType))
                {
                    return true;
                }

                if (IsArrayComparableMemberName(targetProperty.Name))
                {
                    return TryGetCreatedArrayProperty(
                        array.ElementType,
                        array.IsReadonly,
                        targetProperty,
                        out propertyType,
                        out isOptional);
                }

                break;
            case TupleType tuple:
                if (targetProperty.Name == "length")
                {
                    propertyType = Checker.GetTupleLengthType(tuple);
                    return true;
                }

                if (TryGetTupleElementType(tuple, targetProperty.Name, out propertyType))
                {
                    if (TryGetNumericPropertyIndex(targetProperty.Name, out var elementIndex) &&
                        elementIndex < tuple.ElementTypes.Count)
                    {
                        isOptional = tuple.IsOptionalElement(elementIndex);
                    }

                    return true;
                }

                var tupleElementType = GetArrayOrTupleElementType(tuple);
                if (TryGetResolvedArrayLikeProperty(
                        tuple,
                        tupleElementType,
                        tuple.IsReadonly,
                        targetProperty.Name,
                        out propertyType))
                {
                    return true;
                }

                if (IsArrayComparableMemberName(targetProperty.Name))
                {
                    return TryGetCreatedArrayProperty(
                        tupleElementType,
                        tuple.IsReadonly,
                        targetProperty,
                        out propertyType,
                        out isOptional);
                }

                break;
        }

        propertyType = null!;
        return false;
    }

    private static bool TryGetResolvedArrayLikeProperty(
        TsType receiverType,
        TsType elementType,
        bool isReadonly,
        string propertyName,
        out TsType propertyType)
    {
        if (t_arrayLikePropertyResolver?.Invoke(
                elementType,
                isReadonly,
                receiverType,
                propertyName) is { } resolvedPropertyType)
        {
            propertyType = resolvedPropertyType;
            return true;
        }

        propertyType = null!;
        return false;
    }

    private static bool TryGetCreatedArrayProperty(
        TsType elementType,
        bool isReadonly,
        TsProperty targetProperty,
        out TsType propertyType,
        out bool isOptional)
    {
        if (targetProperty.Name == "concat")
        {
            propertyType = CreateArrayConcatRelationType(elementType);
            isOptional = false;
            return true;
        }

        var properties = ObjectType.CreateArrayComparableProperties(elementType, isReadonly);
        for (var i = 0; i < properties.Count; i++)
        {
            var property = properties[i];
            if (property.Key == targetProperty.Key)
            {
                propertyType = property.Type;
                isOptional = property.IsOptional;
                return true;
            }
        }

        propertyType = null!;
        isOptional = false;
        return false;
    }

    private static TsType CreateArrayConcatRelationType(TsType elementType)
    {
        // Fallback when no checker context is active. The checker path resolves the real
        // bundled Array/ReadonlyArray interface property before reaching this model.
        var elementArray = new ArrayType(elementType);
        var concatArray = new ObjectType(
            "ConcatArray",
            () =>
            [
                new TsProperty("length", PrimitiveType.Number, false, true),
                new TsProperty(
                    "join",
                    new FunctionType(
                        [new ParameterType("separator", PrimitiveType.String, true, false)],
                        PrimitiveType.String),
                    false,
                    false),
                new TsProperty(
                    "slice",
                    new FunctionType(
                        [
                            new ParameterType("start", PrimitiveType.Number, true, false),
                            new ParameterType("end", PrimitiveType.Number, true, false),
                        ],
                        elementArray),
                    false,
                    false),
            ],
            indexSignatures: [new IndexSignatureType(PrimitiveType.Number, elementType, IsReadonly: true)]);
        var concatArrayRest = new ParameterType("items", new ArrayType(concatArray), false, true);
        var mixedRest = new ParameterType(
            "items",
            new ArrayType(new UnionType([elementType, concatArray])),
            false,
            true);
        return new ObjectType(
            "concat",
            callSignatures:
            [
                new FunctionType([concatArrayRest], elementArray, "concat"),
                new FunctionType([mixedRest], elementArray, "concat"),
            ])
        {
            IsSyntheticOverloadHolder = true,
        };
    }

    private static bool AreFunctionsComparable(
        FunctionType source,
        FunctionType target,
        HashSet<(TsType Source, TsType Target)> active,
        int depth,
        bool eraseSignatureTypeParameters = true)
    {
        if (depth > 48)
        {
            return true;
        }

        if (eraseSignatureTypeParameters)
        {
            // Provenance: pinned typescript-go internal/checker/relater.go
            // signaturesRelatedTo/compareSignaturesRelated. The comparable relation erases
            // generic call signature type parameters to `any` before comparing the shape.
            source = EraseCallSignatureGenericsCore(source);
            target = EraseCallSignatureGenericsCore(target);
        }

        IReadOnlyList<ParameterType> sourceParameters = source.Parameters;
        IReadOnlyList<ParameterType> targetParameters = target.Parameters;
        TsType sourceReturn = source.ReturnType;
        if (!eraseSignatureTypeParameters &&
            (source.TypeParameters.Count > 0 || target.TypeParameters.Count > 0))
        {
            if (source.TypeParameters.Count != target.TypeParameters.Count)
            {
                sourceParameters = source.Parameters
                    .Select(parameter => parameter with { Type = EraseFunctionTypeParameter(parameter.Type, source.TypeParameters) })
                    .ToArray();
                targetParameters = target.Parameters
                    .Select(parameter => parameter with { Type = EraseFunctionTypeParameter(parameter.Type, target.TypeParameters) })
                    .ToArray();
                sourceReturn = EraseFunctionTypeParameter(source.ReturnType, source.TypeParameters);
                var targetReturn = EraseFunctionTypeParameter(target.ReturnType, target.TypeParameters);
                return AreFunctionShapesComparable(
                    sourceParameters,
                    sourceReturn,
                    targetParameters,
                    targetReturn,
                    active,
                    depth);
            }

            if (source.TypeParameters.Count > 0)
            {
                var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
                for (var i = 0; i < source.TypeParameters.Count; i++)
                {
                    mapping[source.TypeParameters[i].Identity] = target.TypeParameters[i];
                }

                sourceParameters = source.Parameters
                    .Select(parameter => parameter with { Type = Substitute(parameter.Type, mapping) })
                    .ToArray();
                sourceReturn = Substitute(source.ReturnType, mapping);
            }
        }

        return AreFunctionShapesComparable(
            sourceParameters,
            sourceReturn,
            targetParameters,
            target.ReturnType,
            active,
            depth);
    }

    private static TsType EraseFunctionTypeParameter(
        TsType type,
        IReadOnlyList<TypeParameterType> typeParameters)
    {
        if (typeParameters.Count == 0)
        {
            return type;
        }

        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        foreach (var parameter in typeParameters)
        {
            mapping[parameter.Identity] = parameter.ActualConstraint is null
                ? PrimitiveType.Unknown
                : parameter.ActualConstraint;
        }

        return Substitute(type, mapping);
    }

    private static bool AreFunctionShapesComparable(
        IReadOnlyList<ParameterType> sourceParameters,
        TsType sourceReturn,
        IReadOnlyList<ParameterType> targetParameters,
        TsType targetReturn,
        HashSet<(TsType Source, TsType Target)> active,
        int depth)
    {
        var targetHasRest = targetParameters.LastOrDefault()?.IsRest == true;
        var sourceRequired = sourceParameters.Count(static parameter => !parameter.IsOptional && !parameter.IsRest);
        if (!targetHasRest && sourceRequired > targetParameters.Count)
        {
            return false;
        }

        var count = Math.Max(sourceParameters.Count, targetParameters.Count);
        for (var i = 0; i < count; i++)
        {
            var sourceParameter = i < sourceParameters.Count
                ? sourceParameters[i]
                : targetHasRest ? targetParameters[^1] : null;
            var targetParameter = i < targetParameters.Count
                ? targetParameters[i]
                : targetHasRest ? targetParameters[^1] : null;
            if (sourceParameter is null || targetParameter is null)
            {
                // Provenance: compareSignaturesRelated skips positions absent from one side;
                // the min-argument arity check above still rejects extra required source parameters.
                continue;
            }

            if (!AreCallbackTypesComparable(sourceParameter.Type, targetParameter.Type, active, depth + 1))
            {
                return false;
            }
        }

        return targetReturn is PrimitiveType { DisplayName: "void" } ||
            AreComparableDirectional(sourceReturn, targetReturn, active, depth + 1);
    }

    private static bool AreComparable(
        TsType source,
        TsType target,
        HashSet<(TsType Source, TsType Target)> active,
        int depth) =>
        AreComparableDirectional(source, target, active, depth) ||
        AreComparableDirectional(target, source, active, depth);

    private static bool AreCallbackTypesComparable(
        TsType rawSource,
        TsType rawTarget,
        HashSet<(TsType Source, TsType Target)> active,
        int depth)
    {
        var source = MaterializeIfDeferred(rawSource);
        var target = MaterializeIfDeferred(rawTarget);
        if (source is FunctionType sourceFunction && target is FunctionType targetFunction)
        {
            // Function-typed parameters use compareSignaturesRelated's callback path rather
            // than the outer comparable relation, so their own generics are contextualized.
            return AreFunctionsComparable(sourceFunction, targetFunction, active, depth, eraseSignatureTypeParameters: false) ||
                AreFunctionsComparable(targetFunction, sourceFunction, active, depth, eraseSignatureTypeParameters: false);
        }

        return AreComparable(source, target, active, depth);
    }

    private static bool TryGetNumber(LiteralType literal, out double value)
    {
        if (literal.BaseType != PrimitiveType.Number)
        {
            value = 0;
            return false;
        }

        if (literal.UnderlyingValue is { } underlying && TryParseNumber(underlying, out value))
        {
            return true;
        }

        return TryParseNumber(literal.Value, out value);
    }

    private static bool ShareNominalStringEnumUnderlyingValue(LiteralType left, LiteralType right)
    {
        if (left.BaseType != PrimitiveType.String ||
            right.BaseType != PrimitiveType.String ||
            left.UnderlyingValue is not { } leftUnderlying ||
            right.UnderlyingValue is not { } rightUnderlying ||
            !string.Equals(leftUnderlying, rightUnderlying, StringComparison.Ordinal) ||
            left.Value.Length == 0 ||
            right.Value.Length == 0 ||
            left.Value[0] is '\'' or '"' or '`' ||
            right.Value[0] is '\'' or '"' or '`')
        {
            return false;
        }

        var leftSeparator = left.Value.LastIndexOf('.');
        var rightSeparator = right.Value.LastIndexOf('.');
        return leftSeparator > 0 &&
            leftSeparator == rightSeparator &&
            string.Equals(
                left.Value[..leftSeparator],
                right.Value[..rightSeparator],
                StringComparison.Ordinal);
    }

    private static bool IsNumericEnumMemberValue(EnumType enumType, LiteralType literal) =>
        literal.Value.Length > enumType.Name.Length + 1 &&
        literal.Value.StartsWith(enumType.Name + ".", StringComparison.Ordinal);

    private static bool LiteralsHaveCompatibleIdentity(LiteralType left, LiteralType right) =>
        left.BaseType.DisplayName != "symbol" ||
        string.Equals(left.UniqueSymbolIdentity, right.UniqueSymbolIdentity, StringComparison.Ordinal);

    private static bool TryGetEnumMemberNumericTargetValue(
        EnumType sourceEnum,
        LiteralType targetLiteral,
        out double value)
    {
        if (TryParseNumber(targetLiteral.Value, out value))
        {
            return true;
        }

        if (IsNumericEnumMemberValue(sourceEnum, targetLiteral) &&
            targetLiteral.UnderlyingValue is { } underlying &&
            TryParseNumber(underlying, out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool IsAssignableToBoxedPrimitive(PrimitiveType source, ObjectType target) =>
        target.Name switch
        {
            "String" => source.DisplayName == "string",
            "Number" => source.DisplayName == "number",
            "Boolean" => source.DisplayName == "boolean",
            "BigInt" => source.DisplayName == "bigint",
            "Symbol" => source.DisplayName == "symbol",
            "Object" => source.DisplayName is "string" or "number" or "boolean" or "bigint" or "symbol" or "object",
            _ => false,
        };

    private static readonly Lazy<ObjectType> t_stringApparentType = new(CreateStringApparentType);
    private static readonly Lazy<ObjectType> t_numberApparentType = new(CreateNumberApparentType);
    private static readonly Lazy<ObjectType> t_booleanApparentType = new(CreateBooleanApparentType);
    private static readonly Lazy<ObjectType> t_bigIntApparentType = new(CreateBigIntApparentType);
    private static readonly Lazy<ObjectType> t_symbolApparentType = new(CreateSymbolApparentType);

    internal static bool TryGetPrimitiveApparentType(PrimitiveType source, out ObjectType apparentType)
    {
        switch (source.DisplayName)
        {
            case "string":
                apparentType = t_stringApparentType.Value;
                return true;
            case "number":
                apparentType = t_numberApparentType.Value;
                return true;
            case "boolean":
                apparentType = t_booleanApparentType.Value;
                return true;
            case "bigint":
                apparentType = t_bigIntApparentType.Value;
                return true;
            case "symbol":
                apparentType = t_symbolApparentType.Value;
                return true;
            default:
                apparentType = null!;
                return false;
        }
    }

    private static ObjectType CreatePrimitiveApparentType(string name, params (string Name, TsType Type, bool Optional, bool Readonly)[] members)
    {
        var properties = new TsProperty[members.Length];
        for (var i = 0; i < members.Length; i++)
        {
            properties[i] = new TsProperty(members[i].Name, members[i].Type, members[i].Optional, members[i].Readonly);
        }

        return new ObjectType(name, () => properties);
    }

    private static FunctionType PrimitiveMethod(string name, TsType returnType, params ParameterType[] parameters) =>
        new(parameters, returnType, name);

    private static ObjectType CreateStringApparentType() => CreatePrimitiveApparentType(
        "String",
        ("length", PrimitiveType.Number, false, true),
        ("toString", PrimitiveMethod("toString", PrimitiveType.String), false, false),
        ("valueOf", PrimitiveMethod("valueOf", PrimitiveType.String), false, false),
        ("charAt", PrimitiveMethod("charAt", PrimitiveType.String, new ParameterType("pos", PrimitiveType.Number, false, false)), false, false),
        ("charCodeAt", PrimitiveMethod("charCodeAt", PrimitiveType.Number, new ParameterType("index", PrimitiveType.Number, false, false)), false, false),
        ("concat", PrimitiveMethod("concat", PrimitiveType.String, new ParameterType("strings", new ArrayType(PrimitiveType.String), false, true)), false, false),
        ("indexOf", PrimitiveMethod("indexOf", PrimitiveType.Number,
            new ParameterType("searchString", PrimitiveType.String, false, false),
            new ParameterType("position", PrimitiveType.Number, true, false)), false, false),
        ("lastIndexOf", PrimitiveMethod("lastIndexOf", PrimitiveType.Number,
            new ParameterType("searchString", PrimitiveType.String, false, false),
            new ParameterType("position", PrimitiveType.Number, true, false)), false, false),
        ("localeCompare", PrimitiveMethod("localeCompare", PrimitiveType.Number,
            new ParameterType("that", PrimitiveType.String, false, false)), false, false),
        ("slice", PrimitiveMethod("slice", PrimitiveType.String,
            new ParameterType("start", PrimitiveType.Number, true, false),
            new ParameterType("end", PrimitiveType.Number, true, false)), false, false),
        ("substring", PrimitiveMethod("substring", PrimitiveType.String,
            new ParameterType("start", PrimitiveType.Number, false, false),
            new ParameterType("end", PrimitiveType.Number, true, false)), false, false),
        ("substr", PrimitiveMethod("substr", PrimitiveType.String,
            new ParameterType("from", PrimitiveType.Number, false, false),
            new ParameterType("length", PrimitiveType.Number, true, false)), false, false),
        ("toUpperCase", PrimitiveMethod("toUpperCase", PrimitiveType.String), false, false),
        ("toLowerCase", PrimitiveMethod("toLowerCase", PrimitiveType.String), false, false),
        ("toLocaleUpperCase", PrimitiveMethod("toLocaleUpperCase", PrimitiveType.String), false, false),
        ("toLocaleLowerCase", PrimitiveMethod("toLocaleLowerCase", PrimitiveType.String), false, false),
        ("trim", PrimitiveMethod("trim", PrimitiveType.String), false, false),
        ("trimStart", PrimitiveMethod("trimStart", PrimitiveType.String), false, false),
        ("trimEnd", PrimitiveMethod("trimEnd", PrimitiveType.String), false, false),
        ("repeat", PrimitiveMethod("repeat", PrimitiveType.String,
            new ParameterType("count", PrimitiveType.Number, false, false)), false, false),
        ("startsWith", PrimitiveMethod("startsWith", PrimitiveType.Boolean,
            new ParameterType("searchString", PrimitiveType.String, false, false),
            new ParameterType("position", PrimitiveType.Number, true, false)), false, false),
        ("endsWith", PrimitiveMethod("endsWith", PrimitiveType.Boolean,
            new ParameterType("searchString", PrimitiveType.String, false, false),
            new ParameterType("position", PrimitiveType.Number, true, false)), false, false),
        ("includes", PrimitiveMethod("includes", PrimitiveType.Boolean,
            new ParameterType("searchString", PrimitiveType.String, false, false),
            new ParameterType("position", PrimitiveType.Number, true, false)), false, false),
        ("replace", PrimitiveMethod("replace", PrimitiveType.String,
            new ParameterType("searchValue", PrimitiveType.String, false, false),
            new ParameterType("replaceValue", PrimitiveType.String, false, false)), false, false),
        ("split", PrimitiveMethod("split", new ArrayType(PrimitiveType.String),
            new ParameterType("separator", PrimitiveType.String, false, false),
            new ParameterType("limit", PrimitiveType.Number, true, false)), false, false),
        ("at", PrimitiveMethod("at", new UnionType([PrimitiveType.String, PrimitiveType.Undefined]),
            new ParameterType("index", PrimitiveType.Number, false, false)), false, false));

    private static ObjectType CreateNumberApparentType() => CreatePrimitiveApparentType(
        "Number",
        ("toString", PrimitiveMethod("toString", PrimitiveType.String,
            new ParameterType("radix", PrimitiveType.Number, true, false)), false, false),
        ("toFixed", PrimitiveMethod("toFixed", PrimitiveType.String,
            new ParameterType("fractionDigits", PrimitiveType.Number, true, false)), false, false),
        ("toExponential", PrimitiveMethod("toExponential", PrimitiveType.String,
            new ParameterType("fractionDigits", PrimitiveType.Number, true, false)), false, false),
        ("toPrecision", PrimitiveMethod("toPrecision", PrimitiveType.String,
            new ParameterType("precision", PrimitiveType.Number, true, false)), false, false),
        ("toLocaleString", PrimitiveMethod("toLocaleString", PrimitiveType.String,
            new ParameterType("locales", PrimitiveType.Any, true, false),
            new ParameterType("options", PrimitiveType.Any, true, false)), false, false),
        ("valueOf", PrimitiveMethod("valueOf", PrimitiveType.Number), false, false));

    private static ObjectType CreateBooleanApparentType() => CreatePrimitiveApparentType(
        "Boolean",
        ("valueOf", PrimitiveMethod("valueOf", PrimitiveType.Boolean), false, false),
        ("toString", PrimitiveMethod("toString", PrimitiveType.String), false, false));

    private static ObjectType CreateBigIntApparentType() => CreatePrimitiveApparentType(
        "BigInt",
        ("toString", PrimitiveMethod("toString", PrimitiveType.String,
            new ParameterType("radix", PrimitiveType.Number, true, false)), false, false),
        ("toLocaleString", PrimitiveMethod("toLocaleString", PrimitiveType.String), false, false),
        ("valueOf", PrimitiveMethod("valueOf", PrimitiveType.BigInt), false, false));

    private static ObjectType CreateSymbolApparentType() => CreatePrimitiveApparentType(
        "Symbol",
        ("description", new UnionType([PrimitiveType.String, PrimitiveType.Undefined]), false, true),
        ("toString", PrimitiveMethod("toString", PrimitiveType.String), false, false),
        ("valueOf", PrimitiveMethod("valueOf", PrimitiveType.Symbol), false, false));

    private static bool TryParseNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private sealed class EqualComparisonArgument;

    private sealed class DifferenceComparisonArgument(string signature)
    {
        private readonly string _signature = signature;

        public override bool Equals(object? obj) =>
            obj is DifferenceComparisonArgument other && _signature == other._signature;

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(_signature);
    }

    private sealed class InstantiationComparisonKey(
        TypeInstantiationIdentity left,
        TypeInstantiationIdentity right)
    {
        private static readonly EqualComparisonArgument EqualArgument = new();

        private readonly object[] _arguments = BuildArguments(left, right);

        private static object[] BuildArguments(
            TypeInstantiationIdentity left,
            TypeInstantiationIdentity right)
        {
            var count = Math.Max(left.Parameters.Count, Math.Max(left.Arguments.Count, right.Arguments.Count));
            var arguments = new object[count];
            for (var i = 0; i < count; i++)
            {
                var hasLeft = left.TryGetEffectiveArgument(i, out var leftArgument);
                var hasRight = right.TryGetEffectiveArgument(i, out var rightArgument);
                if ((!hasLeft && !hasRight) ||
                    (hasLeft && hasRight && TypeArgumentKeyEquals(leftArgument, rightArgument, 0)))
                {
                    arguments[i] = EqualArgument;
                    continue;
                }

                if (hasLeft && hasRight)
                {
                    arguments[i] = new DifferenceComparisonArgument(
                        GetDirectionalDifferenceSignature(leftArgument, rightArgument));
                }
                else
                {
                    var leftShape = hasLeft ? GetCoarseTypeShape(leftArgument) : "default";
                    var rightShape = hasRight ? GetCoarseTypeShape(rightArgument) : "default";
                    arguments[i] = new DifferenceComparisonArgument($"presence:{leftShape}->{rightShape}:{i}");
                }
            }

            return arguments;
        }

        public override bool Equals(object? obj)
        {
            if (obj is not InstantiationComparisonKey other ||
                !ReferenceEquals(left.Symbol, other.LeftSymbol) ||
                _arguments.Length != other._arguments.Length)
            {
                return false;
            }

            for (var i = 0; i < _arguments.Length; i++)
            {
                var leftArgument = _arguments[i];
                var rightArgument = other._arguments[i];
                if (ReferenceEquals(leftArgument, EqualArgument) || ReferenceEquals(rightArgument, EqualArgument))
                {
                    if (!ReferenceEquals(leftArgument, EqualArgument) || !ReferenceEquals(rightArgument, EqualArgument))
                    {
                        return false;
                    }

                    continue;
                }

                if (!leftArgument.Equals(rightArgument))
                {
                    return false;
                }
            }

            return true;
        }

        private TypeSymbol LeftSymbol => left.Symbol;

        public override int GetHashCode() => left.Symbol.GetHashCode();
    }

    private static (object SourceKey, object TargetKey) GetComparisonPairKeys(TsType source, TsType target)
    {
        if (source.InstantiationIdentity is { } sourceIdentity &&
            target.InstantiationIdentity is { } targetIdentity &&
            ReferenceEquals(sourceIdentity.Symbol, targetIdentity.Symbol))
        {
            return (
                new InstantiationComparisonKey(sourceIdentity, targetIdentity),
                new InstantiationComparisonKey(sourceIdentity, targetIdentity));
        }

        return (GetComparisonKey(source), GetComparisonKey(target));
    }

    private static string GetDirectionalDifferenceSignature(TsType left, TsType right)
    {
        var differences = new SortedSet<string>(StringComparer.Ordinal);
        CollectDirectionalDifferences(left, right, differences, 0);
        return differences.Count == 0 ? "equivalent" : string.Join("|", differences);
    }

    private static void CollectDirectionalDifferences(
        TsType left,
        TsType right,
        SortedSet<string> differences,
        int depth)
    {
        if (TypeArgumentKeyEquals(left, right, 0))
        {
            return;
        }

        if (depth >= 12)
        {
            differences.Add($"{depth}:{GetCoarseTypeShape(left)}->{GetCoarseTypeShape(right)}");
            return;
        }

        if (left is ObjectType leftObject && right is ObjectType rightObject &&
            leftObject.Name is not null && rightObject.Name is not null &&
            BaseGenericName(leftObject.Name) == BaseGenericName(rightObject.Name) &&
            leftObject.TypeArguments is not null && rightObject.TypeArguments is not null)
        {
            var keys = leftObject.TypeArguments.Keys
                .Concat(rightObject.TypeArguments.Keys)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static key => key, StringComparer.Ordinal);
            foreach (var key in keys)
            {
                var hasLeft = leftObject.TypeArguments.TryGetValue(key, out var leftArgument);
                var hasRight = rightObject.TypeArguments.TryGetValue(key, out var rightArgument);
                if (hasLeft && hasRight)
                {
                    CollectDirectionalDifferences(leftArgument!, rightArgument!, differences, depth + 1);
                }
                else
                {
                    var leftShape = hasLeft ? GetCoarseTypeShape(leftArgument!) : "missing";
                    var rightShape = hasRight ? GetCoarseTypeShape(rightArgument!) : "missing";
                    differences.Add($"{depth}:{key}:{leftShape}->{rightShape}");
                }
            }

            return;
        }

        if (left is TupleType leftTuple && right is TupleType rightTuple &&
            leftTuple.ElementTypes.Count == rightTuple.ElementTypes.Count)
        {
            for (var i = 0; i < leftTuple.ElementTypes.Count; i++)
            {
                CollectDirectionalDifferences(
                    leftTuple.ElementTypes[i],
                    rightTuple.ElementTypes[i],
                    differences,
                    depth + 1);
            }

            return;
        }

        if (left is ArrayType leftArray && right is ArrayType rightArray)
        {
            CollectDirectionalDifferences(leftArray.ElementType, rightArray.ElementType, differences, depth + 1);
            return;
        }

        if (left is UnionType leftUnion && right is UnionType rightUnion &&
            leftUnion.Types.Count == rightUnion.Types.Count)
        {
            for (var i = 0; i < leftUnion.Types.Count; i++)
            {
                CollectDirectionalDifferences(leftUnion.Types[i], rightUnion.Types[i], differences, depth + 1);
            }

            return;
        }

        if (left is IntersectionType leftIntersection && right is IntersectionType rightIntersection &&
            leftIntersection.Types.Count == rightIntersection.Types.Count)
        {
            for (var i = 0; i < leftIntersection.Types.Count; i++)
            {
                CollectDirectionalDifferences(leftIntersection.Types[i], rightIntersection.Types[i], differences, depth + 1);
            }

            return;
        }

        differences.Add($"{depth}:{GetCoarseTypeShape(left)}->{GetCoarseTypeShape(right)}");
    }

    private static string GetCoarseTypeShape(TsType type) => type switch
    {
        TypeParameterType parameter => $"typeparam:{parameter.Name}#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(parameter.Identity)}",
        InferTypePlaceholder infer => $"infer:{infer.Name}#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(infer.Identity)}",
        PrimitiveType primitive => "primitive:" + primitive.DisplayName,
        LiteralType literal => literal.UniqueSymbolIdentity is { } identity
            ? $"symbol:{identity}"
            : $"literal:{literal.BaseType.DisplayName}:{literal.Value}",
        EnumType enumType => "enum:" + enumType.Name,
        ObjectType { Name: not null } obj => "object:" + BaseGenericName(obj.Name),
        ObjectType { AliasDisplayName: not null } obj => "object:" + BaseGenericName(obj.AliasDisplayName),
        ObjectType => "object:anonymous",
        ArrayType => "array",
        TupleType tuple => $"tuple:{tuple.ElementTypes.Count}",
        UnionType union => $"union:{union.Types.Count}",
        IntersectionType intersection => $"intersection:{intersection.Types.Count}",
        FunctionType => "function",
        ConstructorType => "constructor",
        DeferredType deferred => "deferred:" + deferred.GetType().Name,
        _ => type.GetType().Name,
    };

    private static object GetComparisonKey(TsType type)
        => GetComparisonKey(type, type.InstantiationIdentity);

    private static object GetComparisonKey(
        TsType type,
        TypeInstantiationIdentity? instantiationIdentity)
    {
        if (instantiationIdentity is not null)
        {
            return instantiationIdentity;
        }

        // Fresh intersection wrappers are routinely created while walking recursive
        // properties (IsIntersectionAssignableToObject). Key them by their normalized
        // constituent set so the active relation stack cuts the coinductive cycle instead
        // of treating every equivalent wrapper as a new type identity.
        return type switch
        {
            ObjectType { GenericSymbol: { } genericSymbol } => genericSymbol,
            ObjectType { Name: not null } named => named.Name,
            TypeParameterType parameter => parameter.Identity,
            LiteralType literal => literal.UniqueSymbolIdentity is { } identity
                ? $"symbol:{identity}"
                : $"{literal.BaseType.DisplayName}:{literal.Value}",
            EnumType enumType => enumType,
            IntersectionType intersection => CreateIntersectionComparisonKey(intersection),
            _ => type,
        };
    }

    private static IntersectionComparisonKey CreateIntersectionComparisonKey(IntersectionType intersection)
    {
        if (System.Threading.Volatile.Read(ref intersection.ComparisonKeyCache) is IntersectionComparisonKeyCacheEntry cached &&
            cached.IsValid())
        {
            return cached.Key;
        }

        var constituents = new List<object>(intersection.Types.Count);
        var states = new List<ComparisonKeyState>(intersection.Types.Count + 1);
        List<ObjectType>? aliasObjects = null;
        List<string?>? aliasDisplayNames = null;
        CollectComparisonKeys(
            intersection,
            constituents,
            new HashSet<TsType>(TypeIdentityComparer.Instance),
            depth: 0,
            states,
            ref aliasObjects,
            ref aliasDisplayNames);

        var distinct = new HashSet<object>(constituents.Count);
        var canonical = new object[constituents.Count];
        var canonicalCount = 0;
        foreach (var constituent in constituents)
        {
            if (distinct.Add(constituent))
            {
                canonical[canonicalCount++] = constituent;
            }
        }

        if (canonicalCount != canonical.Length)
        {
            Array.Resize(ref canonical, canonicalCount);
        }

        var sortable = new SortableComparisonKeyConstituent[canonicalCount];
        for (var i = 0; i < canonicalCount; i++)
        {
            sortable[i] = new SortableComparisonKeyConstituent(
                canonical[i],
                GetComparisonKeySortToken(canonical[i]));
        }

        Array.Sort(sortable, ComparisonKeyConstituentComparer.Instance);
        for (var i = 0; i < canonicalCount; i++)
        {
            canonical[i] = sortable[i].Value;
        }

        var key = new IntersectionComparisonKey(canonical);
        var entry = new IntersectionComparisonKeyCacheEntry(
            key,
            states.ToArray(),
            aliasObjects is { Count: > 0 } ? aliasObjects.ToArray() : Array.Empty<ObjectType>(),
            aliasDisplayNames is { Count: > 0 } ? aliasDisplayNames.ToArray() : Array.Empty<string?>());
        System.Threading.Volatile.Write(ref intersection.ComparisonKeyCache, entry);
        return key;
    }

    private static void CollectComparisonKeys(
        TsType type,
        List<object> constituents,
        HashSet<TsType> active,
        int depth,
        List<ComparisonKeyState> states,
        ref List<ObjectType>? aliasObjects,
        ref List<string?>? aliasDisplayNames)
    {
        var instantiationIdentity = type.InstantiationIdentity;
        states.Add(new ComparisonKeyState(type, instantiationIdentity));
        if (type is ObjectType { Name: null } anonymousObject)
        {
            aliasObjects ??= [];
            aliasDisplayNames ??= [];
            aliasObjects.Add(anonymousObject);
            aliasDisplayNames.Add(anonymousObject.AliasDisplayName);
        }

        if (depth > 16 || !active.Add(type))
        {
            constituents.Add(type);
            return;
        }

        try
        {
            if (type is IntersectionType nested && instantiationIdentity is null)
            {
                foreach (var member in nested.Types)
                {
                    CollectComparisonKeys(
                        member,
                        constituents,
                        active,
                        depth + 1,
                        states,
                        ref aliasObjects,
                        ref aliasDisplayNames);
                }

                return;
            }

            constituents.Add(GetComparisonKey(type, instantiationIdentity));
        }
        finally
        {
            active.Remove(type);
        }
    }

    private static string GetComparisonKeySortToken(object? value) => value switch
    {
        null => string.Empty,
        string text => $"s:{text.Length}:{text}",
        TypeInstantiationIdentity identity => $"i:{identity.Symbol.Name}:{identity.Arguments.Count}",
        TsType type => $"t:{type.GetType().Name}:{GetSafeComparisonDisplayName(type)}",
        _ => $"o:{value.GetType().FullName}",
    };

    private static string GetSafeComparisonDisplayName(TsType type) => type switch
    {
        ObjectType { Name: not null } named => named.Name,
        ObjectType { AliasDisplayName: not null } named => named.AliasDisplayName,
        EnumType enumType => enumType.Name,
        PrimitiveType primitive => primitive.DisplayName,
        DeferredType => string.Empty,
        _ => string.Empty,
    };
}
