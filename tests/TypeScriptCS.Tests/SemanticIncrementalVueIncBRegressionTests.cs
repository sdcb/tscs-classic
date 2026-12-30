using TypeScriptCS.Compilation;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class SemanticIncrementalVueIncBRegressionTests
{
    private const string Config = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","lib":["es5"],"module":"commonjs","types":[]},"include":["src/**/*.ts"]}
        """;

    [Fact]
    public async Task NoChanges_ReportsZeroCheckedPathsAndZeroProjectEntries()
    {
        using var workspace = new TempWorkspace("nochanges-zero-paths");
        workspace.Write("tsconfig.json", Config);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/b.ts", "export const b: string = 'b';\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var updated = await session.UpdateForDiagnosticsAsync(
                    baseline,
                    FileOverlay.Create(workspace.Root))
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.NoChanges, updated.Result.Stats.Decision);
            Assert.Equal(0, updated.Result.Stats.CheckedFileCount);
            Assert.Equal(2, updated.Result.Stats.SkippedFileCount);
            Assert.Equal(0, updated.Result.Stats.CheckedModulePathCount);
            Assert.Equal(0, updated.Result.Stats.UnexpectedCheckedModulePathCount);
            Assert.Equal(0, updated.Result.Stats.ProjectSemanticCheckEntryCount);
            Assert.Equal(0, updated.Result.Stats.SemanticCheckEntryCount);
            Assert.Empty(updated.Result.Stats.FallbackReasons);

            await AssertColdParityAsync(workspace.Root, FileOverlay.Create(workspace.Root), updated.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Fact]
    public async Task ResidualCycleLocalReuse_RepeatedCheckCallbacks_ArePathAccounted()
    {
        using var workspace = new TempWorkspace("residual-cycle-repeated-check");
        workspace.Write("tsconfig.json", Config);
        workspace.Write(
            "src/cycle-a.ts",
            "import { b } from \"./cycle-b\";\nexport function a() { return b() + 1; }\n");
        workspace.Write(
            "src/cycle-b.ts",
            "import { a } from \"./cycle-a\";\nexport function b() { void a; return 1; }\n");
        workspace.Write(
            "src/leaf.ts",
            "import { a } from \"./cycle-a\";\nexport function leaf() { return a() + 1; }\n");
        workspace.Write("src/unrelated.ts", "export const unrelated: number = 3;\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile(
                    "src/leaf.ts",
                    "import { a } from \"./cycle-a\";\nexport function leaf() { return a() + 2; }\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);

            Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Result.Stats.Decision);
            Assert.True(updated.Result.Stats.LocalReuseApplied, updated.Result.Stats.FallbackDetail);
            Assert.Equal(3, updated.Result.Stats.CheckedFileCount);
            Assert.Equal(1, updated.Result.Stats.SkippedFileCount);
            Assert.Equal(3, updated.Result.Stats.CheckedModulePathCount);
            Assert.Equal(0, updated.Result.Stats.UnexpectedCheckedModulePathCount);
            Assert.True(
                updated.Result.Stats.ProjectSemanticCheckEntryCount > 3,
                $"projectEntries={updated.Result.Stats.ProjectSemanticCheckEntryCount}");
            Assert.True(
                updated.Result.Stats.ProjectSemanticCheckEntryCount >= updated.Result.Stats.CheckedModulePathCount);
            Assert.Equal(
                updated.Result.Stats.SemanticCheckEntryCount,
                updated.Result.Stats.ProjectSemanticCheckEntryCount +
                updated.Result.Stats.BundledLibrarySemanticCheckEntryCount);
            Assert.Empty(updated.Result.Stats.FallbackReasons);
            await AssertColdParityAsync(workspace.Root, overlay, updated.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    private static async Task AssertColdParityAsync(
        string projectRoot,
        FileOverlay overlay,
        SemanticIncrementalCompilationResult warmResult)
    {
        using var coldSnapshot = await ProjectSnapshot.CreateAsync(projectRoot, overlay)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var coldResult = await coldSnapshot.CompileAsync(emit: false)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var report = IncrementalReuseAcceptance.Compare(
            warmResult.CreateDiagnosticSnapshot(),
            IncrementalDiagnosticSnapshot.FromCompilation(coldResult));
        Assert.True(
            report.Accepted,
            string.Join("; ", report.Differences.Select(static difference =>
                difference.Kind + ":" + difference.Path + ":" + difference.Detail)));
    }

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-semantic-vueincb",
                label,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

        internal void Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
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
