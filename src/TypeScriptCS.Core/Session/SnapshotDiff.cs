using System.Globalization;

namespace TypeScriptCS.Session;

internal enum SnapshotDiffReasonKind
{
    ForceFullRebuild,
    IncompleteObservation,
    FileCreated,
    FileDeleted,
    FileContentChanged,
    ConfigChanged,
    PathMappingChanged,
    QueryResultFlipped,
    EnumerationChanged,
    QuerySurfaceChanged,
    ModuleAdded,
    ModuleRemoved,
    ModuleOrderChanged,
    ModuleChanged,
    EdgeChanged,
    ModuleGraphChanged,
    LibraryChanged,
}

internal sealed record SnapshotDiffReason(SnapshotDiffReasonKind Kind, string Path, string Detail);

internal enum SnapshotFileChangeKind
{
    Created,
    Deleted,
    Modified,
}

internal sealed record SnapshotFileChange(
    SnapshotFileChangeKind Kind,
    string Path,
    long? PreviousLength,
    long? NextLength,
    string? PreviousContentVersion,
    string? NextContentVersion,
    string Detail);

internal sealed record SnapshotFieldChange(string Field, string? Previous, string? Next);

internal sealed record SnapshotQueryChange(
    string ChangeKind,
    SnapshotQueryKind QueryKind,
    string Path,
    SnapshotQueryObservation? Previous,
    SnapshotQueryObservation? Next,
    string Detail);

internal sealed record SnapshotEdgeChange(
    string OwnerPath,
    string ChangeKind,
    string? Previous,
    string? Next);

internal sealed class SnapshotDiffResult
{
    public SnapshotDiffResult(
        long fromGeneration,
        long toGeneration,
        IEnumerable<SnapshotDiffReason> reasons,
        IEnumerable<SnapshotFileChange> fileChanges,
        IEnumerable<SnapshotFieldChange> configChanges,
        bool pathMappingChanged,
        IEnumerable<SnapshotQueryChange> queryChanges,
        IEnumerable<string> addedModulePaths,
        IEnumerable<string> removedModulePaths,
        IEnumerable<string> changedModules,
        bool moduleOrderChanged,
        IEnumerable<SnapshotEdgeChange> edgeChanges,
        bool libraryChanged)
    {
        FromGeneration = fromGeneration;
        ToGeneration = toGeneration;
        Reasons = SnapshotCollections.Copy(reasons);
        FileChanges = SnapshotCollections.Copy(fileChanges);
        ConfigChanges = SnapshotCollections.Copy(configChanges);
        PathMappingChanged = pathMappingChanged;
        QueryChanges = SnapshotCollections.Copy(queryChanges);
        AddedModulePaths = SnapshotCollections.Copy(addedModulePaths);
        RemovedModulePaths = SnapshotCollections.Copy(removedModulePaths);
        ChangedModules = SnapshotCollections.Copy(changedModules);
        ModuleOrderChanged = moduleOrderChanged;
        EdgeChanges = SnapshotCollections.Copy(edgeChanges);
        LibraryChanged = libraryChanged;
    }

    public long FromGeneration { get; }

    public long ToGeneration { get; }

    public bool IsNoOp => Reasons.Count == 0;

    public bool RequiresFullRebuild => !IsNoOp;

    public IReadOnlyList<SnapshotDiffReason> Reasons { get; }

    public IReadOnlyList<SnapshotFileChange> FileChanges { get; }

    public IReadOnlyList<SnapshotFieldChange> ConfigChanges { get; }

    public bool PathMappingChanged { get; }

    public IReadOnlyList<SnapshotQueryChange> QueryChanges { get; }

    public IReadOnlyList<string> AddedModulePaths { get; }

    public IReadOnlyList<string> RemovedModulePaths { get; }

    public IReadOnlyList<string> ChangedModules { get; }

    public bool ModuleOrderChanged { get; }

    public IReadOnlyList<SnapshotEdgeChange> EdgeChanges { get; }

    public bool LibraryChanged { get; }

    public bool HasReason(SnapshotDiffReasonKind kind) => Reasons.Any(reason => reason.Kind == kind);

    public bool HasPathReason(SnapshotDiffReasonKind kind, string path) =>
        Reasons.Any(reason => reason.Kind == kind &&
            string.Equals(reason.Path, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
}

internal static class SnapshotDiff
{
    public static SnapshotDiffResult Compute(SnapshotObservation previous, SnapshotObservation next)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var reasons = new List<SnapshotDiffReason>();
        var fileChanges = new List<SnapshotFileChange>();
        var configChanges = new List<SnapshotFieldChange>();
        var queryChanges = new List<SnapshotQueryChange>();
        var edgeChanges = new List<SnapshotEdgeChange>();
        var addedModulePaths = new List<string>();
        var removedModulePaths = new List<string>();
        var changedModules = new List<string>();

        AddForceFullRebuildReasons(previous, next, reasons);
        CompareFiles(previous, next, pathComparer, reasons, fileChanges);
        var pathMappingChanged = CompareConfig(previous.Config, next.Config, reasons, configChanges);
        var libraryChanged = CompareLibraries(previous.Libraries, next.Libraries, pathComparer, reasons);
        CompareQueries(previous.Queries, next.Queries, pathComparer, reasons, queryChanges);
        var moduleOrderChanged = CompareModuleGraph(
            previous.Graph,
            next.Graph,
            pathComparer,
            reasons,
            addedModulePaths,
            removedModulePaths,
            changedModules,
            edgeChanges);

        var orderedReasons = reasons
            .Distinct()
            .OrderBy(static reason => reason.Path, StringComparer.Ordinal)
            .ThenBy(static reason => reason.Kind.ToString(), StringComparer.Ordinal)
            .ThenBy(static reason => reason.Detail, StringComparer.Ordinal)
            .ToArray();
        var orderedFileChanges = fileChanges
            .Distinct()
            .OrderBy(static change => change.Path, StringComparer.Ordinal)
            .ThenBy(static change => change.Kind.ToString(), StringComparer.Ordinal)
            .ToArray();
        var orderedConfigChanges = configChanges
            .Distinct()
            .OrderBy(static change => change.Field, StringComparer.Ordinal)
            .ThenBy(static change => change.Previous ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(static change => change.Next ?? string.Empty, StringComparer.Ordinal)
            .ToArray();
        var orderedQueryChanges = queryChanges
            .Distinct()
            .OrderBy(static change => change.Path, StringComparer.Ordinal)
            .ThenBy(static change => change.QueryKind.ToString(), StringComparer.Ordinal)
            .ThenBy(static change => change.ChangeKind, StringComparer.Ordinal)
            .ThenBy(static change => change.Detail, StringComparer.Ordinal)
            .ToArray();
        var orderedEdgeChanges = edgeChanges
            .Distinct()
            .OrderBy(static change => change.OwnerPath, StringComparer.Ordinal)
            .ThenBy(static change => change.ChangeKind, StringComparer.Ordinal)
            .ThenBy(static change => change.Previous ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(static change => change.Next ?? string.Empty, StringComparer.Ordinal)
            .ToArray();

        return new SnapshotDiffResult(
            previous.Generation,
            next.Generation,
            orderedReasons,
            orderedFileChanges,
            orderedConfigChanges,
            pathMappingChanged,
            orderedQueryChanges,
            addedModulePaths.Distinct(pathComparer).OrderBy(static path => path, StringComparer.Ordinal),
            removedModulePaths.Distinct(pathComparer).OrderBy(static path => path, StringComparer.Ordinal),
            changedModules.Distinct(pathComparer).OrderBy(static path => path, StringComparer.Ordinal),
            moduleOrderChanged,
            orderedEdgeChanges,
            libraryChanged);
    }

    private static void AddForceFullRebuildReasons(
        SnapshotObservation previous,
        SnapshotObservation next,
        List<SnapshotDiffReason> reasons)
    {
        if (previous.SchemaVersion != next.SchemaVersion)
        {
            reasons.Add(new SnapshotDiffReason(
                SnapshotDiffReasonKind.ForceFullRebuild,
                string.Empty,
                "schema:" + previous.SchemaVersion.ToString(CultureInfo.InvariantCulture) + "->" +
                next.SchemaVersion.ToString(CultureInfo.InvariantCulture)));
        }
        else if (previous.SchemaVersion != SnapshotObservation.CurrentSchemaVersion)
        {
            reasons.Add(new SnapshotDiffReason(
                SnapshotDiffReasonKind.ForceFullRebuild,
                string.Empty,
                "unsupported-schema:" + previous.SchemaVersion.ToString(CultureInfo.InvariantCulture)));
        }

        if (!string.Equals(previous.CompilerFingerprint, next.CompilerFingerprint, StringComparison.Ordinal))
        {
            reasons.Add(new SnapshotDiffReason(
                SnapshotDiffReasonKind.ForceFullRebuild,
                string.Empty,
                "compiler:" + previous.CompilerFingerprint + "->" + next.CompilerFingerprint));
        }

        foreach (var reason in previous.IncompleteReasons)
        {
            reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.IncompleteObservation, string.Empty, "previous:" + reason));
        }

        foreach (var reason in next.IncompleteReasons)
        {
            reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.IncompleteObservation, string.Empty, "next:" + reason));
        }
    }

    private static void CompareFiles(
        SnapshotObservation previous,
        SnapshotObservation next,
        StringComparer pathComparer,
        List<SnapshotDiffReason> reasons,
        List<SnapshotFileChange> changes)
    {
        var oldFiles = IndexByPath(previous.Files, static file => file.Path, pathComparer);
        var newFiles = IndexByPath(next.Files, static file => file.Path, pathComparer);
        var paths = oldFiles.Keys.Concat(newFiles.Keys)
            .Distinct(pathComparer)
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        foreach (var path in paths)
        {
            oldFiles.TryGetValue(path, out var oldFile);
            newFiles.TryGetValue(path, out var newFile);
            if (oldFile is null)
            {
                var detail = "length=" + newFile!.Length.ToString(CultureInfo.InvariantCulture) + ",version=" + newFile.ContentVersion;
                changes.Add(new SnapshotFileChange(
                    SnapshotFileChangeKind.Created,
                    newFile.Path,
                    null,
                    newFile.Length,
                    null,
                    newFile.ContentVersion,
                    detail));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.FileCreated, newFile.Path, detail));
                continue;
            }

            if (newFile is null)
            {
                var detail = "length=" + oldFile.Length.ToString(CultureInfo.InvariantCulture) + ",version=" + oldFile.ContentVersion;
                changes.Add(new SnapshotFileChange(
                    SnapshotFileChangeKind.Deleted,
                    oldFile.Path,
                    oldFile.Length,
                    null,
                    oldFile.ContentVersion,
                    null,
                    detail));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.FileDeleted, oldFile.Path, detail));
                continue;
            }

            var casingChanged = !string.Equals(oldFile.Path, newFile.Path, StringComparison.Ordinal);
            if (oldFile.Length != newFile.Length ||
                !string.Equals(oldFile.ContentVersion, newFile.ContentVersion, StringComparison.Ordinal) ||
                casingChanged)
            {
                var detail = casingChanged &&
                    oldFile.Length == newFile.Length &&
                    string.Equals(oldFile.ContentVersion, newFile.ContentVersion, StringComparison.Ordinal)
                    ? "path-display-casing"
                    : "length:" + oldFile.Length.ToString(CultureInfo.InvariantCulture) + "->" +
                      newFile.Length.ToString(CultureInfo.InvariantCulture) + ",version:" +
                      oldFile.ContentVersion + "->" + newFile.ContentVersion;
                changes.Add(new SnapshotFileChange(
                    SnapshotFileChangeKind.Modified,
                    newFile.Path,
                    oldFile.Length,
                    newFile.Length,
                    oldFile.ContentVersion,
                    newFile.ContentVersion,
                    detail));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.FileContentChanged, newFile.Path, detail));
            }
        }
    }

    private static bool CompareConfig(
        SnapshotConfigObservation previous,
        SnapshotConfigObservation next,
        List<SnapshotDiffReason> reasons,
        List<SnapshotFieldChange> changes)
    {
        CompareConfigField("configPath", previous.ConfigPath, next.ConfigPath, reasons, changes);
        CompareConfigField("projectDirectory", previous.ProjectDirectory, next.ProjectDirectory, reasons, changes);
        CompareOptionList(previous.Options, next.Options, reasons, changes);
        CompareConfigField(
            "sourceFiles",
            FormatSequence(previous.SourceFiles),
            FormatSequence(next.SourceFiles),
            reasons,
            changes);
        CompareConfigField(
            "fileInclusionReasons",
            FormatInclusionReasons(previous.FileInclusionReasons),
            FormatInclusionReasons(next.FileInclusionReasons),
            reasons,
            changes);
        CompareConfigField(
            "typeDirectiveFiles",
            FormatSequence(previous.TypeDirectiveFiles.OrderBy(static path => path, StringComparer.Ordinal)),
            FormatSequence(next.TypeDirectiveFiles.OrderBy(static path => path, StringComparer.Ordinal)),
            reasons,
            changes);
        CompareConfigField(
            "configDiagnostics",
            FormatDiagnostics(previous.ConfigDiagnostics),
            FormatDiagnostics(next.ConfigDiagnostics),
            reasons,
            changes);
        CompareConfigField(
            "configFiles",
            FormatFiles(previous.ConfigFiles),
            FormatFiles(next.ConfigFiles),
            reasons,
            changes);

        var pathMappingChanged = !string.Equals(
            previous.PathMapping.Fingerprint,
            next.PathMapping.Fingerprint,
            StringComparison.Ordinal);
        if (pathMappingChanged)
        {
            var fields = DescribePathMappingChanges(previous.PathMapping, next.PathMapping);
            var detail = fields.Length == 0
                ? previous.PathMapping.Fingerprint + "->" + next.PathMapping.Fingerprint
                : string.Join(",", fields);
            reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.PathMappingChanged, "pathMapping", detail));
            changes.Add(new SnapshotFieldChange("pathMapping", previous.PathMapping.Fingerprint, next.PathMapping.Fingerprint));
        }

        return pathMappingChanged;
    }

    private static void CompareOptionList(
        IReadOnlyList<SnapshotOptionObservation> previous,
        IReadOnlyList<SnapshotOptionObservation> next,
        List<SnapshotDiffReason> reasons,
        List<SnapshotFieldChange> changes)
    {
        var oldOptions = previous.GroupBy(static option => option.Name, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Last(), StringComparer.Ordinal);
        var newOptions = next.GroupBy(static option => option.Name, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Last(), StringComparer.Ordinal);
        foreach (var name in oldOptions.Keys.Concat(newOptions.Keys).Distinct(StringComparer.Ordinal).OrderBy(static name => name, StringComparer.Ordinal))
        {
            oldOptions.TryGetValue(name, out var oldOption);
            newOptions.TryGetValue(name, out var newOption);
            if (OptionEquals(oldOption, newOption))
            {
                continue;
            }

            var oldDescription = oldOption is null ? "<absent>" : DescribeOption(oldOption);
            var newDescription = newOption is null ? "<absent>" : DescribeOption(newOption);
            var field = "options." + name;
            changes.Add(new SnapshotFieldChange(field, oldDescription, newDescription));
            reasons.Add(new SnapshotDiffReason(
                SnapshotDiffReasonKind.ConfigChanged,
                field,
                oldDescription + "->" + newDescription));
        }
    }

    private static void CompareConfigField(
        string field,
        string? oldValue,
        string? newValue,
        List<SnapshotDiffReason> reasons,
        List<SnapshotFieldChange> changes)
    {
        if (string.Equals(oldValue, newValue, StringComparison.Ordinal))
        {
            return;
        }

        changes.Add(new SnapshotFieldChange(field, oldValue, newValue));
        reasons.Add(new SnapshotDiffReason(
            SnapshotDiffReasonKind.ConfigChanged,
            field,
            (oldValue ?? "<null>") + "->" + (newValue ?? "<null>")));
    }

    private static bool CompareLibraries(
        SnapshotLibraryObservation previous,
        SnapshotLibraryObservation next,
        StringComparer pathComparer,
        List<SnapshotDiffReason> reasons)
    {
        var changed = false;
        if (!SequenceEqualOrdinal(previous.ReferencedLibraries, next.ReferencedLibraries))
        {
            changed = true;
            reasons.Add(new SnapshotDiffReason(
                SnapshotDiffReasonKind.LibraryChanged,
                "referencedLibraries",
                FormatSequence(previous.ReferencedLibraries) + "->" + FormatSequence(next.ReferencedLibraries)));
        }

        if (!SequenceEqualOrdinal(previous.LoadedBundledLibraries, next.LoadedBundledLibraries))
        {
            changed = true;
            reasons.Add(new SnapshotDiffReason(
                SnapshotDiffReasonKind.LibraryChanged,
                "loadedBundledLibraries",
                FormatSequence(previous.LoadedBundledLibraries) + "->" + FormatSequence(next.LoadedBundledLibraries)));
        }

        var oldFiles = IndexByPath(previous.ExplicitDeclarationFiles, static file => file.Path, pathComparer);
        var newFiles = IndexByPath(next.ExplicitDeclarationFiles, static file => file.Path, pathComparer);
        foreach (var path in oldFiles.Keys.Concat(newFiles.Keys).Distinct(pathComparer).OrderBy(static path => path, StringComparer.Ordinal))
        {
            oldFiles.TryGetValue(path, out var oldFile);
            newFiles.TryGetValue(path, out var newFile);
            if (oldFile is not null && newFile is not null &&
                string.Equals(oldFile.ContentVersion, newFile.ContentVersion, StringComparison.Ordinal))
            {
                continue;
            }

            changed = true;
            reasons.Add(new SnapshotDiffReason(
                SnapshotDiffReasonKind.LibraryChanged,
                path,
                (oldFile?.ContentVersion ?? "<absent>") + "->" + (newFile?.ContentVersion ?? "<absent>")));
        }

        return changed;
    }

    private static void CompareQueries(
        IReadOnlyList<SnapshotQueryObservation> previous,
        IReadOnlyList<SnapshotQueryObservation> next,
        StringComparer pathComparer,
        List<SnapshotDiffReason> reasons,
        List<SnapshotQueryChange> changes)
    {
        var keyComparer = new SnapshotQueryKeyComparer(pathComparer);
        var oldQueries = new Dictionary<SnapshotQueryKey, SnapshotQueryObservation>(keyComparer);
        var newQueries = new Dictionary<SnapshotQueryKey, SnapshotQueryObservation>(keyComparer);
        foreach (var query in previous)
        {
            oldQueries[new SnapshotQueryKey(query.Kind, query.Path)] = query;
        }

        foreach (var query in next)
        {
            newQueries[new SnapshotQueryKey(query.Kind, query.Path)] = query;
        }

        var keys = oldQueries.Keys.Concat(newQueries.Keys)
            .Distinct(keyComparer)
            .OrderBy(static key => key.Path, StringComparer.Ordinal)
            .ThenBy(static key => key.Kind.ToString(), StringComparer.Ordinal)
            .ToArray();
        foreach (var key in keys)
        {
            oldQueries.TryGetValue(key, out var oldQuery);
            newQueries.TryGetValue(key, out var newQuery);
            if (oldQuery is null)
            {
                const string detail = "query-added";
                changes.Add(new SnapshotQueryChange("Added", key.Kind, newQuery!.Path, null, newQuery, detail));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.QuerySurfaceChanged, newQuery.Path, detail + ":" + key.Kind));
                continue;
            }

            if (newQuery is null)
            {
                const string detail = "query-removed";
                changes.Add(new SnapshotQueryChange("Removed", key.Kind, oldQuery.Path, oldQuery, null, detail));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.QuerySurfaceChanged, oldQuery.Path, detail + ":" + key.Kind));
                continue;
            }

            if (!string.Equals(oldQuery.Path, newQuery.Path, StringComparison.Ordinal))
            {
                const string detail = "path-display-casing";
                changes.Add(new SnapshotQueryChange("PathDisplayChanged", key.Kind, newQuery.Path, oldQuery, newQuery, detail));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.QuerySurfaceChanged, newQuery.Path, detail + ":" + key.Kind));
            }

            if (oldQuery.HasSameAnswer(newQuery))
            {
                continue;
            }

            var detailAnswer = oldQuery.DescribeAnswer() + "->" + newQuery.DescribeAnswer();
            if (key.Kind is SnapshotQueryKind.EnumerateFiles or SnapshotQueryKind.EnumerateDirectories)
            {
                changes.Add(new SnapshotQueryChange("EnumerationChanged", key.Kind, newQuery.Path, oldQuery, newQuery, detailAnswer));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.EnumerationChanged, newQuery.Path, key.Kind + ":" + detailAnswer));
            }
            else
            {
                changes.Add(new SnapshotQueryChange("ResultFlipped", key.Kind, newQuery.Path, oldQuery, newQuery, detailAnswer));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.QueryResultFlipped, newQuery.Path, key.Kind + ":" + detailAnswer));
            }
        }
    }

    private static bool CompareModuleGraph(
        SnapshotModuleGraphObservation previous,
        SnapshotModuleGraphObservation next,
        StringComparer pathComparer,
        List<SnapshotDiffReason> reasons,
        List<string> addedModulePaths,
        List<string> removedModulePaths,
        List<string> changedModules,
        List<SnapshotEdgeChange> edgeChanges)
    {
        var oldPaths = IndexModulePaths(previous.ModulePaths, pathComparer);
        var newPaths = IndexModulePaths(next.ModulePaths, pathComparer);
        var allPaths = oldPaths.Keys.Concat(newPaths.Keys)
            .Distinct(pathComparer)
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        foreach (var path in allPaths)
        {
            oldPaths.TryGetValue(path, out var oldPath);
            newPaths.TryGetValue(path, out var newPath);
            if (oldPath is null)
            {
                addedModulePaths.Add(newPath!);
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.ModuleAdded, newPath!, "module-added"));
                continue;
            }

            if (newPath is null)
            {
                removedModulePaths.Add(oldPath);
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.ModuleRemoved, oldPath, "module-removed"));
                continue;
            }

            if (!string.Equals(oldPath, newPath, StringComparison.Ordinal))
            {
                changedModules.Add(newPath);
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.ModuleChanged, newPath, "path-display-casing"));
            }
        }

        var oldCommonOrder = previous.ModulePaths.Where(path => newPaths.ContainsKey(path)).ToArray();
        var newCommonOrder = next.ModulePaths.Where(path => oldPaths.ContainsKey(path)).ToArray();
        var moduleOrderChanged = !SequenceEqual(
            oldCommonOrder,
            newCommonOrder,
            pathComparer);
        if (moduleOrderChanged)
        {
            reasons.Add(new SnapshotDiffReason(
                SnapshotDiffReasonKind.ModuleOrderChanged,
                string.Empty,
                FormatSequence(oldCommonOrder) + "->" + FormatSequence(newCommonOrder)));
        }

        var oldModules = IndexByPath(previous.Modules, static module => module.Path, pathComparer);
        var newModules = IndexByPath(next.Modules, static module => module.Path, pathComparer);
        foreach (var path in oldModules.Keys.Concat(newModules.Keys).Distinct(pathComparer).OrderBy(static path => path, StringComparer.Ordinal))
        {
            oldModules.TryGetValue(path, out var oldModule);
            newModules.TryGetValue(path, out var newModule);
            if (oldModule is null || newModule is null)
            {
                continue;
            }

            var moduleChanged = !string.Equals(oldModule.Path, newModule.Path, StringComparison.Ordinal) ||
                oldModule.IsDeclarationFile != newModule.IsDeclarationFile ||
                oldModule.IsJsonFile != newModule.IsJsonFile ||
                oldModule.IsTypeDirectiveFile != newModule.IsTypeDirectiveFile ||
                oldModule.IsGeneratedLibrary != newModule.IsGeneratedLibrary ||
                oldModule.IsExternalModule != newModule.IsExternalModule ||
                !string.Equals(oldModule.ImpliedNodeFormat, newModule.ImpliedNodeFormat, StringComparison.Ordinal);
            if (moduleChanged)
            {
                changedModules.Add(newModule.Path);
                reasons.Add(new SnapshotDiffReason(
                    SnapshotDiffReasonKind.ModuleChanged,
                    newModule.Path,
                    DescribeModule(oldModule) + "->" + DescribeModule(newModule)));
            }

            if (!ReferenceDirectivesEqual(oldModule.ReferencePaths, newModule.ReferencePaths) ||
                !ReferenceDirectivesEqual(oldModule.ReferenceLibraries, newModule.ReferenceLibraries))
            {
                changedModules.Add(newModule.Path);
                reasons.Add(new SnapshotDiffReason(
                    SnapshotDiffReasonKind.EdgeChanged,
                    newModule.Path,
                    "reference-directives"));
                edgeChanges.Add(new SnapshotEdgeChange(
                    newModule.Path,
                    "ReferenceDirectivesChanged",
                    DescribeReferenceDirectives(oldModule.ReferencePaths, oldModule.ReferenceLibraries),
                    DescribeReferenceDirectives(newModule.ReferencePaths, newModule.ReferenceLibraries)));
            }

            CompareEdges(newModule.Path, oldModule.Edges, newModule.Edges, pathComparer, reasons, edgeChanges, changedModules);
            CompareImportTypeReferences(
                newModule.Path,
                oldModule.ImportTypeReferences,
                newModule.ImportTypeReferences,
                pathComparer,
                reasons,
                edgeChanges,
                changedModules);
        }

        CompareReferenceTypeEdges(
            previous.ReferenceTypeEdges,
            next.ReferenceTypeEdges,
            pathComparer,
            reasons,
            edgeChanges,
            changedModules);

        var graphChanged = addedModulePaths.Count > 0 || removedModulePaths.Count > 0 || moduleOrderChanged ||
            changedModules.Count > 0 || edgeChanges.Count > 0;
        if (graphChanged)
        {
            reasons.Add(new SnapshotDiffReason(
                SnapshotDiffReasonKind.ModuleGraphChanged,
                string.Empty,
                "added:" + addedModulePaths.Count.ToString(CultureInfo.InvariantCulture) +
                ",removed:" + removedModulePaths.Count.ToString(CultureInfo.InvariantCulture) +
                ",changed:" + changedModules.Distinct(pathComparer).Count().ToString(CultureInfo.InvariantCulture) +
                ",edges:" + edgeChanges.Count.ToString(CultureInfo.InvariantCulture) +
                ",order:" + (moduleOrderChanged ? "true" : "false")));
        }

        return moduleOrderChanged;
    }

    private static void CompareEdges(
        string ownerPath,
        IReadOnlyList<SnapshotModuleEdgeObservation> previous,
        IReadOnlyList<SnapshotModuleEdgeObservation> next,
        StringComparer pathComparer,
        List<SnapshotDiffReason> reasons,
        List<SnapshotEdgeChange> changes,
        List<string> changedModules)
    {
        var oldEdges = previous.GroupBy(static edge => EdgeKey.From(edge), EdgeKeyComparer.Instance)
            .ToDictionary(static group => group.Key, static group => group.Count(), EdgeKeyComparer.Instance);
        var newEdges = next.GroupBy(static edge => EdgeKey.From(edge), EdgeKeyComparer.Instance)
            .ToDictionary(static group => group.Key, static group => group.Count(), EdgeKeyComparer.Instance);
        foreach (var key in oldEdges.Keys.Concat(newEdges.Keys).Distinct(EdgeKeyComparer.Instance).OrderBy(static key => key, EdgeKeyComparer.Instance))
        {
            oldEdges.TryGetValue(key, out var oldCount);
            newEdges.TryGetValue(key, out var newCount);
            if (oldCount == 0)
            {
                var description = DescribeEdgeKey(key, newCount);
                changes.Add(new SnapshotEdgeChange(ownerPath, "Added", null, description));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.EdgeChanged, ownerPath, "added:" + description));
                changedModules.Add(ownerPath);
                continue;
            }

            if (newCount == 0)
            {
                var description = DescribeEdgeKey(key, oldCount);
                changes.Add(new SnapshotEdgeChange(ownerPath, "Removed", description, null));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.EdgeChanged, ownerPath, "removed:" + description));
                changedModules.Add(ownerPath);
                continue;
            }

            if (oldCount != newCount)
            {
                changes.Add(new SnapshotEdgeChange(
                    ownerPath,
                    "MultiplicityChanged",
                    DescribeEdgeKey(key, oldCount),
                    DescribeEdgeKey(key, newCount)));
                reasons.Add(new SnapshotDiffReason(
                    SnapshotDiffReasonKind.EdgeChanged,
                    ownerPath,
                    "multiplicity:" + DescribeEdgeKey(key, oldCount) + "->" + DescribeEdgeKey(key, newCount)));
                changedModules.Add(ownerPath);
            }
        }
    }

    private static void CompareImportTypeReferences(
        string ownerPath,
        IReadOnlyList<SnapshotImportTypeReferenceObservation> previous,
        IReadOnlyList<SnapshotImportTypeReferenceObservation> next,
        StringComparer pathComparer,
        List<SnapshotDiffReason> reasons,
        List<SnapshotEdgeChange> changes,
        List<string> changedModules)
    {
        if (previous.Count == 0 && next.Count == 0)
        {
            return;
        }

        var comparer = new ImportTypeEdgeKeyComparer(pathComparer);
        var oldEdges = previous.GroupBy(static reference => ImportTypeEdgeKey.From(reference), comparer)
            .ToDictionary(static group => group.Key, static group => group.Count(), comparer);
        var newEdges = next.GroupBy(static reference => ImportTypeEdgeKey.From(reference), comparer)
            .ToDictionary(static group => group.Key, static group => group.Count(), comparer);
        foreach (var key in oldEdges.Keys.Concat(newEdges.Keys)
                     .Distinct(comparer)
                     .OrderBy(static key => key, comparer))
        {
            oldEdges.TryGetValue(key, out var oldCount);
            newEdges.TryGetValue(key, out var newCount);
            if (oldCount == 0)
            {
                var description = DescribeImportTypeEdge(key, newCount);
                changes.Add(new SnapshotEdgeChange(ownerPath, "Added", null, description));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.EdgeChanged, ownerPath, "import-type:added:" + description));
                changedModules.Add(ownerPath);
                continue;
            }

            if (newCount == 0)
            {
                var description = DescribeImportTypeEdge(key, oldCount);
                changes.Add(new SnapshotEdgeChange(ownerPath, "Removed", description, null));
                reasons.Add(new SnapshotDiffReason(SnapshotDiffReasonKind.EdgeChanged, ownerPath, "import-type:removed:" + description));
                changedModules.Add(ownerPath);
                continue;
            }

            if (oldCount != newCount)
            {
                changes.Add(new SnapshotEdgeChange(
                    ownerPath,
                    "MultiplicityChanged",
                    DescribeImportTypeEdge(key, oldCount),
                    DescribeImportTypeEdge(key, newCount)));
                reasons.Add(new SnapshotDiffReason(
                    SnapshotDiffReasonKind.EdgeChanged,
                    ownerPath,
                    "import-type:multiplicity:" + DescribeImportTypeEdge(key, oldCount) + "->" +
                    DescribeImportTypeEdge(key, newCount)));
                changedModules.Add(ownerPath);
            }
        }
    }

    private static void CompareReferenceTypeEdges(
        IReadOnlyList<SnapshotReferenceTypeEdgeObservation> previous,
        IReadOnlyList<SnapshotReferenceTypeEdgeObservation> next,
        StringComparer pathComparer,
        List<SnapshotDiffReason> reasons,
        List<SnapshotEdgeChange> changes,
        List<string> changedModules)
    {
        if (previous.Count == 0 && next.Count == 0)
        {
            return;
        }

        var comparer = new ReferenceTypeEdgeKeyComparer(pathComparer);
        var oldEdges = new Dictionary<ReferenceTypeEdgeKey, SnapshotReferenceTypeEdgeObservation>(comparer);
        var newEdges = new Dictionary<ReferenceTypeEdgeKey, SnapshotReferenceTypeEdgeObservation>(comparer);
        foreach (var edge in previous)
        {
            oldEdges[ReferenceTypeEdgeKey.From(edge)] = edge;
        }

        foreach (var edge in next)
        {
            newEdges[ReferenceTypeEdgeKey.From(edge)] = edge;
        }

        foreach (var key in oldEdges.Keys.Concat(newEdges.Keys)
                     .Distinct(comparer)
                     .OrderBy(static key => key, comparer))
        {
            oldEdges.TryGetValue(key, out var oldEdge);
            newEdges.TryGetValue(key, out var newEdge);
            if (oldEdge is null)
            {
                var description = DescribeReferenceTypeEdge(newEdge!);
                changes.Add(new SnapshotEdgeChange(newEdge!.OwnerPath, "ReferenceTypeAdded", null, description));
                reasons.Add(new SnapshotDiffReason(
                    SnapshotDiffReasonKind.EdgeChanged,
                    newEdge.OwnerPath,
                    "reference-types:added:" + description));
                changedModules.Add(newEdge.OwnerPath);
                continue;
            }

            if (newEdge is null)
            {
                var description = DescribeReferenceTypeEdge(oldEdge);
                changes.Add(new SnapshotEdgeChange(oldEdge.OwnerPath, "ReferenceTypeRemoved", description, null));
                reasons.Add(new SnapshotDiffReason(
                    SnapshotDiffReasonKind.EdgeChanged,
                    oldEdge.OwnerPath,
                    "reference-types:removed:" + description));
                changedModules.Add(oldEdge.OwnerPath);
                continue;
            }

            if (!string.Equals(oldEdge.TargetPath, newEdge.TargetPath, StringComparison.Ordinal) ||
                (oldEdge.TargetPath is not null && newEdge.TargetPath is not null &&
                 !pathComparer.Equals(oldEdge.TargetPath, newEdge.TargetPath)))
            {
                changes.Add(new SnapshotEdgeChange(
                    newEdge.OwnerPath,
                    "ReferenceTypeTargetChanged",
                    DescribeReferenceTypeEdge(oldEdge),
                    DescribeReferenceTypeEdge(newEdge)));
                reasons.Add(new SnapshotDiffReason(
                    SnapshotDiffReasonKind.EdgeChanged,
                    newEdge.OwnerPath,
                    "reference-types:resolution:" + (oldEdge.TargetPath ?? "<null>") + "->" +
                    (newEdge.TargetPath ?? "<null>")));
                changedModules.Add(newEdge.OwnerPath);
            }

            if (oldEdge.DiagnosticCode != newEdge.DiagnosticCode)
            {
                changes.Add(new SnapshotEdgeChange(
                    newEdge.OwnerPath,
                    "ReferenceTypeDiagnosticChanged",
                    DescribeReferenceTypeEdge(oldEdge),
                    DescribeReferenceTypeEdge(newEdge)));
                reasons.Add(new SnapshotDiffReason(
                    SnapshotDiffReasonKind.EdgeChanged,
                    newEdge.OwnerPath,
                    "reference-types:diagnostic:" + oldEdge.DiagnosticCode.ToString(CultureInfo.InvariantCulture) + "->" +
                    newEdge.DiagnosticCode.ToString(CultureInfo.InvariantCulture)));
                changedModules.Add(newEdge.OwnerPath);
            }
        }
    }

    private static string[] DescribePathMappingChanges(
        SnapshotPathMappingObservation previous,
        SnapshotPathMappingObservation next)
    {
        var fields = new List<string>();
        AddFieldIfChanged(fields, "baseUrl", previous.BaseUrl, next.BaseUrl);
        AddFieldIfChanged(fields, "pathsBasePath", previous.PathsBasePath, next.PathsBasePath);
        AddFieldIfChanged(fields, "paths", FormatPathEntries(previous.Paths), FormatPathEntries(next.Paths));
        AddFieldIfChanged(fields, "rootDirs", FormatSequence(previous.RootDirs), FormatSequence(next.RootDirs));
        AddFieldIfChanged(fields, "moduleSuffixes", FormatSequence(previous.ModuleSuffixes), FormatSequence(next.ModuleSuffixes));
        AddFieldIfChanged(fields, "customConditions", FormatSequence(previous.CustomConditions), FormatSequence(next.CustomConditions));
        AddFieldIfChanged(fields, "typeRoots", FormatSequence(previous.TypeRoots), FormatSequence(next.TypeRoots));
        AddFieldIfChanged(fields, "types", FormatSequence(previous.Types), FormatSequence(next.Types));
        AddFieldIfChanged(fields, "lib", FormatSequence(previous.Lib), FormatSequence(next.Lib));
        AddFieldIfChanged(fields, "target", previous.Target, next.Target);
        AddFieldIfChanged(fields, "module", previous.Module, next.Module);
        AddFieldIfChanged(fields, "moduleResolution", previous.ModuleResolution, next.ModuleResolution);
        AddFieldIfChanged(fields, "effectiveResolveJsonModule", previous.EffectiveResolveJsonModule, next.EffectiveResolveJsonModule);
        AddFieldIfChanged(fields, "effectiveResolvePackageJsonExports", previous.EffectiveResolvePackageJsonExports, next.EffectiveResolvePackageJsonExports);
        AddFieldIfChanged(fields, "effectiveResolvePackageJsonImports", previous.EffectiveResolvePackageJsonImports, next.EffectiveResolvePackageJsonImports);
        AddFieldIfChanged(fields, "effectiveAllowSyntheticDefaultImports", previous.EffectiveAllowSyntheticDefaultImports, next.EffectiveAllowSyntheticDefaultImports);
        AddFieldIfChanged(fields, "effectiveEsModuleInterop", previous.EffectiveEsModuleInterop, next.EffectiveEsModuleInterop);
        return fields.ToArray();
    }

    private static bool OptionEquals(SnapshotOptionObservation? previous, SnapshotOptionObservation? next)
    {
        if (previous is null || next is null)
        {
            return ReferenceEquals(previous, next);
        }

        return string.Equals(previous.Name, next.Name, StringComparison.Ordinal) &&
               string.Equals(previous.ValueKind, next.ValueKind, StringComparison.Ordinal) &&
               string.Equals(previous.Value, next.Value, StringComparison.Ordinal) &&
               SequenceEqualOrdinal(previous.Items, next.Items);
    }

    private static bool ReferenceDirectivesEqual(
        IReadOnlyList<SnapshotReferenceDirectiveObservation> previous,
        IReadOnlyList<SnapshotReferenceDirectiveObservation> next)
    {
        if (previous.Count != next.Count)
        {
            return false;
        }

        for (var index = 0; index < previous.Count; index++)
        {
            if (!string.Equals(previous[index].Name, next[index].Name, StringComparison.Ordinal) ||
                previous[index].SpanStart != next[index].SpanStart ||
                previous[index].SpanLength != next[index].SpanLength)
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

    private static bool SequenceEqual(IReadOnlyList<string> previous, IReadOnlyList<string> next, StringComparer comparer)
    {
        if (previous.Count != next.Count)
        {
            return false;
        }

        for (var index = 0; index < previous.Count; index++)
        {
            if (!comparer.Equals(previous[index], next[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static Dictionary<string, T> IndexByPath<T>(
        IEnumerable<T> items,
        Func<T, string> pathSelector,
        StringComparer comparer)
    {
        var result = new Dictionary<string, T>(comparer);
        foreach (var item in items)
        {
            result[pathSelector(item)] = item;
        }

        return result;
    }

    private static Dictionary<string, string> IndexModulePaths(IEnumerable<string> paths, StringComparer comparer)
    {
        var result = new Dictionary<string, string>(comparer);
        foreach (var path in paths)
        {
            result[path] = path;
        }

        return result;
    }

    private static void AddFieldIfChanged(List<string> fields, string name, string? previous, string? next)
    {
        if (!string.Equals(previous, next, StringComparison.Ordinal))
        {
            fields.Add(name);
        }
    }

    private static void AddFieldIfChanged(List<string> fields, string name, bool previous, bool next)
    {
        if (previous != next)
        {
            fields.Add(name);
        }
    }

    private static string DescribeOption(SnapshotOptionObservation option)
    {
        if (option.Items.Count == 0)
        {
            return option.ValueKind + ":" + option.Value;
        }

        return option.ValueKind + ":" + option.Value + ":[" + string.Join("\u001f", option.Items) + "]";
    }

    private static string DescribeModule(SnapshotModuleObservation module) =>
        "decl=" + module.IsDeclarationFile + ",json=" + module.IsJsonFile +
        ",typeDirective=" + module.IsTypeDirectiveFile + ",generated=" + module.IsGeneratedLibrary +
        ",external=" + module.IsExternalModule + ",format=" + module.ImpliedNodeFormat + ",path=" + module.Path;

    private static string DescribeEdgeKey(EdgeKey key, int count) =>
        key.Kind + ":" + key.RawSpecifier + "[" + key.SpanStart.ToString(CultureInfo.InvariantCulture) + "," +
        key.SpanLength.ToString(CultureInfo.InvariantCulture) + "]->" + (key.ResolvedPath ?? "<unresolved>") +
        " x" + count.ToString(CultureInfo.InvariantCulture);

    private static string DescribeImportTypeEdge(ImportTypeEdgeKey key, int count) =>
        "import-type:" + key.ResolutionMode + ":" + key.RawSpecifier + "[" +
        key.SpanStart.ToString(CultureInfo.InvariantCulture) + "," +
        key.SpanLength.ToString(CultureInfo.InvariantCulture) + "]->" + key.ResolvedPath +
        " x" + count.ToString(CultureInfo.InvariantCulture);

    private static string DescribeReferenceTypeEdge(SnapshotReferenceTypeEdgeObservation edge) =>
        edge.OwnerPath + "|types:" + edge.TypeName + "|mode:" + edge.ResolutionMode +
        "|target:" + (edge.TargetPath ?? "<unresolved>") + "|TS" + edge.DiagnosticCode.ToString(CultureInfo.InvariantCulture);

    private static string DescribeReferenceDirectives(
        IReadOnlyList<SnapshotReferenceDirectiveObservation> paths,
        IReadOnlyList<SnapshotReferenceDirectiveObservation> libraries) =>
        "paths=" + string.Join(",", paths.Select(static item => item.Name)) +
        "|libs=" + string.Join(",", libraries.Select(static item => item.Name));

    private static string FormatSequence(IEnumerable<string> values) =>
        "[" + string.Join("\u001f", values) + "]";

    private static string FormatPathEntries(IReadOnlyList<SnapshotPathMappingEntry> entries) =>
        string.Join("\u001e", entries.Select(static entry =>
            entry.Pattern + "=>[" + string.Join("\u001f", entry.Targets) + "]"));

    private static string FormatInclusionReasons(IEnumerable<SnapshotInclusionReasonObservation> reasons) =>
        string.Join("\u001e", reasons
            .OrderBy(static reason => reason.Path, StringComparer.Ordinal)
            .Select(static reason => reason.Path + "=>" + reason.Reason));

    private static string FormatDiagnostics(IEnumerable<SnapshotDiagnosticObservation> diagnostics) =>
        string.Join("\u001e", diagnostics.Select(static diagnostic => string.Create(
            CultureInfo.InvariantCulture,
            $"{diagnostic.FilePath}:{diagnostic.SpanStart}:{diagnostic.SpanLength}:{diagnostic.Severity}:{diagnostic.Code}:{diagnostic.Message}")));

    private static string FormatFiles(IEnumerable<SnapshotConfigFileObservation> files) =>
        string.Join("\u001e", files
            .OrderBy(static file => file.Path, StringComparer.Ordinal)
            .Select(static file => file.Path + "=>" + file.ContentVersion));

    private readonly record struct EdgeKey(
        string Kind,
        int SpanStart,
        int SpanLength,
        string RawSpecifier,
        string Specifier,
        string? ResolvedPath)
    {
        public static EdgeKey From(SnapshotModuleEdgeObservation edge) =>
            new(edge.Kind, edge.SpanStart, edge.SpanLength, edge.RawSpecifier, edge.Specifier, edge.ResolvedPath);
    }

    private readonly record struct ImportTypeEdgeKey(
        int SpanStart,
        int SpanLength,
        string RawSpecifier,
        string Specifier,
        string ResolvedPath,
        string ResolutionMode)
    {
        public static ImportTypeEdgeKey From(SnapshotImportTypeReferenceObservation reference) =>
            new(
                reference.SpanStart,
                reference.SpanLength,
                reference.RawSpecifier,
                reference.Specifier,
                reference.ResolvedPath,
                reference.ResolutionMode);
    }

    private readonly record struct ReferenceTypeEdgeKey(
        string OwnerPath,
        string TypeName,
        int SpanStart,
        int SpanLength,
        string ResolutionMode)
    {
        public static ReferenceTypeEdgeKey From(SnapshotReferenceTypeEdgeObservation edge) =>
            new(edge.OwnerPath, edge.TypeName, edge.SpanStart, edge.SpanLength, edge.ResolutionMode);
    }

    private sealed class ReferenceTypeEdgeKeyComparer(StringComparer pathComparer) :
        IEqualityComparer<ReferenceTypeEdgeKey>,
        IComparer<ReferenceTypeEdgeKey>
    {
        public bool Equals(ReferenceTypeEdgeKey x, ReferenceTypeEdgeKey y) =>
            pathComparer.Equals(x.OwnerPath, y.OwnerPath) &&
            string.Equals(x.TypeName, y.TypeName, StringComparison.Ordinal) &&
            x.SpanStart == y.SpanStart &&
            x.SpanLength == y.SpanLength &&
            string.Equals(x.ResolutionMode, y.ResolutionMode, StringComparison.Ordinal);

        public int GetHashCode(ReferenceTypeEdgeKey obj) =>
            HashCode.Combine(
                pathComparer.GetHashCode(obj.OwnerPath),
                obj.TypeName,
                obj.SpanStart,
                obj.SpanLength,
                obj.ResolutionMode);

        public int Compare(ReferenceTypeEdgeKey x, ReferenceTypeEdgeKey y)
        {
            var comparison = string.CompareOrdinal(x.OwnerPath, y.OwnerPath);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = string.CompareOrdinal(x.TypeName, y.TypeName);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = x.SpanStart.CompareTo(y.SpanStart);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = x.SpanLength.CompareTo(y.SpanLength);
            return comparison != 0 ? comparison : string.CompareOrdinal(x.ResolutionMode, y.ResolutionMode);
        }
    }

    private sealed class EdgeKeyComparer : IEqualityComparer<EdgeKey>, IComparer<EdgeKey>
    {
        public static EdgeKeyComparer Instance { get; } = new();

        public bool Equals(EdgeKey x, EdgeKey y) =>
            string.Equals(x.Kind, y.Kind, StringComparison.Ordinal) &&
            x.SpanStart == y.SpanStart &&
            x.SpanLength == y.SpanLength &&
            string.Equals(x.RawSpecifier, y.RawSpecifier, StringComparison.Ordinal) &&
            string.Equals(x.Specifier, y.Specifier, StringComparison.Ordinal) &&
            string.Equals(x.ResolvedPath, y.ResolvedPath, StringComparison.Ordinal);

        public int GetHashCode(EdgeKey obj) =>
            HashCode.Combine(obj.Kind, obj.SpanStart, obj.SpanLength, obj.RawSpecifier, obj.Specifier, obj.ResolvedPath);

        public int Compare(EdgeKey x, EdgeKey y)
        {
            var comparison = string.CompareOrdinal(x.Kind, y.Kind);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = x.SpanStart.CompareTo(y.SpanStart);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = x.SpanLength.CompareTo(y.SpanLength);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = string.CompareOrdinal(x.RawSpecifier, y.RawSpecifier);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = string.CompareOrdinal(x.Specifier, y.Specifier);
            return comparison != 0
                ? comparison
                : string.CompareOrdinal(x.ResolvedPath ?? "<null>", y.ResolvedPath ?? "<null>");
        }
    }

    private sealed class ImportTypeEdgeKeyComparer(StringComparer pathComparer) :
        IEqualityComparer<ImportTypeEdgeKey>,
        IComparer<ImportTypeEdgeKey>
    {
        public bool Equals(ImportTypeEdgeKey x, ImportTypeEdgeKey y) =>
            x.SpanStart == y.SpanStart &&
            x.SpanLength == y.SpanLength &&
            string.Equals(x.RawSpecifier, y.RawSpecifier, StringComparison.Ordinal) &&
            string.Equals(x.Specifier, y.Specifier, StringComparison.Ordinal) &&
            pathComparer.Equals(x.ResolvedPath, y.ResolvedPath) &&
            string.Equals(x.ResolutionMode, y.ResolutionMode, StringComparison.Ordinal);

        public int GetHashCode(ImportTypeEdgeKey obj) =>
            HashCode.Combine(
                obj.SpanStart,
                obj.SpanLength,
                obj.RawSpecifier,
                obj.Specifier,
                pathComparer.GetHashCode(obj.ResolvedPath),
                obj.ResolutionMode);

        public int Compare(ImportTypeEdgeKey x, ImportTypeEdgeKey y)
        {
            var comparison = x.SpanStart.CompareTo(y.SpanStart);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = x.SpanLength.CompareTo(y.SpanLength);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = string.CompareOrdinal(x.Specifier, y.Specifier);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = string.CompareOrdinal(x.RawSpecifier, y.RawSpecifier);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = string.CompareOrdinal(x.ResolutionMode, y.ResolutionMode);
            return comparison != 0 ? comparison : string.CompareOrdinal(x.ResolvedPath, y.ResolvedPath);
        }
    }
}
