using System.Collections.Immutable;
using System.Numerics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;
using TypeScriptCS.StringUtil;

namespace TypeScriptCS.Semantic;

internal sealed class NamespaceScope(string name)
{
    public string Name { get; } = name;

    public NamespaceScope? Parent { get; init; }

    // For a namespace block scope, this links to the block scope that lexically
    // contains the namespace declaration (if any). Parent remains the merged
    // namespace export scope for the same namespace path.
    public NamespaceScope? BlockParent { get; init; }

    public bool IsBlockScope { get; init; }

    public IReadOnlyList<string>? AliasTargetPath { get; init; }

    public Dictionary<string, TypeSymbol> Types { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, ValueSymbol> Values { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, NamespaceScope> Namespaces { get; } = new(StringComparer.Ordinal);

    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    // internal/binder/binder.go declareModuleMember separates namespace locals from exports,
    // and internal/checker/checker.go resolveQualifiedName consults getExportsOfSymbol. Keep
    // all declarations in Types/Values for lexical lookup in the declaring namespace, while
    // these tables gate qualified access with the namespace's exported members.
    public Dictionary<string, TypeSymbol> ExportedTypes { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, ValueSymbol> ExportedValues { get; } = new(StringComparer.Ordinal);

    public HashSet<string> ExportedNamespaces { get; } = new(StringComparer.Ordinal);

    // Provenance: pinned typescript-go internal/binder/binder.go declareSymbolEx creates a
    // new symbol for a conflicting declaration and replaces the symbol table entry. Pure
    // instantiated namespace declarations stay outside Values until they merge with a value
    // declaration, preserving the checker's nested-namespace local placeholder behavior.
    public Dictionary<string, ValueSymbol> NamespaceValueDeclarations { get; } = new(StringComparer.Ordinal);
}

internal readonly record struct NamespaceValueMergeResult(
    bool IsConflict,
    bool ReplaceExisting,
    int ConflictCode);

/// <summary>
/// Shared type-space conflict diagnostics used by module binding and namespace member binding.
/// </summary>
internal static class NamespaceTypeConflictReporter
{
    // Provenance: pinned typescript-go internal/binder/binder.go declareSymbolEx reports
    // incompatible declarations on every declaration already attached to the table symbol
    // and on the incoming declaration, using the block-scoped-variable or enum message rules.
    internal static void ReportConflict(
        DiagnosticBag diagnostics,
        SourceText source,
        TypeSymbol existing,
        TypeSymbol incoming,
        TextSpan incomingSpan,
        int code)
    {
        var message = code switch
        {
            2567 => DiagnosticMessages.Format(2567),
            2395 => DiagnosticMessages.Format(2395, incoming.Name),
            2451 => DiagnosticMessages.Format(2451, incoming.Name),
            _ => DiagnosticMessages.Format(2300, incoming.Name),
        };
        foreach (var span in GetDeclarationSpans(existing).Distinct().OrderBy(static span => span.Start))
        {
            diagnostics.ReportError(source, span, code, message);
        }

        diagnostics.ReportError(source, incomingSpan, code, message);
    }

    internal static int GetConflictCode(SymbolFlags existingFlags, SymbolFlags incomingFlags)
    {
        if (existingFlags.HasAny(SymbolFlags.Enum) || incomingFlags.HasAny(SymbolFlags.Enum))
        {
            return 2567;
        }

        return existingFlags.IsBlockScopedVariable() ? 2451 : 2300;
    }

    internal static int GetLocalExportConflictCode(SymbolFlags existingFlags) =>
        existingFlags.HasAny(SymbolFlags.Enum)
            ? 2567
            : existingFlags.IsBlockScopedVariable()
                ? 2451
                : 2300;

    private static IEnumerable<TextSpan> GetDeclarationSpans(TypeSymbol symbol) => symbol switch
    {
        InterfaceSymbol interfaceSymbol => interfaceSymbol.AllDeclarations.Select(static declaration => declaration.Declaration.Name.Span),
        ClassSymbol classSymbol => [classSymbol.Span, .. classSymbol.MergedInterfaceDeclarations.Select(static declaration => declaration.Name.Span)],
        EnumSymbol enumSymbol => enumSymbol.AllDeclarations.Select(static declaration => declaration.Name.Span),
        _ => [symbol.Span],
    };
}

/// <summary>
/// Shared value-space merge used by top-level module binding and namespace member binding.
/// The C# model splits declarations into separate type and value symbols, while the pinned
/// binder keeps both meanings on one symbol table entry. These branches preserve the
/// observable symbol/declaration lists and duplicate diagnostics for the value portion.
/// </summary>
internal static class NamespaceValueMerger
{
    internal static bool ContainsMergedValue(ValueSymbol container, ValueSymbol candidate) =>
        ContainsMergedValueCore(
            container,
            candidate,
            new HashSet<ValueSymbol>(ReferenceEqualityComparer.Instance));

    private static bool ContainsMergedValueCore(
        ValueSymbol container,
        ValueSymbol candidate,
        HashSet<ValueSymbol> visited)
    {
        if (!visited.Add(container))
        {
            return false;
        }

        if (ReferenceEquals(container, candidate))
        {
            return true;
        }

        if (candidate.ClassDeclaration is { } candidateClass &&
            ReferenceEquals(container.ClassDeclaration, candidateClass))
        {
            return true;
        }

        if (candidate.VariableDeclaration is { } candidateVariable &&
            ReferenceEquals(container.VariableDeclaration, candidateVariable))
        {
            return true;
        }

        foreach (var candidateEnum in candidate.EnumDeclarations)
        {
            if (container.EnumDeclarations.Any(existing => ReferenceEquals(existing, candidateEnum)))
            {
                return true;
            }
        }

        foreach (var candidateFunction in candidate.FunctionDeclarations)
        {
            if (container.FunctionDeclarations.Any(existing => ReferenceEquals(existing, candidateFunction)))
            {
                return true;
            }
        }

        foreach (var mergedNamespace in container.MergedNamespaceValues)
        {
            if (ContainsMergedValueCore(mergedNamespace, candidate, visited))
            {
                return true;
            }
        }

        return false;
    }

    // Provenance: pinned typescript-go internal/binder/binder.go declareSymbolEx and
    // addDeclarationToSymbol, internal/ast/symbolflags.go FunctionScopedVariableExcludes /
    // BlockScopedVariableExcludes / FunctionExcludes / ClassExcludes / RegularEnumExcludes /
    // ConstEnumExcludes / ValueModuleExcludes, and internal/checker/checker.go
    // checkFunctionOrConstructorSymbolWorker. Mirrors ModuleBinder.RegisterValue.
    internal static NamespaceValueMergeResult Merge(
        ValueSymbol existing,
        ValueSymbol incoming,
        TextSpan incomingSpan,
        bool existingIsNamespace,
        bool incomingIsNamespace)
    {
        if (ReferenceEquals(existing, incoming))
        {
            existing.AddDeclarationSpan(incomingSpan);
            return new NamespaceValueMergeResult(false, false, 0);
        }

        var existingFlags = SymbolFlagsAdapter.GetFlags(existing);
        var incomingFlags = SymbolFlagsAdapter.GetFlags(incoming);
        if (!SymbolFlagsAdapter.CanMerge(existingFlags, incomingFlags))
        {
            return new NamespaceValueMergeResult(
                IsConflict: true,
                ReplaceExisting: true,
                ConflictCode: GetConflictCode(existingFlags, incomingFlags));
        }

        if (existingFlags.IsEnum() && incomingFlags.IsEnum())
        {
            if (incoming.EnumDeclaration is not null)
            {
                existing.AddEnumDeclaration(incoming.EnumDeclaration);
            }

            existing.AddMergedValueDeclaration(incoming, incomingSpan);
            return new NamespaceValueMergeResult(false, false, 0);
        }

        if (existing.IsFunction && existing.FunctionDeclaration is not null &&
            incoming.IsFunction && incoming.FunctionDeclaration is not null)
        {
            existing.AddFunctionDeclaration(incoming.FunctionDeclaration);
            existing.AddMergedValueDeclaration(incoming, incomingSpan);
            if (existing.FunctionDeclaration.Body is null && incoming.FunctionDeclaration.Body is not null)
            {
                existing.FunctionDeclaration = incoming.FunctionDeclaration;
            }

            return new NamespaceValueMergeResult(false, false, 0);
        }

        if (existingFlags.IsFunctionScopedVariable() && incomingFlags.IsFunctionScopedVariable())
        {
            existing.AddMergedValueDeclaration(incoming, incomingSpan);
            return new NamespaceValueMergeResult(false, false, 0);
        }

        if (existingFlags.IsClass() && incomingFlags.IsFunction())
        {
            existing.MergeFunctionDeclarationsFrom(incoming);
            existing.AddMergedValueDeclaration(incoming, incomingSpan);
            return new NamespaceValueMergeResult(false, false, 0);
        }

        if (existingFlags.IsFunction() && incomingFlags.IsClass())
        {
            incoming.MergeFunctionDeclarationsFrom(existing);
            incoming.AbsorbMergedNamespacesFrom(existing);
            incoming.AddMergedValueDeclaration(existing);
            return new NamespaceValueMergeResult(false, true, 0);
        }

        if (existingIsNamespace && !incomingIsNamespace)
        {
            incoming.AddMergedValueDeclaration(existing);
            incoming.AddMergedNamespaceValue(existing);
            return new NamespaceValueMergeResult(false, true, 0);
        }

        if (incomingIsNamespace)
        {
            existing.AddMergedNamespaceValue(incoming);
            existing.AddMergedValueDeclaration(incoming, incomingSpan);
            return new NamespaceValueMergeResult(false, false, 0);
        }

        // The exclusion masks permit the pair but the split value model has no representation
        // for it; preserve the duplicate diagnostic, matching ModuleBinder.RegisterValue.
        return new NamespaceValueMergeResult(
            IsConflict: true,
            ReplaceExisting: true,
            ConflictCode: GetConflictCode(existingFlags, incomingFlags));
    }

    internal static int GetConflictCode(SymbolFlags existingFlags, SymbolFlags incomingFlags)
    {
        if (existingFlags.HasAny(SymbolFlags.Enum) || incomingFlags.HasAny(SymbolFlags.Enum))
        {
            return 2567;
        }

        return existingFlags.IsBlockScopedVariable() ? 2451 : 2300;
    }

    internal static void ReportConflict(
        DiagnosticBag diagnostics,
        SourceText source,
        ValueSymbol existing,
        ValueSymbol incoming,
        TextSpan incomingSpan,
        int code)
    {
        var message = code switch
        {
            2567 => DiagnosticMessages.Format(2567),
            2451 => DiagnosticMessages.Format(2451, incoming.Name),
            _ => DiagnosticMessages.Format(2300, incoming.Name),
        };
        foreach (var span in existing.DeclarationSpans.Distinct().OrderBy(static span => span.Start))
        {
            diagnostics.ReportError(source, span, code, message);
        }

        diagnostics.ReportError(source, incomingSpan, code, message);
    }
}

internal sealed record ResolvedObjectMembers(
    IReadOnlyList<TsProperty> Properties,
    IReadOnlyList<IndexSignatureType> IndexSignatures,
    IReadOnlyList<FunctionType> CallSignatures,
    IReadOnlyList<ConstructorType> ConstructSignatures,
    bool IsProvisional = false,
    IReadOnlySet<TsPropertyKey>? OwnPropertyKeys = null,
    IReadOnlyList<IndexSignatureType>? OwnIndexSignatures = null,
    bool HasDeclaredMembers = false,
    IReadOnlyList<TsType>? ResolvedBaseTypes = null,
    bool HasConstructableClassBase = false,
    TypeResolver.InterfaceThisBinding? ThisBinding = null,
    bool ContainsPolymorphicThis = false)
{
    public static readonly ResolvedObjectMembers Empty = new([], [], [], []);

    // Recursive lookups return a marker that ObjectType and InterfaceSymbol must not memoize.
    // A later lookup after the active declaration finishes can produce the real member set.
    public static readonly ResolvedObjectMembers Provisional = new(
        ProvisionalTypeList<TsProperty>.Instance,
        ProvisionalTypeList<IndexSignatureType>.Instance,
        ProvisionalTypeList<FunctionType>.Instance,
        ProvisionalTypeList<ConstructorType>.Instance,
        IsProvisional: true);
}

internal sealed class ProvisionalTypeList<T> : IReadOnlyList<T>
{
    public static readonly ProvisionalTypeList<T> Instance = new();

    private ProvisionalTypeList()
    {
    }

    public int Count => 0;

    public T this[int index] => throw new ArgumentOutOfRangeException(nameof(index));

    public IEnumerator<T> GetEnumerator() => Enumerable.Empty<T>().GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class TypeParameterEnvironment : Dictionary<string, TsType>
{
    public IReadOnlyDictionary<string, TsType> DeclaredConstraints { get; }

    public IReadOnlyList<TypeParameterSyntax>? Owner { get; }

    public TypeParameterEnvironment(
        Dictionary<string, TsType> values,
        IReadOnlyDictionary<string, TsType> constraints,
        IReadOnlyList<TypeParameterSyntax>? owner = null)
        : base(values, StringComparer.Ordinal)
    {
        DeclaredConstraints = constraints;
        Owner = owner;
    }

    public TypeParameterEnvironment(
        IReadOnlyDictionary<string, TsType> constraints,
        IReadOnlyList<TypeParameterSyntax>? owner,
        int capacity)
        : base(capacity, StringComparer.Ordinal)
    {
        DeclaredConstraints = constraints;
        Owner = owner;
    }
}

internal sealed class SignatureTypeParameterEnvironment(
    IReadOnlyDictionary<string, TsType> values,
    IReadOnlyList<TypeParameterSyntax> owner) : IReadOnlyDictionary<string, TsType>
{
    public IReadOnlyList<TypeParameterSyntax> Owner { get; } = owner;

    public TsType this[string key] => values[key];

    public IEnumerable<string> Keys => values.Keys;

    public IEnumerable<TsType> Values => values.Values;

    public int Count => values.Count;

    public bool ContainsKey(string key) => values.ContainsKey(key);

    public bool TryGetValue(string key, out TsType value) => values.TryGetValue(key, out value!);

    public IEnumerator<KeyValuePair<string, TsType>> GetEnumerator() => values.GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

internal static class TypeSubstitutionHelpers
{
    private sealed class TypeIdentityComparer : IEqualityComparer<TsType>
    {
        public static readonly TypeIdentityComparer Instance = new();

        public bool Equals(TsType? left, TsType? right) => ReferenceEquals(left, right);

        public int GetHashCode(TsType type) => type.EnsureIdentityHashCode();
    }

    private static bool MatchesNamedType(string objectName, string name) =>
        objectName.StartsWith(name, StringComparison.Ordinal) &&
        (objectName.Length == name.Length || objectName[name.Length] == '<');

    [ThreadStatic]
    private static Stack<HashSet<TsType>>? t_referenceActivePool;

    [ThreadStatic]
    private static Stack<HashSet<TsType>>? t_identityActivePool;

    private static HashSet<TsType> AcquireTypeSet(Stack<HashSet<TsType>>? pool)
    {
        if (pool is not null && pool.Count > 0)
        {
            return pool.Pop();
        }

        return new HashSet<TsType>(TypeIdentityComparer.Instance);
    }

    private static void ReleaseTypeSet(ref Stack<HashSet<TsType>>? pool, HashSet<TsType> set)
    {
        set.Clear();
        (pool ??= new Stack<HashSet<TsType>>()).Push(set);
    }

    private static TsType UnwrapReferenceType(TsType type)
    {
        while (true)
        {
            if (type is NamedObjectReference namedReference)
            {
                type = namedReference.Target;
                continue;
            }

            if (type is DeferredTypeReference deferredReference)
            {
                type = deferredReference.Target;
                continue;
            }

            return type;
        }
    }

    public static bool ReferencesNamedType(TsType rawType, string name)
    {
        var type = UnwrapReferenceType(rawType);
        if (type is DeferredType)
        {
            return false;
        }

        if (type is ObjectType namedObject && namedObject.Name is not null)
        {
            var objectName = namedObject.Name;
            if (MatchesNamedType(objectName, name))
            {
                return true;
            }

            if (namedObject.TypeArguments is not { Count: > 0 })
            {
                return false;
            }
        }
        else if (type is not (ObjectType or ArrayType or TupleType or UnionType or IntersectionType or FunctionType or ConstructorType))
        {
            return false;
        }

        var prefix = name + "<";
        var active = AcquireTypeSet(t_referenceActivePool);
        try
        {
            return ReferencesNamedTypeCore(type, name, prefix, active, 0);
        }
        finally
        {
            ReleaseTypeSet(ref t_referenceActivePool, active);
        }
    }

    private static bool ReferencesNamedTypeCore(
        TsType rawType,
        string name,
        string prefix,
        HashSet<TsType> active,
        int depth)
    {
        if (depth > 12)
        {
            return false;
        }

        var type = UnwrapReferenceType(rawType);

        if (type is NoInferType noInfer)
        {
            return ReferencesNamedTypeCore(noInfer.Inner, name, prefix, active, depth + 1);
        }

        if (type is DeferredType)
        {
            return false;
        }

        if (type is ObjectType obj)
        {
            if (obj.Name is not null)
            {
                if (MatchesNamedType(obj.Name, name))
                {
                    return true;
                }

                if (obj.TypeArguments is not { Count: > 0 } namedArguments)
                {
                    return false;
                }

                if (!active.Add(obj))
                {
                    return false;
                }

                try
                {
                    foreach (var pair in namedArguments)
                    {
                        if (ReferencesNamedTypeCore(pair.Value, name, prefix, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                }
                finally
                {
                    active.Remove(obj);
                }
            }

            var hasTypeArguments = obj.TypeArguments is { Count: > 0 };
            if (!hasTypeArguments && depth >= 6)
            {
                return false;
            }

            if (!active.Add(obj))
            {
                return false;
            }

            try
            {
                if (hasTypeArguments)
                {
                    foreach (var pair in obj.TypeArguments!)
                    {
                        if (ReferencesNamedTypeCore(pair.Value, name, prefix, active, depth + 1))
                        {
                            return true;
                        }
                    }
                }

                if (depth < 6)
                {
                    var properties = obj.Properties;
                    for (var i = 0; i < properties.Count; i++)
                    {
                        if (ReferencesNamedTypeCore(properties[i].Type, name, prefix, active, depth + 1))
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
            finally
            {
                active.Remove(obj);
            }
        }

        if (type is ArrayType)
        {
            if (!active.Add(type))
            {
                return false;
            }

            try
            {
                return ReferencesNamedTypeCore(((ArrayType)type).ElementType, name, prefix, active, depth + 1);
            }
            finally
            {
                active.Remove(type);
            }
        }

        if (type is TupleType tuple)
        {
            if (!active.Add(tuple))
            {
                return false;
            }

            try
            {
                var elements = tuple.ElementTypes;
                for (var i = 0; i < elements.Count; i++)
                {
                    if (ReferencesNamedTypeCore(elements[i], name, prefix, active, depth + 1))
                    {
                        return true;
                    }
                }

                return false;
            }
            finally
            {
                active.Remove(tuple);
            }
        }

        if (type is UnionType union)
        {
            return ReferencesNamedTypeList(union, union.Types, name, prefix, active, depth);
        }

        if (type is IntersectionType intersection)
        {
            return ReferencesNamedTypeList(intersection, intersection.Types, name, prefix, active, depth);
        }

        if (type is FunctionType function)
        {
            if (!active.Add(function))
            {
                return false;
            }

            try
            {
                if (ReferencesNamedTypeCore(function.ReturnType, name, prefix, active, depth + 1))
                {
                    return true;
                }

                var parameters = function.Parameters;
                for (var i = 0; i < parameters.Count; i++)
                {
                    if (ReferencesNamedTypeCore(parameters[i].Type, name, prefix, active, depth + 1))
                    {
                        return true;
                    }
                }

                if (function.ContextualThisType is not null &&
                    ReferencesNamedTypeCore(function.ContextualThisType, name, prefix, active, depth + 1))
                {
                    return true;
                }

                return false;
            }
            finally
            {
                active.Remove(function);
            }
        }

        if (type is ConstructorType constructor)
        {
            if (!active.Add(constructor))
            {
                return false;
            }

            try
            {
                if (ReferencesNamedTypeCore(constructor.InstanceType, name, prefix, active, depth + 1))
                {
                    return true;
                }

                var parameters = constructor.Parameters;
                for (var i = 0; i < parameters.Count; i++)
                {
                    if (ReferencesNamedTypeCore(parameters[i].Type, name, prefix, active, depth + 1))
                    {
                        return true;
                    }
                }

                return false;
            }
            finally
            {
                active.Remove(constructor);
            }
        }

        return false;
    }

    private static bool ReferencesNamedTypeList(
        TsType owner,
        IReadOnlyList<TsType> types,
        string name,
        string prefix,
        HashSet<TsType> active,
        int depth)
    {
        if (!active.Add(owner))
        {
            return false;
        }

        try
        {
            for (var i = 0; i < types.Count; i++)
            {
                if (ReferencesNamedTypeCore(types[i], name, prefix, active, depth + 1))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            active.Remove(owner);
        }
    }

    public static TsType SubstituteIfAffected(TsType type, IReadOnlyDictionary<object, TsType> mapping)
    {
        if (mapping.Count == 0)
        {
            return type;
        }

        return ContainsIdentity(type, mapping)
            ? TypeRelations.Substitute(type, mapping)
            : type;
    }

    internal static bool ContainsIdentity(TsType rawType, IReadOnlyDictionary<object, TsType> mapping)
    {
        var active = AcquireTypeSet(t_identityActivePool);
        try
        {
            return ContainsIdentity(rawType, mapping, active, 0);
        }
        finally
        {
            ReleaseTypeSet(ref t_identityActivePool, active);
        }
    }

    internal static bool ContainsIdentity(TsType rawType, IReadOnlyDictionary<object, TsType> mapping, HashSet<TsType> active, int depth)
    {
        if (depth > 16)
        {
            return true;
        }

        var type = rawType;

        if (type is InferTypePlaceholder infer)
        {
            return mapping.ContainsKey(infer.Identity);
        }

        if (type is TypeParameterType typeParameter)
        {
            return mapping.ContainsKey(typeParameter.Identity);
        }

        if (type is PrimitiveType or LiteralType or EnumType or OpaqueType or ErrorType)
        {
            return false;
        }

        if (!active.Add(type))
        {
            return false;
        }

        try
        {
            if (type.InstantiationIdentity is { } instantiationIdentity)
            {
                var identityArguments = instantiationIdentity.Arguments;
                for (var i = 0; i < identityArguments.Count; i++)
                {
                    if (ContainsIdentity(identityArguments[i], mapping, active, depth + 1))
                    {
                        return true;
                    }
                }
            }

            switch (type)
            {
                case KeyOfType keyOf:
                    return ContainsIdentity(keyOf.Target, mapping, active, depth + 1);
                case IndexedAccessType indexed:
                    return ContainsIdentity(indexed.ObjectType, mapping, active, depth + 1) ||
                        ContainsIdentity(indexed.IndexType, mapping, active, depth + 1);
                case ConditionalType conditional:
                    if (ContainsIdentity(conditional.CheckType, mapping, active, depth + 1) ||
                        ContainsIdentity(conditional.ExtendsType, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    if (conditional.ResolvedTrueType is { } resolvedTrue)
                    {
                        if (ContainsIdentity(resolvedTrue, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }
                    else if (conditional.HasLazyTrueType)
                    {
                        return true;
                    }

                    return conditional.ResolvedFalseType is { } resolvedFalse
                        ? ContainsIdentity(resolvedFalse, mapping, active, depth + 1)
                        : conditional.HasLazyFalseType;
                case MappedType mapped:
                    if (ContainsIdentity(mapped.Constraint, mapping, active, depth + 1) ||
                        (mapped.NameType is not null && ContainsIdentity(mapped.NameType, mapping, active, depth + 1)) ||
                        (mapped.ValueType is not null && ContainsIdentity(mapped.ValueType, mapping, active, depth + 1)) ||
                        (mapped.HomomorphicSource is not null && ContainsIdentity(mapped.HomomorphicSource, mapping, active, depth + 1)) ||
                        (mapped.HomomorphicConstraint is not null && ContainsIdentity(mapped.HomomorphicConstraint, mapping, active, depth + 1)))
                    {
                        return true;
                    }

                    return false;
                case TypeAliasReference aliasReference:
                    return ContainsIdentityList(aliasReference.Arguments, mapping, active, depth);
                case IntersectionAwareIndexedAccess customIndexed:
                    return ContainsIdentity(customIndexed.ObjectType, mapping, active, depth + 1) ||
                        ContainsIdentity(customIndexed.IndexType, mapping, active, depth + 1);
                case DistributedConditionalType distributed:
                    return ContainsIdentityList(distributed.Branches, mapping, active, depth);
                case InferenceConditionalType inferConditional:
                    if (ContainsIdentity(inferConditional.CheckType, mapping, active, depth + 1) ||
                        ContainsIdentity(inferConditional.ExtendsType, mapping, active, depth + 1))
                    {
                        return true;
                    }

                    foreach (var pair in inferConditional.Environment)
                    {
                        if (ContainsIdentity(pair.Value, mapping, active, depth + 1))
                        {
                            return true;
                        }
                    }

                    return false;
                case NoInferType noInfer:
                    return ContainsIdentity(noInfer.Inner, mapping, active, depth + 1);
                case TypeResolver.StringMappingType stringMapping:
                    return ContainsIdentity(stringMapping.Target, mapping, active, depth + 1);
                case ArrayType array:
                    return ContainsIdentity(array.ElementType, mapping, active, depth + 1);
                case TupleType tuple:
                    return ContainsIdentityList(tuple.ElementTypes, mapping, active, depth);
                case UnionType union:
                    return ContainsIdentityList(union.Types, mapping, active, depth);
                case IntersectionType intersection:
                    return ContainsIdentityList(intersection.Types, mapping, active, depth);
                case TemplateLiteralType templateLiteral:
                    return ContainsIdentityList(templateLiteral.Types, mapping, active, depth);
                case FunctionType function:
                    return ContainsIdentityInFunction(function, mapping, active, depth);
                case ConstructorType constructor:
                    return ContainsIdentityInConstructor(constructor, mapping, active, depth);
                case NamedObjectReference reference:
                    return ContainsIdentity(reference.Target, mapping, active, depth + 1);
                case DeferredTypeReference deferredReference:
                    return ContainsIdentity(deferredReference.Target, mapping, active, depth + 1);
                case ObjectType { MappedIntersectionSource: { } mappedIntersectionSource }:
                    return ContainsIdentity(mappedIntersectionSource, mapping, active, depth + 1);
                case ObjectType obj:
                    return ContainsIdentityInObject(obj, mapping, active, depth);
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

    private static bool ContainsIdentityList(
        IReadOnlyList<TsType> types,
        IReadOnlyDictionary<object, TsType> mapping,
        HashSet<TsType> active,
        int depth)
    {
        for (var i = 0; i < types.Count; i++)
        {
            if (ContainsIdentity(types[i], mapping, active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsIdentityInFunction(
        FunctionType function,
        IReadOnlyDictionary<object, TsType> mapping,
        HashSet<TsType> active,
        int depth)
    {
        var typeParameters = function.TypeParameters;
        for (var i = 0; i < typeParameters.Count; i++)
        {
            if (mapping.ContainsKey(typeParameters[i].Identity))
            {
                return true;
            }
        }

        if (ContainsIdentity(function.ReturnType, mapping, active, depth + 1))
        {
            return true;
        }

        var parameters = function.Parameters;
        for (var i = 0; i < parameters.Count; i++)
        {
            if (ContainsIdentity(parameters[i].Type, mapping, active, depth + 1))
            {
                return true;
            }
        }

        if (function.TypePredicate is { } predicate &&
            ContainsIdentity(predicate.AssertedType, mapping, active, depth + 1))
        {
            return true;
        }

        // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
        // assignContextualParameterTypes / tryGetThisTypeAtEx. A contextual signature's
        // leading this parameter participates in polymorphic-this substitution just like
        // ordinary runtime parameters and the return type.
        if (function.ContextualThisType is not null &&
            ContainsIdentity(function.ContextualThisType, mapping, active, depth + 1))
        {
            return true;
        }

        for (var i = 0; i < typeParameters.Count; i++)
        {
            var parameter = typeParameters[i];
            if (parameter.Constraint is not null &&
                ContainsIdentity(parameter.Constraint, mapping, active, depth + 1))
            {
                return true;
            }
        }

        for (var i = 0; i < typeParameters.Count; i++)
        {
            var parameter = typeParameters[i];
            if (parameter.ActualConstraint is not null &&
                ContainsIdentity(parameter.ActualConstraint, mapping, active, depth + 1))
            {
                return true;
            }
        }

        for (var i = 0; i < typeParameters.Count; i++)
        {
            var parameter = typeParameters[i];
            if (parameter.DefaultType is not null &&
                ContainsIdentity(parameter.DefaultType, mapping, active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsIdentityInConstructor(
        ConstructorType constructor,
        IReadOnlyDictionary<object, TsType> mapping,
        HashSet<TsType> active,
        int depth)
    {
        var typeParameters = constructor.TypeParameters;
        for (var i = 0; i < typeParameters.Count; i++)
        {
            if (mapping.ContainsKey(typeParameters[i].Identity))
            {
                return true;
            }
        }

        if (ContainsIdentity(constructor.InstanceType, mapping, active, depth + 1))
        {
            return true;
        }

        var parameters = constructor.Parameters;
        for (var i = 0; i < parameters.Count; i++)
        {
            if (ContainsIdentity(parameters[i].Type, mapping, active, depth + 1))
            {
                return true;
            }
        }

        for (var i = 0; i < typeParameters.Count; i++)
        {
            var parameter = typeParameters[i];
            if (parameter.Constraint is not null &&
                ContainsIdentity(parameter.Constraint, mapping, active, depth + 1))
            {
                return true;
            }
        }

        for (var i = 0; i < typeParameters.Count; i++)
        {
            var parameter = typeParameters[i];
            if (parameter.ActualConstraint is not null &&
                ContainsIdentity(parameter.ActualConstraint, mapping, active, depth + 1))
            {
                return true;
            }
        }

        for (var i = 0; i < typeParameters.Count; i++)
        {
            var parameter = typeParameters[i];
            if (parameter.DefaultType is not null &&
                ContainsIdentity(parameter.DefaultType, mapping, active, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsIdentityInObject(
        ObjectType obj,
        IReadOnlyDictionary<object, TsType> mapping,
        HashSet<TsType> active,
        int depth)
    {
        if (obj.GenericArguments is { Count: > 0 } genericArguments)
        {
            return ContainsIdentityList(genericArguments, mapping, active, depth);
        }

        if (obj.TypeArguments is { Count: > 0 } typeArguments)
        {
            foreach (var pair in typeArguments)
            {
                if (ContainsIdentity(pair.Value, mapping, active, depth + 1))
                {
                    return true;
                }
            }

            return false;
        }

        if (obj.Name is not null)
        {
            if (obj.IsSyntheticOverloadHolder &&
                ContainsIdentityInCallableOwners(obj, mapping, active, depth))
            {
                return true;
            }

            return false;
        }

        var properties = obj.Properties;
        for (var i = 0; i < properties.Count; i++)
        {
            if (ContainsIdentity(properties[i].Type, mapping, active, depth + 1))
            {
                return true;
            }
        }

        var indexSignatures = obj.IndexSignatures;
        for (var i = 0; i < indexSignatures.Count; i++)
        {
            if (ContainsIdentity(indexSignatures[i].ValueType, mapping, active, depth + 1))
            {
                return true;
            }
        }

        return ContainsIdentityInCallableOwners(obj, mapping, active, depth);
    }

    private static bool ContainsIdentityInCallableOwners(
        ObjectType obj,
        IReadOnlyDictionary<object, TsType> mapping,
        HashSet<TsType> active,
        int depth)
    {
        var callSignatures = obj.CallSignatures;
        for (var i = 0; i < callSignatures.Count; i++)
        {
            if (ContainsIdentityInFunction(callSignatures[i], mapping, active, depth))
            {
                return true;
            }
        }

        var constructSignatures = obj.ConstructSignatures;
        for (var i = 0; i < constructSignatures.Count; i++)
        {
            var signature = constructSignatures[i];
            if (ContainsIdentity(signature.InstanceType, mapping, active, depth + 1))
            {
                return true;
            }

            var parameters = signature.Parameters;
            for (var j = 0; j < parameters.Count; j++)
            {
                if (ContainsIdentity(parameters[j].Type, mapping, active, depth + 1))
                {
                    return true;
                }
            }
        }

        return false;
    }
}

/// <summary>
/// Indexed access over an intersection. The pinned checker resolves (A &amp; B)[K] by taking the
/// property types contributed by constituents that declare K; the bootstrap IndexedAccessType
/// evaluator only understands single object types, so this deferred wrapper handles intersections
/// (and unique-symbol computed members) before delegating to the shared evaluator.
/// </summary>
internal sealed class IntersectionAwareIndexedAccess(
    TsType objectType,
    TsType indexType,
    TsPropertyKey? uniquePropertyKey = null) : DeferredType
{
    public TsType ObjectType { get; } = objectType;

    public TsType IndexType { get; } = indexType;

    internal TsPropertyKey? UniquePropertyKey { get; } = uniquePropertyKey;

    public override string DisplayName => $"{ObjectType.DisplayName}[{IndexType.DisplayName}]";

    internal override TsType Materialize()
    {
        if (ObjectType is PrimitiveType { DisplayName: "never" })
        {
            return PrimitiveType.Never;
        }

        var obj = TypeRelations.Materialize(ObjectType);
        var index = TypeRelations.Materialize(IndexType);
        if (obj is IntersectionType rawIntersection)
        {
            var materializedParts = new TsType[rawIntersection.Types.Count];
            var changed = false;
            for (var i = 0; i < materializedParts.Length; i++)
            {
                var rawPart = rawIntersection.Types[i];
                var part = TypeRelations.Materialize(rawPart);
                materializedParts[i] = part;
                changed |= !ReferenceEquals(rawPart, part);
            }

            if (changed)
            {
                obj = new IntersectionType(materializedParts);
            }
        }

        if (obj is UnionType indexedUnion)
        {
            var members = indexedUnion.Types
                .Select(member => TypeRelations.Materialize(
                    new IntersectionAwareIndexedAccess(member, index, UniquePropertyKey)))
                .Where(static member => member is not PrimitiveType { IsNever: true })
                .ToArray();
            return members.Length switch
            {
                0 => PrimitiveType.Never,
                1 => members[0],
                _ => new UnionType(members),
            };
        }

        if (obj is IntersectionType intersection)
        {
            var resolved = ResolveIntersection(intersection, index);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        if (obj is ObjectType objectType)
        {
            TsProperty? property = null;
            if (TsPropertyKey.TryFromType(index, out var indexKey))
            {
                property = objectType.GetProperty(indexKey);
            }
            else if (UniquePropertyKey is { } uniqueKey)
            {
                property = objectType.GetProperty(uniqueKey);
            }

            if (property is not null)
            {
                return TypeRelations.AddOptionalPropertyUndefined(property.Type, property.IsOptional);
            }
        }

        var indexedResult = TypeOperations.ResolveIndexedAccess(new IndexedAccessType(obj, index));
        return indexedResult ?? this;
    }

    private TsType? ResolveIntersection(IntersectionType intersection, TsType index)
    {
        if (index is PrimitiveType { IsNever: true })
        {
            return PrimitiveType.Never;
        }

        if (index is UnionType union)
        {
            var members = union.Types
                .Select(member => TypeRelations.Materialize(new IntersectionAwareIndexedAccess(intersection, member, UniquePropertyKey)))
                .ToArray();
            return new UnionType(members);
        }

        TsPropertyKey propertyKey;
        if (!TsPropertyKey.TryFromType(index, out propertyKey))
        {
            if (!TypeOperations.TryGetLiteralKey(index, out var keyName))
            {
                return null;
            }

            propertyKey = TsPropertyKey.Named(keyName);
        }

        var parts = new List<TsType>();
        CollectConstituentValues(intersection, propertyKey, parts);
        if (parts.Count == 0)
        {
            return null;
        }

        // Remove redundant supertypes from the intersection (for example string & (string | null)).
        // The narrower constituent dominates: skip a candidate when an existing part is assignable
        // to it, and drop existing supertypes when the candidate is narrower.
        var kept = new List<TsType>();
        foreach (var part in parts)
        {
            if (kept.Any(existing => TypeRelations.IsAssignableTo(existing, part)))
            {
                continue;
            }

            kept.RemoveAll(existing => TypeRelations.IsAssignableTo(part, existing));
            kept.Add(part);
        }

        return kept.Count == 1 ? kept[0] : new IntersectionType(kept);
    }

    private static void CollectConstituentValues(IntersectionType intersection, TsPropertyKey propertyKey, List<TsType> parts)
    {
        foreach (var rawMember in intersection.Types)
        {
            var member = TypeRelations.Materialize(rawMember);
            if (member is IntersectionType nested)
            {
                CollectConstituentValues(nested, propertyKey, parts);
                continue;
            }

            if (member is ObjectType objectType)
            {
                var property = objectType.GetProperty(propertyKey);
                if (property is not null)
                {
                    parts.Add(TypeRelations.AddOptionalPropertyUndefined(property.Type, property.IsOptional));
                    continue;
                }

                if (propertyKey.Kind == TsPropertyKeyKind.String &&
                    objectType.GetIndexValueType(PrimitiveType.String) is { } indexValue)
                {
                    parts.Add(indexValue);
                }
            }
        }
    }

    internal override TsType Substitute(TypeRelations.TypeSubstituter substituter)
    {
        var objectType = substituter.Apply(ObjectType);
        var indexType = substituter.Apply(IndexType);
        return ReferenceEquals(objectType, ObjectType) && ReferenceEquals(indexType, IndexType)
            ? this
            : new IntersectionAwareIndexedAccess(objectType, indexType, UniquePropertyKey);
    }
}

/// <summary>
/// A distributive conditional type whose naked type parameter was instantiated with a concrete
/// union (for example Extract&lt;keyof TProps, keyof TDefaults&gt; after LibraryManagedAttributes
/// instantiation). Mirrors getConditionalType's distribution over union members in the pinned checker.
/// </summary>
internal sealed class DistributedConditionalType(IReadOnlyList<TsType> branches) : DeferredType
{
    public IReadOnlyList<TsType> Branches { get; } = branches;

    public override string DisplayName => Branches.Count == 0
        ? PrimitiveType.Never.DisplayName
        : string.Join(" | ", Branches.Select(static branch => branch.DisplayName));

    internal override TsType Materialize()
    {
        if (Branches.Count == 0)
        {
            return PrimitiveType.Never;
        }

        var results = Branches.Select(TypeRelations.Materialize).ToArray();
        return results.Length == 1 ? results[0] : new UnionType(results);
    }

    internal override TsType Substitute(TypeRelations.TypeSubstituter substituter)
    {
        var branches = Branches.Select(substituter.Apply).ToArray();
        return branches.Zip(Branches).All(static pair => ReferenceEquals(pair.First, pair.Second))
            ? this
            : new DistributedConditionalType(branches);
    }
}

/// <summary>
/// Breaks structural cycles in recursive generic interfaces (for example
/// PropTypeChecker&lt;U, TRequired&gt;.isRequired: PropTypeChecker&lt;U, true&gt;) while preserving the
/// concrete display name. The pinned checker caches symbol links; this deferred reference keeps the
/// bootstrap ContainsUnresolved walker from recursing forever over such members.
/// </summary>
internal sealed class NamedObjectReference(ObjectType target) : DeferredType
{
    public ObjectType Target { get; } = target;

    public override string DisplayName => Target.DisplayName;

    internal override TsType Materialize() => Target;

    internal override TsType Substitute(TypeRelations.TypeSubstituter substituter)
    {
        var substituted = substituter.Apply(Target);
        if (ReferenceEquals(substituted, Target))
        {
            return this;
        }

        return substituted is ObjectType objectType ? new NamedObjectReference(objectType) : substituted;
    }
}

/// <summary>
/// Implied constraint contributed by an enclosing conditional type's true branch. The resolver
/// applies it to type nodes whose actual checked type matches CheckType, mirroring pinned Go
/// getConditionalFlowTypeOfType / getImpliedConstraint.
/// </summary>
internal readonly record struct ConditionalFlowConstraint(TsType CheckType, TsType Constraint);

/// <summary>
/// Deferred view of any type participating in a recursive named declaration (for example a class
/// method returning a union that references the class itself). Keeps ContainsUnresolved from
/// walking the cycle while preserving the concrete display and materializing transparently.
/// </summary>
internal sealed class DeferredTypeReference(TsType target) : DeferredType
{
    public TsType Target { get; } = target;

    public override string DisplayName => Target.DisplayName;

    internal override TsType Materialize() => Target;

    internal override TsType Substitute(TypeRelations.TypeSubstituter substituter)
    {
        var substituted = substituter.Apply(Target);
        if (ReferenceEquals(substituted, Target))
        {
            return this;
        }

        return substituted is DeferredType ? substituted : new DeferredTypeReference(substituted);
    }
}

/// <summary>
/// Conditional type with infer placeholders. True/false branches stay in syntax form until infer
/// bindings are known so alias display names (InferredPropTypes&lt;...&gt;, Defaultize&lt;...&gt;)
/// reflect the concrete inferred arguments. Mirrors getConditionalType / inferTypes in the pinned checker.
/// </summary>
internal sealed class InferenceConditionalType(
    TsType checkType,
    TsType extendsType,
    TypeSyntax trueTypeSyntax,
    TypeSyntax falseTypeSyntax,
    IReadOnlyDictionary<string, TsType> environment,
    IReadOnlyDictionary<string, object> inferIdentities,
    IReadOnlyList<InferTypePlaceholder> inferPlaceholders,
    TypeResolver resolver,
    string? distributiveParameterName = null,
    TypeParameterType? distributiveCheckParameter = null,
    string? trueBranchParameterName = null,
    int trueBranchTupleDepth = 0,
    IReadOnlyList<ConditionalFlowConstraint>? inheritedFlowConstraints = null) : DeferredType
{
    private TsType? _materialized;

    public TsType CheckType { get; } = checkType;

    public TsType ExtendsType { get; } = extendsType;

    public TypeSyntax TrueTypeSyntax { get; } = trueTypeSyntax;

    public TypeSyntax FalseTypeSyntax { get; } = falseTypeSyntax;

    public IReadOnlyDictionary<string, TsType> Environment { get; } = environment;

    public IReadOnlyDictionary<string, object> InferIdentities { get; } = inferIdentities;

    public IReadOnlyList<InferTypePlaceholder> InferPlaceholders { get; } = inferPlaceholders;

    public string? DistributiveParameterName { get; } = distributiveParameterName;

    public TypeParameterType? DistributiveCheckParameter { get; } = distributiveCheckParameter;

    /// <summary>
    /// Naked type parameter named by the checked side of the conditional. Its occurrence in the
    /// true branch is implicitly constrained by the instantiated extends pattern.
    /// </summary>
    public string? TrueBranchParameterName { get; } = trueBranchParameterName;

    /// <summary>
    /// Number of enclosing unary tuple patterns unwrapped by Go getImpliedConstraint before
    /// constraining the checked type parameter in the true branch.
    /// </summary>
    public int TrueBranchTupleDepth { get; } = trueBranchTupleDepth;

    public IReadOnlyList<ConditionalFlowConstraint> InheritedFlowConstraints { get; } =
        inheritedFlowConstraints ?? [];

    public string? AliasDisplayName { get; internal set; }

    internal object? RecursionIdentity { get; set; }

    public override string DisplayName => AliasDisplayName ??
        $"{CheckType.DisplayName} extends {ExtendsType.DisplayName} ? {TrueTypeSyntax.Text} : {FalseTypeSyntax.Text}";

    // Resolve conditional branches without leaking grammar diagnostics. Unbound `infer`
    // placeholders stay type variables so hasPrimitiveConstraint's default-constraint
    // union does not collapse them into `any`.
    internal TsType ResolveTrueTypeForConstraint()
    {
        var environment = Environment;
        if (InferPlaceholders.Count > 0)
        {
            var branchEnvironment = new Dictionary<string, TsType>(Environment, StringComparer.Ordinal);
            foreach (var placeholder in InferPlaceholders)
            {
                branchEnvironment[placeholder.Name] = placeholder;
            }

            environment = branchEnvironment;
        }

        return resolver.ResolveTypeForGrammarCheckWithConditionalFlow(
            TrueTypeSyntax,
            environment,
            InheritedFlowConstraints,
            GetOwnFlowConstraint(CheckType, ExtendsType));
    }

    internal TsType ResolveFalseTypeForConstraint() =>
        resolver.ResolveTypeForGrammarCheck(FalseTypeSyntax, Environment);

    private static bool TryGetInferenceDistributionMembers(
        TsType type,
        out IReadOnlyList<TsType> members)
    {
        switch (type)
        {
            case UnionType union:
                members = union.Types;
                return true;
            case PrimitiveType { DisplayName: "boolean" }:
                members =
                [
                    new LiteralType(new ExpressionSyntaxValue("false"), PrimitiveType.Boolean),
                    new LiteralType(new ExpressionSyntaxValue("true"), PrimitiveType.Boolean),
                ];
                return true;
            default:
                members = [];
                return false;
        }
    }

    private TsType SubstituteExtendsPattern(TypeMapper inferMapper) =>
        TypeRelations.Substitute(ExtendsType, inferMapper);

    private static TsType UnwrapTupleConstraintPattern(TsType pattern, int tupleDepth)
    {
        var result = pattern;
        for (var i = 0; i < tupleDepth; i++)
        {
            if (TypeRelations.Materialize(result) is not TupleType { ElementTypes.Count: 1 } tuple)
            {
                break;
            }

            result = tuple.ElementTypes[0];
        }

        return result;
    }

    private ConditionalFlowConstraint? GetOwnFlowConstraint(TsType check, TsType extendsPattern) =>
        TypeResolver.CreateConditionalFlowConstraint(
            UnwrapTupleConstraintPattern(check, TrueBranchTupleDepth),
            UnwrapTupleConstraintPattern(extendsPattern, TrueBranchTupleDepth));

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getConditionalFlowTypeOfType / getImpliedConstraint / getSubstitutionType. The true
    // branch of `T extends U ? ...` treats T as constrained by U, after instantiation of the
    // infer type parameters in U.
    private IReadOnlyDictionary<string, TsType> ApplyTrueBranchConstraint(
        IReadOnlyDictionary<string, TsType> environment,
        TsType extendsPattern,
        out TypeParameterType? narrowedParameter,
        out TsType? impliedConstraint)
    {
        narrowedParameter = null;
        impliedConstraint = null;
        var constraintPattern = UnwrapTupleConstraintPattern(extendsPattern, TrueBranchTupleDepth);
        if (TrueBranchParameterName is null ||
            constraintPattern is ErrorType ||
            constraintPattern is PrimitiveType { DisplayName: "any" or "unknown" } ||
            !environment.TryGetValue(TrueBranchParameterName, out var environmentValue) ||
            TypeRelations.Materialize(environmentValue) is not TypeParameterType checkParameter)
        {
            return environment;
        }

        var existingConstraint = checkParameter.ActualConstraint;
        if (existingConstraint is not null && ReferenceEquals(existingConstraint, checkParameter))
        {
            existingConstraint = null;
        }

        var constraint = existingConstraint is null ||
            existingConstraint is PrimitiveType { DisplayName: "unknown" }
            ? constraintPattern
            : IntersectionType.CreateNormalized([constraintPattern, existingConstraint]);
        var narrowed = checkParameter.Narrow(constraint);
        if (ReferenceEquals(narrowed, checkParameter))
        {
            return environment;
        }

        narrowedParameter = narrowed;
        impliedConstraint = constraint;
        var values = new Dictionary<string, TsType>(environment, StringComparer.Ordinal)
        {
            [TrueBranchParameterName] = narrowed,
        };
        return environment is TypeParameterEnvironment typeParameterEnvironment
            ? new TypeParameterEnvironment(
                values,
                typeParameterEnvironment.DeclaredConstraints,
                typeParameterEnvironment.Owner)
            : values;
    }

    internal override TsType Materialize()
    {
        if (_materialized is not null)
        {
            return _materialized;
        }

        var check = TypeOperations.MaterializeInferenceOperand(CheckType);
        if (DistributiveParameterName is not null &&
            TryGetInferenceDistributionMembers(check, out var distributedMembers))
        {
            var distributivePattern = TypeRelations.MaterializeFresh(ExtendsType);
            if (distributivePattern is not UnionType)
            {
                // Provenance: pinned typescript-go internal/checker/checker.go getConditionalType
                // distributes a naked type parameter over union check types before infer matching.
                if (distributedMembers.Count == 0)
                {
                    _materialized = PrimitiveType.Never;
                    return _materialized;
                }

                var branches = new List<TsType>(distributedMembers.Count);
                foreach (var member in distributedMembers)
                {
                    var memberEnvironment = new Dictionary<string, TsType>(Environment, StringComparer.Ordinal)
                    {
                        [DistributiveParameterName!] = member,
                    };
                    var branchExtends = DistributiveCheckParameter is null
                        ? ExtendsType
                        : TypeRelations.Substitute(
                            ExtendsType,
                            new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance)
                            {
                                [DistributiveCheckParameter.Identity] = member,
                            });
                    var branch = new InferenceConditionalType(
                        member,
                        branchExtends,
                        TrueTypeSyntax,
                        FalseTypeSyntax,
                        memberEnvironment,
                        InferIdentities,
                        InferPlaceholders,
                        resolver,
                        DistributiveParameterName,
                        DistributiveCheckParameter,
                        TrueBranchParameterName,
                        TrueBranchTupleDepth,
                        InheritedFlowConstraints);
                    ApplyDerivedAliasIdentity(branch, member);
                    branches.Add(branch.Materialize());
                }

                _materialized = UnionType.CreateFromResolvedTypes(branches.ToArray());
                return _materialized;
            }
        }

        if (HasUnresolved(check, allowInfer: false, new HashSet<TsType>(ReferenceEqualityComparer.Instance), 0))
        {
            return this;
        }

        var pattern = TypeRelations.MaterializeFresh(ExtendsType);
        if (HasUnresolved(pattern, allowInfer: true, new HashSet<TsType>(ReferenceEqualityComparer.Instance), 0))
        {
            return this;
        }

        var bindings = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        BindInferTypes(check, pattern, bindings, new HashSet<(object, object)>(), InferIdentities.Values.ToArray(), 0);
        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go getConditionalType instantiates the extends pattern
        // and selected branch through the inference mapper combined with the enclosing
        // conditional mapper. Unmatched infer placeholders use the upstream backreference
        // default to the inference constraint (or unknown when unconstrained), merged ahead of
        // concrete bindings so an already inferred target is not mapped a second time.
        var boundSources = new List<TsType>(InferPlaceholders.Count);
        var boundTargets = new List<TsType>(InferPlaceholders.Count);
        var unboundSources = new List<TsType>();
        var unboundTargets = new List<TsType>();
        foreach (var placeholder in InferPlaceholders)
        {
            if (bindings.TryGetValue(placeholder.Identity, out var target))
            {
                boundSources.Add(placeholder);
                boundTargets.Add(target);
            }
            else
            {
                var fallback = placeholder.Constraint ?? PrimitiveType.Unknown;
                unboundSources.Add(placeholder);
                unboundTargets.Add(fallback);
                bindings.TryAdd(placeholder.Identity, fallback);
            }
        }

        foreach (var identity in InferIdentities.Values)
        {
            bindings.TryAdd(identity, PrimitiveType.Unknown);
        }

        var boundMapper = boundSources.Count == 0
            ? null
            : TypeMapper.Create(boundSources, boundTargets);
        var unboundMapper = unboundSources.Count == 0
            ? null
            : TypeMapper.Create(unboundSources, unboundTargets);
        var inferenceMapper = boundMapper is null
            ? unboundMapper ?? TypeMapper.Unknown
            : TypeMapper.Merge(unboundMapper, boundMapper);
        var substitutedExtends = TypeRelations.Substitute(pattern, inferenceMapper);
        var matches = TypeRelations.IsAssignableTo(check, substitutedExtends);
        var branchSyntax = matches ? TrueTypeSyntax : FalseTypeSyntax;
        IReadOnlyDictionary<string, TsType> branchEnvironment;
        if (matches)
        {
            // `infer` type parameters are in scope only in the true branch of a conditional
            // type (provenance: internal/binder/nameresolver.go conditional type lookup).
            var branchValues = new Dictionary<string, TsType>(Environment, StringComparer.Ordinal);
            foreach (var (name, identity) in InferIdentities)
            {
                branchValues[name] = bindings.TryGetValue(identity, out var bound) ? bound : PrimitiveType.Unknown;
            }

            branchEnvironment = Environment is TypeParameterEnvironment typeParameterEnvironment
                ? new TypeParameterEnvironment(
                    branchValues,
                    typeParameterEnvironment.DeclaredConstraints,
                    typeParameterEnvironment.Owner)
                : branchValues;
        }
        else
        {
            branchEnvironment = Environment;
        }

        TsType resolved;
        object? narrowedIdentity = null;
        TsType? impliedConstraint = null;
        if (matches && TrueBranchParameterName is not null)
        {
            var constrainedEnvironment = ApplyTrueBranchConstraint(
                branchEnvironment,
                substitutedExtends,
                out var narrowedParameter,
                out var parameterConstraint);
            branchEnvironment = constrainedEnvironment;
            narrowedIdentity = narrowedParameter?.Identity;
            impliedConstraint = parameterConstraint;
        }

        resolved = resolver.ResolveTypeWithTrueBranchConstraint(
            branchSyntax,
            branchEnvironment,
            narrowedIdentity,
            impliedConstraint,
            InheritedFlowConstraints,
            matches ? GetOwnFlowConstraint(check, substitutedExtends) : null);

        var materialized = TypeRelations.MaterializeFresh(resolved);
        _materialized = materialized;
        return materialized;
    }

    private TsType? _resolvedDefaultConstraint;
    private bool _resolvingDefaultConstraint;

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getDefaultConstraintOfConditionalType. The true branch is instantiated with each infer
    // placeholder mapped to its constraint (unknown when unconstrained); an `any` branch is
    // elided from the resulting constraint.
    internal TsType? GetDefaultConstraint()
    {
        if (_resolvedDefaultConstraint is not null)
        {
            return _resolvedDefaultConstraint;
        }

        if (_resolvingDefaultConstraint)
        {
            return null;
        }

        _resolvingDefaultConstraint = true;
        try
        {
            var inferTargets = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
            foreach (var placeholder in InferPlaceholders)
            {
                inferTargets[placeholder.Identity] = placeholder.Constraint ?? PrimitiveType.Unknown;
            }

            var branchValues = new Dictionary<string, TsType>(Environment, StringComparer.Ordinal);
            foreach (var (name, identity) in InferIdentities)
            {
                branchValues[name] = inferTargets.TryGetValue(identity, out var inferredTarget)
                    ? inferredTarget
                    : PrimitiveType.Unknown;
            }

            IReadOnlyDictionary<string, TsType> trueEnvironment = Environment is TypeParameterEnvironment typeParameterEnvironment
                ? new TypeParameterEnvironment(
                    branchValues,
                    typeParameterEnvironment.DeclaredConstraints,
                    typeParameterEnvironment.Owner)
                : branchValues;
            var extendsPattern = ExtendsType;
            if (InferPlaceholders.Count > 0)
            {
                var sources = new TsType[InferPlaceholders.Count];
                var targets = new TsType[InferPlaceholders.Count];
                for (var i = 0; i < InferPlaceholders.Count; i++)
                {
                    var placeholder = InferPlaceholders[i];
                    sources[i] = placeholder;
                    targets[i] = inferTargets[placeholder.Identity];
                }

                extendsPattern = SubstituteExtendsPattern(TypeMapper.Create(sources, targets));
            }

            object? narrowedIdentity = null;
            TsType? impliedConstraint = null;
            var constrainedTrueEnvironment = trueEnvironment;
            if (TrueBranchParameterName is not null)
            {
                constrainedTrueEnvironment = ApplyTrueBranchConstraint(
                    trueEnvironment,
                    extendsPattern,
                    out var narrowedParameter,
                    out var parameterConstraint);
                narrowedIdentity = narrowedParameter?.Identity;
                impliedConstraint = parameterConstraint;
            }

            var trueConstraint = TypeRelations.MaterializeFresh(
                resolver.ResolveTypeWithTrueBranchConstraint(
                    TrueTypeSyntax,
                    constrainedTrueEnvironment,
                    narrowedIdentity,
                    impliedConstraint,
                    InheritedFlowConstraints,
                    GetOwnFlowConstraint(CheckType, extendsPattern)));

            var falseConstraint = TypeRelations.MaterializeFresh(
                resolver.ResolveTypeWithTrueBranchConstraint(
                    FalseTypeSyntax,
                    Environment,
                    parameterIdentity: null,
                    constraint: null,
                    InheritedFlowConstraints,
                    ownFlowConstraint: null));
            TsType result;
            if (trueConstraint.IsAny)
            {
                result = falseConstraint;
            }
            else if (falseConstraint.IsAny)
            {
                result = trueConstraint;
            }
            else if (!trueConstraint.IsNever &&
                     !falseConstraint.IsNever &&
                     trueConstraint is IntersectionType { SubstitutionBaseType: { } displayBase })
            {
                result = UnionType.CreateWithDisplayTypes(
                    [trueConstraint, falseConstraint],
                    [displayBase, falseConstraint]);
            }
            else
            {
                result = UnionType.CreateFromResolvedTypes([trueConstraint, falseConstraint]);
            }

            _resolvedDefaultConstraint = result;
            return result;
        }
        finally
        {
            _resolvingDefaultConstraint = false;
        }
    }

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getConstraintOfDistributiveConditionalType. The check type is simplified or replaced by
    // its constraint and the conditional is re-instantiated for the resulting check type;
    // union results distribute into a union of conditionals (for example Exclude/NonNullable).
    internal TsType? GetDistributiveConstraint(int depth = 0)
    {
        if (depth > 8)
        {
            return null;
        }

        if (DistributiveParameterName is null && DistributiveCheckParameter is null)
        {
            return null;
        }

        var checkType = CheckType;
        var constraint = TypeRelations.SimplifyForConditionalConstraint(checkType, depth + 1);
        if (TypeRelations.AreEquivalentForConditionalConstraint(constraint, checkType))
        {
            constraint = TypeRelations.GetConstraintForConditional(checkType, depth + 1);
        }

        if (constraint is null || TypeRelations.AreEquivalentForConditionalConstraint(constraint, checkType))
        {
            return null;
        }

        var newEnvironmentValues = new Dictionary<string, TsType>(Environment, StringComparer.Ordinal);
        if (DistributiveParameterName is not null)
        {
            newEnvironmentValues[DistributiveParameterName] = constraint;
        }

        IReadOnlyDictionary<string, TsType> newEnvironment = Environment is TypeParameterEnvironment typeParameterEnvironment
            ? new TypeParameterEnvironment(
                newEnvironmentValues,
                typeParameterEnvironment.DeclaredConstraints,
                typeParameterEnvironment.Owner)
            : newEnvironmentValues;

        var newExtendsType = ExtendsType;
        if (TypeRelations.Materialize(constraint) is not UnionType &&
            DistributiveParameterName is not null &&
            Environment.TryGetValue(DistributiveParameterName, out var oldCheckValue) &&
            oldCheckValue is TypeParameterType or InferTypePlaceholder &&
            !ReferenceEquals(oldCheckValue, constraint))
        {
            newExtendsType = TypeRelations.Substitute(ExtendsType, TypeMapper.Simple(oldCheckValue, constraint));
        }

        var derived = new InferenceConditionalType(
            constraint,
            newExtendsType,
            TrueTypeSyntax,
            FalseTypeSyntax,
            newEnvironment,
            InferIdentities,
            InferPlaceholders,
            resolver,
            DistributiveParameterName,
            DistributiveCheckParameter,
            TrueBranchParameterName,
            TrueBranchTupleDepth,
            InheritedFlowConstraints);
        ApplyDerivedAliasIdentity(derived, constraint);
        var materialized = TypeRelations.MaterializeFresh(derived);
        return materialized is PrimitiveType { IsNever: true } ? null : materialized;
    }

    private void ApplyDerivedAliasIdentity(InferenceConditionalType derived, TsType checkType)
    {
        derived.RecursionIdentity = RecursionIdentity;
        if (InstantiationIdentity is { } identity &&
            DistributiveParameterName is not null &&
            identity.Arguments.Count > 0)
        {
            var argumentIndex = -1;
            for (var i = 0; i < identity.Parameters.Count; i++)
            {
                if (identity.Parameters[i].Name.Value == DistributiveParameterName)
                {
                    argumentIndex = i;
                    break;
                }
            }

            if (argumentIndex >= 0 && argumentIndex < identity.Arguments.Count)
            {
                var newArguments = new TsType[identity.Arguments.Count];
                for (var i = 0; i < newArguments.Length; i++)
                {
                    newArguments[i] = identity.Arguments[i];
                }

                newArguments[argumentIndex] = checkType;
                var newIdentity = new TypeInstantiationIdentity(identity.Symbol, identity.Parameters, newArguments);
                derived.InstantiationIdentity = newIdentity;
                derived.AliasDisplayName = newIdentity.FormatDisplayName();
                return;
            }
        }

        if (AliasDisplayName is not null)
        {
            derived.AliasDisplayName = AliasDisplayName;
        }
    }

    internal override TsType Substitute(TypeRelations.TypeSubstituter substituter)
    {
        var substitutedEnvironment = new Dictionary<string, TsType>(StringComparer.Ordinal);
        var environmentChanged = false;
        foreach (var pair in Environment)
        {
            var value = substituter.Apply(pair.Value);
            substitutedEnvironment[pair.Key] = value;
            environmentChanged |= !ReferenceEquals(value, pair.Value);
        }

        var checkType = substituter.Apply(CheckType);
        var extendsType = substituter.Apply(ExtendsType);
        if (!environmentChanged && ReferenceEquals(checkType, CheckType) && ReferenceEquals(extendsType, ExtendsType))
        {
            return this;
        }

        IReadOnlyDictionary<string, TsType> substitutedBranchEnvironment = Environment is TypeParameterEnvironment typeParameterEnvironment
            ? new TypeParameterEnvironment(
                new Dictionary<string, TsType>(substitutedEnvironment, StringComparer.Ordinal),
                typeParameterEnvironment.DeclaredConstraints,
                typeParameterEnvironment.Owner)
            : substitutedEnvironment;
        var substituted = new InferenceConditionalType(
            checkType,
            extendsType,
            TrueTypeSyntax,
            FalseTypeSyntax,
            substitutedBranchEnvironment,
            InferIdentities,
            InferPlaceholders,
            resolver,
            DistributiveParameterName,
            DistributiveCheckParameter,
            TrueBranchParameterName,
            TrueBranchTupleDepth,
            InheritedFlowConstraints);
        substituted.AliasDisplayName = AliasDisplayName;
        substituted.RecursionIdentity = RecursionIdentity;
        return substituted;
    }

    private static bool HasUnresolved(TsType rawType, bool allowInfer, HashSet<TsType> active, int depth)
    {
        // Provenance: pinned typescript-go checker instantiateType uses a 100-level
        // recursive instantiation guard. A smaller inference-traversal cap silently
        // drops an obligation and lets conditional infer materialize `unknown` early.
        if (depth > 100)
        {
            return false;
        }

        var type = rawType;
        if (type is NamedObjectReference reference)
        {
            type = reference.Target;
        }
        else if (type is DeferredType)
        {
            type = TypeRelations.Materialize(type);
        }

        if (type is TypeParameterType)
        {
            return true;
        }

        if (type is InferTypePlaceholder)
        {
            return !allowInfer;
        }

        if (type is DeferredType)
        {
            return !allowInfer;
        }

        if (!active.Add(type))
        {
            return false;
        }

        try
        {
            return type switch
            {
                ArrayType array => HasUnresolved(array.ElementType, allowInfer, active, depth + 1),
                TupleType tuple => tuple.ElementTypes.Any(element => HasUnresolved(element, allowInfer, active, depth + 1)),
                UnionType union => union.Types.Any(member => HasUnresolved(member, allowInfer, active, depth + 1)),
                IntersectionType intersection => intersection.Types.Any(member => HasUnresolved(member, allowInfer, active, depth + 1)),
                FunctionType function => HasUnresolvedErasedCallSignature(
                    EraseSourceSignatureTypeParameters(function),
                    allowInfer,
                    active,
                    depth),
                ConstructorType constructor => HasUnresolvedErasedConstructSignature(
                    EraseSourceSignatureTypeParameters(constructor),
                    allowInfer,
                    active,
                    depth),
                ObjectType obj => HasUnresolvedObjectType(obj, allowInfer, active, depth),
                _ => false,
            };
        }
        finally
        {
            active.Remove(type);
        }
    }

    private static bool HasUnresolvedErasedCallSignature(
        FunctionType function,
        bool allowInfer,
        HashSet<TsType> active,
        int depth) =>
        HasUnresolved(function.ReturnType, allowInfer, active, depth + 1) ||
        function.Parameters.Any(parameter => HasUnresolved(parameter.Type, allowInfer, active, depth + 1)) ||
        function.ContextualThisType is not null &&
        HasUnresolved(function.ContextualThisType, allowInfer, active, depth + 1);

    private static bool HasUnresolvedErasedConstructSignature(
        ConstructorType constructor,
        bool allowInfer,
        HashSet<TsType> active,
        int depth) =>
        HasUnresolved(constructor.InstanceType, allowInfer, active, depth + 1) ||
        constructor.Parameters.Any(parameter => HasUnresolved(parameter.Type, allowInfer, active, depth + 1));

    private static bool HasUnresolvedObjectType(
        ObjectType obj,
        bool allowInfer,
        HashSet<TsType> active,
        int depth)
    {
        if (obj.TypeArguments is { Count: > 0 } args)
        {
            // A generic class value such as `typeof Keyed` carries its constructor's
            // type-parameter environment on the static object. Signature inference erases those
            // parameters to their base constraints before matching, so they do not make the
            // constructor stop participating in conditional inference.
            var signatureTypeParameters = new List<TypeParameterType>();
            foreach (var signature in obj.ConstructSignatures)
            {
                signatureTypeParameters.AddRange(signature.TypeParameters);
            }

            foreach (var signature in obj.CallSignatures)
            {
                signatureTypeParameters.AddRange(signature.TypeParameters);
            }

            // Instantiation-expression values (for example `typeof Keyed<unknown>` rebuilt by
            // InstantiateCallableExpressionTargetPart) retain the class's declared TypeArguments
            // map after their signatures were instantiated. With no signature type parameters
            // left to bind those entries, they are stale environment data rather than free type
            // parameters; treating them as unresolved kept InstanceType/Parameters deferred.
            if (signatureTypeParameters.Count > 0)
            {
                var signatureMapping = CreateBaseSignatureTypeParameterMapping(signatureTypeParameters);
                foreach (var argument in args.Values)
                {
                    var effective = signatureMapping is null
                        ? argument
                        : TypeRelations.Substitute(argument, signatureMapping);
                    if (HasUnresolved(effective, allowInfer, active, depth + 1))
                    {
                        return true;
                    }
                }
            }
        }

        return obj.Name is null && depth < 4 &&
            obj.Properties.Any(property => HasUnresolved(property.Type, allowInfer, active, depth + 1));
    }

    private static Dictionary<object, TsType>? CreateBaseSignatureTypeParameterMapping(
        IReadOnlyList<TypeParameterType> typeParameters)
    {
        if (typeParameters.Count == 0)
        {
            return null;
        }

        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        foreach (var parameter in typeParameters)
        {
            // Provenance: pinned typescript-go getBaseSignature maps generic signature
            // parameters to their resolved constraints and falls back to unknown. Explicit
            // defaults are intentionally not used as base constraints.
            mapping[parameter.Identity] = parameter.ActualConstraint ?? parameter.Constraint ?? PrimitiveType.Unknown;
        }

        for (var pass = 0; pass < Math.Max(1, typeParameters.Count - 1); pass++)
        {
            var changed = false;
            foreach (var parameter in typeParameters)
            {
                var current = mapping[parameter.Identity];
                var next = TypeRelations.Materialize(TypeRelations.Substitute(current, mapping));
                if (!ReferenceEquals(current, next))
                {
                    mapping[parameter.Identity] = next;
                    changed = true;
                }
            }

            if (!changed)
            {
                break;
            }
        }

        var boundIdentities = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var parameter in typeParameters)
        {
            boundIdentities.Add(parameter.Identity);
        }

        var emptyMapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        foreach (var parameter in typeParameters)
        {
            if (TypeRelations.MayContainUnmappedTypeParameter(
                    mapping[parameter.Identity],
                    boundIdentities,
                    emptyMapping,
                    new HashSet<TsType>(ReferenceEqualityComparer.Instance)))
            {
                // match upstream getBaseSignature's final eraser for remaining circular
                // signature-parameter dependencies.
                mapping[parameter.Identity] = PrimitiveType.Any;
            }
        }

        return mapping;
    }

    private static FunctionType EraseSourceSignatureTypeParameters(FunctionType function)
    {
        var mapping = CreateBaseSignatureTypeParameterMapping(function.TypeParameters);
        if (mapping is null)
        {
            return function;
        }

        return new FunctionType(
            function.Parameters.Select(parameter => parameter with
            {
                Type = TypeRelations.Materialize(TypeRelations.Substitute(parameter.Type, mapping)),
            }).ToArray(),
            TypeRelations.Materialize(TypeRelations.Substitute(function.ReturnType, mapping)),
            function.Name,
            typeParameters: [],
            typePredicate: function.TypePredicate is null
                ? null
                : function.TypePredicate with
                {
                    AssertedType = TypeRelations.Materialize(
                        TypeRelations.Substitute(function.TypePredicate.AssertedType, mapping)),
                },
            aliasDisplayName: function.AliasDisplayName,
            bivariantParameters: function.BivariantParameters,
            contextualThisType: function.ContextualThisType is null
                ? null
                : TypeRelations.Materialize(TypeRelations.Substitute(function.ContextualThisType, mapping)));
    }

    private static ConstructorType EraseSourceSignatureTypeParameters(ConstructorType constructor)
    {
        var mapping = CreateBaseSignatureTypeParameterMapping(constructor.TypeParameters);
        if (mapping is null)
        {
            return constructor;
        }

        return new ConstructorType(
            constructor.Parameters.Select(parameter => parameter with
            {
                Type = TypeRelations.Materialize(TypeRelations.Substitute(parameter.Type, mapping)),
            }).ToArray(),
            TypeRelations.Materialize(TypeRelations.Substitute(constructor.InstanceType, mapping)),
            constructor.Name,
            typeParameters: [],
            isAbstract: constructor.IsAbstract);
    }

    private static FunctionType EraseTargetSignatureTypeParameters(FunctionType function)
    {
        if (function.TypeParameters.Count == 0)
        {
            return function;
        }

        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        foreach (var parameter in function.TypeParameters)
        {
            mapping[parameter.Identity] = PrimitiveType.Any;
        }

        return new FunctionType(
            function.Parameters.Select(parameter => parameter with
            {
                Type = TypeRelations.Materialize(TypeRelations.Substitute(parameter.Type, mapping)),
            }).ToArray(),
            TypeRelations.Materialize(TypeRelations.Substitute(function.ReturnType, mapping)),
            function.Name,
            typeParameters: [],
            typePredicate: function.TypePredicate is null
                ? null
                : function.TypePredicate with
                {
                    AssertedType = TypeRelations.Materialize(
                        TypeRelations.Substitute(function.TypePredicate.AssertedType, mapping)),
                },
            aliasDisplayName: function.AliasDisplayName,
            bivariantParameters: function.BivariantParameters,
            contextualThisType: function.ContextualThisType is null
                ? null
                : TypeRelations.Materialize(TypeRelations.Substitute(function.ContextualThisType, mapping)));
    }

    private static ConstructorType EraseTargetSignatureTypeParameters(ConstructorType constructor)
    {
        if (constructor.TypeParameters.Count == 0)
        {
            return constructor;
        }

        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        foreach (var parameter in constructor.TypeParameters)
        {
            mapping[parameter.Identity] = PrimitiveType.Any;
        }

        return new ConstructorType(
            constructor.Parameters.Select(parameter => parameter with
            {
                Type = TypeRelations.Materialize(TypeRelations.Substitute(parameter.Type, mapping)),
            }).ToArray(),
            TypeRelations.Materialize(TypeRelations.Substitute(constructor.InstanceType, mapping)),
            constructor.Name,
            typeParameters: [],
            isAbstract: constructor.IsAbstract);
    }

    private static TsType CreateTupleTail(TupleType tuple, int start)
    {
        if (start >= tuple.ElementTypes.Count)
        {
            return new TupleType([], tuple.IsReadonly);
        }

        if (tuple.ElementTypes.Count - start == 1 &&
            tuple.IsRestElement(start) &&
            tuple.ElementTypes[start] is ArrayType restArray)
        {
            return restArray;
        }

        var count = tuple.ElementTypes.Count - start;
        var elements = new TsType[count];
        for (var i = 0; i < count; i++)
        {
            elements[i] = tuple.ElementTypes[start + i];
        }

        bool[]? optional = null;
        if (tuple.OptionalElements is { } optionalElements)
        {
            optional = new bool[count];
            for (var i = 0; i < count; i++)
            {
                optional[i] = start + i < optionalElements.Count && optionalElements[start + i];
            }
        }

        TsType[]? declared = null;
        if (tuple.DeclaredElementTypes is { } declaredElements)
        {
            declared = new TsType[count];
            for (var i = 0; i < count; i++)
            {
                declared[i] = start + i < declaredElements.Count
                    ? declaredElements[start + i]
                    : elements[i];
            }
        }

        bool[]? rest = null;
        if (tuple.RestElements is { } restElements)
        {
            rest = new bool[count];
            for (var i = 0; i < count; i++)
            {
                rest[i] = start + i < restElements.Count && restElements[start + i];
            }
        }

        return new TupleType(elements, tuple.IsReadonly, optional, declared, rest);
    }

    private static void BindInferTypes(
        TsType rawCheck,
        TsType rawPattern,
        Dictionary<object, TsType> bindings,
        HashSet<(object, object)> visited,
        IReadOnlyCollection<object> requiredIdentities,
        int depth)
    {
        // Provenance: pinned typescript-go internal/checker/checker.go instantiateType
        // guards recursive instantiation at depth 100; structural infer binding must
        // not fail precision before that shared guard.
        if (depth > 100)
        {
            return;
        }

        var pattern = TypeRelations.Materialize(rawPattern);
        if (pattern is not InferTypePlaceholder &&
            !ContainsInferPlaceholder(pattern, new HashSet<TsType>(ReferenceEqualityComparer.Instance), 0))
        {
            return;
        }

        var check = TypeOperations.MaterializeInferenceOperand(TypeRelations.Materialize(rawCheck));
        if (pattern is InferTypePlaceholder infer)
        {
            if (infer.Constraint is not null && !TypeRelations.IsAssignableTo(check, infer.Constraint))
            {
                return;
            }

            if (!bindings.TryGetValue(infer.Identity, out var existing))
            {
                bindings[infer.Identity] = check;
            }
            else if (!ReferenceEquals(existing, check))
            {
                bindings[infer.Identity] = UnionType.CreateFromResolvedTypes([existing, check]);
            }

            return;
        }

        if (pattern is ObjectType patternObject)
        {
            // Provenance: pinned typescript-go internal/checker/inference.go
            // inferFromTypes distributes a union or intersection source across the
            // structural target's properties by taking each constituent's apparent object.
            if (check is UnionType checkUnion)
            {
                foreach (var member in checkUnion.Types)
                {
                    BindInferTypes(member, patternObject, bindings, visited, requiredIdentities, depth + 1);
                }

                return;
            }

            if (check is IntersectionType checkIntersection)
            {
                foreach (var member in checkIntersection.Types)
                {
                    BindInferTypes(member, patternObject, bindings, visited, requiredIdentities, depth + 1);
                }

                return;
            }

            // Provenance: pinned typescript-go internal/checker/inference.go
            // inferFromTypes / inferFromObjectTypes. The apparent source type of Array<T> is
            // the ReadonlyArray<T> reference, so a target Array<U> or ReadonlyArray<U>
            // infers U from the source element type.
            if (check is ArrayType checkArray &&
                TryGetArrayPatternElementType(patternObject, out var patternElementType))
            {
                BindInferTypes(
                    checkArray.ElementType,
                    patternElementType,
                    bindings,
                    visited,
                    requiredIdentities,
                    depth + 1);
                return;
            }

            if (check is not ObjectType checkObject)
            {
                return;
            }

            if (!visited.Add((patternObject, checkObject)))
            {
                return;
            }

            if (patternObject.GenericSymbol is { } patternSymbol &&
                ReferenceEquals(patternSymbol, checkObject.GenericSymbol) &&
                patternObject.GenericArguments is { Count: > 0 } patternGenericArguments &&
                checkObject.GenericArguments is { Count: > 0 } checkGenericArguments &&
                patternGenericArguments.Count == checkGenericArguments.Count)
            {
                for (var i = 0; i < patternGenericArguments.Count; i++)
                {
                    BindInferTypes(checkGenericArguments[i], patternGenericArguments[i], bindings, visited, requiredIdentities, depth + 1);
                }
            }

            if (patternObject.TypeArguments is { Count: > 0 } patternArguments &&
                checkObject.TypeArguments is { Count: > 0 } checkArguments)
            {
                foreach (var pair in patternArguments)
                {
                    if (checkArguments.TryGetValue(pair.Key, out var checkArgument))
                    {
                        BindInferTypes(checkArgument, pair.Value, bindings, visited, requiredIdentities, depth + 1);
                    }
                }
            }

            foreach (var patternProperty in patternObject.Properties)
            {
                var checkProperty = checkObject.GetProperty(patternProperty.Key);
                if (checkProperty is not null)
                {
                    BindInferTypes(checkProperty.Type, patternProperty.Type, bindings, visited, requiredIdentities, depth + 1);
                }
            }

            return;
        }

        if (pattern is UnionType patternUnion)
        {
            BindInferFromUnion(check, patternUnion, bindings, visited, requiredIdentities, depth);
            return;
        }

        if (pattern is IntersectionType patternIntersection)
        {
            // Provenance: pinned typescript-go internal/checker/inference.go
            // inferToMultipleTypes. Infer from the whole source into each structural
            // intersection arm first, then defer naked type-variable arms so they do
            // not consume or shadow source constituents.
            var deferredPlaceholders = new List<TsType>();
            foreach (var patternMember in patternIntersection.Types)
            {
                if (!ContainsInferPlaceholder(patternMember, new HashSet<TsType>(ReferenceEqualityComparer.Instance), 0))
                {
                    continue;
                }

                if (patternMember is InferTypePlaceholder)
                {
                    deferredPlaceholders.Add(patternMember);
                    continue;
                }

                BindInferTypes(check, patternMember, bindings, visited, requiredIdentities, depth + 1);
            }

            foreach (var placeholder in deferredPlaceholders)
            {
                BindInferTypes(check, placeholder, bindings, visited, requiredIdentities, depth + 1);
            }

            return;
        }

        if (pattern is ArrayType patternArray)
        {
            if (check is ArrayType checkArray)
            {
                BindInferTypes(checkArray.ElementType, patternArray.ElementType, bindings, visited, requiredIdentities, depth + 1);
            }
            else if (check is TupleType checkTuple && checkTuple.ElementTypes.Count > 0)
            {
                // Provenance: pinned typescript-go internal/checker/inference.go
                // inferFromObjectTypes -> inferFromIndexTypes. An array-pattern inference
                // reads the tuple's numeric index value union; rest carriers contribute their
                // element type rather than the carrier array type itself.
                var elementTypes = new List<TsType>(checkTuple.ElementTypes.Count);
                for (var i = 0; i < checkTuple.ElementTypes.Count; i++)
                {
                    var elementType = checkTuple.ElementTypes[i];
                    if (checkTuple.IsRestElement(i))
                    {
                        elementType = TypeRelations.ProjectTupleRestCarrierElementType(elementType);
                    }

                    elementTypes.Add(elementType);
                }

                var numericElementType = elementTypes.Count == 1
                    ? elementTypes[0]
                    : new UnionType(elementTypes);
                BindInferTypes(numericElementType, patternArray.ElementType, bindings, visited, requiredIdentities, depth + 1);
            }

            return;
        }

        if (pattern is TupleType patternTuple && check is TupleType checkTupleSame)
        {
            var restIndex = TypeOperations.FindTupleRestIndex(patternTuple);
            var fixedCount = restIndex < 0 ? patternTuple.ElementTypes.Count : restIndex;
            if ((restIndex < 0 && patternTuple.ElementTypes.Count != checkTupleSame.ElementTypes.Count) ||
                checkTupleSame.ElementTypes.Count < fixedCount)
            {
                return;
            }

            for (var i = 0; i < fixedCount; i++)
            {
                BindInferTypes(checkTupleSame.ElementTypes[i], patternTuple.ElementTypes[i], bindings, visited, requiredIdentities, depth + 1);
            }

            if (restIndex >= 0)
            {
                BindInferTypes(
                    CreateTupleTail(checkTupleSame, fixedCount),
                    patternTuple.ElementTypes[restIndex],
                    bindings,
                    visited,
                    requiredIdentities,
                    depth + 1);
            }

            return;
        }

        if (pattern is TemplateLiteralType patternTemplate)
        {
            var matches = TypeOperations.InferTemplateLiteral(check, patternTemplate);
            if (matches is null)
            {
                // Provenance: pinned typescript-go internal/checker/inference.go
                // inferToTemplateLiteralType. A placeholder-only pattern that cannot match
                // infers never so instantiation cannot collapse to string and succeed.
                if (patternTemplate.Texts.All(static text => text.Length == 0))
                {
                    for (var i = 0; i < patternTemplate.Types.Count; i++)
                    {
                        BindInferTypes(
                            PrimitiveType.Never,
                            patternTemplate.Types[i],
                            bindings,
                            visited,
                            requiredIdentities,
                            depth + 1);
                    }
                }

                return;
            }

            for (var i = 0; i < Math.Min(matches.Count, patternTemplate.Types.Count); i++)
            {
                var match = matches[i];
                if (patternTemplate.Types[i] is InferTypePlaceholder { Constraint: { } constraint } &&
                    !TypeRelations.IsAssignableTo(match, constraint) &&
                    TypeOperations.ConvertTemplateLiteralInference(match, constraint) is { } converted)
                {
                    match = converted;
                }

                BindInferTypes(
                    match,
                    patternTemplate.Types[i],
                    bindings,
                    visited,
                    requiredIdentities,
                    depth + 1);
                if (requiredIdentities.All(bindings.ContainsKey))
                {
                    return;
                }
            }

            return;
        }

        if (pattern is FunctionType patternFunction)
        {
            var sourceSignatures = GetSourceCallSignatures(check);
            if (sourceSignatures.Count == 0)
            {
                return;
            }

            var targetFunction = EraseTargetSignatureTypeParameters(patternFunction);
            foreach (var sourceSignature in sourceSignatures)
            {
                var sourceFunction = EraseSourceSignatureTypeParameters(sourceSignature);
                if (sourceFunction.ContextualThisType is not null &&
                    targetFunction.ContextualThisType is not null)
                {
                    // Provenance: pinned typescript-go internal/checker/inference.go
                    // applyToParameterTypes compares leading this parameters before runtime ones.
                    BindInferTypes(
                        sourceFunction.ContextualThisType,
                        targetFunction.ContextualThisType,
                        bindings,
                        visited,
                        requiredIdentities,
                        depth + 1);
                    if (requiredIdentities.All(bindings.ContainsKey))
                    {
                        return;
                    }
                }

                BindInferFromSignature(
                    sourceFunction.Parameters,
                    sourceFunction.ReturnType,
                    sourceFunction.TypePredicate,
                    targetFunction.Parameters,
                    targetFunction.ReturnType,
                    targetFunction.TypePredicate,
                    bindings,
                    visited,
                    requiredIdentities,
                    depth);
                if (requiredIdentities.All(bindings.ContainsKey))
                {
                    return;
                }
            }

            return;
        }

        if (pattern is ConstructorType patternConstructor)
        {
            var sourceSignatures = GetSourceConstructSignatures(check);
            if (sourceSignatures.Count == 0)
            {
                return;
            }

            var targetConstructor = EraseTargetSignatureTypeParameters(patternConstructor);
            foreach (var sourceSignature in sourceSignatures)
            {
                var sourceConstructor = EraseSourceSignatureTypeParameters(sourceSignature);
                BindInferFromSignature(
                    sourceConstructor.Parameters,
                    sourceConstructor.InstanceType,
                    null,
                    targetConstructor.Parameters,
                    targetConstructor.InstanceType,
                    null,
                    bindings,
                    visited,
                    requiredIdentities,
                    depth);
                if (requiredIdentities.All(bindings.ContainsKey))
                {
                    return;
                }
            }

            return;
        }
    }

    private static IReadOnlyList<FunctionType> GetSourceCallSignatures(TsType rawCheck)
    {
        var signatures = new List<FunctionType>();
        Collect(rawCheck, signatures, new HashSet<TsType>(ReferenceEqualityComparer.Instance), 0);
        return signatures;

        static void Collect(TsType rawType, List<FunctionType> result, HashSet<TsType> active, int depth)
        {
            if (depth > 16)
            {
                return;
            }

            var type = rawType;
            if (type is NamedObjectReference named)
            {
                type = named.Target;
            }
            else if (type is DeferredTypeReference deferredReference)
            {
                type = deferredReference.Target;
            }

            if (type is DeferredType deferred)
            {
                type = TypeRelations.Materialize(deferred);
            }

            if (type is not FunctionType and not ObjectType and not IntersectionType)
            {
                return;
            }

            if (!active.Add(type))
            {
                return;
            }

            try
            {
                switch (type)
                {
                    case FunctionType function:
                        result.Add(function);
                        break;
                    case ObjectType obj:
                        var callSignatures = obj.CallSignatures;
                        if (!ReferenceEquals(callSignatures, ProvisionalTypeList<FunctionType>.Instance))
                        {
                            result.AddRange(callSignatures);
                        }

                        break;
                    case IntersectionType intersection:
                        foreach (var member in intersection.Types)
                        {
                            Collect(member, result, active, depth + 1);
                        }

                        break;
                }
            }
            finally
            {
                active.Remove(type);
            }
        }
    }

    private static IReadOnlyList<ConstructorType> GetSourceConstructSignatures(TsType rawCheck)
    {
        var signatures = new List<ConstructorType>();
        Collect(rawCheck, signatures, new HashSet<TsType>(ReferenceEqualityComparer.Instance), 0);
        return signatures;

        static void Collect(TsType rawType, List<ConstructorType> result, HashSet<TsType> active, int depth)
        {
            if (depth > 16)
            {
                return;
            }

            var type = rawType;
            if (type is NamedObjectReference named)
            {
                type = named.Target;
            }
            else if (type is DeferredTypeReference deferredReference)
            {
                type = deferredReference.Target;
            }

            if (type is DeferredType deferred)
            {
                type = TypeRelations.Materialize(deferred);
            }

            if (type is not ConstructorType and not ObjectType and not IntersectionType)
            {
                return;
            }

            if (!active.Add(type))
            {
                return;
            }

            try
            {
                switch (type)
                {
                    case ConstructorType constructor:
                        result.Add(constructor);
                        break;
                    case ObjectType obj:
                        var constructSignatures = obj.ConstructSignatures;
                        if (!ReferenceEquals(constructSignatures, ProvisionalTypeList<ConstructorType>.Instance))
                        {
                            result.AddRange(constructSignatures);
                        }

                        break;
                    case IntersectionType intersection:
                        foreach (var member in intersection.Types)
                        {
                            Collect(member, result, active, depth + 1);
                        }

                        break;
                }
            }
            finally
            {
                active.Remove(type);
            }
        }
    }

    private static bool TryGetArrayPatternElementType(ObjectType patternObject, out TsType elementType)
    {
        if (patternObject.GenericSymbol is InterfaceSymbol { Name: "Array" or "ReadonlyArray" } &&
            patternObject.GenericArguments is { Count: 1 } genericArguments)
        {
            elementType = genericArguments[0];
            return true;
        }

        if (patternObject.Name is "Array" or "ReadonlyArray" &&
            patternObject.TypeArguments is { Count: 1 } typeArguments)
        {
            elementType = typeArguments.Values.First();
            return true;
        }

        elementType = null!;
        return false;
    }

    private static void BindInferFromSignature(
        IReadOnlyList<ParameterType> sourceParameters,
        TsType sourceReturnType,
        TypePredicateInfo? sourcePredicate,
        IReadOnlyList<ParameterType> targetParameters,
        TsType targetReturnType,
        TypePredicateInfo? targetPredicate,
        Dictionary<object, TsType> bindings,
        HashSet<(object, object)> visited,
        IReadOnlyCollection<object> requiredIdentities,
        int depth)
    {
        // Provenance: pinned typescript-go inferFromSignature applies parameter inference
        // before return-type inference.
        for (var i = 0; i < targetParameters.Count; i++)
        {
            if (requiredIdentities.All(bindings.ContainsKey))
            {
                return;
            }

            var targetParameter = targetParameters[i];
            if (targetParameter.IsRest)
            {
                BindInferTypes(
                    CreateRestParameterInferenceType(sourceParameters, i),
                    targetParameter.Type,
                    bindings,
                    visited,
                    requiredIdentities,
                    depth + 1);
                break;
            }

            if (i >= sourceParameters.Count)
            {
                break;
            }

            BindInferTypes(
                sourceParameters[i].Type,
                targetParameter.Type,
                bindings,
                visited,
                requiredIdentities,
                depth + 1);
        }

        if (requiredIdentities.All(bindings.ContainsKey))
        {
            return;
        }

        if (targetPredicate is not null && sourcePredicate is not null)
        {
            BindInferTypes(
                sourcePredicate.AssertedType,
                targetPredicate.AssertedType,
                bindings,
                visited,
                requiredIdentities,
                depth + 1);
            return;
        }

        BindInferTypes(
            sourceReturnType,
            targetReturnType,
            bindings,
            visited,
            requiredIdentities,
            depth + 1);
    }

    private static TsType CreateRestParameterInferenceType(
        IReadOnlyList<ParameterType> parameters,
        int startIndex)
    {
        if (startIndex >= parameters.Count)
        {
            return new TupleType([]);
        }

        if (startIndex == parameters.Count - 1 && parameters[^1].IsRest)
        {
            var onlyRest = TypeRelations.Materialize(parameters[^1].Type);
            return onlyRest is ArrayType or TupleType
                ? onlyRest
                : new ArrayType(onlyRest);
        }

        var elementTypes = new List<TsType>();
        var optionalElements = new List<bool>();
        var restElements = new List<bool>();
        var hasOptional = false;
        var hasRest = false;
        for (var i = startIndex; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            if (parameter.IsRest)
            {
                var restType = TypeRelations.Materialize(parameter.Type);
                if (restType is TupleType tuple)
                {
                    for (var j = 0; j < tuple.ElementTypes.Count; j++)
                    {
                        elementTypes.Add(tuple.ElementTypes[j]);
                        optionalElements.Add(tuple.IsOptionalElement(j));
                        restElements.Add(tuple.IsRestElement(j));
                        hasOptional |= tuple.IsOptionalElement(j);
                        hasRest |= tuple.IsRestElement(j);
                    }
                }
                else
                {
                    elementTypes.Add(restType is ArrayType ? restType : new ArrayType(restType));
                    optionalElements.Add(false);
                    restElements.Add(true);
                    hasRest = true;
                }

                break;
            }

            elementTypes.Add(parameter.Type);
            optionalElements.Add(parameter.IsOptional);
            restElements.Add(false);
            hasOptional |= parameter.IsOptional;
        }

        return new TupleType(
            elementTypes,
            optionalElements: hasOptional ? optionalElements : null,
            restElements: hasRest ? restElements : null);
    }

    private static void BindInferFromUnion(
        TsType rawCheck,
        UnionType patternUnion,
        Dictionary<object, TsType> bindings,
        HashSet<(object, object)> visited,
        IReadOnlyCollection<object> requiredIdentities,
        int depth)
    {
        var check = TypeRelations.Materialize(rawCheck);
        IReadOnlyList<TsType> checkMembers = check is UnionType checkUnion ? checkUnion.Types : [check];
        var remainingCheck = checkMembers.ToList();
        var nakedPlaceholders = new List<InferTypePlaceholder>();
        var nestedPatterns = new List<TsType>();
        var fixedPatterns = new List<TsType>();
        foreach (var rawPatternMember in patternUnion.Types)
        {
            var patternMember = TypeRelations.Materialize(rawPatternMember);
            if (TryGetNakedInferPlaceholder(patternMember, out var nakedPlaceholder))
            {
                nakedPlaceholders.Add(nakedPlaceholder);
            }
            else if (ContainsInferPlaceholder(patternMember, new HashSet<TsType>(ReferenceEqualityComparer.Instance), 0))
            {
                nestedPatterns.Add(patternMember);
            }
            else
            {
                fixedPatterns.Add(patternMember);
            }
        }

        // Provenance: pinned typescript-go internal/checker/inference.go inferFromTypes /
        // inferToMultipleTypes. Exact source/target constituents are matched and removed first
        // (including string and number literal-to-primitive base matches).
        foreach (var fixedPattern in fixedPatterns)
        {
            for (var i = remainingCheck.Count - 1; i >= 0; i--)
            {
                if (IsExactUnionInferenceMatch(remainingCheck[i], fixedPattern))
                {
                    remainingCheck.RemoveAt(i);
                }
            }
        }

        var sourcesBeforeNestedMatching = remainingCheck.ToList();
        var matchedByNestedPattern = new bool[remainingCheck.Count];
        foreach (var nestedPattern in nestedPatterns)
        {
            for (var i = 0; i < remainingCheck.Count; i++)
            {
                if (TryInferNestedUnionPattern(
                        remainingCheck[i],
                        nestedPattern,
                        bindings,
                        visited,
                        requiredIdentities,
                        depth,
                        out var madeInference) && madeInference)
                {
                    matchedByNestedPattern[i] = true;
                }
            }
        }

        var unmatchedSources = new List<TsType>();
        for (var i = 0; i < remainingCheck.Count; i++)
        {
            if (!matchedByNestedPattern[i])
            {
                unmatchedSources.Add(remainingCheck[i]);
            }
        }

        if (nakedPlaceholders.Count == 0)
        {
            return;
        }

        TsType candidate;
        if (nakedPlaceholders.Count == 1 && unmatchedSources.Count > 0)
        {
            candidate = CreateInferenceUnion(unmatchedSources);
        }
        else if (sourcesBeforeNestedMatching.Count > 0)
        {
            candidate = CreateInferenceUnion(sourcesBeforeNestedMatching);
        }
        else
        {
            candidate = check;
        }

        foreach (var placeholder in nakedPlaceholders)
        {
            TryBindInferencePlaceholder(placeholder, candidate, bindings);
        }
    }

    private static bool TryGetNakedInferPlaceholder(TsType rawType, out InferTypePlaceholder placeholder)
    {
        var type = rawType;
        while (type is NamedObjectReference named)
        {
            type = named.Target;
        }
        while (type is DeferredTypeReference reference)
        {
            type = reference.Target;
        }

        if (type is InferTypePlaceholder infer)
        {
            placeholder = infer;
            return true;
        }

        placeholder = null!;
        return false;
    }

    private static bool IsExactUnionInferenceMatch(TsType rawSource, TsType rawTarget)
    {
        var source = TypeRelations.Materialize(rawSource);
        var target = TypeRelations.Materialize(rawTarget);
        if (TypeRelations.AreIdentical(source, target))
        {
            return true;
        }

        return target is PrimitiveType { DisplayName: "string" } &&
               source is LiteralType { BaseType.DisplayName: "string" } ||
               target is PrimitiveType { DisplayName: "number" } &&
               source is LiteralType { BaseType.DisplayName: "number" };
    }

    private static bool TryInferNestedUnionPattern(
        TsType source,
        TsType pattern,
        Dictionary<object, TsType> bindings,
        HashSet<(object, object)> visited,
        IReadOnlyCollection<object> requiredIdentities,
        int depth,
        out bool madeInference)
    {
        madeInference = false;
        var localBindings = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        var trialVisited = new HashSet<(object, object)>(visited);
        BindInferTypes(source, pattern, localBindings, trialVisited, requiredIdentities, depth + 1);
        if (localBindings.Count == 0)
        {
            return false;
        }

        var substitutedPattern = TypeRelations.MaterializeFresh(
            TypeRelations.Substitute(pattern, localBindings));
        if (!TypeRelations.IsAssignableTo(source, substitutedPattern))
        {
            return false;
        }

        MergeInferenceBindings(bindings, localBindings);
        madeInference = true;
        return true;
    }

    private static TsType CreateInferenceUnion(IReadOnlyList<TsType> members)
    {
        if (members.Count == 1)
        {
            return members[0];
        }

        var flattened = new List<TsType>(members.Count);
        foreach (var member in members)
        {
            if (member is UnionType union)
            {
                flattened.AddRange(union.Types);
            }
            else
            {
                flattened.Add(member);
            }
        }

        return new UnionType(flattened);
    }

    private static void MergeInferenceBindings(
        Dictionary<object, TsType> destination,
        Dictionary<object, TsType> source)
    {
        foreach (var (identity, candidate) in source)
        {
            MergeInferenceBinding(destination, identity, candidate);
        }
    }

    private static void MergeInferenceBinding(
        Dictionary<object, TsType> bindings,
        object identity,
        TsType candidate)
    {
        if (!bindings.TryGetValue(identity, out var existing))
        {
            bindings[identity] = candidate;
            return;
        }

        if (ReferenceEquals(existing, candidate) || TypeRelations.AreIdentical(existing, candidate))
        {
            return;
        }

        bindings[identity] = CreateInferenceUnion([existing, candidate]);
    }

    private static bool TryBindInferencePlaceholder(
        InferTypePlaceholder placeholder,
        TsType candidate,
        Dictionary<object, TsType> bindings)
    {
        if (placeholder.Constraint is not null && !TypeRelations.IsAssignableTo(candidate, placeholder.Constraint))
        {
            return false;
        }

        MergeInferenceBinding(bindings, placeholder.Identity, candidate);
        return true;
    }

    private static bool ContainsInferPlaceholder(TsType rawType, HashSet<TsType> active, int depth)
    {
        if (depth > 16)
        {
            return true;
        }

        var type = rawType;
        while (type is NamedObjectReference named)
        {
            type = named.Target;
        }
        while (type is DeferredTypeReference reference)
        {
            type = reference.Target;
        }

        if (type is InferTypePlaceholder)
        {
            return true;
        }

        if (type is PrimitiveType or LiteralType or ErrorType or TypeParameterType or OpaqueType)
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
                ArrayType array => ContainsInferPlaceholder(array.ElementType, active, depth + 1),
                TupleType tuple => tuple.ElementTypes.Any(element => ContainsInferPlaceholder(element, active, depth + 1)),
                TemplateLiteralType template => template.Types.Any(member => ContainsInferPlaceholder(member, active, depth + 1)),
                TypeResolver.StringMappingType stringMapping => ContainsInferPlaceholder(stringMapping.Target, active, depth + 1),
                UnionType union => union.Types.Any(member => ContainsInferPlaceholder(member, active, depth + 1)),
                IntersectionType intersection => intersection.Types.Any(member => ContainsInferPlaceholder(member, active, depth + 1)),
                FunctionType function => ContainsInferPlaceholder(function.ReturnType, active, depth + 1) ||
                    function.Parameters.Any(parameter => ContainsInferPlaceholder(parameter.Type, active, depth + 1)) ||
                    (function.ContextualThisType is not null && ContainsInferPlaceholder(function.ContextualThisType, active, depth + 1)) ||
                    function.TypeParameters.Any(parameter => parameter.Constraint is not null && ContainsInferPlaceholder(parameter.Constraint, active, depth + 1)),
                ConstructorType constructor => ContainsInferPlaceholder(constructor.InstanceType, active, depth + 1) ||
                    constructor.Parameters.Any(parameter => ContainsInferPlaceholder(parameter.Type, active, depth + 1)) ||
                    constructor.TypeParameters.Any(parameter => parameter.Constraint is not null && ContainsInferPlaceholder(parameter.Constraint, active, depth + 1)),
                ObjectType obj => (obj.TypeArguments is { Count: > 0 } arguments &&
                        arguments.Values.Any(value => ContainsInferPlaceholder(value, active, depth + 1))) ||
                    (obj.Name is null &&
                        obj.Properties.Any(property => ContainsInferPlaceholder(property.Type, active, depth + 1))),
                _ => true,
            };
        }
        finally
        {
            active.Remove(type);
        }
    }
}

internal sealed class SyntaxIdentityComparer<T> : IEqualityComparer<T>
    where T : SyntaxNode
{
    public static readonly SyntaxIdentityComparer<T> Instance = new();

    private SyntaxIdentityComparer()
    {
    }

    public bool Equals(T? left, T? right) => ReferenceEquals(left, right);

    public int GetHashCode(T node) => node.GetHashCode();
}

public sealed class TypeResolver
{
    private const int MaxCachedSimpleObjectTypes = 256;
    internal static readonly object ThisTypeIdentity = new();
    internal static readonly TypeParameterType ThisType = new("this", identity: ThisTypeIdentity);
    internal static readonly IReadOnlyDictionary<object, TsType> PolymorphicThisProbeMapping =
        new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance)
        {
            [ThisTypeIdentity] = PrimitiveType.Any,
        };

    private static readonly IReadOnlyDictionary<string, TsType> EmptyEnvironment = ImmutableDictionary<string, TsType>.Empty;
    private static readonly UnionType PropertyKeyType = new(
        [PrimitiveType.String, PrimitiveType.Number, PrimitiveType.Symbol]);
    // Provenance: pinned typescript-go internal/checker/checker.go typeofType / flow.go
    // typeofNEFacts. `typeof` yields the eight-name string-literal union in canonical order.
    internal static readonly UnionType TypeOfType = new(new List<TsType>
    {
        new LiteralType(new ExpressionSyntaxValue("\"bigint\""), PrimitiveType.String),
        new LiteralType(new ExpressionSyntaxValue("\"boolean\""), PrimitiveType.String),
        new LiteralType(new ExpressionSyntaxValue("\"function\""), PrimitiveType.String),
        new LiteralType(new ExpressionSyntaxValue("\"number\""), PrimitiveType.String),
        new LiteralType(new ExpressionSyntaxValue("\"object\""), PrimitiveType.String),
        new LiteralType(new ExpressionSyntaxValue("\"string\""), PrimitiveType.String),
        new LiteralType(new ExpressionSyntaxValue("\"symbol\""), PrimitiveType.String),
        new LiteralType(new ExpressionSyntaxValue("\"undefined\""), PrimitiveType.String),
    });
    private static readonly ArrayType AnyReadonlyArrayType = new(PrimitiveType.Any, isReadonly: true);
    private SourceText _source;
    private DiagnosticBag _diagnostics;
    private readonly IReadOnlyDictionary<string, TypeSymbol> _types;
    private readonly IReadOnlyDictionary<string, ValueSymbol> _values;
    private readonly Func<ValueSymbol, TsType>? _resolveValueType;
    private readonly BundledLibraryLoader? _libraries;
    private readonly IReadOnlyDictionary<string, ModuleBinder>? _umdNamespaceTargets;
    private readonly SemanticProgramContext _programContext;
    private readonly Dictionary<InterfaceDeclarationSyntax, HashSet<string>> _resolvingInterfaces = new(SyntaxIdentityComparer<InterfaceDeclarationSyntax>.Instance);
    private readonly Dictionary<InterfaceDeclarationSyntax, Dictionary<string, ActiveInterfaceResolution>> _activeInterfaceResolutions =
        new(SyntaxIdentityComparer<InterfaceDeclarationSyntax>.Instance);
    private readonly HashSet<InterfaceDeclarationSyntax> _resolvingNonGenericInterfaces = new(SyntaxIdentityComparer<InterfaceDeclarationSyntax>.Instance);

    private enum ProvisionalInterfaceResolutionKind
    {
        IndexSignatures,
        CallSignatures,
        ConstructSignatures,
        KeyOfType,
    }

    private sealed class ProvisionalInterfaceResolutionFrame(
        ProvisionalInterfaceResolutionKind kind,
        TypeResolver resolver,
        InterfaceDeclarationSyntax declaration,
        TsType?[] arguments)
    {
        internal ProvisionalInterfaceResolutionKind Kind { get; } = kind;

        internal TypeResolver Resolver { get; } = resolver;

        internal InterfaceDeclarationSyntax Declaration { get; } = declaration;

        internal TsType?[] Arguments { get; } = arguments;
    }

    [ThreadStatic]
    private static List<ProvisionalInterfaceResolutionFrame>? t_provisionalInterfaceResolutionFrames;

    private readonly HashSet<ClassDeclarationSyntax> _resolvingClasses = new(SyntaxIdentityComparer<ClassDeclarationSyntax>.Instance);
    private readonly HashSet<ClassExpressionSyntax> _resolvingClassExpressions = new(SyntaxIdentityComparer<ClassExpressionSyntax>.Instance);
    private readonly HashSet<ClassExpressionSyntax> _resolvingClassExpressionStaticProperties = new(SyntaxIdentityComparer<ClassExpressionSyntax>.Instance);
    private readonly Dictionary<ClassExpressionSyntax, ClassSymbol> _classExpressionSymbols = new(SyntaxIdentityComparer<ClassExpressionSyntax>.Instance);
    private readonly Dictionary<ClassExpressionSyntax, string> _classExpressionInferredNames = new(SyntaxIdentityComparer<ClassExpressionSyntax>.Instance);
    private readonly HashSet<ClassDeclarationSyntax> _resolvingClassArrayElementTypes = new(SyntaxIdentityComparer<ClassDeclarationSyntax>.Instance);
    private readonly HashSet<TypeParameterSyntax> _reportedCircularTypeParameterDefaults = new(SyntaxIdentityComparer<TypeParameterSyntax>.Instance);
    private readonly Dictionary<TypeParameterSyntax, TypeParameterDefaultEntry> _resolvedTypeParameterDefaults =
        new(SyntaxIdentityComparer<TypeParameterSyntax>.Instance);
    private readonly Dictionary<TypeParameterSyntax, NamespaceScope> _typeParameterDeclarationScopes =
        new(SyntaxIdentityComparer<TypeParameterSyntax>.Instance);
    private bool _typeParameterDefaultsChecked;

    [ThreadStatic]
    private static List<(TypeResolver Owner, TypeParameterSyntax Parameter)>? t_suppressedResolvingTypeParameterDefaults;

    [ThreadStatic]
    private static List<(TypeResolver Owner, TypeParameterSyntax Parameter)>? t_instantiatingTypeParameterDefaults;

    private enum TypeParameterDefaultState
    {
        Resolving,
        Resolved,
        Circular,
    }

    private sealed class TypeParameterDefaultEntry
    {
        public TypeParameterDefaultState State { get; set; }

        public TsType? DefaultType { get; set; }

        public bool DependsOnTypeParameters { get; set; }
    }

    private static readonly TypeParameterDefaultEntry NoTypeParameterDefault = new()
    {
        State = TypeParameterDefaultState.Resolved,
    };

    internal sealed class InterfaceThisMembers
    {
        private TypeResolver? _resolver;
        private InterfaceDeclarationSyntax? _declaration;
        private IReadOnlyDictionary<string, TsType>? _memberEnvironment;
        private InterfaceSymbol? _owner;
        private InterfaceThisBinding? _binding;

        internal IReadOnlyList<TsProperty>? Properties { get; set; }

        internal void Initialize(
            TypeResolver resolver,
            InterfaceDeclarationSyntax declaration,
            IReadOnlyDictionary<string, TsType> memberEnvironment,
            InterfaceSymbol? owner = null,
            InterfaceThisBinding? binding = null)
        {
            _resolver = resolver;
            _declaration = declaration;
            _memberEnvironment = memberEnvironment;
            _owner = owner;
            _binding = binding;
        }

        internal IReadOnlyList<TsProperty> GetProperties() =>
            Properties ?? ProvisionalTypeList<TsProperty>.Instance;

        internal TsProperty? GetProperty(string name)
        {
            if (Properties is { } properties)
            {
                for (var i = 0; i < properties.Count; i++)
                {
                    if (properties[i].MatchesName(name))
                    {
                        return properties[i];
                    }
                }

                return null;
            }

            if (_owner is { } owner && _memberEnvironment is { } ownerEnvironment)
            {
                return owner.TryGetProvisionalProperty(name, ownerEnvironment, _binding);
            }

            return _resolver is { } resolver &&
                   _declaration is { } declaration &&
                   _memberEnvironment is { } memberEnvironment
                ? resolver.TryGetActiveInterfaceProperty(declaration, name, memberEnvironment)
                : null;
        }

        internal TsType? GetKeyOfType()
        {
            if (_owner is { } owner && _memberEnvironment is { } ownerEnvironment)
            {
                return owner.TryGetProvisionalKeyOfType(ownerEnvironment, _binding);
            }

            return _resolver is { } resolver &&
                   _declaration is { } declaration &&
                   _memberEnvironment is { } memberEnvironment
                ? resolver.TryGetProvisionalInterfaceKeyOfType(
                    declaration,
                    memberEnvironment,
                    _owner,
                    _binding)
                : null;
        }
    }

    internal sealed class InterfaceThisBinding(InterfaceThisMembers members, TsType thisType)
    {
        internal InterfaceThisMembers Members { get; } = members;

        internal TsType ThisType { get; } = thisType;

        internal bool Initialized { get; set; }
    }

    private sealed class ActiveInterfaceResolution(IReadOnlyDictionary<string, TsType> memberEnvironment)
    {
        internal IReadOnlyDictionary<string, TsType> MemberEnvironment { get; set; } = memberEnvironment;

        internal IReadOnlyList<TsProperty>? ProvisionalProperties { get; set; }
    }

    [ThreadStatic]
    private static Dictionary<TypeSymbol, HashSet<TypeParameterSyntax>>? t_resolvingDeclaredConstraints;
    private readonly Dictionary<string, NamespaceScope> _namespaces = new(StringComparer.Ordinal);
    private readonly Dictionary<ModuleBlockSyntax, NamespaceScope> _namespaceBlockScopes =
        new(SyntaxIdentityComparer<ModuleBlockSyntax>.Instance);
    private readonly Stack<NamespaceScope> _namespaceScopes = new();
    private readonly Dictionary<SyntaxNode, NamespaceScope> _declarationNamespaces = new(SyntaxIdentityComparer<SyntaxNode>.Instance);
    private readonly Dictionary<string, NamespaceScope?> _globalNamespaceScopes = new(StringComparer.Ordinal);
    private readonly HashSet<TypeSyntax> _reportedCircularMappedConstraints = new(SyntaxIdentityComparer<TypeSyntax>.Instance);
    private readonly HashSet<TypeParameterSyntax> _reportedCircularConstraints = new(SyntaxIdentityComparer<TypeParameterSyntax>.Instance);
    private readonly HashSet<ComputedPropertyNameSyntax> _checkedComputedPropertyNames = new(SyntaxIdentityComparer<ComputedPropertyNameSyntax>.Instance);
    private readonly Dictionary<ComputedPropertyNameSyntax, TsType> _evaluatedComputedPropertyTypes =
        new(SyntaxIdentityComparer<ComputedPropertyNameSyntax>.Instance);
    private readonly HashSet<SyntaxNode> _checkedDuplicateMemberContainers = new(SyntaxIdentityComparer<SyntaxNode>.Instance);
    private readonly HashSet<ObjectTypeSyntax> _checkedObjectTypeIndexConstraints =
        new(SyntaxIdentityComparer<ObjectTypeSyntax>.Instance);
    private readonly HashSet<SyntaxNode> _validatedIndexSignatures = new(SyntaxIdentityComparer<SyntaxNode>.Instance);
    private readonly Stack<PropertySignatureSyntax> _resolvingPropertySignatures = new();
    private readonly HashSet<(int NameStart, int TypeStart)> _reportedCircularPropertyAnnotations = new();
    private readonly HashSet<TypeSyntax> _reportedRequiredAfterOptionalTupleElements = new(SyntaxIdentityComparer<TypeSyntax>.Instance);
    private readonly HashSet<TypeSyntax> _reportedInvalidTupleRestElements = new(SyntaxIdentityComparer<TypeSyntax>.Instance);
    private readonly HashSet<TypeSyntax> _activeTupleRestElementValidations = new(SyntaxIdentityComparer<TypeSyntax>.Instance);
    private readonly HashSet<ThisTypeSyntax> _reportedThisTypeAvailability = new(SyntaxIdentityComparer<ThisTypeSyntax>.Instance);
    private int _interfaceHeritageResolutionDepth;
    private readonly Stack<IReadOnlyDictionary<string, TypeQueryBinding>> _typeQueryValueBindings = new();
    private readonly Dictionary<BindingElementSyntax, TypeQueryBinding> _typeQueryBindingsByElement =
        new(SyntaxIdentityComparer<BindingElementSyntax>.Instance);
    private readonly List<TypeQueryBinding> _unusedRenamedBindingCandidates = [];
    private readonly Dictionary<TypeSymbol, IReadOnlyList<TypeParameterType>> _declaredTypeParametersCache =
        new(ReferenceEqualityComparer.Instance);
    private SourceText? _simpleObjectTypeCacheSource;
    private Dictionary<long, CachedSimpleObjectType>? _simpleObjectTypeCache;
    private readonly HashSet<SyntaxNode> _checkedTypeArgumentReferences =
        new(SyntaxIdentityComparer<SyntaxNode>.Instance);
    private readonly List<DeferredTypeArgumentConstraint> _deferredTypeArgumentConstraints = [];
    private readonly HashSet<SyntaxNode> _enqueuedDeferredTypeArgumentConstraintNodes =
        new(SyntaxIdentityComparer<SyntaxNode>.Instance);
    private readonly HashSet<SyntaxNode> _replayedDeferredTypeArgumentConstraintNodes =
        new(SyntaxIdentityComparer<SyntaxNode>.Instance);
    private sealed record DeferredTypeArgumentConstraint(
        TypeSymbol Symbol,
        IReadOnlyList<TypeParameterSyntax> TypeParameters,
        IReadOnlyList<TsType> Arguments,
        IReadOnlyList<TypeSyntax> TypeArgumentSyntaxes,
        TextSpan ReferenceSpan,
        IReadOnlyDictionary<string, TsType>? Environment,
        SyntaxNode ConstraintCheckNode);
    private readonly HashSet<MappedTypeSyntax> _checkedMappedTypeKeyConstraints =
        new(SyntaxIdentityComparer<MappedTypeSyntax>.Instance);
    private readonly HashSet<InferTypeSyntax> _reportedIllegalInferDeclarations =
        new(SyntaxIdentityComparer<InferTypeSyntax>.Instance);
    private readonly HashSet<IndexedAccessTypeSyntax> _reportedInvalidGenericIndexedAccesses =
        new(SyntaxIdentityComparer<IndexedAccessTypeSyntax>.Instance);
    private readonly List<(object Identity, TsType Constraint)> _conditionalTrueBranchConstraints = [];
    private readonly List<ActiveConditionalFlowConstraint> _conditionalFlowConstraints = [];
    private readonly HashSet<ConditionalTypeSyntax> _diagnosticallyCheckedConditionals =
        new(SyntaxIdentityComparer<ConditionalTypeSyntax>.Instance);
    private readonly UnionOrIntersectionPropertyResolver _defaultUnionOrIntersectionPropertyResolver = new();
    private bool _reportedUnusedRenamedBindings;
    private TextSpan? _currentTypeReferenceSpan;
    private TextSpan? _currentTypeReferenceNameSpan;
    private int _diagnosticSuppressionDepth;
    private int _conditionalBranchDiagnosticDepth;
    private int _conditionalExtendsDepth;
    private int _conditionalFlowParameterDepth;

    // Object member annotations are resolved eagerly by this resolver even though the pinned
    // checker leaves them lazy. Track resolver-level alias instantiations so a same-argument
    // re-entry from an object property can remain a TypeAliasReference until the outer
    // instantiation has populated its cache.
    [ThreadStatic]
    private static List<ActiveAliasInstantiation>? t_activeAliasInstantiations;

    [ThreadStatic]
    private static int t_objectPropertyTypeBoundaryDepth;

    [ThreadStatic]
    private static int t_typeParameterConstraintBoundaryDepth;

    [ThreadStatic]
    private static List<TypeParameterSyntax>? t_resolvingTypeParameterConstraints;

    [ThreadStatic]
    private static List<BranchDiagnosticAliasInstantiation>? t_branchDiagnosticAliasInstantiations;

    [ThreadStatic]
    private static int t_aliasInstantiationDepth;

    [ThreadStatic]
    private static int t_lazyConditionalBranchResolutionDepth;

    [ThreadStatic]
    private static int t_conditionalBranchDiagnosticDepth;

    internal static bool IsResolvingAliasInstantiation => t_aliasInstantiationDepth > 0;

    internal static bool IsResolvingLazyConditionalBranch => t_lazyConditionalBranchResolutionDepth > 0;

    internal static bool IsResolvingConditionalBranchDiagnostics => t_conditionalBranchDiagnosticDepth > 0;

    internal static AliasInstantiationScope EnterAliasInstantiation()
    {
        t_aliasInstantiationDepth++;
        return default;
    }

    internal static LazyConditionalBranchScope EnterLazyConditionalBranchResolution()
    {
        t_lazyConditionalBranchResolutionDepth++;
        return default;
    }

    private static ConditionalBranchDiagnosticScope EnterConditionalBranchDiagnostics()
    {
        t_conditionalBranchDiagnosticDepth++;
        return default;
    }

    internal readonly struct AliasInstantiationScope : IDisposable
    {
        public void Dispose() => t_aliasInstantiationDepth--;
    }

    internal readonly struct LazyConditionalBranchScope : IDisposable
    {
        public void Dispose() => t_lazyConditionalBranchResolutionDepth--;
    }

    private readonly struct ConditionalBranchDiagnosticScope : IDisposable
    {
        public void Dispose() => t_conditionalBranchDiagnosticDepth--;
    }

    private readonly record struct BranchDiagnosticAliasInstantiation(
        TypeAliasSymbol Alias,
        InstantiationKey ArgumentsKey);

    private readonly record struct CachedSimpleObjectProperty(
        string Name,
        TsType Type,
        bool IsOptional,
        bool IsReadonly);

    private readonly record struct CachedSimpleObjectType(
        TextSpan Span,
        CachedSimpleObjectProperty[] Properties);

    private readonly record struct ActiveConditionalFlowConstraint(
        ConditionalFlowConstraint Flow,
        int ParameterDepth);

    internal bool PreferLibraryTypes =>
        _libraries is not null && _source.FilePath.StartsWith("<bundled>/", StringComparison.Ordinal);

    private static readonly string[] s_externalModuleExtensions =
        [".d.ts", ".d.mts", ".d.cts", ".tsx", ".mts", ".cts", ".ts"];

    internal static string? GetExternalModuleSpecifier(SourceText source)
    {
        if (string.IsNullOrEmpty(source.FilePath) || source.FilePath[0] == '<')
        {
            return null;
        }

        var normalized = source.FilePath.Replace('\\', '/');
        foreach (var extension in s_externalModuleExtensions)
        {
            if (normalized.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                return normalized[..^extension.Length];
            }
        }

        return normalized;
    }

    internal SourceFileSyntax? SourceFile { get; set; }

    internal SemanticQueryRecorder? QueryRecorder { get; set; }

    internal SemanticProgramContext ProgramContext => _programContext;

    public Func<string, ValueSymbol?>? LocalValueLookup { get; set; }

    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    // internal/checker/checker.go isSymbolUsedInConditionBody. The oracle traverses the
    // condition body AST and resolves identifiers inside type queries to their value
    // symbols. Surface those resolved query roots while the source span is still known.
    internal Action<ValueSymbol, TextSpan>? TypeQueryValueReferenceRecorder { get; set; }

    internal Func<TsType, IReadOnlyList<TsType>, TextSpan, TsType>? TypeQueryInstantiator { get; set; }

    public Func<string, ValueSymbol?>? ProgramGlobalValueLookup { get; set; }

    internal bool IncludeLocalValuesInGlobalThis { get; set; }

    internal Func<string, ValueSymbol?>? GlobalThisScriptValueLookup { get; set; }

    internal ObjectType GlobalThisValueType => GetGlobalThisType();

    private ObjectType? _globalThisType;

    [ThreadStatic]
    private static int t_globalThisLibraryLookupDepth;

    public Func<string, TypeSymbol?>? LocalTypeLookup { get; set; }

    internal Func<string, TypeSymbol?>? GlobalTypeLookup { get; set; }

    internal Func<IReadOnlyCollection<string>>? GlobalExportNamesLookup { get; set; }

    /// <summary>
    /// Maps declaration-file/original-module source texts to the diagnostic bags owned by
    /// the real source modules. Synthetic ambient-module and namespace binders otherwise
    /// collect diagnostics in detached bags that never reach the compilation result.
    /// </summary>
    internal Func<SourceText, DiagnosticBag?>? SourceDiagnosticsLookup { get; set; }

    internal bool RouteDiagnosticsBySource { get; set; }

    // Type arguments can be resolved from more than one checker pass. Record which type-reference
    // nodes denote a type alias so diagnostic selection can preserve the alias identity used by
    // pinned typescript-go reportErrorResults without changing the shared structural Type object.
    private readonly HashSet<TypeReferenceSyntax> _resolvedTypeAliasReferences =
        new(SyntaxIdentityComparer<TypeReferenceSyntax>.Instance);

    // Pinned typescript-go resolveBaseTypesOfClass requires the heritage expression to resolve in
    // the value space to a constructable base (or any). Record that fact while the class heritage
    // is resolved so the declaration check can reuse the cached base type without resolving again.
    private readonly Dictionary<ExpressionWithTypeArgumentsSyntax, bool> _classHeritageConstructable =
        new(SyntaxIdentityComparer<ExpressionWithTypeArgumentsSyntax>.Instance);

    // Heritage type arguments are first resolved while deriving constructor parameter lists and
    // then again while resolving class members. Go caches each type node's resolvedType; reuse
    // the same argument types for an identical environment so diagnostics are not republished.
    private readonly Dictionary<ExpressionWithTypeArgumentsSyntax, (string EnvironmentKey, TsType[] Arguments)> _classHeritageArgumentCache =
        new(SyntaxIdentityComparer<ExpressionWithTypeArgumentsSyntax>.Instance);

    internal Func<ExpressionSyntax, IReadOnlyDictionary<string, TsType>, TsType?>? HeritageExpressionEvaluator { get; set; }

    internal bool IsConstructableClassHeritage(ExpressionWithTypeArgumentsSyntax heritage) =>
        _classHeritageConstructable.TryGetValue(heritage, out var constructable) && constructable;

    internal Func<ImportTypeSyntax, ModuleBinder?>? ImportModuleLookup { get; set; }

    internal UnionOrIntersectionPropertyResolver? UnionOrIntersectionPropertyResolver { get; set; }

    private void EnsureClassStaticMemberCache(ClassDeclarationSyntax declaration)
    {
        if (LocalTypeLookup?.Target is Checker checker)
        {
            checker.EnsureClassStaticMemberCache(declaration);
        }
    }

    private void EnsureClassStaticMemberCache(ValueSymbol? value)
    {
        if (value?.ClassDeclaration is { } declaration)
        {
            EnsureClassStaticMemberCache(declaration);
        }
    }

    internal void RegisterDeclarationTypeResolver(TypeSyntax type)
    {
        _programContext.RegisterDeclarationTypeResolver(type, this);
    }

    public TypeResolver(
        SourceText source,
        DiagnosticBag diagnostics,
        IReadOnlyDictionary<string, TypeSymbol> types,
        IReadOnlyDictionary<string, ValueSymbol> values)
        : this(source, diagnostics, types, values, resolveValueType: null, libraries: null)
    {
    }

    internal TypeResolver(
        SourceText source,
        DiagnosticBag diagnostics,
        IReadOnlyDictionary<string, TypeSymbol> types,
        IReadOnlyDictionary<string, ValueSymbol> values,
        Func<ValueSymbol, TsType>? resolveValueType,
        BundledLibraryLoader? libraries,
        IReadOnlyDictionary<string, ModuleBinder>? umdNamespaceTargets = null,
        SemanticProgramContext? programContext = null)
    {
        _source = source;
        _diagnostics = diagnostics;
        _types = types;
        _values = values;
        _resolveValueType = resolveValueType;
        _libraries = libraries;
        _umdNamespaceTargets = umdNamespaceTargets;
        _programContext = programContext ?? new SemanticProgramContext();
    }

    public TsType ResolveType(TypeSyntax type, IReadOnlyDictionary<string, TsType>? environment = null)
    {
        if (ReferenceEquals(SemanticProgramContext.Current, _programContext))
        {
            return ResolveTypeInProgramContext(type, environment);
        }

        using var programContextScope = SemanticProgramContext.Enter(_programContext);
        return ResolveTypeInProgramContext(type, environment);
    }

    private TsType ResolveTypeInProgramContext(
        TypeSyntax type,
        IReadOnlyDictionary<string, TsType>? environment)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        if (_programContext.TryGetDeclarationTypeResolver(type, out var declaringResolver) &&
            !ReferenceEquals(declaringResolver, this) &&
            (RouteDiagnosticsBySource || declaringResolver.RouteDiagnosticsBySource) &&
            !HasActiveNamespaceBlockScope())
        {
            return ApplyConditionalFlowConstraints(declaringResolver.ResolveDeclarationType(type));
        }

        return ResolveTypeInSource(type, environment ?? EmptyEnvironment);
    }

    private bool HasActiveNamespaceBlockScope()
    {
        foreach (var scope in _namespaceScopes)
        {
            if (scope.IsBlockScope)
            {
                return true;
            }
        }

        return false;
    }

    private TsType ResolveDeclarationType(TypeSyntax type) =>
        ResolveTypeInSource(type, EmptyEnvironment);

    private TsType ResolveTypeInSource(TypeSyntax type, IReadOnlyDictionary<string, TsType> environment)
    {
        var source = type.Source;
        if (!RouteDiagnosticsBySource)
        {
            return ApplyConditionalFlowConstraints(ResolveTypeCore(type, environment));
        }

        var previousSource = _source;
        var previousDiagnostics = _diagnostics;
        _source = source;
        if (SourceDiagnosticsLookup?.Invoke(source) is { } sourceDiagnostics)
        {
            _diagnostics = sourceDiagnostics;
        }

        try
        {
            return ApplyConditionalFlowConstraints(ResolveTypeCore(type, environment));
        }
        finally
        {
            _source = previousSource;
            _diagnostics = previousDiagnostics;
        }
    }

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getConditionalFlowTypeOfType / getImpliedConstraint / getSubstitutionType. A type node in
    // a conditional's true branch whose actual checked type matches the conditional's check type
    // receives the instantiated extends pattern as an implied constraint. For concrete bases the
    // pinned checker normalizes the resulting substitution to the constraint/base intersection
    // when relating a source, which is the representation used here; type parameters use the
    // existing same-identity narrowed type-parameter representation.
    private TsType ApplyConditionalFlowConstraints(TsType resolved)
    {
        if (_conditionalFlowConstraints.Count == 0)
        {
            return resolved;
        }

        List<TsType>? implied = null;
        for (var i = _conditionalFlowConstraints.Count - 1; i >= 0; i--)
        {
            var entry = _conditionalFlowConstraints[i];
            var covariant = ((_conditionalFlowParameterDepth - entry.ParameterDepth) & 1) == 0;
            if (!covariant &&
                (TypeFlagsClassifier.GetFlags(resolved) & TypeFlags.TypeVariable) == TypeFlags.None)
            {
                continue;
            }

            if (!TypeRelations.AreEquivalentForConditionalConstraint(resolved, entry.Flow.CheckType))
            {
                continue;
            }

            implied ??= [];
            if (!implied.Any(existing =>
                    TypeRelations.AreEquivalentForConditionalConstraint(existing, entry.Flow.Constraint)))
            {
                implied.Add(entry.Flow.Constraint);
            }
        }

        if (implied is null)
        {
            return resolved;
        }

        var constraint = implied.Count == 1
            ? implied[0]
            : IntersectionType.CreateNormalized(implied);
        return ApplyConditionalFlowConstraint(resolved, constraint);
    }

    private static TsType ApplyConditionalFlowConstraint(TsType resolved, TsType constraint)
    {
        if (resolved.IsAny ||
            constraint is ErrorType or PrimitiveType { DisplayName: "any" or "unknown" } ||
            ReferenceEquals(resolved, constraint) ||
            TypeRelations.AreEquivalentForConditionalConstraint(resolved, constraint))
        {
            return resolved;
        }

        if (resolved is TypeParameterType parameter)
        {
            var existing = parameter.ActualConstraint;
            if (existing is not null && ReferenceEquals(existing, parameter))
            {
                existing = null;
            }

            var merged = existing is null || existing is PrimitiveType { DisplayName: "unknown" }
                ? constraint
                : IntersectionType.CreateNormalized([constraint, existing]);
            return parameter.Narrow(merged);
        }

        // Provenance: pinned typescript-go internal/checker/checker.go instantiateType for
        // Substitution types. When a concrete base is already known to satisfy the implied
        // constraint, instantiation collapses the substitution to the base type instead of
        // retaining an intersection that would reject valid assignments (for example an empty
        // private-brand class satisfied by a concrete record type).
        if (!TypeOperations.ContainsUnresolved(resolved) &&
            !TypeOperations.ContainsUnresolved(constraint) &&
            TypeRelations.IsAssignableTo(resolved, constraint))
        {
            return resolved;
        }

        var normalized = IntersectionType.CreateNormalized([constraint, resolved]);
        if (normalized is IntersectionType intersection)
        {
            intersection.SubstitutionBaseType = resolved;
        }

        return normalized;
    }

    internal static ConditionalFlowConstraint? CreateConditionalFlowConstraint(
        TsType checkType,
        TsType constraint) =>
        checkType is ErrorType ||
        constraint is ErrorType or PrimitiveType { DisplayName: "any" or "unknown" } ||
        ReferenceEquals(checkType, constraint) ||
        TypeRelations.AreEquivalentForConditionalConstraint(checkType, constraint)
            ? null
            : new ConditionalFlowConstraint(checkType, constraint);

    private int PushConditionalFlowConstraints(
        IReadOnlyList<ConditionalFlowConstraint>? inherited,
        ConditionalFlowConstraint? own)
    {
        var previousCount = _conditionalFlowConstraints.Count;
        if (inherited is { Count: > 0 })
        {
            foreach (var flow in inherited)
            {
                _conditionalFlowConstraints.Add(new ActiveConditionalFlowConstraint(flow, _conditionalFlowParameterDepth));
            }
        }

        if (own is { } ownFlow)
        {
            _conditionalFlowConstraints.Add(new ActiveConditionalFlowConstraint(ownFlow, _conditionalFlowParameterDepth));
        }

        return previousCount;
    }

    private void PopConditionalFlowConstraints(int previousCount)
    {
        if (previousCount < _conditionalFlowConstraints.Count)
        {
            _conditionalFlowConstraints.RemoveRange(previousCount, _conditionalFlowConstraints.Count - previousCount);
        }
    }

    private ConditionalFlowConstraint[] CaptureConditionalFlowConstraints() =>
        _conditionalFlowConstraints.Select(static entry => entry.Flow).ToArray();

    private TsType ResolveTypeCore(TypeSyntax type, IReadOnlyDictionary<string, TsType> environment)
    {
        return type switch
        {
            KeywordTypeSyntax keyword => ResolveKeywordType(keyword.Kind),
            LiteralTypeSyntax literal => ResolveLiteralType(literal.Literal),
            TypeReferenceSyntax reference => ResolveTypeReference(reference, environment),
            ArrayTypeSyntax array => CreateArrayType(ResolveType(array.ElementType, environment), array.IsReadonly),
            TupleTypeSyntax tuple => ResolveTupleType(tuple, environment, tuple.IsReadonly),
            UnionTypeSyntax union => ResolveUnionType(union, environment),
            IntersectionTypeSyntax intersection => ResolveIntersectionType(intersection, environment),
            ParenthesizedTypeSyntax parenthesized => ResolveType(parenthesized.Type, environment),
            ObjectTypeSyntax objectType => ResolveObjectType(objectType, environment),
            FunctionTypeSyntax function => ResolveFunctionType(function, environment),
            MappedTypeSyntax mapped => ResolveMappedType(mapped, environment),
            ConditionalTypeSyntax conditional => ResolveConditionalType(conditional, environment),
            IndexedAccessTypeSyntax indexed => ResolveIndexedAccessType(indexed, environment),
            KeyOfTypeSyntax keyOf => ResolveKeyOfType(ResolveType(keyOf.Type, environment)),
            InferTypeSyntax infer => ResolveInferType(infer, environment),
            TypeOperatorSyntax { OperatorToken: SyntaxKind.ReadonlyKeyword, Type: ArrayTypeSyntax array } =>
                CreateArrayType(ResolveType(array.ElementType, environment), isReadonly: true),
            TypeOperatorSyntax { OperatorToken: SyntaxKind.ReadonlyKeyword, Type: TupleTypeSyntax tuple } =>
                ResolveTupleType(tuple, environment, isReadonly: true),
            TypeOperatorSyntax { OperatorToken: SyntaxKind.ReadonlyKeyword, Type: var operand } => ResolveReadonlyType(ResolveType(operand, environment)),
            TypeOperatorSyntax { OperatorToken: SyntaxKind.UniqueKeyword } => PrimitiveType.Symbol,
            TypeOperatorSyntax { OperatorToken: SyntaxKind.KeyOfKeyword, Type: var operand } => ResolveKeyOfType(ResolveType(operand, environment)),
            TypeQuerySyntax query => ResolveTypeQuery(query, environment),
            ThisTypeSyntax thisTypeSyntax => ResolveThisType(thisTypeSyntax, environment),
            RestTypeSyntax rest => ResolveType(rest.Type, environment),
            OptionalTypeSyntax optional => new UnionType([ResolveType(optional.Type, environment), PrimitiveType.Undefined]),
            NamedTupleMemberSyntax named => named.IsOptional
                ? new UnionType([ResolveType(named.Type, environment), PrimitiveType.Undefined])
                : ResolveType(named.Type, environment),
            TypePredicateSyntax predicate => predicate.IsAsserts ? PrimitiveType.Void : PrimitiveType.Boolean,
            TemplateLiteralTypeSyntax template => ResolveTemplateLiteralType(template, environment),
            ImportTypeSyntax importType => ResolveImportType(importType, environment),
            _ => new OpaqueType(type.Text),
        };
    }

    private TsType ResolveThisType(ThisTypeSyntax syntax, IReadOnlyDictionary<string, TsType> environment)
    {
        if (environment.TryGetValue("this", out var boundThisType))
        {
            return boundThisType;
        }

        // Provenance: pinned typescript-go internal/checker/checker.go getThisType.
        // A standalone `this` type is available only where the enclosing member supplies
        // a receiver-bound this type; callers omit the environment entry in invalid positions.
        if (_reportedThisTypeAvailability.Add(syntax))
        {
            _diagnostics.ReportError(_source, syntax.Span, 2526, DiagnosticMessages.Format(2526));
        }

        // Preserve the historical standalone-resolver result. Callers that need to
        // continue after a diagnostic (for example interface method overload expansion)
        // must supply the receiver-bound `this` entry explicitly; returning the synthetic
        // type here keeps direct resolver consumers compatible with the pre-checker API.
        return _interfaceHeritageResolutionDepth > 0 ? ErrorType.Instance : ThisType;
    }

    internal static TsType CreatePolymorphicThisType(TsType constraint) =>
        constraint is TypeParameterType parameter && ReferenceEquals(parameter.Identity, ThisTypeIdentity)
            ? parameter
            : new TypeParameterType("this", constraint: constraint, identity: ThisTypeIdentity);

    private TsType ResolveInferType(InferTypeSyntax infer, IReadOnlyDictionary<string, TsType> environment)
    {
        // Provenance: pinned typescript-go internal/checker/checker.go checkInferType.
        // `infer` declarations are legal only when an ancestor is the extends type of a
        // conditional type. While resolving an extends clause (including nested conditional
        // types inside it) the depth stays positive.
        if (_conditionalExtendsDepth == 0)
        {
            ReportIllegalInferDeclaration(infer);
        }

        return environment.TryGetValue(infer.Name.Value, out var inferred)
            ? inferred
            : new InferTypePlaceholder(infer.Name.Value);
    }

    private TsType ResolveImportType(
        ImportTypeSyntax importType,
        IReadOnlyDictionary<string, TsType> environment)
    {
        var argument = importType.Argument;
        while (argument is ParenthesizedTypeSyntax parenthesized)
        {
            argument = parenthesized.Type;
        }

        if (argument is not LiteralTypeSyntax
            {
                Literal: LiteralExpressionSyntax
                {
                    Kind: SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral,
                } literal,
            })
        {
            return ErrorType.Instance;
        }

        if (ImportModuleLookup is null)
        {
            return ErrorType.Instance;
        }

        var specifier = literal.CookedValue;
        var target = ImportModuleLookup(importType);
        if (target is null)
        {
            _diagnostics.ReportError(_source, importType.Argument.Span, 2307, DiagnosticMessages.Format(2307, specifier));
            return ErrorType.Instance;
        }

        if (!importType.IsTypeOf && importType.Qualifier is null)
        {
            _diagnostics.ReportError(_source, importType.Span, 1340, DiagnosticMessages.Format(1340, specifier));
            return ErrorType.Instance;
        }

        var namespaceDisplay = $"\"{target.Module.ModuleId}\"";
        if (importType.Qualifier is null)
        {
            return new ModuleNamespaceType(target, isTypeOnlyImport: false);
        }

        var segments = new List<(string Name, TextSpan Span)>();
        NameSyntax? currentName = importType.Qualifier;
        while (currentName is QualifiedNameSyntax qualified)
        {
            segments.Add((qualified.Right.Value, qualified.Right.Span));
            currentName = qualified.Left;
        }

        if (currentName is not IdentifierNameSyntax rootIdentifier)
        {
            return ErrorType.Instance;
        }

        segments.Add((rootIdentifier.Value, rootIdentifier.Span));
        segments.Reverse();

        var currentBinder = target;
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            var lookup = currentBinder.Context.LookupExport(currentBinder, segment.Name);
            if (lookup.Status != ExportLookupStatus.Found ||
                lookup.Binding is not { } binding)
            {
                _diagnostics.ReportError(
                    _source,
                    segment.Span,
                    2694,
                    DiagnosticMessages.Format(2694, namespaceDisplay, segment.Name));
                return ErrorType.Instance;
            }

            var isLast = index == segments.Count - 1;
            if (!isLast)
            {
                if (binding.ValueSymbol?.Type is ModuleNamespaceType namespaceType)
                {
                    currentBinder = namespaceType.Target;
                    namespaceDisplay = $"\"{currentBinder.Module.ModuleId}\"";
                    continue;
                }

                _diagnostics.ReportError(
                    _source,
                    segment.Span,
                    2694,
                    DiagnosticMessages.Format(2694, namespaceDisplay, segment.Name));
                return ErrorType.Instance;
            }

            if (importType.IsTypeOf)
            {
                if (binding.ValueSymbol is { } valueSymbol)
                {
                    if (!valueSymbol.IsTypeResolved)
                    {
                        binding.Owner.Module.Checker.ResolveValueSymbolType(valueSymbol, topLevel: true);
                    }

                    return valueSymbol.Type;
                }

                _diagnostics.ReportError(
                    _source,
                    segment.Span,
                    2694,
                    DiagnosticMessages.Format(2694, namespaceDisplay, segment.Name));
                return ErrorType.Instance;
            }

            if (binding.TypeSymbol is not { } typeSymbol)
            {
                _diagnostics.ReportError(
                    _source,
                    segment.Span,
                    2694,
                    DiagnosticMessages.Format(2694, namespaceDisplay, segment.Name));
                return ErrorType.Instance;
            }

            var arguments = new TsType[importType.TypeArguments.Count];
            for (var argumentIndex = 0; argumentIndex < arguments.Length; argumentIndex++)
            {
                arguments[argumentIndex] = ResolveType(importType.TypeArguments[argumentIndex], environment);
            }

            return ResolveTypeSymbol(
                typeSymbol,
                arguments,
                segment.Span,
                importType.TypeArguments,
                environment,
                importType);
        }

        return ErrorType.Instance;
    }

    private void ReportIllegalInferDeclaration(InferTypeSyntax infer)
    {
        if (_diagnosticSuppressionDepth > 0 ||
            PreferLibraryTypes ||
            !_reportedIllegalInferDeclarations.Add(infer))
        {
            return;
        }

        _diagnostics.ReportError(_source, infer.Span, 1338, DiagnosticMessages.Format(1338));
    }

    internal TsType ResolveTypeWithTypeQueryBindings(
        TypeSyntax type,
        IReadOnlyDictionary<string, TsType>? environment,
        IReadOnlyDictionary<string, TypeQueryBinding>? valueBindings)
    {
        if (valueBindings is null || valueBindings.Count == 0)
        {
            return ResolveType(type, environment);
        }

        _typeQueryValueBindings.Push(valueBindings);
        try
        {
            return ResolveType(type, environment);
        }
        finally
        {
            _typeQueryValueBindings.Pop();
        }
    }

    internal sealed class TypeQueryBinding
    {
        internal TypeQueryBinding(BindingElementSyntax? renamedBindingElement)
        {
            RenamedBindingElement = renamedBindingElement;
        }

        public TsType Type { get; set; } = PrimitiveType.Any;

        public BindingElementSyntax? RenamedBindingElement { get; }

        public bool ShouldReportUnused { get; set; }

        public bool IsReferenced { get; private set; }

        internal void MarkReferenced() => IsReferenced = true;
    }

    internal sealed class TypeQueryBindingUpdate
    {
        internal static readonly TypeQueryBindingUpdate None = new(complete: null);

        private readonly Action<TsType>? _complete;

        internal TypeQueryBindingUpdate(Action<TsType>? complete)
        {
            _complete = complete;
        }

        internal void Complete(TsType parameterType) => _complete?.Invoke(parameterType);
    }

    private sealed class BindingTypeHolder
    {
        public TsType? Type { get; set; }
    }

    private sealed class BoundBindingType(
        BindingTypeHolder holder,
        Func<TsType, TsType> projection) : DeferredType
    {
        private bool _formattingDisplayName;
        private bool _substituting;

        public override string DisplayName
        {
            get
            {
                if (_formattingDisplayName || holder.Type is null)
                {
                    return PrimitiveType.Any.DisplayName;
                }

                _formattingDisplayName = true;
                try
                {
                    return projection(holder.Type).DisplayName;
                }
                finally
                {
                    _formattingDisplayName = false;
                }
            }
        }

        internal override TsType Materialize() => holder.Type is { } parameterType
            ? projection(parameterType)
            : PrimitiveType.Any;

        internal override TsType Substitute(TypeRelations.TypeSubstituter substituter)
        {
            if (_substituting)
            {
                return this;
            }

            var materialized = Materialize();
            if (ReferenceEquals(materialized, this))
            {
                return this;
            }

            _substituting = true;
            try
            {
                return substituter.Apply(materialized);
            }
            finally
            {
                _substituting = false;
            }
        }
    }

    private sealed record BindingProjection(
        BindingElementSyntax? Element,
        string Name,
        Func<TsType, TsType> Project);

    internal static Dictionary<string, TypeQueryBinding> CreateTypeQueryBindings() =>
        new(StringComparer.Ordinal);

    internal TypeQueryBindingUpdate PrepareParameterTypeQueryBindings(
        NameSyntax parameterName,
        Dictionary<string, TypeQueryBinding> valueBindings,
        bool reportUnusedRenames)
    {
        var projections = new List<BindingProjection>();
        CollectParameterBindingProjections(parameterName, bindingElement: null, projection: null, projections);
        if (projections.Count == 0)
        {
            return TypeQueryBindingUpdate.None;
        }

        var holder = new BindingTypeHolder();
        var entries = new List<(TypeQueryBinding Binding, Func<TsType, TsType> Project)>(projections.Count);
        foreach (var projection in projections)
        {
            var binding = GetOrCreateTypeQueryBinding(projection.Element, reportUnusedRenames);
            binding.Type = new BoundBindingType(holder, projection.Project);
            valueBindings[projection.Name] = binding;
            entries.Add((binding, projection.Project));
        }

        return new TypeQueryBindingUpdate(parameterType =>
        {
            holder.Type = parameterType;
            foreach (var (binding, project) in entries)
            {
                binding.Type = project(parameterType);
            }
        });
    }

    internal ParameterType ResolveParameterWithTypeQueryBindings(
        ParameterSyntax parameter,
        IReadOnlyDictionary<string, TsType> environment,
        Dictionary<string, TypeQueryBinding> valueBindings,
        bool reportUnusedRenames,
        ParameterType? contextualParameter = null,
        bool inheritContextualModifiersWhenAnnotated = false)
    {
        var update = PrepareParameterTypeQueryBindings(parameter.Name, valueBindings, reportUnusedRenames);
        var hasExplicitType = parameter.Type is not null;
        var parameterType = hasExplicitType
            ? ResolveTypeWithTypeQueryBindings(parameter.Type!, environment, valueBindings)
            : contextualParameter?.Type ??
              (parameter.Name is ObjectBindingPatternSyntax or ArrayBindingPatternSyntax &&
               TypeRelations.StrictNullChecks &&
               ShouldInferBindingPatternType(parameter.Name, parameter.Initializer)
                  ? SynthesizeBindingPatternParameterType(parameter.Name, environment, valueBindings)
                  : parameter.Initializer is { } initializer
                      ? EnumLiteralWidening.Widen(InferSimpleReturnExpressionType(initializer, environment))
                      : PrimitiveType.Any);
        update.Complete(parameterType);

        var inheritContextualModifiers = contextualParameter is not null &&
            (hasExplicitType is false || inheritContextualModifiersWhenAnnotated);
        var isRest = parameter.IsRest || (inheritContextualModifiers && contextualParameter!.IsRest);
        if (isRest && ShouldNormalizeGenericRestParameterType(parameterType, environment))
        {
            parameterType = NormalizeGenericRestParameterType(parameterType);
        }

        return new ParameterType(
            parameter.Name.Value,
            parameterType,
            parameter.IsOptional || parameter.Initializer is not null ||
                (inheritContextualModifiers && contextualParameter!.IsOptional),
            isRest)
        {
            HasLiteralTypeSyntax = parameter.Type is LiteralTypeSyntax,
        };
    }

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getTypeFromBindingPattern / getTypeFromBindingElement / padObjectLiteralType /
    // padTupleType. Unannotated destructured parameters synthesize optional properties
    // and tuple elements from binding-element defaults so body lookup and calls see the
    // same shape instead of the whole-initializer's empty {} or any[].
    internal TsType SynthesizeBindingPatternParameterType(
        NameSyntax name,
        IReadOnlyDictionary<string, TsType> environment,
        Func<BindingElementSyntax, string?> propertyNameResolver) =>
        SynthesizeBindingPatternParameterType(
            name,
            environment,
            CreateTypeQueryBindings(),
            propertyNameResolver);

    private TsType SynthesizeBindingPatternParameterType(
        NameSyntax name,
        IReadOnlyDictionary<string, TsType> environment,
        Dictionary<string, TypeQueryBinding> valueBindings,
        Func<BindingElementSyntax, string?>? propertyNameResolver = null)
    {
        if (name is ObjectBindingPatternSyntax objectPattern)
        {
            var properties = new List<TsProperty>();
            var hasStringIndex = false;
            foreach (var element in objectPattern.Elements)
            {
                if (element.IsRest)
                {
                    // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
                    // getTypeFromObjectBindingPattern adds a non-readonly string index info
                    // with any value type for each rest element in the implied pattern type.
                    hasStringIndex = true;
                    continue;
                }

                var propertyName = (propertyNameResolver ?? GetBindingElementPropertyName)(element);
                if (propertyName is null)
                {
                    continue;
                }

                var bindingName = element.PropertyName ?? element.Name;
                var propertyKey = TsPropertyKey.Named(propertyName);
                var isSymbolKey = false;
                TsType? symbolKeyType = null;
                if (bindingName is ComputedPropertyNameSyntax computedBindingName)
                {
                    var keyType = EvaluateComputedPropertyExpression(
                        computedBindingName.Expression,
                        environment);
                    propertyKey = ResolvePropertyKey(
                        computedBindingName,
                        keyType,
                        propertyName,
                        out isSymbolKey,
                        out symbolKeyType);
                }

                if (element.Initializer is not null)
                {
                    var elementType = element.Name is ObjectBindingPatternSyntax or ArrayBindingPatternSyntax
                        ? SynthesizeBindingPatternParameterType(element.Name, environment, valueBindings, propertyNameResolver)
                        : InferSimpleBindingInitializerType(element.Initializer, environment, valueBindings);
                    var optionalType = TypeRelations.StrictNullChecks && elementType is not UnionType
                        ? new UnionType([elementType, PrimitiveType.Undefined])
                        : elementType;
                    properties.Add(new TsProperty(
                        propertyName,
                        optionalType,
                        IsOptional: true,
                        IsReadonly: false,
                        IsSymbolKey: isSymbolKey)
                    {
                        Key = propertyKey,
                        SymbolKeyType = symbolKeyType,
                    });
                }
                else if (element.Name is ObjectBindingPatternSyntax or ArrayBindingPatternSyntax)
                {
                    properties.Add(new TsProperty(
                        propertyName,
                        SynthesizeBindingPatternParameterType(element.Name, environment, valueBindings, propertyNameResolver),
                        IsOptional: false,
                        IsReadonly: false,
                        IsSymbolKey: isSymbolKey)
                    {
                        Key = propertyKey,
                        SymbolKeyType = symbolKeyType,
                    });
                }
                else
                {
                    properties.Add(new TsProperty(
                        propertyName,
                        PrimitiveType.Any,
                        IsOptional: false,
                        IsReadonly: false,
                        IsSymbolKey: isSymbolKey)
                    {
                        Key = propertyKey,
                        SymbolKeyType = symbolKeyType,
                    });
                }
            }

            return new ObjectType(
                null,
                () => properties,
                indexSignatures: hasStringIndex
                    ? [new IndexSignatureType(PrimitiveType.String, PrimitiveType.Any, false)]
                    : null);
        }

        if (name is ArrayBindingPatternSyntax arrayPattern)
        {
            var types = new List<TsType>();
            var optionalElements = new List<bool>();
            var declaredElementTypes = new List<TsType>();
            foreach (var element in arrayPattern.Elements)
            {
                if (IsOmittedArrayBindingElement(element))
                {
                    types.Add(PrimitiveType.Any);
                    declaredElementTypes.Add(PrimitiveType.Any);
                    optionalElements.Add(false);
                    continue;
                }

                if (element.IsRest)
                {
                    var restType = new ArrayType(PrimitiveType.Any);
                    types.Add(restType);
                    declaredElementTypes.Add(restType);
                    optionalElements.Add(false);
                    continue;
                }

                if (element.Initializer is not null)
                {
                    var elementType = element.Name is ObjectBindingPatternSyntax or ArrayBindingPatternSyntax
                        ? SynthesizeBindingPatternParameterType(element.Name, environment, valueBindings, propertyNameResolver)
                        : InferSimpleBindingInitializerType(element.Initializer, environment, valueBindings);
                    types.Add(TypeRelations.StrictNullChecks && elementType is not UnionType
                        ? new UnionType([elementType, PrimitiveType.Undefined])
                        : elementType);
                    declaredElementTypes.Add(elementType);
                    optionalElements.Add(true);
                }
                else if (element.Name is ObjectBindingPatternSyntax or ArrayBindingPatternSyntax)
                {
                    var patternType = SynthesizeBindingPatternParameterType(element.Name, environment, valueBindings, propertyNameResolver);
                    types.Add(patternType);
                    declaredElementTypes.Add(patternType);
                    optionalElements.Add(false);
                }
                else
                {
                    types.Add(PrimitiveType.Any);
                    declaredElementTypes.Add(PrimitiveType.Any);
                    optionalElements.Add(false);
                }
            }

            return new TupleType(
                types,
                optionalElements: optionalElements.Any(static optional => optional) ? optionalElements : null,
                declaredElementTypes: declaredElementTypes);
        }

        return PrimitiveType.Any;
    }

    private static bool ShouldInferBindingPatternType(NameSyntax name, ExpressionSyntax? initializer)
    {
        while (initializer is ParenthesizedExpressionSyntax parenthesized)
        {
            initializer = parenthesized.Expression;
        }

        return initializer is null
            ? name is ObjectBindingPatternSyntax or ArrayBindingPatternSyntax
            : name is ObjectBindingPatternSyntax && initializer is ObjectLiteralExpressionSyntax ||
              name is ArrayBindingPatternSyntax && initializer is ArrayLiteralExpressionSyntax;
    }

    private TsType InferSimpleBindingInitializerType(
        ExpressionSyntax initializer,
        IReadOnlyDictionary<string, TsType> environment,
        Dictionary<string, TypeQueryBinding> valueBindings)
    {
        while (initializer is ParenthesizedExpressionSyntax parenthesized)
        {
            initializer = parenthesized.Expression;
        }

        switch (initializer)
        {
            case LiteralExpressionSyntax literal:
                return literal.Kind switch
                {
                    SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral => PrimitiveType.String,
                    SyntaxKind.NumericLiteralExpression => PrimitiveType.Number,
                    SyntaxKind.TrueLiteralExpression or SyntaxKind.FalseLiteralExpression => PrimitiveType.Boolean,
                    SyntaxKind.BigIntLiteralExpression => PrimitiveType.BigInt,
                    _ => PrimitiveType.Any,
                };
            case PrefixUnaryExpressionSyntax { OperatorToken: SyntaxKind.PlusToken or SyntaxKind.MinusToken, Operand: LiteralExpressionSyntax { Kind: SyntaxKind.NumericLiteralExpression } }:
                return PrimitiveType.Number;
            case ObjectLiteralExpressionSyntax:
                return new ObjectType(null, static () => []);
            case ArrayLiteralExpressionSyntax:
                return new ArrayType(PrimitiveType.Any);
            default:
                return PrimitiveType.Any;
        }
    }

    private static string? GetBindingElementPropertyName(BindingElementSyntax element)
    {
        var name = element.PropertyName ?? element.Name;
        return name switch
        {
            IdentifierNameSyntax identifier => identifier.Value,
            LiteralNameSyntax literal => UnquotePropertyName(literal.Value),
            ComputedPropertyNameSyntax
            {
                Expression: LiteralExpressionSyntax
                {
                    Kind: SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral,
                } literal,
            } => literal.CookedValue,
            ComputedPropertyNameSyntax
            {
                Expression: LiteralExpressionSyntax { Kind: SyntaxKind.NumericLiteralExpression } literal,
            } => literal.Text,
            _ => null,
        };
    }

    private static TsType NormalizeGenericRestParameterType(TsType type)
    {
        if (type is not TypeParameterType parameter || parameter.Constraint is null)
        {
            return type;
        }

        var constraint = TypeRelations.Materialize(parameter.Constraint);
        if (constraint is not ArrayType arrayConstraint)
        {
            return type;
        }

        // A generic rest parameter `...values: T` with `T extends any[]` is inferred
        // and checked as a tuple of the supplied arguments. Retain the declared
        // constraint metadata on the parameter view while marking the internal
        // constraint as the equivalent single-rest tuple carrier consumed by tuple
        // inference and contextual argument checking.
        var tupleConstraint = new TupleType(
            [arrayConstraint],
            isReadonly: false,
            restElements: [true]);
        var materializedParameter = parameter.WithConstraintParts(
            tupleConstraint,
            parameter.ActualConstraint,
            parameter.DefaultType,
            parameter.DeclaredConstraint);
        return new GenericRestParameterType(parameter, materializedParameter);
    }

    private static bool ShouldNormalizeGenericRestParameterType(
        TsType type,
        IReadOnlyDictionary<string, TsType> environment)
    {
        if (environment is not SignatureTypeParameterEnvironment { Owner.Count: > 0 } signatureEnvironment ||
            type is not TypeParameterType parameter ||
            parameter.Constraint is null ||
            TypeRelations.Materialize(parameter.Constraint) is not ArrayType)
        {
            return false;
        }

        return signatureEnvironment.Owner.Any(candidate => ReferenceEquals(candidate, parameter.Identity));
    }

    internal void ReportUnusedRenamedBindingElements()
    {
        if (_reportedUnusedRenamedBindings)
        {
            return;
        }

        _reportedUnusedRenamedBindings = true;
        foreach (var candidate in _unusedRenamedBindingCandidates)
        {
            if (candidate.IsReferenced ||
                candidate.RenamedBindingElement is not { PropertyName: { } propertyName, Name: IdentifierNameSyntax bindingName })
            {
                continue;
            }

            var propertyText = UnquotePropertyName(propertyName.Value);
            _diagnostics.ReportError(
                _source,
                bindingName.Span,
                2842,
                DiagnosticMessages.Format(2842, bindingName.Value, propertyText));
        }
    }

    private void CollectParameterBindingProjections(
        NameSyntax name,
        BindingElementSyntax? bindingElement,
        Func<TsType, TsType>? projection,
        List<BindingProjection> output)
    {
        switch (name)
        {
            case IdentifierNameSyntax identifier:
                if (identifier.Value.Length == 0 || IsOmittedArrayBindingElement(bindingElement))
                {
                    return;
                }

                output.Add(new BindingProjection(
                    bindingElement,
                    identifier.Value,
                    projection ?? (static type => type)));
                return;
            case ObjectBindingPatternSyntax objectPattern:
                foreach (var element in objectPattern.Elements)
                {
                    var propertyName = UnquotePropertyName(element.PropertyName?.Value ?? element.Name.Value);
                    var hasDefault = element.Initializer is not null;
                    Func<TsType, TsType> step = type =>
                    {
                        var elementType = ResolveBindingPatternObjectElementType(type, propertyName);
                        return hasDefault ? RemoveUndefinedBindingType(elementType) : elementType;
                    };
                    CollectParameterBindingProjections(
                        element.Name,
                        element,
                        projection is null ? step : type => step(projection(type)),
                        output);
                }

                return;
            case ArrayBindingPatternSyntax arrayPattern:
                for (var index = 0; index < arrayPattern.Elements.Count; index++)
                {
                    var element = arrayPattern.Elements[index];
                    if (IsOmittedArrayBindingElement(element))
                    {
                        continue;
                    }

                    var elementIndex = index;
                    var hasDefault = element.Initializer is not null;
                    Func<TsType, TsType> step = type =>
                    {
                        var elementType = ResolveBindingPatternArrayElementType(type, elementIndex);
                        return hasDefault ? RemoveUndefinedBindingType(elementType) : elementType;
                    };
                    CollectParameterBindingProjections(
                        element.Name,
                        element,
                        projection is null ? step : type => step(projection(type)),
                        output);
                }

                return;
        }
    }

    private TypeQueryBinding GetOrCreateTypeQueryBinding(
        BindingElementSyntax? element,
        bool reportUnusedRenames)
    {
        if (element is null)
        {
            return new TypeQueryBinding(renamedBindingElement: null);
        }

        if (!_typeQueryBindingsByElement.TryGetValue(element, out var binding))
        {
            binding = new TypeQueryBinding(element);
            _typeQueryBindingsByElement.Add(element, binding);
        }

        if (reportUnusedRenames &&
            element.PropertyName is not null &&
            element.Name is IdentifierNameSyntax &&
            !binding.ShouldReportUnused)
        {
            binding.ShouldReportUnused = true;
            _unusedRenamedBindingCandidates.Add(binding);
        }

        return binding;
    }

    private static bool IsOmittedArrayBindingElement(BindingElementSyntax? element)
    {
        if (element is null || element.PropertyName is not null || element.Initializer is not null || element.IsRest)
        {
            return false;
        }

        if (element.Name.Span.Length == 0)
        {
            return true;
        }

        return element.Name is IdentifierNameSyntax &&
               element.Name.Span.Length == 1 &&
               element.Name.Source.Bytes[element.Name.Span.Start] == (byte)',';
    }

    private bool TryGetTypeQueryBinding(string name, out TypeQueryBinding binding)
    {
        if (TryLookupTypeQueryBinding(name, out binding))
        {
            binding.MarkReferenced();
            return true;
        }

        binding = null!;
        return false;
    }

    private bool TryLookupTypeQueryBinding(string name, out TypeQueryBinding binding)
    {
        foreach (var scope in _typeQueryValueBindings)
        {
            if (scope.TryGetValue(name, out binding!))
            {
                return true;
            }
        }

        binding = null!;
        return false;
    }

    private static TsType ResolveBindingPatternObjectElementType(TsType rawType, string propertyName) =>
        ResolveBindingPatternObjectElementTypeCore(TypeRelations.Materialize(rawType), propertyName, missingAsUndefined: false);

    private static TsType ResolveBindingPatternObjectElementTypeCore(
        TsType type,
        string propertyName,
        bool missingAsUndefined)
    {
        type = TypeRelations.Materialize(type);
        if (type is UnionType union)
        {
            var parts = union.Types
                .Select(member => ResolveBindingPatternObjectElementTypeCore(
                    TypeRelations.Materialize(member),
                    propertyName,
                    missingAsUndefined: true))
                .Where(static part => part is not PrimitiveType { IsNever: true })
                .ToArray();
            return parts.Length == 0
                ? PrimitiveType.Never
                : parts.Length == 1 ? parts[0] : new UnionType(parts);
        }

        if (type is TypeParameterType { Constraint: not null } parameter)
        {
            return ResolveBindingPatternObjectElementTypeCore(parameter.Constraint, propertyName, missingAsUndefined);
        }

        if (type is MappedType mappedType &&
            TypeOperations.TryResolveMappedProperty(mappedType, propertyName, out var mappedProperty))
        {
            var mappedTypeValue = TypeRelations.Materialize(mappedProperty.Type);
            return TypeRelations.AddOptionalPropertyUndefined(mappedTypeValue, mappedProperty.IsOptional);
        }

        if (type is IntersectionType intersection)
        {
            var explicitParts = new List<TsType>();
            foreach (var member in intersection.Types)
            {
                if (TryGetExplicitBindingPatternProperty(member, propertyName, out var part))
                {
                    explicitParts.Add(TypeRelations.Materialize(part));
                }
            }

            if (explicitParts.Count > 0)
            {
                return explicitParts.Count == 1 ? explicitParts[0] : IntersectionType.CreateNormalized(explicitParts);
            }

            var indexParts = new List<TsType>();
            foreach (var member in intersection.Types)
            {
                if (TypeRelations.Materialize(member) is ObjectType memberObject &&
                    memberObject.GetIndexValueType(PrimitiveType.String) is { } memberIndex)
                {
                    indexParts.Add(TypeRelations.Materialize(memberIndex));
                }
            }

            if (indexParts.Count > 0)
            {
                return indexParts.Count == 1 ? indexParts[0] : new IntersectionType(indexParts);
            }
        }

        if (type is ObjectType objectType)
        {
            var property = objectType.GetProperty(propertyName);
            if (property is not null)
            {
                var propertyType = TypeRelations.Materialize(property.Type);
                return TypeRelations.AddOptionalPropertyUndefined(propertyType, property.IsOptional);
            }

            if (objectType.GetIndexValueType(PrimitiveType.String) is { } indexValueType)
            {
                return indexValueType;
            }
        }

        if (type is PrimitiveType { DisplayName: "null" or "undefined" })
        {
            return PrimitiveType.Undefined;
        }

        return missingAsUndefined ? PrimitiveType.Undefined : PrimitiveType.Any;
    }

    private static bool TryGetExplicitBindingPatternProperty(TsType rawType, string propertyName, out TsType propertyType)
    {
        var type = TypeRelations.Materialize(rawType);
        switch (type)
        {
            case ObjectType objectType:
                var property = objectType.GetProperty(propertyName);
                if (property is not null)
                {
                    var explicitPropertyType = TypeRelations.Materialize(property.Type);
                    propertyType = TypeRelations.AddOptionalPropertyUndefined(explicitPropertyType, property.IsOptional);
                    return true;
                }

                break;
            case MappedType mappedType when TypeOperations.TryResolveMappedProperty(
                mappedType,
                propertyName,
                out var mappedProperty):
                propertyType = TypeRelations.AddOptionalPropertyUndefined(mappedProperty.Type, mappedProperty.IsOptional);
                return true;
            case TypeParameterType { Constraint: not null } parameter:
                return TryGetExplicitBindingPatternProperty(parameter.Constraint, propertyName, out propertyType);
            case IntersectionType intersection:
                var parts = new List<TsType>();
                foreach (var member in intersection.Types)
                {
                    if (TryGetExplicitBindingPatternProperty(member, propertyName, out var part))
                    {
                        parts.Add(part);
                    }
                }

                if (parts.Count > 0)
                {
                    propertyType = parts.Count == 1 ? parts[0] : IntersectionType.CreateNormalized(parts);
                    return true;
                }

                break;
        }

        propertyType = PrimitiveType.Any;
        return false;
    }

    private static TsType ResolveBindingPatternArrayElementType(TsType rawType, int index) =>
        ResolveBindingPatternArrayElementTypeCore(TypeRelations.Materialize(rawType), index, missingAsUndefined: false);

    private static TsType ResolveBindingPatternArrayElementTypeCore(
        TsType type,
        int index,
        bool missingAsUndefined)
    {
        type = TypeRelations.Materialize(type);
        if (type is UnionType union)
        {
            var parts = union.Types
                .Select(member => ResolveBindingPatternArrayElementTypeCore(
                    TypeRelations.Materialize(member),
                    index,
                    missingAsUndefined: true))
                .Where(static part => part is not PrimitiveType { IsNever: true })
                .ToArray();
            return parts.Length == 0
                ? PrimitiveType.Never
                : parts.Length == 1 ? parts[0] : new UnionType(parts);
        }

        if (type is TypeParameterType { Constraint: not null } parameter)
        {
            return ResolveBindingPatternArrayElementTypeCore(parameter.Constraint, index, missingAsUndefined);
        }

        if (type is ArrayType array)
        {
            return array.ElementType;
        }

        if (type is TupleType tuple && tuple.ElementTypes.Count > 0)
        {
            if (index < tuple.ElementTypes.Count)
            {
                return tuple.ElementTypes[index];
            }

            var last = tuple.ElementTypes[^1];
            return last is ArrayType rest ? rest.ElementType : last;
        }

        if (type is PrimitiveType { DisplayName: "null" or "undefined" })
        {
            return PrimitiveType.Undefined;
        }

        return missingAsUndefined ? PrimitiveType.Undefined : PrimitiveType.Any;
    }

    private static TsType RemoveUndefinedBindingType(TsType rawType)
    {
        var type = TypeRelations.Materialize(rawType);
        if (type is PrimitiveType { DisplayName: "undefined" })
        {
            return PrimitiveType.Never;
        }

        if (type is not UnionType union)
        {
            return type;
        }

        var remaining = union.Types
            .Where(static member => TypeRelations.Materialize(member) is not PrimitiveType { DisplayName: "undefined" })
            .ToArray();
        return remaining.Length switch
        {
            0 => PrimitiveType.Never,
            1 => remaining[0],
            _ => new UnionType(remaining),
        };
    }

    // Grammar checks (for example TS2370) need the declared parameter type, but they
    // must not introduce type-resolution diagnostics of their own. Swap in a throwaway
    // bag so an unresolved type behaves like the checker's error type without leaking
    // a second diagnostic for names that normal checking reports elsewhere.
    internal TsType ResolveTypeForGrammarCheck(
        TypeSyntax type,
        IReadOnlyDictionary<string, TsType>? environment = null)
    {
        var previousDiagnostics = _diagnostics;
        var previousSuppression = _diagnosticSuppressionDepth;
        _diagnostics = new DiagnosticBag();
        _diagnosticSuppressionDepth++;
        try
        {
            return ResolveType(type, environment);
        }
        finally
        {
            _diagnostics = previousDiagnostics;
            _diagnosticSuppressionDepth = previousSuppression;
        }
    }

    internal IReadOnlyDictionary<string, TsType> CreateTypeArgumentMapForGrammarCheck(
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyDictionary<string, TsType>? outerEnvironment = null)
    {
        var previousDiagnostics = _diagnostics;
        var previousSuppression = _diagnosticSuppressionDepth;
        _diagnostics = new DiagnosticBag();
        _diagnosticSuppressionDepth++;
        try
        {
            return CreateTypeArgumentMap(parameters, outerEnvironment);
        }
        finally
        {
            _diagnostics = previousDiagnostics;
            _diagnosticSuppressionDepth = previousSuppression;
        }
    }

    private static TsType ResolveReadonlyType(TsType type) => type switch
    {
        ArrayType array => new ArrayType(array.ElementType, isReadonly: true),
        TupleType tuple => tuple.WithReadonly(isReadonly: true),
        _ => type,
    };

    private TsType ResolveUnionType(UnionTypeSyntax union, IReadOnlyDictionary<string, TsType> environment)
    {
        var members = union.Types;
        var resolved = new TsType[members.Count];
        for (var i = 0; i < resolved.Length; i++)
        {
            resolved[i] = ResolveType(members[i], environment);
        }

        return UnionType.CreateFromResolvedTypes(resolved);
    }

    private TsType ResolveIntersectionType(IntersectionTypeSyntax intersection, IReadOnlyDictionary<string, TsType> environment)
    {
        var members = intersection.Types;
        var resolvedParts = new TsType[members.Count];
        for (var i = 0; i < resolvedParts.Length; i++)
        {
            resolvedParts[i] = ResolveType(members[i], environment);
        }

        if (TryDistributeIntersectionUnions(resolvedParts, out var distributed))
        {
            return distributed;
        }

        var resolved = new IntersectionType(resolvedParts);
        return resolved.AliasDisplayName is null && resolved.Types.Count == 1 ? resolved.Types[0] : resolved;
    }

    private static bool TryDistributeIntersectionUnions(TsType[] parts, out TsType result)
    {
        const int maxBranches = 64;
        var containsUnion = false;
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i] is UnionType)
            {
                containsUnion = true;
                break;
            }
        }

        if (!containsUnion)
        {
            result = null!;
            return false;
        }

        var branches = new List<TsType[]> { Array.Empty<TsType>() };
        foreach (var part in parts)
        {
            IReadOnlyList<TsType> members = part is UnionType union ? union.Types : [part];
            if (branches.Count * members.Count > maxBranches)
            {
                result = null!;
                return false;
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
            var intersection = new IntersectionType(branch);
            if (intersection.Types.Any(static type => type is PrimitiveType { IsNever: true }))
            {
                continue;
            }

            distributed.Add(intersection.Types.Count == 1 ? intersection.Types[0] : intersection);
        }

        result = distributed.Count == 0
            ? PrimitiveType.Never
            : distributed.Count == 1
                ? distributed[0]
                : new UnionType(distributed);
        return true;
    }

    private TsType ResolveIndexedAccessType(IndexedAccessTypeSyntax indexed, IReadOnlyDictionary<string, TsType> environment)
    {
        var objectType = ResolveType(indexed.ObjectType, environment);
        var indexType = ResolveType(indexed.IndexType, environment);
        TsPropertyKey? uniquePropertyKey = indexType is LiteralType
        {
            BaseType.DisplayName: "symbol",
            UniqueSymbolIdentity: { } symbolIdentity,
        }
            ? TsPropertyKey.UniqueSymbol(symbolIdentity)
            : null;
        CheckPrivateIndexedAccessOnTypeParameter(indexed, objectType, indexType);
        ReportNegativeTupleIndexedAccess(indexed, objectType, indexType);
        ReportTupleIndexedAccessOutOfRange(indexed, objectType, indexType);
        ReportInvalidGenericIndexedAccess(indexed, objectType, indexType);
        return new IntersectionAwareIndexedAccess(objectType, indexType, uniquePropertyKey);
    }

    private void ReportInvalidGenericIndexedAccess(
        IndexedAccessTypeSyntax indexed,
        TsType rawObjectType,
        TsType rawIndexType)
    {
        // Provenance: pinned typescript-go internal/checker/checker.go
        // checkIndexedAccessIndexType checks every index constituent against the key
        // domain of the object type and reports TS2536 for an inapplicable index.
        if (TypeRelations.Materialize(rawObjectType) is not TypeParameterType objectType)
        {
            return;
        }

        if (ReferenceEquals(objectType.Identity, ThisTypeIdentity))
        {
            // Polymorphic `this` constraints are filled from the enclosing interface and
            // may not expose inherited members at this resolution point; defer validity.
            return;
        }

        var indexType = TypeRelations.Materialize(rawIndexType);
        if (indexType.IsNever || IsKeyOfTypeParameter(indexType, objectType))
        {
            return;
        }

        if (IndexSyntaxIntersectsKeyOfObject(indexed.IndexType, indexed.ObjectType) ||
            rawIndexType is TypeParameterType { Identity: MappedTypeSyntax } ||
            indexType is TypeParameterType { Identity: MappedTypeSyntax } ||
            (indexed.IndexType is TypeReferenceSyntax { TypeArguments.Count: 0 } &&
             TypeContainsKeyOfParameter(indexType, objectType)) ||
            IsDeclaredKeyOfObject(objectType, indexType))
        {
            return;
        }

        var constraint = objectType.ActualConstraint ?? objectType.Constraint;
        for (var i = _conditionalTrueBranchConstraints.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_conditionalTrueBranchConstraints[i].Identity, objectType.Identity))
            {
                constraint = _conditionalTrueBranchConstraints[i].Constraint;
                break;
            }
        }

        if (constraint is null &&
            t_resolvingTypeParameterConstraints is { Count: > 0 } resolvingConstraints &&
            resolvingConstraints.Exists(parameter => ReferenceEquals(parameter, objectType.Identity)))
        {
            // A constraint such as `T extends { x: Map<T["x"]> }` references T while
            // its own constraint is still being resolved. The pinned checker resolves
            // indexed access lazily after the constraint is installed, so reporting
            // TS2536 against the empty provisional constraint is premature.
            return;
        }

        if (IsApplicableNumericIndexType(indexType) &&
            ConstraintHasNumericIndex(constraint))
        {
            return;
        }

        if (IsComplexConstraintValidationDeferred(constraint))
        {
            return;
        }

        if (constraint is not null &&
            TypeOperations.TryGetLiteralKey(indexType, out var literalPropertyName) &&
            ConstraintContainsPropertyName(constraint, literalPropertyName))
        {
            return;
        }

        TsType keySet;
        if (constraint is null)
        {
            keySet = PrimitiveType.Never;
        }
        else
        {
            constraint = TypeRelations.Materialize(constraint);
            if (constraint is PrimitiveType { IsAny: true } or
                PrimitiveType { DisplayName: "unknown" or "object" })
            {
                keySet = PrimitiveType.Never;
            }
            else
            {
                var resolvedKeys = TypeOperations.ResolveKeyOf(new KeyOfType(constraint, this));
                if (resolvedKeys is null)
                {
                    return;
                }

                keySet = TypeRelations.Materialize(resolvedKeys);
                if (keySet is DeferredType)
                {
                    return;
                }
            }
        }

        var comparableIndex = indexType;
        if (indexType is TypeParameterType indexParameter)
        {
            var indexConstraint = indexParameter.ActualConstraint ?? indexParameter.Constraint;
            if (indexConstraint is not null)
            {
                if (indexParameter.Identity is MappedTypeSyntax && indexConstraint is KeyOfType)
                {
                    return;
                }

                comparableIndex = TypeRelations.Materialize(indexConstraint);
                if (IsKeyOfTypeParameter(comparableIndex, objectType))
                {
                    return;
                }
            }
        }

        if (comparableIndex is KeyOfType or DeferredType or InferTypePlaceholder)
        {
            // Generic mapped/conditional key domains remain deferred until the whole
            // alias is instantiated; do not report a premature TS2536.
            return;
        }

        if (TypeRelations.IsAssignableTo(comparableIndex, keySet))
        {
            return;
        }

        if (!_reportedInvalidGenericIndexedAccesses.Add(indexed))
        {
            return;
        }

        _diagnostics.ReportError(
            _source,
            indexed.Span,
            2536,
            DiagnosticMessages.Format(2536, indexType.DisplayName, objectType.DisplayName));
    }

    private static bool IsKeyOfTypeParameter(TsType rawType, TypeParameterType parameter, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        if (type is KeyOfType keyOf &&
            TypeRelations.Materialize(keyOf.Target) is TypeParameterType target &&
            ReferenceEquals(target.Identity, parameter.Identity))
        {
            return true;
        }

        if (type is TypeParameterType nested &&
            !ReferenceEquals(nested.Identity, parameter.Identity) &&
            (nested.ActualConstraint ?? nested.Constraint) is { } nestedConstraint)
        {
            return IsKeyOfTypeParameter(nestedConstraint, parameter, depth + 1);
        }

        return type is IntersectionType intersection &&
            intersection.Types.Any(member => IsKeyOfTypeParameter(member, parameter, depth + 1));
    }

    private static bool IndexSyntaxIntersectsKeyOfObject(TypeSyntax indexType, TypeSyntax objectType, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        while (indexType is ParenthesizedTypeSyntax parenthesized)
        {
            indexType = parenthesized.Type;
        }

        return indexType switch
        {
            KeyOfTypeSyntax keyOf => string.Equals(
                keyOf.Type.Text.Trim(),
                objectType.Text.Trim(),
                StringComparison.Ordinal),
            IntersectionTypeSyntax intersection => intersection.Types.Any(item =>
                IndexSyntaxIntersectsKeyOfObject(item, objectType, depth + 1)),
            _ => false,
        };
    }

    private static bool IsDeclaredKeyOfObject(TypeParameterType objectType, TsType indexType)
    {
        if (indexType is not TypeParameterType indexParameter)
        {
            return false;
        }

        foreach (var constraint in new[]
        {
            indexParameter.DeclaredConstraint,
            indexParameter.ActualConstraint,
            indexParameter.Constraint,
        })
        {
            if (constraint is not null && IsKeyOfTypeParameter(constraint, objectType))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TypeContainsKeyOfParameter(TsType rawType, TypeParameterType parameter, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        switch (type)
        {
            case KeyOfType keyOf:
                return TypeRelations.Materialize(keyOf.Target) is TypeParameterType target &&
                    ReferenceEquals(target.Identity, parameter.Identity);
            case UnionType union:
                return union.Types.Any(item => TypeContainsKeyOfParameter(item, parameter, depth + 1));
            case IntersectionType intersection:
                return intersection.Types.Any(item => TypeContainsKeyOfParameter(item, parameter, depth + 1));
            case TypeParameterType typeParameter:
                return (typeParameter.ActualConstraint is { } actual &&
                        TypeContainsKeyOfParameter(actual, parameter, depth + 1)) ||
                    (typeParameter.Constraint is { } constraint &&
                     TypeContainsKeyOfParameter(constraint, parameter, depth + 1));
            default:
                return false;
        }
    }

    private static bool ConstraintHasNumericIndex(TsType? rawConstraint, int depth = 0)
    {
        if (rawConstraint is null || depth > 16)
        {
            return false;
        }

        var constraint = TypeRelations.Materialize(rawConstraint);
        return constraint switch
        {
            ArrayType or TupleType => true,
            PrimitiveType { DisplayName: "any" or "string" } => true,
            UnionType union => union.Types.Any(item => ConstraintHasNumericIndex(item, depth + 1)),
            IntersectionType intersection => intersection.Types.Any(item => ConstraintHasNumericIndex(item, depth + 1)),
            TypeParameterType { ActualConstraint: { } actual } => ConstraintHasNumericIndex(actual, depth + 1),
            TypeParameterType { Constraint: { } nested } => ConstraintHasNumericIndex(nested, depth + 1),
            ObjectType obj => obj.IndexSignatures.Any(static signature =>
                signature.KeyType.DisplayName is "number" or "string") ||
                obj.IndexValueType is not null,
            _ => false,
        };
    }

    private static bool IsApplicableNumericIndexType(TsType rawType, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        return type switch
        {
            PrimitiveType { DisplayName: "number" } => true,
            LiteralType { BaseType.DisplayName: "number" } => true,
            LiteralType { BaseType.DisplayName: "string" } literal
                when TypeOperations.TryGetLiteralKey(literal, out var name) =>
                IsNumericLiteralPropertyName(name),
            UnionType union => union.Types.Count > 0 &&
                union.Types.All(member => IsApplicableNumericIndexType(member, depth + 1)),
            IntersectionType intersection => intersection.Types.Count > 0 &&
                intersection.Types.All(member => IsApplicableNumericIndexType(member, depth + 1)),
            TypeParameterType { ActualConstraint: { } actual } =>
                IsApplicableNumericIndexType(actual, depth + 1),
            TypeParameterType { Constraint: { } constraint } =>
                IsApplicableNumericIndexType(constraint, depth + 1),
            _ => false,
        };
    }

    private static bool IsNumericLiteralPropertyName(string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        if (name is "Infinity" or "-Infinity" or "NaN")
        {
            return true;
        }

        if (!double.TryParse(
                name,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var number) ||
            double.IsNaN(number) ||
            double.IsInfinity(number) ||
            number == 0d && name != "0")
        {
            return false;
        }

        var roundTrip = number.ToString("R", CultureInfo.InvariantCulture);
        return string.Equals(name, roundTrip, StringComparison.Ordinal) ||
            string.Equals(name, roundTrip.Replace('E', 'e'), StringComparison.Ordinal);
    }

    private static bool IsComplexConstraintValidationDeferred(TsType? rawConstraint)
    {
        if (rawConstraint is null)
        {
            return false;
        }

        var constraint = TypeRelations.Materialize(rawConstraint);
        return constraint switch
        {
            TypeAliasReference or NamedObjectReference or DeferredTypeReference or DeferredType => true,
            ObjectType { Name: not null } => true,
            ObjectType { GenericSymbol: not null } => true,
            UnionType union => union.Types.Any(IsComplexConstraintValidationDeferred),
            IntersectionType intersection => intersection.Types.Any(IsComplexConstraintValidationDeferred),
            _ => false,
        };
    }

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getPropertyTypeForIndexType reports TS2514 for a negative numeric property name on a
    // fixed tuple. Tuples with a variable/rest element deliberately fall back to their index
    // signature and do not report this error.
    private void ReportNegativeTupleIndexedAccess(
        IndexedAccessTypeSyntax indexed,
        TsType objectType,
        TsType indexType)
    {
        if (TypeRelations.Materialize(objectType) is not TupleType tuple ||
            TupleHasVariableElement(tuple) ||
            !ContainsNegativeTupleIndex(indexType))
        {
            return;
        }

        _diagnostics.ReportError(_source, indexed.IndexType.Span, 2514, DiagnosticMessages.Format(2514));
    }

    private void ReportTupleIndexedAccessOutOfRange(
        IndexedAccessTypeSyntax indexed,
        TsType objectType,
        TsType indexType)
    {
        if (TypeRelations.Materialize(objectType) is not TupleType tuple ||
            TupleHasVariableElement(tuple))
        {
            return;
        }

        var materializedIndex = TypeRelations.Materialize(indexType);
        if (ContainsNegativeTupleIndex(materializedIndex) ||
            !TypeOperations.TryGetLiteralKey(materializedIndex, out var key))
        {
            return;
        }

        if (materializedIndex is LiteralType { BaseType.DisplayName: "number" })
        {
            if (!BigInteger.TryParse(
                    key,
                    NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var numericIndex) ||
                numericIndex < 0 ||
                numericIndex < tuple.ElementTypes.Count)
            {
                return;
            }

            _diagnostics.ReportError(
                _source,
                indexed.IndexType.Span,
                2493,
                DiagnosticMessages.Format(2493, tuple.DisplayName, tuple.ElementTypes.Count, key));
            return;
        }

        if (materializedIndex is LiteralType { BaseType.DisplayName: "string" } &&
            key.Length > 0 &&
            key.All(char.IsAsciiDigit))
        {
            var canonical = key == "0" || key[0] != '0';
            if (canonical &&
                int.TryParse(
                    key,
                    NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var position))
            {
                if (position < tuple.ElementTypes.Count)
                {
                    return;
                }

                _diagnostics.ReportError(
                    _source,
                    indexed.IndexType.Span,
                    2493,
                    DiagnosticMessages.Format(2493, tuple.DisplayName, tuple.ElementTypes.Count, key));
                return;
            }

            _diagnostics.ReportError(
                _source,
                indexed.IndexType.Span,
                2339,
                DiagnosticMessages.Format(2339, key, tuple.DisplayName));
            return;
        }

        return;
    }

    internal static bool TupleHasVariableElement(TupleType tuple)
    {
        for (var i = 0; i < tuple.ElementTypes.Count; i++)
        {
            if (tuple.IsRestElement(i))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool ContainsNegativeTupleIndex(TsType rawIndexType, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        var indexType = TypeRelations.Materialize(rawIndexType);
        switch (indexType)
        {
            case UnionType union:
                for (var i = 0; i < union.Types.Count; i++)
                {
                    if (ContainsNegativeTupleIndex(union.Types[i], depth + 1))
                    {
                        return true;
                    }
                }

                return false;
            case LiteralType literal:
                return IsNegativeNumericLiteralIndex(literal);
            default:
                return false;
        }
    }

    private static bool IsNegativeNumericLiteralIndex(LiteralType literal)
    {
        if (literal.BaseType.DisplayName == "number")
        {
            return double.TryParse(
                literal.Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var numericValue) && numericValue < 0;
        }

        if (literal.BaseType.DisplayName != "string" ||
            !TypeOperations.TryGetLiteralKey(literal, out var keyName) ||
            !double.TryParse(
                keyName,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var stringNumericValue) ||
            stringNumericValue >= 0 ||
            stringNumericValue > -1e-6 ||
            stringNumericValue <= -1e21)
        {
            return false;
        }

        return IsCanonicalNegativeDecimalName(keyName);
    }

    private static bool IsCanonicalNegativeDecimalName(string name)
    {
        if (name.Length < 2 || name[0] != '-')
        {
            return false;
        }

        var decimalPoint = -1;
        for (var i = 1; i < name.Length; i++)
        {
            var character = name[i];
            if (character == '.')
            {
                if (decimalPoint >= 0)
                {
                    return false;
                }

                decimalPoint = i;
                continue;
            }

            if (character is < '0' or > '9')
            {
                return false;
            }
        }

        var integerEnd = decimalPoint < 0 ? name.Length : decimalPoint;
        if (integerEnd == 1 || integerEnd > 2 && name[1] == '0')
        {
            return false;
        }

        return decimalPoint < 0 ||
            decimalPoint < name.Length - 1 && name[^1] != '0';
    }

    private void CheckPrivateIndexedAccessOnTypeParameter(
        IndexedAccessTypeSyntax indexed,
        TsType objectType,
        TsType indexType)
    {
        var materializedObjectType = TypeRelations.Materialize(objectType);
        if (materializedObjectType is not (TypeParameterType or UnionType or IntersectionType))
        {
            return;
        }

        if (materializedObjectType is UnionType or IntersectionType &&
            !ContainsTypeParameterOrInstantiable(materializedObjectType))
        {
            return;
        }

        if (!TypeOperations.TryGetLiteralKey(TypeRelations.Materialize(indexType), out var propertyName) ||
            !HasNonPublicConstituentProperty(objectType, propertyName))
        {
            return;
        }

        _diagnostics.ReportError(
            _source,
            indexed.ObjectType.Span,
            4105,
            DiagnosticMessages.Format(4105, propertyName));
    }

    private static bool ContainsTypeParameterOrInstantiable(TsType type)
    {
        type = TypeRelations.Materialize(type);
        return type switch
        {
            TypeParameterType => true,
            UnionType union => union.Types.Any(ContainsTypeParameterOrInstantiable),
            IntersectionType intersection => intersection.Types.Any(ContainsTypeParameterOrInstantiable),
            _ => false,
        };
    }

    private static bool HasNonPublicConstituentProperty(TsType type, string propertyName)
    {
        type = TypeRelations.Materialize(type);
        switch (type)
        {
            case TypeParameterType parameter:
                if (parameter.ActualConstraint is not { } constraint)
                {
                    return false;
                }

                constraint = TypeRelations.Materialize(constraint);
                if (constraint is IntersectionType)
                {
                    // An intersection constraint synthesizes a combined property rather than
                    // exposing one declaration's accessibility flags.
                    return false;
                }

                return HasNonPublicConstituentProperty(constraint, propertyName);
            case UnionType union:
                return union.Types.Any(member => HasNonPublicConstituentProperty(member, propertyName));
            case ObjectType objectType:
                return objectType.Properties.Any(property =>
                    property.Name == propertyName &&
                    property.CheckFlags.HasAny(CheckFlags.ContainsPrivate | CheckFlags.ContainsProtected));
            default:
                return false;
        }
    }

    private static bool ConstraintContainsPropertyName(TsType type, string propertyName)
    {
        type = TypeRelations.Materialize(type);
        return type switch
        {
            MappedIntersectionContextType context => ConstraintContainsPropertyName(context.Source, propertyName),
            TypeParameterType parameter => parameter.ActualConstraint is { } constraint &&
                ConstraintContainsPropertyName(constraint, propertyName),
            UnionType union => union.Types.Any(member => ConstraintContainsPropertyName(member, propertyName)),
            IntersectionType intersection => intersection.Types.Any(member => ConstraintContainsPropertyName(member, propertyName)),
            ObjectType objectType => objectType.Properties.Any(property => property.Name == propertyName),
            _ => false,
        };
    }

    private TupleType ResolveTupleType(TupleTypeSyntax tuple, IReadOnlyDictionary<string, TsType> environment, bool isReadonly)
    {
        var elementTypes = new List<TsType>(tuple.Elements.Count);
        var optionalElements = new List<bool>(tuple.Elements.Count);
        var declaredElementTypes = new List<TsType>(tuple.Elements.Count);
        var restElements = new List<bool>(tuple.Elements.Count);
        var hasOptional = false;
        var hasRest = false;
        var reportedRequiredAfterOptional = false;
        var reportedInvalidRest = false;
        foreach (var element in tuple.Elements)
        {
            TypeSyntax inner = element;
            var isOptional = false;
            if (element is OptionalTypeSyntax optional)
            {
                inner = optional.Type;
                isOptional = true;
            }
            else if (element is NamedTupleMemberSyntax named)
            {
                inner = named.Type;
                isOptional = named.IsOptional;
            }

            if (element is RestTypeSyntax rest)
            {
                inner = rest.Type;
            }

            var isRestElement = element is RestTypeSyntax or NamedTupleMemberSyntax { IsRest: true };
            restElements.Add(isRestElement);
            hasRest |= isRestElement;
            if (hasOptional && !isOptional && !isRestElement && !reportedRequiredAfterOptional)
            {
                reportedRequiredAfterOptional = true;
                if (_reportedRequiredAfterOptionalTupleElements.Add(element))
                {
                    _diagnostics.ReportError(_source, element.Span, 1257, DiagnosticMessages.Format(1257));
                }
            }

            var declaredType = ResolveType(inner, environment);
            declaredElementTypes.Add(declaredType);
            optionalElements.Add(isOptional);
            elementTypes.Add(isOptional ? new UnionType([declaredType, PrimitiveType.Undefined]) : declaredType);
            hasOptional |= isOptional;

            // Provenance: pinned typescript-go internal/checker/checker.go checkTupleType
            // validates each source rest type before continuing and stops at the first invalid
            // rest. getTypeFromArrayOrTupleTypeNode instantiates tuple elements without
            // repeating that validation. This resolver uses ResolveTupleType for both source
            // checking and lazy/conditional alias instantiation, so skip validation while
            // materializing a lazy branch or speculatively instantiating another alias for
            // branch diagnostics. Direct source branches and ordinary instantiations keep the
            // diagnostic, and the active-element guard also prevents same-node re-entry.
            var validateRestType = !IsResolvingLazyConditionalBranch &&
                !(IsResolvingAliasInstantiation && IsResolvingConditionalBranchDiagnostics);
            if (isRestElement &&
                !reportedInvalidRest &&
                validateRestType &&
                _activeTupleRestElementValidations.Add(element))
            {
                try
                {
                    if (!IsArrayLikeRestType(declaredType))
                    {
                        reportedInvalidRest = true;
                        if (_reportedInvalidTupleRestElements.Add(element))
                        {
                            _diagnostics.ReportError(_source, element.Span, 2574, DiagnosticMessages.Format(2574));
                        }
                    }
                }
                finally
                {
                    _activeTupleRestElementValidations.Remove(element);
                }
            }
        }

        return new TupleType(
            elementTypes,
            isReadonly,
            hasOptional ? optionalElements : null,
            hasOptional ? declaredElementTypes : null,
            hasRest ? restElements : null);
    }

    private static bool IsArrayLikeRestType(TsType type)
    {
        var materialized = TypeRelations.Materialize(type);
        if (materialized is ArrayType)
        {
            return true;
        }

        if (ContainsNullableType(materialized))
        {
            return false;
        }

        return TypeRelations.IsAssignableTo(materialized, AnyReadonlyArrayType);
    }

    private static bool ContainsNullableType(TsType type) => type switch
    {
        PrimitiveType { DisplayName: "null" or "undefined" } => true,
        UnionType union => union.Types.Any(ContainsNullableType),
        _ => false,
    };

    internal NamespaceScope GetOrCreateNamespace(string name)
    {
        if (!_namespaces.TryGetValue(name, out var scope))
        {
            scope = new NamespaceScope(name);
            _namespaces[name] = scope;
        }

        return scope;
    }

    internal NamespaceScope GetOrCreateNamespaceBlockScope(
        ModuleBlockSyntax block,
        IReadOnlyList<string> namespacePath,
        NamespaceScope? blockParent = null)
    {
        if (_namespaceBlockScopes.TryGetValue(block, out var existing))
        {
            return existing;
        }

        var shared = GetOrCreateNamespacePath(namespacePath);
        var blockScope = new NamespaceScope(shared.Name)
        {
            Parent = shared,
            BlockParent = blockParent,
            IsBlockScope = true,
        };
        _namespaceBlockScopes[block] = blockScope;
        return blockScope;
    }

    internal NamespaceScope? FindNamespaceBlockScope(ModuleBlockSyntax block) =>
        _namespaceBlockScopes.GetValueOrDefault(block);

    internal IReadOnlyList<NamespaceScope> GetNamespaceLookupChain(NamespaceScope scope)
    {
        var chain = new List<NamespaceScope>();
        if (!scope.IsBlockScope)
        {
            for (var current = scope; current is not null; current = current.Parent)
            {
                chain.Add(current);
            }

            return chain;
        }

        for (var block = scope; block is not null; block = block.BlockParent)
        {
            chain.Add(block);
            if (block.Parent is not null)
            {
                chain.Add(block.Parent);
            }

            if (block.BlockParent is null)
            {
                for (var parentShared = block.Parent?.Parent;
                     parentShared is not null;
                     parentShared = parentShared.Parent)
                {
                    if (!chain.Contains(parentShared))
                    {
                        chain.Add(parentShared);
                    }
                }
            }
        }

        return chain;
    }

    internal int PushNamespaceLookupScopes(
        ModuleBlockSyntax? block,
        IReadOnlyList<string> namespacePath,
        NamespaceScope? afterFirstScope = null)
    {
        if (block is not null && _namespaceBlockScopes.TryGetValue(block, out var blockScope))
        {
            var chain = GetNamespaceLookupChain(blockScope);
            for (var i = chain.Count - 1; i >= 1; i--)
            {
                _namespaceScopes.Push(chain[i]);
            }

            if (afterFirstScope is not null)
            {
                _namespaceScopes.Push(afterFirstScope);
            }

            _namespaceScopes.Push(chain[0]);
            return chain.Count + (afterFirstScope is null ? 0 : 1);
        }

        var pushed = PushNamespaceScopes(namespacePath);
        if (afterFirstScope is not null)
        {
            _namespaceScopes.Push(afterFirstScope);
            pushed++;
        }

        return pushed;
    }

    internal int PushDeclarationNamespaceScopes(SyntaxNode declaration) =>
        PushDeclarationNamespace(declaration);

    private NamespaceScope GetOrCreateNamespacePath(IReadOnlyList<string> namespacePath)
    {
        var scope = GetOrCreateNamespace(namespacePath[0]);
        for (var i = 1; i < namespacePath.Count; i++)
        {
            if (!scope.Namespaces.TryGetValue(namespacePath[i], out var nested))
            {
                nested = new NamespaceScope(namespacePath[i])
                {
                    Parent = scope,
                };
                scope.Namespaces[namespacePath[i]] = nested;
            }

            scope = nested;
        }

        return scope;
    }

    internal NamespaceScope? FindNamespaceScope(IReadOnlyList<string> path) =>
        FindNamespaceScope(path, path.Count);

    internal NamespaceScope? FindNamespaceScope(IReadOnlyList<string> path, int count)
    {
        if (count <= 0 || !_namespaces.TryGetValue(path[0], out var scope))
        {
            return null;
        }

        scope = ResolveNamespaceAlias(scope);
        for (var i = 1; i < count; i++)
        {
            if (!scope.Namespaces.TryGetValue(path[i], out var nested))
            {
                return null;
            }

            scope = ResolveNamespaceAlias(nested);
        }

        return scope;
    }

    internal NamespaceScope? FindNamespaceScopeUnresolved(IReadOnlyList<string> path, int count)
    {
        if (count <= 0 || !_namespaces.TryGetValue(path[0], out var scope))
        {
            return null;
        }

        for (var i = 1; i < count; i++)
        {
            if (!scope.Namespaces.TryGetValue(path[i], out var nested))
            {
                return null;
            }

            scope = nested;
        }

        return scope;
    }

    internal void InheritOuterNamespaceScopes(TypeResolver outer)
    {
        foreach (var pair in outer._namespaces)
        {
            var outerScope = outer.ResolveNamespaceAlias(pair.Value);
            if (!_namespaces.TryGetValue(pair.Key, out var innerScope))
            {
                innerScope = new NamespaceScope(pair.Key);
                _namespaces[pair.Key] = innerScope;
            }

            foreach (var member in outerScope.Types)
            {
                innerScope.Types.TryAdd(member.Key, member.Value);
            }

            foreach (var member in outerScope.ExportedTypes)
            {
                innerScope.ExportedTypes.TryAdd(member.Key, member.Value);
            }

            foreach (var member in outerScope.Values)
            {
                innerScope.Values.TryAdd(member.Key, member.Value);
            }

            foreach (var member in outerScope.ExportedValues)
            {
                innerScope.ExportedValues.TryAdd(member.Key, member.Value);
            }

            foreach (var name in outerScope.ExportedNamespaces)
            {
                innerScope.ExportedNamespaces.Add(name);
            }

            foreach (var member in outerScope.Namespaces)
            {
                innerScope.Namespaces.TryAdd(member.Key, member.Value);
            }

            foreach (var member in outerScope.NamespaceValueDeclarations)
            {
                innerScope.NamespaceValueDeclarations.TryAdd(member.Key, member.Value);
            }
        }
    }

    internal void ReplaceNamespaceTypeSymbols(IReadOnlyDictionary<TypeSymbol, TypeSymbol> replacements)
    {
        if (replacements.Count == 0)
        {
            return;
        }

        _globalNamespaceScopes.Clear();
        var visited = new HashSet<NamespaceScope>(ReferenceEqualityComparer.Instance);
        foreach (var scope in _namespaces.Values)
        {
            ReplaceScope(scope);
        }

        foreach (var scope in _namespaceBlockScopes.Values)
        {
            ReplaceScope(scope);
        }

        foreach (var scope in _declarationNamespaces.Values)
        {
            ReplaceScope(scope);
        }

        return;

        void ReplaceScope(NamespaceScope scope)
        {
            if (!visited.Add(scope))
            {
                return;
            }

            ReplaceTypes(scope.Types);
            ReplaceTypes(scope.ExportedTypes);
            foreach (var nested in scope.Namespaces.Values)
            {
                ReplaceScope(nested);
            }

            if (scope.Parent is not null)
            {
                ReplaceScope(scope.Parent);
            }

            if (scope.BlockParent is not null)
            {
                ReplaceScope(scope.BlockParent);
            }
        }

        void ReplaceTypes(Dictionary<string, TypeSymbol> types)
        {
            foreach (var pair in types.ToArray())
            {
                if (replacements.TryGetValue(pair.Value, out var replacement))
                {
                    types[pair.Key] = replacement;
                }
            }
        }
    }

    internal void ApplyProgramNamespaceExports(
        string namespaceName,
        IReadOnlyDictionary<string, TypeSymbol> exportedTypes)
    {
        if (!_namespaces.TryGetValue(namespaceName, out var scope))
        {
            return;
        }

        ApplyProgramNamespaceExportsToScope(ResolveNamespaceAlias(scope), exportedTypes);
        _globalNamespaceScopes.Clear();
    }

    internal void ApplyProgramNamespaceExports(
        IReadOnlyList<string> namespacePath,
        IReadOnlyDictionary<string, TypeSymbol> exportedTypes)
    {
        if (namespacePath.Count == 0 || FindNamespaceScope(namespacePath) is not { } scope)
        {
            return;
        }

        ApplyProgramNamespaceExportsToScope(ResolveNamespaceAlias(scope), exportedTypes);
        _globalNamespaceScopes.Clear();
    }

    private static void ApplyProgramNamespaceExportsToScope(
        NamespaceScope scope,
        IReadOnlyDictionary<string, TypeSymbol> exportedTypes)
    {
        foreach (var pair in exportedTypes)
        {
            if (scope.Types.TryGetValue(pair.Key, out var existing))
            {
                if (!scope.ExportedTypes.ContainsKey(pair.Key) || ReferenceEquals(existing, pair.Value))
                {
                    // Keep non-exported local declarations as local shadows. Exported
                    // namespace members receive the cross-file canonical symbol.
                    continue;
                }

                scope.Types[pair.Key] = pair.Value;
                scope.ExportedTypes[pair.Key] = pair.Value;
                continue;
            }

            scope.Types[pair.Key] = pair.Value;
            scope.ExportedTypes[pair.Key] = pair.Value;
        }
    }

    internal void ReplaceNamespaceValueSymbols(IReadOnlyDictionary<ValueSymbol, ValueSymbol> replacements)
    {
        if (replacements.Count == 0)
        {
            return;
        }

        _globalNamespaceScopes.Clear();
        var visited = new HashSet<NamespaceScope>(ReferenceEqualityComparer.Instance);
        foreach (var scope in _namespaces.Values)
        {
            ReplaceScope(scope);
        }

        foreach (var scope in _namespaceBlockScopes.Values)
        {
            ReplaceScope(scope);
        }

        foreach (var scope in _declarationNamespaces.Values)
        {
            ReplaceScope(scope);
        }

        return;

        void ReplaceScope(NamespaceScope scope)
        {
            if (!visited.Add(scope))
            {
                return;
            }

            ReplaceValues(scope.Values);
            ReplaceValues(scope.ExportedValues);
            ReplaceValues(scope.NamespaceValueDeclarations);
            foreach (var nested in scope.Namespaces.Values)
            {
                ReplaceScope(nested);
            }

            if (scope.Parent is not null)
            {
                ReplaceScope(scope.Parent);
            }

            if (scope.BlockParent is not null)
            {
                ReplaceScope(scope.BlockParent);
            }
        }

        void ReplaceValues(Dictionary<string, ValueSymbol> values)
        {
            foreach (var pair in values.ToArray())
            {
                if (replacements.TryGetValue(pair.Value, out var replacement))
                {
                    values[pair.Key] = replacement;
                }
            }
        }
    }

    internal void ApplyProgramNamespaceValues(
        string namespaceName,
        IReadOnlyDictionary<string, ValueSymbol> exportedValues)
    {
        if (exportedValues.Count == 0 ||
            !_namespaces.TryGetValue(namespaceName, out var scope))
        {
            return;
        }

        ApplyProgramNamespaceValuesToScope(ResolveNamespaceAlias(scope), exportedValues);
        _globalNamespaceScopes.Clear();
    }

    internal void ApplyProgramNamespaceValues(
        IReadOnlyList<string> namespacePath,
        IReadOnlyDictionary<string, ValueSymbol> exportedValues)
    {
        if (exportedValues.Count == 0 ||
            namespacePath.Count == 0 ||
            FindNamespaceScope(namespacePath) is not { } scope)
        {
            return;
        }

        ApplyProgramNamespaceValuesToScope(ResolveNamespaceAlias(scope), exportedValues);
        _globalNamespaceScopes.Clear();
    }

    private static void ApplyProgramNamespaceValuesToScope(
        NamespaceScope scope,
        IReadOnlyDictionary<string, ValueSymbol> exportedValues)
    {
        foreach (var pair in exportedValues)
        {
            if (scope.Values.TryGetValue(pair.Key, out var existing))
            {
                if (!scope.ExportedValues.ContainsKey(pair.Key) || ReferenceEquals(existing, pair.Value))
                {
                    // Keep non-exported local declarations as local shadows.
                    continue;
                }

                scope.Values[pair.Key] = pair.Value;
                scope.ExportedValues[pair.Key] = pair.Value;
                if (scope.NamespaceValueDeclarations.ContainsKey(pair.Key))
                {
                    scope.NamespaceValueDeclarations[pair.Key] = pair.Value;
                }

                continue;
            }

            scope.Values[pair.Key] = pair.Value;
            scope.ExportedValues[pair.Key] = pair.Value;
            if (scope.NamespaceValueDeclarations.ContainsKey(pair.Key))
            {
                scope.NamespaceValueDeclarations[pair.Key] = pair.Value;
            }
        }
    }

    internal void RegisterNamespaceAlias(
        IReadOnlyList<string> namespacePath,
        string aliasName,
        IReadOnlyList<string> targetPath,
        bool isExported)
    {
        var scope = GetOrCreateNamespace(namespacePath[0]);
        for (var i = 1; i < namespacePath.Count; i++)
        {
            if (!scope.Namespaces.TryGetValue(namespacePath[i], out var nested))
            {
                nested = new NamespaceScope(namespacePath[i]) { Parent = scope };
                scope.Namespaces[namespacePath[i]] = nested;
            }

            scope = nested;
        }

        if (!scope.Namespaces.TryGetValue(aliasName, out var alias))
        {
            alias = new NamespaceScope(aliasName)
            {
                Parent = scope,
                AliasTargetPath = targetPath,
            };
            scope.Namespaces[aliasName] = alias;
        }

        if (isExported)
        {
            scope.ExportedNamespaces.Add(aliasName);
        }
    }

    internal void RegisterExportedNamespaceScope(
        IReadOnlyList<string> namespacePath,
        NamespaceScope exportedScope)
    {
        if (namespacePath.Count == 0)
        {
            return;
        }

        var scope = GetOrCreateNamespace(namespacePath[0]);
        for (var i = 1; i < namespacePath.Count; i++)
        {
            var segment = namespacePath[i];
            if (!scope.Namespaces.TryGetValue(segment, out var nested))
            {
                nested = new NamespaceScope(segment) { Parent = scope };
                scope.Namespaces[segment] = nested;
            }

            scope.ExportedNamespaces.Add(segment);
            scope = nested;
        }

        foreach (var pair in exportedScope.Types)
        {
            scope.Types.TryAdd(pair.Key, pair.Value);
        }

        foreach (var pair in exportedScope.ExportedTypes)
        {
            scope.ExportedTypes.TryAdd(pair.Key, pair.Value);
        }

        foreach (var pair in exportedScope.Values)
        {
            scope.Values.TryAdd(pair.Key, pair.Value);
        }

        foreach (var pair in exportedScope.ExportedValues)
        {
            scope.ExportedValues.TryAdd(pair.Key, pair.Value);
        }
    }

    private NamespaceScope ResolveNamespaceAlias(NamespaceScope scope, int depth = 0) =>
        ResolveNamespaceAlias(
            scope,
            depth,
            new HashSet<NamespaceScope>(ReferenceEqualityComparer.Instance));

    private NamespaceScope ResolveNamespaceAlias(
        NamespaceScope scope,
        int depth,
        HashSet<NamespaceScope> active)
    {
        if (!active.Add(scope))
        {
            return scope;
        }

        var added = new List<NamespaceScope> { scope };
        try
        {
            for (var currentDepth = depth;
                 scope.AliasTargetPath is { Count: > 0 } targetPath && currentDepth < 16;
                 currentDepth++)
            {
                if (!_namespaces.TryGetValue(targetPath[0], out var target))
                {
                    break;
                }

                target = ResolveNamespaceAlias(target, depth + 1, active);
                for (var i = 1; i < targetPath.Count && target is not null; i++)
                {
                    if (!target.Namespaces.TryGetValue(targetPath[i], out var nested))
                    {
                        target = null;
                        break;
                    }

                    target = ResolveNamespaceAlias(nested, depth + 1, active);
                }

                if (target is null || ReferenceEquals(target, scope) || active.Contains(target))
                {
                    break;
                }

                if (!active.Add(target))
                {
                    break;
                }

                added.Add(target);
                scope = target;
            }

            return scope;
        }
        finally
        {
            for (var i = 0; i < added.Count; i++)
            {
                active.Remove(added[i]);
            }
        }
    }

    internal NamespaceScope ResolveNamespaceAliasScope(NamespaceScope scope) =>
        ResolveNamespaceAlias(scope);

    internal NamespaceScope? FindGlobalNamespaceScope(IReadOnlyList<string> path) =>
        FindGlobalNamespaceScope(path, path.Count);

    internal NamespaceScope? FindGlobalNamespaceScope(IReadOnlyList<string> path, int count)
    {
        var local = FindNamespaceScope(path, count);
        if (local is not null || count <= 0)
        {
            return local;
        }

        var cacheKey = BuildNamespacePathKey(path, count);
        if (_globalNamespaceScopes.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        NamespaceScope? resolved = null;
        if (count > 1)
        {
            resolved = ResolveGlobalNamespacePath(path, count);
        }
        else if (_libraries?.GetNamespaceScope(path[0]) is { } libraryNamespace)
        {
            resolved = libraryNamespace;
        }
        else if (_libraries?.GetProgramNamespaceScope(path[0]) is { } programNamespace)
        {
            resolved = programNamespace;
        }

        if (resolved is null && _libraries is not null &&
            _libraries.TryGetValue(path[0], out var globalValue) &&
            globalValue.Type is ModuleNamespaceType namespaceType)
        {
            resolved = namespaceType.Target.CreateExportedNamespaceScope(path[0]);
        }

        if (resolved is not null)
        {
            _globalNamespaceScopes[cacheKey] = resolved;
        }

        return resolved;
    }

    // Provenance: pinned typescript-go internal/checker/jsx.go getJsxNamespaceAt uses
    // getGlobalSymbol for the JSX fallback. This lookup ignores current-module lexical
    // namespace declarations and consults only merged program globals and libraries.
    internal NamespaceScope? FindGlobalOnlyNamespaceScope(IReadOnlyList<string> path)
    {
        if (path.Count == 0)
        {
            return null;
        }

        var cacheKey = BuildNamespacePathKey(path, path.Count);
        if (_globalNamespaceScopes.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        NamespaceScope? resolved = null;
        if (path.Count > 1)
        {
            resolved = ResolveGlobalNamespacePath(path);
        }
        else if (_libraries?.GetNamespaceScope(path[0]) is { } libraryNamespace)
        {
            resolved = libraryNamespace;
        }
        else if (_libraries?.GetProgramNamespaceScope(path[0]) is { } programNamespace)
        {
            resolved = programNamespace;
        }

        if (resolved is null && _libraries is not null &&
            _libraries.TryGetValue(path[0], out var globalValue) &&
            globalValue.Type is ModuleNamespaceType namespaceType)
        {
            resolved = namespaceType.Target.CreateExportedNamespaceScope(path[0]);
        }

        if (resolved is not null)
        {
            _globalNamespaceScopes[cacheKey] = resolved;
        }

        return resolved;
    }

    private static string BuildNamespacePathKey(IReadOnlyList<string> path, int count)
    {
        if (count == 1)
        {
            return path[0];
        }

        var length = count - 1;
        for (var i = 0; i < count; i++)
        {
            length += path[i].Length;
        }

        return string.Create(length, (path, count), static (span, state) =>
        {
            var offset = 0;
            for (var i = 0; i < state.count; i++)
            {
                if (i > 0)
                {
                    span[offset++] = '\0';
                }

                var segment = state.path[i];
                segment.AsSpan().CopyTo(span[offset..]);
                offset += segment.Length;
            }
        });
    }

    private NamespaceScope? ResolveGlobalNamespacePath(IReadOnlyList<string> path) =>
        ResolveGlobalNamespacePath(path, path.Count);

    private NamespaceScope? ResolveGlobalNamespacePath(IReadOnlyList<string> path, int count)
    {
        if (count <= 0)
        {
            return null;
        }

        NamespaceScope? scope = null;
        if (_libraries?.GetNamespaceScope(path[0]) is { } libraryNamespace)
        {
            scope = libraryNamespace;
        }
        else if (_libraries?.GetProgramNamespaceScope(path[0]) is { } programNamespace)
        {
            scope = programNamespace;
        }

        if (scope is not null)
        {
            for (var i = 1; i < count; i++)
            {
                if (!scope.Namespaces.TryGetValue(path[i], out var nested))
                {
                    return null;
                }

                scope = nested;
            }

            return scope;
        }

        ValueSymbol? rootValue = null;
        if (!_values.TryGetValue(path[0], out rootValue) &&
            !(_libraries is not null && _libraries.TryGetValue(path[0], out rootValue!)))
        {
            return null;
        }

        var rootType = TypeRelations.Materialize(
            _resolveValueType is not null ? _resolveValueType(rootValue) : rootValue.Type);
        if (rootType is not ModuleNamespaceType moduleNamespace)
        {
            return null;
        }

        if (count > 1 &&
            moduleNamespace.Target.Module.IsDeclarationFile &&
            moduleNamespace.Target.GetNestedNamespaceBinder(path[0]) is { } namedNestedBinder)
        {
            moduleNamespace = new ModuleNamespaceType(
                namedNestedBinder,
                moduleNamespace.IsTypeOnlyImport,
                moduleNamespace.IsCjsModuleExports);
        }

        for (var i = 1; i < count; i++)
        {
            var segment = path[i];
            var lookup = moduleNamespace.Target.Context.LookupExport(moduleNamespace.Target, segment);
            if (lookup.Status == ExportLookupStatus.Found &&
                lookup.Binding is { ValueSymbol: { } nestedValue } binding &&
                ResolveLinkedValueType(binding.Owner, nestedValue) is ModuleNamespaceType exportedNested)
            {
                moduleNamespace = exportedNested;
                continue;
            }

            // Ambient declaration namespaces treat plain nested namespaces as exported even
            // when the enclosing block also contains explicit `export` declarations. The
            // binder's export table can omit that implicit edge, while the nested binder is
            // still registered and owns the complete type scope (for example React.JSX in
            // @types/react 18). Provenance: pinned typescript-go symbol exports include
            // ambient module members irrespective of redundant `export` modifiers.
            if (moduleNamespace.Target.Module.IsDeclarationFile &&
                moduleNamespace.Target.GetNestedNamespaceBinder(segment) is { } nestedBinder)
            {
                moduleNamespace = new ModuleNamespaceType(
                    nestedBinder,
                    moduleNamespace.IsTypeOnlyImport,
                    moduleNamespace.IsCjsModuleExports);
                continue;
            }

            return null;
        }

        return moduleNamespace.Target.CreateExportedNamespaceScope(path[count - 1]);
    }

    internal int PushNamespaceScopes(IReadOnlyList<string> path)
    {
        var scopes = new List<NamespaceScope>();
        for (var length = 1; length <= path.Count; length++)
        {
            if (FindNamespaceScope(path, length) is { } scope)
            {
                scopes.Add(scope);
            }
        }

        foreach (var scope in scopes)
        {
            _namespaceScopes.Push(scope);
        }

        return scopes.Count;
    }

    internal void PopNamespaceScopes(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _namespaceScopes.Pop();
        }
    }

    internal void PushNamespaceScope(NamespaceScope scope)
    {
        _namespaceScopes.Push(scope);
    }

    internal int PushDeclarationNamespaceScopes(ValueSymbol symbol)
    {
        SyntaxNode? declaration = (SyntaxNode?)symbol.VariableDeclaration ?? symbol.FunctionDeclaration;
        if (declaration is null ||
            !_declarationNamespaces.TryGetValue(declaration, out var scope))
        {
            return 0;
        }

        var chain = GetNamespaceLookupChain(scope);

        for (var i = chain.Count - 1; i >= 0; i--)
        {
            _namespaceScopes.Push(chain[i]);
        }

        return chain.Count;
    }

    internal void RegisterNestedNamespace(IReadOnlyList<string> namespacePath, bool isExported)
    {
        var scope = GetOrCreateNamespace(namespacePath[0]);
        for (var i = 1; i < namespacePath.Count; i++)
        {
            if (!scope.Namespaces.TryGetValue(namespacePath[i], out var nested))
            {
                nested = new NamespaceScope(namespacePath[i]) { Parent = scope };
                scope.Namespaces[namespacePath[i]] = nested;
            }

            if (i == namespacePath.Count - 1 && isExported)
            {
                scope.ExportedNamespaces.Add(namespacePath[i]);
            }

            scope = nested;
        }
    }

    internal void RegisterNestedNamespace(
        NamespaceScope blockScope,
        IReadOnlyList<string> namespacePath,
        bool isExported)
    {
        if (namespacePath.Count == 0)
        {
            return;
        }

        RegisterNestedNamespace(namespacePath, isExported);
        var target = GetOrCreateNamespace(namespacePath[0]);
        for (var i = 1; i < namespacePath.Count; i++)
        {
            target = target.Namespaces[namespacePath[i]];
        }

        blockScope.Namespaces[namespacePath[^1]] = target;
        if (isExported)
        {
            blockScope.ExportedNamespaces.Add(namespacePath[^1]);
        }
    }

    internal void RegisterNamespaceMember(
        IReadOnlyList<string> namespacePath,
        TypeSymbol? typeSymbol,
        ValueSymbol? valueSymbol,
        bool? isExported = null,
        bool suppressTypeExport = false,
        bool suppressValueExport = false)
    {
        var scope = GetOrCreateNamespace(namespacePath[0]);
        for (var i = 1; i < namespacePath.Count; i++)
        {
            if (!scope.Namespaces.TryGetValue(namespacePath[i], out var nested))
            {
                nested = new NamespaceScope(namespacePath[i]) { Parent = scope };
                scope.Namespaces[namespacePath[i]] = nested;
            }

            // The single-file Checker registration path cannot supply namespace visibility
            // metadata without changing its call sites, so preserve its prior all-visible
            // behavior for relative qualified references. ModuleBinder supplies exact flags.
            if (isExported is null)
            {
                scope.ExportedNamespaces.Add(namespacePath[i]);
            }

            scope = nested;
        }

        RegisterNamespaceMember(
            scope,
            typeSymbol,
            valueSymbol,
            isExported,
            suppressTypeExport,
            suppressValueExport);
    }

    internal void RegisterNamespaceMember(
        NamespaceScope scope,
        TypeSymbol? typeSymbol,
        ValueSymbol? valueSymbol,
        bool? isExported = null,
        bool suppressTypeExport = false,
        bool suppressValueExport = false) =>
        RegisterNamespaceMemberCore(
            scope,
            typeSymbol,
            valueSymbol,
            isExported,
            suppressTypeExport,
            suppressValueExport);

    private void RegisterNamespaceMemberCore(
        NamespaceScope scope,
        TypeSymbol? typeSymbol,
        ValueSymbol? valueSymbol,
        bool? isExported,
        bool suppressTypeExport,
        bool suppressValueExport)
    {
        var exported = isExported ?? true;
        var skipValueRegistration = false;
        var registerValueForExportOnly = false;

        if (typeSymbol is not null)
        {
            var typeName = typeSymbol.Name;
            scope.Types.TryGetValue(typeName, out var existingLocalType);
            scope.ExportedTypes.TryGetValue(typeName, out var existingExportedType);
            var existingLocalWasExported = existingLocalType is not null &&
                                           ReferenceEquals(existingLocalType, existingExportedType);
            var mixedVisibility = existingLocalType is not null && existingLocalWasExported != exported;
            var registeredType = existingLocalType ?? typeSymbol;

            if (existingLocalType is not null && ReferenceEquals(existingLocalType, typeSymbol))
            {
                if (exported && !suppressTypeExport && existingExportedType is null)
                {
                    scope.ExportedTypes[typeName] = typeSymbol;
                }
            }
            else if (existingLocalType is null)
            {
                scope.Types[typeName] = typeSymbol;
                if (exported && !suppressTypeExport)
                {
                    scope.ExportedTypes[typeName] = typeSymbol;
                }
            }
            else if (mixedVisibility)
            {
                // Provenance: pinned typescript-go internal/binder/binder.go declareModuleMember
                // and internal/checker/checker.go checkExportsOnMergedDeclarations. Exported
                // declarations occupy export and local tables separately; mixing export modifiers
                // is diagnosed by the checker (TS2395), while a non-mergeable local conflict that
                // precedes a later export still reports the binder exclusion diagnostic (TS2300/
                // TS2567). The first local declaration remains the lexical binding, and a fresh
                // export symbol may still expose the incoming exported declaration.
                var existingFlags = SymbolFlagsAdapter.GetFlags(existingLocalType);
                var incomingFlags = SymbolFlagsAdapter.GetFlags(typeSymbol);
                if (!exported)
                {
                    NamespaceTypeConflictReporter.ReportConflict(
                        _diagnostics,
                        _source,
                        existingLocalType,
                        typeSymbol,
                        typeSymbol.Span,
                        2395);
                    skipValueRegistration = true;
                }
                else
                {
                    var canMergeLocal = SymbolFlagsAdapter.CanMerge(existingFlags, incomingFlags);
                    // Exported declarations enter the local table with ExportValue (for classes
                    // and enums) or no declaration flags (for types), so an incoming exported
                    // enum is not identified as an enum by the local declaration's exclusion check.
                    var conflictCode = NamespaceTypeConflictReporter.GetLocalExportConflictCode(existingFlags);
                    NamespaceTypeConflictReporter.ReportConflict(
                        _diagnostics,
                        _source,
                        existingLocalType,
                        typeSymbol,
                        typeSymbol.Span,
                        canMergeLocal ? 2395 : conflictCode);
                    var conflictsWithExistingExport = false;
                    if (suppressTypeExport)
                    {
                        conflictsWithExistingExport = false;
                    }
                    else if (existingExportedType is null)
                    {
                        scope.ExportedTypes[typeName] = typeSymbol;
                    }
                    else
                    {
                        var exportedFlags = SymbolFlagsAdapter.GetFlags(existingExportedType);
                        if (SymbolFlagsAdapter.CanMerge(exportedFlags, incomingFlags))
                        {
                            scope.ExportedTypes[typeName] = MergeNamespaceTypes(existingExportedType, typeSymbol);
                        }
                        else
                        {
                            NamespaceTypeConflictReporter.ReportConflict(
                                _diagnostics,
                                _source,
                                existingExportedType,
                                typeSymbol,
                                typeSymbol.Span,
                                NamespaceTypeConflictReporter.GetConflictCode(exportedFlags, incomingFlags));
                            conflictsWithExistingExport = true;
                        }
                    }

                    if (conflictsWithExistingExport)
                    {
                        skipValueRegistration = true;
                    }
                    else if (!canMergeLocal)
                    {
                        registerValueForExportOnly = true;
                    }
                }
            }
            else if (SymbolFlagsAdapter.CanMerge(existingLocalType, typeSymbol))
            {
                registeredType = MergeNamespaceTypes(existingLocalType, typeSymbol);
                scope.Types[typeName] = registeredType;
                if (exported && !suppressTypeExport)
                {
                    scope.ExportedTypes[typeName] = registeredType;
                }
            }
            else
            {
                // Provenance: pinned typescript-go internal/binder/binder.go declareSymbolEx
                // retains the original table symbol on conflict and attaches the incoming
                // declaration to a fresh symbol that is not inserted into the table.
                var existingFlags = SymbolFlagsAdapter.GetFlags(existingLocalType);
                var incomingFlags = SymbolFlagsAdapter.GetFlags(typeSymbol);
                NamespaceTypeConflictReporter.ReportConflict(
                    _diagnostics,
                    _source,
                    existingLocalType,
                    typeSymbol,
                    typeSymbol.Span,
                    NamespaceTypeConflictReporter.GetConflictCode(existingFlags, incomingFlags));
                registeredType = existingLocalType;
                skipValueRegistration = true;
            }

            RegisterTypeDeclarationNamespaces(scope, registeredType);
            if (!ReferenceEquals(registeredType, typeSymbol))
            {
                RegisterTypeDeclarationNamespaces(scope, typeSymbol);
            }
        }

        if (valueSymbol is not null && !skipValueRegistration)
        {
            RegisterValueDeclarationNamespaces(scope, valueSymbol);
            if (registerValueForExportOnly)
            {
                if (exported && !suppressValueExport && !scope.ExportedValues.ContainsKey(valueSymbol.Name))
                {
                    EnsureDeferredNamespaceFunctionType(valueSymbol);
                    scope.ExportedValues[valueSymbol.Name] = valueSymbol;
                }

                return;
            }

            var span = valueSymbol.Span;
            var incomingIsNamespace = ValueSymbol.IsNamespaceValueSymbol(valueSymbol);
            var hadExportedValue = scope.ExportedValues.TryGetValue(valueSymbol.Name, out var existingExport);
            ValueSymbol registeredValue;
            if (!scope.Values.TryGetValue(valueSymbol.Name, out var existingValue) &&
                !scope.NamespaceValueDeclarations.TryGetValue(valueSymbol.Name, out existingValue))
            {
                registeredValue = valueSymbol;
                if (incomingIsNamespace)
                {
                    scope.NamespaceValueDeclarations[valueSymbol.Name] = valueSymbol;
                }
                else
                {
                    scope.Values[valueSymbol.Name] = valueSymbol;
                }
            }
            else
            {
                // Provenance: pinned typescript-go internal/binder/binder.go declareSymbolEx
                // reports incompatible declarations against every existing declaration span
                // and binds the incoming declaration to a fresh symbol.
                var existingIsNamespace = ValueSymbol.IsNamespaceValueSymbol(existingValue);
                if (NamespaceValueMerger.ContainsMergedValue(valueSymbol, existingValue))
                {
                    registeredValue = valueSymbol;
                    if (incomingIsNamespace)
                    {
                        scope.Values.Remove(valueSymbol.Name);
                        scope.NamespaceValueDeclarations[valueSymbol.Name] = valueSymbol;
                    }
                    else
                    {
                        scope.NamespaceValueDeclarations.Remove(valueSymbol.Name);
                        scope.Values[valueSymbol.Name] = valueSymbol;
                    }
                }
                else
                {
                    var merge = NamespaceValueMerger.Merge(
                        existingValue,
                        valueSymbol,
                        span,
                        existingIsNamespace,
                        incomingIsNamespace);
                    if (merge.IsConflict)
                    {
                        NamespaceValueMerger.ReportConflict(
                            _diagnostics,
                            _source,
                            existingValue,
                            valueSymbol,
                            span,
                            merge.ConflictCode);
                    }

                    if (merge.ReplaceExisting)
                    {
                        registeredValue = valueSymbol;
                        if (incomingIsNamespace)
                        {
                            scope.Values.Remove(valueSymbol.Name);
                            scope.NamespaceValueDeclarations[valueSymbol.Name] = valueSymbol;
                        }
                        else
                        {
                            scope.NamespaceValueDeclarations.Remove(valueSymbol.Name);
                            scope.Values[valueSymbol.Name] = valueSymbol;
                        }
                    }
                    else
                    {
                        registeredValue = existingValue;
                    }
                }
            }

            if (!suppressValueExport &&
                (exported || (hadExportedValue && !ReferenceEquals(existingExport, registeredValue))))
            {
                scope.ExportedValues[registeredValue.Name] = registeredValue;
            }

            RegisterValueDeclarationNamespaces(scope, registeredValue);
            EnsureDeferredNamespaceFunctionType(registeredValue);
        }
    }

    private void RegisterValueDeclarationNamespaces(NamespaceScope scope, ValueSymbol symbol)
    {
        if (symbol.VariableDeclaration is { } variableDeclaration)
        {
            _declarationNamespaces[variableDeclaration] = scope;
        }

        foreach (var functionDeclaration in symbol.FunctionDeclarations)
        {
            _declarationNamespaces[functionDeclaration] = scope;
        }
    }

    private void EnsureDeferredNamespaceFunctionType(ValueSymbol symbol)
    {
        // ModuleBinder/Checker predeclare namespace functions as resolved `any` values because
        // signatures can reference declarations later in the namespace. Preserve the symbol's
        // real function type lazily instead of discarding its parameters, generics, return type,
        // and type predicate. Provenance: pinned typescript-go resolveValueMembers/checker
        // resolves a function value from all merged declarations on demand.
        if (symbol is { IsTypeResolved: true, IsFunction: true, FunctionDeclaration: not null } &&
            symbol.Type is PrimitiveType { IsAny: true })
        {
            symbol.Type = new DeferredNamespaceFunctionType(this, symbol);
        }
    }

    private TsType ResolveNamespaceFunctionType(ValueSymbol symbol)
    {
        var declarations = symbol.FunctionDeclarations;
        if (declarations.Count == 0)
        {
            return PrimitiveType.Any;
        }

        var overloads = declarations.Where(static declaration => declaration.Body is null).ToArray();
        if (overloads.Length > 1 || overloads.Length == 1 && declarations.Count > 1)
        {
            return new ObjectType(
                symbol.Name,
                callSignatures: overloads.Select(ResolveNamespaceFunctionSignature).ToArray());
        }

        return ResolveNamespaceFunctionSignature(symbol.FunctionDeclaration ?? declarations[0]);
    }

    private FunctionType ResolveNamespaceFunctionSignature(FunctionDeclarationSyntax declaration)
    {
        var environment = CreateTypeArgumentMap(declaration.TypeParameters);
        var parameters = ResolveRuntimeParameters(
            declaration.Parameters,
            environment,
            reportUnusedRenames: declaration.Body is null,
            out var valueBindings);
        TypePredicateInfo? typePredicate = null;
        TsType returnType;
        if (declaration.ReturnType is TypePredicateSyntax predicate)
        {
            typePredicate = TypePredicateInfo.FromSyntax(
                predicate,
                predicate.Type is null
                    ? null
                    : ResolveTypeWithTypeQueryBindings(predicate.Type, environment, valueBindings));
            returnType = predicate.IsAsserts ? PrimitiveType.Void : PrimitiveType.Boolean;
        }
        else if (declaration.ReturnType is not null)
        {
            returnType = ResolveTypeWithTypeQueryBindings(declaration.ReturnType, environment, valueBindings);
        }
        else
        {
            returnType = InferFunctionReturnType(declaration, environment);
        }

        if ((declaration.Modifiers & SyntaxModifiers.Async) != 0 && !declaration.IsGenerator)
        {
            returnType = _libraries is not null && _libraries.TryGetType("Promise", out var promiseType) &&
                promiseType is InterfaceSymbol promiseInterface
                    ? promiseInterface.Instantiate([returnType])
                    : new ObjectType($"Promise<{returnType.DisplayName}>");
        }
        else if (declaration.IsGenerator && declaration.ReturnType is null)
        {
            returnType = WrapGeneratorTypeForInference(
                PrimitiveType.Any,
                returnType,
                isAsync: (declaration.Modifiers & SyntaxModifiers.Async) != 0);
        }

        return new FunctionType(
            parameters,
            returnType,
            declaration.Name.Value,
            typeParameters: GetTypeParameters(environment, declaration.TypeParameters),
            typePredicate: typePredicate);
    }

    private static TypeSymbol MergeNamespaceTypes(TypeSymbol existingType, TypeSymbol incomingType)
    {
        if (existingType is EnumSymbol existingEnum && incomingType is EnumSymbol incomingEnum)
        {
            existingEnum.AddMergedDeclaration(incomingEnum.Declaration);
            return existingEnum;
        }

        if (existingType is ClassSymbol existingClass && incomingType is InterfaceSymbol incomingInterface)
        {
            existingClass.AddMergedInterface(incomingInterface.Declaration, incomingInterface.Resolver);
            return existingClass;
        }

        if (existingType is InterfaceSymbol existingInterface && incomingType is ClassSymbol incomingClass)
        {
            foreach (var (declaration, resolver) in existingInterface.AllDeclarations)
            {
                incomingClass.AddMergedInterface(declaration, resolver, precedesClass: true);
            }

            return incomingClass;
        }

        if (existingType is InterfaceSymbol existingInterfaceSame && incomingType is InterfaceSymbol incomingInterfaceSame)
        {
            existingInterfaceSame.AddMergedDeclaration(incomingInterfaceSame.Declaration, incomingInterfaceSame.Resolver);
            return existingInterfaceSame;
        }

        return existingType;
    }

    private void RegisterTypeDeclarationNamespaces(NamespaceScope scope, TypeSymbol symbol)
    {
        switch (symbol)
        {
            case InterfaceSymbol interfaceSymbol:
                foreach (var (declaration, _) in interfaceSymbol.AllDeclarations)
                {
                    _declarationNamespaces[declaration] = scope;
                    RegisterTypeParameterDeclarationScope(scope, declaration.TypeParameters);
                }

                break;
            case TypeAliasSymbol typeAlias:
                _declarationNamespaces[typeAlias.Declaration] = scope;
                RegisterTypeParameterDeclarationScope(scope, typeAlias.Declaration.TypeParameters);
                break;
            case ClassSymbol classSymbol:
                _declarationNamespaces[classSymbol.Declaration] = scope;
                RegisterTypeParameterDeclarationScope(scope, classSymbol.Declaration.TypeParameters);
                foreach (var mergedInterface in classSymbol.MergedInterfaceDeclarations)
                {
                    _declarationNamespaces[mergedInterface] = scope;
                    RegisterTypeParameterDeclarationScope(scope, mergedInterface.TypeParameters);
                }

                break;
            case EnumSymbol enumSymbol:
                foreach (var enumDeclaration in enumSymbol.AllDeclarations)
                {
                    _declarationNamespaces[enumDeclaration] = scope;
                }

                break;
        }
    }

    private void RegisterTypeParameterDeclarationScope(
        NamespaceScope scope,
        IReadOnlyList<TypeParameterSyntax> parameters)
    {
        foreach (var parameter in parameters)
        {
            _typeParameterDeclarationScopes[parameter] = scope;
        }
    }

    private int PushDeclarationNamespace(SyntaxNode declaration)
    {
        if (!_declarationNamespaces.TryGetValue(declaration, out var scope))
        {
            return 0;
        }

        var chain = GetNamespaceLookupChain(scope);
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            _namespaceScopes.Push(chain[i]);
        }

        return chain.Count;
    }

    internal TsType ResolveTypeAlias(TypeAliasDeclarationSyntax declaration, IReadOnlyDictionary<string, TsType> environment)
    {
        using var programContextScope = SemanticProgramContext.Enter(_programContext);
        if (TryResolveStringMappingIntrinsic(declaration, environment, out var stringMappingResult))
        {
            return stringMappingResult;
        }

        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go getTypeAliasInstantiation handles IntrinsicTypeKindNoInfer
        // by returning getNoInferType(typeArguments[0]). The bundled declaration is
        // `type NoInfer<T> = intrinsic`, whose intrinsic keyword otherwise resolves as any.
        if (IsNoInferIntrinsicDeclaration(declaration))
        {
            return environment.TryGetValue(declaration.TypeParameters[0].Name.Value, out var typeArgument)
                ? NoInferType.Create(typeArgument)
                : ErrorType.Instance;
        }

        var pushedNamespaceScopes = PushDeclarationNamespace(declaration);
        try
        {
            var resolved = ResolveType(declaration.Type, environment);
            if (resolved is IntersectionType intersection)
            {
                // Generic mapped intersections keep an intersection source for relations while
                // exposing an object view to element-access and index-signature consumers.
                var aliasDisplayName = declaration.TypeParameters.Count == 0
                    ? declaration.Name.Value
                    : $"{declaration.Name.Value}<{string.Join(", ", declaration.TypeParameters.Select(parameter =>
                        environment.TryGetValue(parameter.Name.Value, out var argument)
                            ? argument.DisplayName
                            : parameter.Name.Value))}>";

                if (TypeOperations.TryCreateMappedIntersectionObjectView(intersection, aliasDisplayName, out var view))
                {
                    return view;
                }
            }

            return resolved;
        }
        finally
        {
            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }
        }
    }

    private static bool IsNoInferIntrinsicDeclaration(TypeAliasDeclarationSyntax declaration)
    {
        if (declaration.Name.Value != "NoInfer" || declaration.TypeParameters.Count != 1)
        {
            return false;
        }

        var declaredType = declaration.Type;
        while (declaredType is ParenthesizedTypeSyntax parenthesized)
        {
            declaredType = parenthesized.Type;
        }

        return declaredType is KeywordTypeSyntax { Kind: SyntaxKind.IntrinsicKeyword };
    }

    internal enum StringMappingKind
    {
        Uppercase,
        Lowercase,
        Capitalize,
        Uncapitalize,
    }

    private bool TryResolveStringMappingIntrinsic(
        TypeAliasDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType> environment,
        out TsType result)
    {
        result = null!;
        StringMappingKind kind;
        switch (declaration.Name.Value)
        {
            case "Uppercase": kind = StringMappingKind.Uppercase; break;
            case "Lowercase": kind = StringMappingKind.Lowercase; break;
            case "Capitalize": kind = StringMappingKind.Capitalize; break;
            case "Uncapitalize": kind = StringMappingKind.Uncapitalize; break;
            default: return false;
        }

        if (declaration.TypeParameters.Count != 1)
        {
            return false;
        }

        var declaredType = declaration.Type;
        while (declaredType is ParenthesizedTypeSyntax parenthesized)
        {
            declaredType = parenthesized.Type;
        }

        if (declaredType is not KeywordTypeSyntax { Kind: SyntaxKind.IntrinsicKeyword })
        {
            return false;
        }

        if (!environment.TryGetValue(declaration.TypeParameters[0].Name.Value, out var argument))
        {
            result = ErrorType.Instance;
        }
        else
        {
            argument = TypeRelations.Materialize(argument);
            result = ApplyStringMapping(argument, kind);
        }

        return true;
    }

    // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
    // getStringMappingType/applyTemplateStringMapping. String mappings over concrete string
    // literals are evaluated, while mappings over string, any, generic index types, and other
    // mappings remain explicit StringMappingType nodes so relations and diagnostics retain them.
    internal static TsType ApplyStringMapping(TsType rawType, StringMappingKind kind)
    {
        var type = TypeRelations.Materialize(rawType);
        switch (type)
        {
            case LiteralType { BaseType.DisplayName: "string" } literal:
                var rawText = literal.UnderlyingValue ?? literal.Value;
                var decoded = JsStringLiteralDecoder.DecodeQuoted(Encoding.UTF8.GetBytes(rawText));
                var text = decoded.IsValid ? decoded.Value : rawText;
                var mapped = kind switch
                {
                    StringMappingKind.Uppercase => text.ToUpperInvariant(),
                    StringMappingKind.Lowercase => text.ToLowerInvariant(),
                    StringMappingKind.Capitalize => Capitalize(text),
                    StringMappingKind.Uncapitalize => Uncapitalize(text),
                    _ => text,
                };
                return new LiteralType(
                    new ExpressionSyntaxValue(JsStringCodec.Quote(mapped)),
                    PrimitiveType.String);
            case EnumType { IsNumeric: true, HasUnknownValues: false, KnownNumericValues.Count: > 0 } enumType:
                return UnionType.CreateFromResolvedTypes(
                    enumType.KnownNumericValues
                        .Select(value => ApplyStringMapping(
                            new LiteralType(
                                new ExpressionSyntaxValue(FormatEnumMemberNumber(value)),
                                PrimitiveType.Number),
                            kind))
                        .ToArray());
            case UnionType union:
                return UnionType.CreateFromResolvedTypes(
                    union.Types.Select(member => ApplyStringMapping(member, kind)).ToArray());
            case IntersectionType intersection:
                if (TemplateLiteralTypes.IsGenericIndexType(intersection))
                {
                    return new StringMappingType(kind, type);
                }

                foreach (var member in intersection.Types)
                {
                    var materializedMember = TypeRelations.Materialize(member);
                    var mappedMember = ApplyStringMapping(materializedMember, kind);
                    if (!ReferenceEquals(mappedMember, materializedMember))
                    {
                        return mappedMember;
                    }
                }

                return type;
            case TemplateLiteralType template:
                var texts = template.Texts.ToArray();
                var types = template.Types.ToArray();
                if (kind is StringMappingKind.Uppercase or StringMappingKind.Lowercase)
                {
                    for (var i = 0; i < texts.Length; i++)
                    {
                        texts[i] = kind == StringMappingKind.Uppercase
                            ? texts[i].ToUpperInvariant()
                            : texts[i].ToLowerInvariant();
                    }

                    for (var i = 0; i < types.Length; i++)
                    {
                        types[i] = ApplyStringMapping(types[i], kind);
                    }
                }
                else if (texts[0].Length > 0)
                {
                    texts[0] = kind == StringMappingKind.Capitalize
                        ? Capitalize(texts[0])
                        : Uncapitalize(texts[0]);
                }
                else
                {
                    types[0] = ApplyStringMapping(types[0], kind);
                }

                return TemplateLiteralTypes.Create(texts, types);
            case StringMappingType mapping when mapping.Kind == kind:
                return mapping;
            case PrimitiveType { IsAny: true } or PrimitiveType { DisplayName: "string" }:
            case StringMappingType:
                return new StringMappingType(kind, type);
            default:
                if (TemplateLiteralTypes.IsGenericIndexType(type))
                {
                    return new StringMappingType(kind, type);
                }

                if (TemplateLiteralTypes.IsPatternLiteralPlaceholderType(type))
                {
                    return new StringMappingType(
                        kind,
                        TemplateLiteralTypes.Create([string.Empty, string.Empty], [type]));
                }

                return type;
        }
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string Uncapitalize(string text) =>
        text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    internal sealed class StringMappingType : TsType
    {
        public StringMappingType(StringMappingKind kind, TsType target)
        {
            Kind = kind;
            Target = target;
        }

        public StringMappingKind Kind { get; }

        public TsType Target { get; }

        public override string DisplayName => Kind switch
        {
            StringMappingKind.Uppercase => $"Uppercase<{Target.DisplayName}>",
            StringMappingKind.Lowercase => $"Lowercase<{Target.DisplayName}>",
            StringMappingKind.Capitalize => $"Capitalize<{Target.DisplayName}>",
            _ => $"Uncapitalize<{Target.DisplayName}>",
        };
    }

    private static TypeParameterType ApplyResolvedConstraint(
        TypeParameterType placeholder,
        TsType? constraint,
        TsType? defaultType)
    {
        if (constraint is not null &&
            TypeOperations.IsMappedIntersectionConstraint(constraint))
        {
            return placeholder.WithConstraintMetadata(
                new MappedIntersectionContextType(constraint),
                constraint,
                defaultType);
        }

        return placeholder.WithDefaultMetadata(constraint, defaultType);
    }

    private (
        TypeResolver Resolver,
        TypeParameterSyntax Parameter) GetTypeParameterConstraintSource(
        IReadOnlyList<TypeParameterSyntax> parameters,
        int index)
    {
        if (parameters is InterfaceSymbol.EffectiveTypeParameterList effective)
        {
            var source = effective.GetConstraintSource(index);
            return (source.Resolver, source.Parameter);
        }

        return (this, parameters[index]);
    }

    private (
        TypeResolver Resolver,
        TypeParameterSyntax Parameter) GetTypeParameterDefaultSource(
        IReadOnlyList<TypeParameterSyntax> parameters,
        int index)
    {
        if (parameters is InterfaceSymbol.EffectiveTypeParameterList effective)
        {
            var source = effective.GetDefaultSource(index);
            return (source.Resolver, source.Parameter);
        }

        return (this, parameters[index]);
    }

    private TsType ResolveTypeParameterConstraint(
        TypeResolver resolver,
        TypeSyntax constraint,
        IReadOnlyDictionary<string, TsType> environment)
    {
        if (ReferenceEquals(resolver, this))
        {
            return ResolveType(constraint, environment);
        }

        return _diagnosticSuppressionDepth > 0
            ? resolver.ResolveTypeForGrammarCheck(constraint, environment)
            : resolver.ResolveType(constraint, environment);
    }

    public IReadOnlyDictionary<string, TsType> CreateTypeArgumentMap(
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyDictionary<string, TsType>? outerEnvironment = null)
    {
        if (parameters.Count == 0 && (outerEnvironment is null || outerEnvironment.Count == 0))
        {
            return new SignatureTypeParameterEnvironment(EmptyEnvironment, parameters);
        }

        var builder = ImmutableDictionary.CreateBuilder<string, TsType>();
        if (outerEnvironment is not null)
        {
            foreach (var pair in outerEnvironment)
            {
                builder[pair.Key] = pair.Value;
            }
        }

        foreach (var parameter in parameters)
        {
            var placeholder = new TypeParameterType(parameter.Name.Value, identity: parameter);
            builder[parameter.Name.Value] = placeholder;
        }

        Dictionary<TypeParameterSyntax, TypeParameterDefaultEntry>? localDefaultEntries = null;
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            var placeholder = (TypeParameterType)builder[parameter.Name.Value];
            TsType? constraint = null;
            if (parameter.Constraint is not null)
            {
                var constraintSource = GetTypeParameterConstraintSource(parameters, i);
                using var constraintBoundary = new DeferredTypeParameterConstraintBoundary(parameter);
                constraint = ResolveTypeParameterConstraint(
                    constraintSource.Resolver,
                    parameter.Constraint,
                    builder);
            }

            TsType? defaultType = null;
            if (!PreferLibraryTypes && parameter.Default is not null)
            {
                var defaultSource = GetTypeParameterDefaultSource(parameters, i);
                if (outerEnvironment is null || outerEnvironment.Count == 0)
                {
                    defaultType = defaultSource.Resolver.ResolveDeclarationTypeParameterDefault(
                        defaultSource.Parameter,
                        parameters,
                        builder);
                }
                else
                {
                    // Method and nested declaration type parameters can capture caller-bound outer
                    // type parameters, so keep their defaults scoped to this environment.
                    localDefaultEntries ??= new Dictionary<TypeParameterSyntax, TypeParameterDefaultEntry>(
                        SyntaxIdentityComparer<TypeParameterSyntax>.Instance);
                    defaultType = defaultSource.Resolver.ResolveLocalTypeParameterDefault(
                        defaultSource.Parameter,
                        builder,
                        localDefaultEntries);
                }
            }

            builder[parameter.Name.Value] = constraint is null && defaultType is null
                ? placeholder
                : ApplyResolvedConstraint(placeholder, constraint, defaultType);
        }

        _ = NormalizeCircularTypeParameterConstraints(parameters, builder);

        return new SignatureTypeParameterEnvironment(builder.ToImmutable(), parameters);
    }

    public static IReadOnlyList<TypeParameterType> GetTypeParameters(
        IReadOnlyDictionary<string, TsType> environment,
        IReadOnlyList<TypeParameterSyntax> parameters) =>
        parameters.Select(parameter => environment.TryGetValue(parameter.Name.Value, out var type) && type is TypeParameterType typeParameter
            ? typeParameter.WithInferenceDefault()
            : new TypeParameterType(parameter.Name.Value, identity: parameter)).ToArray();

    internal ResolvedObjectMembers ResolveInterfaceMembers(
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType>? suppliedArguments = null,
        string? displayName = null,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null)
    {
        using var programContextScope = SemanticProgramContext.Enter(_programContext);
        var isGeneric = declaration.TypeParameters.Count > 0;
        string? argumentsKey = null;
        HashSet<string>? activeArguments = null;
        Dictionary<string, ActiveInterfaceResolution>? activeByKey = null;
        var resolutionKey = string.Empty;
        if (isGeneric)
        {
            argumentsKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, suppliedArguments);
            resolutionKey = argumentsKey;
            if (_resolvingInterfaces.TryGetValue(declaration, out activeArguments) && !activeArguments.Add(argumentsKey))
            {
                return ResolvedObjectMembers.Provisional;
            }

            if (activeArguments is null)
            {
                activeArguments = new HashSet<string>(StringComparer.Ordinal) { argumentsKey };
                _resolvingInterfaces[declaration] = activeArguments;
            }
        }
        else if (!_resolvingNonGenericInterfaces.Add(declaration))
        {
            return ResolvedObjectMembers.Provisional;
        }

        var pushedNamespaceScopes = PushDeclarationNamespace(declaration);
        try
        {
            var environment = CreateEnvironment(declaration.TypeParameters, suppliedArguments);
            var interfaceThisBinding = sharedThisBinding;
            var memberEnvironment = CreateInterfaceMemberEnvironment(
                declaration,
                environment,
                displayName,
                owner,
                ref interfaceThisBinding,
                out var interfaceThisMembers);
            if (!_activeInterfaceResolutions.TryGetValue(declaration, out activeByKey))
            {
                activeByKey = new Dictionary<string, ActiveInterfaceResolution>(StringComparer.Ordinal);
                _activeInterfaceResolutions[declaration] = activeByKey;
            }

            var activeResolution = new ActiveInterfaceResolution(memberEnvironment);
            activeByKey[resolutionKey] = activeResolution;
            List<TsProperty>? properties = null;
            List<IndexSignatureType>? indexSignatures = null;
            List<IndexSignatureType>? inheritedIndexSignatures = null;
            List<FunctionType>? callSignatures = null;
            List<ConstructorType>? constructSignatures = null;
            List<TsType>? resolvedBaseTypes = null;
            Dictionary<TsPropertyKey, (ObjectType Owner, TsProperty Property)>? inheritedOrigins = null;
            List<(ObjectType FirstOwner, TsProperty FirstProperty, ObjectType SecondOwner, TsProperty SecondProperty)>? inheritedPairs = null;
            var hasProvisionalHeritage = false;
            var recordInheritedOrigins = declaration.Extends.Count > 1;
            TsType? derivedThisType = null;
            var containsPolymorphicThis = Checker.ContainsThisTypeSyntax(declaration);

            TsType GetDerivedThisType()
            {
                if (derivedThisType is not null)
                {
                    return derivedThisType;
                }

                if (memberEnvironment.TryGetValue("this", out var existingThisType))
                {
                    return derivedThisType = existingThisType;
                }

                // Provenance: pinned typescript-go internal/checker/checker.go
                // isThislessInterface gives a derived interface a this type when a base
                // interface has one. Bind that derived parameter lazily for inherited members
                // even when this declaration does not spell `this` itself.
                var thisMembers = new InterfaceThisMembers();
                var interfaceThisConstraint = CreateInterfaceThisConstraint(
                    owner,
                    declaration,
                    displayName,
                    environment,
                    thisMembers);
                var binding = new InterfaceThisBinding(
                    thisMembers,
                    CreatePolymorphicThisType(interfaceThisConstraint));
                var derivedEnvironmentBuilder = ImmutableDictionary.CreateBuilder<string, TsType>();
                foreach (var pair in memberEnvironment)
                {
                    derivedEnvironmentBuilder[pair.Key] = pair.Value;
                }
                derivedEnvironmentBuilder["this"] = binding.ThisType;
                memberEnvironment = derivedEnvironmentBuilder.ToImmutable();
                activeResolution.MemberEnvironment = memberEnvironment;
                InitializeInterfaceThisBinding(
                    binding,
                    declaration,
                    memberEnvironment,
                    owner);
                owner?.RegisterActiveThisBinding(environment, binding);
                interfaceThisBinding = binding;
                interfaceThisMembers = thisMembers;
                return derivedThisType = binding.ThisType;
            }

            void AddObjectHeritage(ObjectType baseType)
            {
                var baseProperties = baseType.Properties;
                if (ReferenceEquals(baseProperties, ProvisionalTypeList<TsProperty>.Instance))
                {
                    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
                    // internal/checker/checker.go resolveObjectTypeMembers keeps structured types
                    // unresolved while inherited members are merged. Preserve that in-progress
                    // state so a reentrant lookup never caches a partial interface member table.
                    hasProvisionalHeritage = true;
                    return;
                }
                var baseCanContainPolymorphicThis = baseType.GenericSymbol switch
                {
                    InterfaceSymbol baseInterface => baseInterface.ContainsThisTypeSyntax ||
                        baseType.ContainsPolymorphicThisForMembers() == true,
                    ClassSymbol baseClass => baseClass.ContainsThisTypeSyntax,
                    _ => false,
                };
                if (baseProperties.Count > 0 && properties is null)
                {
                    properties = new List<TsProperty>(baseProperties.Count + declaration.Members.Count);
                }

                for (var propertyIndex = 0; propertyIndex < baseProperties.Count; propertyIndex++)
                {
                    var baseProperty = baseProperties[propertyIndex];
                    // Provenance: pinned typescript-go internal/checker/checker.go
                    // resolveObjectTypeMembers calls getTypeWithThisArgument on each base
                    // type with the derived interface's this argument, rebinding inherited
                    // polymorphic `this` before merging the base member table.
                    var inheritedPropertyType = baseProperty.Type;
                    if (baseCanContainPolymorphicThis && TypeRelations.ContainsPolymorphicThis(baseProperty.Type))
                    {
                        inheritedPropertyType = TypeRelations.SubstituteThisKnownAffected(
                            baseProperty.Type,
                            GetDerivedThisType());
                        containsPolymorphicThis = true;
                    }
                    if (recordInheritedOrigins)
                    {
                        inheritedOrigins ??= new Dictionary<TsPropertyKey, (ObjectType Owner, TsProperty Property)>(
                            baseProperties.Count);
                        if (inheritedOrigins.TryGetValue(baseProperty.Key, out var previous))
                        {
                            (inheritedPairs ??= []).Add((previous.Owner, previous.Property, baseType, baseProperty));
                        }
                        else
                        {
                            inheritedOrigins[baseProperty.Key] = (baseType, baseProperty);
                        }
                    }

                    AddOrReplaceProperty(
                        properties!,
                        baseProperty.Name,
                        inheritedPropertyType,
                        baseProperty.IsOptional,
                        baseProperty.IsReadonly,
                        baseProperty.CheckFlags,
                        baseProperty.DeclarationName,
                        baseProperty.NameSpan,
                        baseProperty.TypeSpan,
                        declaration: baseProperty.Declaration,
                        firstDeclaration: baseProperty.FirstDeclaration ?? baseProperty.Declaration,
                        key: baseProperty.Key,
                        isSymbolKey: baseProperty.IsSymbolKey,
                        symbolKeyType: baseProperty.SymbolKeyType);
                }

                if (baseType.IndexSignatures.Count > 0)
                {
                    inheritedIndexSignatures ??= [];
                    foreach (var signature in baseType.IndexSignatures)
                    {
                        var valueType = signature.ValueType;
                        if (baseCanContainPolymorphicThis && TypeRelations.ContainsPolymorphicThis(valueType))
                        {
                            valueType = TypeRelations.SubstituteThisKnownAffected(valueType, GetDerivedThisType());
                            containsPolymorphicThis = true;
                        }

                        inheritedIndexSignatures.Add(signature with { ValueType = valueType });
                    }
                }

                if (baseType.CallSignatures.Count > 0)
                {
                    callSignatures ??= new List<FunctionType>(baseType.CallSignatures.Count);
                    foreach (var signature in baseType.CallSignatures)
                    {
                        var inherited = signature;
                        if (baseCanContainPolymorphicThis && TypeRelations.ContainsPolymorphicThis(signature))
                        {
                            inherited = (FunctionType)TypeRelations.SubstituteThisKnownAffected(
                                signature,
                                GetDerivedThisType());
                            containsPolymorphicThis = true;
                        }

                        callSignatures.Add(inherited);
                    }
                }

                if (baseType.ConstructSignatures.Count > 0)
                {
                    constructSignatures ??= new List<ConstructorType>(baseType.ConstructSignatures.Count);
                    foreach (var signature in baseType.ConstructSignatures)
                    {
                        var inherited = signature;
                        if (baseCanContainPolymorphicThis && TypeRelations.ContainsPolymorphicThis(signature))
                        {
                            inherited = (ConstructorType)TypeRelations.SubstituteThisKnownAffected(
                                signature,
                                GetDerivedThisType());
                            containsPolymorphicThis = true;
                        }

                        constructSignatures.Add(inherited);
                    }
                }
            }

            for (var extendIndex = 0; extendIndex < declaration.Extends.Count; extendIndex++)
            {
                var extended = declaration.Extends[extendIndex];
                if (extended is ParenthesizedTypeSyntax or ImportTypeSyntax or IndexedAccessTypeSyntax)
                {
                    // Provenance: pinned typescript-go internal/checker/checker.go
                    // checkInterfaceDeclaration: interface heritage must be an
                    // identifier/qualified-name with optional type arguments; parenthesized
                    // and import-type and indexed-access heritage elements report TS2499 at the
                    // expression start.
                    _diagnostics.ReportError(_source, extended.Span, 2499, DiagnosticMessages.Format(2499));
                    continue;
                }

                TsType heritageType;
                _interfaceHeritageResolutionDepth++;
                try
                {
                    heritageType = ResolveType(extended, environment);
                }
                finally
                {
                    _interfaceHeritageResolutionDepth--;
                }

                var resolvedBase = MaterializeHeritageBase(heritageType);
                if (resolvedBase is TypeAliasReference { Alias.IsCircular: true })
                {
                    continue;
                }
                if (resolvedBase is DeferredType deferredBase)
                {
                    if (IsProvisionalIndexedAccessHeritage(deferredBase))
                    {
                        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
                        // internal/checker/checker.go resolveObjectTypeMembers completes recursive
                        // structured types after in-flight heritage resolution unwinds. Preserve
                        // the in-progress state only for an indexed access over such an object and
                        // do not freeze a partial table; other deferred heritage remains an error.
                        hasProvisionalHeritage = true;
                        continue;
                    }

                    resolvedBase = MaterializeHeritageBase(deferredBase);
                    if (resolvedBase is TypeAliasReference { Alias.IsCircular: true })
                    {
                        continue;
                    }
                    if (resolvedBase is DeferredType)
                    {
                        _diagnostics.ReportError(_source, extended.Span, 2312, DiagnosticMessages.Format(2312));
                        continue;
                    }
                }
                if (IsValidHeritageBaseForRelation(resolvedBase))
                {
                    (resolvedBaseTypes ??= []).Add(resolvedBase);
                }

                if (resolvedBase is ObjectType baseType)
                {
                    AddObjectHeritage(baseType);
                }
                else if (resolvedBase is FunctionType callableBase)
                {
                    (callSignatures ??= new List<FunctionType>()).Add(callableBase);
                }
                else if (resolvedBase is ConstructorType constructableBase)
                {
                    (constructSignatures ??= new List<ConstructorType>()).Add(constructableBase);
                }
                else if (resolvedBase is IntersectionType baseIntersection)
                {
                    foreach (var rawBasePart in baseIntersection.Types)
                    {
                        var basePart = MaterializeHeritageBase(TypeRelations.Materialize(rawBasePart));
                        if (basePart is ObjectType partObject)
                        {
                            AddObjectHeritage(partObject);
                        }
                        else if (basePart is FunctionType partCallable)
                        {
                            (callSignatures ??= new List<FunctionType>()).Add(partCallable);
                        }
                        else if (basePart is ConstructorType partConstructable)
                        {
                            (constructSignatures ??= new List<ConstructorType>()).Add(partConstructable);
                        }
                        else if (basePart is ArrayType partArray)
                        {
                            properties ??= new List<TsProperty>(declaration.Members.Count + 1);
                            AddArrayHeritageMembers(partArray, properties);
                        }
                    }
                }
                else if (resolvedBase is ArrayType arrayBase)
                {
                    properties ??= new List<TsProperty>(declaration.Members.Count + 1);
                    AddArrayHeritageMembers(arrayBase, properties);
                }
                else if (IsAnyHeritageBase(resolvedBase) && IsEntityNameAnyHeritageReference(extended))
                {
                    // A type reference that resolves to any (directly, through a union or
                    // intersection that collapses to any, or through a generic/conditional alias
                    // such as ReturnType) is a valid interface base. Direct primitive keywords
                    // still report TS2840, and non-entity-name syntax still reports an error.
                }
                else if (resolvedBase is PrimitiveType or LiteralType or EnumType or OpaqueType)
                {
                    var heritageText = extended.Source.ToString(extended.Span).Trim();
                    var code = resolvedBase is PrimitiveType &&
                        heritageText is "any" or "string" or "number" or "boolean" or "never" or "unknown"
                            ? 2840
                            : 2312;
                    var message = code == 2840
                        ? DiagnosticMessages.Format(2840, resolvedBase.DisplayName)
                        : DiagnosticMessages.Format(2312);
                    _diagnostics.ReportError(_source, extended.Span, code, message);
                }
                else if (resolvedBase is TypeParameterType or UnionType)
                {
                    _diagnostics.ReportError(_source, extended.Span, 2312, DiagnosticMessages.Format(2312));
                }

                // Provenance: pinned typescript-go internal/checker/checker.go
                // resolveObjectTypeMembers merges inherited members into the object member table;
                // expose the already-resolved inherited entries to provisional property queries
                // while this interface's own members are still resolving.
                activeResolution.ProvisionalProperties = properties;
            }

            static bool IsAnyHeritageBase(TsType type) =>
                type is PrimitiveType { IsAny: true } ||
                type is UnionType union &&
                union.Types.Any(static member => TypeRelations.Materialize(member) is PrimitiveType { IsAny: true });

            bool IsEntityNameAnyHeritageReference(TypeSyntax type)
            {
                if (type is not TypeReferenceSyntax reference)
                {
                    return false;
                }

                // In a global script, a top-level type alias whose name collides with a bundled
                // library type is a TS2300 duplicate identifier; the library symbol wins for
                // references, so do not exempt such a reference as an `any` alias (for example
                // `type Pick<T> = any; interface Bad extends Pick<true>`).
                if (reference.TypeName is IdentifierNameSyntax identifier &&
                    SourceFile is { IsExternalModule: false } &&
                    !_source.FilePath.StartsWith("<bundled>/", StringComparison.Ordinal) &&
                    !SourceModule.IsDeclarationPath(_source.FilePath) &&
                    _types.TryGetValue(identifier.Value, out var localType) &&
                    localType is TypeAliasSymbol &&
                    _libraries is not null &&
                    _libraries.TryGetType(identifier.Value, out _))
                {
                    return false;
                }

                return true;
            }

            var own = ResolveMembers(declaration.Members, memberEnvironment);
            if (inheritedPairs is { Count: > 0 })
            {
                var declaredKeys = new HashSet<TsPropertyKey>(own.Properties.Count);
                for (var i = 0; i < own.Properties.Count; i++)
                {
                    declaredKeys.Add(own.Properties[i].Key);
                }

                for (var pairIndex = 0; pairIndex < inheritedPairs.Count; pairIndex++)
                {
                    var pair = inheritedPairs[pairIndex];
                    // The pinned checker seeds its inheritance table with members declared on the
                    // current interface and skips base-vs-base identity checks for those names.
                    // Keep this TS2320 check scoped to pairs with distinct inherited origins.
                    if (declaredKeys.Contains(pair.SecondProperty.Key) ||
                        PropertiesIdentical(pair.FirstProperty, pair.SecondProperty))
                    {
                        continue;
                    }

                    var message = DiagnosticMessages.Format(2320, declaration.Name.Value, pair.FirstOwner.DisplayName, pair.SecondOwner.DisplayName) +
                        $"\n  Named property '{pair.SecondProperty.Name}' of types '{pair.FirstOwner.DisplayName}' and '{pair.SecondOwner.DisplayName}' are not identical.";
                    _diagnostics.ReportError(_source, declaration.Name.Span, 2320, message);
                }
            }

            if (declaration.Name.Value.Length > 0)
            {
                var recursivePrefix = declaration.Name.Value + "<";
                TsType WrapRecursivePropertyType(TsType rawType)
                {
                    var wrappedType = rawType;
                    if (wrappedType is not DeferredType &&
                        declaration.TypeParameters.Count > 0 &&
                        wrappedType is ObjectType referencedType &&
                        referencedType.Name is { } referencedName &&
                        referencedName.StartsWith(recursivePrefix, StringComparison.Ordinal))
                    {
                        wrappedType = new NamedObjectReference(referencedType);
                    }
                    else if (wrappedType is not DeferredType &&
                        TypeSubstitutionHelpers.ReferencesNamedType(wrappedType, declaration.Name.Value))
                    {
                        wrappedType = new DeferredTypeReference(wrappedType);
                    }

                    return wrappedType;
                }

                List<TsProperty>? wrappedProperties = null;
                for (var i = 0; i < own.Properties.Count; i++)
                {
                    var property = own.Properties[i];
                    var propertyType = WrapRecursivePropertyType(property.Type);
                    var propertyWriteType = property.WriteType is null
                        ? null
                        : WrapRecursivePropertyType(property.WriteType);
                    if (!ReferenceEquals(propertyType, property.Type) ||
                        !ReferenceEquals(propertyWriteType, property.WriteType))
                    {
                        wrappedProperties ??= new List<TsProperty>(own.Properties);
                        wrappedProperties[i] = property with
                        {
                            Type = propertyType,
                            WriteType = propertyWriteType,
                        };
                    }
                }

                if (wrappedProperties is not null)
                {
                    own = own with { Properties = wrappedProperties };
                }

                // Inherited members must not keep an unwrapped self-reference to the derived
                // declaration. Check them before adding own members so each own property is
                // tested once instead of being walked again after insertion.
                if (properties is not null)
                {
                    for (var i = 0; i < properties.Count; i++)
                    {
                        var property = properties[i];
                        if (property.Type is not DeferredType &&
                            TypeSubstitutionHelpers.ReferencesNamedType(property.Type, declaration.Name.Value))
                        {
                            properties[i] = property with
                            {
                                Type = new DeferredTypeReference(property.Type),
                                WriteType = property.WriteType is not null &&
                                    TypeSubstitutionHelpers.ReferencesNamedType(property.WriteType, declaration.Name.Value)
                                        ? new DeferredTypeReference(property.WriteType)
                                        : property.WriteType,
                            };
                        }
                    }
                }
            }

            if (properties is not null)
            {
                for (var propertyIndex = 0; propertyIndex < own.Properties.Count; propertyIndex++)
                {
                    var property = own.Properties[propertyIndex];
                    AddOrReplaceProperty(
                        properties,
                        property.Name,
                        property.Type,
                        property.IsOptional,
                        property.IsReadonly,
                        property.CheckFlags,
                        property.DeclarationName,
                        property.NameSpan,
                        property.TypeSpan,
                        declaration: property.Declaration,
                        firstDeclaration: property.FirstDeclaration ?? property.Declaration,
                        key: property.Key,
                        isSymbolKey: property.IsSymbolKey,
                        symbolKeyType: property.SymbolKeyType);
                }
            }

            // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
            // internal/checker/checker.go resolveObjectTypeMembers concatenates declared index
            // infos before inherited ones and only appends an inherited key if no declared key
            // already exists. Preserve that precedence so for example NodeListOf<TNode>'s own
            // numeric index signature overrides NodeList's Node-valued signature.
            if (own.IndexSignatures.Count > 0)
            {
                (indexSignatures ??= new List<IndexSignatureType>(own.IndexSignatures.Count)).AddRange(own.IndexSignatures);
            }

            if (inheritedIndexSignatures is not null)
            {
                for (var inheritedIndex = 0; inheritedIndex < inheritedIndexSignatures.Count; inheritedIndex++)
                {
                    var inherited = inheritedIndexSignatures[inheritedIndex];
                    var hasIdenticalKey = false;
                    if (indexSignatures is not null)
                    {
                        for (var existingIndex = 0; existingIndex < indexSignatures.Count; existingIndex++)
                        {
                            if (TypeRelations.AreIdentical(indexSignatures[existingIndex].KeyType, inherited.KeyType))
                            {
                                hasIdenticalKey = true;
                                break;
                            }
                        }
                    }

                    if (!hasIdenticalKey)
                    {
                        (indexSignatures ??= new List<IndexSignatureType>()).Add(inherited);
                    }
                }
            }

            if (own.CallSignatures.Count > 0)
            {
                (callSignatures ??= new List<FunctionType>(own.CallSignatures.Count)).AddRange(own.CallSignatures);
            }

            if (own.ConstructSignatures.Count > 0)
            {
                (constructSignatures ??= new List<ConstructorType>(own.ConstructSignatures.Count)).AddRange(own.ConstructSignatures);
            }

            if (hasProvisionalHeritage)
            {
                return ResolvedObjectMembers.Provisional;
            }

            IReadOnlyList<TsProperty> resolvedProperties = properties is null ? own.Properties : properties;
            if (interfaceThisMembers is not null && owner is null)
            {
                interfaceThisMembers.Properties = resolvedProperties;
            }
            IReadOnlyList<IndexSignatureType> resolvedIndexSignatures = indexSignatures is null
                ? Array.Empty<IndexSignatureType>()
                : indexSignatures;
            IReadOnlyList<FunctionType> resolvedCallSignatures = callSignatures is null
                ? Array.Empty<FunctionType>()
                : callSignatures;
            IReadOnlyList<ConstructorType> resolvedConstructSignatures = constructSignatures is null
                ? Array.Empty<ConstructorType>()
                : constructSignatures;

            return new ResolvedObjectMembers(
                resolvedProperties,
                resolvedIndexSignatures,
                resolvedCallSignatures,
                resolvedConstructSignatures,
                OwnPropertyKeys: own.Properties
                    .Select(static property => property.Key)
                    .ToHashSet(),
                OwnIndexSignatures: own.IndexSignatures,
                HasDeclaredMembers: declaration.Members.Count > 0,
                ResolvedBaseTypes: resolvedBaseTypes,
                ThisBinding: interfaceThisBinding,
                ContainsPolymorphicThis: containsPolymorphicThis);
        }
        finally
        {
            if (activeByKey is not null)
            {
                activeByKey.Remove(resolutionKey);
                if (activeByKey.Count == 0)
                {
                    _activeInterfaceResolutions.Remove(declaration);
                }
            }

            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }

            if (isGeneric)
            {
                activeArguments!.Remove(argumentsKey!);
                if (activeArguments.Count == 0)
                {
                    _resolvingInterfaces.Remove(declaration);
                }
            }
            else
            {
                _resolvingNonGenericInterfaces.Remove(declaration);
            }
        }
    }

    internal TsProperty? TryGetProvisionalInterfaceProperty(
        InterfaceDeclarationSyntax declaration,
        string name,
        IReadOnlyDictionary<string, TsType>? environment,
        bool includeInherited,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null)
    {
        var matchingMembers = FindDeclaredMembers(declaration, name);

        if (matchingMembers is null)
        {
            return includeInherited
                ? TryGetProvisionalInheritedInterfaceProperty(declaration, name, environment)
                : null;
        }

        var effectiveEnvironment = environment ?? EmptyEnvironment;
        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, effectiveEnvironment);
        var activeResolution = TryGetActiveInterfaceResolution(declaration, resolutionKey);
        var binding = sharedThisBinding;
        var memberEnvironment = activeResolution?.MemberEnvironment ??
            CreateInterfaceMemberEnvironment(
                declaration,
                effectiveEnvironment,
                displayName: null,
                owner,
                ref binding,
                out _);
        var resolved = ResolveMembers(matchingMembers, memberEnvironment);
        for (var i = 0; i < resolved.Properties.Count; i++)
        {
            if (resolved.Properties[i].MatchesName(name))
            {
                return resolved.Properties[i];
            }
        }

        return includeInherited
            ? TryGetProvisionalInheritedInterfaceProperty(declaration, name, environment)
            : null;
    }

    internal TsProperty? TryGetProvisionalInterfacePropertyByKey(
        InterfaceDeclarationSyntax declaration,
        TsPropertyKey key,
        IReadOnlyDictionary<string, TsType>? environment,
        bool includeInherited,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null)
    {
        var effectiveEnvironment = environment ?? EmptyEnvironment;
        var matchingMembers = FindDeclaredMembersByKey(declaration, key, effectiveEnvironment);
        if (matchingMembers is null)
        {
            return includeInherited
                ? TryGetProvisionalInheritedInterfacePropertyByKey(declaration, key, environment)
                : null;
        }

        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, effectiveEnvironment);
        var activeResolution = TryGetActiveInterfaceResolution(declaration, resolutionKey);
        var binding = sharedThisBinding;
        var memberEnvironment = activeResolution?.MemberEnvironment ??
            CreateInterfaceMemberEnvironment(
                declaration,
                effectiveEnvironment,
                displayName: null,
                owner,
                ref binding,
                out _);
        var resolved = ResolveMembers(matchingMembers, memberEnvironment);
        for (var i = 0; i < resolved.Properties.Count; i++)
        {
            if (resolved.Properties[i].Key == key)
            {
                return resolved.Properties[i];
            }
        }

        return includeInherited
            ? TryGetProvisionalInheritedInterfacePropertyByKey(declaration, key, environment)
            : null;
    }

    private static TsType?[] GetProvisionalResolutionArguments(
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyDictionary<string, TsType>? environment)
    {
        if (parameters.Count == 0)
        {
            return Array.Empty<TsType?>();
        }

        var arguments = new TsType?[parameters.Count];
        for (var i = 0; i < parameters.Count; i++)
        {
            if (environment is not null &&
                environment.TryGetValue(parameters[i].Name.Value, out var supplied))
            {
                arguments[i] = supplied;
            }
            else if (environment is not null && i < environment.Count)
            {
                arguments[i] = environment.ElementAt(i).Value;
            }
        }

        return arguments;
    }

    private bool TryEnterProvisionalInterfaceResolution(
        ProvisionalInterfaceResolutionKind kind,
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType>? environment,
        out ProvisionalInterfaceResolutionFrame frame)
    {
        var arguments = GetProvisionalResolutionArguments(declaration.TypeParameters, environment);
        var frames = t_provisionalInterfaceResolutionFrames ??= [];
        for (var frameIndex = frames.Count - 1; frameIndex >= 0; frameIndex--)
        {
            var existing = frames[frameIndex];
            if (existing.Kind != kind ||
                !ReferenceEquals(existing.Resolver, this) ||
                !ReferenceEquals(existing.Declaration, declaration))
            {
                continue;
            }

            if (existing.Arguments.Length != arguments.Length)
            {
                continue;
            }

            var sameArguments = true;
            for (var i = 0; i < arguments.Length; i++)
            {
                if (!ReferenceEquals(existing.Arguments[i], arguments[i]))
                {
                    sameArguments = false;
                    break;
                }
            }

            if (sameArguments)
            {
                frame = null!;
                return false;
            }

        }

        frame = new ProvisionalInterfaceResolutionFrame(kind, this, declaration, arguments);
        frames.Add(frame);
        return true;
    }

    private static void ExitProvisionalInterfaceResolution(ProvisionalInterfaceResolutionFrame frame)
    {
        var frames = t_provisionalInterfaceResolutionFrames;
        if (frames is null)
        {
            return;
        }

        for (var i = frames.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(frames[i], frame))
            {
                frames.RemoveAt(i);
                break;
            }
        }

        if (frames.Count == 0)
        {
            t_provisionalInterfaceResolutionFrames = null;
        }
    }

    internal (IReadOnlyList<TsProperty> Declared, IReadOnlyList<TsProperty> Inherited)? TryGetProvisionalInterfaceRelationProperties(
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType>? environment,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null)
    {
        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go resolveObjectTypeMembers installs the declared member
        // symbol table before resolving member types. A re-entrant relation therefore sees
        // declared property names and optionality even while an interface member type is active.
        // Synthesize relation-only shells for that window; callers resolve the actual property
        // through GetProperty before comparing the type of a present member.
        var effectiveEnvironment = environment ?? EmptyEnvironment;
        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, effectiveEnvironment);
        var activeResolution = TryGetActiveInterfaceResolution(declaration, resolutionKey);
        var binding = sharedThisBinding;
        var memberEnvironment = activeResolution?.MemberEnvironment ??
            CreateInterfaceMemberEnvironment(
                declaration,
                effectiveEnvironment,
                displayName: null,
                owner,
                ref binding,
                out _);
        List<TsProperty>? declaredProperties = null;
        List<TsProperty>? inheritedProperties = activeResolution?.ProvisionalProperties is { } activeInheritedProperties
            ? new List<TsProperty>(activeInheritedProperties)
            : null;

        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go resolveObjectTypeMembers resolves base types for every
        // merged interface declaration. A non-active later declaration therefore still exposes
        // inherited property names while an earlier declaration is waiting on a recursive member.
        if (activeResolution is null && declaration.Extends.Count > 0)
        {
            for (var extendIndex = 0; extendIndex < declaration.Extends.Count; extendIndex++)
            {
                var extended = declaration.Extends[extendIndex];
                if (extended is ParenthesizedTypeSyntax or ImportTypeSyntax)
                {
                    continue;
                }

                using var speculativeSuppression = DiagnosticBag.SuppressOnCurrentThread();
                var resolvedBase = MaterializeHeritageBase(
                    ResolveTypeForGrammarCheck(extended, effectiveEnvironment));
                var inherited = TryGetProvisionalHeritageRelationProperties(resolvedBase);
                if (inherited is null)
                {
                    continue;
                }

                for (var inheritedIndex = 0; inheritedIndex < inherited.Count; inheritedIndex++)
                {
                    inheritedProperties ??= [];
                    AddOrMergeMemberProperty(inheritedProperties, inherited[inheritedIndex]);
                }
            }
        }

        void AddShell(NameSyntax name, bool isOptional, bool isReadonly, bool isMethod, TypeElementSyntax member)
        {
            TsType? propertyKeyType = null;
            if (name is ComputedPropertyNameSyntax)
            {
                using (DiagnosticBag.SuppressOnCurrentThread())
                {
                    propertyKeyType = ValidateComputedPropertyName(name, memberEnvironment);
                }
            }

            var resolvedName = ResolvePropertyName(name);
            var key = ResolvePropertyKey(name, propertyKeyType, resolvedName, out var isSymbolKey, out var symbolKeyType);
            var declaredName = name is LiteralNameSyntax ? name.Value : resolvedName;
            declaredProperties ??= new List<TsProperty>(
                declaration.Members.Count + (activeResolution?.ProvisionalProperties?.Count ?? 0));
            AddOrMergeMemberProperty(declaredProperties, new TsProperty(
                resolvedName,
                PrimitiveType.Any,
                isOptional,
                isReadonly,
                declaredName,
                name.Span,
                Declaration: member,
                IsSymbolKey: isSymbolKey,
                IsMethod: isMethod)
            {
                Key = key,
                SymbolKeyType = symbolKeyType,
            });
        }

        for (var memberIndex = 0; memberIndex < declaration.Members.Count; memberIndex++)
        {
            var member = declaration.Members[memberIndex];
            switch (member)
            {
                case PropertySignatureSyntax property:
                    AddShell(
                        property.Name,
                        property.IsOptional,
                        (property.Modifiers & SyntaxModifiers.Readonly) != 0,
                        isMethod: false,
                        property);
                    break;
                case MethodSignatureSyntax method:
                    AddShell(
                        method.Name,
                        method.IsOptional,
                        (method.Modifiers & SyntaxModifiers.Readonly) != 0,
                        method.AccessorKind == AccessorKind.None,
                        method);
                    break;
            }
        }

        return (
            declaredProperties is null
                ? (IReadOnlyList<TsProperty>)Array.Empty<TsProperty>()
                : declaredProperties,
            inheritedProperties is null
                ? (IReadOnlyList<TsProperty>)Array.Empty<TsProperty>()
                : inheritedProperties);
    }

    internal IReadOnlyList<IndexSignatureType>? TryGetProvisionalInterfaceOwnIndexSignatures(
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType>? environment,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null)
    {
        var effectiveEnvironment = environment ?? EmptyEnvironment;
        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, effectiveEnvironment);
        var activeResolution = TryGetActiveInterfaceResolution(declaration, resolutionKey);
        if (!TryEnterProvisionalInterfaceResolution(
                ProvisionalInterfaceResolutionKind.IndexSignatures,
                declaration,
                effectiveEnvironment,
                out var resolutionFrame))
        {
            return null;
        }

        var pushedNamespaceScopes = activeResolution is null ? PushDeclarationNamespace(declaration) : 0;
        try
        {
            var binding = sharedThisBinding;
            var memberEnvironment = activeResolution?.MemberEnvironment ??
                CreateInterfaceMemberEnvironment(
                    declaration,
                    effectiveEnvironment,
                    displayName: null,
                    owner,
                    ref binding,
                    out _);
            List<IndexSignatureType>? indexSignatures = null;
            for (var memberIndex = 0; memberIndex < declaration.Members.Count; memberIndex++)
            {
                if (declaration.Members[memberIndex] is not IndexSignatureSyntax indexSignature)
                {
                    continue;
                }

                var indexKeyType = ResolveType(indexSignature.KeyType, memberEnvironment);
                var indexValueType = ResolveType(indexSignature.ValueType, memberEnvironment);
                new IndexSignatureType(
                    indexKeyType,
                    indexValueType,
                    (indexSignature.Modifiers & SyntaxModifiers.Readonly) != 0,
                    indexSignature.ParameterName.Value)
                    .AddExpandedIndexSignatures(indexSignatures ??= []);
            }

            return indexSignatures is null
                ? Array.Empty<IndexSignatureType>()
                : indexSignatures;
        }
        finally
        {
            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }

            ExitProvisionalInterfaceResolution(resolutionFrame);
        }
    }

    internal IReadOnlyList<FunctionType>? TryGetProvisionalInterfaceCallSignatures(
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType>? environment,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null,
        bool includeOwn = true,
        bool includeInherited = true)
    {
        if (!includeOwn && !includeInherited)
        {
            return Array.Empty<FunctionType>();
        }

        var effectiveEnvironment = environment ?? EmptyEnvironment;
        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, effectiveEnvironment);
        var activeResolution = TryGetActiveInterfaceResolution(declaration, resolutionKey);
        if (!TryEnterProvisionalInterfaceResolution(
                ProvisionalInterfaceResolutionKind.CallSignatures,
                declaration,
                effectiveEnvironment,
                out var resolutionFrame))
        {
            return null;
        }

        var pushedNamespaceScopes = activeResolution is null ? PushDeclarationNamespace(declaration) : 0;
        try
        {
            var binding = sharedThisBinding;
            var memberEnvironment = activeResolution?.MemberEnvironment ??
                CreateInterfaceMemberEnvironment(
                    declaration,
                    effectiveEnvironment,
                    displayName: null,
                    owner,
                    ref binding,
                    out _);
            List<FunctionType>? signatures = null;
            if (includeOwn)
            {
                List<TypeElementSyntax>? callMembers = null;
                for (var memberIndex = 0; memberIndex < declaration.Members.Count; memberIndex++)
                {
                    if (declaration.Members[memberIndex] is CallSignatureSyntax callSignature)
                    {
                        (callMembers ??= []).Add(callSignature);
                    }
                }

                if (callMembers is not null)
                {
                    var own = ResolveMembers(callMembers, memberEnvironment);
                    if (own.CallSignatures.Count > 0)
                    {
                        (signatures ??= []).AddRange(own.CallSignatures);
                    }
                }
            }

            if (includeInherited && declaration.Extends.Count > 0)
            {
                TsType? derivedThisType = memberEnvironment.TryGetValue("this", out var existingThisType)
                    ? existingThisType
                    : null;
                TsType GetDerivedThisType()
                {
                    if (derivedThisType is not null)
                    {
                        return derivedThisType;
                    }

                    var thisMembers = new InterfaceThisMembers();
                    var constraint = CreateInterfaceThisConstraint(
                        owner,
                        declaration,
                        displayName: null,
                        effectiveEnvironment,
                        thisMembers);
                    var derivedBinding = new InterfaceThisBinding(
                        thisMembers,
                        CreatePolymorphicThisType(constraint));
                    var environmentBuilder = ImmutableDictionary.CreateBuilder<string, TsType>();
                    foreach (var pair in memberEnvironment)
                    {
                        environmentBuilder[pair.Key] = pair.Value;
                    }

                    environmentBuilder["this"] = derivedBinding.ThisType;
                    memberEnvironment = environmentBuilder.ToImmutable();
                    if (activeResolution is not null)
                    {
                        activeResolution.MemberEnvironment = memberEnvironment;
                    }

                    InitializeInterfaceThisBinding(derivedBinding, declaration, memberEnvironment, owner);
                    owner?.RegisterActiveThisBinding(effectiveEnvironment, derivedBinding);
                    binding = derivedBinding;
                    return derivedThisType = derivedBinding.ThisType;
                }

                for (var extendIndex = 0; extendIndex < declaration.Extends.Count; extendIndex++)
                {
                    var extended = declaration.Extends[extendIndex];
                    if (extended is ParenthesizedTypeSyntax or ImportTypeSyntax or IndexedAccessTypeSyntax)
                    {
                        continue;
                    }

                    using var speculativeSuppression = DiagnosticBag.SuppressOnCurrentThread();
                    var resolvedBase = MaterializeHeritageBase(
                        ResolveTypeForGrammarCheck(extended, effectiveEnvironment));
                    var inherited = TryGetProvisionalHeritageCallSignatures(resolvedBase);
                    if (inherited is null)
                    {
                        return null;
                    }

                    for (var signatureIndex = 0; signatureIndex < inherited.Count; signatureIndex++)
                    {
                        var signature = inherited[signatureIndex];
                        if (TypeRelations.ContainsPolymorphicThis(signature))
                        {
                            signature = (FunctionType)TypeRelations.SubstituteThisKnownAffected(
                                signature,
                                GetDerivedThisType());
                        }

                        (signatures ??= []).Add(signature);
                    }
                }
            }

            return signatures is null
                ? Array.Empty<FunctionType>()
                : signatures;
        }
        finally
        {
            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }

            ExitProvisionalInterfaceResolution(resolutionFrame);
        }
    }

    internal TsType? TryGetProvisionalInterfaceKeyOfType(
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType>? environment,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null)
    {
        var effectiveEnvironment = environment ?? EmptyEnvironment;
        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, effectiveEnvironment);
        var activeResolution = TryGetActiveInterfaceResolution(declaration, resolutionKey);
        if (!TryEnterProvisionalInterfaceResolution(
                ProvisionalInterfaceResolutionKind.KeyOfType,
                declaration,
                effectiveEnvironment,
                out var resolutionFrame))
        {
            return null;
        }

        var pushedNamespaceScopes = activeResolution is null ? PushDeclarationNamespace(declaration) : 0;
        try
        {
            var binding = sharedThisBinding;
            var memberEnvironment = activeResolution?.MemberEnvironment ??
                CreateInterfaceMemberEnvironment(
                    declaration,
                    effectiveEnvironment,
                    displayName: null,
                    owner,
                    ref binding,
                    out _);
            List<TsType>? keys = null;
            var hasStringIndexSignature = false;

            void AddKey(TsType keyType)
            {
                if (keyType is UnionType union)
                {
                    for (var i = 0; i < union.Types.Count; i++)
                    {
                        (keys ??= []).Add(union.Types[i]);
                    }
                }
                else if (!keyType.IsNever)
                {
                    (keys ??= []).Add(keyType);
                }
            }

            if (activeResolution?.ProvisionalProperties is { } provisionalProperties)
            {
                for (var propertyIndex = 0; propertyIndex < provisionalProperties.Count; propertyIndex++)
                {
                    AddKey(TypeOperations.GetPropertyKeyType(provisionalProperties[propertyIndex]));
                }
            }

            for (var memberIndex = 0; memberIndex < declaration.Members.Count; memberIndex++)
            {
                switch (declaration.Members[memberIndex])
                {
                    case PropertySignatureSyntax property:
                        AddDeclaredKey(property.Name, memberEnvironment, AddKey);
                        break;
                    case MethodSignatureSyntax method:
                        AddDeclaredKey(method.Name, memberEnvironment, AddKey);
                        break;
                    case IndexSignatureSyntax indexSignature:
                        TsType resolvedIndexKey;
                        using (DiagnosticBag.SuppressOnCurrentThread())
                        {
                            resolvedIndexKey = TypeRelations.Materialize(
                                ResolveTypeForGrammarCheck(indexSignature.KeyType, memberEnvironment));
                        }

                        AddKey(resolvedIndexKey);
                        hasStringIndexSignature |= resolvedIndexKey is PrimitiveType { DisplayName: "string" };

                        break;
                }
            }

            for (var extendIndex = 0; extendIndex < declaration.Extends.Count; extendIndex++)
            {
                var extended = declaration.Extends[extendIndex];
                if (extended is ParenthesizedTypeSyntax or ImportTypeSyntax or IndexedAccessTypeSyntax)
                {
                    continue;
                }

                using var speculativeSuppression = DiagnosticBag.SuppressOnCurrentThread();
                var resolvedBase = MaterializeHeritageBase(
                    ResolveTypeForGrammarCheck(extended, effectiveEnvironment));
                if (resolvedBase is ObjectType baseType)
                {
                    var baseKeys = baseType.GetProvisionalKeyOfType();
                    if (baseKeys is null)
                    {
                        return null;
                    }

                    AddKey(baseKeys);
                }
                else if (resolvedBase is IntersectionType baseIntersection)
                {
                    for (var partIndex = 0; partIndex < baseIntersection.Types.Count; partIndex++)
                    {
                        var basePart = MaterializeHeritageBase(
                            TypeRelations.Materialize(baseIntersection.Types[partIndex]));
                        if (basePart is not ObjectType partObject)
                        {
                            continue;
                        }

                        var partKeys = partObject.GetProvisionalKeyOfType();
                        if (partKeys is null)
                        {
                            return null;
                        }

                        AddKey(partKeys);
                    }
                }
            }

            // Provenance: pinned typescript-go internal/checker/checker.go getIndexTypeEx.
            // A non-mapped string index signature contributes the implicit number key.
            if (hasStringIndexSignature &&
                (keys is null || !keys.Any(static key => key is PrimitiveType { DisplayName: "number" })))
            {
                (keys ??= []).Add(PrimitiveType.Number);
            }

            return keys is null ? PrimitiveType.Never : new UnionType(keys);
        }
        finally
        {
            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }

            ExitProvisionalInterfaceResolution(resolutionFrame);
        }
    }

    private void AddDeclaredKey(
        NameSyntax name,
        IReadOnlyDictionary<string, TsType> environment,
        Action<TsType> addKey)
    {
        if (name is ComputedPropertyNameSyntax computed)
        {
            TsType? keyType;
            using (DiagnosticBag.SuppressOnCurrentThread())
            {
                keyType = TypeRelations.Materialize(
                    EvaluateComputedPropertyExpression(computed.Expression, environment));
            }

            if (keyType is not null && keyType is not ErrorType && !keyType.IsAny)
            {
                addKey(keyType);
            }

            return;
        }

        addKey(TypeOperations.StringLiteral(ResolvePropertyName(name)));
    }

    internal IReadOnlyList<ConstructorType>? TryGetProvisionalInterfaceConstructSignatures(
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType>? environment,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null,
        bool includeOwn = true,
        bool includeInherited = true)
    {
        if (!includeOwn && !includeInherited)
        {
            return Array.Empty<ConstructorType>();
        }

        var effectiveEnvironment = environment ?? EmptyEnvironment;
        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, effectiveEnvironment);
        var activeResolution = TryGetActiveInterfaceResolution(declaration, resolutionKey);
        if (!TryEnterProvisionalInterfaceResolution(
                ProvisionalInterfaceResolutionKind.ConstructSignatures,
                declaration,
                effectiveEnvironment,
                out var resolutionFrame))
        {
            return null;
        }

        var pushedNamespaceScopes = activeResolution is null ? PushDeclarationNamespace(declaration) : 0;
        try
        {
            var binding = sharedThisBinding;
            var memberEnvironment = activeResolution?.MemberEnvironment ??
                CreateInterfaceMemberEnvironment(
                    declaration,
                    effectiveEnvironment,
                    displayName: null,
                    owner,
                    ref binding,
                    out _);
            List<ConstructorType>? signatures = null;
            if (includeOwn)
            {
                List<TypeElementSyntax>? constructMembers = null;
                for (var memberIndex = 0; memberIndex < declaration.Members.Count; memberIndex++)
                {
                    if (declaration.Members[memberIndex] is ConstructSignatureSyntax constructSignature)
                    {
                        (constructMembers ??= []).Add(constructSignature);
                    }
                }

                if (constructMembers is not null)
                {
                    var own = ResolveMembers(constructMembers, memberEnvironment);
                    if (own.ConstructSignatures.Count > 0)
                    {
                        (signatures ??= []).AddRange(own.ConstructSignatures);
                    }
                }
            }

            if (includeInherited && declaration.Extends.Count > 0)
            {
                TsType? derivedThisType = memberEnvironment.TryGetValue("this", out var existingThisType)
                    ? existingThisType
                    : null;
                TsType GetDerivedThisType()
                {
                    if (derivedThisType is not null)
                    {
                        return derivedThisType;
                    }

                    var thisMembers = new InterfaceThisMembers();
                    var constraint = CreateInterfaceThisConstraint(
                        owner,
                        declaration,
                        displayName: null,
                        effectiveEnvironment,
                        thisMembers);
                    var derivedBinding = new InterfaceThisBinding(
                        thisMembers,
                        CreatePolymorphicThisType(constraint));
                    var environmentBuilder = ImmutableDictionary.CreateBuilder<string, TsType>();
                    foreach (var pair in memberEnvironment)
                    {
                        environmentBuilder[pair.Key] = pair.Value;
                    }

                    environmentBuilder["this"] = derivedBinding.ThisType;
                    memberEnvironment = environmentBuilder.ToImmutable();
                    if (activeResolution is not null)
                    {
                        activeResolution.MemberEnvironment = memberEnvironment;
                    }

                    InitializeInterfaceThisBinding(derivedBinding, declaration, memberEnvironment, owner);
                    owner?.RegisterActiveThisBinding(effectiveEnvironment, derivedBinding);
                    binding = derivedBinding;
                    return derivedThisType = derivedBinding.ThisType;
                }

                for (var extendIndex = 0; extendIndex < declaration.Extends.Count; extendIndex++)
                {
                    var extended = declaration.Extends[extendIndex];
                    if (extended is ParenthesizedTypeSyntax or ImportTypeSyntax or IndexedAccessTypeSyntax)
                    {
                        continue;
                    }

                    using var speculativeSuppression = DiagnosticBag.SuppressOnCurrentThread();
                    var resolvedBase = MaterializeHeritageBase(
                        ResolveTypeForGrammarCheck(extended, effectiveEnvironment));
                    var inherited = TryGetProvisionalHeritageConstructSignatures(resolvedBase);
                    if (inherited is null)
                    {
                        return null;
                    }

                    for (var signatureIndex = 0; signatureIndex < inherited.Count; signatureIndex++)
                    {
                        var signature = inherited[signatureIndex];
                        if (TypeRelations.ContainsPolymorphicThis(signature))
                        {
                            signature = (ConstructorType)TypeRelations.SubstituteThisKnownAffected(
                                signature,
                                GetDerivedThisType());
                        }

                        (signatures ??= []).Add(signature);
                    }
                }
            }

            return signatures is null
                ? Array.Empty<ConstructorType>()
                : signatures;
        }
        finally
        {
            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }

            ExitProvisionalInterfaceResolution(resolutionFrame);
        }
    }

    internal IReadOnlyList<IndexSignatureType>? TryGetProvisionalInheritedInterfaceIndexSignatures(
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType>? environment,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null)
    {
        if (declaration.Extends.Count == 0)
        {
            return Array.Empty<IndexSignatureType>();
        }

        var effectiveEnvironment = environment ?? EmptyEnvironment;
        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, effectiveEnvironment);
        var activeResolution = TryGetActiveInterfaceResolution(declaration, resolutionKey);
        if (!TryEnterProvisionalInterfaceResolution(
                ProvisionalInterfaceResolutionKind.IndexSignatures,
                declaration,
                effectiveEnvironment,
                out var resolutionFrame))
        {
            return null;
        }

        var pushedNamespaceScopes = activeResolution is null ? PushDeclarationNamespace(declaration) : 0;
        try
        {
            var binding = sharedThisBinding;
            var memberEnvironment = activeResolution?.MemberEnvironment ??
                CreateInterfaceMemberEnvironment(
                    declaration,
                    effectiveEnvironment,
                    displayName: null,
                    owner,
                    ref binding,
                    out _);
            var derivedThisType = memberEnvironment.TryGetValue("this", out var memberThisType)
                ? memberThisType
                : null;
            TsType GetDerivedThisType()
            {
                if (derivedThisType is not null)
                {
                    return derivedThisType;
                }

                var thisMembers = new InterfaceThisMembers();
                var constraint = CreateInterfaceThisConstraint(
                    owner,
                    declaration,
                    displayName: null,
                    effectiveEnvironment,
                    thisMembers);
                var derivedBinding = new InterfaceThisBinding(
                    thisMembers,
                    CreatePolymorphicThisType(constraint));
                var environmentBuilder = ImmutableDictionary.CreateBuilder<string, TsType>();
                foreach (var pair in memberEnvironment)
                {
                    environmentBuilder[pair.Key] = pair.Value;
                }

                environmentBuilder["this"] = derivedBinding.ThisType;
                memberEnvironment = environmentBuilder.ToImmutable();
                if (activeResolution is not null)
                {
                    activeResolution.MemberEnvironment = memberEnvironment;
                }

                InitializeInterfaceThisBinding(derivedBinding, declaration, memberEnvironment, owner);
                owner?.RegisterActiveThisBinding(effectiveEnvironment, derivedBinding);
                binding = derivedBinding;
                return derivedThisType = derivedBinding.ThisType;
            }

            List<IndexSignatureType>? inherited = null;
            for (var extendIndex = 0; extendIndex < declaration.Extends.Count; extendIndex++)
            {
                var extended = declaration.Extends[extendIndex];
                if (extended is ParenthesizedTypeSyntax or ImportTypeSyntax)
                {
                    continue;
                }

                using var speculativeSuppression = DiagnosticBag.SuppressOnCurrentThread();
                var resolvedBase = MaterializeHeritageBase(
                    ResolveTypeForGrammarCheck(extended, effectiveEnvironment));
                var signatures = TryGetProvisionalHeritageIndexSignatures(resolvedBase);
                if (signatures is null)
                {
                    return null;
                }

                for (var signatureIndex = 0; signatureIndex < signatures.Count; signatureIndex++)
                {
                    var signature = signatures[signatureIndex];
                    var valueType = signature.ValueType;
                    if (TypeRelations.ContainsPolymorphicThis(valueType))
                    {
                        valueType = TypeRelations.SubstituteThisKnownAffected(valueType, GetDerivedThisType());
                    }

                    (inherited ??= []).Add(signature with { ValueType = valueType });
                }
            }

            return inherited is null ? Array.Empty<IndexSignatureType>() : inherited;
        }
        finally
        {
            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }

            ExitProvisionalInterfaceResolution(resolutionFrame);
        }
    }

    private IReadOnlyList<IndexSignatureType>? TryGetProvisionalHeritageIndexSignatures(TsType resolvedBase)
    {
        if (resolvedBase is ObjectType baseType)
        {
            return baseType.GetProvisionalIndexSignatures();
        }

        if (resolvedBase is not IntersectionType baseIntersection)
        {
            return Array.Empty<IndexSignatureType>();
        }

        List<IndexSignatureType>? combined = null;
        for (var i = 0; i < baseIntersection.Types.Count; i++)
        {
            var basePart = MaterializeHeritageBase(TypeRelations.Materialize(baseIntersection.Types[i]));
            if (basePart is not ObjectType partObject)
            {
                continue;
            }

            var signatures = partObject.GetProvisionalIndexSignatures();
            if (signatures is null)
            {
                return null;
            }

            if (signatures.Count > 0)
            {
                (combined ??= []).AddRange(signatures);
            }
        }

        return combined is null ? Array.Empty<IndexSignatureType>() : combined;
    }

    private IReadOnlyList<FunctionType>? TryGetProvisionalHeritageCallSignatures(TsType resolvedBase)
    {
        List<FunctionType>? combined = null;
        bool Collect(TsType rawType)
        {
            var baseType = MaterializeHeritageBase(TypeRelations.Materialize(rawType));
            switch (baseType)
            {
                case ObjectType baseObject:
                    var signatures = baseObject.GetProvisionalCallSignatures();
                    if (signatures is null)
                    {
                        return false;
                    }

                    if (signatures.Count > 0)
                    {
                        (combined ??= []).AddRange(signatures);
                    }

                    return true;
                case FunctionType callable:
                    (combined ??= []).Add(callable);
                    return true;
                case IntersectionType intersection:
                    for (var i = 0; i < intersection.Types.Count; i++)
                    {
                        if (!Collect(intersection.Types[i]))
                        {
                            return false;
                        }
                    }

                    return true;
                default:
                    return true;
            }
        }

        return Collect(resolvedBase)
            ? combined is null ? Array.Empty<FunctionType>() : combined
            : null;
    }

    private IReadOnlyList<ConstructorType>? TryGetProvisionalHeritageConstructSignatures(TsType resolvedBase)
    {
        List<ConstructorType>? combined = null;
        bool Collect(TsType rawType)
        {
            var baseType = MaterializeHeritageBase(TypeRelations.Materialize(rawType));
            switch (baseType)
            {
                case ObjectType baseObject:
                    var signatures = baseObject.GetProvisionalConstructSignatures();
                    if (signatures is null)
                    {
                        return false;
                    }

                    if (signatures.Count > 0)
                    {
                        (combined ??= []).AddRange(signatures);
                    }

                    return true;
                case ConstructorType constructable:
                    (combined ??= []).Add(constructable);
                    return true;
                case IntersectionType intersection:
                    for (var i = 0; i < intersection.Types.Count; i++)
                    {
                        if (!Collect(intersection.Types[i]))
                        {
                            return false;
                        }
                    }

                    return true;
                default:
                    return true;
            }
        }

        return Collect(resolvedBase)
            ? combined is null ? Array.Empty<ConstructorType>() : combined
            : null;
    }

    private List<TypeElementSyntax>? FindDeclaredMembersByKey(
        InterfaceDeclarationSyntax declaration,
        TsPropertyKey key,
        IReadOnlyDictionary<string, TsType> environment)
    {
        List<TypeElementSyntax>? matchingMembers = null;
        for (var memberIndex = 0; memberIndex < declaration.Members.Count; memberIndex++)
        {
            var member = declaration.Members[memberIndex];
            var name = member switch
            {
                PropertySignatureSyntax property => property.Name,
                MethodSignatureSyntax method => method.Name,
                _ => null,
            };
            if (name is null)
            {
                continue;
            }

            var matches = key.Kind == TsPropertyKeyKind.String &&
                          ResolvePropertyName(name) == key.Value;
            if (!matches &&
                key.Kind != TsPropertyKeyKind.String &&
                name is ComputedPropertyNameSyntax)
            {
                var resolvedName = ResolvePropertyName(name);
                TsPropertyKey memberKey;
                using (DiagnosticBag.SuppressOnCurrentThread())
                {
                    memberKey = ResolveClassMemberKey(name, environment, resolvedName, out _, out _);
                }

                matches = memberKey == key;
            }

            if (matches)
            {
                (matchingMembers ??= []).Add(member);
            }
        }

        return matchingMembers;
    }

    private TsProperty? TryGetActiveInterfaceProperty(
        InterfaceDeclarationSyntax declaration,
        string name,
        IReadOnlyDictionary<string, TsType> memberEnvironment)
    {
        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, memberEnvironment);
        if (TryGetActiveInterfaceResolution(declaration, resolutionKey) is not { } activeResolution)
        {
            return null;
        }

        var matchingMembers = FindDeclaredMembers(declaration, name);
        if (matchingMembers is not null)
        {
            var resolved = ResolveMembers(matchingMembers, activeResolution.MemberEnvironment);
            for (var i = 0; i < resolved.Properties.Count; i++)
            {
                if (resolved.Properties[i].MatchesName(name))
                {
                    return resolved.Properties[i];
                }
            }
        }

        if (activeResolution.ProvisionalProperties is not { } inheritedProperties)
        {
            return null;
        }

        for (var i = 0; i < inheritedProperties.Count; i++)
        {
            if (inheritedProperties[i].MatchesName(name))
            {
                return inheritedProperties[i];
            }
        }

        return null;
    }

    private static List<TypeElementSyntax>? FindDeclaredMembers(InterfaceDeclarationSyntax declaration, string name)
    {
        List<TypeElementSyntax>? matchingMembers = null;
        for (var memberIndex = 0; memberIndex < declaration.Members.Count; memberIndex++)
        {
            var member = declaration.Members[memberIndex];
            switch (member)
            {
                case PropertySignatureSyntax property when ProvisionalPropertyNameEquals(property.Name, name):
                case MethodSignatureSyntax method when ProvisionalPropertyNameEquals(method.Name, name):
                    (matchingMembers ??= []).Add(member);
                    break;
            }
        }

        return matchingMembers;
    }

    internal TsProperty? TryGetProvisionalInheritedInterfaceProperty(
        InterfaceDeclarationSyntax declaration,
        string name,
        IReadOnlyDictionary<string, TsType>? environment,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null)
    {
        var effectiveEnvironment = environment ?? EmptyEnvironment;
        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, effectiveEnvironment);
        var activeResolution = TryGetActiveInterfaceResolution(declaration, resolutionKey);
        if (FindNamedProperty(activeResolution?.ProvisionalProperties, name) is { } activeProperty)
        {
            return activeProperty;
        }

        if (declaration.Extends.Count == 0)
        {
            return null;
        }

        // Provenance: pinned typescript-go internal/checker/checker.go
        // resolveBaseTypesOfInterface resolves extends clauses for every declaration of a
        // merged interface symbol before resolveObjectTypeMembers merges inherited members.
        // A provisional query from an earlier declaration therefore still sees bases declared
        // by later merged declarations. Resolve them speculatively so normal checking remains
        // the single diagnostic path, and rebind polymorphic `this` with the shared binding.
        var pushedNamespaceScopes = activeResolution is null ? PushDeclarationNamespace(declaration) : 0;
        try
        {
            var binding = sharedThisBinding;
            var memberEnvironment = activeResolution?.MemberEnvironment ??
                CreateInterfaceMemberEnvironment(
                    declaration,
                    effectiveEnvironment,
                    displayName: null,
                    owner,
                    ref binding,
                    out _);
            var derivedThisType = memberEnvironment.TryGetValue("this", out var memberThisType)
                ? memberThisType
                : null;
            TsType GetDerivedThisType()
            {
                if (derivedThisType is not null)
                {
                    return derivedThisType;
                }

                var thisMembers = new InterfaceThisMembers();
                var constraint = CreateInterfaceThisConstraint(
                    owner,
                    declaration,
                    displayName: null,
                    effectiveEnvironment,
                    thisMembers);
                var derivedBinding = new InterfaceThisBinding(
                    thisMembers,
                    CreatePolymorphicThisType(constraint));
                var environmentBuilder = ImmutableDictionary.CreateBuilder<string, TsType>();
                foreach (var pair in memberEnvironment)
                {
                    environmentBuilder[pair.Key] = pair.Value;
                }

                environmentBuilder["this"] = derivedBinding.ThisType;
                memberEnvironment = environmentBuilder.ToImmutable();
                if (activeResolution is not null)
                {
                    activeResolution.MemberEnvironment = memberEnvironment;
                }

                InitializeInterfaceThisBinding(derivedBinding, declaration, memberEnvironment, owner);
                owner?.RegisterActiveThisBinding(effectiveEnvironment, derivedBinding);
                binding = derivedBinding;
                return derivedThisType = derivedBinding.ThisType;
            }

            for (var extendIndex = 0; extendIndex < declaration.Extends.Count; extendIndex++)
            {
                var extended = declaration.Extends[extendIndex];
                if (extended is ParenthesizedTypeSyntax or ImportTypeSyntax)
                {
                    continue;
                }

                using var speculativeSuppression = DiagnosticBag.SuppressOnCurrentThread();
                var resolvedBase = MaterializeHeritageBase(
                    ResolveTypeForGrammarCheck(extended, effectiveEnvironment));
                var property = TryGetProvisionalHeritageProperty(resolvedBase, name);
                if (property is null)
                {
                    continue;
                }

                return TypeRelations.ContainsPolymorphicThis(property.Type)
                    ? property with
                    {
                        Type = TypeRelations.SubstituteThisKnownAffected(property.Type, GetDerivedThisType()),
                    }
                    : property;
            }

            return null;
        }
        finally
        {
            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }
        }
    }

    internal TsProperty? TryGetProvisionalInheritedInterfacePropertyByKey(
        InterfaceDeclarationSyntax declaration,
        TsPropertyKey key,
        IReadOnlyDictionary<string, TsType>? environment,
        InterfaceSymbol? owner = null,
        InterfaceThisBinding? sharedThisBinding = null)
    {
        var effectiveEnvironment = environment ?? EmptyEnvironment;
        var resolutionKey = GetInterfaceMemberResolutionKey(declaration.TypeParameters, effectiveEnvironment);
        var activeResolution = TryGetActiveInterfaceResolution(declaration, resolutionKey);
        if (FindProvisionalPropertyByKey(activeResolution?.ProvisionalProperties, key) is { } activeProperty)
        {
            return activeProperty;
        }

        if (declaration.Extends.Count == 0)
        {
            return null;
        }

        var pushedNamespaceScopes = activeResolution is null ? PushDeclarationNamespace(declaration) : 0;
        try
        {
            var binding = sharedThisBinding;
            var memberEnvironment = activeResolution?.MemberEnvironment ??
                CreateInterfaceMemberEnvironment(
                    declaration,
                    effectiveEnvironment,
                    displayName: null,
                    owner,
                    ref binding,
                    out _);
            var derivedThisType = memberEnvironment.TryGetValue("this", out var memberThisType)
                ? memberThisType
                : null;
            TsType GetDerivedThisType()
            {
                if (derivedThisType is not null)
                {
                    return derivedThisType;
                }

                var thisMembers = new InterfaceThisMembers();
                var constraint = CreateInterfaceThisConstraint(
                    owner,
                    declaration,
                    displayName: null,
                    effectiveEnvironment,
                    thisMembers);
                var derivedBinding = new InterfaceThisBinding(
                    thisMembers,
                    CreatePolymorphicThisType(constraint));
                var environmentBuilder = ImmutableDictionary.CreateBuilder<string, TsType>();
                foreach (var pair in memberEnvironment)
                {
                    environmentBuilder[pair.Key] = pair.Value;
                }

                environmentBuilder["this"] = derivedBinding.ThisType;
                memberEnvironment = environmentBuilder.ToImmutable();
                if (activeResolution is not null)
                {
                    activeResolution.MemberEnvironment = memberEnvironment;
                }

                InitializeInterfaceThisBinding(derivedBinding, declaration, memberEnvironment, owner);
                owner?.RegisterActiveThisBinding(effectiveEnvironment, derivedBinding);
                binding = derivedBinding;
                return derivedThisType = derivedBinding.ThisType;
            }

            for (var extendIndex = 0; extendIndex < declaration.Extends.Count; extendIndex++)
            {
                var extended = declaration.Extends[extendIndex];
                if (extended is ParenthesizedTypeSyntax or ImportTypeSyntax)
                {
                    continue;
                }

                using var speculativeSuppression = DiagnosticBag.SuppressOnCurrentThread();
                var resolvedBase = MaterializeHeritageBase(
                    ResolveTypeForGrammarCheck(extended, effectiveEnvironment));
                var property = TryGetProvisionalHeritagePropertyByKey(resolvedBase, key);
                if (property is null)
                {
                    continue;
                }

                return TypeRelations.ContainsPolymorphicThis(property.Type)
                    ? property with
                    {
                        Type = TypeRelations.SubstituteThisKnownAffected(property.Type, GetDerivedThisType()),
                    }
                    : property;
            }

            return null;
        }
        finally
        {
            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }
        }
    }

    private static TsProperty? FindNamedProperty(IReadOnlyList<TsProperty>? properties, string name)
    {
        if (properties is null)
        {
            return null;
        }

        for (var i = 0; i < properties.Count; i++)
        {
            if (properties[i].MatchesName(name))
            {
                return properties[i];
            }
        }

        return null;
    }

    private static TsProperty? FindProvisionalPropertyByKey(
        IReadOnlyList<TsProperty>? properties,
        TsPropertyKey key)
    {
        if (properties is null)
        {
            return null;
        }

        for (var i = 0; i < properties.Count; i++)
        {
            if (properties[i].Key == key)
            {
                return properties[i];
            }
        }

        return null;
    }

    private TsProperty? TryGetProvisionalHeritageProperty(TsType resolvedBase, string name)
    {
        if (resolvedBase is ObjectType baseType)
        {
            var properties = baseType.Properties;
            if (ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
            {
                return null;
            }

            return FindNamedProperty(properties, name);
        }

        if (resolvedBase is not IntersectionType baseIntersection)
        {
            return null;
        }

        for (var i = 0; i < baseIntersection.Types.Count; i++)
        {
            var basePart = MaterializeHeritageBase(TypeRelations.Materialize(baseIntersection.Types[i]));
            if (basePart is not ObjectType partObject)
            {
                continue;
            }

            var properties = partObject.Properties;
            if (ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
            {
                continue;
            }

            var property = FindNamedProperty(properties, name);
            if (property is not null)
            {
                return property;
            }
        }

        return null;
    }

    private IReadOnlyList<TsProperty>? TryGetProvisionalHeritageRelationProperties(TsType resolvedBase)
    {
        if (resolvedBase is ObjectType baseType)
        {
            var properties = baseType.Properties;
            return ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance)
                ? null
                : properties;
        }

        if (resolvedBase is not IntersectionType baseIntersection)
        {
            return Array.Empty<TsProperty>();
        }

        List<TsProperty>? combined = null;
        for (var i = 0; i < baseIntersection.Types.Count; i++)
        {
            var basePart = MaterializeHeritageBase(TypeRelations.Materialize(baseIntersection.Types[i]));
            if (basePart is not ObjectType partObject)
            {
                continue;
            }

            var properties = partObject.Properties;
            if (ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
            {
                continue;
            }

            (combined ??= []).AddRange(properties);
        }

        return combined is null ? Array.Empty<TsProperty>() : combined;
    }

    private TsProperty? TryGetProvisionalHeritagePropertyByKey(
        TsType resolvedBase,
        TsPropertyKey key)
    {
        if (resolvedBase is ObjectType baseType)
        {
            var properties = baseType.Properties;
            if (ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
            {
                return null;
            }

            return FindProvisionalPropertyByKey(properties, key);
        }

        if (resolvedBase is not IntersectionType baseIntersection)
        {
            return null;
        }

        for (var i = 0; i < baseIntersection.Types.Count; i++)
        {
            var basePart = MaterializeHeritageBase(TypeRelations.Materialize(baseIntersection.Types[i]));
            if (basePart is not ObjectType partObject)
            {
                continue;
            }

            var properties = partObject.Properties;
            if (ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
            {
                continue;
            }

            var property = FindProvisionalPropertyByKey(properties, key);
            if (property is not null)
            {
                return property;
            }
        }

        return null;
    }

    private ActiveInterfaceResolution? TryGetActiveInterfaceResolution(
        InterfaceDeclarationSyntax declaration,
        string resolutionKey)
    {
        return _activeInterfaceResolutions.TryGetValue(declaration, out var activeByKey) &&
               activeByKey.TryGetValue(resolutionKey, out var activeResolution)
            ? activeResolution
            : null;
    }

    private IReadOnlyDictionary<string, TsType> CreateInterfaceMemberEnvironment(
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType> environment,
        string? displayName,
        InterfaceSymbol? owner,
        ref InterfaceThisBinding? sharedThisBinding,
        out InterfaceThisMembers? interfaceThisMembers)
    {
        // Provenance: pinned typescript-go internal/checker/checker.go
        // getDeclaredTypeOfClassOrInterface binds an interface's polymorphic this parameter
        // when the interface contains this references; provisional member lookup must use the
        // same member environment as normal interface member resolution.
        interfaceThisMembers = sharedThisBinding?.Members;
        var createdBinding = false;
        if (sharedThisBinding is null &&
            !environment.ContainsKey("this") &&
            Checker.ContainsThisTypeSyntax(declaration))
        {
            sharedThisBinding = CreateInterfaceThisBinding(declaration, environment, displayName, owner);
            interfaceThisMembers = sharedThisBinding.Members;
            createdBinding = true;
        }

        if (sharedThisBinding is null || environment.ContainsKey("this"))
        {
            return environment;
        }

        var memberEnvironmentBuilder = ImmutableDictionary.CreateBuilder<string, TsType>();
        foreach (var pair in environment)
        {
            memberEnvironmentBuilder[pair.Key] = pair.Value;
        }

        memberEnvironmentBuilder["this"] = sharedThisBinding.ThisType;
        var memberEnvironment = memberEnvironmentBuilder.ToImmutable();
        if (createdBinding || !sharedThisBinding.Initialized)
        {
            InitializeInterfaceThisBinding(sharedThisBinding, declaration, memberEnvironment, owner);
        }
        owner?.RegisterActiveThisBinding(environment, sharedThisBinding);

        return memberEnvironment;
    }

    internal InterfaceThisBinding CreateInterfaceThisBinding(
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType> environment,
        string? displayName,
        InterfaceSymbol? owner = null)
    {
        var thisMembers = new InterfaceThisMembers();
        var interfaceThisConstraint = CreateInterfaceThisConstraint(
            owner,
            declaration,
            displayName,
            environment,
            thisMembers);
        return new InterfaceThisBinding(
            thisMembers,
            CreatePolymorphicThisType(interfaceThisConstraint));
    }

    private ObjectType CreateInterfaceThisConstraint(
        InterfaceSymbol? owner,
        InterfaceDeclarationSyntax declaration,
        string? displayName,
        IReadOnlyDictionary<string, TsType> environment,
        InterfaceThisMembers thisMembers)
    {
        var constraint = new ObjectType(
            displayName ?? declaration.Name.Value,
            thisMembers.GetProperties,
            environment,
            propertyLookup: thisMembers.GetProperty)
        {
            ProvisionalKeyOfTypeResolver = thisMembers.GetKeyOfType,
        };
        IReadOnlyList<TypeParameterSyntax> parameters = owner?.EffectiveTypeParameters ?? declaration.TypeParameters;
        var arguments = new TsType[parameters.Count];
        for (var i = 0; i < parameters.Count; i++)
        {
            arguments[i] = environment.TryGetValue(parameters[i].Name.Value, out var argument)
                ? argument
                : PrimitiveType.Unknown;
        }

        object definition = owner is not null ? owner : declaration;
        constraint.InstantiationKeyIdentity = (definition, owner?.Name ?? declaration.Name.Value, arguments);

        return constraint;
    }

    private void InitializeInterfaceThisBinding(
        InterfaceThisBinding binding,
        InterfaceDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType> memberEnvironment,
        InterfaceSymbol? owner)
    {
        if (binding.Initialized)
        {
            return;
        }

        binding.Members.Initialize(this, declaration, memberEnvironment, owner, binding);
        binding.Initialized = true;
    }

    private static bool ProvisionalPropertyNameEquals(NameSyntax syntax, string name)
    {
        return syntax switch
        {
            IdentifierNameSyntax identifier => identifier.Value == name,
            LiteralNameSyntax literal => UnquotePropertyName(literal.Value) == name,
            ComputedPropertyNameSyntax { Expression: LiteralExpressionSyntax literal } =>
                literal.Kind == SyntaxKind.NumericLiteralExpression
                    ? TemplateLiteralFormatting.FormatNumberLiteral(literal.Text ?? string.Empty) == name
                    : literal.CookedValue == name,
            _ => false,
        };
    }

    private bool IsResolvingInterface(InterfaceDeclarationSyntax declaration) =>
        _resolvingInterfaces.ContainsKey(declaration) || _resolvingNonGenericInterfaces.Contains(declaration);

    internal static string GetInterfaceMemberResolutionKey(
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyDictionary<string, TsType>? suppliedArguments)
    {
        if (parameters.Count == 0)
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder();
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            TsType? argument = null;
            if (suppliedArguments is not null &&
                suppliedArguments.TryGetValue(parameter.Name.Value, out var supplied))
            {
                argument = supplied;
            }
            else if (suppliedArguments is not null && i < suppliedArguments.Count)
            {
                argument = suppliedArguments.ElementAt(i).Value;
            }

            builder.Append(i);
            builder.Append(':');
            if (argument is null)
            {
                builder.Append("declared:");
                builder.Append(parameter.Name.Value);
            }
            else
            {
                builder.Append(RuntimeHelpers.GetHashCode(argument));
            }

            builder.Append(';');
        }

        return builder.ToString();
    }

    private static bool PropertiesIdentical(TsProperty left, TsProperty right)
    {
        if (left.IsOptional != right.IsOptional || left.IsReadonly != right.IsReadonly)
        {
            return false;
        }

        return TypeRelations.AreIdentical(left.Type, right.Type);
    }

    private void AddArrayHeritageMembers(ArrayType arrayType, List<TsProperty> properties)
    {
        AddOrReplaceProperty(properties, "length", PrimitiveType.Number, false, arrayType.IsReadonly);
        var arrayInterface = FindArrayInterface(arrayType);
        if (arrayInterface is null ||
            arrayInterface.AllDeclarations.Any(declaration => IsResolvingInterface(declaration.Declaration)))
        {
            return;
        }

        var instantiated = arrayInterface.EffectiveTypeParameters.Count == 0
            ? arrayInterface.Type
            : arrayInterface.Instantiate([arrayType.ElementType]);
        if (instantiated is not ObjectType arrayObject)
        {
            return;
        }

        foreach (var property in arrayObject.Properties)
        {
            AddOrReplaceProperty(
                properties,
                property.Name,
                property.Type,
                property.IsOptional,
                arrayType.IsReadonly || property.IsReadonly,
                key: property.Key,
                isSymbolKey: property.IsSymbolKey,
                symbolKeyType: property.SymbolKeyType);
        }
    }

    private ArrayType CreateArrayType(TsType elementType, bool isReadonly = false) =>
        new(elementType, isReadonly)
        {
            MissingMemberSummaryCount = GetArrayMissingMemberSummaryCount(_libraries?.Options),
        };

    private static int GetArrayMissingMemberSummaryCount(CompilerOptions? options)
    {
        if (options is null)
        {
            return 25;
        }

        var year = options.Lib.Count == 0
            ? options.TargetVersion
            : options.Lib.Max(static lib => GetLibVersion(lib));
        return year switch
        {
            <= 5 => 16,
            <= 2015 => 25,
            <= 2018 => 26,
            <= 2021 => 28,
            <= 2022 => 29,
            _ => 35,
        };
    }

    private static int GetLibVersion(string lib)
    {
        var normalized = lib.Trim().ToLowerInvariant();
        if (normalized.StartsWith("lib.", StringComparison.Ordinal))
        {
            normalized = normalized[4..];
        }

        if (normalized.EndsWith(".d.ts", StringComparison.Ordinal))
        {
            normalized = normalized[..^5];
        }

        if (normalized.StartsWith("esnext", StringComparison.Ordinal))
        {
            return 9999;
        }

        if (normalized.StartsWith("es6", StringComparison.Ordinal))
        {
            return 2015;
        }

        if (normalized.StartsWith("es5", StringComparison.Ordinal))
        {
            return 5;
        }

        if (normalized.StartsWith("es", StringComparison.Ordinal) &&
            normalized.Length >= 6 &&
            int.TryParse(normalized.AsSpan(2, 4), out var year))
        {
            return year;
        }

        // DOM/webworker libraries reference ES5, so they inherit the ES5 array shape.
        return 5;
    }

    private InterfaceSymbol? FindArrayInterface(ArrayType arrayType)
    {
        var arrayName = arrayType.IsReadonly ? "ReadonlyArray" : "Array";
        TypeSymbol? arraySymbol = null;
        if (PreferLibraryTypes && _libraries is not null && _libraries.TryGetType(arrayName, out var preferredLibraryArray))
        {
            arraySymbol = preferredLibraryArray;
        }
        else if (_types.TryGetValue(arrayName, out var localArray))
        {
            arraySymbol = localArray;
            if (arraySymbol is InterfaceSymbol localInterface && LocalTypeLookup?.Target is Checker checker)
            {
                checker.TryMergeGlobalScriptInterface(localInterface);
            }
        }
        else if (_libraries is not null && _libraries.TryGetType(arrayName, out var libraryArray))
        {
            arraySymbol = libraryArray;
        }

        return arraySymbol as InterfaceSymbol;
    }

    internal TsType? ResolveArrayKeyOf(ArrayType arrayType)
    {
        var arrayInterface = FindArrayInterface(arrayType);
        if (arrayInterface is null ||
            arrayInterface.AllDeclarations.Any(declaration => IsResolvingInterface(declaration.Declaration)))
        {
            return null;
        }

        var instantiated = arrayInterface.EffectiveTypeParameters.Count == 0
            ? arrayInterface.Type
            : arrayInterface.Instantiate([arrayType.ElementType]);
        return instantiated is ObjectType arrayObject
            ? TypeOperations.ResolveKeyOf(new KeyOfType(arrayObject))
            : null;
    }

    internal ResolvedObjectMembers ResolveClassMembers(ClassDeclarationSyntax declaration, IReadOnlyDictionary<string, TsType>? suppliedArguments = null)
    {
        using var programContextScope = SemanticProgramContext.Enter(_programContext);
        EnsureClassStaticMemberCache(declaration);
        if (!_resolvingClasses.Add(declaration))
        {
            return ResolvedObjectMembers.Provisional;
        }

        var pushedNamespaceScopes = PushDeclarationNamespace(declaration);
        try
        {
            var environment = CreateEnvironment(declaration.TypeParameters, suppliedArguments);
            return ResolveClassMembersCore(declaration, environment);
        }
        finally
        {
            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }

            _resolvingClasses.Remove(declaration);
        }
    }

    private ResolvedObjectMembers ResolveClassMembersCore(ClassDeclarationSyntax declaration, IReadOnlyDictionary<string, TsType> environment)
    {
            using var programContextScope = SemanticProgramContext.Enter(_programContext);
            List<TsProperty>? properties = null;
            List<IndexSignatureType>? indexSignatures = null;
            List<FunctionType>? callSignatures = null;
            List<ConstructorType>? constructSignatures = null;
            List<TsType>? resolvedBaseTypes = null;
            var hasConstructableClassBase = false;
            var sawClassBase = false;
            HashSet<TsPropertyKey>? ownPropertyKeys = null;
            var hasProvisionalHeritage = false;
            void RecordOwnProperty(TsPropertyKey key)
            {
                (ownPropertyKeys ??= []).Add(key);
            }

            ObjectType? instanceThisObject = null;
            TsType? instanceThisType = null;
            IReadOnlyDictionary<string, TsType> GetInstanceTypeEnvironment(
                IReadOnlyDictionary<string, TsType> baseEnvironment)
            {
                if (baseEnvironment.ContainsKey("this"))
                {
                    return baseEnvironment;
                }

                var builder = ImmutableDictionary.CreateBuilder<string, TsType>();
                foreach (var pair in baseEnvironment)
                {
                    builder[pair.Key] = pair.Value;
                }

                instanceThisObject ??= new ObjectType(
                    "this",
                    () => properties?.ToArray() ?? [],
                    baseEnvironment,
                    indexSignatureResolver: () => indexSignatures?.ToArray() ?? [],
                    callSignatureResolver: () => callSignatures?.ToArray() ?? [],
                    constructSignatureResolver: () => constructSignatures?.ToArray() ?? []);
                instanceThisType ??= CreatePolymorphicThisType(instanceThisObject);
                builder["this"] = instanceThisType;
                return builder.ToImmutable();
            }

            void AddObjectHeritage(ObjectType baseType, bool combineDuplicateProperties)
            {
                var baseProperties = baseType.Properties;
                if (ReferenceEquals(baseProperties, ProvisionalTypeList<TsProperty>.Instance))
                {
                    hasProvisionalHeritage = true;
                    return;
                }
                if (baseProperties.Count > 0 && properties is null)
                {
                    properties = new List<TsProperty>(baseProperties.Count + declaration.Members.Count);
                }

                for (var propertyIndex = 0; propertyIndex < baseProperties.Count; propertyIndex++)
                {
                    var baseProperty = baseProperties[propertyIndex];
                    if (combineDuplicateProperties && properties is not null)
                    {
                        var existingIndex = FindPropertyIndex(properties, baseProperty.Key);
                        if (existingIndex >= 0)
                        {
                            var existing = properties[existingIndex];
                            var combinedType = ReferenceEquals(existing.Type, baseProperty.Type)
                                ? existing.Type
                                : IntersectionType.CreateNormalized([existing.Type, baseProperty.Type]);
                            AddOrReplaceProperty(
                                properties,
                                baseProperty.Name,
                                combinedType,
                                existing.IsOptional && baseProperty.IsOptional,
                                existing.IsReadonly && baseProperty.IsReadonly,
                                existing.CheckFlags,
                                existing.DeclarationName,
                                existing.NameSpan,
                                existing.TypeSpan,
                                declaration: existing.Declaration,
                                firstDeclaration: existing.FirstDeclaration ?? existing.Declaration ??
                                    baseProperty.FirstDeclaration ?? baseProperty.Declaration,
                                key: existing.Key,
                                isSymbolKey: existing.IsSymbolKey,
                                symbolKeyType: existing.SymbolKeyType,
                                computedNameType: existing.ComputedNameType);
                            continue;
                        }
                    }

                    AddOrReplaceProperty(
                        properties!,
                        baseProperty.Name,
                        baseProperty.Type,
                        baseProperty.IsOptional,
                        baseProperty.IsReadonly,
                        baseProperty.CheckFlags,
                        baseProperty.DeclarationName,
                        baseProperty.NameSpan,
                        baseProperty.TypeSpan,
                        declaration: baseProperty.Declaration,
                        firstDeclaration: baseProperty.FirstDeclaration ?? baseProperty.Declaration,
                        key: baseProperty.Key,
                        isSymbolKey: baseProperty.IsSymbolKey,
                        symbolKeyType: baseProperty.SymbolKeyType,
                        computedNameType: baseProperty.ComputedNameType);
                }

                if (baseType.IndexSignatures.Count > 0)
                {
                    (indexSignatures ??= new List<IndexSignatureType>(baseType.IndexSignatures.Count)).AddRange(baseType.IndexSignatures);
                }

                if (baseType.CallSignatures.Count > 0)
                {
                    (callSignatures ??= new List<FunctionType>(baseType.CallSignatures.Count)).AddRange(baseType.CallSignatures);
                }

                if (baseType.ConstructSignatures.Count > 0)
                {
                    (constructSignatures ??= new List<ConstructorType>(baseType.ConstructSignatures.Count)).AddRange(baseType.ConstructSignatures);
                }
            }

            for (var clauseIndex = 0; clauseIndex < declaration.HeritageClauses.Count; clauseIndex++)
            {
                var clause = declaration.HeritageClauses[clauseIndex];
                if (clause.Token != SyntaxKind.ExtendsKeyword)
                {
                    continue;
                }

                for (var heritageIndex = 0; heritageIndex < clause.Types.Count; heritageIndex++)
                {
                    var heritage = clause.Types[heritageIndex];
                    var resolvedBase = ResolveClassHeritageType(heritage, environment);
                    if (!sawClassBase)
                    {
                        sawClassBase = true;
                        hasConstructableClassBase = IsConstructableClassHeritage(heritage);
                    }

                    if (IsValidHeritageBaseForRelation(resolvedBase))
                    {
                        (resolvedBaseTypes ??= []).Add(resolvedBase);
                    }

                    if (resolvedBase is ObjectType baseType)
                    {
                        AddObjectHeritage(baseType, combineDuplicateProperties: false);
                    }
                    else if (resolvedBase is IntersectionType baseIntersection)
                    {
                        foreach (var rawBasePart in baseIntersection.Types)
                        {
                            var basePart = MaterializeHeritageBase(TypeRelations.Materialize(rawBasePart));
                            if (basePart is ObjectType partObject)
                            {
                                AddObjectHeritage(partObject, combineDuplicateProperties: true);
                            }
                            else if (basePart is ArrayType partArray)
                            {
                                properties ??= new List<TsProperty>(declaration.Members.Count + 1);
                                AddArrayHeritageMembers(partArray, properties);
                            }
                        }
                    }
                    else if (resolvedBase is ArrayType arrayType)
                    {
                        properties ??= new List<TsProperty>(declaration.Members.Count + 1);
                        AddArrayHeritageMembers(arrayType, properties);
                    }
                }
            }

            if (hasProvisionalHeritage)
            {
                // Provenance: pinned typescript-go internal/checker/checker.go
                // resolveObjectTypeMembers marks structured types unresolved while resolving inherited
                // members. Return provisional here so an incomplete class member table is never cached.
                return ResolvedObjectMembers.Provisional;
            }

            var inheritedIndexSignatureCount = indexSignatures?.Count ?? 0;

            IReadOnlyDictionary<PropertyDeclarationSyntax, TsType>? inferredInstanceProperties = null;
            var attemptedInstancePropertyInference = false;
            TsType InferUnannotatedInstancePropertyType(PropertyDeclarationSyntax property)
            {
                if (!attemptedInstancePropertyInference)
                {
                    attemptedInstancePropertyInference = true;
                    if (LocalTypeLookup?.Target is Checker checker)
                    {
                        inferredInstanceProperties = checker.TryInferInstancePropertyTypes(
                            declaration,
                            GetInstanceTypeEnvironment(environment));
                    }
                }

                return inferredInstanceProperties is not null &&
                       inferredInstanceProperties.TryGetValue(property, out var inferredType)
                    ? inferredType
                    : PrimitiveType.Any;
            }

            for (var memberIndex = 0; memberIndex < declaration.Members.Count; memberIndex++)
            {
                var member = declaration.Members[memberIndex];
                switch (member)
                {
                    case PropertyDeclarationSyntax property when (property.Modifiers & SyntaxModifiers.Static) == 0:
                        var propertyEnvironment = environment;
                        if (property.Type is null &&
                            property.Initializer is { } propertyInitializer &&
                            !environment.ContainsKey("this") &&
                            propertyInitializer.Text.Contains("this", StringComparison.Ordinal))
                        {
                            // Instance field initializers can reference earlier members through `this`
                            // (for example `readonly onDidChange = this._emitter.event`). Expose the
                            // members resolved so far through a lazy self type, matching getter inference.
                            var thisType = new ObjectType(
                                "this",
                                () => properties?.ToArray() ?? [],
                                environment);
                            var propertyEnvironmentBuilder = ImmutableDictionary.CreateBuilder<string, TsType>();
                            foreach (var pair in environment)
                            {
                                propertyEnvironmentBuilder[pair.Key] = pair.Value;
                            }

                            propertyEnvironmentBuilder["this"] = thisType;
                            propertyEnvironment = propertyEnvironmentBuilder.ToImmutable();
                        }

                        var propertyType = property.Type is not null
                            ? ResolveType(
                                property.Type,
                                GetInstanceTypeEnvironment(environment))
                            : property.Initializer is ClassExpressionSyntax classInitializer
                                ? ResolveClassExpressionConstructor(classInitializer, propertyEnvironment)
                                : property.Initializer is not null
                                    ? InferClassPropertyInitializerType(property, propertyEnvironment)
                                    : InferUnannotatedInstancePropertyType(property);
                        properties ??= new List<TsProperty>(declaration.Members.Count);
                        var propertyName = ResolvePropertyName(property.Name);
                        var propertyKey = ResolveClassMemberKey(
                            property.Name,
                            propertyEnvironment,
                            propertyName,
                            out var propertyIsSymbolKey,
                            out var propertySymbolKeyType,
                            out var propertyComputedNameType);
                        AddOrReplaceProperty(
                            properties,
                            propertyName,
                            propertyType,
                            property.IsOptional,
                            (property.Modifiers & SyntaxModifiers.Readonly) != 0,
                            GetAccessibilityCheckFlags(property.Modifiers),
                            declarationName: property.Name is LiteralNameSyntax ? property.Name.Value : null,
                            nameSpan: property.Name.Span,
                            typeSpan: property.Type?.Span,
                            declaration: property,
                            key: propertyKey,
                            isSymbolKey: propertyIsSymbolKey,
                            symbolKeyType: propertySymbolKeyType,
                            computedNameType: propertyComputedNameType);
                        RecordOwnProperty(propertyKey);
                        break;
                    case MethodDeclarationSyntax method when (method.Modifiers & SyntaxModifiers.Static) == 0:
                        var methodEnvironment = CreateMethodEnvironment(
                            GetInstanceTypeEnvironment(environment),
                            method.TypeParameters);
                        var parameters = ResolveRuntimeParameters(
                            method.Parameters,
                            methodEnvironment,
                            reportUnusedRenames: method.Body is null,
                            out var methodValueBindings);
                        TypePredicateInfo? methodPredicate = null;
                        TsType returnType;
                        if (method.ReturnType is TypePredicateSyntax methodTypePredicate)
                        {
                            methodPredicate = TypePredicateInfo.FromSyntax(
                                methodTypePredicate,
                                methodTypePredicate.Type is null
                                    ? null
                                    : ResolveTypeWithTypeQueryBindings(methodTypePredicate.Type, methodEnvironment, methodValueBindings));
                            returnType = methodTypePredicate.IsAsserts ? PrimitiveType.Void : PrimitiveType.Boolean;
                        }
                        else
                        {
                            returnType = method.ReturnType is null
                                ? InferSimpleMethodReturnType(
                                    method,
                                    parameters,
                                    methodEnvironment,
                                    inferNeverForUnreachableEnd: false)
                                : ResolveTypeWithTypeQueryBindings(method.ReturnType, methodEnvironment, methodValueBindings);
                        }

                        properties ??= new List<TsProperty>(declaration.Members.Count);
                        var methodName = ResolvePropertyName(method.Name);
                        var methodKey = ResolveClassMemberKey(
                            method.Name,
                            methodEnvironment,
                            methodName,
                            out var methodIsSymbolKey,
                            out var methodSymbolKeyType,
                            out var methodComputedNameType);
                        AddOrReplaceProperty(
                            properties,
                            methodName,
                            new FunctionType(
                                parameters,
                                returnType,
                                typeParameters: GetTypeParameters(methodEnvironment, method.TypeParameters),
                                typePredicate: methodPredicate,
                                bivariantParameters: true),
                            method.IsOptional,
                            isReadonly: false,
                            GetAccessibilityCheckFlags(method.Modifiers),
                            declarationName: method.Name is LiteralNameSyntax ? method.Name.Value : null,
                            nameSpan: method.Name.Span,
                            typeSpan: method.ReturnType?.Span,
                            declaration: method,
                            key: methodKey,
                            isSymbolKey: methodIsSymbolKey,
                            symbolKeyType: methodSymbolKeyType,
                            computedNameType: methodComputedNameType);
                        RecordOwnProperty(methodKey);
                        break;
                    case GetAccessorDeclarationSyntax getter when (getter.Modifiers & SyntaxModifiers.Static) == 0:
                        properties ??= new List<TsProperty>(declaration.Members.Count);
                        indexSignatures ??= [];
                        var getterName = ResolvePropertyName(getter.Name);
                        var getterKey = ResolveClassMemberKey(
                            getter.Name,
                            environment,
                            getterName,
                            out var getterIsSymbolKey,
                            out var getterSymbolKeyType,
                            out var getterComputedNameType);
                        var hasInstanceSetter = declaration.Members
                            .OfType<SetAccessorDeclarationSyntax>()
                            .Any(setter =>
                                (setter.Modifiers & SyntaxModifiers.Static) == 0 &&
                                ResolveClassMemberKey(
                                    setter.Name,
                                    environment,
                                    ResolvePropertyName(setter.Name),
                                    out _,
                                    out _) == getterKey);
                        var getterType = getter.ReturnType is null
                            ? InferGetterReturnType(getter, environment, properties, indexSignatures)
                            : ResolveType(
                                getter.ReturnType,
                                GetInstanceTypeEnvironment(environment));
                        var existingGetterProperty = properties.Find(candidate => candidate.Key == getterKey);
                        var existingGetterFirstDeclaration =
                            existingGetterProperty is { Declaration: SetAccessorDeclarationSyntax }
                                ? existingGetterProperty.FirstDeclaration ?? existingGetterProperty.Declaration
                                : null;
                        AddOrReplaceProperty(
                            properties,
                            getterName,
                            getterType,
                            isOptional: false,
                            isReadonly: !hasInstanceSetter,
                            GetAccessibilityCheckFlags(getter.Modifiers),
                            declarationName: getter.Name is LiteralNameSyntax ? getter.Name.Value : null,
                            nameSpan: getter.Name.Span,
                            typeSpan: getter.ReturnType?.Span,
                            declaration: getter,
                            firstDeclaration: existingGetterFirstDeclaration,
                            key: getterKey,
                            isSymbolKey: getterIsSymbolKey,
                            symbolKeyType: getterSymbolKeyType,
                            computedNameType: getterComputedNameType);
                        RecordOwnProperty(getterKey);
                        break;
                    case SetAccessorDeclarationSyntax setter when (setter.Modifiers & SyntaxModifiers.Static) == 0:
                        TsType setterType = PrimitiveType.Any;
                        if (setter.Parameters.Count > 0)
                        {
                            var setterBindings = CreateTypeQueryBindings();
                            setterType = ResolveParameterWithTypeQueryBindings(
                                setter.Parameters[0],
                                GetInstanceTypeEnvironment(environment),
                                setterBindings,
                                reportUnusedRenames: setter.Body is null).Type;
                        }
                        var setterName = ResolvePropertyName(setter.Name);
                        var setterKey = ResolveClassMemberKey(
                            setter.Name,
                            environment,
                            setterName,
                            out var setterIsSymbolKey,
                            out var setterSymbolKeyType,
                            out var setterComputedNameType);
                        var hasExistingProperty = false;
                        if (properties is not null)
                        {
                            for (var propertyIndex = 0; propertyIndex < properties.Count; propertyIndex++)
                            {
                                if (properties[propertyIndex].Key == setterKey)
                                {
                                    hasExistingProperty = true;
                                    break;
                                }
                            }
                        }

                        if (!hasExistingProperty)
                        {
                            properties ??= new List<TsProperty>(declaration.Members.Count);
                            properties.Add(new TsProperty(
                                setterName,
                                setterType,
                                false,
                                false,
                                DeclarationName: setter.Name is LiteralNameSyntax ? setter.Name.Value : null,
                                NameSpan: setter.Name.Span,
                                TypeSpan: setter.Parameters.Count > 0 ? setter.Parameters[0].Type?.Span : null,
                                CheckFlags: GetAccessibilityCheckFlags(setter.Modifiers),
                                Declaration: setter,
                                IsSymbolKey: setterIsSymbolKey)
                            {
                                Key = setterKey,
                                SymbolKeyType = setterSymbolKeyType,
                                ComputedNameType = setterComputedNameType,
                            });
                            RecordOwnProperty(setterKey);
                        }

                        break;
                    case ClassIndexSignatureSyntax indexSignature:
                        var classIndexKeyType = ResolveType(indexSignature.KeyType, environment);
                        var classIndexValueType = ResolveType(indexSignature.ValueType, environment);
                        ValidateIndexSignature(indexSignature, indexSignature.ParameterName, indexSignature.ValueType, classIndexKeyType);
                        if ((indexSignature.Modifiers & SyntaxModifiers.Static) == 0)
                        {
                            new IndexSignatureType(
                                classIndexKeyType,
                                classIndexValueType,
                                (indexSignature.Modifiers & SyntaxModifiers.Readonly) != 0,
                                indexSignature.ParameterName.Value)
                                .AddExpandedIndexSignatures(indexSignatures ??= new List<IndexSignatureType>());
                        }

                        break;
                    case ConstructorDeclarationSyntax constructor:
                        for (var parameterIndex = 0; parameterIndex < constructor.Parameters.Count; parameterIndex++)
                        {
                            var parameter = constructor.Parameters[parameterIndex];
                            if (parameter.Name is not IdentifierNameSyntax parameterName ||
                                (parameter.Modifiers & (SyntaxModifiers.Public | SyntaxModifiers.Private | SyntaxModifiers.Protected | SyntaxModifiers.Readonly)) == 0)
                            {
                                continue;
                            }

                            var parameterType = parameter.Type is null
                                ? InferSimpleInitializerType(parameter.Initializer)
                                : ResolveType(parameter.Type, environment);
                            properties ??= new List<TsProperty>(declaration.Members.Count);
                            AddOrReplaceProperty(
                                properties,
                                parameterName.Value,
                                parameterType,
                                parameter.IsOptional,
                                (parameter.Modifiers & SyntaxModifiers.Readonly) != 0,
                                GetAccessibilityCheckFlags(parameter.Modifiers),
                                nameSpan: parameterName.Span,
                                typeSpan: parameter.Type?.Span,
                                declaration: parameter);
                            RecordOwnProperty(TsPropertyKey.Named(parameterName.Value));
                        }

                        break;
                }
            }

            if (declaration.Name is { Value.Length: > 0 } classDeclarationName)
            {
                if (properties is not null)
                {
                    for (var i = 0; i < properties.Count; i++)
                    {
                        var property = properties[i];
                        if (property.Type is not DeferredType &&
                            TypeSubstitutionHelpers.ReferencesNamedType(property.Type, classDeclarationName.Value))
                        {
                            properties[i] = property with
                            {
                                Type = new DeferredTypeReference(property.Type),
                                WriteType = property.WriteType is not null &&
                                    TypeSubstitutionHelpers.ReferencesNamedType(property.WriteType, classDeclarationName.Value)
                                        ? new DeferredTypeReference(property.WriteType)
                                        : property.WriteType,
                            };
                        }
                    }
                }
            }

            IReadOnlyList<IndexSignatureType> ownIndexSignatures = Array.Empty<IndexSignatureType>();
            if (indexSignatures is not null &&
                indexSignatures.Count > inheritedIndexSignatureCount)
            {
                // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
                // internal/checker/checker.go resolveObjectTypeMembers concatenates declared index
                // infos before inherited ones and skips an inherited key that is already present.
                // Class members were collected after inherited signatures; restore that precedence
                // so a derived string indexer is the signature visible to heritage relations.
                var ownIndexSignatureCount = indexSignatures.Count - inheritedIndexSignatureCount;
                var normalizedIndexSignatures = new List<IndexSignatureType>(indexSignatures.Count);
                for (var ownIndex = inheritedIndexSignatureCount; ownIndex < indexSignatures.Count; ownIndex++)
                {
                    normalizedIndexSignatures.Add(indexSignatures[ownIndex]);
                }

                ownIndexSignatures = normalizedIndexSignatures.GetRange(0, ownIndexSignatureCount);

                for (var inheritedIndex = 0; inheritedIndex < inheritedIndexSignatureCount; inheritedIndex++)
                {
                    var inherited = indexSignatures[inheritedIndex];
                    var hasIdenticalKey = false;
                    for (var existingIndex = 0; existingIndex < normalizedIndexSignatures.Count; existingIndex++)
                    {
                        if (TypeRelations.AreIdentical(normalizedIndexSignatures[existingIndex].KeyType, inherited.KeyType))
                        {
                            hasIdenticalKey = true;
                            break;
                        }
                    }

                    if (!hasIdenticalKey)
                    {
                        normalizedIndexSignatures.Add(inherited);
                    }
                }

                indexSignatures = normalizedIndexSignatures;
            }

            IReadOnlyList<TsProperty> resolvedProperties = properties is null
                ? Array.Empty<TsProperty>()
                : properties;
            IReadOnlyList<IndexSignatureType> resolvedIndexSignatures = indexSignatures is null
                ? Array.Empty<IndexSignatureType>()
                : indexSignatures;
            IReadOnlyList<FunctionType> resolvedCallSignatures = callSignatures is null
                ? Array.Empty<FunctionType>()
                : callSignatures;
            IReadOnlyList<ConstructorType> resolvedConstructSignatures = constructSignatures is null
                ? Array.Empty<ConstructorType>()
                : constructSignatures;

            return new ResolvedObjectMembers(
                resolvedProperties,
                resolvedIndexSignatures,
                resolvedCallSignatures,
                resolvedConstructSignatures,
                OwnPropertyKeys: ownPropertyKeys,
                OwnIndexSignatures: ownIndexSignatures,
                HasDeclaredMembers: HasDeclaredClassInstanceMembers(declaration),
                ResolvedBaseTypes: resolvedBaseTypes,
                HasConstructableClassBase: hasConstructableClassBase);
    }

    private static bool IsValidHeritageBaseForRelation(TsType rawType, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        return TypeRelations.Materialize(rawType) switch
        {
            ObjectType or ArrayType or TupleType or FunctionType or ConstructorType => true,
            PrimitiveType { IsAny: true } => true,
            IntersectionType intersection => intersection.Types.Count > 0 &&
                intersection.Types.All(member => IsValidHeritageBaseForRelation(member, depth + 1)),
            TypeParameterType { Constraint: { } constraint } =>
                IsValidHeritageBaseForRelation(constraint, depth + 1),
            _ => false,
        };
    }

    private static bool HasDeclaredClassInstanceMembers(ClassDeclarationSyntax declaration)
    {
        foreach (var member in declaration.Members)
        {
            switch (member)
            {
                case ConstructorDeclarationSyntax:
                    return true;
                case ClassIndexSignatureSyntax index when (index.Modifiers & SyntaxModifiers.Static) == 0:
                case PropertyDeclarationSyntax property when (property.Modifiers & SyntaxModifiers.Static) == 0:
                case MethodDeclarationSyntax method when (method.Modifiers & SyntaxModifiers.Static) == 0:
                case GetAccessorDeclarationSyntax getter when (getter.Modifiers & SyntaxModifiers.Static) == 0:
                case SetAccessorDeclarationSyntax setter when (setter.Modifiers & SyntaxModifiers.Static) == 0:
                    return true;
            }
        }

        return false;
    }

    private TsType InferClassPropertyInitializerType(
        PropertyDeclarationSyntax property,
        IReadOnlyDictionary<string, TsType> environment)
    {
        var initializer = property.Initializer!;
        while (initializer is ParenthesizedExpressionSyntax parenthesized)
        {
            initializer = parenthesized.Expression;
        }

        // Readonly instance fields retain literal initializer types (for example an override
        // whose value is a `const` numeric literal), while mutable fields widen as usual.
        var preservesLiteral = (property.Modifiers & SyntaxModifiers.Readonly) != 0;
        if (preservesLiteral)
        {
            if (initializer is LiteralExpressionSyntax literal)
            {
                return ResolveLiteralType(literal);
            }

            if (initializer is PrefixUnaryExpressionSyntax
                {
                    OperatorToken: SyntaxKind.MinusToken,
                    Operand: LiteralExpressionSyntax { Kind: SyntaxKind.NumericLiteralExpression } numeric,
                })
            {
                return new LiteralType(
                    new ExpressionSyntaxValue("-" + (numeric.Text ?? string.Empty)),
                    PrimitiveType.Number);
            }
        }

        var inferred = InferSimpleReturnExpressionType(initializer, environment);
        return preservesLiteral ? inferred : EnumLiteralWidening.Widen(Checker.WidenType(inferred));
    }

    internal IReadOnlyList<IndexSignatureType> ResolveClassStaticIndexSignatures(
        ClassDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType> environment)
    {
        using var programContextScope = SemanticProgramContext.Enter(_programContext);
        var signatures = new List<IndexSignatureType>();
        foreach (var member in declaration.Members)
        {
            if (member is not ClassIndexSignatureSyntax indexSignature ||
                (indexSignature.Modifiers & SyntaxModifiers.Static) == 0)
            {
                continue;
            }

            var keyType = ResolveType(indexSignature.KeyType, environment);
            var valueType = ResolveType(indexSignature.ValueType, environment);
            ValidateIndexSignature(indexSignature, indexSignature.ParameterName, indexSignature.ValueType, keyType);
            new IndexSignatureType(
                keyType,
                valueType,
                (indexSignature.Modifiers & SyntaxModifiers.Readonly) != 0,
                indexSignature.ParameterName.Value)
                .AddExpandedIndexSignatures(signatures);
        }

        // ObjectType.GetIndexValueType uses first-match lookup; put an explicit numeric
        // signature before the string fallback so numeric static writes resolve precisely.
        if (signatures.Any(static signature => signature.KeyType.DisplayName == "string") &&
            signatures.Any(static signature => signature.KeyType.DisplayName == "number"))
        {
            return signatures
                .OrderBy(static signature => signature.KeyType.DisplayName == "number" ? 0 : 1)
                .ToArray();
        }

        return signatures;
    }

    // Provenance: pinned typescript-go gives class expressions a class symbol for containing-
    // class protected-member checks. Cache one synthetic symbol per expression without
    // publishing it as GenericSymbol, since its Type would lose captured outer generic bindings.
    internal void RecordClassExpressionInferredName(ClassExpressionSyntax expression, string inferredName)
    {
        if (expression.Name is null)
        {
            _classExpressionInferredNames.TryAdd(expression, inferredName);
        }
    }

    private string? GetOptionalClassExpressionName(ClassExpressionSyntax expression, string? inferredName = null) =>
        expression.Name?.Value ??
        (_classExpressionInferredNames.TryGetValue(expression, out var recordedName) ? recordedName : null) ??
        inferredName;

    private string GetClassExpressionName(ClassExpressionSyntax expression, string? inferredName = null) =>
        GetOptionalClassExpressionName(expression, inferredName) ?? "Anonymous class";

    internal string FormatClassExpressionTypeDisplay(ObjectType objectType)
    {
        if (objectType.ClassExpressionSymbol is not { } symbol)
        {
            return objectType.DisplayName;
        }

        return FormatClassExpressionDisplayName(
            symbol.Declaration.TypeParameters,
            symbol.Name,
            objectType.TypeArguments);
    }

    internal string FormatClassExpressionDisplayName(
        ClassExpressionSyntax expression,
        string baseName) =>
        FormatClassExpressionDisplayName(expression.TypeParameters, baseName, typeArguments: null);

    private static string FormatClassExpressionDisplayName(
        IReadOnlyList<TypeParameterSyntax> typeParameters,
        string baseName,
        IReadOnlyDictionary<string, TsType>? typeArguments = null)
    {
        if (typeParameters.Count == 0)
        {
            return baseName;
        }

        var names = new string[typeParameters.Count];
        for (var i = 0; i < names.Length; i++)
        {
            var parameter = typeParameters[i];
            names[i] = typeArguments is not null && typeArguments.TryGetValue(parameter.Name.Value, out var argument)
                ? argument.DisplayName
                : parameter.Name.Value;
        }

        return $"{baseName}<{string.Join(", ", names)}>";
    }

    internal ClassSymbol GetOrCreateClassExpressionSymbol(
        ClassExpressionSyntax expression,
        string? inferredName = null)
    {
        if (_classExpressionSymbols.TryGetValue(expression, out var existing))
        {
            return existing;
        }

        var declaration = new ClassDeclarationSyntax(
            expression.Source,
            expression.Span,
            expression.Modifiers,
            expression.Name,
            expression.TypeParameters,
            expression.HeritageClauses,
            expression.Members);
        var symbol = new ClassSymbol(
            GetClassExpressionName(expression, inferredName),
            declaration,
            this);
        _classExpressionSymbols[expression] = symbol;
        return symbol;
    }

    internal TsType ResolveClassExpressionType(
        ClassExpressionSyntax expression,
        IReadOnlyDictionary<string, TsType>? outerEnvironment = null,
        string? inferredName = null)
    {
        var classSymbol = GetOrCreateClassExpressionSymbol(expression, inferredName);
        var declaration = classSymbol.Declaration;
        var environment = CreateMethodEnvironment(outerEnvironment ?? EmptyEnvironment, expression.TypeParameters);
        ResolvedObjectMembers? resolvedMembers = null;
        ResolvedObjectMembers GetMembers()
        {
            if (resolvedMembers is not null)
            {
                return resolvedMembers;
            }

            // Each call synthesizes a new wrapper ClassDeclarationSyntax, so track the stable
            // ClassExpressionSyntax identity instead. All four member resolvers share GetMembers;
            // a reentrant lookup returns the non-cacheable provisional tables instead of
            // recursing into the same anonymous class expression.
            if (!_resolvingClassExpressions.Add(expression))
            {
                return ResolvedObjectMembers.Provisional;
            }

            try
            {
                var members = ResolveClassMembersCore(declaration, environment);
                if (members.IsProvisional)
                {
                    return members;
                }

                return resolvedMembers = members;
            }
            finally
            {
                _resolvingClassExpressions.Remove(expression);
            }
        }

        var arrayElementType = ResolveClassArrayElementTypeCore(declaration, environment);
        return new ObjectType(
            GetOptionalClassExpressionName(expression, inferredName),
            () => GetMembers().Properties,
            environment,
            arrayElementType: arrayElementType,
            isArrayDerived: arrayElementType is not null,
            indexSignatureResolver: () => GetMembers().IndexSignatures,
            callSignatureResolver: () => GetMembers().CallSignatures,
            constructSignatureResolver: () => GetMembers().ConstructSignatures)
        {
            ClassExpressionSymbol = classSymbol,
        };
    }

    internal ConstructorType ResolveClassExpressionConstructor(
        ClassExpressionSyntax expression,
        IReadOnlyDictionary<string, TsType>? outerEnvironment,
        string? inferredName = null) =>
        ResolveClassExpressionConstructorCore(expression, outerEnvironment, inferredName, out _);

    internal TsType ResolveClassExpressionValueType(
        ClassExpressionSyntax expression,
        IReadOnlyDictionary<string, TsType>? outerEnvironment = null,
        string? inferredName = null)
    {
        var constructor = ResolveClassExpressionConstructorCore(
            expression,
            outerEnvironment,
            inferredName,
            out var environment);
        var staticProperties = ResolveClassExpressionStaticProperties(expression, environment);
        var name = GetClassExpressionName(expression, inferredName);
        return new ObjectType(
            name,
            () => staticProperties,
            environment,
            constructSignatures: [constructor])
        {
            IsClassConstructorValue = true,
        };
    }

    private ConstructorType ResolveClassExpressionConstructorCore(
        ClassExpressionSyntax expression,
        IReadOnlyDictionary<string, TsType>? outerEnvironment,
        string? inferredName,
        out IReadOnlyDictionary<string, TsType> environment)
    {
        var resolvedName = GetOptionalClassExpressionName(expression, inferredName);
        var instanceType = ResolveClassExpressionType(expression, outerEnvironment, inferredName);
        environment = instanceType is ObjectType { TypeArguments: { } combinedEnvironment }
            ? combinedEnvironment
            : CreateMethodEnvironment(outerEnvironment ?? EmptyEnvironment, expression.TypeParameters);
        var constructor = expression.Members.OfType<ConstructorDeclarationSyntax>()
            .FirstOrDefault(static candidate => candidate.Body is not null) ??
            expression.Members.OfType<ConstructorDeclarationSyntax>().FirstOrDefault();
        var parameters = constructor is null
            ? Array.Empty<ParameterType>()
            : ResolveRuntimeParameters(
                constructor.Parameters,
                environment,
                reportUnusedRenames: constructor.Body is null,
                out _);
        return new ConstructorType(
            parameters,
            instanceType,
            resolvedName,
            GetTypeParameters(environment, expression.TypeParameters));
    }

    private IReadOnlyList<TsProperty> ResolveClassExpressionStaticProperties(
        ClassExpressionSyntax expression,
        IReadOnlyDictionary<string, TsType> environment)
    {
        if (!_resolvingClassExpressionStaticProperties.Add(expression))
        {
            return [];
        }

        try
        {
        var properties = new List<TsProperty>();
        AppendInheritedClassExpressionStaticProperties(expression, properties);
        foreach (var member in expression.Members)
        {
            switch (member)
            {
                case PropertyDeclarationSyntax property
                    when (property.Modifiers & SyntaxModifiers.Static) != 0:
                    var propertyType = property.Type is not null
                        ? ResolveType(property.Type, environment)
                        : property.Initializer is not null
                            ? InferSimpleReturnExpressionType(property.Initializer, environment)
                            : PrimitiveType.Any;
                    var propertyStaticName = ResolvePropertyName(property.Name);
                    var propertyStaticKey = ResolveClassMemberKey(
                        property.Name,
                        environment,
                        propertyStaticName,
                        out var propertyStaticIsSymbol,
                        out var propertyStaticKeyType,
                        out var propertyStaticComputedNameType);
                    SetClassExpressionStaticProperty(properties, new TsProperty(
                        propertyStaticName,
                        propertyType,
                        property.IsOptional,
                        (property.Modifiers & SyntaxModifiers.Readonly) != 0,
                        DeclarationName: property.Name is LiteralNameSyntax ? property.Name.Value : null,
                        NameSpan: property.Name.Span,
                        TypeSpan: property.Type?.Span,
                        Declaration: property,
                        IsSymbolKey: propertyStaticIsSymbol)
                    {
                        Key = propertyStaticKey,
                        SymbolKeyType = propertyStaticKeyType,
                        ComputedNameType = propertyStaticComputedNameType,
                    });
                    break;
                case MethodDeclarationSyntax method
                    when (method.Modifiers & SyntaxModifiers.Static) != 0:
                    var methodEnvironment = CreateMethodEnvironment(environment, method.TypeParameters);
                    var parameters = ResolveRuntimeParameters(
                        method.Parameters,
                        methodEnvironment,
                        reportUnusedRenames: method.Body is null,
                        out var methodValueBindings);
                    TypePredicateInfo? methodPredicate = null;
                    TsType returnType;
                    if (method.ReturnType is TypePredicateSyntax methodTypePredicate)
                    {
                        methodPredicate = TypePredicateInfo.FromSyntax(
                            methodTypePredicate,
                            methodTypePredicate.Type is null
                                ? null
                                : ResolveTypeWithTypeQueryBindings(
                                    methodTypePredicate.Type,
                                    methodEnvironment,
                                    methodValueBindings));
                        returnType = methodTypePredicate.IsAsserts ? PrimitiveType.Void : PrimitiveType.Boolean;
                    }
                    else
                    {
                        returnType = method.ReturnType is null
                            ? InferSimpleMethodReturnType(
                                method,
                                parameters,
                                methodEnvironment,
                                inferNeverForUnreachableEnd: false)
                            : ResolveTypeWithTypeQueryBindings(
                                method.ReturnType,
                                methodEnvironment,
                                methodValueBindings);
                    }

                    var methodStaticName = ResolvePropertyName(method.Name);
                    var methodStaticKey = ResolveClassMemberKey(
                        method.Name,
                        environment,
                        methodStaticName,
                        out var methodStaticIsSymbol,
                        out var methodStaticKeyType,
                        out var methodStaticComputedNameType);
                    SetClassExpressionStaticProperty(properties, new TsProperty(
                        methodStaticName,
                        new FunctionType(
                            parameters,
                            returnType,
                            typeParameters: GetTypeParameters(methodEnvironment, method.TypeParameters),
                            typePredicate: methodPredicate,
                            bivariantParameters: true),
                        method.IsOptional,
                        false,
                        DeclarationName: method.Name is LiteralNameSyntax ? method.Name.Value : null,
                        CheckFlags: GetAccessibilityCheckFlags(method.Modifiers),
                        NameSpan: method.Name.Span,
                        TypeSpan: method.ReturnType?.Span,
                        Declaration: method,
                        IsSymbolKey: methodStaticIsSymbol)
                    {
                        Key = methodStaticKey,
                        SymbolKeyType = methodStaticKeyType,
                        ComputedNameType = methodStaticComputedNameType,
                    });
                    break;
                case GetAccessorDeclarationSyntax getter
                    when (getter.Modifiers & SyntaxModifiers.Static) != 0:
                    var getterName = ResolvePropertyName(getter.Name);
                    var getterKey = ResolveClassMemberKey(
                        getter.Name,
                        environment,
                        getterName,
                        out var getterIsSymbol,
                        out var getterKeyType,
                        out var getterComputedNameType);
                    var getterType = getter.ReturnType is not null
                        ? ResolveType(getter.ReturnType, environment)
                        : getter.Body is not null
                            ? InferGetterReturnType(getter, environment, properties, [])
                            : PrimitiveType.Any;
                    var hasCompatibleStaticSetter = false;
                    foreach (var setter in expression.Members.OfType<SetAccessorDeclarationSyntax>())
                    {
                        if ((setter.Modifiers & SyntaxModifiers.Static) == 0 ||
                            ResolveClassMemberKey(
                                setter.Name,
                                environment,
                                ResolvePropertyName(setter.Name),
                                out _,
                                out _) != getterKey ||
                            setter.Parameters.Count == 0 ||
                            setter.Parameters[^1].Type is not { } setterTypeSyntax)
                        {
                            continue;
                        }

                        var setterType = ResolveType(setterTypeSyntax, environment);
                        if (TypeRelations.IsAssignableTo(getterType, setterType) &&
                            TypeRelations.IsAssignableTo(setterType, getterType))
                        {
                            hasCompatibleStaticSetter = true;
                            break;
                        }
                    }

                    SetClassExpressionStaticProperty(properties, new TsProperty(
                        getterName,
                        getterType,
                        false,
                        !hasCompatibleStaticSetter,
                        DeclarationName: getter.Name is LiteralNameSyntax ? getter.Name.Value : null,
                        NameSpan: getter.Name.Span,
                        TypeSpan: getter.ReturnType?.Span,
                        Declaration: getter,
                        IsSymbolKey: getterIsSymbol)
                    {
                        Key = getterKey,
                        SymbolKeyType = getterKeyType,
                        ComputedNameType = getterComputedNameType,
                    });
                    break;
            }
        }

        return properties;
        }
        finally
        {
            _resolvingClassExpressionStaticProperties.Remove(expression);
        }
    }

    // Provenance: pinned typescript-go internal/checker/checker.go class static side
    // inheritance (getTypeOfClass / resolveBaseTypesOfClass): a class expression's
    // constructor value inherits the static members of its base class. Only identifier
    // heritage bases are resolved here; namespace-qualified and arbitrary expressions keep
    // their existing behavior until their value-type resolution is wired through Checker.
    private void AppendInheritedClassExpressionStaticProperties(
        ClassExpressionSyntax expression,
        List<TsProperty> properties)
    {
        foreach (var heritage in expression.HeritageClauses
            .Where(static clause => clause.Token == SyntaxKind.ExtendsKeyword)
            .SelectMany(static clause => clause.Types))
        {
            if (heritage.Expression is not IdentifierExpressionSyntax identifier)
            {
                continue;
            }

            ValueSymbol? baseValue = null;
            if (!_values.TryGetValue(identifier.Value, out baseValue) &&
                !(_libraries is not null && _libraries.TryGetValue(identifier.Value, out baseValue)))
            {
                continue;
            }

            var resolvedBase = _resolveValueType is not null ? _resolveValueType(baseValue) : baseValue.Type;
            if (TypeRelations.Materialize(resolvedBase) is not ObjectType { IsClassConstructorValue: true } baseType)
            {
                continue;
            }

            foreach (var property in baseType.Properties)
            {
                SetClassExpressionStaticProperty(properties, property);
            }
        }
    }

    private static void SetClassExpressionStaticProperty(List<TsProperty> properties, TsProperty property)
    {
        var index = properties.FindIndex(existing => existing.Key == property.Key);
        if (index < 0)
        {
            properties.Add(property);
        }
        else
        {
            properties[index] = property;
        }
    }

    internal TsType InferFunctionReturnType(FunctionDeclarationSyntax declaration, IReadOnlyDictionary<string, TsType> environment)
    {
        // This is a provisional inference pass used while constructing the signature.
        // The function body is checked afterwards with local type scopes populated, so
        // diagnostics from unresolved local type names here would be spurious (for example
        // `type Local = ...; return null! as Local`).
        var previousDiagnostics = _diagnostics;
        _diagnostics = new DiagnosticBag();
        try
        {
            return InferFunctionReturnTypeCore(declaration, environment);
        }
        finally
        {
            _diagnostics = previousDiagnostics;
        }
    }

    private TsType InferFunctionReturnTypeCore(
        FunctionDeclarationSyntax declaration,
        IReadOnlyDictionary<string, TsType> environment)
    {
        if (declaration.Body is null)
        {
            return PrimitiveType.Any;
        }

        foreach (var returnStatement in EnumerateReturnStatements(declaration.Body))
        {
            if (returnStatement.Expression is ClassExpressionSyntax classExpression)
            {
                return ResolveClassExpressionConstructor(classExpression, environment);
            }
        }

        var active = t_inferringFunctions ??= new HashSet<FunctionDeclarationSyntax>(SyntaxIdentityComparer<FunctionDeclarationSyntax>.Instance);
        if (!active.Add(declaration))
        {
            return PrimitiveType.Any;
        }

        try
        {
            var inferenceEnvironment = new Dictionary<string, TsType>(StringComparer.Ordinal);
            foreach (var pair in environment)
            {
                inferenceEnvironment[pair.Key] = pair.Value;
            }

            foreach (var parameter in declaration.Parameters)
            {
                if (parameter.Name is IdentifierNameSyntax parameterName && !inferenceEnvironment.ContainsKey(parameterName.Value))
                {
                    inferenceEnvironment[parameterName.Value] = parameter.Type is null
                        ? PrimitiveType.Any
                        : ResolveType(parameter.Type, environment);
                }
                else if (parameter.Name is ObjectBindingPatternSyntax or ArrayBindingPatternSyntax)
                {
                    var parameterType = parameter.Type is null &&
                        ShouldInferBindingPatternType(parameter.Name, parameter.Initializer)
                        ? SynthesizeBindingPatternParameterType(
                            parameter.Name,
                            environment,
                            CreateTypeQueryBindings())
                        : parameter.Type is null
                            ? InferSimpleInitializerType(parameter.Initializer)
                            : ResolveType(parameter.Type, environment);
                    var projections = new List<BindingProjection>();
                    CollectParameterBindingProjections(
                        parameter.Name,
                        bindingElement: null,
                        projection: null,
                        projections);
                    foreach (var projection in projections)
                    {
                        if (!inferenceEnvironment.ContainsKey(projection.Name))
                        {
                            inferenceEnvironment[projection.Name] = projection.Project(parameterType);
                        }
                    }
                }
            }

            AddSimpleLocalVariableDeclarations(declaration.Body, inferenceEnvironment);
            TsType? inferred = null;
            var sawReturnStatement = false;
            var sawBareReturn = false;
            foreach (var returnStatement in EnumerateReturnStatements(declaration.Body))
            {
                sawReturnStatement = true;
                if (returnStatement.Expression is not { } returnExpression)
                {
                    sawBareReturn = true;
                    continue;
                }

                var returnType = InferSimpleReturnExpressionType(returnExpression, inferenceEnvironment);
                if (returnType.IsAny)
                {
                    return PrimitiveType.Any;
                }

                inferred = inferred is null ? returnType : new UnionType([inferred, returnType]);
            }

            if (!sawReturnStatement || inferred is null)
            {
                return PrimitiveType.Void;
            }

            var result = sawBareReturn
                ? new UnionType([inferred, PrimitiveType.Undefined])
                : inferred;
            return EnumLiteralWidening.Widen(result);
        }
        finally
        {
            active.Remove(declaration);
        }
    }

    [ThreadStatic]
    private static HashSet<FunctionDeclarationSyntax>? t_inferringFunctions;

    private TsType InferSimpleReturnExpressionType(
        ExpressionSyntax expression,
        IReadOnlyDictionary<string, TsType> environment,
        bool preserveFreshLiterals = false)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        switch (expression)
        {
            case LiteralExpressionSyntax literal:
                if (preserveFreshLiterals && literal.Kind is
                    SyntaxKind.StringLiteralExpression or
                    SyntaxKind.NoSubstitutionTemplateLiteral or
                    SyntaxKind.NumericLiteralExpression or
                    SyntaxKind.BigIntLiteralExpression or
                    SyntaxKind.TrueLiteralExpression or
                    SyntaxKind.FalseLiteralExpression or
                    SyntaxKind.NullLiteralExpression)
                {
                    return ResolveLiteralType(literal, isFresh: true);
                }

                return literal.Kind switch
                {
                    SyntaxKind.NumericLiteralExpression => PrimitiveType.Number,
                    SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral => PrimitiveType.String,
                    SyntaxKind.TrueLiteralExpression or SyntaxKind.FalseLiteralExpression => PrimitiveType.Boolean,
                    SyntaxKind.NullLiteralExpression => TypeRelations.StrictNullChecks ? PrimitiveType.Null : PrimitiveType.Any,
                    SyntaxKind.BigIntLiteralExpression => PrimitiveType.BigInt,
                    _ => PrimitiveType.Any,
                };
            case TemplateExpressionSyntax:
                return PrimitiveType.String;
            case IdentifierExpressionSyntax identifier:
                if (identifier.Value == "undefined" && !environment.ContainsKey("undefined"))
                {
                    return PrimitiveType.Undefined;
                }

                return TryResolveSimpleValueType(identifier.Value, environment, out var simpleIdentifierType)
                    ? simpleIdentifierType
                    : PrimitiveType.Any;
            case ThisExpressionSyntax:
                return environment.TryGetValue("this", out var thisType) ? thisType : PrimitiveType.Any;
            case PropertyAccessExpressionSyntax access:
                if (access.Expression is ThisExpressionSyntax &&
                    environment.TryGetValue(GetSimpleThisMemberEnvironmentKey(access.Name.Value), out var narrowedThisMember))
                {
                    return narrowedThisMember;
                }

                var baseType = TypeRelations.Materialize(InferSimpleReturnExpressionType(access.Expression, environment));
                return InferSimplePropertyType(baseType, access.Name.Value);
            case PrefixUnaryExpressionSyntax prefix:
                return prefix.OperatorToken switch
                {
                    SyntaxKind.ExclamationToken => PrimitiveType.Boolean,
                    SyntaxKind.AwaitKeyword => UnwrapSimpleAwaitedType(
                        InferSimpleReturnExpressionType(
                            prefix.Operand,
                            environment,
                            preserveFreshLiterals)),
                    SyntaxKind.TypeOfKeyword => TypeOfType,
                    SyntaxKind.VoidKeyword => PrimitiveType.Undefined,
                    SyntaxKind.PlusToken or SyntaxKind.MinusToken or SyntaxKind.TildeToken => PrimitiveType.Number,
                    _ => PrimitiveType.Any,
                };
            case BinaryExpressionSyntax binary:
                var left = InferSimpleReturnExpressionType(binary.Left, environment, preserveFreshLiterals);
                var right = InferSimpleReturnExpressionType(binary.Right, environment, preserveFreshLiterals);
                return binary.OperatorToken switch
                {
                    SyntaxKind.BarBarToken => InferSimpleLogicalOrType(left, right),
                    SyntaxKind.QuestionQuestionToken => InferSimpleNullishCoalesceType(left, right),
                    SyntaxKind.AmpersandAmpersandToken => InferSimpleLogicalAndType(left, right),
                    SyntaxKind.PlusToken when IsStringLike(left) || IsStringLike(right) => PrimitiveType.String,
                    SyntaxKind.PlusToken or SyntaxKind.MinusToken or SyntaxKind.AsteriskToken or SyntaxKind.SlashToken or
                        SyntaxKind.PercentToken or SyntaxKind.AsteriskAsteriskToken or SyntaxKind.AmpersandToken or
                        SyntaxKind.BarToken or SyntaxKind.CaretToken or SyntaxKind.LessThanLessThanToken or
                        SyntaxKind.GreaterThanGreaterThanToken or SyntaxKind.GreaterThanGreaterThanGreaterThanToken =>
                        Checker.IsBigIntBinaryOperand(left) && Checker.IsBigIntBinaryOperand(right)
                            ? PrimitiveType.BigInt
                            : PrimitiveType.Number,
                    SyntaxKind.EqualsEqualsToken or SyntaxKind.ExclamationEqualsToken or SyntaxKind.EqualsEqualsEqualsToken or
                        SyntaxKind.ExclamationEqualsEqualsToken or SyntaxKind.LessThanToken or SyntaxKind.LessThanEqualsToken or
                        SyntaxKind.GreaterThanToken or SyntaxKind.GreaterThanEqualsToken or SyntaxKind.InKeyword or
                        SyntaxKind.InstanceOfKeyword => PrimitiveType.Boolean,
                    _ => PrimitiveType.Any,
                };
            case ConditionalExpressionSyntax conditional:
                return CombineSimpleUnionTypes(
                    InferSimpleReturnExpressionType(conditional.WhenTrue, environment, preserveFreshLiterals),
                    InferSimpleReturnExpressionType(conditional.WhenFalse, environment, preserveFreshLiterals));
            case NonNullExpressionSyntax nonNull:
                return RemoveSimpleNullishForNonNullAssertion(
                    InferSimpleReturnExpressionType(nonNull.Expression, environment, preserveFreshLiterals));
            case AsExpressionSyntax assertion:
                if (assertion.Type.Text.Trim() == "const")
                {
                    return preserveFreshLiterals
                        ? Checker.GetRegularTypeOfLiteralType(
                            InferSimpleReturnExpressionType(
                                assertion.Expression,
                                environment,
                                preserveFreshLiterals: true))
                        : InferSimpleReturnExpressionType(
                            assertion.Expression,
                            environment,
                            preserveFreshLiterals: false);
                }

                return ResolveType(assertion.Type, environment);
            case TypeAssertionExpressionSyntax typeAssertion:
                return ResolveType(typeAssertion.Type, environment);
            case CallExpressionSyntax call:
                return InferSimpleCallReturnType(call, environment);
            case NewExpressionSyntax newExpression:
                return InferSimpleNewExpressionType(newExpression, environment);
            case ArrowFunctionSyntax arrow:
                return InferSimpleFunctionType(
                    arrow.Parameters,
                    arrow.TypeParameters,
                    arrow.ReturnType,
                    arrow.Body,
                    (arrow.Modifiers & SyntaxModifiers.Async) != 0,
                    isGenerator: false,
                    environment);
            case FunctionExpressionSyntax functionExpression:
                var declaration = functionExpression.Declaration;
                return InferSimpleFunctionType(
                    declaration.Parameters,
                    declaration.TypeParameters,
                    declaration.ReturnType,
                    declaration.Body,
                    (declaration.Modifiers & SyntaxModifiers.Async) != 0,
                    declaration.IsGenerator,
                    environment);
            case ClassExpressionSyntax classExpression:
                return ResolveClassExpressionValueType(classExpression, environment);
            case ObjectLiteralExpressionSyntax objectLiteral:
                return InferSimpleObjectLiteralType(objectLiteral, environment);
            case ArrayLiteralExpressionSyntax arrayLiteral:
                if (arrayLiteral.Elements.Count == 0)
                {
                    return new ArrayType(PrimitiveType.Never);
                }

                var elementTypes = new TsType[arrayLiteral.Elements.Count];
                for (var i = 0; i < elementTypes.Length; i++)
                {
                    var element = arrayLiteral.Elements[i];
                    if (element is SpreadElementSyntax spread)
                    {
                        var spreadType = TypeRelations.Materialize(InferSimpleReturnExpressionType(spread.Expression, environment));
                        elementTypes[i] = spreadType switch
                        {
                            ArrayType spreadArray => spreadArray.ElementType,
                            TupleType spreadTuple when spreadTuple.ElementTypes.Count > 0 => spreadTuple.ElementTypes[^1] is ArrayType rest
                                ? rest.ElementType
                                : new UnionType(spreadTuple.ElementTypes),
                            _ => PrimitiveType.Any,
                        };
                    }
                    else
                    {
                        elementTypes[i] = InferSimpleReturnExpressionType(element, environment);
                    }
                }

                var elementType = elementTypes.Length == 1 ? elementTypes[0] : new UnionType(elementTypes);
                return new ArrayType(elementType);
            default:
                return PrimitiveType.Any;
        }
    }

    private TsType InferSimpleFunctionType(
        IReadOnlyList<ParameterSyntax> parameters,
        IReadOnlyList<TypeParameterSyntax> typeParameters,
        TypeSyntax? returnTypeSyntax,
        SyntaxNode? body,
        bool isAsync,
        bool isGenerator,
        IReadOnlyDictionary<string, TsType> environment)
    {
        var functionEnvironment = CreateMethodEnvironment(environment, typeParameters);
        var resolvedParameters = ResolveRuntimeParameters(
            parameters,
            functionEnvironment,
            reportUnusedRenames: false,
            out var valueBindings);
        TypePredicateInfo? typePredicate = null;
        TsType returnType;
        if (returnTypeSyntax is TypePredicateSyntax predicate)
        {
            typePredicate = TypePredicateInfo.FromSyntax(
                predicate,
                predicate.Type is null
                    ? null
                    : ResolveTypeWithTypeQueryBindings(predicate.Type, functionEnvironment, valueBindings));
            returnType = predicate.IsAsserts ? PrimitiveType.Void : PrimitiveType.Boolean;
        }
        else if (returnTypeSyntax is not null)
        {
            returnType = ResolveTypeWithTypeQueryBindings(returnTypeSyntax, functionEnvironment, valueBindings);
        }
        else
        {
            var bodyEnvironment = new Dictionary<string, TsType>(functionEnvironment, StringComparer.Ordinal);
            var runtimeParameters = GetRuntimeParameters(parameters);
            for (var i = 0; i < runtimeParameters.Count && i < resolvedParameters.Length; i++)
            {
                var parameterSyntax = runtimeParameters[i];
                var parameterType = resolvedParameters[i].Type;
                if (parameterSyntax.Name is IdentifierNameSyntax parameterName)
                {
                    bodyEnvironment[parameterName.Value] = parameterType;
                    continue;
                }

                var projections = new List<BindingProjection>();
                CollectParameterBindingProjections(parameterSyntax.Name, bindingElement: null, projection: null, projections);
                foreach (var projection in projections)
                {
                    bodyEnvironment[projection.Name] = projection.Project(parameterType);
                }
            }

            if (body is ExpressionSyntax expressionBody)
            {
                returnType = InferSimpleReturnExpressionType(expressionBody, bodyEnvironment);
            }
            else if (body is BlockSyntax blockBody)
            {
                AddSimpleLocalVariableDeclarations(blockBody, bodyEnvironment);
                TsType? inferred = null;
                var sawBareReturn = false;
                var sawReturn = false;
                foreach (var returnStatement in EnumerateReturnStatements(blockBody))
                {
                    sawReturn = true;
                    if (returnStatement.Expression is null)
                    {
                        sawBareReturn = true;
                        continue;
                    }

                    var candidate = InferSimpleReturnExpressionType(returnStatement.Expression, bodyEnvironment);
                    if (candidate.IsAny)
                    {
                        inferred = PrimitiveType.Any;
                        break;
                    }

                    inferred = inferred is null ? candidate : new UnionType([inferred, candidate]);
                }

                returnType = inferred is null
                    ? sawReturn || sawBareReturn ? PrimitiveType.Undefined : PrimitiveType.Void
                    : sawBareReturn ? new UnionType([inferred, PrimitiveType.Undefined]) : inferred;
            }
            else
            {
                returnType = PrimitiveType.Any;
            }
        }

        if (isAsync && !isGenerator)
        {
            returnType = WrapPromiseTypeForInference(returnType);
        }
        else if (isGenerator && returnTypeSyntax is null)
        {
            returnType = WrapGeneratorTypeForInference(PrimitiveType.Any, returnType, isAsync);
        }

        return new FunctionType(
            resolvedParameters,
            returnType,
            typeParameters: GetTypeParameters(functionEnvironment, typeParameters),
            typePredicate: typePredicate);
    }

    private void AddSimpleLocalVariableDeclarations(BlockSyntax body, Dictionary<string, TsType> environment)
    {
        foreach (var statement in body.Statements)
        {
            if (statement is VariableStatementSyntax variableStatement)
            {
                foreach (var declaration in variableStatement.DeclarationList.Declarations)
                {
                    var declaredType = declaration.Type is not null
                        ? ResolveType(declaration.Type, environment)
                        : null;
                    var initializerType = declaration.Initializer is not null
                        ? InferSimpleReturnExpressionType(declaration.Initializer, environment)
                        : null;
                    var bindingType = declaredType ?? initializerType ?? PrimitiveType.Any;
                    // Provenance: pinned typescript-go internal/checker/checker.go
                    // isSymbolOrSymbolForCall + isValidESSymbolDeclaration. Only a const
                    // identifier in a variable statement without an explicit annotation
                    // gets a fresh unique symbol type from a global Symbol()/Symbol.for()
                    // initializer; explicit `: symbol` and let/var declarations remain
                    // the ordinary symbol primitive.
                    var hasUniqueSymbolAnnotation = declaration.Type is TypeOperatorSyntax
                    {
                        OperatorToken: SyntaxKind.UniqueKeyword,
                    };
                    if (variableStatement.DeclarationList.DeclarationKind == SyntaxKind.ConstKeyword &&
                        bindingType is PrimitiveType { DisplayName: "symbol" } &&
                        UniqueSymbolIdentity.IsUniqueSymbolDeclaration(declaration) &&
                        (hasUniqueSymbolAnnotation || IsGlobalSymbolConstructorAvailable()))
                    {
                        bindingType = UniqueSymbolIdentity.CreateLiteralType(
                            UniqueSymbolIdentity.FromDeclaration(declaration));
                    }
                    if (declaration.Name is IdentifierNameSyntax identifier)
                    {
                        environment[identifier.Value] = bindingType;
                        continue;
                    }

                    var projections = new List<BindingProjection>();
                    CollectParameterBindingProjections(declaration.Name, bindingElement: null, projection: null, projections);
                    foreach (var projection in projections)
                    {
                        environment[projection.Name] = projection.Project(bindingType);
                    }
                }
            }
            else if (statement is IfStatementSyntax ifStatement)
            {
                TryApplySimpleNullishGuardAssignment(ifStatement, environment);
            }
        }
    }

    internal TsType InferSimpleExpressionReturnType(ExpressionSyntax expression, IReadOnlyDictionary<string, TsType>? environment = null) =>
        InferSimpleReturnExpressionType(expression, environment ?? EmptyEnvironment);

    private TsType InferGetterReturnType(
        GetAccessorDeclarationSyntax getter,
        IReadOnlyDictionary<string, TsType> environment,
        IReadOnlyList<TsProperty> properties,
        IReadOnlyList<IndexSignatureType> indexSignatures)
    {
        if (getter.Body is null)
        {
            return PrimitiveType.Any;
        }

        // A getter without an annotation is inferred from its return expressions. Expose the
        // enclosing class through a lazy `this` type so member chains such as `this._def.values`
        // retain the already instantiated heritage members instead of degrading to `any`.
        var thisType = new ObjectType(
            "this",
            () => properties.ToArray(),
            environment,
            indexSignatures: indexSignatures.ToArray());
        var builder = ImmutableDictionary.CreateBuilder<string, TsType>();
        foreach (var pair in environment)
        {
            builder[pair.Key] = pair.Value;
        }

        builder["this"] = thisType;
        var getterEnvironment = builder.ToImmutable();
        TsType? inferred = null;
        foreach (var returnStatement in EnumerateReturnStatements(getter.Body))
        {
            var returnType = returnStatement.Expression is null
                ? PrimitiveType.Undefined
                : InferSimpleReturnExpressionType(returnStatement.Expression, getterEnvironment);
            if (returnType.IsAny)
            {
                return PrimitiveType.Any;
            }

            inferred = inferred is null ? returnType : new UnionType([inferred, returnType]);
        }

        return inferred is null ? PrimitiveType.Any : EnumLiteralWidening.Widen(inferred);
    }

    private TsType InferSimpleObjectLiteralType(ObjectLiteralExpressionSyntax literal, IReadOnlyDictionary<string, TsType> environment)
    {
        var properties = new List<TsProperty>();
        List<TsType>? genericSpreadTypes = null;

        static TsType WidenUniqueSymbolPropertyValue(TsType type) =>
            TypeRelations.Materialize(type) is LiteralType
            {
                BaseType.DisplayName: "symbol",
                UniqueSymbolIdentity: not null,
            }
                ? PrimitiveType.Symbol
                : type;

        TsType EvaluateSimpleKeyType(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized)
            {
                expression = parenthesized.Expression;
            }

            if (expression is IdentifierExpressionSyntax identifier &&
                TryResolveSimpleValueType(identifier.Value, environment, out var simpleType))
            {
                return simpleType;
            }

            return EvaluateStandaloneComputedPropertyExpression(expression, environment);
        }

        static string GetObjectLiteralPropertyName(NameSyntax name)
        {
            var value = name.Value;
            return value.Length >= 2 && (value[0] == '\'' || value[0] == '"')
                ? value[1..^1]
                : value;
        }

        TsProperty CreateProperty(
            NameSyntax name,
            TsType type,
            bool isOptional,
            bool isReadonly,
            SyntaxNode? declaration = null)
        {
            var propertyName = GetObjectLiteralPropertyName(name);
            var key = TsPropertyKey.Named(propertyName);
            var isSymbolKey = false;
            TsType? symbolKeyType = null;
            if (name is ComputedPropertyNameSyntax computed)
            {
                var keyType = EvaluateSimpleKeyType(computed.Expression);
                key = ResolvePropertyKey(
                    name,
                    keyType,
                    propertyName,
                    out isSymbolKey,
                    out symbolKeyType);
            }

            return new TsProperty(
                propertyName,
                type,
                isOptional,
                isReadonly,
                DeclarationName: name is LiteralNameSyntax or ComputedPropertyNameSyntax ? name.Value : null,
                Declaration: declaration,
                IsObjectLiteralDirectProperty: true,
                IsSymbolKey: isSymbolKey,
                FirstDeclaration: declaration)
            {
                Key = key,
                SymbolKeyType = symbolKeyType,
            };
        }

        void SetProperty(TsProperty property)
        {
            var existingIndex = properties.FindIndex(existing => existing.Key == property.Key);
            if (existingIndex >= 0)
            {
                properties[existingIndex] = property;
            }
            else
            {
                properties.Add(property);
            }
        }

        void MergeSpreadProperty(TsProperty property)
        {
            var existingIndex = properties.FindIndex(existing => existing.Key == property.Key);
            if (existingIndex < 0)
            {
                properties.Add(property);
                return;
            }

            var existing = properties[existingIndex];
            var firstDeclaration = property.IsOptional
                ? existing.FirstDeclaration ?? existing.Declaration ?? property.FirstDeclaration ?? property.Declaration
                : property.FirstDeclaration ?? property.Declaration;
            properties[existingIndex] = property with
            {
                Type = property.IsOptional
                    ? new UnionType([existing.Type, property.Type])
                    : property.Type,
                IsOptional = existing.IsOptional && property.IsOptional,
                IsReadonly = existing.IsReadonly && property.IsReadonly,
                FirstDeclaration = firstDeclaration,
            };
        }

        foreach (var element in literal.Properties)
        {
            switch (element)
            {
                case PropertyAssignmentSyntax property:
                    SetProperty(CreateProperty(
                        property.Name,
                        WidenUniqueSymbolPropertyValue(
                            InferSimpleReturnExpressionType(property.Initializer, environment)),
                        false,
                        false,
                        property));
                    break;
                case ShorthandPropertyAssignmentSyntax shorthand:
                    var shorthandType = TryResolveSimpleValueType(shorthand.Name.Value, environment, out var simpleShorthandType)
                        ? simpleShorthandType
                        : PrimitiveType.Any;

                    shorthandType = WidenUniqueSymbolPropertyValue(shorthandType);

                    SetProperty(CreateProperty(
                        shorthand.Name,
                        shorthandType,
                        false,
                        false,
                        shorthand));
                    break;
                case MethodDeclarationSyntax method:
                    var methodEnvironment = CreateMethodEnvironment(environment, method.TypeParameters);
                    var methodParameters = ResolveRuntimeParameters(
                        method.Parameters,
                        methodEnvironment,
                        reportUnusedRenames: method.Body is null,
                        out _);
                    var methodReturnType = method.ReturnType is not null
                        ? ResolveType(method.ReturnType, methodEnvironment)
                        : InferSimpleMethodReturnType(
                            method,
                            methodParameters,
                            methodEnvironment,
                            inferNeverForUnreachableEnd: true);
                    SetProperty(CreateProperty(
                        method.Name,
                        new FunctionType(
                            methodParameters,
                            methodReturnType,
                            GetObjectLiteralPropertyName(method.Name),
                            typeParameters: GetTypeParameters(methodEnvironment, method.TypeParameters)),
                        method.IsOptional,
                        false,
                        method));
                    break;
                case GetAccessorDeclarationSyntax getter:
                    var getterType = getter.ReturnType is not null
                        ? ResolveType(getter.ReturnType, environment)
                        : InferGetterReturnType(getter, environment, properties, []);
                    SetProperty(CreateProperty(
                        getter.Name,
                        getterType,
                        false,
                        true,
                        getter));
                    break;
                case SpreadAssignmentSyntax spread:
                    var spreadType = TypeRelations.Materialize(
                        InferSimpleReturnExpressionType(spread.Expression, environment));
                    if (spreadType is TypeParameterType)
                    {
                        (genericSpreadTypes ??= []).Add(spreadType);
                    }
                    else
                    {
                        var spreadProperties = new List<TsProperty>();
                        if (TryCollectSimpleObjectSpreadProperties(
                                spreadType,
                                spreadProperties,
                                new HashSet<TsType>(ReferenceEqualityComparer.Instance),
                                depth: 0))
                        {
                            foreach (var spreadProperty in spreadProperties)
                            {
                                MergeSpreadProperty(spreadProperty with { IsObjectLiteralDirectProperty = false });
                            }
                        }
                    }

                    break;
            }
        }

        TsType result = new ObjectType(null, () => properties)
        {
            OriginatesFromObjectLiteral = true,
        };
        if (genericSpreadTypes is not null)
        {
            // Match full object-literal inference: generic spreads cannot be enumerated, so
            // retain the parameter through an intersection with the explicit/spread object.
            result = new IntersectionType([result, .. genericSpreadTypes]);
        }

        return result;
    }

    // Provisional counterpart to full object-literal spread collection: concrete object and
    // intersection spreads contribute their own members, while generic spreads are retained
    // as intersections with the inferred literal shape.
    private bool TryCollectSimpleObjectSpreadProperties(
        TsType rawType,
        List<TsProperty> properties,
        HashSet<TsType> active,
        int depth) =>
        SpreadPropertyCollector.TryCollect(
            rawType,
            properties,
            UnionOrIntersectionPropertyResolver ?? _defaultUnionOrIntersectionPropertyResolver,
            IsSimpleSpreadableProperty,
            static _ => true,
            active: active,
            depth: depth,
            programContext: _programContext);

    // Mirrors Checker.Helpers IsSpreadableProperty (pinned typescript-go isSpreadableProperty).
    // Private and protected members, private identifiers, and class prototype
    // methods/accessors are not copied by an object spread.
    private static bool IsSimpleSpreadableProperty(TsProperty property)
    {
        if (property.CheckFlags.HasAny(CheckFlags.ContainsPrivate | CheckFlags.ContainsProtected) ||
            property.Declaration is PropertyDeclarationSyntax { Name: LiteralNameSyntax { Kind: SyntaxKind.PrivateIdentifier } } or
                MethodDeclarationSyntax { Name: LiteralNameSyntax { Kind: SyntaxKind.PrivateIdentifier } } or
                GetAccessorDeclarationSyntax { Name: LiteralNameSyntax { Kind: SyntaxKind.PrivateIdentifier } } or
                SetAccessorDeclarationSyntax { Name: LiteralNameSyntax { Kind: SyntaxKind.PrivateIdentifier } })
        {
            return false;
        }

        return property.Declaration is not (MethodDeclarationSyntax or GetAccessorDeclarationSyntax or SetAccessorDeclarationSyntax) ||
            !property.CheckFlags.HasAny(
                CheckFlags.ContainsPublic |
                CheckFlags.ContainsProtected |
                CheckFlags.ContainsPrivate |
                CheckFlags.ContainsStatic);
    }

    private bool TryResolveSimpleValueType(
        string name,
        IReadOnlyDictionary<string, TsType> environment,
        out TsType type)
    {
        if (environment.TryGetValue(name, out type!))
        {
            return true;
        }

        if (LookupLocalValue(name) is { } localValue)
        {
            type = localValue.IsTypeResolved || localValue is ImportedValueSymbol
                ? ResolveValueTypeForInference(localValue)
                : PrimitiveType.Any;
            return true;
        }

        if (_values.TryGetValue(name, out var valueSymbol))
        {
            type = ResolveValueTypeForInference(valueSymbol);
            return true;
        }

        if (_libraries is not null && _libraries.TryGetValue(name, out var libraryValue))
        {
            type = libraryValue.Type;
            return true;
        }

        type = PrimitiveType.Any;
        return false;
    }

    private TsType InferSimpleCallReturnType(CallExpressionSyntax call, IReadOnlyDictionary<string, TsType> environment)
    {
        TsType callee;
        if (call.Expression is IdentifierExpressionSyntax identifier)
        {
            if (!TryResolveSimpleValueType(identifier.Value, environment, out callee))
            {
                return PrimitiveType.Any;
            }
        }
        else
        {
            callee = InferSimpleReturnExpressionType(call.Expression, environment);
        }

        callee = TypeRelations.Materialize(callee);
        IReadOnlyList<FunctionType> signatures = callee switch
        {
            FunctionType function => [function],
            ObjectType { CallSignatures.Count: > 0 } callable => callable.CallSignatures,
            _ => [],
        };
        if (signatures.Count == 0)
        {
            return PrimitiveType.Any;
        }

        var explicitTypeArguments = call.TypeArguments
            .Select(typeArgument => ResolveType(typeArgument, environment))
            .ToArray();
        var argumentTypes = new TsType[call.Arguments.Count];
        for (var i = 0; i < argumentTypes.Length; i++)
        {
            var argument = call.Arguments[i];
            if (argument is SpreadElementSyntax spread)
            {
                var spreadType = TypeRelations.Materialize(
                    InferSimpleReturnExpressionType(spread.Expression, environment));
                argumentTypes[i] = spreadType is ArrayType spreadArray
                    ? spreadArray.ElementType
                    : PrimitiveType.Any;
            }
            else
            {
                argumentTypes[i] = InferSimpleReturnExpressionType(argument, environment);
            }
        }

        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go resolveCallExpression chooses the first applicable
        // overload and instantiates its type parameters from explicit arguments, parameter
        // inference, declared defaults, and finally constraints. Returning the final overload's
        // uninstantiated ReturnType leaked captures such as Array.from<T, U>'s U[] into
        // function symbols resolved before their bodies are checked.
        TsType? fallbackReturn = null;
        foreach (var signature in signatures)
        {
            if (!AcceptsSimpleConstructArgumentCount(signature.Parameters, argumentTypes.Length) ||
                !TryBuildSimpleCallMapping(
                    signature,
                    explicitTypeArguments,
                    argumentTypes,
                    out var mapping))
            {
                continue;
            }

            var returnType = SubstituteSimpleType(signature.ReturnType, mapping);
            if (IsSimpleSignatureApplicable(signature, mapping, argumentTypes))
            {
                return returnType;
            }

            fallbackReturn = returnType;
        }

        return fallbackReturn ?? PrimitiveType.Any;
    }

    private static bool TryBuildSimpleCallMapping(
        FunctionType signature,
        IReadOnlyList<TsType> explicitTypeArguments,
        IReadOnlyList<TsType> argumentTypes,
        out Dictionary<object, TsType> mapping)
    {
        var typeParameters = signature.TypeParameters;
        var requiredTypeArguments = 0;
        for (var i = 0; i < typeParameters.Count; i++)
        {
            if (typeParameters[i].DefaultType is null &&
                typeParameters[i].Identity is not TypeParameterSyntax { Default: not null })
            {
                requiredTypeArguments = i + 1;
            }
        }

        if (explicitTypeArguments.Count > typeParameters.Count ||
            explicitTypeArguments.Count > 0 && explicitTypeArguments.Count < requiredTypeArguments)
        {
            mapping = [];
            return false;
        }

        mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < explicitTypeArguments.Count; i++)
        {
            mapping[typeParameters[i].Identity] = explicitTypeArguments[i];
        }

        if (explicitTypeArguments.Count > 0)
        {
            // Provenance: pinned typescript-go checker.go fillMissingTypeArguments.
            for (var i = explicitTypeArguments.Count; i < typeParameters.Count; i++)
            {
                var parameter = typeParameters[i];
                var fallback = parameter.DefaultType ?? PrimitiveType.Unknown;
                mapping[parameter.Identity] = fallback is PrimitiveType
                    ? fallback
                    : SubstituteSimpleType(fallback, mapping);
            }
        }

        if (typeParameters.Count == 0)
        {
            return true;
        }

        var targetIdentities = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var parameter in typeParameters)
        {
            targetIdentities.Add(parameter.Identity);
        }

        var candidates = new Dictionary<object, List<TsType>>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < signature.Parameters.Count && i < argumentTypes.Count; i++)
        {
            var parameter = signature.Parameters[i];
            if (parameter.IsRest && parameter.Type is ArrayType restArray)
            {
                for (var argumentIndex = i; argumentIndex < argumentTypes.Count; argumentIndex++)
                {
                    InferSimpleTypeArgumentCandidates(
                        restArray.ElementType,
                        argumentTypes[argumentIndex],
                        typeParameters,
                        targetIdentities,
                        mapping,
                        candidates,
                        new HashSet<TsType>(ReferenceEqualityComparer.Instance),
                        0);
                }

                break;
            }

            InferSimpleTypeArgumentCandidates(
                parameter.Type,
                argumentTypes[i],
                typeParameters,
                targetIdentities,
                mapping,
                candidates,
                new HashSet<TsType>(ReferenceEqualityComparer.Instance),
                0);
        }

        for (var i = 0; i < typeParameters.Count; i++)
        {
            var parameter = typeParameters[i];
            if (mapping.ContainsKey(parameter.Identity))
            {
                continue;
            }

            if (candidates.TryGetValue(parameter.Identity, out var values) && values.Count > 0)
            {
                mapping[parameter.Identity] = MergeSimpleCandidates(values);
                continue;
            }

            if (parameter.DefaultType is { } declaredDefault)
            {
                mapping[parameter.Identity] = SubstituteSimpleType(declaredDefault, mapping);
                continue;
            }

            var constraint = parameter.ActualConstraint ?? parameter.Constraint;
            if (constraint is not null)
            {
                var substitutedConstraint = SubstituteSimpleType(constraint, mapping);
                mapping[parameter.Identity] = TypeRelations.MayContainUnmappedTypeParameter(
                    substitutedConstraint,
                    targetIdentities,
                    mapping,
                    new HashSet<TsType>(ReferenceEqualityComparer.Instance))
                    ? PrimitiveType.Any
                    : substitutedConstraint;
                continue;
            }

            mapping[parameter.Identity] = PrimitiveType.Any;
        }

        return true;
    }

    private static void InferSimpleTypeArgumentCandidates(
        TsType rawParameterType,
        TsType rawArgumentType,
        IReadOnlyList<TypeParameterType> typeParameters,
        HashSet<object> targetIdentities,
        IReadOnlyDictionary<object, TsType> fixedMapping,
        Dictionary<object, List<TsType>> candidates,
        HashSet<TsType> active,
        int depth)
    {
        if (depth > 24 || targetIdentities.Count == 0)
        {
            return;
        }

        if (!TypeRelations.MayContainUnmappedTypeParameter(
                rawParameterType,
                targetIdentities,
                fixedMapping,
                new HashSet<TsType>(ReferenceEqualityComparer.Instance)))
        {
            return;
        }

        var parameterType = TypeRelations.Materialize(rawParameterType);
        var argumentType = TypeRelations.Materialize(rawArgumentType);
        if (parameterType is TypeParameterType direct)
        {
            if (targetIdentities.Contains(direct.Identity))
            {
                AddSimpleTypeArgumentCandidate(
                    direct,
                    argumentType,
                    typeParameters,
                    targetIdentities,
                    fixedMapping,
                    candidates);
            }

            return;
        }

        if (argumentType.IsAny || argumentType is ErrorType)
        {
            foreach (var target in typeParameters)
            {
                if (fixedMapping.ContainsKey(target.Identity))
                {
                    continue;
                }

                var singleTarget = new HashSet<object>(ReferenceEqualityComparer.Instance) { target.Identity };
                if (TypeRelations.MayContainUnmappedTypeParameter(
                        parameterType,
                        singleTarget,
                        fixedMapping,
                        new HashSet<TsType>(ReferenceEqualityComparer.Instance)))
                {
                    AddSimpleTypeArgumentCandidate(
                        target,
                        argumentType,
                        typeParameters,
                        targetIdentities,
                        fixedMapping,
                        candidates);
                }
            }

            return;
        }

        if (parameterType is UnionType parameterUnion)
        {
            foreach (var member in parameterUnion.Types)
            {
                InferSimpleTypeArgumentCandidates(
                    member,
                    argumentType,
                    typeParameters,
                    targetIdentities,
                    fixedMapping,
                    candidates,
                    active,
                    depth + 1);
            }

            return;
        }

        if (argumentType is UnionType argumentUnion)
        {
            foreach (var member in argumentUnion.Types)
            {
                if (member is PrimitiveType { DisplayName: "null" or "undefined" })
                {
                    continue;
                }

                InferSimpleTypeArgumentCandidates(
                    parameterType,
                    member,
                    typeParameters,
                    targetIdentities,
                    fixedMapping,
                    candidates,
                    active,
                    depth + 1);
            }

            return;
        }

        if (!active.Add(parameterType))
        {
            return;
        }

        try
        {
            switch (parameterType)
            {
                case ArrayType parameterArray when argumentType is ArrayType argumentArray:
                    InferSimpleTypeArgumentCandidates(
                        parameterArray.ElementType,
                        argumentArray.ElementType,
                        typeParameters,
                        targetIdentities,
                        fixedMapping,
                        candidates,
                        active,
                        depth + 1);
                    break;
                case ArrayType parameterArray when argumentType is TupleType argumentTuple:
                    foreach (var element in argumentTuple.ElementTypes)
                    {
                        InferSimpleTypeArgumentCandidates(
                            parameterArray.ElementType,
                            element,
                            typeParameters,
                            targetIdentities,
                            fixedMapping,
                            candidates,
                            active,
                            depth + 1);
                    }

                    break;
                case TupleType parameterTuple when argumentType is TupleType argumentTuple:
                    for (var i = 0; i < parameterTuple.ElementTypes.Count && i < argumentTuple.ElementTypes.Count; i++)
                    {
                        InferSimpleTypeArgumentCandidates(
                            parameterTuple.ElementTypes[i],
                            argumentTuple.ElementTypes[i],
                            typeParameters,
                            targetIdentities,
                            fixedMapping,
                            candidates,
                            active,
                            depth + 1);
                    }

                    break;
                case FunctionType parameterFunction when argumentType is FunctionType argumentFunction:
                    InferSimpleTypeArgumentCandidates(
                        parameterFunction.ReturnType,
                        argumentFunction.ReturnType,
                        typeParameters,
                        targetIdentities,
                        fixedMapping,
                        candidates,
                        active,
                        depth + 1);
                    for (var i = 0; i < parameterFunction.Parameters.Count && i < argumentFunction.Parameters.Count; i++)
                    {
                        InferSimpleTypeArgumentCandidates(
                            parameterFunction.Parameters[i].Type,
                            argumentFunction.Parameters[i].Type,
                            typeParameters,
                            targetIdentities,
                            fixedMapping,
                            candidates,
                            active,
                            depth + 1);
                    }

                    break;
                case ObjectType parameterObject when argumentType is ObjectType argumentObject:
                    if (parameterObject.GenericSymbol is { } parameterGeneric &&
                        ReferenceEquals(parameterGeneric, argumentObject.GenericSymbol) &&
                        parameterObject.GenericArguments is { Count: > 0 } parameterArguments &&
                        argumentObject.GenericArguments is { Count: > 0 } argumentArguments &&
                        parameterArguments.Count == argumentArguments.Count)
                    {
                        for (var i = 0; i < parameterArguments.Count; i++)
                        {
                            InferSimpleTypeArgumentCandidates(
                                parameterArguments[i],
                                argumentArguments[i],
                                typeParameters,
                                targetIdentities,
                                fixedMapping,
                                candidates,
                                active,
                                depth + 1);
                        }

                        break;
                    }

                    foreach (var property in parameterObject.Properties)
                    {
                        var argumentProperty = argumentObject.Properties.FirstOrDefault(
                            candidate => candidate.Name == property.Name);
                        if (argumentProperty is not null)
                        {
                            InferSimpleTypeArgumentCandidates(
                                property.Type,
                                argumentProperty.Type,
                                typeParameters,
                                targetIdentities,
                                fixedMapping,
                                candidates,
                                active,
                                depth + 1);
                        }
                    }

                    foreach (var indexSignature in parameterObject.IndexSignatures)
                    {
                        if (argumentObject.GetIndexValueType(indexSignature.KeyType) is { } argumentValue)
                        {
                            InferSimpleTypeArgumentCandidates(
                                indexSignature.ValueType,
                                argumentValue,
                                typeParameters,
                                targetIdentities,
                                fixedMapping,
                                candidates,
                                active,
                                depth + 1);
                        }
                    }

                    if (parameterObject.IndexValueType is { } legacyIndexValue &&
                        argumentObject.GetIndexValueType(PrimitiveType.String) is { } legacyArgumentValue)
                    {
                        InferSimpleTypeArgumentCandidates(
                            legacyIndexValue,
                            legacyArgumentValue,
                            typeParameters,
                            targetIdentities,
                            fixedMapping,
                            candidates,
                            active,
                            depth + 1);
                    }

                    break;
                case ObjectType parameterObject when argumentType is ArrayType argumentArray:
                    if (parameterObject.GetIndexValueType(PrimitiveType.Number) is { } arrayLikeValue)
                    {
                        InferSimpleTypeArgumentCandidates(
                            arrayLikeValue,
                            argumentArray.ElementType,
                            typeParameters,
                            targetIdentities,
                            fixedMapping,
                            candidates,
                            active,
                            depth + 1);
                    }

                    break;
                case ObjectType parameterObject when argumentType is TupleType argumentTuple:
                    if (parameterObject.GetIndexValueType(PrimitiveType.Number) is { } tupleLikeValue)
                    {
                        foreach (var element in argumentTuple.ElementTypes)
                        {
                            InferSimpleTypeArgumentCandidates(
                                tupleLikeValue,
                                element,
                                typeParameters,
                                targetIdentities,
                                fixedMapping,
                                candidates,
                                active,
                                depth + 1);
                        }
                    }

                    break;
            }
        }
        finally
        {
            active.Remove(parameterType);
        }
    }

    private static void AddSimpleTypeArgumentCandidate(
        TypeParameterType parameter,
        TsType argumentType,
        IReadOnlyList<TypeParameterType> typeParameters,
        HashSet<object> targetIdentities,
        IReadOnlyDictionary<object, TsType> mapping,
        Dictionary<object, List<TsType>> candidates)
    {
        if (mapping.ContainsKey(parameter.Identity) || !targetIdentities.Contains(parameter.Identity))
        {
            return;
        }

        if (argumentType is InferTypePlaceholder ||
            argumentType is TypeParameterType argumentParameter && targetIdentities.Contains(argumentParameter.Identity))
        {
            return;
        }

        if (!argumentType.IsAny && argumentType is not ErrorType && argumentType is not PrimitiveType { IsNever: true })
        {
            var constraint = parameter.ActualConstraint ?? parameter.Constraint;
            if (constraint is not null)
            {
                var substitutedConstraint = SubstituteSimpleType(constraint, mapping);
                if (!TypeRelations.MayContainUnmappedTypeParameter(
                        substitutedConstraint,
                        targetIdentities,
                        mapping,
                        new HashSet<TsType>(ReferenceEqualityComparer.Instance)) &&
                    !TypeRelations.IsAssignableTo(argumentType, substitutedConstraint) &&
                    !TypeRelations.AreIdentical(argumentType, substitutedConstraint))
                {
                    return;
                }
            }
        }

        if (!candidates.TryGetValue(parameter.Identity, out var values))
        {
            values = [];
            candidates[parameter.Identity] = values;
        }

        values.Add(argumentType);
    }

    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
    // internal/checker/inference.go getCommonSupertype / getSingleCommonSupertype /
    // literalTypesWithSameBaseType. Non-combining argument inference strips nullable
    // constituents from every candidate before selecting a common supertype (or a union
    // of literals sharing one base type), then restores the combined nullable flags.
    private static TsType MergeSimpleCandidates(IReadOnlyList<TsType> candidates)
    {
        var unique = new List<TsType>(candidates.Count);
        foreach (var rawCandidate in candidates)
        {
            var candidate = TypeRelations.Materialize(rawCandidate);
            if (candidate.IsAny || candidate is ErrorType)
            {
                // A union parameter can traverse a constituent that does not match the
                // argument's matching union member (for example IteratorResult<T, any>'s
                // return branch versus IteratorYieldResult<Element>), yielding a spurious
                // any candidate alongside the real inferred element type. Keep the any
                // fallback only when no specific candidate was inferred.
                continue;
            }

            if (!unique.Any(existing =>
                    ReferenceEquals(existing, candidate) || TypeRelations.AreIdentical(existing, candidate)))
            {
                unique.Add(candidate);
            }
        }

        if (unique.Count == 0)
        {
            return PrimitiveType.Any;
        }

        if (unique.Count == 1)
        {
            return unique[0];
        }

        var hasNull = false;
        var hasUndefined = false;
        foreach (var candidate in unique)
        {
            CollectSimpleNullableFlags(candidate, ref hasNull, ref hasUndefined);
        }

        var primary = new TsType[unique.Count];
        for (var i = 0; i < unique.Count; i++)
        {
            primary[i] = TypeRelations.StrictNullChecks
                ? RemoveSimpleNullish(unique[i])
                : unique[i];
        }

        TsType supertype;
        if (primary.All(static type => type.IsNever))
        {
            supertype = PrimitiveType.Never;
        }
        else if (SimpleLiteralTypesWithSameBaseType(primary))
        {
            supertype = UnionType.CreateFromResolvedTypes(primary);
        }
        else
        {
            supertype = FindSimpleCommonSupertype(primary);
        }

        if (!hasNull && !hasUndefined)
        {
            return supertype;
        }

        var nullable = new List<TsType>(3) { supertype };
        if (hasNull)
        {
            nullable.Add(PrimitiveType.Null);
        }

        if (hasUndefined)
        {
            nullable.Add(PrimitiveType.Undefined);
        }

        return UnionType.CreateFromResolvedTypes(nullable.ToArray());
    }

    private static void CollectSimpleNullableFlags(TsType rawType, ref bool hasNull, ref bool hasUndefined)
    {
        var type = TypeRelations.Materialize(rawType);
        switch (type)
        {
            case UnionType union:
                foreach (var member in union.Types)
                {
                    CollectSimpleNullableFlags(member, ref hasNull, ref hasUndefined);
                }

                break;
            case PrimitiveType { DisplayName: "null" }:
                hasNull = true;
                break;
            case PrimitiveType { DisplayName: "undefined" }:
                hasUndefined = true;
                break;
        }
    }

    private static TsType RemoveSimpleNullish(TsType rawType)
    {
        var type = TypeRelations.Materialize(rawType);
        if (type is UnionType union)
        {
            var kept = new List<TsType>(union.Types.Count);
            foreach (var member in union.Types)
            {
                var narrowed = RemoveSimpleNullish(member);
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

        if (type is PrimitiveType { DisplayName: "null" or "undefined" })
        {
            return PrimitiveType.Never;
        }

        return type;
    }

    private static TsType RemoveSimpleNullishForNonNullAssertion(TsType rawType)
    {
        var type = TypeRelations.Materialize(rawType);
        if (type is UnionType union)
        {
            var kept = new List<TsType>(union.Types.Count);
            foreach (var member in union.Types)
            {
                var narrowed = RemoveSimpleNullishForNonNullAssertion(member);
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

            var constraint = RemoveSimpleNullishForNonNullAssertion(parameter.Constraint);
            return constraint.IsNever
                ? PrimitiveType.Never
                : parameter.Narrow(constraint).WithNonNullAssertion();
        }

        return type;
    }

    private static bool SimpleLiteralTypesWithSameBaseType(IReadOnlyList<TsType> types)
    {
        PrimitiveType? commonBaseType = null;
        foreach (var rawType in types)
        {
            var type = TypeRelations.Materialize(rawType);
            if (type.IsNever)
            {
                continue;
            }

            if (type is not LiteralType literal)
            {
                return false;
            }

            if (commonBaseType is null)
            {
                commonBaseType = literal.BaseType;
                continue;
            }

            if (!ReferenceEquals(literal.BaseType, commonBaseType) &&
                !TypeRelations.AreIdentical(literal.BaseType, commonBaseType))
            {
                return false;
            }
        }

        return true;
    }

    private static TsType FindSimpleCommonSupertype(IReadOnlyList<TsType> types)
    {
        var candidate = FindLeftmostSimpleType(types, SimpleIsStrictSubtypeOf);
        if (types.All(type =>
                ReferenceEquals(type, candidate) ||
                TypeRelations.AreIdentical(type, candidate) ||
                SimpleIsStrictSubtypeOf(type, candidate)))
        {
            return candidate;
        }

        return FindLeftmostSimpleType(types, TypeRelations.IsAssignableTo);
    }

    private static TsType FindLeftmostSimpleType(IReadOnlyList<TsType> types, Func<TsType, TsType, bool> related)
    {
        TsType? candidate = null;
        foreach (var type in types)
        {
            if (candidate is null || related(candidate, type))
            {
                candidate = type;
            }
        }

        return candidate ?? PrimitiveType.Never;
    }

    private static bool SimpleIsStrictSubtypeOf(TsType source, TsType target) =>
        !ReferenceEquals(source, target) &&
        !TypeRelations.AreIdentical(source, target) &&
        TypeRelations.IsAssignableTo(source, target);

    private static bool IsSimpleSignatureApplicable(
        FunctionType signature,
        IReadOnlyDictionary<object, TsType> mapping,
        IReadOnlyList<TsType> argumentTypes)
    {
        for (var i = 0; i < argumentTypes.Count; i++)
        {
            TsType? rawTarget = i < signature.Parameters.Count
                ? signature.Parameters[i].IsRest && signature.Parameters[i].Type is ArrayType restArray
                    ? restArray.ElementType
                    : signature.Parameters[i].Type
                : signature.Parameters.Count > 0 && signature.Parameters[^1].IsRest
                    ? signature.Parameters[^1].Type is ArrayType trailingRest
                        ? trailingRest.ElementType
                        : signature.Parameters[^1].Type
                    : null;
            if (rawTarget is null)
            {
                return false;
            }

            var target = SubstituteSimpleType(rawTarget, mapping);
            var argument = TypeRelations.Materialize(argumentTypes[i]);
            if (argument.IsAny || argument is ErrorType || argument is PrimitiveType { IsNever: true })
            {
                continue;
            }

            if (!TypeRelations.IsAssignableTo(argument, target) &&
                !TypeRelations.AreIdentical(argument, target))
            {
                return false;
            }
        }

        return true;
    }

    private static TsType SubstituteSimpleType(TsType type, IReadOnlyDictionary<object, TsType> mapping) =>
        TypeRelations.Materialize(TypeSubstitutionHelpers.SubstituteIfAffected(type, mapping));

    private static TsType CombineSimpleUnionTypes(TsType left, TsType right)
    {
        left = TypeRelations.Materialize(left);
        right = TypeRelations.Materialize(right);
        if (ReferenceEquals(left, right) || TypeRelations.AreIdentical(left, right))
        {
            return left;
        }

        return UnionType.CreateFromResolvedTypes([left, right]);
    }

    private static TsType InferSimpleLogicalAndType(TsType left, TsType right)
    {
        if (!CanBeTruthySimple(left))
        {
            return left;
        }

        return CombineSimpleUnionTypes(ExtractDefinitelyFalsySimple(left), right);
    }

    private static TsType InferSimpleLogicalOrType(TsType left, TsType right)
    {
        if (!CanBeFalsySimple(left))
        {
            return left;
        }

        return CombineSimpleUnionTypes(
            RemoveSimpleNullishForNonNullAssertion(RemoveDefinitelyFalsySimple(left)),
            right);
    }

    private static TsType InferSimpleNullishCoalesceType(TsType left, TsType right)
    {
        if (!MayBeNullishSimple(left))
        {
            return left;
        }

        return CombineSimpleUnionTypes(RemoveSimpleNullishForNonNullAssertion(left), right);
    }

    private static bool CanBeTruthySimple(TsType rawType) =>
        TypeRelations.Materialize(rawType) switch
        {
            PrimitiveType { DisplayName: "null" or "undefined" or "void" or "never" } => false,
            LiteralType literal => !IsFalsySimpleLiteral(literal),
            UnionType union => union.Types.Any(CanBeTruthySimple),
            IntersectionType intersection => intersection.Types.All(CanBeTruthySimple),
            TypeParameterType { Constraint: { } constraint } => CanBeTruthySimple(constraint),
            TypeParameterType => true,
            _ => true,
        };

    private static bool CanBeFalsySimple(TsType rawType) =>
        TypeRelations.Materialize(rawType) switch
        {
            PrimitiveType { DisplayName: "string" or "number" or "bigint" or "boolean" or "any" or "unknown" } => true,
            PrimitiveType { DisplayName: "null" or "undefined" or "void" } => true,
            LiteralType literal => IsFalsySimpleLiteral(literal),
            UnionType union => union.Types.Any(CanBeFalsySimple),
            IntersectionType intersection => intersection.Types.All(CanBeFalsySimple),
            TypeParameterType { Constraint: { } constraint } => CanBeFalsySimple(constraint),
            TypeParameterType => true,
            _ => false,
        };

    private static bool MayBeNullishSimple(TsType rawType) =>
        TypeRelations.Materialize(rawType) switch
        {
            PrimitiveType { DisplayName: "null" or "undefined" or "void" or "any" or "unknown" } => true,
            UnionType union => union.Types.Any(MayBeNullishSimple),
            TypeParameterType { Constraint: { } constraint } => MayBeNullishSimple(constraint),
            TypeParameterType => true,
            _ => false,
        };

    private static TsType ExtractDefinitelyFalsySimple(TsType rawType)
    {
        var type = TypeRelations.Materialize(rawType);
        if (type is UnionType union)
        {
            var falsy = new List<TsType>(union.Types.Count);
            foreach (var member in union.Types)
            {
                var part = ExtractDefinitelyFalsySimple(member);
                if (!part.IsNever)
                {
                    falsy.Add(part);
                }
            }

            return falsy.Count == 0
                ? PrimitiveType.Never
                : UnionType.CreateFromResolvedTypes(falsy.ToArray());
        }

        return type switch
        {
            PrimitiveType { DisplayName: "string" or "number" or "bigint" or "boolean" or "null" or "undefined" or "void" or "any" or "unknown" } => type,
            LiteralType literal when IsFalsySimpleLiteral(literal) => literal.BaseType,
            TypeParameterType { Constraint: { } constraint } => ExtractDefinitelyFalsySimple(constraint),
            _ => PrimitiveType.Never,
        };
    }

    private static TsType RemoveDefinitelyFalsySimple(TsType rawType)
    {
        var type = TypeRelations.Materialize(rawType);
        if (type is UnionType union)
        {
            var kept = new List<TsType>(union.Types.Count);
            foreach (var member in union.Types)
            {
                var remaining = RemoveDefinitelyFalsySimple(member);
                if (!remaining.IsNever)
                {
                    kept.Add(remaining);
                }
            }

            return kept.Count switch
            {
                0 => PrimitiveType.Never,
                1 => kept[0],
                _ => UnionType.CreateFromResolvedTypes(kept.ToArray()),
            };
        }

        if (!CanBeTruthySimple(type))
        {
            return PrimitiveType.Never;
        }

        if (type is TypeParameterType { Constraint: { } constraint } parameter)
        {
            var remaining = RemoveDefinitelyFalsySimple(constraint);
            return remaining.IsNever ? PrimitiveType.Never : parameter;
        }

        return type;
    }

    private static bool IsFalsySimpleLiteral(LiteralType literal) =>
        literal.BaseType.DisplayName switch
        {
            "boolean" => literal.Value == "false",
            "number" => literal.Value is "0" or "0.0" or "-0",
            "bigint" => literal.Value is "0n" or "0",
            "string" => literal.Value is "\"\"" or "''",
            _ => false,
        };

    private TsType InferSimpleNewExpressionType(NewExpressionSyntax expression, IReadOnlyDictionary<string, TsType> environment)
    {
        var explicitTypeArguments = expression.TypeArguments
            .Select(typeArgument => ResolveType(typeArgument, environment))
            .ToArray();
        var callee = TypeRelations.Materialize(InferSimpleReturnExpressionType(expression.Expression, environment));
        if (callee is ObjectType { ConstructSignatures.Count: > 0 } constructable)
        {
            var signature = SelectSimpleConstructSignature(
                constructable.ConstructSignatures,
                explicitTypeArguments,
                expression.Arguments.Count);
            if (signature is not null &&
                TryInstantiateSimpleConstructor(signature, explicitTypeArguments, out var instanceType))
            {
                return instanceType;
            }
        }
        else if (callee is ConstructorType constructor &&
            TryInstantiateSimpleConstructor(constructor, explicitTypeArguments, out var instanceType))
        {
            return instanceType;
        }

        return PrimitiveType.Any;
    }

    private static ConstructorType? SelectSimpleConstructSignature(
        IReadOnlyList<ConstructorType> signatures,
        IReadOnlyList<TsType> explicitTypeArguments,
        int argumentCount)
    {
        foreach (var signature in signatures)
        {
            if (!AcceptsSimpleConstructArgumentCount(signature.Parameters, argumentCount))
            {
                continue;
            }

            if (explicitTypeArguments.Count == 0)
            {
                if (signature.TypeParameters.Count == 0)
                {
                    return signature;
                }

                continue;
            }

            if (signature.TypeParameters.Count == explicitTypeArguments.Count)
            {
                return signature;
            }
        }

        return null;
    }

    private static bool AcceptsSimpleConstructArgumentCount(IReadOnlyList<ParameterType> parameters, int argumentCount)
    {
        var hasRest = parameters.Count > 0 && parameters[^1].IsRest;
        var required = 0;
        foreach (var parameter in parameters)
        {
            if (!parameter.IsOptional && !parameter.IsRest)
            {
                required++;
            }
        }

        return argumentCount >= required && (hasRest || argumentCount <= parameters.Count);
    }

    private static bool TryInstantiateSimpleConstructor(
        ConstructorType constructor,
        IReadOnlyList<TsType> explicitTypeArguments,
        out TsType instanceType)
    {
        if (constructor.TypeParameters.Count == 0)
        {
            if (explicitTypeArguments.Count != 0)
            {
                instanceType = PrimitiveType.Any;
                return false;
            }

            instanceType = TypeRelations.Materialize(constructor.InstanceType);
            return true;
        }

        if (constructor.TypeParameters.Count != explicitTypeArguments.Count)
        {
            instanceType = PrimitiveType.Any;
            return false;
        }

        var mapper = CreateTypeParameterMapper(constructor.TypeParameters, explicitTypeArguments);
        instanceType = TypeRelations.Materialize(TypeRelations.Substitute(constructor.InstanceType, mapper));
        return true;
    }

    private static TsType InferSimplePropertyType(TsType type, string propertyName)
    {
        type = TypeRelations.Materialize(type);
        switch (type)
        {
            case ObjectType objectType:
                var property = objectType.Properties.FirstOrDefault(candidate => candidate.Name == propertyName);
                if (property is not null)
                {
                    return TypeRelations.AddOptionalPropertyUndefined(property.Type, property.IsOptional);
                }

                return objectType.GetIndexValueType(PrimitiveType.String) ?? PrimitiveType.Any;
            case ModuleNamespaceType namespaceType:
                var namespaceLookup = namespaceType.Target.Context.LookupExport(namespaceType.Target, propertyName);
                return namespaceLookup.Status == ExportLookupStatus.Found &&
                    namespaceLookup.Binding is
                    {
                        IsTypeOnly: false,
                        ValueSymbol: { } namespaceValue,
                        Owner: { } namespaceOwner,
                    }
                    ? ResolveLinkedValueType(namespaceOwner, namespaceValue)
                    : PrimitiveType.Any;
            case ArrayType or TupleType:
                return propertyName == "length" ? PrimitiveType.Number : PrimitiveType.Any;
            case PrimitiveType { DisplayName: "string" }:
                return propertyName == "length" ? PrimitiveType.Number : PrimitiveType.Any;
            case TypeParameterType { Constraint: not null } parameter:
                return InferSimplePropertyType(parameter.Constraint, propertyName);
            case LiteralType literal:
                return InferSimplePropertyType(literal.BaseType, propertyName);
            case UnionType union:
                var nonNullish = union.Types
                    .Where(static member => member is not PrimitiveType { DisplayName: "null" or "undefined" })
                    .ToArray();
                if (nonNullish.Length == 0)
                {
                    return PrimitiveType.Any;
                }

                var memberTypes = nonNullish
                    .Select(member => InferSimplePropertyType(member, propertyName))
                    .ToArray();
                if (memberTypes.Any(static member => member.IsAny))
                {
                    return PrimitiveType.Any;
                }

                return memberTypes.Length == 1
                    ? memberTypes[0]
                    : UnionType.CreateFromResolvedTypes(memberTypes);
            case IntersectionType intersection:
                var intersectionTypes = intersection.Types
                    .Select(member => InferSimplePropertyType(member, propertyName))
                    .Where(static member => !member.IsAny)
                    .ToArray();
                if (intersectionTypes.Length == 0)
                {
                    return PrimitiveType.Any;
                }

                return intersectionTypes.Length == 1
                    ? intersectionTypes[0]
                    : IntersectionType.CreateNormalized(intersectionTypes);
            default:
                return PrimitiveType.Any;
        }
    }

    private static bool IsStringLike(TsType type) =>
        TypeRelations.Materialize(type) is PrimitiveType { DisplayName: "string" } ||
        TypeRelations.Materialize(type) is LiteralType { BaseType.DisplayName: "string" } or TemplateLiteralType;

    private static IEnumerable<ReturnStatementSyntax> EnumerateReturnStatements(StatementSyntax statement)
    {
        switch (statement)
        {
            case ReturnStatementSyntax returnStatement:
                yield return returnStatement;
                break;
            case BlockSyntax block:
                foreach (var child in block.Statements)
                {
                    foreach (var nested in EnumerateReturnStatements(child))
                    {
                        yield return nested;
                    }
                }

                break;
            case IfStatementSyntax ifStatement:
                foreach (var nested in EnumerateReturnStatements(ifStatement.ThenStatement))
                {
                    yield return nested;
                }

                if (ifStatement.ElseStatement is not null)
                {
                    foreach (var nested in EnumerateReturnStatements(ifStatement.ElseStatement))
                    {
                        yield return nested;
                    }
                }

                break;
            case WhileStatementSyntax whileStatement:
                foreach (var nested in EnumerateReturnStatements(whileStatement.Statement))
                {
                    yield return nested;
                }

                break;
            case DoStatementSyntax doStatement:
                foreach (var nested in EnumerateReturnStatements(doStatement.Statement))
                {
                    yield return nested;
                }

                break;
            case ForStatementSyntax forStatement:
                foreach (var nested in EnumerateReturnStatements(forStatement.Statement))
                {
                    yield return nested;
                }

                break;
            case ForInStatementSyntax forInStatement:
                foreach (var nested in EnumerateReturnStatements(forInStatement.Statement))
                {
                    yield return nested;
                }

                break;
            case ForOfStatementSyntax forOfStatement:
                foreach (var nested in EnumerateReturnStatements(forOfStatement.Statement))
                {
                    yield return nested;
                }

                break;
            case SwitchStatementSyntax switchStatement:
                foreach (var clause in switchStatement.Clauses)
                {
                    foreach (var child in clause.Statements)
                    {
                        foreach (var nested in EnumerateReturnStatements(child))
                        {
                            yield return nested;
                        }
                    }
                }

                break;
            case TryStatementSyntax tryStatement:
                foreach (var nested in EnumerateReturnStatements(tryStatement.TryBlock))
                {
                    yield return nested;
                }

                if (tryStatement.CatchClause is { } catchClause)
                {
                    foreach (var nested in EnumerateReturnStatements(catchClause.Block))
                    {
                        yield return nested;
                    }
                }

                if (tryStatement.FinallyBlock is { } finallyBlock)
                {
                    foreach (var nested in EnumerateReturnStatements(finallyBlock))
                    {
                        yield return nested;
                    }
                }

                break;
            case LabeledStatementSyntax labeledStatement:
                foreach (var nested in EnumerateReturnStatements(labeledStatement.Statement))
                {
                    yield return nested;
                }

                break;
            case WithStatementSyntax withStatement:
                foreach (var nested in EnumerateReturnStatements(withStatement.Statement))
                {
                    yield return nested;
                }

                break;
        }
    }

    private static TsType InferSimpleInitializerType(ExpressionSyntax? initializer) => initializer?.Kind switch
    {
        SyntaxKind.NumericLiteralExpression => PrimitiveType.Number,
        SyntaxKind.StringLiteralExpression => PrimitiveType.String,
        SyntaxKind.TrueLiteralExpression or SyntaxKind.FalseLiteralExpression => PrimitiveType.Boolean,
        _ => PrimitiveType.Any,
    };

    private TsType InferSimpleMethodReturnType(
        MethodDeclarationSyntax method,
        IReadOnlyList<ParameterType> parameters,
        IReadOnlyDictionary<string, TsType> environment,
        bool inferNeverForUnreachableEnd)
    {
        if (method.Body is not { } body)
        {
            return PrimitiveType.Any;
        }

        var inferenceEnvironment = new Dictionary<string, TsType>(environment, StringComparer.Ordinal);
        foreach (var parameter in parameters)
        {
            inferenceEnvironment.TryAdd(parameter.Name, parameter.Type);
        }

        // Provenance: pinned typescript-go internal/checker/checker.go
        // getReturnTypeFromBody, checkAndAggregateReturnExpressionTypes, and
        // checkAndAggregateYieldOperandTypes. Method members need the same provisional
        // return/yield shape as other function-like declarations because class types are
        // resolved before Checker walks the bodies with full flow analysis.
        AddSimpleLocalVariableDeclarations(body, inferenceEnvironment);
        var returnTypes = new List<TsType>();
        var sawBareReturn = false;
        var sawUnresolvedReturn = false;
        var isAsync = (method.Modifiers & SyntaxModifiers.Async) != 0;
        foreach (var returnStatement in EnumerateReturnStatements(body))
        {
            if (returnStatement.Expression is not { } expression)
            {
                sawBareReturn = true;
                continue;
            }

            var returnType = InferSimpleReturnExpressionType(
                expression,
                inferenceEnvironment,
                preserveFreshLiterals: true);
            if (isAsync)
            {
                returnType = UnwrapSimpleAwaitedType(returnType);
            }

            if (returnType.IsAny)
            {
                sawUnresolvedReturn = true;
                continue;
            }

            returnTypes.Add(returnType);
        }

        var hasReturnWithoutExpression = sawBareReturn || SimpleMethodBlockCanCompleteNormally(body);
        var returnResult = sawUnresolvedReturn
            ? PrimitiveType.Any
            : SimpleMethodFinalizeReturnType(
                returnTypes,
                hasReturnWithoutExpression,
                inferNeverForUnreachableEnd);
        if (method.IsGenerator)
        {
            var yieldType = InferSimpleMethodYieldType(
                body,
                inferenceEnvironment,
                isAsync,
                out var nextType);
            return WrapGeneratorTypeForInference(yieldType, returnResult, isAsync, nextType);
        }

        return isAsync ? WrapPromiseTypeForInference(returnResult) : returnResult;
    }

    internal TsType InferSimpleMethodYieldType(
        BlockSyntax body,
        IReadOnlyDictionary<string, TsType> environment,
        bool isAsync,
        out TsType nextType)
    {
        TsType? inferred = null;
        List<TsType>? inferredNextTypes = null;
        foreach (var yieldExpression in EnumerateSimpleMethodYields(body))
        {
            TsType yieldType;
            if (yieldExpression.Expression is not { } expression)
            {
                yieldType = PrimitiveType.Undefined;
            }
            else if (yieldExpression.IsStar)
            {
                var operandType = InferSimpleReturnExpressionType(expression, environment);
                yieldType = InferSimpleYieldStarElementType(
                    operandType,
                    isAsync);
                var operandNext = InferSimpleYieldStarNextType(operandType, isAsync);
                if (operandNext is not PrimitiveType { DisplayName: "unknown" })
                {
                    (inferredNextTypes ??= []).Add(operandNext);
                }
            }
            else
            {
                yieldType = InferSimpleReturnExpressionType(
                    expression,
                    environment,
                    preserveFreshLiterals: true);
            }

            if (isAsync)
            {
                yieldType = UnwrapSimpleAwaitedType(yieldType);
            }

            if (yieldType.IsAny)
            {
                nextType = StackNextTypes(inferredNextTypes);
                return PrimitiveType.Any;
            }

            inferred = inferred is null ? yieldType : new UnionType([inferred, yieldType]);
        }

        nextType = StackNextTypes(inferredNextTypes);
        return inferred is null ? PrimitiveType.Never : WidenSimpleMethodReturnType(inferred);
    }

    private static TsType StackNextTypes(IReadOnlyList<TsType>? nextTypes)
    {
        if (nextTypes is not { Count: > 0 })
        {
            return PrimitiveType.Unknown;
        }

        return nextTypes.Count == 1
            ? nextTypes[0]
            : IntersectionType.CreateNormalized(nextTypes);
    }

    private static TsType SimpleMethodFinalizeReturnType(
        IReadOnlyList<TsType> returnTypes,
        bool hasReturnWithoutExpression,
        bool inferNeverForUnreachableEnd)
    {
        if (returnTypes.Count == 0)
        {
            return !hasReturnWithoutExpression && inferNeverForUnreachableEnd
                ? PrimitiveType.Never
                : PrimitiveType.Void;
        }

        var result = returnTypes.Count == 1 ? returnTypes[0] : new UnionType(returnTypes);
        if (TypeRelations.StrictNullChecks && hasReturnWithoutExpression)
        {
            result = new UnionType([result, PrimitiveType.Undefined]);
        }

        return WidenSimpleMethodReturnType(result);
    }

    private static TsType WidenSimpleMethodReturnType(TsType rawType) =>
        Checker.WidenInferredMethodReturnType(rawType);

    private static TsType InferSimpleYieldStarElementType(TsType rawType, bool isAsync)
    {
        var type = TypeRelations.Materialize(rawType);
        if (type is TypeParameterType { Constraint: not null } parameter)
        {
            return InferSimpleYieldStarElementType(parameter.Constraint, isAsync);
        }

        if (type is UnionType union)
        {
            var elements = new List<TsType>(union.Types.Count);
            foreach (var member in union.Types)
            {
                var element = InferSimpleYieldStarElementType(member, isAsync);
                if (element.IsAny)
                {
                    return PrimitiveType.Any;
                }

                elements.Add(element);
            }

            return elements.Count == 0
                ? PrimitiveType.Never
                : elements.Count == 1 ? elements[0] : new UnionType(elements);
        }

        if (isAsync && TryGetSimpleAsyncIterableElementType(type, out var asyncElementType))
        {
            return asyncElementType;
        }

        return Checker.TryGetIterableElementType(type, out var elementType)
            ? elementType
            : PrimitiveType.Any;
    }

    private static bool TryGetSimpleAsyncIterableElementType(
        TsType rawType,
        out TsType elementType,
        int depth = 0)
    {
        if (depth > 16)
        {
            elementType = PrimitiveType.Any;
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        if (type.IsAny)
        {
            elementType = PrimitiveType.Any;
            return true;
        }

        if (type is UnionType union)
        {
            var elements = new List<TsType>(union.Types.Count);
            foreach (var member in union.Types)
            {
                if (!TryGetSimpleAsyncIterableElementType(member, out var memberElement, depth + 1))
                {
                    elementType = PrimitiveType.Any;
                    return false;
                }

                elements.Add(memberElement);
            }

            elementType = elements.Count == 0
                ? PrimitiveType.Never
                : elements.Count == 1 ? elements[0] : new UnionType(elements);
            return true;
        }

        if (type is TypeParameterType { Constraint: not null } parameter)
        {
            return TryGetSimpleAsyncIterableElementType(parameter.Constraint, out elementType, depth + 1);
        }

        if (type is not ObjectType objectType)
        {
            elementType = PrimitiveType.Any;
            return false;
        }

        if (objectType.GenericSymbol is InterfaceSymbol
            {
                Name: "AsyncIterable" or "AsyncIterator" or "AsyncIteratorObject" or
                    "AsyncIterableIterator" or "AsyncGenerator",
            } &&
            TryGetSimpleGenericTypeArgument(objectType, 0, out elementType))
        {
            return true;
        }

        var iteratorProperty = objectType.Properties.FirstOrDefault(static property =>
            property.IsSymbolKey &&
            property.Name == "[Symbol.asyncIterator]" &&
            !property.IsOptional);
        if (iteratorProperty is null)
        {
            elementType = PrimitiveType.Any;
            return false;
        }

        return TryGetSimpleAsyncIteratorElementType(iteratorProperty.Type, out elementType, depth + 1);
    }

    private static bool TryGetSimpleAsyncIteratorElementType(
        TsType rawMethodType,
        out TsType elementType,
        int depth)
    {
        var methodType = TypeRelations.Materialize(rawMethodType);
        IReadOnlyList<FunctionType> signatures = methodType switch
        {
            FunctionType function => [function],
            ObjectType { CallSignatures.Count: > 0 } callable => callable.CallSignatures,
            _ => [],
        };
        var elements = new List<TsType>();
        foreach (var signature in signatures)
        {
            var returnType = UnwrapSimpleAwaitedType(signature.ReturnType);
            if (TryGetSimpleAsyncIteratorResultElementType(returnType, out var member, depth + 1))
            {
                elements.Add(member);
            }
        }

        if (elements.Count == 0)
        {
            elementType = PrimitiveType.Any;
            return false;
        }

        elementType = elements.Count == 1 ? elements[0] : new IntersectionType(elements);
        return true;
    }

    private static bool TryGetSimpleAsyncIteratorResultElementType(
        TsType rawType,
        out TsType elementType,
        int depth)
    {
        if (depth > 16)
        {
            elementType = PrimitiveType.Any;
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        if (type is not ObjectType objectType)
        {
            elementType = PrimitiveType.Any;
            return false;
        }

        if (objectType.GenericSymbol is InterfaceSymbol
            {
                Name: "AsyncIterator" or "AsyncIteratorObject" or "AsyncIterableIterator" or "AsyncGenerator",
            } &&
            TryGetSimpleGenericTypeArgument(objectType, 0, out elementType))
        {
            return true;
        }

        var nextProperty = objectType.Properties.FirstOrDefault(static property =>
            !property.IsSymbolKey && property.Name == "next" && !property.IsOptional);
        if (nextProperty is null)
        {
            elementType = PrimitiveType.Any;
            return false;
        }

        var nextType = TypeRelations.Materialize(nextProperty.Type);
        IReadOnlyList<FunctionType> nextSignatures = nextType switch
        {
            FunctionType function => [function],
            ObjectType { CallSignatures.Count: > 0 } callable => callable.CallSignatures,
            _ => [],
        };
        foreach (var signature in nextSignatures)
        {
            var resultType = UnwrapSimpleAwaitedType(signature.ReturnType);
            if (resultType is ObjectType resultObject &&
                resultObject.GetProperty("value") is { } valueProperty)
            {
                elementType = valueProperty.Type;
                return true;
            }
        }

        elementType = PrimitiveType.Any;
        return false;
    }

    private static TsType InferSimpleYieldStarNextType(TsType rawType, bool isAsync)
    {
        var type = TypeRelations.Materialize(rawType);
        if (type is TypeParameterType { Constraint: not null } parameter)
        {
            return InferSimpleYieldStarNextType(parameter.Constraint, isAsync);
        }

        if (type is UnionType union)
        {
            var nextTypes = new List<TsType>(union.Types.Count);
            foreach (var member in union.Types)
            {
                var memberNextType = InferSimpleYieldStarNextType(member, isAsync);
                if (memberNextType is not PrimitiveType { DisplayName: "unknown" })
                {
                    nextTypes.Add(memberNextType);
                }
            }

            return nextTypes.Count == 0
                ? PrimitiveType.Unknown
                : nextTypes.Count == 1
                    ? nextTypes[0]
                    : new UnionType(nextTypes);
        }

        if (type is ObjectType objectType)
        {
            TsType nextType;
            if (isAsync &&
                TryGetSimpleAsyncIteratorNextType(objectType, out nextType, depth: 0))
            {
                return nextType;
            }

            if (TryGetSimpleSyncIteratorNextType(objectType, out nextType, depth: 0))
            {
                return nextType;
            }
        }

        return PrimitiveType.Unknown;
    }

    private static bool TryGetSimpleSyncIteratorNextType(
        ObjectType objectType,
        out TsType nextType,
        int depth)
    {
        if (depth > 16)
        {
            nextType = PrimitiveType.Unknown;
            return false;
        }

        if (objectType.GenericSymbol is InterfaceSymbol
            {
                Name: "Generator" or "Iterator" or "IterableIterator" or "IteratorObject",
            } &&
            TryGetSimpleGenericTypeArgument(objectType, 2, out nextType))
        {
            return true;
        }

        var iteratorProperty = objectType.Properties.FirstOrDefault(static property =>
            property.IsSymbolKey &&
            property.Name == "[Symbol.iterator]" &&
            !property.IsOptional);
        if (iteratorProperty is null)
        {
            nextType = PrimitiveType.Unknown;
            return false;
        }

        var methodType = TypeRelations.Materialize(iteratorProperty.Type);
        IReadOnlyList<FunctionType> signatures = methodType switch
        {
            FunctionType function => [function],
            ObjectType { CallSignatures.Count: > 0 } callable => callable.CallSignatures,
            _ => [],
        };
        foreach (var signature in signatures)
        {
            var returnType = TypeRelations.Materialize(signature.ReturnType);
            if (returnType is ObjectType iteratorObject &&
                TryGetSimpleSyncIteratorNextType(iteratorObject, out nextType, depth + 1))
            {
                return true;
            }
        }

        nextType = PrimitiveType.Unknown;
        return false;
    }

    private static bool TryGetSimpleAsyncIteratorNextType(
        ObjectType objectType,
        out TsType nextType,
        int depth)
    {
        if (depth > 16)
        {
            nextType = PrimitiveType.Unknown;
            return false;
        }

        if (objectType.GenericSymbol is InterfaceSymbol
            {
                Name: "AsyncIterator" or "AsyncIteratorObject" or
                    "AsyncIterableIterator" or "AsyncGenerator",
            } &&
            TryGetSimpleGenericTypeArgument(objectType, 2, out nextType))
        {
            return true;
        }

        var iteratorProperty = objectType.Properties.FirstOrDefault(static property =>
            property.IsSymbolKey &&
            property.Name == "[Symbol.asyncIterator]" &&
            !property.IsOptional);
        if (iteratorProperty is null)
        {
            nextType = PrimitiveType.Unknown;
            return false;
        }

        var methodType = TypeRelations.Materialize(iteratorProperty.Type);
        IReadOnlyList<FunctionType> signatures = methodType switch
        {
            FunctionType function => [function],
            ObjectType { CallSignatures.Count: > 0 } callable => callable.CallSignatures,
            _ => [],
        };
        foreach (var signature in signatures)
        {
            var returnType = UnwrapSimpleAwaitedType(signature.ReturnType);
            if (returnType is ObjectType iteratorObject &&
                TryGetSimpleAsyncIteratorNextType(iteratorObject, out nextType, depth + 1))
            {
                return true;
            }
        }

        nextType = PrimitiveType.Unknown;
        return false;
    }

    private static TsType UnwrapSimpleAwaitedType(TsType rawType, int depth = 0)
    {
        if (depth > 32)
        {
            return TypeRelations.Materialize(rawType);
        }

        var type = TypeRelations.Materialize(rawType);
        if (type is UnionType union)
        {
            TsType[]? awaitedMembers = null;
            for (var i = 0; i < union.Types.Count; i++)
            {
                var member = union.Types[i];
                var awaited = UnwrapSimpleAwaitedType(member, depth + 1);
                if (!ReferenceEquals(awaited, member))
                {
                    awaitedMembers ??= union.Types.ToArray();
                    awaitedMembers[i] = awaited;
                }
            }

            return awaitedMembers is null ? type : new UnionType(awaitedMembers);
        }

        if (type is ObjectType promiseType &&
            promiseType.GenericSymbol is InterfaceSymbol { Name: "Promise" } &&
            TryGetSimpleGenericTypeArgument(promiseType, 0, out var promisedType))
        {
            return UnwrapSimpleAwaitedType(promisedType, depth + 1);
        }

        return type;
    }

    private static bool TryGetSimpleGenericTypeArgument(
        ObjectType objectType,
        int index,
        out TsType argument)
    {
        if (objectType.GenericArguments is { Count: > 0 } genericArguments &&
            index < genericArguments.Count)
        {
            argument = genericArguments[index];
            return true;
        }

        if (objectType.TypeArguments is { } typeArguments)
        {
            var arguments = TypeRelations.GetTypeArgumentValues(objectType, typeArguments);
            if (index < arguments.Count)
            {
                argument = arguments[index];
                return true;
            }
        }

        argument = PrimitiveType.Any;
        return false;
    }

    private static List<YieldExpressionSyntax> EnumerateSimpleMethodYields(BlockSyntax body)
    {
        var yields = new List<YieldExpressionSyntax>();
        var stack = new Stack<SyntaxNode>();
        stack.Push(body);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            switch (node)
            {
                case YieldExpressionSyntax yieldExpression:
                    yields.Add(yieldExpression);
                    if (yieldExpression.Expression is not null)
                    {
                        stack.Push(yieldExpression.Expression);
                    }

                    break;
                case TypeSyntax or FunctionDeclarationSyntax or FunctionExpressionSyntax or
                    ArrowFunctionSyntax or MethodDeclarationSyntax or ConstructorDeclarationSyntax or
                    GetAccessorDeclarationSyntax or SetAccessorDeclarationSyntax or
                    ClassDeclarationSyntax or ClassExpressionSyntax or ClassStaticBlockDeclarationSyntax:
                    break;
                default:
                    Checker.PushBinderChildren(stack, node);
                    break;
            }
        }

        return yields;
    }

    private static bool SimpleMethodBlockCanCompleteNormally(BlockSyntax block)
    {
        foreach (var statement in block.Statements)
        {
            if (!SimpleMethodStatementCanCompleteNormally(statement))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SimpleMethodStatementCanCompleteNormally(StatementSyntax statement)
    {
        switch (statement)
        {
            case ReturnStatementSyntax or ThrowStatementSyntax or BreakStatementSyntax or ContinueStatementSyntax:
                return false;
            case BlockSyntax block:
                return SimpleMethodBlockCanCompleteNormally(block);
            case IfStatementSyntax ifStatement:
                var condition = SimpleMethodConstBoolean(ifStatement.Condition);
                if (condition == true)
                {
                    return SimpleMethodStatementCanCompleteNormally(ifStatement.ThenStatement);
                }

                if (condition == false)
                {
                    return ifStatement.ElseStatement is null ||
                        SimpleMethodStatementCanCompleteNormally(ifStatement.ElseStatement);
                }

                return ifStatement.ElseStatement is null ||
                    SimpleMethodStatementCanCompleteNormally(ifStatement.ThenStatement) ||
                    SimpleMethodStatementCanCompleteNormally(ifStatement.ElseStatement);
            case WhileStatementSyntax whileStatement:
                return !SimpleMethodIsConstTrue(whileStatement.Condition) ||
                    SimpleMethodContainsLoopExit(whileStatement.Statement);
            case DoStatementSyntax doStatement:
                return SimpleMethodDoCanCompleteNormally(doStatement, targetLabel: null);
            case ForStatementSyntax forStatement:
                return !(forStatement.Condition is null || SimpleMethodIsConstTrue(forStatement.Condition)) ||
                    SimpleMethodContainsLoopExit(forStatement.Statement);
            case ForInStatementSyntax or ForOfStatementSyntax:
                return true;
            case SwitchStatementSyntax switchStatement:
                return SimpleMethodSwitchCanCompleteNormally(switchStatement);
            case TryStatementSyntax tryStatement:
                return SimpleMethodTryCanCompleteNormally(tryStatement);
            case LabeledStatementSyntax labeledStatement:
                if (labeledStatement.Statement is DoStatementSyntax labeledDo)
                {
                    return SimpleMethodDoCanCompleteNormally(
                            labeledDo,
                            labeledStatement.Label.Value) ||
                        SimpleMethodContainsLabeledBreak(
                            labeledStatement.Statement,
                            labeledStatement.Label.Value);
                }

                return SimpleMethodStatementCanCompleteNormally(labeledStatement.Statement) ||
                    SimpleMethodContainsLabeledBreak(labeledStatement.Statement, labeledStatement.Label.Value);
            case WithStatementSyntax withStatement:
                return SimpleMethodStatementCanCompleteNormally(withStatement.Statement);
            default:
                return true;
        }
    }

    private static bool SimpleMethodDoCanCompleteNormally(
        DoStatementSyntax doStatement,
        string? targetLabel)
    {
        if (SimpleMethodContainsLoopExit(doStatement.Statement))
        {
            return true;
        }

        if (SimpleMethodIsConstTrue(doStatement.Condition))
        {
            return false;
        }

        return SimpleMethodStatementCanCompleteNormally(doStatement.Statement) ||
            SimpleMethodContainsReachableContinue(
                doStatement.Statement,
                targetLabel,
                allowUnlabeledContinue: true);
    }

    private static bool SimpleMethodContainsLoopExit(StatementSyntax statement)
    {
        switch (statement)
        {
            case BreakStatementSyntax { Label: null }:
                return true;
            case BlockSyntax block:
                return SimpleMethodSequenceContainsLoopExit(block.Statements);
            case IfStatementSyntax ifStatement:
                return SimpleMethodContainsLoopExit(ifStatement.ThenStatement) ||
                    ifStatement.ElseStatement is not null && SimpleMethodContainsLoopExit(ifStatement.ElseStatement);
            case TryStatementSyntax tryStatement:
                return SimpleMethodContainsLoopExit(tryStatement.TryBlock) ||
                    tryStatement.CatchClause is not null && SimpleMethodContainsLoopExit(tryStatement.CatchClause.Block) ||
                    tryStatement.FinallyBlock is not null && SimpleMethodContainsLoopExit(tryStatement.FinallyBlock);
            case LabeledStatementSyntax labeledStatement:
                return SimpleMethodContainsLoopExit(labeledStatement.Statement);
            case WithStatementSyntax withStatement:
                return SimpleMethodContainsLoopExit(withStatement.Statement);
            default:
                return false;
        }
    }

    private static bool SimpleMethodSequenceContainsLoopExit(IReadOnlyList<StatementSyntax> statements)
    {
        foreach (var statement in statements)
        {
            if (SimpleMethodContainsLoopExit(statement))
            {
                return true;
            }

            if (!SimpleMethodStatementCanCompleteNormally(statement))
            {
                return false;
            }
        }

        return false;
    }

    private static bool SimpleMethodContainsReachableContinue(
        StatementSyntax statement,
        string? targetLabel,
        bool allowUnlabeledContinue)
    {
        switch (statement)
        {
            case ContinueStatementSyntax continueStatement:
                return continueStatement.Label is null
                    ? allowUnlabeledContinue
                    : targetLabel is not null && continueStatement.Label.Value == targetLabel;
            case BlockSyntax block:
                return SimpleMethodSequenceContainsContinue(
                    block.Statements,
                    targetLabel,
                    allowUnlabeledContinue);
            case IfStatementSyntax ifStatement:
                var condition = SimpleMethodConstBoolean(ifStatement.Condition);
                if (condition == true)
                {
                    return SimpleMethodContainsReachableContinue(
                        ifStatement.ThenStatement,
                        targetLabel,
                        allowUnlabeledContinue);
                }

                if (condition == false)
                {
                    return ifStatement.ElseStatement is not null &&
                        SimpleMethodContainsReachableContinue(
                            ifStatement.ElseStatement,
                            targetLabel,
                            allowUnlabeledContinue);
                }

                return SimpleMethodContainsReachableContinue(
                        ifStatement.ThenStatement,
                        targetLabel,
                        allowUnlabeledContinue) ||
                    ifStatement.ElseStatement is not null &&
                    SimpleMethodContainsReachableContinue(
                        ifStatement.ElseStatement,
                        targetLabel,
                        allowUnlabeledContinue);
            case TryStatementSyntax tryStatement:
                return SimpleMethodContainsReachableContinue(
                        tryStatement.TryBlock,
                        targetLabel,
                        allowUnlabeledContinue) ||
                    tryStatement.CatchClause is not null &&
                    SimpleMethodContainsReachableContinue(
                        tryStatement.CatchClause.Block,
                        targetLabel,
                        allowUnlabeledContinue) ||
                    tryStatement.FinallyBlock is not null &&
                    SimpleMethodContainsReachableContinue(
                        tryStatement.FinallyBlock,
                        targetLabel,
                        allowUnlabeledContinue);
            case WhileStatementSyntax whileStatement:
                return SimpleMethodContainsReachableContinue(
                    whileStatement.Statement,
                    targetLabel,
                    allowUnlabeledContinue: false);
            case DoStatementSyntax doStatement:
                return SimpleMethodContainsReachableContinue(
                    doStatement.Statement,
                    targetLabel,
                    allowUnlabeledContinue: false);
            case ForStatementSyntax forStatement:
                return SimpleMethodContainsReachableContinue(
                    forStatement.Statement,
                    targetLabel,
                    allowUnlabeledContinue: false);
            case ForInStatementSyntax forInStatement:
                return SimpleMethodContainsReachableContinue(
                    forInStatement.Statement,
                    targetLabel,
                    allowUnlabeledContinue: false);
            case ForOfStatementSyntax forOfStatement:
                return SimpleMethodContainsReachableContinue(
                    forOfStatement.Statement,
                    targetLabel,
                    allowUnlabeledContinue: false);
            case SwitchStatementSyntax switchStatement:
                return switchStatement.CaseBlock.Clauses.Any(clause =>
                    SimpleMethodSequenceContainsContinue(
                        clause.Statements,
                        targetLabel,
                        allowUnlabeledContinue: false));
            case LabeledStatementSyntax labeledStatement:
                return SimpleMethodContainsReachableContinue(
                    labeledStatement.Statement,
                    targetLabel,
                    allowUnlabeledContinue);
            case WithStatementSyntax withStatement:
                return SimpleMethodContainsReachableContinue(
                    withStatement.Statement,
                    targetLabel,
                    allowUnlabeledContinue);
            default:
                return false;
        }
    }

    private static bool SimpleMethodSequenceContainsContinue(
        IReadOnlyList<StatementSyntax> statements,
        string? targetLabel,
        bool allowUnlabeledContinue)
    {
        foreach (var statement in statements)
        {
            if (SimpleMethodContainsReachableContinue(
                    statement,
                    targetLabel,
                    allowUnlabeledContinue))
            {
                return true;
            }

            if (!SimpleMethodStatementCanCompleteNormally(statement))
            {
                return false;
            }
        }

        return false;
    }

    private static bool SimpleMethodContainsLabeledBreak(StatementSyntax statement, string label)
    {
        switch (statement)
        {
            case BreakStatementSyntax { Label.Value: var breakLabel } when breakLabel == label:
                return true;
            case BlockSyntax block:
                return SimpleMethodSequenceContainsLabeledBreak(block.Statements, label);
            case IfStatementSyntax ifStatement:
                return SimpleMethodContainsLabeledBreak(ifStatement.ThenStatement, label) ||
                    ifStatement.ElseStatement is not null && SimpleMethodContainsLabeledBreak(ifStatement.ElseStatement, label);
            case WhileStatementSyntax whileStatement:
                return SimpleMethodContainsLabeledBreak(whileStatement.Statement, label);
            case DoStatementSyntax doStatement:
                return SimpleMethodContainsLabeledBreak(doStatement.Statement, label);
            case ForStatementSyntax forStatement:
                return SimpleMethodContainsLabeledBreak(forStatement.Statement, label);
            case ForInStatementSyntax forInStatement:
                return SimpleMethodContainsLabeledBreak(forInStatement.Statement, label);
            case ForOfStatementSyntax forOfStatement:
                return SimpleMethodContainsLabeledBreak(forOfStatement.Statement, label);
            case SwitchStatementSyntax switchStatement:
                return switchStatement.CaseBlock.Clauses.Any(clause =>
                    clause.Statements.Any(child => SimpleMethodContainsLabeledBreak(child, label)));
            case TryStatementSyntax tryStatement:
                return SimpleMethodContainsLabeledBreak(tryStatement.TryBlock, label) ||
                    tryStatement.CatchClause is not null && SimpleMethodContainsLabeledBreak(tryStatement.CatchClause.Block, label) ||
                    tryStatement.FinallyBlock is not null && SimpleMethodContainsLabeledBreak(tryStatement.FinallyBlock, label);
            case LabeledStatementSyntax labeledStatement:
                return SimpleMethodContainsLabeledBreak(labeledStatement.Statement, label);
            case WithStatementSyntax withStatement:
                return SimpleMethodContainsLabeledBreak(withStatement.Statement, label);
            default:
                return false;
        }
    }

    private static bool SimpleMethodSequenceContainsLabeledBreak(
        IReadOnlyList<StatementSyntax> statements,
        string label)
    {
        foreach (var statement in statements)
        {
            if (SimpleMethodContainsLabeledBreak(statement, label))
            {
                return true;
            }

            if (!SimpleMethodStatementCanCompleteNormally(statement))
            {
                return false;
            }
        }

        return false;
    }

    private static bool SimpleMethodSwitchCanCompleteNormally(SwitchStatementSyntax switchStatement)
    {
        var clauses = switchStatement.CaseBlock.Clauses;
        if (!clauses.Any(static clause => clause is DefaultClauseSyntax))
        {
            return true;
        }

        var canExitFromClause = new bool[clauses.Count];
        for (var i = clauses.Count - 1; i >= 0; i--)
        {
            var statements = clauses[i].Statements;
            if (SimpleMethodSequenceContainsSwitchBreak(statements))
            {
                canExitFromClause[i] = true;
                continue;
            }

            var fallsThrough = SimpleMethodSequenceCanCompleteNormally(statements);
            canExitFromClause[i] = fallsThrough && (i == clauses.Count - 1 || canExitFromClause[i + 1]);
        }

        return canExitFromClause.Any(static value => value);
    }

    private static bool SimpleMethodSequenceCanCompleteNormally(IReadOnlyList<StatementSyntax> statements)
    {
        foreach (var statement in statements)
        {
            if (!SimpleMethodStatementCanCompleteNormally(statement))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SimpleMethodSequenceContainsSwitchBreak(IReadOnlyList<StatementSyntax> statements)
    {
        foreach (var statement in statements)
        {
            if (SimpleMethodContainsSwitchBreak(statement))
            {
                return true;
            }

            if (!SimpleMethodStatementCanCompleteNormally(statement))
            {
                return false;
            }
        }

        return false;
    }

    private static bool SimpleMethodContainsSwitchBreak(StatementSyntax statement)
    {
        switch (statement)
        {
            case BreakStatementSyntax { Label: null }:
                return true;
            case BlockSyntax block:
                return SimpleMethodSequenceContainsSwitchBreak(block.Statements);
            case IfStatementSyntax ifStatement:
                return SimpleMethodContainsSwitchBreak(ifStatement.ThenStatement) ||
                    ifStatement.ElseStatement is not null && SimpleMethodContainsSwitchBreak(ifStatement.ElseStatement);
            case TryStatementSyntax tryStatement:
                return SimpleMethodContainsSwitchBreak(tryStatement.TryBlock) ||
                    tryStatement.CatchClause is not null && SimpleMethodContainsSwitchBreak(tryStatement.CatchClause.Block) ||
                    tryStatement.FinallyBlock is not null && SimpleMethodContainsSwitchBreak(tryStatement.FinallyBlock);
            case LabeledStatementSyntax labeledStatement:
                return SimpleMethodContainsSwitchBreak(labeledStatement.Statement);
            case WithStatementSyntax withStatement:
                return SimpleMethodContainsSwitchBreak(withStatement.Statement);
            default:
                return false;
        }
    }

    private static bool SimpleMethodTryCanCompleteNormally(TryStatementSyntax tryStatement)
    {
        if (tryStatement.FinallyBlock is { } finallyBlock &&
            !SimpleMethodBlockCanCompleteNormally(finallyBlock))
        {
            return false;
        }

        var tryCanComplete = SimpleMethodBlockCanCompleteNormally(tryStatement.TryBlock);
        if (tryStatement.CatchClause is not { } catchClause)
        {
            return tryCanComplete;
        }

        // Pinned flow analysis keeps the catch edge in the normal flow graph even when the
        // try body's final statement returns; an empty catch therefore permits fallthrough.
        return tryCanComplete || SimpleMethodBlockCanCompleteNormally(catchClause.Block);
    }

    private static bool? SimpleMethodConstBoolean(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression is LiteralExpressionSyntax literal
            ? literal.Kind switch
            {
                SyntaxKind.TrueLiteralExpression => true,
                SyntaxKind.FalseLiteralExpression => false,
                _ => null,
            }
            : null;
    }

    private static bool SimpleMethodIsConstTrue(ExpressionSyntax expression) =>
        SimpleMethodConstBoolean(expression) == true;

    private TsType WrapPromiseTypeForInference(TsType returnType) =>
        _libraries is not null &&
        _libraries.TryGetType("Promise", out var promiseType) &&
        promiseType is InterfaceSymbol promiseInterface
            ? promiseInterface.Instantiate([returnType])
            : new ObjectType($"Promise<{returnType.DisplayName}>");

    private TsType WrapGeneratorTypeForInference(
        TsType yieldType,
        TsType returnType,
        bool isAsync,
        TsType? nextType = null)
    {
        var generatorName = isAsync ? "AsyncGenerator" : "Generator";
        var resolvedNextType = nextType ?? PrimitiveType.Unknown;
        return _libraries is not null &&
            _libraries.TryGetType(generatorName, out var generatorType) &&
            generatorType is InterfaceSymbol generatorInterface
                ? generatorInterface.Instantiate([yieldType, returnType, resolvedNextType])
                : new ObjectType($"{generatorName}<{yieldType.DisplayName}, {returnType.DisplayName}, {resolvedNextType.DisplayName}>");
    }

    private bool TryApplySimpleNullishGuardAssignment(
        IfStatementSyntax ifStatement,
        Dictionary<string, TsType> environment)
    {
        var conditionExpression = ifStatement.Condition;
        while (conditionExpression is ParenthesizedExpressionSyntax parenthesized)
        {
            conditionExpression = parenthesized.Expression;
        }

        if (conditionExpression is PrefixUnaryExpressionSyntax
            {
                OperatorToken: SyntaxKind.ExclamationToken,
                Operand: PropertyAccessExpressionSyntax
                {
                    Expression: ThisExpressionSyntax,
                    Name: IdentifierNameSyntax memberName,
                },
            } &&
            TryFindSimpleMemberAssignmentType(
                ifStatement.ThenStatement,
                memberName.Value,
                environment,
                out var memberAssigned) &&
            !memberAssigned.IsAny)
        {
            var currentMember = environment.TryGetValue("this", out var thisType)
                ? InferSimplePropertyType(TypeRelations.Materialize(thisType), memberName.Value)
                : PrimitiveType.Any;
            var nonNullishMember = RemoveSimpleNullish(currentMember);
            var narrowedMember = nonNullishMember is PrimitiveType { IsNever: true }
                ? memberAssigned
                : CombineSimpleUnionTypes(nonNullishMember, memberAssigned);
            environment[GetSimpleThisMemberEnvironmentKey(memberName.Value)] = narrowedMember;
            return true;
        }

        if (conditionExpression is not BinaryExpressionSyntax
            {
                OperatorToken: SyntaxKind.EqualsEqualsEqualsToken or SyntaxKind.EqualsEqualsToken,
            } condition)
        {
            return false;
        }

        IdentifierExpressionSyntax? variable = condition.Left as IdentifierExpressionSyntax;
        var nullish = condition.Right;
        if (variable is null || !IsSimpleNullishExpression(nullish))
        {
            variable = condition.Right as IdentifierExpressionSyntax;
            nullish = condition.Left;
        }

        if (variable is null || !IsSimpleNullishExpression(nullish) ||
            !TryFindSimpleAssignmentType(ifStatement.ThenStatement, variable.Value, environment, out var assigned) ||
            assigned.IsAny)
        {
            return false;
        }

        if (environment.TryGetValue(variable.Value, out var current))
        {
            var nonNullish = RemoveSimpleNullish(current);
            environment[variable.Value] = nonNullish is PrimitiveType { IsNever: true }
                ? assigned
                : CombineSimpleUnionTypes(nonNullish, assigned);
        }
        else
        {
            environment[variable.Value] = assigned;
        }

        return true;
    }

    private static string GetSimpleThisMemberEnvironmentKey(string memberName) =>
        "\0this\0" + memberName;

    private bool TryFindSimpleMemberAssignmentType(
        StatementSyntax statement,
        string memberName,
        IReadOnlyDictionary<string, TsType> environment,
        out TsType assigned)
    {
        if (statement is BlockSyntax block)
        {
            foreach (var nested in block.Statements)
            {
                if (TryFindSimpleMemberAssignmentType(nested, memberName, environment, out assigned))
                {
                    return true;
                }
            }
        }
        else if (statement is ExpressionStatementSyntax expressionStatement)
        {
            return TryFindSimpleMemberAssignmentType(
                expressionStatement.Expression,
                memberName,
                environment,
                out assigned);
        }

        assigned = null!;
        return false;
    }

    private bool TryFindSimpleMemberAssignmentType(
        ExpressionSyntax expression,
        string memberName,
        IReadOnlyDictionary<string, TsType> environment,
        out TsType assigned)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        if (expression is AssignmentExpressionSyntax
            {
                Left: PropertyAccessExpressionSyntax
                {
                    Expression: ThisExpressionSyntax,
                    Name.Value: var assignedName,
                },
                OperatorToken: SyntaxKind.EqualsToken,
            } assignment &&
            assignedName == memberName)
        {
            assigned = InferSimpleReturnExpressionType(assignment.Right, environment);
            return true;
        }

        assigned = null!;
        return false;
    }

    private bool TryFindSimpleAssignmentType(
        StatementSyntax statement,
        string variableName,
        IReadOnlyDictionary<string, TsType> environment,
        out TsType assigned)
    {
        if (statement is BlockSyntax block)
        {
            foreach (var nested in block.Statements)
            {
                if (TryFindSimpleAssignmentType(nested, variableName, environment, out assigned))
                {
                    return true;
                }
            }
        }
        else if (statement is ExpressionStatementSyntax expressionStatement)
        {
            return TryFindSimpleAssignmentType(expressionStatement.Expression, variableName, environment, out assigned);
        }

        assigned = null!;
        return false;
    }

    private bool TryFindSimpleAssignmentType(
        ExpressionSyntax expression,
        string variableName,
        IReadOnlyDictionary<string, TsType> environment,
        out TsType assigned)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        if (expression is AssignmentExpressionSyntax
            {
                Left: IdentifierExpressionSyntax identifier,
                OperatorToken: SyntaxKind.EqualsToken,
            } assignment &&
            identifier.Value == variableName)
        {
            assigned = InferSimpleReturnExpressionType(assignment.Right, environment);
            return true;
        }

        if (expression is CallExpressionSyntax call)
        {
            foreach (var argument in call.Arguments)
            {
                if (TryFindSimpleAssignmentType(argument, variableName, environment, out assigned))
                {
                    return true;
                }
            }

            return TryFindSimpleAssignmentType(call.Expression, variableName, environment, out assigned);
        }

        if (expression is BinaryExpressionSyntax binary)
        {
            return TryFindSimpleAssignmentType(binary.Left, variableName, environment, out assigned) ||
                TryFindSimpleAssignmentType(binary.Right, variableName, environment, out assigned);
        }

        if (expression is AsExpressionSyntax assertion)
        {
            return TryFindSimpleAssignmentType(assertion.Expression, variableName, environment, out assigned);
        }

        if (expression is NonNullExpressionSyntax nonNull)
        {
            return TryFindSimpleAssignmentType(nonNull.Expression, variableName, environment, out assigned);
        }

        assigned = null!;
        return false;
    }

    private static bool IsSimpleNullishExpression(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax { Kind: SyntaxKind.NullLiteralExpression } ||
        expression is IdentifierExpressionSyntax { Value: "undefined" };

    private static TsType InferSimpleExpressionType(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal => literal.Kind switch
        {
            SyntaxKind.NumericLiteralExpression => PrimitiveType.Number,
            SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral => PrimitiveType.String,
            SyntaxKind.TrueLiteralExpression or SyntaxKind.FalseLiteralExpression => PrimitiveType.Boolean,
            SyntaxKind.NullLiteralExpression => PrimitiveType.Null,
            _ => PrimitiveType.Any,
        },
        PrefixUnaryExpressionSyntax { OperatorToken: SyntaxKind.PlusToken or SyntaxKind.MinusToken or SyntaxKind.TildeToken } => PrimitiveType.Number,
        BinaryExpressionSyntax binary when binary.OperatorToken is SyntaxKind.PlusToken or SyntaxKind.MinusToken or SyntaxKind.AsteriskToken or
            SyntaxKind.SlashToken or SyntaxKind.PercentToken or SyntaxKind.LessThanLessThanToken or SyntaxKind.GreaterThanGreaterThanToken or
            SyntaxKind.AmpersandToken or SyntaxKind.BarToken or SyntaxKind.CaretToken => PrimitiveType.Number,
        _ => PrimitiveType.Any,
    };

    public IReadOnlyList<TsProperty> ResolveInterfaceProperties(InterfaceDeclarationSyntax declaration, IReadOnlyDictionary<string, TsType>? suppliedArguments = null) =>
        ResolveInterfaceMembers(declaration, suppliedArguments).Properties;

    public IReadOnlyList<TsProperty> ResolveClassProperties(ClassDeclarationSyntax declaration, IReadOnlyDictionary<string, TsType>? suppliedArguments = null) =>
        ResolveClassMembers(declaration, suppliedArguments).Properties;

    public TsType? ResolveClassArrayElementType(ClassDeclarationSyntax declaration, IReadOnlyDictionary<string, TsType>? suppliedArguments = null)
    {
        using var programContextScope = SemanticProgramContext.Enter(_programContext);
        EnsureClassStaticMemberCache(declaration);
        var environment = CreateEnvironment(declaration.TypeParameters, suppliedArguments);
        return ResolveClassArrayElementTypeCore(declaration, environment);
    }

    internal TsType? ResolveInterfaceArrayElementType(InterfaceDeclarationSyntax declaration, IReadOnlyDictionary<string, TsType> environment)
    {
        using var programContextScope = SemanticProgramContext.Enter(_programContext);
        foreach (var extended in declaration.Extends)
        {
            if (extended is not TypeReferenceSyntax reference ||
                reference.TypeName.Value is not ("Array" or "ReadonlyArray"))
            {
                continue;
            }

            var resolved = ResolveInterfaceHeritageType(declaration, extended, environment);
            if (resolved is ArrayType arrayType)
            {
                return arrayType.ElementType;
            }

            if (resolved is ObjectType objectType && objectType.ArrayElementType is { } elementType)
            {
                return elementType;
            }
        }

        return null;
    }

    private TsType? ResolveClassArrayElementTypeCore(ClassDeclarationSyntax declaration, IReadOnlyDictionary<string, TsType> environment)
    {
        if (!_resolvingClassArrayElementTypes.Add(declaration))
        {
            return null;
        }

        try
        {
            foreach (var clause in declaration.HeritageClauses)
            {
                if (clause.Token != SyntaxKind.ExtendsKeyword)
                {
                    continue;
                }

                foreach (var heritage in clause.Types)
                {
                    // Resolving an arbitrary heritage reference can instantiate large conditional
                    // type arguments (for example ZodType<Map<Key["_output"], ...>>) just to learn
                    // whether the base is an Array. Inspect the class chain first and only resolve
                    // heritage types that can actually lead to Array/ReadonlyArray.
                    if (!HeritageCanReachArray(heritage, new HashSet<TypeSymbol>(ReferenceEqualityComparer.Instance)) &&
                        !(heritage.Expression is IdentifierExpressionSyntax typeParameterName &&
                            environment.TryGetValue(typeParameterName.Value, out var inherited) &&
                            inherited is TypeParameterType))
                    {
                        continue;
                    }

                    var resolved = ResolveClassHeritageType(heritage, environment);
                    if (resolved is ArrayType arrayType)
                    {
                        return arrayType.ElementType;
                    }

                    if (resolved is ObjectType objectType && objectType.ArrayElementType is { } elementType)
                    {
                        return elementType;
                    }
                }
            }

            return null;
        }
        finally
        {
            _resolvingClassArrayElementTypes.Remove(declaration);
        }
    }

    private bool HeritageCanReachArray(ExpressionWithTypeArgumentsSyntax heritage, HashSet<TypeSymbol> active)
    {
        if (heritage.Expression is ClassExpressionSyntax classExpression)
        {
            return classExpression.HeritageClauses
                .Where(static clause => clause.Token == SyntaxKind.ExtendsKeyword)
                .SelectMany(static clause => clause.Types)
                .Any(nested => HeritageCanReachArray(nested, active));
        }

        if (heritage.Expression is not IdentifierExpressionSyntax identifier)
        {
            return false;
        }

        if (identifier.Value is "Array" or "ReadonlyArray")
        {
            return true;
        }

        TypeSymbol? symbol = null;
        if (!_types.TryGetValue(identifier.Value, out symbol) &&
            !(_libraries is not null && _libraries.TryGetType(identifier.Value, out symbol)))
        {
            return false;
        }

        return ClassSymbolCanReachArray(symbol, active);
    }

    private bool ClassSymbolCanReachArray(TypeSymbol symbol, HashSet<TypeSymbol> active)
    {
        var importVisited = new HashSet<ImportedTypeSymbol>(ReferenceEqualityComparer.Instance);
        while (symbol is ImportedTypeSymbol imported)
        {
            if (!importVisited.Add(imported))
            {
                return false;
            }

            var result = imported.LookupTarget();
            if (result.Status != ExportLookupStatus.Found || result.Binding?.TypeSymbol is not { } target)
            {
                return false;
            }

            symbol = target;
        }

        if (symbol is not ClassSymbol classSymbol || !active.Add(symbol))
        {
            return false;
        }

        try
        {
            foreach (var clause in classSymbol.Declaration.HeritageClauses)
            {
                if (clause.Token != SyntaxKind.ExtendsKeyword)
                {
                    continue;
                }

                foreach (var heritage in clause.Types)
                {
                    if (HeritageCanReachArray(heritage, active))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
        finally
        {
            active.Remove(symbol);
        }
    }

    public IReadOnlyList<TsProperty> ResolveObjectProperties(ObjectTypeSyntax type, IReadOnlyDictionary<string, TsType>? environment = null)
    {
        return ResolveMembers(type.Members, environment ?? EmptyEnvironment, allowThisInMemberTypes: false).Properties;
    }

    public TsType ResolveFunctionType(FunctionTypeSyntax function, IReadOnlyDictionary<string, TsType>? environment = null)
    {
        environment ??= EmptyEnvironment;
        using var deferredBoundary = new DeferredAliasBoundary();
        var functionEnvironment = CreateMethodEnvironment(environment, function.TypeParameters);
        var parameters = ResolveRuntimeParameters(
            function.Parameters,
            functionEnvironment,
            reportUnusedRenames: true,
            out var valueBindings);
        // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
        // getContextualThisParameterType reads the contextual signature's leading this
        // parameter before its noImplicitThis || inJs receiver fallback gate.
        var contextualThisType = ResolveContextualThisType(function.Parameters, functionEnvironment);
        TypePredicateInfo? typePredicate = null;
        TsType returnType;
        if (function.ReturnType is TypePredicateSyntax predicate)
        {
            typePredicate = TypePredicateInfo.FromSyntax(
                predicate,
                predicate.Type is null
                    ? null
                    : ResolveTypeWithTypeQueryBindings(predicate.Type, functionEnvironment, valueBindings));
            returnType = predicate.IsAsserts ? PrimitiveType.Void : PrimitiveType.Boolean;
        }
        else
        {
            returnType = function.ReturnType is null
                ? PrimitiveType.Any
                : ResolveTypeWithTypeQueryBindings(function.ReturnType, functionEnvironment, valueBindings);
        }

        var typeParameters = GetTypeParameters(functionEnvironment, function.TypeParameters);
        if (function.IsConstructor)
        {
            return new ConstructorType(
                parameters,
                returnType,
                typeParameters: typeParameters,
                isAbstract: function.IsAbstract);
        }

        parameters = NormalizeUnexposedMappedIntersectionParameters(parameters, returnType, typeParameters);

        return new FunctionType(
            parameters,
            returnType,
            typeParameters: typeParameters,
            typePredicate: typePredicate,
            contextualThisType: contextualThisType);
    }

    private static ParameterType[] NormalizeUnexposedMappedIntersectionParameters(
        ParameterType[] parameters,
        TsType returnType,
        IReadOnlyList<TypeParameterType> typeParameters)
    {
        if (typeParameters.Count == 0)
        {
            return parameters;
        }

        for (var i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].Type is not TypeParameterType parameter ||
                parameter.Constraint is not MappedIntersectionContextType constraintView)
            {
                continue;
            }

            var targetIdentities = new HashSet<object>(ReferenceEqualityComparer.Instance)
            {
                parameter.Identity,
            };
            var emptyMapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
            if (TypeRelations.MayContainUnmappedTypeParameter(
                    returnType,
                    targetIdentities,
                    emptyMapping,
                    new HashSet<TsType>(ReferenceEqualityComparer.Instance)))
            {
                continue;
            }

            var referencedByAnotherParameter = false;
            for (var j = 0; j < parameters.Length; j++)
            {
                if (j != i && TypeRelations.MayContainUnmappedTypeParameter(
                        parameters[j].Type,
                        targetIdentities,
                        emptyMapping,
                        new HashSet<TsType>(ReferenceEqualityComparer.Instance)))
                {
                    referencedByAnotherParameter = true;
                    break;
                }
            }

            if (!referencedByAnotherParameter)
            {
                parameters[i] = parameters[i] with { Type = constraintView };
            }
        }

        return parameters;
    }

    private TsType ResolveTypeReference(TypeReferenceSyntax reference, IReadOnlyDictionary<string, TsType> environment)
    {
        var previousSpan = _currentTypeReferenceSpan;
        var previousNameSpan = _currentTypeReferenceNameSpan;
        _currentTypeReferenceSpan ??= reference.Span;
        _currentTypeReferenceNameSpan = reference.TypeName is IdentifierNameSyntax identifier
            ? identifier.Span
            : null;
        try
        {
            return ResolveTypeReferenceCore(reference, environment);
        }
        finally
        {
            _currentTypeReferenceSpan = previousSpan;
            _currentTypeReferenceNameSpan = previousNameSpan;
        }
    }

    internal InstantiationSpanScope PushInstantiationSpan(TextSpan span) => new(this, span);

    internal readonly struct InstantiationSpanScope : IDisposable
    {
        private readonly TypeResolver _resolver;
        private readonly TextSpan? _previousSpan;

        internal InstantiationSpanScope(TypeResolver resolver, TextSpan span)
        {
            _resolver = resolver;
            _previousSpan = resolver._currentTypeReferenceSpan;
            resolver._currentTypeReferenceSpan = span;
        }

        public void Dispose() => _resolver._currentTypeReferenceSpan = _previousSpan;
    }

    internal void ReportExcessiveInstantiation(bool suppressForSpeculativeConditionalBranch = false)
    {
        // CheckConditionalBranchDiagnostics deliberately resolves both branches to visit
        // declarations even when a branch will not be selected. A recursive alias reference in
        // that speculative pass can re-enter the active instantiation before its distributive
        // check has narrowed the arguments, so ignore only depth diagnostics from this pass.
        // Real instantiations still report TS2589 through the normal path.
        if (suppressForSpeculativeConditionalBranch && _conditionalBranchDiagnosticDepth > 0)
        {
            return;
        }

        var span = _currentTypeReferenceSpan ?? default;
        _diagnostics.ReportError(_source, span, 2589, DiagnosticMessages.Format(2589));
    }

    internal bool TryReportCircularMappedProperty()
    {
        if (_resolvingPropertySignatures.Count == 0 || TypeOperations.ActiveMapped is not { } mapped)
        {
            return false;
        }

        var property = _resolvingPropertySignatures.Peek();
        if (property.Type is null)
        {
            return false;
        }

        var nameSpan = property.Name.Span;
        var typeSpan = property.Type.Span;
        var diagnosticContext = SemanticDiagnosticContext.Current;
        if (diagnosticContext is not null)
        {
            if (!diagnosticContext.TryRecordMappedCycle(nameSpan.Start, typeSpan.Start))
            {
                return true;
            }
        }
        else if (!_reportedCircularPropertyAnnotations.Add((nameSpan.Start, typeSpan.Start)))
        {
            return true;
        }

        var displayName = property.Name is LiteralNameSyntax ? property.Name.Value : ResolvePropertyName(property.Name);
        _diagnostics.ReportError(_source, nameSpan, 2502, DiagnosticMessages.Format(2502, displayName));
        _diagnostics.ReportError(
            _source,
            typeSpan,
            2615,
            DiagnosticMessages.Format(2615, displayName, TypeOperations.FormatMappedType(mapped)));
        return true;
    }

    private TsType ResolveTypeReferenceCore(TypeReferenceSyntax reference, IReadOnlyDictionary<string, TsType> environment)
    {
        var name = reference.TypeName.Value;
        if (environment.TryGetValue(name, out var environmentType) && reference.TypeArguments.Count == 0)
        {
            return environmentType;
        }

        var typeArguments = reference.TypeArguments;
        TsType[] arguments;
        if (typeArguments.Count == 0)
        {
            arguments = Array.Empty<TsType>();
        }
        else
        {
            arguments = new TsType[typeArguments.Count];
            for (var i = 0; i < arguments.Length; i++)
            {
                arguments[i] = ResolveType(typeArguments[i], environment);
            }
        }
        foreach (var namespaceScope in _namespaceScopes)
        {
            if (namespaceScope.Types.TryGetValue(name, out var scopedType))
            {
                return ResolveTypeSymbol(scopedType, arguments, reference.Span, typeArguments, environment, reference);
            }
        }

        if (LocalTypeLookup?.Invoke(name) is { } localType)
        {
            return ResolveTypeSymbol(
                localType,
                arguments,
                reference.Span,
                typeArguments,
                environment,
                reference,
                useCurrentEnvironmentForNonGenericAlias: true);
        }

        if ((name is "Array" or "ReadonlyArray") && !_types.ContainsKey(name))
        {
            if (arguments.Length != 1)
            {
                var displayName = $"{name}<T>";
                _diagnostics.ReportError(_source, reference.Span, 2314, DiagnosticMessages.Format(2314, displayName, 1));
                return ErrorType.Instance;
            }

            return CreateArrayType(arguments[0], isReadonly: name == "ReadonlyArray");
        }

        // `Readonly<number[]>` and `Readonly<[number]>` are the readonly array/tuple
        // shorthands. Every other `Readonly<T>` is the homomorphic mapped alias from the
        // standard library and must keep its alias display name and readonly modifiers.
        if (name == "Readonly" && arguments.Length == 1 && (arguments[0] is ArrayType or TupleType))
        {
            return arguments[0] switch
            {
                ArrayType array => CreateArrayType(array.ElementType, isReadonly: true),
                TupleType tuple => tuple.WithReadonly(isReadonly: true),
                _ => arguments[0],
            };
        }

        if (reference.TypeName is QualifiedNameSyntax qualifiedName)
        {
            return ResolveQualifiedTypeReference(qualifiedName, arguments, reference.Span, environment, typeArguments, reference);
        }

        if (name == "globalThis" && arguments.Length == 0 && reference.TypeName is IdentifierNameSyntax)
        {
            _diagnostics.ReportError(
                _source,
                reference.TypeName.Span,
                2709,
                DiagnosticMessages.Format(2709, "globalThis"));
            return ErrorType.Instance;
        }

        TypeSymbol? symbol = null;
        if (PreferLibraryTypes && _libraries!.TryGetType(name, out var libraryType))
        {
            symbol = libraryType;
        }
        else if (_types.TryGetValue(name, out symbol))
        {
            if (symbol is ClassSymbol classSymbol)
            {
                EnsureClassStaticMemberCache(classSymbol.Declaration);
            }
            if (symbol is InterfaceSymbol scriptInterface && LocalTypeLookup?.Target is Checker checker)
            {
                checker.TryMergeGlobalScriptInterface(scriptInterface);
            }
        }
        else if (!(_libraries is not null && _libraries.TryGetType(name, out symbol)))
        {
            if (TryLookupTypeQueryBinding(name, out _))
            {
                _diagnostics.ReportError(_source, reference.Span, 2749, DiagnosticMessages.Format(2749, name));
            }
            else
            {
                _diagnostics.ReportError(_source, reference.Span, 2304, DiagnosticMessages.Format(2304, name));
            }

            return ErrorType.Instance;
        }

        return ResolveTypeSymbol(symbol!, arguments, reference.Span, typeArguments, environment, reference);
    }

    private TsType ResolveTypeSymbol(
        TypeSymbol symbol,
        IReadOnlyList<TsType> arguments,
        TextSpan referenceSpan,
        IReadOnlyList<TypeSyntax>? typeArgumentSyntaxes = null,
        IReadOnlyDictionary<string, TsType>? environment = null,
        SyntaxNode? constraintCheckNode = null,
        bool useCurrentEnvironmentForNonGenericAlias = false,
        bool reportTypeArgumentDiagnostics = true)
    {
        var originalSymbol = symbol;
        var unwrapped = UnwrapImportedType(symbol, referenceSpan);
        if (unwrapped is null)
        {
            return ErrorType.Instance;
        }

        symbol = unwrapped;
        if (symbol is TypeAliasSymbol && constraintCheckNode is TypeReferenceSyntax aliasReference)
        {
            _resolvedTypeAliasReferences.Add(aliasReference);
        }

        if (QueryRecorder is not null &&
            _currentTypeReferenceSpan == referenceSpan &&
            _currentTypeReferenceNameSpan is { } referenceNameSpan)
        {
            var imported = originalSymbol as ImportedTypeSymbol;
            object aliasIdentity = symbol;
            object? definitionTarget = null;
            var markUnsupported = false;
            if (imported is not null)
            {
                var queryExport = imported.Target is null
                    ? QueryExportResolution.Unsupported("The imported module target is unavailable.")
                    : imported.Target.ResolveQueryExport(imported.ExportName);
                var localMatchesExport = string.Equals(imported.Name, imported.ExportName, StringComparison.Ordinal);
                if (queryExport.IsSupported && queryExport.HasType)
                {
                    var independentConflict = !imported.IsTypeOnlyImport &&
                        queryExport.HasValue &&
                        queryExport.ValueIdentity is not null &&
                        queryExport.TypeIdentity is not null &&
                        !QueryRecorder.QueryIdentitiesAreEquivalent(
                            queryExport.ValueIdentity,
                            queryExport.TypeIdentity);
                    var aliasedLocalConflict = !imported.IsTypeOnlyImport &&
                        !localMatchesExport &&
                        queryExport.HasValue;
                    if (independentConflict || aliasedLocalConflict)
                    {
                        markUnsupported = true;
                        if (independentConflict)
                        {
                            QueryRecorder.MarkQuerySymbolUnsupported(queryExport.ValueIdentity!);
                            QueryRecorder.MarkQuerySymbolUnsupported(queryExport.TypeIdentity!);
                        }

                        QueryRecorder.MarkQuerySymbolUnsupported(imported);
                        if (_values.TryGetValue(imported.Name, out var localValue) &&
                            localValue is ImportedValueSymbol localImportedValue &&
                            !localImportedValue.IsTypeOnlyImport)
                        {
                            QueryRecorder.MarkQuerySymbolUnsupported(localImportedValue);
                        }
                    }

                    if (localMatchesExport)
                    {
                        symbol = queryExport.TypeTarget!;
                        aliasIdentity = queryExport.TypeIdentity ?? symbol;
                    }
                    else
                    {
                        aliasIdentity = imported;
                    }

                    definitionTarget = ReferenceEquals(aliasIdentity, symbol) ? null : symbol;
                }
                else if (queryExport.Status == QueryExportResolutionStatus.Unsupported)
                {
                    aliasIdentity = imported;
                    markUnsupported = true;
                    if (queryExport.MarkCanonicalTargetUnsupported)
                    {
                        QueryRecorder.MarkQuerySymbolUnsupported(symbol);
                    }

                    definitionTarget = ReferenceEquals(aliasIdentity, symbol) ? null : symbol;
                }
            }

            QueryRecorder.RecordType(
                _source,
                referenceNameSpan,
                symbol.Name,
                symbol,
                SemanticQueryFactKind.Reference,
                isTopLevel: false,
                isCompletionVisible: false,
                typeDefinitionSymbol: symbol,
                definitionTargetSymbol: definitionTarget,
                markUnsupported: markUnsupported,
                queryIdentity: aliasIdentity);
        }

        var typeParameters = symbol switch
        {
            InterfaceSymbol scannedInterface => scannedInterface.EffectiveTypeParameters,
            ClassSymbol scannedClass => scannedClass.Declaration.TypeParameters,
            TypeAliasSymbol aliasSymbol => aliasSymbol.Declaration.TypeParameters,
            _ => null,
        };
        if (typeParameters is not null)
        {
            if (typeParameters.Count == 0)
            {
                if (arguments.Count != 0)
                {
                    if (!reportTypeArgumentDiagnostics)
                    {
                        return ErrorType.Instance;
                    }

                    // Provenance: pinned typescript-go internal/checker/checker.go
                    // checkNoTypeArguments reports TS2315 when a non-generic class,
                    // interface, or type alias is referenced with type arguments.
                    _diagnostics.ReportError(
                        _source,
                        referenceSpan,
                        2315,
                        DiagnosticMessages.Format(2315, symbol.Name));
                    return ErrorType.Instance;
                }
            }
            else
            {
                var required = symbol is ClassSymbol classTypeSymbol
                    ? GetRequiredClassTypeArgumentCount(classTypeSymbol)
                    : typeParameters.Count(static parameter => parameter.Default is null);
                if (arguments.Count < required || arguments.Count > typeParameters.Count)
                {
                    if (!reportTypeArgumentDiagnostics)
                    {
                        return ErrorType.Instance;
                    }

                    var display = $"{symbol.Name}<{string.Join(", ", typeParameters.Select(static parameter => parameter.Name.Value))}>";
                    _diagnostics.ReportError(_source, referenceSpan, 2314, DiagnosticMessages.Format(2314, display, typeParameters.Count));
                    return ErrorType.Instance;
                }

                if (reportTypeArgumentDiagnostics &&
                    typeArgumentSyntaxes is { Count: > 0 } && arguments.Count > 0)
                {
                    CheckTypeArgumentConstraints(
                        symbol,
                        typeParameters,
                        arguments,
                        typeArgumentSyntaxes,
                        referenceSpan,
                        environment,
                        constraintCheckNode);
                }
            }
        }

        if (symbol is TypeAliasSymbol alias)
        {
            if (useCurrentEnvironmentForNonGenericAlias &&
                alias.Declaration.TypeParameters.Count == 0 &&
                environment is { Count: > 0 })
            {
                return alias.InstantiateInEnvironment(environment);
            }

            if (alias.IsResolving &&
                !TypeAliasSymbol.HasDeferredBoundarySince(alias) &&
                IsDirectAliasResolutionCycle(alias))
            {
                MarkCircularTypeAliases(alias);
            }

            return InstantiateTypeAlias(alias, arguments);
        }

        if (symbol is InterfaceSymbol interfaceSymbol)
        {
            var completedArguments = interfaceSymbol.Resolver.CompleteInterfaceTypeArguments(
                interfaceSymbol,
                interfaceSymbol.EffectiveTypeParameters,
                arguments);
            return TypeRelations.WithInstantiationIdentity(
                interfaceSymbol.Instantiate(completedArguments),
                interfaceSymbol,
                interfaceSymbol.EffectiveTypeParameters,
                completedArguments);
        }

        if (symbol is ClassSymbol classSymbol)
        {
            return TypeRelations.WithInstantiationIdentity(
                classSymbol.Instantiate(arguments),
                classSymbol,
                classSymbol.Declaration.TypeParameters,
                arguments);
        }

        if (symbol is EnumSymbol enumSymbol)
        {
            return GetEnumType(enumSymbol);
        }

        return symbol.Type;
    }

    internal TsType InstantiateTypeAlias(TypeAliasSymbol alias, IReadOnlyList<TsType> arguments)
    {
        if (alias.Declaration.TypeParameters.Count == 0)
        {
            return TypeRelations.WithInstantiationIdentity(
                alias.Instantiate(arguments),
                alias,
                alias.Declaration.TypeParameters,
                arguments);
        }

        if (arguments.Count < alias.Declaration.TypeParameters.Count)
        {
            // Provenance: pinned typescript-go internal/checker/checker.go
            // getTypeAliasInstantiation (23755-23777) calls fillMissingTypeArguments before
            // instantiating the alias body. Resolve missing defaults before the alias active
            // instantiation guard so circular alias defaults re-enter the per-parameter slot.
            _ = alias.Resolver.CompleteMissingTypeArguments(alias.Declaration.TypeParameters, arguments);
        }

        if (ShouldInstantiateRecursiveConditionalAliasForBranchDiagnostics(alias, arguments))
        {
            return InstantiateRecursiveConditionalAliasForBranchDiagnostics(alias, arguments);
        }

        var argumentsKey = TypeSymbol.BuildInstantiationKey(arguments);
        if (!IsArrayWrapperAliasDeclaration(alias.Declaration.Type))
        {
            return InstantiateTypeAliasWithDeferredPropertyReferences(alias, arguments, argumentsKey);
        }

        if (alias.Links.IsResolving ||
            alias.Links.ActiveRecursiveInstantiations?.ContainsKey(argumentsKey) == true ||
            alias.Links.Instantiations?.ContainsKey(argumentsKey) == true)
        {
            return TypeRelations.WithInstantiationIdentity(
                alias.Instantiate(arguments),
                alias,
                alias.Declaration.TypeParameters,
                arguments);
        }

        // Array<T>/ReadonlyArray<T> recursive aliases are structural even though the parser
        // represents the wrapper as a type reference rather than T[]. Give the in-progress
        // instantiation a coinductive slot before resolving the body so the recursive inner
        // reference becomes that slot instead of an excessive-instantiation diagnostic.
        var displayName = $"{alias.Name}<{string.Join(", ", arguments.Select(static argument => argument.DisplayName))}>";
        var slot = new RecursiveAliasInstantiation(displayName);
        var activeSlots = alias.Links.ActiveRecursiveInstantiations ??=
            new Dictionary<InstantiationKey, RecursiveAliasInstantiation>();
        activeSlots[argumentsKey] = slot;
        try
        {
            var instantiated = alias.Instantiate(arguments);
            slot.Resolve(instantiated);
            return TypeRelations.WithInstantiationIdentity(
                instantiated,
                alias,
                alias.Declaration.TypeParameters,
                arguments);
        }
        finally
        {
            if (activeSlots.TryGetValue(argumentsKey, out var current) &&
                ReferenceEquals(current, slot))
            {
                activeSlots.Remove(argumentsKey);
            }
        }
    }

    private bool ShouldInstantiateRecursiveConditionalAliasForBranchDiagnostics(
        TypeAliasSymbol alias,
        IReadOnlyList<TsType> arguments)
    {
        if (_conditionalBranchDiagnosticDepth <= 0 ||
            !alias.Links.IsResolving ||
            alias.Declaration.Type is not ConditionalTypeSyntax)
        {
            return false;
        }

        var resolutionStack = TypeAliasSymbol.ResolutionStack;
        if (resolutionStack.Count == 0 ||
            !ReferenceEquals(resolutionStack[^1].Alias, alias))
        {
            return false;
        }

        // A deferred or infer-placeholder argument keeps the conditional unresolved in the
        // pinned checker. Preserve that lazy path instead of forcing speculative branch work.
        if (arguments.Any(static argument =>
                HasUnresolvedBranchDiagnosticArgument(
                    argument,
                    new HashSet<TsType>(ReferenceEqualityComparer.Instance),
                    0)))
        {
            return false;
        }

        // Provenance: pinned typescript-go checker.checkTypeReferenceNode resolves recursive
        // references in conditional branches against the declaration's in-scope type parameters.
        // Identity instantiations reuse the declared conditional type from the alias cache and do
        // not evaluate the recursive branches.
        if (arguments.Count == alias.Declaration.TypeParameters.Count)
        {
            var isIdentity = true;
            for (var i = 0; i < arguments.Count; i++)
            {
                if (arguments[i] is not TypeParameterType parameter ||
                    !ReferenceEquals(parameter.Identity, alias.Declaration.TypeParameters[i]))
                {
                    isIdentity = false;
                    break;
                }
            }

            if (isIdentity)
            {
                return false;
            }
        }

        return true;
    }

    private TsType InstantiateRecursiveConditionalAliasForBranchDiagnostics(
        TypeAliasSymbol alias,
        IReadOnlyList<TsType> arguments)
    {
        const int MaxDiagnosticInstantiationDepth = 100;
        var argumentsKey = TypeSymbol.BuildInstantiationKey(arguments);
        var active = t_branchDiagnosticAliasInstantiations ??= [];
        for (var i = active.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(active[i].Alias, alias) ||
                !active[i].ArgumentsKey.Equals(argumentsKey))
            {
                continue;
            }

            ReportExcessiveInstantiation();
            return ErrorType.Instance;
        }

        if (active.Count >= MaxDiagnosticInstantiationDepth)
        {
            ReportExcessiveInstantiation();
            return ErrorType.Instance;
        }

        active.Add(new BranchDiagnosticAliasInstantiation(alias, argumentsKey));
        try
        {
            using var aliasInstantiationScope = EnterAliasInstantiation();
            var environment = CreateEnvironment(alias.Declaration.TypeParameters, arguments);
            var resolved = ResolveTypeAlias(alias.Declaration, environment);
            if (resolved is DeferredType)
            {
                var materialized = TypeRelations.MaterializeFresh(resolved);
                if (materialized is not DeferredType)
                {
                    if (resolved.AliasNamespacePath is { Count: > 0 } aliasNamespacePath)
                    {
                        materialized.AliasNamespacePath = aliasNamespacePath;
                    }

                    if (resolved.AliasExternalModuleSpecifier is { } aliasExternalModuleSpecifier)
                    {
                        materialized.AliasExternalModuleSpecifier = aliasExternalModuleSpecifier;
                    }

                    if (resolved.AliasTypeArguments is { } aliasTypeArguments)
                    {
                        materialized.AliasTypeArguments = aliasTypeArguments;
                    }

                    resolved = materialized;
                }
            }

            return resolved;
        }
        finally
        {
            active.RemoveAt(active.Count - 1);
        }
    }

    private static bool HasUnresolvedBranchDiagnosticArgument(
        TsType type,
        HashSet<TsType> active,
        int depth)
    {
        if (depth > 16)
        {
            return true;
        }

        if (type is InferTypePlaceholder or DeferredType)
        {
            return true;
        }

        if (type is PrimitiveType or LiteralType or ErrorType or TypeParameterType or OpaqueType)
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
                ArrayType array => HasUnresolvedBranchDiagnosticArgument(array.ElementType, active, depth + 1),
                TupleType tuple => tuple.ElementTypes.Any(element =>
                    HasUnresolvedBranchDiagnosticArgument(element, active, depth + 1)),
                UnionType union => union.Types.Any(member =>
                    HasUnresolvedBranchDiagnosticArgument(member, active, depth + 1)),
                IntersectionType intersection => intersection.Types.Any(member =>
                    HasUnresolvedBranchDiagnosticArgument(member, active, depth + 1)),
                NoInferType noInfer => HasUnresolvedBranchDiagnosticArgument(noInfer.Inner, active, depth + 1),
                _ => true,
            };
        }
        finally
        {
            active.Remove(type);
        }
    }

    private static TsType InstantiateTypeAliasWithDeferredPropertyReferences(
        TypeAliasSymbol alias,
        IReadOnlyList<TsType> arguments,
        InstantiationKey argumentsKey)
    {
        var active = t_activeAliasInstantiations ??= [];
        for (var i = active.Count - 1; i >= 0; i--)
        {
            var frame = active[i];
            if (!ReferenceEquals(frame.Alias, alias) || !frame.ArgumentsKey.Equals(argumentsKey))
            {
                continue;
            }

            // Provenance: pinned typescript-go getTypeFromTypeNode/resolveObjectTypeMembers
            // keeps object property annotations lazy. This resolver walks them while the alias
            // is still active, so a legal structural cycle such as
            // UseFormProps -> Partial<Omit<UseFormReturn>> -> Control -> UseFormProps would
            // otherwise hit TypeAliasSymbol.Instantiate's active-argument guard before the
            // outer cache entry exists. Keep mapped-materialization cycles on the existing
            // circular-property/TS2589 path instead of converting them to lazy references.
            //
            // The same applies while eagerly recording an alias's declared type-parameter
            // constraints. For `Shared<A, B extends Shared<A, B>>`, instantiating Shared<A, B>
            // resolves B's constraint and re-enters Shared<A, B> with identical arguments before
            // the outer mapped body is cached. The pinned checker defers that self-constraint;
            // retain a lazy alias reference here while keeping direct conditional and mapped
            // expansion cycles on the TS2589 path.
            var constraintDeferralAllowed = t_typeParameterConstraintBoundaryDepth > frame.TypeParameterConstraintBoundaryDepth &&
                !ContainsUnexpandedActiveAlias(arguments);
            var conditionalPropertyDeferralAllowed =
                alias.Declaration.Type is ConditionalTypeSyntax &&
                t_objectPropertyTypeBoundaryDepth > frame.ObjectPropertyTypeBoundaryDepth;
            if ((t_objectPropertyTypeBoundaryDepth > frame.ObjectPropertyTypeBoundaryDepth &&
                 TypeOperations.ActiveMapped is null) ||
                conditionalPropertyDeferralAllowed ||
                (constraintDeferralAllowed && TypeOperations.ActiveMapped is null))
            {
                return TypeRelations.WithInstantiationIdentity(
                    new TypeAliasReference(alias, arguments),
                    alias,
                    alias.Declaration.TypeParameters,
                    arguments);
            }

            break;
        }

        active.Add(new ActiveAliasInstantiation(
            alias,
            argumentsKey,
            t_objectPropertyTypeBoundaryDepth,
            t_typeParameterConstraintBoundaryDepth));
        try
        {
            return TypeRelations.WithInstantiationIdentity(
                alias.Instantiate(arguments),
                alias,
                alias.Declaration.TypeParameters,
                arguments);
        }
        finally
        {
            active.RemoveAt(active.Count - 1);
        }
    }

    private readonly record struct ActiveAliasInstantiation(
        TypeAliasSymbol Alias,
        InstantiationKey ArgumentsKey,
        int ObjectPropertyTypeBoundaryDepth,
        int TypeParameterConstraintBoundaryDepth);

    private static bool ContainsUnexpandedActiveAlias(IReadOnlyList<TsType> arguments, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        foreach (var argument in arguments)
        {
            switch (argument)
            {
                case TypeAliasReference reference when reference.Alias.IsResolving:
                    if (!TypeAliasSymbol.HasDeferredBoundarySince(reference.Alias))
                    {
                        return true;
                    }

                    if (ContainsUnexpandedActiveAlias(reference.Arguments, depth + 1))
                    {
                        return true;
                    }

                    break;
                case TypeAliasReference reference when ContainsUnexpandedActiveAlias(reference.Arguments, depth + 1):
                    return true;
                case UnionType union when ContainsUnexpandedActiveAlias(union.Types, depth + 1):
                    return true;
                case IntersectionType intersection when ContainsUnexpandedActiveAlias(intersection.Types, depth + 1):
                    return true;
                case ArrayType array when ContainsUnexpandedActiveAlias([array.ElementType], depth + 1):
                    return true;
                case TupleType tuple when ContainsUnexpandedActiveAlias(tuple.ElementTypes, depth + 1):
                    return true;
            }
        }

        return false;
    }

    private static bool IsArrayWrapperAliasDeclaration(TypeSyntax type)
    {
        while (type is ParenthesizedTypeSyntax parenthesized)
        {
            type = parenthesized.Type;
        }

        return type is TypeReferenceSyntax
        {
            TypeName: IdentifierNameSyntax { Value: "Array" or "ReadonlyArray" },
            TypeArguments.Count: 1,
        };
    }

    internal void CheckClassHeritageTypeArgumentConstraints(
        ClassSymbol targetClass,
        ExpressionWithTypeArgumentsSyntax heritage,
        ObjectType resolvedBase,
        IReadOnlyDictionary<string, TsType> environment)
    {
        var typeParameters = targetClass.Declaration.TypeParameters;
        var suppliedCount = heritage.TypeArguments.Count;
        var requiredCount = GetRequiredClassTypeArgumentCount(targetClass);
        if (typeParameters.Count == 0 ||
            suppliedCount == 0 ||
            suppliedCount < requiredCount ||
            suppliedCount > typeParameters.Count)
        {
            return;
        }

        if (!ReferenceEquals(resolvedBase.GenericSymbol, targetClass) ||
            resolvedBase.TypeArguments is not { } resolvedArguments)
        {
            return;
        }

        var arguments = new TsType[suppliedCount];
        for (var i = 0; i < suppliedCount; i++)
        {
            if (!resolvedArguments.TryGetValue(typeParameters[i].Name.Value, out var argument))
            {
                return;
            }

            arguments[i] = argument;
        }

        CheckTypeArgumentConstraints(
            targetClass,
            typeParameters,
            arguments,
            heritage.TypeArguments,
            heritage.Span,
            environment,
            heritage);
    }

    private void CheckTypeArgumentConstraints(
        TypeSymbol symbol,
        IReadOnlyList<TypeParameterSyntax> typeParameters,
        IReadOnlyList<TsType> arguments,
        IReadOnlyList<TypeSyntax> typeArgumentSyntaxes,
        TextSpan referenceSpan,
        IReadOnlyDictionary<string, TsType>? environment,
        SyntaxNode? constraintCheckNode)
    {
        if (_diagnosticSuppressionDepth > 0 || PreferLibraryTypes)
        {
            return;
        }

        // Member resolution resolves heritage clauses before an interface's own members are
        // complete. Checker.Classes revisits each heritage clause after the derived type is
        // fully resolved, so do not publish a speculative TS2344 while that declaration is
        // still provisional.
        if (constraintCheckNode is not null &&
            IsActivelyResolvingHeritage(constraintCheckNode))
        {
            return;
        }

        if (constraintCheckNode is not null && _checkedTypeArgumentReferences.Contains(constraintCheckNode))
        {
            return;
        }

        if (environment is { Count: > 0 } && HasAnyConcretizedTypeBinding(environment))
        {
            foreach (var argumentSyntax in typeArgumentSyntaxes)
            {
                if (ContainsConcretizedTypeBinding(argumentSyntax, environment))
                {
                    return;
                }
            }
        }

        var declaredParameters = GetDeclaredTypeParameters(symbol, typeParameters);
        if (declaredParameters.Count == 0 || arguments.Count == 0)
        {
            return;
        }

        if (constraintCheckNode is not null)
        {
            _checkedTypeArgumentReferences.Add(constraintCheckNode);
        }

        var deferredConstraintCheck = false;
        var reportedConstraintFailure = false;

        // Provenance: pinned typescript-go internal/checker/checker.go
        // checkTypeArgumentConstraints instantiates each constraint with a mapper from the
        // declaration's type parameters to the effective type arguments, then reports TS2344
        // at the failing argument node.
        var sources = new TsType[declaredParameters.Count];
        var targets = new TsType[declaredParameters.Count];
        for (var i = 0; i < declaredParameters.Count; i++)
        {
            sources[i] = declaredParameters[i];
            targets[i] = i < arguments.Count ? arguments[i] : declaredParameters[i];
        }

        TypeMapper? mapper = null;
        var suppliedCount = Math.Min(arguments.Count, declaredParameters.Count);
        for (var i = 0; i < suppliedCount; i++)
        {
            var declaredConstraint = declaredParameters[i].Constraint;
            if (declaredConstraint is null)
            {
                continue;
            }

            mapper ??= TypeMapper.Create(sources, targets);
            var instantiatedConstraint = TypeRelations.Materialize(
                TypeRelations.Substitute(declaredConstraint, mapper));
            var argument = arguments[i];
            if (argument is TypeParameterType { ActualConstraint: null, Identity: TypeParameterSyntax declaredParameter } argumentParameter &&
                declaredParameter.Constraint is not null &&
                environment is not null)
            {
                // A constraint may reference a later type parameter in the same list, whose
                // constraint placeholder has not been populated yet during environment setup.
                var constraintResolver = typeParameters is InterfaceSymbol.EffectiveTypeParameterList effective &&
                                         effective.TryGetConstraintSource(declaredParameter, out var source)
                    ? source.Resolver
                    : this;
                var declaredArgumentConstraint = constraintResolver.ResolveTypeForGrammarCheck(
                    declaredParameter.Constraint,
                    environment);
                if (declaredArgumentConstraint is not TypeParameterType unresolvedParameter ||
                    !ReferenceEquals(unresolvedParameter.Identity, declaredParameter))
                {
                    argument = argumentParameter.WithDeclaredConstraint(declaredArgumentConstraint);
                }
            }

            if (IsProvisionalOrIncompleteType(argument) || IsProvisionalOrIncompleteType(instantiatedConstraint))
            {
                deferredConstraintCheck = true;
                continue;
            }

            if (argument is PrimitiveType { DisplayName: "unknown" } &&
                i < typeArgumentSyntaxes.Count &&
                typeArgumentSyntaxes[i] is TypeReferenceSyntax { TypeArguments.Count: > 0 } argumentReference &&
                environment is not null &&
                argumentReference.TypeArguments.Any(typeArgument =>
                    typeArgument is TypeReferenceSyntax
                    {
                        TypeName: IdentifierNameSyntax typeParameterName,
                        TypeArguments.Count: 0,
                    } &&
                    environment.ContainsKey(typeParameterName.Value)))
            {
                // A generic conditional alias such as `Output<T>` can remain unknown until
                // T is instantiated; do not publish a speculative constraint failure here.
                continue;
            }

            if (TypeArgumentSatisfiesConstraint(
                    argument,
                    instantiatedConstraint,
                    out var chain,
                    out var relationFailure))
            {
                continue;
            }

            if (IsProvisionalMemberConstraintFailure(argument, relationFailure))
            {
                // A recursive member type can still be resolving its heritage while an outer
                // type-reference check observes it. Do not publish a speculative TS2344 from
                // that transient member table; replay the constraint after resolution completes.
                if (constraintCheckNode is not null)
                {
                    deferredConstraintCheck = true;
                    continue;
                }
            }

            var span = i < typeArgumentSyntaxes.Count ? typeArgumentSyntaxes[i].Span : referenceSpan;
            // Provenance: pinned typescript-go internal/checker/relater.go reportRelationError.
            // A missing-property chain suppresses the TS2344 head and leaves the missing-property
            // diagnostic as the reported error for the type argument node.
            if (relationFailure is { PreferredCode: 2739 or 2740 or 2741 } missingPropertyFailure &&
                ShouldSuppressMissingPropertyConstraintHead(
                    argument,
                    instantiatedConstraint,
                    missingPropertyFailure,
                    i < typeArgumentSyntaxes.Count ? typeArgumentSyntaxes[i] : null))
            {
                reportedConstraintFailure = true;
                _diagnostics.ReportError(
                    _source,
                    span,
                    missingPropertyFailure.PreferredCode!.Value,
                    missingPropertyFailure.Format());
                continue;
            }

            var message = DiagnosticMessages.Format(
                2344,
                TypeRelations.FormatTypeForDiagnostic(argument),
                TypeRelations.FormatTypeForDiagnostic(instantiatedConstraint));
            if (chain.Count > 0)
            {
                message += "\n" + string.Join("\n", chain);
            }

            reportedConstraintFailure = true;
            _diagnostics.ReportError(_source, span, 2344, message);
        }

        if (deferredConstraintCheck &&
            !reportedConstraintFailure &&
            constraintCheckNode is not null)
        {
            _ = TryQueueDeferredTypeArgumentConstraint(
                symbol,
                typeParameters,
                arguments,
                typeArgumentSyntaxes,
                referenceSpan,
                environment,
                constraintCheckNode);
        }
    }

    private static bool IsProvisionalMemberConstraintFailure(TsType argument, RelationFailure? failure)
    {
        if (failure is not { Chain.Count: > 0 } || argument is not ObjectType objectType)
        {
            return false;
        }

        const string prefix = "  Types of property '";
        var line = failure.Chain[0];
        if (!line.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var end = line.IndexOf('\'', prefix.Length);
        if (end <= prefix.Length)
        {
            return false;
        }

        var property = objectType.GetProperty(line[prefix.Length..end]);
        if (property is null)
        {
            return false;
        }

        var memberType = TypeRelations.Materialize(property.Type);
        return memberType is ObjectType memberTypeObject &&
            !ReferenceEquals(memberTypeObject, objectType) &&
            ReferenceEquals(memberTypeObject.Properties, ProvisionalTypeList<TsProperty>.Instance);
    }

    private bool TryQueueDeferredTypeArgumentConstraint(
        TypeSymbol symbol,
        IReadOnlyList<TypeParameterSyntax> typeParameters,
        IReadOnlyList<TsType> arguments,
        IReadOnlyList<TypeSyntax> typeArgumentSyntaxes,
        TextSpan referenceSpan,
        IReadOnlyDictionary<string, TsType>? environment,
        SyntaxNode constraintCheckNode)
    {
        if (_replayedDeferredTypeArgumentConstraintNodes.Contains(constraintCheckNode) ||
            !_enqueuedDeferredTypeArgumentConstraintNodes.Add(constraintCheckNode))
        {
            return false;
        }

        _deferredTypeArgumentConstraints.Add(new DeferredTypeArgumentConstraint(
            symbol,
            typeParameters,
            arguments,
            typeArgumentSyntaxes,
            referenceSpan,
            environment,
            constraintCheckNode));
        return true;
    }

    internal void FlushDeferredTypeArgumentConstraints()
    {
        while (_deferredTypeArgumentConstraints.Count > 0)
        {
            var pending = _deferredTypeArgumentConstraints.ToArray();
            _deferredTypeArgumentConstraints.Clear();
            _enqueuedDeferredTypeArgumentConstraintNodes.Clear();
            foreach (var request in pending)
            {
                _replayedDeferredTypeArgumentConstraintNodes.Add(request.ConstraintCheckNode);
                _checkedTypeArgumentReferences.Remove(request.ConstraintCheckNode);
                CheckTypeArgumentConstraints(
                    request.Symbol,
                    request.TypeParameters,
                    request.Arguments,
                    request.TypeArgumentSyntaxes,
                    request.ReferenceSpan,
                    request.Environment,
                    request.ConstraintCheckNode);
            }
        }
    }

    private bool ShouldSuppressMissingPropertyConstraintHead(
        TsType argument,
        TsType constraint,
        RelationFailure failure,
        TypeSyntax? argumentSyntax)
    {
        var sourceDisplay = TypeRelations.FormatTypeForDiagnostic(argument);
        var targetDisplay = TypeRelations.FormatTypeForDiagnostic(constraint);
        if (failure.PreferredCode == 2741)
        {
            const string sourceMarker = " is missing in type '";
            var sourceStart = failure.Message.IndexOf(sourceMarker, StringComparison.Ordinal);
            if (sourceStart < 0)
            {
                return false;
            }

            sourceStart += sourceMarker.Length;
            var sourceEnd = failure.Message.IndexOf("' but required in type '", sourceStart, StringComparison.Ordinal);
            if (sourceEnd < 0 ||
                !string.Equals(failure.Message[sourceStart..sourceEnd], sourceDisplay, StringComparison.Ordinal) ||
                !failure.Message.EndsWith($"but required in type '{targetDisplay}'.", StringComparison.Ordinal))
            {
                return false;
            }
        }
        else if (!failure.Message.StartsWith(
                     $"Type '{sourceDisplay}' is missing the following properties from type '{targetDisplay}':",
                     StringComparison.Ordinal))
        {
            return false;
        }

        // Provenance: pinned typescript-go internal/checker/relater.go reportErrorResults:
        // `if originalSource.alias != nil || sourceHasBase { source = originalSource }`.
        // An alias keeps the original source for the chain argument comparison, so a missing
        // property relation for the normalized underlying type does not suppress the TS2344 head.
        if (HasTypeAliasIdentityForConstraintArgument(argument, argumentSyntax))
        {
            return false;
        }

        // Provenance: pinned typescript-go internal/checker/relater.go reportErrorResults and
        // reportRelationError. chainArgsMatch compares the missing-property display with the
        // relation's normalized source. getSingleBaseForNonAugmentingSubtype uses the merged
        // class/interface base list and merged declared-member table, so a non-augmenting derived
        // type retains the TS2344 head instead of suppressing it. getNormalizedType skips that
        // simplification for a directly written generic TypeReference (node != nil); alias-based
        // instantiations continue through the single-base guard.
        if (TypeRelations.Materialize(argument) is ObjectType argumentObject &&
            !IsDirectWrittenGenericReference(argumentSyntax, argumentObject) &&
            TypeRelations.HasNonAugmentingSingleBase(argumentObject))
        {
            return false;
        }

        return true;
    }

    private bool HasTypeAliasIdentityForConstraintArgument(TsType argument, TypeSyntax? argumentSyntax)
    {
        if (argument is TypeAliasReference ||
            argument.InstantiationIdentity?.Symbol is TypeAliasSymbol)
        {
            return true;
        }

        while (argumentSyntax is ParenthesizedTypeSyntax parenthesized)
        {
            argumentSyntax = parenthesized.Type;
        }

        return argumentSyntax is TypeReferenceSyntax reference &&
            _resolvedTypeAliasReferences.Contains(reference);
    }

    private static bool IsDirectWrittenGenericReference(TypeSyntax? syntax, ObjectType objectType)
    {
        if (objectType.TypeArguments is not { Count: > 0 } ||
            objectType.GenericSymbol is not { } symbol)
        {
            return false;
        }

        while (syntax is ParenthesizedTypeSyntax parenthesized)
        {
            syntax = parenthesized.Type;
        }

        if (syntax is not TypeReferenceSyntax reference)
        {
            return false;
        }

        var name = reference.TypeName switch
        {
            IdentifierNameSyntax identifier => identifier.Value,
            QualifiedNameSyntax qualified => qualified.Right.Value,
            _ => null,
        };
        return string.Equals(name, symbol.Name, StringComparison.Ordinal);
    }

    private bool IsActivelyResolvingHeritage(SyntaxNode heritage)
    {
        foreach (var declaration in _resolvingNonGenericInterfaces)
        {
            if (declaration.Extends.Any(extended => ReferenceEquals(extended, heritage)))
            {
                return true;
            }
        }

        foreach (var declaration in _resolvingInterfaces.Keys)
        {
            if (declaration.Extends.Any(extended => ReferenceEquals(extended, heritage)))
            {
                return true;
            }
        }

        foreach (var declaration in _resolvingClasses)
        {
            foreach (var clause in declaration.HeritageClauses)
            {
                if (clause.Types.Any(candidate => ReferenceEquals(candidate, heritage)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TypeArgumentSatisfiesConstraint(
        TsType argument,
        TsType constraint,
        out IReadOnlyList<string> chain,
        out RelationFailure? relationFailure)
    {
        chain = [];
        relationFailure = null;
        if (ReferenceEquals(argument, constraint) ||
            argument is InferTypePlaceholder infer &&
            constraint is InferTypePlaceholder targetInfer &&
            ReferenceEquals(infer.Identity, targetInfer.Identity) ||
            argument is TypeParameterType parameter &&
            constraint is TypeParameterType targetParameter &&
            ReferenceEquals(parameter.Identity, targetParameter.Identity))
        {
            return true;
        }

        if (argument is ErrorType || argument.IsAny || argument.IsNever ||
            constraint is ErrorType || constraint is PrimitiveType { DisplayName: "any" or "unknown" })
        {
            return true;
        }

        // Polymorphic `this` is constrained to its enclosing class/interface. The relation
        // layer has no enclosing-class context here, so do not emit a speculative TS2344.
        if (TypeMapper.IsThisTypeParameter(argument) ||
            IsUndecidedDeferredType(argument) ||
            IsUndecidedDeferredType(constraint))
        {
            return true;
        }

        if (argument is InferTypePlaceholder constrainedInfer)
        {
            // An `infer` placeholder inherits its constraint from the enclosing generic
            // reference (or from an explicit `extends` clause). Check that inherited
            // constraint and elaborate with it, while keeping the placeholder's name in the
            // diagnostic head (for example `Type 'U' does not satisfy...`).
            if (constrainedInfer.Constraint is null)
            {
                // An unconstrained infer placeholder is not yet known to violate the target
                // constraint while a conditional type declaration is resolved symbolically.
                return true;
            }

            if (TypeRelations.TryCheckAssignable(constrainedInfer.Constraint, constraint, out var constraintFailure))
            {
                return true;
            }

            var lines = new List<string>();
            foreach (var line in constraintFailure.Format().Split('\n'))
            {
                if (line.Length > 0)
                {
                    lines.Add("  " + line);
                }
            }

            chain = lines;
            return false;
        }

        if (TypeRelations.Materialize(argument) is IntersectionType argumentIntersection &&
            argumentIntersection.Types.Any(member =>
                TypeRelations.IsAssignableTo(member, constraint)))
        {
            return true;
        }

        if (TypeRelations.TryCheckAssignable(argument, constraint, out var failure))
        {
            return true;
        }

        relationFailure = failure;
        chain = failure.Chain;
        return false;
    }

    internal static bool IsProvisionalOrIncompleteType(TsType rawType, int depth = 0)
    {
        if (depth > 8)
        {
            return true;
        }

        var type = TypeRelations.Materialize(rawType);
        return type switch
        {
            ObjectType obj => IsProvisionalOrIncompleteObject(obj) ||
                obj.TypeArguments is { Count: > 0 } arguments &&
                arguments.Values.Any(value => IsProvisionalOrIncompleteType(value, depth + 1)),
            ArrayType array => IsProvisionalOrIncompleteType(array.ElementType, depth + 1),
            TupleType tuple => tuple.ElementTypes.Any(element => IsProvisionalOrIncompleteType(element, depth + 1)),
            UnionType union => union.Types.Any(member => IsProvisionalOrIncompleteType(member, depth + 1)),
            IntersectionType intersection => intersection.Types.Any(member => IsProvisionalOrIncompleteType(member, depth + 1)),
            _ => false,
        };
    }

    private static bool IsProvisionalOrIncompleteObject(ObjectType obj)
    {
        var properties = obj.Properties;
        if (ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
        {
            return true;
        }

        return obj.GenericSymbol switch
        {
            InterfaceSymbol interfaceSymbol => interfaceSymbol.Resolver.HasResolvingHeritageAlias(interfaceSymbol.Declaration) ||
                properties.Count == 0 && interfaceSymbol.Declaration.Members.Count > 0,
            ClassSymbol classSymbol => properties.Count == 0 && classSymbol.Declaration.Members.Count > 0,
            _ => false,
        };
    }

    internal bool HasResolvingHeritageAlias(InterfaceDeclarationSyntax declaration)
    {
        foreach (var heritage in declaration.Extends)
        {
            var name = heritage is TypeReferenceSyntax reference ? reference.TypeName : null;
            while (name is QualifiedNameSyntax qualified)
            {
                name = qualified.Left;
            }

            if (name is IdentifierNameSyntax identifier &&
                _types.TryGetValue(identifier.Value, out var symbol) &&
                symbol is TypeAliasSymbol { IsResolving: true })
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUndecidedDeferredType(TsType rawType, int depth = 0)
    {
        if (depth > 8)
        {
            return true;
        }

        var type = TypeRelations.Materialize(rawType);
        if (TypeMapper.IsThisTypeParameter(type))
        {
            return true;
        }

        return type switch
        {
            DeferredType => true,
            TypeParameterType { ActualConstraint: { } constraint } =>
                IsUndecidedDeferredType(constraint, depth + 1),
            InferTypePlaceholder { Constraint: { } constraint } =>
                IsUndecidedDeferredType(constraint, depth + 1),
            ArrayType array => IsUndecidedDeferredType(array.ElementType, depth + 1),
            TupleType tuple => tuple.ElementTypes.Any(element => IsUndecidedDeferredType(element, depth + 1)),
            UnionType union => union.Types.Any(member => IsUndecidedDeferredType(member, depth + 1)),
            IntersectionType intersection => intersection.Types.Any(member => IsUndecidedDeferredType(member, depth + 1)),
            FunctionType function => IsUndecidedDeferredType(function.ReturnType, depth + 1) ||
                function.Parameters.Any(parameter => IsUndecidedDeferredType(parameter.Type, depth + 1)) ||
                (function.ContextualThisType is not null && IsUndecidedDeferredType(function.ContextualThisType, depth + 1)),
            ConstructorType constructor => IsUndecidedDeferredType(constructor.InstanceType, depth + 1) ||
                constructor.Parameters.Any(parameter => IsUndecidedDeferredType(parameter.Type, depth + 1)),
            ObjectType obj => obj.TypeArguments is { Count: > 0 } arguments &&
                arguments.Values.Any(value => IsUndecidedDeferredType(value, depth + 1)),
            _ => false,
        };
    }

    private IReadOnlyList<TypeParameterType> GetDeclaredTypeParameters(
        TypeSymbol symbol,
        IReadOnlyList<TypeParameterSyntax> parameters)
    {
        if (parameters.Count == 0)
        {
            return [];
        }

        var declaringResolver = GetDeclaringResolver(symbol);
        if (declaringResolver is not null &&
            !ReferenceEquals(declaringResolver, this) &&
            (RouteDiagnosticsBySource || declaringResolver.RouteDiagnosticsBySource))
        {
            var resolvedByDeclaration = declaringResolver.GetDeclaredTypeParameters(symbol, parameters);
            _declaredTypeParametersCache[symbol] = resolvedByDeclaration;
            return resolvedByDeclaration;
        }

        if (_declaredTypeParametersCache.TryGetValue(symbol, out var cached))
        {
            return cached;
        }

        // Seed the cache so self-referential constraints such as
        // `type A<T, U extends A<any, any>>` can resolve while the cache is being built.
        var seed = new TypeParameterType[parameters.Count];
        for (var i = 0; i < seed.Length; i++)
        {
            seed[i] = new TypeParameterType(parameters[i].Name.Value, identity: parameters[i]);
        }

        _declaredTypeParametersCache[symbol] = seed;
        var declarationSource = symbol switch
        {
            InterfaceSymbol interfaceSymbol => interfaceSymbol.Declaration.Source,
            ClassSymbol classSymbol => classSymbol.Declaration.Source,
            TypeAliasSymbol aliasSymbol => aliasSymbol.Declaration.Source,
            _ => _source,
        };
        var previousSource = _source;
        var previousDiagnostics = _diagnostics;
        var previousSuppression = _diagnosticSuppressionDepth;
        var previousNamespaceScopeCount = _namespaceScopes.Count;
        _ = symbol switch
        {
            InterfaceSymbol interfaceSymbol => PushDeclarationNamespace(interfaceSymbol.Declaration),
            ClassSymbol classSymbol => PushDeclarationNamespace(classSymbol.Declaration),
            TypeAliasSymbol aliasSymbol => PushDeclarationNamespace(aliasSymbol.Declaration),
            _ => 0,
        };
        PushDeclaringNamespaceScopes(symbol);
        _source = declarationSource;
        _diagnostics = new DiagnosticBag();
        _diagnosticSuppressionDepth++;
        try
        {
            var environment = CreateTypeArgumentMap(parameters);
            var resolved = new TypeParameterType[parameters.Count];
            for (var i = 0; i < parameters.Count; i++)
            {
                resolved[i] = environment.TryGetValue(parameters[i].Name.Value, out var parameterType) &&
                              parameterType is TypeParameterType typeParameter
                    ? typeParameter
                    : seed[i];
            }

            _declaredTypeParametersCache[symbol] = resolved;
            return resolved;
        }
        finally
        {
            while (_namespaceScopes.Count > previousNamespaceScopeCount)
            {
                _namespaceScopes.Pop();
            }

            _source = previousSource;
            _diagnostics = previousDiagnostics;
            _diagnosticSuppressionDepth = previousSuppression;
        }
    }

    private static TypeResolver? GetDeclaringResolver(TypeSymbol symbol) => symbol switch
    {
        InterfaceSymbol interfaceSymbol => interfaceSymbol.Resolver,
        ClassSymbol classSymbol => classSymbol.Resolver,
        TypeAliasSymbol aliasSymbol => aliasSymbol.Resolver,
        _ => null,
    };

    private void PushDeclaringNamespaceScopes(TypeSymbol symbol)
    {
        var declaringResolver = GetDeclaringResolver(symbol);
        if (declaringResolver is null || ReferenceEquals(declaringResolver, this))
        {
            return;
        }

        var declaration = symbol switch
        {
            InterfaceSymbol interfaceSymbol => (SyntaxNode?)interfaceSymbol.Declaration,
            ClassSymbol classSymbol => classSymbol.Declaration,
            TypeAliasSymbol aliasSymbol => aliasSymbol.Declaration,
            _ => null,
        };
        NamespaceScope? target = null;
        if (declaration is not null &&
            declaringResolver._declarationNamespaces.TryGetValue(declaration, out var mapped))
        {
            target = mapped;
        }
        else
        {
            target = FindNamespaceScopeContaining(
                declaringResolver._namespaces.Values,
                symbol.Name,
                new HashSet<NamespaceScope>(ReferenceEqualityComparer.Instance));
        }

        if (target is null)
        {
            return;
        }

        var chain = declaringResolver.GetNamespaceLookupChain(target);

        for (var i = chain.Count - 1; i >= 0; i--)
        {
            _namespaceScopes.Push(chain[i]);
        }
    }

    private static NamespaceScope? FindNamespaceScopeContaining(
        IEnumerable<NamespaceScope> scopes,
        string name,
        HashSet<NamespaceScope> visited)
    {
        foreach (var scope in scopes)
        {
            if (!visited.Add(scope))
            {
                continue;
            }

            if (scope.Types.ContainsKey(name) || scope.ExportedTypes.ContainsKey(name))
            {
                return scope;
            }

            if (FindNamespaceScopeContaining(scope.Namespaces.Values, name, visited) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static bool HasAnyConcretizedTypeBinding(IReadOnlyDictionary<string, TsType> environment)
    {
        foreach (var pair in environment)
        {
            if (!IsSymbolicTypeBinding(pair.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSymbolicTypeBinding(TsType type) => type switch
    {
        TypeParameterType => true,
        InferTypePlaceholder => true,
        IntersectionType intersection => intersection.Types.Any(IsSymbolicTypeBinding),
        UnionType union => union.Types.Any(IsSymbolicTypeBinding),
        _ => false,
    };

    private static bool ContainsConcretizedTypeBinding(
        TypeSyntax type,
        IReadOnlyDictionary<string, TsType> environment)
    {
        switch (type)
        {
            case TypeReferenceSyntax reference:
                if (reference.TypeArguments.Count == 0 &&
                    reference.TypeName is IdentifierNameSyntax referenceName &&
                    environment.TryGetValue(referenceName.Value, out var bound) &&
                    !IsSymbolicTypeBinding(bound))
                {
                    return true;
                }

                foreach (var argument in reference.TypeArguments)
                {
                    if (ContainsConcretizedTypeBinding(argument, environment))
                    {
                        return true;
                    }
                }

                return false;
            case InferTypeSyntax infer:
                if (environment.TryGetValue(infer.Name.Value, out var inferBound) &&
                    !IsSymbolicTypeBinding(inferBound))
                {
                    return true;
                }

                return infer.Constraint is not null && ContainsConcretizedTypeBinding(infer.Constraint, environment);
            case ArrayTypeSyntax array:
                return ContainsConcretizedTypeBinding(array.ElementType, environment);
            case TupleTypeSyntax tuple:
                return tuple.Elements.Any(element => ContainsConcretizedTypeBinding(element, environment));
            case UnionTypeSyntax union:
                return union.Types.Any(member => ContainsConcretizedTypeBinding(member, environment));
            case IntersectionTypeSyntax intersection:
                return intersection.Types.Any(member => ContainsConcretizedTypeBinding(member, environment));
            case ParenthesizedTypeSyntax parenthesized:
                return ContainsConcretizedTypeBinding(parenthesized.Type, environment);
            case ConditionalTypeSyntax conditional:
                return ContainsConcretizedTypeBinding(conditional.CheckType, environment) ||
                    ContainsConcretizedTypeBinding(conditional.ExtendsType, environment) ||
                    ContainsConcretizedTypeBinding(conditional.TrueType, environment) ||
                    ContainsConcretizedTypeBinding(conditional.FalseType, environment);
            case MappedTypeSyntax mappedType:
                return ContainsConcretizedTypeBinding(mappedType.Constraint, environment) ||
                    (mappedType.NameType is not null && ContainsConcretizedTypeBinding(mappedType.NameType, environment)) ||
                    (mappedType.Type is not null && ContainsConcretizedTypeBinding(mappedType.Type, environment));
            case IndexedAccessTypeSyntax indexedAccess:
                return ContainsConcretizedTypeBinding(indexedAccess.ObjectType, environment) ||
                    ContainsConcretizedTypeBinding(indexedAccess.IndexType, environment);
            case KeyOfTypeSyntax keyOf:
                return ContainsConcretizedTypeBinding(keyOf.Type, environment);
            case TypeOperatorSyntax typeOperator:
                return ContainsConcretizedTypeBinding(typeOperator.Type, environment);
            case TypeQuerySyntax typeQuery:
                return typeQuery.TypeArguments.Any(argument => ContainsConcretizedTypeBinding(argument, environment));
            case TypePredicateSyntax { Type: { } predicateType }:
                return ContainsConcretizedTypeBinding(predicateType, environment);
            case FunctionTypeSyntax functionType:
                if (functionType.TypeParameters.Any(ContainsTypeParameterConcretizedBinding))
                {
                    return true;
                }

                return functionType.Parameters.Any(parameter =>
                        parameter.Type is not null && ContainsConcretizedTypeBinding(parameter.Type, environment)) ||
                    (functionType.ReturnType is not null && ContainsConcretizedTypeBinding(functionType.ReturnType, environment));
            case RestTypeSyntax restType:
                return ContainsConcretizedTypeBinding(restType.Type, environment);
            case OptionalTypeSyntax optionalType:
                return ContainsConcretizedTypeBinding(optionalType.Type, environment);
            case NamedTupleMemberSyntax namedTupleMember:
                return ContainsConcretizedTypeBinding(namedTupleMember.Type, environment);
            case ImportTypeSyntax importType:
                return ContainsConcretizedTypeBinding(importType.Argument, environment) ||
                    importType.TypeArguments.Any(argument => ContainsConcretizedTypeBinding(argument, environment));
            case TemplateLiteralTypeSyntax templateLiteral:
                return templateLiteral.Spans.Any(span => ContainsConcretizedTypeBinding(span.Type, environment));
            case ObjectTypeSyntax objectType:
                return ContainsConcretizedBindingInElements(objectType.Members, environment);
            default:
                return false;
        }

        bool ContainsTypeParameterConcretizedBinding(TypeParameterSyntax parameter) =>
            (parameter.Constraint is not null && ContainsConcretizedTypeBinding(parameter.Constraint, environment)) ||
            (parameter.Default is not null && ContainsConcretizedTypeBinding(parameter.Default, environment));
    }

    private static bool ContainsConcretizedBindingInElements(
        IReadOnlyList<TypeElementSyntax> members,
        IReadOnlyDictionary<string, TsType> environment)
    {
        foreach (var member in members)
        {
            switch (member)
            {
                case PropertySignatureSyntax property:
                    if (property.Type is not null && ContainsConcretizedTypeBinding(property.Type, environment))
                    {
                        return true;
                    }

                    break;
                case MethodSignatureSyntax method:
                    if (method.TypeParameters.Any(parameter =>
                            (parameter.Constraint is not null && ContainsConcretizedTypeBinding(parameter.Constraint, environment)) ||
                            (parameter.Default is not null && ContainsConcretizedTypeBinding(parameter.Default, environment))) ||
                        method.Parameters.Any(parameter =>
                            parameter.Type is not null && ContainsConcretizedTypeBinding(parameter.Type, environment)) ||
                        (method.ReturnType is not null && ContainsConcretizedTypeBinding(method.ReturnType, environment)))
                    {
                        return true;
                    }

                    break;
                case CallSignatureSyntax call:
                    if (call.TypeParameters.Any(parameter =>
                            (parameter.Constraint is not null && ContainsConcretizedTypeBinding(parameter.Constraint, environment)) ||
                            (parameter.Default is not null && ContainsConcretizedTypeBinding(parameter.Default, environment))) ||
                        call.Parameters.Any(parameter =>
                            parameter.Type is not null && ContainsConcretizedTypeBinding(parameter.Type, environment)) ||
                        (call.ReturnType is not null && ContainsConcretizedTypeBinding(call.ReturnType, environment)))
                    {
                        return true;
                    }

                    break;
                case ConstructSignatureSyntax construct:
                    if (construct.TypeParameters.Any(parameter =>
                            (parameter.Constraint is not null && ContainsConcretizedTypeBinding(parameter.Constraint, environment)) ||
                            (parameter.Default is not null && ContainsConcretizedTypeBinding(parameter.Default, environment))) ||
                        construct.Parameters.Any(parameter =>
                            parameter.Type is not null && ContainsConcretizedTypeBinding(parameter.Type, environment)) ||
                        (construct.ReturnType is not null && ContainsConcretizedTypeBinding(construct.ReturnType, environment)))
                    {
                        return true;
                    }

                    break;
                case IndexSignatureSyntax indexSignature:
                    if (ContainsConcretizedTypeBinding(indexSignature.KeyType, environment) ||
                        ContainsConcretizedTypeBinding(indexSignature.ValueType, environment))
                    {
                        return true;
                    }

                    break;
            }
        }

        return false;
    }

    private static TypeSyntax UnwrapParenthesizedType(TypeSyntax type)
    {
        while (type is ParenthesizedTypeSyntax parenthesized)
        {
            type = parenthesized.Type;
        }

        return type;
    }

    private static int GetRequiredClassTypeArgumentCount(ClassSymbol symbol)
    {
        var parameters = symbol.Declaration.TypeParameters;
        var required = 0;
        for (var i = 0; i < parameters.Count; i++)
        {
            if (parameters[i].Default is not null)
            {
                continue;
            }

            var hasMergedDefault = symbol.MergedInterfaces.Any(merged =>
                i < merged.Declaration.TypeParameters.Count &&
                merged.Declaration.TypeParameters[i].Default is not null);
            if (!hasMergedDefault)
            {
                required++;
            }
        }

        return required;
    }

    internal IReadOnlyList<TsType> CompleteClassTypeArguments(ClassSymbol symbol, IReadOnlyList<TsType> suppliedArguments)
    {
        var parameters = symbol.Declaration.TypeParameters;
        if (suppliedArguments.Count >= parameters.Count)
        {
            return suppliedArguments;
        }

        var completed = new List<TsType>(suppliedArguments);
        for (var i = suppliedArguments.Count; i < parameters.Count; i++)
        {
            TypeParameterSyntax? defaultParameter = parameters[i].Default is not null ? parameters[i] : null;
            TypeResolver owner = this;
            IReadOnlyList<TypeParameterSyntax> ownerParameters = parameters;
            if (defaultParameter is null)
            {
                foreach (var merged in symbol.MergedInterfaces)
                {
                    if (i < merged.Declaration.TypeParameters.Count &&
                        merged.Declaration.TypeParameters[i].Default is not null)
                    {
                        defaultParameter = merged.Declaration.TypeParameters[i];
                        owner = merged.Resolver;
                        ownerParameters = merged.Declaration.TypeParameters;
                        break;
                    }
                }
            }

            if (defaultParameter?.Default is null)
            {
                return suppliedArguments;
            }

            var entry = owner.GetResolvedTypeParameterDefault(defaultParameter, ownerParameters);
            if (entry.State == TypeParameterDefaultState.Circular || entry.DefaultType is null)
            {
                completed.Add(PrimitiveType.Unknown);
                continue;
            }

            var slots = new TsType[ownerParameters.Count];
            Array.Fill(slots, ErrorType.Instance);
            for (var j = 0; j < completed.Count && j < slots.Length; j++)
            {
                slots[j] = completed[j];
            }

            completed.Add(owner.InstantiateCachedTypeParameterDefault(
                defaultParameter,
                entry,
                ownerParameters,
                slots));
        }

        return completed;
    }

    private IReadOnlyList<TsType> CompleteInterfaceTypeArguments(
        InterfaceSymbol symbol,
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyList<TsType> suppliedArguments)
    {
        _ = symbol;
        if (suppliedArguments.Count >= parameters.Count)
        {
            return suppliedArguments;
        }

        return CompleteMissingTypeArguments(parameters, suppliedArguments);
    }

    internal TsType ResolveClassHeritageType(
        ExpressionWithTypeArgumentsSyntax heritage,
        IReadOnlyDictionary<string, TsType> environment) =>
        MaterializeHeritageBase(ResolveHeritageType(
            heritage,
            environment,
            preferValueSymbols: true,
            reportTypeArgumentDiagnostics: false));

    internal TsType[] ResolveClassHeritageTypeArguments(
        ExpressionWithTypeArgumentsSyntax heritage,
        IReadOnlyDictionary<string, TsType> environment)
    {
        var environmentKey = BuildTypeEnvironmentKey(environment);
        if (_classHeritageArgumentCache.TryGetValue(heritage, out var cached) &&
            string.Equals(cached.EnvironmentKey, environmentKey, StringComparison.Ordinal))
        {
            return cached.Arguments;
        }

        var arguments = new TsType[heritage.TypeArguments.Count];
        for (var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = ResolveType(heritage.TypeArguments[i], environment);
        }

        _classHeritageArgumentCache[heritage] = (environmentKey, arguments);
        return arguments;
    }

    private static string BuildTypeEnvironmentKey(IReadOnlyDictionary<string, TsType> environment)
    {
        if (environment.Count == 0)
        {
            return string.Empty;
        }

        var names = environment.Keys.ToArray();
        Array.Sort(names, StringComparer.Ordinal);
        var builder = new StringBuilder();
        foreach (var name in names)
        {
            builder.Append(name.Length);
            builder.Append(':');
            builder.Append(name);
            builder.Append('=');
            builder.Append(TypeSymbol.InstantiationKeyPart(environment[name]));
            builder.Append('\n');
        }

        return builder.ToString();
    }

    internal TsType ResolveInterfaceHeritageType(
        InterfaceDeclarationSyntax declaration,
        TypeSyntax heritage,
        IReadOnlyDictionary<string, TsType> environment)
    {
        var pushedNamespaceScopes = PushDeclarationNamespace(declaration);
        try
        {
            return MaterializeHeritageBase(ResolveType(heritage, environment));
        }
        finally
        {
            if (pushedNamespaceScopes > 0)
            {
                PopNamespaceScopes(pushedNamespaceScopes);
            }
        }
    }

    internal TsType ResolveImplementedInterfaceType(
        ExpressionWithTypeArgumentsSyntax heritage,
        IReadOnlyDictionary<string, TsType> environment)
    {
        if (TryCreateQualifiedName(heritage.Expression, out var qualifiedName))
        {
            var arguments = new TsType[heritage.TypeArguments.Count];
            for (var i = 0; i < arguments.Length; i++)
            {
                arguments[i] = ResolveType(heritage.TypeArguments[i], environment);
            }

            return MaterializeHeritageBase(
                ResolveQualifiedTypeReference(
                    qualifiedName,
                    arguments,
                    heritage.Span,
                    environment,
                    heritage.TypeArguments));
        }

        return MaterializeHeritageBase(ResolveHeritageType(heritage, environment));
    }

    private static bool TryCreateQualifiedName(ExpressionSyntax expression, out QualifiedNameSyntax qualifiedName)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        if (expression is PropertyAccessExpressionSyntax { IsOptional: false } access &&
            TryCreateNameSyntax(access.Expression, out var left))
        {
            qualifiedName = new QualifiedNameSyntax(
                access.Source,
                access.Span,
                left,
                access.Name);
            return true;
        }

        qualifiedName = null!;
        return false;
    }

    private static bool TryCreateNameSyntax(ExpressionSyntax expression, out NameSyntax name)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        switch (expression)
        {
            case IdentifierExpressionSyntax identifier:
                name = new IdentifierNameSyntax(identifier.Source, identifier.Span);
                return true;
            case PropertyAccessExpressionSyntax { IsOptional: false } access
                when TryCreateNameSyntax(access.Expression, out var left):
                name = new QualifiedNameSyntax(access.Source, access.Span, left, access.Name);
                return true;
            default:
                name = null!;
                return false;
        }
    }

    private TsType ResolveHeritageType(
        ExpressionWithTypeArgumentsSyntax heritage,
        IReadOnlyDictionary<string, TsType> environment,
        bool preferValueSymbols = false,
        bool reportTypeArgumentDiagnostics = true)
    {
        if (preferValueSymbols)
        {
            _classHeritageConstructable[heritage] = false;
        }

        void MarkConstructable(bool value)
        {
            if (preferValueSymbols)
            {
                _classHeritageConstructable[heritage] = value;
            }
        }

        if (heritage.Expression is ClassExpressionSyntax classExpression)
        {
            MarkConstructable(true);
            return ResolveClassExpressionType(classExpression, environment);
        }

        var arguments = ResolveClassHeritageTypeArguments(heritage, environment);
        if (heritage.Expression is IdentifierExpressionSyntax identifier)
        {
            TsType ResolveValue(ValueSymbol valueSymbol)
            {
                if (valueSymbol.DeclarationTypeSymbol is ClassSymbol declaredClass)
                {
                    MarkConstructable(true);
                    return ResolveTypeSymbol(
                        declaredClass,
                        arguments,
                        heritage.Span,
                        heritage.TypeArguments,
                        environment,
                        heritage,
                        reportTypeArgumentDiagnostics: reportTypeArgumentDiagnostics);
                }

                var valueType = _resolveValueType is not null ? _resolveValueType(valueSymbol) : valueSymbol.Type;
                if (TryExtractHeritageInstanceType(valueType, arguments, out var valueInstance))
                {
                    MarkConstructable(IsConstructableHeritageValueType(valueType));
                    return valueInstance;
                }

                // A heritage value that evaluates to `any` (for example `const base = class {} as any`)
                // is a valid base expression and must not fall through to a misleading TS2304. The
                // same applies to values that already produced an error; avoid a duplicate cascade.
                if (valueType.IsAny || valueType is ErrorType)
                {
                    MarkConstructable(true);
                    return valueType;
                }

                return PrimitiveType.Any;
            }

            bool TryResolveBuiltinArray(out TsType builtinResult)
            {
                if (identifier.Value == "Array")
                {
                    if (arguments.Length == 0)
                    {
                        builtinResult = new ArrayType(PrimitiveType.Any);
                        return true;
                    }

                    if (arguments.Length == 1)
                    {
                        builtinResult = new ArrayType(arguments[0]);
                        return true;
                    }

                    _diagnostics.ReportError(
                        _source,
                        heritage.Expression.Span,
                        2508,
                        DiagnosticMessages.Format(2508));
                    builtinResult = ErrorType.Instance;
                    return true;
                }

                if (identifier.Value == "ReadonlyArray")
                {
                    if (arguments.Length != 1)
                    {
                        _diagnostics.ReportError(_source, heritage.Span, 2314, DiagnosticMessages.Format(2314, "ReadonlyArray<T>", 1));
                        builtinResult = ErrorType.Instance;
                        return true;
                    }

                    builtinResult = new ArrayType(arguments[0], isReadonly: true);
                    return true;
                }

                builtinResult = ErrorType.Instance;
                return false;
            }

            if (!preferValueSymbols && TryResolveBuiltinArray(out var nonValueBuiltin))
            {
                return nonValueBuiltin;
            }

            if (preferValueSymbols)
            {
                if (LookupLocalValue(identifier.Value) is { } localValue)
                {
                    return ResolveValue(localValue);
                }

                foreach (var namespaceScope in _namespaceScopes)
                {
                    if (namespaceScope.Values.TryGetValue(identifier.Value, out var scopedValue))
                    {
                        return ResolveValue(scopedValue);
                    }
                }

                if (_values.TryGetValue(identifier.Value, out var valueSymbol))
                {
                    return ResolveValue(valueSymbol);
                }

                // A type-only local declaration named Array does not hide the global Array
                // constructor from value-space class heritage lookup.
                if (identifier.Value == "Array" && TryResolveBuiltinArray(out var valueBuiltin))
                {
                    MarkConstructable(true);
                    return valueBuiltin;
                }

                foreach (var namespaceScope in _namespaceScopes)
                {
                    if (namespaceScope.Types.TryGetValue(identifier.Value, out var scopedType))
                    {
                        return ResolveTypeSymbol(
                            scopedType,
                            arguments,
                            heritage.Span,
                            heritage.TypeArguments,
                            environment,
                            heritage,
                            reportTypeArgumentDiagnostics: reportTypeArgumentDiagnostics);
                    }
                }

                if (_types.TryGetValue(identifier.Value, out var localType))
                {
                    return ResolveTypeSymbol(
                        localType,
                        arguments,
                        heritage.Span,
                        heritage.TypeArguments,
                        environment,
                        heritage,
                        reportTypeArgumentDiagnostics: reportTypeArgumentDiagnostics);
                }

                if (identifier.Value == "ReadonlyArray" && TryResolveBuiltinArray(out var readonlyBuiltin))
                {
                    MarkConstructable(true);
                    return readonlyBuiltin;
                }
            }
            else
            {
                foreach (var namespaceScope in _namespaceScopes)
                {
                    if (namespaceScope.Types.TryGetValue(identifier.Value, out var scopedType))
                    {
                        return ResolveTypeSymbol(
                            scopedType,
                            arguments,
                            heritage.Span,
                            heritage.TypeArguments,
                            environment,
                            heritage,
                            reportTypeArgumentDiagnostics: reportTypeArgumentDiagnostics);
                    }

                    if (namespaceScope.Values.TryGetValue(identifier.Value, out var scopedValue))
                    {
                        return ResolveValue(scopedValue);
                    }
                }

                if (_types.TryGetValue(identifier.Value, out var symbol) ||
                    (_libraries is not null && _libraries.TryGetType(identifier.Value, out symbol)))
                {
                    return ResolveTypeSymbol(
                        symbol!,
                        arguments,
                        heritage.Span,
                        heritage.TypeArguments,
                        environment,
                        heritage,
                        reportTypeArgumentDiagnostics: reportTypeArgumentDiagnostics);
                }

                if (_values.TryGetValue(identifier.Value, out var valueSymbol))
                {
                    return ResolveValue(valueSymbol);
                }
            }

            if (_libraries is not null && _libraries.TryGetType(identifier.Value, out var librarySymbol))
            {
                return ResolveTypeSymbol(
                    librarySymbol,
                    arguments,
                    heritage.Span,
                    heritage.TypeArguments,
                    environment,
                    heritage,
                    reportTypeArgumentDiagnostics: reportTypeArgumentDiagnostics);
            }

            if (HeritageExpressionEvaluator is not null)
            {
                var evaluated = HeritageExpressionEvaluator(identifier, environment);
                if (TryExtractHeritageInstanceType(evaluated, arguments, out var evaluatedInstance))
                {
                    MarkConstructable(evaluated is not null && IsConstructableHeritageValueType(evaluated));
                    return evaluatedInstance;
                }

                if (evaluated is not null && (evaluated.IsAny || evaluated is ErrorType))
                {
                    MarkConstructable(true);
                    return evaluated;
                }
            }

            _diagnostics.ReportError(_source, heritage.Expression.Span, 2304, DiagnosticMessages.Format(2304, identifier.Value));
            return ErrorType.Instance;
        }

        if (HeritageExpressionEvaluator is not null)
        {
            var evaluated = HeritageExpressionEvaluator(heritage.Expression, environment);
            if (TryExtractHeritageInstanceType(evaluated, arguments, out var evaluatedInstance))
            {
                MarkConstructable(evaluated is not null && IsConstructableHeritageValueType(evaluated));
                return evaluatedInstance;
            }
        }

        return PrimitiveType.Any;
    }

    // Provenance: pinned typescript-go internal/checker/checker.go
    // getBaseConstructorTypeOfClass and resolveBaseTypesOfClass accept `any`, a constructable
    // object, or an object/intersection with a construct signature. Type-only heritage such as
    // `extends Interface` never contributes a resolved base type.
    private static bool IsConstructableHeritageValueType(TsType rawType, int depth = 0)
    {
        if (depth > 16)
        {
            return false;
        }

        return TypeRelations.Materialize(rawType) switch
        {
            ErrorType or PrimitiveType { DisplayName: "any" or "never" } => true,
            ConstructorType => true,
            ObjectType objectType => objectType.ConstructSignatures.Count > 0,
            UnionType union => union.Types.All(member =>
                IsConstructableHeritageValueType(member, depth + 1)),
            IntersectionType intersection => intersection.Types.Any(member =>
                IsConstructableHeritageValueType(member, depth + 1)),
            TypeParameterType parameter => parameter.Constraint is null ||
                IsConstructableHeritageValueType(parameter.Constraint, depth + 1),
            _ => false,
        };
    }

    private static bool TryExtractHeritageInstanceType(TsType? type, IReadOnlyList<TsType> arguments, out TsType instanceType)
    {
        type = type is null ? null : TypeRelations.Materialize(type);
        if (type is not null && TryGetConstructSignature(type, arguments.Count, out var typeParameters, out var signatureInstance))
        {
            // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
            // internal/checker/checker.go getInstantiatedConstructorsForTypeArguments
            // (19389-19408) and fillMissingTypeArguments (22077-22095).
            var mapper = CreateHeritageTypeParameterMapper(typeParameters, arguments);
            instanceType = TypeRelations.Materialize(TypeRelations.Substitute(signatureInstance, mapper));
            return true;
        }

        if (type is ObjectType { ConstructSignatures.Count: 0 } objectType)
        {
            instanceType = objectType;
            return true;
        }

        instanceType = PrimitiveType.Any;
        return false;
    }

    private static bool TryGetConstructSignature(
        TsType rawType,
        int typeArgumentCount,
        out IReadOnlyList<TypeParameterType> typeParameters,
        out TsType instanceType)
    {
        var type = TypeRelations.Materialize(rawType);
        switch (type)
        {
            case ConstructorType constructor:
                if (typeArgumentCount < GetMinimumTypeArgumentCount(constructor.TypeParameters) ||
                    typeArgumentCount > constructor.TypeParameters.Count)
                {
                    break;
                }

                typeParameters = constructor.TypeParameters;
                instanceType = constructor.InstanceType;
                return true;
            case ObjectType { ConstructSignatures.Count: > 0 } constructable:
                foreach (var signature in constructable.ConstructSignatures)
                {
                    if (typeArgumentCount < GetMinimumTypeArgumentCount(signature.TypeParameters) ||
                        typeArgumentCount > signature.TypeParameters.Count)
                    {
                        continue;
                    }

                    typeParameters = signature.TypeParameters;
                    instanceType = signature.InstanceType;
                    return true;
                }

                break;
            case IntersectionType intersection:
                foreach (var member in intersection.Types)
                {
                    if (TryGetConstructSignature(member, typeArgumentCount, out typeParameters, out instanceType))
                    {
                        return true;
                    }
                }

                break;
        }

        typeParameters = [];
        instanceType = PrimitiveType.Any;
        return false;
    }

    private static int GetMinimumTypeArgumentCount(IReadOnlyList<TypeParameterType> typeParameters)
    {
        var minimum = 0;
        for (var i = 0; i < typeParameters.Count; i++)
        {
            if (typeParameters[i].DefaultType is null)
            {
                minimum++;
            }
        }

        return minimum;
    }

    private static TypeMapper CreateHeritageTypeParameterMapper(
        IReadOnlyList<TypeParameterType> parameters,
        IReadOnlyList<TsType> arguments)
    {
        if (parameters.Count == 0)
        {
            return TypeMapper.Unknown;
        }

        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go fillMissingTypeArguments seeds errorType slots before
        // instantiating defaults, which lets later defaults reference earlier supplied or
        // defaulted arguments and keeps self-referential defaults from escaping as free T.
        var completed = new TsType[parameters.Count];
        Array.Fill(completed, ErrorType.Instance);
        for (var i = 0; i < completed.Length; i++)
        {
            if (i < arguments.Count)
            {
                completed[i] = arguments[i];
                continue;
            }

            if (parameters[i].DefaultType is not { } defaultType)
            {
                continue;
            }

            completed[i] = TypeRelations.Materialize(
                TypeRelations.Substitute(defaultType, CreateTypeParameterMapper(parameters, completed)));
        }

        return CreateTypeParameterMapper(parameters, completed);
    }

    private static TypeMapper CreateTypeParameterMapper(
        IReadOnlyList<TypeParameterType> parameters,
        IReadOnlyList<TsType> arguments)
    {
        var count = Math.Min(parameters.Count, arguments.Count);
        if (count == 0)
        {
            return TypeMapper.Unknown;
        }

        var sources = new TsType[count];
        var targets = new TsType[count];
        for (var i = 0; i < count; i++)
        {
            sources[i] = parameters[i];
            targets[i] = arguments[i];
        }

        return TypeMapper.Create(sources, targets);
    }

    private static int FindPropertyIndex(List<TsProperty> properties, TsPropertyKey key)
    {
        for (var i = 0; i < properties.Count; i++)
        {
            if (properties[i].Key == key)
            {
                return i;
            }
        }

        return -1;
    }

    private static void AddOrReplaceProperty(
        List<TsProperty> properties,
        string name,
        TsType type,
        bool isOptional,
        bool isReadonly,
        CheckFlags checkFlags = CheckFlags.None,
        string? declarationName = null,
        TextSpan? nameSpan = null,
        TextSpan? typeSpan = null,
        SyntaxNode? declaration = null,
        SyntaxNode? firstDeclaration = null,
        TsPropertyKey? key = null,
        bool isSymbolKey = false,
        TsType? symbolKeyType = null,
        TsType? computedNameType = null)
    {
        var propertyKey = key ?? (isSymbolKey ? TsPropertyKey.Symbol(name) : TsPropertyKey.Named(name));
        var index = FindPropertyIndex(properties, propertyKey);

        var property = new TsProperty(
            name,
            type,
            isOptional,
            isReadonly,
            declarationName,
            nameSpan,
            typeSpan,
            checkFlags,
            declaration,
            IsSymbolKey: isSymbolKey,
            FirstDeclaration: firstDeclaration)
        {
            Key = propertyKey,
            SymbolKeyType = symbolKeyType,
            ComputedNameType = computedNameType,
        };
        if (index >= 0)
        {
            properties[index] = property;
        }
        else
        {
            properties.Add(property);
        }
    }

    internal static CheckFlags GetAccessibilityCheckFlags(SyntaxModifiers modifiers)
    {
        var flags = CheckFlags.None;
        if ((modifiers & SyntaxModifiers.Private) != 0)
        {
            flags |= CheckFlags.ContainsPrivate;
        }
        else if ((modifiers & SyntaxModifiers.Protected) != 0)
        {
            flags |= CheckFlags.ContainsProtected;
        }
        else
        {
            flags |= CheckFlags.ContainsPublic;
        }

        if ((modifiers & SyntaxModifiers.Static) != 0)
        {
            flags |= CheckFlags.ContainsStatic;
        }

        return flags;
    }

    private TsType ResolveQualifiedTypeReference(
        QualifiedNameSyntax qualifiedName,
        IReadOnlyList<TsType> arguments,
        TextSpan referenceSpan,
        IReadOnlyDictionary<string, TsType> environment,
        IReadOnlyList<TypeSyntax>? typeArgumentSyntaxes = null,
        SyntaxNode? constraintCheckNode = null)
    {
        var segments = GetQualifiedNameSegments(qualifiedName);
        var segmentSpans = GetQualifiedNameSegmentSpans(qualifiedName);
        var root = segments[0];
        NamespaceScope? localScope = null;
        if (_namespaces.TryGetValue(root, out var topLevelScope))
        {
            localScope = topLevelScope;
        }
        else
        {
            foreach (var declarationScope in _namespaceScopes)
            {
                for (var candidate = declarationScope; candidate is not null; candidate = candidate.Parent)
                {
                    if (string.Equals(candidate.Name, root, StringComparison.Ordinal))
                    {
                        localScope = candidate;
                        break;
                    }

                    if (candidate.Namespaces.TryGetValue(root, out var nestedScope))
                    {
                        localScope = nestedScope;
                        break;
                    }
                }

                if (localScope is not null)
                {
                    break;
                }
            }
        }

        if (localScope is not null)
        {
            localScope = ResolveNamespaceAlias(localScope);
            // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
            // internal/checker/checker.go resolveQualifiedName resolves each right-hand name in
            // getExportsOfSymbol(namespace), never the namespace's local symbol table.
            for (var i = 1; i < segments.Count; i++)
            {
                var segment = segments[i];
                if (i == segments.Count - 1)
                {
                    if (localScope.ExportedTypes.TryGetValue(segment, out var localType))
                    {
                        return ResolveTypeSymbol(localType, arguments, referenceSpan, typeArgumentSyntaxes, environment, constraintCheckNode);
                    }

                    if (localScope.ExportedValues.TryGetValue(segment, out var localValue))
                    {
                        return ResolveLinkedValueType(localValue) is ModuleNamespaceType
                            ? ReportTypeOnlyNamespace(qualifiedName.Right.Span, 2709, string.Join(".", segments))
                            : ReportTypeOnlyNamespace(qualifiedName.Right.Span, 2749, string.Join(".", segments));
                    }

                    if (i == 1 && TryGetRootEnumSymbol(root, referenceSpan, out var rootEnum))
                    {
                        return ResolveEnumMemberReference(rootEnum, segment, qualifiedName);
                    }

                    ReportNamespaceMemberMissing(GetQualifiedNamespaceName(localScope), segment, segmentSpans[i]);
                    return ErrorType.Instance;
                }

                if (localScope.Namespaces.TryGetValue(segment, out var nestedScope))
                {
                    if (!localScope.ExportedNamespaces.Contains(segment))
                    {
                        ReportNamespaceMemberMissing(GetQualifiedNamespaceName(localScope), segment, segmentSpans[i]);
                        return ErrorType.Instance;
                    }

                    localScope = ResolveNamespaceAlias(nestedScope);
                    continue;
                }

                if (i == segments.Count - 2 &&
                    TryGetLocalEnumSymbol(localScope, segment, referenceSpan, out var localEnum))
                {
                    return ResolveEnumMemberReference(localEnum, segments[i + 1], qualifiedName);
                }

                if (i < segments.Count - 1 && localScope.ExportedTypes.TryGetValue(segment, out var namespaceMemberType))
                {
                    var propertyName = segments[i + 1];
                    if (TypeHasProperty(namespaceMemberType.Type, propertyName))
                    {
                        _diagnostics.ReportError(
                            _source,
                            segmentSpans[i + 1],
                            2713,
                            DiagnosticMessages.Format(2713, namespaceMemberType.Name, propertyName));
                    }
                    else
                    {
                        _diagnostics.ReportError(_source, segmentSpans[i], 2702, DiagnosticMessages.Format(2702, namespaceMemberType.Name));
                    }

                    return ErrorType.Instance;
                }

                ReportNamespaceMemberMissing(GetQualifiedNamespaceName(localScope), segment, segmentSpans[i]);
                return ErrorType.Instance;
            }
        }

        if (root == "globalThis" && segments.Count >= 2)
        {
            return ResolveGlobalThisQualifiedTypeReference(
                qualifiedName,
                segments,
                segmentSpans,
                arguments,
                referenceSpan,
                environment,
                typeArgumentSyntaxes,
                constraintCheckNode);
        }

        if (segments.Count >= 2 &&
            FindGlobalNamespaceScope(segments, segments.Count - 1) is { } namespacePrefix)
        {
            if (namespacePrefix.ExportedTypes.TryGetValue(segments[^1], out var prefixedType))
            {
                return ResolveTypeSymbol(prefixedType, arguments, referenceSpan, typeArgumentSyntaxes, environment, constraintCheckNode);
            }

            if (namespacePrefix.ExportedValues.TryGetValue(segments[^1], out var prefixedValue))
            {
                return ResolveLinkedValueType(prefixedValue) is ModuleNamespaceType
                    ? ReportTypeOnlyNamespace(qualifiedName.Right.Span, 2709, string.Join(".", segments))
                    : ReportTypeOnlyNamespace(qualifiedName.Right.Span, 2749, string.Join(".", segments));
            }
        }

        localScope ??= FindGlobalNamespaceScope([root]);
        if (localScope is not null)
        {
            localScope = ResolveNamespaceAlias(localScope);
            for (var i = 1; i < segments.Count; i++)
            {
                var segment = segments[i];
                if (i == segments.Count - 1)
                {
                    if (localScope.ExportedTypes.TryGetValue(segment, out var globalType))
                    {
                        return ResolveTypeSymbol(globalType, arguments, referenceSpan, typeArgumentSyntaxes, environment, constraintCheckNode);
                    }

                    break;
                }

                if (!localScope.Namespaces.TryGetValue(segment, out var nestedScope))
                {
                    break;
                }

                localScope = ResolveNamespaceAlias(nestedScope);
            }
        }

        if (!TryGetNamespaceType(root, out var namespaceType, out var alreadyReported, allowUmdNamespaceType: true))
        {
            if (TryGetRootEnumSymbol(root, referenceSpan, out var rootEnum))
            {
                return ResolveEnumMemberReference(rootEnum, segments[^1], qualifiedName);
            }

            if (TryGetTypeNamespaceRoot(root, environment, out var rootType, out var rootTypeName))
            {
                var propertyName = segments[1];
                if (TypeHasProperty(rootType, propertyName))
                {
                    _diagnostics.ReportError(
                        _source,
                        TextSpan.FromBounds(segmentSpans[0].Start, segmentSpans[1].End),
                        2713,
                        DiagnosticMessages.Format(2713, rootTypeName, propertyName));
                }
                else
                {
                    _diagnostics.ReportError(_source, segmentSpans[0], 2702, DiagnosticMessages.Format(2702, rootTypeName));
                }

                return ErrorType.Instance;
            }

            if (!alreadyReported)
            {
                if (root is "any" or "unknown" or "never" or "number" or "bigint" or "boolean" or
                    "string" or "symbol" or "undefined" or "object")
                {
                    // Provenance: internal/checker/checker.go resolveEntityName reports a
                    // primitive keyword used as a qualified value/namespace root as TS2693
                    // only when no namespace with that name is in scope.
                    _diagnostics.ReportError(
                        _source,
                        segmentSpans[0],
                        2693,
                        DiagnosticMessages.Format(2693, root));
                    return ErrorType.Instance;
                }

                _diagnostics.ReportError(_source, referenceSpan, 2503, DiagnosticMessages.Format(2503, root));
            }

            return ErrorType.Instance;
        }

        if (QueryRecorder is not null)
        {
            // Qualified module-namespace type names are not represented as ordinary
            // indexed type-reference facts. Record their spans so queries fail closed at
            // any segment instead of treating the shared name as a missing symbol.
            foreach (var segmentSpan in segmentSpans)
            {
                QueryRecorder.RecordUnsupportedMemberAccess(_source, segmentSpan);
            }
        }

        for (var i = 1; i < segments.Count; i++)
        {
            var segment = segments[i];
            var lookup = namespaceType.Target.Context.LookupExport(namespaceType.Target, segment);
            if (lookup.Status != ExportLookupStatus.Found || lookup.Binding is not { } binding)
            {
                if (i < segments.Count - 1 &&
                    namespaceType.Target.Module.IsDeclarationFile &&
                    namespaceType.Target.GetNestedNamespaceBinder(segment) is { } nestedBinder)
                {
                    namespaceType = new ModuleNamespaceType(
                        nestedBinder,
                        namespaceType.IsTypeOnlyImport,
                        namespaceType.IsCjsModuleExports);
                    continue;
                }

                ReportNamespaceMemberMissing(namespaceType, segment, qualifiedName.Right.Span);
                return ErrorType.Instance;
            }

            if (QueryRecorder is not null)
            {
                MarkQualifiedNamespaceTypeMemberUnsupported(namespaceType.Target, segment);
            }

            if (i == segments.Count - 1)
            {
                if (binding.TypeSymbol is { } typeSymbol)
                {
                    return ResolveTypeSymbol(typeSymbol, arguments, referenceSpan, typeArgumentSyntaxes, environment, constraintCheckNode);
                }

                if (binding.ValueSymbol is { } valueSymbol)
                {
                    var valueType = ResolveLinkedValueType(binding.Owner, valueSymbol);
                    if (valueType is ModuleNamespaceType)
                    {
                        _diagnostics.ReportError(_source, qualifiedName.Right.Span, 2709, DiagnosticMessages.Format(2709, string.Join(".", segments)));
                    }
                    else
                    {
                        _diagnostics.ReportError(_source, qualifiedName.Right.Span, 2749, DiagnosticMessages.Format(2749, string.Join(".", segments)));
                    }

                    return ErrorType.Instance;
                }

                ReportNamespaceMemberMissing(namespaceType, segment, qualifiedName.Right.Span);
                return ErrorType.Instance;
            }

            if (binding.ValueSymbol is not null &&
                ResolveLinkedValueType(binding.Owner, binding.ValueSymbol) is ModuleNamespaceType nestedNamespace)
            {
                namespaceType = nestedNamespace;
                continue;
            }

            if (i == segments.Count - 2 &&
                TryGetEnumSymbol(binding.TypeSymbol, binding.ValueSymbol, referenceSpan, out var exportedEnum))
            {
                return ResolveEnumMemberReference(exportedEnum, segments[i + 1], qualifiedName);
            }

            ReportNamespaceMemberMissing(namespaceType, segment, qualifiedName.Right.Span);
            return ErrorType.Instance;
        }

        return ErrorType.Instance;
    }

    private void MarkQualifiedNamespaceTypeMemberUnsupported(ModuleBinder target, string memberName)
    {
        if (QueryRecorder is not { } recorder)
        {
            return;
        }

        var resolution = target.ResolveQueryExport(memberName);
        if (resolution.IsSupported)
        {
            if (resolution.HasType && resolution.TypeIdentity is not null)
            {
                recorder.MarkQuerySymbolUnsupported(resolution.TypeIdentity);
            }
            else if (resolution.HasValue && resolution.ValueIdentity is not null)
            {
                recorder.MarkQuerySymbolUnsupported(resolution.ValueIdentity);
            }

            return;
        }

        if (!resolution.MarkCanonicalTargetUnsupported)
        {
            return;
        }

        var lookup = target.Context.LookupExport(target, memberName);
        if (lookup.Status != ExportLookupStatus.Found || lookup.Binding is not { } binding)
        {
            return;
        }

        if (binding.TypeSymbol is { } typeSymbol)
        {
            recorder.MarkQuerySymbolUnsupported(typeSymbol);
        }
        else if (binding.ValueSymbol is { } valueSymbol)
        {
            recorder.MarkQuerySymbolUnsupported(valueSymbol);
        }
    }

    // Provenance: pinned typescript-go internal/checker/checker.go checker.go
    // globalThisSymbol.Exports = c.globals and resolveQualifiedName resolve each member of a
    // qualified type name through the exported namespace symbols. `globalThis` itself is a
    // module symbol whose exports are the program globals, including bundled library types.
    private TsType ResolveGlobalThisQualifiedTypeReference(
        QualifiedNameSyntax qualifiedName,
        IReadOnlyList<string> segments,
        IReadOnlyList<TextSpan> segmentSpans,
        IReadOnlyList<TsType> arguments,
        TextSpan referenceSpan,
        IReadOnlyDictionary<string, TsType> environment,
        IReadOnlyList<TypeSyntax>? typeArgumentSyntaxes,
        SyntaxNode? constraintCheckNode)
    {
        if (segments.Count < 2)
        {
            _diagnostics.ReportError(
                _source,
                segmentSpans[0],
                2709,
                DiagnosticMessages.Format(2709, "globalThis"));
            return ErrorType.Instance;
        }

        if (segments.Count == 2)
        {
            var memberName = segments[1];
            if (GlobalTypeLookup?.Invoke(memberName) is { } globalType)
            {
                return ResolveTypeSymbol(
                    globalType,
                    arguments,
                    referenceSpan,
                    typeArgumentSyntaxes,
                    environment,
                    constraintCheckNode);
            }

            if (TryGetGlobalThisValue(memberName, out var globalValue) &&
                HasRuntimeGlobalThisValue(globalValue))
            {
                return ReportTypeOnlyNamespace(qualifiedName.Span, 2749, string.Join(".", segments));
            }

            return ReportMissingGlobalThisNamespaceTypeMember(
                "globalThis",
                memberName,
                segmentSpans[1],
                GlobalExportNamesLookup?.Invoke() ?? Array.Empty<string>());
        }

        if (!TryResolveGlobalThisNamespaceRoot(segments[1], out var currentScope, out var currentDisplayName))
        {
            return ReportMissingGlobalThisNamespaceTypeMember(
                "globalThis",
                segments[1],
                segmentSpans[1],
                GlobalExportNamesLookup?.Invoke() ?? Array.Empty<string>());
        }

        for (var i = 2; i < segments.Count - 1; i++)
        {
            if (!TryResolveExportedNamespace(
                    currentScope,
                    segments[i],
                    currentDisplayName,
                    out var nestedScope,
                    out var nestedDisplayName))
            {
                return ReportMissingGlobalThisNamespaceTypeMember(
                    currentDisplayName,
                    segments[i],
                    segmentSpans[i],
                    EnumerateNamespaceExportNames(currentScope));
            }

            currentScope = nestedScope;
            currentDisplayName = nestedDisplayName;
        }

        var lastSegment = segments[^1];
        if (currentScope.ExportedTypes.TryGetValue(lastSegment, out var exportedType))
        {
            return ResolveTypeSymbol(
                exportedType,
                arguments,
                referenceSpan,
                typeArgumentSyntaxes,
                environment,
                constraintCheckNode);
        }

        if (currentScope.ExportedValues.TryGetValue(lastSegment, out var exportedValue) &&
            HasRuntimeGlobalThisValue(exportedValue))
        {
            return ReportTypeOnlyNamespace(qualifiedName.Span, 2749, string.Join(".", segments));
        }

        return ReportMissingGlobalThisNamespaceTypeMember(
            currentDisplayName,
            lastSegment,
            segmentSpans[^1],
            EnumerateNamespaceExportNames(currentScope));
    }

    private bool TryResolveGlobalThisNamespaceRoot(
        string memberName,
        out NamespaceScope scope,
        out string displayName)
    {
        ModuleNamespaceType? moduleNamespace = null;
        if (TryGetGlobalThisValue(memberName, out var value))
        {
            moduleNamespace = ResolveLinkedValueType(value) as ModuleNamespaceType;
        }

        if (FindGlobalOnlyNamespaceScope([memberName]) is { } globalScope)
        {
            scope = globalScope;
            displayName = moduleNamespace is not null
                ? GetGlobalNamespaceDisplayName(moduleNamespace, globalScope.Name)
                : globalScope.Name;
            return true;
        }

        if (moduleNamespace is not null)
        {
            scope = moduleNamespace.Target.CreateExportedNamespaceScope(memberName);
            displayName = GetGlobalNamespaceDisplayName(moduleNamespace, memberName);
            return true;
        }

        scope = null!;
        displayName = memberName;
        return false;
    }

    private bool TryResolveExportedNamespace(
        NamespaceScope scope,
        string memberName,
        string currentDisplayName,
        out NamespaceScope nestedScope,
        out string nestedDisplayName)
    {
        var hasExportedEntry =
            scope.ExportedValues.ContainsKey(memberName) ||
            scope.ExportedTypes.ContainsKey(memberName) ||
            scope.ExportedNamespaces.Contains(memberName) ||
            scope.NamespaceValueDeclarations.ContainsKey(memberName);
        if (hasExportedEntry && scope.Namespaces.TryGetValue(memberName, out nestedScope!))
        {
            nestedDisplayName = currentDisplayName + "." + memberName;
            return true;
        }

        if ((scope.ExportedValues.TryGetValue(memberName, out var exportedValue) ||
             scope.NamespaceValueDeclarations.TryGetValue(memberName, out exportedValue!)) &&
            ResolveLinkedValueType(exportedValue) is ModuleNamespaceType moduleNamespace)
        {
            nestedScope = moduleNamespace.Target.CreateExportedNamespaceScope(memberName);
            nestedDisplayName = GetGlobalNamespaceDisplayName(
                moduleNamespace,
                currentDisplayName + "." + memberName);
            return true;
        }

        if (scope.Namespaces.TryGetValue(memberName, out nestedScope!) &&
            (scope.ExportedNamespaces.Contains(memberName) ||
             scope.ExportedTypes.ContainsKey(memberName) ||
             scope.ExportedValues.ContainsKey(memberName)))
        {
            nestedDisplayName = currentDisplayName + "." + memberName;
            return true;
        }

        nestedScope = null!;
        nestedDisplayName = currentDisplayName;
        return false;
    }

    private static string GetGlobalNamespaceDisplayName(ModuleNamespaceType namespaceType, string fallback)
    {
        var path = namespaceType.Target.NamespacePath;
        return path.Count > 0 ? string.Join(".", path) : fallback;
    }

    private bool HasRuntimeGlobalThisValue(ValueSymbol value)
    {
        var valueType = TypeRelations.Materialize(ResolveLinkedValueType(value));
        if (valueType is ModuleNamespaceType moduleNamespace &&
            moduleNamespace.Target.Module.FilePath.Contains("::", StringComparison.Ordinal))
        {
            return moduleNamespace.Target.HasInstantiatedNamespaceMembersIncludingMerged();
        }

        return true;
    }

    private TsType ReportMissingGlobalThisNamespaceTypeMember(
        string namespaceDisplayName,
        string memberName,
        TextSpan memberSpan,
        IReadOnlyCollection<string> candidates)
    {
        var suggestion = GetSpellingSuggestion(memberName, candidates);
        if (suggestion is not null)
        {
            _diagnostics.ReportError(
                _source,
                memberSpan,
                2724,
                DiagnosticMessages.Format(2724, namespaceDisplayName, memberName, suggestion));
        }
        else
        {
            _diagnostics.ReportError(
                _source,
                memberSpan,
                2694,
                DiagnosticMessages.Format(2694, namespaceDisplayName, memberName));
        }

        return ErrorType.Instance;
    }

    private static IReadOnlyCollection<string> EnumerateNamespaceExportNames(NamespaceScope scope)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        names.UnionWith(scope.ExportedTypes.Keys);
        names.UnionWith(scope.ExportedValues.Keys);
        names.UnionWith(scope.ExportedNamespaces);
        foreach (var pair in scope.Namespaces)
        {
            if (scope.ExportedNamespaces.Contains(pair.Key) ||
                scope.ExportedValues.ContainsKey(pair.Key) ||
                scope.ExportedTypes.ContainsKey(pair.Key))
            {
                names.Add(pair.Key);
            }
        }

        return names;
    }

    // Provenance: pinned typescript-go internal/core/core.go GetSpellingSuggestion.
    private static string? GetSpellingSuggestion(string name, IEnumerable<string> candidates) =>
        GetSpellingSuggestion(name, candidates, preferFirstOnTie: false);

    // Property candidates follow the pinned checker's declaration-order symbol ordering.
    internal static string? GetSpellingSuggestionForOrderedCandidates(string name, IEnumerable<string> candidates) =>
        GetSpellingSuggestion(name, candidates, preferFirstOnTie: true);

    private static string? GetSpellingSuggestion(
        string name,
        IEnumerable<string> candidates,
        bool preferFirstOnTie)
    {
        var nameRunes = name.EnumerateRunes().ToArray();
        var maximumLengthDifference = Math.Max(2, (int)(nameRunes.Length * 0.34));
        var bestDistance = Math.Floor(nameRunes.Length * 0.4) + 0.9;
        string? bestCandidate = null;
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrEmpty(candidate) || string.Equals(candidate, name, StringComparison.Ordinal))
            {
                continue;
            }

            var candidateRunes = candidate.EnumerateRunes().ToArray();
            // Provenance: pinned typescript-go internal/core/core.go
            // getSpellingSuggestion compares len(candidateName) (UTF-8 bytes) with
            // len(runeName) (runes), and uses the byte count for the short-name cutoff.
            var candidateByteLength = Encoding.UTF8.GetByteCount(candidate);
            var maxLength = Math.Max(candidateByteLength, nameRunes.Length);
            var minLength = Math.Min(candidateByteLength, nameRunes.Length);
            if (maxLength - minLength > maximumLengthDifference)
            {
                continue;
            }

            if (candidateByteLength < 3 &&
                !string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var distance = WeightedLevenshteinDistance(nameRunes, candidateRunes, bestDistance);
            if (distance < 0)
            {
                continue;
            }

            if (distance < bestDistance ||
                distance == bestDistance &&
                (bestCandidate is null ||
                 (!preferFirstOnTie && string.CompareOrdinal(candidate, bestCandidate) < 0)))
            {
                bestDistance = distance;
                bestCandidate = candidate;
            }
        }

        return bestCandidate;
    }

    private static double WeightedLevenshteinDistance(Rune[] left, Rune[] right, double maxDistance)
    {
        var previous = new double[right.Length + 1];
        var current = new double[right.Length + 1];
        for (var j = 0; j <= right.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= left.Length; i++)
        {
            current[0] = i;
            var columnMinimum = (double)i;
            for (var j = 1; j <= right.Length; j++)
            {
                var substitutionDistance = Rune.ToLowerInvariant(left[i - 1]) == Rune.ToLowerInvariant(right[j - 1])
                    ? previous[j - 1] + 0.1
                    : previous[j - 1] + 2;
                var distance = left[i - 1] == right[j - 1]
                    ? previous[j - 1]
                    : Math.Min(previous[j] + 1, Math.Min(current[j - 1] + 1, substitutionDistance));
                current[j] = distance;
                columnMinimum = Math.Min(columnMinimum, distance);
            }

            if (columnMinimum > maxDistance)
            {
                return -1;
            }

            (previous, current) = (current, previous);
        }

        return previous[right.Length] <= maxDistance ? previous[right.Length] : -1;
    }

    private TsType ResolveEnumMemberReference(EnumSymbol enumSymbol, string memberName, QualifiedNameSyntax qualifiedName)
    {
        if (TryGetEnumMemberType(enumSymbol, memberName, out var memberType))
        {
            return memberType;
        }

        _diagnostics.ReportError(
            _source,
            qualifiedName.Right.Span,
            2694,
            DiagnosticMessages.Format(2694, enumSymbol.Name, memberName));
        return ErrorType.Instance;
    }

    private bool TryGetRootEnumSymbol(string name, TextSpan referenceSpan, out EnumSymbol enumSymbol)
    {
        TypeSymbol? symbol = null;
        if (_types.TryGetValue(name, out var localType))
        {
            symbol = localType;
        }
        else if (_libraries is not null && _libraries.TryGetType(name, out var libraryType))
        {
            symbol = libraryType;
        }

        if (symbol is not null)
        {
            return TryUnwrapEnumSymbol(symbol, referenceSpan, out enumSymbol);
        }

        enumSymbol = null!;
        return false;
    }

    private bool TryGetLocalEnumSymbol(
        NamespaceScope scope,
        string name,
        TextSpan referenceSpan,
        out EnumSymbol enumSymbol)
    {
        if (scope.ExportedTypes.TryGetValue(name, out var type) && TryUnwrapEnumSymbol(type, referenceSpan, out enumSymbol))
        {
            return true;
        }

        if (scope.ExportedValues.TryGetValue(name, out var value))
        {
            return TryGetEnumSymbol(null, value, referenceSpan, out enumSymbol);
        }

        enumSymbol = null!;
        return false;
    }

    private bool TryGetEnumSymbol(
        TypeSymbol? typeSymbol,
        ValueSymbol? valueSymbol,
        TextSpan referenceSpan,
        out EnumSymbol enumSymbol)
    {
        if (typeSymbol is not null && TryUnwrapEnumSymbol(typeSymbol, referenceSpan, out enumSymbol))
        {
            return true;
        }

        if (valueSymbol?.DeclarationTypeSymbol is EnumSymbol declarationEnum)
        {
            enumSymbol = declarationEnum;
            return true;
        }

        enumSymbol = null!;
        return false;
    }

    private bool TryUnwrapEnumSymbol(TypeSymbol symbol, TextSpan referenceSpan, out EnumSymbol enumSymbol)
    {
        if (symbol is EnumSymbol direct)
        {
            enumSymbol = direct;
            return true;
        }

        if (symbol is ImportedTypeSymbol && UnwrapImportedType(symbol, referenceSpan) is EnumSymbol imported)
        {
            enumSymbol = imported;
            return true;
        }

        enumSymbol = null!;
        return false;
    }

    private TsType ReportTypeOnlyNamespace(TextSpan span, int code, string name)
    {
        _diagnostics.ReportError(_source, span, code, DiagnosticMessages.Format(code, name));
        return ErrorType.Instance;
    }

    private static TsType ResolveLinkedValueType(ValueSymbol valueSymbol)
    {
        if (!valueSymbol.IsTypeResolved)
        {
            valueSymbol.IsTypeResolved = true;
        }

        return valueSymbol.Type;
    }

    /// <summary>
    /// Resolves a deferred generic-alias reference returned by a reentrant heritage instantiation.
    /// For example, Omit&lt;A &amp; B, K&gt; instantiates Pick while an outer Pick instantiation is
    /// already active; the pinned checker caches by type arguments and completes the inner
    /// instantiation, whereas a bare alias reference would otherwise be ignored as a base type.
    /// </summary>
    private TsType MaterializeHeritageBase(TsType type)
    {
        var materialized = TypeRelations.Materialize(type);
        for (var depth = 0; depth < 8; depth++)
        {
            if (materialized is TypeAliasReference aliasReference)
            {
                var environment = CreateEnvironment(
                    aliasReference.Alias.Declaration.TypeParameters,
                    aliasReference.Arguments);
                var next = TypeRelations.MaterializeFresh(
                    ResolveTypeAlias(aliasReference.Alias.Declaration, environment));
                if (ReferenceEquals(next, materialized))
                {
                    break;
                }

                materialized = next;
                continue;
            }

            if (materialized is ConditionalType conditional &&
                TryResolveHeritageConditional(conditional, out var branch))
            {
                var next = TypeRelations.MaterializeFresh(branch);
                if (ReferenceEquals(next, materialized))
                {
                    break;
                }

                materialized = next;
                continue;
            }

            break;
        }

        return materialized;
    }

    private bool IsProvisionalIndexedAccessHeritage(DeferredType deferredBase)
    {
        var indexedObject = deferredBase switch
        {
            IntersectionAwareIndexedAccess indexed => indexed.ObjectType,
            IndexedAccessType indexed => indexed.ObjectType,
            _ => null,
        };
        if (indexedObject is null)
        {
            return false;
        }

        if (indexedObject is TypeAliasReference { Alias.IsResolving: true })
        {
            return true;
        }

        var materialized = TypeRelations.Materialize(indexedObject);
        if (materialized is TypeAliasReference { Alias.IsResolving: true })
        {
            return true;
        }

        if (materialized is not ObjectType objectType)
        {
            return false;
        }

        if (ReferenceEquals(objectType.Properties, ProvisionalTypeList<TsProperty>.Instance))
        {
            return true;
        }

        return objectType.GenericSymbol switch
        {
            InterfaceSymbol interfaceSymbol =>
                IsResolvingInterface(interfaceSymbol.Declaration) ||
                interfaceSymbol.AllDeclarations.Any(declaration => IsResolvingInterface(declaration.Declaration)),
            ClassSymbol classSymbol => _resolvingClasses.Contains(classSymbol.Declaration),
            _ => false,
        };
    }

    private static bool TryResolveHeritageConditional(ConditionalType conditional, out TsType resolved)
    {
        var check = TypeRelations.MaterializeFresh(conditional.CheckType);
        var extendsType = TypeRelations.MaterializeFresh(conditional.ExtendsType);
        // Keep the same deferral boundary as TypeOperations.ResolveConditional: a deferred
        // top-level operand must not be forced into one branch. The concreteness walk below only
        // exists to ignore polymorphic `this` inside already-materialized structural operands.
        if (IsDeferredHeritageConditionalOperand(check) ||
            IsDeferredHeritageConditionalOperand(extendsType))
        {
            resolved = PrimitiveType.Never;
            return false;
        }

        if (conditional.CheckParameterIdentity is not null && check is UnionType distributed)
        {
            if (distributed.Types.Count == 0)
            {
                resolved = PrimitiveType.Never;
                return true;
            }

            if (!IsConcreteHeritageConditionalOperand(check))
            {
                resolved = PrimitiveType.Never;
                return false;
            }

            var checkParameter = conditional.CheckParameter;
            var results = new List<TsType>(distributed.Types.Count);
            foreach (var member in distributed.Types)
            {
                var branchMapper = checkParameter is not null &&
                    ReferenceEquals(checkParameter.Identity, conditional.CheckParameterIdentity)
                    ? TypeMapper.Simple(checkParameter, member)
                    : null;
                var identityMapping = branchMapper is null
                    ? new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance)
                    {
                        [conditional.CheckParameterIdentity] = member,
                    }
                    : null;
                var substitutedExtends = branchMapper is not null
                    ? TypeRelations.Substitute(extendsType, branchMapper)
                    : TypeRelations.Substitute(extendsType, identityMapping!);
                var substitutedTrue = branchMapper is not null
                    ? TypeRelations.Substitute(conditional.TrueType, branchMapper)
                    : TypeRelations.Substitute(conditional.TrueType, identityMapping!);
                var substitutedFalse = branchMapper is not null
                    ? TypeRelations.Substitute(conditional.FalseType, branchMapper)
                    : TypeRelations.Substitute(conditional.FalseType, identityMapping!);
                if (!TryEvaluateHeritageConditionalBranch(
                        member,
                        substitutedExtends,
                        substitutedTrue,
                        substitutedFalse,
                        out var branchResult))
                {
                    resolved = PrimitiveType.Never;
                    return false;
                }

                results.Add(branchResult);
            }

            resolved = new UnionType(results);
            return true;
        }

        if (conditional.CheckParameterIdentity is not null && check is PrimitiveType { DisplayName: "never" })
        {
            resolved = PrimitiveType.Never;
            return true;
        }

        return TryEvaluateHeritageConditionalBranch(
            check,
            extendsType,
            conditional.TrueType,
            conditional.FalseType,
            out resolved);
    }

    private static bool TryEvaluateHeritageConditionalBranch(
        TsType rawCheck,
        TsType rawExtends,
        TsType rawTrue,
        TsType rawFalse,
        out TsType resolved)
    {
        var check = TypeRelations.MaterializeFresh(rawCheck);
        var extendsType = TypeRelations.MaterializeFresh(rawExtends);
        if (IsDeferredHeritageConditionalOperand(check) ||
            IsDeferredHeritageConditionalOperand(extendsType) ||
            !IsConcreteHeritageConditionalOperand(check) ||
            !IsConcreteHeritageConditionalOperand(extendsType))
        {
            resolved = PrimitiveType.Never;
            return false;
        }

        if (check is PrimitiveType { IsAny: true })
        {
            if (extendsType is PrimitiveType { DisplayName: "any" or "unknown" })
            {
                resolved = TypeRelations.MaterializeFresh(rawTrue);
                return true;
            }

            resolved = new UnionType([
                TypeRelations.MaterializeFresh(rawTrue),
                TypeRelations.MaterializeFresh(rawFalse),
            ]);
            return true;
        }

        resolved = TypeRelations.IsAssignableTo(check, extendsType)
            ? TypeRelations.MaterializeFresh(rawTrue)
            : TypeRelations.MaterializeFresh(rawFalse);
        return true;
    }

    private static bool IsDeferredHeritageConditionalOperand(TsType type) =>
        type is DeferredType && type is not TemplateLiteralType;

    /// <summary>
    /// Checks that a materialized conditional operand has no free inference placeholder or
    /// generic type parameter. Unlike TypeOperations.ContainsUnresolved, polymorphic `this`
    /// is concrete; React's DOM-based SVG props reach methods such as CustomStateSet.add that
    /// return `this`, which otherwise leaves ComponentPropsWithRef's conditional unresolved in
    /// interface heritage. Generic function/constructor parameters are tracked per scope, and
    /// provisional objects remain unresolved to avoid forcing recursive interface resolution.
    /// </summary>
    private static bool IsConcreteHeritageConditionalOperand(TsType type)
    {
        var rootVisited = new HashSet<TsType>(ReferenceEqualityComparer.Instance);

        bool Check(TsType current, HashSet<object>? bound, HashSet<TsType> visited, int depth)
        {
            if (depth > 48)
            {
                return true;
            }

            if (!ReferenceEquals(visited, rootVisited) && rootVisited.Contains(current))
            {
                return true;
            }

            if (!visited.Add(current))
            {
                return true;
            }

            switch (current)
            {
                case TypeParameterType parameter:
                    return ReferenceEquals(parameter.Identity, ThisTypeIdentity) ||
                        bound is not null && bound.Contains(parameter.Identity);
                case InferTypePlaceholder:
                    return false;
                case NoInferType noInfer:
                    return Check(noInfer.Inner, bound, visited, depth + 1);
                case TemplateLiteralType:
                case StringMappingType:
                    break;
                case DeferredType:
                case PrimitiveType:
                case LiteralType:
                case EnumType:
                case OpaqueType:
                case ErrorType:
                    return true;
            }

            switch (current)
            {
                case ArrayType array:
                    return Check(array.ElementType, bound, visited, depth + 1);
                case TupleType tuple:
                    for (var i = 0; i < tuple.ElementTypes.Count; i++)
                    {
                        if (!Check(tuple.ElementTypes[i], bound, visited, depth + 1))
                        {
                            return false;
                        }
                    }

                    return true;
                case UnionType union:
                    for (var i = 0; i < union.Types.Count; i++)
                    {
                        if (!Check(union.Types[i], bound, visited, depth + 1))
                        {
                            return false;
                        }
                    }

                    return true;
                case IntersectionType intersection:
                    for (var i = 0; i < intersection.Types.Count; i++)
                    {
                        if (!Check(intersection.Types[i], bound, visited, depth + 1))
                        {
                            return false;
                        }
                    }

                    return true;
                case TemplateLiteralType templateLiteral:
                    for (var i = 0; i < templateLiteral.Types.Count; i++)
                    {
                        if (!Check(templateLiteral.Types[i], bound, visited, depth + 1))
                        {
                            return false;
                        }
                    }

                    return true;
                case StringMappingType stringMapping:
                    return Check(stringMapping.Target, bound, visited, depth + 1);
                case FunctionType function:
                    var (functionBound, functionVisited) = CreateBoundScope(
                        bound,
                        visited,
                        function.TypeParameters);
                    if (!Check(function.ReturnType, functionBound, functionVisited, depth + 1))
                    {
                        return false;
                    }

                    for (var i = 0; i < function.Parameters.Count; i++)
                    {
                        if (!Check(function.Parameters[i].Type, functionBound, functionVisited, depth + 1))
                        {
                            return false;
                        }
                    }

                    if (function.ContextualThisType is not null &&
                        !Check(function.ContextualThisType, functionBound, functionVisited, depth + 1))
                    {
                        return false;
                    }

                    return function.TypePredicate is not { } predicate ||
                        Check(predicate.AssertedType, functionBound, functionVisited, depth + 1);
                case ConstructorType constructor:
                    var (constructorBound, constructorVisited) = CreateBoundScope(
                        bound,
                        visited,
                        constructor.TypeParameters);
                    if (!Check(constructor.InstanceType, constructorBound, constructorVisited, depth + 1))
                    {
                        return false;
                    }

                    for (var i = 0; i < constructor.Parameters.Count; i++)
                    {
                        if (!Check(constructor.Parameters[i].Type, constructorBound, constructorVisited, depth + 1))
                        {
                            return false;
                        }
                    }

                    return true;
                case ObjectType obj:
                    if (obj.MappedIntersectionSource is { } mappedIntersectionSource &&
                        !Check(mappedIntersectionSource, bound, visited, depth + 1))
                    {
                        return false;
                    }

                    var properties = obj.Properties;
                    if (ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
                    {
                        return false;
                    }

                    for (var i = 0; i < properties.Count; i++)
                    {
                        if (!Check(properties[i].Type, bound, visited, depth + 1))
                        {
                            return false;
                        }
                    }

                    return true;
                default:
                    return true;
            }
        }

        (HashSet<object>? Bound, HashSet<TsType> Visited) CreateBoundScope(
            HashSet<object>? bound,
            HashSet<TsType> visited,
            IReadOnlyList<TypeParameterType> typeParameters)
        {
            if (typeParameters.Count == 0)
            {
                return (bound, visited);
            }

            var expanded = bound is null
                ? new HashSet<object>(ReferenceEqualityComparer.Instance)
                : new HashSet<object>(bound, ReferenceEqualityComparer.Instance);
            foreach (var typeParameter in typeParameters)
            {
                expanded.Add(typeParameter.Identity);
            }

            return (expanded, new HashSet<TsType>(ReferenceEqualityComparer.Instance));
        }

        return Check(type, bound: null, rootVisited, depth: 0);
    }

    private void ReportNamespaceMemberMissing(string namespaceName, string memberName, TextSpan span)
    {
        _diagnostics.ReportError(_source, span, 2694, DiagnosticMessages.Format(2694, namespaceName, memberName));
    }

    private static string GetQualifiedNamespaceName(NamespaceScope scope)
    {
        // Exported nested namespaces carry a parent link in the pinned binder's symbol tree,
        // so diagnostics use their full name (e.g. Outer.Public). A non-exported nested
        // namespace is only a local symbol of its block and is reported by its local name.
        var name = scope.Name;
        var child = scope;
        for (var parent = scope.Parent;
             parent is not null && parent.ExportedNamespaces.Contains(child.Name);
             parent = parent.Parent)
        {
            name = parent.Name + "." + name;
            child = parent;
        }

        return name;
    }

    private TsType ResolveObjectType(ObjectTypeSyntax type, IReadOnlyDictionary<string, TsType> environment)
    {
        if (TryGetSimpleObjectTypeCacheKey(type, out var cacheKey))
        {
            if (!ReferenceEquals(_simpleObjectTypeCacheSource, type.Source))
            {
                _simpleObjectTypeCacheSource = type.Source;
                _simpleObjectTypeCache = new Dictionary<long, CachedSimpleObjectType>();
            }

            if (_simpleObjectTypeCache!.TryGetValue(cacheKey, out var cached) &&
                SpanContentEquals(type.Source, cached.Span, type.Span))
            {
                return CreateSimpleObjectType(type, cached.Properties);
            }

            var cachedMembers = ResolveMembers(type.Members, environment, allowThisInMemberTypes: false);
            CheckDuplicateObjectTypeMembers(type);
            CheckObjectTypeIndexConstraints(type, cachedMembers.Properties, cachedMembers.IndexSignatures);
            var cachedResult = new ObjectType(
                null,
                () => cachedMembers.Properties,
                constructSignatures: cachedMembers.ConstructSignatures,
                callSignatures: cachedMembers.CallSignatures,
                indexSignatures: cachedMembers.IndexSignatures);
            if (_simpleObjectTypeCache.Count < MaxCachedSimpleObjectTypes)
            {
                _simpleObjectTypeCache[cacheKey] = new CachedSimpleObjectType(
                    type.Span,
                    CreateSimpleObjectPropertyTemplates(cachedMembers.Properties));
            }

            return cachedResult;
        }

        var members = ResolveMembers(type.Members, environment, allowThisInMemberTypes: false);
        CheckDuplicateObjectTypeMembers(type);
        CheckObjectTypeIndexConstraints(type, members.Properties, members.IndexSignatures);
        var stringIndex = members.IndexSignatures.FirstOrDefault(static signature => signature.KeyType.DisplayName == "string")?.ValueType;
        return new ObjectType(
            null,
            () => members.Properties,
            indexValueType: stringIndex,
            constructSignatures: members.ConstructSignatures,
            callSignatures: members.CallSignatures,
            indexSignatures: members.IndexSignatures);
    }

    private static bool TryGetSimpleObjectTypeCacheKey(ObjectTypeSyntax type, out long key)
    {
        key = 0;
        var members = type.Members;
        if (members.Count == 0 || members.Count > 16)
        {
            return false;
        }

        for (var i = 0; i < members.Count; i++)
        {
            if (members[i] is not PropertySignatureSyntax
                {
                    Name: IdentifierNameSyntax name,
                    Type: KeywordTypeSyntax,
                } property ||
                (property.Modifiers & ~SyntaxModifiers.Readonly) != SyntaxModifiers.None)
            {
                return false;
            }

            var nameBytes = name.Source.Slice(name.Span);
            if (nameBytes.Length == 0 || nameBytes.IndexOf((byte)'\\') >= 0)
            {
                return false;
            }

            for (var previous = 0; previous < i; previous++)
            {
                var previousName = ((PropertySignatureSyntax)members[previous]).Name;
                if (SpanContentEquals(previousName.Source, previousName.Span, name.Span))
                {
                    return false;
                }
            }
        }

        var bytes = type.Source.Slice(type.Span);
        var hash = 14695981039346656037UL;
        for (var i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= 1099511628211UL;
        }

        key = unchecked((long)hash ^ ((long)bytes.Length << 32));
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool SpanContentEquals(SourceText source, TextSpan left, TextSpan right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        return source.Slice(left).SequenceEqual(source.Slice(right));
    }

    private static CachedSimpleObjectProperty[] CreateSimpleObjectPropertyTemplates(IReadOnlyList<TsProperty> properties)
    {
        var templates = new CachedSimpleObjectProperty[properties.Count];
        for (var i = 0; i < properties.Count; i++)
        {
            var property = properties[i];
            templates[i] = new CachedSimpleObjectProperty(
                property.Name,
                property.Type,
                property.IsOptional,
                property.IsReadonly);
        }

        return templates;
    }

    private static ObjectType CreateSimpleObjectType(
        ObjectTypeSyntax type,
        IReadOnlyList<CachedSimpleObjectProperty> templates)
    {
        var properties = new TsProperty[templates.Count];
        for (var i = 0; i < templates.Count; i++)
        {
            var property = (PropertySignatureSyntax)type.Members[i];
            var template = templates[i];
            properties[i] = new TsProperty(
                template.Name,
                template.Type,
                template.IsOptional,
                template.IsReadonly,
                template.Name,
                property.Name.Span,
                property.Type?.Span,
                Declaration: property);
        }

        return ObjectType.CreateWithResolvedProperties(properties);
    }

    // Provenance: pinned typescript-go resolves object/function type members and mapped
    // name/template types lazily (resolveObjectTypeMembers, getTemplateTypeFromMappedType).
    // This resolver resolves those positions eagerly while tracking which alias-resolution
    // frames are inside a deferred boundary so recursive alias references across them remain
    // legal.
    private readonly struct DeferredAliasBoundary : IDisposable
    {
        public DeferredAliasBoundary() => TypeAliasSymbol.EnterDeferredBoundary();

        public void Dispose() => TypeAliasSymbol.ExitDeferredBoundary();
    }

    private readonly struct DeferredObjectPropertyTypeBoundary : IDisposable
    {
        public DeferredObjectPropertyTypeBoundary() => t_objectPropertyTypeBoundaryDepth++;

        public void Dispose() => t_objectPropertyTypeBoundaryDepth--;
    }

    private readonly struct DeferredTypeParameterConstraintBoundary : IDisposable
    {
        public DeferredTypeParameterConstraintBoundary(TypeParameterSyntax parameter)
        {
            t_typeParameterConstraintBoundaryDepth++;
            (t_resolvingTypeParameterConstraints ??= []).Add(parameter);
        }

        public void Dispose()
        {
            var active = t_resolvingTypeParameterConstraints;
            if (active is { Count: > 0 })
            {
                active.RemoveAt(active.Count - 1);
            }

            t_typeParameterConstraintBoundaryDepth--;
        }
    }

    private TsType ResolveMappedType(MappedTypeSyntax mapped, IReadOnlyDictionary<string, TsType> environment)
    {
        TypeAliasSymbol? referencedAlias = null;
        if (mapped.Constraint is KeyOfTypeSyntax { Type: TypeReferenceSyntax keyReference } &&
            keyReference.TypeArguments.Count == 0 &&
            _types.TryGetValue(keyReference.TypeName.Value, out var keySymbol))
        {
            referencedAlias = TryUnwrapReferencedTypeAlias(keySymbol);
        }

        if (referencedAlias is not null &&
            referencedAlias.IsResolving &&
            !TypeAliasSymbol.HasDeferredBoundarySince(referencedAlias))
        {
            MarkCircularTypeAliases(referencedAlias);
        }

        TsType? modifierSource = null;
        TsType constraint;
        // Provenance: pinned typescript-go internal/checker/checker.go
        // getModifiersTypeFromMappedType. Direct `keyof T` syntax retains the operand even when
        // keyof resolution folds concrete instantiations to a key union; non-direct constraints
        // only keep modifiers when the unresolved Index target is a type parameter.
        if (mapped.Constraint is KeyOfTypeSyntax directKeyOf)
        {
            modifierSource = ResolveType(directKeyOf.Type, environment);
            constraint = ResolveKeyOfType(modifierSource);
        }
        else if (mapped.Constraint is TypeOperatorSyntax
                 {
                     OperatorToken: SyntaxKind.KeyOfKeyword,
                     Type: var directKeyOfOperand,
                 })
        {
            modifierSource = ResolveType(directKeyOfOperand, environment);
            constraint = ResolveKeyOfType(modifierSource);
        }
        else
        {
            constraint = ResolveType(mapped.Constraint, environment);
            if (constraint is KeyOfType { Target: TypeParameterType targetParameter })
            {
                modifierSource = targetParameter;
            }
            else if (constraint is TypeParameterType
                     {
                         Constraint: KeyOfType { Target: TypeParameterType constraintTarget },
                     })
            {
                modifierSource = constraintTarget;
            }
        }
        if (referencedAlias is not null &&
            (referencedAlias.IsCircular ||
             (referencedAlias.IsResolving && !TypeAliasSymbol.HasDeferredBoundarySince(referencedAlias))))
        {
            ReportCircularMappedConstraint(mapped);
        }

        TsType? homomorphicSource = null;
        TsType? homomorphicConstraint = null;
        TypeParameterType? homomorphicSourceParameter = null;
        TypeParameterType? homomorphicSourceVariable = null;
        if (TryGetKeyOfTypeOperand(mapped.Constraint, out var keyOfOperand) &&
            keyOfOperand is TypeReferenceSyntax { TypeArguments.Count: 0 } keyTarget &&
            environment.TryGetValue(keyTarget.TypeName.Value, out var keyTargetType) &&
            (keyTargetType is TypeParameterType || IsDeclaredTypeParameter(environment, keyTarget.TypeName.Value)))
        {
            // Provenance: pinned typescript-go internal/checker/checker.go
            // getHomomorphicTypeVariable / instantiateMappedType. A `keyof T` constraint
            // whose operand is a declared type parameter is homomorphic even after alias
            // instantiation has replaced T with a concrete type argument in the environment.
            homomorphicSource = keyTargetType;
            if (environment is TypeParameterEnvironment constrainedEnvironment &&
                constrainedEnvironment.DeclaredConstraints.TryGetValue(keyTarget.TypeName.Value, out var declaredConstraint))
            {
                homomorphicConstraint = declaredConstraint;
            }
            else if (keyTargetType is TypeParameterType keyTargetParameter)
            {
                homomorphicConstraint = keyTargetParameter.Constraint;
            }

            homomorphicSourceParameter = keyTargetType switch
            {
                TypeParameterType existingSourceParameter => existingSourceParameter,
                // Only distributable sources need a rebindable placeholder in the template;
                // single object/array/tuple/mapped sources keep their direct template shape
                // so existing mapped-to-mapped relations and inference see the real source.
                // Keep the declared/base constraint on that placeholder: resolving the mapped
                // template must still validate nested type-argument constraints (e.g. F<T>
                // where F requires a stricter constraint than T's unconstrained synthetic name).
                UnionType or IntersectionType => new TypeParameterType(
                    keyTarget.TypeName.Value,
                    homomorphicConstraint ?? homomorphicSource,
                    identity: new object()),
                _ => null,
            };
            homomorphicSourceVariable = keyTargetType as TypeParameterType;
            if (homomorphicSourceVariable is null &&
                environment is TypeParameterEnvironment { Owner: { } owner })
            {
                foreach (var declaredParameter in owner)
                {
                    if (declaredParameter.Name.Value == keyTarget.TypeName.Value)
                    {
                        homomorphicSourceVariable = new TypeParameterType(
                            keyTarget.TypeName.Value,
                            homomorphicConstraint ?? homomorphicSource,
                            identity: declaredParameter);
                        break;
                    }
                }
            }
        }
        else if (constraint is KeyOfType { Target: TypeParameterType resolvedTargetParameter })
        {
            // Covers an alias that resolves to `keyof T` even though the mapped constraint
            // syntax did not spell out the type operator directly.
            homomorphicSource = resolvedTargetParameter;
            homomorphicSourceParameter = resolvedTargetParameter;
            homomorphicSourceVariable = resolvedTargetParameter;
            homomorphicConstraint = resolvedTargetParameter.Constraint;
        }

        var builder = ImmutableDictionary.CreateBuilder<string, TsType>();
        foreach (var pair in environment)
        {
            builder[pair.Key] = pair.Value;
        }

        // The value/name template must keep referring to the mapped declaration's source
        // parameter while the constraint itself stays instantiated (for example keyof Union).
        // ResolveHomomorphic binds that placeholder before resolving each concrete constituent.
        string? templateOperandName = null;
        if (homomorphicSourceParameter is not null &&
            TryGetKeyOfTypeOperand(mapped.Constraint, out var templateOperand) &&
            templateOperand is TypeReferenceSyntax { TypeArguments.Count: 0 } templateReference &&
            environment.TryGetValue(templateReference.TypeName.Value, out var environmentSource) &&
            !ReferenceEquals(environmentSource, homomorphicSourceParameter))
        {
            templateOperandName = templateReference.TypeName.Value;
            builder[templateReference.TypeName.Value] = homomorphicSourceParameter;
        }
        else if (homomorphicSourceParameter is null &&
                 homomorphicSource is ArrayType or TupleType &&
                 TryGetKeyOfTypeOperand(mapped.Constraint, out var concreteTemplateOperand) &&
                 concreteTemplateOperand is TypeReferenceSyntax { TypeArguments.Count: 0 } concreteTemplateReference &&
                 environment.ContainsKey(concreteTemplateReference.TypeName.Value))
        {
            templateOperandName = concreteTemplateReference.TypeName.Value;
        }

        var parameter = new TypeParameterType(mapped.TypeParameterName.Value, constraint, identity: mapped);
        builder[mapped.TypeParameterName.Value] = parameter;
        TsType? nameType;
        TsType valueType;
        using (new DeferredAliasBoundary())
        {
            nameType = mapped.NameType is null ? null : ResolveType(mapped.NameType, builder);
            valueType = mapped.Type is null ? PrimitiveType.Any : ResolveType(mapped.Type, builder);
        }

        CheckMappedTypeKeyConstraint(
            mapped,
            constraint,
            nameType,
            environment,
            mapped.NameType is null ? environment : builder.ToImmutable());
        TypeParameterType? rebindableSourceParameter = null;
        TsType? rebindableNameType = null;
        TsType? rebindableValueType = null;
        if (homomorphicSourceParameter is null &&
            homomorphicSource is ArrayType or TupleType &&
            templateOperandName is not null)
        {
            rebindableSourceParameter = new TypeParameterType(
                templateOperandName,
                homomorphicConstraint ?? homomorphicSource,
                identity: new object());
            var rebindableBuilder = builder.ToImmutable().ToBuilder();
            rebindableBuilder[templateOperandName] = rebindableSourceParameter;
            var rebindableEnvironment = rebindableBuilder.ToImmutable();
            using (new DeferredAliasBoundary())
            {
                rebindableNameType = mapped.NameType is null ? null : ResolveType(mapped.NameType, rebindableEnvironment);
                rebindableValueType = mapped.Type is null ? null : ResolveType(mapped.Type, rebindableEnvironment);
            }
        }

        var isReadonly = (mapped.Modifiers & SyntaxModifiers.Readonly) != 0;
        var removeReadonly = isReadonly && mapped.ReadonlyModifierToken == SyntaxKind.MinusToken;
        var isOptional = mapped.QuestionToken is not null;
        var removeOptional = isOptional && mapped.QuestionModifierToken == SyntaxKind.MinusToken;
        return new MappedType(
            parameter,
            constraint,
            nameType,
            valueType,
            isOptional,
            isReadonly,
            removeOptional,
            removeReadonly,
            homomorphicSource,
            homomorphicConstraint,
            homomorphicSourceParameter,
            mapped.Text,
            rebindableSourceParameter,
            rebindableNameType,
            rebindableValueType,
            homomorphicSourceVariable,
            this,
            modifierSource);
    }

    private void CheckMappedTypeKeyConstraint(
        MappedTypeSyntax mapped,
        TsType constraint,
        TsType? nameType,
        IReadOnlyDictionary<string, TsType> constraintEnvironment,
        IReadOnlyDictionary<string, TsType> nameTypeEnvironment)
    {
        // Provenance: pinned typescript-go internal/checker/checker.go checkMappedType.
        // The mapped key constraint (or remapped key) must be assignable to PropertyKey.
        if (_diagnosticSuppressionDepth > 0 ||
            PreferLibraryTypes ||
            _checkedMappedTypeKeyConstraints.Contains(mapped))
        {
            return;
        }

        var keyType = mapped.NameType is null ? constraint : nameType;
        if (keyType is null)
        {
            return;
        }

        // Deferred remapped keys (for example `P extends K ? never : P`) are decided by
        // concrete relation paths; avoid speculative failures while the key is open.
        if (mapped.NameType is not null && keyType is DeferredType)
        {
            return;
        }

        var keySyntax = mapped.NameType is null ? mapped.Constraint : mapped.NameType;
        var keyEnvironment = mapped.NameType is null ? constraintEnvironment : nameTypeEnvironment;
        if (keyEnvironment.Count > 0 &&
            HasAnyConcretizedTypeBinding(keyEnvironment) &&
            ContainsConcretizedTypeBinding(keySyntax, keyEnvironment))
        {
            return;
        }

        _checkedMappedTypeKeyConstraints.Add(mapped);
        if (TypeRelations.TryCheckAssignable(keyType, PropertyKeyType, out var failure) ||
            (TypeRelations.Materialize(keyType) is IntersectionType keyIntersection &&
             keyIntersection.Types.Any(member => TypeRelations.IsAssignableTo(member, PropertyKeyType))))
        {
            return;
        }

        _diagnostics.ReportError(_source, keySyntax.Span, 2322, failure.Format());
    }

    private static bool TryGetKeyOfTypeOperand(TypeSyntax constraint, out TypeSyntax operand)
    {
        while (constraint is ParenthesizedTypeSyntax parenthesized)
        {
            constraint = parenthesized.Type;
        }

        switch (constraint)
        {
            case KeyOfTypeSyntax keyOf:
                operand = keyOf.Type;
                break;
            case TypeOperatorSyntax { OperatorToken: SyntaxKind.KeyOfKeyword, Type: var type }:
                operand = type;
                break;
            default:
                operand = null!;
                return false;
        }

        while (operand is ParenthesizedTypeSyntax parenthesizedOperand)
        {
            operand = parenthesizedOperand.Type;
        }

        return true;
    }

    private static bool IsDeclaredTypeParameter(
        IReadOnlyDictionary<string, TsType> environment,
        string name) =>
        environment is TypeParameterEnvironment { Owner: { } owner } &&
        owner.Any(parameter => parameter.Name.Value == name);

    private void MarkCircularTypeAliases(TypeAliasSymbol referencedAlias)
    {
        var stack = TypeAliasSymbol.ResolutionStack;
        var startIndex = -1;
        for (var i = stack.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(stack[i].Alias, referencedAlias))
            {
                startIndex = i;
                break;
            }
        }

        if (startIndex >= 0)
        {
            for (var i = startIndex; i < stack.Count; i++)
            {
                var alias = stack[i].Alias;
                alias.Resolver.ReportCircularTypeAlias(alias);
            }
        }
        else
        {
            referencedAlias.Resolver.ReportCircularTypeAlias(referencedAlias);
        }
    }

    private static bool IsDirectAliasResolutionCycle(TypeAliasSymbol referencedAlias)
    {
        var stack = TypeAliasSymbol.ResolutionStack;
        var startIndex = -1;
        for (var i = stack.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(stack[i].Alias, referencedAlias))
            {
                startIndex = i;
                break;
            }
        }

        if (startIndex < 0)
        {
            return false;
        }

        for (var i = startIndex; i < stack.Count; i++)
        {
            if (!IsDirectAliasReference(stack[i].Alias.Declaration.Type))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDirectAliasReference(TypeSyntax type)
    {
        while (type is ParenthesizedTypeSyntax parenthesized)
        {
            type = parenthesized.Type;
        }

        return type is TypeReferenceSyntax { TypeName: IdentifierNameSyntax, TypeArguments.Count: 0 };
    }

    private static TypeAliasSymbol? TryUnwrapReferencedTypeAlias(TypeSymbol? symbol)
    {
        HashSet<ImportedTypeSymbol>? visited = null;
        while (symbol is ImportedTypeSymbol imported)
        {
            visited ??= new HashSet<ImportedTypeSymbol>(ReferenceEqualityComparer.Instance);
            if (!visited.Add(imported))
            {
                return null;
            }

            var result = imported.LookupTarget();
            if (result.Status != ExportLookupStatus.Found || result.Binding?.TypeSymbol is not { } target)
            {
                return null;
            }

            symbol = target;
        }

        return symbol as TypeAliasSymbol;
    }

    internal void ReportCircularTypeAlias(TypeAliasSymbol alias)
    {
        alias.IsCircular = true;
        if (alias.CircularityReported)
        {
            return;
        }

        alias.CircularityReported = true;
        _diagnostics.ReportError(_source, alias.Declaration.Name.Span, 2456, DiagnosticMessages.Format(2456, alias.Name));
    }

    private void ReportCircularMappedConstraint(MappedTypeSyntax mapped)
    {
        if (!_reportedCircularMappedConstraints.Add(mapped))
        {
            return;
        }

        _diagnostics.ReportError(
            _source,
            mapped.Constraint.Span,
            2313,
            DiagnosticMessages.Format(2313, mapped.TypeParameterName.Value));
    }

    private TsType ResolveConditionalType(ConditionalTypeSyntax conditional, IReadOnlyDictionary<string, TsType> environment)
    {
        var inferTypes = new List<InferTypeSyntax>();
        CollectInferTypes(conditional.ExtendsType, inferTypes);

        // A conditional whose check type is a naked type parameter distributes over union
        // arguments even after the alias has been instantiated with concrete types (for example
        // Extract/Exclude applied to keyof T in LibraryManagedAttributes).
        if (TryGetNakedTypeParameterName(conditional.CheckType, out var checkParameterName) &&
            environment.TryGetValue(checkParameterName, out var environmentCheckValue))
        {
            var materializedCheckValue = TypeRelations.MaterializeFresh(environmentCheckValue);
            if (materializedCheckValue is PrimitiveType { IsNever: true })
            {
                return PrimitiveType.Never;
            }

            if (inferTypes.Count == 0 &&
                TryGetConditionalDistributionMembers(materializedCheckValue, out var distributedMembers))
            {
                var branches = new List<TsType>();
                foreach (var member in distributedMembers)
                {
                    var memberEnvironment = new Dictionary<string, TsType>(environment, StringComparer.Ordinal)
                    {
                        [checkParameterName] = member,
                    };
                    branches.Add(ResolveConditionalTypeCore(conditional, memberEnvironment, inferTypes));
                }

                return new DistributedConditionalType(branches);
            }
        }

        return ResolveConditionalTypeCore(conditional, environment, inferTypes);
    }

    private static bool TryGetConditionalDistributionMembers(
        TsType type,
        out IReadOnlyList<TsType> members)
    {
        switch (type)
        {
            case UnionType union:
                members = union.Types;
                return true;
            case PrimitiveType { DisplayName: "boolean" }:
                members =
                [
                    new LiteralType(new ExpressionSyntaxValue("false"), PrimitiveType.Boolean),
                    new LiteralType(new ExpressionSyntaxValue("true"), PrimitiveType.Boolean),
                ];
                return true;
            default:
                members = [];
                return false;
        }
    }

    private static bool TryGetNakedTypeParameterName(TypeSyntax checkType, out string name)
    {
        while (checkType is ParenthesizedTypeSyntax parenthesized)
        {
            checkType = parenthesized.Type;
        }

        if (checkType is TypeReferenceSyntax { TypeArguments.Count: 0 } reference)
        {
            name = reference.TypeName.Value;
            return true;
        }

        name = string.Empty;
        return false;
    }

    // Provenance: pinned typescript-go internal/checker/checker.go getImpliedConstraint /
    // isUnaryTupleTypeNode. Parentheses are transparent when resolving the actual type variable,
    // and matching unary tuple wrappers are recursively unwrapped on both sides.
    private static int GetUnaryTupleConstraintDepth(
        ref TypeSyntax checkNode,
        ref TypeSyntax extendsNode)
    {
        var tupleDepth = 0;
        while (checkNode is TupleTypeSyntax { Elements.Count: 1 } checkTuple &&
               extendsNode is TupleTypeSyntax { Elements.Count: 1 } extendsTuple)
        {
            checkNode = checkTuple.Elements[0] is NamedTupleMemberSyntax checkMember
                ? checkMember.Type
                : checkTuple.Elements[0];
            extendsNode = extendsTuple.Elements[0] is NamedTupleMemberSyntax extendsMember
                ? extendsMember.Type
                : extendsTuple.Elements[0];
            tupleDepth++;
        }

        return tupleDepth;
    }

    private static bool TryGetTrueBranchConstraintParameterName(TypeSyntax checkNode, out string name)
    {
        while (checkNode is ParenthesizedTypeSyntax parenthesized)
        {
            checkNode = parenthesized.Type;
        }

        if (checkNode is TypeReferenceSyntax { TypeArguments.Count: 0 } reference)
        {
            name = reference.TypeName.Value;
            return true;
        }

        name = string.Empty;
        return false;
    }

    private static TsType UnwrapTupleConstraintPattern(TsType pattern, int tupleDepth)
    {
        var result = pattern;
        for (var i = 0; i < tupleDepth; i++)
        {
            if (TypeRelations.Materialize(result) is not TupleType { ElementTypes.Count: 1 } tuple)
            {
                break;
            }

            result = tuple.ElementTypes[0];
        }

        return result;
    }

    private TsType ResolveConditionalTypeCore(
        ConditionalTypeSyntax conditional,
        IReadOnlyDictionary<string, TsType> environment,
        IReadOnlyList<InferTypeSyntax> inferTypes)
    {
        var builder = ImmutableDictionary.CreateBuilder<string, TsType>();
        foreach (var pair in environment)
        {
            builder[pair.Key] = pair.Value;
        }

        var inferIdentities = new Dictionary<string, object>(StringComparer.Ordinal);
        var inferPlaceholders = new List<InferTypePlaceholder>();
        foreach (var infer in inferTypes)
        {
            if (inferIdentities.ContainsKey(infer.Name.Value))
            {
                continue;
            }

            var placeholder = new InferTypePlaceholder(infer.Name.Value);
            builder[infer.Name.Value] = placeholder;
            inferIdentities[infer.Name.Value] = placeholder.Identity;
            inferPlaceholders.Add(placeholder);
        }

        if (inferPlaceholders.Count > 0)
        {
            var previousExtendsDepth = _conditionalExtendsDepth;
            _conditionalExtendsDepth++;
            try
            {
                ApplyInferConstraints(conditional.ExtendsType, inferTypes, builder);
            }
            finally
            {
                _conditionalExtendsDepth = previousExtendsDepth;
            }
        }

        var conditionalEnvironment = builder.ToImmutable();
        IReadOnlyDictionary<string, TsType> branchEnvironment = environment is TypeParameterEnvironment typeParameterEnvironment
            ? new TypeParameterEnvironment(
                new Dictionary<string, TsType>(conditionalEnvironment, StringComparer.Ordinal),
                typeParameterEnvironment.DeclaredConstraints,
                typeParameterEnvironment.Owner)
            : conditionalEnvironment;
        var checkType = ResolveType(conditional.CheckType, environment);

        TsType extendsType;
        var extendsDepth = _conditionalExtendsDepth;
        _conditionalExtendsDepth++;
        try
        {
            extendsType = ResolveType(conditional.ExtendsType, conditionalEnvironment);
        }
        finally
        {
            _conditionalExtendsDepth = extendsDepth;
        }

        object? checkParameterIdentity = null;
        TypeParameterType? checkParameter = null;
        string? trueBranchParameterName = null;
        var checkConstraintNode = conditional.CheckType;
        var extendsConstraintNode = conditional.ExtendsType;
        var trueBranchTupleDepth = GetUnaryTupleConstraintDepth(
            ref checkConstraintNode,
            ref extendsConstraintNode);
        if (TryGetTrueBranchConstraintParameterName(checkConstraintNode, out var impliedParameterName) &&
            environment.TryGetValue(impliedParameterName, out var checkEnvironmentType) &&
            TypeRelations.Materialize(checkEnvironmentType) is TypeParameterType checkTypeParameter)
        {
            checkParameter = checkTypeParameter;
            checkParameterIdentity = checkTypeParameter.Identity;
            trueBranchParameterName = impliedParameterName;
        }

        if (inferTypes.Count > 0)
        {
            CheckConditionalBranchDiagnostics(conditional, environment, branchEnvironment, extendsType);
            string? distributiveParameterName = null;
            TypeParameterType? distributiveCheckParameter = null;
            if (TryGetNakedTypeParameterName(conditional.CheckType, out var nakedParameterName) &&
                environment.TryGetValue(nakedParameterName, out var nakedParameterValue))
            {
                if (nakedParameterValue is TypeParameterType nakedParameter)
                {
                    distributiveParameterName = nakedParameterName;
                    distributiveCheckParameter = nakedParameter;
                }
                else if (TypeRelations.MaterializeFresh(extendsType) is not UnionType)
                {
                    distributiveParameterName = nakedParameterName;
                }
            }

            // Resolve the branches lazily so inferred arguments become concrete before alias
            // instantiations embed their display names.
            return new InferenceConditionalType(
                checkType,
                extendsType,
                conditional.TrueType,
                conditional.FalseType,
                environment,
                inferIdentities,
                inferPlaceholders,
                this,
                distributiveParameterName,
                distributiveCheckParameter,
                trueBranchParameterName,
                trueBranchTupleDepth,
                CaptureConditionalFlowConstraints())
            {
                RecursionIdentity = conditional,
            };
        }

        var inheritedTrueBranchConstraints = _conditionalTrueBranchConstraints.ToArray();
        var inheritedFlowConstraints = CaptureConditionalFlowConstraints();
        var trueBranchEnvironment = branchEnvironment;
        var impliedExtendsType = UnwrapTupleConstraintPattern(extendsType, trueBranchTupleDepth);
        var flowCheckType = UnwrapTupleConstraintPattern(checkType, trueBranchTupleDepth);
        var ownFlowConstraint = CreateConditionalFlowConstraint(flowCheckType, impliedExtendsType);
        if (checkParameter is not null &&
            impliedExtendsType is not ErrorType &&
            impliedExtendsType is not PrimitiveType { DisplayName: "any" or "unknown" })
        {
            // Provenance: pinned typescript-go internal/checker/checker.go
            // getConditionalFlowTypeOfType / getSubstitutionType. Inside the true branch of
            // `T extends U ? ...`, occurrences of T are constrained by U. C# represents that
            // substitution with the same-identity narrowed type parameter used by control flow.
            var existingConstraint = checkParameter.ActualConstraint;
            var impliedConstraint = existingConstraint is null ||
                existingConstraint is PrimitiveType { DisplayName: "unknown" }
                ? impliedExtendsType
                : IntersectionType.CreateNormalized([impliedExtendsType, existingConstraint]);
            var narrowedCheckParameter = checkParameter.Narrow(impliedConstraint);
            if (!ReferenceEquals(narrowedCheckParameter, checkParameter) &&
                trueBranchParameterName is not null)
            {
                var values = new Dictionary<string, TsType>(branchEnvironment, StringComparer.Ordinal)
                {
                    [trueBranchParameterName] = narrowedCheckParameter,
                };
                trueBranchEnvironment = branchEnvironment is TypeParameterEnvironment branchTypeParameterEnvironment
                    ? new TypeParameterEnvironment(
                        values,
                        branchTypeParameterEnvironment.DeclaredConstraints,
                        branchTypeParameterEnvironment.Owner)
                    : values;
            }
        }

        TsType ResolveTrueBranch()
        {
            var previousCount = _conditionalTrueBranchConstraints.Count;
            _conditionalTrueBranchConstraints.AddRange(inheritedTrueBranchConstraints);
            if (checkParameterIdentity is not null)
            {
                _conditionalTrueBranchConstraints.Add((checkParameterIdentity, impliedExtendsType));
            }

            try
            {
                return ResolveTypeWithTrueBranchConstraint(
                    conditional.TrueType,
                    trueBranchEnvironment,
                    parameterIdentity: null,
                    constraint: null,
                    inheritedFlowConstraints,
                    ownFlowConstraint);
            }
            finally
            {
                _conditionalTrueBranchConstraints.RemoveRange(
                    previousCount,
                    _conditionalTrueBranchConstraints.Count - previousCount);
            }
        }

        TsType ResolveFalseBranch() =>
            ResolveTypeWithTrueBranchConstraint(
                conditional.FalseType,
                environment,
                parameterIdentity: null,
                constraint: null,
                inheritedFlowConstraints,
                ownFlowConstraint: null);

        var checkTuples =
            TryGetSimpleTupleElementCount(conditional.CheckType, out var checkTupleCount) &&
            TryGetSimpleTupleElementCount(conditional.ExtendsType, out var extendsTupleCount) &&
            checkTupleCount == extendsTupleCount;
        var deferredOperands =
            IsUnmaterializedDeferredConditionalOperand(checkType) ||
            IsUnmaterializedDeferredConditionalOperand(extendsType) ||
            IsDeferredConditionalOperand(checkType, checkTuples) ||
            IsDeferredConditionalOperand(extendsType, checkTuples);
        var deferDecision = false;
        if (!deferredOperands && environment is TypeParameterEnvironment)
        {
            var decision = TypeRelations.DecideNonDeferredConditional(checkType, extendsType);
            if (decision == TypeRelations.ConditionalResolutionDecision.True)
            {
                return ResolveTrueBranch();
            }

            if (decision == TypeRelations.ConditionalResolutionDecision.False)
            {
                return ResolveFalseBranch();
            }

            // Provenance: pinned typescript-go internal/checker/checker.go getConditionalType
            // (24495-24555). A deferred operand or an inconclusive permissive/restrictive proof
            // keeps both branches lazy; only a definite false/true result selects a branch here.
            deferDecision = true;
        }

        var hasUnresolvedEnvironment = HasUnresolvedEnvironment(environment);
        if (hasUnresolvedEnvironment || deferredOperands || deferDecision)
        {
            if (hasUnresolvedEnvironment)
            {
                CheckConditionalBranchDiagnostics(conditional, environment, branchEnvironment, extendsType);
            }

            return new ConditionalType(
                checkType,
                extendsType,
                trueType: null,
                falseType: null,
                checkParameterIdentity,
                ResolveTrueBranch,
                ResolveFalseBranch,
                trueDisplayText: conditional.TrueType.Text,
                falseDisplayText: conditional.FalseType.Text,
                checkParameter: checkParameter)
            {
                RecursionIdentity = conditional,
            };
        }

        var trueType = ResolveTrueBranch();
        var falseType = ResolveFalseBranch();
        return new ConditionalType(
            checkType,
            extendsType,
            trueType,
            falseType,
            checkParameterIdentity,
            checkParameter: checkParameter)
        {
            RecursionIdentity = conditional,
        };
    }

    internal TsType ResolveTypeWithTrueBranchConstraint(
        TypeSyntax syntax,
        IReadOnlyDictionary<string, TsType> environment,
        object? parameterIdentity,
        TsType? constraint,
        IReadOnlyList<ConditionalFlowConstraint>? inheritedFlowConstraints = null,
        ConditionalFlowConstraint? ownFlowConstraint = null)
    {
        var previousCount = _conditionalTrueBranchConstraints.Count;
        var hasParameterConstraint = parameterIdentity is not null && constraint is not null;
        if (hasParameterConstraint)
        {
            _conditionalTrueBranchConstraints.Add((parameterIdentity!, constraint!));
        }

        var previousFlowCount = PushConditionalFlowConstraints(inheritedFlowConstraints, ownFlowConstraint);
        try
        {
            return ResolveType(syntax, environment);
        }
        finally
        {
            PopConditionalFlowConstraints(previousFlowCount);
            if (hasParameterConstraint)
            {
                _conditionalTrueBranchConstraints.RemoveRange(
                    previousCount,
                    _conditionalTrueBranchConstraints.Count - previousCount);
            }
        }
    }

    internal TsType ResolveTypeForGrammarCheckWithConditionalFlow(
        TypeSyntax syntax,
        IReadOnlyDictionary<string, TsType> environment,
        IReadOnlyList<ConditionalFlowConstraint>? inheritedFlowConstraints,
        ConditionalFlowConstraint? ownFlowConstraint)
    {
        var previousFlowCount = PushConditionalFlowConstraints(inheritedFlowConstraints, ownFlowConstraint);
        try
        {
            return ResolveTypeForGrammarCheck(syntax, environment);
        }
        finally
        {
            PopConditionalFlowConstraints(previousFlowCount);
        }
    }

    // Provenance: pinned typescript-go internal/checker/checker.go isSimpleTupleType /
    // isDeferredType. Non-distributable tuple conditionals `[X] extends [Y]` defer whenever a
    // simple tuple element is generic, even though an ordinary fixed tuple is not itself a
    // generic tuple type.
    private static bool TryGetSimpleTupleElementCount(TypeSyntax rawSyntax, out int count)
    {
        while (rawSyntax is ParenthesizedTypeSyntax parenthesized)
        {
            rawSyntax = parenthesized.Type;
        }

        if (rawSyntax is not TupleTypeSyntax { Elements.Count: > 0 } tuple)
        {
            count = 0;
            return false;
        }

        foreach (var element in tuple.Elements)
        {
            if (element is OptionalTypeSyntax or RestTypeSyntax ||
                element is NamedTupleMemberSyntax { IsOptional: true } or NamedTupleMemberSyntax { IsRest: true })
            {
                count = 0;
                return false;
            }
        }

        count = tuple.Elements.Count;
        return true;
    }

    private static bool IsDeferredConditionalOperand(TsType rawType, bool checkTuples)
    {
        if (TypeRelations.IsGenericTypeForConditionalDeferral(rawType))
        {
            return true;
        }

        if (!checkTuples || TypeRelations.Materialize(rawType) is not TupleType tuple)
        {
            return false;
        }

        return tuple.ElementTypes.Any(static element =>
            TypeRelations.IsGenericTypeForConditionalDeferral(element));
    }

    private static bool IsUnmaterializedDeferredConditionalOperand(TsType rawType)
    {
        var type = TypeRelations.Materialize(rawType);
        if (type is TemplateLiteralType templateLiteral)
        {
            return !TemplateLiteralTypes.IsPatternLiteralType(templateLiteral);
        }

        return type is DeferredType;
    }

    private enum InferConstraintSiteKind
    {
        TypeReferenceArgument,
        TemplateLiteralSpan,
        Rest,
        MappedKey,
    }

    private readonly record struct InferTypeReferenceSite(
        InferTypeSyntax Infer,
        TypeReferenceSyntax? Reference,
        int Index,
        InferConstraintSiteKind Kind);

    private void ApplyInferConstraints(
        TypeSyntax extendsTypeSyntax,
        IReadOnlyList<InferTypeSyntax> inferTypes,
        ImmutableDictionary<string, TsType>.Builder builder)
    {
        // Provenance: pinned typescript-go internal/checker/checker.go
        // getInferredTypeParameterConstraint. An `infer U` directly inside a generic type
        // reference inherits the referenced type parameter's constraint, instantiated with the
        // reference's effective type arguments; repeated declarations of the same name merge
        // their constraints into an intersection.
        var constraints = new Dictionary<string, List<TsType>>(StringComparer.Ordinal);
        var placeholders = new Dictionary<string, InferTypePlaceholder>(StringComparer.Ordinal);
        var explicitlyConstrained = inferTypes
            .Where(static infer => infer.Constraint is not null)
            .Select(static infer => infer.Name.Value)
            .ToHashSet(StringComparer.Ordinal);

        InferTypePlaceholder? GetPlaceholder(string name)
        {
            if (placeholders.TryGetValue(name, out var existing))
            {
                return existing;
            }

            if (builder.TryGetValue(name, out var bound) && bound is InferTypePlaceholder placeholder)
            {
                placeholders[name] = placeholder;
                return placeholder;
            }

            return null;
        }

        foreach (var infer in inferTypes)
        {
            var placeholder = GetPlaceholder(infer.Name.Value);
            if (placeholder is null || infer.Constraint is null)
            {
                continue;
            }

            var constraint = ResolveType(infer.Constraint, builder);
            if (!ReferencesSamePlaceholder(constraint, placeholder))
            {
                AddInferConstraint(constraints, infer.Name.Value, constraint);
            }
        }

        var sites = new List<InferTypeReferenceSite>();
        CollectInferTypeReferenceSites(extendsTypeSyntax, sites);
        foreach (var site in sites)
        {
            // An explicit `infer T extends C` declaration owns the constraint. The checker's
            // getConstraintFromTypeParameter only falls back to getInferredTypeParameterConstraint
            // when no declaration constraint exists.
            if (explicitlyConstrained.Contains(site.Infer.Name.Value))
            {
                continue;
            }

            var placeholder = GetPlaceholder(site.Infer.Name.Value);
            if (placeholder is null)
            {
                continue;
            }

            var constraint = site.Kind switch
            {
                InferConstraintSiteKind.TypeReferenceArgument => ResolveInferredConstraintFromReference(site, builder),
                InferConstraintSiteKind.TemplateLiteralSpan => PrimitiveType.String,
                InferConstraintSiteKind.Rest => new ArrayType(PrimitiveType.Unknown),
                InferConstraintSiteKind.MappedKey => PropertyKeyType,
                _ => null,
            };
            if (constraint is not null && !ReferencesSamePlaceholder(constraint, placeholder))
            {
                AddInferConstraint(constraints, site.Infer.Name.Value, constraint);
            }
        }

        foreach (var (name, values) in constraints)
        {
            var placeholder = GetPlaceholder(name);
            if (placeholder is null || values.Count == 0)
            {
                continue;
            }

            TsType merged = values[0];
            for (var i = 1; i < values.Count; i++)
            {
                if (ReferenceEquals(merged, values[i]) || TypeRelations.AreIdentical(merged, values[i]))
                {
                    continue;
                }

                merged = new IntersectionType([merged, values[i]]);
            }

            placeholder.Constraint = merged;
        }
    }

    private static bool ReferencesSamePlaceholder(TsType type, InferTypePlaceholder placeholder) =>
        ReferenceEquals(type, placeholder) ||
        type is InferTypePlaceholder infer && ReferenceEquals(infer.Identity, placeholder.Identity);

    private static void AddInferConstraint(
        Dictionary<string, List<TsType>> constraints,
        string name,
        TsType constraint)
    {
        if (!constraints.TryGetValue(name, out var list))
        {
            list = [];
            constraints[name] = list;
        }

        list.Add(constraint);
    }

    private TsType? ResolveInferredConstraintFromReference(
        InferTypeReferenceSite site,
        IReadOnlyDictionary<string, TsType> environment)
    {
        if (site.Reference is not { } reference)
        {
            return null;
        }

        if (reference.TypeArguments.Count == 0)
        {
            return null;
        }

        if (reference.TypeName is IdentifierNameSyntax identifier && environment.ContainsKey(identifier.Value))
        {
            return null;
        }

        var symbol = TryLookupTypeSymbolForConstraint(reference);
        if (symbol is null)
        {
            return null;
        }

        var typeParameters = symbol switch
        {
            InterfaceSymbol interfaceSymbol => interfaceSymbol.EffectiveTypeParameters,
            ClassSymbol classSymbol => classSymbol.Declaration.TypeParameters,
            TypeAliasSymbol aliasSymbol => aliasSymbol.Declaration.TypeParameters,
            _ => null,
        };
        if (typeParameters is null || site.Index < 0 || site.Index >= typeParameters.Count)
        {
            return null;
        }

        var declaredParameters = GetDeclaredTypeParameters(symbol, typeParameters);
        if (site.Index >= declaredParameters.Count)
        {
            return null;
        }

        var declaredConstraint = declaredParameters[site.Index].Constraint;
        if (declaredConstraint is null)
        {
            return null;
        }

        var referenceArguments = new TsType[reference.TypeArguments.Count];
        for (var i = 0; i < referenceArguments.Length; i++)
        {
            referenceArguments[i] = ResolveType(reference.TypeArguments[i], environment);
        }

        var sources = new TsType[declaredParameters.Count];
        var targets = new TsType[declaredParameters.Count];
        for (var i = 0; i < declaredParameters.Count; i++)
        {
            sources[i] = declaredParameters[i];
            targets[i] = i < referenceArguments.Length ? referenceArguments[i] : declaredParameters[i];
        }

        var mapper = TypeMapper.Create(sources, targets);
        return TypeRelations.Materialize(TypeRelations.Substitute(declaredConstraint, mapper));
    }

    private TypeSymbol? TryLookupTypeSymbolForConstraint(TypeReferenceSyntax reference)
    {
        if (reference.TypeName is not IdentifierNameSyntax identifier)
        {
            return null;
        }

        var name = identifier.Value;
        if (name is "Array" or "ReadonlyArray")
        {
            return null;
        }

        foreach (var namespaceScope in _namespaceScopes)
        {
            if (namespaceScope.Types.TryGetValue(name, out var scopedType))
            {
                return scopedType;
            }
        }

        if (LocalTypeLookup?.Invoke(name) is { } localType)
        {
            return localType;
        }

        if (PreferLibraryTypes && _libraries is not null && _libraries.TryGetType(name, out var preferredLibraryType))
        {
            return preferredLibraryType;
        }

        return _types.TryGetValue(name, out var type)
            ? type
            : _libraries is not null && _libraries.TryGetType(name, out var libraryType)
                ? libraryType
                : null;
    }

    private void CheckConditionalBranchDiagnostics(
        ConditionalTypeSyntax conditional,
        IReadOnlyDictionary<string, TsType> outerEnvironment,
        IReadOnlyDictionary<string, TsType> trueBranchEnvironment,
        TsType extendsType)
    {
        // The normal conditional resolution path keeps branches lazy when the check or extends
        // types are generic. The pinned checker still visits both branches, so perform one
        // symbolic diagnostic pass per conditional node with the true branch narrowed by the
        // conditional's implied constraint (mirroring getConditionalFlowTypeOfType).
        if (_diagnosticSuppressionDepth > 0 ||
            PreferLibraryTypes ||
            !_diagnosticallyCheckedConditionals.Add(conditional))
        {
            return;
        }

        var trueDiagnosticEnvironment = CreateConditionalTrueDiagnosticEnvironment(
            conditional,
            outerEnvironment,
            trueBranchEnvironment,
            extendsType);
        // Track the cross-resolver speculative diagnostic context separately from the
        // existing per-resolver _conditionalBranchDiagnosticDepth counter below.
        using var conditionalDiagnosticScope = EnterConditionalBranchDiagnostics();
        _conditionalBranchDiagnosticDepth++;
        try
        {
            _ = ResolveType(conditional.TrueType, trueDiagnosticEnvironment);
            _ = ResolveType(conditional.FalseType, outerEnvironment);
        }
        finally
        {
            _conditionalBranchDiagnosticDepth--;
        }
    }

    private IReadOnlyDictionary<string, TsType> CreateConditionalTrueDiagnosticEnvironment(
        ConditionalTypeSyntax conditional,
        IReadOnlyDictionary<string, TsType> outerEnvironment,
        IReadOnlyDictionary<string, TsType> trueBranchEnvironment,
        TsType extendsType)
    {
        var checkType = UnwrapParenthesizedType(conditional.CheckType);
        var extendsSyntax = UnwrapParenthesizedType(conditional.ExtendsType);
        var impliedConstraint = extendsType;
        if (checkType is TupleTypeSyntax { Elements.Count: 1 } checkTuple &&
            extendsSyntax is TupleTypeSyntax { Elements.Count: 1 } &&
            extendsType is TupleType { ElementTypes.Count: 1 } extendsTuple)
        {
            checkType = UnwrapParenthesizedType(checkTuple.Elements[0]);
            impliedConstraint = extendsTuple.ElementTypes[0];
        }

        if (checkType is not TypeReferenceSyntax { TypeArguments.Count: 0, TypeName: IdentifierNameSyntax checkName })
        {
            return trueBranchEnvironment;
        }

        var parameterName = checkName.Value;
        if (trueBranchEnvironment.TryGetValue(parameterName, out var branchBinding) &&
            branchBinding is InferTypePlaceholder &&
            (!outerEnvironment.TryGetValue(parameterName, out var outerShadow) ||
             !ReferenceEquals(branchBinding, outerShadow)))
        {
            // An `infer` declaration in the extends clause shadows the outer type parameter
            // in the true branch.
            return trueBranchEnvironment;
        }

        if (!outerEnvironment.TryGetValue(parameterName, out var binding) ||
            !IsSymbolicNarrowableBinding(binding) ||
            impliedConstraint is ErrorType or PrimitiveType { DisplayName: "any" or "unknown" })
        {
            return trueBranchEnvironment;
        }

        // Provenance: pinned typescript-go internal/checker/checker.go getSubstitutionType.
        // A type-parameter base keeps its identity and carries the conditional's implied
        // constraint. Wrapping it in a fresh intersection erases that identity while the
        // grammar pass resolves nested conditionals such as `Parameters<T>`.
        TsType narrowed = binding is TypeParameterType bindingParameter
            ? bindingParameter.Narrow(impliedConstraint)
            : new IntersectionType([impliedConstraint, binding]);
        if (ReferenceEquals(narrowed, binding))
        {
            return trueBranchEnvironment;
        }

        var values = new Dictionary<string, TsType>(trueBranchEnvironment, StringComparer.Ordinal)
        {
            [parameterName] = narrowed,
        };
        return trueBranchEnvironment is TypeParameterEnvironment typeParameterEnvironment
            ? new TypeParameterEnvironment(
                values,
                typeParameterEnvironment.DeclaredConstraints,
                typeParameterEnvironment.Owner)
            : values;
    }

    internal IReadOnlyDictionary<string, TsType> CreateConditionalTrueGrammarEnvironment(
        ConditionalTypeSyntax conditional,
        IReadOnlyDictionary<string, TsType> environment)
    {
        var checkType = UnwrapParenthesizedType(conditional.CheckType);
        if (checkType is TupleTypeSyntax { Elements.Count: 1 } checkTuple)
        {
            checkType = UnwrapParenthesizedType(checkTuple.Elements[0]);
        }

        // Only a naked check type can narrow an outer type parameter in the true branch.
        // Avoid resolving the extends clause for computed checks such as T[K], where mapped
        // parameters are intentionally absent from the grammar environment.
        if (checkType is not TypeReferenceSyntax { TypeArguments.Count: 0 })
        {
            return environment;
        }

        var extendsType = ResolveTypeForGrammarCheck(conditional.ExtendsType, environment);
        return CreateConditionalTrueDiagnosticEnvironment(
            conditional,
            environment,
            environment,
            extendsType);
    }

    private static bool IsSymbolicNarrowableBinding(TsType type) => type switch
    {
        TypeParameterType or InferTypePlaceholder => true,
        IntersectionType intersection => intersection.Types.Any(IsSymbolicNarrowableBinding),
        _ => false,
    };

    private static void CollectInferTypeReferenceSites(TypeSyntax type, List<InferTypeReferenceSite> sites)
    {
        switch (type)
        {
            case InferTypeSyntax infer:
                if (infer.Constraint is not null)
                {
                    CollectInferTypeReferenceSites(infer.Constraint, sites);
                }

                break;
            case TypeReferenceSyntax reference:
                for (var i = 0; i < reference.TypeArguments.Count; i++)
                {
                    var argument = reference.TypeArguments[i];
                    if (UnwrapParenthesizedType(argument) is InferTypeSyntax inferArgument)
                    {
                        sites.Add(new InferTypeReferenceSite(
                            inferArgument,
                            reference,
                            i,
                            InferConstraintSiteKind.TypeReferenceArgument));
                    }

                    CollectInferTypeReferenceSites(argument, sites);
                }

                break;
            case ArrayTypeSyntax array:
                CollectInferTypeReferenceSites(array.ElementType, sites);
                break;
            case TupleTypeSyntax tuple:
                foreach (var element in tuple.Elements)
                {
                    CollectInferTypeReferenceSites(element, sites);
                }

                break;
            case UnionTypeSyntax union:
                foreach (var member in union.Types)
                {
                    CollectInferTypeReferenceSites(member, sites);
                }

                break;
            case IntersectionTypeSyntax intersection:
                foreach (var member in intersection.Types)
                {
                    CollectInferTypeReferenceSites(member, sites);
                }

                break;
            case ParenthesizedTypeSyntax parenthesized:
                CollectInferTypeReferenceSites(parenthesized.Type, sites);
                break;
            case ConditionalTypeSyntax conditional:
                CollectInferTypeReferenceSites(conditional.CheckType, sites);
                CollectInferTypeReferenceSites(conditional.ExtendsType, sites);
                CollectInferTypeReferenceSites(conditional.TrueType, sites);
                CollectInferTypeReferenceSites(conditional.FalseType, sites);
                break;
            case MappedTypeSyntax mapped:
                if (UnwrapParenthesizedType(mapped.Constraint) is InferTypeSyntax mappedKeyInfer)
                {
                    sites.Add(new InferTypeReferenceSite(
                        mappedKeyInfer,
                        null,
                        -1,
                        InferConstraintSiteKind.MappedKey));
                }

                CollectInferTypeReferenceSites(mapped.Constraint, sites);
                if (mapped.NameType is not null)
                {
                    CollectInferTypeReferenceSites(mapped.NameType, sites);
                }

                if (mapped.Type is not null)
                {
                    CollectInferTypeReferenceSites(mapped.Type, sites);
                }

                break;
            case IndexedAccessTypeSyntax indexedAccess:
                CollectInferTypeReferenceSites(indexedAccess.ObjectType, sites);
                CollectInferTypeReferenceSites(indexedAccess.IndexType, sites);
                break;
            case KeyOfTypeSyntax keyOf:
                CollectInferTypeReferenceSites(keyOf.Type, sites);
                break;
            case TypeOperatorSyntax typeOperator:
                CollectInferTypeReferenceSites(typeOperator.Type, sites);
                break;
            case TypeQuerySyntax query:
                foreach (var argument in query.TypeArguments)
                {
                    CollectInferTypeReferenceSites(argument, sites);
                }

                break;
            case TypePredicateSyntax { Type: { } predicateType }:
                CollectInferTypeReferenceSites(predicateType, sites);
                break;
            case FunctionTypeSyntax function:
                foreach (var typeParameter in function.TypeParameters)
                {
                    if (typeParameter.Constraint is not null)
                    {
                        CollectInferTypeReferenceSites(typeParameter.Constraint, sites);
                    }

                    if (typeParameter.Default is not null)
                    {
                        CollectInferTypeReferenceSites(typeParameter.Default, sites);
                    }
                }

                CollectInferTypeReferenceSitesFromParameters(function.Parameters, sites);
                if (function.ReturnType is not null)
                {
                    CollectInferTypeReferenceSites(function.ReturnType, sites);
                }

                break;
            case RestTypeSyntax rest:
                if (UnwrapParenthesizedType(rest.Type) is InferTypeSyntax restInfer)
                {
                    sites.Add(new InferTypeReferenceSite(
                        restInfer,
                        null,
                        -1,
                        InferConstraintSiteKind.Rest));
                }

                CollectInferTypeReferenceSites(rest.Type, sites);
                break;
            case OptionalTypeSyntax optional:
                CollectInferTypeReferenceSites(optional.Type, sites);
                break;
            case NamedTupleMemberSyntax namedTupleMember:
                if (namedTupleMember.IsRest &&
                    UnwrapParenthesizedType(namedTupleMember.Type) is InferTypeSyntax namedRestInfer)
                {
                    sites.Add(new InferTypeReferenceSite(
                        namedRestInfer,
                        null,
                        -1,
                        InferConstraintSiteKind.Rest));
                }

                CollectInferTypeReferenceSites(namedTupleMember.Type, sites);
                break;
            case ImportTypeSyntax importType:
                CollectInferTypeReferenceSites(importType.Argument, sites);

                foreach (var argument in importType.TypeArguments)
                {
                    CollectInferTypeReferenceSites(argument, sites);
                }

                break;
            case TemplateLiteralTypeSyntax template:
                foreach (var span in template.Spans)
                {
                    if (UnwrapParenthesizedType(span.Type) is InferTypeSyntax templateInfer)
                    {
                        sites.Add(new InferTypeReferenceSite(
                            templateInfer,
                            null,
                            -1,
                            InferConstraintSiteKind.TemplateLiteralSpan));
                    }

                    CollectInferTypeReferenceSites(span.Type, sites);
                }

                break;
            case ObjectTypeSyntax objectType:
                CollectInferTypeReferenceSitesFromElements(objectType.Members, sites);
                break;
        }
    }

    private static void CollectInferTypeReferenceSitesFromParameters(
        IReadOnlyList<ParameterSyntax> parameters,
        List<InferTypeReferenceSite> sites)
    {
        foreach (var parameter in parameters)
        {
            if (parameter.Type is not null)
            {
                if (parameter.IsRest &&
                    UnwrapParenthesizedType(parameter.Type) is InferTypeSyntax restInfer)
                {
                    sites.Add(new InferTypeReferenceSite(
                        restInfer,
                        null,
                        -1,
                        InferConstraintSiteKind.Rest));
                }

                CollectInferTypeReferenceSites(parameter.Type, sites);
            }
        }
    }

    private static void CollectInferTypeReferenceSitesFromElements(
        IReadOnlyList<TypeElementSyntax> members,
        List<InferTypeReferenceSite> sites)
    {
        foreach (var member in members)
        {
            switch (member)
            {
                case PropertySignatureSyntax { Type: { } propertyType }:
                    CollectInferTypeReferenceSites(propertyType, sites);
                    break;
                case IndexSignatureSyntax indexSignature:
                    CollectInferTypeReferenceSites(indexSignature.KeyType, sites);
                    CollectInferTypeReferenceSites(indexSignature.ValueType, sites);
                    break;
                case MethodSignatureSyntax method:
                    CollectInferTypeReferenceSitesFromParameters(method.Parameters, sites);
                    if (method.ReturnType is not null)
                    {
                        CollectInferTypeReferenceSites(method.ReturnType, sites);
                    }

                    break;
                case CallSignatureSyntax call:
                    CollectInferTypeReferenceSitesFromParameters(call.Parameters, sites);
                    if (call.ReturnType is not null)
                    {
                        CollectInferTypeReferenceSites(call.ReturnType, sites);
                    }

                    break;
                case ConstructSignatureSyntax construct:
                    CollectInferTypeReferenceSitesFromParameters(construct.Parameters, sites);
                    if (construct.ReturnType is not null)
                    {
                        CollectInferTypeReferenceSites(construct.ReturnType, sites);
                    }

                    break;
            }
        }
    }

    private static bool HasUnresolvedEnvironment(IReadOnlyDictionary<string, TsType> environment) =>
        environment.Values.Any(static type => type is TypeParameterType or InferTypePlaceholder or DeferredType);

    private TsType ResolveKeyOfType(TsType target)
    {
        // Provenance: pinned typescript-go internal/checker/checker.go getIndexTypeEx maps
        // keyof NoInfer<T> to NoInfer<keyof T>, preserving the inference barrier.
        if (target is NoInferType noInfer)
        {
            return NoInferType.Create(ResolveKeyOfType(noInfer.Inner));
        }

        var materializedTarget = TypeRelations.Materialize(target);
        // keyof only depends on property/index names, not on whether every property value has
        // finished resolving. Materializing these keys eagerly keeps conditional types such as
        // fp-ts Kind2<URI, E, A> evaluable after URI becomes a concrete literal, even when one
        // merged interface property still carries an unresolved recursive value type.
        if (materializedTarget is ObjectType obj &&
            obj.TypeArguments is { Count: > 0 } arguments &&
            arguments.Values.All(static argument => argument is not TypeParameterType and not InferTypePlaceholder and not DeferredType))
        {
            var keys = obj.Properties
                .Select(static property => (TsType)TypeOperations.StringLiteral(property.Name))
                .Concat(obj.IndexSignatures.Select(static signature => signature.KeyType))
                .ToArray();
            return keys.Length == 0 ? PrimitiveType.Never : new UnionType(keys);
        }

        if (materializedTarget is IntersectionType intersection)
        {
            var materializedMembers = intersection.Types
                .Select(TypeRelations.Materialize)
                .ToArray();
            if (materializedMembers.All(static member =>
                    member is ObjectType { IsUnresolvedMappedProxy: false } or ArrayType or TupleType))
            {
                var normalizedIntersection = materializedMembers.Length == 1
                    ? materializedMembers[0]
                    : new IntersectionType(materializedMembers);
                if (TypeOperations.ResolveKeyOf(new KeyOfType(normalizedIntersection, this)) is { } keys &&
                    keys is not DeferredType)
                {
                    return keys;
                }
            }
        }

        return new KeyOfType(target, this);
    }

    private static void CollectInferTypes(TypeSyntax type, List<InferTypeSyntax> inferTypes)
    {
        switch (type)
        {
            case InferTypeSyntax infer:
                inferTypes.Add(infer);
                if (infer.Constraint is not null)
                {
                    CollectInferTypes(infer.Constraint, inferTypes);
                }

                break;
            case TypePredicateSyntax predicate:
                if (predicate.Type is not null)
                {
                    CollectInferTypes(predicate.Type, inferTypes);
                }

                break;
            case ArrayTypeSyntax array:
                CollectInferTypes(array.ElementType, inferTypes);
                break;
            case TupleTypeSyntax tuple:
                foreach (var element in tuple.Elements)
                {
                    CollectInferTypes(element, inferTypes);
                }

                break;
            case UnionTypeSyntax union:
                foreach (var item in union.Types)
                {
                    CollectInferTypes(item, inferTypes);
                }

                break;
            case IntersectionTypeSyntax intersection:
                foreach (var item in intersection.Types)
                {
                    CollectInferTypes(item, inferTypes);
                }

                break;
            case ParenthesizedTypeSyntax parenthesized:
                CollectInferTypes(parenthesized.Type, inferTypes);
                break;
            case RestTypeSyntax rest:
                CollectInferTypes(rest.Type, inferTypes);
                break;
            case OptionalTypeSyntax optional:
                CollectInferTypes(optional.Type, inferTypes);
                break;
            case NamedTupleMemberSyntax namedTupleMember:
                CollectInferTypes(namedTupleMember.Type, inferTypes);
                break;
            case TemplateLiteralTypeSyntax template:
                foreach (var span in template.Spans)
                {
                    CollectInferTypes(span.Type, inferTypes);
                }

                break;
            case KeyOfTypeSyntax keyOf:
                CollectInferTypes(keyOf.Type, inferTypes);
                break;
            case IndexedAccessTypeSyntax indexedAccess:
                CollectInferTypes(indexedAccess.ObjectType, inferTypes);
                CollectInferTypes(indexedAccess.IndexType, inferTypes);
                break;
            case TypeOperatorSyntax typeOperator:
                CollectInferTypes(typeOperator.Type, inferTypes);
                break;
            case MappedTypeSyntax mapped:
                CollectInferTypes(mapped.Constraint, inferTypes);
                if (mapped.NameType is not null)
                {
                    CollectInferTypes(mapped.NameType, inferTypes);
                }

                if (mapped.Type is not null)
                {
                    CollectInferTypes(mapped.Type, inferTypes);
                }

                break;
            case ObjectTypeSyntax objectType:
                foreach (var member in objectType.Members)
                {
                    switch (member)
                    {
                        case PropertySignatureSyntax property when property.Type is not null:
                            CollectInferTypes(property.Type, inferTypes);
                            break;
                        case IndexSignatureSyntax indexSignature:
                            CollectInferTypes(indexSignature.KeyType, inferTypes);
                            CollectInferTypes(indexSignature.ValueType, inferTypes);
                            break;
                        case MethodSignatureSyntax method:
                            foreach (var parameter in method.Parameters)
                            {
                                if (parameter.Type is not null)
                                {
                                    CollectInferTypes(parameter.Type, inferTypes);
                                }
                            }

                            if (method.ReturnType is not null)
                            {
                                CollectInferTypes(method.ReturnType, inferTypes);
                            }

                            break;
                        case CallSignatureSyntax callSignature:
                            foreach (var parameter in callSignature.Parameters)
                            {
                                if (parameter.Type is not null)
                                {
                                    CollectInferTypes(parameter.Type, inferTypes);
                                }
                            }

                            if (callSignature.ReturnType is not null)
                            {
                                CollectInferTypes(callSignature.ReturnType, inferTypes);
                            }

                            break;
                        case ConstructSignatureSyntax constructSignature:
                            foreach (var parameter in constructSignature.Parameters)
                            {
                                if (parameter.Type is not null)
                                {
                                    CollectInferTypes(parameter.Type, inferTypes);
                                }
                            }

                            if (constructSignature.ReturnType is not null)
                            {
                                CollectInferTypes(constructSignature.ReturnType, inferTypes);
                            }

                            break;
                    }
                }

                break;
            case ConditionalTypeSyntax conditional:
                CollectInferTypes(conditional.CheckType, inferTypes);
                CollectInferTypes(conditional.ExtendsType, inferTypes);
                CollectInferTypes(conditional.TrueType, inferTypes);
                CollectInferTypes(conditional.FalseType, inferTypes);
                break;
            case TypeReferenceSyntax reference:
                foreach (var argument in reference.TypeArguments)
                {
                    CollectInferTypes(argument, inferTypes);
                }

                break;
            case TypeQuerySyntax query:
                foreach (var argument in query.TypeArguments)
                {
                    CollectInferTypes(argument, inferTypes);
                }

                break;
            case ImportTypeSyntax importType:
                CollectInferTypes(importType.Argument, inferTypes);

                foreach (var argument in importType.TypeArguments)
                {
                    CollectInferTypes(argument, inferTypes);
                }

                break;
            case FunctionTypeSyntax function:
                foreach (var parameter in function.Parameters)
                {
                    if (parameter.Type is not null)
                    {
                        CollectInferTypes(parameter.Type, inferTypes);
                    }
                }

                if (function.ReturnType is not null)
                {
                    CollectInferTypes(function.ReturnType, inferTypes);
                }

                break;
        }
    }

    private ResolvedObjectMembers ResolveMembers(
        IReadOnlyList<TypeElementSyntax> members,
        IReadOnlyDictionary<string, TsType> environment,
        bool allowThisInMemberTypes = true)
    {
        var memberTypeEnvironment = environment;
        if (!allowThisInMemberTypes && environment.ContainsKey("this"))
        {
            // Provenance: pinned typescript-go internal/checker/checker.go getThisType.
            // A type literal's member type annotations are not members of the enclosing class
            // or interface, while computed property name expressions retain the outer context.
            var builder = ImmutableDictionary.CreateBuilder<string, TsType>();
            foreach (var pair in environment)
            {
                if (pair.Key != "this")
                {
                    builder[pair.Key] = pair.Value;
                }
            }

            memberTypeEnvironment = builder.ToImmutable();
        }

        List<TsProperty>? properties = null;
        List<IndexSignatureType>? indexSignatures = null;
        List<FunctionType>? callSignatures = null;
        List<ConstructorType>? constructSignatures = null;
        for (var memberIndex = 0; memberIndex < members.Count; memberIndex++)
        {
            var member = members[memberIndex];
            switch (member)
            {
                case PropertySignatureSyntax property:
                    var propertyKeyType = ValidateComputedPropertyName(property.Name, environment);
                    TsType propertyType;
                    if (property.Type is null)
                    {
                        propertyType = PrimitiveType.Any;
                    }
                    else
                    {
                        _resolvingPropertySignatures.Push(property);
                        try
                        {
                            using (new DeferredAliasBoundary())
                            using (new DeferredObjectPropertyTypeBoundary())
                            {
                                propertyType = ResolveType(property.Type, memberTypeEnvironment);
                            }
                        }
                        finally
                        {
                            _resolvingPropertySignatures.Pop();
                        }
                    }

                    var resolvedName = ResolvePropertyName(property.Name);
                    var propertyKey = ResolvePropertyKey(
                        property.Name,
                        propertyKeyType,
                        resolvedName,
                        out var propertyIsSymbolKey,
                        out var propertySymbolKeyType);
                    var declaredName = property.Name is LiteralNameSyntax ? property.Name.Value : resolvedName;
                    properties ??= new List<TsProperty>(members.Count);
                    AddOrMergeMemberProperty(properties, new TsProperty(
                        resolvedName,
                        propertyType,
                        property.IsOptional,
                        (property.Modifiers & SyntaxModifiers.Readonly) != 0,
                        declaredName,
                        property.Name.Span,
                        property.Type?.Span,
                        Declaration: property,
                        IsSymbolKey: propertyIsSymbolKey)
                    {
                        Key = propertyKey,
                        SymbolKeyType = propertySymbolKeyType,
                    });
                    break;
                case MethodSignatureSyntax method:
                    if (method.AccessorKind == AccessorKind.Get)
                    {
                        var getterKeyType = ValidateComputedPropertyName(method.Name, environment);
                        var getterName = ResolvePropertyName(method.Name);
                        var getterKey = ResolvePropertyKey(
                            method.Name,
                            getterKeyType,
                            getterName,
                            out var getterIsSymbolKey,
                            out var getterSymbolKeyType);
                        TsType getterType;
                        using (new DeferredAliasBoundary())
                        {
                            getterType = method.ReturnType is null ? PrimitiveType.Any : ResolveType(method.ReturnType, memberTypeEnvironment);
                        }

                        properties ??= new List<TsProperty>(members.Count);
                        AddOrMergeMemberProperty(properties, new TsProperty(
                            getterName,
                            getterType,
                            method.IsOptional,
                            IsReadonly: true,
                            Declaration: method,
                            IsSymbolKey: getterIsSymbolKey)
                        {
                            Key = getterKey,
                            SymbolKeyType = getterSymbolKeyType,
                        });
                        break;
                    }

                    if (method.AccessorKind == AccessorKind.Set)
                    {
                        TsType setterType = PrimitiveType.Any;
                        if (method.Parameters.Count > 0)
                        {
                            var setterBindings = CreateTypeQueryBindings();
                            using (new DeferredAliasBoundary())
                            {
                                setterType = ResolveParameterWithTypeQueryBindings(
                                    method.Parameters[0],
                                    memberTypeEnvironment,
                                    setterBindings,
                                    reportUnusedRenames: true).Type;
                            }
                        }
                        var setterName = ResolvePropertyName(method.Name);
                        var setterKeyType = ValidateComputedPropertyName(method.Name, environment);
                        var setterKey = ResolvePropertyKey(
                            method.Name,
                            setterKeyType,
                            setterName,
                            out var setterIsSymbolKey,
                            out var setterSymbolKeyType);
                        var existingPropertyIndex = -1;
                        if (properties is not null)
                        {
                            for (var i = 0; i < properties.Count; i++)
                            {
                                if (properties[i].Key == setterKey)
                                {
                                    existingPropertyIndex = i;
                                    break;
                                }
                            }
                        }

                        if (existingPropertyIndex >= 0)
                        {
                            properties![existingPropertyIndex] = properties[existingPropertyIndex] with
                            {
                                IsReadonly = false,
                                IsSymbolKey = properties[existingPropertyIndex].IsSymbolKey || setterIsSymbolKey,
                                SymbolKeyType = properties[existingPropertyIndex].SymbolKeyType ?? setterSymbolKeyType,
                            };
                        }
                        else
                        {
                            properties ??= new List<TsProperty>(members.Count);
                            properties.Add(new TsProperty(
                                setterName,
                                setterType,
                                method.IsOptional,
                                IsReadonly: false,
                                Declaration: method,
                                IsSymbolKey: setterIsSymbolKey)
                            {
                                Key = setterKey,
                                SymbolKeyType = setterSymbolKeyType,
                            });
                        }

                        break;
                    }

                    IReadOnlyDictionary<string, TsType> methodEnvironment;
                    ParameterType[] parameters;
                    TypePredicateInfo? methodPredicate = null;
                    TsType methodReturnType;
                    TsType? methodContextualThisType;
                    using (new DeferredAliasBoundary())
                    {
                        methodEnvironment = CreateMethodEnvironment(memberTypeEnvironment, method.TypeParameters);
                        parameters = ResolveRuntimeParameters(
                            method.Parameters,
                            methodEnvironment,
                            reportUnusedRenames: true,
                            out var methodValueBindings);
                        if (method.ReturnType is TypePredicateSyntax methodTypePredicate)
                        {
                            methodPredicate = TypePredicateInfo.FromSyntax(
                                methodTypePredicate,
                                methodTypePredicate.Type is null
                                    ? null
                                    : ResolveTypeWithTypeQueryBindings(methodTypePredicate.Type, methodEnvironment, methodValueBindings));
                            methodReturnType = methodTypePredicate.IsAsserts ? PrimitiveType.Void : PrimitiveType.Boolean;
                        }
                        else
                        {
                            methodReturnType = method.ReturnType is null
                                ? PrimitiveType.Any
                                : ResolveTypeWithTypeQueryBindings(method.ReturnType, methodEnvironment, methodValueBindings);
                        }
                        methodContextualThisType = ResolveContextualThisType(method.Parameters, methodEnvironment);
                    }

                    properties ??= new List<TsProperty>(members.Count);
                    var methodKeyType = ValidateComputedPropertyName(method.Name, environment);
                    var methodName = ResolvePropertyName(method.Name);
                    var methodKey = ResolvePropertyKey(
                        method.Name,
                        methodKeyType,
                        methodName,
                        out var methodIsSymbolKey,
                        out var methodSymbolKeyType);
                    AddOrMergeMemberProperty(properties, new TsProperty(
                        methodName,
                        new FunctionType(
                            parameters,
                            methodReturnType,
                            typeParameters: GetTypeParameters(methodEnvironment, method.TypeParameters),
                            typePredicate: methodPredicate,
                            bivariantParameters: true,
                            contextualThisType: methodContextualThisType),
                        method.IsOptional,
                        (method.Modifiers & SyntaxModifiers.Readonly) != 0,
                        Declaration: method,
                        IsSymbolKey: methodIsSymbolKey)
                    {
                        Key = methodKey,
                        SymbolKeyType = methodSymbolKeyType,
                    });
                    break;
                case IndexSignatureSyntax indexSignature:
                    var indexKeyType = ResolveType(indexSignature.KeyType, memberTypeEnvironment);
                    ValidateIndexSignature(indexSignature, indexSignature.ParameterName, indexSignature.ValueType, indexKeyType);
                    new IndexSignatureType(
                        indexKeyType,
                        ResolveType(indexSignature.ValueType, memberTypeEnvironment),
                        (indexSignature.Modifiers & SyntaxModifiers.Readonly) != 0,
                        indexSignature.ParameterName.Value)
                        .AddExpandedIndexSignatures(indexSignatures ??= new List<IndexSignatureType>());
                    break;
                case CallSignatureSyntax callSignature:
                    IReadOnlyDictionary<string, TsType> callEnvironment;
                    ParameterType[] callParameters;
                    TypePredicateInfo? callPredicate = null;
                    TsType callReturnType;
                    TsType? callContextualThisType;
                    using (new DeferredAliasBoundary())
                    {
                        callEnvironment = CreateMethodEnvironment(memberTypeEnvironment, callSignature.TypeParameters);
                        callParameters = ResolveRuntimeParameters(
                            callSignature.Parameters,
                            callEnvironment,
                            reportUnusedRenames: true,
                            out var callValueBindings);
                        if (callSignature.ReturnType is TypePredicateSyntax callTypePredicate)
                        {
                            callPredicate = TypePredicateInfo.FromSyntax(
                                callTypePredicate,
                                callTypePredicate.Type is null
                                    ? null
                                    : ResolveTypeWithTypeQueryBindings(callTypePredicate.Type, callEnvironment, callValueBindings));
                            callReturnType = callTypePredicate.IsAsserts ? PrimitiveType.Void : PrimitiveType.Boolean;
                        }
                        else
                        {
                            callReturnType = callSignature.ReturnType is null
                                ? PrimitiveType.Any
                                : ResolveTypeWithTypeQueryBindings(callSignature.ReturnType, callEnvironment, callValueBindings);
                        }
                        callContextualThisType = ResolveContextualThisType(callSignature.Parameters, callEnvironment);
                    }

                    (callSignatures ??= new List<FunctionType>()).Add(new FunctionType(
                        callParameters,
                        callReturnType,
                        typeParameters: GetTypeParameters(callEnvironment, callSignature.TypeParameters),
                        typePredicate: callPredicate,
                        contextualThisType: callContextualThisType));
                    break;
                case ConstructSignatureSyntax constructSignature:
                    IReadOnlyDictionary<string, TsType> constructEnvironment;
                    ParameterType[] constructParameters;
                    TsType constructReturnType;
                    using (new DeferredAliasBoundary())
                    {
                        constructEnvironment = CreateMethodEnvironment(memberTypeEnvironment, constructSignature.TypeParameters);
                        constructParameters = ResolveRuntimeParameters(
                            constructSignature.Parameters,
                            constructEnvironment,
                            reportUnusedRenames: true,
                            out var constructValueBindings);
                        constructReturnType = constructSignature.ReturnType is null
                            ? PrimitiveType.Any
                            : ResolveTypeWithTypeQueryBindings(constructSignature.ReturnType, constructEnvironment, constructValueBindings);
                    }
                    (constructSignatures ??= new List<ConstructorType>()).Add(new ConstructorType(
                        constructParameters,
                        constructReturnType,
                        typeParameters: GetTypeParameters(constructEnvironment, constructSignature.TypeParameters)));
                    break;
            }
        }

        IReadOnlyList<TsProperty> resolvedProperties = properties is null
            ? Array.Empty<TsProperty>()
            : properties;
        IReadOnlyList<IndexSignatureType> resolvedIndexSignatures = indexSignatures is null
            ? Array.Empty<IndexSignatureType>()
            : indexSignatures;
        IReadOnlyList<FunctionType> resolvedCallSignatures = callSignatures is null
            ? Array.Empty<FunctionType>()
            : callSignatures;
        IReadOnlyList<ConstructorType> resolvedConstructSignatures = constructSignatures is null
            ? Array.Empty<ConstructorType>()
            : constructSignatures;

        return new ResolvedObjectMembers(
            resolvedProperties,
            resolvedIndexSignatures,
            resolvedCallSignatures,
            resolvedConstructSignatures);
    }

    private static void AddOrMergeMemberProperty(List<TsProperty> properties, TsProperty property)
    {
        var existingIndex = -1;
        for (var i = 0; i < properties.Count; i++)
        {
            if (properties[i].Key == property.Key)
            {
                existingIndex = i;
                break;
            }
        }

        if (existingIndex < 0)
        {
            properties.Add(property);
            return;
        }

        var existingProperty = properties[existingIndex];
        if (IsAccessorMember(existingProperty) && IsAccessorMember(property))
        {
            // Provenance: pinned typescript-go internal/binder/binder.go declareSymbolEx and
            // internal/checker/checker.go isReadonlySymbol/getTypeOfAccessors. Getter and setter
            // declarations merge into one accessor symbol whose readonly flag is present only
            // when there is no setter, independent of declaration order; the read type comes
            // from the getter when one exists.
            var keepExisting = IsSetterAccessor(property) && IsGetterAccessor(existingProperty);
            var selected = keepExisting ? existingProperty : property;
            properties[existingIndex] = selected with
            {
                IsReadonly = existingProperty.IsReadonly && property.IsReadonly,
                IsSymbolKey = existingProperty.IsSymbolKey || property.IsSymbolKey,
                SymbolKeyType = existingProperty.SymbolKeyType ?? property.SymbolKeyType,
                FirstDeclaration = existingProperty.FirstDeclaration ?? existingProperty.Declaration ??
                    property.FirstDeclaration ?? property.Declaration,
            };
            return;
        }

        var existingOverloads = GetMethodOverloads(existingProperty.Type);
        var incomingOverloads = GetMethodOverloads(property.Type);
        if (existingOverloads is not null && incomingOverloads is not null &&
            (existingOverloads.Any(HasTypePredicateSignature) ||
             incomingOverloads.Any(HasTypePredicateSignature) ||
             ShouldPreserveOverloadSet(existingOverloads, incomingOverloads)))
        {
            properties[existingIndex] = property with
            {
                Type = new ObjectType(
                    property.Name,
                    // Method signatures keep their source/declaration-group order.
                    callSignatures: OrderMergedOverloads([.. existingOverloads, .. incomingOverloads]))
                {
                    IsSyntheticOverloadHolder = true,
                },
                FirstDeclaration = existingProperty.FirstDeclaration ?? existingProperty.Declaration ??
                    property.FirstDeclaration ?? property.Declaration,
            };
        }
        else
        {
            properties[existingIndex] = property;
        }
    }

    private static bool IsAccessorMember(TsProperty property) =>
        IsGetterAccessor(property) || IsSetterAccessor(property);

    private static bool IsGetterAccessor(TsProperty property) =>
        property.Declaration is MethodSignatureSyntax { AccessorKind: AccessorKind.Get } or
            GetAccessorDeclarationSyntax;

    private static bool IsSetterAccessor(TsProperty property) =>
        property.Declaration is MethodSignatureSyntax { AccessorKind: AccessorKind.Set } or
            SetAccessorDeclarationSyntax;

    internal static bool ShouldPreserveOverloadSet(
        IReadOnlyList<FunctionType> existing,
        IReadOnlyList<FunctionType> incoming)
    {
        _ = existing;
        _ = incoming;
        // Provenance: pinned typescript-go internal/checker/checker.go getSignaturesOfSymbol
        // retains every overload declaration in declaration order, including non-generic rest
        // families and mixed generic/void families. Dropping those signatures here makes the
        // first overload invisible before call resolution.
        return true;
    }

    internal static IReadOnlyList<FunctionType> OrderMergedOverloads(
        IReadOnlyList<FunctionType> signatures,
        bool promoteLibraryCollectionSlots = false)
    {
        var hasGeneric = signatures.Any(static signature => signature.TypeParameters.Count > 0);
        var hasNonGeneric = signatures.Any(static signature => signature.TypeParameters.Count == 0);
        if (hasGeneric && hasNonGeneric)
        {
            // When a generic overload's arguments already determine its type parameters, an
            // outer assignment context must not replace that argument inference. Keep those
            // return positions transparent but non-inferable so overload fallback cannot turn
            // a return-type mismatch into a false match against the non-generic signature.
            signatures = signatures.Select(static signature =>
            {
                if (signature.TypeParameters.Count == 0 ||
                    !ShouldSuppressContextualReturnInference(signature))
                {
                    return signature;
                }

                return new FunctionType(
                    signature.Parameters,
                    NoInferType.Create(signature.ReturnType),
                    signature.Name,
                    typeParameterNames: signature.TypeParameterNames,
                    typeParameters: signature.TypeParameters,
                    typePredicate: signature.TypePredicate,
                    aliasDisplayName: signature.AliasDisplayName);
            }).ToArray();
        }

        // The checker's contextual callback inference recognizes Iterable<T> directly, while
        // ArrayLike<T> is matched through its index signature. When declaration merging supplies
        // both forms (Array.from), place the union form first so an array/tuple argument still
        // infers its element type during contextual argument checking. Other families retain
        // their declaration order except for the local collection-family slot promotion below.
        static bool HasIterableUnionParameter(FunctionType signature) =>
            signature.Parameters.Any(static parameter =>
                TypeRelations.Materialize(parameter.Type) is UnionType union &&
                union.Types.Any(static member =>
                    TypeRelations.Materialize(member) is ObjectType { Name: { } name } &&
                    name.StartsWith("Iterable<", StringComparison.Ordinal)));

        if (!signatures.Any(HasIterableUnionParameter))
        {
            if (!promoteLibraryCollectionSlots)
            {
                return signatures;
            }

            // Provenance: pinned typescript-go internal/checker/checker.go resolveCall tries the
            // subtype relation before assignability. For merged collection overload families
            // (for example Promise.all/race/allSettled/any), an array/tuple argument selects the
            // array/tuple-constrained generic in bundled library declarations. Promote only
            // within slots already occupied by array-constrained or Iterable-parameter
            // signatures, and only when the caller proves this is a bundled-library merge;
            // user declarations and same-declaration methods stay in their original order.
            static bool IsArrayOrTupleConstraint(TsType? rawType)
            {
                if (rawType is null)
                {
                    return false;
                }

                return TypeRelations.Materialize(rawType) switch
                {
                    ArrayType or TupleType => true,
                    UnionType union => union.Types.Any(IsArrayOrTupleConstraint),
                    _ => false,
                };
            }

            static bool HasArrayOrTupleTypeParameterConstraint(FunctionType signature) =>
                signature.TypeParameters.Any(static parameter =>
                    IsArrayOrTupleConstraint(parameter.ActualConstraint ?? parameter.Constraint));

            static bool IsIterableParameterType(TsType rawType) =>
                TypeRelations.Materialize(rawType) switch
                {
                    ObjectType { Name: { } name } => name.StartsWith("Iterable<", StringComparison.Ordinal),
                    UnionType union => union.Types.Any(IsIterableParameterType),
                    _ => false,
                };

            static bool HasIterableParameter(FunctionType signature) =>
                signature.Parameters.Any(static parameter => IsIterableParameterType(parameter.Type));

            var arrayConstrained = new bool[signatures.Count];
            var iterableFamily = new bool[signatures.Count];
            var collectionSlots = new List<int>();
            for (var index = 0; index < signatures.Count; index++)
            {
                arrayConstrained[index] = HasArrayOrTupleTypeParameterConstraint(signatures[index]);
                iterableFamily[index] = HasIterableParameter(signatures[index]);
                if (arrayConstrained[index] || iterableFamily[index])
                {
                    collectionSlots.Add(index);
                }
            }

            if (!arrayConstrained.Contains(true) || !iterableFamily.Contains(true))
            {
                return signatures;
            }

            var promoted = collectionSlots
                .Where(index => arrayConstrained[index])
                .Select(index => signatures[index])
                .Concat(collectionSlots
                    .Where(index => !arrayConstrained[index] && iterableFamily[index])
                    .Select(index => signatures[index]))
                .ToArray();
            var reordered = signatures.ToArray();
            for (var index = 0; index < collectionSlots.Count; index++)
            {
                reordered[collectionSlots[index]] = promoted[index];
            }

            return reordered;
        }

        return signatures
            .OrderByDescending(HasIterableUnionParameter)
            .ToArray();
    }

    private static bool ShouldSuppressContextualReturnInference(FunctionType signature)
    {
        var allTypeParameters = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        foreach (var typeParameter in signature.TypeParameters)
        {
            allTypeParameters[typeParameter.Identity] = typeParameter;
        }

        if (!TypeSubstitutionHelpers.ContainsIdentity(
                signature.ReturnType,
                allTypeParameters,
                new HashSet<TsType>(ReferenceEqualityComparer.Instance),
                0))
        {
            return false;
        }

        foreach (var typeParameter in signature.TypeParameters)
        {
            var singleTypeParameter = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance)
            {
                [typeParameter.Identity] = typeParameter,
            };
            var inferable = false;
            foreach (var parameter in signature.Parameters)
            {
                if (!parameter.IsOptional &&
                    !parameter.IsRest &&
                    TypeSubstitutionHelpers.ContainsIdentity(
                        parameter.Type,
                        singleTypeParameter,
                        new HashSet<TsType>(ReferenceEqualityComparer.Instance),
                        0))
                {
                    inferable = true;
                    break;
                }
            }

            if (!inferable)
            {
                return false;
            }
        }

        return true;
    }

    internal static IReadOnlyList<FunctionType>? GetMethodOverloads(TsType type) => type switch
    {
        FunctionType function => [function],
        ObjectType { Name: not null, CallSignatures.Count: > 0, Properties.Count: 0, ConstructSignatures.Count: 0 } overloads => overloads.CallSignatures,
        _ => null,
    };

    internal static bool HasTypePredicateSignature(FunctionType signature) =>
        signature.TypePredicate is not null ||
        signature.Parameters.Any(static parameter =>
            parameter.Type is FunctionType { TypePredicate: not null });

    private IReadOnlyList<TsProperty> ResolveProperties(IReadOnlyList<TypeElementSyntax> members, IReadOnlyDictionary<string, TsType> environment) =>
        ResolveMembers(members, environment).Properties;

    private TsType? ResolveContextualThisType(
        IReadOnlyList<ParameterSyntax> parameters,
        IReadOnlyDictionary<string, TsType> environment)
    {
        if (parameters.Count == 0 ||
            parameters[0].Name is not IdentifierNameSyntax { Value: "this" })
        {
            return null;
        }

        if (parameters[0].Type is not { } thisTypeSyntax)
        {
            return PrimitiveType.Any;
        }

        // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
        // getThisType reports TS2526 and returns errorType when `this` is outside a
        // non-static class or interface member. Preserve that recovery value here so an
        // invalid contextual receiver does not cascade into TS2339 diagnostics.
        if (thisTypeSyntax is ThisTypeSyntax && !environment.ContainsKey("this"))
        {
            _ = ResolveType(thisTypeSyntax, environment);
            return ErrorType.Instance;
        }

        return ResolveType(thisTypeSyntax, environment);
    }

    private ParameterType[] ResolveRuntimeParameters(
        IReadOnlyList<ParameterSyntax> parameters,
        IReadOnlyDictionary<string, TsType> environment,
        bool reportUnusedRenames,
        out Dictionary<string, TypeQueryBinding> valueBindings)
    {
        // A TypeScript `this` parameter only types the receiver and is erased from the
        // runtime argument list. Keeping it in FunctionType.Parameters shifts every
        // subsequent argument (for example Function.apply(thisArg, argArray)).
        valueBindings = CreateTypeQueryBindings();
        var runtimeParameters = GetRuntimeParameters(parameters);
        if (runtimeParameters.Count == 0)
        {
            return [];
        }

        var resolved = new ParameterType[runtimeParameters.Count];
        _conditionalFlowParameterDepth++;
        try
        {
            for (var i = 0; i < runtimeParameters.Count; i++)
            {
                resolved[i] = ResolveParameterWithTypeQueryBindings(
                    runtimeParameters[i],
                    environment,
                    valueBindings,
                    reportUnusedRenames);
            }
        }
        finally
        {
            _conditionalFlowParameterDepth--;
        }

        return resolved;
    }

    internal static IReadOnlyList<ParameterSyntax> GetRuntimeParameters(IReadOnlyList<ParameterSyntax> parameters) =>
        parameters.Count > 0 && parameters[0].Name.Value == "this"
            ? parameters.Skip(1).ToArray()
            : parameters;

    internal static bool IsThisTypeQuerySyntax(TypeSyntax? syntax)
    {
        if (syntax is not TypeQuerySyntax query)
        {
            return false;
        }

        return query.ExpressionName switch
        {
            IdentifierNameSyntax { Value: "this" } => true,
            QualifiedNameSyntax qualified =>
                GetQualifiedNameSegments(qualified) is { Count: > 0 } segments &&
                segments[0] == "this",
            _ => false,
        };
    }

    private TsType ResolveTypeQuery(TypeQuerySyntax query, IReadOnlyDictionary<string, TsType> environment)
    {
        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go getTypeFromTypeQueryNode -> checkExpressionWithTypeArguments,
        // where checkSourceElements(node.TypeArguments()) runs before resolving ExprName.
        // Resolve every parsed type argument so unresolved names and nested type errors are
        // reported even though the base value is resolved independently below.
        var typeArguments = new TsType[query.TypeArguments.Count];
        for (var i = 0; i < typeArguments.Length; i++)
        {
            typeArguments[i] = ResolveType(query.TypeArguments[i], environment);
        }

        var typeArgumentSpan = typeArguments.Length == 0
            ? query.ExpressionName.Span
            : new TextSpan(
                query.TypeArguments[0].Span.Start,
                query.TypeArguments[^1].Span.End - query.TypeArguments[0].Span.Start);

        TsType ApplyTypeArguments(TsType type) =>
            TypeQueryInstantiator is null || typeArguments.Length == 0
                ? type
                : TypeQueryInstantiator(type, typeArguments, typeArgumentSpan);

        if (query.ExpressionName is QualifiedNameSyntax qualifiedName)
        {
            return ApplyTypeArguments(ResolveQualifiedTypeQuery(query, qualifiedName, environment));
        }

        var name = query.ExpressionName.Value;
        if (name == "globalThis")
        {
            return ApplyTypeArguments(GetGlobalThisType());
        }

        if (TryGetTypeQueryBinding(name, out var typeQueryBinding))
        {
            return ApplyTypeArguments(typeQueryBinding.Type);
        }

        if (name == "this" && environment.TryGetValue("this", out var thisType))
        {
            return ApplyTypeArguments(thisType);
        }

        if (LookupLocalValue(name) is { } localValue)
        {
            TypeQueryValueReferenceRecorder?.Invoke(localValue, query.Span);
            return ApplyTypeArguments(ResolveValueTypeForInference(localValue));
        }

        if (LookupTypeQueryValue(name) is { } value)
        {
            TypeQueryValueReferenceRecorder?.Invoke(value, query.Span);
            EnsureClassStaticMemberCache(value);
            var type = _resolveValueType is not null ? _resolveValueType(value) : value.Type;
            if (value is ImportedValueSymbol imported)
            {
                if (imported.Issue == ImportedValueIssue.OnlyType)
                {
                    _diagnostics.ReportError(_source, query.ExpressionName.Span, 2693, DiagnosticMessages.Format(2693, name));
                }
            }

            return ApplyTypeArguments(type);
        }

        var isTypeOnly =
            environment.ContainsKey(name) ||
            LocalTypeLookup?.Invoke(name) is not null ||
            _types.ContainsKey(name) ||
            (_libraries is not null && _libraries.TryGetType(name, out _));
        if (isTypeOnly)
        {
            _diagnostics.ReportError(_source, query.ExpressionName.Span, 2693, DiagnosticMessages.Format(2693, name));
        }
        else
        {
            _diagnostics.ReportError(_source, query.ExpressionName.Span, 2304, DiagnosticMessages.Format(2304, name));
        }

        return ErrorType.Instance;
    }

    private ObjectType GetGlobalThisType() =>
        _globalThisType ??= new ObjectType(
            "typeof globalThis",
            propertyResolver: static () => [],
            propertyLookup: FindGlobalThisProperty);

    internal bool TryGetGlobalThisValue(string name, out ValueSymbol value)
    {
        if (ProgramGlobalValueLookup?.Invoke(name) is { } programGlobal)
        {
            value = programGlobal;
            return true;
        }

        if (_libraries is not null && t_globalThisLibraryLookupDepth == 0)
        {
            t_globalThisLibraryLookupDepth++;
            try
            {
                if (_libraries.TryGetValue(name, out var libraryValue))
                {
                    value = libraryValue;
                    return true;
                }
            }
            finally
            {
                t_globalThisLibraryLookupDepth--;
            }
        }

        if (GlobalThisScriptValueLookup?.Invoke(name) is { } scriptValue)
        {
            value = scriptValue;
            return true;
        }

        if (IncludeLocalValuesInGlobalThis && _values.TryGetValue(name, out var localValue))
        {
            value = localValue;
            return true;
        }

        value = null!;
        return false;
    }

    private TsProperty? FindGlobalThisProperty(string name)
    {
        if (name == "globalThis")
        {
            return new TsProperty(name, GetGlobalThisType(), false, true);
        }

        if (!TryGetGlobalThisValue(name, out var value))
        {
            return null;
        }

        var type = _resolveValueType is not null ? _resolveValueType(value) : value.Type;
        return new TsProperty(name, type, false, true);
    }

    private TsType ResolveQualifiedTypeQuery(
        TypeQuerySyntax query,
        QualifiedNameSyntax qualifiedName,
        IReadOnlyDictionary<string, TsType> environment)
    {
        var segments = GetQualifiedNameSegments(qualifiedName);
        var root = segments[0];
        TsType currentType;
        if (root == "this" && environment.TryGetValue("this", out var environmentThisType))
        {
            currentType = environmentThisType;
        }
        else if (TryGetTypeQueryBinding(root, out var typeQueryBinding))
        {
            currentType = typeQueryBinding.Type;
        }
        else
        {
            if (TryGetNamespaceType(root, out var namespaceType, out var alreadyReported))
            {
                var namespaceRoot = _values.GetValueOrDefault(root);
                if (namespaceRoot is null && _libraries is not null)
                {
                    _libraries.TryGetValue(root, out namespaceRoot);
                }

                if (namespaceRoot is not null)
                {
                    TypeQueryValueReferenceRecorder?.Invoke(namespaceRoot, query.Span);
                }

                for (var i = 1; i < segments.Count; i++)
                {
                    var segment = segments[i];
                    var lookup = namespaceType.Target.Context.LookupExport(namespaceType.Target, segment);
                    if (lookup.Status != ExportLookupStatus.Found ||
                        lookup.Binding is not { IsTypeOnly: false, ValueSymbol: { } valueSymbol, Owner: { } owner })
                    {
                        _diagnostics.ReportError(_source, qualifiedName.Right.Span, 2339, DiagnosticMessages.Format(2339, segment, namespaceType.DisplayName));
                        return ErrorType.Instance;
                    }

                    var valueType = ResolveLinkedValueType(owner, valueSymbol);
                    if (i < segments.Count - 1)
                    {
                        if (valueType is not ModuleNamespaceType nestedNamespace)
                        {
                            _diagnostics.ReportError(_source, qualifiedName.Right.Span, 2339, DiagnosticMessages.Format(2339, segment, namespaceType.DisplayName));
                            return ErrorType.Instance;
                        }

                        namespaceType = nestedNamespace;
                    }
                    else
                    {
                        return valueType;
                    }
                }

                return ErrorType.Instance;
            }

            if (!TryResolveTypeQueryValue(root, out currentType, out var rootValue))
            {
                if (!alreadyReported)
                {
                    _diagnostics.ReportError(_source, query.ExpressionName.Span, 2304, DiagnosticMessages.Format(2304, root));
                }

                return ErrorType.Instance;
            }

            if (rootValue is not null)
            {
                TypeQueryValueReferenceRecorder?.Invoke(rootValue, query.Span);
            }
        }

        for (var i = 1; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (currentType is ModuleNamespaceType nestedNamespace)
            {
                var lookup = nestedNamespace.Target.Context.LookupExport(nestedNamespace.Target, segment);
                if (lookup.Status != ExportLookupStatus.Found ||
                    lookup.Binding is not { IsTypeOnly: false, ValueSymbol: { } valueSymbol, Owner: { } owner })
                {
                    _diagnostics.ReportError(_source, qualifiedName.Right.Span, 2339, DiagnosticMessages.Format(2339, segment, nestedNamespace.DisplayName));
                    return ErrorType.Instance;
                }

                currentType = ResolveLinkedValueType(owner, valueSymbol);
                continue;
            }

            currentType = TypeRelations.Materialize(currentType);
            if (currentType is TypeParameterType { Constraint: not null } constrained)
            {
                currentType = TypeRelations.Materialize(constrained.Constraint);
            }

            if (currentType is ObjectType objectType)
            {
                var property = objectType.GetProperty(segment);
                if (property is not null)
                {
                    currentType = TypeRelations.AddOptionalPropertyUndefined(property.Type, property.IsOptional);
                    continue;
                }

                if (objectType.GetIndexValueType(PrimitiveType.String) is { } indexValue)
                {
                    currentType = indexValue;
                    continue;
                }
            }

            if (currentType is IntersectionType intersectionType)
            {
                var propertyResolver = UnionOrIntersectionPropertyResolver ?? _defaultUnionOrIntersectionPropertyResolver;
                var resolvedProperty = propertyResolver.GetPropertyOfUnionOrIntersectionType(intersectionType, segment);
                if (resolvedProperty is not null)
                {
                    currentType = TypeRelations.AddOptionalPropertyUndefined(
                        resolvedProperty.ResolveType(),
                        resolvedProperty.Property.IsOptional);

                    continue;
                }
            }

            if (currentType is UnionType unionType)
            {
                var members = new List<TsType>();
                var foundAll = true;
                foreach (var member in unionType.Types)
                {
                    if (TypeRelations.Materialize(member) is ObjectType memberObject &&
                        memberObject.GetProperty(segment) is { } memberProperty)
                    {
                        members.Add(TypeRelations.AddOptionalPropertyUndefined(memberProperty.Type, memberProperty.IsOptional));
                    }
                    else
                    {
                        foundAll = false;
                        break;
                    }
                }

                if (foundAll && members.Count > 0)
                {
                    currentType = new UnionType(members);
                    continue;
                }
            }

            _diagnostics.ReportError(_source, qualifiedName.Right.Span, 2339, DiagnosticMessages.Format(2339, segment, currentType.DisplayName));
            return ErrorType.Instance;
        }

        return currentType;
    }

    private bool TryResolveTypeQueryValue(string name, out TsType type, out ValueSymbol? symbol)
    {
        if (TryGetTypeQueryBinding(name, out var binding))
        {
            type = binding.Type;
            symbol = null;
            return true;
        }

        if (LookupLocalValue(name) is { } localValue)
        {
            type = ResolveValueTypeForInference(localValue);
            symbol = localValue;
            return true;
        }

        if (LookupTypeQueryValue(name) is { } value)
        {
            EnsureClassStaticMemberCache(value);
            type = _resolveValueType is not null ? _resolveValueType(value) : value.Type;
            symbol = value;
            return true;
        }

        type = ErrorType.Instance;
        symbol = null;
        return false;
    }

    private ValueSymbol? LookupTypeQueryValue(string name)
    {
        // Callers already checked type-query bindings and lexical locals, so those shadow the
        // values below. Module declarations shadow bundled globals for ordinary source, while
        // library declarations prefer the merged library view before program-global augments.
        ValueSymbol? value;
        foreach (var namespaceScope in _namespaceScopes)
        {
            if (namespaceScope.Values.TryGetValue(name, out value) ||
                namespaceScope.NamespaceValueDeclarations.TryGetValue(name, out value))
            {
                return value;
            }
        }

        if (PreferLibraryTypes && _libraries is not null && _libraries.TryGetValue(name, out value))
        {
            return value;
        }

        if (_values.TryGetValue(name, out value))
        {
            return value;
        }

        if (_libraries is not null && _libraries.TryGetValue(name, out value))
        {
            return value;
        }

        return ProgramGlobalValueLookup?.Invoke(name);
    }

    private TsType ResolveValueTypeForInference(ValueSymbol symbol)
    {
        EnsureClassStaticMemberCache(symbol);
        // ResolveValueForTypeQuery owns the IsTypeResolved transition through
        // ResolveValueSymbolType. Marking the symbol resolved before invoking the callback
        // skips resolution of imported class values reached from field/type-query inference.
        if (!symbol.IsTypeResolved && _resolveValueType is not null)
        {
            return _resolveValueType(symbol);
        }

        return symbol.Type;
    }

    private ValueSymbol? LookupLocalValue(string name)
    {
        var localValue = LocalValueLookup?.Invoke(name);
        if (localValue is null ||
            !localValue.IsTypeResolved ||
            localValue.Span.Start != 0 ||
            localValue.Span.Length != 0 ||
            localValue.VariableDeclaration is not null ||
            localValue.FunctionDeclaration is not null ||
            localValue.ClassDeclaration is not null ||
            localValue.EnumDeclaration is not null ||
            localValue.Type is not PrimitiveType { IsAny: true })
        {
            return localValue;
        }

        // Checker creates synthetic `any` placeholders for namespace-scope names before
        // checking the namespace block. A hoisted `var` whose declaration lives in a nested
        // block is not visited by the namespace checker's direct-statement pass, so bind the
        // placeholder to the real namespace symbol registered by ModuleBinder on demand.
        foreach (var namespaceScope in _namespaceScopes)
        {
            if (!namespaceScope.Values.TryGetValue(name, out var scopedValue) ||
                ReferenceEquals(scopedValue, localValue) ||
                scopedValue.VariableDeclaration is null)
            {
                continue;
            }

            var resolved = ResolveValueTypeForInference(scopedValue);
            if (resolved is not null)
            {
                localValue.Type = resolved;
            }

            break;
        }

        return localValue;
    }

    private bool TryGetNamespaceType(
        string rootName,
        out ModuleNamespaceType namespaceType,
        out bool alreadyReported,
        bool allowUmdNamespaceType = false)
    {
        namespaceType = null!;
        alreadyReported = false;
        if (!_values.TryGetValue(rootName, out var valueSymbol) &&
            !(_libraries is not null && _libraries.TryGetValue(rootName, out valueSymbol!)))
        {
            if (allowUmdNamespaceType &&
                _umdNamespaceTargets is not null &&
                _umdNamespaceTargets.TryGetValue(rootName, out var umdTarget))
            {
                namespaceType = new ModuleNamespaceType(umdTarget, isTypeOnlyImport: false);
                return true;
            }

            alreadyReported = _types.GetValueOrDefault(rootName) is ErrorTypeSymbol;
            return false;
        }

        var resolved = _resolveValueType is not null ? _resolveValueType(valueSymbol) : valueSymbol.Type;
        if (resolved is ModuleNamespaceType resolvedNamespace)
        {
            namespaceType = resolvedNamespace;
            return true;
        }

        alreadyReported = resolved.IsAny ||
            valueSymbol is ImportedValueSymbol { Issue: ImportedValueIssue.Missing or ImportedValueIssue.Circular } ||
            valueSymbol is NamespaceValueSymbol { Target: null };
        return false;
    }

    private static TsType ResolveLinkedValueType(ModuleBinder owner, ValueSymbol valueSymbol)
    {
        owner.Module.Checker.ResolveValueSymbolType(valueSymbol, topLevel: false);
        return valueSymbol.Type;
    }

    private void ReportNamespaceMemberMissing(ModuleNamespaceType namespaceType, string memberName, TextSpan span)
    {
        _diagnostics.ReportError(
            _source,
            span,
            2694,
            DiagnosticMessages.Format(2694, $"\"{namespaceType.Target.Module.ModuleId}\"", memberName));
    }

    private IReadOnlyDictionary<string, TsType> CreateMethodEnvironment(
        IReadOnlyDictionary<string, TsType> outerEnvironment,
        IReadOnlyList<TypeParameterSyntax> typeParameters)
    {
        if (typeParameters.Count == 0)
        {
            return new SignatureTypeParameterEnvironment(outerEnvironment, typeParameters);
        }

        var builder = ImmutableDictionary.CreateBuilder<string, TsType>();
        foreach (var pair in outerEnvironment)
        {
            builder[pair.Key] = pair.Value;
        }

        foreach (var parameter in typeParameters)
        {
            builder[parameter.Name.Value] = new TypeParameterType(parameter.Name.Value, identity: parameter);
        }

        Dictionary<TypeParameterSyntax, TypeParameterDefaultEntry>? localDefaultEntries = null;
        foreach (var parameter in typeParameters)
        {
            var placeholder = (TypeParameterType)builder[parameter.Name.Value];
            TsType? constraint = null;
            if (parameter.Constraint is not null)
            {
                using var constraintBoundary = new DeferredTypeParameterConstraintBoundary(parameter);
                constraint = ResolveType(parameter.Constraint, builder);
            }
            TsType? defaultType = null;
            if (!PreferLibraryTypes && parameter.Default is not null)
            {
                localDefaultEntries ??= new Dictionary<TypeParameterSyntax, TypeParameterDefaultEntry>(
                    SyntaxIdentityComparer<TypeParameterSyntax>.Instance);
                defaultType = ResolveLocalTypeParameterDefault(parameter, builder, localDefaultEntries);
            }
            builder[parameter.Name.Value] = constraint is null && defaultType is null
                ? placeholder
                : ApplyResolvedConstraint(placeholder, constraint, defaultType);
        }

        _ = NormalizeCircularTypeParameterConstraints(typeParameters, builder);

        return new SignatureTypeParameterEnvironment(builder.ToImmutable(), typeParameters);
    }

    private HashSet<TypeParameterSyntax>? NormalizeCircularTypeParameterConstraints(
        IReadOnlyList<TypeParameterSyntax> parameters,
        IDictionary<string, TsType> values)
    {
        // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
        // getResolvedBaseConstraint/getBaseConstraintOfType. Resolve each constraint graph
        // through the parameter list's own identities so self and mutual cycles are detected
        // as circular base constraints rather than treated as ordinary constrained parameters.
        Dictionary<object, TypeParameterType>? finalized = null;
        foreach (var parameter in parameters)
        {
            if (values.TryGetValue(parameter.Name.Value, out var value) &&
                value is TypeParameterType typeParameter &&
                ReferenceEquals(typeParameter.Identity, parameter))
            {
                (finalized ??= new Dictionary<object, TypeParameterType>(ReferenceEqualityComparer.Instance))[parameter] = typeParameter;
            }
        }

        if (finalized is null)
        {
            return null;
        }

        HashSet<TypeParameterSyntax>? circular = null;
        foreach (var parameter in parameters)
        {
            if (parameter.Constraint is null ||
                !finalized.TryGetValue(parameter, out var typeParameter) ||
                typeParameter.Constraint is null ||
                !IsCircularTypeParameterConstraint(parameter, typeParameter.Constraint, finalized))
            {
                continue;
            }

            (circular ??= new HashSet<TypeParameterSyntax>(SyntaxIdentityComparer<TypeParameterSyntax>.Instance)).Add(parameter);
        }

        if (circular is null)
        {
            return null;
        }

        foreach (var parameter in circular)
        {
            ReportCircularTypeParameterConstraint(parameter);
            var current = finalized[parameter];
            values[parameter.Name.Value] = current.DefaultType is null
                ? new TypeParameterType(parameter.Name.Value, identity: parameter)
                : current.WithDefaultMetadata(null, current.DefaultType);
        }

        return circular;
    }

    private static bool IsCircularTypeParameterConstraint(
        TypeParameterSyntax start,
        TsType constraint,
        IReadOnlyDictionary<object, TypeParameterType> finalized)
    {
        var path = new HashSet<object>(ReferenceEqualityComparer.Instance);
        return Visit(constraint);

        bool Visit(TsType rawType)
        {
            var type = TypeRelations.Materialize(rawType);
            switch (type)
            {
                case TypeParameterType typeParameter:
                    if (ReferenceEquals(typeParameter.Identity, start))
                    {
                        return true;
                    }

                    if (!path.Add(typeParameter.Identity))
                    {
                        return false;
                    }

                    try
                    {
                        if (typeParameter.Constraint is not null && Visit(typeParameter.Constraint))
                        {
                            return true;
                        }

                        return finalized.TryGetValue(typeParameter.Identity, out var finalizedParameter) &&
                               !ReferenceEquals(finalizedParameter, typeParameter) &&
                               finalizedParameter.Constraint is not null &&
                               Visit(finalizedParameter.Constraint);
                    }
                    finally
                    {
                        path.Remove(typeParameter.Identity);
                    }

                case UnionType union:
                    foreach (var member in union.Types)
                    {
                        if (Visit(member))
                        {
                            return true;
                        }
                    }

                    return false;
                case IntersectionType intersection:
                    foreach (var member in intersection.Types)
                    {
                        if (Visit(member))
                        {
                            return true;
                        }
                    }

                    return false;
                default:
                    return false;
            }
        }
    }

    private void ReportCircularTypeParameterConstraint(TypeParameterSyntax parameter)
    {
        if (_diagnosticSuppressionDepth > 0 ||
            !_reportedCircularConstraints.Add(parameter) ||
            parameter.Constraint is null)
        {
            return;
        }

        // checkTypeParameter resolves the base constraint to reveal circularity, and
        // getResolvedBaseConstraint reports TS2313 on the constraint declaration node.
        _diagnostics.ReportError(
            _source,
            parameter.Constraint.Span,
            2313,
            DiagnosticMessages.Format(2313, parameter.Name.Value));
    }

    private static List<string> GetQualifiedNameSegments(QualifiedNameSyntax qualifiedName)
    {
        var segments = new List<string>();
        Collect(qualifiedName);
        return segments;

        void Collect(NameSyntax name)
        {
            if (name is QualifiedNameSyntax nested)
            {
                Collect(nested.Left);
                segments.Add(nested.Right.Value);
            }
            else
            {
                segments.Add(name.Value);
            }
        }
    }

    private static List<TextSpan> GetQualifiedNameSegmentSpans(QualifiedNameSyntax qualifiedName)
    {
        var spans = new List<TextSpan>();
        Collect(qualifiedName);
        return spans;

        void Collect(NameSyntax name)
        {
            if (name is QualifiedNameSyntax nested)
            {
                Collect(nested.Left);
                spans.Add(nested.Right.Span);
            }
            else
            {
                spans.Add(name.Span);
            }
        }
    }

    private bool TryGetTypeNamespaceRoot(
        string name,
        IReadOnlyDictionary<string, TsType> environment,
        out TsType type,
        out string displayName)
    {
        if (environment.TryGetValue(name, out type!))
        {
            displayName = name;
            return true;
        }

        foreach (var declarationScope in _namespaceScopes)
        {
            for (var candidate = declarationScope; candidate is not null; candidate = candidate.Parent)
            {
                if (candidate.Types.TryGetValue(name, out var localType))
                {
                    type = localType.Type;
                    displayName = localType.Name;
                    return true;
                }
            }
        }

        if (_types.TryGetValue(name, out var typeSymbol))
        {
            type = typeSymbol.Type;
            displayName = typeSymbol.Name;
            return true;
        }

        if (_libraries is not null && _libraries.TryGetType(name, out var libraryType))
        {
            type = libraryType.Type;
            displayName = libraryType.Name;
            return true;
        }

        type = null!;
        displayName = name;
        return false;
    }

    private static bool TypeHasProperty(TsType rawType, string propertyName)
    {
        return TypeHasProperty(rawType, propertyName, new HashSet<TsType>(ReferenceEqualityComparer.Instance), 0);
    }

    private static bool TypeHasProperty(TsType rawType, string propertyName, HashSet<TsType> active, int depth)
    {
        if (depth > 24)
        {
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        if (!active.Add(type))
        {
            return false;
        }

        try
        {
            return type switch
            {
                TypeParameterType { Constraint: not null } parameter =>
                    TypeHasProperty(parameter.Constraint, propertyName, active, depth + 1),
                ObjectType objectType => objectType.Properties.Any(property => property.Name == propertyName),
                IntersectionType intersection => intersection.Types.Any(member =>
                    TypeHasProperty(member, propertyName, active, depth + 1)),
                UnionType union => union.Types.Count > 0 && union.Types.All(member =>
                    TypeHasProperty(member, propertyName, active, depth + 1)),
                ArrayType or TupleType => propertyName == "length",
                PrimitiveType { DisplayName: "string" } => propertyName == "length",
                _ => false,
            };
        }
        finally
        {
            active.Remove(type);
        }
    }

    private enum EnumMemberConstantKind
    {
        Unknown,
        Number,
        String,
    }

    private readonly record struct EnumMemberConstant(
        EnumMemberConstantKind Kind,
        double Number,
        bool? Truthiness = null,
        string? StringValue = null)
    {
        public static EnumMemberConstant Unknown => new(EnumMemberConstantKind.Unknown, 0);

        public static EnumMemberConstant FromNumber(double value) =>
            new(EnumMemberConstantKind.Number, value, value != 0 && !double.IsNaN(value));

        public static EnumMemberConstant FromString(string? value = null) =>
            new(EnumMemberConstantKind.String, 0, value is null ? null : value.Length != 0, value);
    }

    private sealed record EnumMemberInfo(string Name, EnumMemberConstant Constant);

    internal TsType GetEnumMemberType(EnumSymbol symbol, string memberName) =>
        TryGetEnumMemberType(symbol, memberName, out var memberType)
            ? memberType
            : GetEnumType(symbol);

    internal TsType GetEnumValueMemberType(EnumSymbol symbol, string memberName)
    {
        var member = GetEnumMembers(symbol).FirstOrDefault(candidate => candidate.Name == memberName);
        if (member is null)
        {
            return GetEnumType(symbol);
        }

        var memberType = BuildEnumMemberType((EnumType)symbol.Type, symbol.Name, member);
        if (memberType is LiteralType literal)
        {
            // Value-position enum members are fresh-like literals: a mutable binding, parameter,
            // field or inferred return initialized from them widens to the enum's declared type
            // (getWidenedLiteralType / getBaseTypeOfEnumLikeType in the pinned checker).
            EnumLiteralWidening.Register(literal, GetEnumType(symbol));
        }

        return memberType;
    }

    internal bool TryGetEnumMemberTruthiness(EnumSymbol symbol, string memberName, out bool isTruthy)
    {
        foreach (var declaration in symbol.AllDeclarations)
        {
            if ((declaration.Modifiers & SyntaxModifiers.Declare) != 0 &&
                declaration.Members.Any(member =>
                    UnquotePropertyName(member.Name.Value) == memberName && member.Initializer is null))
            {
                isTruthy = false;
                return false;
            }
        }

        var member = GetEnumMembers(symbol).FirstOrDefault(candidate => candidate.Name == memberName);
        if (member?.Constant.Truthiness is { } truthiness)
        {
            isTruthy = truthiness;
            return true;
        }

        isTruthy = false;
        return false;
    }

    private TsType GetEnumType(EnumSymbol symbol)
    {
        var enumType = (EnumType)symbol.Type;
        var members = GetEnumMembers(symbol);
        if (members.Count == 0)
        {
            return enumType;
        }

        if (enumType.IsNumeric &&
            members.All(static member => member.Constant.Kind == EnumMemberConstantKind.Number))
        {
            // Provenance: pinned typescript-go internal/checker/checker.go
            // getDeclaredTypeOfEnum / computeEnumMemberValues. The symbol's syntax-scan
            // EnumType is only a fallback; when the checker evaluator resolves every member
            // (including E.A references and constant variables), its values must become the
            // canonical numeric enum metadata used by mapped key expansion and relations.
            var resolvedEnumType = ResolveNumericEnumType(enumType, members);
            if (!ReferenceEquals(resolvedEnumType, enumType))
            {
                symbol.ReplaceDeclaredType(resolvedEnumType);
            }

            return resolvedEnumType;
        }

        // String and mixed enums are unions of their nominal member types. Numeric enums retain
        // EnumType for their established numeric relation and narrowing behavior, while each
        // qualified numeric member is still exposed as a literal member type below.
        if (symbol.ExpandedMemberType is { } cachedExpanded)
        {
            return cachedExpanded;
        }

        var union = new UnionType(members.Select(member => BuildNominalEnumMemberType(enumType, symbol.Name, member)));
        union.AliasDisplayName = symbol.Name;
        symbol.ExpandedMemberType = union;
        return union;
    }

    private static EnumType ResolveNumericEnumType(
        EnumType declared,
        IReadOnlyList<EnumMemberInfo> members)
    {
        var knownValues = new List<double>();
        var numericMemberNames = new Dictionary<double, string>();
        var numericMembers = new List<EnumNumericMember>(members.Count);
        foreach (var member in members)
        {
            if (member.Constant.Kind != EnumMemberConstantKind.Number)
            {
                continue;
            }

            var value = member.Constant.Number;
            numericMembers.Add(new EnumNumericMember(member.Name, value));
            var alreadyKnown = false;
            for (var i = 0; i < knownValues.Count; i++)
            {
                if (Math.Abs(knownValues[i] - value) < double.Epsilon)
                {
                    alreadyKnown = true;
                    break;
                }
            }

            if (!alreadyKnown)
            {
                knownValues.Add(value);
            }

            numericMemberNames.TryAdd(value, member.Name);
        }

        if (!declared.HasUnknownValues &&
            declared.KnownNumericValues.Count == knownValues.Count &&
            NumericEnumMetadataMatches(declared, knownValues, numericMemberNames, numericMembers))
        {
            return declared;
        }

        return new EnumType(
            declared.Name,
            knownValues,
            hasUnknownValues: false,
            isNumeric: true,
            numericMemberNames: numericMemberNames.Count > 0 ? numericMemberNames : null,
            numericMembers: numericMembers.Count > 0 ? numericMembers : null,
            namespacePath: declared.NamespacePath,
            externalModuleSpecifier: declared.ExternalModuleSpecifier);
    }

    private static bool NumericEnumMetadataMatches(
        EnumType declared,
        IReadOnlyList<double> knownValues,
        IReadOnlyDictionary<double, string> numericMemberNames,
        IReadOnlyList<EnumNumericMember> numericMembers)
    {
        for (var i = 0; i < knownValues.Count; i++)
        {
            if (Math.Abs(declared.KnownNumericValues[i] - knownValues[i]) >= double.Epsilon)
            {
                return false;
            }
        }

        if (declared.NumericMembers is null || declared.NumericMembers.Count != numericMembers.Count)
        {
            return false;
        }

        for (var i = 0; i < numericMembers.Count; i++)
        {
            var existing = declared.NumericMembers[i];
            var current = numericMembers[i];
            if (!string.Equals(existing.Name, current.Name, StringComparison.Ordinal) ||
                Math.Abs(existing.Value - current.Value) >= double.Epsilon)
            {
                return false;
            }
        }

        if (declared.NumericMemberNames is null ||
            declared.NumericMemberNames.Count != numericMemberNames.Count)
        {
            return false;
        }

        foreach (var pair in numericMemberNames)
        {
            if (!declared.NumericMemberNames.TryGetValue(pair.Key, out var existingName) ||
                !string.Equals(existingName, pair.Value, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private bool TryGetEnumMemberType(EnumSymbol symbol, string memberName, out TsType memberType)
    {
        var member = GetEnumMembers(symbol).FirstOrDefault(candidate => candidate.Name == memberName);
        if (member is null)
        {
            memberType = null!;
            return false;
        }

        memberType = BuildEnumMemberType((EnumType)symbol.Type, symbol.Name, member);
        return true;
    }

    private static TsType BuildEnumMemberType(EnumType enumType, string enumName, EnumMemberInfo member)
    {
        var displayName = $"{enumName}.{member.Name}";
        switch (member.Constant.Kind)
        {
            case EnumMemberConstantKind.Number:
                return new LiteralType(
                    new ExpressionSyntaxValue(displayName),
                    PrimitiveType.Number,
                    underlyingValue: FormatEnumMemberNumber(member.Constant.Number))
                {
                    EnumNamespacePath = enumType.NamespacePath,
                    EnumExternalModuleSpecifier = enumType.ExternalModuleSpecifier,
                };
            case EnumMemberConstantKind.String:
                return member.Constant.StringValue is { } stringValue
                    ? new LiteralType(
                        new ExpressionSyntaxValue(displayName),
                        PrimitiveType.String,
                        underlyingValue: JsStringCodec.Quote(stringValue))
                    {
                        EnumNamespacePath = enumType.NamespacePath,
                        EnumExternalModuleSpecifier = enumType.ExternalModuleSpecifier,
                    }
                    : BuildNominalEnumMemberType(enumType, enumName, member);
            default:
                // Provenance: pinned typescript-go internal/checker/checker.go
                // createComputedEnumType/getDeclaredTypeOfEnum. A member without an evaluated
                // constant keeps its own computed enum identity rather than collapsing to the
                // parent enum (or an un-narrowable wrapper around it).
                return CreateComputedEnumMemberType(enumType, member.Name);
        }
    }

    private static TsType BuildNominalEnumMemberType(
        EnumType enumType,
        string enumName,
        EnumMemberInfo member)
    {
        var displayName = $"{enumName}.{member.Name}";
        return member.Constant.Kind switch
        {
            EnumMemberConstantKind.Number => new LiteralType(
                new ExpressionSyntaxValue(displayName),
                PrimitiveType.Number,
                underlyingValue: FormatEnumMemberNumber(member.Constant.Number))
            {
                EnumNamespacePath = enumType.NamespacePath,
                EnumExternalModuleSpecifier = enumType.ExternalModuleSpecifier,
            },
            EnumMemberConstantKind.String => member.Constant.StringValue is { } stringValue
                ? new LiteralType(
                    new ExpressionSyntaxValue(displayName),
                    PrimitiveType.String,
                    underlyingValue: JsStringCodec.Quote(stringValue))
                {
                    EnumNamespacePath = enumType.NamespacePath,
                    EnumExternalModuleSpecifier = enumType.ExternalModuleSpecifier,
                }
                : new LiteralType(new ExpressionSyntaxValue(displayName), PrimitiveType.String)
                {
                    EnumNamespacePath = enumType.NamespacePath,
                    EnumExternalModuleSpecifier = enumType.ExternalModuleSpecifier,
                },
            _ => CreateComputedEnumMemberType(enumType, member.Name),
        };
    }

    private static EnumType CreateComputedEnumMemberType(EnumType enumType, string memberName) =>
        new(
            enumType.Name,
            [],
            hasUnknownValues: true,
            isNumeric: true,
            memberName: memberName,
            namespacePath: enumType.NamespacePath,
            externalModuleSpecifier: enumType.ExternalModuleSpecifier);

    private readonly HashSet<ValueSymbol> _evaluatingEnumConstantVariables =
        new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<(EnumSymbol Symbol, string MemberName)> _evaluatingEnumMemberReferences = [];

    private IReadOnlyList<EnumMemberInfo> GetEnumMembers(EnumSymbol symbol)
    {
        var result = new List<EnumMemberInfo>();
        var known = new Dictionary<string, EnumMemberConstant>(StringComparer.Ordinal);
        foreach (var declaration in symbol.AllDeclarations)
        {
            var isConst = (declaration.Modifiers & SyntaxModifiers.Const) != 0;
            var isAmbient = (declaration.Modifiers & SyntaxModifiers.Declare) != 0;
            double? nextValue = 0;
            foreach (var member in declaration.Members)
            {
                var name = UnquotePropertyName(member.Name.Value);
                var constant = member.Initializer is { } initializer
                    ? EvaluateEnumMemberConstant(initializer, known, symbol.Name)
                    : isAmbient && !isConst
                        ? EnumMemberConstant.Unknown
                        : nextValue is { } next
                            ? EnumMemberConstant.FromNumber(next)
                            : EnumMemberConstant.Unknown;
                known[name] = constant;
                nextValue = constant.Kind == EnumMemberConstantKind.Number ? constant.Number + 1 : null;
                result.Add(new EnumMemberInfo(name, constant));
            }
        }

        return result;
    }

    internal bool TryGetEnumNumericMemberType(EnumSymbol symbol, double value, out TsType memberType)
    {
        foreach (var member in GetEnumMembers(symbol))
        {
            if (member.Constant.Kind == EnumMemberConstantKind.Number &&
                Math.Abs(member.Constant.Number - value) < double.Epsilon)
            {
                memberType = BuildEnumMemberType((EnumType)symbol.Type, symbol.Name, member);
                return true;
            }
        }

        memberType = null!;
        return false;
    }

    private EnumMemberConstant EvaluateEnumMemberConstant(
        ExpressionSyntax expression,
        IReadOnlyDictionary<string, EnumMemberConstant> known,
        string? enumName = null)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return EvaluateEnumMemberConstant(parenthesized.Expression, known, enumName);
            case LiteralExpressionSyntax { Kind: SyntaxKind.NumericLiteralExpression } literal
                when TryParseEnumMemberNumber(literal.Text, out var numericValue):
                return EnumMemberConstant.FromNumber(numericValue);
            case LiteralExpressionSyntax literal when literal.Kind is SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral:
                return EnumMemberConstant.FromString(literal.CookedValue);
            case TemplateExpressionSyntax template:
                var builder = new StringBuilder();
                builder.Append(TemplateLiteralFormatting.DecodeTemplateText(template.Head.RawText));
                foreach (var span in template.Spans)
                {
                    var substitution = EvaluateEnumMemberConstant(span.Expression, known, enumName);
                    if (substitution.Kind == EnumMemberConstantKind.Unknown)
                    {
                        return EnumMemberConstant.Unknown;
                    }

                    builder.Append(
                        substitution.Kind == EnumMemberConstantKind.String
                            ? substitution.StringValue ?? string.Empty
                            : FormatEnumMemberNumber(substitution.Number));
                    builder.Append(TemplateLiteralFormatting.DecodeTemplateText(span.Literal.RawText));
                }

                return EnumMemberConstant.FromString(builder.ToString());
            case IdentifierExpressionSyntax identifier:
                if (known.TryGetValue(identifier.Value, out var referenced))
                {
                    return referenced;
                }

                if (_values.TryGetValue(identifier.Value, out var constantVariable))
                {
                    var evaluatedConstant = EvaluateEnumConstantVariable(
                        constantVariable,
                        identifier,
                        known,
                        enumName);
                    if (evaluatedConstant.Kind != EnumMemberConstantKind.Unknown)
                    {
                        return evaluatedConstant;
                    }
                }

                return identifier.Value is "Infinity" or "NaN"
                    ? EnumMemberConstant.FromNumber(identifier.Value == "NaN" ? double.NaN : double.PositiveInfinity)
                    : EnumMemberConstant.Unknown;
            case PropertyAccessExpressionSyntax
            {
                Expression: IdentifierExpressionSyntax root,
                Name: IdentifierNameSyntax member,
            } propertyAccess:
                if ((enumName is null || string.Equals(root.Value, enumName, StringComparison.Ordinal)) &&
                    known.TryGetValue(member.Value, out var localConstant))
                {
                    return localConstant;
                }

                if ((enumName is null || !string.Equals(root.Value, enumName, StringComparison.Ordinal)) &&
                    _types.TryGetValue(root.Value, out var referencedType) &&
                    referencedType is EnumSymbol referencedEnum)
                {
                    var referencedEnumConstant = EvaluateReferencedEnumMember(referencedEnum, member.Value);
                    if (referencedEnumConstant.Kind != EnumMemberConstantKind.Unknown)
                    {
                        return referencedEnumConstant;
                    }
                }

                if (_namespaces.TryGetValue(root.Value, out var namespaceScope) &&
                    namespaceScope.ExportedValues.TryGetValue(member.Value, out var namespaceValue))
                {
                    return EvaluateEnumConstantVariable(namespaceValue, propertyAccess, known, enumName);
                }

                return EnumMemberConstant.Unknown;
            case ElementAccessExpressionSyntax
            {
                Expression: IdentifierExpressionSyntax root,
                ArgumentExpression: LiteralExpressionSyntax
                {
                    Kind: SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral,
                } member,
            } propertyElementAccess:
                if ((enumName is null || string.Equals(root.Value, enumName, StringComparison.Ordinal)) &&
                    known.TryGetValue(member.CookedValue, out var localElementConstant))
                {
                    return localElementConstant;
                }

                if ((enumName is null || !string.Equals(root.Value, enumName, StringComparison.Ordinal)) &&
                    _types.TryGetValue(root.Value, out var referencedElementType) &&
                    referencedElementType is EnumSymbol referencedElementEnum)
                {
                    var referencedElementConstant = EvaluateReferencedEnumMember(
                        referencedElementEnum,
                        member.CookedValue);
                    if (referencedElementConstant.Kind != EnumMemberConstantKind.Unknown)
                    {
                        return referencedElementConstant;
                    }
                }

                if (_namespaces.TryGetValue(root.Value, out var elementNamespaceScope) &&
                    elementNamespaceScope.ExportedValues.TryGetValue(member.CookedValue, out var namespaceElementValue))
                {
                    return EvaluateEnumConstantVariable(namespaceElementValue, propertyElementAccess, known, enumName);
                }

                return EnumMemberConstant.Unknown;
            case PrefixUnaryExpressionSyntax prefix:
                var operand = EvaluateEnumMemberConstant(prefix.Operand, known, enumName);
                if (operand.Kind != EnumMemberConstantKind.Number)
                {
                    return EnumMemberConstant.Unknown;
                }

                return prefix.OperatorToken switch
                {
                    SyntaxKind.PlusToken => operand,
                    SyntaxKind.MinusToken => EnumMemberConstant.FromNumber(-operand.Number),
                    SyntaxKind.TildeToken => EnumMemberConstant.FromNumber(~(int)operand.Number),
                    _ => EnumMemberConstant.Unknown,
                };
            case BinaryExpressionSyntax binary:
                var left = EvaluateEnumMemberConstant(binary.Left, known, enumName);
                var right = EvaluateEnumMemberConstant(binary.Right, known, enumName);
                if (left.Kind == EnumMemberConstantKind.Unknown || right.Kind == EnumMemberConstantKind.Unknown)
                {
                    return EnumMemberConstant.Unknown;
                }

                if (binary.OperatorToken == SyntaxKind.PlusToken &&
                    (left.Kind == EnumMemberConstantKind.String || right.Kind == EnumMemberConstantKind.String))
                {
                    var leftString = left.Kind == EnumMemberConstantKind.String ? left.Truthiness : null;
                    var rightString = right.Kind == EnumMemberConstantKind.String ? right.Truthiness : null;
                    var leftText = left.Kind == EnumMemberConstantKind.String
                        ? left.StringValue
                        : FormatEnumMemberNumber(left.Number);
                    var rightText = right.Kind == EnumMemberConstantKind.String
                        ? right.StringValue
                        : FormatEnumMemberNumber(right.Number);
                    var concatenated = leftText is not null && rightText is not null
                        ? leftText + rightText
                        : null;
                    return new EnumMemberConstant(
                        EnumMemberConstantKind.String,
                        0,
                        leftString == true || rightString == true ? true : null,
                        concatenated);
                }

                if (left.Kind != EnumMemberConstantKind.Number || right.Kind != EnumMemberConstantKind.Number)
                {
                    return EnumMemberConstant.Unknown;
                }

                var l = left.Number;
                var r = right.Number;
                return binary.OperatorToken switch
                {
                    SyntaxKind.PlusToken => EnumMemberConstant.FromNumber(l + r),
                    SyntaxKind.MinusToken => EnumMemberConstant.FromNumber(l - r),
                    SyntaxKind.AsteriskToken => EnumMemberConstant.FromNumber(l * r),
                    SyntaxKind.SlashToken => EnumMemberConstant.FromNumber(l / r),
                    SyntaxKind.PercentToken => EnumMemberConstant.FromNumber(l % r),
                    SyntaxKind.AsteriskAsteriskToken => EnumMemberConstant.FromNumber(
                        TemplateLiteralFormatting.Exponentiate(l, r)),
                    SyntaxKind.LessThanLessThanToken => EnumMemberConstant.FromNumber((int)l << (int)r),
                    SyntaxKind.GreaterThanGreaterThanToken => EnumMemberConstant.FromNumber((int)l >> (int)r),
                    SyntaxKind.GreaterThanGreaterThanGreaterThanToken => EnumMemberConstant.FromNumber((uint)(int)l >> (int)r),
                    SyntaxKind.AmpersandToken => EnumMemberConstant.FromNumber((int)l & (int)r),
                    SyntaxKind.BarToken => EnumMemberConstant.FromNumber((int)l | (int)r),
                    SyntaxKind.CaretToken => EnumMemberConstant.FromNumber((int)l ^ (int)r),
                    _ => EnumMemberConstant.Unknown,
                };
            default:
                return EnumMemberConstant.Unknown;
        }
    }

    private EnumMemberConstant EvaluateEnumConstantVariable(
        ValueSymbol constantVariable,
        ExpressionSyntax reference,
        IReadOnlyDictionary<string, EnumMemberConstant> known,
        string? enumName)
    {
        if (!constantVariable.IsConst ||
            constantVariable.VariableDeclaration is not
            {
                Type: null,
                Initializer: { } constantInitializer,
            } constantDeclaration ||
            ReferenceEquals(constantDeclaration.Source, reference.Source) &&
            constantDeclaration.Span.Start >= reference.Span.Start ||
            !_evaluatingEnumConstantVariables.Add(constantVariable))
        {
            return EnumMemberConstant.Unknown;
        }

        try
        {
            return EvaluateEnumMemberConstant(constantInitializer, known, enumName);
        }
        finally
        {
            _evaluatingEnumConstantVariables.Remove(constantVariable);
        }
    }

    private EnumMemberConstant EvaluateReferencedEnumMember(EnumSymbol symbol, string memberName)
    {
        var key = (symbol, memberName);
        if (!_evaluatingEnumMemberReferences.Add(key))
        {
            return EnumMemberConstant.Unknown;
        }

        try
        {
            return GetEnumMembers(symbol)
                .FirstOrDefault(member => string.Equals(member.Name, memberName, StringComparison.Ordinal))?
                .Constant ?? EnumMemberConstant.Unknown;
        }
        finally
        {
            _evaluatingEnumMemberReferences.Remove(key);
        }
    }

    private static bool TryParseEnumMemberNumber(string? raw, out double value)
    {
        if (string.IsNullOrEmpty(raw))
        {
            value = 0;
            return false;
        }

        return TemplateLiteralFormatting.TryParseNumberLiteral(raw, out value);
    }

    private static string FormatEnumMemberNumber(double value) =>
        TemplateLiteralFormatting.FormatJsNumber(value);

    private TypeSymbol? UnwrapImportedType(TypeSymbol symbol, TextSpan referenceSpan)
    {
        HashSet<ImportedTypeSymbol>? visited = null;
        while (symbol is ImportedTypeSymbol imported)
        {
            visited ??= new HashSet<ImportedTypeSymbol>(ReferenceEqualityComparer.Instance);
            if (!visited.Add(imported))
            {
                return null;
            }

            var result = imported.LookupTarget();
            if (result.Status != ExportLookupStatus.Found || result.Binding is not { } binding)
            {
                return null;
            }

            if (binding.TypeSymbol is { } targetType)
            {
                symbol = targetType;
                continue;
            }

            if (binding.ValueSymbol is not null)
            {
                // A value-only import does not occupy the type namespace. If a global
                // type with the same name exists (for example the DOM `Text` interface
                // shadowed by a local `const Text` import), type lookup falls through to
                // that global instead of diagnosing the import as a value used as a type.
                if (_libraries is not null && _libraries.TryGetType(imported.Name, out var globalType))
                {
                    return globalType;
                }

                _diagnostics.ReportError(_source, referenceSpan, 2749, DiagnosticMessages.Format(2749, imported.Name));
            }

            return null;
        }

        return symbol;
    }

    private void ValidateIndexSignature(
        SyntaxNode syntax,
        IdentifierNameSyntax parameterName,
        TypeSyntax valueTypeSyntax,
        TsType keyType)
    {
        if (!_validatedIndexSignatures.Add(syntax))
        {
            return;
        }

        var active = new HashSet<TsType>(ReferenceEqualityComparer.Instance);
        if (ContainsIndexLiteralKeyType(keyType, active, 0))
        {
            _diagnostics.ReportError(_source, parameterName.Span, 1337, DiagnosticMessages.Format(1337));
            return;
        }

        if (!IsValidIndexKeyType(keyType, active, 0))
        {
            _diagnostics.ReportError(_source, parameterName.Span, 1268, DiagnosticMessages.Format(1268));
            return;
        }

        if (valueTypeSyntax is KeywordTypeSyntax { Span.Length: 0 })
        {
            var bracket = FindIndexSignatureBracketStart(syntax.Span.Start, parameterName.Span.Start);
            _diagnostics.ReportError(_source, new TextSpan(bracket, bracket < parameterName.Span.Start ? 1 : 0), 1021, DiagnosticMessages.Format(1021));
        }
    }

    private void CheckDuplicateObjectTypeMembers(ObjectTypeSyntax type)
    {
        if (type.Members.Count < 2)
        {
            return;
        }

        if (!_checkedDuplicateMemberContainers.Add(type))
        {
            return;
        }

        var members = new List<Checker.DuplicateMemberDeclaration>(type.Members.Count);
        for (var memberIndex = 0; memberIndex < type.Members.Count; memberIndex++)
        {
            var member = type.Members[memberIndex];
            switch (member)
            {
                case PropertySignatureSyntax property when TryGetDuplicateMemberName(property.Name, out var propertyName):
                    members.Add(new Checker.DuplicateMemberDeclaration(
                        propertyName,
                        property.Name.Span,
                        Checker.DuplicateMemberKind.Property,
                        IsStatic: false));
                    break;
                case MethodSignatureSyntax method when TryGetDuplicateMemberName(method.Name, out var methodName):
                    var kind = method.AccessorKind is AccessorKind.Get or AccessorKind.Set
                        ? Checker.DuplicateMemberKind.Accessor
                        : Checker.DuplicateMemberKind.Method;
                    members.Add(new Checker.DuplicateMemberDeclaration(
                        methodName,
                        method.Name.Span,
                        kind,
                        IsStatic: false,
                        method.AccessorKind));
                    break;
            }
        }

        Checker.ReportDuplicateMembers(_source, _diagnostics, members);
    }

    // Provenance: pinned typescript-go internal/checker/checker.go checkTypeLiteral,
    // checkIndexConstraints, and checkIndexConstraintForProperty. A property declared in
    // an object type literal is checked against every applicable index signature on the
    // same literal and reports TS2411 at the property name.
    private void CheckObjectTypeIndexConstraints(
        ObjectTypeSyntax type,
        IReadOnlyList<TsProperty> properties,
        IReadOnlyList<IndexSignatureType> indexSignatures)
    {
        if (properties.Count == 0 || indexSignatures.Count == 0 ||
            !_checkedObjectTypeIndexConstraints.Add(type))
        {
            return;
        }

        for (var propertyIndex = 0; propertyIndex < properties.Count; propertyIndex++)
        {
            var property = properties[propertyIndex];
            var propertyKeyType = TypeOperations.GetPropertyKeyType(property);
            for (var signatureIndex = 0; signatureIndex < indexSignatures.Count; signatureIndex++)
            {
                var signature = indexSignatures[signatureIndex];
                if (!TypeRelations.IsApplicableIndexType(propertyKeyType, signature.KeyType) ||
                    TypeRelations.IsAssignableTo(property.Type, signature.ValueType))
                {
                    continue;
                }

                var nameSpan = property.NameSpan ?? property.Declaration switch
                {
                    PropertySignatureSyntax propertySignature => propertySignature.Name.Span,
                    MethodSignatureSyntax methodSignature => methodSignature.Name.Span,
                    _ => null,
                };
                if (nameSpan is null)
                {
                    continue;
                }

                var message = DiagnosticMessages.Format(
                    2411,
                    TypeRelations.FormatPropertyDisplayName(property),
                    TypeRelations.FormatTypeForDiagnostic(property.Type),
                    TypeRelations.FormatTypeForDiagnostic(signature.KeyType),
                    TypeRelations.FormatTypeForDiagnostic(signature.ValueType));
                _diagnostics.ReportError(_source, nameSpan.Value, 2411, message);
            }
        }
    }

    private bool TryGetDuplicateMemberName(NameSyntax name, out string propertyName)
    {
        if (name is ComputedPropertyNameSyntax computed)
        {
            if (computed.Expression is LiteralExpressionSyntax)
            {
                propertyName = ResolvePropertyName(name);
                return true;
            }

            if (computed.Expression is IdentifierExpressionSyntax identifier &&
                (_values.TryGetValue(identifier.Value, out var value) ||
                 _libraries is not null && _libraries.TryGetValue(identifier.Value, out value)))
            {
                if (value.VariableDeclaration?.Initializer is LiteralExpressionSyntax)
                {
                    propertyName = ResolvePropertyName(name);
                    return true;
                }

                if (value.IsConst &&
                    value.VariableDeclaration is { } declaration &&
                    IsUniqueSymbolDeclaration(declaration) &&
                    (UniqueSymbolIdentity.HasUniqueSymbolAnnotation(declaration) ||
                     IsGlobalSymbolConstructorAvailable()))
                {
                    propertyName = "\0unique_symbol:" +
                        UniqueSymbolIdentity.FromDeclaration(declaration).Identity;
                    return true;
                }
            }

            if (computed.Expression is PropertyAccessExpressionSyntax
                {
                    Expression: IdentifierExpressionSyntax enumIdentifier,
                    Name: IdentifierNameSyntax enumMemberName,
                } &&
                TryGetRootEnumSymbol(enumIdentifier.Value, computed.Expression.Span, out var enumSymbol))
            {
                var member = GetEnumMembers(enumSymbol).FirstOrDefault(
                    candidate => candidate.Name == enumMemberName.Value);
                if (member is not null &&
                    member.Constant.Kind is EnumMemberConstantKind.String or EnumMemberConstantKind.Number)
                {
                    propertyName = ResolvePropertyName(name);
                    return true;
                }
            }

            propertyName = string.Empty;
            return false;
        }

        propertyName = ResolvePropertyName(name);
        return true;
    }

    private static bool IsUniqueSymbolDeclaration(VariableDeclarationSyntax declaration)
        => UniqueSymbolIdentity.IsUniqueSymbolDeclaration(declaration);

    private bool IsGlobalSymbolConstructorAvailable()
    {
        if (_libraries is null || !_libraries.TryGetValue("Symbol", out var librarySymbol))
        {
            return false;
        }

        var value = LookupLocalValue("Symbol");
        if (value is null && !_values.TryGetValue("Symbol", out value))
        {
            _libraries.TryGetValue("Symbol", out value);
        }

        return ReferenceEquals(value, librarySymbol) ||
               value?.FunctionDeclaration is { Source.FilePath: var functionPath } &&
               functionPath.StartsWith("<bundled>/", StringComparison.Ordinal) ||
               value?.VariableDeclaration is { Source.FilePath: var variablePath } &&
               variablePath.StartsWith("<bundled>/", StringComparison.Ordinal);
    }

    private static bool ContainsIndexLiteralKeyType(TsType rawType, HashSet<TsType> active, int depth)
    {
        if (depth > 16)
        {
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        if (!active.Add(type))
        {
            return false;
        }

        try
        {
            return type switch
            {
                LiteralType => true,
                UnionType union => union.Types.Any(member => ContainsIndexLiteralKeyType(member, active, depth + 1)),
                TypeParameterType { Constraint: not null } parameter => ContainsIndexLiteralKeyType(parameter.Constraint, active, depth + 1),
                _ => false,
            };
        }
        finally
        {
            active.Remove(type);
        }
    }

    private static bool IsValidIndexKeyType(TsType rawType, HashSet<TsType> active, int depth)
    {
        if (depth > 16)
        {
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        if (!active.Add(type))
        {
            return false;
        }

        try
        {
            return type switch
            {
                PrimitiveType { DisplayName: "string" or "number" or "symbol" } => true,
                TemplateLiteralType => true,
                UnionType union => union.Types.Count > 0 && union.Types.All(member => IsValidIndexKeyType(member, active, depth + 1)),
                TypeParameterType { Constraint: not null } parameter => IsValidIndexKeyType(parameter.Constraint, active, depth + 1),
                _ => false,
            };
        }
        finally
        {
            active.Remove(type);
        }
    }

    private int FindIndexSignatureBracketStart(int start, int limit)
    {
        var bytes = _source.Bytes;
        var lower = Math.Clamp(start, 0, bytes.Length);
        var upper = Math.Clamp(limit, lower, bytes.Length);
        for (var position = lower; position < upper; position++)
        {
            if (bytes[position] == (byte)'[')
            {
                return position;
            }
        }

        return lower;
    }

    private IReadOnlyDictionary<string, TsType> CreateEnvironment(
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyDictionary<string, TsType>? suppliedArguments)
    {
        if (parameters.Count == 0)
        {
            return EmptyEnvironment;
        }

        if (suppliedArguments is TypeParameterEnvironment existing &&
            ReferenceEquals(existing.Owner, parameters))
        {
            return existing;
        }

        var declaredConstraints = new Dictionary<string, TsType>(StringComparer.Ordinal);
        var environment = new TypeParameterEnvironment(declaredConstraints, parameters, parameters.Count);
        var slotValues = new TsType[parameters.Count];
        Array.Fill(slotValues, ErrorType.Instance);
        var missingParameters = new List<(int Index, string Name, TypeParameterSyntax Syntax, TypeParameterType Placeholder)>();
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            if (suppliedArguments is not null && suppliedArguments.TryGetValue(parameter.Name.Value, out var supplied))
            {
                environment[parameter.Name.Value] = supplied;
                slotValues[i] = supplied;
            }
            else if (suppliedArguments is not null && i < suppliedArguments.Count)
            {
                var suppliedValue = suppliedArguments.ElementAt(i).Value;
                environment[parameter.Name.Value] = suppliedValue;
                slotValues[i] = suppliedValue;
            }
            else
            {
                var placeholder = new TypeParameterType(parameter.Name.Value, identity: parameter);
                environment[parameter.Name.Value] = placeholder;
                missingParameters.Add((i, parameter.Name.Value, parameter, placeholder));
            }
        }

        foreach (var (index, name, syntax, placeholder) in missingParameters)
        {
            if (syntax.Default is not null)
            {
                var defaultSource = GetTypeParameterDefaultSource(parameters, index);
                var entry = defaultSource.Resolver.GetResolvedTypeParameterDefault(
                    defaultSource.Parameter,
                    parameters);
                TsType resolvedDefault;
                if (entry.State == TypeParameterDefaultState.Circular || entry.DefaultType is null)
                {
                    defaultSource.Resolver.ReportCircularTypeParameterDefault(defaultSource.Parameter);
                    resolvedDefault = PrimitiveType.Unknown;
                }
                else
                {
                    resolvedDefault = defaultSource.Resolver.InstantiateCachedTypeParameterDefault(
                        defaultSource.Parameter,
                        entry,
                        parameters,
                        slotValues);
                }

                slotValues[index] = resolvedDefault;
                environment[name] = resolvedDefault;
            }
            else if (syntax.Constraint is not null)
            {
                var constraintSource = GetTypeParameterConstraintSource(parameters, index);
                environment[name] = ApplyResolvedConstraint(
                    placeholder,
                    ResolveTypeParameterConstraint(
                        constraintSource.Resolver,
                        syntax.Constraint,
                        environment),
                    defaultType: null);
            }
        }

        var circularConstraints = NormalizeCircularTypeParameterConstraints(parameters, environment);

        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            if (parameter.Constraint is not null && circularConstraints?.Contains(parameter) != true)
            {
                var constraintSource = GetTypeParameterConstraintSource(parameters, i);
                declaredConstraints[parameter.Name.Value] = ResolveTypeParameterConstraint(
                    constraintSource.Resolver,
                    parameter.Constraint,
                    environment);
            }
        }

        return environment;
    }

    internal IReadOnlyDictionary<string, TsType> CreateEnvironment(
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyList<TsType> suppliedArguments,
        Action<TypeParameterEnvironment>? onValuesInitialized = null,
        TypeSymbol? constraintOwner = null)
    {
        if (parameters.Count == 0)
        {
            return EmptyEnvironment;
        }

        var declaredConstraints = new Dictionary<string, TsType>(StringComparer.Ordinal);
        var environment = new TypeParameterEnvironment(declaredConstraints, parameters, parameters.Count);
        var slotValues = new TsType[parameters.Count];
        Array.Fill(slotValues, ErrorType.Instance);
        var missingParameters = new List<(int Index, string Name, TypeParameterSyntax Syntax, TypeParameterType Placeholder)>();
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            if (i < suppliedArguments.Count)
            {
                environment[parameter.Name.Value] = suppliedArguments[i];
                slotValues[i] = suppliedArguments[i];
            }
            else
            {
                var placeholder = new TypeParameterType(parameter.Name.Value, identity: parameter);
                environment[parameter.Name.Value] = placeholder;
                missingParameters.Add((i, parameter.Name.Value, parameter, placeholder));
            }
        }

        // Generic class and interface instantiations publish their object type before resolving
        // constraints so recursive constraint references observe the in-progress instantiation
        // instead of rebuilding the same environment forever. The environment and its
        // declared-constraint table are populated in place after the provisional object is cached.
        onValuesInitialized?.Invoke(environment);

        foreach (var (index, name, syntax, placeholder) in missingParameters)
        {
            if (syntax.Default is not null)
            {
                var defaultSource = GetTypeParameterDefaultSource(parameters, index);
                var entry = defaultSource.Resolver.GetResolvedTypeParameterDefault(
                    defaultSource.Parameter,
                    parameters);
                TsType resolvedDefault;
                if (entry.State == TypeParameterDefaultState.Circular || entry.DefaultType is null)
                {
                    defaultSource.Resolver.ReportCircularTypeParameterDefault(defaultSource.Parameter);
                    resolvedDefault = PrimitiveType.Unknown;
                }
                else
                {
                    resolvedDefault = defaultSource.Resolver.InstantiateCachedTypeParameterDefault(
                        defaultSource.Parameter,
                        entry,
                        parameters,
                        slotValues);
                }

                slotValues[index] = resolvedDefault;
                environment[name] = resolvedDefault;
            }
            else if (syntax.Constraint is not null &&
                     TryBeginConstraintResolution(constraintOwner, syntax))
            {
                try
                {
                    using (new DeferredTypeParameterConstraintBoundary(syntax))
                    {
                        var constraintSource = GetTypeParameterConstraintSource(parameters, index);
                        environment[name] = ApplyResolvedConstraint(
                            placeholder,
                            ResolveTypeParameterConstraint(
                                constraintSource.Resolver,
                                syntax.Constraint,
                                environment),
                            defaultType: null);
                    }
                }
                finally
                {
                    EndConstraintResolution(constraintOwner, syntax);
                }
            }
        }

        var circularConstraints = NormalizeCircularTypeParameterConstraints(parameters, environment);

        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            // Provenance: pinned typescript-go internal/checker/checker.go
            // getResolvedBaseConstraint. Re-entering the same declaration's constraint while
            // its provisional environment is active resolves no base constraint; the outer
            // resolution still records the real instantiated constraint.
            if (parameter.Constraint is not null &&
                circularConstraints?.Contains(parameter) != true &&
                TryBeginConstraintResolution(constraintOwner, parameter))
            {
                try
                {
                    using (new DeferredTypeParameterConstraintBoundary(parameter))
                    {
                        var constraintSource = GetTypeParameterConstraintSource(parameters, i);
                        declaredConstraints[parameter.Name.Value] = ResolveTypeParameterConstraint(
                            constraintSource.Resolver,
                            parameter.Constraint,
                            environment);
                    }
                }
                finally
                {
                    EndConstraintResolution(constraintOwner, parameter);
                }
            }
        }

        return environment;
    }

    private TsType? ResolveDeclarationTypeParameterDefault(
        TypeParameterSyntax parameter,
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyDictionary<string, TsType> evaluationEnvironment)
    {
        if (parameter.Default is null)
        {
            return null;
        }

        if (!_resolvedTypeParameterDefaults.ContainsKey(parameter))
        {
            // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
            // checkTypeParameter (2611-2630) checks the default type node before
            // getResolvedTypeParameterDefault. Resolving the node first lets
            // fillMissingTypeArguments seed the participating parameter caches in the
            // same resolvingDefaultType -> circularConstraintType order as the pinned checker.
            var defaultNodeType = ResolveType(parameter.Default, evaluationEnvironment);
            return GetResolvedCacheOutcome(parameter, parameters, evaluationEnvironment, defaultNodeType);
        }

        return GetResolvedCacheOutcome(parameter, parameters, evaluationEnvironment);
    }

    private TsType? GetResolvedCacheOutcome(
        TypeParameterSyntax parameter,
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyDictionary<string, TsType>? evaluationEnvironment,
        TsType? precomputedDefaultNodeType = null)
    {
        var entry = GetResolvedTypeParameterDefault(parameter, parameters, evaluationEnvironment, precomputedDefaultNodeType);
        return entry.State == TypeParameterDefaultState.Circular ? ErrorType.Instance : entry.DefaultType;
    }

    private TsType? ResolveLocalTypeParameterDefault(
        TypeParameterSyntax parameter,
        IReadOnlyDictionary<string, TsType> environment,
        Dictionary<TypeParameterSyntax, TypeParameterDefaultEntry> localEntries)
    {
        if (parameter.Default is null)
        {
            return null;
        }

        if (localEntries.TryGetValue(parameter, out var existing))
        {
            if (existing.State == TypeParameterDefaultState.Resolving)
            {
                existing.State = TypeParameterDefaultState.Circular;
                existing.DefaultType = null;
            }

            if (existing.State == TypeParameterDefaultState.Circular)
            {
                ReportCircularTypeParameterDefault(parameter);
                return ErrorType.Instance;
            }

            return existing.DefaultType;
        }

        var entry = new TypeParameterDefaultEntry { State = TypeParameterDefaultState.Resolving };
        localEntries[parameter] = entry;
        try
        {
            var defaultType = ResolveType(parameter.Default, environment);
            if (entry.State == TypeParameterDefaultState.Resolving)
            {
                entry.State = TypeParameterDefaultState.Resolved;
                entry.DefaultType = defaultType;
            }

            if (entry.State == TypeParameterDefaultState.Circular)
            {
                ReportCircularTypeParameterDefault(parameter);
                return ErrorType.Instance;
            }

            return entry.DefaultType;
        }
        catch
        {
            localEntries.Remove(parameter);
            throw;
        }
    }

    private TypeParameterDefaultEntry GetResolvedTypeParameterDefault(
        TypeParameterSyntax parameter,
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyDictionary<string, TsType>? evaluationEnvironment = null,
        TsType? precomputedDefaultNodeType = null)
    {
        if (parameter.Default is null)
        {
            return NoTypeParameterDefault;
        }

        CheckDeclarationTypeParameterDefaults();

        if (_diagnosticSuppressionDepth > 0)
        {
            if (_resolvedTypeParameterDefaults.TryGetValue(parameter, out var suppressedCached))
            {
                if (suppressedCached.State != TypeParameterDefaultState.Resolving)
                {
                    return suppressedCached;
                }

                return new TypeParameterDefaultEntry { State = TypeParameterDefaultState.Circular };
            }

            var suppressedStack = t_suppressedResolvingTypeParameterDefaults ??= [];
            for (var i = 0; i < suppressedStack.Count; i++)
            {
                if (ReferenceEquals(suppressedStack[i].Parameter, parameter))
                {
                    return new TypeParameterDefaultEntry { State = TypeParameterDefaultState.Circular };
                }
            }

            suppressedStack.Add((this, parameter));
            try
            {
                var suppressedEnvironment = evaluationEnvironment ?? CreateDeclarationTypeParameterEnvironment(parameters);
                var suppressedDefault = precomputedDefaultNodeType ?? ResolveType(parameter.Default, suppressedEnvironment);
                return new TypeParameterDefaultEntry
                {
                    State = TypeParameterDefaultState.Resolved,
                    DefaultType = suppressedDefault,
                    DependsOnTypeParameters = DefaultSyntaxMayReferenceParameters(parameter, parameters),
                };
            }
            finally
            {
                suppressedStack.RemoveAt(suppressedStack.Count - 1);
                if (suppressedStack.Count == 0)
                {
                    t_suppressedResolvingTypeParameterDefaults = null;
                }
            }
        }

        if (_resolvedTypeParameterDefaults.TryGetValue(parameter, out var existing))
        {
            if (existing.State == TypeParameterDefaultState.Resolving)
            {
                existing.State = TypeParameterDefaultState.Circular;
                existing.DefaultType = null;
            }

            if (existing.State == TypeParameterDefaultState.Circular)
            {
                ReportCircularTypeParameterDefault(parameter);
            }

            return existing;
        }

        // Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
        // getResolvedTypeParameterDefault (22121-22155). Each declared type parameter owns a
        // resolvedDefaultType slot; resolvingDefaultType blocks recursion and a recursive
        // observation settles the slot as circularConstraintType. The slot is per parameter,
        // not tied to the last pushed resolver frame.
        var entry = new TypeParameterDefaultEntry
        {
            State = TypeParameterDefaultState.Resolving,
            DependsOnTypeParameters = DefaultSyntaxMayReferenceParameters(parameter, parameters),
        };
        _resolvedTypeParameterDefaults[parameter] = entry;
        var pushedScopes = PushTypeParameterDeclarationScopes(parameters, parameter);
        try
        {
            var environment = evaluationEnvironment ?? CreateDeclarationTypeParameterEnvironment(parameters);
            var defaultType = precomputedDefaultNodeType ?? ResolveType(parameter.Default, environment);
            if (entry.State == TypeParameterDefaultState.Resolving)
            {
                entry.State = TypeParameterDefaultState.Resolved;
                entry.DefaultType = defaultType;
            }
            else if (entry.State == TypeParameterDefaultState.Circular)
            {
                ReportCircularTypeParameterDefault(parameter);
            }

            return entry;
        }
        catch
        {
            _resolvedTypeParameterDefaults.Remove(parameter);
            throw;
        }
        finally
        {
            PopNamespaceScopes(pushedScopes);
        }
    }

    private IReadOnlyList<TsType> CompleteMissingTypeArguments(
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyList<TsType> suppliedArguments)
    {
        if (suppliedArguments.Count >= parameters.Count)
        {
            return suppliedArguments;
        }

        for (var i = suppliedArguments.Count; i < parameters.Count; i++)
        {
            if (parameters[i].Default is null)
            {
                return suppliedArguments;
            }
        }

        // Provenance: pinned typescript-go internal/checker/checker.go
        // fillMissingTypeArguments (22068-22098). Missing slots start as errorType, then
        // defaults are mapped in order so earlier supplied/defaulted arguments are visible and
        // forward references resolve against the errorType sentinel.
        var completed = new TsType[parameters.Count];
        Array.Fill(completed, ErrorType.Instance);
        for (var i = 0; i < suppliedArguments.Count; i++)
        {
            completed[i] = suppliedArguments[i];
        }

        for (var i = suppliedArguments.Count; i < parameters.Count; i++)
        {
            var defaultSource = GetTypeParameterDefaultSource(parameters, i);
            var entry = defaultSource.Resolver.GetResolvedTypeParameterDefault(
                defaultSource.Parameter,
                parameters);
            if (entry.State == TypeParameterDefaultState.Circular || entry.DefaultType is null)
            {
                defaultSource.Resolver.ReportCircularTypeParameterDefault(defaultSource.Parameter);
                completed[i] = PrimitiveType.Unknown;
                continue;
            }

            completed[i] = defaultSource.Resolver.InstantiateCachedTypeParameterDefault(
                defaultSource.Parameter,
                entry,
                parameters,
                completed);
        }

        return completed;
    }

    private TsType InstantiateCachedTypeParameterDefault(
        TypeParameterSyntax parameter,
        TypeParameterDefaultEntry entry,
        IReadOnlyList<TypeParameterSyntax> parameters,
        IReadOnlyList<TsType> completedArguments)
    {
        var defaultType = entry.DefaultType!;
        if (!entry.DependsOnTypeParameters)
        {
            return defaultType;
        }

        if (parameter.Default is null || parameters.Count == 0)
        {
            return TypeRelations.Materialize(defaultType);
        }

        var environment = new Dictionary<string, TsType>(parameters.Count, StringComparer.Ordinal);
        for (var i = 0; i < parameters.Count; i++)
        {
            var name = parameters[i].Name.Value;
            var completed = i < completedArguments.Count &&
                            !ReferenceEquals(completedArguments[i], ErrorType.Instance)
                ? completedArguments[i]
                : null;
            environment[name] = completed ?? new TypeParameterType(name, identity: parameters[i]);
        }

        var previousState = entry.State;
        var previousDefaultType = entry.DefaultType;
        var activeDefaults = t_instantiatingTypeParameterDefaults ??= [];
        for (var i = 0; i < activeDefaults.Count; i++)
        {
            if (ReferenceEquals(activeDefaults[i].Parameter, parameter))
            {
                ReportCircularTypeParameterDefault(parameter);
                return ErrorType.Instance;
            }
        }

        activeDefaults.Add((this, parameter));
        entry.State = TypeParameterDefaultState.Resolving;
        try
        {
            var resolved = ResolveType(parameter.Default, environment);
            if (entry.State == TypeParameterDefaultState.Circular)
            {
                ReportCircularTypeParameterDefault(parameter);
                return ErrorType.Instance;
            }

            entry.State = previousState;
            entry.DefaultType = previousDefaultType;
            return resolved;
        }
        catch
        {
            entry.State = previousState;
            entry.DefaultType = previousDefaultType;
            throw;
        }
        finally
        {
            activeDefaults.RemoveAt(activeDefaults.Count - 1);
            if (activeDefaults.Count == 0)
            {
                t_instantiatingTypeParameterDefaults = null;
            }
        }
    }

    private static bool DefaultSyntaxMayReferenceParameters(
        TypeParameterSyntax parameter,
        IReadOnlyList<TypeParameterSyntax> parameters)
    {
        if (parameter.Default is not { } defaultType)
        {
            return false;
        }

        var text = defaultType.Text.AsSpan();
        for (var characterIndex = 0; characterIndex < text.Length; characterIndex++)
        {
            if (text[characterIndex] >= 0x80 || text[characterIndex] == '\\')
            {
                return true;
            }
        }

        for (var i = 0; i < parameters.Count; i++)
        {
            var name = parameters[i].Name.Value;
            if (name.Length == 0)
            {
                continue;
            }

            var searchStart = 0;
            while (searchStart < text.Length)
            {
                var index = text[searchStart..].IndexOf(name.AsSpan(), StringComparison.Ordinal);
                if (index < 0)
                {
                    break;
                }

                index += searchStart;
                var beforeIsIdentifier = index > 0 && IsIdentifierPart(text[index - 1]);
                var afterIndex = index + name.Length;
                var afterIsIdentifier = afterIndex < text.Length && IsIdentifierPart(text[afterIndex]);
                if (!beforeIsIdentifier && !afterIsIdentifier)
                {
                    return true;
                }

                searchStart = index + 1;
            }
        }

        return false;
    }

    private static bool IsIdentifierPart(char character) =>
        char.IsLetterOrDigit(character) || character is '_' or '$';

    private static IReadOnlyDictionary<string, TsType> CreateDeclarationTypeParameterEnvironment(
        IReadOnlyList<TypeParameterSyntax> parameters)
    {
        var builder = ImmutableDictionary.CreateBuilder<string, TsType>();
        foreach (var parameter in parameters)
        {
            builder[parameter.Name.Value] = new TypeParameterType(parameter.Name.Value, identity: parameter);
        }

        return builder.ToImmutable();
    }

    private int PushTypeParameterDeclarationScopes(
        IReadOnlyList<TypeParameterSyntax> parameters,
        TypeParameterSyntax? primary = null)
    {
        int PushParameterScope(TypeParameterSyntax parameter)
        {
            if (!_typeParameterDeclarationScopes.TryGetValue(parameter, out var scope))
            {
                return -1;
            }

            var chain = GetNamespaceLookupChain(scope);
            for (var j = chain.Count - 1; j >= 0; j--)
            {
                _namespaceScopes.Push(chain[j]);
            }

            return chain.Count;
        }

        if (primary is not null)
        {
            var primaryCount = PushParameterScope(primary);
            if (primaryCount >= 0)
            {
                return primaryCount;
            }
        }

        for (var i = 0; i < parameters.Count; i++)
        {
            var count = PushParameterScope(parameters[i]);
            if (count >= 0)
            {
                return count;
            }
        }

        return 0;
    }

    internal void CheckDeclarationTypeParameterDefaults()
    {
        if (_typeParameterDefaultsChecked ||
            _diagnosticSuppressionDepth > 0 ||
            PreferLibraryTypes ||
            SourceFile is null)
        {
            return;
        }

        _typeParameterDefaultsChecked = true;
        CheckTypeParameterDefaultsInStatements(SourceFile.Statements, []);
    }

    private void CheckTypeParameterDefaultsInStatements(
        IReadOnlyList<StatementSyntax> statements,
        IReadOnlyList<string> namespacePath)
    {
        foreach (var statement in statements)
        {
            switch (statement)
            {
                case InterfaceDeclarationSyntax interfaceDeclaration:
                    CheckTypeParameterDefaultsForDeclaration(interfaceDeclaration.TypeParameters);
                    break;
                case ClassDeclarationSyntax classDeclaration:
                    CheckTypeParameterDefaultsForDeclaration(classDeclaration.TypeParameters);
                    break;
                case TypeAliasDeclarationSyntax typeAlias:
                    CheckTypeParameterDefaultsForDeclaration(typeAlias.TypeParameters);
                    break;
                case ModuleDeclarationSyntax { Name: IdentifierNameSyntax namespaceName } moduleDeclaration
                    when NamespaceDeclarationSyntaxHelpers.GetModuleBlock(moduleDeclaration) is { } namespaceBlock:
                    var nestedPath = namespacePath.Count == 0
                        ? new[] { namespaceName.Value }
                        : [.. namespacePath, namespaceName.Value];
                    var pushedScopes = PushNamespaceLookupScopes(namespaceBlock, nestedPath);
                    try
                    {
                        CheckTypeParameterDefaultsInStatements(namespaceBlock.Statements, nestedPath);
                    }
                    finally
                    {
                        PopNamespaceScopes(pushedScopes);
                    }

                    break;
            }
        }
    }

    private void CheckTypeParameterDefaultsForDeclaration(IReadOnlyList<TypeParameterSyntax> parameters)
    {
        if (parameters.Count == 0 ||
            _diagnosticSuppressionDepth > 0 ||
            !parameters.Any(static parameter => parameter.Default is not null))
        {
            return;
        }

        var builder = ImmutableDictionary.CreateBuilder<string, TsType>();
        foreach (var parameter in parameters)
        {
            builder[parameter.Name.Value] = new TypeParameterType(parameter.Name.Value, identity: parameter);
        }

        foreach (var parameter in parameters)
        {
            TsType? constraint = null;
            if (parameter.Constraint is not null)
            {
                using var constraintBoundary = new DeferredTypeParameterConstraintBoundary(parameter);
                constraint = ResolveType(parameter.Constraint, builder);
                if (constraint is not null && builder[parameter.Name.Value] is TypeParameterType constrainedPlaceholder)
                {
                    builder[parameter.Name.Value] = ApplyResolvedConstraint(
                        constrainedPlaceholder,
                        constraint,
                        defaultType: null);
                }
            }

            if (parameter.Default is null)
            {
                continue;
            }

            var placeholder = (TypeParameterType)builder[parameter.Name.Value];
            TypeParameterDefaultEntry entry;
            if (!_resolvedTypeParameterDefaults.ContainsKey(parameter))
            {
                var defaultNodeType = ResolveType(parameter.Default, builder);
                entry = GetResolvedTypeParameterDefault(parameter, parameters, builder, defaultNodeType);
            }
            else
            {
                entry = GetResolvedTypeParameterDefault(parameter, parameters, builder);
            }

            if (entry.State == TypeParameterDefaultState.Circular)
            {
                ReportCircularTypeParameterDefault(parameter);
            }

            var defaultType = entry.State == TypeParameterDefaultState.Circular
                ? ErrorType.Instance
                : entry.DefaultType;
            if (defaultType is not null)
            {
                builder[parameter.Name.Value] = ApplyResolvedConstraint(placeholder, constraint, defaultType);
            }
        }
    }

    private void ReportCircularTypeParameterDefault(TypeParameterSyntax parameter)
    {
        if (parameter.Default is null ||
            _diagnosticSuppressionDepth > 0 ||
            !_reportedCircularTypeParameterDefaults.Add(parameter))
        {
            return;
        }

        _diagnostics.ReportError(
            _source,
            parameter.Default.Span,
            2716,
            DiagnosticMessages.Format(2716, parameter.Name.Value));
    }

    private static bool TryBeginConstraintResolution(TypeSymbol? owner, TypeParameterSyntax parameter)
    {
        if (owner is null)
        {
            return true;
        }

        var resolving = t_resolvingDeclaredConstraints ??=
            new Dictionary<TypeSymbol, HashSet<TypeParameterSyntax>>(ReferenceEqualityComparer.Instance);
        if (!resolving.TryGetValue(owner, out var active))
        {
            active = new HashSet<TypeParameterSyntax>(SyntaxIdentityComparer<TypeParameterSyntax>.Instance);
            resolving[owner] = active;
        }

        return active.Add(parameter);
    }

    private static void EndConstraintResolution(TypeSymbol? owner, TypeParameterSyntax parameter)
    {
        if (owner is null ||
            t_resolvingDeclaredConstraints is not { } resolving ||
            !resolving.TryGetValue(owner, out var active))
        {
            return;
        }

        active.Remove(parameter);
        if (active.Count == 0)
        {
            resolving.Remove(owner);
            if (resolving.Count == 0)
            {
                t_resolvingDeclaredConstraints = null;
            }
        }
    }

    private static TsType ResolveKeywordType(SyntaxKind kind) => kind switch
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
        _ => PrimitiveType.Any,
    };

    private TsType ResolveTemplateLiteralType(
        TemplateLiteralTypeSyntax template,
        IReadOnlyDictionary<string, TsType> environment)
    {
        var spans = template.Spans;
        var texts = new string[spans.Count + 1];
        var types = new TsType[spans.Count];
        texts[0] = TemplateLiteralFormatting.DecodeTemplateText(template.Head.RawText);
        for (var i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            types[i] = ResolveType(span.Type, environment);
            texts[i + 1] = TemplateLiteralFormatting.DecodeTemplateText(span.Literal.RawText);
        }

        return TemplateLiteralTypes.Create(texts, types, () =>
            _diagnostics.ReportError(_source, template.Span, 2590, DiagnosticMessages.Format(2590)));
    }

    private static TsType ResolveLiteralType(ExpressionSyntax literal, bool isFresh = false) => literal.Kind switch
    {
        SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral => new LiteralType(
            new ExpressionSyntaxValue(JsStringCodec.Quote(literal is LiteralExpressionSyntax stringLiteral ? stringLiteral.CookedValue : literal.Text)),
            PrimitiveType.String,
            isFresh),
        SyntaxKind.NumericLiteralExpression => new LiteralType(
            new ExpressionSyntaxValue(literal.Text),
            PrimitiveType.Number,
            isFresh),
        SyntaxKind.BigIntLiteralExpression => CreateResolvedBigIntLiteralType(literal.Text, isFresh),
        SyntaxKind.TrueLiteralExpression => new LiteralType(
            new ExpressionSyntaxValue("true"),
            PrimitiveType.Boolean,
            isFresh),
        SyntaxKind.FalseLiteralExpression => new LiteralType(
            new ExpressionSyntaxValue("false"),
            PrimitiveType.Boolean,
            isFresh),
        SyntaxKind.NullLiteralExpression => PrimitiveType.Null,
        _ => PrimitiveType.Null,
    };

    private static TsType CreateResolvedBigIntLiteralType(string rawText, bool isFresh)
    {
        var literal = TemplateLiteralFormatting.CreateBigIntLiteralType(rawText);
        return isFresh
            ? new LiteralType(
                new ExpressionSyntaxValue(literal.Value),
                PrimitiveType.BigInt,
                isFresh: true,
                underlyingValue: literal.UnderlyingValue)
            : literal;
    }

    internal string ResolvePropertyName(NameSyntax name)
    {
        if (name is ComputedPropertyNameSyntax computed)
        {
            if (computed.Expression is LiteralExpressionSyntax literal)
            {
                return literal.Kind == SyntaxKind.NumericLiteralExpression
                    ? TemplateLiteralFormatting.FormatNumberLiteral(literal.Text ?? string.Empty)
                    : literal.CookedValue;
            }

            if (computed.Expression is IdentifierExpressionSyntax identifier &&
                (_values.TryGetValue(identifier.Value, out var value) || (_libraries is not null && _libraries.TryGetValue(identifier.Value, out value))) &&
                value.VariableDeclaration?.Initializer is LiteralExpressionSyntax initializer)
            {
                return initializer.Kind == SyntaxKind.NumericLiteralExpression
                    ? TemplateLiteralFormatting.FormatNumberLiteral(initializer.Text ?? string.Empty)
                    : UnquotePropertyName(initializer.Text ?? string.Empty);
            }

            if (computed.Expression is PropertyAccessExpressionSyntax
                {
                    Expression: IdentifierExpressionSyntax enumIdentifier,
                    Name: IdentifierNameSyntax enumMemberName,
                } &&
                TryGetRootEnumSymbol(enumIdentifier.Value, computed.Expression.Span, out var enumSymbol))
            {
                var member = GetEnumMembers(enumSymbol).FirstOrDefault(
                    candidate => candidate.Name == enumMemberName.Value);
                if (member is not null)
                {
                    if (member.Constant.Kind == EnumMemberConstantKind.String &&
                        member.Constant.StringValue is { } stringValue)
                    {
                        return stringValue;
                    }

                    if (member.Constant.Kind == EnumMemberConstantKind.Number)
                    {
                        return FormatEnumMemberNumber(member.Constant.Number);
                    }
                }
            }

            return computed.Value;
        }

        return name is LiteralNameSyntax { Kind: SyntaxKind.NumericLiteral } numericLiteral
            ? TemplateLiteralFormatting.FormatNumberLiteral(numericLiteral.Value)
            : UnquotePropertyName(name.Value);
    }

    private TsPropertyKey ResolvePropertyKey(
        NameSyntax name,
        TsType? rawKeyType,
        string resolvedName,
        out bool isSymbolKey,
        out TsType? symbolKeyType)
    {
        isSymbolKey = false;
        symbolKeyType = null;
        if (name is not ComputedPropertyNameSyntax computed)
        {
            return TsPropertyKey.Named(resolvedName);
        }

        var keyType = rawKeyType is null
            ? PrimitiveType.Any
            : TypeRelations.Materialize(rawKeyType);
        if (TryGetUniqueSymbolDeclarationInfo(computed.Expression, out var info) &&
            keyType is not LiteralType
            {
                BaseType.DisplayName: "symbol",
                UniqueSymbolIdentity: not null,
            })
        {
            keyType = UniqueSymbolIdentity.CreateLiteralType(info);
        }

        if (!IsComputedSymbolType(keyType))
        {
            return TsPropertyKey.Named(resolvedName);
        }

        isSymbolKey = true;
        symbolKeyType = keyType;
        if (keyType is LiteralType
            {
                BaseType.DisplayName: "symbol",
                UniqueSymbolIdentity: { } identity,
            })
        {
            return TsPropertyKey.UniqueSymbol(identity);
        }

        return TsPropertyKey.Symbol(resolvedName);
    }

    internal TsPropertyKey ResolveClassMemberKey(
        NameSyntax name,
        IReadOnlyDictionary<string, TsType> environment,
        string resolvedName,
        out bool isSymbolKey,
        out TsType? symbolKeyType) =>
        ResolveClassMemberKey(
            name,
            environment,
            resolvedName,
            out isSymbolKey,
            out symbolKeyType,
            out _);

    internal TsPropertyKey ResolveClassMemberKey(
        NameSyntax name,
        IReadOnlyDictionary<string, TsType> environment,
        string resolvedName,
        out bool isSymbolKey,
        out TsType? symbolKeyType,
        out TsType? computedNameType)
    {
        computedNameType = null;
        if (name is not ComputedPropertyNameSyntax computed)
        {
            isSymbolKey = false;
            symbolKeyType = null;
            return TsPropertyKey.Named(resolvedName);
        }

        var keyType = EvaluateComputedPropertyExpression(computed.Expression, environment);
        computedNameType = TypeRelations.Materialize(keyType);
        return ResolvePropertyKey(name, keyType, resolvedName, out isSymbolKey, out symbolKeyType);
    }

    private bool TryGetUniqueSymbolDeclarationInfo(
        ExpressionSyntax expression,
        out UniqueSymbolDeclarationInfo info)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        if (expression is not IdentifierExpressionSyntax identifier)
        {
            info = default;
            return false;
        }

        ValueSymbol? value = LookupLocalValue(identifier.Value);
        if (value is null && !_values.TryGetValue(identifier.Value, out value) &&
            (_libraries is null || !_libraries.TryGetValue(identifier.Value, out value)))
        {
            value = LookupTypeQueryValue(identifier.Value);
        }

        if (value is null)
        {
            info = default;
            return false;
        }

        if (UniqueSymbolIdentity.TryGet(value, out info))
        {
            return true;
        }

        var resolved = ResolveValueTypeForInference(value);
        if (resolved is LiteralType
            {
                BaseType.DisplayName: "symbol",
                UniqueSymbolIdentity: { } identity,
            } literal)
        {
            var displayName = literal.Value.StartsWith("typeof ", StringComparison.Ordinal)
                ? literal.Value["typeof ".Length..]
                : value.Name;
            info = new UniqueSymbolDeclarationInfo(identity, displayName);
            return true;
        }

        info = default;
        return false;
    }

    private TsType? ValidateComputedPropertyName(NameSyntax name, IReadOnlyDictionary<string, TsType> environment)
    {
        if (name is not ComputedPropertyNameSyntax computed)
        {
            return null;
        }

        if (_evaluatedComputedPropertyTypes.TryGetValue(computed, out var cachedType))
        {
            return cachedType;
        }

        var expressionType = EvaluateComputedPropertyExpression(computed.Expression, environment);
        _evaluatedComputedPropertyTypes[computed] = expressionType;
        if (!_checkedComputedPropertyNames.Add(computed))
        {
            return expressionType;
        }

        if (IsValidComputedPropertyNameType(expressionType, depth: 0))
        {
            return expressionType;
        }

        _diagnostics.ReportError(_source, computed.Span, 2464, DiagnosticMessages.Format(2464));
        return expressionType;
    }

    private static bool IsComputedSymbolType(TsType? expressionType) =>
        expressionType is not null &&
        (TypeFlagsClassifier.GetFlags(TypeRelations.Materialize(expressionType)) & TypeFlags.ESSymbolLike) != TypeFlags.None;

    private TsType EvaluateComputedPropertyExpression(ExpressionSyntax expression, IReadOnlyDictionary<string, TsType> environment)
    {
        if (TryEvaluateTypeOnlyImportedComputedPropertyExpression(expression, out var typeOnlyResult))
        {
            return typeOnlyResult;
        }

        if (HeritageExpressionEvaluator is { } evaluator)
        {
            return evaluator(expression, environment) ?? ErrorType.Instance;
        }

        return EvaluateStandaloneComputedPropertyExpression(expression, environment);
    }

    /// <summary>
    /// Computed property names in type declarations live in a type context. The pinned checker
    /// accepts an entity name rooted at an <c>import type</c> binding there (for example
    /// <c>[symbols.isVariadic]</c>), while a real value use of the same binding still reports
    /// TS1361. Resolve only that entity-name path through the type-query machinery so missing
    /// members still report TS2339 without producing a value-context TS1361.
    /// </summary>
    private bool TryEvaluateTypeOnlyImportedComputedPropertyExpression(
        ExpressionSyntax expression,
        out TsType result)
    {
        result = ErrorType.Instance;
        var segments = new List<IdentifierNameSyntax>();
        var current = expression;
        while (current is ParenthesizedExpressionSyntax parenthesized)
        {
            current = parenthesized.Expression;
        }

        while (current is PropertyAccessExpressionSyntax access)
        {
            segments.Add(access.Name);
            current = access.Expression;
            while (current is ParenthesizedExpressionSyntax nestedParenthesized)
            {
                current = nestedParenthesized.Expression;
            }
        }

        if (current is not IdentifierExpressionSyntax root)
        {
            return false;
        }

        ValueSymbol? rootValue = LookupLocalValue(root.Value);
        if (rootValue is null && !_values.TryGetValue(root.Value, out rootValue))
        {
            return false;
        }

        var isTypeOnlyImport =
            rootValue is ImportedValueSymbol { IsTypeOnlyImport: true } or
            NamespaceValueSymbol { IsTypeOnlyImport: true };
        if (!isTypeOnlyImport)
        {
            return false;
        }

        // A bare namespace identifier is not an entity name; keep the normal value-context
        // diagnostic for that case and only handle identifiers/property chains that name a value.
        if (segments.Count == 0 && rootValue is NamespaceValueSymbol)
        {
            return false;
        }

        segments.Reverse();
        var type = ResolveValueTypeForInference(rootValue);
        if (rootValue is ImportedValueSymbol imported)
        {
            if (imported.Issue == ImportedValueIssue.OnlyType)
            {
                _diagnostics.ReportError(_source, root.Span, 2693, DiagnosticMessages.Format(2693, root.Value));
                return true;
            }

            if (imported.Issue == ImportedValueIssue.ExportedTypeOnly)
            {
                _diagnostics.ReportError(_source, root.Span, 1362, DiagnosticMessages.Format(1362, root.Value));
                return true;
            }

            if (imported.Issue is ImportedValueIssue.Missing or ImportedValueIssue.Circular)
            {
                return true;
            }
        }

        foreach (var segmentSyntax in segments)
        {
            var segment = segmentSyntax.Value;
            type = TypeRelations.Materialize(type);
            if (type is ModuleNamespaceType namespaceType)
            {
                var lookup = namespaceType.Target.Context.LookupExport(namespaceType.Target, segment);
                if (lookup.Status != ExportLookupStatus.Found ||
                    lookup.Binding is not { IsTypeOnly: false, ValueSymbol: { } valueSymbol, Owner: { } owner })
                {
                    _diagnostics.ReportError(
                        _source,
                        segmentSyntax.Span,
                        2339,
                        DiagnosticMessages.Format(2339, segment, namespaceType.DisplayName));
                    return true;
                }

                type = ResolveLinkedValueType(owner, valueSymbol);
                continue;
            }

            if (type is ObjectType objectType)
            {
                var property = objectType.Properties.FirstOrDefault(candidate => candidate.Name == segment);
                if (property is not null)
                {
                    type = TypeRelations.AddOptionalPropertyUndefined(property.Type, property.IsOptional);
                    continue;
                }

                if (objectType.GetIndexValueType(PrimitiveType.String) is { } indexValue)
                {
                    type = indexValue;
                    continue;
                }
            }

            if (type is UnionType unionType)
            {
                var members = new List<TsType>();
                var foundAll = true;
                foreach (var member in unionType.Types)
                {
                    if (TypeRelations.Materialize(member) is ObjectType memberObject &&
                        memberObject.Properties.FirstOrDefault(candidate => candidate.Name == segment) is { } memberProperty)
                    {
                        members.Add(TypeRelations.AddOptionalPropertyUndefined(memberProperty.Type, memberProperty.IsOptional));
                    }
                    else
                    {
                        foundAll = false;
                        break;
                    }
                }

                if (foundAll && members.Count > 0)
                {
                    type = new UnionType(members);
                    continue;
                }
            }

            _diagnostics.ReportError(
                _source,
                segmentSyntax.Span,
                2339,
                DiagnosticMessages.Format(2339, segment, type.DisplayName));
            return true;
        }

        result = type;
        return true;
    }

    private TsType EvaluateStandaloneComputedPropertyExpression(ExpressionSyntax expression, IReadOnlyDictionary<string, TsType> environment)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        switch (expression)
        {
            case LiteralExpressionSyntax literal:
                return literal.Kind switch
                {
                    SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral or SyntaxKind.TemplateHead => PrimitiveType.String,
                    SyntaxKind.NumericLiteralExpression => PrimitiveType.Number,
                    SyntaxKind.BigIntLiteralExpression => PrimitiveType.BigInt,
                    SyntaxKind.TrueLiteralExpression or SyntaxKind.FalseLiteralExpression => PrimitiveType.Boolean,
                    SyntaxKind.NullLiteralExpression => PrimitiveType.Null,
                    _ => PrimitiveType.Any,
                };
            case IdentifierExpressionSyntax identifier:
                return ResolveStandaloneComputedPropertyIdentifier(identifier, environment);
            case PrefixUnaryExpressionSyntax prefix:
                _ = EvaluateStandaloneComputedPropertyExpression(prefix.Operand, environment);
                return prefix.OperatorToken switch
                {
                    SyntaxKind.ExclamationToken => PrimitiveType.Boolean,
                    SyntaxKind.TypeOfKeyword => TypeOfType,
                    SyntaxKind.VoidKeyword => PrimitiveType.Undefined,
                    SyntaxKind.PlusToken or SyntaxKind.MinusToken or SyntaxKind.TildeToken => PrimitiveType.Number,
                    _ => PrimitiveType.Any,
                };
            case PostfixUnaryExpressionSyntax postfix:
                return EvaluateStandaloneComputedPropertyExpression(postfix.Operand, environment);
            case BinaryExpressionSyntax binary:
                var left = EvaluateStandaloneComputedPropertyExpression(binary.Left, environment);
                var right = EvaluateStandaloneComputedPropertyExpression(binary.Right, environment);
                return binary.OperatorToken switch
                {
                    SyntaxKind.InKeyword or SyntaxKind.InstanceOfKeyword or SyntaxKind.EqualsEqualsToken or
                        SyntaxKind.ExclamationEqualsToken or SyntaxKind.EqualsEqualsEqualsToken or SyntaxKind.ExclamationEqualsEqualsToken or
                        SyntaxKind.LessThanToken or SyntaxKind.LessThanEqualsToken or SyntaxKind.GreaterThanToken or SyntaxKind.GreaterThanEqualsToken => PrimitiveType.Boolean,
                    SyntaxKind.PlusToken when IsStandaloneStringLikeKeyPart(left) || IsStandaloneStringLikeKeyPart(right) => PrimitiveType.String,
                    SyntaxKind.PlusToken or SyntaxKind.MinusToken or SyntaxKind.AsteriskToken or SyntaxKind.SlashToken or
                        SyntaxKind.PercentToken or SyntaxKind.AsteriskAsteriskToken or SyntaxKind.AmpersandToken or SyntaxKind.BarToken or
                        SyntaxKind.CaretToken or SyntaxKind.LessThanLessThanToken or SyntaxKind.GreaterThanGreaterThanToken or
                        SyntaxKind.GreaterThanGreaterThanGreaterThanToken when left.IsAny || right.IsAny => PrimitiveType.Any,
                    SyntaxKind.PlusToken or SyntaxKind.MinusToken or SyntaxKind.AsteriskToken or SyntaxKind.SlashToken or
                        SyntaxKind.PercentToken or SyntaxKind.AsteriskAsteriskToken or SyntaxKind.AmpersandToken or SyntaxKind.BarToken or
                        SyntaxKind.CaretToken or SyntaxKind.LessThanLessThanToken or SyntaxKind.GreaterThanGreaterThanToken or
                        SyntaxKind.GreaterThanGreaterThanGreaterThanToken => PrimitiveType.Number,
                    SyntaxKind.CommaToken => right,
                    _ => PrimitiveType.Any,
                };
            case ConditionalExpressionSyntax conditional:
                _ = EvaluateStandaloneComputedPropertyExpression(conditional.Condition, environment);
                var whenTrue = EvaluateStandaloneComputedPropertyExpression(conditional.WhenTrue, environment);
                var whenFalse = EvaluateStandaloneComputedPropertyExpression(conditional.WhenFalse, environment);
                return new UnionType([whenTrue, whenFalse]);
            case PropertyAccessExpressionSyntax access:
                var baseType = TypeRelations.Materialize(EvaluateStandaloneComputedPropertyExpression(access.Expression, environment));
                if (baseType.IsAny || baseType is ErrorType)
                {
                    return PrimitiveType.Any;
                }

                if (baseType is ObjectType objectType &&
                    objectType.Properties.FirstOrDefault(property => property.Name == access.Name.Value) is { } property)
                {
                    return TypeRelations.AddOptionalPropertyUndefined(property.Type, property.IsOptional);
                }

                return PrimitiveType.Any;
            case NonNullExpressionSyntax nonNull:
                return RemoveSimpleNullishForNonNullAssertion(
                    EvaluateStandaloneComputedPropertyExpression(nonNull.Expression, environment));
            case AsExpressionSyntax assertion:
                return assertion.Type.Text.Trim() == "const"
                    ? EvaluateStandaloneComputedPropertyExpression(assertion.Expression, environment)
                    : ResolveType(assertion.Type, environment);
            case TypeAssertionExpressionSyntax typeAssertion:
                return ResolveType(typeAssertion.Type, environment);
            default:
                return InferSimpleReturnExpressionType(expression, environment);
        }
    }

    private TsType ResolveStandaloneComputedPropertyIdentifier(IdentifierExpressionSyntax identifier, IReadOnlyDictionary<string, TsType> environment)
    {
        if (LookupLocalValue(identifier.Value) is { } localValue)
        {
            return ResolveValueTypeForInference(localValue);
        }

        if (_values.TryGetValue(identifier.Value, out var value))
        {
            return ResolveValueTypeForInference(value);
        }

        if (_libraries is not null && _libraries.TryGetValue(identifier.Value, out var libraryValue))
        {
            return ResolveValueTypeForInference(libraryValue);
        }

        switch (identifier.Value)
        {
            case "undefined":
                return PrimitiveType.Undefined;
            case "NaN":
            case "Infinity":
                return PrimitiveType.Number;
            case "globalThis":
                return GetGlobalThisType();
        }

        if (environment.ContainsKey(identifier.Value) ||
            _types.ContainsKey(identifier.Value) ||
            LocalTypeLookup?.Invoke(identifier.Value) is not null)
        {
            _diagnostics.ReportError(_source, identifier.Span, 2693, DiagnosticMessages.Format(2693, identifier.Value));
            return ErrorType.Instance;
        }

        _diagnostics.ReportError(_source, identifier.Span, 2304, DiagnosticMessages.Format(2304, identifier.Value));
        return ErrorType.Instance;
    }

    private static bool IsStandaloneStringLikeKeyPart(TsType rawType)
    {
        var type = TypeRelations.Materialize(rawType);
        return type switch
        {
            PrimitiveType { DisplayName: "string" } => true,
            LiteralType { BaseType.DisplayName: "string" } => true,
            TemplateLiteralType => true,
            UnionType union => union.Types.Any(IsStandaloneStringLikeKeyPart),
            _ => false,
        };
    }

    private static readonly UnionType ComputedPropertyNameKeyType = new(
        [PrimitiveType.String, PrimitiveType.Number, PrimitiveType.Symbol]);

    private static bool IsValidComputedPropertyNameType(TsType rawType, int depth)
    {
        if (depth > 32)
        {
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        if (type is ErrorType or EnumType || type is PrimitiveType { IsAny: true } or PrimitiveType { IsNever: true })
        {
            return true;
        }

        if (ContainsNullableComputedPropertyNameType(type, depth))
        {
            return false;
        }

        if (type is PrimitiveType { DisplayName: "string" or "number" or "symbol" } ||
            type is LiteralType { BaseType.DisplayName: "string" or "number" or "symbol" } ||
            type is TemplateLiteralType)
        {
            return true;
        }

        return TypeRelations.IsAssignableTo(type, ComputedPropertyNameKeyType);
    }

    private static bool ContainsNullableComputedPropertyNameType(TsType rawType, int depth)
    {
        if (depth > 32)
        {
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        return type switch
        {
            PrimitiveType { DisplayName: "null" or "undefined" } => true,
            UnionType union => union.Types.Any(member => ContainsNullableComputedPropertyNameType(member, depth + 1)),
            TypeParameterType { Constraint: { } constraint } => ContainsNullableComputedPropertyNameType(constraint, depth + 1),
            _ => false,
        };
    }

    private sealed class DeferredNamespaceFunctionType(TypeResolver resolver, ValueSymbol symbol) : DeferredType
    {
        private TsType? _materialized;
        private bool _resolving;

        public override string DisplayName => $"typeof {symbol.Name}";

        internal override TsType Materialize()
        {
            if (_materialized is not null)
            {
                return _materialized;
            }

            if (_resolving)
            {
                return PrimitiveType.Any;
            }

            _resolving = true;
            try
            {
                _materialized = TypeRelations.Materialize(resolver.ResolveNamespaceFunctionType(symbol));
                return _materialized;
            }
            finally
            {
                _resolving = false;
            }
        }

        internal override TsType Substitute(TypeRelations.TypeSubstituter substituter) =>
            substituter.Apply(Materialize());
    }

    internal static string UnquotePropertyName(string name)
    {
        if (name.Length < 2 || name[^1] != name[0] || name[0] is not ('\'' or '"' or '`'))
        {
            return name;
        }

        var bytes = JsStringCodec.FromUtf16String(name);
        var decoded = name[0] == '`'
            ? JsStringLiteralDecoder.DecodeTemplate(bytes)
            : JsStringLiteralDecoder.DecodeQuoted(bytes);
        return decoded.IsValid ? decoded.Value : name[1..^1];
    }
}

/// <summary>
/// Value-position enum member references are nominal literal types (for example
/// <c>ExpParseMode.Skip</c>), matching the pinned checker's fresh enum literal types before
/// widening. Mutable bindings widen those literals to the enum's declared type instead of
/// keeping the first member encountered by inference. The parent link is kept beside the
/// literal instance so literal identity and member-level diagnostics stay intact.
/// </summary>
internal static class EnumLiteralWidening
{
    private static readonly ConditionalWeakTable<LiteralType, TsType> t_parentTypes = new();

    internal static void Register(LiteralType literal, TsType parentType) =>
        t_parentTypes.AddOrUpdate(literal, parentType);

    internal static bool TryGetParent(LiteralType literal, out TsType parentType) =>
        t_parentTypes.TryGetValue(literal, out parentType!);

    internal static TsType Widen(TsType rawType) => Widen(rawType, active: null, depth: 0);

    internal static TsType WidenForValueSymbol(TsType rawType, ValueSymbol symbol)
    {
        if (rawType is not (LiteralType or UnionType or ArrayType or TupleType or ObjectType))
        {
            return rawType;
        }

        if (symbol is ImportedValueSymbol or NamespaceValueSymbol)
        {
            return rawType;
        }

        if (symbol.VariableDeclaration is { } declaration)
        {
            if (declaration.Type is not null)
            {
                return rawType;
            }

            // Const scalar initializers keep their literal identity; fresh object and array
            // literals still widen their mutable properties/elements (for example
            // `const box = { mode: Mode.A }` has property type `Mode`).
            if (symbol.IsConst &&
                declaration.Initializer is not (ObjectLiteralExpressionSyntax or ArrayLiteralExpressionSyntax))
            {
                return rawType;
            }

            return Widen(rawType);
        }

        if (symbol.FunctionDeclaration is not null ||
            symbol.ClassDeclaration is not null ||
            symbol.EnumDeclaration is not null ||
            symbol.ExportExpressionDeclaration is not null ||
            symbol.DeclarationKind is not null)
        {
            return rawType;
        }

        // Parameters with default initializers are bound as inferred values. Explicitly
        // annotated parameters carry declared member unions, which are not registered here.
        return Widen(rawType);
    }

    private static TsType Widen(TsType rawType, HashSet<TsType>? active, int depth)
    {
        if (depth > 32)
        {
            return rawType;
        }

        switch (rawType)
        {
            case LiteralType literal:
                return t_parentTypes.TryGetValue(literal, out var parentType) ? parentType : rawType;
            case ArrayType array:
                var elementType = Widen(array.ElementType, active, depth + 1);
                return ReferenceEquals(elementType, array.ElementType)
                    ? rawType
                    : new ArrayType(elementType, array.IsReadonly);
            case TupleType tuple:
                var elementsChanged = false;
                var elements = new TsType[tuple.ElementTypes.Count];
                for (var i = 0; i < elements.Length; i++)
                {
                    elements[i] = Widen(tuple.ElementTypes[i], active, depth + 1);
                    elementsChanged |= !ReferenceEquals(elements[i], tuple.ElementTypes[i]);
                }

                TsType[]? declaredElements = null;
                if (tuple.DeclaredElementTypes is { } declared)
                {
                    declaredElements = new TsType[declared.Count];
                    for (var i = 0; i < declaredElements.Length; i++)
                    {
                        declaredElements[i] = Widen(declared[i], active, depth + 1);
                        elementsChanged |= !ReferenceEquals(declaredElements[i], declared[i]);
                    }
                }

                return elementsChanged
                    ? new TupleType(
                        elements,
                        tuple.IsReadonly,
                        tuple.OptionalElements,
                        declaredElements,
                        tuple.RestElements)
                    : rawType;
            case UnionType union:
                TsType[]? mapped = null;
                for (var i = 0; i < union.Types.Count; i++)
                {
                    var member = union.Types[i];
                    var widened = Widen(member, active, depth + 1);
                    if (!ReferenceEquals(widened, member))
                    {
                        mapped ??= union.Types.ToArray();
                        mapped[i] = widened;
                    }
                }

                if (mapped is null)
                {
                    return rawType;
                }

                var shared = mapped[0];
                for (var i = 1; i < mapped.Length; i++)
                {
                    if (!ReferenceEquals(mapped[i], shared))
                    {
                        shared = null;
                        break;
                    }
                }

                if (shared is not null)
                {
                    return shared;
                }

                var rebuilt = UnionType.CreateFromResolvedTypes(mapped);
                rebuilt.AliasDisplayName = union.AliasDisplayName;
                return rebuilt.Types.Count == 1 ? rebuilt.Types[0] : rebuilt;
            case ObjectType { Name: null, AliasDisplayName: null } obj when
                !obj.IsMaterializedMappedType &&
                !obj.IsSyntheticOverloadHolder &&
                obj.MappedIntersectionSource is null &&
                obj.SourceMappedType is null:
                active ??= new HashSet<TsType>(ReferenceEqualityComparer.Instance);
                if (!active.Add(obj))
                {
                    return rawType;
                }

                try
                {
                    var properties = obj.Properties;
                    if (ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance))
                    {
                        return rawType;
                    }

                    var indexSignatures = obj.IndexSignatures;
                    if (ReferenceEquals(indexSignatures, ProvisionalTypeList<IndexSignatureType>.Instance))
                    {
                        return rawType;
                    }

                    var callSignatures = obj.CallSignatures;
                    if (ReferenceEquals(callSignatures, ProvisionalTypeList<FunctionType>.Instance))
                    {
                        return rawType;
                    }

                    var constructSignatures = obj.ConstructSignatures;
                    if (ReferenceEquals(constructSignatures, ProvisionalTypeList<ConstructorType>.Instance))
                    {
                        return rawType;
                    }

                    List<TsProperty>? mappedProperties = null;
                    for (var i = 0; i < properties.Count; i++)
                    {
                        var property = properties[i];
                        var widened = Widen(property.Type, active, depth + 1);
                        var widenedWriteType = property.WriteType is null
                            ? null
                            : Widen(property.WriteType, active, depth + 1);
                        if (!ReferenceEquals(widened, property.Type) ||
                            !ReferenceEquals(widenedWriteType, property.WriteType))
                        {
                            mappedProperties ??= new List<TsProperty>(properties);
                            mappedProperties[i] = property with
                            {
                                Type = widened,
                                WriteType = widenedWriteType,
                            };
                        }
                    }

                    var indexValueType = obj.IndexValueType is { } valueType
                        ? Widen(valueType, active, depth + 1)
                        : null;
                    var changed = mappedProperties is not null ||
                        indexValueType is not null && !ReferenceEquals(indexValueType, obj.IndexValueType);
                    IndexSignatureType[]? mappedIndexSignatures = null;
                    for (var i = 0; i < indexSignatures.Count; i++)
                    {
                        var signature = indexSignatures[i];
                        var widened = Widen(signature.ValueType, active, depth + 1);
                        if (!ReferenceEquals(widened, signature.ValueType))
                        {
                            mappedIndexSignatures ??= indexSignatures.ToArray();
                            mappedIndexSignatures[i] = signature with { ValueType = widened };
                            changed = true;
                        }
                    }

                    if (!changed)
                    {
                        return rawType;
                    }

                    IReadOnlyList<TsProperty> resolvedProperties = mappedProperties ?? properties;
                    return new ObjectType(
                        null,
                        () => resolvedProperties,
                        indexValueType: indexValueType ?? obj.IndexValueType,
                        constructSignatures: constructSignatures,
                        callSignatures: callSignatures,
                        indexSignatures: mappedIndexSignatures ?? indexSignatures)
                    {
                        IsFreshLiteral = obj.IsFreshLiteral,
                        OriginatesFromObjectLiteral = obj.OriginatesFromObjectLiteral,
                        IsBindingPatternContextualType = obj.IsBindingPatternContextualType,
                        ContainsSpread = obj.ContainsSpread,
                        IsMaterializedMappedType = obj.IsMaterializedMappedType,
                        IsClassConstructorValue = obj.IsClassConstructorValue,
                        ClassExpressionSymbol = obj.ClassExpressionSymbol,
                    };
                }
                finally
                {
                    active.Remove(obj);
                }
            default:
                return rawType;
        }
    }
}
