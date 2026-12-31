using System.Collections;
using System.Reflection;
using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

[Collection("SerializedStress")]
public sealed class ProjectSnapshotLifecycleTests
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    [Fact]
    public void CreateCapturesReadsNegativeResultsAndEnumerationsAcrossDiskChanges()
    {
        using var project = new TemporaryProject();
        var configText = """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "noEmit": true
              },
              "include": ["src"]
            }
            """;
        project.Write("tsconfig.json", configText);
        project.Write("src/main.ts", """
            import { value } from "./dep";
            import "./missing";
            export const result: number = value;
            """);
        project.Write("src/dep.ts", "export const value: number = 1;\n");

        var srcDirectory = project.PathOf("src");
        var mainPath = project.PathOf("src/main.ts");
        var depPath = project.PathOf("src/dep.ts");
        var missingPath = project.PathOf("src/missing.ts");
        var configPath = project.ConfigPath;
        var originalDep = File.ReadAllBytes(depPath);
        var originalConfig = File.ReadAllBytes(configPath);
        var expectedEnumeration = new[] { depPath, mainPath }.OrderBy(static path => path, StringComparer.Ordinal).ToArray();

        using var snapshot = ProjectSnapshot.Create(configPath);
        var initialDiagnostics = DiagnosticSignature(snapshot.CompileSnapshot());
        Assert.Contains(initialDiagnostics, static item => item.Code is 2307 or 2882);
        Assert.Equal(0, snapshot.GetDiagnostics().FileSystem.NotCapturedQueryCount);
        Assert.Equal(
            expectedEnumeration,
            snapshot.FileSystem.EnumerateFiles(srcDirectory).OrderBy(static path => path, StringComparer.Ordinal).ToArray());

        project.Write("src/extra.ts", "export const extra: number = 2;\n");
        project.Write("src/missing.ts", "export const missing: number = 3;\n");
        File.WriteAllText(depPath, "export const value: string = 'changed';\n");
        File.WriteAllText(mainPath, "export const broken: number = 'disk';\n");

        var afterMutationDiagnostics = DiagnosticSignature(snapshot.CompileSnapshot());
        Assert.Equal(initialDiagnostics, afterMutationDiagnostics);
        Assert.Equal(0, snapshot.GetDiagnostics().FileSystem.NotCapturedQueryCount);
        Assert.Equal(
            expectedEnumeration,
            snapshot.FileSystem.EnumerateFiles(srcDirectory).OrderBy(static path => path, StringComparer.Ordinal).ToArray());
        Assert.True(snapshot.FileSystem.FileExists(depPath));
        Assert.Equal(originalDep, snapshot.FileSystem.ReadAllBytes(depPath));
        Assert.False(snapshot.FileSystem.FileExists(missingPath));
        Assert.Throws<FileNotFoundException>(() => snapshot.FileSystem.ReadAllBytes(missingPath));
        Assert.Equal(0, snapshot.GetDiagnostics().FileSystem.NotCapturedQueryCount);

        File.Delete(depPath);
        File.Delete(mainPath);
        File.Delete(configPath);

        var afterDeletionDiagnostics = DiagnosticSignature(snapshot.CompileSnapshot());
        Assert.Equal(initialDiagnostics, afterDeletionDiagnostics);
        Assert.Equal(0, snapshot.GetDiagnostics().FileSystem.NotCapturedQueryCount);
        Assert.Equal(originalDep, snapshot.FileSystem.ReadAllBytes(depPath));
        Assert.Equal(originalConfig, snapshot.FileSystem.ReadAllBytes(configPath));
        Assert.True(snapshot.Files.ContainsKey(depPath));
        Assert.True(snapshot.Files.ContainsKey(mainPath));
        Assert.True(snapshot.Files.ContainsKey(configPath));
    }

    [Fact]
    public void UpdateCapturesNewDiskInputsAndRemainsStableAfterDiskChanges()
    {
        using var project = new TemporaryProject();
        var originalConfig = """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "noEmit": true
              },
              "files": ["src/main.ts"]
            }
            """;
        var originalMain = "export const original: number = 1;\n";
        project.Write("tsconfig.json", originalConfig);
        project.Write("src/main.ts", originalMain);

        var configPath = project.ConfigPath;
        var mainPath = project.PathOf("src/main.ts");
        var addedPath = project.PathOf("src/added.ts");
        var missingUpdatePath = project.PathOf("src/missing-update.ts");
        var baseConfigPath = project.PathOf("configs/base.json");
        var generatedDirectory = project.PathOf("generated");
        var generatedPath = project.PathOf("generated/gen.ts");

        using var original = ProjectSnapshot.Create(configPath);
        Assert.Empty(original.CompileSnapshot().Diagnostics);

        project.Write("configs/base.json", """
            {
              "compilerOptions": {
                "strict": true,
                "noUncheckedIndexedAccess": true
              }
            }
            """);
        project.Write("src/added.ts", "export const added: number = 42;\n");
        project.Write("generated/gen.ts", "export const generated: number = 7;\n");

        var overlayConfig = """
            {
              "extends": "./configs/base.json",
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "noEmit": true
              },
              "include": ["src", "generated"]
            }
            """;
        var overlayMain = """
            import { added } from "./added";
            import "./missing-update";
            export const value: number = added;
            """;
        var overlay = FileOverlay.Create(project.Root)
            .WithFile("tsconfig.json", overlayConfig)
            .WithFile("src/main.ts", overlayMain);

        var addedBytes = File.ReadAllBytes(addedPath);
        var baseConfigBytes = File.ReadAllBytes(baseConfigPath);
        var generatedBytes = File.ReadAllBytes(generatedPath);
        using var updated = original.Update(overlay);
        Assert.NotSame(original, updated);
        Assert.Equal(0, original.Generation);
        Assert.Equal(1, updated.Generation);
        Assert.Equal(originalConfig, File.ReadAllText(configPath));
        Assert.Equal(originalMain, File.ReadAllText(mainPath));
        Assert.False(File.Exists(project.PathOf("overlay-only.ts")));

        Assert.True(updated.Project.Options.Strict);
        Assert.True(updated.Project.Options.NoUncheckedIndexedAccess);
        Assert.Contains(updated.ModulePaths, path => PathComparer.Equals(path, addedPath));
        Assert.Contains(updated.ModulePaths, path => PathComparer.Equals(path, generatedPath));
        Assert.True(updated.Files.TryGetValue(addedPath, out var addedFile));
        Assert.False(addedFile.IsOverlay);
        Assert.True(updated.Files.TryGetValue(baseConfigPath, out var baseConfigFile));
        Assert.False(baseConfigFile.IsOverlay);
        Assert.True(updated.Files.TryGetValue(configPath, out var configFile));
        Assert.True(configFile.IsOverlay);
        Assert.True(updated.Files.TryGetValue(mainPath, out var mainFile));
        Assert.True(mainFile.IsOverlay);
        Assert.True(updated.Files.TryGetValue(generatedPath, out var generatedFile));
        Assert.False(generatedFile.IsOverlay);

        var initialDiagnostics = DiagnosticSignature(updated.CompileSnapshot());
        Assert.Contains(initialDiagnostics, static item => item.Code is 2307 or 2882);
        Assert.Equal(0, updated.GetDiagnostics().FileSystem.NotCapturedQueryCount);
        var updatedSrcEnumeration = updated.FileSystem.EnumerateFiles(project.PathOf("src"))
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        var updatedGeneratedEnumeration = updated.FileSystem.EnumerateFiles(generatedDirectory)
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal([generatedPath], updatedGeneratedEnumeration);

        project.Write("src/extra.ts", "export const extra: number = 99;\n");
        project.Write("generated/extra.ts", "export const extra: number = 100;\n");
        project.Write("src/missing-update.ts", "export const missing: number = 1;\n");
        File.WriteAllText(addedPath, "export const added: string = 'changed';\n");
        File.WriteAllText(generatedPath, "export const generated: string = 'changed';\n");
        File.WriteAllText(baseConfigPath, "{ \"compilerOptions\": { \"strict\": false, \"noUncheckedIndexedAccess\": false } }\n");
        File.WriteAllText(configPath, "not-json");
        File.WriteAllText(mainPath, "export const disk: number = 'broken';\n");

        var afterMutationDiagnostics = DiagnosticSignature(updated.CompileSnapshot());
        Assert.Equal(initialDiagnostics, afterMutationDiagnostics);
        Assert.Equal(0, updated.GetDiagnostics().FileSystem.NotCapturedQueryCount);
        Assert.Equal(
            updatedSrcEnumeration,
            updated.FileSystem.EnumerateFiles(project.PathOf("src")).OrderBy(static path => path, StringComparer.Ordinal).ToArray());
        Assert.Equal(
            updatedGeneratedEnumeration,
            updated.FileSystem.EnumerateFiles(generatedDirectory).OrderBy(static path => path, StringComparer.Ordinal).ToArray());

        File.Delete(addedPath);
        File.Delete(generatedPath);
        File.Delete(missingUpdatePath);
        File.Delete(baseConfigPath);
        File.Delete(configPath);
        File.Delete(mainPath);

        var afterDeletionDiagnostics = DiagnosticSignature(updated.CompileSnapshot());
        Assert.Equal(initialDiagnostics, afterDeletionDiagnostics);
        Assert.Equal(0, updated.GetDiagnostics().FileSystem.NotCapturedQueryCount);
        Assert.Equal(addedBytes, updated.FileSystem.ReadAllBytes(addedPath));
        Assert.Equal(generatedBytes, updated.FileSystem.ReadAllBytes(generatedPath));
        Assert.Equal(baseConfigBytes, updated.FileSystem.ReadAllBytes(baseConfigPath));
        Assert.Equal(overlayConfig, Encoding.UTF8.GetString(updated.FileSystem.ReadAllBytes(configPath)));
        Assert.Equal(overlayMain, Encoding.UTF8.GetString(updated.FileSystem.ReadAllBytes(mainPath)));
        Assert.Empty(original.CompileSnapshot().Diagnostics);
    }

    [Fact]
    public void OverlayStaysTopmostAndReplacementUpdateUsesCapturedBase()
    {
        using var project = new TemporaryProject();
        project.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "noEmit": true
              },
              "files": ["src/main.ts"]
            }
            """);
        project.Write("src/main.ts", """
            import { dep } from "./dep";
            export const value: number = dep;
            """);
        project.Write("src/dep.ts", "export const dep: number = 1;\n");

        var configPath = project.ConfigPath;
        var mainPath = project.PathOf("src/main.ts");
        var depPath = project.PathOf("src/dep.ts");
        var addedPath = project.PathOf("src/added.ts");
        var overlayOnlyPath = project.PathOf("src/overlay-only.ts");
        var originalDep = File.ReadAllBytes(depPath);

        using var original = ProjectSnapshot.Create(configPath);
        Assert.Empty(original.CompileSnapshot().Diagnostics);
        project.Write("src/added.ts", "export const added: number = 5;\n");
        var addedBytes = File.ReadAllBytes(addedPath);

        var overlayMain = """
            import { dep } from "./dep";
            import { added } from "./added";
            import { overlayOnly } from "./overlay-only";
            export const value: string = dep;
            export const sum: number = added + overlayOnly;
            """;
        var overlayDep = "export const dep: string = 'overlay';\n";
        var overlayOnly = "export const overlayOnly: number = 7;\n";
        var overlay = FileOverlay.Create(project.Root)
            .WithFile("src/main.ts", overlayMain)
            .WithFile("src/dep.ts", overlayDep)
            .WithFile("src/overlay-only.ts", overlayOnly);

        using var updated = original.Update(overlay);
        Assert.Empty(updated.CompileSnapshot().Diagnostics);
        Assert.Equal(0, updated.GetDiagnostics().FileSystem.NotCapturedQueryCount);
        Assert.Equal(originalDep, File.ReadAllBytes(depPath));
        Assert.False(File.Exists(overlayOnlyPath));

        Assert.True(updated.Files.TryGetValue(depPath, out var depFile));
        Assert.True(depFile.IsOverlay);
        Assert.True(updated.Files.TryGetValue(mainPath, out var mainFile));
        Assert.True(mainFile.IsOverlay);
        Assert.True(updated.Files.TryGetValue(overlayOnlyPath, out var overlayOnlyFile));
        Assert.True(overlayOnlyFile.IsOverlay);
        Assert.True(updated.Files.TryGetValue(addedPath, out var addedFile));
        Assert.False(addedFile.IsOverlay);

        File.WriteAllText(depPath, "export const dep: number = 999;\n");
        File.WriteAllText(addedPath, "export const added: string = 'changed';\n");
        Assert.Empty(updated.CompileSnapshot().Diagnostics);
        Assert.Equal(0, updated.GetDiagnostics().FileSystem.NotCapturedQueryCount);
        Assert.Equal(overlayDep, Encoding.UTF8.GetString(updated.FileSystem.ReadAllBytes(depPath)));
        Assert.Equal(addedBytes, updated.FileSystem.ReadAllBytes(addedPath));

        File.Delete(addedPath);
        using var replacement = updated.Update(FileOverlay.Empty);
        Assert.NotSame(updated, replacement);
        Assert.Equal(2, replacement.Generation);
        Assert.Equal(0, replacement.Overlay.Count);
        Assert.Empty(replacement.CompileSnapshot().Diagnostics);
        Assert.Equal(0, replacement.GetDiagnostics().FileSystem.NotCapturedQueryCount);
        Assert.Equal(originalDep, replacement.FileSystem.ReadAllBytes(depPath));
        Assert.Equal(addedBytes, replacement.FileSystem.ReadAllBytes(addedPath));
        Assert.False(replacement.Files.ContainsKey(overlayOnlyPath));

        var diskDepBeforeDeletion = File.ReadAllBytes(depPath);
        using var deleted = original.Update(FileOverlay.Create(project.Root).WithDelete("src/dep.ts"));
        var deletedDiagnostics = deleted.CompileSnapshot().Diagnostics.ToArray();
        Assert.Contains(deletedDiagnostics, static diagnostic => diagnostic.Code == 2307);
        Assert.False(deleted.FileSystem.FileExists(depPath));
        Assert.Throws<FileNotFoundException>(() => deleted.FileSystem.ReadAllBytes(depPath));
        Assert.False(deleted.Files.ContainsKey(depPath));
        Assert.Equal(diskDepBeforeDeletion, File.ReadAllBytes(depPath));
    }

    [Fact]
    public void UncapturedQueriesAreClosedAndRecordedDiagnostics()
    {
        using var project = CreateSimpleProject();
        using var snapshot = ProjectSnapshot.Create(project.ConfigPath);
        Assert.Empty(snapshot.CompileSnapshot().Diagnostics);

        var initial = snapshot.GetDiagnostics();
        Assert.Equal(0, initial.Generation);
        Assert.False(initial.IsDisposeRequested);
        Assert.False(initial.IsDisposed);
        Assert.Equal(0, initial.ActiveLeaseCount);
        Assert.Equal(snapshot.ModulePaths.Count, initial.ModuleCount);
        Assert.Equal(snapshot.Files.Count, initial.FileCount);
        Assert.Equal(0, initial.FileSystem.NotCapturedQueryCount);
        Assert.Empty(initial.FileSystem.NotCapturedQueries);
        Assert.True(initial.FileSystem.CapturedFileCount >= 2);

        var novelPath = Path.GetFullPath(project.PathOf("src/novel.ts"));
        var novelBytes = Encoding.UTF8.GetBytes("export const novel: number = 1;\n");
        project.Write("src/novel.ts", Encoding.UTF8.GetString(novelBytes));

        Assert.False(snapshot.FileSystem.FileExists(novelPath));
        Assert.Throws<FileNotFoundException>(() => snapshot.FileSystem.ReadAllBytes(novelPath));
        var afterFallback = snapshot.GetDiagnostics();
        Assert.Equal(2, afterFallback.FileSystem.NotCapturedQueryCount);
        Assert.Equal(2, afterFallback.FileSystem.NotCapturedQueries.Count);
        Assert.Contains(
            afterFallback.FileSystem.NotCapturedQueries,
            query => query.Operation == nameof(IFileSystem.FileExists) && query.Path == novelPath);
        Assert.Contains(
            afterFallback.FileSystem.NotCapturedQueries,
            query => query.Operation == nameof(IFileSystem.ReadAllBytes) && query.Path == novelPath);
        Assert.True(((IList<SnapshotFileSystemQuery>)afterFallback.FileSystem.NotCapturedQueries).IsReadOnly);
        Assert.Equal(0, initial.FileSystem.NotCapturedQueryCount);
        Assert.Empty(initial.FileSystem.NotCapturedQueries);

        Assert.False(snapshot.FileSystem.FileExists(novelPath));
        var repeatedFallback = snapshot.GetDiagnostics();
        Assert.Equal(3, repeatedFallback.FileSystem.NotCapturedQueryCount);
        Assert.Equal(2, repeatedFallback.FileSystem.NotCapturedQueries.Count);
        Assert.Equal(2, afterFallback.FileSystem.NotCapturedQueryCount);
        Assert.Equal(3, snapshot.FileSystemDiagnostics.NotCapturedQueryCount);
    }

    [Fact]
    public void OverlayOnlyUpdates_KeepLayerDepthBoundedAndIsolateFallbackState()
    {
        using var project = new TemporaryProject();
        project.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "noEmit": true
              },
              "files": ["src/main.ts"]
            }
            """);
        const string originalMain = "export const value: number = 0;\n";
        project.Write("src/main.ts", originalMain);
        var mainPath = project.PathOf("src/main.ts");
        var novelPath = project.PathOf("src/novel.ts");

        using var initial = ProjectSnapshot.Create(project.ConfigPath);
        Assert.Equal(1, initial.FileSystemLayerCount);
        Assert.False(initial.FileSystem.FileExists(novelPath));
        Assert.Equal(1, initial.FileSystemDiagnostics.NotCapturedQueryCount);

        var firstOverlay = FileOverlay.Create(project.Root)
            .WithFile("src/main.ts", "export const value: number = 1;\n");
        using var first = initial.Update(firstOverlay);
        Assert.Equal(2, first.FileSystemLayerCount);
        Assert.Equal(0, first.FileSystemDiagnostics.NotCapturedQueryCount);
        Assert.Equal(
            "export const value: number = 1;\n",
            Encoding.UTF8.GetString(first.FileSystem.ReadAllBytes(mainPath)));
        Assert.False(first.FileSystem.FileExists(novelPath));
        Assert.Equal(1, first.FileSystemDiagnostics.NotCapturedQueryCount);
        Assert.Equal(1, initial.FileSystemDiagnostics.NotCapturedQueryCount);

        var secondOverlay = FileOverlay.Create(project.Root)
            .WithFile("src/main.ts", "export const value: number = 2;\n");
        using var second = first.Update(secondOverlay);
        Assert.Equal(2, second.FileSystemLayerCount);
        Assert.Equal(0, second.FileSystemDiagnostics.NotCapturedQueryCount);
        Assert.Equal(1, first.FileSystemDiagnostics.NotCapturedQueryCount);
        Assert.False(second.FileSystem.FileExists(novelPath));
        Assert.Equal(1, second.FileSystemDiagnostics.NotCapturedQueryCount);
        Assert.Equal(1, first.FileSystemDiagnostics.NotCapturedQueryCount);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var canceledOverlay = FileOverlay.Create(project.Root)
            .WithFile("src/main.ts", "export const value: number = 3;\n");
        Assert.ThrowsAny<OperationCanceledException>(() => second.Update(canceledOverlay, cancellation.Token));
        Assert.Equal(2, second.Generation);
        Assert.Equal(2, second.FileSystemLayerCount);
        Assert.Equal(1, second.FileSystemDiagnostics.NotCapturedQueryCount);

        project.Write("src/main.ts", "export const value: number = 99;\n");
        var refreshedCompilation = second.RefreshForDiagnostics();
        using var refreshed = refreshedCompilation.Snapshot;
        Assert.Equal(1, refreshed.FileSystemLayerCount);
        Assert.Equal(0, refreshed.FileSystemDiagnostics.NotCapturedQueryCount);
        Assert.Equal(
            "export const value: number = 99;\n",
            Encoding.UTF8.GetString(refreshed.FileSystem.ReadAllBytes(mainPath)));
    }

    [Fact]
    public void Diagnostics_CountsDistinctCapturedObservationsAndKeepsFallbackStatePerView()
    {
        var directoryA = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tscs-snapshot-count-a"));
        var directoryB = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tscs-snapshot-count-b"));
        var sourceA = Path.Combine(directoryA, "a.ts");
        var sourceB = Path.Combine(directoryB, "b.ts");
        var novelPath = Path.Combine(directoryB, "novel.ts");

        var root = new SnapshotFileSystem(
            new Dictionary<string, byte[]> { [sourceA] = [1] },
            new Dictionary<string, bool> { [sourceA] = true, [directoryA] = true },
            new Dictionary<string, bool> { [directoryA] = true },
            new Dictionary<string, string[]> { [directoryA] = [sourceA] },
            new Dictionary<string, string[]> { [directoryA] = [sourceA] });
        var derived = new SnapshotFileSystem(
            new Dictionary<string, byte[]> { [sourceA] = [2], [sourceB] = [3] },
            new Dictionary<string, bool> { [sourceA] = true, [sourceB] = true },
            new Dictionary<string, bool> { [directoryA] = true, [directoryB] = true },
            new Dictionary<string, string[]> { [directoryA] = [sourceA, sourceB], [directoryB] = [] },
            new Dictionary<string, string[]> { [directoryA] = [], [directoryB] = [directoryA] },
            previous: root);
        var view = SnapshotFileSystem.CreateEmptyView(derived);

        Assert.Equal(2, view.CapturedFileCount);
        var initial = view.GetDiagnostics();
        Assert.Equal(2, initial.CapturedFileCount);
        Assert.Equal(3, initial.CapturedFileExistsCount);
        Assert.Equal(2, initial.CapturedDirectoryExistsCount);
        Assert.Equal(2, initial.CapturedFileEnumerationCount);
        Assert.Equal(2, initial.CapturedDirectoryEnumerationCount);
        Assert.Equal(0, initial.NotCapturedQueryCount);
        Assert.Empty(initial.NotCapturedQueries);
        Assert.True(((IList<SnapshotFileSystemQuery>)initial.NotCapturedQueries).IsReadOnly);

        Assert.False(view.FileExists(novelPath));
        var afterFallback = view.GetDiagnostics();
        Assert.Equal(2, afterFallback.CapturedFileCount);
        Assert.Equal(3, afterFallback.CapturedFileExistsCount);
        Assert.Equal(2, afterFallback.CapturedDirectoryExistsCount);
        Assert.Equal(2, afterFallback.CapturedFileEnumerationCount);
        Assert.Equal(2, afterFallback.CapturedDirectoryEnumerationCount);
        Assert.Equal(1, afterFallback.NotCapturedQueryCount);
        var query = Assert.Single(afterFallback.NotCapturedQueries);
        Assert.Equal(nameof(IFileSystem.FileExists), query.Operation);
        Assert.Equal(novelPath, query.Path);
        Assert.Equal(0, derived.GetDiagnostics().NotCapturedQueryCount);
        Assert.Equal(0, root.GetDiagnostics().NotCapturedQueryCount);
    }

    [Fact]
    public void LeaseDelaysDisposalAndKeepsSnapshotUsableUntilLastRelease()
    {
        using var project = CreateSimpleProject();
        var snapshot = ProjectSnapshot.Create(project.ConfigPath);
        var firstLease = snapshot.AcquireLease();
        var secondLease = snapshot.AcquireLease();
        Assert.Same(snapshot, firstLease.Snapshot);
        Assert.False(firstLease.IsDisposed);
        Assert.Equal(2, snapshot.ActiveLeaseCount);

        snapshot.Dispose();
        snapshot.Dispose();
        Assert.False(snapshot.IsDisposed);
        Assert.True(snapshot.IsDisposeRequested);
        Assert.Equal(2, snapshot.ActiveLeaseCount);
        Assert.Throws<ObjectDisposedException>(() => snapshot.AcquireLease());
        Assert.Equal(2, snapshot.GetDiagnostics().ActiveLeaseCount);
        Assert.Empty(snapshot.CompileSnapshot().Diagnostics);

        using (var derived = snapshot.Update())
        {
            Assert.NotSame(snapshot, derived);
            Assert.Equal(1, derived.Generation);
            Assert.NotSame(snapshot.Project, derived.Project);
            Assert.Empty(derived.CompileSnapshot().Diagnostics);
        }
        Assert.False(snapshot.IsDisposed);

        secondLease.Dispose();
        secondLease.Dispose();
        Assert.True(secondLease.IsDisposed);
        Assert.False(snapshot.IsDisposed);
        Assert.Equal(1, snapshot.ActiveLeaseCount);
        Assert.True(snapshot.IsDisposeRequested);
        Assert.Empty(snapshot.CompileSnapshot().Diagnostics);

        firstLease.Dispose();
        firstLease.Dispose();
        Assert.True(firstLease.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => _ = firstLease.Snapshot);
        Assert.True(snapshot.IsDisposed);
        Assert.Equal(0, snapshot.ActiveLeaseCount);
        Assert.Throws<ObjectDisposedException>(() => snapshot.AcquireLease());
        Assert.Throws<ObjectDisposedException>(() => { _ = snapshot.CompileAsync(); });
        Assert.Throws<ObjectDisposedException>(() => snapshot.CompileSnapshot());
        Assert.Throws<ObjectDisposedException>(() => snapshot.Update());
        Assert.Throws<ObjectDisposedException>(() => { _ = snapshot.RefreshAsync(); });

        snapshot.Dispose();
        Assert.True(snapshot.IsDisposed);

        var unleased = ProjectSnapshot.Create(project.ConfigPath);
        unleased.Dispose();
        Assert.True(unleased.IsDisposeRequested);
        Assert.True(unleased.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => { _ = unleased.CompileAsync(); });
        Assert.Throws<ObjectDisposedException>(() => unleased.Update());
        unleased.Dispose();
        Assert.True(unleased.IsDisposed);
    }

    [Fact]
    public async Task LeaseReleaseAndConcurrentDisposalAreThreadSafe()
    {
        using var project = CreateSimpleProject();
        var snapshot = ProjectSnapshot.Create(project.ConfigPath);
        var leases = Enumerable.Range(0, 16).Select(_ => snapshot.AcquireLease()).ToArray();
        Assert.Equal(leases.Length, snapshot.ActiveLeaseCount);

        using var gate = new ManualResetEventSlim(false);
        var tasks = leases.Select(lease => Task.Run(() =>
        {
            gate.Wait();
            for (var iteration = 0; iteration < 2; iteration++)
            {
                Assert.False(snapshot.IsDisposed);
                Assert.Empty(snapshot.CompileSnapshot().Diagnostics);
            }

            lease.Dispose();
            lease.Dispose();
        })).ToArray();

        snapshot.Dispose();
        Assert.True(snapshot.IsDisposeRequested);
        Assert.False(snapshot.IsDisposed);
        gate.Set();
        await Task.WhenAll(tasks);
        Assert.True(snapshot.IsDisposed);
        Assert.Equal(0, snapshot.ActiveLeaseCount);

        var duplicateTest = ProjectSnapshot.Create(project.ConfigPath);
        var keepAlive = duplicateTest.AcquireLease();
        var repeatedDispose = duplicateTest.AcquireLease();
        duplicateTest.Dispose();
        var disposeTasks = Enumerable.Range(0, 32)
            .Select(_ => Task.Run(() => repeatedDispose.Dispose()))
            .ToArray();
        await Task.WhenAll(disposeTasks);
        Assert.False(duplicateTest.IsDisposed);
        Assert.Equal(1, duplicateTest.ActiveLeaseCount);
        Assert.Empty(duplicateTest.CompileSnapshot().Diagnostics);
        keepAlive.Dispose();
        Assert.True(duplicateTest.IsDisposed);
        Assert.Equal(0, duplicateTest.ActiveLeaseCount);

        var racing = ProjectSnapshot.Create(project.ConfigPath);
        using var ready = new CountdownEvent(9);
        using var raceGate = new ManualResetEventSlim(false);
        var acquireTasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            ready.Signal();
            raceGate.Wait();
            ProjectSnapshotLease lease;
            try
            {
                lease = racing.AcquireLease();
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            using (lease)
            {
                Assert.False(racing.IsDisposed);
                Assert.Empty(racing.CompileSnapshot().Diagnostics);
            }
        })).ToArray();
        var disposeTask = Task.Run(() =>
        {
            ready.Signal();
            raceGate.Wait();
            racing.Dispose();
        });

        Assert.True(ready.Wait(TimeSpan.FromSeconds(10)));
        raceGate.Set();
        await Task.WhenAll(acquireTasks.Append(disposeTask));
        Assert.True(racing.IsDisposed);
        Assert.Equal(0, racing.ActiveLeaseCount);
    }

    [Fact]
    public async Task CancellationReleasesOperationLeasesAndLeavesSnapshotsUsable()
    {
        using var project = CreateSimpleProject();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ProjectSnapshot.CreateAsync(project.ConfigPath, cancellationToken: cancellation.Token));

        using var snapshot = ProjectSnapshot.Create(project.ConfigPath);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => snapshot.CompileAsync(cancellationToken: cancellation.Token));
        Assert.Equal(0, snapshot.ActiveLeaseCount);
        Assert.False(snapshot.IsDisposed);
        Assert.Empty(snapshot.CompileSnapshot().Diagnostics);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => snapshot.RefreshAsync(cancellationToken: cancellation.Token));
        Assert.Equal(0, snapshot.ActiveLeaseCount);
        Assert.False(snapshot.IsDisposed);

        Assert.ThrowsAny<OperationCanceledException>(
            () => snapshot.Update(FileOverlay.Empty, cancellation.Token));
        Assert.Equal(0, snapshot.ActiveLeaseCount);
        Assert.False(snapshot.IsDisposed);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => snapshot.CompileSnapshotAsync(FileOverlay.Empty, cancellationToken: cancellation.Token));
        Assert.Equal(0, snapshot.ActiveLeaseCount);
        Assert.False(snapshot.IsDisposed);
        Assert.Empty(snapshot.CompileSnapshot().Diagnostics);

        var lease = snapshot.AcquireLease();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => snapshot.CompileAsync(cancellationToken: cancellation.Token));
        Assert.Equal(1, snapshot.ActiveLeaseCount);
        Assert.False(snapshot.IsDisposed);
        snapshot.Dispose();
        Assert.False(snapshot.IsDisposed);
        lease.Dispose();
        Assert.True(snapshot.IsDisposed);
        Assert.Equal(0, snapshot.ActiveLeaseCount);
    }

    [Fact]
    public void CompilerOptionsClonePreservesEveryPublicPropertyAndDeepCopiesCollections()
    {
        using var project = new TemporaryProject();
        project.Write("src/main.ts", "export {};\n");
        project.Write("types/example/index.d.ts", "export declare const example: number;\n");
        project.Write("tsconfig.json", RichCompilerOptionsConfig);

        var loaded = ProjectLoader.Load(project.ConfigPath);
        using var snapshot = ProjectSnapshot.Create(project.ConfigPath);
        var firstClone = snapshot.Project;
        AssertProjectEqual(loaded, firstClone);
        AssertOptionsEqual(loaded.Options, firstClone.Options);
        Assert.True(firstClone.Options.HasExplicitTarget);
        Assert.True(firstClone.Options.HasExplicitModule);
        Assert.True(firstClone.Options.HasExplicitModuleResolution);
        Assert.True(firstClone.Options.HasExplicitJsx);
        Assert.True(firstClone.Options.HasExplicitLib);
        Assert.True(firstClone.Options.HasExplicitTypes);
        Assert.True(firstClone.Options.HasExplicitTypeRoots);
        Assert.NotEmpty(firstClone.TypeDirectiveFiles);
        Assert.NotEmpty(firstClone.ConfigDiagnostics);

        var options = firstClone.Options;
        ((string[])options.CustomConditions)[0] = "mutated";
        ((string[])options.ModuleSuffixes)[0] = ".mutated";
        ((string[])options.RootDirs)[0] = "mutated";
        ((string[])options.Lib)[0] = "mutated";
        ((string[])options.Types)[0] = "mutated";
        ((string[])options.TypeRoots)[0] = "mutated";
        var paths = (Dictionary<string, IReadOnlyList<string>>)options.Paths;
        ((string[])paths["@/*"])[0] = "mutated";
        paths["~/*"] = ["mutated"];
        ((string[])firstClone.SourceFiles)[0] = "mutated.ts";
        ((Dictionary<string, string>)firstClone.FileInclusionReasons)["mutated.ts"] = "mutated";
        ((HashSet<string>)firstClone.TypeDirectiveFiles).Add("mutated.d.ts");
        ((Diagnostic[])firstClone.ConfigDiagnostics)[0] =
            ((Diagnostic[])firstClone.ConfigDiagnostics)[0] with { Message = "mutated" };

        var secondClone = snapshot.Project;
        AssertProjectEqual(loaded, secondClone);
        AssertOptionsEqual(loaded.Options, secondClone.Options);
    }

    [Fact]
    public void CompilerOptionsClonePreservesOmittedMarkersAndDerivedDefaults()
    {
        using var project = new TemporaryProject();
        project.Write("src/main.ts", "export {};\n");
        project.Write("tsconfig.json", """
            {
              "files": ["src/main.ts"]
            }
            """);

        var loaded = ProjectLoader.Load(project.ConfigPath);
        using var snapshot = ProjectSnapshot.Create(project.ConfigPath);
        var cloned = snapshot.Project;
        AssertProjectEqual(loaded, cloned);
        AssertOptionsEqual(loaded.Options, cloned.Options);
        Assert.False(cloned.Options.HasExplicitTarget);
        Assert.False(cloned.Options.HasExplicitModule);
        Assert.False(cloned.Options.HasExplicitModuleResolution);
        Assert.False(cloned.Options.HasExplicitJsx);
        Assert.False(cloned.Options.HasExplicitLib);
        Assert.False(cloned.Options.HasExplicitTypes);
        Assert.False(cloned.Options.HasExplicitTypeRoots);
        Assert.Null(cloned.Options.NoImplicitThis);
        Assert.True(cloned.Options.EffectiveNoImplicitThis);
    }

    [Fact]
    public void CompilerOptionsClonePreservesExplicitEmptyCollectionMarkers()
    {
        using var project = new TemporaryProject();
        project.Write("src/main.ts", "export {};\n");
        project.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "lib": [],
                "types": [],
                "typeRoots": []
              },
              "files": ["src/main.ts"]
            }
            """);

        var loaded = ProjectLoader.Load(project.ConfigPath);
        using var snapshot = ProjectSnapshot.Create(project.ConfigPath);
        var cloned = snapshot.Project;
        AssertOptionsEqual(loaded.Options, cloned.Options);
        Assert.True(cloned.Options.HasExplicitLib);
        Assert.True(cloned.Options.HasExplicitTypes);
        Assert.True(cloned.Options.HasExplicitTypeRoots);
        Assert.Empty(cloned.Options.Lib);
        Assert.Empty(cloned.Options.Types);
        Assert.Empty(cloned.Options.TypeRoots);
    }

    private const string RichCompilerOptionsConfig = """
        {
          "compilerOptions": {
            "target": "ES2022",
            "module": "ESNext",
            "moduleResolution": "Node16",
            "jsx": "react-jsx",
            "strict": false,
            "noImplicitAny": false,
            "noImplicitThis": true,
            "strictNullChecks": false,
            "strictPropertyInitialization": false,
            "noUncheckedIndexedAccess": true,
            "exactOptionalPropertyTypes": true,
            "noUncheckedSideEffectImports": false,
            "allowUnusedLabels": false,
            "allowUnreachableCode": false,
            "noFallthroughCasesInSwitch": true,
            "erasableSyntaxOnly": true,
            "isolatedModules": true,
            "verbatimModuleSyntax": true,
            "allowSyntheticDefaultImports": false,
            "esModuleInterop": false,
            "useDefineForClassFields": false,
            "experimentalDecorators": true,
            "emitDecoratorMetadata": true,
            "resolveJsonModule": true,
            "resolvePackageJsonExports": false,
            "resolvePackageJsonImports": false,
            "preserveConstEnums": true,
            "composite": true,
            "customConditions": ["custom-condition"],
            "moduleSuffixes": [".custom"],
            "rootDirs": ["src", "generated"],
            "skipLibCheck": true,
            "skipDefaultLibCheck": true,
            "allowJs": true,
            "noLib": true,
            "declaration": true,
            "declarationMap": true,
            "emitDeclarationOnly": true,
            "sourceMap": true,
            "inlineSourceMap": true,
            "inlineSources": true,
            "removeComments": true,
            "emitBOM": true,
            "sourceRoot": "sources",
            "mapRoot": "maps",
            "newLine": "lf",
            "noEmit": true,
            "noEmitOnError": true,
            "noCheck": true,
            "noResolve": true,
            "noEmitHelpers": true,
            "noImplicitReturns": true,
            "noUnusedLocals": true,
            "importHelpers": true,
            "allowImportingTsExtensions": true,
            "rewriteRelativeImportExtensions": true,
            "jsxFactory": "h",
            "jsxFragmentFactory": "Fragment",
            "jsxImportSource": "preact",
            "reactNamespace": "Preact",
            "rootDir": "src",
            "outDir": "dist",
            "declarationDir": "types-out",
            "baseUrl": ".",
            "paths": {
              "@/*": ["src/*"],
              "~/*": ["generated/*"]
            },
            "lib": ["es2022"],
            "types": ["example"],
            "typeRoots": ["types"],
            "madeUpSnapshotOption": true
          },
          "files": ["src/main.ts"]
        }
        """;

    private static TemporaryProject CreateSimpleProject()
    {
        var project = new TemporaryProject();
        project.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "noEmit": true
              },
              "files": ["src/main.ts"]
            }
            """);
        project.Write("src/main.ts", "export const value: number = 1;\n");
        return project;
    }

    private static (string FilePath, int Start, int Length, DiagnosticSeverity Severity, int Code, string Message)[] DiagnosticSignature(
        CompilationResult result) =>
        result.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ThenBy(static diagnostic => diagnostic.Code)
            .Select(static diagnostic => (
                diagnostic.FilePath,
                diagnostic.Span.Start,
                diagnostic.Span.Length,
                diagnostic.Severity,
                diagnostic.Code,
                diagnostic.Message))
            .ToArray();

    private static void AssertProjectEqual(CompilerProject expected, CompilerProject actual)
    {
        Assert.Equal(expected.ConfigPath, actual.ConfigPath);
        Assert.Equal(expected.Directory, actual.Directory);
        Assert.True(DeepEquals(expected.SourceFiles, actual.SourceFiles), "SourceFiles was not cloned accurately.");
        Assert.True(
            DeepEquals(expected.FileInclusionReasons, actual.FileInclusionReasons),
            "FileInclusionReasons was not cloned accurately.");
        Assert.True(
            DeepEquals(expected.TypeDirectiveFiles, actual.TypeDirectiveFiles),
            "TypeDirectiveFiles was not cloned accurately.");
        Assert.True(
            DeepEquals(expected.ConfigDiagnostics, actual.ConfigDiagnostics),
            "ConfigDiagnostics was not cloned accurately.");
    }

    private static void AssertOptionsEqual(CompilerOptions expected, CompilerOptions actual)
    {
        foreach (var property in typeof(CompilerOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead)
            {
                continue;
            }

            var expectedValue = property.GetValue(expected);
            var actualValue = property.GetValue(actual);
            Assert.True(
                DeepEquals(expectedValue, actualValue),
                $"CompilerOptions.{property.Name} mismatch: expected '{Describe(expectedValue)}', actual '{Describe(actualValue)}'.");
        }
    }

    private static bool DeepEquals(object? expected, object? actual)
    {
        if (ReferenceEquals(expected, actual))
        {
            return true;
        }

        if (expected is null || actual is null)
        {
            return false;
        }

        var expectedType = expected.GetType();
        if (expected is string || expectedType.IsPrimitive || expectedType.IsEnum || expected is decimal)
        {
            return expected.Equals(actual);
        }

        if (expected is IReadOnlySet<string> expectedSet && actual is IReadOnlySet<string> actualSet)
        {
            return expectedSet.SetEquals(actualSet);
        }

        if (expected is IDictionary expectedDictionary && actual is IDictionary actualDictionary)
        {
            if (expectedDictionary.Count != actualDictionary.Count)
            {
                return false;
            }

            foreach (DictionaryEntry entry in expectedDictionary)
            {
                if (!actualDictionary.Contains(entry.Key) ||
                    !DeepEquals(entry.Value, actualDictionary[entry.Key]))
                {
                    return false;
                }
            }

            return true;
        }

        if (expected is IEnumerable expectedSequence && actual is IEnumerable actualSequence)
        {
            var expectedEnumerator = expectedSequence.GetEnumerator();
            var actualEnumerator = actualSequence.GetEnumerator();
            while (true)
            {
                var expectedHasNext = expectedEnumerator.MoveNext();
                var actualHasNext = actualEnumerator.MoveNext();
                if (expectedHasNext != actualHasNext)
                {
                    return false;
                }

                if (!expectedHasNext)
                {
                    return true;
                }

                if (!DeepEquals(expectedEnumerator.Current, actualEnumerator.Current))
                {
                    return false;
                }
            }
        }

        return expected.Equals(actual);
    }

    private static string Describe(object? value) => value switch
    {
        null => "<null>",
        string text => text,
        IEnumerable sequence => "[" + string.Join(", ", sequence.Cast<object?>().Select(Describe)) + "]",
        _ => value.ToString() ?? string.Empty,
    };

    private sealed class TemporaryProject : IDisposable
    {
        public TemporaryProject()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-snapshot-lifecycle",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string ConfigPath => PathOf("tsconfig.json");

        public string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string relativePath, string content)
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
