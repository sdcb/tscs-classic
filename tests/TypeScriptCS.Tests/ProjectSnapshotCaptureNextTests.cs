using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class ProjectSnapshotCaptureNextTests
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    [Fact]
    public async Task CreateForDiagnostics_MatchesFullCheckSnapshotAndPhysicalOneShot()
    {
        using var workspace = Workspace.Create("diagnostics-create");
        SeedCheckProject(workspace);
        SeedTypesPackage(workspace, "ambient", "declare const ambientValue: number;\n");
        var diskBefore = CaptureDiskTree(workspace.Root);

        using var full = ProjectSnapshot.Create(workspace.Root);
        Assert.Equal(ProjectSnapshotCaptureMode.FullEmitInputs, full.CaptureMode);
        var fullCheck = await full.CompileAsync(emit: false);

        var captured = ProjectSnapshot.CreateForDiagnostics(workspace.Root);
        using var diagnostics = captured.Snapshot;
        var diagnosticResult = captured.Result;
        Assert.Equal(ProjectSnapshotCaptureMode.DiagnosticsOnly, diagnostics.CaptureMode);
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
        Assert.False(Directory.Exists(workspace.PathOf("out")));

        var physical = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false);
        Assert.Equal(DiagnosticSignature(physical), DiagnosticSignature(fullCheck));
        Assert.Equal(DiagnosticSignature(fullCheck), DiagnosticSignature(diagnosticResult));
        Assert.Contains(diagnosticResult.Diagnostics, static diagnostic => diagnostic.Code == 2322);
        Assert.DoesNotContain(diagnosticResult.Diagnostics, static diagnostic => IsEmitDiagnostic(diagnostic.Code));
        Assert.Empty(diagnosticResult.EmittedFiles);
        Assert.False(diagnosticResult.EmitSkipped);
        Assert.True(diagnosticResult.HasErrors);

        Assert.Equal(OrderedFiles(full), OrderedFiles(diagnostics));
        Assert.Equal(full.ModulePaths, diagnostics.ModulePaths);
        AssertNoNotCaptured(full);
        AssertNoNotCaptured(diagnostics);

        var repeated = await diagnostics.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(diagnosticResult), DiagnosticSignature(repeated));
        AssertNoNotCaptured(diagnostics);
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));

        await Assert.ThrowsAsync<InvalidOperationException>(() => diagnostics.CompileAsync(emit: true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => diagnostics.CompileSnapshotAsync(emit: true));
        Assert.Throws<InvalidOperationException>(() => diagnostics.CompileSnapshot(emit: true));
        Assert.False(Directory.Exists(workspace.PathOf("out")));
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
    }

    [Fact]
    public async Task UpdateAndRefreshDiagnostics_PreserveOverlayIsolationAndOldSnapshot()
    {
        using var workspace = Workspace.Create("diagnostics-update");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"nodenext","moduleResolution":"nodenext","strict":true,"noEmit":true},"files":["src/main.ts","src/dep.ts"]}
            """);
        workspace.Write("package.json", "{\"type\":\"module\"}\n");
        workspace.Write("src/main.ts", "import { dep } from \"./dep.js\";\nexport const value: number = dep;\n");
        workspace.Write("src/dep.ts", "export const dep: number = 1;\n");

        var rootCaptured = ProjectSnapshot.CreateForDiagnostics(workspace.Root);
        using var root = rootCaptured.Snapshot;
        Assert.Empty(rootCaptured.Result.Diagnostics);
        var originalMain = root.FileSystem.ReadAllBytes(workspace.PathOf("src/main.ts"));
        var originalDep = root.FileSystem.ReadAllBytes(workspace.PathOf("src/dep.ts"));

        var errorOverlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/main.ts", "import { dep } from \"./dep.js\";\nexport const value: number = \"bad\";\n");
        var updatedCaptured = root.UpdateForDiagnostics(errorOverlay);
        using var updated = updatedCaptured.Snapshot;
        Assert.Equal(ProjectSnapshotCaptureMode.DiagnosticsOnly, updated.CaptureMode);
        Assert.Equal(1, updated.Generation);
        Assert.Contains(updatedCaptured.Result.Diagnostics, static diagnostic => diagnostic.Code == 2322);
        Assert.True(updated.Files[workspace.PathOf("src/main.ts")].IsOverlay);
        AssertNoNotCaptured(updated);

        using var ordinaryUpdated = root.Update(FileOverlay.Empty);
        Assert.Equal(ProjectSnapshotCaptureMode.DiagnosticsOnly, ordinaryUpdated.CaptureMode);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ordinaryUpdated.CompileAsync(emit: true));

        using var fullRoot = ProjectSnapshot.Create(workspace.Root);
        using var fullUpdated = fullRoot.Update(errorOverlay);
        var fullUpdatedResult = await fullUpdated.CompileAsync(emit: false);
        Assert.Equal(OrderedFiles(fullUpdated), OrderedFiles(updated));
        Assert.Equal(fullUpdated.ModulePaths, updated.ModulePaths);
        Assert.Equal(DiagnosticSignature(fullUpdatedResult), DiagnosticSignature(updatedCaptured.Result));
        var oneShotOverlay = await root.CompileSnapshotAsync(errorOverlay, emit: false);
        Assert.Equal(DiagnosticSignature(updatedCaptured.Result), DiagnosticSignature(oneShotOverlay));
        Assert.Equal(0, root.ActiveLeaseCount);

        var deleteCaptured = root.UpdateForDiagnostics(FileOverlay.Create(workspace.Root).WithDelete("src/dep.ts"));
        using var deleted = deleteCaptured.Snapshot;
        Assert.Contains(deleteCaptured.Result.Diagnostics, static diagnostic => diagnostic.Code is 2307 or 6053);
        Assert.False(deleted.FileSystem.FileExists(workspace.PathOf("src/dep.ts")));
        Assert.DoesNotContain(deleted.ModulePaths, path => PathsEqual(path, workspace.PathOf("src/dep.ts")));
        Assert.True(root.FileSystem.FileExists(workspace.PathOf("src/dep.ts")));

        workspace.Write("src/main.ts", "export const value: number = \"disk-error\";\n");
        var refreshedCaptured = await root.RefreshForDiagnosticsAsync();
        using var refreshed = refreshedCaptured.Snapshot;
        Assert.Equal(ProjectSnapshotCaptureMode.DiagnosticsOnly, refreshed.CaptureMode);
        Assert.Equal(1, refreshed.Generation);
        Assert.Contains(refreshedCaptured.Result.Diagnostics, static diagnostic => diagnostic.Code == 2322);
        AssertNoNotCaptured(refreshed);

        using var fullRefreshed = await fullRoot.RefreshAsync();
        var fullRefreshedResult = await fullRefreshed.CompileAsync(emit: false);
        Assert.Equal(OrderedFiles(fullRefreshed), OrderedFiles(refreshed));
        Assert.Equal(fullRefreshed.ModulePaths, refreshed.ModulePaths);
        Assert.Equal(DiagnosticSignature(fullRefreshedResult), DiagnosticSignature(refreshedCaptured.Result));
        using var ordinaryRefreshed = await root.RefreshAsync();
        Assert.Equal(ProjectSnapshotCaptureMode.DiagnosticsOnly, ordinaryRefreshed.CaptureMode);
        using var ordinaryFullRefresh = await fullRoot.RefreshAsync();
        Assert.Equal(ProjectSnapshotCaptureMode.FullEmitInputs, ordinaryFullRefresh.CaptureMode);

        Assert.Empty((await root.CompileAsync(emit: false)).Diagnostics);
        Assert.DoesNotContain(
            (await updated.CompileAsync(emit: false)).Diagnostics,
            static diagnostic => diagnostic.Code != 2322);
        Assert.Equal(originalMain, root.FileSystem.ReadAllBytes(workspace.PathOf("src/main.ts")));
        Assert.Equal(originalDep, root.FileSystem.ReadAllBytes(workspace.PathOf("src/dep.ts")));
        AssertNoNotCaptured(root);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ProjectSnapshot.CreateForDiagnosticsAsync(workspace.Root, cancellationToken: cancellation.Token));
        Assert.ThrowsAny<OperationCanceledException>(
            () => root.UpdateForDiagnostics(errorOverlay, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => root.RefreshForDiagnosticsAsync(cancellationToken: cancellation.Token));
        Assert.Equal(0, root.ActiveLeaseCount);
    }

    [Fact]
    public async Task DiagnosticsOnly_SeparatesEmitDiagnosticsAndDoesNotRetainMutableResultState()
    {
        using var workspace = Workspace.Create("diagnostics-isolation");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"rootDir":".","outDir":"out","target":"esnext","module":"esnext","moduleResolution":"bundler","noEmitOnError":false},"files":["a.ts","a.tsx","c.ts"]}
            """);
        workspace.Write("a.ts", "export const a = 1;\n");
        workspace.Write("a.tsx", "export const b = 2;\n");
        workspace.Write("c.ts", "export const c = 3;\n");

        var captured = ProjectSnapshot.CreateForDiagnostics(workspace.Root);
        using var snapshot = captured.Snapshot;
        var result = captured.Result;
        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.EmittedFiles);
        Assert.False(result.EmitSkipped);
        AssertNoNotCaptured(snapshot);

        var resultProject = result.Project;
        var snapshotProject = snapshot.Project;
        Assert.NotSame(resultProject, snapshotProject);
        var originalNoEmit = snapshotProject.Options.NoEmit;
        var originalStrict = snapshotProject.Options.Strict;
        resultProject.Options.NoEmit = !originalNoEmit;
        resultProject.Options.Strict = !originalStrict;
        Assert.Equal(originalNoEmit, snapshot.Project.Options.NoEmit);
        Assert.Equal(originalStrict, snapshot.Project.Options.Strict);
        Assert.Empty((await snapshot.CompileAsync(emit: false)).Diagnostics);
        await Assert.ThrowsAsync<InvalidOperationException>(() => snapshot.CompileSnapshotAsync(
            FileOverlay.Create(workspace.Root).WithFile("d.ts", "export const d = 4;\n"),
            emit: true));
        Assert.False(Directory.Exists(workspace.PathOf("out")));

        var retainedCompilerTypes = typeof(ProjectSnapshot)
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(static field => field.FieldType)
            .Where(static type =>
                typeof(CompilationResult).IsAssignableFrom(type) ||
                typeof(FileCompilation).IsAssignableFrom(type) ||
                type.Name.Contains("Checker", StringComparison.Ordinal) ||
                type.Name.Contains("Syntax", StringComparison.Ordinal))
            .ToArray();
        Assert.Empty(retainedCompilerTypes);

        using var full = ProjectSnapshot.Create(workspace.Root);
        var fullCheck = await full.CompileAsync(emit: false);
        Assert.Empty(fullCheck.Diagnostics);
        var fullEmit = await full.CompileAsync(emit: true);
        Assert.Contains(fullEmit.Diagnostics, static diagnostic => diagnostic.Code == 5056);
        Assert.DoesNotContain(fullCheck.Diagnostics, static diagnostic => IsEmitDiagnostic(diagnostic.Code));
        Assert.DoesNotContain(result.Diagnostics, static diagnostic => IsEmitDiagnostic(diagnostic.Code));
        DeleteDirectory(workspace.PathOf("out"));
    }

    [Fact]
    public async Task FullSnapshot_A1EmitCaptureAndOldSnapshotBytesRemainStableBesideDiagnostics()
    {
        using var workspace = Workspace.Create("a1-stability");
        SeedA1NodeNextJsonProject(workspace);
        var diskBefore = CaptureDiskTree(workspace.Root);
        var expectedOutputs = CompileOneShot(workspace.Root);
        DeleteDirectory(workspace.PathOf("out"));
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));

        using var full = ProjectSnapshot.Create(workspace.Root);
        Assert.Equal(ProjectSnapshotCaptureMode.FullEmitInputs, full.CaptureMode);
        Assert.True(full.Files.ContainsKey(workspace.PathOf("sub/data.json")));
        Assert.True(full.Files.ContainsKey(workspace.PathOf("sub/package.json")));
        AssertNoNotCaptured(full);

        var firstEmit = await full.CompileAsync(emit: true);
        AssertNoNotCaptured(full);
        AssertOutputsEqual(expectedOutputs, workspace.Root, firstEmit);
        DeleteDirectory(workspace.PathOf("out"));

        var diagnosticsCaptured = ProjectSnapshot.CreateForDiagnostics(workspace.Root);
        using var diagnostics = diagnosticsCaptured.Snapshot;
        Assert.Equal(ProjectSnapshotCaptureMode.DiagnosticsOnly, diagnostics.CaptureMode);
        AssertNoNotCaptured(diagnostics);
        var fullCheck = await full.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(fullCheck), DiagnosticSignature(diagnosticsCaptured.Result));
        Assert.Equal(full.ModulePaths, diagnostics.ModulePaths);

        var capturedPackageBytes = full.FileSystem.ReadAllBytes(workspace.PathOf("sub/package.json"));
        var capturedJsonBytes = full.FileSystem.ReadAllBytes(workspace.PathOf("sub/data.json"));
        workspace.Write("sub/package.json", "{\"type\":\"commonjs\",\"changed\":true}\n");
        workspace.Write("sub/data.json", "{\"name\":123,\"changed\":true}\n");
        var updatedCaptured = diagnostics.UpdateForDiagnostics(
            FileOverlay.Create(workspace.Root).WithFile("src/main.ts", "export const replacement: number = 1;\n"));
        using var updatedDiagnostics = updatedCaptured.Snapshot;
        AssertNoNotCaptured(updatedDiagnostics);
        File.Delete(workspace.PathOf("sub/package.json"));
        File.Delete(workspace.PathOf("sub/data.json"));

        var secondEmit = await full.CompileAsync(emit: true);
        AssertNoNotCaptured(full);
        AssertOutputsEqual(expectedOutputs, workspace.Root, secondEmit);
        Assert.Equal(capturedPackageBytes, full.FileSystem.ReadAllBytes(workspace.PathOf("sub/package.json")));
        Assert.Equal(capturedJsonBytes, full.FileSystem.ReadAllBytes(workspace.PathOf("sub/data.json")));
        Assert.Equal(DiagnosticSignature(fullCheck), DiagnosticSignature((await full.CompileAsync(emit: false))));
        Assert.Equal(
            DiagnosticSignature(diagnosticsCaptured.Result),
            DiagnosticSignature(await diagnostics.CompileAsync(emit: false)));
    }

    private const string A1NodeNextConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "nodenext",
            "moduleResolution": "nodenext",
            "resolveJsonModule": true,
            "noResolve": true,
            "strict": true,
            "declaration": true,
            "declarationMap": true,
            "rootDir": ".",
            "outDir": "out"
          },
          "files": ["src/main.ts", "sub/format.ts"]
        }
        """;

    private static void SeedCheckProject(Workspace workspace)
    {
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "resolveJsonModule": true,
                "strict": true,
                "declaration": true,
                "declarationMap": true,
                "types": ["ambient"],
                "rootDir": "src",
                "outDir": "out"
              },
              "include": ["src/**/*.ts"]
            }
            """);
        workspace.Write("package.json", "{\"type\":\"module\"}\n");
        workspace.Write("src/data.json", "{\"value\":2}\n");
        workspace.Write("src/dep.ts", "export const dep: number = 1;\n");
        workspace.Write("src/main.ts", """
            import { dep } from "./dep.js";
            import data from "./data.json" with { type: "json" };
            export const value: number = dep + data.value + ambientValue;
            export const bad: number = "oops";
            """);
    }

    private static void SeedA1NodeNextJsonProject(Workspace workspace)
    {
        workspace.Write("tsconfig.json", A1NodeNextConfig);
        workspace.Write("package.json", "{\"type\":\"commonjs\"}\n");
        workspace.Write("sub/package.json", "{\"type\":\"module\"}\n");
        workspace.Write("sub/data.json", """
            {
              "name": "pkg",
              "version": 1
            }
            """);
        workspace.Write("sub/format.ts", "export const format = (value: string): string => value.trim();\n");
        workspace.Write("src/main.ts", """
            import * as data from "../sub/data.json" with { type: "json" };
            import { format } from "../sub/format";
            export const payload = data;
            export const formatted = format(payload.name);
            """);
    }

    private static void SeedTypesPackage(Workspace workspace, string typeName, string declaration)
    {
        workspace.Write(
            $"node_modules/@types/{typeName}/package.json",
            $"{{\"name\":\"@types/{typeName}\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}}\n");
        workspace.Write($"node_modules/@types/{typeName}/index.d.ts", declaration);
    }

    private static Dictionary<string, byte[]> CompileOneShot(string root)
    {
        var result = Compiler.CompileProject(ProjectLoader.Load(root), emit: true);
        Assert.False(result.EmitSkipped);
        return Directory.EnumerateFiles(Path.Combine(root, "out"), "*", SearchOption.AllDirectories)
            .ToDictionary(
                path => Path.GetRelativePath(root, path).Replace('\\', '/'),
                File.ReadAllBytes,
                StringComparer.Ordinal);
    }

    private static void AssertOutputsEqual(
        IReadOnlyDictionary<string, byte[]> expected,
        string root,
        CompilationResult actual)
    {
        var actualPaths = actual.EmittedFiles
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal).ToArray(), actualPaths);
        foreach (var pair in expected)
        {
            var bytes = File.ReadAllBytes(Path.Combine(root, pair.Key.Replace('/', Path.DirectorySeparatorChar)));
            Assert.True(pair.Value.AsSpan().SequenceEqual(bytes), $"Emitted bytes differ for '{pair.Key}'.");
        }
    }

    private static string[] DiagnosticSignature(CompilationResult result) => result.Diagnostics
        .Select(static diagnostic =>
            $"{diagnostic.Code}|{diagnostic.Severity}|{diagnostic.FilePath}|{diagnostic.Span.Start}|{diagnostic.Span.Length}|{diagnostic.Message}")
        .ToArray();

    private static ProjectSnapshotFile[] OrderedFiles(ProjectSnapshot snapshot) => snapshot.Files.Values
        .OrderBy(static file => file.Path, StringComparer.Ordinal)
        .ToArray();

    private static bool IsEmitDiagnostic(int code) => code is 2883 or 4023 or 4025 or 4118 or 5055 or 5056;

    private static void AssertNoNotCaptured(ProjectSnapshot snapshot)
    {
        var diagnostics = snapshot.FileSystemDiagnostics;
        Assert.True(
            diagnostics.NotCapturedQueryCount == 0,
            $"Unexpected physical fallback(s): {string.Join(", ", diagnostics.NotCapturedQueries.Select(static query => $"{query.Operation}:{query.Path}"))}");
    }

    private static SortedDictionary<string, string> CaptureDiskTree(string root)
    {
        var entries = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            entries["D:" + Path.GetRelativePath(root, directory).Replace('\\', '/')] = string.Empty;
        }

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            entries["F:" + Path.GetRelativePath(root, file).Replace('\\', '/')] =
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        }

        return entries;
    }

    private static bool PathsEqual(string left, string right) => string.Equals(
        Path.GetFullPath(left),
        Path.GetFullPath(right),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class Workspace : IDisposable
    {
        private Workspace(string root)
        {
            Root = root;
        }

        public string Root { get; }

        public static Workspace Create(string label)
        {
            var root = Path.Combine(Path.GetTempPath(), "tscs-capture-next-tests", label, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return new Workspace(root);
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

            File.WriteAllText(path, content, Utf8NoBom);
        }

        public void Dispose()
        {
            try
            {
                DeleteDirectory(Root);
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
