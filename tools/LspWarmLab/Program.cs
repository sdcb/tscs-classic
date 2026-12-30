using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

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

        if (args.Length > 0 && args.Contains("--self-test", StringComparer.Ordinal))
        {
            return RunSelfTestMode(args);
        }

        try
        {
            var repoRoot = FindRepositoryRoot();
            var options = ParseOptions(args, repoRoot);
            var startedUtc = DateTimeOffset.UtcNow;
            var startedLocal = startedUtc.ToLocalTime();
            var identity = VerifyPins(options);
            var allowedArtifactRoots = GetAllowedArtifactRoots(repoRoot);
            if (!allowedArtifactRoots.Any(root => PathTools.IsWithin(options.ArtifactRoot, root)))
            {
                throw new ArgumentException(
                    $"Artifact root must stay under {string.Join(" or ", allowedArtifactRoots)}; got {options.ArtifactRoot}.");
            }

            var runId = ResolveRunId(options);
            var inputsDir = Path.Combine(options.ArtifactRoot, "inputs", runId);
            var outputsDir = Path.Combine(options.ArtifactRoot, "outputs", runId);
            var baselinesDir = Path.Combine(options.ArtifactRoot, "baselines", runId);
            var tscsWorkspace = Path.Combine(inputsDir, "tscs", "workspace");
            var goWorkspace = Path.Combine(inputsDir, "go", "workspace");
            var tscsOutputDir = Path.Combine(outputsDir, "tscs");
            var goBaselineDir = Path.Combine(baselinesDir, "go");
            var differentialDir = Path.Combine(outputsDir, "differential");
            var timeoutGuardDir = Path.Combine(outputsDir, "timeout-guard");
            Directory.CreateDirectory(Path.Combine(inputsDir, "fixture"));
            Directory.CreateDirectory(tscsWorkspace);
            Directory.CreateDirectory(goWorkspace);
            Directory.CreateDirectory(tscsOutputDir);
            Directory.CreateDirectory(goBaselineDir);
            Directory.CreateDirectory(differentialDir);
            Directory.CreateDirectory(timeoutGuardDir);

            WarmFixture? fixture = null;
            WarmScenarioDefinition? scenarioDefinition = null;
            if (options.Scenario == WarmScenarioNames.TwoModule)
            {
                fixture = new WarmFixture();
                fixture.MaterializeTemplate(Path.Combine(inputsDir, "fixture"));
                fixture.MaterializeTemplate(tscsWorkspace);
                fixture.MaterializeTemplate(goWorkspace);
                WriteJson(Path.Combine(inputsDir, "fixture-manifest.json"), fixture.BuildManifest());
                WriteJson(Path.Combine(inputsDir, "tscs", "workspace-manifest.json"), fixture.BuildManifest());
                WriteJson(Path.Combine(inputsDir, "go", "workspace-manifest.json"), fixture.BuildManifest());
            }
            else
            {
                scenarioDefinition = WarmScenarioCatalog.Create(options.Scenario);
                scenarioDefinition.MaterializeTemplate(Path.Combine(inputsDir, "fixture"));
                scenarioDefinition.MaterializeTemplate(tscsWorkspace);
                scenarioDefinition.MaterializeTemplate(goWorkspace);
                var manifest = scenarioDefinition.BuildManifest();
                WriteJson(Path.Combine(inputsDir, "fixture-manifest.json"), manifest);
                WriteJson(Path.Combine(inputsDir, "tscs", "workspace-manifest.json"), manifest);
                WriteJson(Path.Combine(inputsDir, "go", "workspace-manifest.json"), manifest);
            }

            var environment = BuildEnvironment();
            var pins = BuildPins(options, identity);
            var tscsSpec = BuildTscsLspSpec(
                options.TscsLspPath,
                options.TscsIncremental,
                options.TscsIncrementalLocal,
                tscsWorkspace);
            var coldTscsSpec = BuildTscsLspSpec(
                options.TscsLspPath,
                incremental: false,
                incrementalLocal: false,
                tscsWorkspace);
            var goSpec = new LspProcessSpec(
                options.TsgoPath,
                ["--lsp", "--stdio"],
                goWorkspace,
                "fixed Go tsgo --lsp --stdio");
            var artifacts = BuildArtifacts(
                inputsDir,
                outputsDir,
                baselinesDir,
                tscsOutputDir,
                goBaselineDir,
                differentialDir,
                timeoutGuardDir,
                options.Scenario != WarmScenarioNames.TwoModule ? Path.Combine(tscsOutputDir, "cold") : null);
            var tscsSpecDescription = DescribeProcessSpec(tscsSpec);
            var goSpecDescription = DescribeProcessSpec(goSpec);
            var coldTscsSpecDescription = DescribeProcessSpec(coldTscsSpec);
            var configuration = new JsonObject
            {
                ["rounds"] = options.Rounds,
                ["warmupRounds"] = options.WarmupRounds,
                ["timeoutMs"] = options.TimeoutMs,
                ["tscsIncrementalFlag"] = options.TscsIncremental,
                ["tscsIncrementalLocalFlag"] = options.TscsIncrementalLocal,
                ["gcProbe"] = options.GcProbe,
                ["serverOrder"] = options.ServerOrder,
                ["quiet"] = options.Quiet,
                ["tscsProcessSpec"] = tscsSpecDescription,
                ["goProcessSpec"] = goSpecDescription,
                ["longLivedSession"] = true,
                ["roundsPerServerProcess"] = options.Rounds + options.WarmupRounds,
            };
            if (options.Scenario != WarmScenarioNames.TwoModule)
            {
                configuration["scenario"] = options.Scenario;
                configuration["coldControlTscsProcessSpec"] = coldTscsSpecDescription;
            }
            WriteJson(
                Path.Combine(outputsDir, "run-manifest.json"),
                new JsonObject
                {
                    ["schemaVersion"] = WarmSummaryBuilder.SchemaVersion,
                    ["tool"] = "tscs-lsp-warmlab",
                    ["runId"] = runId,
                    ["startedAtUtc"] = startedUtc.ToString("O"),
                    ["startedAtLocal"] = startedLocal.ToString("O"),
                    ["environment"] = environment.DeepClone(),
                    ["pins"] = pins.DeepClone(),
                    ["artifacts"] = artifacts.DeepClone(),
                    ["configuration"] = configuration,
                });

            using var cancellation = new CancellationTokenSource();
            var supportsCancelKey = OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();
            ConsoleCancelEventHandler? cancelHandler = null;
            async Task<WarmSessionResult> RunConfiguredSessionAsync(
                string server,
                LspProcessSpec spec,
                string workspace,
                string protocolPath,
                string stderrPath,
                string evidencePath,
                string gcDirectory)
            {
                if (scenarioDefinition is null)
                {
                    return await RunSessionAsync(
                        server,
                        spec,
                        fixture!,
                        workspace,
                        protocolPath,
                        stderrPath,
                        evidencePath,
                        gcDirectory,
                        options,
                        cancellation.Token).ConfigureAwait(false);
                }

                return await RunScenarioSessionAsync(
                    server,
                    spec,
                    string.Equals(server, "tscs", StringComparison.Ordinal) ? coldTscsSpec : null,
                    scenarioDefinition,
                    workspace,
                    protocolPath,
                    stderrPath,
                    evidencePath,
                    gcDirectory,
                    Path.Combine(tscsOutputDir, "cold"),
                    options,
                    cancellation.Token).ConfigureAwait(false);
            }

            if (supportsCancelKey)
            {
                cancelHandler = (_, eventArgs) =>
                {
                    eventArgs.Cancel = true;
                    cancellation.Cancel();
                };
                Console.CancelKeyPress += cancelHandler;
            }

            try
            {
                var timeoutGuard = await RunTimeoutGuardSelfCheckAsync(options, timeoutGuardDir, cancellation.Token)
                    .ConfigureAwait(false);

                WarmSessionResult tscs;
                WarmSessionResult go;
                if (options.ServerOrder == "go-first")
                {
                    go = await RunConfiguredSessionAsync(
                        "go",
                        goSpec,
                        goWorkspace,
                        Path.Combine(goBaselineDir, "session.protocol.jsonl"),
                        Path.Combine(goBaselineDir, "session.stderr.log"),
                        Path.Combine(goBaselineDir, "session.json"),
                        Path.Combine(goBaselineDir, "gc")).ConfigureAwait(false);
                    PrintSessionLine(go, options);
                    tscs = await RunConfiguredSessionAsync(
                        "tscs",
                        tscsSpec,
                        tscsWorkspace,
                        Path.Combine(tscsOutputDir, "session.protocol.jsonl"),
                        Path.Combine(tscsOutputDir, "session.stderr.log"),
                        Path.Combine(tscsOutputDir, "session.json"),
                        Path.Combine(tscsOutputDir, "gc")).ConfigureAwait(false);
                    PrintSessionLine(tscs, options);
                }
                else
                {
                    tscs = await RunConfiguredSessionAsync(
                        "tscs",
                        tscsSpec,
                        tscsWorkspace,
                        Path.Combine(tscsOutputDir, "session.protocol.jsonl"),
                        Path.Combine(tscsOutputDir, "session.stderr.log"),
                        Path.Combine(tscsOutputDir, "session.json"),
                        Path.Combine(tscsOutputDir, "gc")).ConfigureAwait(false);
                    PrintSessionLine(tscs, options);
                    go = await RunConfiguredSessionAsync(
                        "go",
                        goSpec,
                        goWorkspace,
                        Path.Combine(goBaselineDir, "session.protocol.jsonl"),
                        Path.Combine(goBaselineDir, "session.stderr.log"),
                        Path.Combine(goBaselineDir, "session.json"),
                        Path.Combine(goBaselineDir, "gc")).ConfigureAwait(false);
                    PrintSessionLine(go, options);
                }

                WriteRoundEvidence(tscs, Path.Combine(tscsOutputDir, "rounds"));
                WriteRoundEvidence(go, Path.Combine(goBaselineDir, "rounds"));

                var roundComparisons = new List<WarmRoundComparison>();
                var pairedCount = Math.Min(tscs.Rounds.Count, go.Rounds.Count);
                for (var index = 0; index < pairedCount; index++)
                {
                    var tscsRound = tscs.Rounds[index];
                    var goRound = go.Rounds[index];
                    var diff = WarmDifferentialComparer.CompareRounds(tscsRound, goRound);
                    var diffPath = Path.Combine(differentialDir, $"{tscsRound.RoundId}.json");
                    var diffJson = diff.ToJson();
                    diffJson["tscsRoundEvidence"] = Path.Combine(tscsOutputDir, "rounds", $"{tscsRound.RoundId}.json");
                    diffJson["goRoundEvidence"] = Path.Combine(goBaselineDir, "rounds", $"{goRound.RoundId}.json");
                    WriteJson(diffPath, diffJson);
                    roundComparisons.Add(new WarmRoundComparison(diff, diffPath, tscsRound, goRound));
                    if (!diff.Pass && !options.Quiet)
                    {
                        Console.WriteLine($"[{tscsRound.RoundId}] differential FAIL: critical={diff.CriticalDifferences.Count}");
                    }
                }

                var sessionDifferential = WarmDifferentialComparer.CompareSessions(tscs, go);
                if (tscs.Rounds.Count != go.Rounds.Count)
                {
                    sessionDifferential.CriticalDifferences.Add(new WarmInformationalDifference(
                        "rounds.length",
                        "value",
                        JsonValue.Create(tscs.Rounds.Count),
                        JsonValue.Create(go.Rounds.Count)));
                }
                for (var index = 0; index < pairedCount; index++)
                {
                    if (tscs.Rounds[index].RoundId != go.Rounds[index].RoundId ||
                        tscs.Rounds[index].ProcessRound != go.Rounds[index].ProcessRound)
                    {
                        sessionDifferential.CriticalDifferences.Add(new WarmInformationalDifference(
                            $"rounds[{index}].identity",
                            "value",
                            new JsonObject
                            {
                                ["roundId"] = tscs.Rounds[index].RoundId,
                                ["processRound"] = tscs.Rounds[index].ProcessRound,
                            },
                            new JsonObject
                            {
                                ["roundId"] = go.Rounds[index].RoundId,
                                ["processRound"] = go.Rounds[index].ProcessRound,
                            }));
                    }
                }

                var sessionDifferentialPath = Path.Combine(differentialDir, "session.json");
                WriteJson(sessionDifferentialPath, new JsonObject
                {
                    ["pass"] = sessionDifferential.Pass,
                    ["criticalDifferences"] = DifferencesToJson(sessionDifferential.CriticalDifferences),
                    ["informationalDifferences"] = DifferencesToJson(sessionDifferential.InformationalDifferences),
                });

                var summary = WarmSummaryBuilder.Build(
                    options,
                    runId,
                    startedUtc,
                    startedLocal,
                    environment,
                    pins,
                    artifacts,
                    timeoutGuard,
                    tscs,
                    go,
                    roundComparisons,
                    sessionDifferential,
                    tscsSpecDescription,
                    goSpecDescription,
                    options.Scenario != WarmScenarioNames.TwoModule ? coldTscsSpecDescription : null);
                var summaryPath = Path.Combine(outputsDir, "summary.json");
                WriteJson(summaryPath, summary);
                var passed = summary["pass"] is JsonValue passNode &&
                    passNode.TryGetValue<bool>(out var passValue) &&
                    passValue;
                Console.WriteLine(passed ? "RESULT: PASS" : "RESULT: FAIL");
                Console.WriteLine($"runId: {runId}");
                Console.WriteLine($"summary: {summaryPath}");
                Console.WriteLine($"inputs: {inputsDir}");
                Console.WriteLine($"tscs-outputs: {tscsOutputDir}");
                Console.WriteLine($"go-baselines: {goBaselineDir}");
                Console.WriteLine($"differential: {differentialDir}");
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
            Console.Error.WriteLine($"lsp-warmlab: {exception.GetType().Name}: {exception.Message}");
            return 2;
        }
    }

    private static int RunSelfTestMode(string[] args)
    {
        try
        {
            string? reportPath = null;
            var sawSelfTest = false;
            for (var index = 0; index < args.Length; index++)
            {
                var argument = args[index];
                if (string.Equals(argument, "--self-test", StringComparison.Ordinal))
                {
                    if (sawSelfTest)
                    {
                        throw new ArgumentException("--self-test may only be specified once.");
                    }

                    sawSelfTest = true;
                    continue;
                }

                if (string.Equals(argument, "--self-test-report", StringComparison.Ordinal))
                {
                    if (reportPath is not null || index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--self-test-report requires one path value.");
                    }

                    reportPath = args[++index];
                    continue;
                }

                throw new ArgumentException($"Unknown self-test option '{argument}'.");
            }

            var (selfTestPassed, report) = WarmSelfTests.Run();
            var json = report.ToJsonString(JsonDefaults.SerializerOptions);
            if (reportPath is not null)
            {
                var repoRoot = FindRepositoryRoot();
                var fullPath = ResolveOutputPath(reportPath, repoRoot);
                var allowedArtifactRoots = GetAllowedArtifactRoots(repoRoot);
                if (!allowedArtifactRoots.Any(root => PathTools.IsWithin(fullPath, root)))
                {
                    throw new ArgumentException(
                        $"Self-test report must stay under {string.Join(" or ", allowedArtifactRoots)}; got {fullPath}.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(stream, Utf8NoBom);
                writer.Write(json);
                writer.Write('\n');
            }

            Console.WriteLine(json);
            return selfTestPassed ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"lsp-warmlab: {exception.GetType().Name}: {exception.Message}");
            return 2;
        }
    }

    private static string[] GetAllowedArtifactRoots(string repoRoot) =>
    [
        Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "day")),
        Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "night", "liveA")),
        Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "night", "liveB")),
        Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "night", "night1")),
        Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "night", "night2")),
        Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "night", "night3")),
    ];

    private static async Task<WarmSessionResult> RunSessionAsync(
        string server,
        LspProcessSpec spec,
        WarmFixture fixture,
        string workspace,
        string protocolPath,
        string stderrPath,
        string evidencePath,
        string gcDirectory,
        WarmToolOptions options,
        CancellationToken cancellationToken)
    {
        var runner = new WarmSessionRunner(
            server,
            spec,
            fixture,
            workspace,
            protocolPath,
            stderrPath,
            evidencePath,
            gcDirectory,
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

        return result;
    }

    private static async Task<WarmSessionResult> RunScenarioSessionAsync(
        string server,
        LspProcessSpec spec,
        LspProcessSpec? coldSpec,
        WarmScenarioDefinition scenario,
        string workspace,
        string protocolPath,
        string stderrPath,
        string evidencePath,
        string gcDirectory,
        string coldDirectory,
        WarmToolOptions options,
        CancellationToken cancellationToken)
    {
        var runner = new WarmLocalReuseRunner(
            server,
            spec,
            coldSpec,
            scenario,
            workspace,
            protocolPath,
            stderrPath,
            evidencePath,
            gcDirectory,
            coldDirectory,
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

        return result;
    }

    private static void WriteRoundEvidence(WarmSessionResult session, string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (var round in session.Rounds)
        {
            WriteJson(Path.Combine(directory, $"{round.RoundId}.json"), round.ToJson());
        }
    }

    private static JsonArray DifferencesToJson(IEnumerable<WarmInformationalDifference> differences)
    {
        var array = new JsonArray();
        foreach (var difference in differences)
        {
            array.Add(new JsonObject
            {
                ["path"] = difference.Path,
                ["kind"] = difference.Kind,
                ["tscs"] = difference.Tscs?.DeepClone(),
                ["go"] = difference.Go?.DeepClone(),
            });
        }

        return array;
    }

    private static void PrintSessionLine(WarmSessionResult session, WarmToolOptions options)
    {
        if (options.Quiet)
        {
            return;
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"[{session.Server}] {(session.Passed ? "PASS" : "FAIL")} pid={session.ProcessId} sync={session.SyncKind} diag={session.DiagnosticMode} cold={session.ColdStart.TotalMs:0.0}ms rounds={session.ProcessRoundsExecuted}"));
    }

    private static async Task<JsonObject> RunTimeoutGuardSelfCheckAsync(
        WarmToolOptions options,
        string timeoutGuardDir,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(timeoutGuardDir);
        var protocolPath = Path.Combine(timeoutGuardDir, "hang.protocol.jsonl");
        var stderrPath = Path.Combine(timeoutGuardDir, "hang.stderr.log");
        var timeoutMs = Math.Clamp(options.TimeoutMs, 250, 500);
        LspClient? client = null;
        ProcessExitRecord? exit = null;
        var timedOut = false;
        var unexpectedResponse = false;
        string? error = null;
        try
        {
            client = LspClient.Start(
                BuildCurrentProcessSpec("--hang-server", timeoutGuardDir),
                protocolPath,
                stderrPath,
                timeoutGuardDir);
            var response = await client.RequestResponseAsync(
                "initialize",
                new JsonObject { ["capabilities"] = new JsonObject() },
                TimeSpan.FromMilliseconds(timeoutMs),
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

    private static LspProcessSpec BuildTscsLspSpec(
        string path,
        bool incremental,
        bool incrementalLocal,
        string workingDirectory)
    {
        var modeArguments = incrementalLocal
            ? new[] { "--incremental-local" }
            : incremental
                ? new[] { "--incremental" }
                : Array.Empty<string>();
        if (string.Equals(Path.GetExtension(path), ".dll", StringComparison.OrdinalIgnoreCase))
        {
            var arguments = new List<string> { path };
            arguments.AddRange(modeArguments);

            return new LspProcessSpec(
                "dotnet",
                arguments,
                workingDirectory,
                incrementalLocal ? "tscs-lsp via dotnet --incremental-local"
                    : incremental ? "tscs-lsp via dotnet --incremental" : "tscs-lsp via dotnet");
        }

        return new LspProcessSpec(
            path,
            modeArguments,
            workingDirectory,
            incrementalLocal ? "tscs-lsp --incremental-local"
                : incremental ? "tscs-lsp --incremental" : "tscs-lsp");
    }

    private static string DescribeProcessSpec(LspProcessSpec spec)
    {
        var parts = new List<string> { spec.FileName };
        parts.AddRange(spec.Arguments);
        return string.Join(' ', parts.Select(static part => part.Contains(' ', StringComparison.Ordinal) ? $"\"{part}\"" : part));
    }

    private static WarmToolOptions ParseOptions(string[] args, string repoRoot)
    {
        string? tscsLsp = null;
        string? tsgo = null;
        string? goTree = null;
        string? artifactRoot = null;
        string? runId = null;
        var rounds = 100;
        var warmupRounds = 0;
        var timeoutMs = 15000;
        var quiet = false;
        var tscsIncremental = false;
        var tscsIncrementalLocal = false;
        var gcProbe = true;
        var serverOrder = "tscs-first";
        var scenario = WarmScenarioNames.TwoModule;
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
                case "--rounds":
                    rounds = ParsePositiveInt(NextValue(), argument);
                    break;
                case "--warmup-rounds":
                    warmupRounds = ParseNonNegativeInt(NextValue(), argument);
                    break;
                case "--timeout-ms":
                    timeoutMs = ParsePositiveInt(NextValue(), argument);
                    break;
                case "--incremental":
                case "--tscs-incremental":
                    tscsIncremental = true;
                    break;
                case "--incremental-local":
                case "--tscs-incremental-local":
                    tscsIncrementalLocal = true;
                    break;
                case "--gc-probe":
                    gcProbe = true;
                    break;
                case "--no-gc-probe":
                    gcProbe = false;
                    break;
                case "--server-order":
                    serverOrder = NextValue();
                    if (serverOrder is not ("tscs-first" or "go-first"))
                    {
                        throw new ArgumentException("--server-order must be 'tscs-first' or 'go-first'.");
                    }

                    break;
                case "--scenario":
                    scenario = NextValue();
                    if (!WarmScenarioNames.IsSupported(scenario))
                    {
                        throw new ArgumentException(
                            "--scenario must be 'two-module', 'connected', or 'components'.");
                    }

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

        if (tscsIncremental && tscsIncrementalLocal)
        {
            throw new ArgumentException("--incremental and --incremental-local are mutually exclusive.");
        }

        if (WarmScenarioNames.RequiresLocalReuse(scenario) && !tscsIncrementalLocal)
        {
            throw new ArgumentException(
                $"--scenario {scenario} requires --incremental-local so tscs exposes real local-reuse telemetry.");
        }

        var tscsPath = ResolveExistingFile(tscsLsp ?? FindDefaultTscsLsp(repoRoot), repoRoot, "tscs-lsp");
        var tsgoPath = ResolveExistingFile(tsgo ?? FindDefaultTsgo(repoRoot), repoRoot, "fixed Go tsgo");
        var defaultGoTree = Path.GetFullPath(Path.Combine(repoRoot, "..", "typescript-go"));
        var goTreePath = ResolveExistingDirectory(goTree ?? defaultGoTree, repoRoot, "fixed Go tree");
        var defaultArtifactRoot = Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "day", "warmLab"));
        var artifactPath = ResolveOutputPath(artifactRoot ?? defaultArtifactRoot, repoRoot);
        return new WarmToolOptions(
            repoRoot,
            tscsPath,
            tsgoPath,
            goTreePath,
            artifactPath,
            runId,
            rounds,
            warmupRounds,
            timeoutMs,
            quiet,
            tscsIncremental,
            tscsIncrementalLocal,
            gcProbe,
            serverOrder,
            scenario);
    }

    private static string ResolveRunId(WarmToolOptions options)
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

    private static PinIdentity VerifyPins(WarmToolOptions options)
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

    private static string ResolveOutputPath(string value, string repoRoot) =>
        Path.IsPathRooted(value)
            ? Path.GetFullPath(value)
            : Path.GetFullPath(Path.Combine(repoRoot, value));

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

    private static JsonObject BuildEnvironment() => new()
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

    private static JsonObject BuildPins(WarmToolOptions options, PinIdentity identity) => new()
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
        ["tscsIncrementalFlag"] = options.TscsIncremental,
        ["tscsIncrementalLocalFlag"] = options.TscsIncrementalLocal,
        ["schemaVersion"] = WarmSummaryBuilder.SchemaVersion,
    };

    private static JsonObject BuildArtifacts(
        string inputsDir,
        string outputsDir,
        string baselinesDir,
        string tscsOutputDir,
        string goBaselineDir,
        string differentialDir,
        string timeoutGuardDir,
        string? coldControlDirectory = null)
    {
        var result = new JsonObject
        {
            ["inputs"] = inputsDir,
            ["outputs"] = outputsDir,
            ["baselines"] = baselinesDir,
            ["fixtureTemplate"] = Path.Combine(inputsDir, "fixture"),
            ["tscsWorkspace"] = Path.Combine(inputsDir, "tscs", "workspace"),
            ["goWorkspace"] = Path.Combine(inputsDir, "go", "workspace"),
            ["tscsOutput"] = tscsOutputDir,
            ["goBaseline"] = goBaselineDir,
            ["differential"] = differentialDir,
            ["timeoutGuard"] = timeoutGuardDir,
        };
        if (coldControlDirectory is not null)
        {
            result["coldControl"] = coldControlDirectory;
        }

        return result;
    }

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
        tscs-lsp-warmlab: long-lived single-process LSP warm-round differential for tscs-lsp and fixed Go tsgo

        Usage:
          tscs-lsp-warmlab [options]
          tscs-lsp-warmlab --self-test
          tscs-lsp-warmlab --self-test --self-test-report <path>

        Options:
          --tscs-lsp <path>       tscs-lsp executable or .dll (default: Release build output)
          --tsgo <path>           pinned Go tsgo executable (default: sibling ../tscs/artifacts/tools)
          --go-tree <path>        pinned Go source checkout (default: sibling ../typescript-go)
          --artifact-root <path>  evidence under artifacts/day, artifacts/night/liveA,
                                  artifacts/night/liveB, artifacts/night/night1,
                                  artifacts/night/night2, or artifacts/night/night3
                                  (default artifacts/day/warmLab)
          --rounds <n>            measured editing rounds per long-lived server process (default: 100)
          --warmup-rounds <n>     unmeasured process rounds before measured rounds (default: 0)
          --timeout-ms <n>        per-operation timeout (default: 15000)
          --incremental           pass --incremental to tscs-lsp for incremental-capable builds
          --tscs-incremental      alias of --incremental
          --incremental-local     pass --incremental-local to tscs-lsp (experimental local reuse)
          --tscs-incremental-local alias of --incremental-local
          --scenario <name>       two-module (default), connected, or components;
                                  connected/components require --incremental-local
          --self-test-report <path> write --self-test JSON under an allowed artifact root
          --gc-probe              run dotnet-gcdump after timing when available (default)
          --no-gc-probe           disable the post-timing GC heap probe
          --server-order <order>  tscs-first or go-first (default: tscs-first)
          --run-id <id>           unique run directory name (default: timestamp + pid)
          --quiet                 suppress per-session console lines
          --help                  show this help
        """);
    }

    private sealed record PinIdentity(
        string GoCommit,
        string GoStatus,
        string TsgoSha256,
        long TsgoBytes,
        string TscsLspSha256,
        long TscsLspBytes);
}
