using System.Security.Cryptography;
using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class ProjectSnapshotEmitCaptureTests
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    [Fact]
    public async Task Create_NodeNextJsonDeclarationEmit_CapturesAllQueriesAndMatchesOneShot()
    {
        using var workspace = TemporaryWorkspace.Create("a1-create");
        SeedNodeNextJsonProject(workspace);
        var expectedOutputs = CompileOneShotOutputs();
        var diskBefore = CaptureDiskTree(workspace.Root);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var capturedProject = snapshot.Project;

        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
        Assert.False(Directory.Exists(workspace.PathOf("out")));
        AssertNoNotCaptured(snapshot);

        var checkOnly = await snapshot.CompileAsync(emit: false);
        Assert.False(checkOnly.EmitSkipped);
        Assert.Empty(checkOnly.EmittedFiles);
        Assert.Equal(diskBefore, CaptureDiskTree(workspace.Root));
        Assert.False(Directory.Exists(workspace.PathOf("out")));
        AssertNoNotCaptured(snapshot);
        Assert.NotSame(capturedProject, checkOnly.Project);

        var first = await snapshot.CompileAsync(emit: true);
        AssertNoNotCaptured(snapshot);
        AssertOutputsEqual(expectedOutputs, workspace.Root, first);
        Assert.True(Directory.Exists(workspace.PathOf("out")));
        Assert.True(File.Exists(workspace.PathOf("out/src/main.d.ts")));
        Assert.True(File.Exists(workspace.PathOf("out/src/main.d.ts.map")));
        Assert.NotSame(capturedProject, first.Project);

        DeleteDirectory(workspace.PathOf("out"));
        workspace.Write("sub/package.json", "{\"type\":\"commonjs\"}\n");
        workspace.Write("sub/data.json", "{\"name\":123,\"changed\":true}\n");
        var afterPackageChange = await snapshot.CompileAsync(emit: true);
        AssertNoNotCaptured(snapshot);
        AssertOutputsEqual(expectedOutputs, workspace.Root, afterPackageChange);

        DeleteDirectory(workspace.PathOf("out"));
        File.Delete(workspace.PathOf("sub/package.json"));
        File.Delete(workspace.PathOf("sub/data.json"));
        var afterPackageDeletion = await snapshot.CompileAsync(emit: true);
        AssertNoNotCaptured(snapshot);
        AssertOutputsEqual(expectedOutputs, workspace.Root, afterPackageDeletion);
    }

    [Fact]
    public async Task Update_NodeNextJsonDeclarationEmit_CapturesAllQueriesAndDoesNotWrite()
    {
        using var workspace = TemporaryWorkspace.Create("a1-update");
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "strict": true,
                "noEmit": true
              },
              "files": ["main.ts"]
            }
            """);
        workspace.Write("main.ts", "export const base: number = 1;\n");
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);

        SeedNodeNextJsonProject(workspace);
        var diskBeforeUpdate = CaptureDiskTree(workspace.Root);
        var expectedOutputs = CompileOneShotOutputs();
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("tsconfig.json", NodeNextDeclarationConfig);

        using var updated = baseSnapshot.Update(overlay);

        Assert.Equal(diskBeforeUpdate, CaptureDiskTree(workspace.Root));
        Assert.False(Directory.Exists(workspace.PathOf("out")));
        AssertNoNotCaptured(updated);

        var checkOnly = await updated.CompileAsync(emit: false);
        Assert.Empty(checkOnly.EmittedFiles);
        Assert.Equal(diskBeforeUpdate, CaptureDiskTree(workspace.Root));
        Assert.False(Directory.Exists(workspace.PathOf("out")));
        AssertNoNotCaptured(updated);

        var result = await updated.CompileAsync(emit: true);
        AssertNoNotCaptured(updated);
        AssertOutputsEqual(expectedOutputs, workspace.Root, result);
        Assert.True(Directory.Exists(workspace.PathOf("out")));
    }

    private const string NodeNextDeclarationConfig = """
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

    private static void SeedNodeNextJsonProject(TemporaryWorkspace workspace)
    {
        workspace.Write("tsconfig.json", NodeNextDeclarationConfig);
        workspace.Write("package.json", "{\"type\":\"commonjs\"}\n");
        workspace.Write("sub/package.json", "{\"type\":\"module\"}\n");
        workspace.Write("sub/data.json", """
            {
              "name": "pkg",
              "version": 1
            }
            """);
        workspace.Write("sub/format.ts", """
            export const format = (value: string): string => value.trim();
            """);
        workspace.Write("src/main.ts", """
            import * as data from "../sub/data.json" with { type: "json" };
            import { format } from "../sub/format";
            export const payload = data;
            export const formatted = format(payload.name);
            """);
    }

    private static Dictionary<string, byte[]> CompileOneShotOutputs()
    {
        using var workspace = TemporaryWorkspace.Create("a1-oneshot");
        SeedNodeNextJsonProject(workspace);
        var result = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: true);
        Assert.False(result.EmitSkipped);
        var outputs = Directory.EnumerateFiles(workspace.PathOf("out"), "*", SearchOption.AllDirectories)
            .ToDictionary(
                path => NormalizeRelativePath(workspace.Root, path),
                File.ReadAllBytes,
                StringComparer.Ordinal);
        Assert.Contains("out/src/main.d.ts", outputs.Keys);
        Assert.Contains("out/src/main.d.ts.map", outputs.Keys);
        return outputs;
    }

    private static void AssertNoNotCaptured(ProjectSnapshot snapshot)
    {
        var diagnostics = snapshot.FileSystemDiagnostics;
        Assert.True(
            diagnostics.NotCapturedQueryCount == 0,
            $"Expected no uncaptured queries, got {diagnostics.NotCapturedQueryCount}: " +
            string.Join(", ", diagnostics.NotCapturedQueries.Select(static query => $"{query.Operation}:{query.Path}")));
    }

    private static void AssertOutputsEqual(
        IReadOnlyDictionary<string, byte[]> expected,
        string workspaceRoot,
        CompilationResult actual)
    {
        var actualRelative = actual.EmittedFiles
            .Select(path => NormalizeRelativePath(workspaceRoot, path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal).ToArray(), actualRelative);
        foreach (var pair in expected)
        {
            var actualBytes = File.ReadAllBytes(Path.Combine(workspaceRoot, pair.Key.Replace('/', Path.DirectorySeparatorChar)));
            Assert.True(
                pair.Value.AsSpan().SequenceEqual(actualBytes),
                $"Emitted bytes differ for '{pair.Key}'. Expected:\n{Encoding.UTF8.GetString(pair.Value)}\nActual:\n{Encoding.UTF8.GetString(actualBytes)}");
        }
    }

    private static SortedDictionary<string, string> CaptureDiskTree(string root)
    {
        var entries = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            entries["D:" + NormalizeRelativePath(root, directory)] = string.Empty;
        }

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            entries["F:" + NormalizeRelativePath(root, file)] =
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        }

        return entries;
    }

    private static string NormalizeRelativePath(string root, string path) =>
        Path.GetRelativePath(root, Path.GetFullPath(path)).Replace('\\', '/');

    private static string Describe(CompilationResult result) =>
        string.Join("\n", result.Diagnostics.Select(static d => $"TS{d.Code}: {d.Message}"));

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        private TemporaryWorkspace(string root)
        {
            Root = root;
        }

        public string Root { get; }

        public static TemporaryWorkspace Create(string label)
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                "tscs-project-snapshot-emit-tests",
                $"{label}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            return new TemporaryWorkspace(root);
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
