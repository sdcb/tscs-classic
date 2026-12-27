using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class ProjectSnapshotDiffTests
{
    private static readonly string SyntheticRoot = Path.Combine(Path.GetTempPath(), "tscs-snapshot-diff-unit");
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    [Fact]
    public void Compute_SameObservationIsNoOp_AndOverlayFlagAloneDoesNotInvalidate()
    {
        var path = Path.Combine(SyntheticRoot, "src", "main.ts");
        var previous = CreateObservation(
            generation: 4,
            files: [new SnapshotFileObservation(path, 16, Sha("main"), IsOverlay: false)],
            queries: [SnapshotQueryObservation.FileExists(path, true)]);
        var same = CreateObservation(
            generation: 5,
            files: [new SnapshotFileObservation(path, 16, Sha("main"), IsOverlay: true)],
            queries: [SnapshotQueryObservation.FileExists(path, true)]);

        var noOp = SnapshotDiff.Compute(previous, previous);
        Assert.True(noOp.IsNoOp);
        Assert.False(noOp.RequiresFullRebuild);
        Assert.Equal(4, noOp.FromGeneration);
        Assert.Equal(4, noOp.ToGeneration);
        Assert.Empty(noOp.Reasons);

        var overlayMetadataOnly = SnapshotDiff.Compute(previous, same);
        Assert.True(overlayMetadataOnly.IsNoOp);
        Assert.Empty(overlayMetadataOnly.FileChanges);
        Assert.Empty(overlayMetadataOnly.Reasons);
        Assert.Equal(4, overlayMetadataOnly.FromGeneration);
        Assert.Equal(5, overlayMetadataOnly.ToGeneration);
    }

    [Fact]
    public void Compute_ReportsCreateModifyDeleteAndRenameByContentHash()
    {
        var modified = Path.Combine(SyntheticRoot, "src", "a.ts");
        var removed = Path.Combine(SyntheticRoot, "src", "old.ts");
        var created = Path.Combine(SyntheticRoot, "src", "renamed.ts");
        var previous = CreateObservation(
            generation: 1,
            files:
            [
                new SnapshotFileObservation(modified, 10, Sha("before"), IsOverlay: false),
                new SnapshotFileObservation(removed, 13, Sha("renamed-body"), IsOverlay: false),
            ]);
        var next = CreateObservation(
            generation: 2,
            files:
            [
                new SnapshotFileObservation(modified, 11, Sha("after!"), IsOverlay: true),
                new SnapshotFileObservation(created, 13, Sha("renamed-body"), IsOverlay: true),
            ]);

        var diff = SnapshotDiff.Compute(previous, next);

        Assert.False(diff.IsNoOp);
        Assert.True(diff.RequiresFullRebuild);
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.FileContentChanged, modified));
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.FileDeleted, removed));
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.FileCreated, created));
        Assert.Equal(
            [SnapshotFileChangeKind.Modified, SnapshotFileChangeKind.Deleted, SnapshotFileChangeKind.Created],
            diff.FileChanges.Select(static change => change.Kind).ToArray());
        var modifiedChange = diff.FileChanges.Single(change => PathComparer.Equals(change.Path, modified));
        Assert.Equal(10, modifiedChange.PreviousLength);
        Assert.Equal(11, modifiedChange.NextLength);
        Assert.Equal(Sha("before"), modifiedChange.PreviousContentVersion);
        Assert.Equal(Sha("after!"), modifiedChange.NextContentVersion);
        Assert.Equal(
            diff.FileChanges.Select(static change => change.Path).OrderBy(static path => path, StringComparer.Ordinal),
            diff.FileChanges.Select(static change => change.Path));
    }

    [Fact]
    public void Compute_ReportsConfigExplicitMarkersPathOrderAndConfigFileHashes()
    {
        var previousConfig = CreateConfig(
            options:
            [
                new SnapshotOptionObservation("Target", "string", "es2022"),
                new SnapshotOptionObservation("HasExplicitTarget", "bool", "false"),
                new SnapshotOptionObservation("Strict", "null", string.Empty),
                new SnapshotOptionObservation("Paths", "string-list-map", string.Empty),
            ],
            pathMapping: CreatePathMapping(paths: [new SnapshotPathMappingEntry("@/*", ["src/*", "gen/*"])]),
            sourceFiles: [Path.Combine(SyntheticRoot, "src", "a.ts"), Path.Combine(SyntheticRoot, "src", "b.ts")],
            configFiles: [new SnapshotConfigFileObservation(PathOf("tsconfig.json"), Sha("config-1"))]);
        var nextConfig = CreateConfig(
            options:
            [
                new SnapshotOptionObservation("Target", "string", "es2022"),
                new SnapshotOptionObservation("HasExplicitTarget", "bool", "true"),
                new SnapshotOptionObservation("Strict", "bool", "false"),
                new SnapshotOptionObservation("Paths", "string-list-map", string.Empty),
            ],
            pathMapping: CreatePathMapping(paths: [new SnapshotPathMappingEntry("@/*", ["gen/*", "src/*"])]),
            sourceFiles: [Path.Combine(SyntheticRoot, "src", "b.ts"), Path.Combine(SyntheticRoot, "src", "a.ts")],
            configFiles: [new SnapshotConfigFileObservation(PathOf("tsconfig.json"), Sha("config-2"))]);
        var diff = SnapshotDiff.Compute(
            CreateObservation(generation: 1, config: previousConfig),
            CreateObservation(generation: 2, config: nextConfig));

        Assert.True(diff.PathMappingChanged);
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.PathMappingChanged));
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.ConfigChanged));
        Assert.Contains(diff.ConfigChanges, static change => change.Field == "options.HasExplicitTarget");
        Assert.Contains(diff.ConfigChanges, static change => change.Field == "options.Strict");
        Assert.Contains(diff.ConfigChanges, static change => change.Field == "sourceFiles");
        Assert.Contains(diff.ConfigChanges, static change => change.Field == "configFiles");
        Assert.Contains(diff.ConfigChanges, static change => change.Field == "pathMapping");
        var pathMappingReason = diff.Reasons.Single(static reason => reason.Kind == SnapshotDiffReasonKind.PathMappingChanged);
        Assert.Contains("paths", pathMappingReason.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("options.Paths", diff.ConfigChanges.Select(static change => change.Field));
    }

    [Fact]
    public void Compute_TracksModulePathOrderAndPreservesEdgeKinds()
    {
        var a = Path.Combine(SyntheticRoot, "src", "a.ts");
        var b = Path.Combine(SyntheticRoot, "src", "b.ts");
        var previousGraph = new SnapshotModuleGraphObservation(
            [a, b],
            [
                CreateModule(a, new SnapshotModuleEdgeObservation(0, 10, 8, "import-value", "\"./b\"", "./b", b)),
                CreateModule(b),
            ]);
        var nextGraph = new SnapshotModuleGraphObservation(
            [b, a],
            [
                CreateModule(b),
                CreateModule(a, new SnapshotModuleEdgeObservation(0, 10, 8, "import-type-only", "\"./b\"", "./b", b)),
            ]);

        var diff = SnapshotDiff.Compute(
            CreateObservation(generation: 1, graph: previousGraph),
            CreateObservation(generation: 2, graph: nextGraph));

        Assert.True(diff.ModuleOrderChanged);
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.ModuleOrderChanged));
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.EdgeChanged));
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.ModuleGraphChanged));
        Assert.Contains(diff.EdgeChanges, static change => change.ChangeKind == "Removed" && change.Previous!.Contains("import-value", StringComparison.Ordinal));
        Assert.Contains(diff.EdgeChanges, static change => change.ChangeKind == "Added" && change.Next!.Contains("import-type-only", StringComparison.Ordinal));
        Assert.Contains(a, diff.ChangedModules);
        Assert.Contains(diff.Reasons, static reason => reason.Detail.Contains("import-type-only", StringComparison.Ordinal));
    }

    [Fact]
    public void Compute_FlipsNegativeQueriesAndDistinguishesMissingFromEmptyEnumeration()
    {
        var missingFile = PathOf("src", "missing.ts");
        var missingDirectory = PathOf("src", "missing-dir");
        var emptyDirectory = PathOf("src", "empty-dir");
        var oldSurface = PathOf("src", "old-surface.ts");
        var newSurface = PathOf("src", "new-surface");
        var previous = CreateObservation(
            queries:
            [
                SnapshotQueryObservation.FileExists(missingFile, false),
                SnapshotQueryObservation.DirectoryExists(missingDirectory, false),
                SnapshotQueryObservation.ReadAllBytesMissing(missingFile),
                SnapshotQueryObservation.EnumerateMissing(SnapshotQueryKind.EnumerateFiles, missingDirectory),
                SnapshotQueryObservation.Enumerated(SnapshotQueryKind.EnumerateFiles, emptyDirectory, []),
                SnapshotQueryObservation.FileExists(oldSurface, true),
            ]);
        var next = CreateObservation(
            queries:
            [
                SnapshotQueryObservation.FileExists(missingFile, true),
                SnapshotQueryObservation.DirectoryExists(missingDirectory, true),
                SnapshotQueryObservation.ReadAllBytesFound(missingFile, Sha("now-present")),
                SnapshotQueryObservation.Enumerated(SnapshotQueryKind.EnumerateFiles, missingDirectory, []),
                SnapshotQueryObservation.Enumerated(SnapshotQueryKind.EnumerateFiles, emptyDirectory, [PathOf("src", "empty-dir", "x.ts")]),
                SnapshotQueryObservation.DirectoryExists(newSurface, false),
            ]);

        var diff = SnapshotDiff.Compute(previous, next);

        Assert.True(diff.RequiresFullRebuild);
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.QueryResultFlipped, missingFile));
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.QueryResultFlipped, missingDirectory));
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.EnumerationChanged, missingDirectory));
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.EnumerationChanged, emptyDirectory));
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.QuerySurfaceChanged, oldSurface));
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.QuerySurfaceChanged, newSurface));
        var missingToEmpty = diff.QueryChanges.Single(change =>
            change.QueryKind == SnapshotQueryKind.EnumerateFiles && PathComparer.Equals(change.Path, missingDirectory));
        Assert.Equal("EnumerationChanged", missingToEmpty.ChangeKind);
        Assert.Contains("missing/error:DirectoryNotFoundException->entries:0:[]", missingToEmpty.Detail, StringComparison.Ordinal);
        var readFlip = diff.QueryChanges.Single(change => change.QueryKind == SnapshotQueryKind.ReadAllBytes);
        Assert.Equal(SnapshotQueryObservation.ReadAllBytesMissing(missingFile).DescribeAnswer(), readFlip.Previous!.DescribeAnswer());
        Assert.Equal("content:" + Sha("now-present"), readFlip.Next!.DescribeAnswer());
    }

    [Fact]
    public void Compute_FailsClosedForSchemaCompilerAndIncompleteObservation()
    {
        var baseline = CreateObservation(generation: 1);
        var changedSchema = new SnapshotObservation(
            2,
            baseline.CompilerFingerprint,
            baseline.Config,
            baseline.Files,
            baseline.Queries,
            baseline.Graph,
            baseline.Libraries,
            schemaVersion: SnapshotObservation.CurrentSchemaVersion + 1);
        var changedCompiler = CreateObservation(generation: 2, compilerFingerprint: "sha256:other-compiler");
        var incomplete = CreateObservation(generation: 3, incompleteReasons: ["UncapturedQueryCount:1"]);

        var schemaDiff = SnapshotDiff.Compute(baseline, changedSchema);
        Assert.True(schemaDiff.RequiresFullRebuild);
        Assert.True(schemaDiff.HasReason(SnapshotDiffReasonKind.ForceFullRebuild));

        var compilerDiff = SnapshotDiff.Compute(baseline, changedCompiler);
        Assert.True(compilerDiff.RequiresFullRebuild);
        Assert.Contains(
            compilerDiff.Reasons,
            static reason => reason.Kind == SnapshotDiffReasonKind.ForceFullRebuild && reason.Detail.StartsWith("compiler:", StringComparison.Ordinal));

        var incompleteDiff = SnapshotDiff.Compute(baseline, incomplete);
        Assert.True(incompleteDiff.RequiresFullRebuild);
        Assert.True(incompleteDiff.HasReason(SnapshotDiffReasonKind.IncompleteObservation));
    }

    [Fact]
    public void Observation_IsDefensivelyImmutableAndReflectionCoversEveryCompilerOption()
    {
        var files = new List<SnapshotFileObservation>
        {
            new(PathOf("src", "main.ts"), 4, Sha("main"), IsOverlay: false),
        };
        var queries = new List<SnapshotQueryObservation>
        {
            SnapshotQueryObservation.FileExists(PathOf("src", "main.ts"), true),
        };
        var observation = CreateObservation(files: files, queries: queries);
        files.Clear();
        queries.Clear();
        Assert.Single(observation.Files);
        Assert.Single(observation.Queries);
        var fileList = Assert.IsAssignableFrom<IList<SnapshotFileObservation>>(observation.Files);
        Assert.True(fileList.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => fileList.Add(new SnapshotFileObservation("x", 1, Sha("x"), false)));
        var queryList = Assert.IsAssignableFrom<IList<SnapshotQueryObservation>>(observation.Queries);
        Assert.True(queryList.IsReadOnly);
        var diff = SnapshotDiff.Compute(observation, observation);
        Assert.True(Assert.IsAssignableFrom<ICollection<SnapshotDiffReason>>(diff.Reasons).IsReadOnly);

        var options = new CompilerOptions
        {
            Lib = [],
            Types = [],
            TypeRoots = [],
            Paths = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["z/*"] = ["gen/z/*"],
                ["a/*"] = ["gen/a/*"],
            },
        };
        options.Target = "es2022";
        var project = new CompilerProject
        {
            ConfigPath = PathOf("tsconfig.json"),
            Directory = SyntheticRoot,
            Options = options,
            SourceFiles = [],
        };
        var config = SnapshotObservationBuilder.CaptureConfig(project, []);
        var expectedNames = typeof(CompilerOptions)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(static property => property.CanRead && property.GetIndexParameters().Length == 0)
            .Select(static property => property.Name)
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expectedNames, config.Options.Select(static option => option.Name).ToArray());
        Assert.Equal("true", config.Options.Single(static option => option.Name == "HasExplicitTarget").Value);
        Assert.Equal("true", config.Options.Single(static option => option.Name == "HasExplicitLib").Value);
        Assert.Equal("true", config.Options.Single(static option => option.Name == "HasExplicitTypes").Value);
        Assert.Equal("true", config.Options.Single(static option => option.Name == "HasExplicitTypeRoots").Value);
        var pathsOption = config.Options.Single(static option => option.Name == "Paths");
        Assert.Equal(2, pathsOption.Items.Count);
        Assert.StartsWith("3:z/*;", pathsOption.Items[0], StringComparison.Ordinal);
        Assert.StartsWith("3:a/*;", pathsOption.Items[1], StringComparison.Ordinal);

        var reorderedOptions = new CompilerOptions
        {
            Paths = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["a/*"] = ["gen/a/*"],
                ["z/*"] = ["gen/z/*"],
            },
        };
        var reorderedProject = new CompilerProject
        {
            ConfigPath = PathOf("tsconfig.json"),
            Directory = SyntheticRoot,
            Options = reorderedOptions,
            SourceFiles = [],
        };
        var reordered = SnapshotObservationBuilder.CaptureConfig(reorderedProject, []);
        Assert.NotEqual(config.PathMapping.Fingerprint, reordered.PathMapping.Fingerprint);
        Assert.NotEqual(config.OptionsFingerprint, reordered.OptionsFingerprint);
    }

    [Fact]
    public void ShadowDiff_DoesNotChangeCompileBehaviorAcrossOverlaySequence()
    {
        using var workspace = TemporaryWorkspace.Create("diff-shadow");
        var baseConfig = CreateConfig(workspace.Root, strict: true, includePaths: false);
        workspace.Write("tsconfig.json", baseConfig);
        workspace.Write("src/dep.ts", "export const dep: number = 2;\n");
        workspace.Write(
            "src/main.ts",
            "import { dep } from \"./dep\";\nimport { added } from \"./added\";\nexport const result: number = dep + added;\n");

        using var baseline = ProjectSnapshot.Create(workspace.Root);
        Assert.Equal(4, baseline.Observation.SchemaVersion);
        Assert.True(baseline.Observation.IsComplete, string.Join("; ", baseline.Observation.IncompleteReasons));
        Assert.NotEmpty(baseline.Observation.Queries);
        Assert.NotEmpty(baseline.Observation.Graph.ModulePaths);
        Assert.NotEmpty(baseline.Observation.Config.Options);
        AssertShadowParity(workspace, baseline, overlay: null);

        using var updateBase = baseline.Update(overlay: null);
        var sameBytesOverlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/dep.ts", File.ReadAllText(workspace.PathOf("src/dep.ts")));
        using var sameBytesSnapshot = updateBase.Update(sameBytesOverlay);
        var sameBytesDiff = sameBytesSnapshot.ComputeDiff(updateBase);
        Assert.True(sameBytesDiff.IsNoOp, string.Join("; ", sameBytesDiff.Reasons.Select(static reason => $"{reason.Kind}:{reason.Path}:{reason.Detail}")));
        Assert.True(sameBytesSnapshot.Observation.Files.Single(file => PathComparer.Equals(file.Path, workspace.PathOf("src/dep.ts"))).IsOverlay);
        AssertShadowParity(workspace, sameBytesSnapshot, sameBytesOverlay);
        using var sameBytesRemoved = sameBytesSnapshot.Update(overlay: null);
        Assert.True(sameBytesRemoved.ComputeDiff(sameBytesSnapshot).IsNoOp);
        AssertShadowParity(workspace, sameBytesRemoved, overlay: null);

        const string addedText = "export const added: number = 7;\n";
        var addOverlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/added.ts", addedText);
        using var added = baseline.Update(addOverlay);
        var addedDiff = added.ComputeDiff(baseline);
        var addedPath = workspace.PathOf("src/added.ts");
        var addedBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(addedText);
        Assert.True(addedDiff.HasPathReason(SnapshotDiffReasonKind.FileCreated, addedPath));
        Assert.True(addedDiff.HasPathReason(SnapshotDiffReasonKind.QueryResultFlipped, addedPath));
        Assert.True(addedDiff.HasReason(SnapshotDiffReasonKind.ModuleAdded));
        Assert.True(addedDiff.HasReason(SnapshotDiffReasonKind.EdgeChanged));
        Assert.True(addedDiff.HasReason(SnapshotDiffReasonKind.ModuleGraphChanged));
        var addedFile = added.Observation.Files.Single(file => PathComparer.Equals(file.Path, addedPath));
        Assert.Equal("sha256:" + Convert.ToHexString(SHA256.HashData(addedBytes)).ToLowerInvariant(), addedFile.ContentVersion);
        Assert.Equal(addedBytes.LongLength, addedFile.Length);
        Assert.True(addedFile.IsOverlay);
        AssertShadowParity(workspace, added, addOverlay);

        var modifyOverlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/added.ts", "export const added: string = 7;\n");
        using var modified = added.Update(modifyOverlay);
        var modifyDiff = modified.ComputeDiff(added);
        Assert.True(modifyDiff.HasPathReason(SnapshotDiffReasonKind.FileContentChanged, addedPath));
        var modifiedFile = modified.Observation.Files.Single(file => PathComparer.Equals(file.Path, addedPath));
        Assert.NotEqual(addedFile.ContentVersion, modifiedFile.ContentVersion);
        Assert.Contains(modified.CompileSnapshot(emit: false).Diagnostics, static diagnostic => diagnostic.Code == 2322);
        AssertShadowParity(workspace, modified, modifyOverlay);

        var deleteDepOverlay = modifyOverlay.WithDelete("src/dep.ts");
        using var deleted = modified.Update(deleteDepOverlay);
        var depPath = workspace.PathOf("src/dep.ts");
        var deleteDiff = deleted.ComputeDiff(modified);
        Assert.True(deleteDiff.HasPathReason(SnapshotDiffReasonKind.FileDeleted, depPath));
        Assert.True(deleteDiff.HasPathReason(SnapshotDiffReasonKind.QueryResultFlipped, depPath));
        Assert.True(deleteDiff.HasReason(SnapshotDiffReasonKind.ModuleRemoved));
        Assert.DoesNotContain(deleted.Observation.Files, file => PathComparer.Equals(file.Path, depPath));
        AssertShadowParity(workspace, deleted, deleteDepOverlay);

        var renameOverlay = modifyOverlay
            .WithDelete("src/added.ts")
            .WithFile("src/replacement.ts", "export const replacement: number = 9;\n")
            .WithFile(
                "src/main.ts",
                "import { dep } from \"./dep\";\nimport { replacement } from \"./replacement\";\nexport const result: number = dep + replacement;\n");
        using var renamed = modified.Update(renameOverlay);
        var replacementPath = workspace.PathOf("src/replacement.ts");
        var renameDiff = renamed.ComputeDiff(modified);
        Assert.True(renameDiff.HasPathReason(SnapshotDiffReasonKind.FileDeleted, addedPath));
        Assert.True(renameDiff.HasPathReason(SnapshotDiffReasonKind.FileCreated, replacementPath));
        Assert.True(renameDiff.HasPathReason(SnapshotDiffReasonKind.FileContentChanged, workspace.PathOf("src/main.ts")));
        Assert.True(renameDiff.HasReason(SnapshotDiffReasonKind.ModuleAdded));
        Assert.True(renameDiff.HasReason(SnapshotDiffReasonKind.ModuleRemoved));
        Assert.True(renameDiff.HasReason(SnapshotDiffReasonKind.EdgeChanged));
        AssertShadowParity(workspace, renamed, renameOverlay);

        var configOverlay = FileOverlay.Create(workspace.Root)
            .WithFile("tsconfig.json", CreateConfig(workspace.Root, strict: false, includePaths: true, order: 0));
        using var configChanged = baseline.Update(configOverlay);
        var configDiff = configChanged.ComputeDiff(baseline);
        Assert.True(configDiff.HasReason(SnapshotDiffReasonKind.ConfigChanged));
        Assert.True(configDiff.HasReason(SnapshotDiffReasonKind.PathMappingChanged));
        Assert.True(configDiff.PathMappingChanged);
        Assert.Contains(configDiff.ConfigChanges, static change => change.Field == "configFiles");
        Assert.Contains(configDiff.ConfigChanges, static change => change.Field == "options.Strict");
        Assert.Contains(configDiff.ConfigChanges, static change => change.Field == "options.Paths");
        AssertShadowParity(workspace, configChanged, configOverlay);

        var reorderedConfigOverlay = FileOverlay.Create(workspace.Root)
            .WithFile("tsconfig.json", CreateConfig(workspace.Root, strict: false, includePaths: true, order: 1));
        using var reorderedConfig = configChanged.Update(reorderedConfigOverlay);
        var reorderedDiff = reorderedConfig.ComputeDiff(configChanged);
        Assert.True(reorderedDiff.PathMappingChanged);
        Assert.True(reorderedDiff.HasReason(SnapshotDiffReasonKind.PathMappingChanged));
        Assert.Contains(reorderedDiff.ConfigChanges, static change => change.Field == "options.Paths");
        AssertShadowParity(workspace, reorderedConfig, reorderedConfigOverlay);

        using var repeated = modified.Update(modifyOverlay);
        var repeatedDiff = repeated.ComputeDiff(modified);
        Assert.True(repeatedDiff.IsNoOp);
        Assert.False(repeatedDiff.RequiresFullRebuild);
        var firstCompile = repeated.CompileSnapshot(emit: false);
        var secondCompile = repeated.CompileSnapshot(emit: false);
        Assert.NotSame(firstCompile, secondCompile);
        Assert.NotSame(firstCompile.Files[0].Semantics, secondCompile.Files[0].Semantics);
        AssertShadowParity(workspace, repeated, modifyOverlay);

        using var restored = added.Update(overlay: null);
        var restoredDiff = restored.ComputeDiff(added);
        Assert.True(restoredDiff.HasPathReason(SnapshotDiffReasonKind.FileDeleted, addedPath));
        Assert.True(restoredDiff.HasPathReason(SnapshotDiffReasonKind.QueryResultFlipped, addedPath));
        Assert.True(restoredDiff.HasReason(SnapshotDiffReasonKind.ModuleRemoved));
        AssertShadowParity(workspace, restored, overlay: null);
    }

    [Fact]
    public async Task ShadowDiff_FirstNoOpUpdateAndRefreshAfterCreateUseSameLoadSurface()
    {
        using var workspace = TemporaryWorkspace.Create("first-update-noop");
        workspace.Write("tsconfig.json", CreateSingleFileConfig());
        workspace.Write("main.ts", "export const value: number = 1;\n");

        using var fromDirectory = ProjectSnapshot.Create(workspace.Root);
        using var firstUpdate = fromDirectory.Update(overlay: null);
        var updateDiff = firstUpdate.ComputeDiff(fromDirectory);
        Assert.True(
            updateDiff.IsNoOp,
            string.Join("; ", updateDiff.Reasons.Select(static reason => $"{reason.Kind}:{reason.Path}:{reason.Detail}")));
        Assert.False(updateDiff.RequiresFullRebuild);
        Assert.Contains(
            firstUpdate.Observation.Queries,
            query => query.Kind == SnapshotQueryKind.DirectoryExists &&
                PathComparer.Equals(query.Path, workspace.Root) &&
                query.BooleanResult == true);

        using var fromConfig = ProjectSnapshot.Create(workspace.PathOf("tsconfig.json"));
        using var configUpdate = fromConfig.Update(overlay: null);
        var configDiff = configUpdate.ComputeDiff(fromConfig);
        Assert.True(
            configDiff.IsNoOp,
            string.Join("; ", configDiff.Reasons.Select(static reason => $"{reason.Kind}:{reason.Path}:{reason.Detail}")));

        using var refreshed = await fromDirectory.RefreshAsync(overlay: null);
        var refreshDiff = refreshed.ComputeDiff(fromDirectory);
        Assert.True(
            refreshDiff.IsNoOp,
            string.Join("; ", refreshDiff.Reasons.Select(static reason => $"{reason.Kind}:{reason.Path}:{reason.Detail}")));
    }

    [Fact]
    public void SnapshotDiff_RecordsImportTypeReferenceAndDeclarationNegativeQueryFlip()
    {
        using var workspace = TemporaryWorkspace.Create("import-type-reference");
        workspace.Write("tsconfig.json", CreateSingleFileConfig());
        workspace.Write(
            "main.ts",
            "type Dep = import(\"./dep\").Dep;\nexport const value: Dep = { n: 1 };\n");

        using var baseline = ProjectSnapshot.Create(workspace.Root);
        var mainPath = workspace.PathOf("main.ts");
        var depPath = workspace.PathOf("dep.d.ts");
        var mainModule = baseline.Observation.Graph.Modules.Single(module => PathComparer.Equals(module.Path, mainPath));
        Assert.Empty(mainModule.Edges);
        Assert.Empty(mainModule.ImportTypeReferences);
        Assert.True(baseline.CompileSnapshot(emit: false).HasErrors);
        var baselineProbe = baseline.Observation.Queries.Single(query =>
            query.Kind == SnapshotQueryKind.FileExists && PathComparer.Equals(query.Path, depPath));
        Assert.False(baselineProbe.BooleanResult);

        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("dep.d.ts", "export interface Dep { n: number; }\n");
        using var updated = baseline.Update(overlay);
        var diff = updated.ComputeDiff(baseline);
        var updatedMain = updated.Observation.Graph.Modules.Single(module => PathComparer.Equals(module.Path, mainPath));
        Assert.Empty(updatedMain.Edges);
        Assert.NotEmpty(updatedMain.ImportTypeReferences);
        var importReference = updatedMain.ImportTypeReferences[0];
        Assert.Equal("./dep", importReference.Specifier);
        Assert.Contains("./dep", importReference.RawSpecifier, StringComparison.Ordinal);
        Assert.True(PathComparer.Equals(depPath, importReference.ResolvedPath));
        Assert.True(updated.Observation.Graph.EdgeCount >= 1);
        var updatedProbe = updated.Observation.Queries.Single(query =>
            query.Kind == SnapshotQueryKind.FileExists && PathComparer.Equals(query.Path, depPath));
        Assert.True(updatedProbe.BooleanResult);

        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.FileCreated, depPath));
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.QueryResultFlipped, depPath));
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.ModuleAdded));
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.EdgeChanged));
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.ModuleGraphChanged));
        Assert.Contains(
            diff.EdgeChanges,
            static change => change.ChangeKind == "Added" && change.Next!.Contains("import-type", StringComparison.Ordinal));
        Assert.False(updated.CompileSnapshot(emit: false).HasErrors);
        AssertShadowParity(workspace, updated, overlay);
    }

    [Fact]
    public void SnapshotDiff_NodeNextDualTargetImportTypeChangeOfNonLastTargetIsNotNoOp()
    {
        using var workspace = TemporaryWorkspace.Create("nodenext-import-type-targets");
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "strict": true,
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["main.ts"]
            }
            """ + "\n");
        workspace.Write("main.ts", "type PackageValue = import(\"pkg\").Value;\nexport const marker = 1;\n");
        workspace.Write("node_modules/pkg/esm.d.ts", "export interface Value { esm: string; }\n");
        workspace.Write("node_modules/pkg/cjs-a.d.ts", "export interface Value { cjsA: string; }\n");
        workspace.Write("node_modules/pkg/package.json", CreateConditionalPackageJson("cjs-a.d.ts"));

        using var baseline = ProjectSnapshot.Create(workspace.Root);
        var mainPath = workspace.PathOf("main.ts");
        var esmPath = workspace.PathOf("node_modules/pkg/esm.d.ts");
        var cjsAPath = workspace.PathOf("node_modules/pkg/cjs-a.d.ts");
        var cjsBPath = workspace.PathOf("node_modules/pkg/cjs-b.d.ts");
        var mainModule = baseline.Observation.Graph.Modules.Single(module => PathComparer.Equals(module.Path, mainPath));
        Assert.Empty(mainModule.Edges);
        Assert.True(mainModule.ImportTypeReferences.Count >= 2);
        Assert.Contains(mainModule.ImportTypeReferences, reference => PathComparer.Equals(reference.ResolvedPath, esmPath));
        Assert.Contains(mainModule.ImportTypeReferences, reference => PathComparer.Equals(reference.ResolvedPath, cjsAPath));
        Assert.DoesNotContain(mainModule.ImportTypeReferences, reference => PathComparer.Equals(reference.ResolvedPath, cjsBPath));
        Assert.Contains(mainModule.ImportTypeReferences, static reference => reference.ResolutionMode == "EsModule");
        Assert.Contains(mainModule.ImportTypeReferences, static reference => reference.ResolutionMode == "CommonJs");

        var modifiedReferences = mainModule.ImportTypeReferences
            .Select(reference => PathComparer.Equals(reference.ResolvedPath, cjsAPath)
                ? reference with { ResolvedPath = cjsBPath }
                : reference)
            .ToArray();
        var modifiedModule = new SnapshotModuleObservation(
            mainModule.Path,
            mainModule.IsDeclarationFile,
            mainModule.IsJsonFile,
            mainModule.IsTypeDirectiveFile,
            mainModule.IsGeneratedLibrary,
            mainModule.IsExternalModule,
            mainModule.ImpliedNodeFormat,
            mainModule.ReferencePaths,
            mainModule.ReferenceLibraries,
            mainModule.Edges,
            modifiedReferences);
        var modifiedModules = baseline.Observation.Graph.Modules
            .Select(module => PathComparer.Equals(module.Path, mainPath) ? modifiedModule : module)
            .ToArray();
        var modifiedGraph = new SnapshotModuleGraphObservation(
            baseline.Observation.Graph.ModulePaths,
            modifiedModules,
            baseline.Observation.Graph.ReferenceTypeEdges);
        var graphOnlyNext = new SnapshotObservation(
            baseline.Generation + 1,
            baseline.Observation.CompilerFingerprint,
            baseline.Observation.Config,
            baseline.Observation.Files,
            baseline.Observation.Queries,
            modifiedGraph,
            baseline.Observation.Libraries);
        var graphOnlyDiff = SnapshotDiff.Compute(baseline.Observation, graphOnlyNext);
        Assert.False(graphOnlyDiff.IsNoOp);
        Assert.True(graphOnlyDiff.HasReason(SnapshotDiffReasonKind.EdgeChanged));
        Assert.Contains(
            graphOnlyDiff.EdgeChanges,
            change => change.ChangeKind == "Removed" && change.Previous!.Contains("cjs-a.d.ts", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            graphOnlyDiff.EdgeChanges,
            change => change.ChangeKind == "Added" && change.Next!.Contains("cjs-b.d.ts", StringComparison.OrdinalIgnoreCase));

        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("node_modules/pkg/package.json", CreateConditionalPackageJson("cjs-b.d.ts"))
            .WithFile("node_modules/pkg/cjs-b.d.ts", "export interface Value { cjsB: string; }\n");
        using var updated = baseline.Update(overlay);
        var updatedMain = updated.Observation.Graph.Modules.Single(module => PathComparer.Equals(module.Path, mainPath));
        Assert.Contains(updatedMain.ImportTypeReferences, reference => PathComparer.Equals(reference.ResolvedPath, esmPath));
        Assert.Contains(updatedMain.ImportTypeReferences, reference => PathComparer.Equals(reference.ResolvedPath, cjsBPath));
        Assert.DoesNotContain(updatedMain.ImportTypeReferences, reference => PathComparer.Equals(reference.ResolvedPath, cjsAPath));
        var updatedDiff = updated.ComputeDiff(baseline);
        Assert.False(updatedDiff.IsNoOp);
        Assert.True(updatedDiff.HasReason(SnapshotDiffReasonKind.EdgeChanged));
        Assert.Contains(
            updatedDiff.EdgeChanges,
            change => change.ChangeKind == "Removed" && change.Previous!.Contains("cjs-a.d.ts", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            updatedDiff.EdgeChanges,
            change => change.ChangeKind == "Added" && change.Next!.Contains("cjs-b.d.ts", StringComparison.OrdinalIgnoreCase));
        AssertShadowParity(workspace, updated, overlay);
    }

    [Fact]
    public void NodeNext_MultiModeSameTargetImportTypeKeepsObservationTuplesButDeduplicatesRootDirReason()
    {
        using var workspace = TemporaryWorkspace.Create("nodenext-multi-mode-rootdir");
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "rootDir": "src",
                "strict": true,
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["src/main.ts", "node_modules/pkg/types.ts"]
            }
            """ + "\n");
        workspace.Write("src/main.ts", "export type T = import(\"pkg\").Value;\nexport const marker = 1;\n");
        workspace.Write("node_modules/pkg/types.ts", "export type Value = string;\n");
        workspace.Write("node_modules/pkg/package.json", """
            {
              "name": "pkg",
              "version": "1.0.0",
              "exports": {
                ".": {
                  "import": "./types.ts",
                  "require": "./types.ts"
                }
              }
            }
            """ + "\n");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var mainPath = workspace.PathOf("src/main.ts");
        var targetPath = workspace.PathOf("node_modules/pkg/types.ts");
        var mainModule = snapshot.Observation.Graph.Modules.Single(module => PathComparer.Equals(module.Path, mainPath));
        Assert.Equal(3, mainModule.ImportTypeReferences.Count);
        Assert.Equal(
            ["CommonJs", "EsModule", "None"],
            mainModule.ImportTypeReferences.Select(static reference => reference.ResolutionMode).ToArray());
        Assert.All(
            mainModule.ImportTypeReferences,
            reference => Assert.True(PathComparer.Equals(targetPath, reference.ResolvedPath)));

        var snapshotResult = snapshot.CompileSnapshot(emit: false);
        var diagnostic = Assert.Single(snapshotResult.Diagnostics, static item => item.Code == 6059);
        Assert.EndsWith("src/main.ts", diagnostic.FilePath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, CountOccurrences(diagnostic.Message, "Imported via \"pkg\" from file"));
        Assert.DoesNotContain("Imported via pkg", diagnostic.Message, StringComparison.Ordinal);

        var directResult = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false);
        Assert.Equal(
            directResult.Diagnostics.Where(static item => item.Code == 6059).Select(static item => item.Message),
            snapshotResult.Diagnostics.Where(static item => item.Code == 6059).Select(static item => item.Message));
    }

    [Fact]
    public void SnapshotDiff_RecordsTripleSlashReferenceTypeOwnerTargetEdgeAndDeclarationFlip()
    {
        using var workspace = TemporaryWorkspace.Create("triple-slash-reference-type");
        workspace.Write("tsconfig.json", CreateSingleFileConfig());
        workspace.Write(
            "main.ts",
            "/// <reference types=\"./late\" />\nexport const value: number = lateValue;\n");

        using var baseline = ProjectSnapshot.Create(workspace.Root);
        var mainPath = workspace.PathOf("main.ts");
        var declarationPath = workspace.PathOf("late.d.ts");
        var baselineEdge = Assert.Single(baseline.Observation.Graph.ReferenceTypeEdges);
        Assert.True(PathComparer.Equals(mainPath, baselineEdge.OwnerPath));
        Assert.Equal("./late", baselineEdge.TypeName);
        Assert.Null(baselineEdge.TargetPath);
        Assert.Equal(2688, baselineEdge.DiagnosticCode);
        Assert.Contains(baseline.CompileSnapshot(emit: false).Diagnostics, static diagnostic => diagnostic.Code == 2688);

        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("late.d.ts", "declare const lateValue: number;\n");
        using var updated = baseline.Update(overlay);
        var diff = updated.ComputeDiff(baseline);
        var updatedEdge = Assert.Single(updated.Observation.Graph.ReferenceTypeEdges);
        Assert.True(PathComparer.Equals(mainPath, updatedEdge.OwnerPath));
        Assert.Equal("./late", updatedEdge.TypeName);
        Assert.True(PathComparer.Equals(declarationPath, updatedEdge.TargetPath));
        Assert.Equal(0, updatedEdge.DiagnosticCode);

        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.FileCreated, declarationPath));
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.QueryResultFlipped));
        Assert.True(diff.HasPathReason(SnapshotDiffReasonKind.QueryResultFlipped, declarationPath));
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.EdgeChanged));
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.ModuleAdded));
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.ModuleGraphChanged));
        Assert.Contains(
            diff.Reasons,
            static reason => reason.Kind == SnapshotDiffReasonKind.EdgeChanged &&
                reason.Detail.Contains("reference-types:resolution:<null>->", StringComparison.Ordinal));
        Assert.Contains(
            diff.EdgeChanges,
            static change => change.ChangeKind == "ReferenceTypeTargetChanged" &&
                change.Previous!.Contains("TS2688", StringComparison.Ordinal) &&
                change.Next!.Contains("TS0", StringComparison.Ordinal));
        Assert.False(updated.CompileSnapshot(emit: false).HasErrors);
        AssertShadowParity(workspace, updated, overlay);
    }

    private static void AssertShadowParity(TemporaryWorkspace workspace, ProjectSnapshot snapshot, FileOverlay? overlay)
    {
        var snapshotResult = snapshot.CompileSnapshot(emit: false);
        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
        var materializedRoot = Materialize(workspace, overlay);
        try
        {
            var oneShot = Compiler.CompileProject(ProjectLoader.Load(materializedRoot), emit: false);
            Assert.Equal(
                DescribeCompilation(oneShot, materializedRoot),
                DescribeCompilation(snapshotResult, workspace.Root));
        }
        finally
        {
            TryDeleteDirectory(materializedRoot);
        }
    }

    private static string DescribeCompilation(CompilationResult result, string root)
    {
        var builder = new StringBuilder();
        var config = SnapshotObservationBuilder.CaptureConfig(result.Project, []);
        foreach (var option in config.Options)
        {
            builder.Append("option=").Append(option.Name)
                .Append('|').Append(option.ValueKind)
                .Append('|').Append(NormalizeMessage(option.Value, root))
                .Append('|')
                .AppendJoin('\u001f', option.Items.Select(item => NormalizeMessage(item, root)))
                .Append('\n');
        }

        builder.Append("pathMapping=")
            .AppendJoin(
                '\u001f',
                SnapshotPathMappingObservation.EncodePathMappingParts(config.PathMapping)
                    .Select(part => NormalizeMessage(part, root)))
            .Append('\n');
        builder.Append("files=")
            .AppendJoin('|', result.Files.Select(file => RelativePath(root, file.Source.FilePath)))
            .Append('\n');
        builder.Append("roots=")
            .AppendJoin('|', result.Project.SourceFiles.Select(path => RelativePath(root, path)))
            .Append('\n');
        builder.Append("libraries=")
            .AppendJoin('|', result.LoadedLibraryFiles)
            .Append('\n');
        builder.Append("emitted=")
            .AppendJoin('|', result.EmittedFiles.Select(path => RelativePath(root, path)))
            .Append('\n');
        builder.Append("emitSkipped=").Append(result.EmitSkipped).Append('\n');
        foreach (var diagnostic in result.Diagnostics
                     .OrderBy(diagnostic => RelativePath(root, diagnostic.FilePath), StringComparer.Ordinal)
                     .ThenBy(static diagnostic => diagnostic.Span.Start)
                     .ThenBy(static diagnostic => diagnostic.Span.Length)
                     .ThenBy(static diagnostic => diagnostic.Code)
                     .ThenBy(static diagnostic => diagnostic.Severity)
                     .ThenBy(diagnostic => NormalizeMessage(diagnostic.Message, root), StringComparer.Ordinal))
        {
            builder.Append(RelativePath(root, diagnostic.FilePath))
                .Append(':').Append(diagnostic.Span.Start)
                .Append(':').Append(diagnostic.Span.Length)
                .Append(':').Append(diagnostic.Severity)
                .Append(":TS").Append(diagnostic.Code)
                .Append(':').Append(NormalizeMessage(diagnostic.Message, root))
                .Append('\n');
        }

        return builder.ToString();
    }

    private static string RelativePath(string root, string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        if (!Path.IsPathRooted(path) || path.Contains("::", StringComparison.Ordinal))
        {
            return path.Replace('\\', '/');
        }

        var fullPath = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(root, fullPath);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return fullPath.Replace('\\', '/');
        }

        return relative.Replace('\\', '/');
    }

    private static string NormalizeMessage(string message, string root)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return message
            .Replace(root, "<root>", comparison)
            .Replace(root.Replace('\\', '/'), "<root>", comparison)
            .Replace('\\', '/');
    }

    private static string Materialize(TemporaryWorkspace workspace, FileOverlay? overlay)
    {
        var target = Path.Combine(Path.GetTempPath(), "tscs-snapshot-shadow", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(workspace.Root, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(workspace.Root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        if (overlay is not null)
        {
            var overlayFileSystem = new OverlayFileSystem(PhysicalFileSystem.Instance, overlay, workspace.Root);
            foreach (var path in overlay.Paths)
            {
                var fullPath = Path.GetFullPath(path);
                var relative = Path.GetRelativePath(workspace.Root, fullPath);
                if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Overlay path '{fullPath}' escapes '{workspace.Root}'.");
                }

                var destination = Path.Combine(target, relative);
                if (overlayFileSystem.FileExists(fullPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.WriteAllBytes(destination, overlayFileSystem.ReadAllBytes(fullPath));
                }
                else if (File.Exists(destination))
                {
                    File.Delete(destination);
                }
            }
        }

        return target;
    }

    private static string CreateConfig(string root, bool strict, bool includePaths, int order = 0)
    {
        var strictLiteral = strict ? "true" : "false";
        var paths = includePaths
            ? order == 0
                ? "\"baseUrl\": \".\",\n    \"paths\": { \"@/*\": [\"src/*\", \"gen/*\"] },"
                : "\"baseUrl\": \".\",\n    \"paths\": { \"@/*\": [\"gen/*\", \"src/*\"] },"
            : string.Empty;
        return $$"""
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "strict": {{strictLiteral}},
                "noEmit": true,
                "skipDefaultLibCheck": true,
                {{paths}}
              },
              "files": ["src/main.ts", "src/dep.ts"]
            }
            """ + "\n";
    }

    private static string CreateSingleFileConfig() =>
        """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "strict": true,
            "noEmit": true,
            "skipDefaultLibCheck": true
          },
          "files": ["main.ts"]
        }
        """ + "\n";

    private static string CreateConditionalPackageJson(string requireDeclaration) =>
        $$"""
        {
          "name": "pkg",
          "version": "1.0.0",
          "exports": {
            ".": {
              "import": "./esm.d.ts",
              "require": "./{{requireDeclaration}}"
            }
          }
        }
        """ + "\n";

    private static SnapshotObservation CreateObservation(
        long generation = 0,
        string compilerFingerprint = "sha256:test-compiler",
        SnapshotConfigObservation? config = null,
        IEnumerable<SnapshotFileObservation>? files = null,
        IEnumerable<SnapshotQueryObservation>? queries = null,
        SnapshotModuleGraphObservation? graph = null,
        SnapshotLibraryObservation? libraries = null,
        IEnumerable<string>? incompleteReasons = null)
    {
        return new SnapshotObservation(
            generation,
            compilerFingerprint,
            config ?? CreateConfig(),
            files ?? [],
            queries ?? [],
            graph ?? new SnapshotModuleGraphObservation([], []),
            libraries ?? new SnapshotLibraryObservation([], [], []),
            incompleteReasons);
    }

    private static SnapshotConfigObservation CreateConfig(
        IEnumerable<SnapshotOptionObservation>? options = null,
        SnapshotPathMappingObservation? pathMapping = null,
        IEnumerable<string>? sourceFiles = null,
        IEnumerable<SnapshotConfigFileObservation>? configFiles = null)
    {
        return new SnapshotConfigObservation(
            PathOf("tsconfig.json"),
            SyntheticRoot,
            options ??
            [
                new SnapshotOptionObservation("Target", "string", "es2022"),
                new SnapshotOptionObservation("HasExplicitTarget", "bool", "false"),
            ],
            pathMapping ?? CreatePathMapping(),
            sourceFiles ?? [PathOf("src", "main.ts")],
            [],
            [],
            [],
            configFiles ?? []);
    }

    private static SnapshotPathMappingObservation CreatePathMapping(
        string? baseUrl = null,
        IEnumerable<SnapshotPathMappingEntry>? paths = null)
    {
        return new SnapshotPathMappingObservation(
            baseUrl,
            pathsBasePath: null,
            paths ?? [],
            [],
            [],
            [],
            [],
            [],
            [],
            "es2022",
            "esnext",
            "bundler",
            effectiveResolveJsonModule: false,
            effectiveResolvePackageJsonExports: true,
            effectiveResolvePackageJsonImports: true,
            effectiveAllowSyntheticDefaultImports: true,
            effectiveEsModuleInterop: true);
    }

    private static SnapshotModuleObservation CreateModule(
        string path,
        params SnapshotModuleEdgeObservation[] edges)
    {
        return new SnapshotModuleObservation(
            path,
            isDeclarationFile: false,
            isJsonFile: false,
            isTypeDirectiveFile: false,
            isGeneratedLibrary: false,
            isExternalModule: true,
            "None",
            [],
            [],
            edges);
    }

    private static string PathOf(string relativePath) =>
        Path.Combine(SyntheticRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

    private static string PathOf(params string[] parts) =>
        Path.Combine(new[] { SyntheticRoot }.Concat(parts).ToArray());

    private static string Sha(string value) =>
        "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static int CountOccurrences(string value, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = value.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        private TemporaryWorkspace(string root)
        {
            Root = root;
        }

        public string Root { get; }

        public static TemporaryWorkspace Create(string label)
        {
            var root = Path.Combine(Path.GetTempPath(), "tscs-snapshot-diff-tests", $"{label}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            return new TemporaryWorkspace(root);
        }

        public string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        public void Dispose() => TryDeleteDirectory(Root);
    }
}
