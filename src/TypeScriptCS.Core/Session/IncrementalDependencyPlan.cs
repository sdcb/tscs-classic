using System.Collections.ObjectModel;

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
        IEnumerable<IncrementalInvalidationReasonCount> invalidationReasons)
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
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        cancellationToken.ThrowIfCancellationRequested();
        return Plan(previous.Observation, next.Observation, cancellationToken);
    }

    internal static IncrementalReusePlan Plan(
        SnapshotObservation previous,
        SnapshotObservation next,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        cancellationToken.ThrowIfCancellationRequested();

        var diff = SnapshotDiff.Compute(previous, next);
        var previousGraph = BuildGraph(previous);
        var nextGraph = BuildGraph(next);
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

        var globalModulePaths = CollectGlobalAffectingModules(previous, next);
        AddFallback(IncrementalFallbackReason.GlobalScope, globalModulePaths.Count);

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
                    if (nextGraph.Graph.ContainsModule(change.Path))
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
            invalidationReasons);
        return new IncrementalReusePlan(
            decision,
            nextGraph.Graph,
            directlyChangedPaths,
            invalidatedPaths.OrderBy(static path => path, StringComparer.Ordinal),
            reusablePaths.OrderBy(static path => path, StringComparer.Ordinal),
            diagnostics);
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

    private static GraphBuildResult BuildGraph(SnapshotObservation observation)
    {
        var malformedCount = 0;
        var unresolvedCount = 0;
        var dynamicImportCount = 0;
        var referenceDirectiveCount = 0;
        var nodes = new Dictionary<string, string>(PathComparer);
        var modulePaths = new List<string>();
        foreach (var path in observation.Graph.ModulePaths)
        {
            if (string.IsNullOrWhiteSpace(path) || !nodes.TryAdd(path, path))
            {
                malformedCount++;
                continue;
            }

            modulePaths.Add(path);
        }

        var observedModulePaths = new HashSet<string>(PathComparer);
        var edges = new List<IncrementalDependencyEdge>();
        foreach (var module in observation.Graph.Modules)
        {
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

                if (string.IsNullOrWhiteSpace(edge.ResolvedPath) ||
                    !nodes.TryGetValue(edge.ResolvedPath, out var dependencyPath))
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
                if (string.IsNullOrWhiteSpace(reference.ResolvedPath) ||
                    !nodes.TryGetValue(reference.ResolvedPath, out var dependencyPath))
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
