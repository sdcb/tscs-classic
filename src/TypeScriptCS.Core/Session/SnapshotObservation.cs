using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;

namespace TypeScriptCS.Session;

internal enum SnapshotQueryKind
{
    FileExists,
    DirectoryExists,
    ReadAllBytes,
    EnumerateFiles,
    EnumerateDirectories,
}

internal sealed record SnapshotFileObservation(
    string Path,
    long Length,
    string ContentVersion,
    bool IsOverlay);

internal sealed record SnapshotOptionObservation
{
    public SnapshotOptionObservation(
        string name,
        string valueKind,
        string value,
        IEnumerable<string>? items = null)
    {
        Name = name;
        ValueKind = valueKind;
        Value = value;
        Items = SnapshotCollections.Copy(items ?? []);
    }

    public string Name { get; }

    public string ValueKind { get; }

    public string Value { get; }

    public IReadOnlyList<string> Items { get; }
}

internal sealed record SnapshotPathMappingEntry
{
    public SnapshotPathMappingEntry(string pattern, IEnumerable<string> targets)
    {
        Pattern = pattern;
        Targets = SnapshotCollections.Copy(targets);
    }

    public string Pattern { get; }

    public IReadOnlyList<string> Targets { get; }
}

internal sealed record SnapshotPathMappingObservation
{
    public SnapshotPathMappingObservation(
        string? baseUrl,
        string? pathsBasePath,
        IEnumerable<SnapshotPathMappingEntry> paths,
        IEnumerable<string> rootDirs,
        IEnumerable<string> moduleSuffixes,
        IEnumerable<string> customConditions,
        IEnumerable<string> typeRoots,
        IEnumerable<string> types,
        IEnumerable<string> lib,
        string target,
        string module,
        string moduleResolution,
        bool effectiveResolveJsonModule,
        bool effectiveResolvePackageJsonExports,
        bool effectiveResolvePackageJsonImports,
        bool effectiveAllowSyntheticDefaultImports,
        bool effectiveEsModuleInterop)
    {
        BaseUrl = baseUrl;
        PathsBasePath = pathsBasePath;
        Paths = SnapshotCollections.Copy(paths);
        RootDirs = SnapshotCollections.Copy(rootDirs);
        ModuleSuffixes = SnapshotCollections.Copy(moduleSuffixes);
        CustomConditions = SnapshotCollections.Copy(customConditions);
        TypeRoots = SnapshotCollections.Copy(typeRoots);
        Types = SnapshotCollections.Copy(types);
        Lib = SnapshotCollections.Copy(lib);
        Target = target;
        Module = module;
        ModuleResolution = moduleResolution;
        EffectiveResolveJsonModule = effectiveResolveJsonModule;
        EffectiveResolvePackageJsonExports = effectiveResolvePackageJsonExports;
        EffectiveResolvePackageJsonImports = effectiveResolvePackageJsonImports;
        EffectiveAllowSyntheticDefaultImports = effectiveAllowSyntheticDefaultImports;
        EffectiveEsModuleInterop = effectiveEsModuleInterop;
        Fingerprint = SnapshotHash.ComputeFingerprint(
            "path-mapping-v1",
            EncodePathMappingParts(this));
    }

    public string? BaseUrl { get; }

    public string? PathsBasePath { get; }

    public IReadOnlyList<SnapshotPathMappingEntry> Paths { get; }

    public IReadOnlyList<string> RootDirs { get; }

    public IReadOnlyList<string> ModuleSuffixes { get; }

    public IReadOnlyList<string> CustomConditions { get; }

    public IReadOnlyList<string> TypeRoots { get; }

    public IReadOnlyList<string> Types { get; }

    public IReadOnlyList<string> Lib { get; }

    public string Target { get; }

    public string Module { get; }

    public string ModuleResolution { get; }

    public bool EffectiveResolveJsonModule { get; }

    public bool EffectiveResolvePackageJsonExports { get; }

    public bool EffectiveResolvePackageJsonImports { get; }

    public bool EffectiveAllowSyntheticDefaultImports { get; }

    public bool EffectiveEsModuleInterop { get; }

    public string Fingerprint { get; }

    internal static IEnumerable<string> EncodePathMappingParts(SnapshotPathMappingObservation mapping)
    {
        yield return "baseUrl";
        yield return mapping.BaseUrl ?? "<null>";
        yield return "pathsBasePath";
        yield return mapping.PathsBasePath ?? "<null>";
        yield return "paths";
        yield return mapping.Paths.Count.ToString(CultureInfo.InvariantCulture);
        foreach (var entry in mapping.Paths)
        {
            yield return entry.Pattern;
            yield return entry.Targets.Count.ToString(CultureInfo.InvariantCulture);
            foreach (var target in entry.Targets)
            {
                yield return target;
            }
        }

        foreach (var pair in new (string Name, IReadOnlyList<string> Values)[]
                 {
                     ("rootDirs", mapping.RootDirs),
                     ("moduleSuffixes", mapping.ModuleSuffixes),
                     ("customConditions", mapping.CustomConditions),
                     ("typeRoots", mapping.TypeRoots),
                     ("types", mapping.Types),
                     ("lib", mapping.Lib),
                 })
        {
            yield return pair.Name;
            yield return pair.Values.Count.ToString(CultureInfo.InvariantCulture);
            foreach (var value in pair.Values)
            {
                yield return value;
            }
        }

        yield return "target";
        yield return mapping.Target;
        yield return "module";
        yield return mapping.Module;
        yield return "moduleResolution";
        yield return mapping.ModuleResolution;
        yield return "effectiveResolveJsonModule";
        yield return mapping.EffectiveResolveJsonModule ? "true" : "false";
        yield return "effectiveResolvePackageJsonExports";
        yield return mapping.EffectiveResolvePackageJsonExports ? "true" : "false";
        yield return "effectiveResolvePackageJsonImports";
        yield return mapping.EffectiveResolvePackageJsonImports ? "true" : "false";
        yield return "effectiveAllowSyntheticDefaultImports";
        yield return mapping.EffectiveAllowSyntheticDefaultImports ? "true" : "false";
        yield return "effectiveEsModuleInterop";
        yield return mapping.EffectiveEsModuleInterop ? "true" : "false";
    }
}

internal sealed record SnapshotInclusionReasonObservation(string Path, string Reason);

internal sealed record SnapshotDiagnosticObservation(
    string FilePath,
    int SpanStart,
    int SpanLength,
    string Severity,
    int Code,
    string Message);

internal sealed record SnapshotConfigFileObservation(string Path, string ContentVersion);

internal sealed record SnapshotConfigObservation
{
    public SnapshotConfigObservation(
        string configPath,
        string projectDirectory,
        IEnumerable<SnapshotOptionObservation> options,
        SnapshotPathMappingObservation pathMapping,
        IEnumerable<string> sourceFiles,
        IEnumerable<SnapshotInclusionReasonObservation> fileInclusionReasons,
        IEnumerable<string> typeDirectiveFiles,
        IEnumerable<SnapshotDiagnosticObservation> configDiagnostics,
        IEnumerable<SnapshotConfigFileObservation> configFiles)
    {
        ConfigPath = configPath;
        ProjectDirectory = projectDirectory;
        Options = SnapshotCollections.Copy(options);
        PathMapping = pathMapping;
        SourceFiles = SnapshotCollections.Copy(sourceFiles);
        FileInclusionReasons = SnapshotCollections.Copy(fileInclusionReasons);
        TypeDirectiveFiles = SnapshotCollections.Copy(typeDirectiveFiles);
        ConfigDiagnostics = SnapshotCollections.Copy(configDiagnostics);
        ConfigFiles = SnapshotCollections.Copy(configFiles);
        OptionsFingerprint = SnapshotHash.ComputeFingerprint(
            "compiler-options-v1",
            EncodeOptionParts(Options));
    }

    public string ConfigPath { get; }

    public string ProjectDirectory { get; }

    public IReadOnlyList<SnapshotOptionObservation> Options { get; }

    public string OptionsFingerprint { get; }

    public SnapshotPathMappingObservation PathMapping { get; }

    public IReadOnlyList<string> SourceFiles { get; }

    public IReadOnlyList<SnapshotInclusionReasonObservation> FileInclusionReasons { get; }

    public IReadOnlyList<string> TypeDirectiveFiles { get; }

    public IReadOnlyList<SnapshotDiagnosticObservation> ConfigDiagnostics { get; }

    public IReadOnlyList<SnapshotConfigFileObservation> ConfigFiles { get; }

    private static IEnumerable<string> EncodeOptionParts(IReadOnlyList<SnapshotOptionObservation> options)
    {
        foreach (var option in options)
        {
            yield return option.Name;
            yield return option.ValueKind;
            yield return option.Value;
            yield return option.Items.Count.ToString(CultureInfo.InvariantCulture);
            foreach (var item in option.Items)
            {
                yield return item;
            }
        }
    }
}

internal sealed record SnapshotQueryObservation
{
    private SnapshotQueryObservation(
        SnapshotQueryKind kind,
        string path,
        bool succeeded,
        bool? booleanResult,
        string? contentVersion,
        string? errorType,
        IEnumerable<string>? entries)
    {
        Kind = kind;
        Path = path;
        Succeeded = succeeded;
        BooleanResult = booleanResult;
        ContentVersion = contentVersion;
        ErrorType = errorType;
        Entries = SnapshotCollections.Copy(entries ?? []);
    }

    public SnapshotQueryKind Kind { get; }

    public string Path { get; }

    public bool Succeeded { get; }

    public bool? BooleanResult { get; }

    public string? ContentVersion { get; }

    public string? ErrorType { get; }

    public IReadOnlyList<string> Entries { get; }

    public static SnapshotQueryObservation FileExists(string path, bool exists) =>
        new(SnapshotQueryKind.FileExists, path, succeeded: true, exists, contentVersion: null, errorType: null, entries: null);

    public static SnapshotQueryObservation DirectoryExists(string path, bool exists) =>
        new(SnapshotQueryKind.DirectoryExists, path, succeeded: true, exists, contentVersion: null, errorType: null, entries: null);

    public static SnapshotQueryObservation ReadAllBytesFound(string path, string contentVersion) =>
        new(SnapshotQueryKind.ReadAllBytes, path, succeeded: true, booleanResult: null, contentVersion, errorType: null, entries: null);

    public static SnapshotQueryObservation ReadAllBytesMissing(string path, string errorType = "FileNotFoundException") =>
        new(SnapshotQueryKind.ReadAllBytes, path, succeeded: false, booleanResult: null, contentVersion: null, errorType, entries: null);

    public static SnapshotQueryObservation Enumerated(
        SnapshotQueryKind kind,
        string path,
        IEnumerable<string> entries)
    {
        if (kind is not (SnapshotQueryKind.EnumerateFiles or SnapshotQueryKind.EnumerateDirectories))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Expected an enumeration query kind.");
        }

        var sorted = entries.OrderBy(static item => item, StringComparer.Ordinal).ToArray();
        return new(kind, path, succeeded: true, booleanResult: null, contentVersion: null, errorType: null, entries: sorted);
    }

    public static SnapshotQueryObservation EnumerateMissing(
        SnapshotQueryKind kind,
        string path,
        string errorType = "DirectoryNotFoundException")
    {
        if (kind is not (SnapshotQueryKind.EnumerateFiles or SnapshotQueryKind.EnumerateDirectories))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Expected an enumeration query kind.");
        }

        return new(kind, path, succeeded: false, booleanResult: null, contentVersion: null, errorType, entries: null);
    }

    public static SnapshotQueryObservation Failed(
        SnapshotQueryKind kind,
        string path,
        string errorType) =>
        new(kind, path, succeeded: false, booleanResult: null, contentVersion: null, errorType, entries: null);

    public bool HasSameAnswer(SnapshotQueryObservation other)
    {
        if (Kind != other.Kind || Succeeded != other.Succeeded || BooleanResult != other.BooleanResult ||
            !string.Equals(ContentVersion, other.ContentVersion, StringComparison.Ordinal) ||
            !string.Equals(ErrorType, other.ErrorType, StringComparison.Ordinal) ||
            Entries.Count != other.Entries.Count)
        {
            return false;
        }

        for (var index = 0; index < Entries.Count; index++)
        {
            if (!string.Equals(Entries[index], other.Entries[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public string DescribeAnswer()
    {
        if (Kind is SnapshotQueryKind.FileExists or SnapshotQueryKind.DirectoryExists)
        {
            return BooleanResult == true ? "true" : "false";
        }

        if (!Succeeded)
        {
            return "missing/error:" + (ErrorType ?? "unknown");
        }

        if (Kind == SnapshotQueryKind.ReadAllBytes)
        {
            return "content:" + (ContentVersion ?? string.Empty);
        }

        return "entries:" + Entries.Count.ToString(CultureInfo.InvariantCulture) + ":[" +
               string.Join("\u001f", Entries) + "]";
    }
}

internal readonly record struct SnapshotQueryKey(SnapshotQueryKind Kind, string Path);

internal sealed class SnapshotQueryKeyComparer(StringComparer pathComparer) : IEqualityComparer<SnapshotQueryKey>
{
    public bool Equals(SnapshotQueryKey x, SnapshotQueryKey y) =>
        x.Kind == y.Kind && pathComparer.Equals(x.Path, y.Path);

    public int GetHashCode(SnapshotQueryKey obj) =>
        HashCode.Combine(obj.Kind, pathComparer.GetHashCode(obj.Path));
}

internal sealed record SnapshotReferenceDirectiveObservation(string Name, int SpanStart, int SpanLength);

internal sealed record SnapshotModuleEdgeObservation(
    int Ordinal,
    int SpanStart,
    int SpanLength,
    string Kind,
    string RawSpecifier,
    string Specifier,
    string? ResolvedPath);

internal sealed record SnapshotImportTypeReferenceObservation(
    string RawSpecifier,
    string Specifier,
    int SpanStart,
    int SpanLength,
    string ResolvedPath,
    string ResolutionMode);

internal sealed record SnapshotReferenceTypeEdgeObservation(
    string OwnerPath,
    string TypeName,
    int SpanStart,
    int SpanLength,
    string ResolutionMode,
    string? TargetPath,
    int DiagnosticCode);

internal sealed record SnapshotModuleObservation
{
    public SnapshotModuleObservation(
        string path,
        bool isDeclarationFile,
        bool isJsonFile,
        bool isTypeDirectiveFile,
        bool isGeneratedLibrary,
        bool isExternalModule,
        string impliedNodeFormat,
        IEnumerable<SnapshotReferenceDirectiveObservation> referencePaths,
        IEnumerable<SnapshotReferenceDirectiveObservation> referenceLibraries,
        IEnumerable<SnapshotModuleEdgeObservation> edges,
        IEnumerable<SnapshotImportTypeReferenceObservation>? importTypeReferences = null,
        bool affectsGlobalScope = false,
        bool hasGlobalAugmentation = false,
        bool hasUnresolvedModuleAugmentation = false)
    {
        Path = path;
        IsDeclarationFile = isDeclarationFile;
        IsJsonFile = isJsonFile;
        IsTypeDirectiveFile = isTypeDirectiveFile;
        IsGeneratedLibrary = isGeneratedLibrary;
        IsExternalModule = isExternalModule;
        ImpliedNodeFormat = impliedNodeFormat;
        ReferencePaths = SnapshotCollections.Copy(referencePaths);
        ReferenceLibraries = SnapshotCollections.Copy(referenceLibraries);
        Edges = SnapshotCollections.Copy(edges);
        ImportTypeReferences = SnapshotCollections.Copy(importTypeReferences ?? []);
        AffectsGlobalScope = affectsGlobalScope;
        HasGlobalAugmentation = hasGlobalAugmentation;
        HasUnresolvedModuleAugmentation = hasUnresolvedModuleAugmentation;
    }

    public string Path { get; }

    public bool IsDeclarationFile { get; }

    public bool IsJsonFile { get; }

    public bool IsTypeDirectiveFile { get; }

    public bool IsGeneratedLibrary { get; }

    public bool IsExternalModule { get; }

    public string ImpliedNodeFormat { get; }

    public IReadOnlyList<SnapshotReferenceDirectiveObservation> ReferencePaths { get; }

    public IReadOnlyList<SnapshotReferenceDirectiveObservation> ReferenceLibraries { get; }

    public IReadOnlyList<SnapshotModuleEdgeObservation> Edges { get; }

    public IReadOnlyList<SnapshotImportTypeReferenceObservation> ImportTypeReferences { get; }

    /// <summary>
    /// True when this module has a process-wide declaration surface: scripts, declarations,
    /// automatic type directives, generated libraries, namespaces/modules, or global/UMD
    /// augmentations. Semantic reuse must fail closed while any such surface can change.
    /// </summary>
    public bool AffectsGlobalScope { get; }

    /// <summary>
    /// True when the module has a top-level <c>declare global</c> augmentation. Changes to a
    /// project dependency referenced by such a module can affect disconnected global consumers.
    /// </summary>
    public bool HasGlobalAugmentation { get; }

    /// <summary>
    /// True when an external-module string-literal module augmentation declaration could not be
    /// resolved to a file. Its ambient target surface cannot be proven closed, so its project
    /// dependencies must remain guarded.
    /// </summary>
    public bool HasUnresolvedModuleAugmentation { get; }
}

internal sealed record SnapshotModuleGraphObservation
{
    public SnapshotModuleGraphObservation(
        IEnumerable<string> modulePaths,
        IEnumerable<SnapshotModuleObservation> modules,
        IEnumerable<SnapshotReferenceTypeEdgeObservation>? referenceTypeEdges = null,
        int parseErrorModuleCount = 0)
    {
        ModulePaths = SnapshotCollections.Copy(modulePaths);
        Modules = SnapshotCollections.Copy(modules);
        ReferenceTypeEdges = SnapshotCollections.Copy(referenceTypeEdges ?? []);
        ParseErrorModuleCount = parseErrorModuleCount;
    }

    public IReadOnlyList<string> ModulePaths { get; }

    public IReadOnlyList<SnapshotModuleObservation> Modules { get; }

    public IReadOnlyList<SnapshotReferenceTypeEdgeObservation> ReferenceTypeEdges { get; }

    /// <summary>
    /// Number of modules carrying parser/JSON errors at graph-capture time. The planner treats a
    /// nonzero count in either snapshot as an unsafe semantic reuse boundary.
    /// </summary>
    public int ParseErrorModuleCount { get; }

    public int EdgeCount =>
        Modules.Sum(static module => module.Edges.Count + module.ImportTypeReferences.Count) +
        ReferenceTypeEdges.Count;
}

internal sealed record SnapshotLibraryObservation
{
    public SnapshotLibraryObservation(
        IEnumerable<string> referencedLibraries,
        IEnumerable<string> loadedBundledLibraries,
        IEnumerable<SnapshotConfigFileObservation> explicitDeclarationFiles)
    {
        ReferencedLibraries = SnapshotCollections.Copy(referencedLibraries);
        LoadedBundledLibraries = SnapshotCollections.Copy(loadedBundledLibraries);
        ExplicitDeclarationFiles = SnapshotCollections.Copy(explicitDeclarationFiles);
    }

    public IReadOnlyList<string> ReferencedLibraries { get; }

    public IReadOnlyList<string> LoadedBundledLibraries { get; }

    public IReadOnlyList<SnapshotConfigFileObservation> ExplicitDeclarationFiles { get; }
}

internal sealed class SnapshotObservation
{
    internal const int CurrentSchemaVersion = 4;

    public SnapshotObservation(
        long generation,
        string compilerFingerprint,
        SnapshotConfigObservation config,
        IEnumerable<SnapshotFileObservation> files,
        IEnumerable<SnapshotQueryObservation> queries,
        SnapshotModuleGraphObservation graph,
        SnapshotLibraryObservation libraries,
        IEnumerable<string>? incompleteReasons = null,
        int schemaVersion = CurrentSchemaVersion)
    {
        ArgumentNullException.ThrowIfNull(compilerFingerprint);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(libraries);
        SchemaVersion = schemaVersion;
        Generation = generation;
        CompilerFingerprint = compilerFingerprint;
        Config = config;
        Files = SnapshotCollections.Copy(files.OrderBy(static file => file.Path, StringComparer.Ordinal));
        Queries = SnapshotCollections.Copy(
            queries.OrderBy(static query => query.Kind.ToString(), StringComparer.Ordinal)
                .ThenBy(static query => query.Path, StringComparer.Ordinal)
                .ThenBy(static query => query.DescribeAnswer(), StringComparer.Ordinal));
        Graph = graph;
        Libraries = libraries;
        IncompleteReasons = SnapshotCollections.Copy(
            (incompleteReasons ?? [])
                .Where(static reason => !string.IsNullOrWhiteSpace(reason))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static reason => reason, StringComparer.Ordinal));
    }

    public int SchemaVersion { get; }

    public long Generation { get; }

    public string CompilerFingerprint { get; }

    public SnapshotConfigObservation Config { get; }

    public IReadOnlyList<SnapshotFileObservation> Files { get; }

    public IReadOnlyList<SnapshotQueryObservation> Queries { get; }

    public SnapshotModuleGraphObservation Graph { get; }

    public SnapshotLibraryObservation Libraries { get; }

    public IReadOnlyList<string> IncompleteReasons { get; }

    public bool IsComplete => IncompleteReasons.Count == 0;
}

internal static class SnapshotObservationBuilder
{
    private static readonly PropertyInfo[] OptionProperties = typeof(CompilerOptions)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(static property => property.CanRead && property.GetIndexParameters().Length == 0)
        .OrderBy(static property => property.Name, StringComparer.Ordinal)
        .ToArray();
    private static readonly Lazy<string> CachedCompilerFingerprint =
        new(ComputeCompilerFingerprintCore, LazyThreadSafetyMode.ExecutionAndPublication);

    public static SnapshotObservation Capture(
        long generation,
        CompilerProject project,
        IEnumerable<SnapshotFileObservation> files,
        IEnumerable<SnapshotQueryObservation> queries,
        SnapshotModuleGraphObservation graph,
        SnapshotLibraryObservation libraries,
        IEnumerable<SnapshotConfigFileObservation> configFiles,
        IEnumerable<string>? incompleteReasons = null,
        string? compilerFingerprint = null)
    {
        var fileArray = files.ToArray();
        var config = CaptureConfig(project, configFiles);
        return new SnapshotObservation(
            generation,
            compilerFingerprint ?? ComputeCompilerFingerprint(),
            config,
            fileArray,
            queries,
            graph,
            libraries,
            incompleteReasons);
    }

    public static SnapshotConfigObservation CaptureConfig(
        CompilerProject project,
        IEnumerable<SnapshotConfigFileObservation> configFiles)
    {
        var options = OptionProperties
            .Select(property => DescribeOption(property.Name, property.GetValue(project.Options)))
            .ToArray();
        var pathMapping = CapturePathMapping(project.Options);
        var inclusionReasons = project.FileInclusionReasons
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => new SnapshotInclusionReasonObservation(pair.Key, pair.Value));
        var diagnostics = project.ConfigDiagnostics.Select(static diagnostic => new SnapshotDiagnosticObservation(
            diagnostic.FilePath,
            diagnostic.Span.Start,
            diagnostic.Span.Length,
            diagnostic.Severity.ToString(),
            diagnostic.Code,
            diagnostic.Message));
        var orderedConfigFiles = configFiles
            .GroupBy(static file => file.Path, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Select(static group => group.Last())
            .OrderBy(static file => file.Path, StringComparer.Ordinal);
        return new SnapshotConfigObservation(
            Path.GetFullPath(project.ConfigPath),
            Path.GetFullPath(project.Directory),
            options,
            pathMapping,
            project.SourceFiles.Select(Path.GetFullPath),
            inclusionReasons,
            project.TypeDirectiveFiles.OrderBy(static path => path, StringComparer.Ordinal),
            diagnostics,
            orderedConfigFiles);
    }

    public static SnapshotModuleGraphObservation CaptureGraph(
        ModuleGraph graph,
        IReadOnlyList<CompilationObservedReferenceTypeEdge>? referenceTypeEdges = null,
        int? parseErrorModuleCount = null)
    {
        var effectiveParseErrorModuleCount = parseErrorModuleCount ??
            graph.Modules.Count(static module => module.Diagnostics.HasErrors);
        var modules = new List<SnapshotModuleObservation>(graph.Modules.Count);
        var modulePaths = new List<string>(graph.Modules.Count);
        foreach (var module in graph.Modules)
        {
            modulePaths.Add(module.FilePath);
            var referencePaths = ModuleGraph.EnumerateReferencePathDirectiveSpans(module.Source)
                .Select(static directive => new SnapshotReferenceDirectiveObservation(
                    directive.PathText,
                    directive.PathSpan.Start,
                    directive.PathSpan.Length));
            var referenceLibs = ModuleGraph.GetReferencedLibraryDirectives(module)
                .Select(static directive => new SnapshotReferenceDirectiveObservation(
                    directive.Name,
                    directive.Span.Start,
                    directive.Span.Length));
            var orderedEdges = module.Edges
                .Select(pair => DescribeEdge(pair.Key, pair.Value))
                .OrderBy(static edge => edge.SpanStart)
                .ThenBy(static edge => edge.SpanLength)
                .ThenBy(static edge => edge.Kind, StringComparer.Ordinal)
                .ThenBy(static edge => edge.RawSpecifier, StringComparer.Ordinal)
                .ThenBy(static edge => edge.Specifier, StringComparer.Ordinal)
                .ThenBy(static edge => edge.ResolvedPath ?? string.Empty, StringComparer.Ordinal)
                .Select((edge, index) => edge with { Ordinal = index })
                .ToArray();
            var importTypeReferences = module.ImportTypeReferences
                .Select(static reference => new SnapshotImportTypeReferenceObservation(
                    reference.RawSpecifier,
                    reference.Specifier,
                    reference.SpecifierSpan.Start,
                    reference.SpecifierSpan.Length,
                    reference.ResolvedFilePath,
                    reference.ResolutionMode.ToString()))
                .OrderBy(static reference => reference.SpanStart)
                .ThenBy(static reference => reference.SpanLength)
                .ThenBy(static reference => reference.Specifier, StringComparer.Ordinal)
                .ThenBy(static reference => reference.ResolvedPath, StringComparer.Ordinal)
                .ThenBy(static reference => reference.ResolutionMode, StringComparer.Ordinal)
                .ToArray();
            var affectsGlobalScope =
                module.IsDeclarationFile ||
                module.IsTypeDirectiveFile ||
                module.IsGeneratedLibrary ||
                !module.Syntax.IsExternalModule ||
                module.Syntax.Statements.Any(static statement =>
                    statement is ModuleDeclarationSyntax or NamespaceExportDeclarationSyntax);
            var hasGlobalAugmentation = false;
            var hasUnresolvedModuleAugmentation = false;
            foreach (var statement in module.Syntax.Statements)
            {
                if (statement is not ModuleDeclarationSyntax declaration)
                {
                    continue;
                }

                if (declaration.Keyword == SyntaxKind.GlobalKeyword)
                {
                    hasGlobalAugmentation = true;
                }

                if (module.Syntax.IsExternalModule &&
                    declaration.Name is LiteralExpressionSyntax &&
                    declaration.ModuleBlock is not null &&
                    (module.IsDeclarationFile || (declaration.Modifiers & SyntaxModifiers.Declare) != 0) &&
                    (!module.Edges.TryGetValue(declaration, out var augmentationEdge) ||
                     augmentationEdge.Resolution is null))
                {
                    hasUnresolvedModuleAugmentation = true;
                }
            }

            modules.Add(new SnapshotModuleObservation(
                module.FilePath,
                module.IsDeclarationFile,
                module.IsJsonFile,
                module.IsTypeDirectiveFile,
                module.IsGeneratedLibrary,
                module.Syntax.IsExternalModule,
                module.ImpliedNodeFormat.ToString(),
                referencePaths,
                referenceLibs,
                orderedEdges,
                importTypeReferences,
                affectsGlobalScope,
                hasGlobalAugmentation,
                hasUnresolvedModuleAugmentation));
        }

        var observedReferenceTypeEdges = (referenceTypeEdges ?? [])
            .Select(static edge => new SnapshotReferenceTypeEdgeObservation(
                edge.OwnerPath,
                edge.TypeName,
                edge.SpanStart,
                edge.SpanLength,
                edge.ResolutionMode,
                edge.TargetPath,
                edge.DiagnosticCode))
            .OrderBy(static edge => edge.OwnerPath, StringComparer.Ordinal)
            .ThenBy(static edge => edge.SpanStart)
            .ThenBy(static edge => edge.SpanLength)
            .ThenBy(static edge => edge.TypeName, StringComparer.Ordinal)
            .ToArray();
        return new SnapshotModuleGraphObservation(
            modulePaths,
            modules,
            observedReferenceTypeEdges,
            effectiveParseErrorModuleCount);
    }

    public static SnapshotLibraryObservation CaptureLibraries(
        IReadOnlyList<string> referencedLibraries,
        IReadOnlyList<string> loadedBundledLibraries,
        SnapshotModuleGraphObservation graph,
        IReadOnlyList<SnapshotFileObservation> files)
    {
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var filesByPath = files.ToDictionary(static file => file.Path, pathComparer);
        var explicitDeclarations = graph.Modules
            .Where(static module => module.IsDeclarationFile && !module.IsGeneratedLibrary)
            .Select(module => filesByPath.TryGetValue(module.Path, out var file)
                ? new SnapshotConfigFileObservation(module.Path, file.ContentVersion)
                : new SnapshotConfigFileObservation(module.Path, "sha256:" + new string('0', 64)))
            .GroupBy(static file => file.Path, pathComparer)
            .Select(static group => group.Last())
            .OrderBy(static file => file.Path, StringComparer.Ordinal);
        return new SnapshotLibraryObservation(referencedLibraries, loadedBundledLibraries, explicitDeclarations);
    }

    public static string ComputeCompilerFingerprint() => CachedCompilerFingerprint.Value;

    private static string ComputeCompilerFingerprintCore()
    {
        var parts = new List<string>
        {
            CompilerVersion.Product,
            CompilerVersion.Version,
            typeof(Compiler).Assembly.GetName().Name ?? string.Empty,
        };
        var assembly = typeof(Compiler).Assembly;
        foreach (var resourceName in assembly.GetManifestResourceNames().OrderBy(static name => name, StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                parts.Add(resourceName + ":missing");
                continue;
            }

            parts.Add(resourceName);
            parts.Add("sha256:" + Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant());
        }

        return SnapshotHash.ComputeFingerprint("compiler-v1", parts);
    }

    private static SnapshotPathMappingObservation CapturePathMapping(CompilerOptions options) =>
        new(
            options.BaseUrl,
            options.PathsBasePath,
            options.Paths.Select(static pair => new SnapshotPathMappingEntry(pair.Key, pair.Value)),
            options.RootDirs,
            options.ModuleSuffixes,
            options.CustomConditions,
            options.TypeRoots,
            options.Types,
            options.Lib,
            options.Target,
            options.Module,
            options.EffectiveModuleResolutionKind,
            options.EffectiveResolveJsonModule,
            options.EffectiveResolvePackageJsonExports,
            options.EffectiveResolvePackageJsonImports,
            options.EffectiveAllowSyntheticDefaultImports,
            options.EffectiveEsModuleInterop);

    private static SnapshotOptionObservation DescribeOption(string name, object? value)
    {
        switch (value)
        {
            case null:
                return new SnapshotOptionObservation(name, "null", string.Empty);
            case bool boolean:
                return new SnapshotOptionObservation(name, "bool", boolean ? "true" : "false");
            case string text:
                return new SnapshotOptionObservation(name, "string", text);
            case IReadOnlyDictionary<string, IReadOnlyList<string>> map:
            {
                var items = map.Select(pair => EncodeMapEntry(pair.Key, pair.Value));
                return new SnapshotOptionObservation(name, "string-list-map", string.Empty, items);
            }
            case IEnumerable<string> sequence:
                return new SnapshotOptionObservation(name, "string-list", string.Empty, sequence);
            default:
                return new SnapshotOptionObservation(
                    name,
                    value.GetType().FullName ?? value.GetType().Name,
                    Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
        }
    }

    private static string EncodeMapEntry(string key, IReadOnlyList<string> targets)
    {
        var builder = new StringBuilder();
        AppendPart(builder, key);
        AppendPart(builder, targets.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var target in targets)
        {
            AppendPart(builder, target);
        }

        return builder.ToString();
    }

    private static void AppendPart(StringBuilder builder, string value)
    {
        builder.Append(value.Length.ToString(CultureInfo.InvariantCulture))
            .Append(':')
            .Append(value)
            .Append(';');
    }

    private static SnapshotModuleEdgeObservation DescribeEdge(SyntaxNode node, ModuleEdge edge)
    {
        var kind = ClassifyEdge(node, edge);
        return new SnapshotModuleEdgeObservation(
            Ordinal: 0,
            edge.SpecifierSpan.Start,
            edge.SpecifierSpan.Length,
            kind,
            edge.RawSpecifier,
            edge.Specifier,
            edge.Resolution?.FilePath);
    }

    private static string ClassifyEdge(SyntaxNode node, ModuleEdge edge)
    {
        var isJson = edge.Resolution?.FilePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == true;
        switch (node)
        {
            case ImportDeclarationSyntax import:
            {
                var typeOnly = import.IsTypeOnly ||
                    (import.DefaultImport is null && import.NamespaceImport is null &&
                     import.NamedImports.Count > 0 && import.NamedImports.All(static item => item.IsTypeOnly));
                return isJson
                    ? typeOnly ? "json-type-import" : "json-import"
                    : typeOnly ? "import-type-only" : "import-value";
            }
            case ImportEqualsDeclarationSyntax importEquals:
                return importEquals.IsTypeOnly ? "import-equals-type-only" : "import-equals-require";
            case ExportDeclarationSyntax export:
            {
                var typeOnly = export.IsTypeOnly ||
                    (export.NamedExports.Count > 0 && export.NamedExports.All(static item => item.IsTypeOnly));
                return isJson
                    ? typeOnly ? "json-type-reexport" : "json-reexport"
                    : typeOnly ? "reexport-type-only" : "reexport-value";
            }
            case ModuleDeclarationSyntax:
                return "module-augmentation";
            case CallExpressionSyntax:
                return "dynamic-import";
            default:
                return edge.IsImport ? "import-value" : "reexport-value";
        }
    }
}

internal static class SnapshotCollections
{
    public static IReadOnlyList<T> Copy<T>(IEnumerable<T> items) =>
        Array.AsReadOnly(items.ToArray());
}

internal static class SnapshotHash
{
    public static string Sha256Version(byte[] bytes) =>
        "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string ComputeFingerprint(string domain, IEnumerable<string> parts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, domain);
        foreach (var part in parts)
        {
            Append(hash, part);
        }

        return "sha256:" + Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void Append(IncrementalHash hash, string value)
    {
        hash.AppendData(Encoding.UTF8.GetBytes(value.Length.ToString(CultureInfo.InvariantCulture)));
        hash.AppendData(":"u8);
        hash.AppendData(Encoding.UTF8.GetBytes(value));
        hash.AppendData(";"u8);
    }
}

internal sealed class ObservationFileSystem : IFileSystem
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly object _gate = new();
    private readonly IFileSystem _inner;
    private readonly Dictionary<SnapshotQueryKey, SnapshotQueryObservation> _queries =
        new(new SnapshotQueryKeyComparer(PathComparer));
    private readonly HashSet<SnapshotQueryKey> _conflicts = new(new SnapshotQueryKeyComparer(PathComparer));
    private readonly HashSet<string> _configReads = new(PathComparer);
    private bool _captureConfigReads;

    public ObservationFileSystem(IFileSystem inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    }

    public void BeginConfigFileReads()
    {
        lock (_gate)
        {
            _configReads.Clear();
            _captureConfigReads = true;
        }
    }

    public IReadOnlyList<SnapshotConfigFileObservation> EndConfigFileReads()
    {
        lock (_gate)
        {
            _captureConfigReads = false;
            var result = new List<SnapshotConfigFileObservation>(_configReads.Count);
            foreach (var path in _configReads)
            {
                if (_queries.TryGetValue(new SnapshotQueryKey(SnapshotQueryKind.ReadAllBytes, path), out var query))
                {
                    result.Add(new SnapshotConfigFileObservation(path, query.ContentVersion ?? string.Empty));
                }
            }

            return Array.AsReadOnly(result.OrderBy(static file => file.Path, StringComparer.Ordinal).ToArray());
        }
    }

    public bool FileExists(string path)
    {
        if (CompilationFileSystem.IsPathCasingProbe) return _inner.FileExists(path);
        var key = NormalizeFile(path);
        try
        {
            var result = _inner.FileExists(path);
            Record(SnapshotQueryObservation.FileExists(key, result));
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Record(SnapshotQueryObservation.Failed(SnapshotQueryKind.FileExists, key, exception.GetType().Name));
            throw;
        }
    }

    public bool DirectoryExists(string path)
    {
        if (CompilationFileSystem.IsPathCasingProbe) return _inner.DirectoryExists(path);
        var key = NormalizeDirectory(path);
        try
        {
            var result = _inner.DirectoryExists(path);
            Record(SnapshotQueryObservation.DirectoryExists(key, result));
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Record(SnapshotQueryObservation.Failed(SnapshotQueryKind.DirectoryExists, key, exception.GetType().Name));
            throw;
        }
    }

    public byte[] ReadAllBytes(string path)
    {
        if (CompilationFileSystem.IsPathCasingProbe) return _inner.ReadAllBytes(path);
        var key = NormalizeFile(path);
        try
        {
            var bytes = _inner.ReadAllBytes(path);
            Record(SnapshotQueryObservation.ReadAllBytesFound(key, SnapshotHash.Sha256Version(bytes)), trackConfigRead: true);
            return bytes;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Record(SnapshotQueryObservation.ReadAllBytesMissing(key, exception.GetType().Name));
            throw;
        }
    }

    public IEnumerable<string> EnumerateFiles(string directory)
    {
        if (CompilationFileSystem.IsPathCasingProbe) return _inner.EnumerateFiles(directory);
        var key = NormalizeDirectory(directory);
        try
        {
            var raw = _inner.EnumerateFiles(directory).ToArray();
            var entries = raw.Select(NormalizeFile).OrderBy(static item => item, StringComparer.Ordinal).ToArray();
            Record(SnapshotQueryObservation.Enumerated(SnapshotQueryKind.EnumerateFiles, key, entries));
            return raw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Record(SnapshotQueryObservation.EnumerateMissing(SnapshotQueryKind.EnumerateFiles, key, exception.GetType().Name));
            throw;
        }
    }

    public IEnumerable<string> EnumerateDirectories(string directory)
    {
        if (CompilationFileSystem.IsPathCasingProbe) return _inner.EnumerateDirectories(directory);
        var key = NormalizeDirectory(directory);
        try
        {
            var raw = _inner.EnumerateDirectories(directory).ToArray();
            var entries = raw.Select(NormalizeDirectory).OrderBy(static item => item, StringComparer.Ordinal).ToArray();
            Record(SnapshotQueryObservation.Enumerated(SnapshotQueryKind.EnumerateDirectories, key, entries));
            return raw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Record(SnapshotQueryObservation.EnumerateMissing(SnapshotQueryKind.EnumerateDirectories, key, exception.GetType().Name));
            throw;
        }
    }

    public IReadOnlyList<SnapshotQueryObservation> GetQueries()
    {
        lock (_gate)
        {
            return Array.AsReadOnly(_queries.Values
                .OrderBy(static query => query.Kind.ToString(), StringComparer.Ordinal)
                .ThenBy(static query => query.Path, StringComparer.Ordinal)
                .ThenBy(static query => query.DescribeAnswer(), StringComparer.Ordinal)
                .ToArray());
        }
    }

    public IReadOnlyList<string> GetIncompleteReasons(long uncapturedQueryCount)
    {
        lock (_gate)
        {
            var reasons = new List<string>();
            if (uncapturedQueryCount > 0)
            {
                reasons.Add("UncapturedQueryCount:" + uncapturedQueryCount.ToString(CultureInfo.InvariantCulture));
            }

            foreach (var conflict in _conflicts)
            {
                reasons.Add("RepeatedQueryConflict:" + conflict.Kind + ":" + conflict.Path);
            }

            return Array.AsReadOnly(reasons.OrderBy(static reason => reason, StringComparer.Ordinal).ToArray());
        }
    }

    /// <summary>
    /// Re-evaluates prior-generation open-world queries that the lighter graph-only capture did
    /// not reach, recording their current answers against the same virtual file system. This
    /// keeps checker-only ambient import-type probes in the closed-world query differential:
    /// answer flips still fail closed, while unchanged negative probes do not masquerade as a
    /// removed query surface.
    /// </summary>
    internal void ReplayMissingQueries(IReadOnlyList<SnapshotQueryObservation> previousQueries)
    {
        var missing = new List<SnapshotQueryObservation>();
        lock (_gate)
        {
            foreach (var query in previousQueries)
            {
                if (!_queries.ContainsKey(new SnapshotQueryKey(query.Kind, query.Path)))
                {
                    missing.Add(query);
                }
            }
        }

        foreach (var query in missing)
        {
            try
            {
                switch (query.Kind)
                {
                    case SnapshotQueryKind.FileExists:
                        _ = FileExists(query.Path);
                        break;
                    case SnapshotQueryKind.DirectoryExists:
                        _ = DirectoryExists(query.Path);
                        break;
                    case SnapshotQueryKind.ReadAllBytes:
                        _ = ReadAllBytes(query.Path);
                        break;
                    case SnapshotQueryKind.EnumerateFiles:
                        _ = EnumerateFiles(query.Path).ToArray();
                        break;
                    case SnapshotQueryKind.EnumerateDirectories:
                        _ = EnumerateDirectories(query.Path).ToArray();
                        break;
                }
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or FileNotFoundException or DirectoryNotFoundException)
            {
                // The failed observation is recorded by the public probe above.
            }
        }
    }

    private void Record(SnapshotQueryObservation observation, bool trackConfigRead = false)
    {
        lock (_gate)
        {
            var key = new SnapshotQueryKey(observation.Kind, observation.Path);
            if (_queries.TryGetValue(key, out var existing))
            {
                if (!existing.HasSameAnswer(observation))
                {
                    _conflicts.Add(key);
                }
            }
            else
            {
                _queries.Add(key, observation);
            }

            if (trackConfigRead && observation.Succeeded && _captureConfigReads)
            {
                _configReads.Add(observation.Path);
            }
        }
    }

    private static string NormalizeFile(string path) => Path.GetFullPath(path);

    private static string NormalizeDirectory(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
