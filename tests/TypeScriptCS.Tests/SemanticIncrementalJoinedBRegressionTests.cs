using TypeScriptCS.Compilation;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class SemanticIncrementalJoinedBRegressionTests
{
    private const string PinnedConfig = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"]},"include":["src/**/*.ts"]}
        """;

    [Fact]
    public async Task PinnedLocalReuse_LibraryOrderChangeWithSkippedQueries_FailsClosedThenRecovers()
    {
        using var workspace = new TempWorkspace("joinedb-library-order-change");
        workspace.Write("tsconfig.json", PinnedConfig);
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write("node_modules/@types/node/index.d.ts", "");
        workspace.Write("src/a.ts", "export type A = IteratorYieldResult<number>;\n");
        workspace.Write("src/z.ts", "export const bad: ReadonlyMap<string, number> = {};\n");

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var baselineDiagnostic = Assert.Single(
                baseline.Result.FullDiagnostics,
                static diagnostic => diagnostic.Code == 2740);
            // Canonical plan-rank merging matches the pinned Go checker: collection members
            // precede iterable augmentation members regardless of which module queries first.
            Assert.Contains("forEach, get, has, size", baselineDiagnostic.Message);

            var removedFirstConsumer = FileOverlay.Create(workspace.Root)
                .WithFile("src/a.ts", "export type A = number;\n");
            var fallback = await session.UpdateForDiagnosticsAsync(baseline, removedFirstConsumer)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(fallback.Snapshot);

            Assert.True(fallback.Eligible, fallback.EligibilityDetail);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, fallback.Result.Stats.Decision);
            Assert.Equal(
                1,
                fallback.Result.Stats.GetFallbackCount(
                    SemanticIncrementalFallbackReason.LoadedLibraryClosureChanged));
            Assert.Equal(0, fallback.Result.Stats.SkippedFileCount);
            var coldDiagnostic = Assert.Single(
                fallback.Result.FullDiagnostics,
                static diagnostic => diagnostic.Code == 2740);
            Assert.Equal(baselineDiagnostic.Message, coldDiagnostic.Message);
            await AssertColdParityAsync(workspace.Root, removedFirstConsumer, fallback.Result);

            var nextEdit = removedFirstConsumer
                .WithFile("src/a.ts", "export type A = string;\n");
            var recovered = await session.UpdateForDiagnosticsAsync(fallback, nextEdit)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(recovered.Snapshot);
            Assert.True(recovered.Result.Stats.LocalReuseApplied, recovered.Result.Stats.FallbackDetail);
            Assert.Equal(1, recovered.Result.Stats.CheckedFileCount);
            Assert.Equal(2, recovered.Result.Stats.SkippedFileCount);
            Assert.Empty(recovered.Result.Stats.FallbackReasons);
            await AssertColdParityAsync(workspace.Root, nextEdit, recovered.Result);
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
        FileOverlay? overlay,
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
                "tscs-semantic-joinedb",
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
