using TypeScriptCS.Compilation;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class ProjectSnapshotCaptureDedupeTests
{
    [Fact]
    public async Task CreateAndRefresh_TripleSlashTypes_ModulePathsUseFinalCapturedGraph()
    {
        using var workspace = TempWorkspace.Create("create-refresh");
        SeedTripleTypesProject(workspace, "late", "declare const lateValue: number;\n");

        using var created = ProjectSnapshot.Create(workspace.Root);
        var mainPath = workspace.PathOf("main.ts");
        var latePackagePath = workspace.PathOf("node_modules/@types/late/package.json");
        var lateTypesPath = workspace.PathOf("node_modules/@types/late/index.d.ts");

        await AssertFinalGraphAsync(created, mainPath, lateTypesPath);
        Assert.True(created.Files.ContainsKey(latePackagePath));
        Assert.True(created.Files.ContainsKey(lateTypesPath));

        workspace.Write("main.ts", "/// <reference types=\"next\" />\nexport const value: number = nextValue;\n");
        SeedTypesPackage(workspace, "next", "declare const nextValue: number;\n");
        File.Delete(latePackagePath);
        File.Delete(lateTypesPath);

        using var refreshed = await created.RefreshAsync();
        var nextPackagePath = workspace.PathOf("node_modules/@types/next/package.json");
        var nextTypesPath = workspace.PathOf("node_modules/@types/next/index.d.ts");

        await AssertFinalGraphAsync(created, mainPath, lateTypesPath);
        Assert.True(created.Files.ContainsKey(lateTypesPath));
        Assert.False(created.Files.ContainsKey(nextTypesPath));

        await AssertFinalGraphAsync(refreshed, mainPath, nextTypesPath);
        Assert.True(refreshed.Files.ContainsKey(nextPackagePath));
        Assert.True(refreshed.Files.ContainsKey(nextTypesPath));
        Assert.False(refreshed.Files.ContainsKey(lateTypesPath));
    }

    [Fact]
    public async Task Update_TripleSlashTypes_TracksFinalGraphWithoutMutatingBaseSnapshot()
    {
        using var workspace = TempWorkspace.Create("update-isolation");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const base: number = 1;\n");

        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        var mainPath = workspace.PathOf("main.ts");
        var latePackagePath = workspace.PathOf("node_modules/@types/late/package.json");
        var lateTypesPath = workspace.PathOf("node_modules/@types/late/index.d.ts");

        await AssertFinalGraphAsync(baseSnapshot, mainPath);
        Assert.False(baseSnapshot.Files.ContainsKey(latePackagePath));
        Assert.False(baseSnapshot.Files.ContainsKey(lateTypesPath));

        SeedTypesPackage(workspace, "late", "declare const lateValue: number;\n");
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("main.ts", "/// <reference types=\"late\" />\nexport const value: number = lateValue;\n");

        using var updated = baseSnapshot.Update(overlay);

        await AssertFinalGraphAsync(baseSnapshot, mainPath);
        Assert.False(baseSnapshot.Files.ContainsKey(lateTypesPath));

        await AssertFinalGraphAsync(updated, mainPath, lateTypesPath);
        Assert.True(updated.Files[mainPath].IsOverlay);
        Assert.False(updated.Files[latePackagePath].IsOverlay);
        Assert.False(updated.Files[lateTypesPath].IsOverlay);

        File.Delete(latePackagePath);
        File.Delete(lateTypesPath);

        await AssertFinalGraphAsync(updated, mainPath, lateTypesPath);
        await AssertFinalGraphAsync(baseSnapshot, mainPath);
    }

    [Fact]
    public async Task CreateEmptyUpdateAndRefresh_ProduceEquivalentFinalGraphCapture()
    {
        using var workspace = TempWorkspace.Create("projection-diff");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"nodenext","moduleResolution":"nodenext","resolveJsonModule":true,"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", """
            /// <reference types="late" />
            import { dep } from "./dep";
            import data from "./data.json";
            export const value: number = lateValue + dep + data.value;
            """);
        workspace.Write("dep.ts", "export const dep: number = 1;\n");
        workspace.Write("data.json", "{\"value\":2}\n");
        SeedTypesPackage(workspace, "late", "declare const lateValue: number;\n");

        using var created = ProjectSnapshot.Create(workspace.Root);
        using var updated = created.Update();
        using var refreshed = await created.RefreshAsync();
        var expectedPaths = new[]
        {
            workspace.PathOf("main.ts"),
            workspace.PathOf("dep.ts"),
            workspace.PathOf("data.json"),
            workspace.PathOf("node_modules/@types/late/index.d.ts"),
        };

        await AssertFinalGraphAsync(created, expectedPaths);
        await AssertSameProjectionAsync(created, updated, expectedPaths);
        await AssertSameProjectionAsync(created, refreshed, expectedPaths);
    }

    [Fact]
    public async Task LeaseAndPreCanceledOperations_PreserveFinalGraphAndPendingDisposeBoundaries()
    {
        using var workspace = TempWorkspace.Create("lease-cancel");
        SeedTripleTypesProject(workspace, "late", "declare const lateValue: number;\n");
        var mainPath = workspace.PathOf("main.ts");
        var lateTypesPath = workspace.PathOf("node_modules/@types/late/index.d.ts");
        var snapshot = ProjectSnapshot.Create(workspace.Root);
        var lease = snapshot.AcquireLease();

        try
        {
            snapshot.Dispose();
            Assert.True(snapshot.IsDisposeRequested);
            Assert.False(snapshot.IsDisposed);
            Assert.Equal(1, snapshot.ActiveLeaseCount);
            await AssertFinalGraphAsync(snapshot, mainPath, lateTypesPath);

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var canceledOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("main.ts", "export const canceled: number = 1;\n");

            Assert.ThrowsAny<OperationCanceledException>(
                () => snapshot.Update(canceledOverlay, cancellation.Token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => snapshot.CompileAsync(cancellationToken: cancellation.Token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => snapshot.RefreshAsync(cancellationToken: cancellation.Token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => snapshot.CompileSnapshotAsync(canceledOverlay, cancellationToken: cancellation.Token));

            Assert.Equal(1, snapshot.ActiveLeaseCount);
            Assert.False(snapshot.IsDisposed);
            await AssertFinalGraphAsync(snapshot, mainPath, lateTypesPath);

            SeedTypesPackage(workspace, "next", "declare const nextValue: number;\n");
            var nextOverlay = FileOverlay.Create(workspace.Root)
                .WithFile("main.ts", "/// <reference types=\"next\" />\nexport const value: number = nextValue;\n");
            using var child = snapshot.Update(nextOverlay);
            var nextTypesPath = workspace.PathOf("node_modules/@types/next/index.d.ts");

            await AssertFinalGraphAsync(child, mainPath, nextTypesPath);
            await AssertFinalGraphAsync(snapshot, mainPath, lateTypesPath);

            lease.Dispose();
            lease.Dispose();
            Assert.True(snapshot.IsDisposed);
            Assert.Equal(0, snapshot.ActiveLeaseCount);
            Assert.Throws<ObjectDisposedException>(() => snapshot.Update());
            Assert.Throws<ObjectDisposedException>(() => { _ = snapshot.CompileAsync(); });

            await AssertFinalGraphAsync(child, mainPath, nextTypesPath);
        }
        finally
        {
            lease.Dispose();
            snapshot.Dispose();
        }
    }

    private static async Task AssertSameProjectionAsync(
        ProjectSnapshot expected,
        ProjectSnapshot actual,
        IReadOnlyList<string> expectedPaths)
    {
        await AssertFinalGraphAsync(expected, expectedPaths.ToArray());
        await AssertFinalGraphAsync(actual, expectedPaths.ToArray());

        Assert.Equal(expected.ModulePaths, actual.ModulePaths);
        var expectedFiles = expected.Files.Values
            .OrderBy(static file => file.Path, StringComparer.Ordinal)
            .ToArray();
        var actualFiles = actual.Files.Values
            .OrderBy(static file => file.Path, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expectedFiles, actualFiles);
    }

    private static async Task AssertFinalGraphAsync(
        ProjectSnapshot snapshot,
        params string[] expectedPaths)
    {
        AssertFinalGraph(snapshot, expectedPaths);
        var result = await snapshot.CompileAsync(emit: false);
        Assert.False(result.HasErrors, Describe(result));
        Assert.Equal(snapshot.ModulePaths.Count, result.Files.Count);
        for (var index = 0; index < snapshot.ModulePaths.Count; index++)
        {
            Assert.True(
                PathsEqual(snapshot.ModulePaths[index], result.Files[index].Source.FilePath),
                $"Compile result file {index} differs: expected '{snapshot.ModulePaths[index]}', actual '{result.Files[index].Source.FilePath}'.");
        }

        AssertNoNotCaptured(snapshot);
    }

    private static void AssertFinalGraph(ProjectSnapshot snapshot, IReadOnlyList<string> expectedPaths)
    {
        Assert.Equal(expectedPaths.Count, snapshot.ModulePaths.Count);
        for (var index = 0; index < expectedPaths.Count; index++)
        {
            Assert.True(
                PathsEqual(expectedPaths[index], snapshot.ModulePaths[index]),
                $"ModulePaths[{index}] differs: expected '{expectedPaths[index]}', actual '{snapshot.ModulePaths[index]}'.");
        }

        AssertNoNotCaptured(snapshot);
    }

    private static void AssertNoNotCaptured(ProjectSnapshot snapshot)
    {
        var diagnostics = snapshot.FileSystemDiagnostics;
        Assert.True(
            diagnostics.NotCapturedQueryCount == 0,
            $"Unexpected physical fallback(s): {string.Join(", ", diagnostics.NotCapturedQueries.Select(static query => $"{query.Operation}:{query.Path}"))}");
    }

    private static void SeedTripleTypesProject(TempWorkspace workspace, string typeName, string declaration)
    {
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write(
            "main.ts",
            $"/// <reference types=\"{typeName}\" />\nexport const value: number = {typeName}Value;\n");
        SeedTypesPackage(workspace, typeName, declaration);
    }

    private static void SeedTypesPackage(TempWorkspace workspace, string typeName, string declaration)
    {
        workspace.Write(
            $"node_modules/@types/{typeName}/package.json",
            $"{{\"name\":\"@types/{typeName}\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}}\n");
        workspace.Write($"node_modules/@types/{typeName}/index.d.ts", declaration);
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(
            Path.GetFullPath(left),
            Path.GetFullPath(right),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string Describe(CompilationResult result) =>
        string.Join(" | ", result.Diagnostics.Select(static diagnostic => $"TS{diagnostic.Code}: {diagnostic.Message}"));

    private sealed class TempWorkspace : IDisposable
    {
        private TempWorkspace(string root)
        {
            Root = root;
        }

        public string Root { get; }

        public static TempWorkspace Create(string label)
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                "tscs-capture-dedupe-tests",
                label,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return new TempWorkspace(root);
        }

        public string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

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
