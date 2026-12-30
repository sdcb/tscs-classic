using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class BundledLibraryIndexCacheTests
{
    private const string Es2022 = "lib.es2022.d.ts";
    private const string Es2021 = "lib.es2021.d.ts";
    private const string Es2022Full = "lib.es2022.full.d.ts";

    [Fact]
    public void RepeatedLoadersReuseClosureAndIndexButCreateFreshSymbols()
    {
        var catalog = CreateCatalog(
            8,
            (Es2022, "/// <reference lib=\"es2021\" />\ndeclare interface SharedProbe { from2022: string; }\n"),
            (Es2021, "declare interface SharedProbe { from2021: number; }\ndeclare var Only2021: SharedProbe;\n"));
        var loaderA = new BundledLibraryLoader(ExplicitLib("es2022"), catalog: catalog);
        var firstNames = loaderA.EnumerateGlobalExportNames().ToArray();

        Assert.Contains("SharedProbe", firstNames);
        Assert.Contains("Only2021", firstNames);
        Assert.Equal(2, catalog.FileBuildCount);
        Assert.Equal(1, catalog.PlanBuildCount);
        var firstPlan = catalog.GetPlan([Es2022]);
        Assert.Equal(new[] { Es2022, Es2021 }, firstPlan.EnabledFiles);

        var loaderB = new BundledLibraryLoader(ExplicitLib("es2022"), catalog: catalog);
        Assert.Equal(firstNames, loaderB.EnumerateGlobalExportNames().ToArray());
        Assert.Equal(1, catalog.PlanBuildCount);
        Assert.True(catalog.PlanHitCount >= 2);
        Assert.Equal(2, catalog.FileBuildCount);
        Assert.Same(firstPlan, catalog.GetPlan([Es2022]));

        Assert.True(loaderA.TryGetType("SharedProbe", out var symbolA));
        Assert.True(loaderB.TryGetType("SharedProbe", out var symbolB));
        Assert.NotSame(symbolA, symbolB);
        Assert.NotSame(loaderA.ProgramContext, loaderB.ProgramContext);
        Assert.Equal(new[] { Es2022, Es2021 }, loaderA.LoadedFileNames);
        Assert.Equal(new[] { Es2022, Es2021 }, loaderB.LoadedFileNames);
        Assert.Equal(1, catalog.PlanBuildCount);
        Assert.Equal(2, catalog.FileBuildCount);
    }

    [Fact]
    public void OptionsAndLibraryRootOrderingHaveDistinctPlans()
    {
        var catalog = CreateCatalog(
            8,
            (Es2022Full, "/// <reference lib=\"es2022\" />\ndeclare interface TargetOnly { full: true; }\n"),
            (Es2022, "/// <reference lib=\"es2021\" />\ndeclare interface SharedProbe { from2022: string; }\n"),
            (Es2021, "declare interface SharedProbe { from2021: number; }\ndeclare var Only2021: SharedProbe;\n"));

        var targetDefault = new BundledLibraryLoader(
            new CompilerOptions { Target = "es2022", NoEmit = true },
            catalog: catalog);
        Assert.Contains("TargetOnly", targetDefault.EnumerateGlobalExportNames());
        Assert.Equal(1, catalog.PlanBuildCount);
        Assert.Equal(new[] { Es2022Full, Es2022, Es2021 }, catalog.GetPlan([Es2022Full]).EnabledFiles);

        var explicitFirst = new BundledLibraryLoader(ExplicitLib("es2022"), catalog: catalog);
        Assert.Contains("SharedProbe", explicitFirst.EnumerateGlobalExportNames());
        Assert.Equal(2, catalog.PlanBuildCount);
        Assert.Equal(new[] { Es2022, Es2021 }, catalog.GetPlan([Es2022]).EnabledFiles);

        var explicitEquivalent = new BundledLibraryLoader(
            ExplicitLib("lib.es2022.d.ts"),
            catalog: catalog);
        var equivalentNames = explicitEquivalent.EnumerateGlobalExportNames();
        Assert.Contains("SharedProbe", equivalentNames);
        Assert.Contains("Only2021", equivalentNames);
        Assert.Equal(new[] { Es2022, Es2021 }, catalog.GetPlan([Es2022]).EnabledFiles);
        Assert.Equal(2, catalog.PlanBuildCount);

        var reversed = catalog.GetPlan([Es2021, Es2022]);
        Assert.Equal(new[] { Es2021, Es2022 }, reversed.EnabledFiles);
        Assert.Equal(new[] { Es2021, Es2022 }, reversed.DeclarationIndex["SharedProbe"]);
        Assert.Equal(3, catalog.PlanBuildCount);

        var noLib = new BundledLibraryLoader(
            new CompilerOptions { Target = "es2022", NoLib = true },
            catalog: catalog);
        Assert.Empty(noLib.EnumerateGlobalExportNames());
        Assert.False(noLib.TryGetType("SharedProbe", out _));
        Assert.Equal(3, catalog.PlanBuildCount);
        Assert.Equal(3, catalog.FileBuildCount);
    }

    [Fact]
    public void ContentSnapshotsAreIsolatedFromEachOtherAndCallerBuffers()
    {
        var alpha = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            [Es2022] = Encoding.UTF8.GetBytes("declare interface AlphaProbe { a: string; }\n"),
        };
        var catalogA = BundledLibraryCatalog.CreateSnapshot(alpha);
        Array.Clear(alpha[Es2022]);
        alpha[Es2022] = Encoding.UTF8.GetBytes("declare interface MutatedProbe { m: boolean; }\n");

        var catalogB = CreateCatalog(
            4,
            (Es2022, "declare interface BetaProbe { b: number; }\n"));
        var loaderA = new BundledLibraryLoader(ExplicitLib("es2022"), catalog: catalogA);
        var loaderB = new BundledLibraryLoader(ExplicitLib("es2022"), catalog: catalogB);

        var namesA = loaderA.EnumerateGlobalExportNames();
        var namesB = loaderB.EnumerateGlobalExportNames();
        Assert.Contains("AlphaProbe", namesA);
        Assert.DoesNotContain("MutatedProbe", namesA);
        Assert.DoesNotContain("BetaProbe", namesA);
        Assert.Contains("BetaProbe", namesB);
        Assert.DoesNotContain("AlphaProbe", namesB);
        Assert.Equal(1, catalogA.PlanBuildCount);
        Assert.Equal(1, catalogB.PlanBuildCount);
        Assert.NotSame(
            catalogA.GetPlan([Es2022]).Texts[Es2022],
            catalogB.GetPlan([Es2022]).Texts[Es2022]);
    }

    [Fact]
    public void AdditionalReferenceLibrariesAreResolvedIntoThePlanKey()
    {
        var catalog = CreateCatalog(
            8,
            (Es2022, "declare interface MainProbe {}\n"),
            (Es2021, "declare interface ReferencedProbe {}\n"));
        var plain = new BundledLibraryLoader(ExplicitLib("es2022"), catalog: catalog);
        Assert.Contains("MainProbe", plain.EnumerateGlobalExportNames());
        Assert.Equal(1, catalog.PlanBuildCount);

        var unresolved = new BundledLibraryLoader(
            ExplicitLib("es2022"),
            additionalLibs: ["not-a-bundled-library"],
            catalog: catalog);
        Assert.Contains("MainProbe", unresolved.EnumerateGlobalExportNames());
        Assert.Equal(1, catalog.PlanBuildCount);
        Assert.Equal(1, catalog.PlanHitCount);

        var withReference = new BundledLibraryLoader(
            ExplicitLib("es2022"),
            additionalLibs: ["lib.es2021.d.ts"],
            catalog: catalog);
        var names = withReference.EnumerateGlobalExportNames();
        Assert.Contains("MainProbe", names);
        Assert.Contains("ReferencedProbe", names);
        Assert.Equal(2, catalog.PlanBuildCount);
        Assert.Equal(new[] { Es2022, Es2021 }, catalog.GetPlan([Es2022, Es2021]).EnabledFiles);
    }

    [Fact]
    public void MissingRootsAndUnresolvedReferencesRemainEmptyWithoutReadingFiles()
    {
        var catalog = CreateCatalog(
            2,
            (Es2022, "/// <reference lib=\"definitely-not-a-bundled-lib\" />\ndeclare interface PresentProbe {}\n"));
        var missing = new BundledLibraryLoader(ExplicitLib("not-in-this-catalog"), catalog: catalog);
        Assert.Empty(missing.EnumerateGlobalExportNames());
        Assert.False(missing.TryGetType("PresentProbe", out _));
        Assert.Equal(1, catalog.PlanBuildCount);
        Assert.Equal(0, catalog.FileBuildCount);

        var present = new BundledLibraryLoader(ExplicitLib("es2022"), catalog: catalog);
        Assert.Contains("PresentProbe", present.EnumerateGlobalExportNames());
        Assert.Equal(2, catalog.PlanBuildCount);
        Assert.Equal(1, catalog.FileBuildCount);
        Assert.Single(catalog.GetPlan([Es2022]).EnabledFiles);

        var noLibCatalog = CreateCatalog(2, (Es2022, "declare interface PresentProbe {}\n"));
        var noLib = new BundledLibraryLoader(
            new CompilerOptions { Lib = ["es2022"], NoLib = true },
            catalog: noLibCatalog);
        Assert.Empty(noLib.EnumerateGlobalExportNames());
        Assert.Equal(0, noLibCatalog.PlanBuildCount);
        Assert.Equal(0, noLibCatalog.FileBuildCount);
    }

    [Fact]
    public void PlanCacheIsBoundedAndEvictionDoesNotInvalidateHeldImmutablePlans()
    {
        var catalog = CreateCatalog(
            2,
            ("lib.es2021.d.ts", "declare interface One {}\n"),
            ("lib.es2022.d.ts", "declare interface Two {}\n"),
            ("lib.es2023.d.ts", "declare interface Three {}\n"),
            ("lib.es2024.d.ts", "declare interface Four {}\n"));
        var planOne = catalog.GetPlan(["lib.es2021.d.ts"]);
        _ = catalog.GetPlan(["lib.es2022.d.ts"]);
        _ = catalog.GetPlan(["lib.es2023.d.ts"]);

        Assert.Equal(2, catalog.MaxPlanEntries);
        Assert.True(catalog.PlanCount <= 2);
        Assert.Equal(3, catalog.PlanBuildCount);
        Assert.True(catalog.PlanEvictionCount >= 1);
        Assert.Contains("One", planOne.DeclarationIndex.Keys);
        Assert.Equal(new[] { "lib.es2021.d.ts" }, planOne.EnabledFiles);

        _ = catalog.GetPlan(["lib.es2021.d.ts"]);
        Assert.Equal(4, catalog.PlanBuildCount);
        Assert.True(catalog.PlanCount <= 2);
        Assert.Equal(3, catalog.FileBuildCount);
    }

    [Fact]
    public async Task ConcurrentLoadersBuildEachPlanOnceAndKeepSymbolsPerLoader()
    {
        var catalog = CreateCatalog(
            8,
            (Es2022, "/// <reference lib=\"es2021\" />\ndeclare interface SharedProbe { from2022: string; }\n"),
            (Es2021, "declare interface SharedProbe { from2021: number; }\n"));
        const int workerCount = 24;
        using var start = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, workerCount)
            .Select(_ => Task.Run(() =>
            {
                start.Wait();
                var loader = new BundledLibraryLoader(ExplicitLib("es2022"), catalog: catalog);
                var names = loader.EnumerateGlobalExportNames().ToArray();
                Assert.True(loader.TryGetType("SharedProbe", out var symbol));
                return (Names: names, Symbol: symbol, ProgramContext: loader.ProgramContext);
            }))
            .ToArray();
        start.Set();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.All(results, static result =>
        {
            Assert.Contains("SharedProbe", result.Names);
        });
        Assert.Equal(1, catalog.PlanBuildCount);
        Assert.Equal(workerCount - 1, catalog.PlanHitCount);
        Assert.Equal(2, catalog.FileBuildCount);
        for (var index = 1; index < results.Length; index++)
        {
            Assert.NotSame(results[0].Symbol, results[index].Symbol);
            Assert.NotSame(results[0].ProgramContext, results[index].ProgramContext);
        }

        var roots = new[] { "lib.es2021.d.ts", "lib.es2022.d.ts", "lib.es2023.d.ts", "lib.es2024.d.ts" };
        var multiCatalog = CreateCatalog(
            4,
            ("lib.es2021.d.ts", "declare interface A {}\n"),
            ("lib.es2022.d.ts", "declare interface B {}\n"),
            ("lib.es2023.d.ts", "declare interface C {}\n"),
            ("lib.es2024.d.ts", "declare interface D {}\n"));
        using var multiStart = new ManualResetEventSlim(false);
        var multiTasks = Enumerable.Range(0, 32)
            .Select(index => Task.Run(() =>
            {
                multiStart.Wait();
                var root = roots[index % roots.Length];
                var plan = multiCatalog.GetPlan([root]);
                Assert.Equal(new[] { root }, plan.EnabledFiles);
                return plan;
            }))
            .ToArray();
        multiStart.Set();
        _ = await Task.WhenAll(multiTasks).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(multiCatalog.PlanCount <= 4);
        Assert.Equal(4, multiCatalog.PlanBuildCount);
        Assert.Equal(4, multiCatalog.FileBuildCount);
    }

    [Fact]
    public async Task RealCompilesAcrossConfigsAndThreadsPreserveDiagnosticsAndLoadedLibraryOrder()
    {
        using var workspace = new TempWorkspace("bundled-library-cache-diff");
        workspace.Write("src/main.ts", """
            export const values: number[] = [1, 2, 3];
            export const text = Object.values(values).join(",");
            export const wrong: string = 42;
            """);
        workspace.Write("tsconfig.es2015.json", """
            {
              "compilerOptions": {
                "strict": true,
                "noEmit": true,
                "target": "ES2015",
                "module": "ESNext",
                "moduleResolution": "Bundler",
                "lib": ["ES2015"],
                "types": []
              },
              "include": ["src/**/*.ts"]
            }
            """);
        workspace.Write("tsconfig.es2017.json", """
            {
              "compilerOptions": {
                "strict": true,
                "noEmit": true,
                "target": "ES2017",
                "module": "ESNext",
                "moduleResolution": "Bundler",
                "lib": ["ES2017"],
                "types": []
              },
              "include": ["src/**/*.ts"]
            }
            """);

        using var es2015 = ProjectSnapshot.Create(Path.Combine(workspace.Root, "tsconfig.es2015.json"));
        using var es2017 = ProjectSnapshot.Create(Path.Combine(workspace.Root, "tsconfig.es2017.json"));
        var oldFirst = await es2015.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        var oldSecond = await es2015.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        var newFirst = await es2017.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        var newSecond = await es2017.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(DiagnosticSignature(oldFirst), DiagnosticSignature(oldSecond));
        Assert.Equal(DiagnosticSignature(newFirst), DiagnosticSignature(newSecond));
        Assert.Equal(oldFirst.LoadedLibraryFiles, oldSecond.LoadedLibraryFiles);
        Assert.Equal(newFirst.LoadedLibraryFiles, newSecond.LoadedLibraryFiles);
        Assert.NotEmpty(oldFirst.LoadedLibraryFiles);
        Assert.DoesNotContain("lib.es2017.object.d.ts", oldFirst.LoadedLibraryFiles);
        Assert.Contains("lib.es2017.object.d.ts", newFirst.LoadedLibraryFiles);
        Assert.Contains(oldFirst.Diagnostics, static diagnostic => diagnostic.Code == 2550);
        Assert.DoesNotContain(newFirst.Diagnostics, static diagnostic => diagnostic.Code == 2550);
        Assert.Contains(oldFirst.Diagnostics, static diagnostic => diagnostic.Code == 2322);
        Assert.Contains(newFirst.Diagnostics, static diagnostic => diagnostic.Code == 2322);

        var parallelResults = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => es2017.CompileAsync(emit: false)))).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.All(parallelResults, result =>
        {
            Assert.Equal(DiagnosticSignature(newFirst), DiagnosticSignature(result));
            Assert.Equal(newFirst.LoadedLibraryFiles, result.LoadedLibraryFiles);
        });
    }

    private static CompilerOptions ExplicitLib(params string[] libs)
    {
        var options = new CompilerOptions
        {
            Target = "es2022",
            Module = "esnext",
            ModuleResolution = "bundler",
            Strict = true,
            NoEmit = true,
        };
        options.Lib = libs;
        return options;
    }

    private static BundledLibraryCatalog CreateCatalog(
        int maxPlanEntries,
        params (string Name, string Text)[] files)
    {
        return BundledLibraryCatalog.CreateSnapshot(
            files.ToDictionary(
                static pair => pair.Name,
                static pair => Encoding.UTF8.GetBytes(pair.Text),
                StringComparer.OrdinalIgnoreCase),
            maxPlanEntries);
    }

    private static string DiagnosticSignature(CompilationResult result) =>
        string.Join(
            '|',
            result.Diagnostics
                .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .Select(static diagnostic =>
                    $"{Path.GetFileName(diagnostic.FilePath)}:{diagnostic.Span.Start}:{diagnostic.Code}:{diagnostic.Message}"));

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-lib-cache-tests",
                label + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

        internal void Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, new UTF8Encoding(false));
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
