using System.Collections.ObjectModel;
using TypeScriptCS.Syntax;

namespace TypeScriptCS.Session;

/// <summary>
/// Decision for one immutable snapshot transition. NoChanges and Incremental are candidate
/// reuse decisions only; callers must still accept any produced diagnostics through the cold
/// compilation differential before exposing them.
/// </summary>
internal enum IncrementalReuseDecision
{
    NoChanges,
    Incremental,
    FullRebuild,
}

internal enum IncrementalDependencyEdgeKind
{
    ModuleEdge,
    ImportType,
    ReferenceType,
}

internal enum IncrementalFallbackReason
{
    ProjectIdentityChanged,
    GenerationNotAdvancing,
    ForceFullRebuild,
    IncompleteObservation,
    MalformedModuleGraph,
    ConfigurationChanged,
    PathMappingChanged,
    LibraryChanged,
    GlobalScope,
    ParseFailure,
    FileCreated,
    FileDeleted,
    ModuleAdded,
    ModuleRemoved,
    ModuleChanged,
    ModuleOrderChanged,
    QuerySurfaceChanged,
    ResolutionQueryChanged,
    EdgeChanged,
    NonModuleFileChanged,
    UnresolvedDependency,
    DynamicImport,
    ReferenceDirective,
    CycleDetected,
    UnclassifiedChange,
    EmptyModuleGraph,
}

internal enum IncrementalInvalidationReason
{
    ContentChanged,
    DependencyChanged,
}

internal sealed record IncrementalDependencyEdge(
    string OwnerPath,
    string DependencyPath,
    IncrementalDependencyEdgeKind Kind);

internal sealed record IncrementalFallbackReasonCount(
    IncrementalFallbackReason Reason,
    int Count);

internal sealed record IncrementalInvalidationReasonCount(
    IncrementalInvalidationReason Reason,
    int Count);

/// <summary>
/// Immutable dependency projection for one snapshot generation. All exposed collections and
/// lookups are copied and read-only; the graph never retains a CompilerProject, syntax node,
/// binder, checker, semantic model, diagnostic bag, or snapshot reference.
/// </summary>
internal sealed class IncrementalDependencyGraph
{
    private static readonly IReadOnlyList<string> EmptyPaths = Array.AsReadOnly(Array.Empty<string>());
    private readonly HashSet<string> _moduleSet;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _dependencies;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _dependents;

    internal IncrementalDependencyGraph(
        IEnumerable<string> modulePaths,
        IEnumerable<IncrementalDependencyEdge> edges,
        StringComparer pathComparer)
    {
        ArgumentNullException.ThrowIfNull(modulePaths);
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(pathComparer);

        var orderedPaths = modulePaths
            .Distinct(pathComparer)
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        var orderedEdges = edges
            .Distinct(new EdgeEqualityComparer(pathComparer))
            .OrderBy(static edge => edge, new EdgeOrderComparer())
            .ToArray();

        _moduleSet = new HashSet<string>(orderedPaths, pathComparer);
        var dependencies = new Dictionary<string, List<string>>(pathComparer);
        var dependents = new Dictionary<string, List<string>>(pathComparer);
        foreach (var path in orderedPaths)
        {
            dependencies[path] = [];
            dependents[path] = [];
        }

        foreach (var edge in orderedEdges)
        {
            if (!_moduleSet.Contains(edge.OwnerPath) || !_moduleSet.Contains(edge.DependencyPath))
            {
                continue;
            }

            dependencies[edge.OwnerPath].Add(edge.DependencyPath);
            dependents[edge.DependencyPath].Add(edge.OwnerPath);
        }

        ModulePaths = Array.AsReadOnly(orderedPaths);
        Edges = Array.AsReadOnly(orderedEdges);
        _dependencies = CopyLookup(dependencies, pathComparer);
        _dependents = CopyLookup(dependents, pathComparer);
    }

    internal IReadOnlyList<string> ModulePaths { get; }

    internal IReadOnlyList<IncrementalDependencyEdge> Edges { get; }

    internal bool ContainsModule(string path) => _moduleSet.Contains(path);

    internal IReadOnlyList<string> GetDependencies(string path) =>
        _dependencies.TryGetValue(path, out var values) ? values : EmptyPaths;

    internal IReadOnlyList<string> GetDependents(string path) =>
        _dependents.TryGetValue(path, out var values) ? values : EmptyPaths;

    internal IReadOnlyList<string> ExpandReverseDependencyClosure(IEnumerable<string> seeds)
    {
        ArgumentNullException.ThrowIfNull(seeds);
        var comparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var visited = new HashSet<string>(comparer);
        var queue = new Queue<string>();
        foreach (var seed in seeds)
        {
            if (!ContainsModule(seed) || !visited.Add(seed))
            {
                continue;
            }

            queue.Enqueue(seed);
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var owner in GetDependents(current))
            {
                if (visited.Add(owner))
                {
                    queue.Enqueue(owner);
                }
            }
        }

        return Array.AsReadOnly(visited.OrderBy(static path => path, StringComparer.Ordinal).ToArray());
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> CopyLookup(
        Dictionary<string, List<string>> source,
        StringComparer comparer)
    {
        var copy = new Dictionary<string, IReadOnlyList<string>>(comparer);
        foreach (var pair in source)
        {
            copy[pair.Key] = Array.AsReadOnly(pair.Value.ToArray());
        }

        return new ReadOnlyDictionary<string, IReadOnlyList<string>>(copy);
    }

    private sealed class EdgeEqualityComparer(StringComparer pathComparer) : IEqualityComparer<IncrementalDependencyEdge>
    {
        public bool Equals(IncrementalDependencyEdge? x, IncrementalDependencyEdge? y) =>
            x is not null &&
            y is not null &&
            x.Kind == y.Kind &&
            pathComparer.Equals(x.OwnerPath, y.OwnerPath) &&
            pathComparer.Equals(x.DependencyPath, y.DependencyPath);

        public int GetHashCode(IncrementalDependencyEdge obj) =>
            HashCode.Combine(
                obj.Kind,
                pathComparer.GetHashCode(obj.OwnerPath),
                pathComparer.GetHashCode(obj.DependencyPath));
    }

    private sealed class EdgeOrderComparer : IComparer<IncrementalDependencyEdge>
    {
        public int Compare(IncrementalDependencyEdge? x, IncrementalDependencyEdge? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            var comparison = string.CompareOrdinal(x.OwnerPath, y.OwnerPath);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = string.CompareOrdinal(x.DependencyPath, y.DependencyPath);
            return comparison != 0 ? comparison : x.Kind.CompareTo(y.Kind);
        }
    }
}

internal sealed class IncrementalReuseDiagnostics
{
    internal IncrementalReuseDiagnostics(
        long fromGeneration,
        long toGeneration,
        int moduleCount,
        int dependencyEdgeCount,
        int fileChangeCount,
        int createdFileCount,
        int deletedFileCount,
        int modifiedFileCount,
        int seedInvalidationCount,
        int propagatedInvalidationCount,
        int invalidatedModuleCount,
        int reusableModuleCount,
        int cycleResidualNodeCount,
        IEnumerable<IncrementalFallbackReasonCount> fallbackReasons,
        IEnumerable<IncrementalInvalidationReasonCount> invalidationReasons,
        string? fallbackDetail = null)
    {
        FromGeneration = fromGeneration;
        ToGeneration = toGeneration;
        ModuleCount = moduleCount;
        DependencyEdgeCount = dependencyEdgeCount;
        FileChangeCount = fileChangeCount;
        CreatedFileCount = createdFileCount;
        DeletedFileCount = deletedFileCount;
        ModifiedFileCount = modifiedFileCount;
        SeedInvalidationCount = seedInvalidationCount;
        PropagatedInvalidationCount = propagatedInvalidationCount;
        InvalidatedModuleCount = invalidatedModuleCount;
        ReusableModuleCount = reusableModuleCount;
        CycleResidualNodeCount = cycleResidualNodeCount;
        FallbackReasons = Array.AsReadOnly(fallbackReasons.ToArray());
        InvalidationReasons = Array.AsReadOnly(invalidationReasons.ToArray());
        FallbackDetail = fallbackDetail;
    }

    internal long FromGeneration { get; }

    internal long ToGeneration { get; }

    internal int ModuleCount { get; }

    internal int DependencyEdgeCount { get; }

    internal int FileChangeCount { get; }

    internal int CreatedFileCount { get; }

    internal int DeletedFileCount { get; }

    internal int ModifiedFileCount { get; }

    internal int SeedInvalidationCount { get; }

    internal int PropagatedInvalidationCount { get; }

    internal int InvalidatedModuleCount { get; }

    internal int ReusableModuleCount { get; }

    internal int CycleResidualNodeCount { get; }

    internal IReadOnlyList<IncrementalFallbackReasonCount> FallbackReasons { get; }

    internal IReadOnlyList<IncrementalInvalidationReasonCount> InvalidationReasons { get; }

    internal string? FallbackDetail { get; }

    internal int GetFallbackCount(IncrementalFallbackReason reason) => FindFallbackCount(reason);

    internal int GetInvalidationCount(IncrementalInvalidationReason reason) =>
        FindInvalidationCount(reason);

    internal bool HasFallback(IncrementalFallbackReason reason) => GetFallbackCount(reason) > 0;

    private int FindFallbackCount(IncrementalFallbackReason reason)
    {
        foreach (var item in FallbackReasons)
        {
            if (item.Reason == reason)
            {
                return item.Count;
            }
        }

        return 0;
    }

    private int FindInvalidationCount(IncrementalInvalidationReason reason)
    {
        foreach (var item in InvalidationReasons)
        {
            if (item.Reason == reason)
            {
                return item.Count;
            }
        }

        return 0;
    }
}

internal sealed class IncrementalReusePlan
{
    internal IncrementalReusePlan(
        IncrementalReuseDecision decision,
        IncrementalDependencyGraph graph,
        IEnumerable<string> directlyChangedModulePaths,
        IEnumerable<string> invalidatedModulePaths,
        IEnumerable<string> reusableModulePaths,
        IncrementalReuseDiagnostics diagnostics)
    {
        Decision = decision;
        Graph = graph;
        DirectlyChangedModulePaths = Array.AsReadOnly(directlyChangedModulePaths.ToArray());
        InvalidatedModulePaths = Array.AsReadOnly(invalidatedModulePaths.ToArray());
        ReusableModulePaths = Array.AsReadOnly(reusableModulePaths.ToArray());
        Diagnostics = diagnostics;
    }

    internal IncrementalReuseDecision Decision { get; }

    internal bool CanReuseDiagnostics => Decision != IncrementalReuseDecision.FullRebuild;

    internal bool RequiresFullRebuild => Decision == IncrementalReuseDecision.FullRebuild;

    internal IncrementalDependencyGraph Graph { get; }

    internal IReadOnlyList<string> DirectlyChangedModulePaths { get; }

    internal IReadOnlyList<string> InvalidatedModulePaths { get; }

    internal IReadOnlyList<string> ReusableModulePaths { get; }

    internal IncrementalReuseDiagnostics Diagnostics { get; }
}

/// <summary>
/// A pinned global closure is admitted only for explicit non-wildcard compiler <c>types</c>
/// resolution at session baseline. Declaration files and source-level ambient/global modules are
/// never skipped: they remain in every active compilation subset while their exact paths,
/// contents and directive graph stay stationary. Any closure change forces a full rebuild.
/// </summary>
internal static class IncrementalPinnedGlobalClosure
{
    internal static bool IsPinnedModule(SnapshotModuleObservation module) =>
        module.IsDeclarationFile ||
        module.IsTypeDirectiveFile ||
        module.IsGeneratedLibrary ||
        module.AffectsGlobalScope ||
        module.ReferencePaths.Count != 0 ||
        module.ReferenceLibraries.Count != 0;

    internal static bool IsPinnedDeclaration(SnapshotModuleObservation module) =>
        module.IsDeclarationFile ||
        module.IsTypeDirectiveFile ||
        module.IsGeneratedLibrary;

    internal static HashSet<string> CollectModulePaths(
        SnapshotObservation observation,
        StringComparer comparer)
    {
        var paths = new HashSet<string>(comparer);
        foreach (var module in observation.Graph.Modules)
        {
            if (IsPinnedModule(module))
            {
                paths.Add(module.Path);
            }
        }

        return paths;
    }

    internal static HashSet<string> CollectDeclarationPaths(
        SnapshotObservation observation,
        StringComparer comparer)
    {
        var paths = new HashSet<string>(comparer);
        foreach (var module in observation.Graph.Modules)
        {
            if (IsPinnedDeclaration(module))
            {
                paths.Add(module.Path);
            }
        }

        return paths;
    }

    internal static HashSet<string> CollectPinnedSourcePaths(
        SnapshotObservation observation,
        StringComparer comparer)
    {
        var paths = new HashSet<string>(comparer);
        foreach (var module in observation.Graph.Modules)
        {
            if (IsPinnedModule(module) && !IsPinnedDeclaration(module))
            {
                paths.Add(module.Path);
            }
        }

        return paths;
    }

    /// <summary>
    /// Collects exact bare ambient module specifiers declared by stationary script/global
    /// declaration files. Wildcard declarations and augmentation-shaped declarations inside
    /// external modules are deliberately excluded so unresolved source imports remain
    /// fail-closed unless the exact specifier is statically declared by the pinned script surface.
    /// </summary>
    internal static HashSet<string> CollectAmbientModuleSpecifiers(
        SnapshotObservation observation,
        IEnumerable<IncrementalParsedModule> parsedModules,
        StringComparer comparer)
    {
        var syntaxByPath = new Dictionary<string, SourceFileSyntax>(comparer);
        foreach (var parsed in parsedModules)
        {
            syntaxByPath[parsed.Path] = parsed.Syntax;
        }

        return CollectAmbientModuleSpecifiers(observation, syntaxByPath);
    }

    internal static HashSet<string> CollectAmbientModuleSpecifiers(
        SnapshotObservation observation,
        IEnumerable<SemanticIncrementalFileResult> files,
        StringComparer comparer)
    {
        var syntaxByPath = new Dictionary<string, SourceFileSyntax>(comparer);
        foreach (var file in files)
        {
            syntaxByPath[file.FilePath] = file.Syntax;
        }

        return CollectAmbientModuleSpecifiers(observation, syntaxByPath);
    }

    private static HashSet<string> CollectAmbientModuleSpecifiers(
        SnapshotObservation observation,
        IReadOnlyDictionary<string, SourceFileSyntax> syntaxByPath)
    {
        var specifiers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var module in observation.Graph.Modules)
        {
            if (!module.IsDeclarationFile ||
                module.IsExternalModule ||
                module.IsJsonFile ||
                module.IsGeneratedLibrary ||
                !syntaxByPath.TryGetValue(module.Path, out var syntax))
            {
                continue;
            }

            foreach (var statement in syntax.Statements)
            {
                if (statement is not ModuleDeclarationSyntax
                    {
                        Name: LiteralExpressionSyntax { Kind: SyntaxKind.StringLiteralExpression } literal,
                    })
                {
                    continue;
                }

                var specifier = literal.CookedValue;
                if (IsEligibleAmbientModuleSpecifier(specifier))
                {
                    specifiers.Add(specifier);
                }
            }
        }

        return specifiers;
    }

    internal static bool IsEligibleAmbientModuleSpecifier(string? specifier)
    {
        if (string.IsNullOrWhiteSpace(specifier) ||
            specifier.Contains('*', StringComparison.Ordinal) ||
            specifier.StartsWith(".", StringComparison.Ordinal) ||
            specifier.StartsWith("/", StringComparison.Ordinal) ||
            specifier.StartsWith("\\", StringComparison.Ordinal))
        {
            return false;
        }

        return specifier.Length < 2 || specifier[1] != ':';
    }

    /// <summary>
    /// Finds project source modules reachable from pinned declaration dependencies and from
    /// source-level ambient/global augmenters whose target surface is pinned or cannot be
    /// proven closed. Those modules are not part of ordinary skip selection, and any change
    /// to them must invalidate dependent ambient imports.
    /// </summary>
    internal static HashSet<string> CollectProjectDependencyClosure(
        SnapshotObservation observation,
        IncrementalDependencyGraph projectGraph,
        StringComparer comparer)
    {
        var declarationPaths = CollectDeclarationPaths(observation, comparer);
        var declarationClosure = new HashSet<string>(comparer);
        var declarationQueue = new Queue<string>();

        void SeedDeclaration(string? resolvedPath)
        {
            if (!string.IsNullOrWhiteSpace(resolvedPath) &&
                projectGraph.ContainsModule(resolvedPath) &&
                declarationClosure.Add(resolvedPath))
            {
                declarationQueue.Enqueue(resolvedPath);
            }
        }

        foreach (var module in observation.Graph.Modules)
        {
            if (!module.IsDeclarationFile)
            {
                continue;
            }

            foreach (var edge in module.Edges)
            {
                SeedDeclaration(edge.ResolvedPath);
            }

            foreach (var reference in module.ImportTypeReferences)
            {
                SeedDeclaration(reference.ResolvedPath);
            }
        }

        while (declarationQueue.Count != 0)
        {
            foreach (var dependency in projectGraph.GetDependencies(declarationQueue.Dequeue()))
            {
                if (declarationClosure.Add(dependency))
                {
                    declarationQueue.Enqueue(dependency);
                }
            }
        }

        var closure = new HashSet<string>(declarationClosure, comparer);
        var queue = new Queue<string>();

        void SeedSupport(string? resolvedPath)
        {
            if (!string.IsNullOrWhiteSpace(resolvedPath) &&
                projectGraph.ContainsModule(resolvedPath) &&
                closure.Add(resolvedPath))
            {
                queue.Enqueue(resolvedPath);
            }
        }

        foreach (var module in observation.Graph.Modules)
        {
            if (!IsPinnedModule(module) || module.IsDeclarationFile)
            {
                continue;
            }

            var targetsPinnedSurface = module.Edges.Any(edge =>
                string.Equals(edge.Kind, "module-augmentation", StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(edge.ResolvedPath) &&
                (declarationPaths.Contains(edge.ResolvedPath) ||
                 declarationClosure.Contains(edge.ResolvedPath)));
            if (!module.HasGlobalAugmentation &&
                !module.HasUnresolvedModuleAugmentation &&
                !targetsPinnedSurface)
            {
                continue;
            }

            foreach (var edge in module.Edges)
            {
                SeedSupport(edge.ResolvedPath);
            }

            foreach (var reference in module.ImportTypeReferences)
            {
                SeedSupport(reference.ResolvedPath);
            }

            if (projectGraph.ContainsModule(module.Path))
            {
                foreach (var dependency in projectGraph.GetDependencies(module.Path))
                {
                    SeedSupport(dependency);
                }
            }
        }

        while (queue.Count != 0)
        {
            foreach (var dependency in projectGraph.GetDependencies(queue.Dequeue()))
            {
                if (closure.Add(dependency))
                {
                    queue.Enqueue(dependency);
                }
            }
        }

        return closure;
    }

    internal static bool IsStationary(
        SnapshotObservation previous,
        SnapshotObservation next,
        SnapshotDiffResult diff,
        StringComparer comparer)
    {
        var previousPaths = CollectModulePaths(previous, comparer);
        var nextPaths = CollectModulePaths(next, comparer);
        if (previousPaths.Count == 0 && nextPaths.Count == 0)
        {
            return true;
        }

        if (!previousPaths.SetEquals(nextPaths) ||
            !SequenceEqualOrdinal(previous.Config.TypeDirectiveFiles, next.Config.TypeDirectiveFiles) ||
            !SequenceEqualOrdinal(previous.Libraries.ReferencedLibraries, next.Libraries.ReferencedLibraries) ||
            !ExplicitDeclarationsEqual(previous.Libraries.ExplicitDeclarationFiles, next.Libraries.ExplicitDeclarationFiles, comparer))
        {
            return false;
        }

        foreach (var change in diff.FileChanges)
        {
            if (previousPaths.Contains(change.Path))
            {
                return false;
            }
        }

        foreach (var path in diff.AddedModulePaths.Concat(diff.RemovedModulePaths).Concat(diff.ChangedModules))
        {
            if (previousPaths.Contains(path) || nextPaths.Contains(path))
            {
                return false;
            }
        }

        foreach (var edgeChange in diff.EdgeChanges)
        {
            if (previousPaths.Contains(edgeChange.OwnerPath) || nextPaths.Contains(edgeChange.OwnerPath))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ExplicitDeclarationsEqual(
        IReadOnlyList<SnapshotConfigFileObservation> previous,
        IReadOnlyList<SnapshotConfigFileObservation> next,
        StringComparer comparer)
    {
        if (previous.Count != next.Count)
        {
            return false;
        }

        for (var index = 0; index < previous.Count; index++)
        {
            if (!comparer.Equals(previous[index].Path, next[index].Path) ||
                !string.Equals(previous[index].ContentVersion, next[index].ContentVersion, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SequenceEqualOrdinal(IReadOnlyList<string> previous, IReadOnlyList<string> next)
    {
        if (previous.Count != next.Count)
        {
            return false;
        }

        for (var index = 0; index < previous.Count; index++)
        {
            if (!string.Equals(previous[index], next[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Pure, fail-closed planner over two immutable snapshot observations. It projects resolved
/// module, import-type, and reference-type dependencies into a reverse graph, computes the
/// transitive importer closure of changed modules, and returns full-rebuild reasons for every
/// input shape the current semantic layer cannot prove safe.
/// </summary>
internal static class IncrementalReusePlanner
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    internal static IncrementalReusePlan Plan(
        ProjectSnapshot previous,
        ProjectSnapshot next,
        CancellationToken cancellationToken = default,
        IReadOnlySet<string>? pinnedAmbientModuleSpecifiers = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        cancellationToken.ThrowIfCancellationRequested();
        return Plan(
            previous.Observation,
            next.Observation,
            cancellationToken,
            pinnedAmbientModuleSpecifiers);
    }

    internal static IncrementalReusePlan Plan(
        SnapshotObservation previous,
        SnapshotObservation next,
        CancellationToken cancellationToken = default,
        IReadOnlySet<string>? pinnedAmbientModuleSpecifiers = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        cancellationToken.ThrowIfCancellationRequested();

        var diff = SnapshotDiff.Compute(previous, next);
        var previousGraph = BuildGraph(previous, pinnedAmbientModuleSpecifiers);
        var nextGraph = BuildGraph(next, pinnedAmbientModuleSpecifiers);
        var pinnedGlobalClosureMode =
            previous.Config.TypeDirectiveFiles.Count != 0 ||
            next.Config.TypeDirectiveFiles.Count != 0;
        var pinnedGlobalPaths = pinnedGlobalClosureMode
            ? IncrementalPinnedGlobalClosure.CollectModulePaths(previous, PathComparer)
            : new HashSet<string>(PathComparer);
        var pinnedProjectDependencyPaths = new HashSet<string>(PathComparer);
        if (pinnedGlobalClosureMode)
        {
            var nextPinnedPaths = IncrementalPinnedGlobalClosure.CollectModulePaths(next, PathComparer);
            pinnedGlobalPaths.UnionWith(nextPinnedPaths);
            pinnedProjectDependencyPaths.UnionWith(
                IncrementalPinnedGlobalClosure.CollectProjectDependencyClosure(
                    previous,
                    previousGraph.Graph,
                    PathComparer));
            pinnedProjectDependencyPaths.UnionWith(
                IncrementalPinnedGlobalClosure.CollectProjectDependencyClosure(
                    next,
                    nextGraph.Graph,
                    PathComparer));
        }
        var fallbackCounts = new Dictionary<IncrementalFallbackReason, int>();

        void AddFallback(IncrementalFallbackReason reason, int count = 1)
        {
            if (count <= 0)
            {
                return;
            }

            fallbackCounts.TryGetValue(reason, out var existing);
            fallbackCounts[reason] = existing + count;
        }

        if (!ReferenceEquals(previous, next) && next.Generation <= previous.Generation)
        {
            AddFallback(IncrementalFallbackReason.GenerationNotAdvancing);
        }

        if (!PathComparer.Equals(previous.Config.ConfigPath, next.Config.ConfigPath) ||
            !PathComparer.Equals(previous.Config.ProjectDirectory, next.Config.ProjectDirectory))
        {
            AddFallback(IncrementalFallbackReason.ProjectIdentityChanged);
        }

        AddFallback(IncrementalFallbackReason.MalformedModuleGraph, previousGraph.MalformedCount);
        AddFallback(IncrementalFallbackReason.MalformedModuleGraph, nextGraph.MalformedCount);
        AddFallback(IncrementalFallbackReason.UnresolvedDependency, previousGraph.UnresolvedCount);
        AddFallback(IncrementalFallbackReason.UnresolvedDependency, nextGraph.UnresolvedCount);
        AddFallback(IncrementalFallbackReason.DynamicImport, previousGraph.DynamicImportCount);
        AddFallback(IncrementalFallbackReason.DynamicImport, nextGraph.DynamicImportCount);
        AddFallback(IncrementalFallbackReason.ReferenceDirective, previousGraph.ReferenceDirectiveCount);
        AddFallback(IncrementalFallbackReason.ReferenceDirective, nextGraph.ReferenceDirectiveCount);

        if (previous.Graph.ParseErrorModuleCount > 0)
        {
            AddFallback(IncrementalFallbackReason.ParseFailure, previous.Graph.ParseErrorModuleCount);
        }

        if (next.Graph.ParseErrorModuleCount > 0)
        {
            AddFallback(IncrementalFallbackReason.ParseFailure, next.Graph.ParseErrorModuleCount);
        }

        if (previousGraph.CycleResidualNodeCount > 0)
        {
            AddFallback(IncrementalFallbackReason.CycleDetected);
        }

        if (nextGraph.CycleResidualNodeCount > 0)
        {
            AddFallback(IncrementalFallbackReason.CycleDetected);
        }

        if (pinnedGlobalClosureMode)
        {
            if (!IncrementalPinnedGlobalClosure.IsStationary(previous, next, diff, PathComparer))
            {
                AddFallback(IncrementalFallbackReason.GlobalScope);
            }
        }
        else
        {
            var globalModulePaths = CollectGlobalAffectingModules(previous, next);
            AddFallback(IncrementalFallbackReason.GlobalScope, globalModulePaths.Count);
        }

        var seeds = new HashSet<string>(PathComparer);
        foreach (var reason in diff.Reasons)
        {
            switch (reason.Kind)
            {
                case SnapshotDiffReasonKind.ForceFullRebuild:
                    AddFallback(IncrementalFallbackReason.ForceFullRebuild);
                    break;
                case SnapshotDiffReasonKind.IncompleteObservation:
                    AddFallback(IncrementalFallbackReason.IncompleteObservation);
                    break;
                case SnapshotDiffReasonKind.ConfigChanged:
                    AddFallback(IncrementalFallbackReason.ConfigurationChanged);
                    break;
                case SnapshotDiffReasonKind.PathMappingChanged:
                    AddFallback(IncrementalFallbackReason.PathMappingChanged);
                    break;
                case SnapshotDiffReasonKind.LibraryChanged:
                    AddFallback(IncrementalFallbackReason.LibraryChanged);
                    break;
                case SnapshotDiffReasonKind.ModuleChanged:
                    AddFallback(IncrementalFallbackReason.ModuleChanged);
                    break;
                case SnapshotDiffReasonKind.ModuleOrderChanged:
                    AddFallback(IncrementalFallbackReason.ModuleOrderChanged);
                    break;
            }
        }

        foreach (var queryChange in diff.QueryChanges)
        {
            // A module's own ReadAllBytes content version is its file identity, already represented
            // by FileChanges. Every negative/discovery/package/enumeration query stays an
            // open-world resolution input and therefore fails closed.
            if (queryChange.QueryKind == SnapshotQueryKind.ReadAllBytes &&
                string.Equals(queryChange.ChangeKind, "ResultFlipped", StringComparison.Ordinal) &&
                (previousGraph.Graph.ContainsModule(queryChange.Path) ||
                 nextGraph.Graph.ContainsModule(queryChange.Path)))
            {
                continue;
            }

            if (queryChange.ChangeKind is "ResultFlipped" or "EnumerationChanged")
            {
                AddFallback(IncrementalFallbackReason.ResolutionQueryChanged);
            }
            else
            {
                AddFallback(IncrementalFallbackReason.QuerySurfaceChanged);
            }
        }

        var fileChangeCount = 0;
        var createdFileCount = 0;
        var deletedFileCount = 0;
        var modifiedFileCount = 0;
        foreach (var change in diff.FileChanges)
        {
            fileChangeCount++;
            switch (change.Kind)
            {
                case SnapshotFileChangeKind.Created:
                    createdFileCount++;
                    AddFallback(IncrementalFallbackReason.FileCreated);
                    break;
                case SnapshotFileChangeKind.Deleted:
                    deletedFileCount++;
                    AddFallback(IncrementalFallbackReason.FileDeleted);
                    break;
                case SnapshotFileChangeKind.Modified:
                    modifiedFileCount++;
                    if (pinnedGlobalClosureMode &&
                        (pinnedGlobalPaths.Contains(change.Path) ||
                         pinnedProjectDependencyPaths.Contains(change.Path)))
                    {
                        AddFallback(IncrementalFallbackReason.GlobalScope);
                    }
                    else if (nextGraph.Graph.ContainsModule(change.Path))
                    {
                        seeds.Add(change.Path);
                    }
                    else
                    {
                        AddFallback(IncrementalFallbackReason.NonModuleFileChanged);
                    }

                    break;
            }
        }

        AddFallback(IncrementalFallbackReason.ModuleAdded, diff.AddedModulePaths.Count);
        AddFallback(IncrementalFallbackReason.ModuleRemoved, diff.RemovedModulePaths.Count);

        foreach (var edgeChange in diff.EdgeChanges)
        {
            var ownerChanged = seeds.TryGetValue(edgeChange.OwnerPath, out var changedPath) &&
                PathComparer.Equals(changedPath, edgeChange.OwnerPath);
            if (!ownerChanged || !nextGraph.Graph.ContainsModule(edgeChange.OwnerPath))
            {
                AddFallback(IncrementalFallbackReason.EdgeChanged);
            }
        }

        if (!diff.IsNoOp && nextGraph.Graph.ModulePaths.Count == 0 && fallbackCounts.Count == 0)
        {
            AddFallback(IncrementalFallbackReason.EmptyModuleGraph);
        }

        if (!diff.IsNoOp && seeds.Count == 0 && fallbackCounts.Count == 0)
        {
            AddFallback(IncrementalFallbackReason.UnclassifiedChange);
        }

        var closure = nextGraph.Graph.ExpandReverseDependencyClosure(seeds);
        var closureSet = new HashSet<string>(closure, PathComparer);
        var directInvalidatedCount = closureSet.Count(path => seeds.Contains(path));
        var propagatedInvalidationCount = closure.Count - directInvalidatedCount;
        var hasFallback = fallbackCounts.Count != 0;
        var decision = hasFallback
            ? IncrementalReuseDecision.FullRebuild
            : diff.IsNoOp
                ? IncrementalReuseDecision.NoChanges
                : IncrementalReuseDecision.Incremental;

        var invalidatedPaths = hasFallback
            ? nextGraph.Graph.ModulePaths
            : decision == IncrementalReuseDecision.Incremental
                ? closure
                : Array.AsReadOnly(Array.Empty<string>());
        var invalidatedSet = new HashSet<string>(invalidatedPaths, PathComparer);
        var reusablePaths = decision == IncrementalReuseDecision.Incremental
            ? nextGraph.Graph.ModulePaths.Where(path => !invalidatedSet.Contains(path)).ToArray()
            : decision == IncrementalReuseDecision.NoChanges
                ? nextGraph.Graph.ModulePaths.ToArray()
                : Array.Empty<string>();
        var directlyChangedPaths = seeds
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        var fallbackReasons = fallbackCounts
            .Where(static pair => pair.Value > 0)
            .OrderBy(static pair => pair.Key)
            .Select(static pair => new IncrementalFallbackReasonCount(pair.Key, pair.Value))
            .ToArray();
        var invalidationReasons = new List<IncrementalInvalidationReasonCount>();
        if (directInvalidatedCount > 0)
        {
            invalidationReasons.Add(new IncrementalInvalidationReasonCount(
                IncrementalInvalidationReason.ContentChanged,
                directInvalidatedCount));
        }

        if (propagatedInvalidationCount > 0)
        {
            invalidationReasons.Add(new IncrementalInvalidationReasonCount(
                IncrementalInvalidationReason.DependencyChanged,
                propagatedInvalidationCount));
        }

        var fallbackDetail = BuildFallbackDetail(diff, fallbackReasons);
        var diagnostics = new IncrementalReuseDiagnostics(
            previous.Generation,
            next.Generation,
            nextGraph.Graph.ModulePaths.Count,
            nextGraph.Graph.Edges.Count,
            fileChangeCount,
            createdFileCount,
            deletedFileCount,
            modifiedFileCount,
            directInvalidatedCount,
            propagatedInvalidationCount,
            invalidatedPaths.Count,
            reusablePaths.Length,
            nextGraph.CycleResidualNodeCount,
            fallbackReasons,
            invalidationReasons,
            fallbackDetail);
        return new IncrementalReusePlan(
            decision,
            nextGraph.Graph,
            directlyChangedPaths,
            invalidatedPaths.OrderBy(static path => path, StringComparer.Ordinal),
            reusablePaths.OrderBy(static path => path, StringComparer.Ordinal),
            diagnostics);
    }

    private static string? BuildFallbackDetail(
        SnapshotDiffResult diff,
        IReadOnlyList<IncrementalFallbackReasonCount> fallbackReasons)
    {
        if (fallbackReasons.Count == 0)
        {
            return null;
        }

        var detail = "planner fallback: " + string.Join(
            ",",
            fallbackReasons.Select(static reason => reason.Reason + ":" + reason.Count));
        foreach (var query in diff.QueryChanges.Take(12))
        {
            detail += ";query=" + query.ChangeKind + ":" + query.QueryKind + ":" +
                query.Path + ":" + query.Detail;
        }

        return detail;
    }

    private static HashSet<string> CollectGlobalAffectingModules(
        SnapshotObservation previous,
        SnapshotObservation next)
    {
        var paths = new HashSet<string>(PathComparer);
        AddGlobalModules(previous, paths);
        AddGlobalModules(next, paths);
        foreach (var path in previous.Config.TypeDirectiveFiles)
        {
            paths.Add(path);
        }

        foreach (var path in next.Config.TypeDirectiveFiles)
        {
            paths.Add(path);
        }

        foreach (var file in previous.Libraries.ExplicitDeclarationFiles)
        {
            paths.Add(file.Path);
        }

        foreach (var file in next.Libraries.ExplicitDeclarationFiles)
        {
            paths.Add(file.Path);
        }

        return paths;
    }

    private static void AddGlobalModules(SnapshotObservation observation, HashSet<string> paths)
    {
        foreach (var module in observation.Graph.Modules)
        {
            if (module.AffectsGlobalScope ||
                module.IsDeclarationFile ||
                module.IsTypeDirectiveFile ||
                module.IsGeneratedLibrary ||
                !module.IsExternalModule ||
                module.ReferencePaths.Count != 0 ||
                module.ReferenceLibraries.Count != 0)
            {
                paths.Add(module.Path);
            }
        }
    }

    private static GraphBuildResult BuildGraph(
        SnapshotObservation observation,
        IReadOnlySet<string>? pinnedAmbientModuleSpecifiers)
    {
        var excludePinnedDeclarations = observation.Config.TypeDirectiveFiles.Count != 0;
        var malformedCount = 0;
        var unresolvedCount = 0;
        var dynamicImportCount = 0;
        var referenceDirectiveCount = 0;
        var allNodes = new HashSet<string>(PathComparer);
        foreach (var path in observation.Graph.ModulePaths)
        {
            if (string.IsNullOrWhiteSpace(path) || !allNodes.Add(path))
            {
                malformedCount++;
            }
        }

        var excludedPaths = excludePinnedDeclarations
            ? IncrementalPinnedGlobalClosure.CollectDeclarationPaths(observation, PathComparer)
            : new HashSet<string>(PathComparer);
        var nodes = new Dictionary<string, string>(PathComparer);
        var modulePaths = new List<string>();
        foreach (var path in observation.Graph.ModulePaths)
        {
            if (string.IsNullOrWhiteSpace(path) ||
                excludedPaths.Contains(path) ||
                !nodes.TryAdd(path, path))
            {
                continue;
            }

            modulePaths.Add(path);
        }

        var observedModulePaths = new HashSet<string>(PathComparer);
        var edges = new List<IncrementalDependencyEdge>();
        foreach (var module in observation.Graph.Modules)
        {
            if (excludedPaths.Contains(module.Path))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(module.Path) || !nodes.TryGetValue(module.Path, out var ownerPath))
            {
                malformedCount++;
                if (string.IsNullOrWhiteSpace(module.Path))
                {
                    continue;
                }

                ownerPath = module.Path;
                nodes[ownerPath] = ownerPath;
                modulePaths.Add(ownerPath);
            }

            if (!observedModulePaths.Add(ownerPath))
            {
                malformedCount++;
                continue;
            }

            referenceDirectiveCount += module.ReferencePaths.Count + module.ReferenceLibraries.Count;
            foreach (var edge in module.Edges)
            {
                if (string.Equals(edge.Kind, "dynamic-import", StringComparison.Ordinal))
                {
                    dynamicImportCount++;
                }

                if (excludePinnedDeclarations &&
                    !string.Equals(edge.Kind, "dynamic-import", StringComparison.Ordinal) &&
                    string.IsNullOrWhiteSpace(edge.ResolvedPath) &&
                    edge.Specifier.StartsWith("node:", StringComparison.Ordinal) &&
                    observation.Config.PathMapping.Types.Contains("node", StringComparer.Ordinal))
                {
                    // Node built-in specifiers are resolved through the stationary pinned
                    // declaration closure (for example @types/node ambient module declarations).
                    continue;
                }

                if (excludePinnedDeclarations &&
                    !string.Equals(edge.Kind, "dynamic-import", StringComparison.Ordinal) &&
                    string.IsNullOrWhiteSpace(edge.ResolvedPath) &&
                    pinnedAmbientModuleSpecifiers?.Contains(edge.Specifier) == true &&
                    IncrementalPinnedGlobalClosure.IsEligibleAmbientModuleSpecifier(edge.Specifier))
                {
                    // Exact bare specifiers declared by stationary script/global declarations
                    // are ambient leaves rather than unresolved project dependencies.
                    continue;
                }

                if (string.IsNullOrWhiteSpace(edge.ResolvedPath) ||
                    !allNodes.Contains(edge.ResolvedPath))
                {
                    unresolvedCount++;
                    continue;
                }

                if (excludedPaths.Contains(edge.ResolvedPath))
                {
                    // The pinned declaration closure is always present in the active
                    // compilation subset and is checked for exact content/closure identity.
                    continue;
                }

                if (!nodes.TryGetValue(edge.ResolvedPath, out var dependencyPath))
                {
                    unresolvedCount++;
                    continue;
                }

                edges.Add(new IncrementalDependencyEdge(
                    ownerPath,
                    dependencyPath,
                    IncrementalDependencyEdgeKind.ModuleEdge));
            }

            foreach (var reference in module.ImportTypeReferences)
            {
                if (excludePinnedDeclarations &&
                    string.IsNullOrWhiteSpace(reference.ResolvedPath) &&
                    reference.Specifier.StartsWith("node:", StringComparison.Ordinal) &&
                    observation.Config.PathMapping.Types.Contains("node", StringComparer.Ordinal))
                {
                    continue;
                }

                if (excludePinnedDeclarations &&
                    string.IsNullOrWhiteSpace(reference.ResolvedPath) &&
                    pinnedAmbientModuleSpecifiers?.Contains(reference.Specifier) == true &&
                    IncrementalPinnedGlobalClosure.IsEligibleAmbientModuleSpecifier(reference.Specifier))
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(reference.ResolvedPath) ||
                    !allNodes.Contains(reference.ResolvedPath))
                {
                    unresolvedCount++;
                    continue;
                }

                if (excludedPaths.Contains(reference.ResolvedPath))
                {
                    continue;
                }

                if (!nodes.TryGetValue(reference.ResolvedPath, out var dependencyPath))
                {
                    unresolvedCount++;
                    continue;
                }

                edges.Add(new IncrementalDependencyEdge(
                    ownerPath,
                    dependencyPath,
                    IncrementalDependencyEdgeKind.ImportType));
            }
        }

        foreach (var modulePath in nodes.Keys)
        {
            if (!observedModulePaths.Contains(modulePath))
            {
                malformedCount++;
            }
        }

        foreach (var edge in observation.Graph.ReferenceTypeEdges)
        {
            if (excludePinnedDeclarations &&
                excludedPaths.Contains(edge.OwnerPath) &&
                !string.IsNullOrWhiteSpace(edge.TargetPath) &&
                excludedPaths.Contains(edge.TargetPath) &&
                edge.DiagnosticCode == 0)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(edge.OwnerPath) ||
                !nodes.TryGetValue(edge.OwnerPath, out var ownerPath) ||
                string.IsNullOrWhiteSpace(edge.TargetPath) ||
                !nodes.TryGetValue(edge.TargetPath, out var dependencyPath))
            {
                unresolvedCount++;
                continue;
            }

            edges.Add(new IncrementalDependencyEdge(
                ownerPath,
                dependencyPath,
                IncrementalDependencyEdgeKind.ReferenceType));
        }

        var graph = new IncrementalDependencyGraph(modulePaths, edges, PathComparer);
        return new GraphBuildResult(
            graph,
            malformedCount,
            unresolvedCount,
            dynamicImportCount,
            referenceDirectiveCount,
            CountCycleResidualNodes(graph));
    }

    private static int CountCycleResidualNodes(IncrementalDependencyGraph graph)
    {
        var indegree = new Dictionary<string, int>(PathComparer);
        var outgoing = new Dictionary<string, List<string>>(PathComparer);
        foreach (var path in graph.ModulePaths)
        {
            indegree[path] = 0;
            outgoing[path] = [];
        }

        foreach (var edge in graph.Edges)
        {
            indegree[edge.DependencyPath]++;
            outgoing[edge.OwnerPath].Add(edge.DependencyPath);
        }

        var queue = new Queue<string>();
        foreach (var path in graph.ModulePaths)
        {
            if (indegree[path] == 0)
            {
                queue.Enqueue(path);
            }
        }

        var processed = 0;
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            processed++;
            foreach (var dependency in outgoing[current])
            {
                indegree[dependency]--;
                if (indegree[dependency] == 0)
                {
                    queue.Enqueue(dependency);
                }
            }
        }

        return graph.ModulePaths.Count - processed;
    }

    private sealed record GraphBuildResult(
        IncrementalDependencyGraph Graph,
        int MalformedCount,
        int UnresolvedCount,
        int DynamicImportCount,
        int ReferenceDirectiveCount,
        int CycleResidualNodeCount);
}
