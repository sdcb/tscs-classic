using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal sealed class WarmLocalReuseRunner
{
    private readonly string _server;
    private readonly LspProcessSpec _processSpec;
    private readonly LspProcessSpec? _coldSpec;
    private readonly WarmScenarioDefinition _scenario;
    private readonly string _workspaceRoot;
    private readonly string _protocolPath;
    private readonly string _stderrPath;
    private readonly string _sessionEvidencePath;
    private readonly string _gcDirectory;
    private readonly string _coldDirectory;
    private readonly WarmToolOptions _options;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<string, SessionDocument> _documents = new(StringComparer.Ordinal);
    private readonly List<WarmStepResult> _openSteps = [];
    private readonly List<WarmRoundResult> _rounds = [];
    private readonly List<WarmTimingSample> _timingSamples = [];
    private readonly List<ResourceSample> _resourceSamples = [];
    private readonly List<WarmColdControlResult> _coldControls = [];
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

    public WarmLocalReuseRunner(
        string server,
        LspProcessSpec processSpec,
        LspProcessSpec? coldSpec,
        WarmScenarioDefinition scenario,
        string workspaceRoot,
        string protocolPath,
        string stderrPath,
        string sessionEvidencePath,
        string gcDirectory,
        string coldDirectory,
        WarmToolOptions options,
        CancellationToken cancellationToken)
    {
        _server = server;
        _processSpec = processSpec;
        _coldSpec = coldSpec;
        _scenario = scenario;
        _workspaceRoot = Path.GetFullPath(workspaceRoot);
        _protocolPath = protocolPath;
        _stderrPath = stderrPath;
        _sessionEvidencePath = sessionEvidencePath;
        _gcDirectory = gcDirectory;
        _coldDirectory = coldDirectory;
        _options = options;
        _cancellationToken = cancellationToken;
    }

    public async Task<WarmSessionResult> RunAsync()
    {
        var result = await RunCoreAsync().ConfigureAwait(false);
        if (string.Equals(_server, "tscs", StringComparison.Ordinal))
        {
            var report = ValidateTelemetry(result);
            result.ScenarioReport = report;
            if (!report.Passed)
            {
                result.Passed = false;
                result.FatalError ??= report.Error ?? "local-reuse scenario validation failed";
            }
        }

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
            Scenario = _scenario.Name,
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
        var projectUri = PathTools.ToFileUri(Path.Combine(_workspaceRoot, _scenario.ProjectKey));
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
                    ["uri"] = projectUri,
                    ["name"] = _scenario.ProjectKey,
                },
            },
            ["capabilities"] = WarmSessionRunner.BuildClientCapabilities(),
        };

        var clock = Stopwatch.StartNew();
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
        var canonical = new JsonObject
        {
            ["positionEncoding"] = positionEncoding ?? string.Empty,
            ["hoverProvider"] = IsProviderEnabled(capabilities?["hoverProvider"]),
            ["definitionProvider"] = IsProviderEnabled(capabilities?["definitionProvider"]),
            ["typeDefinitionProvider"] = IsProviderEnabled(capabilities?["typeDefinitionProvider"]),
            ["referencesProvider"] = IsProviderEnabled(capabilities?["referencesProvider"]),
            ["renameProvider"] = IsProviderEnabled(capabilities?["renameProvider"]),
            ["completionProvider"] = IsProviderEnabled(capabilities?["completionProvider"]),
            ["signatureHelpProvider"] = IsProviderEnabled(capabilities?["signatureHelpProvider"]),
        };
        if (!string.Equals(positionEncoding, "utf-16", StringComparison.Ordinal) || _syncKind != 2)
        {
            throw new InvalidDataException(
                $"local-reuse scenario requires UTF-16 position encoding and textDocumentSyncKind=2; got {canonical.ToJsonString(JsonDefaults.CompactSerializerOptions)} syncKind={_syncKind}");
        }

        await client.SendNotificationAsync("initialized", new JsonObject(), _cancellationToken).ConfigureAwait(false);
        clock.Stop();
        return new WarmColdStartResult
        {
            ProcessSpawnMs = spawnMs,
            InitializeAndInitializedMs = clock.Elapsed.TotalMilliseconds,
            TotalMs = spawnMs + clock.Elapsed.TotalMilliseconds,
            ProcessId = client.ProcessId,
            SyncKind = _syncKind,
            DiagnosticMode = _diagnosticMode,
            ServerCapabilities = _serverCapabilities?.DeepClone() as JsonObject,
            Canonical = canonical,
            ResourceSample = client.SampleResources("cold_start_complete"),
        };
    }

    private async Task OpenAllAsync()
    {
        foreach (var documentKey in _scenario.OpenOrder)
        {
            if (!_scenario.BaselineFiles.TryGetValue(documentKey, out var text))
            {
                throw new InvalidOperationException($"Scenario open order references missing baseline '{documentKey}'.");
            }

            await OpenDocumentAsync(documentKey, text).ConfigureAwait(false);
        }
    }

    private async Task OpenDocumentAsync(string documentKey, string text)
    {
        var client = RequireClient();
        if (_documents.ContainsKey(documentKey))
        {
            throw new InvalidOperationException($"Document '{documentKey}' is already open.");
        }

        var uri = PathTools.ToFileUri(Path.Combine(
            _workspaceRoot,
            documentKey.Replace('/', Path.DirectorySeparatorChar)));
        const int version = 1;
        var document = new SessionDocument(documentKey, _scenario.ProjectKey, uri, version, text);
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
        var writeDuration = Math.Max(0, client.NowMs - actionStart);
        var measured = _options.WarmupRounds == 0;
        var details = new JsonObject
        {
            ["relativePath"] = documentKey,
            ["version"] = version,
            ["syncMode"] = "incremental",
            ["openWriteMs"] = Math.Round(writeDuration, 4),
        };
        var step = await ObserveDiagnosticsAsync(
            $"open.{StepSlug(documentKey)}",
            "document.open",
            afterSequence,
            actionStart,
            dispatch: null,
            expectations: [],
            phase: "first",
            measured: measured,
            processRound: 1,
            extraDetails: details).ConfigureAwait(false);
        step.SubTimings.Insert(0, new WarmSubTiming("document.openWrite", writeDuration));
        RecordStep(_openSteps, step);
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
        string? fatalError = null;
        try
        {
            for (var stepIndex = 0; stepIndex < _scenario.Steps.Count; stepIndex++)
            {
                var definition = _scenario.Steps[stepIndex];
                var step = await RunScenarioStepAsync(
                    steps,
                    roundId,
                    stepIndex,
                    definition,
                    phase,
                    measured,
                    processRound).ConfigureAwait(false);
                EnsurePassed(step);
            }

            var healthStep = await HealthProcessAsync(steps, phase, measured, processRound).ConfigureAwait(false);
            RecordStep(steps, healthStep);
            EnsurePassed(healthStep);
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
            ActiveProjectSequence = [_scenario.ProjectKey],
        };
    }

    private async Task<WarmStepResult> RunScenarioStepAsync(
        List<WarmStepResult> target,
        string roundId,
        int stepIndex,
        WarmScenarioStep definition,
        string phase,
        bool measured,
        int processRound)
    {
        var client = RequireClient();
        var document = RequireDocument(definition.DocumentKey);
        var edit = WarmText.ComputeEdit(document.Text, definition.NewText);
        var utf16Check = BuildUtf16RangeCheck(document.Text, edit.Range, definition.VerifyUtf16Range);
        var nextVersion = document.Version + 1;
        if (_syncKind != 2)
        {
            throw new InvalidOperationException("Local-reuse scenario requires range sync (textDocumentSyncKind=2).");
        }

        var changes = new JsonArray
        {
            new JsonObject
            {
                ["range"] = PathTools.RangeToJson(edit.Range),
                ["text"] = edit.NewText,
            },
        };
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
        document.Text = definition.NewText;
        if (measured)
        {
            _timingSamples.Add(new WarmTimingSample("edit.changeWrite", phase, true, processRound, writeDuration));
        }

        var dispatch = new ChangeDispatch(
            document.Key,
            document.ProjectKey,
            nextVersion,
            "incremental",
            edit.Range,
            edit.NewText,
            afterSequence,
            actionStart,
            writeDuration);
        var details = ChangeDetails(dispatch);
        details["utf16RangeCheck"] = utf16Check;
        details["stepIndex"] = stepIndex;
        var step = await ObserveDiagnosticsAsync(
            definition.Name,
            "edit.diagnostics",
            afterSequence,
            actionStart,
            dispatch,
            definition.Expectations,
            phase,
            measured,
            processRound,
            details).ConfigureAwait(false);
        step.CheckIf(utf16Check["passed"] is JsonValue passedNode &&
            passedNode.TryGetValue<bool>(out var utf16Passed) && utf16Passed,
            $"utf16Range={utf16Check.ToJsonString(JsonDefaults.CompactSerializerOptions)}",
            "UTF-16 range verification failed");

        if (_coldSpec is not null)
        {
            var overlays = _documents.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value.Text,
                StringComparer.Ordinal);
            var coldDirectory = Path.Combine(
                _coldDirectory,
                roundId,
                $"{stepIndex + 1:D2}-{definition.Name}");
            var cold = await WarmColdControl.RunAsync(
                definition.Name,
                processRound,
                _coldSpec,
                _scenario,
                _workspaceRoot,
                overlays,
                step.Canonical is JsonObject canonical
                    ? canonical
                    : throw new InvalidOperationException("Edit step produced no diagnostic canonical object."),
                step.FullCanonical ?? throw new InvalidOperationException("Edit step produced no full diagnostic canonical object."),
                coldDirectory,
                _options,
                _cancellationToken).ConfigureAwait(false);
            _coldControls.Add(cold);
            step.Details!["coldControl"] = cold.ToJson();
            step.CheckIf(
                cold.Passed,
                "coldControl=matched fresh default-mode process on signatures and complete diagnostic fields",
                cold.Error ?? "Cold control failed");
        }

        target.Add(step);
        RecordTimingSamples(step);
        return step;
    }

    private async Task<WarmStepResult> ObserveDiagnosticsAsync(
        string stepName,
        string operation,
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
        var openDocuments = _documents.Values
            .Where(document => string.Equals(document.ProjectKey, _scenario.ProjectKey, StringComparison.Ordinal))
            .OrderBy(static document => document.Key, StringComparer.Ordinal)
            .ToArray();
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
                    var response = await client.RequestResponseAsync(
                        "textDocument/diagnostic",
                        new JsonObject
                        {
                            ["textDocument"] = new JsonObject { ["uri"] = document.Uri },
                        },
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
        var fullCanonical = WarmProtocol.BuildBatchFullCanonical(byPath, openPaths);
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
        return new WarmStepResult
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
            FullCanonical = fullCanonical,
            Raw = raw,
            Details = details,
            SubTimings = subTimings,
        };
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
        return new WarmStepResult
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
            Checks =
            [
                $"pid={pid}",
                $"alive={alive}",
                $"samePid={samePid}",
                $"activeProcesses={sample.ActiveProcesses?.ToString(CultureInfo.InvariantCulture) ?? "<unknown>"}",
            ],
            Canonical = new JsonObject
            {
                ["sameProcess"] = samePid,
                ["processAlive"] = alive,
                ["activeProcessTree"] = singleProcessTree,
            },
            Raw = JsonDefaults.ToNode(sample),
            Details = new JsonObject
            {
                ["processId"] = pid,
                ["activeProcesses"] = sample.ActiveProcesses,
                ["workingSetBytes"] = sample.WorkingSetBytes,
                ["privateMemoryBytes"] = sample.PrivateMemoryBytes,
                ["threadCount"] = sample.ThreadCount,
                ["handleCount"] = sample.HandleCount,
            },
        };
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
            Checks =
            [
                $"exitCode={exit.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>"}",
                $"forcedTreeCleanup={exit.ForcedTreeCleanup}",
            ],
            Canonical = new JsonObject
            {
                ["exited"] = exit.Exited,
                ["exitCode"] = exit.ExitCode,
                ["shutdownTimedOut"] = exit.ShutdownTimedOut,
                ["forcedTreeCleanup"] = exit.ForcedTreeCleanup,
                ["resourceReclaimed"] = exit.ResourceReclaimed,
                ["residualDescendantCount"] = exit.ResidualDescendantPids.Count,
            },
            Raw = JsonDefaults.ToNode(exit),
        };
    }

    private WarmScenarioReport ValidateTelemetry(WarmSessionResult session)
    {
        var errors = new List<string>();
        WarmTelemetryBatch batch;
        try
        {
            batch = WarmTelemetryParser.Parse(File.ReadAllLines(_stderrPath));
        }
        catch (Exception exception)
        {
            batch = new WarmTelemetryBatch();
            errors.Add($"read telemetry: {DescribeException(exception)}");
        }

        errors.AddRange(batch.Errors);
        var baseline = batch.Records.Where(static record =>
            string.Equals(record.Decision, "Baseline", StringComparison.Ordinal)).ToArray();
        var editRecords = batch.Records.Where(static record =>
            !string.Equals(record.Decision, "Baseline", StringComparison.Ordinal)).ToArray();
        if (baseline.Length != _scenario.OpenOrder.Count)
        {
            errors.Add($"baseline telemetry count {baseline.Length} != opened document count {_scenario.OpenOrder.Count}");
        }

        var validations = new List<WarmTelemetryValidation>();
        var baselineExpectation = _scenario.BaselineTelemetryExpectation;
        var openSteps = session.OpenSteps
            .Where(static step => string.Equals(step.Operation, "document.open", StringComparison.Ordinal))
            .ToArray();
        for (var index = 0; index < baseline.Length; index++)
        {
            var openStep = index < openSteps.Length ? openSteps[index] : null;
            var stepName = openStep?.Name ?? $"open.baseline[{index}]";
            var validation = WarmTelemetryValidator.Validate(
                "open",
                1,
                stepName,
                baseline[index],
                baselineExpectation);
            validations.Add(validation);
            if (openStep is not null)
            {
                openStep.Details ??= new JsonObject();
                openStep.Details["localReuseTelemetry"] = baseline[index].ToJson();
                openStep.Details["localReuseValidation"] = validation.ToJson();
                openStep.CheckIf(
                    validation.Passed,
                    validation.Passed ? "localReuseTelemetry=matched" : "localReuseTelemetry=mismatch",
                    validation.Error ?? "Baseline telemetry validation failed");
            }
            else
            {
                errors.Add($"unexpected baseline telemetry record at line {baseline[index].LineNumber}");
            }

            if (!validation.Passed)
            {
                errors.Add($"open/{stepName}: {validation.Error}");
                session.Passed = false;
                session.FatalError ??= validation.Error;
            }
        }

        var editRecordIndex = 0;
        var expectedEditCount = 0;
        foreach (var round in session.Rounds)
        {
            foreach (var step in round.Steps.Where(static step =>
                         string.Equals(step.Operation, "edit.diagnostics", StringComparison.Ordinal)))
            {
                expectedEditCount++;
                if (editRecordIndex >= editRecords.Length)
                {
                    var error = $"missing telemetry for {round.RoundId}/{step.Name}";
                    errors.Add(error);
                    step.CheckIf(false, "localReuseTelemetry=missing", error);
                    round.Passed = false;
                    round.FatalError ??= error;
                    session.Passed = false;
                    session.FatalError ??= error;
                    continue;
                }

                var definition = _scenario.Steps.First(candidate =>
                    string.Equals(candidate.Name, step.Name, StringComparison.Ordinal));
                var record = editRecords[editRecordIndex++];
                var validation = WarmTelemetryValidator.Validate(
                    round.RoundId,
                    round.ProcessRound,
                    step.Name,
                    record,
                    definition.Telemetry);
                validations.Add(validation);
                step.Details ??= new JsonObject();
                step.Details["localReuseTelemetry"] = record.ToJson();
                step.Details["localReuseValidation"] = validation.ToJson();
                step.CheckIf(
                    validation.Passed,
                    validation.Passed ? "localReuseTelemetry=matched" : "localReuseTelemetry=mismatch",
                    validation.Error ?? "Telemetry validation failed");
                if (!validation.Passed)
                {
                    errors.Add($"{round.RoundId}/{step.Name}: {validation.Error}");
                    round.Passed = false;
                    round.FatalError ??= validation.Error;
                    session.Passed = false;
                    session.FatalError ??= validation.Error;
                }
            }
        }

        if (editRecordIndex != editRecords.Length)
        {
            errors.Add($"edit telemetry count {editRecords.Length} != executed edit count {expectedEditCount}");
        }

        var coldFailures = _coldControls.Where(static cold => !cold.Passed).ToArray();
        foreach (var cold in coldFailures)
        {
            errors.Add($"cold control {cold.ProcessRound}/{cold.StepName}: {cold.Error ?? "failed"}");
        }

        if (_coldSpec is not null && _coldControls.Count != expectedEditCount)
        {
            errors.Add($"cold control count {_coldControls.Count} != executed edit count {expectedEditCount}");
        }

        return new WarmScenarioReport
        {
            Scenario = _scenario.Name,
            ProjectKey = _scenario.ProjectKey,
            StderrPath = _stderrPath,
            Telemetry = batch,
            Validations = validations,
            ColdControls = [.. _coldControls],
            Passed = errors.Count == 0,
            Error = errors.Count == 0 ? null : string.Join("; ", errors),
            BaselineLineCount = baseline.Length,
            EditLineCount = editRecords.Length,
        };
    }

    private static JsonObject BuildUtf16RangeCheck(string oldText, LspRange range, bool required)
    {
        var lineStart = 0;
        for (var line = 0; line < range.Start.Line && lineStart < oldText.Length; lineStart++)
        {
            if (oldText[lineStart] == '\n')
            {
                line++;
            }
        }

        var prefixLength = Math.Clamp(range.Start.Character, 0, Math.Max(0, oldText.Length - lineStart));
        var prefix = oldText.Substring(lineStart, prefixLength);
        var unicodeScalarCount = prefix.EnumerateRunes().Count();
        var utf16CodeUnits = prefix.Length;
        var hasAstralPrefix = unicodeScalarCount != utf16CodeUnits;
        var passed = !required || (hasAstralPrefix && utf16CodeUnits > unicodeScalarCount);
        return new JsonObject
        {
            ["required"] = required,
            ["passed"] = passed,
            ["rangeStartLine"] = range.Start.Line,
            ["rangeStartCharacter"] = range.Start.Character,
            ["prefixUtf16CodeUnits"] = utf16CodeUnits,
            ["prefixUnicodeScalars"] = unicodeScalarCount,
            ["hasAstralPrefix"] = hasAstralPrefix,
            ["encoding"] = "utf-16",
        };
    }

    private void RecordStep(List<WarmStepResult> target, WarmStepResult step)
    {
        target.Add(step);
        RecordTimingSamples(step);
    }

    private void RecordTimingSamples(WarmStepResult step)
    {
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

    private static string StepSlug(string documentKey)
    {
        var relative = documentKey.StartsWith("project/", StringComparison.Ordinal)
            ? documentKey["project/".Length..]
            : documentKey;
        return relative.Replace('/', '.');
    }

    private static int ParseSyncKind(JsonNode? syncNode)
    {
        if (JsonDefaults.GetInt(syncNode) is { } numeric)
        {
            return numeric;
        }

        return syncNode is JsonObject options ? JsonDefaults.GetInt(options["change"]) ?? 0 : 0;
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
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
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

internal static class WarmStepResultExtensions
{
    public static void CheckIf(this WarmStepResult step, bool passed, string check, string error)
    {
        step.Checks.Add(check);
        if (passed)
        {
            return;
        }

        step.Passed = false;
        step.Error = step.Error is null ? error : $"{step.Error}; {error}";
    }
}
