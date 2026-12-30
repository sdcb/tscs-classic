using TypeScriptCS.Compilation;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class SemanticIncrementalPinnedUnresolvedProbeTests
{
    private const string PinnedConfig = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"]},"include":["src/**/*.ts"]}
        """;

    private const string DefaultConfig = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":[]},"include":["src/**/*.ts"]}
        """;

    [Fact]
    public async Task PinnedAmbientDeclaredStaticImport_AdmittedWithPreservedQueries_AndIncrementalLeaf()
    {
        using var workspace = new ProbeWorkspace("pinned-unresolved-leaf");
        WritePinnedFixture(workspace);

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var baselineQueries = baseline.Snapshot.Observation.Queries;
            var missingQueries = baselineQueries
                .Where(static query => query.Path.Contains("missing-package", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(static query => QueryKey(query), static query => query.DescribeAnswer(), StringComparer.Ordinal);
            Assert.NotEmpty(missingQueries);

            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/leaf.ts", "export const leafValue: number = 2;\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);

            Assert.True(updated.Eligible, updated.EligibilityDetail);
            Assert.Equal(SemanticIncrementalDecision.Incremental, updated.Result.Stats.Decision);
            Assert.Equal(1, updated.Result.Stats.CheckedFileCount);
            Assert.Equal(3, updated.Result.Stats.SkippedFileCount);
            Assert.DoesNotContain(
                updated.Result.Stats.PlanFallbackReasons,
                static item => item.Reason == IncrementalFallbackReason.UnresolvedDependency);

            var updatedQueries = updated.Snapshot.Observation.Queries;
            var updatedKeys = updatedQueries.Select(QueryKey).ToHashSet(StringComparer.Ordinal);
            Assert.All(baselineQueries, query => Assert.Contains(QueryKey(query), updatedKeys));
            var updatedMissing = updatedQueries
                .Where(static query => query.Path.Contains("missing-package", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(static query => QueryKey(query), static query => query.DescribeAnswer(), StringComparer.Ordinal);
            Assert.Equal(missingQueries, updatedMissing);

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

    [Fact]
    public async Task PinnedAmbientDeclaredStaticImport_ResolutionChangeInSameOverlayForcesFullRebuild()
    {
        using var workspace = new ProbeWorkspace("pinned-unresolved-resolution");
        WritePinnedFixture(workspace);

        using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
        var baseline = await session.CreateForDiagnosticsAsync(workspace.Root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            Assert.True(baseline.Eligible, baseline.EligibilityDetail);
            var overlay = FileOverlay.Create(workspace.Root)
                .WithFile("src/leaf.ts", "export const leafValue: number = 2;\n")
                .WithFile(
                    "node_modules/missing-package/package.json",
                    "{\"name\":\"missing-package\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n")
                .WithFile(
                    "node_modules/missing-package/index.d.ts",
                    "export const value: string;\n");
            var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                .WaitAsync(TimeSpan.FromSeconds(30));
            snapshots.Add(updated.Snapshot);

            Assert.True(updated.Eligible, updated.EligibilityDetail);
            Assert.Equal(SemanticIncrementalDecision.FullRebuild, updated.Result.Stats.Decision);
            Assert.Equal(0, updated.Result.Stats.SkippedFileCount);
            Assert.True(
                updated.Result.Stats.PlanFallbackReasons.Any(static item =>
                    item.Reason == IncrementalFallbackReason.ResolutionQueryChanged && item.Count > 0),
                string.Join(",", updated.Result.Stats.PlanFallbackReasons.Select(static item => item.Reason + ":" + item.Count)));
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

    [Fact]
    public async Task PinnedAmbientDeclaredStaticImport_DynamicImportRelativeDefaultAndUndeclaredRemainFailClosed()
    {
        using (var dynamicWorkspace = new ProbeWorkspace("pinned-unresolved-dynamic"))
        {
            WritePinnedFixture(dynamicWorkspace);
            using var session = new SemanticIncrementalSession(enableExperimentalLocalReuse: true);
            var baseline = await session.CreateForDiagnosticsAsync(dynamicWorkspace.Root)
                .WaitAsync(TimeSpan.FromSeconds(30));
            var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
            try
            {
                Assert.True(baseline.Eligible, baseline.EligibilityDetail);
                var overlay = FileOverlay.Create(dynamicWorkspace.Root)
                    .WithFile("src/leaf.ts", "export const load = () => import(\"missing-package\");\n");
                var updated = await session.UpdateForDiagnosticsAsync(baseline, overlay)
                    .WaitAsync(TimeSpan.FromSeconds(30));
                snapshots.Add(updated.Snapshot);

                Assert.False(updated.Eligible);
                Assert.Contains("dynamic-import", updated.EligibilityDetail, StringComparison.Ordinal);
                Assert.Equal(SemanticIncrementalDecision.FullRebuild, updated.Result.Stats.Decision);
                Assert.Equal(0, updated.Result.Stats.SkippedFileCount);
                await AssertColdParityAsync(dynamicWorkspace.Root, overlay, updated.Result);
            }
            finally
            {
                foreach (var snapshot in snapshots)
                {
                    snapshot.Dispose();
                }
            }
        }

        using (var relativeWorkspace = new ProbeWorkspace("pinned-unresolved-relative"))
        {
            relativeWorkspace.Write("tsconfig.json", PinnedConfig);
            WriteNodeDirective(relativeWorkspace);
            relativeWorkspace.Write(
                "src/unresolved.ts",
                "import { value } from \"./missing\";\nexport const unresolvedValue = value;\n");
            using var session = new SemanticIncrementalSession();
            var baseline = await session.CreateForDiagnosticsAsync(relativeWorkspace.Root)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.False(baseline.Eligible);
                Assert.Contains("unresolved-or-dynamic-edge", baseline.EligibilityDetail, StringComparison.Ordinal);
            }
            finally
            {
                baseline.Snapshot.Dispose();
            }
        }

        using (var undeclaredWorkspace = new ProbeWorkspace("pinned-unresolved-undeclared"))
        {
            undeclaredWorkspace.Write("tsconfig.json", PinnedConfig);
            WriteNodeDirective(undeclaredWorkspace);
            undeclaredWorkspace.Write(
                "src/unresolved.ts",
                "import { value } from \"missing-package\";\nexport const unresolvedValue = value;\n");
            using var session = new SemanticIncrementalSession();
            var baseline = await session.CreateForDiagnosticsAsync(undeclaredWorkspace.Root)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.False(baseline.Eligible);
                Assert.Contains("unresolved-or-dynamic-edge", baseline.EligibilityDetail, StringComparison.Ordinal);
            }
            finally
            {
                baseline.Snapshot.Dispose();
            }
        }

        using (var defaultWorkspace = new ProbeWorkspace("unresolved-default-ineligible"))
        {
            defaultWorkspace.Write("tsconfig.json", DefaultConfig);
            defaultWorkspace.Write(
                "src/unresolved.ts",
                "import { value } from \"missing-package\";\nexport const unresolvedValue = value;\n");
            using var session = new SemanticIncrementalSession();
            var baseline = await session.CreateForDiagnosticsAsync(defaultWorkspace.Root)
                .WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                Assert.False(baseline.Eligible);
                Assert.Contains("unresolved-or-dynamic-edge", baseline.EligibilityDetail, StringComparison.Ordinal);
            }
            finally
            {
                baseline.Snapshot.Dispose();
            }
        }
    }

    private static string QueryKey(SnapshotQueryObservation query) =>
        query.Kind + "|" + query.Path;

    private static void WritePinnedFixture(ProbeWorkspace workspace)
    {
        workspace.Write("tsconfig.json", PinnedConfig);
        WriteNodeDirective(workspace);
        workspace.Write(
            "src/unresolved.ts",
            "import { value } from \"missing-package\";\nexport const unresolvedValue = value;\n");
        workspace.Write("src/leaf.ts", "export const leafValue: number = 1;\n");
        workspace.Write(
            "src/ambient.d.ts",
            "declare module \"missing-package\" {\n  export const value: string;\n}\n");
    }

    private static void WriteNodeDirective(ProbeWorkspace workspace)
    {
        workspace.Write(
            "node_modules/@types/node/package.json",
            "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
        workspace.Write(
            "node_modules/@types/node/index.d.ts",
            "declare module \"node:probe\" {\n  export const value: number;\n}\n");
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
                difference.Kind + ":" + difference.Path + ":" + difference.Detail)) +
            " | warmDecision=" + warmResult.Stats.Decision +
            ", checked=" + warmResult.Stats.CheckedFileCount +
            ", skipped=" + warmResult.Stats.SkippedFileCount +
            ", fallbacks=" + string.Join(",", warmResult.Stats.FallbackReasons.Select(static item => item.Reason + ":" + item.Count)));
    }

    private sealed class ProbeWorkspace : IDisposable
    {
        internal ProbeWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-semantic-vue-inc",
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
