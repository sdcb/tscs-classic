using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Semantic;

/// <summary>
/// Owns the semantic identity caches for one compilation program. Syntax nodes, source
/// texts, and symbols may be shared across programs by future incremental sessions, so
/// these reference-keyed tables must never be process-global. Standalone checkers,
/// resolvers, and library loaders receive their own context unless they belong to a
/// <see cref="ModuleLinkContext"/> program.
/// </summary>
internal sealed class SemanticProgramContext
{
    [ThreadStatic]
    private static SemanticProgramContext? t_current;

    // Shared syntax nodes can outlive the program that populated these tables, while the
    // values reach back to this context through resolvers and symbols. A weak-key table
    // would therefore let live syntax in a later generation root every retired program.
    // These maps are owned strongly by this context and live and die with the program.
    private readonly ConcurrentDictionary<TypeSyntax, TypeResolver> _declarationTypeResolvers =
        new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<SyntaxNode, ClassSymbol> _declaringClassByMember =
        new(ReferenceEqualityComparer.Instance);
    private readonly ConditionalWeakTable<ClassSymbol, object> _registeredClassSymbols = new();
    private readonly ConditionalWeakTable<SourceText, ClassSymbolsBySource> _classesBySource = new();
    private readonly ConditionalWeakTable<TypeSymbol, TypeRelations.GenericVarianceCacheEntry> _genericVarianceCaches = new();
    private readonly ConditionalWeakTable<TsType, OptionalPropertyUndefinedCacheSlot> _optionalPropertyUndefinedCaches = new();
    private IReadOnlyDictionary<SourceText, int>? _programFileIndices;

    internal static SemanticProgramContext? Current => t_current;

    internal static Scope Enter(SemanticProgramContext? context)
    {
        if (context is null || ReferenceEquals(t_current, context))
        {
            return default;
        }

        var previous = t_current;
        t_current = context;
        return new Scope(previous);
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly SemanticProgramContext? _previous;
        private readonly bool _restore;

        internal Scope(SemanticProgramContext? previous)
        {
            _previous = previous;
            _restore = true;
        }

        public void Dispose()
        {
            if (_restore)
            {
                t_current = _previous;
            }
        }
    }

    internal void RegisterDeclarationTypeResolver(TypeSyntax type, TypeResolver resolver) =>
        _declarationTypeResolvers[type] = resolver;

    internal bool TryGetDeclarationTypeResolver(
        TypeSyntax type,
        [NotNullWhen(true)] out TypeResolver? resolver) =>
        _declarationTypeResolvers.TryGetValue(type, out resolver);

    internal void RegisterClassSymbol(ClassSymbol symbol)
    {
        if (_registeredClassSymbols.TryGetValue(symbol, out _))
        {
            return;
        }

        var registration = new object();
        if (!ReferenceEquals(_registeredClassSymbols.GetValue(symbol, _ => registration), registration))
        {
            return;
        }

        var declaration = symbol.Declaration;
        foreach (var member in declaration.Members)
        {
            _declaringClassByMember[member] = symbol;
            if (member is ConstructorDeclarationSyntax constructor)
            {
                foreach (var parameter in constructor.Parameters)
                {
                    _declaringClassByMember[parameter] = symbol;
                }
            }
        }

        var sourceClasses = _classesBySource.GetValue(
            declaration.Source,
            static _ => new ClassSymbolsBySource());
        lock (sourceClasses)
        {
            if (!sourceClasses.ByName.TryGetValue(symbol.Name, out var symbols))
            {
                symbols = [];
                sourceClasses.ByName[symbol.Name] = symbols;
            }

            var alreadyRegistered = false;
            for (var i = symbols.Count - 1; i >= 0; i--)
            {
                if (!symbols[i].TryGetTarget(out var existing))
                {
                    symbols.RemoveAt(i);
                    continue;
                }

                if (ReferenceEquals(existing, symbol))
                {
                    alreadyRegistered = true;
                }
            }

            if (!alreadyRegistered)
            {
                symbols.Add(new WeakReference<ClassSymbol>(symbol));
            }
        }
    }

    internal bool TryGetDeclaringClass(
        SyntaxNode member,
        [NotNullWhen(true)] out ClassSymbol? declaringClass) =>
        _declaringClassByMember.TryGetValue(member, out declaringClass);

    internal ClassSymbol? ResolveClassSymbolByName(SourceText source, string name)
    {
        if (!_classesBySource.TryGetValue(source, out var sourceClasses))
        {
            return null;
        }

        lock (sourceClasses)
        {
            if (!sourceClasses.ByName.TryGetValue(name, out var symbols))
            {
                return null;
            }

            ClassSymbol? match = null;
            for (var i = symbols.Count - 1; i >= 0; i--)
            {
                if (!symbols[i].TryGetTarget(out var symbol))
                {
                    symbols.RemoveAt(i);
                    continue;
                }

                if (match is not null)
                {
                    return null;
                }

                match = symbol;
            }

            return match;
        }
    }

    internal TypeRelations.GenericVarianceCacheEntry GetGenericVarianceCacheEntry(TypeSymbol symbol) =>
        _genericVarianceCaches.GetValue(
            symbol,
            static _ => new TypeRelations.GenericVarianceCacheEntry());

    /// <summary>
    /// Reuses the original <see cref="TypeRelations.AddOptionalPropertyUndefined"/> result for
    /// relation-only optional property views. Keys are weak and scoped to this semantic
    /// program; entries validate the mutable alias identity they were computed from.
    /// Publication is lock-free so <see cref="TypeRelations.OptionalPropertyUndefinedCacheEntry.Matches"/>
    /// (which may resolve a lazy object display name) never runs while holding a cache lock.
    /// </summary>
    internal TsType GetOrAddOptionalPropertyUndefined(TsType type)
    {
        var slot = _optionalPropertyUndefinedCaches.GetValue(
            type,
            static _ => new OptionalPropertyUndefinedCacheSlot());

        while (true)
        {
            var cached = Volatile.Read(ref slot.Entry);
            if (cached is not null && cached.Matches(type))
            {
                return cached.Result;
            }

            var entry = TypeRelations.CreateOptionalPropertyUndefinedCacheEntry(type);
            var observed = Interlocked.CompareExchange(ref slot.Entry, entry, cached);
            if (ReferenceEquals(observed, cached))
            {
                return entry.Result;
            }

            if (observed is not null && observed.Matches(type))
            {
                return observed.Result;
            }
        }
    }

    private sealed class OptionalPropertyUndefinedCacheSlot
    {
        internal TypeRelations.OptionalPropertyUndefinedCacheEntry? Entry;
    }

    // Provenance: pinned typescript-go internal/checker/checker.go createFileIndexMap
    // and internal/checker/utilities.go compareNodes order declarations by their source
    // file's position in the containing program. The table is owned by this program
    // context so independent compilations never share mutable ordering state.
    internal void SetProgramFileOrder(IReadOnlyList<SourceText> sources)
    {
        var builder = ImmutableDictionary.CreateBuilder<SourceText, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < sources.Count; i++)
        {
            builder.TryAdd(sources[i], i);
        }

        _programFileIndices = builder.ToImmutable();
    }

    internal int CompareProgramFileOrder(SourceText left, SourceText right)
    {
        if (ReferenceEquals(left, right))
        {
            return 0;
        }

        var indices = _programFileIndices;
        if (indices is not null)
        {
            var hasLeft = indices.TryGetValue(left, out var leftIndex);
            var hasRight = indices.TryGetValue(right, out var rightIndex);
            if (hasLeft && hasRight)
            {
                return leftIndex.CompareTo(rightIndex);
            }

            if (hasLeft)
            {
                // Files not registered in the graph are bundled library declarations,
                // which precede program source files in the pinned Go program file list.
                return 1;
            }

            if (hasRight)
            {
                return -1;
            }
        }

        return string.CompareOrdinal(left.FilePath, right.FilePath);
    }

    private sealed class ClassSymbolsBySource
    {
        public Dictionary<string, List<WeakReference<ClassSymbol>>> ByName { get; } =
            new(StringComparer.Ordinal);
    }
}
