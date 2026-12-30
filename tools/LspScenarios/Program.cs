using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace TypeScriptCS.LspScenarios;

internal static class Program
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--hang-server")
        {
            await Task.Delay(Timeout.Infinite).ConfigureAwait(false);
            return 0;
        }

        if (args.Any(static arg => arg is "--help" or "-h"))
        {
            WriteHelp();
            return 0;
        }

        try
        {
            var repoRoot = FindRepositoryRoot();
            var options = ParseOptions(args, repoRoot);
            var startedUtc = DateTimeOffset.UtcNow;
            var startedLocal = startedUtc.ToLocalTime();
            var identity = VerifyPins(options);
            var runId = ResolveRunId(options);
            var allowedArtifactRoot = Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "day"));
            if (!PathTools.IsWithin(options.ArtifactRoot, allowedArtifactRoot))
            {
                throw new ArgumentException(
                    $"Artifact root must stay under {allowedArtifactRoot}; got {options.ArtifactRoot}.");
            }

            var inputsDir = Path.Combine(options.ArtifactRoot, "inputs", runId);
            var outputsDir = Path.Combine(options.ArtifactRoot, "outputs", runId);
            var baselinesDir = Path.Combine(options.ArtifactRoot, "baselines", runId);
            Directory.CreateDirectory(Path.Combine(inputsDir, "fixture", "src"));
            Directory.CreateDirectory(Path.Combine(outputsDir, "tscs"));
            Directory.CreateDirectory(Path.Combine(outputsDir, "differential"));
            Directory.CreateDirectory(Path.Combine(baselinesDir, "go"));

            var fixture = FixtureBundle.Create(options.RapidChars);
            var fixtureTemplate = Path.Combine(inputsDir, "fixture");
            fixture.MaterializeTemplate(fixtureTemplate);
            WriteJson(Path.Combine(inputsDir, "fixture-manifest.json"), fixture.BuildManifest());

            var environment = BuildEnvironment();
            var pins = BuildPins(options, identity);
            var artifacts = BuildArtifacts(inputsDir, outputsDir, baselinesDir);
            WriteJson(
                Path.Combine(outputsDir, "run-manifest.json"),
                new JsonObject
                {
                    ["schemaVersion"] = PinConstants.SchemaVersion,
                    ["runId"] = runId,
                    ["startedAtUtc"] = startedUtc.ToString("O"),
                    ["startedAtLocal"] = startedLocal.ToString("O"),
                    ["environment"] = environment.DeepClone(),
                    ["pins"] = pins.DeepClone(),
                    ["artifacts"] = artifacts.DeepClone(),
                    ["configuration"] = new JsonObject
                    {
                        ["iterations"] = options.Iterations,
                        ["warmup"] = options.Warmup,
                        ["timeoutMs"] = options.TimeoutMs,
                        ["cancelFillerLines"] = options.CancelFillerLines,
                        ["cancelDelayMs"] = options.CancelDelayMs,
                        ["rapidChars"] = options.RapidChars,
                        ["runOrder"] = "alternating-serial",
                        ["quiet"] = options.Quiet,
                    },
                });

            using var cancellation = new CancellationTokenSource();
            var cancelKey = OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();
            ConsoleCancelEventHandler? cancelHandler = null;
            if (cancelKey)
            {
                cancelHandler = (_, eventArgs) =>
                {
                    eventArgs.Cancel = true;
                    cancellation.Cancel();
                };
                Console.CancelKeyPress += cancelHandler;
            }

            JsonObject timeoutGuard;
            try
            {
                timeoutGuard = await RunTimeoutGuardSelfCheckAsync(options, outputsDir, cancellation.Token)
                    .ConfigureAwait(false);
                WriteJson(Path.Combine(outputsDir, "timeout-guard.json"), timeoutGuard);

                var summary = new SummaryBuilder();
                var orderIndex = 0;
                for (var index = 1; index <= options.Warmup && !cancellation.IsCancellationRequested; index++)
                {
                    var iterationId = $"warmup-{index:D4}";
                    var record = await RunIterationAsync(
                        options,
                        fixture,
                        inputsDir,
                        outputsDir,
                        baselinesDir,
                        iterationId,
                        orderIndex++,
                        cancellation.Token).ConfigureAwait(false);
                    summary.AddWarmup(iterationId, record.Tscs, record.Go, record.Diff);
                }

                for (var index = 1; index <= options.Iterations && !cancellation.IsCancellationRequested; index++)
                {
                    var iterationId = $"iteration-{index:D4}";
                    var record = await RunIterationAsync(
                        options,
                        fixture,
                        inputsDir,
                        outputsDir,
                        baselinesDir,
                        iterationId,
                        orderIndex++,
                        cancellation.Token).ConfigureAwait(false);
                    summary.AddMeasured(iterationId, record.Tscs, record.Go, record.Diff);
                    if (!options.Quiet)
                    {
                        Console.WriteLine(string.Create(
                            CultureInfo.InvariantCulture,
                            $"[{iterationId}] {record.Order,-9} tscs={(record.Tscs.Passed ? "PASS" : "FAIL")} go={(record.Go.Passed ? "PASS" : "FAIL")} diff={(record.Diff.Pass ? "PASS" : "FAIL")} tscs={record.Tscs.DurationMs:0.0}ms go={record.Go.DurationMs:0.0}ms"));
                    }
                }

                var summaryJson = summary.Build(
                    options,
                    runId,
                    environment,
                    pins,
                    artifacts,
                    timeoutGuard,
                    startedUtc.ToString("O"),
                    startedLocal.ToString("O"));
                var summaryPath = Path.Combine(outputsDir, "summary.json");
                WriteJson(summaryPath, summaryJson);

                var passed = summaryJson["pass"] is JsonValue passNode &&
                    passNode.TryGetValue<bool>(out var passValue) &&
                    passValue;
                Console.WriteLine(passed ? "RESULT: PASS" : "RESULT: FAIL");
                Console.WriteLine($"runId: {runId}");
                Console.WriteLine($"summary: {summaryPath}");
                Console.WriteLine($"inputs: {inputsDir}");
                Console.WriteLine($"tscs-outputs: {Path.Combine(outputsDir, "tscs")}");
                Console.WriteLine($"go-baselines: {Path.Combine(baselinesDir, "go")}");
                Console.WriteLine($"differential: {Path.Combine(outputsDir, "differential")}");
                return passed ? 0 : 1;
            }
            finally
            {
                if (cancelHandler is not null)
                {
                    Console.CancelKeyPress -= cancelHandler;
                }
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"lsp-scenarios: {exception.GetType().Name}: {exception.Message}");
            return 2;
        }
    }

    private static async Task<IterationRunRecord> RunIterationAsync(
        ToolOptions options,
        FixtureBundle fixture,
        string inputsDir,
        string outputsDir,
        string baselinesDir,
        string iterationId,
        int orderIndex,
        CancellationToken cancellationToken)
    {
        var tscsWorkspace = Path.Combine(inputsDir, "iterations", iterationId, "tscs", "workspace");
        var goWorkspace = Path.Combine(inputsDir, "iterations", iterationId, "go", "workspace");
        fixture.MaterializeTemplate(tscsWorkspace);
        fixture.MaterializeTemplate(goWorkspace);
        WriteJson(
            Path.Combine(inputsDir, "iterations", iterationId, "tscs", "workspace-manifest.json"),
            fixture.BuildManifest());
        WriteJson(
            Path.Combine(inputsDir, "iterations", iterationId, "go", "workspace-manifest.json"),
            fixture.BuildManifest());

        var tscsProtocol = Path.Combine(outputsDir, "tscs", $"{iterationId}.protocol.jsonl");
        var tscsStderr = Path.Combine(outputsDir, "tscs", $"{iterationId}.stderr.log");
        var tscsEvidence = Path.Combine(outputsDir, "tscs", $"{iterationId}.json");
        var goProtocol = Path.Combine(baselinesDir, "go", $"{iterationId}.protocol.jsonl");
        var goStderr = Path.Combine(baselinesDir, "go", $"{iterationId}.stderr.log");
        var goEvidence = Path.Combine(baselinesDir, "go", $"{iterationId}.json");

        var tscsSpec = BuildTscsLspSpec(options.TscsLspPath, tscsWorkspace);
        var goSpec = new LspProcessSpec(
            options.TsgoPath,
            ["--lsp", "--stdio"],
            goWorkspace,
            "fixed Go tsgo --lsp --stdio");
        var goFirst = (orderIndex & 1) == 1;

        ServerJourneyResult tscs;
        ServerJourneyResult go;
        if (goFirst)
        {
            go = await RunServerAsync(
                "go",
                goSpec,
                fixture,
                goWorkspace,
                goProtocol,
                goStderr,
                goEvidence,
                iterationId,
                options,
                cancellationToken).ConfigureAwait(false);
            tscs = await RunServerAsync(
                "tscs",
                tscsSpec,
                fixture,
                tscsWorkspace,
                tscsProtocol,
                tscsStderr,
                tscsEvidence,
                iterationId,
                options,
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            tscs = await RunServerAsync(
                "tscs",
                tscsSpec,
                fixture,
                tscsWorkspace,
                tscsProtocol,
                tscsStderr,
                tscsEvidence,
                iterationId,
                options,
                cancellationToken).ConfigureAwait(false);
            go = await RunServerAsync(
                "go",
                goSpec,
                fixture,
                goWorkspace,
                goProtocol,
                goStderr,
                goEvidence,
                iterationId,
                options,
                cancellationToken).ConfigureAwait(false);
        }

        var diff = DifferentialComparer.Compare(tscs, go);
        var diffPath = Path.Combine(outputsDir, "differential", $"{iterationId}.json");
        var diffJson = diff.ToJson();
        diffJson["runOrder"] = goFirst ? "go-first" : "tscs-first";
        WriteJson(diffPath, diffJson);
        return new IterationRunRecord(
            iterationId,
            goFirst ? "go-first" : "tscs-first",
            tscs,
            go,
            diff);
    }

    private static async Task<ServerJourneyResult> RunServerAsync(
        string server,
        LspProcessSpec spec,
        FixtureBundle fixture,
        string workspace,
        string protocolPath,
        string stderrPath,
        string evidenceJsonPath,
        string iterationId,
        ToolOptions options,
        CancellationToken cancellationToken)
    {
        var runner = new ScenarioRunner(
            server,
            spec,
            fixture,
            workspace,
            protocolPath,
            stderrPath,
            iterationId,
            options,
            cancellationToken);
        var result = await runner.RunAsync().ConfigureAwait(false);
        if (!File.Exists(protocolPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(protocolPath)!);
            File.WriteAllText(protocolPath, string.Empty, Utf8NoBom);
        }

        if (!File.Exists(stderrPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(stderrPath)!);
            File.WriteAllText(stderrPath, string.Empty, Utf8NoBom);
        }

        WriteJson(evidenceJsonPath, result.ToJson());
        return result;
    }

    private static async Task<JsonObject> RunTimeoutGuardSelfCheckAsync(
        ToolOptions options,
        string outputsDir,
        CancellationToken cancellationToken)
    {
        var protocolPath = Path.Combine(outputsDir, "timeout-guard.protocol.jsonl");
        var stderrPath = Path.Combine(outputsDir, "timeout-guard.stderr.log");
        var timeoutMs = Math.Clamp(options.TimeoutMs, 250, 500);
        var timeout = TimeSpan.FromMilliseconds(timeoutMs);
        LspClient? client = null;
        ProcessExitRecord? exit = null;
        var timedOut = false;
        var unexpectedResponse = false;
        string? error = null;
        try
        {
            client = LspClient.Start(
                BuildCurrentProcessSpec("--hang-server", outputsDir),
                protocolPath,
                stderrPath,
                outputsDir);
            var response = await client.RequestResponseAsync(
                "initialize",
                new JsonObject { ["capabilities"] = new JsonObject() },
                timeout,
                cancellationToken).ConfigureAwait(false);
            unexpectedResponse = response.Error is null;
        }
        catch (ScenarioTimeoutException)
        {
            timedOut = true;
        }
        catch (Exception exception)
        {
            error = $"{exception.GetType().Name}: {exception.Message}";
        }

        if (client is not null)
        {
            try
            {
                exit = await client.ForceStopAsync().ConfigureAwait(false);
                await client.CompleteEvidenceAsync().ConfigureAwait(false);
                await client.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                error = error is null
                    ? $"cleanup: {exception.GetType().Name}: {exception.Message}"
                    : $"{error}; cleanup: {exception.GetType().Name}: {exception.Message}";
            }
        }

        if (!File.Exists(protocolPath))
        {
            File.WriteAllText(protocolPath, string.Empty, Utf8NoBom);
        }

        if (!File.Exists(stderrPath))
        {
            File.WriteAllText(stderrPath, string.Empty, Utf8NoBom);
        }

        var passed = error is null &&
            timedOut &&
            !unexpectedResponse &&
            exit is { Exited: true, ResourceReclaimed: true } &&
            exit.ResidualDescendantPids.Count == 0;
        return new JsonObject
        {
            ["passed"] = passed,
            ["timeoutMs"] = timeoutMs,
            ["timedOut"] = timedOut,
            ["unexpectedResponse"] = unexpectedResponse,
            ["error"] = error,
            ["exit"] = exit is null ? null : JsonDefaults.ToNode(exit),
            ["protocolPath"] = protocolPath,
            ["stderrPath"] = stderrPath,
        };
    }

    private static LspProcessSpec BuildCurrentProcessSpec(string scenarioArgument, string workingDirectory)
    {
        var processPath = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine current executable path.");
        var arguments = new List<string>();
        var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(processPath);
        if (string.Equals(fileNameWithoutExtension, "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            arguments.Add(Assembly.GetExecutingAssembly().Location);
        }

        arguments.Add(scenarioArgument);
        return new LspProcessSpec(processPath, arguments, workingDirectory, "timeout-guard hang server");
    }

    private static LspProcessSpec BuildTscsLspSpec(string path, string workingDirectory)
    {
        if (string.Equals(Path.GetExtension(path), ".dll", StringComparison.OrdinalIgnoreCase))
        {
            return new LspProcessSpec("dotnet", [path], workingDirectory, "tscs-lsp via dotnet");
        }

        return new LspProcessSpec(path, [], workingDirectory, "tscs-lsp");
    }

    private static ToolOptions ParseOptions(string[] args, string repoRoot)
    {
        string? tscsLsp = null;
        string? tsgo = null;
        string? goTree = null;
        string? artifactRoot = null;
        string? runId = null;
        var iterations = 1;
        var warmup = 0;
        var timeoutMs = 15000;
        var cancelFillerLines = 15000;
        var cancelDelayMs = 5;
        var rapidChars = 12;
        var quiet = false;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            string NextValue()
            {
                if (index + 1 >= args.Length)
                {
                    throw new ArgumentException($"Missing value for {argument}.");
                }

                return args[++index];
            }

            switch (argument)
            {
                case "--tscs-lsp":
                    tscsLsp = NextValue();
                    break;
                case "--tsgo":
                    tsgo = NextValue();
                    break;
                case "--go-tree":
                    goTree = NextValue();
                    break;
                case "--artifact-root":
                    artifactRoot = NextValue();
                    break;
                case "--run-id":
                    runId = NextValue();
                    break;
                case "--iterations":
                    iterations = ParsePositiveInt(NextValue(), argument);
                    break;
                case "--warmup":
                    warmup = ParseNonNegativeInt(NextValue(), argument);
                    break;
                case "--timeout-ms":
                    timeoutMs = ParsePositiveInt(NextValue(), argument);
                    break;
                case "--cancel-filler-lines":
                    cancelFillerLines = ParseNonNegativeInt(NextValue(), argument);
                    break;
                case "--cancel-delay-ms":
                    cancelDelayMs = ParseNonNegativeInt(NextValue(), argument);
                    break;
                case "--rapid-chars":
                    rapidChars = ParsePositiveInt(NextValue(), argument);
                    break;
                case "--quiet":
                    quiet = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{argument}'.");
            }
        }

        if (timeoutMs < 100)
        {
            throw new ArgumentException("--timeout-ms must be at least 100.");
        }

        if (rapidChars is < 1 or > 256)
        {
            throw new ArgumentException("--rapid-chars must be between 1 and 256.");
        }

        var defaultTscs = FindDefaultTscsLsp(repoRoot);
        var tscsPath = ResolveExistingFile(tscsLsp ?? defaultTscs, repoRoot, "tscs-lsp");
        var defaultTsgo = FindDefaultTsgo(repoRoot);
        var tsgoPath = ResolveExistingFile(tsgo ?? defaultTsgo, repoRoot, "fixed Go tsgo");
        var defaultGoTree = Path.GetFullPath(Path.Combine(repoRoot, "..", "typescript-go"));
        var goTreePath = ResolveExistingDirectory(goTree ?? defaultGoTree, repoRoot, "fixed Go tree");
        var allowedRoot = Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "day", "editLab"));
        var artifactPath = ResolveOutputPath(artifactRoot ?? allowedRoot, repoRoot);
        return new ToolOptions(
            repoRoot,
            tscsPath,
            tsgoPath,
            goTreePath,
            artifactPath,
            runId,
            iterations,
            warmup,
            timeoutMs,
            cancelFillerLines,
            cancelDelayMs,
            rapidChars,
            quiet);
    }

    private static string ResolveRunId(ToolOptions options)
    {
        var baseId = string.IsNullOrWhiteSpace(options.RequestedRunId)
            ? $"{DateTimeOffset.Now:yyyyMMdd-HHmmss}-p{Environment.ProcessId}"
            : options.RequestedRunId!;
        var invalid = Path.GetInvalidFileNameChars();
        if (baseId.Length == 0 || baseId.Contains("..", StringComparison.Ordinal) || baseId.Any(invalid.Contains))
        {
            throw new ArgumentException($"Invalid run id '{baseId}'.");
        }

        for (var suffix = 1; suffix <= 10000; suffix++)
        {
            var candidate = suffix == 1 ? baseId : $"{baseId}-{suffix}";
            var inputPath = Path.Combine(options.ArtifactRoot, "inputs", candidate);
            var outputPath = Path.Combine(options.ArtifactRoot, "outputs", candidate);
            var baselinePath = Path.Combine(options.ArtifactRoot, "baselines", candidate);
            if (!Directory.Exists(inputPath) && !Directory.Exists(outputPath) && !Directory.Exists(baselinePath))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException($"Unable to allocate a unique run id for '{baseId}'.");
    }

    private static PinIdentity VerifyPins(ToolOptions options)
    {
        var goCommit = RunGit(options.GoTreePath, "rev-parse", "HEAD").Trim();
        if (!string.Equals(goCommit, PinConstants.GoCommit, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Fixed Go checkout mismatch: expected {PinConstants.GoCommit}, got {goCommit}.");
        }

        var goStatus = RunGit(options.GoTreePath, "status", "--short", "--branch").Trim();
        var tsgoHash = PathTools.Sha256File(options.TsgoPath);
        if (!string.Equals(tsgoHash, PinConstants.TsgoSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Fixed tsgo.exe SHA-256 mismatch: expected {PinConstants.TsgoSha256}, got {tsgoHash}.");
        }

        var tscsHash = PathTools.Sha256File(options.TscsLspPath);
        return new PinIdentity(
            goCommit,
            goStatus,
            tsgoHash,
            new FileInfo(options.TsgoPath).Length,
            tscsHash,
            new FileInfo(options.TscsLspPath).Length);
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var current = Path.GetFullPath(start);
            while (!string.IsNullOrEmpty(current))
            {
                if (File.Exists(Path.Combine(current, "TypeScriptCS.slnx")) &&
                    File.Exists(Path.Combine(current, "AGENTS.md")))
                {
                    return current;
                }

                var parent = Directory.GetParent(current)?.FullName;
                if (parent is null || string.Equals(parent, current, StringComparison.Ordinal))
                {
                    break;
                }

                current = parent;
            }
        }

        throw new InvalidOperationException("Unable to locate the tscs repository root (TypeScriptCS.slnx + AGENTS.md).");
    }

    private static string FindDefaultTscsLsp(string repoRoot)
    {
        var baseDir = Path.Combine(repoRoot, "tools", "Lsp", "bin", "Release", "net11.0");
        var candidates = OperatingSystem.IsWindows()
            ? new[] { Path.Combine(baseDir, "tscs-lsp.exe"), Path.Combine(baseDir, "tscs-lsp.dll") }
            : new[] { Path.Combine(baseDir, "tscs-lsp"), Path.Combine(baseDir, "tscs-lsp.dll") };
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException(
                $"Release tscs-lsp was not found under {baseDir}. Build tools/Lsp or pass --tscs-lsp explicitly.");
    }

    private static string FindDefaultTsgo(string repoRoot)
    {
        var baseDir = Path.GetFullPath(Path.Combine(repoRoot, "..", "tscs", "artifacts", "tools"));
        var candidates = OperatingSystem.IsWindows()
            ? new[] { Path.Combine(baseDir, "tsgo.exe"), Path.Combine(baseDir, "tsgo") }
            : new[] { Path.Combine(baseDir, "tsgo"), Path.Combine(baseDir, "tsgo.exe") };
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException(
                $"Pinned tsgo was not found under {baseDir}. Pass --tsgo explicitly.");
    }

    private static string ResolveExistingFile(string value, string repoRoot, string label)
    {
        var fullPath = ResolveInputPath(value, repoRoot);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"{label} not found: {fullPath}");
        }

        return fullPath;
    }

    private static string ResolveExistingDirectory(string value, string repoRoot, string label)
    {
        var fullPath = ResolveInputPath(value, repoRoot);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"{label} not found: {fullPath}");
        }

        return fullPath;
    }

    private static string ResolveInputPath(string value, string repoRoot)
    {
        if (Path.IsPathRooted(value))
        {
            return Path.GetFullPath(value);
        }

        var fromCurrent = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, value));
        if (File.Exists(fromCurrent) || Directory.Exists(fromCurrent))
        {
            return fromCurrent;
        }

        return Path.GetFullPath(Path.Combine(repoRoot, value));
    }

    private static string ResolveOutputPath(string value, string repoRoot)
    {
        return Path.IsPathRooted(value)
            ? Path.GetFullPath(value)
            : Path.GetFullPath(Path.Combine(repoRoot, value));
    }

    private static string RunGit(string repository, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = repository,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-C");
        startInfo.ArgumentList.Add(repository);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start git.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {stderr.Trim()}");
        }

        return stdout;
    }

    private static JsonObject BuildEnvironment()
    {
        return new JsonObject
        {
            ["machineName"] = Environment.MachineName,
            ["userName"] = Environment.UserName,
            ["osDescription"] = RuntimeInformation.OSDescription,
            ["osArchitecture"] = RuntimeInformation.OSArchitecture.ToString(),
            ["processArchitecture"] = RuntimeInformation.ProcessArchitecture.ToString(),
            ["frameworkDescription"] = RuntimeInformation.FrameworkDescription,
            ["processorCount"] = Environment.ProcessorCount,
            ["processorIdentifier"] = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
            ["currentDirectory"] = Environment.CurrentDirectory,
            ["toolProcessId"] = Environment.ProcessId,
            ["timeZone"] = TimeZoneInfo.Local.Id,
            ["timeZoneOffset"] = TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.Now).ToString(),
        };
    }

    private static JsonObject BuildPins(ToolOptions options, PinIdentity identity)
    {
        return new JsonObject
        {
            ["goCommitExpected"] = PinConstants.GoCommit,
            ["goCommitActual"] = identity.GoCommit,
            ["goTreePath"] = options.GoTreePath,
            ["goTreeStatus"] = identity.GoStatus,
            ["tsgoPath"] = options.TsgoPath,
            ["tsgoSha256Expected"] = PinConstants.TsgoSha256,
            ["tsgoSha256Actual"] = identity.TsgoSha256,
            ["tsgoBytes"] = identity.TsgoBytes,
            ["tscsLspPath"] = options.TscsLspPath,
            ["tscsLspSha256"] = identity.TscsLspSha256,
            ["tscsLspBytes"] = identity.TscsLspBytes,
            ["schemaVersion"] = PinConstants.SchemaVersion,
        };
    }

    private static JsonObject BuildArtifacts(string inputsDir, string outputsDir, string baselinesDir) => new()
    {
        ["inputs"] = inputsDir,
        ["outputs"] = outputsDir,
        ["baselines"] = baselinesDir,
        ["tscsOutput"] = Path.Combine(outputsDir, "tscs"),
        ["goBaseline"] = Path.Combine(baselinesDir, "go"),
        ["differential"] = Path.Combine(outputsDir, "differential"),
    };

    private static void WriteJson(string path, JsonNode node)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(
            path,
            node.ToJsonString(JsonDefaults.SerializerOptions) + "\n",
            Utf8NoBom);
    }

    private static int ParsePositiveInt(string text, string option)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value <= 0)
        {
            throw new ArgumentException($"{option} requires a positive integer.");
        }

        return value;
    }

    private static int ParseNonNegativeInt(string text, string option)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 0)
        {
            throw new ArgumentException($"{option} requires a non-negative integer.");
        }

        return value;
    }

    private static void WriteHelp()
    {
        Console.WriteLine("""
        tscs-lsp-scenarios: serial real editing-journey differential for tscs-lsp and fixed Go tsgo --lsp

        Usage:
          tscs-lsp-scenarios [options]

        Options:
          --tscs-lsp <path>            tscs-lsp executable or .dll (default: Release build output)
          --tsgo <path>                pinned Go tsgo executable (default: sibling ../tscs/artifacts/tools)
          --go-tree <path>             pinned Go source checkout (default: sibling ../typescript-go)
          --artifact-root <path>       evidence root under artifacts/day (default artifacts/day/editLab)
          --iterations <n>             measured iterations (default: 1)
          --warmup <n>                 unmeasured warmup iterations (default: 0)
          --timeout-ms <n>             per-operation timeout (default: 15000)
          --cancel-filler-lines <n>    generated lines for cancellation query (default: 15000)
          --cancel-delay-ms <n>        delay before $/cancelRequest (default: 5)
          --rapid-chars <n>            consecutive range edits (default: 12)
          --run-id <id>                unique run directory name (default: timestamp + pid)
          --quiet                      suppress per-iteration console lines
          --help                       show this help
        """);
    }

    private sealed record PinIdentity(
        string GoCommit,
        string GoStatus,
        string TsgoSha256,
        long TsgoBytes,
        string TscsLspSha256,
        long TscsLspBytes);

    private sealed record IterationRunRecord(
        string IterationId,
        string Order,
        ServerJourneyResult Tscs,
        ServerJourneyResult Go,
        DifferentialResult Diff);
}
