using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;
using TypeScriptCS.Bundled;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Semantic;

/// <summary>
/// Loads pinned standard-library declaration files only when a source file actually references a
/// global that is not otherwise bound. This keeps projects that do not touch the library surface
/// on the fast path while still allowing selected declarations to participate in checking.
/// </summary>
internal sealed class BundledLibraryLoader(
    CompilerOptions options,
    IReadOnlyList<string>? additionalLibs = null,
    SemanticProgramContext? programContext = null,
    BundledLibraryCatalog? catalog = null)
{
    private readonly IReadOnlyList<string> _additionalLibs = additionalLibs ?? [];
    private SemanticProgramContext _programContext = programContext ?? new SemanticProgramContext();
    private readonly BundledLibraryCatalog _catalog = catalog ?? BundledLibraryCatalog.Shared;

    internal SemanticProgramContext ProgramContext => _programContext;

    internal void AdoptProgramContext(SemanticProgramContext programContext)
    {
        if (ReferenceEquals(_programContext, programContext))
        {
            return;
        }

        if (_loaded.Count != 0)
        {
            throw new InvalidOperationException(
                "A bundled library loader cannot change semantic program context after loading checkers.");
        }

        _programContext = programContext;
    }

    private static readonly FrozenDictionary<string, string> ReferenceLibraryMap = BuildReferenceLibraryMap();
    private static readonly FrozenSet<string> ReferenceLibraryFileNames =
        ReferenceLibraryMap.Values.Distinct(StringComparer.Ordinal).ToFrozenSet(StringComparer.Ordinal);
    private static readonly string[] ReferenceLibraryKeys =
        ReferenceLibraryMap.Keys.Order(StringComparer.Ordinal).ToArray();

    // Provenance: pinned typescript-go internal/tsoptions/enummaps.go LibMap key order and
    // internal/compiler/fileloader.go getDefaultLibFilePriority. lib.d.ts/lib.es6.d.ts sort
    // first, known lib names sort by their first key position, and unknown/full libs sort last.
    private static readonly string[] GoLibraryPriorityKeys =
    [
        "es5", "es6", "es2015", "es7", "es2016", "es2017", "es2018", "es2019",
        "es2020", "es2021", "es2022", "es2023", "es2024", "es2025", "esnext", "dom",
        "dom.iterable", "dom.asynciterable", "webworker", "webworker.importscripts", "webworker.iterable",
        "webworker.asynciterable", "scripthost", "es2015.core", "es2015.collection", "es2015.generator",
        "es2015.iterable", "es2015.promise", "es2015.proxy", "es2015.reflect", "es2015.symbol",
        "es2015.symbol.wellknown", "es2016.array.include", "es2016.intl", "es2017.arraybuffer", "es2017.date",
        "es2017.object", "es2017.sharedmemory", "es2017.string", "es2017.intl", "es2017.typedarrays",
        "es2018.asyncgenerator", "es2018.asynciterable", "es2018.intl", "es2018.promise", "es2018.regexp",
        "es2019.array", "es2019.object", "es2019.string", "es2019.symbol", "es2019.intl", "es2020.bigint",
        "es2020.date", "es2020.promise", "es2020.sharedmemory", "es2020.string", "es2020.symbol.wellknown",
        "es2020.intl", "es2020.number", "es2021.promise", "es2021.string", "es2021.weakref", "es2021.intl",
        "es2022.array", "es2022.error", "es2022.intl", "es2022.object", "es2022.string", "es2022.regexp",
        "es2023.array", "es2023.collection", "es2023.intl", "es2024.arraybuffer", "es2024.collection",
        "es2024.object", "es2024.promise", "es2024.regexp", "es2024.sharedmemory", "es2024.string",
        "es2025.collection", "es2025.float16", "es2025.intl", "es2025.iterator", "es2025.promise",
        "es2025.regexp", "esnext.asynciterable", "esnext.symbol", "esnext.bigint", "esnext.weakref",
        "esnext.object", "esnext.regexp", "esnext.string", "esnext.float16", "esnext.iterator", "esnext.promise",
        "esnext.array", "esnext.collection", "esnext.date", "esnext.decorators", "esnext.disposable",
        "esnext.error", "esnext.intl", "esnext.sharedmemory", "esnext.temporal", "esnext.typedarrays",
        "decorators", "decorators.legacy",
    ];

    private static readonly FrozenDictionary<string, int> GoLibraryPriorityRanks =
        GoLibraryPriorityKeys.Select(static (key, index) => (Key: key, Index: index))
            .ToFrozenDictionary(static pair => pair.Key, static pair => pair.Index, StringComparer.Ordinal);

    // Parallel checker workers are only admitted for modules that cannot resolve any
    // bundled-library symbol. Keep that invariant explicit so an eligibility regression
    // fails deterministically instead of racing the loader's lazy declaration caches.
    [ThreadStatic]
    private static int t_parallelReadOnlyCheckCount;

    internal CompilerOptions Options => options;

    internal static void EnterParallelReadOnlyCheck() => t_parallelReadOnlyCheckCount++;

    internal static void ExitParallelReadOnlyCheck() => t_parallelReadOnlyCheckCount--;

    private static void ThrowIfInParallelReadOnlyCheck()
    {
        if (t_parallelReadOnlyCheckCount != 0)
        {
            throw new InvalidOperationException(
                "A parallel-eligible module attempted to access bundled library state.");
        }
    }

    internal static readonly Regex ReferenceLibPattern = new(
        "///\\s*<reference\\s+lib\\s*=\\s*\"(?<name>[^\"]+)\"\\s*/>",
        RegexOptions.CultureInvariant);

    internal static readonly Regex DeclarationPattern = new(
        "(?m)^\\s*(?:declare\\s+)?(?:interface|type|function|var|let|const|class|enum|namespace|module)\\s+(?<name>[A-Za-z_$][A-Za-z0-9_$]*)\\b",
        RegexOptions.CultureInvariant);

    private readonly Dictionary<string, ParsedLibrary> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _searchedNames = new(StringComparer.Ordinal);
    private readonly List<string> _loadedFileNames = [];
    private readonly Dictionary<string, TypeSymbol> _mergedTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<TypeSymbol>> _programTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ValueSymbol> _programValues = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NamespaceScope> _programNamespaceScopes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NamespaceScope> _mergedNamespaceScopes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ValueSymbol> _mergedNamespaceValues = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ProgramNamespaceMergeState> _programNamespaceMergeStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ProgramNamespaceTypeGroup> _programNamespaceTypeGroups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ProgramNamespaceValueGroup> _programNamespaceValueGroups = new(StringComparer.Ordinal);
    private readonly Dictionary<ValueSymbol, ModuleBinder> _programNamespaceValueOwners =
        new(ReferenceEqualityComparer.Instance);
    private BundledLibraryCatalog.LibraryPlan? _plan;
    private ParsedLibrary[]? _goPriorityOrderedLoaded;
    private readonly Dictionary<string, ModuleQueryEventLog> _moduleQueryEvents = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _libraryFileDependencies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<LibraryQueryKey, List<string>> _queryLoadedLibraryFiles = new();
    private readonly Dictionary<string, HashSet<string>?> _unloadedInterfaceMembers = new(StringComparer.OrdinalIgnoreCase);
    private string? _currentModulePath;
    private string? _currentLibraryFile;

    internal sealed record LibraryQueryObservation(string Key, IReadOnlyList<string> CandidateFiles);

    internal enum LibraryQueryKind
    {
        Type,
        Value,
        Namespace,
    }

    // Exact composite identity for library queries. The kind and name remain separate
    // fields for equality; the legacy "kind:name" text is materialized only by snapshots.
    internal readonly struct LibraryQueryKey : IEquatable<LibraryQueryKey>
    {
        private readonly LibraryQueryKind _kind;
        private readonly string _name;

        internal LibraryQueryKey(LibraryQueryKind kind, string name)
        {
            _kind = kind;
            _name = name ?? throw new ArgumentNullException(nameof(name));
        }

        internal LibraryQueryKind Kind => _kind;

        internal string Name => _name;

        internal string ToLegacyText()
        {
            var kind = _kind switch
            {
                LibraryQueryKind.Type => "type",
                LibraryQueryKind.Value => "value",
                LibraryQueryKind.Namespace => "namespace",
                _ => throw new InvalidOperationException("Unknown library query kind."),
            };
            return kind + ":" + _name;
        }

        public bool Equals(LibraryQueryKey other) =>
            _kind == other._kind &&
            string.Equals(_name, other._name, StringComparison.Ordinal);

        public override bool Equals(object? obj) =>
            obj is LibraryQueryKey other && Equals(other);

        public override int GetHashCode()
        {
            uint hash = 2166136261;
            hash = unchecked((hash ^ (uint)(int)_kind) * 16777619);
            var name = _name;
            if (name is not null)
            {
                for (var i = 0; i < name.Length; i++)
                {
                    var value = name[i];
                    hash = unchecked((hash ^ (byte)value) * 16777619);
                    hash = unchecked((hash ^ (byte)(value >> 8)) * 16777619);
                }
            }

            return unchecked((int)hash);
        }
    }

    private sealed class LibraryQueryEvent(LibraryQueryKey key)
    {
        public LibraryQueryKey Key { get; } = key;

        public IReadOnlyList<string> CandidateFiles { get; set; } = [];
    }

    // Repeated lookups of the same library name are common while checking large generic
    // expressions. Loaded-library attribution is reconstructed from the first occurrence of
    // each query key in module order: later occurrences can only repeat files already emitted
    // by the first occurrence or by an earlier query that loaded them. Keep first-occurrence
    // order and candidate observations without retaining millions of duplicate events and keys.
    private sealed class ModuleQueryEventLog
    {
        public List<LibraryQueryEvent> Events { get; } = [];
        public HashSet<LibraryQueryKey> Keys { get; } = new();
    }

    internal sealed class ProgramNamespaceMergeState
    {
        public Dictionary<string, TypeSymbol> ExportedTypes { get; } = new(StringComparer.Ordinal);

        public Dictionary<TypeSymbol, TypeSymbol> Replacements { get; } =
            new(ReferenceEqualityComparer.Instance);

        public Dictionary<ModuleBinder, HashSet<string>> ExportedTypeNamesByBinder { get; } =
            new(ReferenceEqualityComparer.Instance);

        public Dictionary<string, ValueSymbol> ExportedValues { get; } = new(StringComparer.Ordinal);

        public Dictionary<ValueSymbol, ValueSymbol> ValueReplacements { get; } =
            new(ReferenceEqualityComparer.Instance);

        public Dictionary<string, ProgramNamespaceScopeMergeState> NestedScopes { get; } =
            new(StringComparer.Ordinal);

        public Dictionary<string, ModuleBinder> NamespaceBinders { get; } =
            new(StringComparer.Ordinal);
    }

    internal sealed class ProgramNamespaceScopeMergeState
    {
        public Dictionary<string, TypeSymbol> ExportedTypes { get; } = new(StringComparer.Ordinal);

        public Dictionary<TypeSymbol, TypeSymbol> Replacements { get; } =
            new(ReferenceEqualityComparer.Instance);

        public Dictionary<ModuleBinder, HashSet<string>> ExportedTypeNamesByBinder { get; } =
            new(ReferenceEqualityComparer.Instance);

        public Dictionary<string, ValueSymbol> ExportedValues { get; } = new(StringComparer.Ordinal);

        public Dictionary<ValueSymbol, ValueSymbol> ValueReplacements { get; } =
            new(ReferenceEqualityComparer.Instance);
    }

    private sealed class ProgramNamespaceTypeGroup
    {
        public List<TypeSymbol> OriginalSymbols { get; } = [];

        public TypeSymbol Canonical { get; set; } = null!;
    }

    private readonly record struct ProgramNamespaceValueComponent(ModuleBinder Owner, ValueSymbol Symbol);

    private sealed class ProgramNamespaceValueGroup
    {
        public List<ProgramNamespaceValueComponent> Components { get; } = [];

        public ValueSymbol Canonical { get; set; } = null!;

        public bool IsTracked { get; set; }
    }

    internal IReadOnlyDictionary<string, ProgramNamespaceMergeState> ProgramNamespaceMergeStates =>
        _programNamespaceMergeStates;

    public IReadOnlyList<string> LoadedFileNames => _loadedFileNames;

    internal IDisposable BeginModule(string modulePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(modulePath);
        var previous = _currentModulePath;
        _currentModulePath = modulePath;
        return new ModuleScope(this, previous);
    }

    internal IReadOnlyDictionary<string, IReadOnlyList<string>> SnapshotLibraryFileDependencies() =>
        SnapshotStrings(_libraryFileDependencies);

    internal IReadOnlyDictionary<string, IReadOnlyList<string>> SnapshotQueryLoadedLibraryFiles()
    {
        var copy = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var pair in _queryLoadedLibraryFiles)
        {
            copy[pair.Key.ToLegacyText()] = Array.AsReadOnly(pair.Value.ToArray());
        }

        return new ReadOnlyDictionary<string, IReadOnlyList<string>>(copy);
    }

    internal IReadOnlyDictionary<string, IReadOnlyList<LibraryQueryObservation>> SnapshotModuleLibraryQueries()
    {
        var copy = new Dictionary<string, IReadOnlyList<LibraryQueryObservation>>(_moduleQueryEvents.Comparer);
        foreach (var pair in _moduleQueryEvents)
        {
            copy[pair.Key] = Array.AsReadOnly(pair.Value.Events
                .Select(static item => new LibraryQueryObservation(item.Key.ToLegacyText(), item.CandidateFiles))
                .ToArray());
        }

        return new ReadOnlyDictionary<string, IReadOnlyList<LibraryQueryObservation>>(copy);
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> SnapshotStrings(
        Dictionary<string, List<string>> source)
    {
        var copy = new Dictionary<string, IReadOnlyList<string>>(source.Comparer);
        foreach (var pair in source)
        {
            copy[pair.Key] = Array.AsReadOnly(pair.Value.ToArray());
        }

        return new ReadOnlyDictionary<string, IReadOnlyList<string>>(copy);
    }

    private (LibraryQueryKey Key, LibraryQueryEvent? Event) BeginLibraryQuery(
        LibraryQueryKind kind,
        string name)
    {
        var key = new LibraryQueryKey(kind, name);
        LibraryQueryEvent? queryEvent = null;
        if (_currentModulePath is not null)
        {
            if (!_moduleQueryEvents.TryGetValue(_currentModulePath, out var log))
            {
                log = new ModuleQueryEventLog();
                _moduleQueryEvents.Add(_currentModulePath, log);
            }

            if (log.Keys.Add(key))
            {
                queryEvent = new LibraryQueryEvent(key);
                log.Events.Add(queryEvent);
            }
        }

        return (key, queryEvent);
    }

    private void CompleteLibraryQuery(
        LibraryQueryKey key,
        string name,
        int loadedCountBefore,
        LibraryQueryEvent? queryEvent)
    {
        if (loadedCountBefore < 0)
        {
            return;
        }

        var candidateFiles = new List<string>();
        if (_plan is not null && _plan.DeclarationIndex.TryGetValue(name, out var candidates))
        {
            foreach (var candidate in candidates)
            {
                if (_loaded.ContainsKey(candidate))
                {
                    candidateFiles.Add(candidate);
                }
            }
        }

        if (queryEvent is not null)
        {
            queryEvent.CandidateFiles = Array.AsReadOnly(candidateFiles.ToArray());
        }

        if (loadedCountBefore >= _loadedFileNames.Count)
        {
            return;
        }

        if (!_queryLoadedLibraryFiles.TryGetValue(key, out var queryLoadedFiles))
        {
            queryLoadedFiles = [];
            _queryLoadedLibraryFiles.Add(key, queryLoadedFiles);
        }

        for (var index = loadedCountBefore; index < _loadedFileNames.Count; index++)
        {
            var fileName = _loadedFileNames[index];
            if (!queryLoadedFiles.Contains(fileName, StringComparer.OrdinalIgnoreCase))
            {
                queryLoadedFiles.Add(fileName);
            }
        }
    }

    internal IReadOnlyCollection<string> EnumerateGlobalExportNames()
    {
        ThrowIfInParallelReadOnlyCheck();
        var plan = GetPlan();
        var names = new HashSet<string>(plan.DeclarationIndex.Keys, StringComparer.Ordinal);
        names.UnionWith(_programTypes.Keys);
        names.UnionWith(_programValues.Keys);
        names.UnionWith(_mergedNamespaceValues.Keys);
        foreach (var library in _loaded.Values)
        {
            names.UnionWith(library.Model.Types.Keys);
            names.UnionWith(library.Model.Values.Keys);
        }

        return names;
    }

    internal void AddProgramType(TypeSymbol symbol)
    {
        ThrowIfInParallelReadOnlyCheck();
        if (!_programTypes.TryGetValue(symbol.Name, out var symbols))
        {
            symbols = [];
            _programTypes[symbol.Name] = symbols;
        }

        if (!symbols.Any(existing => ReferenceEquals(existing, symbol)))
        {
            symbols.Add(symbol);
            if (symbol is InterfaceSymbol)
            {
                _mergedTypes.Remove(symbol.Name);
            }
        }
    }

    internal void AddProgramValue(ValueSymbol symbol)
    {
        ThrowIfInParallelReadOnlyCheck();
        _programValues.TryAdd(symbol.Name, symbol);
    }

    internal void MergeProgramNamespace(string name, NamespaceScope source, ModuleBinder owner)
    {
        ThrowIfInParallelReadOnlyCheck();
        _mergedNamespaceScopes.Remove(name);
        if (!_programNamespaceScopes.TryGetValue(name, out var target))
        {
            target = new NamespaceScope(name);
            _programNamespaceScopes[name] = target;
        }

        if (!_programNamespaceMergeStates.TryGetValue(name, out var state))
        {
            state = new ProgramNamespaceMergeState();
            _programNamespaceMergeStates[name] = state;
        }

        MergeProgramNamespaceScope(
            target,
            source,
            name,
            state,
            owner,
            isTopLevel: true,
            new HashSet<ModuleBinder>(ReferenceEqualityComparer.Instance),
            new HashSet<NamespaceScope>());
    }

    private void MergeProgramNamespaceScope(
        NamespaceScope target,
        NamespaceScope source,
        string namespacePath,
        ProgramNamespaceMergeState state,
        ModuleBinder owner,
        bool isTopLevel,
        HashSet<ModuleBinder> activeBinders,
        HashSet<NamespaceScope> activeScopes)
    {
        if (!activeScopes.Add(source) || !activeBinders.Add(owner))
        {
            return;
        }

        try
        {
            if (!state.NamespaceBinders.TryGetValue(namespacePath, out var primaryBinder))
            {
                state.NamespaceBinders[namespacePath] = owner;
            }
            else if (!ReferenceEquals(primaryBinder, owner))
            {
                // Make cross-file namespace member lookup symmetric so runtime values and
                // nested namespaces are visible regardless of which file registered first.
                primaryBinder.AddMergedNamespaceBinder(owner);
                owner.AddMergedNamespaceBinder(primaryBinder);
            }

            ProgramNamespaceScopeMergeState? scopeState = null;
            if (isTopLevel)
            {
                if (!state.ExportedTypeNamesByBinder.TryGetValue(owner, out var ownerExportedNames))
                {
                    ownerExportedNames = new HashSet<string>(StringComparer.Ordinal);
                    state.ExportedTypeNamesByBinder[owner] = ownerExportedNames;
                }

                ownerExportedNames.UnionWith(source.ExportedTypes.Keys);
            }
            else
            {
                if (!state.NestedScopes.TryGetValue(namespacePath, out scopeState))
                {
                    scopeState = new ProgramNamespaceScopeMergeState();
                    state.NestedScopes[namespacePath] = scopeState;
                }

                if (!scopeState.ExportedTypeNamesByBinder.TryGetValue(owner, out var ownerExportedNames))
                {
                    ownerExportedNames = new HashSet<string>(StringComparer.Ordinal);
                    scopeState.ExportedTypeNamesByBinder[owner] = ownerExportedNames;
                }

                ownerExportedNames.UnionWith(source.ExportedTypes.Keys);
            }

            foreach (var pair in source.Types)
            {
                var canonical = MergeProgramNamespaceType(namespacePath, pair.Key, pair.Value, state, scopeState);
                target.Types[pair.Key] = canonical;
            }

            foreach (var pair in source.ExportedTypes)
            {
                var canonical = MergeProgramNamespaceType(namespacePath, pair.Key, pair.Value, state, scopeState);
                target.ExportedTypes[pair.Key] = canonical;
                if (isTopLevel)
                {
                    state.ExportedTypes[pair.Key] = canonical;
                }
                else
                {
                    scopeState!.ExportedTypes[pair.Key] = canonical;
                }
            }

            foreach (var pair in source.Values)
            {
                var (canonical, tracked) = MergeProgramNamespaceValue(
                    namespacePath,
                    pair.Key,
                    pair.Value,
                    owner,
                    state,
                    scopeState);
                if (tracked)
                {
                    target.Values[pair.Key] = canonical;
                }
                else
                {
                    target.Values.TryAdd(pair.Key, canonical);
                }
            }

            foreach (var pair in source.ExportedValues)
            {
                var (canonical, tracked) = MergeProgramNamespaceValue(
                    namespacePath,
                    pair.Key,
                    pair.Value,
                    owner,
                    state,
                    scopeState);
                if (tracked)
                {
                    target.ExportedValues[pair.Key] = canonical;
                    if (isTopLevel)
                    {
                        state.ExportedValues[pair.Key] = canonical;
                    }
                    else
                    {
                        scopeState!.ExportedValues[pair.Key] = canonical;
                    }
                }
                else
                {
                    target.ExportedValues.TryAdd(pair.Key, canonical);
                }
            }

            foreach (var pair in source.NamespaceValueDeclarations)
            {
                if (target.ExportedValues.TryGetValue(pair.Key, out var canonical) &&
                    !ReferenceEquals(canonical, pair.Value))
                {
                    target.NamespaceValueDeclarations[pair.Key] = canonical;
                }
                else
                {
                    target.NamespaceValueDeclarations.TryAdd(pair.Key, pair.Value);
                }
            }

            target.ExportedNamespaces.UnionWith(source.ExportedNamespaces);
            foreach (var pair in source.Namespaces)
            {
                var nestedTarget = GetOrCreateNestedProgramNamespaceScope(target, pair.Key);
                target.ExportedNamespaces.Add(pair.Key);
                MergeProgramNamespaceScope(
                    nestedTarget,
                    pair.Value,
                    namespacePath + "." + pair.Key,
                    state,
                    owner,
                    isTopLevel: false,
                    activeBinders,
                    activeScopes);
            }

            // Program namespace scopes produced from a binder's exported table expose nested
            // namespaces as ModuleNamespaceType values rather than child NamespaceScope entries.
            // Merge those child scopes here so multi-file ambient namespace augmentations retain
            // nested exported members (for example `globalThis.A.B.Leaf`). Only direct nested
            // declarations are merged; namespace aliases are left to normal export resolution
            // and cannot form an unbounded recursive merge graph.
            foreach (var pair in source.ExportedValues)
            {
                if (!TryGetDirectNestedNamespace(owner, pair.Key, pair.Value, out var nestedBinder))
                {
                    continue;
                }

                var nestedTarget = GetOrCreateNestedProgramNamespaceScope(target, pair.Key);
                target.ExportedNamespaces.Add(pair.Key);
                MergeProgramNamespaceScope(
                    nestedTarget,
                    nestedBinder.CreateExportedNamespaceScope(pair.Key),
                    namespacePath + "." + pair.Key,
                    state,
                    nestedBinder,
                    isTopLevel: false,
                    activeBinders,
                    activeScopes);
            }
        }
        finally
        {
            activeScopes.Remove(source);
            activeBinders.Remove(owner);
        }
    }

    private static bool TryGetDirectNestedNamespace(
        ModuleBinder parentBinder,
        string name,
        ValueSymbol value,
        out ModuleBinder nestedBinder)
    {
        nestedBinder = null!;
        if (value.Type is not ModuleNamespaceType moduleNamespace)
        {
            return false;
        }

        var target = moduleNamespace.Target;
        if (ReferenceEquals(target, parentBinder) ||
            !ReferenceEquals(target.ParentNamespaceBinder, parentBinder))
        {
            return false;
        }

        var path = target.NamespacePath;
        if (path.Count == 0 ||
            !string.Equals(path[^1], name, StringComparison.Ordinal) ||
            !target.Module.FilePath.Contains("::", StringComparison.Ordinal))
        {
            return false;
        }

        nestedBinder = target;
        return true;
    }

    private static NamespaceScope GetOrCreateNestedProgramNamespaceScope(NamespaceScope parent, string name)
    {
        if (!parent.Namespaces.TryGetValue(name, out var nested))
        {
            nested = new NamespaceScope(name) { Parent = parent };
            parent.Namespaces[name] = nested;
        }

        return nested;
    }

    internal bool TryGetProgramNamespaceValueOwner(ValueSymbol value, out ModuleBinder owner) =>
        _programNamespaceValueOwners.TryGetValue(value, out owner!);

    private TypeSymbol MergeProgramNamespaceType(
        string namespaceName,
        string typeName,
        TypeSymbol incoming,
        ProgramNamespaceMergeState state,
        ProgramNamespaceScopeMergeState? scopeState)
    {
        var key = namespaceName + "\0" + typeName;
        if (!_programNamespaceTypeGroups.TryGetValue(key, out var group))
        {
            group = new ProgramNamespaceTypeGroup { Canonical = incoming };
            group.OriginalSymbols.Add(incoming);
            _programNamespaceTypeGroups[key] = group;
            return incoming;
        }

        if (group.OriginalSymbols.Any(existing => ReferenceEquals(existing, incoming)))
        {
            return group.Canonical;
        }

        group.OriginalSymbols.Add(incoming);
        var canonical = BuildCanonicalProgramNamespaceType(group.OriginalSymbols);
        if (!ReferenceEquals(canonical, group.Canonical))
        {
            if (!ReferenceEquals(group.Canonical, canonical))
            {
                state.Replacements[group.Canonical] = canonical;
                if (scopeState is not null)
                {
                    scopeState.Replacements[group.Canonical] = canonical;
                }
            }

            group.Canonical = canonical;
        }

        foreach (var original in group.OriginalSymbols)
        {
            if (!ReferenceEquals(original, canonical))
            {
                state.Replacements[original] = canonical;
                if (scopeState is not null)
                {
                    scopeState.Replacements[original] = canonical;
                }
            }
        }

        return canonical;
    }

    private static TypeSymbol BuildCanonicalProgramNamespaceType(IReadOnlyList<TypeSymbol> symbols)
    {
        if (symbols.Count <= 1)
        {
            return symbols[0];
        }

        var classIndex = -1;
        for (var i = 0; i < symbols.Count; i++)
        {
            if (symbols[i] is ClassSymbol)
            {
                classIndex = i;
                break;
            }
        }

        if (classIndex >= 0)
        {
            var classSymbol = (ClassSymbol)symbols[classIndex];
            // Provenance: pinned typescript-go internal/checker/checker.go
            // mergeSymbol merges a class and compatible interface declarations into one
            // symbol whose members include both class and interface declarations. Preserve
            // encounter order on either side of the class so the first declaration owns
            // conflicting properties.
            var mergedClass = new ClassSymbol(
                classSymbol.Name,
                classSymbol.Declaration,
                classSymbol.Resolver,
                classSymbol.NamespacePath);
            for (var i = 0; i < classIndex; i++)
            {
                if (symbols[i] is not InterfaceSymbol precedingInterface)
                {
                    continue;
                }

                foreach (var (declaration, resolver) in precedingInterface.AllDeclarations)
                {
                    mergedClass.AddMergedInterface(declaration, resolver, precedesClass: true);
                }
            }

            foreach (var (declaration, resolver) in classSymbol.MergedInterfacesBeforeClass)
            {
                mergedClass.AddMergedInterface(declaration, resolver, precedesClass: true);
            }

            foreach (var (declaration, resolver) in classSymbol.MergedInterfacesAfterClass)
            {
                mergedClass.AddMergedInterface(declaration, resolver);
            }

            for (var i = classIndex + 1; i < symbols.Count; i++)
            {
                if (symbols[i] is not InterfaceSymbol followingInterface)
                {
                    continue;
                }

                foreach (var (declaration, resolver) in followingInterface.AllDeclarations)
                {
                    mergedClass.AddMergedInterface(declaration, resolver);
                }
            }

            return mergedClass;
        }

        if (symbols.All(static symbol => symbol is InterfaceSymbol))
        {
            return BuildMergedProgramInterface(symbols.Cast<InterfaceSymbol>().ToArray());
        }

        if (symbols.All(static symbol => symbol is EnumSymbol))
        {
            var firstEnum = (EnumSymbol)symbols[0];
            var mergedEnum = new EnumSymbol(firstEnum.Declaration);
            foreach (var symbol in symbols.Cast<EnumSymbol>())
            {
                foreach (var declaration in symbol.AllDeclarations)
                {
                    if (!ReferenceEquals(declaration, firstEnum.Declaration))
                    {
                        mergedEnum.AddMergedDeclaration(declaration);
                    }
                }
            }

            return mergedEnum;
        }

        return symbols[0];
    }

    private static InterfaceSymbol BuildMergedProgramInterface(IReadOnlyList<InterfaceSymbol> symbols)
    {
        var declarations = new List<(InterfaceDeclarationSyntax Declaration, TypeResolver Resolver)>();
        foreach (var symbol in symbols)
        {
            foreach (var declaration in symbol.AllDeclarations)
            {
                if (!declarations.Any(existing => ReferenceEquals(existing.Declaration, declaration.Declaration)))
                {
                    declarations.Add(declaration);
                }
            }
        }

        if (declarations.Count <= 1)
        {
            return symbols[0];
        }

        // Provenance: pinned typescript-go internal/checker/checker.go
        // getLocalTypeParametersOfClassOrInterfaceOrTypeAlias and
        // getTypeParameterFromDeclarations merge parameter symbols by name; a later
        // declaration may add a default/constraint, while a distinct name adds an arity slot.
        var baseDeclaration = declarations[0];
        var merged = new InterfaceSymbol(baseDeclaration.Declaration, baseDeclaration.Resolver);
        var effectiveParameters = InterfaceSymbol.ComputeEffectiveTypeParameters(declarations);
        var matchesPrimary = effectiveParameters.Count == baseDeclaration.Declaration.TypeParameters.Count;
        for (var i = 0; matchesPrimary && i < effectiveParameters.Count; i++)
        {
            var effective = effectiveParameters[i];
            var primary = baseDeclaration.Declaration.TypeParameters[i];
            matchesPrimary = string.Equals(
                effective.Name.Value,
                primary.Name.Value,
                StringComparison.Ordinal) &&
                ReferenceEquals(effective.Constraint, primary.Constraint) &&
                ReferenceEquals(effective.Default, primary.Default);
        }

        if (!matchesPrimary)
        {
            merged.SetEffectiveTypeParameters(effectiveParameters);
        }

        foreach (var declaration in declarations)
        {
            if (!ReferenceEquals(declaration.Declaration, baseDeclaration.Declaration))
            {
                merged.AddMergedDeclaration(declaration.Declaration, declaration.Resolver);
            }
        }

        return merged;
    }

    private (ValueSymbol Symbol, bool Tracked) MergeProgramNamespaceValue(
        string namespacePath,
        string valueName,
        ValueSymbol incoming,
        ModuleBinder owner,
        ProgramNamespaceMergeState state,
        ProgramNamespaceScopeMergeState? scopeState)
    {
        var key = namespacePath + "\0" + valueName;
        _programNamespaceValueOwners.TryAdd(incoming, owner);
        if (!_programNamespaceValueGroups.TryGetValue(key, out var group))
        {
            group = new ProgramNamespaceValueGroup
            {
                Canonical = incoming,
                IsTracked = !IsNamespaceValueComponent(incoming),
            };
            group.Components.Add(new ProgramNamespaceValueComponent(owner, incoming));
            _programNamespaceValueGroups[key] = group;
            return (group.Canonical, group.IsTracked);
        }

        if (group.Components.Any(component => ReferenceEquals(component.Symbol, incoming)))
        {
            return (group.Canonical, group.IsTracked);
        }

        var candidateComponents = new List<ProgramNamespaceValueComponent>(group.Components.Count + 1);
        candidateComponents.AddRange(group.Components);
        candidateComponents.Add(new ProgramNamespaceValueComponent(owner, incoming));

        // Pure namespace values keep fix3's first-in-wins projection; member lookup is
        // already resolved through symmetric merged namespace binders.
        if (!candidateComponents.Any(static component => !IsNamespaceValueComponent(component.Symbol)))
        {
            return (group.Canonical, false);
        }

        if (!CanMergeProgramNamespaceValueComponents(candidateComponents))
        {
            return (group.Canonical, group.IsTracked);
        }

        TypeSymbol? canonicalType = null;
        if (scopeState is not null)
        {
            scopeState.ExportedTypes.TryGetValue(valueName, out canonicalType);
        }

        if (canonicalType is null)
        {
            state.ExportedTypes.TryGetValue(valueName, out canonicalType);
        }

        var canonical = BuildCanonicalProgramNamespaceValue(valueName, candidateComponents, canonicalType);
        group.Components.Add(new ProgramNamespaceValueComponent(owner, incoming));
        group.Canonical = canonical;
        group.IsTracked = true;
        foreach (var component in group.Components)
        {
            if (ReferenceEquals(component.Symbol, canonical))
            {
                continue;
            }

            state.ValueReplacements[component.Symbol] = canonical;
            if (scopeState is not null)
            {
                scopeState.ValueReplacements[component.Symbol] = canonical;
            }
        }

        _programNamespaceValueOwners.TryAdd(canonical, group.Components[0].Owner);
        return (canonical, true);
    }

    private static bool IsNamespaceValueComponent(ValueSymbol symbol) =>
        symbol.FunctionDeclaration is null &&
        symbol.FunctionDeclarations.Count == 0 &&
        !symbol.IsFunction &&
        symbol.VariableDeclaration is null &&
        symbol.ClassDeclaration is null &&
        symbol.EnumDeclaration is null &&
        symbol.EnumDeclarations.Count == 0 &&
        symbol.DeclarationTypeSymbol is null &&
        symbol.ExportExpressionDeclaration is null &&
        (symbol.Type is ModuleNamespaceType ||
         (symbol.IsTypeResolved &&
          symbol.Type is ObjectType { Name: var objectName } &&
          string.Equals(objectName, symbol.Name, StringComparison.Ordinal)));

    private static bool CanMergeProgramNamespaceValueComponents(
        IReadOnlyList<ProgramNamespaceValueComponent> components)
    {
        for (var i = 0; i < components.Count; i++)
        {
            var leftFlags = SymbolFlagsAdapter.GetFlags(components[i].Symbol);
            for (var j = i + 1; j < components.Count; j++)
            {
                var rightFlags = SymbolFlagsAdapter.GetFlags(components[j].Symbol);
                if (!SymbolFlagsAdapter.CanMergeCombinedFlags(leftFlags, rightFlags) ||
                    !SymbolFlagsAdapter.CanMergeCombinedFlags(rightFlags, leftFlags))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static ValueSymbol BuildCanonicalProgramNamespaceValue(
        string valueName,
        IReadOnlyList<ProgramNamespaceValueComponent> components,
        TypeSymbol? canonicalType)
    {
        ProgramNamespaceValueComponent? primaryComponent = null;
        VariableDeclarationSyntax? variableDeclaration = null;
        EnumDeclarationSyntax? enumDeclaration = null;
        ClassDeclarationSyntax? classDeclaration = null;
        FunctionDeclarationSyntax? functionDeclaration = null;
        TypeSymbol? declarationTypeSymbol = null;
        foreach (var component in components)
        {
            if (IsNamespaceValueComponent(component.Symbol))
            {
                continue;
            }

            primaryComponent ??= component;
            variableDeclaration ??= component.Symbol.VariableDeclaration;
            enumDeclaration ??= component.Symbol.EnumDeclaration;
            classDeclaration ??= component.Symbol.ClassDeclaration;
            functionDeclaration ??= component.Symbol.FunctionDeclaration;
            declarationTypeSymbol ??= component.Symbol.DeclarationTypeSymbol;
        }

        var primary = (primaryComponent ?? components[0]).Symbol;

        // Provenance: pinned typescript-go internal/checker/checker.go mergeSymbol and
        // internal/binder/binder.go declareSymbolEx merge same-name value declarations into
        // one symbol carrying all function overloads, enum declarations, and namespace value
        // members. Each contributing declaration stays resolved by its own file's checker.
        var canonical = new ValueSymbol(valueName, primary.Span)
        {
            Modifiers = primary.Modifiers,
            IsConst = primary.IsConst,
            DeclarationKind = primary.DeclarationKind,
            HasExplicitTypeAnnotation = primary.HasExplicitTypeAnnotation,
            VariableDeclaration = variableDeclaration,
            EnumDeclaration = enumDeclaration,
            ClassDeclaration = classDeclaration,
            FunctionDeclaration = functionDeclaration,
            ExportExpressionDeclaration = primary.ExportExpressionDeclaration,
            DeclarationTypeSymbol = canonicalType ?? declarationTypeSymbol,
        };

        foreach (var component in components)
        {
            var symbol = component.Symbol;
            if (IsNamespaceValueComponent(symbol))
            {
                canonical.AddMergedNamespaceValue(symbol);
                canonical.AbsorbMergedNamespacesFrom(symbol);
                canonical.AddMergedValueDeclaration(symbol);
                continue;
            }

            canonical.MergeFunctionDeclarationsFrom(symbol);
            foreach (var declaration in symbol.EnumDeclarations)
            {
                canonical.AddEnumDeclaration(declaration);
            }

            canonical.AddMergedValueDeclaration(symbol);
            canonical.AbsorbMergedNamespacesFrom(symbol);
        }

        canonical.Type = new ProgramNamespaceMergedValueType(canonical, components);
        canonical.IsTypeResolved = true;
        return canonical;
    }

    private sealed class ProgramNamespaceMergedValueType(
        ValueSymbol canonical,
        IReadOnlyList<ProgramNamespaceValueComponent> components) : DeferredType
    {
        private TsType? _materialized;
        private bool _resolving;

        public override string DisplayName => $"typeof {canonical.Name}";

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
                var nonNamespaceComponents = new List<ProgramNamespaceValueComponent>();
                foreach (var component in components)
                {
                    if (!IsNamespaceValueComponent(component.Symbol))
                    {
                        nonNamespaceComponents.Add(component);
                    }
                }

                var baseType = nonNamespaceComponents.Count == 1
                    ? ResolveComponentType(nonNamespaceComponents[0])
                    : CombineNonNamespaceTypes(nonNamespaceComponents);

                foreach (var component in components)
                {
                    if (IsNamespaceValueComponent(component.Symbol))
                    {
                        component.Owner.Module.Checker.ResolveValueSymbolType(component.Symbol, topLevel: false);
                    }
                }

                _materialized = canonical.ApplyMergedNamespaces(baseType);
                return _materialized;
            }
            finally
            {
                _resolving = false;
            }
        }

        internal override TsType Substitute(TypeRelations.TypeSubstituter substituter) =>
            substituter.Apply(Materialize());

        private static TsType ResolveComponentType(ProgramNamespaceValueComponent component)
        {
            component.Owner.Module.Checker.ResolveValueSymbolType(component.Symbol, topLevel: false);
            return TypeRelations.Materialize(component.Symbol.Type);
        }

        private TsType CombineNonNamespaceTypes(
            IReadOnlyList<ProgramNamespaceValueComponent> nonNamespaceComponents)
        {
            if (nonNamespaceComponents.All(static component => component.Symbol.VariableDeclaration is not null))
            {
                // Variables keep the first declaration's type; cross-file mismatches are
                // reported by the declaring checkers (TS2403) rather than turned into a union.
                return ResolveComponentType(nonNamespaceComponents[0]);
            }

            var callSignatures = new List<FunctionType>();
            var constructSignatures = new List<ConstructorType>();
            var indexSignatures = new List<IndexSignatureType>();
            var properties = new List<TsProperty>();
            var seenProperties = new HashSet<string>(StringComparer.Ordinal);
            TsType? fallback = null;
            TsType? indexValueType = null;
            var isClassConstructor = false;
            var resolvedTypes = new List<TsType>(nonNamespaceComponents.Count);
            foreach (var component in nonNamespaceComponents)
            {
                resolvedTypes.Add(ResolveComponentType(component));
            }

            // Provenance: pinned typescript-go internal/checker/checker.go reorderCandidates
            // inserts signatures from a later declaration parent at the front when declarations
            // from multiple files merge into one function symbol. Preserve that candidate order
            // so overload diagnostics and ambiguous overload selection match the oracle.
            for (var i = resolvedTypes.Count - 1; i >= 0; i--)
            {
                var type = resolvedTypes[i];
                if (type is FunctionType function)
                {
                    callSignatures.Add(function);
                }
                else if (type is ObjectType objectType)
                {
                    callSignatures.AddRange(objectType.CallSignatures);
                }
            }

            foreach (var type in resolvedTypes)
            {
                switch (type)
                {
                    case FunctionType:
                        break;
                    case ObjectType objectType:
                        isClassConstructor |= objectType.IsClassConstructorValue;
                        foreach (var property in objectType.Properties)
                        {
                            if (seenProperties.Add(property.Name))
                            {
                                properties.Add(property);
                            }
                        }

                        constructSignatures.AddRange(objectType.ConstructSignatures);
                        indexSignatures.AddRange(objectType.IndexSignatures);
                        indexValueType ??= objectType.IndexValueType;
                        if (objectType.Properties.Count == 0 &&
                            objectType.CallSignatures.Count == 0 &&
                            objectType.ConstructSignatures.Count == 0 &&
                            objectType.IndexSignatures.Count == 0)
                        {
                            fallback ??= objectType;
                        }

                        break;
                    default:
                        fallback ??= type;
                        break;
                }
            }

            if (callSignatures.Count == 0 &&
                constructSignatures.Count == 0 &&
                properties.Count == 0 &&
                indexSignatures.Count == 0)
            {
                return fallback ?? PrimitiveType.Any;
            }

            return new ObjectType(
                canonical.Name,
                properties.Count > 0 ? () => properties : null,
                indexValueType: indexValueType,
                constructSignatures: constructSignatures.Count > 0 ? constructSignatures : null,
                callSignatures: callSignatures.Count > 0 ? callSignatures : null,
                indexSignatures: indexSignatures.Count > 0 ? indexSignatures : null)
            {
                IsClassConstructorValue = isClassConstructor,
            };
        }
    }


    internal NamespaceScope? GetProgramNamespaceScope(string name)
    {
        ThrowIfInParallelReadOnlyCheck();
        return _programNamespaceScopes.GetValueOrDefault(name);
    }

    internal NamespaceScope? GetNamespaceScope(string name)
    {
        ThrowIfInParallelReadOnlyCheck();
        var loadedCountBefore = _loadedFileNames.Count;
        var query = BeginLibraryQuery(LibraryQueryKind.Namespace, name);
        try
        {
            EnsureCandidatesLoaded(name);
            if (_mergedNamespaceScopes.TryGetValue(name, out var cached))
            {
                return cached;
            }

            var merged = new NamespaceScope(name);
            var found = false;
            if (_programNamespaceScopes.TryGetValue(name, out var programScope))
            {
                MergeNamespaceScope(merged, programScope);
                found = true;
            }

            foreach (var library in GetLoadedLibrariesInGoPriorityOrder())
            {
                if (library.Checker.Resolver.FindNamespaceScope([name]) is not { } libraryScope)
                {
                    continue;
                }

                MergeNamespaceScope(merged, libraryScope);
                found = true;
            }

            if (!found)
            {
                return null;
            }

            _mergedNamespaceScopes[name] = merged;
            return merged;
        }
        finally
        {
            CompleteLibraryQuery(query.Key, name, loadedCountBefore, query.Event);
        }
    }

    public bool TryGetType(string name, out TypeSymbol symbol)
    {
        ThrowIfInParallelReadOnlyCheck();
        var loadedCountBefore = _loadedFileNames.Count;
        var query = BeginLibraryQuery(LibraryQueryKind.Type, name);
        try
        {
            EnsureCandidatesLoaded(name);
            MergeLoadedInterfaces(name);
            if (_mergedTypes.TryGetValue(name, out symbol!))
            {
                return true;
            }

            foreach (var library in GetLoadedLibrariesInGoPriorityOrder())
            {
                if (library.Model.Types.TryGetValue(name, out symbol!))
                {
                    return true;
                }
            }


            if (_programTypes.TryGetValue(name, out var programTypes) && programTypes.Count > 0)
            {
                symbol = programTypes[0];
                return true;
            }

            symbol = null!;
            return false;
        }
        finally
        {
            CompleteLibraryQuery(query.Key, name, loadedCountBefore, query.Event);
        }
    }

    // Relation-time apparent-property probes must observe the already-loaded library
    // surface without extending the lazy library load order of the active program.
    internal bool TryGetLoadedType(string name, out TypeSymbol symbol)
    {
        ThrowIfInParallelReadOnlyCheck();
        var matches = new List<(InterfaceSymbol Symbol, TypeResolver Resolver)>();
        foreach (var library in GetLoadedLibrariesInGoPriorityOrder())
        {
            if (library.Model.Types.TryGetValue(name, out var candidate) &&
                candidate is InterfaceSymbol interfaceSymbol)
            {
                matches.Add((interfaceSymbol, library.Checker.Resolver));
            }
        }

        var libraryMatchCount = matches.Count;
        if (_programTypes.TryGetValue(name, out var loadedProgramTypes))
        {
            foreach (var programType in loadedProgramTypes)
            {
                if (programType is InterfaceSymbol programInterface &&
                    !matches.Any(match => ReferenceEquals(match.Symbol.Declaration, programInterface.Declaration)))
                {
                    matches.Add((programInterface, programInterface.Resolver));
                }
            }
        }

        if (matches.Count > 1)
        {
            var canonicalMatches = libraryMatchCount > 0
                ? matches.Take(libraryMatchCount).ToArray()
                : matches.ToArray();
            if (MergeInterfaceSymbols(canonicalMatches, matches) is { } merged)
            {
                symbol = merged;
                return true;
            }
        }

        if (matches.Count > 0)
        {
            symbol = matches[0].Symbol;
            return true;
        }

        foreach (var library in GetLoadedLibrariesInGoPriorityOrder())
        {
            if (library.Model.Types.TryGetValue(name, out symbol!))
            {
                return true;
            }
        }

        if (_programTypes.TryGetValue(name, out var fallbackProgramTypes) && fallbackProgramTypes.Count > 0)
        {
            symbol = fallbackProgramTypes[0];
            return true;
        }

        symbol = null!;
        return false;
    }

    // Relation probes may need a built-in member declared by an augmentation that has not been
    // loaded yet. Inspect only that candidate's interface member names before deciding whether
    // the ordinary eager type lookup is required; absent probes must not extend the closure.
    internal bool HasUnloadedInterfaceMember(string interfaceName, string propertyName)
    {
        var plan = GetPlan();
        if (!plan.DeclarationIndex.TryGetValue(interfaceName, out var candidates))
        {
            return false;
        }

        foreach (var candidate in candidates)
        {
            if (_loaded.ContainsKey(candidate))
            {
                continue;
            }

            var key = candidate + "\0" + interfaceName;
            if (!_unloadedInterfaceMembers.TryGetValue(key, out var members))
            {
                var syntax = Parser.ParseSourceFile(
                    SourceText.FromString(GetText(candidate), $"<bundled>/{candidate}"),
                    new DiagnosticBag());
                members = new HashSet<string>(StringComparer.Ordinal);
                foreach (var statement in syntax.Statements)
                {
                    if (statement is not InterfaceDeclarationSyntax declaration ||
                        !string.Equals(declaration.Name.Value, interfaceName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foreach (var member in declaration.Members)
                    {
                        switch (member)
                        {
                            case PropertySignatureSyntax property:
                                members.Add(property.Name.Value);
                                break;
                            case MethodSignatureSyntax method:
                                members.Add(method.Name.Value);
                                break;
                        }
                    }
                }

                _unloadedInterfaceMembers[key] = members;
            }

            if (members is not null && members.Contains(propertyName))
            {
                return true;
            }
        }

        return false;
    }

    public bool TryGetValue(string name, out ValueSymbol symbol)
    {
        ThrowIfInParallelReadOnlyCheck();
        var loadedCountBefore = _loadedFileNames.Count;
        var query = BeginLibraryQuery(LibraryQueryKind.Value, name);
        try
        {
            EnsureCandidatesLoaded(name);
            MergeLoadedInterfaces(name);
            if (_mergedNamespaceValues.TryGetValue(name, out symbol!))
            {
                return true;
            }

            ValueSymbol? firstValue = null;
            List<ValueSymbol>? namespaceValues = null;
            foreach (var library in GetLoadedLibrariesInGoPriorityOrder())
            {
                if (!library.Model.Values.TryGetValue(name, out var candidate))
                {
                    continue;
                }

                ResolveLoadedValue(library.Checker, candidate);
                if (firstValue is null)
                {
                    firstValue = candidate;
                    if (!ValueSymbol.IsNamespaceValueSymbol(candidate))
                    {
                        symbol = candidate;
                        return true;
                    }
                }

                if (ValueSymbol.IsNamespaceValueSymbol(candidate))
                {
                    (namespaceValues ??= []).Add(candidate);
                }
            }

            if (namespaceValues is { Count: > 0 })
            {
                symbol = MergeNamespaceValues(name, namespaceValues);
                _mergedNamespaceValues[name] = symbol;
                return true;
            }

            if (firstValue is not null)
            {
                symbol = firstValue;
                return true;
            }

            if (_programValues.TryGetValue(name, out symbol!))
            {
                return true;
            }

            symbol = null!;
            return false;
        }
        finally
        {
            CompleteLibraryQuery(query.Key, name, loadedCountBefore, query.Event);
        }
    }

    private static void ResolveLoadedValue(Checker checker, ValueSymbol symbol)
    {
        // Resolving a value can pull in additional library files (for example
        // `Int8Array` -> `Int8ArrayConstructor` -> es2017.typedarrays). Loading those
        // files invalidates the resolved value caches, so keep resolving until the
        // value's type has been produced against the complete set of candidates.
        var attempts = 0;
        while (!symbol.IsTypeResolved && attempts++ < 16)
        {
            checker.ResolveValueSymbolType(symbol, topLevel: false);
        }
    }

    private static ValueSymbol MergeNamespaceValues(string name, IReadOnlyList<ValueSymbol> values)
    {
        var first = values[0];
        if (values.Count == 1 && !first.HasMergedNamespaces)
        {
            return first;
        }

        // Reuse ValueSymbol's namespace merge projection without mutating any model-owned
        // symbol. Each source namespace already owns its declaration-bound ObjectType.
        var merged = new ValueSymbol(name, first.Span)
        {
            Type = first.Type,
            IsTypeResolved = true,
        };
        foreach (var namespaceValue in values)
        {
            foreach (var pending in namespaceValue.MergedNamespaceValues)
            {
                merged.AddMergedNamespaceValue(pending);
            }

            if (!ReferenceEquals(namespaceValue, first))
            {
                merged.AddMergedNamespaceValue(namespaceValue);
            }
        }

        merged.Type = merged.ApplyMergedNamespaces(merged.Type);
        return merged;
    }

    private void MergeLoadedInterfaces(string name)
    {
        if (_mergedTypes.ContainsKey(name))
        {
            return;
        }

        var matches = new List<(InterfaceSymbol Symbol, TypeResolver Resolver)>();
        foreach (var library in GetLoadedLibrariesInGoPriorityOrder())
        {
            if (library.Model.Types.TryGetValue(name, out var candidate) && candidate is InterfaceSymbol interfaceSymbol)
            {
                matches.Add((interfaceSymbol, library.Checker.Resolver));
            }
        }

        var libraryMatchCount = matches.Count;
        if (_programTypes.TryGetValue(name, out var programTypes))
        {
            foreach (var programType in programTypes)
            {
                if (programType is InterfaceSymbol programInterface &&
                    !matches.Any(match => ReferenceEquals(match.Symbol.Declaration, programInterface.Declaration)))
                {
                    matches.Add((programInterface, programInterface.Resolver));
                }
            }
        }

        if (matches.Count == 0)
        {
            return;
        }

        if (matches.Count > 1)
        {
            var canonicalMatches = libraryMatchCount > 0
                ? matches.Take(libraryMatchCount).ToArray()
                : matches.ToArray();
            if (MergeInterfaceSymbols(canonicalMatches, matches) is { } merged)
            {
                _mergedTypes[name] = merged;
                return;
            }
        }

        _mergedTypes[name] = matches[0].Symbol;
    }

    private static InterfaceSymbol? MergeInterfaceSymbols(
        IReadOnlyList<(InterfaceSymbol Symbol, TypeResolver Resolver)> canonicalMatches,
        IReadOnlyList<(InterfaceSymbol Symbol, TypeResolver Resolver)> allMatches)
    {
        if (canonicalMatches.Count == 0 || allMatches.Count == 0)
        {
            return null;
        }

        // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a,
        // internal/checker/checker.go areTypeParametersIdentical accepts an augmentation
        // whose arity lies between the canonical declaration's required and maximum arity.
        // For example, @types/node augments BigInt64Array without type parameters while the
        // library's canonical declaration has one optional TArrayBuffer parameter.
        var parameterDeclaration = canonicalMatches
            .Select(static match => match.Symbol.Declaration)
            .OrderByDescending(static declaration => declaration.TypeParameters.Count)
            .ThenByDescending(static declaration => declaration.TypeParameters.Count(static parameter => parameter.Default is not null))
            .ThenByDescending(static declaration => declaration.TypeParameters.Count(static parameter => parameter.Constraint is not null))
            .First();
        var maximumTypeParameterCount = parameterDeclaration.TypeParameters.Count;
        var minimumTypeArgumentCount = GetMinTypeArgumentCount(parameterDeclaration.TypeParameters);
        foreach (var match in allMatches)
        {
            var count = match.Symbol.Declaration.TypeParameters.Count;
            if (count < minimumTypeArgumentCount || count > maximumTypeParameterCount)
            {
                return null;
            }
        }

        // Keep each merged declaration paired with its original resolver. Global DOM/node
        // augmentations frequently reference module-local aliases (for example @types/node's
        // EventTarget extends __EventTarget); flattening them into one resolver loses that
        // lexical module scope.
        var declarations = new List<(InterfaceDeclarationSyntax Declaration, TypeResolver Resolver)>();
        foreach (var match in allMatches)
        {
            foreach (var merged in match.Symbol.AllDeclarations)
            {
                if (!declarations.Any(existing => ReferenceEquals(existing.Declaration, merged.Declaration)))
                {
                    declarations.Add(merged);
                }
            }
        }

        var baseIndex = declarations.FindIndex(item => ReferenceEquals(item.Declaration, parameterDeclaration));
        if (baseIndex < 0)
        {
            baseIndex = 0;
        }

        var baseMatch = declarations[baseIndex];
        var mergedSymbol = new InterfaceSymbol(baseMatch.Declaration, baseMatch.Resolver);
        for (var i = 0; i < declarations.Count; i++)
        {
            if (i == baseIndex)
            {
                continue;
            }

            mergedSymbol.AddMergedDeclaration(declarations[i].Declaration, declarations[i].Resolver);
        }

        return mergedSymbol;
    }

    private static int GetMinTypeArgumentCount(IReadOnlyList<TypeParameterSyntax> typeParameters)
    {
        var minimum = 0;
        for (var i = 0; i < typeParameters.Count; i++)
        {
            if (typeParameters[i].Default is null)
            {
                minimum = i + 1;
            }
        }

        return minimum;
    }

    private static void MergeNamespaceScope(NamespaceScope target, NamespaceScope source)
    {
        foreach (var pair in source.Types)
        {
            if (target.Types.TryGetValue(pair.Key, out var existing) && !ReferenceEquals(existing, pair.Value))
            {
                target.Types[pair.Key] = MergeNamespaceTypeSymbols(existing, pair.Value);
            }
            else
            {
                target.Types.TryAdd(pair.Key, pair.Value);
            }
        }

        foreach (var pair in source.ExportedTypes)
        {
            if (target.ExportedTypes.TryGetValue(pair.Key, out var existing) && !ReferenceEquals(existing, pair.Value))
            {
                target.ExportedTypes[pair.Key] = MergeNamespaceTypeSymbols(existing, pair.Value);
            }
            else
            {
                target.ExportedTypes.TryAdd(pair.Key, pair.Value);
            }
        }

        foreach (var pair in source.Values)
        {
            if (target.Values.TryGetValue(pair.Key, out var existing) && !ReferenceEquals(existing, pair.Value))
            {
                target.Values[pair.Key] = MergeNamespaceValueSymbols(pair.Key, existing, pair.Value);
            }
            else
            {
                target.Values.TryAdd(pair.Key, pair.Value);
            }
        }

        foreach (var pair in source.ExportedValues)
        {
            if (target.ExportedValues.TryGetValue(pair.Key, out var existing) && !ReferenceEquals(existing, pair.Value))
            {
                target.ExportedValues[pair.Key] = MergeNamespaceValueSymbols(pair.Key, existing, pair.Value);
            }
            else
            {
                target.ExportedValues.TryAdd(pair.Key, pair.Value);
            }
        }

        foreach (var pair in source.NamespaceValueDeclarations)
        {
            target.NamespaceValueDeclarations.TryAdd(pair.Key, pair.Value);
        }

        target.ExportedNamespaces.UnionWith(source.ExportedNamespaces);
        foreach (var pair in source.Namespaces)
        {
            if (!target.Namespaces.TryGetValue(pair.Key, out var nestedTarget))
            {
                nestedTarget = new NamespaceScope(pair.Key) { Parent = target };
                target.Namespaces[pair.Key] = nestedTarget;
            }

            MergeNamespaceScope(nestedTarget, pair.Value);
        }
    }

    private static TypeSymbol MergeNamespaceTypeSymbols(TypeSymbol existing, TypeSymbol incoming)
    {
        if (existing is InterfaceSymbol existingInterface && incoming is InterfaceSymbol incomingInterface)
        {
            var matches = new[]
            {
                (existingInterface, existingInterface.Resolver),
                (incomingInterface, incomingInterface.Resolver),
            };
            return MergeInterfaceSymbols(matches, matches) ?? existingInterface;
        }

        return existing;
    }

    private static ValueSymbol MergeNamespaceValueSymbols(string name, ValueSymbol existing, ValueSymbol incoming)
    {
        if (ValueSymbol.IsNamespaceValueSymbol(existing) && ValueSymbol.IsNamespaceValueSymbol(incoming))
        {
            return MergeNamespaceValues(name, [existing, incoming]);
        }

        return existing;
    }

    private void EnsureCandidatesLoaded(string name)
    {
        CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
        if (_searchedNames.Contains(name))
        {
            return;
        }

        var plan = GetPlan();
        if (!plan.DeclarationIndex.TryGetValue(name, out var candidates))
        {
            _searchedNames.Add(name);
            return;
        }

        foreach (var fileName in candidates)
        {
            CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
            LoadLibraryFile(fileName);
        }

        _searchedNames.Add(name);
    }

    private void LoadLibraryFile(string fileName)
    {
        CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
        if (_loaded.ContainsKey(fileName))
        {
            return;
        }

        var text = GetText(fileName);
        var source = SourceText.FromString(text, $"<bundled>/{fileName}");
        var diagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(source, diagnostics);
        CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
        if (diagnostics.HasErrors)
        {
            return;
        }

        var previousLibraryFile = _currentLibraryFile;
        _currentLibraryFile = fileName;
        try
        {
            var checker = new Checker(syntax, diagnostics, this);
            SemanticModel model;
            using (CompilationFileSystem.UseBundledLibrarySemanticCheck())
            {
                model = checker.Check();
            }
            CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
            _loaded[fileName] = new ParsedLibrary(checker, model);
            _loadedFileNames.Add(fileName);
            _goPriorityOrderedLoaded = null;
            if (previousLibraryFile is not null)
            {
                if (!_libraryFileDependencies.TryGetValue(previousLibraryFile, out var dependencies))
                {
                    dependencies = [];
                    _libraryFileDependencies.Add(previousLibraryFile, dependencies);
                }

                if (!dependencies.Contains(fileName, StringComparer.OrdinalIgnoreCase))
                {
                    dependencies.Add(fileName);
                }
            }
            InvalidateLoadedCaches(model);
        }
        finally
        {
            _currentLibraryFile = previousLibraryFile;
        }
    }

    private sealed class ModuleScope(BundledLibraryLoader owner, string? previous) : IDisposable
    {
        private BundledLibraryLoader? _owner = owner;

        public void Dispose()
        {
            var current = Interlocked.Exchange(ref _owner, null);
            if (current is not null)
            {
                current._currentModulePath = previous;
            }
        }
    }

    private void InvalidateLoadedCaches(SemanticModel newlyLoadedModel)
    {
        _mergedNamespaceScopes.Clear();
        _mergedNamespaceValues.Clear();

        // Only interfaces declared by the newly loaded file can change merge results. Keeping
        // unrelated merged symbols intact avoids re-creating a merged declaration while its own
        // members are still being resolved (for example Array/Promise self references).
        foreach (var type in newlyLoadedModel.Types.Values)
        {
            if (type is InterfaceSymbol)
            {
                _mergedTypes.Remove(type.Name);
            }
        }

        // A newly loaded augmentation can change the resolved type of an already resolved value
        // symbol (for example ErrorConstructor gaining constructor overloads). Resetting the
        // flags lets the next lookup resolve against the merged declarations.
        foreach (var library in _loaded.Values)
        {
            foreach (var value in library.Model.Values.Values)
            {
                if (value.IsTypeResolved)
                {
                    value.IsTypeResolved = false;
                    value.Type = PrimitiveType.Any;
                }
            }
        }
    }

    private BundledLibraryCatalog.LibraryPlan GetPlan()
    {
        CompilationFileSystem.CheckCancellation(CompilationCheckpoint.BundledLibraryLoad);
        if (_plan is not null)
        {
            return _plan;
        }

        if (options.NoLib)
        {
            var empty = Interlocked.CompareExchange(
                ref _plan,
                BundledLibraryCatalog.LibraryPlan.Empty,
                comparand: null);
            return empty ?? BundledLibraryCatalog.LibraryPlan.Empty;
        }

        var directiveRoots = _additionalLibs
            .Select(static name => TryResolveReferenceLibrary(name, out var fileName) ? fileName : null)
            .OfType<string>();
        var roots = options.HasExplicitLib
            ? options.Lib.Select(NormalizeLibraryName).Concat(directiveRoots).ToArray()
            : new[] { GetDefaultLibraryName(options.Target) }.Concat(directiveRoots).ToArray();
        var plan = _catalog.GetPlan(roots);
        var existing = Interlocked.CompareExchange(ref _plan, plan, comparand: null);
        return existing ?? plan;
    }

    private ParsedLibrary[] GetLoadedLibrariesInGoPriorityOrder()
    {
        if (_loaded.Count == 0)
        {
            return [];
        }

        if (_goPriorityOrderedLoaded is not null)
        {
            return _goPriorityOrderedLoaded;
        }

        // Semantic interface/namespace/value merging follows the pinned Go global lib priority,
        // not the module-triggered lazy load order or the reference-closure BFS. LoadedFileNames
        // still reports the real physical load order.
        _goPriorityOrderedLoaded = _loaded
            .OrderBy(pair => GetGoLibraryPriority(pair.Key))
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => pair.Value)
            .ToArray();
        return _goPriorityOrderedLoaded;
    }

    private static int GetGoLibraryPriority(string fileName)
    {
        var normalized = fileName.Replace('\\', '/').ToLowerInvariant();
        var slash = normalized.LastIndexOf('/');
        var baseName = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        if (baseName is "lib.d.ts" or "lib.es6.d.ts")
        {
            return 0;
        }

        const string prefix = "lib.";
        const string suffix = ".d.ts";
        if (baseName.StartsWith(prefix, StringComparison.Ordinal) &&
            baseName.EndsWith(suffix, StringComparison.Ordinal))
        {
            var key = baseName[prefix.Length..^suffix.Length];
            if (GoLibraryPriorityRanks.TryGetValue(key, out var rank))
            {
                return rank + 1;
            }
        }

        return GoLibraryPriorityKeys.Length + 2;
    }

    private string GetText(string fileName)
    {
        var plan = GetPlan();
        if (plan.Texts.TryGetValue(fileName, out var text))
        {
            return text;
        }

        return _catalog.GetFile(fileName).Text;
    }

    private static string NormalizeLibraryName(string name)
    {
        var normalized = name.Trim().Replace('\\', '/').ToLowerInvariant();
        var slash = normalized.LastIndexOf('/');
        if (slash >= 0)
        {
            normalized = normalized[(slash + 1)..];
        }

        if (normalized.StartsWith("lib.", StringComparison.Ordinal))
        {
            return normalized.EndsWith(".d.ts", StringComparison.Ordinal) ? normalized : normalized + ".d.ts";
        }

        return $"lib.{normalized}.d.ts";
    }

    internal static bool TryResolveReferenceLibrary(string name, out string fileName)
    {
        // Provenance: pinned typescript-go internal/tsoptions/enummaps.go GetLibFileName.
        // Only an exact LibMap key or an exact mapped .d.ts filename is accepted after
        // ToFileNameLowerCase; paths and missing extensions are not invented.
        var normalized = name.ToLowerInvariant();
        if (ReferenceLibraryFileNames.Contains(normalized))
        {
            fileName = normalized;
            return true;
        }

        return ReferenceLibraryMap.TryGetValue(normalized, out fileName!);
    }

    internal static bool IsReferenceLibraryKey(string name) =>
        ReferenceLibraryMap.ContainsKey(name.ToLowerInvariant());

    internal static string GetReferenceLibrarySpellingSuggestion(string name)
    {
        // Provenance: pinned typescript-go internal/core/core.go GetSpellingSuggestionForStrings.
        var runeName = name.EnumerateRunes().ToArray();
        var maximumLengthDifference = Math.Max(2, (int)(runeName.Length * 0.34));
        var bestDistance = Math.Floor(runeName.Length * 0.4) + 0.9;
        string? bestCandidate = null;
        foreach (var candidate in ReferenceLibraryKeys)
        {
            if (string.Equals(candidate, name, StringComparison.Ordinal))
            {
                continue;
            }

            var candidateRunes = candidate.EnumerateRunes().ToArray();
            var maximumLength = Math.Max(candidateRunes.Length, runeName.Length);
            var minimumLength = Math.Min(candidateRunes.Length, runeName.Length);
            if (candidateRunes.Length < 3 &&
                !string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (maximumLength - minimumLength > maximumLengthDifference)
            {
                continue;
            }

            var distance = LevenshteinDistance(runeName, candidateRunes);
            if (distance < bestDistance ||
                distance == bestDistance &&
                (bestCandidate is null || string.CompareOrdinal(candidate, bestCandidate) < 0))
            {
                bestDistance = distance;
                bestCandidate = candidate;
            }
        }

        return bestCandidate ?? string.Empty;
    }

    private static int LevenshteinDistance(Rune[] left, Rune[] right)
    {
        var previous = new int[right.Length + 1];
        var current = new int[right.Length + 1];
        for (var j = 0; j <= right.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= left.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= right.Length; j++)
            {
                var cost = left[i - 1] == right[j - 1] ? 0 : 1;
                current[j] = Math.Min(
                    Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[right.Length];
    }

    private static FrozenDictionary<string, string> BuildReferenceLibraryMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var fileName in BundledLibs.Names)
        {
            if (fileName == "lib.d.ts" ||
                !fileName.StartsWith("lib.", StringComparison.Ordinal) ||
                !fileName.EndsWith(".d.ts", StringComparison.Ordinal) ||
                fileName.EndsWith(".full.d.ts", StringComparison.Ordinal))
            {
                continue;
            }

            map[fileName[4..^5]] = fileName;
        }

        map["es6"] = "lib.es2015.d.ts";
        map["es7"] = "lib.es2016.d.ts";
        map["esnext.asynciterable"] = "lib.es2018.asynciterable.d.ts";
        map["esnext.symbol"] = "lib.es2019.symbol.d.ts";
        map["esnext.bigint"] = "lib.es2020.bigint.d.ts";
        map["esnext.weakref"] = "lib.es2021.weakref.d.ts";
        map["esnext.object"] = "lib.es2024.object.d.ts";
        map["esnext.regexp"] = "lib.es2024.regexp.d.ts";
        map["esnext.string"] = "lib.es2024.string.d.ts";
        map["esnext.float16"] = "lib.es2025.float16.d.ts";
        map["esnext.iterator"] = "lib.es2025.iterator.d.ts";
        map["esnext.promise"] = "lib.es2025.promise.d.ts";
        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static string GetDefaultLibraryName(string target)
    {
        var normalized = target.Trim().ToLowerInvariant();
        var candidate = normalized switch
        {
            "es5" => "lib.d.ts",
            "es6" or "es2015" => "lib.es2015.full.d.ts",
            "es2016" or "es2017" or "es2018" or "es2019" or "es2020" or "es2021" or "es2022" or "es2023" or "es2024" or "es2025" => $"lib.{normalized}.full.d.ts",
            "esnext" => "lib.esnext.full.d.ts",
            _ => "lib.d.ts",
        };

        return BundledLibs.Contains(candidate) ? candidate : "lib.d.ts";
    }

    private sealed record ParsedLibrary(Checker Checker, SemanticModel Model);
}
