using TypeScriptCS.Compilation;
using TypeScriptCS.Project;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

[Collection("SerializedStress")]
public sealed class SessionBoundaryCbbProbes
{
    [Fact]
    public void NotCapturedFallback_IsClosedAndRecorded()
    {
        using var workspace = new TempWorkspace("fallback-live");
        SeedSimpleProject(workspace);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var novel = workspace.PathOf("novel.ts");
        workspace.Write("novel.ts", "first");

        Assert.False(snapshot.FileSystem.FileExists(novel));
        Assert.Throws<FileNotFoundException>(() => snapshot.FileSystem.ReadAllBytes(novel));
        workspace.Write("novel.ts", "second");
        Assert.Throws<FileNotFoundException>(() => snapshot.FileSystem.ReadAllBytes(novel));
        Assert.False(snapshot.Files.ContainsKey(novel));
        Assert.Equal(3, snapshot.FileSystemDiagnostics.NotCapturedQueryCount);
    }

    [Fact]
    public async Task TslibPresentAtCreate_HasNoNotCapturedQueries()
    {
        using var workspace = new TempWorkspace("tslib-existing-capture");
        SeedImportHelpersProject(workspace, includeTslib: true);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        var result = await snapshot.CompileAsync(emit: false);
        Assert.False(result.HasErrors, Describe(result));
        var diagnostics = snapshot.FileSystemDiagnostics;
        Assert.True(
            diagnostics.NotCapturedQueryCount == 0,
            $"Unexpected physical fallback(s): {string.Join(", ", diagnostics.NotCapturedQueries.Select(static q => $"{q.Operation}:{q.Path}"))}");
        Assert.True(snapshot.Files.ContainsKey(workspace.PathOf("node_modules/tslib/package.json")));
        Assert.True(snapshot.Files.ContainsKey(workspace.PathOf("node_modules/tslib/tslib.d.ts")));
    }

    [Fact]
    public async Task TslibPresentAtCreate_OldSnapshotIgnoresDiskMutation()
    {
        using var workspace = new TempWorkspace("tslib-existing-stability");
        SeedImportHelpersProject(workspace, includeTslib: true);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        Assert.False((await snapshot.CompileAsync(emit: false)).HasErrors);

        workspace.Write("node_modules/tslib/tslib.d.ts", "export declare const noHelpers: number;\n");

        var afterMutation = await snapshot.CompileAsync(emit: false);
        Assert.False(afterMutation.HasErrors, Describe(afterMutation));
    }

    [Fact]
    public async Task TripleSlashTypesPresentAtCreate_HasNoNotCapturedQueries()
    {
        using var workspace = new TempWorkspace("triple-type-existing-capture");
        SeedTripleSlashProject(workspace, includeTypesPackage: true);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        var result = await snapshot.CompileAsync(emit: false);
        Assert.False(result.HasErrors, Describe(result));
        var diagnostics = snapshot.FileSystemDiagnostics;
        Assert.True(
            diagnostics.NotCapturedQueryCount == 0,
            $"Unexpected physical fallback(s): {string.Join(", ", diagnostics.NotCapturedQueries.Select(static q => $"{q.Operation}:{q.Path}"))}");
        Assert.True(snapshot.Files.ContainsKey(workspace.PathOf("node_modules/@types/late/package.json")));
        Assert.True(snapshot.Files.ContainsKey(workspace.PathOf("node_modules/@types/late/index.d.ts")));
    }

    [Fact]
    public async Task TripleSlashTypesPresentAtCreate_OldSnapshotIgnoresDiskDeletion()
    {
        using var workspace = new TempWorkspace("triple-type-existing-stability");
        SeedTripleSlashProject(workspace, includeTypesPackage: true);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        Assert.False((await snapshot.CompileAsync(emit: false)).HasErrors);

        File.Delete(workspace.PathOf("node_modules/@types/late/index.d.ts"));
        File.Delete(workspace.PathOf("node_modules/@types/late/package.json"));

        var afterDeletion = await snapshot.CompileAsync(emit: false);
        Assert.False(afterDeletion.HasErrors, Describe(afterDeletion));
    }

    [Fact]
    public async Task JsxRuntimePresentAtCreate_HasNoNotCapturedQueries()
    {
        using var workspace = new TempWorkspace("jsx-existing-capture");
        SeedAutomaticJsxProject(workspace, includeRuntime: true);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        var result = await snapshot.CompileAsync(emit: false);
        Assert.DoesNotContain(result.Diagnostics, static d => d.Code == 2875);
        var diagnostics = snapshot.FileSystemDiagnostics;
        Assert.True(
            diagnostics.NotCapturedQueryCount == 0,
            $"Unexpected physical fallback(s): {string.Join(", ", diagnostics.NotCapturedQueries.Select(static q => $"{q.Operation}:{q.Path}"))}");
        Assert.True(snapshot.Files.ContainsKey(workspace.PathOf("node_modules/my-jsx/package.json")));
    }

    [Fact]
    public async Task JsxRuntimePresentAtCreate_OldSnapshotIgnoresDiskDeletion()
    {
        using var workspace = new TempWorkspace("jsx-existing-stability");
        SeedAutomaticJsxProject(workspace, includeRuntime: true);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var before = DiagnosticSignature(await snapshot.CompileAsync(emit: false));
        Assert.DoesNotContain("TS2875", before);

        File.Delete(workspace.PathOf("node_modules/my-jsx/jsx-runtime.d.ts"));
        File.Delete(workspace.PathOf("node_modules/my-jsx/package.json"));

        var after = DiagnosticSignature(await snapshot.CompileAsync(emit: false));
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task JsxRuntimeAddedAfterCreate_DoesNotChangeOldSnapshot()
    {
        using var workspace = new TempWorkspace("jsx-late-add");
        SeedAutomaticJsxProject(workspace, includeRuntime: false);
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var before = DiagnosticSignature(await snapshot.CompileAsync(emit: false));
        Assert.Contains("TS2875", before);

        SeedJsxRuntimePackage(workspace);

        var after = DiagnosticSignature(await snapshot.CompileAsync(emit: false));
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task UpdateWithOverlayEnablingTslib_HasNoNotCapturedQueries()
    {
        using var workspace = new TempWorkspace("update-tslib-capture");
        SeedSimpleProject(workspace);
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        workspace.Write("dep.ts", "export const dep: number = 1;\n");
        SeedTslibPackage(workspace);
        var overlay = BuildImportHelpersOverlay(workspace.Root);

        using var updated = baseSnapshot.Update(overlay);
        var result = await updated.CompileAsync(emit: false);

        Assert.False(result.HasErrors, Describe(result));
        var diagnostics = updated.FileSystemDiagnostics;
        Assert.True(
            diagnostics.NotCapturedQueryCount == 0,
            $"Unexpected physical fallback(s): {string.Join(", ", diagnostics.NotCapturedQueries.Select(static q => $"{q.Operation}:{q.Path}"))}");
    }

    [Fact]
    public async Task UpdateWithOverlayEnablingTslib_RemainsStableAfterDiskDeletion()
    {
        using var workspace = new TempWorkspace("update-tslib-stability");
        SeedSimpleProject(workspace);
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        workspace.Write("dep.ts", "export const dep: number = 1;\n");
        SeedTslibPackage(workspace);
        using var updated = baseSnapshot.Update(BuildImportHelpersOverlay(workspace.Root));
        Assert.False((await updated.CompileAsync(emit: false)).HasErrors);

        File.Delete(workspace.PathOf("node_modules/tslib/tslib.d.ts"));
        File.Delete(workspace.PathOf("node_modules/tslib/package.json"));

        var afterDeletion = await updated.CompileAsync(emit: false);
        Assert.False(afterDeletion.HasErrors, Describe(afterDeletion));
    }

    [Fact]
    public async Task UpdateWithOverlayEnablingTripleSlashTypes_HasNoNotCapturedQueries()
    {
        using var workspace = new TempWorkspace("update-types-capture");
        SeedSimpleProject(workspace);
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        SeedTypesPackage(workspace);
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("main.ts", "/// <reference types=\"late\" />\nexport const value: number = lateValue;\n");

        using var updated = baseSnapshot.Update(overlay);
        var result = await updated.CompileAsync(emit: false);

        Assert.False(result.HasErrors, Describe(result));
        var diagnostics = updated.FileSystemDiagnostics;
        Assert.True(
            diagnostics.NotCapturedQueryCount == 0,
            $"Unexpected physical fallback(s): {string.Join(", ", diagnostics.NotCapturedQueries.Select(static q => $"{q.Operation}:{q.Path}"))}");
    }

    [Fact]
    public async Task UpdateNewPhysicalSourceAndPackage_CapturesLayersWithoutFallback()
    {
        using var workspace = new TempWorkspace("update-recorded-layers");
        SeedSimpleProject(workspace);
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        workspace.Write("late.ts", "export const late: number = 4;\n");
        workspace.Write("node_modules/pkg/package.json", "{\"name\":\"pkg\",\"type\":\"module\",\"types\":\"index.d.ts\"}\n");
        workspace.Write("node_modules/pkg/index.d.ts", "export declare const pkgValue: number;\n");
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("tsconfig.json", """
                {"compilerOptions":{"module":"nodenext","moduleResolution":"nodenext","strict":true,"noEmit":true},"files":["main.ts"]}
                """)
            .WithFile("main.ts", "import { late } from \"./late\";\nimport { pkgValue } from \"pkg\";\nexport const total: number = late + pkgValue;\n");

        using var updated = baseSnapshot.Update(overlay);
        var first = await updated.CompileAsync(emit: false);
        Assert.False(first.HasErrors, Describe(first));
        Assert.Equal(0, updated.FileSystemDiagnostics.NotCapturedQueryCount);
        Assert.False(updated.Files[workspace.PathOf("late.ts")].IsOverlay);
        Assert.False(updated.Files[workspace.PathOf("node_modules/pkg/package.json")].IsOverlay);
        Assert.False(updated.Files[workspace.PathOf("node_modules/pkg/index.d.ts")].IsOverlay);

        File.Delete(workspace.PathOf("late.ts"));
        File.Delete(workspace.PathOf("node_modules/pkg/package.json"));
        File.Delete(workspace.PathOf("node_modules/pkg/index.d.ts"));

        var second = await updated.CompileAsync(emit: false);
        Assert.False(second.HasErrors, Describe(second));
        Assert.Equal(0, updated.FileSystemDiagnostics.NotCapturedQueryCount);
    }

    [Fact]
    public async Task DisposeWaitsForInflightCompileUntilOperationLeaseReleases()
    {
        using var workspace = new TempWorkspace("dispose-inflight-compile");
        workspace.Write("tsconfig.json", "{\"compilerOptions\":{\"noLib\":true,\"strict\":true,\"noEmit\":true},\"files\":[\"main.ts\"]}");
        var source = new System.Text.StringBuilder(2_000_000);
        for (var index = 0; index < 20_000; index++)
        {
            source.Append("export function f").Append(index)
                .Append("(x: number): number { return x + ").Append(index).Append("; }\n");
        }

        workspace.Write("main.ts", source.ToString());
        var snapshot = ProjectSnapshot.Create(workspace.Root);
        var compilation = snapshot.CompileAsync(emit: false);
        Assert.Equal(1, snapshot.ActiveLeaseCount);

        snapshot.Dispose();
        Assert.True(snapshot.IsDisposeRequested);
        Assert.False(snapshot.IsDisposed);
        Assert.Equal(1, snapshot.ActiveLeaseCount);
        Assert.Throws<ObjectDisposedException>(() => snapshot.AcquireLease());

        var result = await compilation;
        var file = Assert.Single(result.Files);
        Assert.Contains("f19999", file.Source.ToString(0, file.Source.Length));
        Assert.True(snapshot.IsDisposed);
        Assert.Equal(0, snapshot.ActiveLeaseCount);
    }

    [Fact]
    public async Task DisposeWaitsForInflightUpdate_AndReturnedChildRemainsUsable()
    {
        using var workspace = new TempWorkspace("dispose-inflight-update");
        SeedSimpleProject(workspace);
        var snapshot = ProjectSnapshot.Create(workspace.Root);
        var overlayBuilder = FileOverlay.Create(workspace.Root);
        const string generatedConfig = """
            {"compilerOptions":{"target":"es2022","module":"esnext","strict":true,"noEmit":true},"include":["generated/**/*.ts"]}
            """;
        overlayBuilder = overlayBuilder.WithFile("tsconfig.json", generatedConfig);
        for (var index = 0; index < 350; index++)
        {
            var content = "export const value" + index + ": number = " + index + ";\n"
                + string.Concat(Enumerable.Repeat("// padding for measurable update work\n", 100));
            overlayBuilder = overlayBuilder.WithFile($"generated/f{index}.ts", content);
        }

        var updateTask = Task.Run(() => snapshot.Update(overlayBuilder));
        var spin = new SpinWait();
        while (snapshot.ActiveLeaseCount == 0 && !updateTask.IsCompleted)
        {
            spin.SpinOnce();
        }

        snapshot.Dispose();
        Assert.True(snapshot.IsDisposeRequested);
        var child = await updateTask;
        Assert.True(snapshot.IsDisposed);
        Assert.Equal(0, snapshot.ActiveLeaseCount);
        Assert.False((await child.CompileAsync(emit: false)).HasErrors);
        Assert.True(child.ActiveLeaseCount == 0);
        child.Dispose();
        Assert.True(child.IsDisposed);
    }

    [Fact]
    public async Task ConcurrentUpdateCompileDisposeAndLeaseReleaseStayConsistent()
    {
        using var workspace = new TempWorkspace("lease-update-compile-race");
        SeedSimpleProject(workspace);
        var snapshot = ProjectSnapshot.Create(workspace.Root);
        var leases = Enumerable.Range(0, 8).Select(_ => snapshot.AcquireLease()).ToArray();
        using var ready = new CountdownEvent(9);
        using var gate = new ManualResetEventSlim(false);

        var workers = Enumerable.Range(0, 8).Select(index => Task.Run(async () =>
        {
            ready.Signal();
            gate.Wait();
            try
            {
                for (var iteration = 0; iteration < 6; iteration++)
                {
                    var overlay = FileOverlay.Create(workspace.Root)
                        .WithFile("main.ts", $"export const value: number = {index * 100 + iteration};\n");
                    using var updated = snapshot.Update(overlay);
                    var result = await updated.CompileAsync(emit: false);
                    Assert.False(result.HasErrors, Describe(result));
                    Assert.Contains($"{index * 100 + iteration}", result.Files.Single().Source.ToString(0, result.Files.Single().Source.Length));
                }
            }
            finally
            {
                leases[index].Dispose();
                leases[index].Dispose();
            }
        })).ToArray();
        var disposer = Task.Run(() =>
        {
            ready.Signal();
            gate.Wait();
            snapshot.Dispose();
            snapshot.Dispose();
        });

        Assert.True(ready.Wait(TimeSpan.FromSeconds(10)));
        gate.Set();
        await Task.WhenAll(workers.Append(disposer));

        Assert.True(snapshot.IsDisposeRequested);
        Assert.True(snapshot.IsDisposed);
        Assert.Equal(0, snapshot.ActiveLeaseCount);
        Assert.Throws<ObjectDisposedException>(() => snapshot.Update());
        Assert.Throws<ObjectDisposedException>(() => snapshot.AcquireLease());
    }

    [Fact]
    public async Task ChildSnapshotRemainsUsableAfterParentDispose()
    {
        using var workspace = new TempWorkspace("child-after-parent-dispose");
        SeedSimpleProject(workspace);
        var parent = ProjectSnapshot.Create(workspace.Root);
        var child = parent.Update(FileOverlay.Create().WithFile("main.ts", "export const child: number = 2;\n"));
        parent.Dispose();

        Assert.True(parent.IsDisposed);
        Assert.False(child.IsDisposed);
        var result = await child.CompileAsync(emit: false);
        Assert.False(result.HasErrors, Describe(result));
        Assert.Contains("child", result.Files.Single().Source.ToString(0, result.Files.Single().Source.Length));
        child.Dispose();
    }

    [Fact]
    public async Task ConcurrentEmitOnSameSnapshot_DoesNotProduceWriteErrors()
    {
        using var workspace = new TempWorkspace("same-snapshot-emit");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"esnext","strict":true,"outDir":"out"},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const payload = \"" + new string('a', 6_000_000) + "\";\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => snapshot.CompileAsync(emit: true)));

        Assert.All(results, result => Assert.False(result.HasErrors, Describe(result)));
        Assert.True(new FileInfo(workspace.PathOf("out/main.js")).Length > 6_000_000);
    }

    private static void SeedSimpleProject(TempWorkspace workspace)
    {
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const base: number = 1;\n");
    }

    private static void SeedImportHelpersProject(TempWorkspace workspace, bool includeTslib)
    {
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"commonjs","importHelpers":true,"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export * from \"./dep\";\n");
        workspace.Write("dep.ts", "export const dep: number = 1;\n");
        if (includeTslib)
        {
            SeedTslibPackage(workspace);
        }
    }

    private static void SeedTslibPackage(TempWorkspace workspace)
    {
        workspace.Write("node_modules/tslib/package.json", """
            {"name":"tslib","version":"1.0.0","types":"tslib.d.ts"}
            """);
        workspace.Write("node_modules/tslib/tslib.d.ts", "export declare function __exportStar(m: object, exports: object): void;\n");
    }

    private static FileOverlay BuildImportHelpersOverlay(string root) =>
        FileOverlay.Create(root)
            .WithFile("tsconfig.json", """
                {"compilerOptions":{"target":"es2022","module":"commonjs","importHelpers":true,"strict":true,"noEmit":true},"files":["main.ts"]}
                """)
            .WithFile("main.ts", "export * from \"./dep\";\n");

    private static void SeedTripleSlashProject(TempWorkspace workspace, bool includeTypesPackage)
    {
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "/// <reference types=\"late\" />\nexport const value: number = lateValue;\n");
        if (includeTypesPackage)
        {
            SeedTypesPackage(workspace);
        }
    }

    private static void SeedTypesPackage(TempWorkspace workspace)
    {
        workspace.Write("node_modules/@types/late/package.json", """
            {"name":"@types/late","version":"1.0.0","types":"index.d.ts"}
            """);
        workspace.Write("node_modules/@types/late/index.d.ts", "declare const lateValue: number;\n");
    }

    private static void SeedAutomaticJsxProject(TempWorkspace workspace, bool includeRuntime)
    {
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"esnext","moduleResolution":"bundler","jsx":"react-jsx","jsxImportSource":"my-jsx","strict":true,"noEmit":true},"files":["main.tsx"]}
            """);
        workspace.Write("main.tsx", "declare function App(): any;\nexport const element = <App />;\n");
        if (includeRuntime)
        {
            SeedJsxRuntimePackage(workspace);
        }
    }

    private static void SeedJsxRuntimePackage(TempWorkspace workspace)
    {
        workspace.Write("node_modules/my-jsx/package.json", """
            {"name":"my-jsx","version":"1.0.0","exports":{"./jsx-runtime":{"types":"./jsx-runtime.d.ts"}}}
            """);
        workspace.Write("node_modules/my-jsx/jsx-runtime.d.ts", "export declare function jsx(type: any, props: any, key?: any): any;\nexport declare const Fragment: any;\n");
    }

    private static string DiagnosticSignature(CompilationResult result) =>
        string.Join(
            "\n",
            result.Diagnostics
                .OrderBy(static d => d.FilePath, StringComparer.Ordinal)
                .ThenBy(static d => d.Span.Start)
                .ThenBy(static d => d.Code)
                .Select(static d => $"TS{d.Code}:{d.FilePath}:{d.Span.Start}:{d.Span.Length}:{d.Message}"));

    private static string Describe(CompilationResult result) =>
        string.Join(" | ", result.Diagnostics.Select(static d => $"TS{d.Code}: {d.Message}"));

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
