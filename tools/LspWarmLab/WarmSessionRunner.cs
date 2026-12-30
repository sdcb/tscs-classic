using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal sealed class WarmSessionRunner
{
    private static readonly string[] CompletionLabels = ["active", "id", "name", "nickname"];

    private readonly string _server;
    private readonly LspProcessSpec _processSpec;
    private readonly WarmFixture _fixture;
    private readonly string _workspaceRoot;
    private readonly string _protocolPath;
    private readonly string _stderrPath;
    private readonly string _sessionEvidencePath;
    private readonly string _gcDirectory;
    private readonly WarmToolOptions _options;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<string, SessionDocument> _documents = new(StringComparer.Ordinal);
    private readonly List<WarmStepResult> _openSteps = [];
    private readonly List<WarmRoundResult> _rounds = [];
    private readonly List<WarmTimingSample> _timingSamples = [];
    private readonly List<ResourceSample> _resourceSamples = [];
    private readonly HashSet<int> _observedPids = [];
    private LspClient? _client;
    private JsonObject? _serverCapabilities;
    private int _syncKind;
    private bool _pullDiagnostics;
    private string _diagnosticMode = "unknown";
    private int _processId;
    private int _healthChecks;
    private int _failedHealthChecks;
    private WarmStepResult? _shutdownStep;
    private WarmGcProbeResult? _gcProbe;
    private ProcessExitRecord? _exit;

    public WarmSessionRunner(
        string server,
        LspProcessSpec processSpec,
        WarmFixture fixture,
        string workspaceRoot,
        string protocolPath,
        string stderrPath,
        string sessionEvidencePath,
        string gcDirectory,
        WarmToolOptions options,
        CancellationToken cancellationToken)
    {
        _server = server;
        _processSpec = processSpec;
        _fixture = fixture;
        _workspaceRoot = Path.GetFullPath(workspaceRoot);
        _protocolPath = protocolPath;
        _stderrPath = stderrPath;
        _sessionEvidencePath = sessionEvidencePath;
        _gcDirectory = gcDirectory;
        _options = options;
        _cancellationToken = cancellationToken;
    }

    public async Task<WarmSessionResult> RunAsync()
    {
        var result = await RunCoreAsync().ConfigureAwait(false);
        WriteJson(_sessionEvidencePath, result.ToJson());
        return result;
    }

    private async Task<WarmSessionResult> RunCoreAsync()
    {
        var spawnClock = Stopwatch.StartNew();
        var spawnMs = 0.0;
        var coldStart = new WarmColdStartResult();
        string? fatalError = null;
        var totalProcessRounds = _options.WarmupRounds + _options.Rounds;
        try
        {
            _client = LspClient.Start(_processSpec, _protocolPath, _stderrPath, _workspaceRoot);
            spawnClock.Stop();
            spawnMs = spawnClock.Elapsed.TotalMilliseconds;
            _processId = _client.ProcessId;
            _observedPids.Add(_processId);
            _timingSamples.Add(new WarmTimingSample("cold.spawn", "coldStart", true, 0, spawnMs));

            coldStart = await InitializeAsync(spawnMs).ConfigureAwait(false);
            _timingSamples.Add(new WarmTimingSample(
                "cold.initialize",
                "coldStart",
                true,
                0,
                coldStart.InitializeAndInitializedMs));
            _resourceSamples.Add(RequireClient().SampleResources("after_initialize"));

            await OpenAllAsync().ConfigureAwait(false);

            for (var processRound = 1; processRound <= totalProcessRounds; processRound++)
            {
                var warmup = processRound <= _options.WarmupRounds;
                var measuredRound = processRound - _options.WarmupRounds;
                var roundId = warmup ? $"warmup-{processRound:D4}" : $"round-{measuredRound:D4}";
                var phase = processRound == 1 ? "first" : "subsequent";
                var round = await RunRoundAsync(processRound, roundId, warmup, phase).ConfigureAwait(false);
                _rounds.Add(round);
                if (!round.Passed)
                {
                    fatalError = round.FatalError ?? $"Round {round.RoundId} failed.";
                    break;
                }
            }

            if (fatalError is null)
            {
                _resourceSamples.Add(RequireClient().SampleResources("after_timing"));
                _gcProbe = await WarmGcProbe.RunAsync(
                    _server,
                    _processId,
                    _gcDirectory,
                    _options.GcProbe,
                    _cancellationToken).ConfigureAwait(false);
                if (_gcProbe.Attempted)
                {
                    _resourceSamples.Add(RequireClient().SampleResources("after_gc_probe"));
                }

                _shutdownStep = await ShutdownAsync().ConfigureAwait(false);
                _timingSamples.Add(new WarmTimingSample(
                    _shutdownStep.Operation,
                    _shutdownStep.Phase,
                    _shutdownStep.Measured,
                    _shutdownStep.ProcessRound,
                    _shutdownStep.DurationMs));
                if (!_shutdownStep.Passed)
                {
                    fatalError = _shutdownStep.Error ?? "Graceful shutdown failed.";
                }
            }

            if (fatalError is not null && _client is not null && _exit is null)
            {
                try
                {
                    _exit = await _client.ForceStopAsync().ConfigureAwait(false);
                }
                catch (Exception cleanupException)
                {
                    fatalError += $"; cleanup failed: {DescribeException(cleanupException)}";
                }
            }
        }
        catch (Exception exception)
        {
            fatalError = DescribeException(exception);
            if (coldStart.ProcessId is null && _client is not null)
            {
                coldStart = new WarmColdStartResult
                {
                    ProcessSpawnMs = spawnMs,
                    InitializeAndInitializedMs = 0,
                    TotalMs = spawnMs,
                    ProcessId = _client.ProcessId,
                    SyncKind = _syncKind == 0 ? null : _syncKind,
                    DiagnosticMode = _diagnosticMode == "unknown" ? null : _diagnosticMode,
                    ServerCapabilities = _serverCapabilities?.DeepClone() as JsonObject,
                };
            }

            if (_client is not null && _exit is null)
            {
                try
                {
                    _exit = await _client.ForceStopAsync().ConfigureAwait(false);
                }
                catch (Exception cleanupException)
                {
                    fatalError += $"; cleanup failed: {DescribeException(cleanupException)}";
                }
            }
        }

        CounterSnapshot counters = new();
        if (_client is not null)
        {
            try
            {
                await _client.CompleteEvidenceAsync().ConfigureAwait(false);
                counters = _client.GetCounters();
            }
            catch (Exception exception)
            {
                fatalError ??= $"Evidence finalization failed: {DescribeException(exception)}";
            }

            try
            {
                await _client.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                fatalError ??= $"Client disposal failed: {DescribeException(exception)}";
            }
        }

        var normalExit = _exit is
        {
            Exited: true,
            ExitCode: 0,
            ShutdownTimedOut: false,
            ForcedTreeCleanup: false,
            ResourceReclaimed: true,
            ResidualDescendantPids.Count: 0,
        };
        var sameProcess = _observedPids.Count == 1 &&
            _observedPids.Contains(_processId) &&
            _failedHealthChecks == 0;
        var expectedRoundsComplete = _rounds.Count == totalProcessRounds;
        var stepsPassed = _openSteps.All(static step => step.Passed) &&
            _rounds.All(static round => round.Passed) &&
            _shutdownStep is { Passed: true };
        var passed = fatalError is null &&
            expectedRoundsComplete &&
            stepsPassed &&
            sameProcess &&
            _healthChecks == _rounds.Count &&
            normalExit;

        return new WarmSessionResult
        {
            Server = _server,
            WorkspacePath = _workspaceRoot,
            ProtocolPath = _protocolPath,
            StderrPath = _stderrPath,
            SessionEvidencePath = _sessionEvidencePath,
            ColdStart = coldStart,
            OpenSteps = _openSteps,
            Rounds = _rounds,
            ShutdownStep = _shutdownStep,
            ResourceSamples = _resourceSamples,
            TimingSamples = _timingSamples,
            Counters = counters,
            GcProbe = _gcProbe,
            Exit = _exit,
            ProcessId = _processId,
            GuardKind = _exit?.GuardKind ?? string.Empty,
            SyncKind = _syncKind,
            DiagnosticMode = _diagnosticMode,
            ProcessRoundsExecuted = _rounds.Count,
            MeasuredRoundsExecuted = _rounds.Count(static round => !round.Warmup),
            HealthChecks = _healthChecks,
            FailedHealthChecks = _failedHealthChecks,
            SameProcessForAllRounds = sameProcess,
            Passed = passed,
            FatalError = fatalError,
        };
    }

    private async Task<WarmColdStartResult> InitializeAsync(double spawnMs)
    {
        var client = RequireClient();
        var workspaceUri = PathTools.ToFileUri(_workspaceRoot);
        var projectAUri = PathTools.ToFileUri(Path.Combine(_workspaceRoot, WarmFixture.ProjectA));
        var projectBUri = PathTools.ToFileUri(Path.Combine(_workspaceRoot, WarmFixture.ProjectB));
        var parameters = new JsonObject
        {
            ["processId"] = Environment.ProcessId,
            ["clientInfo"] = new JsonObject
            {
                ["name"] = "tscs-lsp-warmlab",
                ["version"] = "1.0.0",
            },
            ["rootUri"] = workspaceUri,
            ["rootPath"] = _workspaceRoot,
            ["workspaceFolders"] = new JsonArray
            {
                new JsonObject
                {
                    ["uri"] = projectAUri,
                    ["name"] = WarmFixture.ProjectA,
                },
                new JsonObject
                {
                    ["uri"] = projectBUri,
                    ["name"] = WarmFixture.ProjectB,
                },
            },
            ["capabilities"] = BuildClientCapabilities(),
        };

        var initializeClock = Stopwatch.StartNew();
        var response = await client.RequestResponseAsync(
            "initialize",
            parameters,
            Timeout,
            _cancellationToken).ConfigureAwait(false);
        if (response.Error is not null || !response.HasResult || response.Result is not JsonObject)
        {
            throw new InvalidDataException(
                $"initialize failed: {(response.Error is null ? "missing result object" : $"{response.Error.Code} {response.Error.Message}")}");
        }

        var capabilities = response.Result["capabilities"] as JsonObject;
        _serverCapabilities = capabilities is null ? null : (JsonObject)capabilities.DeepClone();
        var positionEncoding = capabilities is null
            ? null
            : JsonDefaults.GetString(capabilities["positionEncoding"]) is { Length: > 0 } encoding
                ? encoding
                : "utf-16";
        _syncKind = ParseSyncKind(capabilities?["textDocumentSync"]);
        _pullDiagnostics = capabilities?["diagnosticProvider"] is not null;
        _diagnosticMode = _pullDiagnostics ? "pull" : "push";
        var hover = IsProviderEnabled(capabilities?["hoverProvider"]);
        var definition = IsProviderEnabled(capabilities?["definitionProvider"]);
        var typeDefinition = IsProviderEnabled(capabilities?["typeDefinitionProvider"]);
        var references = IsProviderEnabled(capabilities?["referencesProvider"]);
        var rename = IsProviderEnabled(capabilities?["renameProvider"]);
        var completion = IsProviderEnabled(capabilities?["completionProvider"]);
        var signatureHelp = IsProviderEnabled(capabilities?["signatureHelpProvider"]);
        var canonical = new JsonObject
        {
            ["positionEncoding"] = positionEncoding ?? string.Empty,
            ["hoverProvider"] = hover,
            ["definitionProvider"] = definition,
            ["typeDefinitionProvider"] = typeDefinition,
            ["referencesProvider"] = references,
            ["renameProvider"] = rename,
            ["completionProvider"] = completion,
            ["signatureHelpProvider"] = signatureHelp,
        };
        var passed = positionEncoding == "utf-16" &&
            _syncKind is 1 or 2 &&
            hover && definition && typeDefinition && references && rename && completion && signatureHelp;
        if (!passed)
        {
            throw new InvalidDataException($"LSP capability validation failed: {canonical.ToJsonString(JsonDefaults.CompactSerializerOptions)}");
        }

        await client.SendNotificationAsync("initialized", new JsonObject(), _cancellationToken).ConfigureAwait(false);
        initializeClock.Stop();
        var initializeMs = initializeClock.Elapsed.TotalMilliseconds;
        var resource = client.SampleResources("cold_start_complete");
        return new WarmColdStartResult
        {
            ProcessSpawnMs = spawnMs,
            InitializeAndInitializedMs = initializeMs,
            TotalMs = spawnMs + initializeMs,
            ProcessId = client.ProcessId,
            SyncKind = _syncKind,
            DiagnosticMode = _diagnosticMode,
            ServerCapabilities = _serverCapabilities?.DeepClone() as JsonObject,
            Canonical = canonical,
            ResourceSample = resource,
        };
    }

    private async Task OpenAllAsync()
    {
        await OpenDocumentAsync(WarmFixture.ModelA, WarmFixture.ProjectA, _fixture.ModelABase).ConfigureAwait(false);
        await OpenDocumentAsync(WarmFixture.MainA, WarmFixture.ProjectA, _fixture.MainABase).ConfigureAwait(false);
        await OpenDocumentAsync(WarmFixture.CatalogB, WarmFixture.ProjectB, _fixture.CatalogBBase).ConfigureAwait(false);
        await OpenDocumentAsync(WarmFixture.AppB, WarmFixture.ProjectB, _fixture.AppBBase).ConfigureAwait(false);
    }

    private async Task OpenDocumentAsync(string documentKey, string projectKey, string text)
    {
        var client = RequireClient();
        if (_documents.ContainsKey(documentKey))
        {
            throw new InvalidOperationException($"Document '{documentKey}' is already open.");
        }

        var uri = PathTools.ToFileUri(Path.Combine(_workspaceRoot, documentKey.Replace('/', Path.DirectorySeparatorChar)));
        var version = 1;
        var document = new SessionDocument(documentKey, projectKey, uri, version, text);
        _documents.Add(documentKey, document);
        var afterSequence = client.LastNotificationSequence;
        var actionStart = client.NowMs;
        var parameters = new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = uri,
                ["languageId"] = "typescript",
                ["version"] = version,
                ["text"] = text,
            },
        };
        await client.SendNotificationAsync("textDocument/didOpen", parameters, _cancellationToken).ConfigureAwait(false);
        var writeDuration = client.NowMs - actionStart;
        var measured = _options.WarmupRounds == 0;
        var details = new JsonObject
        {
            ["relativePath"] = documentKey,
            ["version"] = version,
            ["openWriteMs"] = Math.Round(writeDuration, 4),
            ["syncMode"] = _syncKind == 2 ? "incremental" : "full",
        };
        var step = await ObserveDiagnosticsAsync(
            _openSteps,
            $"open.{StepSlug(documentKey)}",
            "document.open",
            projectKey,
            afterSequence,
            actionStart,
            dispatch: null,
            expectations: [],
            phase: "first",
            measured: measured,
            processRound: 1,
            extraDetails: details).ConfigureAwait(false);
        step.SubTimings.Insert(0, new WarmSubTiming("document.openWrite", writeDuration));
        if (measured)
        {
            _timingSamples.Add(new WarmTimingSample("document.openWrite", "first", true, 1, writeDuration));
        }

        EnsurePassed(step);
    }

    private async Task<WarmRoundResult> RunRoundAsync(int processRound, string roundId, bool warmup, string phase)
    {
        var roundClock = Stopwatch.StartNew();
        var measured = !warmup;
        var steps = new List<WarmStepResult>();
        var projectSequence = new List<string> { WarmFixture.ProjectA, WarmFixture.ProjectB, WarmFixture.ProjectA };
        string? fatalError = null;
        try
        {
            await ChangeAndObserveAsync(
                steps,
                "diagnostics.project-a.cross-error",
                WarmFixture.ModelA,
                _fixture.ModelAMutated,
                [new ExpectedDiagnosticRule(WarmFixture.MainA, "2741", 1)],
                phase,
                measured,
                processRound).ConfigureAwait(false);

            var definitionStep = await DefinitionQueryAsync(steps, phase, measured, processRound).ConfigureAwait(false);
            EnsurePassed(definitionStep);

            await ChangeAndObserveAsync(
                steps,
                "diagnostics.project-a.main-fix",
                WarmFixture.MainA,
                _fixture.MainAFixed,
                [],
                phase,
                measured,
                processRound).ConfigureAwait(false);

            var signatureAStep = await SignatureQueryAsync(
                steps,
                "query.signatureHelp.project-a",
                WarmFixture.MainA,
                _fixture.SignatureAPosition,
                "formatAccount",
                ["account", "separator"],
                phase,
                measured,
                processRound).ConfigureAwait(false);
            EnsurePassed(signatureAStep);

            var probeDispatch = await SendChangeAsync(
                WarmFixture.MainA,
                _fixture.MainACompletionProbe,
                phase,
                measured,
                processRound).ConfigureAwait(false);
            var completionStep = await CompletionQueryAsync(steps, phase, measured, processRound).ConfigureAwait(false);
            EnsurePassed(completionStep);
            var probeDiagnosticsStep = await ObserveDiagnosticsAsync(
                steps,
                "diagnostics.project-a.completion-probe",
                "diagnostics.transition",
                WarmFixture.ProjectA,
                probeDispatch.AfterSequence,
                probeDispatch.ActionStartMs,
                probeDispatch,
                [new ExpectedDiagnosticRule(WarmFixture.MainA, null, 1)],
                phase,
                measured: false,
                processRound,
                extraDetails: ChangeDetails(probeDispatch)).ConfigureAwait(false);
            EnsurePassed(probeDiagnosticsStep);

            await ChangeAndObserveAsync(
                steps,
                "diagnostics.project-a.probe-restored",
                WarmFixture.MainA,
                _fixture.MainAFixed,
                [],
                phase,
                measured,
                processRound).ConfigureAwait(false);

            await ChangeAndObserveAsync(
                steps,
                "diagnostics.project-a.model-restored",
                WarmFixture.ModelA,
                _fixture.ModelABase,
                [new ExpectedDiagnosticRule(WarmFixture.MainA, "2353", 1)],
                phase,
                measured,
                processRound).ConfigureAwait(false);

            await ChangeAndObserveAsync(
                steps,
                "diagnostics.project-a.clean",
                WarmFixture.MainA,
                _fixture.MainABase,
                [],
                phase,
                measured,
                processRound).ConfigureAwait(false);

            await ChangeAndObserveAsync(
                steps,
                "diagnostics.project-b.cross-error",
                WarmFixture.CatalogB,
                _fixture.CatalogBMutated,
                [new ExpectedDiagnosticRule(WarmFixture.AppB, "2741", 1)],
                phase,
                measured,
                processRound).ConfigureAwait(false);

            await ChangeAndObserveAsync(
                steps,
                "diagnostics.project-b.app-fix",
                WarmFixture.AppB,
                _fixture.AppBFixed,
                [],
                phase,
                measured,
                processRound).ConfigureAwait(false);

            var signatureBStep = await SignatureQueryAsync(
                steps,
                "query.signatureHelp.project-b",
                WarmFixture.AppB,
                _fixture.SignatureBPosition,
                "formatEntry",
                ["entry", "tag"],
                phase,
                measured,
                processRound).ConfigureAwait(false);
            EnsurePassed(signatureBStep);

            await ChangeAndObserveAsync(
                steps,
                "diagnostics.project-b.catalog-restored",
                WarmFixture.CatalogB,
                _fixture.CatalogBBase,
                [new ExpectedDiagnosticRule(WarmFixture.AppB, "2353", 1)],
                phase,
                measured,
                processRound).ConfigureAwait(false);

            await ChangeAndObserveAsync(
                steps,
                "diagnostics.project-b.clean",
                WarmFixture.AppB,
                _fixture.AppBBase,
                [],
                phase,
                measured,
                processRound).ConfigureAwait(false);

            var healthStep = await HealthProcessAsync(steps, phase, measured, processRound).ConfigureAwait(false);
            EnsurePassed(healthStep);

            var healthHoverStep = await HoverQueryAsync(steps, phase, measured, processRound).ConfigureAwait(false);
            EnsurePassed(healthHoverStep);
        }
        catch (Exception exception)
        {
            fatalError = DescribeException(exception);
        }

        var sample = RequireClient().SampleResources($"after_round_{processRound:D4}");
        _resourceSamples.Add(sample);
        roundClock.Stop();
        var canonical = new JsonObject();
        foreach (var step in steps)
        {
            if (step.Canonical is not null && !canonical.ContainsKey(step.Name))
            {
                canonical[step.Name] = step.Canonical.DeepClone();
            }
        }

        var passed = fatalError is null && steps.All(static step => step.Passed);
        return new WarmRoundResult
        {
            RoundId = roundId,
            ProcessRound = processRound,
            Warmup = warmup,
            Phase = phase,
            Passed = passed,
            FatalError = fatalError,
            DurationMs = roundClock.Elapsed.TotalMilliseconds,
            Steps = steps,
            Canonical = canonical,
            ResourceSamples = [sample],
            ActiveProjectSequence = projectSequence,
        };
    }

    private async Task<WarmStepResult> ChangeAndObserveAsync(
        List<WarmStepResult> target,
        string stepName,
        string documentKey,
        string newText,
        IReadOnlyList<ExpectedDiagnosticRule> expectations,
        string phase,
        bool measured,
        int processRound)
    {
        var dispatch = await SendChangeAsync(documentKey, newText, phase, measured, processRound).ConfigureAwait(false);
        var step = await ObserveDiagnosticsAsync(
            target,
            stepName,
            "edit.diagnostics",
            RequireDocument(documentKey).ProjectKey,
            dispatch.AfterSequence,
            dispatch.ActionStartMs,
            dispatch,
            expectations,
            phase,
            measured,
            processRound,
            extraDetails: ChangeDetails(dispatch)).ConfigureAwait(false);
        EnsurePassed(step);
        return step;
    }

    private async Task<ChangeDispatch> SendChangeAsync(
        string documentKey,
        string newText,
        string phase,
        bool measured,
        int processRound)
    {
        var client = RequireClient();
        var document = RequireDocument(documentKey);
        var edit = WarmText.ComputeEdit(document.Text, newText);
        var nextVersion = document.Version + 1;
        var changes = new JsonArray();
        string syncMode;
        if (_syncKind == 2)
        {
            syncMode = "incremental";
            changes.Add(new JsonObject
            {
                ["range"] = PathTools.RangeToJson(edit.Range),
                ["text"] = edit.NewText,
            });
        }
        else
        {
            syncMode = "full";
            changes.Add(new JsonObject
            {
                ["text"] = newText,
            });
        }

        var parameters = new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = document.Uri,
                ["version"] = nextVersion,
            },
            ["contentChanges"] = changes,
        };
        var afterSequence = client.LastNotificationSequence;
        var actionStart = client.NowMs;
        await client.SendNotificationAsync("textDocument/didChange", parameters, _cancellationToken).ConfigureAwait(false);
        var writeDuration = Math.Max(0, client.NowMs - actionStart);
        document.Version = nextVersion;
        document.Text = newText;
        if (measured)
        {
            _timingSamples.Add(new WarmTimingSample("edit.changeWrite", phase, true, processRound, writeDuration));
        }

        return new ChangeDispatch(
            documentKey,
            document.ProjectKey,
            nextVersion,
            syncMode,
            edit.Range,
            edit.NewText,
            afterSequence,
            actionStart,
            writeDuration);
    }

    private async Task<WarmStepResult> ObserveDiagnosticsAsync(
        List<WarmStepResult> target,
        string stepName,
        string operation,
        string projectKey,
        long afterSequence,
        double actionStartMs,
        ChangeDispatch? dispatch,
        IReadOnlyList<ExpectedDiagnosticRule> expectations,
        string phase,
        bool measured,
        int processRound,
        JsonObject? extraDetails)
    {
        var client = RequireClient();
        var openDocuments = OpenDocuments(projectKey).OrderBy(static document => document.Key, StringComparer.Ordinal).ToArray();
        var byPath = new Dictionary<string, List<WarmDiagnosticRecord>>(StringComparer.Ordinal);
        var rawObservations = new JsonArray();
        var errors = new List<string>();
        var subTimings = new List<WarmSubTiming>();
        var requestLatencies = new List<double>();
        foreach (var document in openDocuments)
        {
            if (_pullDiagnostics)
            {
                try
                {
                    var parameters = new JsonObject
                    {
                        ["textDocument"] = new JsonObject { ["uri"] = document.Uri },
                    };
                    var response = await client.RequestResponseAsync(
                        "textDocument/diagnostic",
                        parameters,
                        Timeout,
                        _cancellationToken).ConfigureAwait(false);
                    requestLatencies.Add(response.LatencyMs);
                    var endToEnd = Math.Max(0, client.NowMs - actionStartMs);
                    subTimings.Add(new WarmSubTiming("diagnostics.observe", endToEnd));
                    subTimings.Add(new WarmSubTiming("diagnostics.pullRequest", response.LatencyMs));
                    var observation = new JsonObject
                    {
                        ["path"] = document.Key,
                        ["uri"] = document.Uri,
                        ["version"] = document.Version,
                        ["mode"] = "pull",
                        ["endToEndMs"] = Math.Round(endToEnd, 4),
                        ["requestLatencyMs"] = Math.Round(response.LatencyMs, 4),
                    };
                    if (response.Error is not null)
                    {
                        errors.Add($"{document.Key}: pull diagnostic error {response.Error.Code}: {response.Error.Message}");
                        observation["error"] = JsonDefaults.ToNode(response.Error);
                        rawObservations.Add(observation);
                        continue;
                    }

                    var validation = DiagnosticCorrelation.ValidatePullReport(response.Result);
                    observation["result"] = response.Result?.DeepClone();
                    if (!validation.Valid || validation.Items is null)
                    {
                        errors.Add($"{document.Key}: {validation.Error}");
                        rawObservations.Add(observation);
                        continue;
                    }

                    byPath[document.Key] = WarmProtocol.ParseDiagnostics(validation.Items, document.Uri, _workspaceRoot);
                    observation["kind"] = JsonDefaults.GetString(response.Result?["kind"]);
                    observation["resultId"] = response.Result?["resultId"]?.DeepClone();
                    rawObservations.Add(observation);
                }
                catch (Exception exception)
                {
                    errors.Add($"{document.Key}: {DescribeException(exception)}");
                    rawObservations.Add(new JsonObject
                    {
                        ["path"] = document.Key,
                        ["mode"] = "pull",
                        ["exception"] = DescribeException(exception),
                    });
                    break;
                }
            }
            else
            {
                try
                {
                    var push = await client.WaitForPublishDiagnosticsAsync(
                        document.Uri,
                        document.Version,
                        afterSequence,
                        actionStartMs,
                        Timeout,
                        _cancellationToken).ConfigureAwait(false);
                    var receivedVersion = JsonDefaults.GetInt(push.Parameters["version"]);
                    if (!DiagnosticCorrelation.IsFreshPush(
                        push.Sequence,
                        receivedVersion,
                        document.Version,
                        afterSequence))
                    {
                        errors.Add($"{document.Key}: stale push sequence={push.Sequence}, version={receivedVersion?.ToString(CultureInfo.InvariantCulture) ?? "<none>"}, expected version={document.Version}, barrier={afterSequence}");
                        continue;
                    }

                    var endToEnd = Math.Max(0, push.ReceivedAtMs - actionStartMs);
                    subTimings.Add(new WarmSubTiming("diagnostics.observe", endToEnd));
                    byPath[document.Key] = WarmProtocol.ParseDiagnostics(
                        push.Parameters["diagnostics"],
                        document.Uri,
                        _workspaceRoot);
                    rawObservations.Add(new JsonObject
                    {
                        ["path"] = document.Key,
                        ["uri"] = document.Uri,
                        ["version"] = receivedVersion,
                        ["mode"] = "push",
                        ["sequence"] = push.Sequence,
                        ["receivedAtMs"] = Math.Round(push.ReceivedAtMs, 4),
                        ["endToEndMs"] = Math.Round(endToEnd, 4),
                        ["notification"] = push.Parameters.DeepClone(),
                    });
                }
                catch (Exception exception)
                {
                    errors.Add($"{document.Key}: {DescribeException(exception)}");
                    rawObservations.Add(new JsonObject
                    {
                        ["path"] = document.Key,
                        ["mode"] = "push",
                        ["expectedVersion"] = document.Version,
                        ["afterSequence"] = afterSequence,
                        ["exception"] = DescribeException(exception),
                    });
                    break;
                }
            }
        }

        var openPaths = openDocuments.Select(static document => document.Key).ToArray();
        var canonical = WarmProtocol.BuildBatchCanonical(byPath, openPaths);
        var evaluation = WarmProtocol.EvaluateDiagnostics(byPath, openPaths, expectations);
        var totalDuration = Math.Max(0, client.NowMs - actionStartMs);
        var details = extraDetails?.DeepClone() as JsonObject ?? new JsonObject();
        details["diagnosticMode"] = _diagnosticMode;
        details["syncKind"] = _syncKind;
        details["afterSequence"] = afterSequence;
        details["observedPaths"] = new JsonArray(openPaths.Select(static path => (JsonNode?)JsonValue.Create(path)).ToArray());
        details["diagnosticCount"] = byPath.Values.Sum(static list => list.Count);
        if (dispatch is not null)
        {
            details["syncMode"] = dispatch.SyncMode;
            details["changedVersion"] = dispatch.Version;
            details["editRange"] = PathTools.RangeToJson(dispatch.EditRange);
            details["editText"] = dispatch.EditText;
        }

        var raw = new JsonObject
        {
            ["mode"] = _diagnosticMode,
            ["afterSequence"] = afterSequence,
            ["observationStartMs"] = Math.Round(actionStartMs, 4),
            ["observations"] = rawObservations,
        };
        if (errors.Count > 0)
        {
            raw["errors"] = new JsonArray(errors.Select(static error => (JsonNode?)JsonValue.Create(error)).ToArray());
        }

        var errorText = errors.Count > 0 ? string.Join("; ", errors) : evaluation.Error;
        var step = new WarmStepResult
        {
            Name = stepName,
            Operation = operation,
            Category = "diagnostics",
            Phase = phase,
            ProcessRound = processRound,
            Measured = measured,
            DurationMs = totalDuration,
            RequestLatencyMs = requestLatencies.Count > 0 ? requestLatencies.Max() : null,
            Passed = errors.Count == 0 && evaluation.Passed,
            Error = errorText,
            Checks = evaluation.Checks,
            Canonical = canonical,
            Raw = raw,
            Details = details,
            SubTimings = subTimings,
        };
        RecordStep(target, step);
        return step;
    }

    private async Task<WarmStepResult> CompletionQueryAsync(
        List<WarmStepResult> target,
        string phase,
        bool measured,
        int processRound)
    {
        const string stepName = "query.completion.project-a";
        const string operation = "query.completion";
        var client = RequireClient();
        var document = RequireDocument(WarmFixture.MainA);
        var start = client.NowMs;
        try
        {
            var response = await client.RequestResponseAsync(
                "textDocument/completion",
                PositionParameters(document.Uri, _fixture.CompletionProbePosition),
                Timeout,
                _cancellationToken).ConfigureAwait(false);
            var duration = Math.Max(0, client.NowMs - start);
            if (response.Error is not null)
            {
                return RecordFailedQuery(
                    target,
                    stepName,
                    operation,
                    phase,
                    measured,
                    processRound,
                    duration,
                    response.LatencyMs,
                    $"completion failed with {response.Error.Code}: {response.Error.Message}",
                    JsonDefaults.ToNode(response.Error),
                    new JsonObject { ["errorCode"] = response.Error.Code });
            }

            var canonical = WarmProtocol.ParseCompletion(response.Result, CompletionLabels, _fixture.CompletionProbePosition);
            var missing = canonical["missingLabels"] as JsonArray;
            var unexpected = canonical["unexpectedLabels"] as JsonArray;
            var items = canonical["items"] as JsonArray;
            var itemCount = JsonDefaults.GetInt(canonical["itemCount"]) ?? -1;
            var isIncomplete = canonical["isIncomplete"] is JsonValue incompleteValue &&
                incompleteValue.TryGetValue<bool>(out var incomplete) && incomplete;
            var editTextsOk = items is not null && items.Count == CompletionLabels.Length && items.All(node =>
                node is JsonObject item &&
                string.Equals(
                    JsonDefaults.GetString(item["editText"]),
                    JsonDefaults.GetString(item["label"]),
                    StringComparison.Ordinal));
            var passed = !isIncomplete &&
                itemCount == CompletionLabels.Length &&
                missing is { Count: 0 } &&
                unexpected is { Count: 0 } &&
                editTextsOk;
            var checks = new List<string>
            {
                $"itemCount={itemCount}",
                $"missingLabels={(missing is null ? -1 : missing.Count)}",
                $"unexpectedLabels={(unexpected is null ? -1 : unexpected.Count)}",
                $"editTextsMatchLabels={editTextsOk}",
                $"isIncomplete={isIncomplete}",
            };
            var step = new WarmStepResult
            {
                Name = stepName,
                Operation = operation,
                Category = "query",
                Phase = phase,
                ProcessRound = processRound,
                Measured = measured,
                DurationMs = duration,
                RequestLatencyMs = response.LatencyMs,
                Passed = passed,
                Error = passed ? null : "Completion did not match the expected unsaved dependency members.",
                Checks = checks,
                Canonical = canonical,
                Raw = response.Result?.DeepClone(),
                Details = new JsonObject
                {
                    ["method"] = "textDocument/completion",
                    ["position"] = PathTools.PositionToJson(_fixture.CompletionProbePosition),
                    ["expectedLabels"] = new JsonArray(CompletionLabels.Select(static label => (JsonNode?)JsonValue.Create(label)).ToArray()),
                },
            };
            RecordStep(target, step);
            return step;
        }
        catch (Exception exception)
        {
            return RecordFailedQuery(
                target,
                stepName,
                operation,
                phase,
                measured,
                processRound,
                Math.Max(0, client.NowMs - start),
                null,
                DescribeException(exception),
                null,
                new JsonObject { ["exception"] = DescribeException(exception) });
        }
    }

    private async Task<WarmStepResult> SignatureQueryAsync(
        List<WarmStepResult> target,
        string stepName,
        string documentKey,
        LspPosition position,
        string expectedName,
        IReadOnlyList<string> expectedParameterNames,
        string phase,
        bool measured,
        int processRound)
    {
        const string operation = "query.signatureHelp";
        var client = RequireClient();
        var document = RequireDocument(documentKey);
        var parameters = PositionParameters(document.Uri, position);
        var start = client.NowMs;
        try
        {
            var response = await client.RequestResponseAsync(
                "textDocument/signatureHelp",
                parameters,
                Timeout,
                _cancellationToken).ConfigureAwait(false);
            var duration = Math.Max(0, client.NowMs - start);
            if (response.Error is not null)
            {
                return RecordFailedQuery(
                    target,
                    stepName,
                    operation,
                    phase,
                    measured,
                    processRound,
                    duration,
                    response.LatencyMs,
                    $"signatureHelp failed with {response.Error.Code}: {response.Error.Message}",
                    JsonDefaults.ToNode(response.Error),
                    new JsonObject { ["errorCode"] = response.Error.Code });
            }

            var canonical = WarmProtocol.ParseSignatureHelp(response.Result);
            var present = canonical["present"] is JsonValue presentValue &&
                presentValue.TryGetValue<bool>(out var isPresent) && isPresent;
            var activeParameter = JsonDefaults.GetInt(canonical["activeParameter"]);
            var signatures = canonical["signatures"] as JsonArray;
            var matchingSignature = signatures?.OfType<JsonObject>().FirstOrDefault(signature =>
                string.Equals(JsonDefaults.GetString(signature["name"]), expectedName, StringComparison.Ordinal));
            var parameterNames = matchingSignature?["parameterNames"] is JsonArray parameterNamesArray
                ? parameterNamesArray.Select(JsonDefaults.GetString).ToArray()
                : [];
            var parameterCount = matchingSignature?["parameterCount"] is JsonValue countValue &&
                countValue.TryGetValue<int>(out var count)
                ? count
                : -1;
            var parameterNamesMatch = parameterNames.SequenceEqual(expectedParameterNames, StringComparer.Ordinal);
            var passed = present && activeParameter == 1 && matchingSignature is not null &&
                parameterCount == expectedParameterNames.Count && parameterNamesMatch;
            var checks = new List<string>
            {
                $"present={present}",
                $"activeParameter={activeParameter?.ToString(CultureInfo.InvariantCulture) ?? "<missing>"}",
                matchingSignature is null ? $"missing expected signature '{expectedName}'" : $"signature name '{expectedName}' matched",
                $"parameterNamesMatch={parameterNamesMatch}",
                $"parameterCount={parameterCount}",
            };
            var step = new WarmStepResult
            {
                Name = stepName,
                Operation = operation,
                Category = "query",
                Phase = phase,
                ProcessRound = processRound,
                Measured = measured,
                DurationMs = duration,
                RequestLatencyMs = response.LatencyMs,
                Passed = passed,
                Error = passed ? null : "signatureHelp did not match the unsaved dependency signature.",
                Checks = checks,
                Canonical = canonical,
                Raw = response.Result?.DeepClone(),
                Details = new JsonObject
                {
                    ["method"] = "textDocument/signatureHelp",
                    ["document"] = documentKey,
                    ["position"] = PathTools.PositionToJson(position),
                    ["expectedName"] = expectedName,
                    ["expectedParameterNames"] = new JsonArray(expectedParameterNames.Select(static name => (JsonNode?)JsonValue.Create(name)).ToArray()),
                },
            };
            RecordStep(target, step);
            return step;
        }
        catch (Exception exception)
        {
            return RecordFailedQuery(
                target,
                stepName,
                operation,
                phase,
                measured,
                processRound,
                Math.Max(0, client.NowMs - start),
                null,
                DescribeException(exception),
                null,
                new JsonObject { ["exception"] = DescribeException(exception) });
        }
    }

    private async Task<WarmStepResult> DefinitionQueryAsync(
        List<WarmStepResult> target,
        string phase,
        bool measured,
        int processRound)
    {
        const string stepName = "query.definition.project-a.fallback";
        const string operation = "query.definition";
        var client = RequireClient();
        var document = RequireDocument(WarmFixture.MainA);
        var start = client.NowMs;
        try
        {
            var response = await client.RequestResponseAsync(
                "textDocument/definition",
                PositionParameters(document.Uri, _fixture.DefinitionFallbackPosition),
                Timeout,
                _cancellationToken).ConfigureAwait(false);
            var duration = Math.Max(0, client.NowMs - start);
            if (response.Error is not null)
            {
                return RecordFailedQuery(
                    target,
                    stepName,
                    operation,
                    phase,
                    measured,
                    processRound,
                    duration,
                    response.LatencyMs,
                    $"definition failed with {response.Error.Code}: {response.Error.Message}",
                    JsonDefaults.ToNode(response.Error),
                    new JsonObject { ["errorCode"] = response.Error.Code });
            }

            var locations = WarmProtocol.ParseLocations(response.Result, _workspaceRoot);
            var expected = new[] { _fixture.ExpectedDefinitionFallback };
            var passed = locations.Count == 1 && locations[0] == expected[0];
            var checks = new List<string>
            {
                $"locations={locations.Count}",
                passed ? "unsaved dependency declaration matched" : "definition location mismatch",
            };
            var step = new WarmStepResult
            {
                Name = stepName,
                Operation = operation,
                Category = "query",
                Phase = phase,
                ProcessRound = processRound,
                Measured = measured,
                DurationMs = duration,
                RequestLatencyMs = response.LatencyMs,
                Passed = passed,
                Error = passed ? null : "Definition did not resolve to the unsaved declaration.",
                Checks = checks,
                Canonical = JsonDefaults.ToNode(locations),
                Raw = response.Result?.DeepClone(),
                Details = new JsonObject
                {
                    ["method"] = "textDocument/definition",
                    ["position"] = PathTools.PositionToJson(_fixture.DefinitionFallbackPosition),
                },
            };
            RecordStep(target, step);
            return step;
        }
        catch (Exception exception)
        {
            return RecordFailedQuery(
                target,
                stepName,
                operation,
                phase,
                measured,
                processRound,
                Math.Max(0, client.NowMs - start),
                null,
                DescribeException(exception),
                null,
                new JsonObject { ["exception"] = DescribeException(exception) });
        }
    }

    private async Task<WarmStepResult> HoverQueryAsync(
        List<WarmStepResult> target,
        string phase,
        bool measured,
        int processRound)
    {
        const string stepName = "health.hover.project-a";
        const string operation = "query.hover";
        var client = RequireClient();
        var document = RequireDocument(WarmFixture.MainA);
        var start = client.NowMs;
        try
        {
            var response = await client.RequestResponseAsync(
                "textDocument/hover",
                PositionParameters(document.Uri, _fixture.HoverFallbackPosition),
                Timeout,
                _cancellationToken).ConfigureAwait(false);
            var duration = Math.Max(0, client.NowMs - start);
            if (response.Error is not null)
            {
                return RecordFailedQuery(
                    target,
                    stepName,
                    operation,
                    phase,
                    measured,
                    processRound,
                    duration,
                    response.LatencyMs,
                    $"hover failed with {response.Error.Code}: {response.Error.Message}",
                    JsonDefaults.ToNode(response.Error),
                    new JsonObject { ["errorCode"] = response.Error.Code });
            }

            var parsed = WarmProtocol.ParseHover(response.Result);
            var present = parsed["present"] is JsonValue presentValue &&
                presentValue.TryGetValue<bool>(out var isPresent) && isPresent;
            var hoverRange = parsed["range"] is null ? null : PathTools.ParseRange(parsed["range"]);
            var hoverText = JsonDefaults.GetString(parsed["text"]);
            var textOk = hoverText.Contains("fallbackAccount", StringComparison.Ordinal) &&
                hoverText.Contains("Account", StringComparison.Ordinal);
            var passed = present && hoverRange == _fixture.HoverFallbackRange && textOk;
            var checks = new List<string>
            {
                $"present={present}",
                present ? "hover present" : "hover missing",
                hoverRange == _fixture.HoverFallbackRange ? "hover range matched" : "hover range mismatch",
                textOk ? "hover text contains fallbackAccount and Account" : "hover text missing expected symbols",
            };
            var step = new WarmStepResult
            {
                Name = stepName,
                Operation = operation,
                Category = "health",
                Phase = phase,
                ProcessRound = processRound,
                Measured = measured,
                DurationMs = duration,
                RequestLatencyMs = response.LatencyMs,
                Passed = passed,
                Error = passed ? null : "Health hover did not return the expected unsaved-dependency symbol.",
                Checks = checks,
                Canonical = parsed["canonical"]?.DeepClone(),
                Raw = response.Result?.DeepClone(),
                Details = new JsonObject
                {
                    ["method"] = "textDocument/hover",
                    ["position"] = PathTools.PositionToJson(_fixture.HoverFallbackPosition),
                    ["hoverText"] = hoverText,
                },
            };
            RecordStep(target, step);
            return step;
        }
        catch (Exception exception)
        {
            return RecordFailedQuery(
                target,
                stepName,
                operation,
                phase,
                measured,
                processRound,
                Math.Max(0, client.NowMs - start),
                null,
                DescribeException(exception),
                null,
                new JsonObject { ["exception"] = DescribeException(exception) });
        }
    }

    private async Task<WarmStepResult> HealthProcessAsync(
        List<WarmStepResult> target,
        string phase,
        bool measured,
        int processRound)
    {
        var clock = Stopwatch.StartNew();
        var client = RequireClient();
        var pid = client.ProcessId;
        var alive = false;
        try
        {
            using var live = Process.GetProcessById(pid);
            live.Refresh();
            alive = !live.HasExited;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            alive = false;
        }

        var sample = client.SampleResources($"health_round_{processRound:D4}");
        _healthChecks++;
        if (alive)
        {
            _observedPids.Add(pid);
        }

        var samePid = alive && pid == _processId;
        var singleProcessTree = sample.ActiveProcesses is null or >= 1;
        var passed = samePid && singleProcessTree && sample.WorkingSetBytes.HasValue;
        if (!passed)
        {
            _failedHealthChecks++;
        }

        clock.Stop();
        var canonical = new JsonObject
        {
            ["sameProcess"] = samePid,
            ["processAlive"] = alive,
            ["activeProcessTree"] = singleProcessTree,
        };
        var details = new JsonObject
        {
            ["processId"] = pid,
            ["activeProcesses"] = sample.ActiveProcesses,
            ["workingSetBytes"] = sample.WorkingSetBytes,
            ["privateMemoryBytes"] = sample.PrivateMemoryBytes,
            ["threadCount"] = sample.ThreadCount,
            ["handleCount"] = sample.HandleCount,
        };
        var checks = new List<string>
        {
            $"pid={pid}",
            $"alive={alive}",
            $"samePid={samePid}",
            $"activeProcesses={sample.ActiveProcesses?.ToString(CultureInfo.InvariantCulture) ?? "<unknown>"}",
        };
        var step = new WarmStepResult
        {
            Name = "health.process",
            Operation = "health.process",
            Category = "health",
            Phase = phase,
            ProcessRound = processRound,
            Measured = measured,
            DurationMs = clock.Elapsed.TotalMilliseconds,
            Passed = passed,
            Error = passed ? null : "Server process health check failed.",
            Checks = checks,
            Canonical = canonical,
            Raw = JsonDefaults.ToNode(sample),
            Details = details,
        };
        RecordStep(target, step);
        return step;
    }

    private async Task<WarmStepResult> ShutdownAsync()
    {
        var client = RequireClient();
        var start = client.NowMs;
        var exit = await client.ShutdownAsync(Timeout, _cancellationToken).ConfigureAwait(false);
        _exit = exit;
        var duration = Math.Max(0, client.NowMs - start);
        var passed = exit is
        {
            Exited: true,
            ExitCode: 0,
            ShutdownTimedOut: false,
            ForcedTreeCleanup: false,
            ResourceReclaimed: true,
            ResidualDescendantPids.Count: 0,
        };
        var canonical = new JsonObject
        {
            ["exited"] = exit.Exited,
            ["exitCode"] = exit.ExitCode,
            ["shutdownTimedOut"] = exit.ShutdownTimedOut,
            ["forcedTreeCleanup"] = exit.ForcedTreeCleanup,
            ["resourceReclaimed"] = exit.ResourceReclaimed,
            ["residualDescendantCount"] = exit.ResidualDescendantPids.Count,
        };
        return new WarmStepResult
        {
            Name = "lifecycle.shutdown",
            Operation = "lifecycle.shutdown",
            Category = "lifecycle",
            Phase = "final",
            ProcessRound = _rounds.Count,
            Measured = true,
            DurationMs = duration,
            RequestLatencyMs = client.LastShutdownRequestLatencyMs,
            Passed = passed,
            Error = passed ? null : "Graceful shutdown or process-tree reclamation failed.",
            Checks = [$"exitCode={exit.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>"}", $"forcedTreeCleanup={exit.ForcedTreeCleanup}"],
            Canonical = canonical,
            Raw = JsonDefaults.ToNode(exit),
        };
    }

    private WarmStepResult RecordFailedQuery(
        List<WarmStepResult> target,
        string stepName,
        string operation,
        string phase,
        bool measured,
        int processRound,
        double duration,
        double? requestLatency,
        string error,
        JsonNode? raw,
        JsonObject details)
    {
        var step = new WarmStepResult
        {
            Name = stepName,
            Operation = operation,
            Category = "query",
            Phase = phase,
            ProcessRound = processRound,
            Measured = measured,
            DurationMs = duration,
            RequestLatencyMs = requestLatency,
            Passed = false,
            Error = error,
            Checks = [$"error={error}"],
            Canonical = new JsonObject { ["error"] = error },
            Raw = raw,
            Details = details,
        };
        RecordStep(target, step);
        return step;
    }

    private void RecordStep(List<WarmStepResult> target, WarmStepResult step)
    {
        target.Add(step);
        if (!step.Measured)
        {
            return;
        }

        _timingSamples.Add(new WarmTimingSample(
            step.Operation,
            step.Phase,
            true,
            step.ProcessRound,
            step.DurationMs));
        foreach (var timing in step.SubTimings)
        {
            _timingSamples.Add(new WarmTimingSample(
                timing.Operation,
                step.Phase,
                true,
                step.ProcessRound,
                timing.DurationMs));
        }
    }

    private static JsonObject ChangeDetails(ChangeDispatch dispatch) => new()
    {
        ["syncMode"] = dispatch.SyncMode,
        ["changedVersion"] = dispatch.Version,
        ["changedDocument"] = dispatch.DocumentKey,
        ["editRange"] = PathTools.RangeToJson(dispatch.EditRange),
        ["editText"] = dispatch.EditText,
        ["changeWriteMs"] = Math.Round(dispatch.WriteDurationMs, 4),
    };

    private IEnumerable<SessionDocument> OpenDocuments(string projectKey) =>
        _documents.Values.Where(document => string.Equals(document.ProjectKey, projectKey, StringComparison.Ordinal));

    private static string StepSlug(string documentKey) => documentKey switch
    {
        WarmFixture.ModelA => "project-a.model",
        WarmFixture.MainA => "project-a.main",
        WarmFixture.CatalogB => "project-b.catalog",
        WarmFixture.AppB => "project-b.app",
        _ => documentKey.Replace('/', '.'),
    };

    private static JsonObject PositionParameters(string uri, LspPosition position) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = PathTools.PositionToJson(position),
    };

    internal static JsonObject BuildClientCapabilities() => new()
    {
        ["general"] = new JsonObject
        {
            ["positionEncodings"] = new JsonArray("utf-16"),
        },
        ["workspace"] = new JsonObject
        {
            ["workspaceFolders"] = true,
            ["configuration"] = true,
            ["didChangeWatchedFiles"] = new JsonObject
            {
                ["dynamicRegistration"] = true,
            },
            ["workspaceEdit"] = new JsonObject
            {
                ["documentChanges"] = false,
                ["resourceOperations"] = new JsonArray(),
            },
        },
        ["textDocument"] = new JsonObject
        {
            ["synchronization"] = new JsonObject
            {
                ["dynamicRegistration"] = false,
                ["didSave"] = false,
            },
            ["publishDiagnostics"] = new JsonObject
            {
                ["relatedInformation"] = false,
                ["versionSupport"] = true,
            },
            ["hover"] = new JsonObject
            {
                ["contentFormat"] = new JsonArray("markdown", "plaintext"),
            },
            ["definition"] = new JsonObject
            {
                ["linkSupport"] = false,
            },
            ["typeDefinition"] = new JsonObject
            {
                ["linkSupport"] = false,
            },
            ["references"] = new JsonObject(),
            ["rename"] = new JsonObject
            {
                ["prepareSupport"] = false,
            },
            ["completion"] = new JsonObject
            {
                ["dynamicRegistration"] = false,
                ["completionItem"] = new JsonObject
                {
                    ["snippetSupport"] = false,
                    ["commitCharactersSupport"] = false,
                    ["documentationFormat"] = new JsonArray("plaintext"),
                    ["labelDetailsSupport"] = false,
                },
            },
            ["signatureHelp"] = new JsonObject
            {
                ["dynamicRegistration"] = false,
                ["signatureInformation"] = new JsonObject
                {
                    ["documentationFormat"] = new JsonArray("plaintext"),
                    ["parameterInformation"] = new JsonObject
                    {
                        ["labelOffsetSupport"] = false,
                    },
                },
            },
            ["diagnostic"] = new JsonObject
            {
                ["dynamicRegistration"] = false,
                ["relatedDocumentSupport"] = false,
            },
        },
    };

    private static int ParseSyncKind(JsonNode? syncNode)
    {
        if (JsonDefaults.GetInt(syncNode) is { } numeric)
        {
            return numeric;
        }

        if (syncNode is JsonObject options)
        {
            return JsonDefaults.GetInt(options["change"]) ?? 0;
        }

        return 0;
    }

    private static bool IsProviderEnabled(JsonNode? provider)
    {
        if (provider is null)
        {
            return false;
        }

        if (provider is JsonValue value && value.TryGetValue<bool>(out var enabled))
        {
            return enabled;
        }

        return provider is JsonObject;
    }

    private static void EnsurePassed(WarmStepResult step)
    {
        if (!step.Passed)
        {
            throw new InvalidDataException($"{step.Name} failed: {step.Error ?? "unknown error"}");
        }
    }

    private LspClient RequireClient() => _client ?? throw new InvalidOperationException("LSP client has not started.");

    private SessionDocument RequireDocument(string key) =>
        _documents.TryGetValue(key, out var document)
            ? document
            : throw new InvalidOperationException($"Document '{key}' is not open.");

    private TimeSpan Timeout => TimeSpan.FromMilliseconds(_options.TimeoutMs);

    private static string DescribeException(Exception exception) => $"{exception.GetType().Name}: {exception.Message}";

    private static void WriteJson(string path, JsonNode node)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(
            path,
            node.ToJsonString(JsonDefaults.SerializerOptions) + "\n",
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private sealed class SessionDocument
    {
        public SessionDocument(string key, string projectKey, string uri, int version, string text)
        {
            Key = key;
            ProjectKey = projectKey;
            Uri = uri;
            Version = version;
            Text = text;
        }

        public string Key { get; }
        public string ProjectKey { get; }
        public string Uri { get; }
        public int Version { get; set; }
        public string Text { get; set; }
    }

    private sealed record ChangeDispatch(
        string DocumentKey,
        string ProjectKey,
        int Version,
        string SyncMode,
        LspRange EditRange,
        string EditText,
        long AfterSequence,
        double ActionStartMs,
        double WriteDurationMs);
}
