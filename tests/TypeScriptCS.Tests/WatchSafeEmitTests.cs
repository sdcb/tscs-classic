using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

// These cases launch the real standalone watch process. The collection is non-parallel with
// the existing WatchConsole cases because both exercise process/console watch behavior.
[Collection("WatchConsole")]
public sealed class WatchSafeEmitTests
{
    private const string EmitConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "rootDir": "src",
            "outDir": "out",
            "declaration": true,
            "declarationMap": true,
            "sourceMap": true,
            "inlineSources": true,
            "resolveJsonModule": true,
            "newLine": "lf"
          },
          "include": ["src"]
        }
        """;

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly string WatchDll = Path.Combine(AppContext.BaseDirectory, "tscs-watch.dll");
    private static readonly string DotnetPath =
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";

    [Fact]
    public async Task EmitOptIn_MatchesColdCompile_SkipsUnchangedWrites_AndDoesNotSelfTrigger()
    {
        using var workspace = Workspace.Create("cold-parity");
        SeedEmitProject(workspace, value: 1);
        using var cold = Workspace.Create("cold-compile");
        SeedEmitProject(cold, value: 1);
        var coldResult = Compiler.CompileProject(ProjectLoader.Load(cold.Root), emit: true);
        Assert.Empty(coldResult.Diagnostics);
        var expectedInitial = CaptureTree(cold, "out");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--emit",
            "--debounce-ms",
            "80",
            "--idle-exit-ms",
            "550");
        await watch.WaitForTextAsync(@"=== snapshot 1 reason=initial exit=0 diagnostics=0 emit=planned:\d+,written:\d+,unchanged:0 ===");
        AssertSameTree(expectedInitial, CaptureTree(workspace, "out"));

        // Writing the initial outputs (including creating out/) must not enqueue a self-triggered
        // rebuild while the process is idle.
        await Task.Delay(300);
        Assert.Equal(1, CountSnapshots(watch.Stdout));
        Assert.False(watch.HasExited);

        var unchangedOutput = workspace.PathOf("out", "helper.js");
        var unchangedBytes = File.ReadAllBytes(unchangedOutput);
        var unchangedStamp = File.GetLastWriteTimeUtc(unchangedOutput);
        await using var unchangedLock = new FileStream(
            unchangedOutput,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        workspace.Write("src/main.ts", MainSource(2));
        await watch.WaitForTextAsync(@"=== snapshot 2 reason=change exit=0 diagnostics=0 ");
        var stdout = await watch.WaitForExitAsync();

        Assert.Equal(0, watch.ExitCode);
        Assert.Equal(2, CountSnapshots(stdout));
        Assert.Equal(unchangedStamp, File.GetLastWriteTimeUtc(unchangedOutput));
        Assert.True(unchangedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(unchangedOutput)));
        Assert.Equal(string.Empty, watch.Stderr.Trim());

        using var finalCold = Workspace.Create("cold-final");
        SeedEmitProject(finalCold, value: 2);
        var finalColdResult = Compiler.CompileProject(ProjectLoader.Load(finalCold.Root), emit: true);
        Assert.Empty(finalColdResult.Diagnostics);
        AssertSameTree(CaptureTree(finalCold, "out"), CaptureTree(workspace, "out"));
    }

    [Fact]
    public async Task EmitOptIn_DeleteAndRename_KeepStaleOutputsAndWriteRenamedOutputs()
    {
        using var workspace = Workspace.Create("delete-rename");
        workspace.Write("tsconfig.json", SimpleConfig);
        workspace.Write("src/a.ts", "export const alpha: number = 1;\n");
        workspace.Write("src/b.ts", "export const beta: number = 2;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--emit",
            "--events",
            "2",
            "--debounce-ms",
            "150");
        await watch.WaitForTextAsync(@"=== snapshot 1 reason=initial exit=0 diagnostics=0 emit=planned:2,written:2,unchanged:0 ===");

        var aOutput = workspace.PathOf("out", "a.js");
        var bOutput = workspace.PathOf("out", "b.js");
        var aBytes = File.ReadAllBytes(aOutput);
        var bBytes = File.ReadAllBytes(bOutput);
        var aStamp = File.GetLastWriteTimeUtc(aOutput);
        var bStamp = File.GetLastWriteTimeUtc(bOutput);
        await Task.Delay(100);

        File.Delete(workspace.PathOf("src", "b.ts"));
        await watch.WaitForTextAsync(@"=== snapshot 2 reason=change exit=0 diagnostics=0 " );
        Assert.True(File.Exists(bOutput));
        Assert.Equal(bStamp, File.GetLastWriteTimeUtc(bOutput));
        Assert.True(bBytes.AsSpan().SequenceEqual(File.ReadAllBytes(bOutput)));

        File.Move(workspace.PathOf("src", "a.ts"), workspace.PathOf("src", "c.ts"));
        var stdout = await watch.WaitForExitAsync();

        Assert.Equal(0, watch.ExitCode);
        Assert.Equal(3, CountSnapshots(stdout));
        Assert.True(File.Exists(aOutput));
        Assert.Equal(aStamp, File.GetLastWriteTimeUtc(aOutput));
        Assert.True(aBytes.AsSpan().SequenceEqual(File.ReadAllBytes(aOutput)));
        Assert.True(File.Exists(bOutput));
        Assert.True(File.Exists(workspace.PathOf("out", "c.js")));
        Assert.Contains("alpha", File.ReadAllText(workspace.PathOf("out", "c.js")));

        // The cold compiler only emits c.js for the final source set; the watch host intentionally
        // retains a.js and b.js as stale artifacts instead of deleting them.
        using var cold = Workspace.Create("delete-rename-cold");
        workspace.CopyTo(cold);
        Directory.Delete(cold.PathOf("out"), recursive: true);
        var coldResult = Compiler.CompileProject(ProjectLoader.Load(cold.Root), emit: true);
        Assert.Empty(coldResult.Diagnostics);
        Assert.True(File.ReadAllBytes(workspace.PathOf("out", "c.js"))
            .AsSpan()
            .SequenceEqual(File.ReadAllBytes(cold.PathOf("out", "c.js"))));
    }

    [Fact]
    public async Task EmitOptIn_WriteFailureReportsTs5033AndRecoversOnNextChange()
    {
        using var workspace = Workspace.Create("write-failure");
        workspace.Write("tsconfig.json", SimpleConfig);
        workspace.Write("src/a.ts", "export const value: number = 1;\n");
        workspace.Write("src/keep.ts", "export const keep: number = 10;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--emit",
            "--events",
            "2",
            "--debounce-ms",
            "80");
        await watch.WaitForTextAsync(@"=== snapshot 1 reason=initial exit=0 diagnostics=0 emit=planned:2,written:2,unchanged:0 ===");

        var output = workspace.PathOf("out", "a.js");
        var backup = workspace.PathOf("out", "a.js.old");
        var keepOutput = workspace.PathOf("out", "keep.js");
        var keepStamp = File.GetLastWriteTimeUtc(keepOutput);
        await Task.Delay(100);

        // Deterministic cross-platform write failure: an output path occupied by a directory.
        File.Move(output, backup);
        Directory.CreateDirectory(output);
        workspace.Write("src/a.ts", "export const value: number = 2;\n");
        var failureText = await watch.WaitForTextAsync(@"=== snapshot 2 reason=change exit=2 diagnostics=1 emit=");
        Assert.Contains("error TS5033:", failureText);
        Assert.False(watch.HasExited);
        Assert.Equal(keepStamp, File.GetLastWriteTimeUtc(keepOutput));

        Directory.Delete(output);
        workspace.Write("src/a.ts", "export const value: number = 3;\n");
        var recoveredText = await watch.WaitForExitAsync();
        Assert.Equal(0, watch.ExitCode);
        Assert.Equal(3, CountSnapshots(recoveredText));
        Assert.Contains("=== snapshot 3 reason=change exit=0 diagnostics=0 emit=", recoveredText);
        Assert.Contains("value = 3", File.ReadAllText(output));
        Assert.True(File.Exists(backup));
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task EmitOptIn_NoEmitOnErrorSkipsWithoutRemovingOutputAndRecoversAfterFix()
    {
        using var workspace = Workspace.Create("no-emit-on-error");
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "strict": true,
                "rootDir": "src",
                "outDir": "out",
                "noEmitOnError": true
              },
              "include": ["src"]
            }
            """);
        workspace.Write("src/a.ts", "export const value: number = 1;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--emit",
            "--events",
            "2",
            "--debounce-ms",
            "80");
        await watch.WaitForTextAsync(@"=== snapshot 1 reason=initial exit=0 diagnostics=0 emit=planned:1,written:1,unchanged:0 ===");

        var output = workspace.PathOf("out", "a.js");
        var previousBytes = File.ReadAllBytes(output);
        var previousStamp = File.GetLastWriteTimeUtc(output);
        await Task.Delay(100);

        workspace.Write("src/a.ts", "export const value: number = \"bad\";\n");
        var failedText = await watch.WaitForTextAsync(@"=== snapshot 2 reason=change exit=1 diagnostics=1 emit=planned:0,written:0,unchanged:0 ===");
        Assert.Contains("error TS2322:", failedText);
        Assert.Equal(previousStamp, File.GetLastWriteTimeUtc(output));
        Assert.True(previousBytes.AsSpan().SequenceEqual(File.ReadAllBytes(output)));

        workspace.Write("src/a.ts", "export const value: number = 2;\n");
        var fixedText = await watch.WaitForExitAsync();
        Assert.Equal(0, watch.ExitCode);
        Assert.Equal(3, CountSnapshots(fixedText));
        Assert.Contains("=== snapshot 3 reason=change exit=0 diagnostics=0 emit=planned:1,written:1,unchanged:0 ===", fixedText);
        Assert.Contains("value = 2", File.ReadAllText(output));
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task DefaultMode_RemainsDiagnosticsOnly_AndHelpDocumentsOptIn()
    {
        using var workspace = Workspace.Create("diagnostics-default");
        workspace.Write("tsconfig.json", SimpleConfig);
        workspace.Write("src/a.ts", "export const value: number = 1;\n");

        await using (var watch = WatchProcess.Start(workspace.Root, "--events", "0"))
        {
            var stdout = await watch.WaitForExitAsync();
            Assert.Equal(0, watch.ExitCode);
            Assert.Contains("=== snapshot 1 reason=initial exit=0 diagnostics=0 ===", stdout);
            Assert.DoesNotContain("emit=", stdout);
            Assert.False(Directory.Exists(workspace.PathOf("out")));
        }

        await using var help = WatchProcess.Start(workspace.Root, "--help");
        var helpText = await help.WaitForExitAsync();
        Assert.Equal(0, help.ExitCode);
        Assert.Contains("--emit", helpText);
        Assert.Contains("diagnostics-only", helpText);
    }

    [Fact]
    public async Task EmitOptIn_OutputCollisionMatchesColdCompilerAndWritesNothing()
    {
        using var workspace = Workspace.Create("collision-watch");
        using var cold = Workspace.Create("collision-cold");
        foreach (var target in new[] { workspace, cold })
        {
            target.Write("tsconfig.json", """
                {
                  "compilerOptions": {
                    "target": "es2022",
                    "module": "esnext",
                    "rootDir": "src",
                    "outDir": "out"
                  },
                  "files": ["src/a.ts", "src/a.tsx"]
                }
                """);
            target.Write("src/a.ts", "export const fromTs: number = 1;\n");
            target.Write("src/a.tsx", "export const fromTsx: number = 2;\n");
        }

        var coldResult = Compiler.CompileProject(ProjectLoader.Load(cold.Root), emit: true);
        var collision = Assert.Single(coldResult.Diagnostics, static diagnostic => diagnostic.Code == 5056);
        Assert.True(coldResult.EmitSkipped);
        Assert.Empty(coldResult.EmittedFiles);
        Assert.Equal(
            CompilerExitCodes.DiagnosticsSuppressedOutput,
            CompilerExitCodes.FromResult(coldResult, coldResult.Project.Options, emitRequested: true));

        await using var watch = WatchProcess.Start(workspace.Root, "--emit", "--events", "0");
        var stdout = await watch.WaitForExitAsync();
        Assert.Equal(CompilerExitCodes.DiagnosticsSuppressedOutput, watch.ExitCode);
        Assert.Contains("=== snapshot 1 reason=initial exit=1 diagnostics=1 emit=planned:0,written:0,unchanged:0 ===", stdout);
        Assert.Contains($"error TS{collision.Code}:", stdout);
        Assert.False(Directory.Exists(workspace.PathOf("out")));
    }

    [Fact]
    public async Task EmitOptIn_OutputDirectoryOverlapStillObservesNewSourceFiles()
    {
        using var workspace = Workspace.Create("overlap-watch");
        workspace.Write("tsconfig.json", OverlapConfig);
        workspace.Write("src/a.ts", "export const alpha: number = 1;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--emit",
            "--debounce-ms",
            "80",
            "--idle-exit-ms",
            "700");
        await watch.WaitForTextAsync(@"=== snapshot 1 reason=initial exit=0 diagnostics=0 emit=planned:1,written:1,unchanged:0 ===");

        // Initial emission creates src/gen (which overlaps the include glob) and a.js without
        // self-triggering; it must not suppress later source-file creation under that directory.
        await Task.Delay(300);
        Assert.Equal(1, CountSnapshots(watch.Stdout));
        Assert.False(watch.HasExited);

        workspace.Write("src/gen/b.ts", "export const beta: number = 2;\n");
        await watch.WaitForTextAsync(@"=== snapshot 2 reason=change exit=0 diagnostics=0 emit=planned:2,written:1,unchanged:1 ===");
        var stdout = await watch.WaitForExitAsync();

        Assert.Equal(0, watch.ExitCode);
        Assert.Equal(2, CountSnapshots(stdout));
        Assert.Equal(string.Empty, watch.Stderr.Trim());
        var bOutput = workspace.PathOf("src", "gen", "gen", "b.js");
        Assert.True(File.Exists(bOutput));
        Assert.Contains("beta", File.ReadAllText(bOutput));

        using var cold = Workspace.Create("overlap-cold");
        cold.Write("tsconfig.json", OverlapConfig);
        cold.Write("src/a.ts", "export const alpha: number = 1;\n");
        cold.Write("src/gen/b.ts", "export const beta: number = 2;\n");
        var coldResult = Compiler.CompileProject(ProjectLoader.Load(cold.Root), emit: true);
        Assert.Empty(coldResult.Diagnostics);
        Assert.True(File.ReadAllBytes(bOutput)
            .AsSpan()
            .SequenceEqual(File.ReadAllBytes(cold.PathOf("src", "gen", "gen", "b.js"))));
        Assert.True(File.ReadAllBytes(workspace.PathOf("src", "gen", "a.js"))
            .AsSpan()
            .SequenceEqual(File.ReadAllBytes(cold.PathOf("src", "gen", "a.js"))));
    }

    [Fact]
    public async Task EmitOptIn_OldOutputBecomingInputAfterConfigChangeObservesEditsAndRecovery()
    {
        using var workspace = Workspace.Create("output-input-role-conversion");
        workspace.Write("tsconfig.json", RoleConversionConfigA);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--emit",
            "--debounce-ms",
            "80",
            "--events",
            "5",
            "--idle-exit-ms",
            "1500");
        await watch.WaitForTextAsync(
            @"=== snapshot 1 reason=initial exit=0 diagnostics=0 emit=planned:2,written:2,unchanged:0 ===");
        var oldJs = workspace.PathOf("src", "gen", "a.js");
        var oldDeclaration = workspace.PathOf("src", "gen", "a.d.ts");
        Assert.True(File.Exists(oldJs));
        Assert.True(File.Exists(oldDeclaration));

        workspace.Write("tsconfig.json", RoleConversionConfigB);
        await watch.WaitForTextAsync(
            @"=== snapshot 2 reason=change exit=0 diagnostics=0 emit=planned:2,written:2,unchanged:0 ===");
        Assert.True(File.Exists(oldDeclaration));
        var outJs = workspace.PathOf("out", "a.js");
        var outDeclaration = workspace.PathOf("out", "a.d.ts");
        Assert.True(File.Exists(outJs));
        Assert.True(File.Exists(outDeclaration));

        // src/gen/a.d.ts was an output in generation 1 and is now an input because exclude was
        // changed to []. Its edit must not remain suppressed by the old output filter.
        workspace.Write("src/gen/a.d.ts", "export declare const broken: MissingType;\n");
        var failedText = await watch.WaitForTextAsync(
            @"=== snapshot 3 reason=change exit=2 diagnostics=1 emit=");
        Assert.Contains(
            "src/gen/a.d.ts(1,30): error TS2304: Cannot find name 'MissingType'.",
            failedText);

        workspace.Write("src/gen/a.d.ts", "export declare const broken: number;\n");
        await watch.WaitForTextAsync(
            @"=== snapshot 4 reason=change exit=0 diagnostics=0 emit=");

        // Switching back makes the same path an output again. The current generation's
        // emission must suppress its own writes without accumulating the old filter entry.
        workspace.Write("tsconfig.json", RoleConversionConfigA);
        await watch.WaitForTextAsync(
            @"=== snapshot 5 reason=change exit=0 diagnostics=0 emit=");
        await Task.Delay(350);
        Assert.Equal(5, CountSnapshots(watch.Stdout));
        Assert.False(watch.HasExited);
        Assert.Contains("export declare const a: number;", File.ReadAllText(oldDeclaration));

        workspace.Write("src/a.ts", "export const a: number = 2;\n");
        await watch.WaitForTextAsync(
            @"=== snapshot 6 reason=change exit=0 diagnostics=0 emit=");
        var stdout = await watch.WaitForExitAsync();
        Assert.Equal(0, watch.ExitCode);
        Assert.Equal(6, CountSnapshots(stdout));
        Assert.Equal(string.Empty, watch.Stderr.Trim());

        using var cold = Workspace.Create("output-input-role-conversion-cold");
        cold.Write("tsconfig.json", RoleConversionConfigA);
        cold.Write("src/a.ts", "export const a: number = 2;\n");
        var coldResult = Compiler.CompileProject(ProjectLoader.Load(cold.Root), emit: true);
        Assert.Empty(coldResult.Diagnostics);
        Assert.True(File.ReadAllBytes(oldJs)
            .AsSpan()
            .SequenceEqual(File.ReadAllBytes(cold.PathOf("src", "gen", "a.js"))));
        Assert.True(File.ReadAllBytes(oldDeclaration)
            .AsSpan()
            .SequenceEqual(File.ReadAllBytes(cold.PathOf("src", "gen", "a.d.ts"))));
    }

    [Fact]
    public async Task EmitOptIn_DeepNestedIfMatchesColdCompilerWithoutStackOverflow()
    {
        using var workspace = Workspace.Create("deep-watch");
        using var cold = Workspace.Create("deep-cold");
        foreach (var target in new[] { workspace, cold })
        {
            target.Write("tsconfig.json", DeepConfig);
            target.Write("index.ts", DeepNestedIfSource(1200));
        }

        var coldResult = Compiler.CompileProject(ProjectLoader.Load(cold.Root), emit: true);
        var diagnostic = Assert.Single(coldResult.Diagnostics);
        Assert.Equal(2427, diagnostic.Code);
        Assert.NotEmpty(coldResult.EmittedFiles);
        var coldOutput = cold.PathOf("out", "index.js");
        Assert.True(File.Exists(coldOutput));

        await using var watch = WatchProcess.Start(workspace.Root, "--emit", "--events", "0");
        var stdout = await watch.WaitForExitAsync(20000);
        Assert.Equal(2, watch.ExitCode);
        Assert.Contains(
            "=== snapshot 1 reason=initial exit=2 diagnostics=1 emit=planned:1,written:1,unchanged:0 ===",
            stdout);
        Assert.Contains("error TS2427:", stdout);
        Assert.Equal(string.Empty, watch.Stderr.Trim());

        var watchOutput = workspace.PathOf("out", "index.js");
        Assert.True(File.Exists(watchOutput));
        Assert.True(File.ReadAllBytes(watchOutput)
            .AsSpan()
            .SequenceEqual(File.ReadAllBytes(coldOutput)));
    }

    [Theory]
    [InlineData("main.ts")]
    [InlineData("main.ts/generated")]
    public async Task EmitOptIn_OutputParentIsInputFile_KeepsSourceEventsAndRecoversAfterConfigFix(
        string outputParent)
    {
        using var workspace = Workspace.Create("input-file-output-parent");
        workspace.Write("tsconfig.json", InputFileOutputParentConfig(outputParent));
        workspace.Write("main.ts", "export const value: number = 1;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--emit",
            "--debounce-ms",
            "80",
            "--idle-exit-ms",
            "700");
        var initialText = await watch.WaitForTextAsync(
            @"=== snapshot 1 reason=initial exit=2 diagnostics=1 emit=planned:1,written:0,unchanged:0 ===");
        Assert.Contains("error TS5033:", initialText);
        await Task.Delay(250);
        Assert.Equal(1, CountSnapshots(watch.Stdout));
        Assert.False(watch.HasExited);

        // main.ts is both the source and the configured output parent. Its change must still
        // trigger a snapshot (with the same mkdir failure), rather than being filtered as an
        // owned output directory.
        workspace.Write("main.ts", "export const value: number = 2;\n");
        var failureText = await watch.WaitForTextAsync(
            @"=== snapshot 2 reason=change exit=2 diagnostics=1 emit=planned:1,written:0,unchanged:0 ===");
        Assert.Contains("error TS5033:", failureText);

        workspace.Write("tsconfig.json", RecoveredOutputDirConfig);
        await watch.WaitForTextAsync(
            @"=== snapshot 3 reason=change exit=0 diagnostics=0 emit=planned:1,written:1,unchanged:0 ===");
        var stdout = await watch.WaitForExitAsync();

        Assert.Equal(0, watch.ExitCode);
        Assert.Equal(3, CountSnapshots(stdout));
        Assert.Equal(string.Empty, watch.Stderr.Trim());
        var output = workspace.PathOf("out", "main.js");
        Assert.True(File.Exists(output));
        Assert.Contains("value = 2", File.ReadAllText(output));

        using var cold = Workspace.Create("input-file-output-parent-cold");
        cold.Write("tsconfig.json", RecoveredOutputDirConfig);
        cold.Write("main.ts", "export const value: number = 2;\n");
        var coldResult = Compiler.CompileProject(ProjectLoader.Load(cold.Root), emit: true);
        Assert.Empty(coldResult.Diagnostics);
        Assert.True(File.ReadAllBytes(output)
            .AsSpan()
            .SequenceEqual(File.ReadAllBytes(cold.PathOf("out", "main.js"))));
    }

    private const string SimpleConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "strict": true,
            "rootDir": "src",
            "outDir": "out"
          },
          "include": ["src"]
        }
        """;

    private const string RecoveredOutputDirConfig = """
        {
          "compilerOptions": {
            "outDir": "out",
            "strict": true
          },
          "files": ["main.ts"]
        }
        """;

    private const string OverlapConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "strict": true,
            "rootDir": "src",
            "outDir": "src/gen"
          },
          "include": ["src/**/*.ts"],
          "exclude": []
        }
        """;

    private const string RoleConversionConfigA = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "strict": true,
            "rootDir": "src",
            "outDir": "src/gen",
            "declaration": true
          },
          "include": ["src/**/*.ts"],
          "exclude": ["src/gen"]
        }
        """;

    private const string RoleConversionConfigB = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "strict": true,
            "rootDir": "src",
            "outDir": "out",
            "declaration": true
          },
          "include": ["src/**/*.ts"],
          "exclude": []
        }
        """;

    private const string DeepConfig = """
        {
          "compilerOptions": {
            "target": "es2018",
            "strict": true,
            "skipDefaultLibCheck": true,
            "outDir": "out"
          },
          "files": ["index.ts"]
        }
        """;

    private static void SeedEmitProject(Workspace workspace, int value)
    {
        workspace.Write("tsconfig.json", EmitConfig);
        workspace.Write("src/helper.ts", "export function double(value: number): number { return value * 2; }\n");
        workspace.Write("src/data.json", "{\"value\": 21}\n");
        workspace.Write("src/main.ts", MainSource(value));
    }

    private static string MainSource(int value) =>
        "import data from \"./data.json\";\n" +
        "import { double } from \"./helper\";\n" +
        $"export const value: number = double(data.value) + {value};\n";

    private static string InputFileOutputParentConfig(string outputParent) =>
        $$"""
        {
          "compilerOptions": {
            "outDir": "{{outputParent}}",
            "strict": true
          },
          "files": ["main.ts"]
        }
        """;

    private static string DeepNestedIfSource(int depth)
    {
        var source = new StringBuilder("let value = 0;\n");
        for (var index = 0; index < depth; index++)
        {
            source.Append("if (true) {\n");
        }

        source.Append("value = 1;\n");
        source.Append('}', depth);
        source.Append("\ninterface any {}\n");
        return source.ToString();
    }

    private static SortedDictionary<string, byte[]> CaptureTree(Workspace workspace, string relativeDirectory)
    {
        var root = workspace.PathOf(relativeDirectory);
        var result = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            result[Path.GetRelativePath(root, path).Replace('\\', '/')] = File.ReadAllBytes(path);
        }

        return result;
    }

    private static void AssertSameTree(
        IReadOnlyDictionary<string, byte[]> expected,
        IReadOnlyDictionary<string, byte[]> actual)
    {
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal).ToArray(), actual.Keys.Order(StringComparer.Ordinal).ToArray());
        foreach (var pair in expected)
        {
            Assert.True(
                pair.Value.AsSpan().SequenceEqual(actual[pair.Key]),
                $"Emitted bytes differ for '{pair.Key}'.");
        }
    }

    private static int CountSnapshots(string output) =>
        Regex.Matches(output, @"=== snapshot \d+ reason=").Count;

    private sealed class Workspace : IDisposable
    {
        private Workspace(string root)
        {
            Root = root;
        }

        public string Root { get; }

        public static Workspace Create(string label)
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                "tscs-watch-safe-emit-tests",
                $"{label}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            return new Workspace(root);
        }

        public string PathOf(params string[] parts) =>
            Path.Combine(new[] { Root }.Concat(parts).ToArray());

        public void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath.Replace('/', Path.DirectorySeparatorChar));
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, content, Utf8NoBom);
        }

        public void CopyTo(Workspace destination)
        {
            foreach (var path in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(Root, path);
                var target = Path.Combine(destination.Root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(path, target, overwrite: true);
            }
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

    private sealed class WatchProcess : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly object _stdoutGate = new();
        private readonly object _stderrGate = new();
        private readonly StringBuilder _stdout = new();
        private readonly StringBuilder _stderr = new();
        private readonly Task _stdoutPump;
        private readonly Task _stderrPump;

        private WatchProcess(Process process)
        {
            _process = process;
            _stdoutPump = PumpAsync(process.StandardOutput, _stdout, _stdoutGate);
            _stderrPump = PumpAsync(process.StandardError, _stderr, _stderrGate);
        }

        public bool HasExited => _process.HasExited;

        public int ExitCode => _process.ExitCode;

        public string Stdout
        {
            get
            {
                lock (_stdoutGate)
                {
                    return _stdout.ToString();
                }
            }
        }

        public string Stderr
        {
            get
            {
                lock (_stderrGate)
                {
                    return _stderr.ToString();
                }
            }
        }

        public static WatchProcess Start(string projectPath, params string[] arguments)
        {
            var startInfo = new ProcessStartInfo(DotnetPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add(WatchDll);
            startInfo.ArgumentList.Add(projectPath);
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Failed to start tscs-watch.");
            return new WatchProcess(process);
        }

        public async Task<string> WaitForTextAsync(string pattern, int timeoutMs = 15000)
        {
            var regex = new Regex(pattern, RegexOptions.CultureInvariant);
            var timeout = Stopwatch.StartNew();
            while (timeout.ElapsedMilliseconds < timeoutMs)
            {
                var stdout = Stdout;
                if (regex.IsMatch(stdout))
                {
                    return stdout;
                }

                if (_process.HasExited)
                {
                    await AwaitPumpsAsync();
                    stdout = Stdout;
                    if (regex.IsMatch(stdout))
                    {
                        return stdout;
                    }

                    throw new InvalidOperationException(
                        $"tscs-watch exited before matching '{pattern}'. stdout:\n{stdout}\nstderr:\n{Stderr}");
                }

                await Task.Delay(20);
            }

            throw new TimeoutException(
                $"Timed out waiting for '{pattern}'. stdout:\n{Stdout}\nstderr:\n{Stderr}");
        }

        public async Task<string> WaitForExitAsync(int timeoutMs = 15000)
        {
            using var timeout = new CancellationTokenSource(timeoutMs);
            try
            {
                await _process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException(
                    $"Timed out waiting for tscs-watch exit. stdout:\n{Stdout}\nstderr:\n{Stderr}");
            }

            await AwaitPumpsAsync();
            return Stdout;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_process.HasExited)
            {
                try
                {
                    _process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                try
                {
                    await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (TimeoutException)
                {
                }
            }

            try
            {
                await Task.WhenAll(_stdoutPump, _stderrPump).WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (TimeoutException)
            {
            }

            _process.Dispose();
        }

        private async Task AwaitPumpsAsync()
        {
            await Task.WhenAll(_stdoutPump, _stderrPump).WaitAsync(TimeSpan.FromSeconds(5));
        }

        private static async Task PumpAsync(StreamReader reader, StringBuilder target, object gate)
        {
            var buffer = new char[1024];
            while (true)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length));
                if (read == 0)
                {
                    return;
                }

                lock (gate)
                {
                    target.Append(buffer, 0, read);
                }
            }
        }
    }
}
