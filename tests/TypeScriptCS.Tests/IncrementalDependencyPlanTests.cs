using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class IncrementalDependencyPlanTests
{
    private static readonly string SyntheticRoot = Path.Combine(
        Path.GetTempPath(),
        "tscs-incremental-dependency-plan-unit");

    [Fact]
    public void Plan_LeafChange_ReverseInvalidatesTransitiveImportersAndKeepsDisconnectedModule()
    {
        var main = PathOf("src", "main.ts");
        var mid = PathOf("src", "mid.ts");
        var leaf = PathOf("src", "leaf.ts");
        var other = PathOf("src", "other.ts");
        var modules = new[]
        {
            CreateModule(main, edges: [CreateEdge(main, mid, 0)]),
            CreateModule(mid, edges: [CreateEdge(mid, leaf, 0)]),
            CreateModule(leaf),
            CreateModule(other),
        };
        var previous = CreateObservation(
            generation: 1,
            modules,
            files:
            [
                CreateFile(main, "main-v1"),
                CreateFile(mid, "mid-v1"),
                CreateFile(leaf, "leaf-v1"),
                CreateFile(other, "other-v1"),
            ]);
        var next = CreateObservation(
            generation: 2,
            modules,
            files:
            [
                CreateFile(main, "main-v1"),
                CreateFile(mid, "mid-v1"),
                CreateFile(leaf, "leaf-v2"),
                CreateFile(other, "other-v1"),
            ]);

        var plan = IncrementalReusePlanner.Plan(previous, next);

        Assert.Equal(IncrementalReuseDecision.Incremental, plan.Decision);
        Assert.True(plan.CanReuseDiagnostics);
        Assert.False(plan.RequiresFullRebuild);
        Assert.Empty(plan.Diagnostics.FallbackReasons);
        Assert.Equal([leaf], plan.DirectlyChangedModulePaths);
        Assert.Equal([leaf, main, mid], plan.InvalidatedModulePaths);
        Assert.Equal([other], plan.ReusableModulePaths);
        Assert.Equal([mid], plan.Graph.GetDependents(leaf));
        Assert.Equal([main], plan.Graph.GetDependents(mid));
        Assert.Equal([leaf, main, mid], plan.Graph.ExpandReverseDependencyClosure([leaf]));
        Assert.Equal(4, plan.Diagnostics.ModuleCount);
        Assert.Equal(2, plan.Diagnostics.DependencyEdgeCount);
        Assert.Equal(1, plan.Diagnostics.ModifiedFileCount);
        Assert.Equal(1, plan.Diagnostics.SeedInvalidationCount);
        Assert.Equal(2, plan.Diagnostics.PropagatedInvalidationCount);
        Assert.Equal(3, plan.Diagnostics.InvalidatedModuleCount);
        Assert.Equal(1, plan.Diagnostics.ReusableModuleCount);
        Assert.Equal(1, plan.Diagnostics.GetInvalidationCount(IncrementalInvalidationReason.ContentChanged));
        Assert.Equal(2, plan.Diagnostics.GetInvalidationCount(IncrementalInvalidationReason.DependencyChanged));
    }

    [Fact]
    public void Plan_IncludesModuleImportTypeAndReferenceTypeEdges_AndDefensivelyCopiesCollections()
    {
        var target = PathOf("src", "target.ts");
        var moduleOwner = PathOf("src", "module-owner.ts");
        var importTypeOwner = PathOf("src", "import-type-owner.ts");
        var referenceTypeOwner = PathOf("src", "reference-type-owner.ts");
        var moduleList = new List<SnapshotModuleObservation>
        {
            CreateModule(moduleOwner, edges: [CreateEdge(moduleOwner, target, 0)]),
            CreateModule(
                importTypeOwner,
                importTypes:
                [
                    new SnapshotImportTypeReferenceObservation(
                        "./target", "./target", 10, 10, target, "Esm"),
                ]),
            CreateModule(referenceTypeOwner),
            CreateModule(target),
        };
        var referenceTypeEdges = new List<SnapshotReferenceTypeEdgeObservation>
        {
            new(referenceTypeOwner, "Target", 1, 6, "Esm", target, 0),
        };
        var previous = CreateObservation(
            generation: 1,
            modules: moduleList,
            files: moduleList.Select(static module => CreateFile(module.Path, module.Path + ":v1")),
            referenceTypeEdges: referenceTypeEdges);
        var next = CreateObservation(
            generation: 2,
            modules: moduleList,
            files: moduleList.Select(module => CreateFile(
                module.Path,
                module.Path == target ? "target-v2" : module.Path + ":v1")),
            referenceTypeEdges: referenceTypeEdges);

        var plan = IncrementalReusePlanner.Plan(previous, next);

        Assert.Equal(IncrementalReuseDecision.Incremental, plan.Decision);
        Assert.Equal(3, plan.Diagnostics.DependencyEdgeCount);
        Assert.Equal(
            [IncrementalDependencyEdgeKind.ImportType, IncrementalDependencyEdgeKind.ModuleEdge, IncrementalDependencyEdgeKind.ReferenceType],
            plan.Graph.Edges.Select(static edge => edge.Kind));
        Assert.Equal(
            [importTypeOwner, moduleOwner, referenceTypeOwner, target],
            plan.InvalidatedModulePaths);
        Assert.Empty(plan.ReusableModulePaths);

        moduleList.Clear();
        referenceTypeEdges.Clear();
        Assert.Equal(4, plan.Diagnostics.ModuleCount);
        Assert.Equal(4, plan.InvalidatedModulePaths.Count);
        Assert.Throws<NotSupportedException>(() =>
            Assert.IsAssignableFrom<IList<string>>(plan.InvalidatedModulePaths).Add("mutated"));
        Assert.Throws<NotSupportedException>(() =>
            Assert.IsAssignableFrom<IList<IncrementalDependencyEdge>>(plan.Graph.Edges).Clear());
        Assert.Throws<NotSupportedException>(() =>
            Assert.IsAssignableFrom<IList<IncrementalFallbackReasonCount>>(plan.Diagnostics.FallbackReasons).Clear());
    }

    [Fact]
    public void Plan_NoOp_ReturnsNoChangesWithAllModulesReusableAndNoFallback()
    {
        var a = PathOf("src", "a.ts");
        var b = PathOf("src", "b.ts");
        var modules = new[]
        {
            CreateModule(a, edges: [CreateEdge(a, b, 0)]),
            CreateModule(b),
        };
        var files = new[] { CreateFile(a, "a"), CreateFile(b, "b") };

        var plan = IncrementalReusePlanner.Plan(
            CreateObservation(1, modules, files),
            CreateObservation(2, modules, files));

        Assert.Equal(IncrementalReuseDecision.NoChanges, plan.Decision);
        Assert.True(plan.CanReuseDiagnostics);
        Assert.False(plan.RequiresFullRebuild);
        Assert.Empty(plan.InvalidatedModulePaths);
        Assert.Equal([a, b], plan.ReusableModulePaths);
        Assert.Empty(plan.Diagnostics.FallbackReasons);
        Assert.Equal(2, plan.Diagnostics.ReusableModuleCount);
        Assert.Equal(0, plan.Diagnostics.InvalidatedModuleCount);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, false, true)]
    public void Plan_AnyGlobalAffectingModule_FailsClosedForEveryTransition(
        bool isExternalModule,
        bool isDeclarationFile,
        bool affectsGlobalScope,
        bool hasReferencePath)
    {
        var global = PathOf("src", "global.ts");
        var leaf = PathOf("src", "leaf.ts");
        var modules = new[]
        {
            CreateModule(
                global,
                isExternal: isExternalModule,
                isDeclaration: isDeclarationFile,
                affectsGlobalScope: affectsGlobalScope,
                referencePaths: hasReferencePath
                    ? [new SnapshotReferenceDirectiveObservation("ambient.d.ts", 1, 3)]
                    : null),
            CreateModule(leaf),
        };
        var previous = CreateObservation(
            1,
            modules,
            [CreateFile(global, "global"), CreateFile(leaf, "leaf-v1")]);
        var next = CreateObservation(
            2,
            modules,
            [CreateFile(global, "global"), CreateFile(leaf, "leaf-v2")]);

        var plan = IncrementalReusePlanner.Plan(previous, next);

        Assert.Equal(IncrementalReuseDecision.FullRebuild, plan.Decision);
        Assert.True(plan.RequiresFullRebuild);
        Assert.True(plan.Diagnostics.HasFallback(IncrementalFallbackReason.GlobalScope));
        Assert.True(plan.Diagnostics.GetFallbackCount(IncrementalFallbackReason.GlobalScope) >= 1);
        Assert.Equal([global, leaf], plan.InvalidatedModulePaths);
        Assert.Empty(plan.ReusableModulePaths);
    }

    [Fact]
    public void Plan_ConfigurationPathMappingAndLibraryChanges_FailClosedWithReasons()
    {
        var main = PathOf("src", "main.ts");
        var module = CreateModule(main);
        var files = new[] { CreateFile(main, "main") };
        var baseConfig = CreateConfig([main]);
        var changedOptions = CreateConfig(
            [main],
            options: [new SnapshotOptionObservation("Strict", "bool", "false")]);
        var changedMapping = CreateConfig(
            [main],
            pathMapping: CreatePathMapping([new SnapshotPathMappingEntry("@/*", ["src/*"])]));

        var configPlan = IncrementalReusePlanner.Plan(
            CreateObservation(1, [module], files, baseConfig),
            CreateObservation(2, [module], files, changedOptions));
        var mappingPlan = IncrementalReusePlanner.Plan(
            CreateObservation(1, [module], files, baseConfig),
            CreateObservation(2, [module], files, changedMapping));
        var libraryPlan = IncrementalReusePlanner.Plan(
            CreateObservation(
                1,
                [module],
                files,
                baseConfig,
                libraries: new SnapshotLibraryObservation(["lib.a.d.ts"], [], [])),
            CreateObservation(
                2,
                [module],
                files,
                baseConfig,
                libraries: new SnapshotLibraryObservation(["lib.b.d.ts"], [], [])));

        AssertConfigurationFallback(configPlan, IncrementalFallbackReason.ConfigurationChanged);
        AssertConfigurationFallback(mappingPlan, IncrementalFallbackReason.PathMappingChanged);
        AssertConfigurationFallback(libraryPlan, IncrementalFallbackReason.LibraryChanged);
    }

    [Fact]
    public void Plan_ParseErrorInEitherGeneration_FailsClosed()
    {
        var main = PathOf("src", "main.ts");
        var modules = new[] { CreateModule(main) };
        var previous = CreateObservation(1, modules, [CreateFile(main, "v1")]);
        var next = CreateObservation(
            2,
            modules,
            [CreateFile(main, "v2")],
            parseErrorModuleCount: 1);

        var introduced = IncrementalReusePlanner.Plan(previous, next);
        var removed = IncrementalReusePlanner.Plan(next, CreateObservation(3, modules, [CreateFile(main, "v3")]));

        AssertConfigurationFallback(introduced, IncrementalFallbackReason.ParseFailure);
        Assert.Equal(1, introduced.Diagnostics.GetFallbackCount(IncrementalFallbackReason.ParseFailure));
        AssertConfigurationFallback(removed, IncrementalFallbackReason.ParseFailure);
        Assert.Equal(1, removed.Diagnostics.GetFallbackCount(IncrementalFallbackReason.ParseFailure));
    }

    [Fact]
    public void Plan_CreatedAndDeletedFiles_FailClosedWithLifecycleReasons()
    {
        var main = PathOf("src", "main.ts");
        var dependency = PathOf("src", "dependency.ts");
        var mainOnly = CreateModule(main);
        var mainWithDependency = CreateModule(main, edges: [CreateEdge(main, dependency, 0)]);
        var previous = CreateObservation(1, [mainOnly], [CreateFile(main, "main-v1")]);
        var created = CreateObservation(
            2,
            [mainWithDependency, CreateModule(dependency)],
            [CreateFile(main, "main-v1"), CreateFile(dependency, "dep-v1")]);
        var deleted = CreateObservation(3, [mainOnly], [CreateFile(main, "main-v1")]);

        var createdPlan = IncrementalReusePlanner.Plan(previous, created);
        var deletedPlan = IncrementalReusePlanner.Plan(created, deleted);

        AssertConfigurationFallback(createdPlan, IncrementalFallbackReason.FileCreated);
        AssertConfigurationFallback(createdPlan, IncrementalFallbackReason.ModuleAdded);
        AssertConfigurationFallback(deletedPlan, IncrementalFallbackReason.FileDeleted);
        AssertConfigurationFallback(deletedPlan, IncrementalFallbackReason.ModuleRemoved);
        Assert.Equal(1, createdPlan.Diagnostics.CreatedFileCount);
        Assert.Equal(1, deletedPlan.Diagnostics.DeletedFileCount);
    }

    [Fact]
    public void Plan_Cycle_FailsClosedAndReportsKahnResidual()
    {
        var a = PathOf("src", "a.ts");
        var b = PathOf("src", "b.ts");
        var other = PathOf("src", "other.ts");
        var modules = new[]
        {
            CreateModule(a, edges: [CreateEdge(a, b, 0)]),
            CreateModule(b, edges: [CreateEdge(b, a, 0)]),
            CreateModule(other),
        };

        var plan = IncrementalReusePlanner.Plan(
            CreateObservation(
                1,
                modules,
                [CreateFile(a, "a"), CreateFile(b, "b"), CreateFile(other, "other-v1")]),
            CreateObservation(
                2,
                modules,
                [CreateFile(a, "a"), CreateFile(b, "b"), CreateFile(other, "other-v2")]));

        AssertConfigurationFallback(plan, IncrementalFallbackReason.CycleDetected);
        Assert.Equal(2, plan.Diagnostics.CycleResidualNodeCount);
        Assert.Equal(3, plan.InvalidatedModulePaths.Count);
    }

    [Fact]
    public void Plan_UnresolvedAndDynamicEdges_FailClosed()
    {
        var main = PathOf("src", "main.ts");
        var dependency = PathOf("src", "dependency.ts");
        var modules = new[]
        {
            CreateModule(
                main,
                edges:
                [
                    new SnapshotModuleEdgeObservation(0, 2, 3, "import-value", "./missing", "./missing", null),
                    new SnapshotModuleEdgeObservation(1, 8, 3, "dynamic-import", "./dependency", "./dependency", dependency),
                ]),
            CreateModule(dependency),
        };

        var plan = IncrementalReusePlanner.Plan(
            CreateObservation(1, modules, [CreateFile(main, "main"), CreateFile(dependency, "dep-v1")]),
            CreateObservation(2, modules, [CreateFile(main, "main"), CreateFile(dependency, "dep-v2")]));

        AssertConfigurationFallback(plan, IncrementalFallbackReason.UnresolvedDependency);
        AssertConfigurationFallback(plan, IncrementalFallbackReason.DynamicImport);
        Assert.True(plan.Diagnostics.GetFallbackCount(IncrementalFallbackReason.UnresolvedDependency) >= 1);
        Assert.True(plan.Diagnostics.GetFallbackCount(IncrementalFallbackReason.DynamicImport) >= 1);
    }

    [Fact]
    public void Plan_QueryOrderEdgeAndNonModuleChanges_FailClosed()
    {
        var a = PathOf("src", "a.ts");
        var b = PathOf("src", "b.ts");
        var packageJson = PathOf("package.json");
        var aModule = CreateModule(a);
        var bModule = CreateModule(b);
        var files = new[] { CreateFile(a, "a"), CreateFile(b, "b") };

        var queryPlan = IncrementalReusePlanner.Plan(
            CreateObservation(
                1,
                [aModule, bModule],
                files,
                queries: [SnapshotQueryObservation.FileExists(PathOf("src", "missing.ts"), false)]),
            CreateObservation(
                2,
                [aModule, bModule],
                files,
                queries: [SnapshotQueryObservation.FileExists(PathOf("src", "missing.ts"), true)]));
        var orderPlan = IncrementalReusePlanner.Plan(
            CreateObservation(1, [aModule, bModule], files),
            CreateObservation(2, [bModule, aModule], files));
        var edgePlan = IncrementalReusePlanner.Plan(
            CreateObservation(1, [aModule, bModule], files),
            CreateObservation(2, [CreateModule(a, edges: [CreateEdge(a, b, 0)]), bModule], files));
        var nonModulePlan = IncrementalReusePlanner.Plan(
            CreateObservation(1, [aModule, bModule], [.. files, CreateFile(packageJson, "pkg-v1")]),
            CreateObservation(2, [aModule, bModule], [.. files, CreateFile(packageJson, "pkg-v2")]));

        AssertConfigurationFallback(queryPlan, IncrementalFallbackReason.ResolutionQueryChanged);
        AssertConfigurationFallback(orderPlan, IncrementalFallbackReason.ModuleOrderChanged);
        AssertConfigurationFallback(edgePlan, IncrementalFallbackReason.EdgeChanged);
        AssertConfigurationFallback(nonModulePlan, IncrementalFallbackReason.NonModuleFileChanged);
    }

    [Fact]
    public void Plan_GenerationProjectSchemaCompilerAndIncomplete_FailClosed()
    {
        var main = PathOf("src", "main.ts");
        var module = CreateModule(main);
        var files = new[] { CreateFile(main, "main") };
        var baseline = CreateObservation(2, [module], files);

        var generationPlan = IncrementalReusePlanner.Plan(baseline, CreateObservation(1, [module], files));
        var projectPlan = IncrementalReusePlanner.Plan(
            baseline,
            CreateObservation(3, [module], files, CreateConfig([main], projectDirectory: PathOf("other"))));
        var compilerPlan = IncrementalReusePlanner.Plan(
            baseline,
            CreateObservation(3, [module], files, compilerFingerprint: "sha256:other-compiler"));
        var incompletePlan = IncrementalReusePlanner.Plan(
            baseline,
            CreateObservation(3, [module], files, incompleteReasons: ["UncapturedQueryCount:1"]));
        var schemaPlan = IncrementalReusePlanner.Plan(
            baseline,
            CreateObservation(3, [module], files, schemaVersion: SnapshotObservation.CurrentSchemaVersion + 1));

        AssertConfigurationFallback(generationPlan, IncrementalFallbackReason.GenerationNotAdvancing);
        AssertConfigurationFallback(projectPlan, IncrementalFallbackReason.ProjectIdentityChanged);
        AssertConfigurationFallback(compilerPlan, IncrementalFallbackReason.ForceFullRebuild);
        AssertConfigurationFallback(incompletePlan, IncrementalFallbackReason.IncompleteObservation);
        AssertConfigurationFallback(schemaPlan, IncrementalFallbackReason.ForceFullRebuild);
    }

    [Fact]
    public async Task Plan_RealSnapshots_ReverseInvalidatesAndColdDifferentialAcceptsSyntaxReuseResult()
    {
        using var workspace = new TempWorkspace("incremental-plan-real");
        workspace.Write(
            "tsconfig.json",
            """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
            """);
        workspace.Write("src/leaf.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/mid.ts",
            "import { value } from \"./leaf\";\nexport const doubled = value * 2;\n");
        workspace.Write(
            "src/main.ts",
            "import { doubled } from \"./mid\";\nexport const total: number = doubled;\n");
        workspace.Write("src/other.ts", "export const independent: number = 1;\n");

        using var session = new SyntaxReuseSession();
        var captured0 = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        using var snapshot0 = captured0.Snapshot;
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/leaf.ts", "export const value: string = \"wrong\";\n");
        var captured1 = session.UpdateForDiagnostics(snapshot0, overlay);
        using var snapshot1 = captured1.Snapshot;

        var plan = IncrementalReusePlanner.Plan(snapshot0, snapshot1);
        var leaf = workspace.PathOf("src/leaf.ts");
        var mid = workspace.PathOf("src/mid.ts");
        var main = workspace.PathOf("src/main.ts");
        var other = workspace.PathOf("src/other.ts");

        Assert.Equal(IncrementalReuseDecision.Incremental, plan.Decision);
        Assert.Empty(plan.Diagnostics.FallbackReasons);
        Assert.Equal([leaf], plan.DirectlyChangedModulePaths);
        Assert.Equal([leaf, main, mid], plan.InvalidatedModulePaths);
        Assert.Equal([other], plan.ReusableModulePaths);
        Assert.Equal(1, plan.Diagnostics.SeedInvalidationCount);
        Assert.Equal(2, plan.Diagnostics.PropagatedInvalidationCount);
        Assert.Same(
            FindFile(captured0.Result, "mid.ts").Syntax,
            FindFile(captured1.Result, "mid.ts").Syntax);
        Assert.NotSame(
            FindFile(captured0.Result, "mid.ts").Semantics,
            FindFile(captured1.Result, "mid.ts").Semantics);
        Assert.Contains(
            captured1.Result.Diagnostics,
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var acceptance = await IncrementalReuseAcceptance.EvaluateAsync(
            captured1.Result,
            snapshot1,
            ProjectSnapshotColdCompilationDifferential.Instance,
            emitRequested: false).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(
            acceptance.Accepted,
            string.Join("; ", acceptance.Differences.Select(static difference =>
                difference.Kind + ":" + difference.Path + ":" + difference.Detail)));
        Assert.Empty(acceptance.Differences);
        Assert.Equal(acceptance.ColdDiagnosticCount, acceptance.CandidateDiagnosticCount);
        Assert.Equal(acceptance.ColdFingerprint, acceptance.CandidateFingerprint);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

        var invalidatedBeforeDispose = plan.InvalidatedModulePaths.ToArray();
        session.Dispose();
        Assert.Equal(invalidatedBeforeDispose, plan.InvalidatedModulePaths);
        Assert.Equal(0, session.Cache.EntryCount);
        Assert.Equal(IncrementalReuseDecision.Incremental, plan.Decision);
    }

    [Fact]
    public void Plan_RealGlobalAugmentation_IsCapturedAndFailsClosed()
    {
        using var workspace = new TempWorkspace("real-global-Augmentation");
        workspace.Write(
            "tsconfig.json",
            """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
            """);
        workspace.Write(
            "src/types.ts",
            "export {};\ndeclare global { interface Window { tscsProbe: string; } }\n");
        workspace.Write("src/leaf.ts", "export const value: number = 1;\n");
        using var snapshot0 = ProjectSnapshot.Create(workspace.Root);
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/leaf.ts", "export const value: number = 2;\n");
        using var snapshot1 = snapshot0.Update(overlay);

        var globalModule = snapshot1.Observation.Graph.Modules.Single(module =>
            module.Path.EndsWith("types.ts", StringComparison.Ordinal));
        var plan = IncrementalReusePlanner.Plan(snapshot0, snapshot1);

        Assert.True(globalModule.AffectsGlobalScope);
        Assert.Equal(IncrementalReuseDecision.FullRebuild, plan.Decision);
        Assert.True(plan.Diagnostics.HasFallback(IncrementalFallbackReason.GlobalScope));
    }

    [Theory]
    [InlineData("export const value: number = ;\n")]
    [InlineData("export interface I { public [key: string]: number; }\n")]
    public void Plan_RealParserFailure_IsCapturedAndFailsClosed(string source)
    {
        using var workspace = new TempWorkspace("real-parse-failure");
        workspace.Write(
            "tsconfig.json",
            """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
            """);
        workspace.Write("src/main.ts", "export const value: number = 1;\n");
        using var snapshot0 = ProjectSnapshot.Create(workspace.Root);
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/main.ts", source);
        using var snapshot1 = snapshot0.Update(overlay);

        var plan = IncrementalReusePlanner.Plan(snapshot0, snapshot1);

        Assert.True(snapshot1.Observation.Graph.ParseErrorModuleCount > 0);
        Assert.Equal(IncrementalReuseDecision.FullRebuild, plan.Decision);
        Assert.True(plan.Diagnostics.HasFallback(IncrementalFallbackReason.ParseFailure));
    }

    private static void AssertConfigurationFallback(
        IncrementalReusePlan plan,
        IncrementalFallbackReason reason)
    {
        Assert.Equal(IncrementalReuseDecision.FullRebuild, plan.Decision);
        Assert.True(plan.RequiresFullRebuild);
        Assert.False(plan.CanReuseDiagnostics);
        Assert.True(
            plan.Diagnostics.HasFallback(reason),
            "Expected fallback " + reason + "; actual=" +
            string.Join(",", plan.Diagnostics.FallbackReasons.Select(static item => item.Reason + ":" + item.Count)));
        Assert.Empty(plan.ReusableModulePaths);
        Assert.Equal(plan.Diagnostics.ModuleCount, plan.InvalidatedModulePaths.Count);
    }

    private static SnapshotObservation CreateObservation(
        long generation,
        IEnumerable<SnapshotModuleObservation>? modules = null,
        IEnumerable<SnapshotFileObservation>? files = null,
        SnapshotConfigObservation? config = null,
        IEnumerable<SnapshotQueryObservation>? queries = null,
        IEnumerable<SnapshotReferenceTypeEdgeObservation>? referenceTypeEdges = null,
        SnapshotLibraryObservation? libraries = null,
        IEnumerable<string>? incompleteReasons = null,
        string compilerFingerprint = "sha256:test-compiler",
        int schemaVersion = SnapshotObservation.CurrentSchemaVersion,
        int parseErrorModuleCount = 0)
    {
        var moduleArray = modules?.ToArray() ?? [];
        var fileArray = files?.ToArray() ?? moduleArray
            .Select(static module => CreateFile(module.Path, module.Path))
            .ToArray();
        var sourceFiles = moduleArray.Select(static module => module.Path).ToArray();
        return new SnapshotObservation(
            generation,
            compilerFingerprint,
            config ?? CreateConfig(sourceFiles),
            fileArray,
            queries ?? [],
            new SnapshotModuleGraphObservation(
                sourceFiles,
                moduleArray,
                referenceTypeEdges ?? [],
                parseErrorModuleCount),
            libraries ?? new SnapshotLibraryObservation([], [], []),
            incompleteReasons,
            schemaVersion);
    }

    private static SnapshotConfigObservation CreateConfig(
        IEnumerable<string> sourceFiles,
        IEnumerable<SnapshotOptionObservation>? options = null,
        SnapshotPathMappingObservation? pathMapping = null,
        string? projectDirectory = null,
        IEnumerable<string>? typeDirectiveFiles = null)
    {
        var directory = projectDirectory ?? SyntheticRoot;
        return new SnapshotConfigObservation(
            Path.Combine(directory, "tsconfig.json"),
            directory,
            options ?? [new SnapshotOptionObservation("Strict", "bool", "true")],
            pathMapping ?? CreatePathMapping([]),
            sourceFiles,
            [],
            typeDirectiveFiles ?? [],
            [],
            [new SnapshotConfigFileObservation(Path.Combine(directory, "tsconfig.json"), "sha256:config")]);
    }

    private static SnapshotPathMappingObservation CreatePathMapping(IEnumerable<SnapshotPathMappingEntry> paths) =>
        new(
            null,
            null,
            paths,
            [],
            [],
            [],
            [],
            [],
            [],
            "es2022",
            "commonjs",
            "node10",
            false,
            false,
            false,
            false,
            false);

    private static SnapshotModuleObservation CreateModule(
        string path,
        bool isExternal = true,
        bool isDeclaration = false,
        IEnumerable<SnapshotModuleEdgeObservation>? edges = null,
        IEnumerable<SnapshotImportTypeReferenceObservation>? importTypes = null,
        IEnumerable<SnapshotReferenceDirectiveObservation>? referencePaths = null,
        bool affectsGlobalScope = false) =>
        new(
            path,
            isDeclaration,
            false,
            false,
            false,
            isExternal,
            "commonjs",
            referencePaths ?? [],
            [],
            edges ?? [],
            importTypes ?? [],
            affectsGlobalScope);

    private static SnapshotModuleEdgeObservation CreateEdge(
        string owner,
        string dependency,
        int ordinal) =>
        new(ordinal, 10, dependency.Length, "import-value", "./" + Path.GetFileNameWithoutExtension(dependency), "./" + Path.GetFileNameWithoutExtension(dependency), dependency);

    private static SnapshotFileObservation CreateFile(string path, string version) =>
        new(path, version.Length, "sha256:" + Convert.ToHexString(Encoding.UTF8.GetBytes(version)).ToLowerInvariant(), IsOverlay: false);

    private static string PathOf(params string[] parts) =>
        Path.Combine(new[] { SyntheticRoot }.Concat(parts).ToArray());

    private static FileCompilation FindFile(CompilationResult result, string fileName) =>
        Assert.Single(result.Files, file => file.Source.FilePath.EndsWith(fileName, StringComparison.Ordinal));

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-incremental-dependency-plan",
                label,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

        internal string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        internal void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
