using System.Security.Cryptography;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class IncrementalSyntaxReuseTests
{
    private const string ConfigNoEmit = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs"},"include":["src/**/*.ts"]}
        """;

    private const string ConfigEmit = """
        {"compilerOptions":{"strict":true,"declaration":true,"outDir":"out","target":"es2022","module":"commonjs"},"include":["src/**/*.ts"]}
        """;

    private const string TypesV1 = "export interface Box { value: string; }\n";

    private const string TypesV2 = "export interface Box { value: number; }\n";

    private const string Main = "import { Box } from \"./types\";\nexport const box: Box = { value: \"ok\" };\nexport const check = box.value.toUpperCase();\n";

    [Fact]
    public async Task SyntaxReuseSession_ReusesUnchangedSyntaxAndMatchesColdCompile()
    {
        using var workspace = new TempWorkspace("reuse-check");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/types.ts", TypesV1);
        workspace.Write("src/main.ts", Main);

        using var session = new SyntaxReuseSession();
        using var snap0 = session.CreateSnapshot(workspace.Root);
        var result0 = await session.CompileAsync(snap0, emit: false);
        Assert.DoesNotContain(result0.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var stats0 = session.Cache.Stats;
        Assert.Equal(2, stats0.Misses);
        Assert.True(stats0.Hits >= 2, $"Expected preflight syntax to be reused by CompileAsync; stats={stats0}.");
        Assert.Equal(2, stats0.EntryCount);

        var main0 = FindFile(result0, "main.ts");
        var types0 = FindFile(result0, "types.ts");

        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/types.ts", TypesV2);
        using var snap1 = session.UpdateSnapshot(snap0, overlay);
        var result1 = await session.CompileAsync(snap1, emit: false);

        var main1 = FindFile(result1, "main.ts");
        var types1 = FindFile(result1, "types.ts");
        Assert.Same(main0.Source, main1.Source);
        Assert.Same(main0.Syntax, main1.Syntax);
        Assert.NotSame(types0.Source, types1.Source);
        Assert.NotSame(types0.Syntax, types1.Syntax);
        Assert.Contains(
            result1.Diagnostics,
            diagnostic => diagnostic.FilePath.EndsWith("main.ts", StringComparison.Ordinal) && diagnostic.Code == 2339);

        var stats1 = session.Cache.Stats;
        Assert.Equal(2, stats1.EntryCount);
        Assert.Equal(3, stats1.Misses);
        Assert.True(stats1.Hits > stats0.Hits, "Unchanged file syntax should be hit during update and recompile.");

        using var cold = ProjectSnapshot.Create(workspace.Root, overlay);
        var coldResult = await cold.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(result1), DiagnosticSignature(coldResult));

        // Recompiling the old immutable snapshot after the new generation must still use
        // the old semantic environment and produce the original result.
        var result0Again = await session.CompileAsync(snap0, emit: false);
        Assert.Equal(DiagnosticSignature(result0), DiagnosticSignature(result0Again));
        Assert.DoesNotContain(result0Again.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task SyntaxReuseSession_EmitBytesMatchColdCompileAndOldSnapshotRemainsStable()
    {
        using var workspace = new TempWorkspace("reuse-emit");
        workspace.Write("tsconfig.json", ConfigEmit);
        workspace.Write("src/types.ts", TypesV1);
        workspace.Write("src/main.ts", Main);

        using var session = new SyntaxReuseSession();
        using var snap0 = session.CreateSnapshot(workspace.Root);
        var result0 = await session.CompileAsync(snap0, emit: true);
        Assert.False(result0.EmitSkipped);
        var emitted0 = CaptureTree(workspace.PathOf("out"));
        Assert.NotEmpty(emitted0);
        Assert.Contains(emitted0.Keys, static path => path.EndsWith("main.js", StringComparison.Ordinal));
        ClearDirectory(workspace.PathOf("out"));

        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/types.ts", TypesV2);
        using var snap1 = session.UpdateSnapshot(snap0, overlay);
        var result1 = await session.CompileAsync(snap1, emit: true);
        Assert.False(result1.EmitSkipped);
        var emitted1 = CaptureTree(workspace.PathOf("out"));
        ClearDirectory(workspace.PathOf("out"));

        using var cold = ProjectSnapshot.Create(workspace.Root, overlay);
        var coldResult = await cold.CompileAsync(emit: true);
        Assert.False(coldResult.EmitSkipped);
        var emittedCold = CaptureTree(workspace.PathOf("out"));
        Assert.Equal(emitted1, emittedCold);

        ClearDirectory(workspace.PathOf("out"));
        var result0Again = await session.CompileAsync(snap0, emit: true);
        Assert.False(result0Again.EmitSkipped);
        var emitted0Again = CaptureTree(workspace.PathOf("out"));
        Assert.Equal(emitted0, emitted0Again);
    }

    [Fact]
    public async Task SyntaxReuseSession_ConcurrentCompilesOfSharedSyntaxStayEquivalent()
    {
        using var workspace = new TempWorkspace("reuse-concurrent");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/types.ts", TypesV1);
        workspace.Write("src/main.ts", Main);

        using var session = new SyntaxReuseSession();
        using var snap0 = session.CreateSnapshot(workspace.Root);
        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/types.ts", TypesV2);
        using var snap1 = session.UpdateSnapshot(snap0, overlay);

        using var cold0 = ProjectSnapshot.Create(workspace.Root);
        using var cold1 = ProjectSnapshot.Create(workspace.Root, overlay);
        var expected0 = DiagnosticSignature(await cold0.CompileAsync(emit: false));
        var expected1 = DiagnosticSignature(await cold1.CompileAsync(emit: false));

        for (var iteration = 0; iteration < 8; iteration++)
        {
            var tasks = Enumerable.Range(0, 8)
                .Select(index => session.CompileAsync(index % 2 == 0 ? snap0 : snap1, emit: false))
                .ToArray();
            var results = await Task.WhenAll(tasks);
            for (var index = 0; index < results.Length; index++)
            {
                var expected = index % 2 == 0 ? expected0 : expected1;
                Assert.Equal(expected, DiagnosticSignature(results[index]));
            }
        }
    }

    [Fact]
    public async Task SyntaxReuseSession_CachesParseDiagnosticsAndJsonModulesExactly()
    {
        using var workspace = new TempWorkspace("reuse-json");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true,"resolveJsonModule":true,"esModuleInterop":true,"target":"es2022","module":"commonjs"},"include":["src/**/*.ts"]}
            """);
        workspace.Write("src/data.json", "{\"value\":1}\n");
        workspace.Write("src/main.ts", "import data from \"./data.json\";\nexport const x: number = data.value;\n");
        workspace.Write("src/broken.ts", "export const = ;\n");

        using var session = new SyntaxReuseSession();
        using var snap0 = session.CreateSnapshot(workspace.Root);
        var result0 = await session.CompileAsync(snap0, emit: false);
        Assert.Contains(result0.Diagnostics, static diagnostic => diagnostic.Code == 1005 || diagnostic.Code == 1134 || diagnostic.Code == 1389);
        var main0 = FindFile(result0, "main.ts");

        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/broken.ts", "export const fixed = 1;\n");
        using var snap1 = session.UpdateSnapshot(snap0, overlay);
        var result1 = await session.CompileAsync(snap1, emit: false);
        var main1 = FindFile(result1, "main.ts");
        Assert.Same(main0.Source, main1.Source);
        Assert.Same(main0.Syntax, main1.Syntax);
        Assert.DoesNotContain(result1.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Contains(result1.Files, static file => file.Source.FilePath.EndsWith("data.json", StringComparison.Ordinal));

        using var cold = ProjectSnapshot.Create(workspace.Root, overlay);
        var coldResult = await cold.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(result1), DiagnosticSignature(coldResult));
        Assert.Equal(3, session.Cache.Stats.EntryCount);
    }

    [Fact]
    public async Task SyntaxReuseSession_TwoLiveProgramsKeepInheritedProtectedAccessStable()
    {
        using var workspace = new TempWorkspace("reuse-inheritance");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022"},"include":["src/**/*.ts"]}
            """);
        workspace.Write("src/classes.ts", """
            export class Base { protected value: string = ""; }
            export class Mid extends Base {}
            export class Leaf extends Mid {
              read(other: Leaf): string { return other.value; }
            }
            """);
        workspace.Write("src/extra.ts", "export const extra = 1;\n");
        workspace.Write("src/main.ts", """
            import { Base, Leaf } from "./classes";
            import { extra } from "./extra";
            export const leaf = new Leaf();
            export const base = new Base();
            export const n = extra;
            """);

        using var session = new SyntaxReuseSession();
        using var snap0 = session.CreateSnapshot(workspace.Root);
        var result0 = await session.CompileAsync(snap0, emit: false);
        Assert.DoesNotContain(result0.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/extra.ts", "export const extra = 2;\n");
        using var snap1 = session.UpdateSnapshot(snap0, overlay);
        var result1 = await session.CompileAsync(snap1, emit: false);
        Assert.DoesNotContain(result1.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var classes0 = FindFile(result0, "classes.ts");
        var classes1 = FindFile(result1, "classes.ts");
        Assert.Same(classes0.Syntax, classes1.Syntax);

        // Keep result1/model alive while recompiling the old snapshot: on baseline the
        // static ClassesBySource table now holds two Base/Mid/Leaf symbol sets for the
        // same shared SourceText, making multi-level inheritance look ambiguous.
        var result0Again = await session.CompileAsync(snap0, emit: false);
        Assert.Equal(DiagnosticSignature(result0), DiagnosticSignature(result0Again));
        Assert.DoesNotContain(result0Again.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var result1Again = await session.CompileAsync(snap1, emit: false);
        Assert.Equal(DiagnosticSignature(result1), DiagnosticSignature(result1Again));
        Assert.DoesNotContain(result1Again.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        GC.KeepAlive(result1);
    }

    private static FileCompilation FindFile(CompilationResult result, string fileName) =>
        Assert.Single(result.Files, file => file.Source.FilePath.EndsWith(fileName, StringComparison.Ordinal));

    private static string DiagnosticSignature(CompilationResult result) =>
        string.Join(
            "\n",
            result.Diagnostics
                .Select(static diagnostic => $"{diagnostic.FilePath}|{diagnostic.Span.Start}|{diagnostic.Span.Length}|{diagnostic.Severity}|{diagnostic.Code}|{diagnostic.Message}")
                .Order(StringComparer.Ordinal));

    private static Dictionary<string, string> CaptureTree(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .ToDictionary(
                path => Path.GetRelativePath(root, path).Replace('\\', '/'),
                path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),
                StringComparer.Ordinal);

    private static void ClearDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-syntax-reuse",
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
