using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;
using TypeScriptCS.Text;
using TypeScriptCS.Watch;

namespace TypeScriptCS.Tests;

[Collection("WatchConsole")]
public sealed class WatchIncrementalModeTests
{
    private const string IncrementalConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "commonjs",
            "noEmit": true,
            "strict": true,
            "types": []
          },
          "include": ["src/**/*.ts"]
        }
        """;

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly string WatchDll = Path.Combine(AppContext.BaseDirectory, "tscs-watch.dll");
    private static readonly string DotnetPath =
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    [Fact]
    public async Task IncrementalProcess_MultiEventCrossFileErrorRecoveryNewDeleteAndColdParity()
    {
        using var workspace = TestWorkspace.Create("multi-event");
        workspace.Write("tsconfig.json", IncrementalConfig);
        workspace.Write(
            "src/api.ts",
            "export function identity(value: number): number { return value; }\n");
        workspace.Write(
            "src/consumer.ts",
            "import { identity } from \"./api\";\nexport const result: number = identity(1);\n");
        workspace.Write("src/isolated/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/isolated/b.ts", "export const b: number = 2;\n");
        workspace.Write("src/isolated/c.ts", "export const c: number = 3;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--incremental",
            "--debounce-ms",
            "70",
            "--events",
            "6");
        await WaitForSnapshotAsync(watch, 1);
        Assert.Contains(
            "=== snapshot 1 reason=initial exit=0 diagnostics=0 incremental:decision=Baseline,eligible=true,modules=5,parsed=5,checked=5,skipped=0,entries=5,observed=true",
            watch.Stdout);
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 1);

        workspace.Write(
            "src/api.ts",
            "export function identity(value: number): string { return \"bad\"; }\n");
        await WaitForSnapshotAsync(watch, 2);
        Assert.Contains(
            " incremental:decision=Incremental,eligible=true,modules=5,parsed=5,checked=2,skipped=3,entries=2,observed=true",
            SnapshotHeader(watch.Stdout, 2));
        Assert.Contains("TS2322", SnapshotBlock(watch.Stdout, 2));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 2);

        workspace.Write(
            "src/consumer.ts",
            "import { identity } from \"./api\";\nexport const result: string = identity(1);\n");
        await WaitForSnapshotAsync(watch, 3);
        Assert.Contains("exit=0 diagnostics=0", SnapshotHeader(watch.Stdout, 3));
        Assert.Contains(
            " incremental:decision=Incremental,eligible=true,modules=5,parsed=5,checked=2,skipped=3,entries=2,observed=true",
            SnapshotHeader(watch.Stdout, 3));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 3);

        workspace.Write(
            "src/api.ts",
            "export function identity(value: number): string { return \"ok\"; }\n");
        await WaitForSnapshotAsync(watch, 4);
        Assert.Contains("exit=0 diagnostics=0", SnapshotHeader(watch.Stdout, 4));
        Assert.Contains(
            "checked=2,skipped=3,entries=2,observed=true",
            SnapshotHeader(watch.Stdout, 4));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 4);

        workspace.Write("src/isolated/added.ts", "export const added: number = 4;\n");
        await WaitForSnapshotAsync(watch, 5);
        var addedHeader = SnapshotHeader(watch.Stdout, 5);
        Assert.Contains("exit=0 diagnostics=0", addedHeader);
        Assert.Contains("incremental:decision=FullRebuild,eligible=true,modules=6,parsed=6,checked=6,skipped=0", addedHeader);
        Assert.Contains("fallbacks=PlannerFullRebuild:1", addedHeader);
        Assert.Contains("FileCreated:1", addedHeader);
        Assert.Contains("ModuleAdded:1", addedHeader);
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 5);

        workspace.Write("src/isolated/added.ts", "export const added: number = \"bad\";\n");
        await WaitForSnapshotAsync(watch, 6);
        var brokenHeader = SnapshotHeader(watch.Stdout, 6);
        Assert.Contains("exit=2 diagnostics=1", brokenHeader);
        Assert.Contains("incremental:decision=Incremental,eligible=true,modules=6,parsed=6,checked=1,skipped=5,entries=1,observed=true", brokenHeader);
        Assert.Contains("TS2322", SnapshotBlock(watch.Stdout, 6));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 6);

        workspace.Delete("src/isolated/added.ts");
        await WaitForSnapshotAsync(watch, 7);
        var exitStdout = await watch.WaitForExitAsync();
        Assert.Equal(0, watch.ExitCode);
        var deletedHeader = SnapshotHeader(exitStdout, 7);
        Assert.Contains("exit=0 diagnostics=0", deletedHeader);
        Assert.Contains("incremental:decision=FullRebuild,eligible=true,modules=5,parsed=5,checked=5,skipped=0", deletedHeader);
        Assert.Contains("FileDeleted:1", deletedHeader);
        Assert.Contains("ModuleRemoved:1", deletedHeader);
        Assert.Contains("=== watch stopped snapshots=7 ===", exitStdout);
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 7);
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task LocalReuseProcess_StableExportPartialCheckExportChangeErrorRecoveryAndColdParity()
    {
        using var workspace = TestWorkspace.Create("local-reuse");
        workspace.Write("tsconfig.json", IncrementalConfig);
        workspace.Write(
            "src/stable/value.ts",
            "export const stableValue: number = 1;\n" +
            "export function stableAdd(input: number): number { return input + 1; }\n");
        workspace.Write(
            "src/stable/consumer.ts",
            "import { stableValue, stableAdd } from \"./value\";\n" +
            "export const stableResult: number = stableAdd(stableValue);\n");
        workspace.Write("src/standalone/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/standalone/b.ts", "export const b: number = 2;\n");
        workspace.Write("src/standalone/c.ts", "export const c: number = 3;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--incremental-local",
            "--debounce-ms",
            "70",
            "--events",
            "4");
        await WaitForSnapshotAsync(watch, 1);
        var baselineHeader = SnapshotHeader(watch.Stdout, 1);
        Assert.Contains("exit=0 diagnostics=0", baselineHeader);
        Assert.Contains("decision=Baseline", baselineHeader);
        Assert.Contains("checked=5,skipped=0", baselineHeader);
        Assert.Contains("localReuse=experimental-enabled,localReuseApplied=false", baselineHeader);
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 1);

        workspace.Write(
            "src/stable/value.ts",
            "export const stableValue: number = 2;\n" +
            "export function stableAdd(input: number): number { return input + 2; }\n");
        await WaitForSnapshotAsync(watch, 2);
        var localHeader = SnapshotHeader(watch.Stdout, 2);
        Assert.Contains("exit=0 diagnostics=0", localHeader);
        Assert.Contains("decision=Incremental", localHeader);
        Assert.Contains("checked=1,skipped=4,entries=1,observed=true", localHeader);
        Assert.Contains("localReuse=experimental-enabled,localReuseApplied=true", localHeader);
        Assert.Contains("fallbacks=none,planFallbacks=none", localHeader);
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 2);

        workspace.Write(
            "src/stable/value.ts",
            "export const stableValue: string = \"bad\";\n" +
            "export function stableAdd(input: number): number { return input + 2; }\n");
        await WaitForSnapshotAsync(watch, 3);
        var changedCleanSurfaceHeader = SnapshotHeader(watch.Stdout, 3);
        Assert.Contains("exit=2 diagnostics=1", changedCleanSurfaceHeader);
        Assert.Contains("decision=Incremental", changedCleanSurfaceHeader);
        Assert.Contains("checked=2,skipped=3,entries=2,observed=true", changedCleanSurfaceHeader);
        Assert.Contains("localReuse=experimental-enabled,localReuseApplied=false", changedCleanSurfaceHeader);
        Assert.Contains("TS2345", SnapshotBlock(watch.Stdout, 3));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 3);

        workspace.Write(
            "src/stable/value.ts",
            "export const stableValue: number = 3;\n" +
            "export function stableAdd(input: number): number { return input + 1; }\n");
        await WaitForSnapshotAsync(watch, 4);
        var recoveryHeader = SnapshotHeader(watch.Stdout, 4);
        Assert.Contains("exit=0 diagnostics=0", recoveryHeader);
        Assert.Contains("checked=2,skipped=3,entries=2,observed=true", recoveryHeader);
        Assert.Contains("localReuse=experimental-enabled,localReuseApplied=false", recoveryHeader);
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 4);

        workspace.Write(
            "src/stable/value.ts",
            "export const stableValue: number = 4;\n" +
            "export function stableAdd(input: number): number { return input + 2; }\n");
        await WaitForSnapshotAsync(watch, 5);
        var stdout = await watch.WaitForExitAsync();
        Assert.Equal(0, watch.ExitCode);
        var resumedHeader = SnapshotHeader(stdout, 5);
        Assert.Contains("exit=0 diagnostics=0", resumedHeader);
        Assert.Contains("checked=1,skipped=4,entries=1,observed=true", resumedHeader);
        Assert.Contains("localReuse=experimental-enabled,localReuseApplied=true", resumedHeader);
        Assert.Contains("=== watch stopped snapshots=5 ===", stdout);
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 5);
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task IncrementalProcess_ReconcilesExternalWatcherAndReadsChangedDiskInputs()
    {
        using var workspace = TestWorkspace.Create("external-watch");
        workspace.Write("tsconfig.json", IncrementalConfig);
        workspace.Write("src/main.ts", "export const value: number = 1;\n");
        workspace.Write("src/isolated.ts", "export const isolated: number = 2;\n");
        workspace.WriteShared("dep.ts", "export const dep: number = 3;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--incremental",
            "--debounce-ms",
            "70",
            "--events",
            "3");
        await WaitForSnapshotAsync(watch, 1);
        Assert.Contains("modules=2,parsed=2,checked=2,skipped=0", SnapshotHeader(watch.Stdout, 1));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 1);

        workspace.Write(
            "src/main.ts",
            "import { dep } from \"../../shared/dep\";\nexport const value: number = dep;\n");
        await WaitForSnapshotAsync(watch, 2);
        Assert.Contains("decision=FullRebuild", SnapshotHeader(watch.Stdout, 2));
        Assert.Contains("modules=3,parsed=3,checked=3,skipped=0", SnapshotHeader(watch.Stdout, 2));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 2);

        workspace.WriteShared("dep.ts", "export const dep: string = \"bad\";\n");
        await WaitForSnapshotAsync(watch, 3);
        var changedHeader = SnapshotHeader(watch.Stdout, 3);
        Assert.Contains("exit=2 diagnostics=1", changedHeader);
        Assert.Contains(
            "incremental:decision=Incremental,eligible=true,modules=3,parsed=3,checked=2,skipped=1,entries=2,observed=true",
            changedHeader);
        Assert.Contains("TS2322", SnapshotBlock(watch.Stdout, 3));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 3);

        workspace.WriteShared("dep.ts", "export const dep: number = 5;\n");
        await WaitForSnapshotAsync(watch, 4);
        var exitStdout = await watch.WaitForExitAsync();
        Assert.Equal(0, watch.ExitCode);
        Assert.Contains("exit=0 diagnostics=0", SnapshotHeader(exitStdout, 4));
        Assert.Contains(
            "checked=2,skipped=1,entries=2,observed=true",
            SnapshotHeader(exitStdout, 4));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 4);
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task IncrementalProcess_OverlappingIncludeDirectoryObservesNestedCreateAndEdit()
    {
        using var workspace = TestWorkspace.Create("overlap");
        workspace.Write(
            "tsconfig.json",
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "commonjs",
                "noEmit": true,
                "strict": true,
                "types": [],
                "rootDir": "src",
                "outDir": "src/gen"
              },
              "include": ["src/**/*.ts"],
              "exclude": []
            }
            """);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/gen/seed.ts", "export const seed: number = 2;\n");

        await using var watch = WatchProcess.Start(
            workspace.Root,
            "--incremental",
            "--debounce-ms",
            "70",
            "--events",
            "2");
        await WaitForSnapshotAsync(watch, 1);
        Assert.Contains("modules=2,parsed=2,checked=2,skipped=0", SnapshotHeader(watch.Stdout, 1));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 1);

        workspace.Write("src/gen/nested/new.ts", "export const created: number = 3;\n");
        await WaitForSnapshotAsync(watch, 2);
        var createdHeader = SnapshotHeader(watch.Stdout, 2);
        Assert.Contains("exit=0 diagnostics=0", createdHeader);
        Assert.Contains("decision=FullRebuild", createdHeader);
        Assert.Contains("modules=3,parsed=3,checked=3,skipped=0", createdHeader);
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 2);

        workspace.Write("src/gen/nested/new.ts", "export const created: number = \"bad\";\n");
        await WaitForSnapshotAsync(watch, 3);
        var exitStdout = await watch.WaitForExitAsync();
        Assert.Equal(2, watch.ExitCode);
        var editedHeader = SnapshotHeader(exitStdout, 3);
        Assert.Contains("exit=2 diagnostics=1", editedHeader);
        Assert.Contains(
            "incremental:decision=Incremental,eligible=true,modules=3,parsed=3,checked=1,skipped=2,entries=1,observed=true",
            editedHeader);
        Assert.Contains("src/gen/nested/new.ts", SnapshotBlock(exitStdout, 3).Replace('\\', '/'));
        await AssertWatchSnapshotMatchesColdAsync(workspace.Root, watch, 3);
        Assert.Equal(string.Empty, watch.Stderr.Trim());
    }

    [Fact]
    public async Task IncrementalAndEmitCombination_IsExplicitlyRejectedWithoutOutputMutation()
    {
        using var workspace = TestWorkspace.Create("emit-combination");
        workspace.Write(
            "tsconfig.json",
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "strict": true,
                "types": [],
                "rootDir": "src",
                "outDir": "out"
              },
              "include": ["src"]
            }
            """);
        workspace.Write("src/main.ts", "export const value: number = 1;\n");
        workspace.Write("out/existing.js", "// retained\n");

        await using (var watch = WatchProcess.Start(
            workspace.Root,
            "--emit",
            "--incremental",
            "--events",
            "0"))
        {
            var stdout = await watch.WaitForExitAsync();
            Assert.Equal(2, watch.ExitCode);
            Assert.Equal(string.Empty, stdout);
            Assert.Contains("cannot be combined with --emit", watch.Stderr);
        }

        Assert.Equal("// retained\n", File.ReadAllText(workspace.PathOf("out", "existing.js")));
        Assert.False(File.Exists(workspace.PathOf("out", "main.js")));

        await using (var localEmit = WatchProcess.Start(
            workspace.Root,
            "--emit",
            "--incremental-local",
            "--events",
            "0"))
        {
            var stdout = await localEmit.WaitForExitAsync();
            Assert.Equal(2, localEmit.ExitCode);
            Assert.Equal(string.Empty, stdout);
            Assert.Contains("--incremental-local is diagnostics-only and cannot be combined with --emit", localEmit.Stderr);
        }

        await using (var conflicting = WatchProcess.Start(
            workspace.Root,
            "--incremental",
            "--incremental-local",
            "--events",
            "0"))
        {
            var stdout = await conflicting.WaitForExitAsync();
            Assert.Equal(2, conflicting.ExitCode);
            Assert.Equal(string.Empty, stdout);
            Assert.Contains("--incremental and --incremental-local are mutually exclusive", conflicting.Stderr);
        }

        Assert.Equal("// retained\n", File.ReadAllText(workspace.PathOf("out", "existing.js")));
        Assert.False(File.Exists(workspace.PathOf("out", "main.js")));

        await using var help = WatchProcess.Start(workspace.Root, "--help");
        var helpText = await help.WaitForExitAsync();
        Assert.Equal(0, help.ExitCode);
        Assert.Contains("--incremental", helpText);
        Assert.Contains("--incremental-local", helpText);
        Assert.Contains("--emit", helpText);
        Assert.Contains("cannot be combined with --emit", helpText);
    }

    [Fact]
    public async Task IncrementalFallback_CancellationAndExceptionRefreshFullThenKeepSessionRecoverable()
    {
        using var workspace = TestWorkspace.Create("runner-fallback");
        workspace.Write("tsconfig.json", IncrementalConfig);
        workspace.Write("src/a.ts", "export const a: number = 1;\n");
        workspace.Write("src/b.ts", "export const b: number = 2;\n");

        using var session = new SemanticIncrementalSession();
        var baselineUpdate = await WatchIncrementalRunner.CreateAsync(
            session,
            workspace.Root,
            CancellationToken.None);
        var baseline = baselineUpdate.Generation!;
        var snapshots = new List<ProjectSnapshot> { baseline.Snapshot };
        try
        {
            workspace.Write("src/a.ts", "export const a: number = \"bad\";\n");
            using var sessionCancellation = new CancellationTokenSource();
            var cancelled = await WatchIncrementalRunner.UpdateAsync(
                session,
                baseline,
                CancellationToken.None,
                checkpointObserver: checkpoint =>
                {
                    if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint))
                    {
                        sessionCancellation.Cancel();
                    }
                },
                sessionCancellationToken: sessionCancellation.Token);
            Assert.Null(cancelled.Generation);
            Assert.Equal("Cancelled", cancelled.RecoveryReason);
            Assert.NotNull(cancelled.FullFallback);
            snapshots.Add(cancelled.FullFallback!.Snapshot);
            Assert.Contains(cancelled.FullFallback.Result.Diagnostics, static diagnostic => diagnostic.Code == 2322);
            await AssertColdParityAsync(workspace.Root, cancelled.FullFallback.Result);

            var failed = await WatchIncrementalRunner.UpdateAsync(
                session,
                baseline,
                CancellationToken.None,
                checkpointObserver: checkpoint =>
                {
                    if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint))
                    {
                        throw new InvalidOperationException("synthetic watch incremental failure");
                    }
                });
            Assert.Null(failed.Generation);
            Assert.Equal("Exception", failed.RecoveryReason);
            Assert.Contains("InvalidOperationException: synthetic watch incremental failure", failed.RecoveryDetail);
            Assert.NotNull(failed.FullFallback);
            snapshots.Add(failed.FullFallback!.Snapshot);
            await AssertColdParityAsync(workspace.Root, failed.FullFallback.Result);

            workspace.Write("src/a.ts", "export const a: number = 4;\n");
            var recovered = await WatchIncrementalRunner.UpdateAsync(
                session,
                baseline,
                CancellationToken.None);
            Assert.NotNull(recovered.Generation);
            snapshots.Add(recovered.Generation!.Snapshot);
            Assert.Equal(SemanticIncrementalDecision.Incremental, recovered.Generation.Result.Stats.Decision);
            Assert.Equal(1, recovered.Generation.Result.Stats.CheckedFileCount);
            Assert.Equal(1, recovered.Generation.Result.Stats.SkippedFileCount);
            Assert.Equal(1, recovered.Generation.Result.Stats.SemanticCheckEntryCount);
            Assert.True(recovered.Generation.Eligible);
            await AssertIncrementalColdParityAsync(workspace.Root, recovered.Generation.Result);
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    private static async Task WaitForSnapshotAsync(WatchProcess watch, int generation)
    {
        await watch.WaitForTextAsync($@"=== snapshot {generation} reason=");
        await Task.Delay(60);
    }

    private static string SnapshotHeader(string stdout, int generation)
    {
        var lines = stdout.Replace("\r\n", "\n").Split('\n');
        return lines.FirstOrDefault(line =>
                   line.StartsWith($"=== snapshot {generation} ", StringComparison.Ordinal)) ??
               throw new Xunit.Sdk.XunitException($"Snapshot {generation} header was not found in:\n{stdout}");
    }

    private static string SnapshotBlock(string stdout, int generation)
    {
        var lines = stdout.Replace("\r\n", "\n").Split('\n');
        var start = Array.FindIndex(
            lines,
            line => line.StartsWith($"=== snapshot {generation} ", StringComparison.Ordinal));
        if (start < 0)
        {
            throw new Xunit.Sdk.XunitException($"Snapshot {generation} block was not found.");
        }

        var end = start + 1;
        while (end < lines.Length &&
               !lines[end].StartsWith("=== snapshot ", StringComparison.Ordinal) &&
               !lines[end].StartsWith("=== watch stopped ", StringComparison.Ordinal))
        {
            end++;
        }

        return string.Join("\n", lines[start..end]);
    }

    private static async Task AssertWatchSnapshotMatchesColdAsync(
        string projectRoot,
        WatchProcess watch,
        int generation)
    {
        var block = SnapshotBlock(watch.Stdout, generation);
        var lines = block.Split('\n');
        var header = lines[0];
        var watchDiagnostics = lines.Skip(1).Where(static line => line.Length != 0).ToArray();

        var cold = await ProjectSnapshot.CreateForDiagnosticsAsync(projectRoot);
        using var coldSnapshot = cold.Snapshot;
        var result = await coldSnapshot.CompileAsync(emit: false);
        var sources = result.Files.ToDictionary(
            static file => file.Source.FilePath,
            static file => file.Source,
            PathComparer);
        var coldDiagnostics = result.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .Select(diagnostic => FormatColdDiagnostic(diagnostic, coldSnapshot, sources))
            .ToArray();
        var exitCode = CompilerExitCodes.FromResult(
            result,
            coldSnapshot.Project.Options,
            emitRequested: false);
        Assert.Contains($" exit={exitCode} diagnostics={coldDiagnostics.Length} ", header);
        Assert.Equal(coldDiagnostics, watchDiagnostics);
    }

    private static string FormatColdDiagnostic(
        Diagnostic diagnostic,
        ProjectSnapshot snapshot,
        IReadOnlyDictionary<string, SourceText> sources)
    {
        var severity = diagnostic.Severity switch
        {
            DiagnosticSeverity.Error => "error",
            DiagnosticSeverity.Warning => "warning",
            _ => "message",
        };
        if (string.IsNullOrEmpty(diagnostic.FilePath))
        {
            return $"{severity} TS{diagnostic.Code}: {diagnostic.Message}";
        }

        var displayPath = Path.GetRelativePath(snapshot.ProjectDirectory, diagnostic.FilePath).Replace('\\', '/');
        if (!sources.TryGetValue(diagnostic.FilePath, out var source))
        {
            try
            {
                var bytes = snapshot.FileSystem.ReadAllBytes(diagnostic.FilePath);
                source = SourceText.FromUtf8(SourceTextDecoder.DecodeBytes(bytes), diagnostic.FilePath);
            }
            catch (Exception exception) when (
                exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return $"{displayPath}: {severity} TS{diagnostic.Code}: {diagnostic.Message}";
            }
        }

        var position = source.GetLinePosition(diagnostic.Span.Start);
        return $"{displayPath}({position.Line + 1},{position.Character + 1}): {severity} TS{diagnostic.Code}: {diagnostic.Message}";
    }

    private static async Task AssertColdParityAsync(string projectRoot, CompilationResult candidate)
    {
        var cold = await ProjectSnapshot.CreateForDiagnosticsAsync(projectRoot);
        using var coldSnapshot = cold.Snapshot;
        var coldResult = await coldSnapshot.CompileAsync(emit: false);
        var report = IncrementalReuseAcceptance.Compare(
            IncrementalDiagnosticSnapshot.FromCompilation(candidate),
            IncrementalDiagnosticSnapshot.FromCompilation(coldResult));
        Assert.True(
            report.Accepted,
            string.Join("; ", report.Differences.Select(static difference =>
                difference.Kind + ":" + difference.Path + ":" + difference.Detail)));
    }

    private static async Task AssertIncrementalColdParityAsync(
        string projectRoot,
        SemanticIncrementalCompilationResult candidate)
    {
        var cold = await ProjectSnapshot.CreateForDiagnosticsAsync(projectRoot);
        using var coldSnapshot = cold.Snapshot;
        var coldResult = await coldSnapshot.CompileAsync(emit: false);
        var report = IncrementalReuseAcceptance.Compare(
            candidate.CreateDiagnosticSnapshot(),
            IncrementalDiagnosticSnapshot.FromCompilation(coldResult));
        Assert.True(
            report.Accepted,
            string.Join("; ", report.Differences.Select(static difference =>
                difference.Kind + ":" + difference.Path + ":" + difference.Detail)));
    }

    private sealed class TestWorkspace : IDisposable
    {
        private TestWorkspace(string root)
        {
            BaseRoot = root;
            Root = Path.Combine(root, "project");
            SharedRoot = Path.Combine(root, "shared");
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(SharedRoot);
        }

        public string BaseRoot { get; }

        public string Root { get; }

        public string SharedRoot { get; }

        public static TestWorkspace Create(string label)
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                "tscs-watch-incremental-tests",
                $"{label}-{Guid.NewGuid():N}");
            return new TestWorkspace(root);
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

        public void WriteShared(string relativePath, string content)
        {
            var path = Path.Combine(
                SharedRoot,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, content, Utf8NoBom);
        }

        public void Delete(string relativePath)
        {
            File.Delete(PathOf(relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(BaseRoot, recursive: true);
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
