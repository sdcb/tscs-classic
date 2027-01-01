using System.Reflection;
using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class RetainComboRegressionTests
{
    private const string IncrementalConfig = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
        """;

    [Fact]
    public void TypeSubstituter_ReleasesScratchWhilePreservingResultCachesAndUnwindingCancellation()
    {
        var mapped = new TypeParameterType("Mapped");
        var unbound = new TypeParameterType("Unbound");
        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance)
        {
            [mapped.Identity] = PrimitiveType.String,
        };
        var substituter = new TypeRelations.TypeSubstituter(mapping);
        var lazy = new ConditionalType(
            new TypeParameterType("DeferredCheck"),
            PrimitiveType.String,
            trueType: null,
            falseType: null,
            trueTypeResolver: () => mapped,
            falseTypeResolver: () => mapped);

        var substitutedLazy = Assert.IsType<ConditionalType>(substituter.Apply(lazy));
        Assert.Same(substitutedLazy, substituter.Apply(lazy));

        var shape = new ObjectType(null, () =>
        [
            new TsProperty("value", mapped, false, false),
        ]);
        var substitutedShape = Assert.IsType<ObjectType>(substituter.Apply(shape));
        Assert.NotSame(shape, substitutedShape);
        Assert.Same(PrimitiveType.String, substitutedShape.Properties[0].Type);
        Assert.Same(substitutedShape, substituter.Apply(shape));

        Assert.Equal(0, Assert.IsType<int>(PrivateField(substituter, "_applyDepth")));
        Assert.Null(PrivateField(substituter, "_activeDeferred"));
        Assert.Null(PrivateField(substituter, "_identityActive"));
        Assert.Null(PrivateField(substituter, "_activeInstantiationIdentities"));
        Assert.Null(PrivateField(substituter, "_activeObjects"));
        Assert.Null(PrivateField(substituter, "_identityPresence"));
        Assert.Null(PrivateField(substituter, "_functions"));
        Assert.Null(PrivateField(substituter, "_constructors"));
        Assert.NotNull(PrivateField(substituter, "_objects"));
        Assert.NotNull(PrivateField(substituter, "_deferred"));

        var unrelated = new ArrayType(unbound);
        Assert.Same(unrelated, substituter.Apply(unrelated));
        mapping[unbound.Identity] = PrimitiveType.Number;
        var rebound = Assert.IsType<ArrayType>(substituter.Apply(unrelated));
        Assert.NotSame(unrelated, rebound);
        Assert.Same(PrimitiveType.Number, rebound.ElementType);
        Assert.Null(PrivateField(substituter, "_identityPresence"));

        var exception = Assert.Throws<OperationCanceledException>(() =>
            substituter.Apply(new CancelingDeferredType()));
        Assert.Contains("synthetic substitution cancellation", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, Assert.IsType<int>(PrivateField(substituter, "_applyDepth")));
        Assert.Null(PrivateField(substituter, "_activeDeferred"));
        Assert.Null(PrivateField(substituter, "_identityActive"));
        Assert.Null(PrivateField(substituter, "_identityPresence"));
        Assert.Same(substitutedShape, substituter.Apply(shape));
    }

    [Fact]
    public void ConditionalType_AppliesLazyBranchSubstitutionChainInnerToOuterOnce()
    {
        var t0 = new TypeParameterType("T0");
        var t1 = new TypeParameterType("T1");
        var t2 = new TypeParameterType("T2");
        var f0 = new TypeParameterType("F0");
        var f1 = new TypeParameterType("F1");
        var f2 = new TypeParameterType("F2");
        var inner = CreateSubstituter((t0.Identity, t1), (f0.Identity, f1));
        var outer = CreateSubstituter((t1.Identity, t2), (f1.Identity, f2));
        var trueCalls = 0;
        var falseCalls = 0;
        var original = new ConditionalType(
            new TypeParameterType("Check"),
            PrimitiveType.String,
            trueType: null,
            falseType: null,
            trueTypeResolver: () =>
            {
                trueCalls++;
                return t0;
            },
            falseTypeResolver: () =>
            {
                falseCalls++;
                return f0;
            });

        var once = Assert.IsType<ConditionalType>(inner.Apply(original));
        var twice = Assert.IsType<ConditionalType>(outer.Apply(once));
        Assert.Null(once.ResolvedTrueType);
        Assert.Null(once.ResolvedFalseType);
        Assert.Null(twice.ResolvedTrueType);
        Assert.Null(twice.ResolvedFalseType);
        Assert.Equal(0, trueCalls);
        Assert.Equal(0, falseCalls);

        Assert.Same(t2, twice.TrueType);
        Assert.NotSame(t1, twice.TrueType);
        Assert.Same(t2, twice.TrueType);
        Assert.Equal(1, trueCalls);
        Assert.Same(f2, twice.FalseType);
        Assert.NotSame(f1, twice.FalseType);
        Assert.Same(f2, twice.FalseType);
        Assert.Equal(1, falseCalls);
        Assert.Same(t1, once.TrueType);
        Assert.Same(f1, once.FalseType);
        Assert.Equal(2, trueCalls);
        Assert.Equal(2, falseCalls);

        var settledTrueCalls = 0;
        var settledFalseCalls = 0;
        var settling = new ConditionalType(
            new TypeParameterType("Check"),
            PrimitiveType.String,
            trueType: null,
            falseType: null,
            trueTypeResolver: () =>
            {
                settledTrueCalls++;
                return t0;
            },
            falseTypeResolver: () =>
            {
                settledFalseCalls++;
                return f0;
            });
        var settledOnce = Assert.IsType<ConditionalType>(inner.Apply(settling));
        Assert.Same(t1, settledOnce.TrueType);
        Assert.Equal(1, settledTrueCalls);
        var settledTwice = Assert.IsType<ConditionalType>(outer.Apply(settledOnce));
        Assert.Equal(1, settledTrueCalls);
        Assert.Same(t2, settledTwice.ResolvedTrueType);
        Assert.Same(t2, settledTwice.TrueType);
        Assert.Equal(1, settledTrueCalls);
        Assert.Null(settledTwice.ResolvedFalseType);
        Assert.Same(f2, settledTwice.FalseType);
        Assert.Equal(1, settledFalseCalls);
    }

    [Fact]
    public void BundledLibraryLoader_DeduplicatesQueryEventsAcrossModulesWithoutChangingOrder()
    {
        var catalog = CreateCatalog(
            8,
            ("lib.es2022.d.ts",
                "/// <reference lib=\"es2021\" />\n" +
                "declare interface RetainProbe { from2022: string; }\n" +
                "declare var RetainValue: RetainProbe;\n"),
            ("lib.es2021.d.ts",
                "declare interface RetainProbe { from2021: number; }\n" +
                "declare namespace RetainSpace { interface Marker {} }\n"));
        var loader = new BundledLibraryLoader(CreateOptions(), catalog: catalog);
        const string consumer = @"src\consumer.ts";
        const string worker = @"src\worker.ts";
        TypeSymbol firstSymbol = null!;

        using (loader.BeginModule(consumer))
        {
            Assert.True(loader.TryGetType("RetainProbe", out var first));
            Assert.True(loader.TryGetType("RetainProbe", out var secondSymbol));
            firstSymbol = first;
            Assert.Same(firstSymbol, secondSymbol);
            Assert.True(loader.TryGetValue("RetainValue", out _));
            Assert.True(loader.TryGetValue("RetainValue", out _));
        }

        Assert.Equal(new[] { "lib.es2022.d.ts", "lib.es2021.d.ts" }, loader.LoadedFileNames);
        var merged = Assert.IsType<ObjectType>(Assert.IsType<InterfaceSymbol>(firstSymbol).Type);
        Assert.Equal(new[] { "from2021", "from2022" }, merged.Properties.Select(static p => p.Name).ToArray());

        var firstSnapshot = loader.SnapshotModuleLibraryQueries();
        var consumerEvents = firstSnapshot[consumer];
        Assert.Equal(new[] { "type:RetainProbe", "value:RetainValue" }, consumerEvents.Select(static e => e.Key));
        Assert.Equal(new[] { "lib.es2022.d.ts", "lib.es2021.d.ts" }, consumerEvents[0].CandidateFiles);
        Assert.Equal(new[] { "lib.es2022.d.ts" }, consumerEvents[1].CandidateFiles);
        Assert.Single(firstSnapshot[consumer], static e => e.Key == "type:RetainProbe");
        var queryLoadedSnapshot = loader.SnapshotQueryLoadedLibraryFiles();
        var queryLoaded = Assert.Single(queryLoadedSnapshot);
        Assert.Equal("type:RetainProbe", queryLoaded.Key);
        Assert.Equal(new[] { "lib.es2022.d.ts", "lib.es2021.d.ts" }, queryLoaded.Value);

        using (loader.BeginModule(worker))
        {
            Assert.False(loader.TryGetType("MissingRetain", out _));
            Assert.False(loader.TryGetType("MissingRetain", out _));
            Assert.True(loader.TryGetType("RetainProbe", out _));
            Assert.True(loader.TryGetType("RetainProbe", out _));
        }

        Assert.Equal(2, loader.SnapshotModuleLibraryQueries()[consumer].Count);
        var workerEvents = loader.SnapshotModuleLibraryQueries()[worker];
        Assert.Equal(new[] { "type:MissingRetain", "type:RetainProbe" }, workerEvents.Select(static e => e.Key));
        Assert.Empty(workerEvents[0].CandidateFiles);
        Assert.Equal(new[] { "lib.es2022.d.ts", "lib.es2021.d.ts" }, workerEvents[1].CandidateFiles);

        using (loader.BeginModule(consumer))
        {
            Assert.NotNull(loader.GetNamespaceScope("RetainSpace"));
            Assert.True(loader.TryGetType("RetainProbe", out _));
            Assert.True(loader.TryGetValue("RetainValue", out _));
        }

        var replayed = loader.SnapshotModuleLibraryQueries();
        Assert.Equal(
            new[] { "type:RetainProbe", "value:RetainValue", "namespace:RetainSpace" },
            replayed[consumer].Select(static e => e.Key));
        Assert.Equal(new[] { "lib.es2021.d.ts" }, replayed[consumer][2].CandidateFiles);
        Assert.Equal(2, firstSnapshot[consumer].Count);
        Assert.Contains(replayed[worker], static e => e.Key == "type:RetainProbe");
        foreach (var pair in replayed)
        {
            Assert.Equal(pair.Value.Count, pair.Value.Select(static e => e.Key).Distinct(StringComparer.Ordinal).Count());
        }
    }

    [Fact]
    public void BundledLibraryLoader_KeepsSameNameAcrossQueryKindsDistinct()
    {
        var catalog = CreateCatalog(
            4,
            ("lib.es2022.d.ts",
                "declare interface DualQuery { value: number; }\n" +
                "declare var DualQuery: { value: number };\n" +
                "declare namespace DualQuery { interface Marker {} }\n"));
        var loader = new BundledLibraryLoader(CreateOptions(), catalog: catalog);
        const string consumer = @"src\dual.ts";

        using (loader.BeginModule(consumer))
        {
            Assert.True(loader.TryGetType("DualQuery", out _));
            Assert.True(loader.TryGetValue("DualQuery", out _));
            Assert.NotNull(loader.GetNamespaceScope("DualQuery"));
            Assert.True(loader.TryGetType("DualQuery", out _));
            Assert.True(loader.TryGetValue("DualQuery", out _));
            Assert.NotNull(loader.GetNamespaceScope("DualQuery"));
        }

        var events = Assert.Single(loader.SnapshotModuleLibraryQueries()).Value;
        Assert.Equal(
            new[] { "type:DualQuery", "value:DualQuery", "namespace:DualQuery" },
            events.Select(static item => item.Key));
        var queryLoaded = Assert.Single(loader.SnapshotQueryLoadedLibraryFiles());
        Assert.Equal("type:DualQuery", queryLoaded.Key);
        Assert.Equal(new[] { "lib.es2022.d.ts" }, queryLoaded.Value);
    }

    [Fact]
    public async Task IncrementalSession_ReusesLibraryEventReplayAndRecoversAfterCancellation()
    {
        using var workspace = new TempWorkspace("retain-combo-session");
        workspace.Write("tsconfig.json", IncrementalConfig);
        workspace.Write(
            "src/a.ts",
            "export interface Box<T extends string = \"ok\"> { value: T; }\n" +
            "export const box: Box = { value: \"ok\" };\n" +
            "export const cache = new Map<string, Promise<number>>();\n" +
            "export type CacheKey = ReadonlyMap<string, number>;\n");
        workspace.Write(
            "src/b.ts",
            "export interface Peer<T extends string = \"ok\"> { value: T; }\n" +
            "export const peer: Peer = { value: \"ok\" };\n" +
            "export const peerCache = new Map<string, Promise<number>>();\n" +
            "export type PeerKey = ReadonlyMap<string, number>;\n");

        using var session = new SemanticIncrementalSession();
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            Assert.Equal(SemanticIncrementalDecision.Baseline, baseline.Result.Stats.Decision);
            var baselineLibraries = baseline.Result.LoadedLibraryFiles.ToArray();
            Assert.NotEmpty(baselineLibraries);
            var baselineAttribution = Assert.IsType<LoadedLibraryAttribution>(baseline.LoadedLibraryAttribution);
            var skippedPath = workspace.PathOf("src/b.ts");
            Assert.True(baselineAttribution.ModuleLibraryQueries.TryGetValue(skippedPath, out var baselineQueries));
            Assert.NotEmpty(baselineQueries);
            AssertUniqueModuleQueryKeys(baselineAttribution);

            var reuseOverlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/a.ts",
                    "export interface Box<T extends string = \"ok\"> { value: T; }\n" +
                    "export const box: Box = { value: \"updated\" };\n" +
                    "export const cache = new Map<string, Promise<number>>();\n" +
                    "export type CacheKey = ReadonlyMap<string, number>;\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, reuseOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.True(updated.Eligible, updated.EligibilityDetail);
                Assert.True(
                    updated.Result.Stats.Decision == SemanticIncrementalDecision.Incremental,
                    $"Decision={updated.Result.Stats.Decision}; " +
                    $"Fallbacks={string.Join(",", updated.Result.Stats.FallbackReasons)}; " +
                    $"PlanFallbacks={string.Join(",", updated.Result.Stats.PlanFallbackReasons)}; " +
                    $"AttributionFailure={updated.LoadedLibraryAttributionFailure}");
                Assert.True(FindFile(updated.Result, "src/a.ts").WasChecked);
                Assert.True(FindFile(updated.Result, "src/b.ts").WasReused);
                Assert.Equal(baselineLibraries, updated.Result.LoadedLibraryFiles);
                var updatedAttribution = Assert.IsType<LoadedLibraryAttribution>(updated.LoadedLibraryAttribution);
                Assert.Null(updated.LoadedLibraryAttributionFailure);
                Assert.True(updatedAttribution.ModuleLibraryQueries.TryGetValue(skippedPath, out var updatedQueries));
                Assert.Equal(baselineQueries.Select(static q => q.Key), updatedQueries.Select(static q => q.Key));
                Assert.Equal(
                    baselineQueries.Select(static q => string.Join("|", q.CandidateFiles)),
                    updatedQueries.Select(static q => string.Join("|", q.CandidateFiles)));
                Assert.Equal(
                    baselineAttribution.QueryLoadedLibraryFiles
                        .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
                        .Select(static pair => pair.Key + "=" + string.Join("|", pair.Value)),
                    updatedAttribution.QueryLoadedLibraryFiles
                        .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
                        .Select(static pair => pair.Key + "=" + string.Join("|", pair.Value)));
                AssertUniqueModuleQueryKeys(updatedAttribution);
                await AssertColdParityAsync(workspace.Root, reuseOverlay, updated.Result);
            }
            finally
            {
                updated.Snapshot.Dispose();
            }

            var cancelOverlay = FileOverlay.Create(workspace.Root).WithFile(
                "src/a.ts",
                "export interface Box<T extends string = \"ok\"> { value: T; }\n" +
                "export const box: Box = { value: \"changed\" };\n" +
                "export const cache = new Set<Promise<number>>();\n" +
                "export type CacheKey = ReadonlyMap<string, number>;\n");
            using var cancellation = new CancellationTokenSource();
            var canceled = false;
            Assert.ThrowsAny<OperationCanceledException>(() => session.UpdateForDiagnostics(
                baseline,
                cancelOverlay,
                cancellation.Token,
                checkpoint =>
                {
                    if (checkpoint == CompilationCheckpoint.ModuleBind)
                    {
                        canceled = true;
                        cancellation.Cancel();
                    }
                }));
            Assert.True(canceled);

            var recovered = await session.UpdateForDiagnosticsAsync(baseline, cancelOverlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.NotEmpty(recovered.Result.LoadedLibraryFiles);
                if (recovered.LoadedLibraryAttribution is { } recoveredAttribution)
                {
                    AssertUniqueModuleQueryKeys(recoveredAttribution);
                }
                await AssertColdParityAsync(workspace.Root, cancelOverlay, recovered.Result);
            }
            finally
            {
                recovered.Snapshot.Dispose();
            }
        }
        finally
        {
            baseline.Snapshot.Dispose();
        }
    }

    private static object? PrivateField(TypeRelations.TypeSubstituter substituter, string name) =>
        typeof(TypeRelations.TypeSubstituter)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(substituter);

    private static TypeRelations.TypeSubstituter CreateSubstituter(
        params (object Key, TsType Value)[] entries)
    {
        var mapping = new Dictionary<object, TsType>(ReferenceEqualityComparer.Instance);
        foreach (var (key, value) in entries)
        {
            mapping[key] = value;
        }

        return new TypeRelations.TypeSubstituter(mapping);
    }

    private static CompilerOptions CreateOptions()
    {
        var options = new CompilerOptions
        {
            Target = "es2022",
            Module = "esnext",
            ModuleResolution = "bundler",
            Strict = true,
            NoEmit = true,
        };
        options.Lib = ["es2022"];
        return options;
    }

    private static BundledLibraryCatalog CreateCatalog(
        int maxPlanEntries,
        params (string Name, string Text)[] files) =>
        BundledLibraryCatalog.CreateSnapshot(
            files.ToDictionary(
                static pair => pair.Name,
                static pair => Encoding.UTF8.GetBytes(pair.Text),
                StringComparer.OrdinalIgnoreCase),
            maxPlanEntries);

    private static void AssertUniqueModuleQueryKeys(LoadedLibraryAttribution attribution)
    {
        foreach (var pair in attribution.ModuleLibraryQueries)
        {
            Assert.Equal(
                pair.Value.Count,
                pair.Value.Select(static query => query.Key).Distinct(StringComparer.Ordinal).Count());
        }
    }

    private static async Task AssertColdParityAsync(
        string projectRoot,
        FileOverlay? overlay,
        SemanticIncrementalCompilationResult warmResult)
    {
        using var coldSnapshot = await ProjectSnapshot.CreateAsync(projectRoot, overlay)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var coldResult = await coldSnapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        var report = IncrementalReuseAcceptance.Compare(
            warmResult.CreateDiagnosticSnapshot(),
            IncrementalDiagnosticSnapshot.FromCompilation(coldResult));
        Assert.True(
            report.Accepted,
            string.Join("; ", report.Differences.Select(static difference =>
                difference.Kind + ":" + difference.Path + ":" + difference.Detail)));
    }

    private static SemanticIncrementalFileResult FindFile(
        SemanticIncrementalCompilationResult result,
        string relativePath)
    {
        var suffix = relativePath.Replace('/', Path.DirectorySeparatorChar);
        return Assert.Single(result.Files, file =>
            file.FilePath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class CancelingDeferredType : DeferredType
    {
        public override string DisplayName => "canceling";

        internal override TsType Materialize() => this;

        internal override TsType Substitute(TypeRelations.TypeSubstituter substituter) =>
            throw new OperationCanceledException("synthetic substitution cancellation");
    }

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-retain-combo",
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
            File.WriteAllText(path, content, new UTF8Encoding(false));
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
