using TypeScriptCS.Syntax;
using TypeScriptCS.Text;
using TypeScriptCS.StringUtil;
using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace TypeScriptCS.Semantic;

internal static class InstantiationCacheMetrics
{
    [ThreadStatic] private static long t_interfaceInsertions;
    [ThreadStatic] private static long t_aliasInsertions;

    internal static long InterfaceInsertions => t_interfaceInsertions;
    internal static long AliasInsertions => t_aliasInsertions;

    internal static void Reset()
    {
        t_interfaceInsertions = 0;
        t_aliasInsertions = 0;
    }

    internal static void RecordInterfaceInsertion() => t_interfaceInsertions++;
    internal static void RecordAliasInsertion() => t_aliasInsertions++;
}

/// <summary>
/// Exact canonical key for a type instantiation. The key retains every canonical argument
/// part, uses its deterministic hash only for bucket selection, and compares every part
/// ordinally so collisions can never merge distinct instantiations.
/// </summary>
public sealed class InstantiationKey : IEquatable<InstantiationKey>
{
    private readonly string[] _parts;
    private readonly int _hashCode;

    internal static readonly InstantiationKey Empty = CreateOwned([]);

    private InstantiationKey(string[] ownedParts, int hashCode)
    {
        _parts = ownedParts;
        _hashCode = hashCode;
    }

    internal static InstantiationKey CreateOwned(string[] parts) =>
        new(parts, ComputeHash(parts));

    internal static InstantiationKey Create(IReadOnlyList<string> parts, int? hashOverride = null)
    {
        var copy = new string[parts.Count];
        for (var i = 0; i < copy.Length; i++)
        {
            copy[i] = parts[i];
        }

        return new InstantiationKey(copy, hashOverride ?? ComputeHash(copy));
    }

    public int PartCount => _parts.Length;

    public string GetPart(int index) => _parts[index];

    public string ToCanonicalString()
    {
        if (_parts.Length == 0)
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder();
        for (var i = 0; i < _parts.Length; i++)
        {
            var part = _parts[i];
            builder.Append(part.Length.ToString(CultureInfo.InvariantCulture));
            builder.Append(':');
            builder.Append(part);
            builder.Append(';');
        }

        return builder.ToString();
    }

    public bool Equals(InstantiationKey? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || _parts.Length != other._parts.Length)
        {
            return false;
        }

        for (var i = 0; i < _parts.Length; i++)
        {
            if (!string.Equals(_parts[i], other._parts[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as InstantiationKey);

    public override int GetHashCode() => _hashCode;

    private static int ComputeHash(string[] parts)
    {
        uint hash = 2166136261;
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            hash = unchecked((hash ^ (uint)part.Length) * 16777619);
            for (var j = 0; j < part.Length; j++)
            {
                var value = part[j];
                hash = unchecked((hash ^ (byte)value) * 16777619);
                hash = unchecked((hash ^ (byte)(value >> 8)) * 16777619);
            }
        }

        return unchecked((int)hash);
    }
}

public abstract class TsSymbol(string name, TextSpan span)
{
    public string Name { get; } = name;

    public TextSpan Span { get; } = span;

    /// <summary>
    /// Checker-owned metadata for specialized, transient, mapped, and synthetic symbols.
    /// Mirrors the <c>CheckFlags</c> field on upstream <c>ast.Symbol</c>.
    /// </summary>
    public CheckFlags CheckFlags { get; set; }

    /// <summary>
    /// Upstream declaration meaning flags projected from the current C# symbol hierarchy.
    /// This is a derived compatibility view until binder symbols carry a unified flags field.
    /// </summary>
    public SymbolFlags Flags => SymbolFlagsAdapter.GetFlags(this);
}

public abstract class TypeSymbol(string name, TextSpan span) : TsSymbol(name, span)
{
    public abstract TsType Type { get; }

    private const int InstantiationKeyCacheSize = 256;

    private sealed class InstantiationKeyCacheEntry
    {
        public int Count;
        public TsType? First;
        public TsType? Second;
        public TsType? Third;
        public TsType? Fourth;
        public TsType[]? Rest;
        public InstantiationKey? Key;
    }

    private ref struct InstantiationKeyTextBuilder(Span<char> initial)
    {
        private Span<char> _chars = initial;
        private char[]? _rented;
        private int _length;

        public void Append(char value)
        {
            if (_length == _chars.Length)
            {
                Grow(1);
            }

            _chars[_length++] = value;
        }

        public void Append(string? value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            if (value.Length > _chars.Length - _length)
            {
                Grow(value.Length);
            }

            value.AsSpan().CopyTo(_chars[_length..]);
            _length += value.Length;
        }

        public void Append(int value)
        {
            if (_chars.Length - _length < 11)
            {
                Grow(11);
            }

            if (!value.TryFormat(_chars[_length..], out var written, provider: CultureInfo.InvariantCulture))
            {
                throw new InvalidOperationException("Instantiation key integer buffer was too small.");
            }

            _length += written;
        }

        public readonly override string ToString() =>
            _length == 0 ? string.Empty : new string(_chars[.._length]);

        public void Dispose()
        {
            if (_rented is not null)
            {
                ArrayPool<char>.Shared.Return(_rented);
                _rented = null;
            }
        }

        private void Grow(int additional)
        {
            var required = checked(_length + additional);
            var size = Math.Max(required, checked(_chars.Length * 2));
            var rented = ArrayPool<char>.Shared.Rent(size);
            _chars[.._length].CopyTo(rented);
            if (_rented is not null)
            {
                ArrayPool<char>.Shared.Return(_rented);
            }

            _rented = rented;
            _chars = rented;
        }
    }

    [ThreadStatic]
    private static InstantiationKeyCacheEntry[]? t_instantiationKeyCache;

    // The cache only avoids rebuilding deterministic key strings. Clearing it at semantic
    // boundaries releases every strong semantic reference while retaining the fixed-size
    // array and entry shells for reuse on the same thread.
    internal static void ClearInstantiationKeyThreadCache()
    {
        var cache = t_instantiationKeyCache;
        if (cache is null)
        {
            return;
        }

        for (var i = 0; i < cache.Length; i++)
        {
            var slot = cache[i];
            if (slot is null)
            {
                continue;
            }

            slot.Count = 0;
            slot.First = null;
            slot.Second = null;
            slot.Third = null;
            slot.Fourth = null;
            slot.Rest = null;
            slot.Key = null;
        }
    }

    internal static InstantiationKey BuildInstantiationKey(IReadOnlyList<TsType> arguments)
    {
        if (arguments.Count == 0)
        {
            return InstantiationKey.Empty;
        }

        var cache = t_instantiationKeyCache ??= new InstantiationKeyCacheEntry[InstantiationKeyCacheSize];
        uint hash = 2166136261;
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            var identityHash = argument.EnsureIdentityHashCode();
            hash = unchecked((hash ^ (uint)identityHash) * 16777619);
        }

        var slotIndex = (int)(hash & (InstantiationKeyCacheSize - 1));
        var slot = cache[slotIndex] ??= new InstantiationKeyCacheEntry();
        if (slot.Count == arguments.Count && slot.Key is not null && MatchesCachedArguments(slot, arguments))
        {
            return slot.Key;
        }

        var parts = new string[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
        {
            parts[i] = InstantiationKeyPart(arguments[i]);
        }

        var key = InstantiationKey.CreateOwned(parts);
        StoreCachedArguments(slot, arguments, key);
        return key;
    }

    private static bool MatchesCachedArguments(InstantiationKeyCacheEntry slot, IReadOnlyList<TsType> arguments)
    {
        if ((arguments.Count > 0 && !ReferenceEquals(slot.First, arguments[0])) ||
            (arguments.Count > 1 && !ReferenceEquals(slot.Second, arguments[1])) ||
            (arguments.Count > 2 && !ReferenceEquals(slot.Third, arguments[2])) ||
            (arguments.Count > 3 && !ReferenceEquals(slot.Fourth, arguments[3])))
        {
            return false;
        }

        if (arguments.Count <= 4)
        {
            return true;
        }

        var rest = slot.Rest;
        if (rest is null || rest.Length != arguments.Count - 4)
        {
            return false;
        }

        for (var i = 4; i < arguments.Count; i++)
        {
            if (!ReferenceEquals(rest[i - 4], arguments[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static void StoreCachedArguments(
        InstantiationKeyCacheEntry slot,
        IReadOnlyList<TsType> arguments,
        InstantiationKey key)
    {
        slot.Count = arguments.Count;
        slot.First = arguments.Count > 0 ? arguments[0] : null;
        slot.Second = arguments.Count > 1 ? arguments[1] : null;
        slot.Third = arguments.Count > 2 ? arguments[2] : null;
        slot.Fourth = arguments.Count > 3 ? arguments[3] : null;
        if (arguments.Count > 4)
        {
            var rest = new TsType[arguments.Count - 4];
            for (var i = 4; i < arguments.Count; i++)
            {
                rest[i - 4] = arguments[i];
            }

            slot.Rest = rest;
        }
        else
        {
            slot.Rest = null;
        }

        slot.Key = key;
    }

    internal static string InstantiationKeyPart(TsType type)
    {
        if (type.InstantiationKeyCache is { } cached)
        {
            return cached;
        }

        var computed = BuildInstantiationKeyPart(type);
        if (type is not DeferredType and not ConditionalType and not InferenceConditionalType and not DistributedConditionalType)
        {
            type.InstantiationKeyCache = computed;
        }

        return computed;
    }

    private static string BuildInstantiationKeyPart(TsType type)
    {
        Span<char> initial = stackalloc char[128];
        var builder = new InstantiationKeyTextBuilder(initial);
        try
        {
            AppendInstantiationKeyPart(ref builder, type, new List<TsType>(), 0);
            return builder.ToString();
        }
        finally
        {
            builder.Dispose();
        }
    }

    private static void AppendSeparatedTypes(
        ref InstantiationKeyTextBuilder builder,
        IReadOnlyList<TsType> types,
        List<TsType> active,
        int depth)
    {
        for (var i = 0; i < types.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            AppendInstantiationKeyPart(ref builder, types[i], active, depth + 1);
        }
    }

    private static void AppendInstantiationIdentityKey(
        ref InstantiationKeyTextBuilder builder,
        string prefix,
        object definition,
        string name,
        IReadOnlyList<TsType> arguments,
        List<TsType> active,
        int depth)
    {
        builder.Append(prefix);
        builder.Append(':');
        builder.Append(name);
        builder.Append('@');
        builder.Append(RuntimeHelpers.GetHashCode(definition));
        builder.Append('<');
        AppendSeparatedTypes(ref builder, arguments, active, depth);
        builder.Append('>');
    }

    private static void AppendInstantiationKeyPart(
        ref InstantiationKeyTextBuilder builder,
        TsType type,
        List<TsType> active,
        int depth)
    {
        if (depth > 16)
        {
            builder.Append(type.GetType().Name);
            builder.Append('@');
            builder.Append(RuntimeHelpers.GetHashCode(type));
            return;
        }

        for (var i = 0; i < active.Count; i++)
        {
            if (ReferenceEquals(active[i], type))
            {
                builder.Append("cycle#");
                builder.Append(i);
                return;
            }
        }

        active.Add(type);
        try
        {
            switch (type)
            {
                case PrimitiveType primitive:
                    builder.Append("primitive:");
                    builder.Append(primitive.DisplayName);
                    break;
                case LiteralType literal when literal.UniqueSymbolIdentity is { } identity:
                    builder.Append("symbol:");
                    builder.Append(identity);
                    break;
                case LiteralType literal:
                    builder.Append("literal:");
                    builder.Append(literal.BaseType.DisplayName);
                    builder.Append(':');
                    builder.Append(literal.Value);
                    break;
                case TypeParameterType parameter when ReferenceEquals(parameter.Identity, TypeResolver.ThisTypeIdentity):
                    builder.Append("tp:this(");
                    AppendInstantiationKeyPart(
                        ref builder,
                        parameter.Constraint ?? parameter.ActualConstraint ?? TypeResolver.ThisType,
                        active,
                        depth + 1);
                    builder.Append(')');
                    break;
                case TypeParameterType parameter:
                    builder.Append("tp:");
                    builder.Append(parameter.Name);
                    builder.Append('@');
                    builder.Append(RuntimeHelpers.GetHashCode(parameter.GetInstantiationKeyIdentity()));
                    break;
                case InferTypePlaceholder infer:
                    builder.Append("infer@");
                    builder.Append(RuntimeHelpers.GetHashCode(infer.Identity));
                    break;
                case EnumType enumType:
                    builder.Append("enum:");
                    builder.Append(enumType.Name);
                    builder.Append('@');
                    builder.Append(RuntimeHelpers.GetHashCode(enumType));
                    break;
                case ArrayType array:
                    builder.Append(array.IsReadonly ? "roarray<" : "array<");
                    AppendInstantiationKeyPart(ref builder, array.ElementType, active, depth + 1);
                    builder.Append('>');
                    break;
                case TupleType tuple:
                    builder.Append("tuple:");
                    builder.Append(tuple.AliasDisplayName);
                    builder.Append(':');
                    if (tuple.IsReadonly)
                    {
                        builder.Append('r');
                    }

                    builder.Append('[');
                    AppendSeparatedTypes(ref builder, tuple.ElementTypes, active, depth);
                    builder.Append(']');
                    if (tuple.OptionalElements is { } optionalElements)
                    {
                        builder.Append('?');
                        for (var i = 0; i < optionalElements.Count; i++)
                        {
                            builder.Append(optionalElements[i] ? '1' : '0');
                        }
                    }

                    if (tuple.RestElements is { } restElements)
                    {
                        builder.Append('!');
                        for (var i = 0; i < restElements.Count; i++)
                        {
                            builder.Append(restElements[i] ? '1' : '0');
                        }
                    }

                    if (tuple.DeclaredElementTypes is { } declaredElementTypes)
                    {
                        builder.Append('=');
                        AppendSeparatedTypes(ref builder, declaredElementTypes, active, depth);
                    }

                    break;
                case UnionType union:
                    builder.Append("union:");
                    builder.Append(union.AliasDisplayName);
                    builder.Append(":[");
                    AppendSeparatedTypes(ref builder, union.Types, active, depth);
                    builder.Append(']');
                    break;
                case IntersectionType intersection:
                    builder.Append("inter:");
                    builder.Append(intersection.AliasDisplayName);
                    builder.Append(":[");
                    AppendSeparatedTypes(ref builder, intersection.Types, active, depth);
                    builder.Append(']');
                    break;
                case ObjectType { InstantiationKeyIdentity: { } receiverIdentity }:
                    AppendInstantiationIdentityKey(
                        ref builder,
                        "recv",
                        receiverIdentity.Definition,
                        receiverIdentity.Name,
                        receiverIdentity.Arguments,
                        active,
                        depth);
                    break;
                case ObjectType { GenericSymbol: { } symbol } obj:
                    builder.Append("iface:");
                    builder.Append(symbol.Name);
                    builder.Append('@');
                    builder.Append(RuntimeHelpers.GetHashCode(symbol));
                    if (obj.GenericArguments is { Count: > 0 } genericArguments)
                    {
                        builder.Append('<');
                        AppendSeparatedTypes(ref builder, genericArguments, active, depth);
                        builder.Append('>');
                    }

                    break;
                case TypeAliasReference { Arguments.Count: > 0 } aliasReference:
                    builder.Append("alias:");
                    builder.Append(aliasReference.Alias.Name);
                    builder.Append('@');
                    builder.Append(RuntimeHelpers.GetHashCode(aliasReference.Alias));
                    builder.Append('<');
                    AppendSeparatedTypes(ref builder, aliasReference.Arguments, active, depth);
                    builder.Append('>');
                    break;
                case TypeAliasReference aliasReference:
                    builder.Append("alias:");
                    builder.Append(aliasReference.Alias.Name);
                    builder.Append('@');
                    builder.Append(RuntimeHelpers.GetHashCode(aliasReference.Alias));
                    break;
                case ConditionalType or InferenceConditionalType:
                    AppendDeferredInstantiationKeyPart(ref builder, type, active, depth);
                    break;
                default:
                    builder.Append(type.GetType().Name);
                    builder.Append('@');
                    builder.Append(RuntimeHelpers.GetHashCode(type));
                    break;
            }
        }
        finally
        {
            active.RemoveAt(active.Count - 1);
        }
    }

    private static void AppendDeferredInstantiationKeyPart(
        ref InstantiationKeyTextBuilder builder,
        TsType type,
        List<TsType> active,
        int depth)
    {
        var materialized = TypeRelations.Materialize(type);
        if (!ReferenceEquals(materialized, type) && materialized is not DeferredType)
        {
            AppendInstantiationKeyPart(ref builder, materialized, active, depth + 1);
            return;
        }

        if (type.InstantiationIdentity is { } identity)
        {
            AppendInstantiationIdentityKey(
                ref builder,
                "inst",
                identity.Symbol,
                identity.Symbol.Name,
                identity.Arguments,
                active,
                depth);
            return;
        }

        builder.Append(type.GetType().Name);
        builder.Append('@');
        builder.Append(RuntimeHelpers.GetHashCode(type));
    }

}

public sealed class InterfaceSymbol : TypeSymbol
{
    internal readonly record struct EffectiveTypeParameterSource(
        TypeParameterSyntax Parameter,
        TypeResolver Resolver);

    internal sealed class EffectiveTypeParameterList : IReadOnlyList<TypeParameterSyntax>
    {
        private readonly List<(
            TypeParameterSyntax Parameter,
            EffectiveTypeParameterSource Constraint,
            EffectiveTypeParameterSource Default)> _items;

        internal EffectiveTypeParameterList(
            IReadOnlyList<TypeParameterSyntax> parameters,
            TypeResolver resolver)
        {
            _items = new List<(
                TypeParameterSyntax Parameter,
                EffectiveTypeParameterSource Constraint,
                EffectiveTypeParameterSource Default)>(parameters.Count);
            for (var i = 0; i < parameters.Count; i++)
            {
                var source = new EffectiveTypeParameterSource(parameters[i], resolver);
                _items.Add((parameters[i], source, source));
            }
        }

        internal EffectiveTypeParameterList(
            List<(
                TypeParameterSyntax Parameter,
                EffectiveTypeParameterSource Constraint,
                EffectiveTypeParameterSource Default)> items)
        {
            _items = items;
        }

        public int Count => _items.Count;

        public TypeParameterSyntax this[int index] => _items[index].Parameter;

        internal EffectiveTypeParameterSource GetConstraintSource(int index) => _items[index].Constraint;

        internal EffectiveTypeParameterSource GetDefaultSource(int index) => _items[index].Default;

        internal bool TryGetConstraintSource(
            TypeParameterSyntax parameter,
            out EffectiveTypeParameterSource source)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                if (ReferenceEquals(_items[i].Parameter, parameter))
                {
                    source = _items[i].Constraint;
                    return true;
                }
            }

            source = default;
            return false;
        }

        public IEnumerator<TypeParameterSyntax> GetEnumerator()
        {
            for (var i = 0; i < _items.Count; i++)
            {
                yield return _items[i].Parameter;
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [ThreadStatic]
    private static HashSet<InterfaceSymbol>? t_activeDefaultInstantiations;

    private readonly TypeResolver _resolver;
    private readonly InterfaceDeclarationSyntax _declaration;
    private List<(InterfaceDeclarationSyntax Declaration, TypeResolver Resolver)>? _mergedDeclarations;
    private Dictionary<InstantiationKey, ObjectType>? _instances;
    private ObjectType? _type;
    private EffectiveTypeParameterList? _effectiveTypeParameters;
    private bool? _containsThisTypeSyntax;
    private Dictionary<string, TypeResolver.InterfaceThisBinding>? _activeThisBindings;

    public InterfaceSymbol(
        InterfaceDeclarationSyntax declaration,
        TypeResolver resolver,
        IReadOnlyList<string>? namespacePath = null,
        string? externalModuleSpecifier = null)
        : base(declaration.Name.Value, declaration.Name.Span)
    {
        _declaration = declaration;
        _resolver = resolver;
        NamespacePath = namespacePath ?? [];
        ExternalModuleSpecifier = externalModuleSpecifier;
    }

    public InterfaceDeclarationSyntax Declaration => _declaration;

    internal IReadOnlyList<string> NamespacePath { get; }

    internal string? ExternalModuleSpecifier { get; }

    internal TypeResolver Resolver => _resolver;

    internal void RegisterActiveThisBinding(
        IReadOnlyDictionary<string, TsType> environment,
        TypeResolver.InterfaceThisBinding binding)
    {
        var key = TypeResolver.GetInterfaceMemberResolutionKey(EffectiveTypeParameters, environment);
        (_activeThisBindings ??= new Dictionary<string, TypeResolver.InterfaceThisBinding>(StringComparer.Ordinal))[key] = binding;
    }

    private void UnregisterActiveThisBinding(
        IReadOnlyDictionary<string, TsType> environment,
        TypeResolver.InterfaceThisBinding binding)
    {
        var key = TypeResolver.GetInterfaceMemberResolutionKey(EffectiveTypeParameters, environment);
        if (_activeThisBindings is not null &&
            _activeThisBindings.TryGetValue(key, out var current) &&
            ReferenceEquals(current, binding))
        {
            _activeThisBindings.Remove(key);
            if (_activeThisBindings.Count == 0)
            {
                _activeThisBindings = null;
            }
        }
    }

    private TypeResolver.InterfaceThisBinding? TryGetActiveThisBinding(IReadOnlyDictionary<string, TsType>? environment)
    {
        if (environment is null || _activeThisBindings is null)
        {
            return null;
        }

        var key = TypeResolver.GetInterfaceMemberResolutionKey(EffectiveTypeParameters, environment);
        return _activeThisBindings.TryGetValue(key, out var binding)
            ? binding
            : null;
    }

    internal TsProperty? TryGetProvisionalProperty(
        string name,
        IReadOnlyDictionary<string, TsType>? environment,
        TypeResolver.InterfaceThisBinding? sharedThisBinding = null)
    {
        sharedThisBinding ??= TryGetActiveThisBinding(environment);
        // Provenance: pinned typescript-go internal/checker/checker.go
        // resolveDeclaredMembers reads the merged interface symbol's member table, whose
        // same-named method declarations yield one overload set across all declarations.
        // Collect every declaration's provisional member before falling back to inheritance.
        var property = _resolver.TryGetProvisionalInterfaceProperty(
            _declaration,
            name,
            environment,
            includeInherited: false,
            owner: this,
            sharedThisBinding: sharedThisBinding);
        var declaredProperty = property;

        if (_mergedDeclarations is not null)
        {
            foreach (var merged in _mergedDeclarations)
            {
                property = merged.Resolver.TryGetProvisionalInterfaceProperty(
                    merged.Declaration,
                    name,
                    environment,
                    includeInherited: false,
                    owner: this,
                    sharedThisBinding: sharedThisBinding);
                if (property is not null)
                {
                    declaredProperty = declaredProperty is null
                        ? property
                        : MergeProvisionalDeclaredProperties(declaredProperty, property);
                }
            }
        }

        if (declaredProperty is not null)
        {
            return declaredProperty;
        }

        property = _resolver.TryGetProvisionalInheritedInterfaceProperty(
            _declaration,
            name,
            environment,
            owner: this,
            sharedThisBinding: sharedThisBinding);
        if (property is not null)
        {
            return property;
        }

        if (_mergedDeclarations is not null)
        {
            foreach (var merged in _mergedDeclarations)
            {
                property = merged.Resolver.TryGetProvisionalInheritedInterfaceProperty(
                    merged.Declaration,
                    name,
                    environment,
                    owner: this,
                    sharedThisBinding: sharedThisBinding);
                if (property is not null)
                {
                    return property;
                }
            }
        }

        return null;
    }

    internal TsProperty? TryGetProvisionalProperty(
        TsPropertyKey key,
        IReadOnlyDictionary<string, TsType>? environment,
        TypeResolver.InterfaceThisBinding? sharedThisBinding = null)
    {
        sharedThisBinding ??= TryGetActiveThisBinding(environment);
        var property = _resolver.TryGetProvisionalInterfacePropertyByKey(
            _declaration,
            key,
            environment,
            includeInherited: false,
            owner: this,
            sharedThisBinding: sharedThisBinding);
        var declaredProperty = property;

        if (_mergedDeclarations is not null)
        {
            foreach (var merged in _mergedDeclarations)
            {
                property = merged.Resolver.TryGetProvisionalInterfacePropertyByKey(
                    merged.Declaration,
                    key,
                    environment,
                    includeInherited: false,
                    owner: this,
                    sharedThisBinding: sharedThisBinding);
                if (property is not null)
                {
                    declaredProperty = declaredProperty is null
                        ? property
                        : MergeProvisionalDeclaredProperties(declaredProperty, property);
                }
            }
        }

        if (declaredProperty is not null)
        {
            return declaredProperty;
        }

        property = _resolver.TryGetProvisionalInheritedInterfacePropertyByKey(
            _declaration,
            key,
            environment,
            owner: this,
            sharedThisBinding: sharedThisBinding);
        if (property is not null)
        {
            return property;
        }

        if (_mergedDeclarations is not null)
        {
            foreach (var merged in _mergedDeclarations)
            {
                property = merged.Resolver.TryGetProvisionalInheritedInterfacePropertyByKey(
                    merged.Declaration,
                    key,
                    environment,
                    owner: this,
                    sharedThisBinding: sharedThisBinding);
                if (property is not null)
                {
                    return property;
                }
            }
        }

        return null;
    }

    internal IReadOnlyList<FunctionType>? TryGetProvisionalCallSignatures(
        IReadOnlyDictionary<string, TsType>? environment)
    {
        var sharedThisBinding = TryGetActiveThisBinding(environment);
        List<FunctionType>? combined = null;
        void Append(IReadOnlyList<FunctionType>? signatures)
        {
            if (signatures is { Count: > 0 })
            {
                (combined ??= []).AddRange(signatures);
            }
        }

        var own = _resolver.TryGetProvisionalInterfaceCallSignatures(
            _declaration,
            environment,
            owner: this,
            sharedThisBinding: sharedThisBinding,
            includeOwn: true,
            includeInherited: false);
        if (own is null)
        {
            return null;
        }

        Append(own);
        if (_mergedDeclarations is not null)
        {
            foreach (var merged in _mergedDeclarations)
            {
                var mergedOwn = merged.Resolver.TryGetProvisionalInterfaceCallSignatures(
                    merged.Declaration,
                    environment,
                    owner: this,
                    sharedThisBinding: sharedThisBinding,
                    includeOwn: true,
                    includeInherited: false);
                if (mergedOwn is null)
                {
                    return null;
                }

                Append(mergedOwn);
            }
        }

        var inherited = _resolver.TryGetProvisionalInterfaceCallSignatures(
            _declaration,
            environment,
            owner: this,
            sharedThisBinding: sharedThisBinding,
            includeOwn: false,
            includeInherited: true);
        if (inherited is null)
        {
            return null;
        }

        Append(inherited);
        if (_mergedDeclarations is not null)
        {
            foreach (var merged in _mergedDeclarations)
            {
                var mergedInherited = merged.Resolver.TryGetProvisionalInterfaceCallSignatures(
                    merged.Declaration,
                    environment,
                    owner: this,
                    sharedThisBinding: sharedThisBinding,
                    includeOwn: false,
                    includeInherited: true);
                if (mergedInherited is null)
                {
                    return null;
                }

                Append(mergedInherited);
            }
        }

        return combined is null ? Array.Empty<FunctionType>() : combined;
    }

    internal IReadOnlyList<ConstructorType>? TryGetProvisionalConstructSignatures(
        IReadOnlyDictionary<string, TsType>? environment)
    {
        var sharedThisBinding = TryGetActiveThisBinding(environment);
        List<ConstructorType>? combined = null;
        void Append(IReadOnlyList<ConstructorType>? signatures)
        {
            if (signatures is { Count: > 0 })
            {
                (combined ??= []).AddRange(signatures);
            }
        }

        var own = _resolver.TryGetProvisionalInterfaceConstructSignatures(
            _declaration,
            environment,
            owner: this,
            sharedThisBinding: sharedThisBinding,
            includeOwn: true,
            includeInherited: false);
        if (own is null)
        {
            return null;
        }

        Append(own);
        if (_mergedDeclarations is not null)
        {
            foreach (var merged in _mergedDeclarations)
            {
                var mergedOwn = merged.Resolver.TryGetProvisionalInterfaceConstructSignatures(
                    merged.Declaration,
                    environment,
                    owner: this,
                    sharedThisBinding: sharedThisBinding,
                    includeOwn: true,
                    includeInherited: false);
                if (mergedOwn is null)
                {
                    return null;
                }

                Append(mergedOwn);
            }
        }

        var inherited = _resolver.TryGetProvisionalInterfaceConstructSignatures(
            _declaration,
            environment,
            owner: this,
            sharedThisBinding: sharedThisBinding,
            includeOwn: false,
            includeInherited: true);
        if (inherited is null)
        {
            return null;
        }

        Append(inherited);
        if (_mergedDeclarations is not null)
        {
            foreach (var merged in _mergedDeclarations)
            {
                var mergedInherited = merged.Resolver.TryGetProvisionalInterfaceConstructSignatures(
                    merged.Declaration,
                    environment,
                    owner: this,
                    sharedThisBinding: sharedThisBinding,
                    includeOwn: false,
                    includeInherited: true);
                if (mergedInherited is null)
                {
                    return null;
                }

                Append(mergedInherited);
            }
        }

        return combined is null ? Array.Empty<ConstructorType>() : combined;
    }

    internal IReadOnlyList<IndexSignatureType>? TryGetProvisionalIndexSignatures(
        IReadOnlyDictionary<string, TsType>? environment)
    {
        var sharedThisBinding = TryGetActiveThisBinding(environment);
        var ownLists = new List<IReadOnlyList<IndexSignatureType>>();
        var own = _resolver.TryGetProvisionalInterfaceOwnIndexSignatures(
            _declaration,
            environment,
            owner: this,
            sharedThisBinding: sharedThisBinding);
        if (own is null)
        {
            return null;
        }

        ownLists.Add(own);
        if (_mergedDeclarations is not null)
        {
            foreach (var merged in _mergedDeclarations)
            {
                var additional = merged.Resolver.TryGetProvisionalInterfaceOwnIndexSignatures(
                    merged.Declaration,
                    environment,
                    owner: this,
                    sharedThisBinding: sharedThisBinding);
                if (additional is null)
                {
                    return null;
                }

                ownLists.Add(additional);
            }
        }

        var inheritedLists = new List<IReadOnlyList<IndexSignatureType>>();
        var inherited = _resolver.TryGetProvisionalInheritedInterfaceIndexSignatures(
            _declaration,
            environment,
            owner: this,
            sharedThisBinding: sharedThisBinding);
        if (inherited is null)
        {
            return null;
        }

        inheritedLists.Add(inherited);
        if (_mergedDeclarations is not null)
        {
            foreach (var merged in _mergedDeclarations)
            {
                var additional = merged.Resolver.TryGetProvisionalInheritedInterfaceIndexSignatures(
                    merged.Declaration,
                    environment,
                    owner: this,
                    sharedThisBinding: sharedThisBinding);
                if (additional is null)
                {
                    return null;
                }

                inheritedLists.Add(additional);
            }
        }

        // Provenance: pinned typescript-go internal/checker/checker.go
        // resolveObjectTypeMembers places declared index infos before inherited ones and
        // skips an inherited key that an earlier declaration already supplied.
        var mergedIndexSignatures = new List<IndexSignatureType>(
            ownLists.Sum(static list => list.Count) + inheritedLists.Sum(static list => list.Count));
        void AppendDistinct(IReadOnlyList<IndexSignatureType> signatures)
        {
            for (var i = 0; i < signatures.Count; i++)
            {
                var signature = signatures[i];
                var hasIdenticalKey = false;
                for (var existingIndex = 0; existingIndex < mergedIndexSignatures.Count; existingIndex++)
                {
                    if (TypeRelations.AreIdentical(
                            mergedIndexSignatures[existingIndex].KeyType,
                            signature.KeyType))
                    {
                        hasIdenticalKey = true;
                        break;
                    }
                }

                if (!hasIdenticalKey)
                {
                    mergedIndexSignatures.Add(signature);
                }
            }
        }

        foreach (var list in ownLists)
        {
            AppendDistinct(list);
        }

        foreach (var list in inheritedLists)
        {
            AppendDistinct(list);
        }

        return mergedIndexSignatures;
    }

    internal IReadOnlyList<TsProperty>? TryGetProvisionalRelationProperties(
        IReadOnlyDictionary<string, TsType>? environment)
    {
        var sharedThisBinding = TryGetActiveThisBinding(environment);
        List<TsProperty>? declared = null;
        List<TsProperty>? inherited = null;
        static void MergeProperties(ref List<TsProperty>? target, IReadOnlyList<TsProperty> source)
        {
            foreach (var property in source)
            {
                target ??= [];
                var existingIndex = -1;
                for (var i = 0; i < target.Count; i++)
                {
                    if (target[i].Key == property.Key)
                    {
                        existingIndex = i;
                        break;
                    }
                }

                if (existingIndex < 0)
                {
                    target.Add(property);
                }
                else
                {
                    target[existingIndex] = property;
                }
            }
        }

        foreach (var (declaration, resolver) in AllDeclarations)
        {
            var part = resolver.TryGetProvisionalInterfaceRelationProperties(
                declaration,
                environment,
                owner: this,
                sharedThisBinding: sharedThisBinding);
            if (part is not { } properties)
            {
                continue;
            }

            MergeProperties(ref declared, properties.Declared);
            MergeProperties(ref inherited, properties.Inherited);
        }

        if (declared is null && inherited is null)
        {
            return null;
        }

        // Provenance: pinned typescript-go internal/checker/checker.go getNamedMembers
        // places explicit members of every merged declaration before inherited members.
        var combined = declared is null ? [] : new List<TsProperty>(declared);
        if (inherited is not null)
        {
            foreach (var property in inherited)
            {
                var alreadyDeclared = false;
                for (var i = 0; i < combined.Count; i++)
                {
                    if (combined[i].Key == property.Key)
                    {
                        alreadyDeclared = true;
                        break;
                    }
                }

                if (!alreadyDeclared)
                {
                    combined.Add(property);
                }
            }
        }

        return combined;
    }

    internal TsType? TryGetProvisionalKeyOfType(
        IReadOnlyDictionary<string, TsType>? environment,
        TypeResolver.InterfaceThisBinding? sharedThisBinding = null)
    {
        sharedThisBinding ??= TryGetActiveThisBinding(environment);
        List<TsType>? keys = null;
        foreach (var (declaration, resolver) in AllDeclarations)
        {
            var part = resolver.TryGetProvisionalInterfaceKeyOfType(
                declaration,
                environment,
                owner: this,
                sharedThisBinding: sharedThisBinding);
            if (part is null)
            {
                return null;
            }

            if (part.IsNever)
            {
                continue;
            }

            if (part is UnionType union)
            {
                (keys ??= []).AddRange(union.Types);
            }
            else
            {
                (keys ??= []).Add(part);
            }
        }

        return keys is null ? PrimitiveType.Never : new UnionType(keys);
    }

    private static TsProperty MergeProvisionalDeclaredProperties(TsProperty primary, TsProperty additional)
    {
        var primaryMembers = new ResolvedObjectMembers([primary], [], [], []);
        var additionalMembers = new ResolvedObjectMembers([additional], [], [], []);
        return MergeObjectMembers(primaryMembers, additionalMembers, preferLibraryTypes: false).Properties[0];
    }

    // Cross-file global namespace merges combine type parameter declarations in the
    // same way the pinned Go binder merges the interface symbol's member table. Keep
    // an effective parameter list for cases where declarations contribute different
    // parameter names (for example `interface Box<T>` plus `interface Box<U>`).
    internal IReadOnlyList<TypeParameterSyntax> EffectiveTypeParameters =>
        _effectiveTypeParameters ??= new EffectiveTypeParameterList(_declaration.TypeParameters, _resolver);

    internal void SetEffectiveTypeParameters(IReadOnlyList<TypeParameterSyntax> parameters)
    {
        _effectiveTypeParameters = parameters as EffectiveTypeParameterList ??
            new EffectiveTypeParameterList(parameters, _resolver);
        _type = null;
        _instances?.Clear();
    }

    internal IEnumerable<(InterfaceDeclarationSyntax Declaration, TypeResolver Resolver)> AllDeclarations
    {
        get
        {
            yield return (_declaration, _resolver);
            if (_mergedDeclarations is null)
            {
                yield break;
            }

            foreach (var merged in _mergedDeclarations)
            {
                yield return merged;
            }
        }
    }

    internal void AddMergedDeclaration(InterfaceDeclarationSyntax declaration, TypeResolver resolver)
    {
        if (ReferenceEquals(declaration, _declaration))
        {
            return;
        }

        if (_mergedDeclarations is not null)
        {
            for (var i = 0; i < _mergedDeclarations.Count; i++)
            {
                if (ReferenceEquals(_mergedDeclarations[i].Declaration, declaration))
                {
                    return;
                }
            }
        }

        (_mergedDeclarations ??= []).Add((declaration, resolver));
        UpdateEffectiveTypeParameters();
        _type = null;
        _instances?.Clear();
        _containsThisTypeSyntax = null;
    }

    private void UpdateEffectiveTypeParameters()
    {
        var declarations = AllDeclarations.ToList();

        if (declarations.Count <= 1)
        {
            _effectiveTypeParameters = null;
            return;
        }

        // Provenance: pinned typescript-go internal/checker/checker.go
        // appendLocalTypeParametersOfClassOrInterfaceOrTypeAlias appends parameters in
        // declaration order and only skips an already-seen parameter symbol name.
        var effectiveParameters = ComputeEffectiveTypeParameters(declarations);

        var matchesPrimary = effectiveParameters.Count == _declaration.TypeParameters.Count;
        for (var i = 0; matchesPrimary && i < effectiveParameters.Count; i++)
        {
            var effective = effectiveParameters[i];
            var primary = _declaration.TypeParameters[i];
            matchesPrimary = string.Equals(
                effective.Name.Value,
                primary.Name.Value,
                StringComparison.Ordinal) &&
                ReferenceEquals(effective.Constraint, primary.Constraint) &&
                ReferenceEquals(effective.Default, primary.Default);
        }

        _effectiveTypeParameters = matchesPrimary ? null : effectiveParameters;
    }

    internal static EffectiveTypeParameterList ComputeEffectiveTypeParameters(
        IEnumerable<(InterfaceDeclarationSyntax Declaration, TypeResolver Resolver)> declarations)
    {
        var merged = new List<(
            TypeParameterSyntax First,
            TypeResolver FirstResolver,
            TypeSyntax? Constraint,
            TypeResolver? ConstraintResolver,
            TypeParameterSyntax? ConstraintSource,
            TypeSyntax? Default,
            TypeResolver? DefaultResolver,
            TypeParameterSyntax? DefaultSource)>();
        foreach (var (declaration, resolver) in declarations)
        {
            foreach (var parameter in declaration.TypeParameters)
            {
                var existingIndex = merged.FindIndex(existing =>
                    string.Equals(existing.First.Name.Value, parameter.Name.Value, StringComparison.Ordinal));
                if (existingIndex < 0)
                {
                    merged.Add((
                        parameter,
                        resolver,
                        parameter.Constraint,
                        parameter.Constraint is null ? null : resolver,
                        parameter.Constraint is null ? null : parameter,
                        parameter.Default,
                        parameter.Default is null ? null : resolver,
                        parameter.Default is null ? null : parameter));
                    continue;
                }

                // Provenance: pinned typescript-go internal/checker/checker.go
                // getConstraintDeclaration / getResolvedTypeParameterDefault use the first
                // declaration of the merged parameter symbol that supplies each part.
                var existing = merged[existingIndex];
                if (existing.Constraint is null && parameter.Constraint is not null)
                {
                    existing.Constraint = parameter.Constraint;
                    existing.ConstraintResolver = resolver;
                    existing.ConstraintSource = parameter;
                }

                if (existing.Default is null && parameter.Default is not null)
                {
                    existing.Default = parameter.Default;
                    existing.DefaultResolver = resolver;
                    existing.DefaultSource = parameter;
                }

                merged[existingIndex] = existing;
            }
        }

        var effectiveParameters = new List<(
            TypeParameterSyntax Parameter,
            EffectiveTypeParameterSource Constraint,
            EffectiveTypeParameterSource Default)>(merged.Count);
        foreach (var (first,
                     firstResolver,
                     constraint,
                     constraintResolver,
                     constraintSource,
                     defaultType,
                     defaultResolver,
                     defaultSource) in merged)
        {
            var parameter = ReferenceEquals(constraint, first.Constraint) &&
                            ReferenceEquals(defaultType, first.Default)
                ? first
                : new TypeParameterSyntax(
                    first.Source,
                    first.Span,
                    first.Modifiers,
                    first.Name,
                    constraint,
                    defaultType);
            var firstSource = new EffectiveTypeParameterSource(first, firstResolver);
            var resolvedConstraintSource = constraintSource is null
                ? firstSource
                : new EffectiveTypeParameterSource(constraintSource, constraintResolver!);
            var resolvedDefaultSource = defaultSource is null
                ? firstSource
                : new EffectiveTypeParameterSource(defaultSource, defaultResolver!);
            effectiveParameters.Add((parameter, resolvedConstraintSource, resolvedDefaultSource));
        }

        return new EffectiveTypeParameterList(effectiveParameters);
    }

    public override TsType Type
    {
        get
        {
            if (_type is null)
            {
                var environment = _resolver.CreateTypeArgumentMap(EffectiveTypeParameters);
                _type = CreateObjectType(Name, environment);
                _type.GenericSymbol = this;
                var arguments = EffectiveTypeParameters
                    .Select(parameter => environment.TryGetValue(parameter.Name.Value, out var argument)
                        ? argument
                        : PrimitiveType.Unknown)
                    .ToArray();
                _type.InstantiationKeyIdentity = (this, Name, arguments);
            }

            return _type;
        }
    }

    public TsType Instantiate(IReadOnlyList<TsType> arguments)
    {
        var effectiveParameters = EffectiveTypeParameters;
        if (arguments.Count == 0)
        {
            if (effectiveParameters.Count > 0 &&
                effectiveParameters.All(static parameter =>
                    IsSafeDefaultType(parameter.Default)))
            {
                if (_instances is not null && _instances.TryGetValue(InstantiationKey.Empty, out var cachedDefault))
                {
                    return cachedDefault;
                }

                var activeDefaults = t_activeDefaultInstantiations ??=
                    new HashSet<InterfaceSymbol>(ReferenceEqualityComparer.Instance);
                if (!activeDefaults.Add(this))
                {
                    return Type;
                }

                try
                {
                    var defaultEnvironment = _resolver.CreateEnvironment(effectiveParameters, arguments, constraintOwner: this);
                    var defaultDisplayName = $"{Name}<{string.Join(", ", effectiveParameters.Select(parameter => defaultEnvironment.TryGetValue(parameter.Name.Value, out var argument) ? argument.DisplayName : parameter.Name.Value))}>";
                    var defaultInstance = CreateObjectType(defaultDisplayName, defaultEnvironment);
                    var defaultCanonicalArguments = CanonicalArguments(defaultEnvironment);
                    defaultInstance.GenericSymbol = this;
                    defaultInstance.GenericArguments = defaultCanonicalArguments;
                    defaultInstance.InstantiationKeyIdentity = (this, Name, defaultCanonicalArguments);
                    var instances = _instances ??= new Dictionary<InstantiationKey, ObjectType>();
                    instances[InstantiationKey.Empty] = defaultInstance;
                    instances.TryAdd(BuildInstantiationKey(defaultCanonicalArguments), defaultInstance);
                    InstantiationCacheMetrics.RecordInterfaceInsertion();
                    return defaultInstance;
                }
                finally
                {
                    activeDefaults.Remove(this);
                }
            }

            return Type;
        }

        IReadOnlyDictionary<string, TsType>? environment = null;
        TsType[] canonicalArguments;
        if (arguments.Count == effectiveParameters.Count)
        {
            canonicalArguments = arguments as TsType[] ?? arguments.ToArray();
            var key = BuildInstantiationKey(canonicalArguments);
            if (_instances is not null && _instances.TryGetValue(key, out var cached))
            {
                return cached;
            }

            ObjectType? provisional = null;
            try
            {
                environment = _resolver.CreateEnvironment(
                    effectiveParameters,
                    arguments,
                    initialEnvironment =>
                    {
                        var displayName = FormatArguments(Name, canonicalArguments);
                        provisional = CreateObjectType(displayName, initialEnvironment);
                        provisional.GenericSymbol = this;
                        provisional.GenericArguments = canonicalArguments;
                        provisional.InstantiationKeyIdentity = (this, Name, canonicalArguments);
                        (_instances ??= new Dictionary<InstantiationKey, ObjectType>())[key] = provisional;
                        InstantiationCacheMetrics.RecordInterfaceInsertion();
                    },
                    this);
                return provisional!;
            }
            catch
            {
                if (provisional is not null &&
                    _instances is not null &&
                    _instances.TryGetValue(key, out var cachedProvisional) &&
                    ReferenceEquals(cachedProvisional, provisional))
                {
                    _instances.Remove(key);
                }

                throw;
            }
        }

        environment = _resolver.CreateEnvironment(effectiveParameters, arguments, constraintOwner: this);
        canonicalArguments = CanonicalArguments(environment);

        var fallbackKey = BuildInstantiationKey(canonicalArguments);
        if (_instances is not null && _instances.TryGetValue(fallbackKey, out var fallbackCached))
        {
            return fallbackCached;
        }

        var fallbackDisplayName = FormatArguments(Name, canonicalArguments);
        var fallbackInstance = CreateObjectType(fallbackDisplayName, environment);
        fallbackInstance.GenericSymbol = this;
        fallbackInstance.GenericArguments = canonicalArguments;
        fallbackInstance.InstantiationKeyIdentity = (this, Name, canonicalArguments);
        (_instances ??= new Dictionary<InstantiationKey, ObjectType>())[fallbackKey] = fallbackInstance;
        InstantiationCacheMetrics.RecordInterfaceInsertion();
        return fallbackInstance;
    }

    private TsType[] CanonicalArguments(IReadOnlyDictionary<string, TsType> environment)
    {
        var parameters = EffectiveTypeParameters;
        var arguments = new TsType[parameters.Count];
        for (var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = environment.TryGetValue(parameters[i].Name.Value, out var argument)
                ? argument
                : PrimitiveType.Unknown;
        }

        return arguments;
    }

    internal static string FormatArguments(string name, IReadOnlyList<TsType> arguments)
    {
        if (arguments.Count == 0)
        {
            return name + "<>";
        }

        var builder = new System.Text.StringBuilder(name.Length + arguments.Count * 12 + 2);
        builder.Append(name);
        builder.Append('<');
        for (var i = 0; i < arguments.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            builder.Append(arguments[i].DisplayName);
        }

        builder.Append('>');
        return builder.ToString();
    }

    internal IReadOnlyList<TsType?> GetInstantiationConstraints(ObjectType instance)
    {
        var effectiveParameters = EffectiveTypeParameters;
        if (effectiveParameters.Count == 0 ||
            instance.GenericArguments is not { Count: > 0 } arguments ||
            arguments.Count != effectiveParameters.Count)
        {
            return [];
        }

        if (instance.TypeArguments is not TypeParameterEnvironment parameterEnvironment)
        {
            var resolvedEnvironment = _resolver.CreateEnvironment(
                effectiveParameters,
                arguments,
                constraintOwner: this) as TypeParameterEnvironment;
            if (resolvedEnvironment is null)
            {
                return [];
            }

            parameterEnvironment = resolvedEnvironment;
        }

        return effectiveParameters
            .Select(parameter => parameterEnvironment.DeclaredConstraints.TryGetValue(parameter.Name.Value, out var constraint)
                ? constraint
                : null)
            .ToArray();
    }

    private static bool IsSafeDefaultType(TypeSyntax? type, int depth = 0)
    {
        if (type is null || depth > 3)
        {
            return false;
        }

        return type switch
        {
            KeywordTypeSyntax or LiteralTypeSyntax => true,
            TypeReferenceSyntax reference =>
                reference.TypeArguments.Count == 0 || reference.TypeArguments.All(argument => IsSafeDefaultType(argument, depth + 1)),
            ArrayTypeSyntax array => IsSafeDefaultType(array.ElementType, depth + 1),
            TupleTypeSyntax tuple => tuple.Elements.All(element => IsSafeDefaultType(element, depth + 1)),
            TypeOperatorSyntax { Type: var inner } => IsSafeDefaultType(inner, depth + 1),
            UnionTypeSyntax union => union.Types.All(member => IsSafeDefaultType(member, depth + 1)),
            IntersectionTypeSyntax intersection => intersection.Types.All(member => IsSafeDefaultType(member, depth + 1)),
            ParenthesizedTypeSyntax parenthesized => IsSafeDefaultType(parenthesized.Type, depth + 1),
            _ => false,
        };
    }

    internal bool ContainsThisTypeSyntax
    {
        get
        {
            if (_containsThisTypeSyntax is { } cached)
            {
                return cached;
            }

            var contains = Checker.ContainsThisTypeSyntax(_declaration);
            if (!contains && _mergedDeclarations is not null)
            {
                foreach (var merged in _mergedDeclarations)
                {
                    if (Checker.ContainsThisTypeSyntax(merged.Declaration))
                    {
                        contains = true;
                        break;
                    }
                }
            }

            _containsThisTypeSyntax = contains;
            return contains;
        }
    }

    private bool NeedsPolymorphicThisBinding() => ContainsThisTypeSyntax;

    private ObjectType CreateObjectType(string displayName, IReadOnlyDictionary<string, TsType> environment)
    {
        var arrayElementType = _resolver.ResolveInterfaceArrayElementType(_declaration, environment);
        var result = new ObjectType(
            displayName,
            typeArguments: environment,
            arrayElementType: arrayElementType,
            isArrayDerived: arrayElementType is not null)
        {
            LazyInterfaceMemberResolver = this,
        };
        return result;
    }

    internal IObjectMemberResolver CreateObjectMemberResolver(ObjectType instance) =>
        new InterfaceObjectMemberResolver(this, instance);

    private sealed class InterfaceObjectMemberResolver(InterfaceSymbol owner, ObjectType instance)
        : IObjectMemberResolver
    {
        private readonly InterfaceSymbol _owner = owner;
        private readonly ObjectType _instance = instance;
        private ResolvedObjectMembers? _resolved;
        private TypeResolver.InterfaceThisBinding? _thisBinding;

        public IReadOnlyList<TsProperty> Properties => GetMembers().Properties;

        public IReadOnlyList<IndexSignatureType> IndexSignatures => GetMembers().IndexSignatures;

        public IReadOnlyList<FunctionType> CallSignatures => GetMembers().CallSignatures;

        public IReadOnlyList<ConstructorType> ConstructSignatures => GetMembers().ConstructSignatures;

        public IReadOnlyList<TsType> BaseTypes
        {
            get
            {
                var members = GetMembers();
                return members.IsProvisional
                    ? ProvisionalTypeList<TsType>.Instance
                    : members.ResolvedBaseTypes ?? [];
            }
        }

        public bool? HasDeclaredMembers
        {
            get
            {
                var members = GetMembers();
                return members.IsProvisional ? null : members.HasDeclaredMembers;
            }
        }

        public bool? ContainsPolymorphicThis
        {
            get
            {
                var members = GetMembers();
                return members.IsProvisional ? null : members.ContainsPolymorphicThis;
            }
        }

        private ResolvedObjectMembers GetMembers()
        {
            if (_resolved is not null)
            {
                return _resolved;
            }

            var environment = _instance.TypeArguments!;
            var displayName = _instance.Name!;
            if (_thisBinding is null && _owner.NeedsPolymorphicThisBinding())
            {
                _thisBinding = _owner._resolver.CreateInterfaceThisBinding(
                    _owner._declaration, environment, displayName, _owner);
                _owner.RegisterActiveThisBinding(environment, _thisBinding);
            }

            try
            {
                var members = _owner._resolver.ResolveInterfaceMembers(
                    _owner._declaration,
                    environment,
                    displayName,
                    owner: _owner,
                    sharedThisBinding: _thisBinding);
                if (members.IsProvisional)
                {
                    return members;
                }

                if (_thisBinding is null && members.ThisBinding is not null)
                {
                    _thisBinding = members.ThisBinding;
                    _owner.RegisterActiveThisBinding(environment, _thisBinding);
                }

                if (_owner._mergedDeclarations is not null)
                {
                    foreach (var merged in _owner._mergedDeclarations)
                    {
                        var additional = merged.Resolver.ResolveInterfaceMembers(
                            merged.Declaration,
                            environment,
                            displayName,
                            owner: _owner,
                            sharedThisBinding: _thisBinding);
                        if (additional.IsProvisional)
                        {
                            return additional;
                        }

                        if (_thisBinding is null && additional.ThisBinding is not null)
                        {
                            _thisBinding = additional.ThisBinding;
                            _owner.RegisterActiveThisBinding(environment, _thisBinding);
                        }

                        members = MergeObjectMembers(
                            members,
                            additional,
                            merged.Resolver.PreferLibraryTypes);
                    }
                }

                if (_thisBinding is not null)
                {
                    _thisBinding.Members.Properties = members.Properties;
                }

                _resolved = members;
                return _resolved;
            }
            finally
            {
                if (_thisBinding is not null)
                {
                    _owner.UnregisterActiveThisBinding(environment, _thisBinding);
                }
            }
        }
    }

    internal static ResolvedObjectMembers MergeObjectMembers(
        ResolvedObjectMembers primary,
        ResolvedObjectMembers additional,
        bool preferLibraryTypes,
        bool preferIncomingInherited = false)
    {
        var properties = new List<TsProperty>(primary.Properties);
        HashSet<TsPropertyKey>? ownPropertyKeys = null;
        if (primary.OwnPropertyKeys is not null || additional.OwnPropertyKeys is not null)
        {
            ownPropertyKeys = [];
            if (primary.OwnPropertyKeys is not null)
            {
                ownPropertyKeys.UnionWith(primary.OwnPropertyKeys);
            }

            if (additional.OwnPropertyKeys is not null)
            {
                ownPropertyKeys.UnionWith(additional.OwnPropertyKeys);
            }
        }

        foreach (var property in additional.Properties)
        {
            var existingIndex = properties.FindIndex(existing => existing.Key == property.Key);
            if (existingIndex < 0)
            {
                properties.Add(property);
                continue;
            }

            var existingProperty = properties[existingIndex];
            var existingIsOwn = primary.OwnPropertyKeys?.Contains(existingProperty.Key) == true;
            var incomingIsOwn = additional.OwnPropertyKeys?.Contains(property.Key) == true;
            if (incomingIsOwn && !existingIsOwn)
            {
                // An own member from a later merged interface declaration overrides a member
                // inherited from an earlier declaration's base interface (for example
                // NodeListOf<TNode>.[Symbol.iterator] overriding NodeList.[Symbol.iterator]).
                properties[existingIndex] = property;
                continue;
            }

            if (existingIsOwn && !incomingIsOwn)
            {
                // Provenance: pinned typescript-go internal/checker/checker.go
                // addInheritedMembers only imports a base member when the merged declared
                // member table has no entry for that name, regardless of declaration order.
                continue;
            }

            if (preferIncomingInherited && !existingIsOwn && !incomingIsOwn)
            {
                // A merged class+interface symbol resolves the class base types before the
                // interface base types, so a class-inherited property wins over an inherited
                // interface property even when the interface declaration appears first.
                properties[existingIndex] = property;
                continue;
            }

            var existingOverloads = TypeResolver.GetMethodOverloads(existingProperty.Type);
            var incomingOverloads = TypeResolver.GetMethodOverloads(property.Type);
            if (existingOverloads is not null &&
                incomingOverloads is not null &&
                (existingOverloads.Any(TypeResolver.HasTypePredicateSignature) ||
                 incomingOverloads.Any(TypeResolver.HasTypePredicateSignature) ||
                 TypeResolver.ShouldPreserveOverloadSet(existingOverloads, incomingOverloads)))
            {
                // Provenance: pinned typescript-go internal/checker/checker.go reorderCandidates
                // (9047-9094) inserts each later declaration parent group at the cutoff before
                // earlier groups. For own methods merged across bundled library interfaces
                // (for example Object.keys), place the incoming group first so overload
                // fallback observes the same declaration-group order as the pinned checker.
                IReadOnlyList<FunctionType> mergedOverloads = preferLibraryTypes && existingIsOwn && incomingIsOwn
                    ? [.. incomingOverloads, .. existingOverloads]
                    : [.. existingOverloads, .. incomingOverloads];
                properties[existingIndex] = property with
                {
                    Type = new ObjectType(
                        property.Name,
                        // Preserve declaration groups; OrderMergedOverloads only promotes
                        // collection-family signatures within bundled library merges.
                        callSignatures: TypeResolver.OrderMergedOverloads(
                            mergedOverloads,
                            promoteLibraryCollectionSlots: preferLibraryTypes))
                    {
                        IsSyntheticOverloadHolder = true,
                    },
                };
            }
            else
            {
                // Provenance: pinned typescript-go internal/checker/checker.go
                // mergeSymbol keeps the first declaration's ValueDeclaration for a
                // redeclared property and reports the later declaration separately.
                // Keep the existing property type when two own declarations conflict.
                continue;
            }
        }

        var primaryOwnIndexSignatures = primary.OwnIndexSignatures ?? primary.IndexSignatures;
        var additionalOwnIndexSignatures = additional.OwnIndexSignatures ?? additional.IndexSignatures;
        var mergedIndexSignatures = new List<IndexSignatureType>(
            primary.IndexSignatures.Count + additional.IndexSignatures.Count);
        void AppendDistinctIndexSignatures(IReadOnlyList<IndexSignatureType> signatures)
        {
            for (var i = 0; i < signatures.Count; i++)
            {
                var signature = signatures[i];
                var hasIdenticalKey = false;
                for (var existingIndex = 0; existingIndex < mergedIndexSignatures.Count; existingIndex++)
                {
                    if (TypeRelations.AreIdentical(mergedIndexSignatures[existingIndex].KeyType, signature.KeyType))
                    {
                        hasIdenticalKey = true;
                        break;
                    }
                }

                if (!hasIdenticalKey)
                {
                    mergedIndexSignatures.Add(signature);
                }
            }
        }

        static bool IsOwnIndexSignature(
            IReadOnlyList<IndexSignatureType> ownSignatures,
            IndexSignatureType signature)
        {
            for (var i = 0; i < ownSignatures.Count; i++)
            {
                if (ReferenceEquals(ownSignatures[i], signature))
                {
                    return true;
                }
            }

            return false;
        }

        // Provenance: pinned typescript-go internal/checker/checker.go
        // getIndexInfosOfIndexSymbol / resolveObjectTypeMembers keep declared index infos before
        // inherited ones and skip an inherited key that is already present.
        AppendDistinctIndexSignatures(primaryOwnIndexSignatures);
        AppendDistinctIndexSignatures(additionalOwnIndexSignatures);
        var primaryInherited = new List<IndexSignatureType>();
        if (primary.OwnIndexSignatures is not null)
        {
            for (var i = 0; i < primary.IndexSignatures.Count; i++)
            {
                if (!IsOwnIndexSignature(primaryOwnIndexSignatures, primary.IndexSignatures[i]))
                {
                    primaryInherited.Add(primary.IndexSignatures[i]);
                }
            }
        }

        var additionalInherited = new List<IndexSignatureType>();
        if (additional.OwnIndexSignatures is not null)
        {
            for (var i = 0; i < additional.IndexSignatures.Count; i++)
            {
                if (!IsOwnIndexSignature(additionalOwnIndexSignatures, additional.IndexSignatures[i]))
                {
                    additionalInherited.Add(additional.IndexSignatures[i]);
                }
            }
        }

        if (preferIncomingInherited)
        {
            AppendDistinctIndexSignatures(additionalInherited);
            AppendDistinctIndexSignatures(primaryInherited);
        }
        else
        {
            AppendDistinctIndexSignatures(primaryInherited);
            AppendDistinctIndexSignatures(additionalInherited);
        }

        return new ResolvedObjectMembers(
            properties,
            mergedIndexSignatures,
            // Provenance: pinned typescript-go internal/checker/checker.go reorderCandidates
            // inserts each later declaration parent group before earlier groups for top-level
            // call/construct signatures. Limit this to bundled-library merges until the full
            // subtype-first candidate selection exists; user declarations keep source order.
            preferLibraryTypes
                ? [.. additional.CallSignatures, .. primary.CallSignatures]
                : [.. primary.CallSignatures, .. additional.CallSignatures],
            preferLibraryTypes
                ? [.. additional.ConstructSignatures, .. primary.ConstructSignatures]
                : [.. primary.ConstructSignatures, .. additional.ConstructSignatures],
            OwnPropertyKeys: ownPropertyKeys,
            OwnIndexSignatures: [.. primaryOwnIndexSignatures, .. additionalOwnIndexSignatures],
            HasDeclaredMembers: primary.HasDeclaredMembers || additional.HasDeclaredMembers,
            ResolvedBaseTypes: primary.ResolvedBaseTypes is null
                ? additional.ResolvedBaseTypes
                : additional.ResolvedBaseTypes is null
                    ? primary.ResolvedBaseTypes
                    : [.. primary.ResolvedBaseTypes, .. additional.ResolvedBaseTypes],
            ContainsPolymorphicThis: primary.ContainsPolymorphicThis || additional.ContainsPolymorphicThis);
    }
}

public sealed class TypeAliasSymbol : TypeSymbol
{
    private readonly TypeResolver _resolver;
    private readonly TypeAliasDeclarationSyntax _declaration;
    private readonly bool _allowsReentrantInstantiation;
    private readonly bool _suppressesSpeculativeConditionalRecursion;

    internal readonly record struct ResolutionFrame(TypeAliasSymbol Alias, int DeferredBoundaryDepth);

    [ThreadStatic]
    private static HashSet<(TypeAliasSymbol Symbol, InstantiationKey ArgumentsKey)>? t_activeInstantiations;

    [ThreadStatic]
    private static List<ResolutionFrame>? t_resolutionStack;

    [ThreadStatic]
    private static int t_deferredBoundaryDepth;

    public TypeAliasSymbol(
        TypeAliasDeclarationSyntax declaration,
        TypeResolver resolver,
        IReadOnlyList<string>? namespacePath = null,
        string? externalModuleSpecifier = null)
        : base(declaration.Name.Value, declaration.Name.Span)
    {
        _declaration = declaration;
        _resolver = resolver;
        NamespacePath = namespacePath ?? [];
        ExternalModuleSpecifier = externalModuleSpecifier;
        _allowsReentrantInstantiation =
            declaration.Type is ConditionalTypeSyntax &&
            !TypeSyntaxReferencesName(declaration.Type, declaration.Name.Value);
        _suppressesSpeculativeConditionalRecursion =
            declaration.Type is ConditionalTypeSyntax conditional &&
            ContainsInferType(conditional.ExtendsType);
    }

    private static bool ContainsInferType(TypeSyntax type) => type switch
    {
        InferTypeSyntax => true,
        ParenthesizedTypeSyntax parenthesized => ContainsInferType(parenthesized.Type),
        ArrayTypeSyntax array => ContainsInferType(array.ElementType),
        TypeOperatorSyntax typeOperator => ContainsInferType(typeOperator.Type),
        RestTypeSyntax rest => ContainsInferType(rest.Type),
        OptionalTypeSyntax optional => ContainsInferType(optional.Type),
        NamedTupleMemberSyntax named => ContainsInferType(named.Type),
        TupleTypeSyntax tuple => tuple.Elements.Any(ContainsInferType),
        TypeReferenceSyntax reference => reference.TypeArguments.Any(ContainsInferType),
        UnionTypeSyntax union => union.Types.Any(ContainsInferType),
        IntersectionTypeSyntax intersection => intersection.Types.Any(ContainsInferType),
        _ => false,
    };

    public TypeAliasDeclarationSyntax Declaration => _declaration;

    internal IReadOnlyList<string> NamespacePath { get; }

    internal string? ExternalModuleSpecifier { get; }

    internal TypeResolver Resolver => _resolver;

    /// <summary>Checker-owned memoized type and instantiation state for this alias.</summary>
    public TypeAliasLinks Links { get; } = new();

    internal static IReadOnlyList<ResolutionFrame> ResolutionStack =>
        t_resolutionStack is null ? [] : t_resolutionStack;

    internal static void EnterDeferredBoundary() => t_deferredBoundaryDepth++;

    internal static void ExitDeferredBoundary()
    {
        if (t_deferredBoundaryDepth > 0)
        {
            t_deferredBoundaryDepth--;
        }
    }

    /// <summary>
    /// True when a deferred (lazily resolved) type position has been entered since
    /// <paramref name="alias"/> began resolving. In the pinned checker such positions do not
    /// resolve until the alias's declared type is complete, so a recursive reference back to the
    /// alias is legal rather than circular.
    /// </summary>
    internal static bool HasDeferredBoundarySince(TypeAliasSymbol alias)
    {
        var stack = t_resolutionStack;
        if (stack is null)
        {
            return false;
        }

        for (var i = stack.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(stack[i].Alias, alias))
            {
                return stack[i].DeferredBoundaryDepth < t_deferredBoundaryDepth;
            }
        }

        return false;
    }

    internal bool IsResolving => Links.IsResolving;

    internal bool IsCircular
    {
        get => Links.IsCircular;
        set => Links.IsCircular = value;
    }

    internal bool CircularityReported
    {
        get => Links.CircularityReported;
        set => Links.CircularityReported = value;
    }

    public override TsType Type
    {
        get
        {
            if (Links.DeclaredType is not null)
            {
                return Links.DeclaredType;
            }

            if (Links.IsResolving)
            {
                return new TypeAliasReference(this, []);
            }

            Links.IsResolving = true;
            var stack = t_resolutionStack ??= [];
            stack.Add(new ResolutionFrame(this, t_deferredBoundaryDepth));
            try
            {
                var environment = _resolver.CreateTypeArgumentMap(_declaration.TypeParameters);
                var resolved = _resolver.ResolveTypeAlias(_declaration, environment);
                if (_declaration.TypeParameters.Count == 0 &&
                    resolved is ConditionalType conditionalAlias &&
                    conditionalAlias.AliasDisplayName is null)
                {
                    conditionalAlias.AliasDisplayName = Name;
                    conditionalAlias.AliasNamespacePath = NamespacePath;
                    conditionalAlias.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                }
                else if (_declaration.TypeParameters.Count == 0 &&
                         resolved is InferenceConditionalType inferenceAlias &&
                         inferenceAlias.AliasDisplayName is null)
                {
                    inferenceAlias.AliasDisplayName = Name;
                    inferenceAlias.AliasNamespacePath = NamespacePath;
                    inferenceAlias.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                }
                else if (_declaration.TypeParameters.Count == 0 && _declaration.Type is not ConditionalTypeSyntax)
                {
                    if (resolved is ObjectType { Name: null, AliasDisplayName: null } objectType)
                    {
                        objectType.AliasDisplayName = Name;
                        objectType.AliasNamespacePath = NamespacePath;
                        objectType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    }
                    else if (resolved is MappedType { AliasDisplayName: null } mappedType)
                    {
                        mappedType.AliasDisplayName = Name;
                        mappedType.AliasNamespacePath = NamespacePath;
                        mappedType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    }
                    else if (resolved is UnionType { AliasDisplayName: null } unionType)
                    {
                        unionType.AliasDisplayName = Name;
                        unionType.AliasNamespacePath = NamespacePath;
                        unionType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    }
                    else if (resolved is IntersectionType { AliasDisplayName: null } intersectionType)
                    {
                        intersectionType.AliasDisplayName = Name;
                        intersectionType.AliasNamespacePath = NamespacePath;
                        intersectionType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    }
                    else if (resolved is FunctionType { AliasDisplayName: null } functionType)
                    {
                        functionType.AliasDisplayName = Name;
                        functionType.AliasNamespacePath = NamespacePath;
                        functionType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    }
                    else if (resolved is TupleType { AliasDisplayName: null } tupleType)
                    {
                        tupleType.AliasDisplayName = Name;
                        tupleType.AliasNamespacePath = NamespacePath;
                        tupleType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    }
                }

                Links.DeclaredType = resolved;
                return resolved;
            }
            finally
            {
                stack.RemoveAt(stack.Count - 1);
                Links.IsResolving = false;
            }
        }
    }

    /// <summary>
    /// Resolves a block-local, non-generic alias against the type environment of
    /// its use site. Unlike top-level aliases, local aliases declared inside a
    /// generic function or class capture the enclosing type parameters.
    /// </summary>
    internal TsType InstantiateInEnvironment(IReadOnlyDictionary<string, TsType> environment)
    {
        if (Links.IsResolving)
        {
            return new TypeAliasReference(this, []);
        }

        Links.IsResolving = true;
        var stack = t_resolutionStack ??= [];
        stack.Add(new ResolutionFrame(this, t_deferredBoundaryDepth));
        try
        {
            using var aliasInstantiationScope = TypeResolver.EnterAliasInstantiation();
            var resolved = _resolver.ResolveTypeAlias(_declaration, environment);
            if (resolved is ConditionalType conditionalInEnvironment &&
                conditionalInEnvironment.AliasDisplayName is null)
            {
                conditionalInEnvironment.AliasDisplayName = Name;
                conditionalInEnvironment.AliasNamespacePath = NamespacePath;
                conditionalInEnvironment.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
            }
            else if (resolved is InferenceConditionalType inferenceInEnvironment &&
                     inferenceInEnvironment.AliasDisplayName is null)
            {
                inferenceInEnvironment.AliasDisplayName = Name;
                inferenceInEnvironment.AliasNamespacePath = NamespacePath;
                inferenceInEnvironment.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
            }

            return resolved;
        }
        finally
        {
            stack.RemoveAt(stack.Count - 1);
            Links.IsResolving = false;
        }
    }

    public TsType Instantiate(IReadOnlyDictionary<string, TsType>? environment)
    {
        if (environment is null || environment.Count == 0)
        {
            return Type;
        }

        using var aliasInstantiationScope = TypeResolver.EnterAliasInstantiation();
        return _resolver.ResolveTypeAlias(_declaration, environment);
    }

    public TsType Instantiate(IReadOnlyList<TsType> arguments)
    {
        if (_declaration.TypeParameters.Count == 0)
        {
            return Type;
        }

        // Provenance: pinned typescript-go internal/checker/checker.go instantiateType /
        // getIndexedAccessType. Concrete indexed access in a type argument (for example the
        // `[-1, 0, 1, ...][Depth]` depth decrement in lib FlatArray) simplifies before the
        // alias environment is constructed; keeping the deferred wrapper here prevents the
        // recursive alias from reaching its literal depth.
        TsType[]? simplifiedArguments = null;
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument is not (IndexedAccessType or IntersectionAwareIndexedAccess))
            {
                continue;
            }

            var simplified = TypeRelations.Materialize(argument);
            if (!ReferenceEquals(simplified, argument) && simplified is not DeferredType)
            {
                simplifiedArguments ??= arguments.ToArray();
                simplifiedArguments[i] = simplified;
            }
        }

        if (simplifiedArguments is not null)
        {
            arguments = simplifiedArguments;
        }

        if (Links.IsResolving)
        {
            return new TypeAliasReference(this, arguments);
        }

        var active = t_activeInstantiations ??= [];
        var argumentsKey = BuildInstantiationKey(arguments);
        // Re-entering a simple non-recursive conditional alias with different arguments is
        // safe (for example `output<this>` inspecting a concrete type that mentions `output<T>`).
        // Structural/mapped aliases and self-referential conditionals retain the deferred
        // reference path so recursive transformations such as Flatten cannot expand eagerly.
        var allowsReentrantInstantiation = _allowsReentrantInstantiation;
        var activeKey = (this, argumentsKey);
        if (!active.Contains(activeKey) &&
            (allowsReentrantInstantiation || Links.InstantiationDepth == 0) &&
            Links.Instantiations is not null &&
            Links.Instantiations.TryGetValue(argumentsKey, out var cached))
        {
            return cached;
        }

        if (active.Contains(activeKey))
        {
            if (Links.ActiveRecursiveInstantiations is not null &&
                Links.ActiveRecursiveInstantiations.TryGetValue(argumentsKey, out var recursive))
            {
                return recursive;
            }

            if (!_resolver.TryReportCircularMappedProperty())
            {
                _resolver.ReportExcessiveInstantiation(
                    suppressForSpeculativeConditionalBranch: arguments.Any(static argument => ContainsInferPlaceholder(argument)));
            }

            return ErrorType.Instance;
        }

        if (!allowsReentrantInstantiation && Links.InstantiationDepth > 0)
        {
            return new TypeAliasReference(this, arguments);
        }

        const int MaxConcurrentInstantiationDepth = 16;
        if (allowsReentrantInstantiation && Links.InstantiationDepth >= MaxConcurrentInstantiationDepth)
        {
            _resolver.ReportExcessiveInstantiation();
            return ErrorType.Instance;
        }

        active.Add(activeKey);
        Links.InstantiationDepth++;
        RecursiveAliasInstantiation? recursiveSlot = null;
        if (IsStructuralRecursiveAlias(_declaration.Type) ||
            _declaration.Type is TypeReferenceSyntax &&
            !TypeSyntaxReferencesName(_declaration.Type, Name) ||
            _suppressesSpeculativeConditionalRecursion)
        {
            var displayName = $"{Name}<{string.Join(", ", arguments.Select(static argument => argument.DisplayName))}>";
            recursiveSlot = new RecursiveAliasInstantiation(displayName);
            (Links.ActiveRecursiveInstantiations ??= new Dictionary<InstantiationKey, RecursiveAliasInstantiation>())[argumentsKey] = recursiveSlot;
        }

        var stack = t_resolutionStack ??= [];
        stack.Add(new ResolutionFrame(this, t_deferredBoundaryDepth));
        try
        {
            using var aliasInstantiationScope = TypeResolver.EnterAliasInstantiation();
            var environment = _resolver.CreateEnvironment(_declaration.TypeParameters, arguments);
            var result = _resolver.ResolveTypeAlias(_declaration, environment);
            if (result is ConditionalType conditional &&
                _declaration.Type is ConditionalTypeSyntax conditionalSyntax &&
                GetNakedTypeParameterName(conditionalSyntax.CheckType) is { } distributiveParameterName)
            {
                var distributiveArgumentIndex = -1;
                for (var i = 0; i < _declaration.TypeParameters.Count; i++)
                {
                    if (_declaration.TypeParameters[i].Name.Value == distributiveParameterName)
                    {
                        distributiveArgumentIndex = i;
                        break;
                    }
                }

                if (distributiveArgumentIndex >= 0 && distributiveArgumentIndex < _declaration.TypeParameters.Count)
                {
                    conditional.DistributiveAlias = this;
                    conditional.DistributiveArguments = _declaration.TypeParameters
                        .Select(parameter => environment.TryGetValue(parameter.Name.Value, out var argument)
                            ? argument
                            : PrimitiveType.Unknown)
                        .ToArray();
                    conditional.DistributiveArgumentIndex = distributiveArgumentIndex;
                }
            }

            if (result is MappedType { AliasDisplayName: null } instantiatedMapped &&
                _declaration.TypeParameters.Count > 0 &&
                _declaration.Type is not ConditionalTypeSyntax &&
                KeepsAliasDisplayName(_declaration.Type))
            {
                instantiatedMapped.AliasDisplayName = $"{Name}<{string.Join(", ", _declaration.TypeParameters.Select(parameter => environment.TryGetValue(parameter.Name.Value, out var argument) ? argument.DisplayName : parameter.Name.Value))}>";
                instantiatedMapped.AliasNamespacePath = NamespacePath;
                instantiatedMapped.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                instantiatedMapped.AliasTypeArguments = arguments;
            }

            if (result is DeferredType)
            {
                var materialized = TypeRelations.MaterializeFresh(result);
                if (materialized is not DeferredType)
                {
                    if (result.AliasNamespacePath is { Count: > 0 } aliasNamespacePath)
                    {
                        materialized.AliasNamespacePath = aliasNamespacePath;
                    }

                    if (result.AliasExternalModuleSpecifier is { } aliasExternalModuleSpecifier)
                    {
                        materialized.AliasExternalModuleSpecifier = aliasExternalModuleSpecifier;
                    }

                    if (result.AliasTypeArguments is { } aliasTypeArguments)
                    {
                        materialized.AliasTypeArguments = aliasTypeArguments;
                    }

                    result = materialized;
                }
            }

            if (_declaration.Type is ConditionalTypeSyntax && _declaration.TypeParameters.Count > 0)
            {
                var aliasDisplayName = $"{Name}<{string.Join(", ", _declaration.TypeParameters.Select(parameter => environment.TryGetValue(parameter.Name.Value, out var argument) ? argument.DisplayName : parameter.Name.Value))}>";
                if (result is ConditionalType conditionalResult && conditionalResult.AliasDisplayName is null)
                {
                    conditionalResult.AliasDisplayName = aliasDisplayName;
                    conditionalResult.AliasNamespacePath = NamespacePath;
                    conditionalResult.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    conditionalResult.AliasTypeArguments = arguments;
                }
                else if (result is InferenceConditionalType inferenceResult && inferenceResult.AliasDisplayName is null)
                {
                    inferenceResult.AliasDisplayName = aliasDisplayName;
                    inferenceResult.AliasNamespacePath = NamespacePath;
                    inferenceResult.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    inferenceResult.AliasTypeArguments = arguments;
                }
            }

            if (result is ObjectType { GenericSymbol: null } aliasObject && _declaration.TypeParameters.Count > 0)
            {
                aliasObject.GenericSymbol = this;
                aliasObject.GenericArguments = _declaration.TypeParameters
                    .Select(parameter => environment.TryGetValue(parameter.Name.Value, out var argument) ? argument : PrimitiveType.Unknown)
                    .ToArray();
            }

            if (_declaration.TypeParameters.Count > 0 && _declaration.Type is not ConditionalTypeSyntax)
            {
                string? aliasDisplayName = null;
                string GetAliasDisplayName() => aliasDisplayName ??=
                    $"{Name}<{string.Join(", ", _declaration.TypeParameters.Select(parameter => environment.TryGetValue(parameter.Name.Value, out var argument) ? argument.DisplayName : parameter.Name.Value))}>";

                if (result is ObjectType { Name: null, AliasDisplayName: null } objectType && KeepsAliasDisplayName(_declaration.Type))
                {
                    objectType.AliasDisplayName = GetAliasDisplayName();
                    objectType.AliasNamespacePath = NamespacePath;
                    objectType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    objectType.AliasTypeArguments = arguments;
                }
                else if (result is MappedType { AliasDisplayName: null } mappedType && KeepsAliasDisplayName(_declaration.Type))
                {
                    mappedType.AliasDisplayName = GetAliasDisplayName();
                    mappedType.AliasNamespacePath = NamespacePath;
                    mappedType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    mappedType.AliasTypeArguments = arguments;
                }
                else if (result is UnionType { AliasDisplayName: null } unionType && KeepsAliasDisplayName(_declaration.Type))
                {
                    unionType.AliasDisplayName = GetAliasDisplayName();
                    unionType.AliasNamespacePath = NamespacePath;
                    unionType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    unionType.AliasTypeArguments = arguments;
                }
                else if (result is IntersectionType { AliasDisplayName: null } intersectionType && KeepsAliasDisplayName(_declaration.Type))
                {
                    intersectionType.AliasDisplayName = GetAliasDisplayName();
                    intersectionType.AliasNamespacePath = NamespacePath;
                    intersectionType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    intersectionType.AliasTypeArguments = arguments;
                }
                else if (result is FunctionType { AliasDisplayName: null } functionType && KeepsAliasDisplayName(_declaration.Type))
                {
                    functionType.AliasDisplayName = GetAliasDisplayName();
                    functionType.AliasNamespacePath = NamespacePath;
                    functionType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    functionType.AliasTypeArguments = arguments;
                }
                else if (result is TupleType { AliasDisplayName: null } tupleType && KeepsAliasDisplayName(_declaration.Type))
                {
                    tupleType.AliasDisplayName = GetAliasDisplayName();
                    tupleType.AliasNamespacePath = NamespacePath;
                    tupleType.AliasExternalModuleSpecifier = ExternalModuleSpecifier;
                    tupleType.AliasTypeArguments = arguments;
                }
            }

            recursiveSlot?.Resolve(result);
            Links.Instantiations ??= new Dictionary<InstantiationKey, TsType>();
            Links.Instantiations[argumentsKey] = result;
            InstantiationCacheMetrics.RecordAliasInsertion();
            return result;
        }
        finally
        {
            if (recursiveSlot is not null)
            {
                Links.ActiveRecursiveInstantiations?.Remove(argumentsKey);
            }

            stack.RemoveAt(stack.Count - 1);
            Links.InstantiationDepth--;
            active.Remove(activeKey);
        }
    }

    private static bool ContainsInferPlaceholder(TsType type, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        return type switch
        {
            InferTypePlaceholder => true,
            TypeAliasReference reference => reference.Arguments.Any(argument =>
                ContainsInferPlaceholder(argument, depth + 1)),
            UnionType union => union.Types.Any(member =>
                ContainsInferPlaceholder(member, depth + 1)),
            IntersectionType intersection => intersection.Types.Any(member =>
                ContainsInferPlaceholder(member, depth + 1)),
            _ => false,
        };
    }

    private static bool KeepsAliasDisplayName(TypeSyntax type)
    {
        while (type is ParenthesizedTypeSyntax parenthesized)
        {
            type = parenthesized.Type;
        }

        return type is not KeyOfTypeSyntax &&
            !(type is TypeOperatorSyntax { OperatorToken: SyntaxKind.KeyOfKeyword });
    }

    private static bool IsStructuralRecursiveAlias(TypeSyntax type)
    {
        while (type is ParenthesizedTypeSyntax parenthesized)
        {
            type = parenthesized.Type;
        }

        return type is ObjectTypeSyntax or UnionTypeSyntax or IntersectionTypeSyntax or
            TupleTypeSyntax or ArrayTypeSyntax or FunctionTypeSyntax;
    }

    private static bool TypeSyntaxReferencesName(TypeSyntax type, string name) => type switch
    {
        TypeReferenceSyntax reference =>
            reference.TypeName is IdentifierNameSyntax identifier && identifier.Value == name ||
            reference.TypeArguments.Any(argument => TypeSyntaxReferencesName(argument, name)),
        ArrayTypeSyntax array => TypeSyntaxReferencesName(array.ElementType, name),
        TupleTypeSyntax tuple => tuple.Elements.Any(element => TypeSyntaxReferencesName(element, name)),
        UnionTypeSyntax union => union.Types.Any(member => TypeSyntaxReferencesName(member, name)),
        IntersectionTypeSyntax intersection => intersection.Types.Any(member => TypeSyntaxReferencesName(member, name)),
        ParenthesizedTypeSyntax parenthesized => TypeSyntaxReferencesName(parenthesized.Type, name),
        ObjectTypeSyntax obj => obj.Members.Any(member => TypeElementReferencesName(member, name)),
        ConditionalTypeSyntax conditional =>
            TypeSyntaxReferencesName(conditional.CheckType, name) ||
            TypeSyntaxReferencesName(conditional.ExtendsType, name) ||
            TypeSyntaxReferencesName(conditional.TrueType, name) ||
            TypeSyntaxReferencesName(conditional.FalseType, name),
        InferTypeSyntax infer => infer.Constraint is not null && TypeSyntaxReferencesName(infer.Constraint, name),
        MappedTypeSyntax mapped =>
            TypeSyntaxReferencesName(mapped.Constraint, name) ||
            (mapped.NameType is not null && TypeSyntaxReferencesName(mapped.NameType, name)) ||
            (mapped.Type is not null && TypeSyntaxReferencesName(mapped.Type, name)),
        IndexedAccessTypeSyntax indexed =>
            TypeSyntaxReferencesName(indexed.ObjectType, name) ||
            TypeSyntaxReferencesName(indexed.IndexType, name),
        KeyOfTypeSyntax keyOf => TypeSyntaxReferencesName(keyOf.Type, name),
        TypeOperatorSyntax typeOperator => TypeSyntaxReferencesName(typeOperator.Type, name),
        TypeQuerySyntax typeQuery => typeQuery.TypeArguments.Any(argument => TypeSyntaxReferencesName(argument, name)),
        TypePredicateSyntax predicate => predicate.Type is not null && TypeSyntaxReferencesName(predicate.Type, name),
        FunctionTypeSyntax function =>
            function.TypeParameters.Any(parameter => TypeParameterReferencesName(parameter, name)) ||
            function.Parameters.Any(parameter => parameter.Type is not null && TypeSyntaxReferencesName(parameter.Type, name)) ||
            (function.ReturnType is not null && TypeSyntaxReferencesName(function.ReturnType, name)),
        RestTypeSyntax rest => TypeSyntaxReferencesName(rest.Type, name),
        OptionalTypeSyntax optional => TypeSyntaxReferencesName(optional.Type, name),
        NamedTupleMemberSyntax namedTuple => TypeSyntaxReferencesName(namedTuple.Type, name),
        ImportTypeSyntax importType =>
            TypeSyntaxReferencesName(importType.Argument, name) ||
            importType.TypeArguments.Any(argument => TypeSyntaxReferencesName(argument, name)),
        TemplateLiteralTypeSyntax template => template.Spans.Any(span => TypeSyntaxReferencesName(span.Type, name)),
        _ => false,
    };

    private static bool TypeElementReferencesName(TypeElementSyntax member, string name) => member switch
    {
        PropertySignatureSyntax property => property.Type is not null && TypeSyntaxReferencesName(property.Type, name),
        MethodSignatureSyntax method =>
            method.TypeParameters.Any(parameter => TypeParameterReferencesName(parameter, name)) ||
            method.Parameters.Any(parameter => parameter.Type is not null && TypeSyntaxReferencesName(parameter.Type, name)) ||
            (method.ReturnType is not null && TypeSyntaxReferencesName(method.ReturnType, name)),
        CallSignatureSyntax call =>
            call.TypeParameters.Any(parameter => TypeParameterReferencesName(parameter, name)) ||
            call.Parameters.Any(parameter => parameter.Type is not null && TypeSyntaxReferencesName(parameter.Type, name)) ||
            (call.ReturnType is not null && TypeSyntaxReferencesName(call.ReturnType, name)),
        ConstructSignatureSyntax construct =>
            construct.TypeParameters.Any(parameter => TypeParameterReferencesName(parameter, name)) ||
            construct.Parameters.Any(parameter => parameter.Type is not null && TypeSyntaxReferencesName(parameter.Type, name)) ||
            (construct.ReturnType is not null && TypeSyntaxReferencesName(construct.ReturnType, name)),
        IndexSignatureSyntax index =>
            TypeSyntaxReferencesName(index.KeyType, name) || TypeSyntaxReferencesName(index.ValueType, name),
        _ => false,
    };

    private static bool TypeParameterReferencesName(TypeParameterSyntax parameter, string name) =>
        (parameter.Constraint is not null && TypeSyntaxReferencesName(parameter.Constraint, name)) ||
        (parameter.Default is not null && TypeSyntaxReferencesName(parameter.Default, name));

    private static string? GetNakedTypeParameterName(TypeSyntax type)
    {
        while (type is ParenthesizedTypeSyntax parenthesized)
        {
            type = parenthesized.Type;
        }

        return type is TypeReferenceSyntax { TypeArguments.Count: 0 } reference
            ? reference.TypeName.Value
            : null;
    }
}

public sealed class ClassSymbol : TypeSymbol
{
    private readonly TypeResolver _resolver;
    private readonly ClassDeclarationSyntax _declaration;
    private List<(InterfaceDeclarationSyntax Declaration, TypeResolver Resolver, bool PrecedesClass)>? _mergedInterfaces;
    private Dictionary<InstantiationKey, ObjectType>? _instances;
    private ObjectType? _type;
    private bool? _containsThisTypeSyntax;

    public ClassSymbol(
        string name,
        ClassDeclarationSyntax declaration,
        TypeResolver resolver,
        IReadOnlyList<string>? namespacePath = null,
        string? externalModuleSpecifier = null)
        : base(name, declaration.Name?.Span ?? declaration.Span)
    {
        _declaration = declaration;
        _resolver = resolver;
        NamespacePath = namespacePath ?? [];
        ExternalModuleSpecifier = externalModuleSpecifier;
    }

    public ClassDeclarationSyntax Declaration => _declaration;

    internal IReadOnlyList<string> NamespacePath { get; }

    internal string? ExternalModuleSpecifier { get; }

    internal TypeResolver Resolver => _resolver;

    internal bool ContainsThisTypeSyntax
    {
        get
        {
            if (_containsThisTypeSyntax is { } cached)
            {
                return cached;
            }

            var contains = Checker.ContainsThisTypeSyntax(_declaration);
            if (!contains && _mergedInterfaces is not null)
            {
                foreach (var merged in _mergedInterfaces)
                {
                    if (Checker.ContainsThisTypeSyntax(merged.Declaration))
                    {
                        contains = true;
                        break;
                    }
                }
            }

            _containsThisTypeSyntax = contains;
            return contains;
        }
    }

    internal IEnumerable<InterfaceDeclarationSyntax> MergedInterfaceDeclarations =>
        _mergedInterfaces is null
            ? []
            : _mergedInterfaces.Select(static merged => merged.Declaration);

    internal IEnumerable<(InterfaceDeclarationSyntax Declaration, TypeResolver Resolver)> MergedInterfaces
    {
        get
        {
            if (_mergedInterfaces is null)
            {
                yield break;
            }

            foreach (var merged in _mergedInterfaces)
            {
                yield return (merged.Declaration, merged.Resolver);
            }
        }
    }

    internal IEnumerable<(InterfaceDeclarationSyntax Declaration, TypeResolver Resolver)> MergedInterfacesBeforeClass =>
        _mergedInterfaces is null
            ? []
            : _mergedInterfaces
                .Where(static merged => merged.PrecedesClass)
                .Select(static merged => (merged.Declaration, merged.Resolver));

    internal IEnumerable<(InterfaceDeclarationSyntax Declaration, TypeResolver Resolver)> MergedInterfacesAfterClass =>
        _mergedInterfaces is null
            ? []
            : _mergedInterfaces
                .Where(static merged => !merged.PrecedesClass)
                .Select(static merged => (merged.Declaration, merged.Resolver));

    internal void AddMergedInterface(InterfaceDeclarationSyntax declaration, TypeResolver resolver, bool precedesClass = false)
    {
        if (_mergedInterfaces is not null)
        {
            for (var i = 0; i < _mergedInterfaces.Count; i++)
            {
                if (ReferenceEquals(_mergedInterfaces[i].Declaration, declaration))
                {
                    return;
                }
            }
        }

        (_mergedInterfaces ??= []).Add((declaration, resolver, precedesClass));
        _type = null;
        _instances?.Clear();
        _containsThisTypeSyntax = null;
    }

    public override TsType Type => _type ??= CreateObjectType(Name, _resolver.CreateTypeArgumentMap(_declaration.TypeParameters));

    public TsType Instantiate(IReadOnlyList<TsType> arguments)
    {
        arguments = _resolver.CompleteClassTypeArguments(this, arguments);
        if (arguments.Count == 0)
        {
            return Type;
        }

        var key = BuildInstantiationKey(arguments);
        if (_instances is not null && _instances.TryGetValue(key, out var cached))
        {
            return cached;
        }

        ObjectType? provisional = null;
        try
        {
            _ = _resolver.CreateEnvironment(
                _declaration.TypeParameters,
                arguments,
                initialEnvironment =>
                {
                    var displayName = InterfaceSymbol.FormatArguments(Name, arguments);
                    provisional = CreateObjectType(displayName, initialEnvironment);
                    (_instances ??= new Dictionary<InstantiationKey, ObjectType>())[key] = provisional;
                },
                this);
            return provisional!;
        }
        catch
        {
            if (provisional is not null &&
                _instances is not null &&
                _instances.TryGetValue(key, out var cachedProvisional) &&
                ReferenceEquals(cachedProvisional, provisional))
            {
                _instances.Remove(key);
            }

            throw;
        }
    }

    private ObjectType CreateObjectType(string displayName, IReadOnlyDictionary<string, TsType> environment)
    {
        ResolvedObjectMembers? resolved = null;
        ResolvedObjectMembers GetMembers()
        {
            if (resolved is not null)
            {
                return resolved;
            }

            var members = _resolver.ResolveClassMembers(_declaration, environment);
            if (members.IsProvisional)
            {
                return members;
            }

            var classBaseTypes = members.ResolvedBaseTypes;
            var classBaseConstructable = members.HasConstructableClassBase;
            List<TsType>? mergedBaseTypes = null;
            if (_mergedInterfaces is not null)
            {
                ResolvedObjectMembers? precedingMembers = null;
                for (var i = 0; i < _mergedInterfaces.Count; i++)
                {
                    var merged = _mergedInterfaces[i];
                    if (!merged.PrecedesClass)
                    {
                        continue;
                    }

                    var additional = merged.Resolver.ResolveInterfaceMembers(merged.Declaration, environment);
                    if (additional.IsProvisional)
                    {
                        return additional;
                    }

                    if (additional.ResolvedBaseTypes is { Count: > 0 } additionalBaseTypes)
                    {
                        (mergedBaseTypes ??= []).AddRange(additionalBaseTypes);
                    }

                    precedingMembers = precedingMembers is null
                        ? additional
                        : InterfaceSymbol.MergeObjectMembers(precedingMembers, additional, merged.Resolver.PreferLibraryTypes);
                }

                if (precedingMembers is not null)
                {
                    // A class and its merged interfaces form one declared-member table. Merge
                    // those interfaces first when they precede the class so conflicting own
                    // properties keep the first declaration's type.
                    members = InterfaceSymbol.MergeObjectMembers(
                        precedingMembers,
                        members,
                        _resolver.PreferLibraryTypes,
                        preferIncomingInherited: true);
                }

                for (var i = 0; i < _mergedInterfaces.Count; i++)
                {
                    var merged = _mergedInterfaces[i];
                    if (merged.PrecedesClass)
                    {
                        continue;
                    }

                    var additional = merged.Resolver.ResolveInterfaceMembers(merged.Declaration, environment);
                    if (additional.IsProvisional)
                    {
                        return additional;
                    }

                    if (additional.ResolvedBaseTypes is { Count: > 0 } additionalBaseTypes)
                    {
                        (mergedBaseTypes ??= []).AddRange(additionalBaseTypes);
                    }

                    members = InterfaceSymbol.MergeObjectMembers(members, additional, merged.Resolver.PreferLibraryTypes);
                }

                members = members with { HasConstructableClassBase = classBaseConstructable };
            }

            if (classBaseTypes is not null || mergedBaseTypes is not null)
            {
                // Provenance: pinned typescript-go internal/checker/checker.go getBaseTypes.
                // A merged class/interface symbol resolves class bases first, followed by every
                // base contributed by its merged interface declarations in declaration order.
                var combinedBaseTypes = new List<TsType>(
                    (classBaseTypes?.Count ?? 0) + (mergedBaseTypes?.Count ?? 0));
                if (classBaseTypes is not null)
                {
                    combinedBaseTypes.AddRange(classBaseTypes);
                }

                if (mergedBaseTypes is not null)
                {
                    combinedBaseTypes.AddRange(mergedBaseTypes);
                }

                members = members with { ResolvedBaseTypes = combinedBaseTypes };
            }

            return resolved = members;
        }
        var arrayElementType = _resolver.ResolveClassArrayElementType(_declaration, environment);
        var objectType = new ObjectType(
            displayName,
            () => GetMembers().Properties,
            environment,
            arrayElementType: arrayElementType,
            isArrayDerived: arrayElementType is not null,
            callSignatureResolver: () => GetMembers().CallSignatures,
            constructSignatureResolver: () => GetMembers().ConstructSignatures,
            indexSignatureResolver: () => GetMembers().IndexSignatures,
            baseTypeResolver: () =>
            {
                var members = GetMembers();
                return members.IsProvisional
                    ? ProvisionalTypeList<TsType>.Instance
                    : members.ResolvedBaseTypes ?? [];
            },
            hasDeclaredMembersResolver: () =>
            {
                var members = GetMembers();
                return members.IsProvisional ? null : members.HasDeclaredMembers;
            },
            classBaseConstructableResolver: () =>
            {
                var members = GetMembers();
                return members.IsProvisional ? null : members.HasConstructableClassBase;
            });
        objectType.GenericSymbol = this;
        if (_declaration.TypeParameters.Count > 0)
        {
            objectType.GenericArguments = _declaration.TypeParameters
                .Select(parameter => environment.TryGetValue(parameter.Name.Value, out var argument) ? argument : PrimitiveType.Unknown)
                .ToArray();
        }
        return objectType;
    }
}

public sealed class EnumSymbol : TypeSymbol
{
    private readonly EnumDeclarationSyntax _declaration;
    private List<EnumDeclarationSyntax>? _mergedDeclarations;
    private EnumType? _type;

    internal TsType? ExpandedMemberType { get; set; }

    public EnumSymbol(
        EnumDeclarationSyntax declaration,
        IReadOnlyList<string>? namespacePath = null,
        string? externalModuleSpecifier = null)
        : base(declaration.Name.Value, declaration.Name.Span)
    {
        _declaration = declaration;
        NamespacePath = namespacePath ?? [];
        ExternalModuleSpecifier = externalModuleSpecifier;
    }

    public EnumDeclarationSyntax Declaration => _declaration;

    internal IReadOnlyList<string> NamespacePath { get; }

    internal string? ExternalModuleSpecifier { get; }

    internal IReadOnlyList<EnumDeclarationSyntax> AllDeclarations =>
        _mergedDeclarations is null
            ? [_declaration]
            : [_declaration, .. _mergedDeclarations];

    internal void AddMergedDeclaration(EnumDeclarationSyntax declaration)
    {
        if (ReferenceEquals(declaration, _declaration))
        {
            return;
        }

        if (_mergedDeclarations is not null)
        {
            for (var i = 0; i < _mergedDeclarations.Count; i++)
            {
                if (ReferenceEquals(_mergedDeclarations[i], declaration))
                {
                    return;
                }
            }
        }

        (_mergedDeclarations ??= []).Add(declaration);
        _type = null;
        ExpandedMemberType = null;
    }

    public override TsType Type => _type ??= BuildEnumType(AllDeclarations, NamespacePath, ExternalModuleSpecifier);

    internal void ReplaceDeclaredType(EnumType type)
    {
        _type = type;
        ExpandedMemberType = null;
    }

    private static EnumType BuildEnumType(
        IReadOnlyList<EnumDeclarationSyntax> declarations,
        IReadOnlyList<string> namespacePath,
        string? externalModuleSpecifier)
    {
        var members = new Dictionary<string, double>(StringComparer.Ordinal);
        var knownValues = new List<double>();
        var numericMemberNames = new Dictionary<double, string>();
        var numericMembers = new List<EnumNumericMember>();
        var hasUnknownValues = false;
        var hasStringValues = false;

        void RecordKnownNumericValue(double value, string memberName)
        {
            var alreadyKnown = false;
            for (var knownIndex = 0; knownIndex < knownValues.Count; knownIndex++)
            {
                if (Math.Abs(knownValues[knownIndex] - value) < double.Epsilon)
                {
                    alreadyKnown = true;
                    break;
                }
            }

            if (!alreadyKnown)
            {
                knownValues.Add(value);
            }

            numericMemberNames.TryAdd(value, memberName);
            numericMembers.Add(new EnumNumericMember(memberName, value));
        }

        for (var declarationIndex = 0; declarationIndex < declarations.Count; declarationIndex++)
        {
            var declaration = declarations[declarationIndex];
            double? nextValue = 0;
            var declarationMembers = declaration.Members;
            for (var memberIndex = 0; memberIndex < declarationMembers.Count; memberIndex++)
            {
                var member = declarationMembers[memberIndex];
                var name = GetEnumMemberName(member.Name);
                if (member.Initializer is null)
                {
                    if (nextValue is { } next)
                    {
                        members[name] = next;
                        RecordKnownNumericValue(next, name);
                        nextValue = next + 1;
                    }
                    else
                    {
                        hasUnknownValues = true;
                    }

                    continue;
                }

                if (member.Initializer is LiteralExpressionSyntax { Kind: SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral })
                {
                    hasStringValues = true;
                    nextValue = null;
                    continue;
                }

                if (TryEvaluateNumeric(member.Initializer, members, out var value))
                {
                    members[name] = value;
                    RecordKnownNumericValue(value, name);
                    nextValue = value + 1;
                }
                else
                {
                    hasUnknownValues = true;
                    nextValue = null;
                }
            }
        }

        return new EnumType(
            declarations[0].Name.Value,
            knownValues,
            hasUnknownValues,
            isNumeric: !hasStringValues,
            numericMemberNames: numericMemberNames.Count > 0 ? numericMemberNames : null,
            numericMembers: numericMembers.Count > 0 ? numericMembers : null,
            namespacePath: namespacePath,
            externalModuleSpecifier: externalModuleSpecifier);
    }

    private static string GetEnumMemberName(NameSyntax name)
    {
        if (name is LiteralNameSyntax { Kind: SyntaxKind.StringLiteral } literal)
        {
            var decoded = JsStringLiteralDecoder.DecodeQuoted(JsStringCodec.FromUtf16String(literal.Value));
            if (decoded.IsValid)
            {
                return decoded.Value;
            }
        }

        return name.Value;
    }

    private static bool TryEvaluateNumeric(ExpressionSyntax expression, IReadOnlyDictionary<string, double> members, out double value)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return TryEvaluateNumeric(parenthesized.Expression, members, out value);
            case LiteralExpressionSyntax literal when literal.Kind == SyntaxKind.NumericLiteralExpression && literal.Text is { } text:
                return TryParseEnumNumericLiteral(text, out value);
            case IdentifierExpressionSyntax identifier when members.TryGetValue(identifier.Value, out value):
                return true;
            case PrefixUnaryExpressionSyntax prefix when TryEvaluateNumeric(prefix.Operand, members, out var operand):
                switch (prefix.OperatorToken)
                {
                    case SyntaxKind.PlusToken:
                        value = operand;
                        return true;
                    case SyntaxKind.MinusToken:
                        value = -operand;
                        return true;
                    case SyntaxKind.TildeToken:
                        value = ~(long)operand;
                        return true;
                    default:
                        value = 0;
                        return false;
                }
            case BinaryExpressionSyntax binary when TryEvaluateNumeric(binary.Left, members, out var left) && TryEvaluateNumeric(binary.Right, members, out var right):
                switch (binary.OperatorToken)
                {
                    case SyntaxKind.PlusToken:
                        value = left + right;
                        return true;
                    case SyntaxKind.MinusToken:
                        value = left - right;
                        return true;
                    case SyntaxKind.AsteriskToken:
                        value = left * right;
                        return true;
                    case SyntaxKind.SlashToken:
                        value = left / right;
                        return true;
                    case SyntaxKind.PercentToken:
                        value = left % right;
                        return true;
                    case SyntaxKind.AsteriskAsteriskToken:
                        value = Math.Pow(left, right);
                        return true;
                    case SyntaxKind.LessThanLessThanToken:
                        value = (int)left << (int)right;
                        return true;
                    case SyntaxKind.GreaterThanGreaterThanToken:
                        value = (int)left >> (int)right;
                        return true;
                    case SyntaxKind.GreaterThanGreaterThanGreaterThanToken:
                        value = (uint)left >> (int)right;
                        return true;
                    case SyntaxKind.AmpersandToken:
                        value = (int)left & (int)right;
                        return true;
                    case SyntaxKind.BarToken:
                        value = (int)left | (int)right;
                        return true;
                    case SyntaxKind.CaretToken:
                        value = (int)left ^ (int)right;
                        return true;
                }

                break;
        }

        value = 0;
        return false;
    }

    private static bool TryParseEnumNumericLiteral(string text, out double value)
    {
        var normalized = text.Replace("_", string.Empty, StringComparison.Ordinal);
        if (normalized.Length > 2 && normalized[0] == '0' && normalized[1] is 'x' or 'X' or 'b' or 'B' or 'o' or 'O')
        {
            var radix = normalized[1] switch
            {
                'x' or 'X' => 16,
                'b' or 'B' => 2,
                _ => 8,
            };
            System.Numerics.BigInteger parsed = System.Numerics.BigInteger.Zero;
            for (var i = 2; i < normalized.Length; i++)
            {
                var digit = normalized[i] switch
                {
                    >= '0' and <= '9' => normalized[i] - '0',
                    >= 'a' and <= 'f' => normalized[i] - 'a' + 10,
                    >= 'A' and <= 'F' => normalized[i] - 'A' + 10,
                    _ => -1,
                };
                if (digit < 0 || digit >= radix)
                {
                    value = 0;
                    return false;
                }

                parsed = parsed * radix + digit;
            }

            value = (double)parsed;
            return true;
        }

        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}

internal sealed class LocalEnumMemberTypeSymbol(string name, TextSpan span, TsType type) : TypeSymbol(name, span)
{
    public override TsType Type { get; } = type;
}

public class ValueSymbol(string name, TextSpan span) : TsSymbol(name, span)
{
    private List<FunctionDeclarationSyntax>? _functionDeclarations;
    private List<EnumDeclarationSyntax>? _enumDeclarations;
    private List<ValueSymbol>? _mergedNamespaceValues;
    private List<TextSpan>? _additionalDeclarationSpans;
    private TsType? _widenedType;
    private TsType? _widenedTypeSource;

    /// <summary>
    /// Stable declaration identity for `unique symbol` bindings. Imported aliases copy this
    /// identity so a same-named declaration in another scope or module remains distinct.
    /// </summary>
    internal string? UniqueSymbolIdentity { get; set; }

    internal string? UniqueSymbolDisplayName { get; set; }

    /// <summary>Checker-owned caches and derived links, separated from declaration metadata.</summary>
    public ValueSymbolLinks Links { get; } = new();

    public TsType Type
    {
        get
        {
            var rawType = Links.ResolvedType;
            if (rawType is not (LiteralType or UnionType or ArrayType or TupleType or ObjectType))
            {
                return rawType;
            }

            if (ReferenceEquals(_widenedTypeSource, rawType))
            {
                return _widenedType!;
            }

            var widenedType = EnumLiteralWidening.WidenForValueSymbol(rawType, this);
            _widenedTypeSource = rawType;
            _widenedType = widenedType;
            return widenedType;
        }
        set
        {
            Links.ResolvedType = value;
            _widenedTypeSource = null;
            _widenedType = null;
        }
    }

    public SyntaxModifiers Modifiers { get; init; }

    public bool IsConst { get; init; }

    public SyntaxKind? DeclarationKind { get; init; }

    public bool IsFunction { get; set; }

    public VariableDeclarationSyntax? VariableDeclaration { get; init; }

    /// <summary>
    /// True for a simple parameter or catch binding with an explicit type annotation.
    /// Mirrors the explicit-annotation lookup used by assertion call-target flow in
    /// pinned typescript-go (getExplicitTypeOfSymbol).
    /// </summary>
    public bool HasExplicitTypeAnnotation { get; init; }

    public FunctionDeclarationSyntax? FunctionDeclaration { get; set; }

    public IReadOnlyList<FunctionDeclarationSyntax> FunctionDeclarations =>
        _functionDeclarations is not null
            ? _functionDeclarations
            : FunctionDeclaration is null ? [] : [FunctionDeclaration];

    internal void AddFunctionDeclaration(FunctionDeclarationSyntax declaration)
    {
        if (_functionDeclarations is null)
        {
            _functionDeclarations = [];
            if (FunctionDeclaration is not null)
            {
                _functionDeclarations.Add(FunctionDeclaration);
            }
        }

        _functionDeclarations.Add(declaration);
    }

    public ExpressionSyntax? ExportExpressionDeclaration { get; init; }

    public ClassDeclarationSyntax? ClassDeclaration { get; set; }

    public EnumDeclarationSyntax? EnumDeclaration { get; init; }

    public IReadOnlyList<EnumDeclarationSyntax> EnumDeclarations =>
        _enumDeclarations is not null
            ? _enumDeclarations
            : EnumDeclaration is null ? [] : [EnumDeclaration];

    internal void AddEnumDeclaration(EnumDeclarationSyntax declaration)
    {
        if (_enumDeclarations is null)
        {
            _enumDeclarations = [];
            if (EnumDeclaration is not null)
            {
                _enumDeclarations.Add(EnumDeclaration);
            }
        }

        if (!_enumDeclarations.Any(existing => ReferenceEquals(existing, declaration)))
        {
            _enumDeclarations.Add(declaration);
        }
    }

    public TypeSymbol? DeclarationTypeSymbol { get; set; }

    public bool IsTypeResolved
    {
        get => Links.IsTypeResolved;
        set => Links.IsTypeResolved = value;
    }

    internal Func<TsType>? DeferredTypeResolver
    {
        get => Links.DeferredTypeResolver;
        init
        {
            Links.DeferredTypeResolver = value;
            if (value is not null)
            {
                // Upstream newSymbolEx sets CheckFlagsDeferredType together with the
                // deferred symbol links used by getTypeOfSymbolWithDeferredType.
                CheckFlags |= CheckFlags.DeferredType;
            }
        }
    }

    /// <summary>
    /// A variable declared without a type annotation or initializer has an evolving any type.
    /// Top-level uses narrow from undefined; uses captured by nested functions report TS7005.
    /// </summary>
    internal bool IsEvolvingAny
    {
        get => Links.IsEvolvingAny;
        set => Links.IsEvolvingAny = value;
    }

    internal int ImplicitAnyDeclarationDepth
    {
        get => Links.ImplicitAnyDeclarationDepth;
        set => Links.ImplicitAnyDeclarationDepth = value;
    }

    internal bool ImplicitAnyDeclarationReported
    {
        get => Links.ImplicitAnyDeclarationReported;
        set => Links.ImplicitAnyDeclarationReported = value;
    }

    internal bool HasMergedNamespaces => _mergedNamespaceValues is { Count: > 0 };

    internal IReadOnlyList<ValueSymbol> MergedNamespaceValues =>
        _mergedNamespaceValues is null ? [] : _mergedNamespaceValues;

    internal IReadOnlyList<TextSpan> DeclarationSpans
    {
        get
        {
            if (_additionalDeclarationSpans is null || _additionalDeclarationSpans.Count == 0)
            {
                return [Span];
            }

            var spans = new List<TextSpan>(_additionalDeclarationSpans.Count + 1) { Span };
            spans.AddRange(_additionalDeclarationSpans);
            spans.Sort(static (left, right) => left.Start.CompareTo(right.Start));
            return spans;
        }
    }

    internal void AddDeclarationSpan(TextSpan span)
    {
        if (span == Span)
        {
            return;
        }

        _additionalDeclarationSpans ??= [];
        if (!_additionalDeclarationSpans.Contains(span))
        {
            _additionalDeclarationSpans.Add(span);
        }
    }

    internal void AddMergedValueDeclaration(ValueSymbol incoming, TextSpan? incomingSpan = null)
    {
        AddDeclarationSpan(incomingSpan ?? incoming.Span);
        foreach (var span in incoming.DeclarationSpans)
        {
            AddDeclarationSpan(span);
        }
    }

    internal void AbsorbMergedNamespacesFrom(ValueSymbol incoming)
    {
        foreach (var namespaceSymbol in incoming.MergedNamespaceValues)
        {
            AddMergedNamespaceValue(namespaceSymbol);
        }
    }

    internal void MergeFunctionDeclarationsFrom(ValueSymbol incoming)
    {
        if (!incoming.IsFunction && incoming.FunctionDeclarations.Count == 0)
        {
            return;
        }

        IsFunction = true;
        foreach (var declaration in incoming.FunctionDeclarations)
        {
            if (FunctionDeclaration is null)
            {
                FunctionDeclaration = declaration;
                continue;
            }

            if (!FunctionDeclarations.Any(existing => ReferenceEquals(existing, declaration)))
            {
                AddFunctionDeclaration(declaration);
            }
        }
    }

    internal static bool IsNamespaceValueSymbol(ValueSymbol symbol) =>
        symbol.IsTypeResolved &&
        symbol.FunctionDeclaration is null &&
        symbol.VariableDeclaration is null &&
        symbol.ClassDeclaration is null &&
        symbol.EnumDeclaration is null &&
        symbol.Type is ObjectType { Name: not null } objectType &&
        objectType.Name == symbol.Name;

    internal void AddMergedNamespaceValue(ValueSymbol namespaceSymbol)
    {
        if (ReferenceEquals(this, namespaceSymbol))
        {
            return;
        }

        _mergedNamespaceValues ??= [];
        if (!_mergedNamespaceValues.Any(existing => ReferenceEquals(existing, namespaceSymbol)))
        {
            _mergedNamespaceValues.Add(namespaceSymbol);
        }
    }

    internal TsType ApplyMergedNamespaces(TsType type)
    {
        if (_mergedNamespaceValues is null || _mergedNamespaceValues.Count == 0)
        {
            return type;
        }

        var combined = type;
        foreach (var namespaceSymbol in _mergedNamespaceValues)
        {
            var mergedType = TypeRelations.Materialize(namespaceSymbol.Type);
            if (mergedType is ModuleNamespaceType moduleNamespace)
            {
                mergedType = new ObjectType(
                    namespaceSymbol.Name,
                    () => moduleNamespace.Target.GetNamespaceRuntimePropertiesIncludingMerged());
            }

            if (mergedType is not ObjectType namespaceObject)
            {
                continue;
            }

            combined = combined switch
            {
                FunctionType function => new ObjectType(
                    namespaceObject.Name,
                    () => namespaceObject.Properties,
                    indexValueType: namespaceObject.IndexValueType,
                    constructSignatures: namespaceObject.ConstructSignatures,
                    callSignatures: [function],
                    indexSignatures: namespaceObject.IndexSignatures),
                ObjectType objectType => CombineWithObject(objectType, namespaceObject),
                IntersectionType intersection => new IntersectionType([.. intersection.Types, namespaceObject]),
                _ => new IntersectionType([combined, namespaceObject]),
            };
        }

        return combined;
    }

    private static ObjectType CombineWithObject(ObjectType left, ObjectType right) =>
        new(
            left.Name ?? right.Name,
            () =>
            {
                var properties = new List<TsProperty>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in left.Properties.Concat(right.Properties))
                {
                    if (seen.Add(property.Name))
                    {
                        properties.Add(property);
                    }
                }

                return properties;
            },
            typeArguments: left.TypeArguments ?? right.TypeArguments,
            indexValueType: left.IndexValueType ?? right.IndexValueType,
            constructSignatures: left.ConstructSignatures.Concat(right.ConstructSignatures).ToArray(),
            callSignatures: left.CallSignatures.Concat(right.CallSignatures).ToArray(),
            arrayElementType: left.ArrayElementType ?? right.ArrayElementType,
            isArrayDerived: left.IsArrayDerived || right.IsArrayDerived,
            aliasDisplayName: left.AliasDisplayName ?? right.AliasDisplayName,
            indexSignatures: left.IndexSignatures.Concat(right.IndexSignatures).ToArray())
        {
            IsClassConstructorValue = left.IsClassConstructorValue || right.IsClassConstructorValue,
        };
}
