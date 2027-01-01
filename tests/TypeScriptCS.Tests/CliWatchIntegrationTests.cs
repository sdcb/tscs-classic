using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace TypeScriptCS.Tests;

[Collection("WatchConsole")]
public sealed class CliWatchIntegrationTests
{
    private const string WatchConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "rootDir": "src",
            "outDir": "out",
            "noEmitOnError": true,
            "skipLibCheck": true,
            "types": []
          },
          "include": ["src"]
        }
        """;

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly string CliDll = Path.Combine(AppContext.BaseDirectory, "tscs.dll");
    private static readonly string DotnetPath =
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";

    [Fact]
    public async Task WatchOption_PreservesNormalCliHelpErrorsAndExitCodes()
    {
        AssertWatch(Parse("--watch"), specified: true, expected: true);
        AssertWatch(Parse("-w", "true"), specified: true, expected: true);
        AssertWatch(Parse("--watch", "false"), specified: true, expected: false);
        AssertWatch(Parse("-w", "null"), specified: true, expected: null);
        AssertWatch(Parse("--watch", "true", "--watch", "false"), specified: true, expected: false);
        AssertWatch(Parse("--watch", "--strict", "bad.ts"), specified: true, expected: true);
        Assert.True(Parse("--watch", "--noEmit", "--incremental-local").IncrementalLocal);

        using var workspace = CreateWorkspace("surface");
        workspace.Write("ok.ts", "export const value: number = 1;\n");
        workspace.Write("bad.ts", "const value: number = \"bad\";\n");

        var help = await RunCliAsync(workspace.Root, "--help");
        Assert.Equal(0, help.ExitCode);
        Assert.StartsWith("tscs compiler\n", help.Stdout);
        Assert.Contains("-w, --watch", help.Stdout);
        Assert.Contains("--noEmit", help.Stdout);
        Assert.Contains("--incremental-local", help.Stdout);
        Assert.Contains("Experimental tscs mode", help.Stdout);
        Assert.Contains("Requires --watch --noEmit", help.Stdout);
        Assert.Equal(string.Empty, help.Stderr);

        var version = await RunCliAsync(workspace.Root, "--watch", "--version");
        Assert.Equal(0, version.ExitCode);
        Assert.EndsWith("\n", version.Stdout);
        Assert.StartsWith("Version ", version.Stdout);
        Assert.Equal(string.Empty, version.Stderr);

        var conflict = await RunCliAsync(workspace.Root, "--watch", "--strict");
        Assert.Equal(1, conflict.ExitCode);
        Assert.Contains("error TS6370: Options '--watch' and '--strict' cannot be combined.", conflict.Stdout);
        Assert.Equal(string.Empty, conflict.Stderr);

        var noEmitOverride = await RunCliAsync(workspace.Root, "--watch", "--noEmit", "false");
        Assert.Equal(1, noEmitOverride.ExitCode);
        Assert.Contains("error TS6370:", noEmitOverride.Stdout);

        var missingConfig = await RunCliAsync(workspace.Root, "--watch");
        Assert.Equal(1, missingConfig.ExitCode);
        Assert.Contains("error TS5081:", missingConfig.Stdout);
        Assert.Equal(string.Empty, missingConfig.Stderr);

        var missingProject = await RunCliAsync(workspace.Root, "--watch", "-p", "missing-project");
        Assert.Equal(1, missingProject.ExitCode);
        Assert.Contains("error TS5058:", missingProject.Stdout);
        Assert.Equal(string.Empty, missingProject.Stderr);

        foreach (var unsupported in new[]
                 {
                     new[] { "--watch", "--incremental" },
                     new[] { "--watch", "--incremental-local" },
                     new[] { "--watch", "--emit" },
                     new[] { "--watch", "--tsBuildInfoFile", "build.tsbuildinfo" },
                 })
        {
            var rejected = await RunCliAsync(workspace.Root, unsupported);
            Assert.Equal(1, rejected.ExitCode);
            Assert.Contains("error TS5023: Unknown compiler option", rejected.Stdout);
            Assert.Equal(string.Empty, rejected.Stderr);
        }

        var disabled = await RunCliAsync(
            workspace.Root,
            "--ignoreConfig",
            "--watch",
            "false",
            "--noEmit",
            "--pretty",
            "false",
            "bad.ts");
        Assert.Equal(2, disabled.ExitCode);
        Assert.Contains("bad.ts(1,7): error TS2322:", disabled.Stdout);
        Assert.Equal(string.Empty, disabled.Stderr);

        var normal = await RunCliAsync(
            workspace.Root,
            "--ignoreConfig",
            "--noEmit",
            "--pretty",
            "false",
            "ok.ts");
        Assert.Equal(0, normal.ExitCode);
        Assert.Equal(string.Empty, normal.Stdout);
        Assert.Equal(string.Empty, normal.Stderr);

        var normalCheckers = await RunCliAsync(
            workspace.Root,
            "--ignoreConfig",
            "--noEmit",
            "--checkers",
            "2",
            "--pretty",
            "false",
            "ok.ts");
        Assert.Equal(0, normalCheckers.ExitCode);
        Assert.Equal(string.Empty, normalCheckers.Stdout);
        Assert.Equal(string.Empty, normalCheckers.Stderr);
    }

    [Fact]
    public async Task WatchIncrementalLocal_GatePrecedesEarlyExitsAndExplicitBooleanOrderDoesNotBypass()
    {
        using var workspace = CreateWorkspace("incremental-local-gate");
        workspace.Write("ok.ts", "export const value: number = 1;\n");
        workspace.Write("bad.ts", "const value: number = \"bad\";\n");
        var originalFiles = Directory.GetFiles(workspace.Root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(workspace.Root, path).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

        var invalidCases = new[]
        {
            new[] { "--incremental-local", "--version" },
            new[] { "--version", "--incremental-local" },
            new[] { "--incremental-local", "--help" },
            new[] { "--help", "--incremental-local" },
            new[] { "--watch", "--incremental-local", "--version" },
            new[] { "--watch", "--incremental-local", "--help" },
            new[] { "--watch", "false", "--noEmit", "--incremental-local", "--version" },
            new[] { "--watch", "true", "--noEmit", "false", "--incremental-local", "--help" },
            new[] { "--watch", "true", "--noEmit", "null", "--incremental-local", "--version" },
            new[] { "--incremental-local", "--composite", "true" },
            new[] { "--composite", "true", "--incremental-local" },
            new[] { "--incremental-local", "-p", "tsconfig.json", "ok.ts" },
            new[] { "-p", "tsconfig.json", "ok.ts", "--incremental-local" },
            new[] { "--incremental-local", "false", "--version" },
        };
        foreach (var invalid in invalidCases)
        {
            var result = await RunCliAsync(workspace.Root, invalid);
            Assert.Equal(1, result.ExitCode);
            Assert.Equal("error TS5023: Unknown compiler option '--incremental-local'.", result.Stdout.Trim());
            Assert.Equal(string.Empty, result.Stderr);
        }

        foreach (var validVersion in new[]
                 {
                     new[] { "--watch", "--noEmit", "--incremental-local", "--version" },
                     new[] { "--incremental-local", "--watch", "--noEmit", "--version" },
                     new[] { "--version", "--noEmit", "--watch", "--incremental-local" },
                     new[] { "--watch", "true", "--noEmit", "true", "--incremental-local", "--version" },
                     new[] { "--watch", "true", "--noEmit", "false", "--noEmit", "true", "--incremental-local", "--version" },
                 })
        {
            var result = await RunCliAsync(workspace.Root, validVersion);
            Assert.Equal(0, result.ExitCode);
            Assert.StartsWith("Version ", result.Stdout);
            Assert.Equal(string.Empty, result.Stderr);
        }

        foreach (var validHelp in new[]
                 {
                     new[] { "--watch", "--noEmit", "--incremental-local", "--help" },
                     new[] { "--help", "--noEmit", "--incremental-local", "--watch" },
                 })
        {
            var result = await RunCliAsync(workspace.Root, validHelp);
            Assert.Equal(0, result.ExitCode);
            Assert.Contains("Experimental tscs mode", result.Stdout);
            Assert.Contains("Requires --watch --noEmit", result.Stdout);
            Assert.Equal(string.Empty, result.Stderr);
        }

        var projectSource = await RunCliAsync(
            workspace.Root,
            "--watch",
            "--noEmit",
            "--incremental-local",
            "-p",
            "tsconfig.json",
            "ok.ts");
        Assert.Equal(1, projectSource.ExitCode);
        Assert.Contains("error TS5042:", projectSource.Stdout);
        Assert.Equal(string.Empty, projectSource.Stderr);

        var composite = await RunCliAsync(
            workspace.Root,
            "--watch",
            "--noEmit",
            "--incremental-local",
            "--composite",
            "true");
        Assert.Equal(1, composite.ExitCode);
        Assert.Contains("error TS6230:", composite.Stdout);
        Assert.Equal(string.Empty, composite.Stderr);

        Assert.Equal(
            originalFiles,
            Directory.GetFiles(workspace.Root, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(workspace.Root, path).Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray());
    }

    [Fact]
    public async Task WatchProcess_EditErrorRecoveryRollbackAndUnchangedOutputs()
    {
        using var workspace = CreateWorkspace("watch-process");
        workspace.Write("tsconfig.json", WatchConfig);
        workspace.Write("src/a.ts", "export const value: number = 1;\n");
        workspace.Write("src/b.ts", "export const stable: number = 10;\n");

        await using var watch = WatchProcess.Start(workspace.Root, "--watch", "-p", "tsconfig.json");
        await watch.WaitForTextAsync(
            @"=== snapshot 1 reason=initial exit=0 diagnostics=0 emit=planned:2,written:2,unchanged:0 ===");

        var aOutput = workspace.PathOf("out", "a.js");
        var bOutput = workspace.PathOf("out", "b.js");
        var initialA = File.ReadAllBytes(aOutput);
        var stableB = File.ReadAllBytes(bOutput);
        var fixedStamp = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(aOutput, fixedStamp);
        File.SetLastWriteTimeUtc(bOutput, fixedStamp);

        // Holding b.js open for reading makes an accidental rewrite a deterministic failure on
        // Windows in addition to the timestamp and byte checks used on every platform.
        await using var unchangedLock = new FileStream(
            bOutput,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        workspace.Write("src/a.ts", "export const value: number = \"bad\";\n");
        await watch.WaitForTextAsync(
            @"=== snapshot 2 reason=change exit=1 diagnostics=1 emit=planned:0,written:0,unchanged:0 ===");
        Assert.Contains("src/a.ts(1,14): error TS2322:", watch.Stdout);
        Assert.Equal(fixedStamp, File.GetLastWriteTimeUtc(aOutput));
        Assert.Equal(fixedStamp, File.GetLastWriteTimeUtc(bOutput));
        Assert.True(initialA.AsSpan().SequenceEqual(File.ReadAllBytes(aOutput)));
        Assert.True(stableB.AsSpan().SequenceEqual(File.ReadAllBytes(bOutput)));

        // Roll back from the error to a new clean value: emit resumes, a.js changes, and b.js
        // remains untouched because its bytes are unchanged.
        workspace.Write("src/a.ts", "export const value: number = 2;\n");
        await watch.WaitForTextAsync(
            @"=== snapshot 3 reason=change exit=0 diagnostics=0 emit=planned:2,written:1,unchanged:1 ===");
        Assert.Contains("value = 2", File.ReadAllText(aOutput));
        Assert.Equal(fixedStamp, File.GetLastWriteTimeUtc(bOutput));
        Assert.True(stableB.AsSpan().SequenceEqual(File.ReadAllBytes(bOutput)));

        var recoveredA = File.ReadAllBytes(aOutput);
        File.SetLastWriteTimeUtc(aOutput, fixedStamp);
        workspace.Write("src/a.ts", "export const value: number = 2;\n");
        await watch.WaitForTextAsync(
            @"=== snapshot 4 reason=change exit=0 diagnostics=0 emit=planned:2,written:0,unchanged:2 ===");
        Assert.Equal(fixedStamp, File.GetLastWriteTimeUtc(aOutput));
        Assert.Equal(fixedStamp, File.GetLastWriteTimeUtc(bOutput));
        Assert.True(recoveredA.AsSpan().SequenceEqual(File.ReadAllBytes(aOutput)));
        Assert.True(stableB.AsSpan().SequenceEqual(File.ReadAllBytes(bOutput)));
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task WatchOutputParentIsInputFile_KeepsSourceEventsAndRecoversAfterConfigFix()
    {
        using var workspace = CreateWorkspace("watch-input-file-output-parent");
        workspace.Write(
            "tsconfig.json",
            """
            {
              "compilerOptions": {
                "outDir": "main.ts/generated",
                "strict": true
              },
              "files": ["main.ts"]
            }
            """);
        workspace.Write("main.ts", "export const value: number = 1;\n");

        await using var watch = WatchProcess.Start(workspace.Root, "--watch", "-p", "tsconfig.json");
        var initialText = await watch.WaitForTextAsync(
            @"=== snapshot 1 reason=initial exit=2 diagnostics=1 emit=planned:1,written:0,unchanged:0 ===");
        Assert.Contains("error TS5033:", initialText);

        workspace.Write("main.ts", "export const value: number = 2;\n");
        var failureText = await watch.WaitForTextAsync(
            @"=== snapshot 2 reason=change exit=2 diagnostics=1 emit=planned:1,written:0,unchanged:0 ===");
        Assert.Contains("error TS5033:", failureText);

        workspace.Write(
            "tsconfig.json",
            """
            {
              "compilerOptions": {
                "outDir": "out",
                "strict": true
              },
              "files": ["main.ts"]
            }
            """);
        await watch.WaitForTextAsync(
            @"=== snapshot 3 reason=change exit=0 diagnostics=0 emit=planned:1,written:1,unchanged:0 ===");

        var output = workspace.PathOf("out", "main.js");
        Assert.True(File.Exists(output));
        Assert.Contains("value = 2", File.ReadAllText(output));
        Assert.Equal(3, CountSnapshots(watch.Stdout));
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task WatchExternalExtendedConfig_DetectsDirectoryReplacementAndKeepsWatching()
    {
        using var workspace = CreateWorkspace("watch-external-extends");
        workspace.Write(
            "project/tsconfig.json",
            """
            {
              "extends": "../shared/base.json",
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "noEmit": true,
                "types": []
              },
              "include": ["src"]
            }
            """);
        workspace.Write(
            "project/src/main.ts",
            "const maybe: string | undefined = undefined;\nexport const value: string = maybe;\n");
        workspace.Write(
            "shared/base.json",
            "{\"compilerOptions\":{\"strict\":false}}\n");

        await using var watch = WatchProcess.Start(
            workspace.PathOf("project"),
            "--watch",
            "--noEmit",
            "-p",
            "tsconfig.json");
        await watch.WaitForTextAsync(@"=== snapshot 1 reason=initial exit=0 diagnostics=0 ===");

        workspace.Write("shared/base.json", "{\"compilerOptions\":{\"strict\":true}}\n");
        var strictText = await watch.WaitForTextAsync(
            @"=== snapshot 2 reason=change exit=2 diagnostics=1 ===");
        Assert.Contains("src/main.ts(2,14): error TS2322:", strictText);

        workspace.Write("shared/base.json", "{\"compilerOptions\":{\"strict\":false}}\n");
        await watch.WaitForTextAsync(@"=== snapshot 3 reason=change exit=0 diagnostics=0 ===");

        var shared = workspace.PathOf("shared");
        Directory.Move(shared, workspace.PathOf("shared-moved"));
        Directory.CreateDirectory(shared);
        workspace.Write("shared/base.json", "{\"compilerOptions\":{\"strict\":true}}\n");
        var replacedText = await watch.WaitForTextAsync(
            @"=== snapshot 4 reason=change exit=2 diagnostics=1 ===");
        Assert.Contains("src/main.ts(2,14): error TS2322:", replacedText);

        workspace.Write("shared/base.json", "{\"compilerOptions\":{\"strict\":false}}\n");
        await watch.WaitForTextAsync(@"=== snapshot 5 reason=change exit=0 diagnostics=0 ===");

        workspace.Write("project/src/main.ts", "export const value: string = \"ok\";\n");
        await watch.WaitForTextAsync(@"=== snapshot 6 reason=change exit=0 diagnostics=0 ===");
        Assert.Equal(6, CountSnapshots(watch.Stdout));
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task WatchNoEmit_RemainsDiagnosticsOnlyAcrossEdits()
    {
        using var workspace = CreateWorkspace("watch-no-emit");
        workspace.Write(
            "tsconfig.json",
            WatchConfig.Replace("\"noEmitOnError\": true", "\"noEmit\": true", StringComparison.Ordinal));
        workspace.Write("src/a.ts", "export const value: number = 1;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--watch",
            "--noEmit",
            "-p",
            "tsconfig.json");
        await watch.WaitForTextAsync(@"=== snapshot 1 reason=initial exit=0 diagnostics=0 ===");
        Assert.False(Directory.Exists(workspace.PathOf("out")));

        workspace.Write("src/a.ts", "export const value: number = \"bad\";\n");
        await watch.WaitForTextAsync(@"=== snapshot 2 reason=change exit=2 diagnostics=1 ===");
        Assert.Contains("src/a.ts(1,14): error TS2322:", watch.Stdout);
        Assert.DoesNotContain("emit=", watch.Stdout);
        Assert.False(Directory.Exists(workspace.PathOf("out")));
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task WatchNoEmit_MergesCliOverrideBeforeValidationAndKeepsItAcrossRefresh()
    {
        using var workspace = CreateWorkspace("watch-noemit-merge");
        workspace.Write(
            "tsconfig.json",
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "allowImportingTsExtensions": true,
                "types": []
              },
              "files": ["a.ts", "dep.ts"]
            }
            """);
        workspace.Write(
            "a.ts",
            "import { value } from \"./dep.ts\";\nexport const doubled: number = value * 2;\n");
        workspace.Write("dep.ts", "export const value: number = 1;\n");

        var ordinary = await RunCliAsync(
            workspace.Root,
            "-p",
            "tsconfig.json",
            "--noEmit",
            "--pretty",
            "false");
        Assert.Equal(0, ordinary.ExitCode);
        Assert.Equal(string.Empty, ordinary.Stdout);
        Assert.Equal(string.Empty, ordinary.Stderr);
        AssertNoEmitOutputs(workspace);

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--watch",
            "--noEmit",
            "-p",
            "tsconfig.json");
        await watch.WaitForTextAsync(@"=== snapshot 1 reason=initial exit=0 diagnostics=0 ===");
        Assert.DoesNotContain("TS5096", watch.Stdout);
        AssertNoEmitOutputs(workspace);

        workspace.Write(
            "a.ts",
            "import { value } from \"./dep.ts\";\nexport const doubled: string = value * 2;\n");
        await watch.WaitForTextAsync(@"=== snapshot 2 reason=change exit=2 diagnostics=1 ===");
        await watch.WaitForTextAsync(@"error TS2322:");
        Assert.DoesNotContain("TS5096", watch.Stdout);
        AssertNoEmitOutputs(workspace);

        workspace.Write(
            "a.ts",
            "import { value } from \"./dep.ts\";\nexport const doubled: number = value * 2;\n");
        await watch.WaitForTextAsync(@"=== snapshot 3 reason=change exit=0 diagnostics=0 ===");
        Assert.DoesNotContain("TS5096", watch.Stdout);
        AssertNoEmitOutputs(workspace);
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task WatchIncrementalLocal_RequiresWatchNoEmitAndFallsBackAcrossGraphChanges()
    {
        using var workspace = CreateWorkspace("watch-incremental-local");
        workspace.Write(
            "tsconfig.json",
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "skipLibCheck": true,
                "allowImportingTsExtensions": true,
                "outDir": "out",
                "types": []
              },
              "include": ["src/**/*.ts"]
            }
            """);
        workspace.Write(
            "src/stable/value.ts",
            "export const stableValue: number = 1;\n" +
            "export function stableAdd(input: number): number { return input + 1; }\n");
        workspace.Write(
            "src/stable/consumer.ts",
            "import { stableValue, stableAdd } from \"./value.ts\";\n" +
            "export const stableResult: number = stableAdd(stableValue);\n");
        workspace.Write("src/other/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/other/b.ts", "export const b: string = \"b\";\n");

        foreach (var rejected in new[]
                 {
                     new[] { "--incremental-local", "-p", "tsconfig.json", "--noEmit" },
                     new[] { "--watch", "--incremental-local", "-p", "tsconfig.json" },
                     new[] { "--watch", "--noEmit", "--incremental-local", "--incremental", "-p", "tsconfig.json" },
                     new[] { "--watch", "--noEmit", "--incremental-local", "--tsBuildInfoFile", "x.tsbuildinfo", "-p", "tsconfig.json" },
                 })
        {
            var result = await RunCliAsync(workspace.Root, rejected);
            Assert.Equal(1, result.ExitCode);
            Assert.Contains("error TS5023: Unknown compiler option", result.Stdout);
            Assert.Equal(string.Empty, result.Stderr);
        }

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--watch",
            "--noEmit",
            "--incremental-local",
            "-p",
            "tsconfig.json");
        await watch.WaitForTextAsync(
            @"incremental:decision=Baseline,eligible=true,modules=4,parsed=4,checked=4,skipped=0,entries=4,observed=true,localReuse=experimental-enabled,localReuseApplied=false");
        Assert.DoesNotContain("TS5096", watch.Stdout);
        Assert.False(Directory.Exists(workspace.PathOf("out")));

        workspace.Write(
            "src/stable/value.ts",
            "export const stableValue: number = 2;\n" +
            "export function stableAdd(input: number): number { return input + 2; }\n");
        await watch.WaitForTextAsync(
            @"=== snapshot 2 reason=change exit=0 diagnostics=0 incremental:decision=Incremental,eligible=true,modules=4,parsed=4,checked=1,skipped=3,entries=1,observed=true,localReuse=experimental-enabled,localReuseApplied=true");
        Assert.Contains("fallbacks=none,planFallbacks=none", watch.Stdout);

        workspace.Write("src/other/a.ts", "export const a: number = \"bad\";\n");
        await watch.WaitForTextAsync(
            @"=== snapshot 3 reason=change exit=2 diagnostics=1 incremental:decision=Incremental,eligible=true,modules=4,parsed=4,checked=1,skipped=3,entries=1,observed=true,localReuse=experimental-enabled,localReuseApplied=true");
        await watch.WaitForTextAsync(@"src/other/a.ts\(1,14\): error TS2322:");

        workspace.Write("src/other/a.ts", "export const a: number = 1;\n");
        await watch.WaitForTextAsync(
            @"=== snapshot 4 reason=change exit=0 diagnostics=0 incremental:decision=Incremental,eligible=true,modules=4,parsed=4,checked=1,skipped=3,entries=1,observed=true,localReuse=experimental-enabled,localReuseApplied=true");

        workspace.Write("src/other/added.ts", "export const added: number = \"bad\";\n");
        await watch.WaitForTextAsync(
            @"=== snapshot 5 reason=change exit=2 diagnostics=1 incremental:decision=FullRebuild,eligible=true,modules=5,parsed=5,checked=5,skipped=0");
        Assert.Contains("fallbacks=PlannerFullRebuild:1", watch.Stdout);
        Assert.Contains("FileCreated:1", watch.Stdout);
        Assert.Contains("ModuleAdded:1", watch.Stdout);
        await watch.WaitForTextAsync(@"src/other/added.ts\(1,14\): error TS2322:");

        File.Delete(workspace.PathOf("src", "other", "added.ts"));
        await watch.WaitForTextAsync(
            @"=== snapshot 6 reason=change exit=0 diagnostics=0 incremental:decision=FullRebuild,eligible=true,modules=4,parsed=4,checked=4,skipped=0");
        Assert.Contains("FileDeleted:1", watch.Stdout);
        Assert.Contains("ModuleRemoved:1", watch.Stdout);
        Assert.DoesNotContain("TS5096", watch.Stdout);
        Assert.Equal(string.Empty, watch.Stderr.Trim());
        Assert.False(Directory.Exists(workspace.PathOf("out")));
        Assert.True(
            Directory.GetFiles(workspace.Root, "*", SearchOption.AllDirectories)
                .All(path => !path.EndsWith(".tsbuildinfo", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task WatchWithoutNoEmit_StillReportsTs5096Validation()
    {
        using var workspace = CreateWorkspace("watch-without-noemit");
        workspace.Write(
            "tsconfig.json",
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "allowImportingTsExtensions": true,
                "types": []
              },
              "files": ["a.ts", "dep.ts"]
            }
            """);
        workspace.Write(
            "a.ts",
            "import { value } from \"./dep.ts\";\nexport const doubled: number = value * 2;\n");
        workspace.Write("dep.ts", "export const value: number = 1;\n");

        await using var watch = WatchProcess.Start(workspace.Root, "--watch", "-p", "tsconfig.json");
        await watch.WaitForTextAsync(@"=== snapshot 1 reason=initial exit=2 diagnostics=1");
        await watch.WaitForTextAsync(@"error TS5096:");
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task WatchConflicts_RejectBeforeWritingOutputs()
    {
        using var workspace = CreateWorkspace("watch-conflict-no-write");
        workspace.Write(
            "tsconfig.json",
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": false,
                "rootDir": "src",
                "outDir": "out",
                "types": []
              },
              "files": ["src/a.ts"]
            }
            """);
        workspace.Write("src/a.ts", "export const x: number = 1;\n");

        var cases = new (string[] Arguments, string DiagnosticCode)[]
        {
            (new[] { "--watch", "-p", "tsconfig.json", "--strict" }, "TS6370"),
            (new[] { "--watch", "-p", "tsconfig.json", "--outDir", "other" }, "TS6370"),
            (new[] { "--watch", "-p", "tsconfig.json", "--incremental" }, "TS5023"),
            (new[] { "--watch", "-p", "tsconfig.json", "--emit" }, "TS5023"),
            (new[] { "--watch", "-p", "tsconfig.json", "--tsBuildInfoFile", "build.tsbuildinfo" }, "TS5023"),
            (new[] { "--watch", "-p", "tsconfig.json", "--noEmit", "false" }, "TS6370"),
            (new[] { "--watch", "--ignoreConfig", "src/a.ts" }, "TS6370"),
            (new[] { "--watch", "-p", "tsconfig.json", "--noEmit", "--strict" }, "TS6370"),
            (new[] { "--watch", "-p", "tsconfig.json", "--checkers", "2" }, "TS6370"),
            (new[] { "--strict", "--watch", "-p", "tsconfig.json" }, "TS6370"),
        };

        foreach (var item in cases)
        {
            var result = await RunCliAsync(workspace.Root, item.Arguments);
            Assert.Equal(1, result.ExitCode);
            Assert.Contains($"error {item.DiagnosticCode}:", result.Stdout);
            Assert.Equal(string.Empty, result.Stderr);
            Assert.Equal(
                new[] { "src/a.ts", "tsconfig.json" },
                Directory.GetFiles(workspace.Root, "*", SearchOption.AllDirectories)
                    .Select(path => Path.GetRelativePath(workspace.Root, path).Replace('\\', '/'))
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray());
        }
    }

    private static void AssertNoEmitOutputs(Workspace workspace)
    {
        Assert.Equal(
            new[] { "a.ts", "dep.ts", "tsconfig.json" },
            Directory.GetFiles(workspace.Root, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(workspace.Root, path).Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray());
    }

    private static CommandLineOptions Parse(params string[] args)
    {
        Assert.True(CommandLineOptions.TryParse(args, out var options, out var error), error);
        return options;
    }

    private static void AssertWatch(CommandLineOptions options, bool specified, bool? expected)
    {
        Assert.Equal(specified, options.Watch.IsSpecified);
        Assert.Equal(expected, options.Watch.Value);
        Assert.Equal(specified && expected == true, options.Watch.IsTrue);
    }

    private static int CountSnapshots(string output) =>
        Regex.Matches(output, @"=== snapshot \d+ reason=").Count;

    private static Workspace CreateWorkspace(string label) => Workspace.Create(label);

    private static async Task<CliResult> RunCliAsync(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = DotnetPath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(CliDll);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start tscs CLI process.");
        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await process.WaitForExitAsync(timeout.Token);
            return new CliResult(
                process.ExitCode,
                (await stdoutTask).Replace("\r\n", "\n"),
                (await stderrTask).Replace("\r\n", "\n"));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
    }

    private sealed record CliResult(int ExitCode, string Stdout, string Stderr);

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
                "tscs-cli-watch-tests",
                $"{label}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            return new Workspace(root);
        }

        public string PathOf(params string[] parts) =>
            Path.Combine(new[] { Root }.Concat(parts).ToArray());

        public void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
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

        public static WatchProcess Start(string workingDirectory, params string[] arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = DotnetPath,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add(CliDll);
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Failed to start tscs --watch.");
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
                        $"tscs --watch exited before matching '{pattern}'. stdout:\n{stdout}\nstderr:\n{Stderr}");
                }

                await Task.Delay(20);
            }

            throw new TimeoutException(
                $"Timed out waiting for '{pattern}'. stdout:\n{Stdout}\nstderr:\n{Stderr}");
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
                await AwaitPumpsAsync();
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
