using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class SessionBoundaryBugProbes
{
    [Fact]
    public void SnapshotFileSystem_IsClosed_DoesNotAdmitPhysicalFileCreatedAfterCapture()
    {
        using var workspace = new TempWorkspace("closed-snapshot");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"include":["*.ts"]}
            """);
        workspace.Write("main.ts", "export const value = 1;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        var root = NormalizeDirectory(workspace.Root);
        var mainPath = workspace.PathOf("main.ts");
        var configPath = workspace.PathOf("tsconfig.json");
        var latePath = workspace.PathOf("late.ts");
        workspace.Write("late.ts", "export const late = 2;\n");
        Assert.True(File.Exists(latePath));
        Assert.Equal(mainPath, Assert.Single(snapshot.Project.SourceFiles), ignoreCase: OperatingSystem.IsWindows());

        // Snapshot enumerations replay the raw directory listing, including tsconfig.json.
        var rootFiles = snapshot.FileSystem.EnumerateFiles(root)
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal([mainPath, configPath], rootFiles, PathComparer);
        Assert.DoesNotContain(rootFiles, path => PathComparer.Equals(path, latePath));
        Assert.DoesNotContain(
            rootFiles,
            path => string.Equals(Path.GetFileName(path), "late.ts", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, snapshot.GetDiagnostics().FileSystem.NotCapturedQueryCount);
        Assert.DoesNotContain(
            snapshot.GetDiagnostics().FileSystem.NotCapturedQueries,
            query => query.Operation == nameof(IFileSystem.EnumerateFiles) && PathComparer.Equals(query.Path, root));

        Assert.False(snapshot.FileSystem.FileExists(latePath));
        var readException = Assert.Throws<FileNotFoundException>(() => snapshot.FileSystem.ReadAllBytes(latePath));
        Assert.Equal(latePath, readException.FileName, ignoreCase: OperatingSystem.IsWindows());
        Assert.DoesNotContain(
            snapshot.GetDiagnostics().FileSystem.NotCapturedQueries,
            query => query.Operation == nameof(IFileSystem.EnumerateFiles) && PathComparer.Equals(query.Path, root));
    }

    [Fact]
    public void SnapshotFileSystem_UncapturedRootEnumeration_FailsClosedAndRecordsNotCaptured()
    {
        using var workspace = new TempWorkspace("uncaptured-root-enumeration");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"noEmit":true},"files":[]}
            """);
        workspace.Write("main.ts", "export const value = 1;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var root = NormalizeDirectory(workspace.Root);

        Assert.Throws<DirectoryNotFoundException>(() => snapshot.FileSystem.EnumerateFiles(root).ToArray());

        var diagnostics = snapshot.GetDiagnostics().FileSystem;
        Assert.Equal(1, diagnostics.NotCapturedQueryCount);
        var query = Assert.Single(diagnostics.NotCapturedQueries);
        Assert.Equal(nameof(IFileSystem.EnumerateFiles), query.Operation);
        Assert.Equal(root, query.Path, ignoreCase: OperatingSystem.IsWindows());
    }

    [Fact]
    public void DirectoryEnumeration_ExistingEmptyAndMissingFollowSharedContract()
    {
        using var workspace = new TempWorkspace("directory-enumeration-contract");
        var root = NormalizeDirectory(workspace.Root);
        var emptyDirectory = workspace.PathOf("empty");
        var missingDirectory = workspace.PathOf("missing");
        Directory.CreateDirectory(emptyDirectory);
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"include":["empty/**/*.ts"]}
            """);

        var physical = PhysicalFileSystem.Instance;
        Assert.Empty(physical.EnumerateFiles(emptyDirectory).ToArray());
        Assert.Throws<DirectoryNotFoundException>(
            () => physical.EnumerateFiles(missingDirectory).ToArray());
        Assert.Empty(CompilationFileSystem.EnumerateFiles(emptyDirectory));
        Assert.Throws<DirectoryNotFoundException>(
            () => CompilationFileSystem.EnumerateFiles(missingDirectory));

        using var snapshot = ProjectSnapshot.Create(root);
        Assert.Empty(snapshot.FileSystem.EnumerateFiles(emptyDirectory));
        Assert.Equal(0, snapshot.GetDiagnostics().FileSystem.NotCapturedQueryCount);
    }

    [Fact]
    public async Task CompileSnapshot_DoesNotDiscoverTslibAddedAfterCreate()
    {
        using var workspace = new TempWorkspace("tslib-late");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"commonjs","importHelpers":true,"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export * from \"./dep\";\n");
        workspace.Write("dep.ts", "export const dep = 1;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        Assert.Contains((await snapshot.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 2354);

        workspace.Write("node_modules/tslib/package.json", """
            {"name":"tslib","version":"1.0.0","types":"tslib.d.ts"}
            """);
        workspace.Write("node_modules/tslib/tslib.d.ts", "export declare function __exportStar(m: object, exports: object): void;\n");

        var afterPhysicalAdd = await snapshot.CompileAsync(emit: false);
        Assert.Contains(afterPhysicalAdd.Diagnostics, static d => d.Code == 2354);
    }

    [Fact]
    public async Task CompileSnapshot_DoesNotResolveTripleSlashTypesAddedAfterCreate()
    {
        using var workspace = new TempWorkspace("types-reference-late");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "/// <reference types=\"late\" />\nexport const value: number = lateValue;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        Assert.Contains((await snapshot.CompileAsync(emit: false)).Diagnostics, static d => d.Code == 2688);

        workspace.Write("node_modules/@types/late/package.json", """
            {"name":"@types/late","version":"1.0.0","types":"index.d.ts"}
            """);
        workspace.Write("node_modules/@types/late/index.d.ts", "declare const lateValue: number;\n");

        var afterPhysicalAdd = await snapshot.CompileAsync(emit: false);
        Assert.Contains(afterPhysicalAdd.Diagnostics, static d => d.Code == 2688);
    }

    [Fact]
    public void Update_CapturesNewPhysicalSourceInFileTable()
    {
        using var workspace = new TempWorkspace("update-source-table");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const base = 1;\n");
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        workspace.Write("late.ts", "export const value = 1;\n");
        var overlay = FileOverlay.Create()
            .WithFile("main.ts", "import { value } from \"./late\";\nexport const n: number = value;\n");

        using var updated = baseSnapshot.Update(overlay);

        Assert.Contains(workspace.PathOf("late.ts"), updated.ModulePaths);
        Assert.True(updated.Files.ContainsKey(workspace.PathOf("late.ts")));
        Assert.False(updated.Files[workspace.PathOf("late.ts")].IsOverlay);
    }

    [Fact]
    public async Task Update_CapturesNewPhysicalSourceForCompilationStability()
    {
        using var workspace = new TempWorkspace("update-source-stability");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const base = 1;\n");
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        workspace.Write("late.ts", "export const value = 1;\n");
        var overlay = FileOverlay.Create()
            .WithFile("main.ts", "import { value } from \"./late\";\nexport const n: number = value;\n");
        using var updated = baseSnapshot.Update(overlay);
        Assert.False((await updated.CompileAsync(emit: false)).HasErrors);

        File.Delete(workspace.PathOf("late.ts"));

        var result = await updated.CompileAsync(emit: false);
        Assert.False(result.HasErrors, Describe(result));
    }

    [Fact]
    public void Update_CapturesNewPhysicalPackageJsonAndDeclarationInFileTable()
    {
        using var workspace = new TempWorkspace("update-package-table");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"module":"nodenext","moduleResolution":"nodenext","strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const base = 1;\n");
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        workspace.Write("node_modules/pkg/package.json", """
            {"name":"pkg","version":"1.0.0","type":"module","types":"index.d.ts"}
            """);
        workspace.Write("node_modules/pkg/index.d.ts", "export declare const value: number;\n");
        var overlay = FileOverlay.Create()
            .WithFile("main.ts", "import { value } from \"pkg\";\nexport const n: number = value;\n");

        using var updated = baseSnapshot.Update(overlay);

        Assert.Contains(workspace.PathOf("node_modules/pkg/index.d.ts"), updated.ModulePaths);
        Assert.True(updated.Files.ContainsKey(workspace.PathOf("node_modules/pkg/package.json")));
        Assert.True(updated.Files.ContainsKey(workspace.PathOf("node_modules/pkg/index.d.ts")));
    }

    [Fact]
    public async Task Update_CapturesNewPhysicalPackageForCompilationStability()
    {
        using var workspace = new TempWorkspace("update-package-stability");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"module":"nodenext","moduleResolution":"nodenext","strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const base = 1;\n");
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        workspace.Write("node_modules/pkg/package.json", """
            {"name":"pkg","version":"1.0.0","type":"module","types":"index.d.ts"}
            """);
        workspace.Write("node_modules/pkg/index.d.ts", "export declare const value: number;\n");
        var overlay = FileOverlay.Create()
            .WithFile("main.ts", "import { value } from \"pkg\";\nexport const n: number = value;\n");
        using var updated = baseSnapshot.Update(overlay);
        Assert.False((await updated.CompileAsync(emit: false)).HasErrors);

        File.Delete(workspace.PathOf("node_modules/pkg/index.d.ts"));

        var result = await updated.CompileAsync(emit: false);
        Assert.False(result.HasErrors, Describe(result));
    }

    [Fact]
    public void Update_CapturesPhysicalExtendedConfigUsedDuringUpdate()
    {
        using var workspace = new TempWorkspace("update-extends");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":false,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export function identity(value) { return value; }\n");
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        workspace.Write("late-base.json", """
            {"compilerOptions":{"strict":true,"noEmit":true,"outDir":"late-out"}}
            """);
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("tsconfig.json", "{\"extends\":\"./late-base.json\",\"files\":[\"main.ts\"]}\n");

        using var updated = baseSnapshot.Update(overlay);

        Assert.True(updated.Project.Options.Strict);
        Assert.True(updated.Files.ContainsKey(workspace.PathOf("late-base.json")));
        Assert.Equal(
            "{\"compilerOptions\":{\"strict\":true,\"noEmit\":true,\"outDir\":\"late-out\"}}",
            System.Text.Encoding.UTF8.GetString(updated.FileSystem.ReadAllBytes(workspace.PathOf("late-base.json"))));
    }

    [Fact]
    public void ModuleResolverDefault_NoScope_PhysicalPackageJsonChangesAreObserved()
    {
        using var workspace = new TempWorkspace("module-resolver-default");
        workspace.Write("node_modules/pkg/package.json", "{\"type\":\"commonjs\"}\n");
        workspace.Write("node_modules/pkg/main.ts", "export const value = 1;\n");
        var mainPath = workspace.PathOf("node_modules/pkg/main.ts");

        Assert.Equal(ModuleFormat.CommonJs, ModuleResolver.Default.GetFileModuleFormat(mainPath));
        workspace.Write("node_modules/pkg/package.json", "{\"type\":\"module\"}\n");

        Assert.Equal(ModuleFormat.EsModule, ModuleResolver.Default.GetFileModuleFormat(mainPath));
    }

    [Fact]
    public void ReusedModuleResolver_NoScope_PhysicalPackageJsonChangesAreObserved()
    {
        using var workspace = new TempWorkspace("module-resolver-reused");
        workspace.Write("node_modules/pkg/package.json", "{\"type\":\"commonjs\"}\n");
        workspace.Write("node_modules/pkg/main.ts", "export const value = 1;\n");
        var mainPath = workspace.PathOf("node_modules/pkg/main.ts");
        var options = new CompilerOptions
        {
            Module = "nodenext",
            ModuleResolution = "nodenext",
        };
        var reused = new ModuleResolver(options);

        Assert.Equal(ModuleFormat.CommonJs, reused.GetFileModuleFormat(mainPath));
        workspace.Write("node_modules/pkg/package.json", "{\"type\":\"module\"}\n");
        Assert.Equal(ModuleFormat.EsModule, new ModuleResolver(options).GetFileModuleFormat(mainPath));
        Assert.Equal(ModuleFormat.EsModule, reused.GetFileModuleFormat(mainPath));
    }

    [Fact]
    public async Task PreCanceledOperations_ObserveCancellationAndRestoreAmbientScope()
    {
        using var workspace = new TempWorkspace("pre-cancel");
        workspace.Write("tsconfig.json", "{\"compilerOptions\":{\"noEmit\":true},\"files\":[\"main.ts\"]}");
        workspace.Write("main.ts", "export const value = 1;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProjectSnapshot.CreateAsync(workspace.Root, cancellationToken: cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => snapshot.RefreshAsync(cancellationToken: cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => snapshot.CompileAsync(cancellationToken: cancellation.Token));
        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
    }

    [Fact]
    public async Task CompileSnapshotAsync_PreCanceledWithOverlay_DoesNotApplyOverlayFirst()
    {
        using var workspace = new TempWorkspace("pre-cancel-overlay");
        workspace.Write("tsconfig.json", "{\"compilerOptions\":{\"noEmit\":true},\"files\":[\"main.ts\"]}");
        workspace.Write("main.ts", "export const value = 1;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var deletingOverlay = FileOverlay.Create().WithDelete("tsconfig.json");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            snapshot.CompileSnapshotAsync(deletingOverlay, emit: false, cancellationToken: cancellation.Token));
    }

    private static string Describe(CompilationResult result) =>
        string.Join(" | ", result.Diagnostics.Select(static d => $"TS{d.Code}: {d.Message}"));

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static string NormalizeDirectory(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace(string label)
        {
            Root = Path.Combine(Path.GetTempPath(), "tscs-session-verifier", label, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string PathOf(string relativePath) =>
            Path.GetFullPath(Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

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
                Directory.Delete(Root, recursive: true);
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
