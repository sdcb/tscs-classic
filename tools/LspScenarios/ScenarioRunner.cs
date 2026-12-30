using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace TypeScriptCS.LspScenarios;

internal sealed class StepResult
{
    public required string Name { get; init; }
    public required string Category { get; init; }
    public string? LatencyKey { get; init; }
    public double DurationMs { get; init; }
    public double? LatencySampleMs { get; init; }
    public bool Passed { get; init; }
    public List<string> Checks { get; init; } = [];
    public string? Error { get; init; }
    public JsonNode? Canonical { get; init; }
    public JsonNode? Raw { get; init; }
    public JsonObject? Details { get; init; }

    public JsonObject ToJson()
    {
        var checks = new JsonArray();
        foreach (var check in Checks)
        {
            checks.Add(check);
        }

        return new JsonObject
        {
            ["name"] = Name,
            ["category"] = Category,
            ["latencyKey"] = LatencyKey,
            ["durationMs"] = Math.Round(DurationMs, 4),
            ["latencySampleMs"] = LatencySampleMs.HasValue ? Math.Round(LatencySampleMs.Value, 4) : null,
            ["passed"] = Passed,
            ["checks"] = checks,
            ["error"] = Error,
            ["canonical"] = Canonical?.DeepClone(),
            ["raw"] = Raw?.DeepClone(),
            ["details"] = Details?.DeepClone(),
        };
    }
}

internal sealed class ServerJourneyResult
{
    public static readonly string[] CanonicalStepOrder =
    [
        "initialize",
        "diagnostics.open.model",
        "diagnostics.open.main",
        "edit.local.error",
        "edit.local.fix",
        "edit.cross.model",
        "edit.cross.main.error",
        "edit.cross.main.fix",
        "query.hover",
        "query.definition",
        "query.typeDefinition",
        "query.references",
        "query.rename",
        "rapid.input",
        "query.afterRapid",
        "edit.closeProbe",
        "close.document",
        "close.reopen",
        "query.afterReopen",
        "cancel.request",
        "cancel.restore",
        "shutdown",
    ];

    public required string Server { get; init; }
    public required string IterationId { get; init; }
    public required string WorkspacePath { get; init; }
    public required string ProtocolPath { get; init; }
    public required string StderrPath { get; init; }
    public int? ProcessId { get; init; }
    public int? SyncKind { get; init; }
    public string? DiagnosticMode { get; init; }
    public JsonObject? ServerCapabilities { get; init; }
    public double DurationMs { get; init; }
    public bool Passed { get; init; }
    public string? FatalError { get; init; }
    public List<StepResult> Steps { get; init; } = [];
    public List<ResourceSample> ResourceSamples { get; init; } = [];
    public ProcessExitRecord? Exit { get; init; }
    public CounterSnapshot Counters { get; init; } = new();
    public Dictionary<string, List<double>> LatencySamples { get; init; } = new(StringComparer.Ordinal);
    public JsonObject CanonicalSnapshot { get; init; } = new();

    public static JsonObject BuildCanonicalSnapshot(IReadOnlyList<StepResult> steps, string? fatalError)
    {
        var snapshot = new JsonObject();
        foreach (var name in CanonicalStepOrder)
        {
            var step = steps.LastOrDefault(candidate => candidate.Name == name);
            if (step?.Canonical is not null)
            {
                snapshot[name] = step.Canonical.DeepClone();
            }
            else
            {
                snapshot[name] = new JsonObject
                {
                    ["missing"] = true,
                    ["error"] = step?.Error ?? fatalError,
                };
            }
        }

        return snapshot;
    }

    public JsonObject ToJson()
    {
        var steps = new JsonArray();
        foreach (var step in Steps)
        {
            steps.Add(step.ToJson());
        }

        var samples = new JsonArray();
        foreach (var sample in ResourceSamples)
        {
            samples.Add(JsonDefaults.ToNode(sample));
        }

        var latency = new JsonObject();
        foreach (var pair in LatencySamples.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            var values = new JsonArray();
            foreach (var value in pair.Value)
            {
                values.Add(Math.Round(value, 4));
            }

            latency[pair.Key] = values;
        }

        return new JsonObject
        {
            ["server"] = Server,
            ["iterationId"] = IterationId,
            ["workspacePath"] = WorkspacePath,
            ["protocolPath"] = ProtocolPath,
            ["stderrPath"] = StderrPath,
            ["processId"] = ProcessId,
            ["syncKind"] = SyncKind,
            ["diagnosticMode"] = DiagnosticMode,
            ["serverCapabilities"] = ServerCapabilities?.DeepClone(),
            ["durationMs"] = Math.Round(DurationMs, 4),
            ["passed"] = Passed,
            ["fatalError"] = FatalError,
            ["steps"] = steps,
            ["resourceSamples"] = samples,
            ["exit"] = Exit is null ? null : JsonDefaults.ToNode(Exit),
            ["counters"] = JsonDefaults.ToNode(Counters),
            ["latencySamples"] = latency,
            ["canonical"] = CanonicalSnapshot.DeepClone(),
        };
    }
}

internal sealed record OpenDocumentState(string RelativePath, string Uri, int Version, string Text);

internal sealed record ChangeDispatch(
    TextEditSpec Edit,
    int Version,
    long AfterSequence,
    double ActionStartMs,
    string SyncMode);

internal sealed record DiagnosticObservation(
    List<DiagnosticRecord> Diagnostics,
    JsonNode? Raw,
    double LatencyMs);

internal sealed class ScenarioRunner
{
    private readonly string _server;
    private readonly LspProcessSpec _processSpec;
    private readonly FixtureBundle _fixture;
    private readonly string _workspaceRoot;
    private readonly string _protocolPath;
    private readonly string _stderrPath;
    private readonly string _iterationId;
    private readonly ToolOptions _options;
    private readonly CancellationToken _cancellationToken;
    private readonly List<StepResult> _steps = [];
    private readonly List<ResourceSample> _resourceSamples = [];
    private readonly Dictionary<string, List<double>> _latencySamples = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OpenDocumentState> _documents = new(StringComparer.Ordinal);
    private LspClient? _client;
    private JsonObject? _serverCapabilities;
    private int _syncKind;
    private bool _pullDiagnostics;
    private string _diagnosticMode = "unknown";
    private ProcessExitRecord? _exit;

    public ScenarioRunner(
        string server,
        LspProcessSpec processSpec,
        FixtureBundle fixture,
        string workspaceRoot,
        string protocolPath,
        string stderrPath,
        string iterationId,
        ToolOptions options,
        CancellationToken cancellationToken)
    {
        _server = server;
        _processSpec = processSpec;
        _fixture = fixture;
        _workspaceRoot = Path.GetFullPath(workspaceRoot);
        _protocolPath = protocolPath;
        _stderrPath = stderrPath;
        _iterationId = iterationId;
        _options = options;
        _cancellationToken = cancellationToken;
    }

    public async Task<ServerJourneyResult> RunAsync()
    {
        var totalClock = Stopwatch.StartNew();
        string? fatalError = null;
        try
        {
            _client = LspClient.Start(_processSpec, _protocolPath, _stderrPath, _workspaceRoot);
            await InitializeAsync().ConfigureAwait(false);
            await RunJourneyAsync().ConfigureAwait(false);
            await ShutdownStepAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            fatalError = DescribeException(exception);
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
        Dictionary<string, List<double>> requestLatencies = new(StringComparer.Ordinal);
        ProcessExitRecord? exit = _exit;
        int? processId = _client?.ProcessId;
        if (_client is not null)
        {
            try
            {
                await _client.CompleteEvidenceAsync().ConfigureAwait(false);
                counters = _client.GetCounters();
                requestLatencies = _client.GetRequestLatencies();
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

        foreach (var pair in requestLatencies)
        {
            AddLatencySamples($"request.{pair.Key}", pair.Value);
        }

        totalClock.Stop();
        AddLatency("total.journey", totalClock.Elapsed.TotalMilliseconds);

        var canonical = ServerJourneyResult.BuildCanonicalSnapshot(_steps, fatalError);
        var hasAllCanonical = ServerJourneyResult.CanonicalStepOrder.All(
            name => _steps.Any(step => step.Name == name && step.Canonical is not null));
        var normalExit = exit is
        {
            Exited: true,
            ExitCode: 0,
            ShutdownTimedOut: false,
            ForcedTreeCleanup: false,
            ResourceReclaimed: true,
        };
        var passed = fatalError is null &&
            hasAllCanonical &&
            _steps.All(static step => step.Passed) &&
            normalExit;

        return new ServerJourneyResult
        {
            Server = _server,
            IterationId = _iterationId,
            WorkspacePath = _workspaceRoot,
            ProtocolPath = _protocolPath,
            StderrPath = _stderrPath,
            ProcessId = processId,
            SyncKind = _syncKind == 0 ? null : _syncKind,
            DiagnosticMode = _diagnosticMode,
            ServerCapabilities = _serverCapabilities,
            DurationMs = totalClock.Elapsed.TotalMilliseconds,
            Passed = passed,
            FatalError = fatalError,
            Steps = _steps,
            ResourceSamples = _resourceSamples,
            Exit = exit,
            Counters = counters,
            LatencySamples = _latencySamples,
            CanonicalSnapshot = canonical,
        };
    }

    private async Task InitializeAsync()
    {
        var client = RequireClient();
        var rootUri = PathTools.ToFileUri(_workspaceRoot);
        var parameters = new JsonObject
        {
            ["processId"] = Environment.ProcessId,
            ["clientInfo"] = new JsonObject
            {
                ["name"] = "tscs-lsp-scenarios",
                ["version"] = "1.0.0",
            },
            ["rootUri"] = rootUri,
            ["rootPath"] = _workspaceRoot,
            ["workspaceFolders"] = new JsonArray
            {
                new JsonObject
                {
                    ["uri"] = rootUri,
                    ["name"] = "lsp-scenarios",
                },
            },
            ["capabilities"] = BuildClientCapabilities(),
        };

        var start = client.NowMs;
        var response = await client.RequestResponseAsync(
            "initialize",
            parameters,
            Timeout,
            _cancellationToken).ConfigureAwait(false);
        var duration = client.NowMs - start;
        var checks = new List<string>();
        var passed = response.Error is null && response.HasResult && response.Result is JsonObject;
        checks.Add(passed ? "initialize returned a result object" : "initialize response missing result object");

        var capabilities = response.Result?["capabilities"] as JsonObject;
        _serverCapabilities = capabilities is null ? null : (JsonObject)capabilities.DeepClone();
        var positionEncoding = capabilities is null
            ? null
            : JsonDefaults.GetString(capabilities["positionEncoding"]).Length > 0
                ? JsonDefaults.GetString(capabilities["positionEncoding"])
                : "utf-16";
        _syncKind = ParseSyncKind(capabilities?["textDocumentSync"]);
        _pullDiagnostics = capabilities?["diagnosticProvider"] is not null;
        _diagnosticMode = _pullDiagnostics ? "pull" : "push";

        var hover = IsProviderEnabled(capabilities?["hoverProvider"]);
        var definition = IsProviderEnabled(capabilities?["definitionProvider"]);
        var typeDefinition = IsProviderEnabled(capabilities?["typeDefinitionProvider"]);
        var references = IsProviderEnabled(capabilities?["referencesProvider"]);
        var rename = IsProviderEnabled(capabilities?["renameProvider"]);
        passed &= positionEncoding == "utf-16" &&
            _syncKind is 1 or 2 &&
            hover && definition && typeDefinition && references && rename;
        checks.Add($"positionEncoding={positionEncoding ?? "<missing>"}");
        checks.Add($"textDocumentSyncKind={_syncKind}");
        checks.Add($"diagnosticMode={_diagnosticMode}");
        checks.Add($"providers hover={hover} definition={definition} typeDefinition={typeDefinition} references={references} rename={rename}");

        var canonical = new JsonObject
        {
            ["positionEncoding"] = positionEncoding ?? string.Empty,
            ["hoverProvider"] = hover,
            ["definitionProvider"] = definition,
            ["typeDefinitionProvider"] = typeDefinition,
            ["referencesProvider"] = references,
            ["renameProvider"] = rename,
        };
        var details = new JsonObject
        {
            ["serverInfo"] = response.Result?["serverInfo"]?.DeepClone(),
            ["syncKind"] = _syncKind,
            ["diagnosticMode"] = _diagnosticMode,
            ["diagnosticProviderCapability"] = capabilities?["diagnosticProvider"]?.DeepClone(),
        };
        AddStep(
            "initialize",
            "handshake",
            "initialize",
            duration,
            response.LatencyMs,
            passed,
            checks,
            response.Error?.Message,
            canonical,
            response.Result?.DeepClone(),
            details);

        if (!passed)
        {
            throw new InvalidDataException("LSP initialize capability validation failed.");
        }

        await client.SendNotificationAsync("initialized", new JsonObject(), _cancellationToken).ConfigureAwait(false);
        _resourceSamples.Add(client.SampleResources("after_initialize"));
    }

    private async Task RunJourneyAsync()
    {
        var client = RequireClient();
        var modelUri = PathTools.ToFileUri(Path.Combine(_workspaceRoot, FixtureBundle.ModelRelativePath));
        var mainUri = PathTools.ToFileUri(Path.Combine(_workspaceRoot, FixtureBundle.MainRelativePath));

        await OpenDocumentAsync(
            FixtureBundle.ModelRelativePath,
            modelUri,
            _fixture.BaseModel,
            "diagnostics.open.model",
            expected: null,
            expectClean: true).ConfigureAwait(false);
        _resourceSamples.Add(client.SampleResources("after_open_model"));

        await OpenDocumentAsync(
            FixtureBundle.MainRelativePath,
            mainUri,
            _fixture.BaseMain,
            "diagnostics.open.main",
            expected: null,
            expectClean: true).ConfigureAwait(false);
        _resourceSamples.Add(client.SampleResources("after_open_main"));

        await ChangeAndObserveAsync(
            FixtureBundle.ModelRelativePath,
            _fixture.LocalBadModel,
            "edit.local.error",
            _fixture.LocalBadExpectation,
            expectClean: false).ConfigureAwait(false);
        await ChangeAndObserveAsync(
            FixtureBundle.ModelRelativePath,
            _fixture.BaseModel,
            "edit.local.fix",
            expected: null,
            expectClean: true).ConfigureAwait(false);

        var crossDispatch = await SendDidChangeAsync(FixtureBundle.ModelRelativePath, _fixture.ApiModel).ConfigureAwait(false);
        await ObserveDiagnosticsStepAsync(
            "edit.cross.model",
            modelUri,
            crossDispatch.Version,
            crossDispatch.AfterSequence,
            crossDispatch.ActionStartMs,
            expected: null,
            expectClean: true).ConfigureAwait(false);
        await ObserveDiagnosticsStepAsync(
            "edit.cross.main.error",
            mainUri,
            RequireDocument(FixtureBundle.MainRelativePath).Version,
            crossDispatch.AfterSequence,
            crossDispatch.ActionStartMs,
            _fixture.CrossFileExpectation,
            expectClean: false).ConfigureAwait(false);
        await ChangeAndObserveAsync(
            FixtureBundle.MainRelativePath,
            _fixture.ApiFixedMain,
            "edit.cross.main.fix",
            expected: null,
            expectClean: true).ConfigureAwait(false);
        _resourceSamples.Add(client.SampleResources("after_cross_file"));

        await HoverQueryAsync(mainUri).ConfigureAwait(false);
        await DefinitionQueryAsync(mainUri, "query.definition", "query.definition").ConfigureAwait(false);
        await TypeDefinitionQueryAsync(mainUri).ConfigureAwait(false);
        await ReferencesQueryAsync(mainUri).ConfigureAwait(false);
        await RenameQueryAsync(mainUri).ConfigureAwait(false);
        _resourceSamples.Add(client.SampleResources("after_queries"));

        var rapidStartSequence = client.LastNotificationSequence;
        var rapidText = _fixture.ApiFixedMain;
        double lastRapidStart = client.NowMs;
        var rapidVersion = RequireDocument(FixtureBundle.MainRelativePath).Version;
        for (var index = 0; index < _fixture.RapidCharsText.Length; index++)
        {
            var inserted = _fixture.RapidCharsText[index];
            rapidText = rapidText.Insert(_fixture.RapidInsertOffset + index, inserted.ToString());
            var dispatch = await SendDidChangeAsync(FixtureBundle.MainRelativePath, rapidText).ConfigureAwait(false);
            lastRapidStart = dispatch.ActionStartMs;
            rapidVersion = dispatch.Version;
        }

        await ObserveDiagnosticsStepAsync(
            "rapid.input",
            mainUri,
            rapidVersion,
            rapidStartSequence,
            lastRapidStart,
            expected: null,
            expectClean: true).ConfigureAwait(false);
        await DefinitionQueryAsync(mainUri, "query.afterRapid", "query.definition").ConfigureAwait(false);
        _resourceSamples.Add(client.SampleResources("after_rapid"));

        await ChangeAndObserveAsync(
            FixtureBundle.MainRelativePath,
            _fixture.CloseProbeMain,
            "edit.closeProbe",
            _fixture.CloseProbeExpectation,
            expectClean: false).ConfigureAwait(false);

        var versionBeforeClose = RequireDocument(FixtureBundle.MainRelativePath).Version;
        await CloseDocumentAsync(FixtureBundle.MainRelativePath).ConfigureAwait(false);
        await OpenDocumentAsync(
            FixtureBundle.MainRelativePath,
            mainUri,
            _fixture.ApiFixedMain,
            "close.reopen",
            expected: null,
            expectClean: true,
            versionOverride: versionBeforeClose + 1).ConfigureAwait(false);
        await DefinitionQueryAsync(mainUri, "query.afterReopen", "query.definition").ConfigureAwait(false);
        _resourceSamples.Add(client.SampleResources("after_close_reopen"));

        var heavyText = _fixture.BuildCancelHeavyMain(_options.CancelFillerLines);
        var heavyDispatch = await SendDidChangeAsync(FixtureBundle.MainRelativePath, heavyText).ConfigureAwait(false);
        await CancelReferencesAsync(mainUri, heavyDispatch.Version).ConfigureAwait(false);
        await ChangeAndObserveAsync(
            FixtureBundle.MainRelativePath,
            _fixture.ApiFixedMain,
            "cancel.restore",
            expected: null,
            expectClean: true).ConfigureAwait(false);
        _resourceSamples.Add(client.SampleResources("after_cancel"));
    }

    private async Task ShutdownStepAsync()
    {
        var client = RequireClient();
        _resourceSamples.Add(client.SampleResources("before_shutdown"));
        var start = client.NowMs;
        _exit = await client.ShutdownAsync(Timeout, _cancellationToken).ConfigureAwait(false);
        var duration = client.NowMs - start;
        var checks = new List<string>
        {
            $"exited={_exit.Exited}",
            $"exitCode={_exit.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>"}",
            $"shutdownTimedOut={_exit.ShutdownTimedOut}",
            $"forcedTreeCleanup={_exit.ForcedTreeCleanup}",
            $"resourceReclaimed={_exit.ResourceReclaimed}",
            $"activeProcesses={_exit.ActiveProcesses?.ToString(CultureInfo.InvariantCulture) ?? "not-applicable"}",
            $"guard={_exit.GuardKind}",
        };
        var passed = _exit is
        {
            Exited: true,
            ExitCode: 0,
            ShutdownTimedOut: false,
            ForcedTreeCleanup: false,
            ResourceReclaimed: true,
        };
        var canonical = new JsonObject
        {
            ["exitCode"] = _exit.ExitCode,
        };
        var details = new JsonObject
        {
            ["shutdownRequestLatencyMs"] = client.LastShutdownRequestLatencyMs,
            ["guard"] = _exit.GuardKind,
            ["activeProcesses"] = _exit.ActiveProcesses,
        };
        AddStep(
            "shutdown",
            "lifecycle",
            "shutdown",
            duration,
            client.LastShutdownRequestLatencyMs ?? duration,
            passed,
            checks,
            passed ? null : "Graceful shutdown or resource reclamation failed.",
            canonical,
            JsonDefaults.ToNode(_exit),
            details);
    }

    private async Task<DiagnosticObservation> OpenDocumentAsync(
        string relativePath,
        string uri,
        string text,
        string stepName,
        ExpectedDiagnostic? expected,
        bool expectClean,
        int? versionOverride = null)
    {
        var client = RequireClient();
        if (_documents.ContainsKey(relativePath))
        {
            throw new InvalidOperationException($"Document '{relativePath}' is already open.");
        }

        var version = versionOverride ?? 1;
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
        _documents[relativePath] = new OpenDocumentState(relativePath, uri, version, text);
        return await ObserveDiagnosticsStepAsync(
            stepName,
            uri,
            version,
            afterSequence,
            actionStart,
            expected,
            expectClean).ConfigureAwait(false);
    }

    private async Task<DiagnosticObservation> ChangeAndObserveAsync(
        string relativePath,
        string newText,
        string stepName,
        ExpectedDiagnostic? expected,
        bool expectClean)
    {
        var dispatch = await SendDidChangeAsync(relativePath, newText).ConfigureAwait(false);
        return await ObserveDiagnosticsStepAsync(
            stepName,
            RequireDocument(relativePath).Uri,
            dispatch.Version,
            dispatch.AfterSequence,
            dispatch.ActionStartMs,
            expected,
            expectClean).ConfigureAwait(false);
    }

    private async Task<ChangeDispatch> SendDidChangeAsync(string relativePath, string newText)
    {
        var client = RequireClient();
        var document = RequireDocument(relativePath);
        var edit = FixtureBundle.ComputeEdit(document.Text, newText);
        var nextVersion = document.Version + 1;
        var afterSequence = client.LastNotificationSequence;
        var actionStart = client.NowMs;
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
        await client.SendNotificationAsync("textDocument/didChange", parameters, _cancellationToken).ConfigureAwait(false);
        _documents[relativePath] = document with { Version = nextVersion, Text = newText };
        return new ChangeDispatch(edit, nextVersion, afterSequence, actionStart, syncMode);
    }

    private async Task<DiagnosticObservation> ObserveDiagnosticsStepAsync(
        string stepName,
        string uri,
        int? expectedVersion,
        long afterSequence,
        double actionStartMs,
        ExpectedDiagnostic? expected,
        bool expectClean)
    {
        var client = RequireClient();
        var measureStart = client.NowMs;
        DiagnosticObservation observation;
        if (_pullDiagnostics)
        {
            var parameters = new JsonObject
            {
                ["textDocument"] = new JsonObject
                {
                    ["uri"] = uri,
                },
            };
            var response = await client.RequestResponseAsync(
                "textDocument/diagnostic",
                parameters,
                Timeout,
                _cancellationToken).ConfigureAwait(false);
            if (response.Error is not null)
            {
                var failedRaw = new JsonObject
                {
                    ["mode"] = "pull",
                    ["error"] = JsonDefaults.ToNode(response.Error),
                };
                AddStep(
                    stepName,
                    "diagnostics",
                stepName.StartsWith("diagnostics.", StringComparison.Ordinal) ? stepName : $"diagnostics.{stepName}",
                    client.NowMs - measureStart,
                    response.LatencyMs,
                    passed: false,
                    checks: [$"pull diagnostic failed with {response.Error.Code}"],
                    error: response.Error.Message,
                    canonical: new JsonObject { ["errorCode"] = response.Error.Code },
                    raw: failedRaw,
                    details: new JsonObject { ["mode"] = "pull" });
                throw new InvalidDataException($"{stepName}: pull diagnostics failed with {response.Error.Code}.");
            }

            var diagnostics = ParseDiagnostics(ExtractPullDiagnosticItems(response.Result), uri);
            observation = new DiagnosticObservation(
                diagnostics,
                new JsonObject
                {
                    ["mode"] = "pull",
                    ["result"] = response.Result?.DeepClone(),
                },
                response.LatencyMs);
        }
        else
        {
            var push = await client.WaitForPublishDiagnosticsAsync(
                uri,
                expectedVersion,
                afterSequence,
                actionStartMs,
                Timeout,
                _cancellationToken).ConfigureAwait(false);
            var diagnostics = ParseDiagnostics(push.Parameters["diagnostics"], uri);
            observation = new DiagnosticObservation(
                diagnostics,
                new JsonObject
                {
                    ["mode"] = "push",
                    ["notification"] = push.Parameters.DeepClone(),
                },
                Math.Max(0, push.ReceivedAtMs - actionStartMs));
        }

        var measureDuration = client.NowMs - measureStart;
        var (passed, checks) = EvaluateDiagnostics(observation.Diagnostics, expected, expectClean);
        var canonical = DiagnosticSignaturesNode(observation.Diagnostics);
        AddStep(
            stepName,
            "diagnostics",
            stepName.StartsWith("diagnostics.", StringComparison.Ordinal) ? stepName : $"diagnostics.{stepName}",
            measureDuration,
            observation.LatencyMs,
            passed,
            checks,
            passed ? null : $"Diagnostic validation failed for {stepName}.",
            canonical,
            observation.Raw,
            new JsonObject
            {
                ["mode"] = _diagnosticMode,
                ["expectedVersion"] = expectedVersion,
                ["diagnosticCount"] = observation.Diagnostics.Count,
            });
        return observation;
    }

    private async Task CloseDocumentAsync(string relativePath)
    {
        var client = RequireClient();
        var document = RequireDocument(relativePath);
        var afterSequence = client.LastNotificationSequence;
        var actionStart = client.NowMs;
        var parameters = new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = document.Uri,
            },
        };
        await client.SendNotificationAsync("textDocument/didClose", parameters, _cancellationToken).ConfigureAwait(false);
        _documents.Remove(relativePath);

        await ObserveDiagnosticsStepAsync(
            "close.document",
            document.Uri,
            expectedVersion: null,
            afterSequence,
            actionStart,
            _fixture.CrossFileExpectation,
            expectClean: false).ConfigureAwait(false);
    }

    private async Task HoverQueryAsync(string mainUri)
    {
        var parameters = PositionParameters(mainUri, InteriorPosition(_fixture.MainUseUserCountRange));
        var start = RequireClient().NowMs;
        var response = await RequireClient().RequestResponseAsync(
            "textDocument/hover",
            parameters,
            Timeout,
            _cancellationToken).ConfigureAwait(false);
        var duration = RequireClient().NowMs - start;
        if (response.Error is not null)
        {
            AddRpcErrorStep("query.hover", "query.hover", "textDocument/hover", response, duration, new JsonObject { ["present"] = false });
            return;
        }

        var hover = ParseHover(response.Result);
        var checks = new List<string>();
        var rangeMatches = hover.Range == _fixture.MainUseUserCountRange;
        var textMatches = hover.Text.Contains("userCount", StringComparison.Ordinal) &&
            hover.Text.Contains("number", StringComparison.Ordinal);
        var passed = hover.Present && rangeMatches && textMatches;
        checks.Add($"present={hover.Present}");
        checks.Add(rangeMatches
            ? $"range={PathTools.FormatPosition(hover.Range!.Start)}-{PathTools.FormatPosition(hover.Range.End)}"
            : $"range mismatch: expected {_fixture.MainUseUserCountRange.Start.Line}:{_fixture.MainUseUserCountRange.Start.Character}-{_fixture.MainUseUserCountRange.End.Line}:{_fixture.MainUseUserCountRange.End.Character}");
        checks.Add(textMatches ? "hover text contains userCount and number" : "hover text missing userCount or number");
        var canonical = JsonDefaults.ToNode(new { hover.Present, hover.Range });
        AddStep(
            "query.hover",
            "query",
            "query.hover",
            duration,
            response.LatencyMs,
            passed,
            checks,
            passed ? null : "Hover query validation failed.",
            canonical,
            response.Result?.DeepClone(),
            new JsonObject { ["hoverText"] = hover.Text });
    }

    private async Task DefinitionQueryAsync(string mainUri, string stepName, string latencyKey)
    {
        var parameters = PositionParameters(mainUri, InteriorPosition(_fixture.MainUseUserCountRange));
        await LocationQueryAsync(
            "textDocument/definition",
            parameters,
            stepName,
            latencyKey,
            [_fixture.ExpectedUserCountReferences[0]]).ConfigureAwait(false);
    }

    private async Task TypeDefinitionQueryAsync(string mainUri)
    {
        var parameters = PositionParameters(mainUri, InteriorPosition(_fixture.MainCurrentDeclarationRange));
        await LocationQueryAsync(
            "textDocument/typeDefinition",
            parameters,
            "query.typeDefinition",
            "query.typeDefinition",
            [FixtureBundle.LocationFromRange(FixtureBundle.ModelRelativePath, _fixture.UserInterfaceNameRange)]).ConfigureAwait(false);
    }

    private async Task ReferencesQueryAsync(string mainUri)
    {
        var parameters = PositionParameters(mainUri, InteriorPosition(_fixture.MainUseUserCountRange));
        parameters["context"] = new JsonObject
        {
            ["includeDeclaration"] = true,
        };
        await LocationQueryAsync(
            "textDocument/references",
            parameters,
            "query.references",
            "query.references",
            _fixture.ExpectedUserCountReferences).ConfigureAwait(false);
    }

    private async Task LocationQueryAsync(
        string method,
        JsonObject parameters,
        string stepName,
        string latencyKey,
        IReadOnlyList<LocationRecord> expectedLocations)
    {
        var client = RequireClient();
        var start = client.NowMs;
        var response = await client.RequestResponseAsync(method, parameters, Timeout, _cancellationToken).ConfigureAwait(false);
        var duration = client.NowMs - start;
        if (response.Error is not null)
        {
            AddRpcErrorStep(stepName, latencyKey, method, response, duration, new JsonObject { ["locations"] = new JsonArray() });
            return;
        }

        var locations = ParseLocations(response.Result);
        var expectedSorted = SortLocations(expectedLocations);
        var passed = locations.SequenceEqual(expectedSorted);
        var checks = new List<string>
        {
            $"locations={locations.Count}",
            passed
                ? "locations exactly match expected ranges"
                : $"expected {FormatLocations(expectedSorted)}; got {FormatLocations(locations)}",
        };
        AddStep(
            stepName,
            "query",
            latencyKey,
            duration,
            response.LatencyMs,
            passed,
            checks,
            passed ? null : $"{method} location validation failed.",
            JsonDefaults.ToNode(locations),
            response.Result?.DeepClone(),
            new JsonObject { ["method"] = method, ["locationCount"] = locations.Count });
    }

    private async Task RenameQueryAsync(string mainUri)
    {
        var client = RequireClient();
        var parameters = PositionParameters(mainUri, InteriorPosition(_fixture.MainCurrentUseRange));
        parameters["newName"] = "activeUser";
        var start = client.NowMs;
        var response = await client.RequestResponseAsync(
            "textDocument/rename",
            parameters,
            Timeout,
            _cancellationToken).ConfigureAwait(false);
        var duration = client.NowMs - start;
        if (response.Error is not null)
        {
            AddRpcErrorStep("query.rename", "query.rename", "textDocument/rename", response, duration, new JsonArray());
            return;
        }

        var edits = ParseRenameEdits(response.Result);
        var expected = _fixture.ExpectedCurrentReferences
            .Select(location => new RenameEditRecord(
                location.Path,
                new LspRange(
                    new LspPosition(location.StartLine, location.StartCharacter),
                    new LspPosition(location.EndLine, location.EndCharacter)),
                "activeUser"))
            .OrderBy(static edit => edit.Path, StringComparer.Ordinal)
            .ThenBy(static edit => edit.Range.Start.Line)
            .ThenBy(static edit => edit.Range.Start.Character)
            .ThenBy(static edit => edit.NewText, StringComparer.Ordinal)
            .ToArray();
        var passed = edits.SequenceEqual(expected);
        var checks = new List<string>
        {
            $"edits={edits.Count}",
            $"files={edits.Select(static edit => edit.Path).Distinct(StringComparer.Ordinal).Count()}",
            passed ? "rename edits exactly match expected ranges" : "rename edits differ from expected ranges",
        };
        AddStep(
            "query.rename",
            "query",
            "query.rename",
            duration,
            response.LatencyMs,
            passed,
            checks,
            passed ? null : "Rename edit validation failed.",
            JsonDefaults.ToNode(edits),
            response.Result?.DeepClone(),
            new JsonObject { ["method"] = "textDocument/rename", ["editCount"] = edits.Count });
    }

    private async Task CancelReferencesAsync(string mainUri, int heavyVersion)
    {
        var client = RequireClient();
        var parameters = PositionParameters(mainUri, InteriorPosition(_fixture.MainUseUserCountRange));
        parameters["context"] = new JsonObject
        {
            ["includeDeclaration"] = true,
        };
        var start = client.NowMs;
        var pending = await client.BeginRequestAsync(
            "textDocument/references",
            parameters,
            _cancellationToken).ConfigureAwait(false);
        var completedBeforeCancel = pending.Completion.IsCompleted;
        if (!completedBeforeCancel && _options.CancelDelayMs > 0)
        {
            await Task.Delay(_options.CancelDelayMs, _cancellationToken).ConfigureAwait(false);
        }

        completedBeforeCancel = pending.Completion.IsCompleted;
        var cancelSentAfterMs = Math.Max(0, client.NowMs - start);
        await client.SendNotificationAsync(
            "$/cancelRequest",
            new JsonObject { ["id"] = pending.Id },
            _cancellationToken).ConfigureAwait(false);
        var response = await client.AwaitRequestAsync(pending, Timeout, _cancellationToken).ConfigureAwait(false);
        var duration = client.NowMs - start;

        string outcome;
        int? errorCode = response.Error?.Code;
        if (response.Error is not null && response.Error.Code is -32800 or -32802)
        {
            outcome = "cancelled";
        }
        else if (response.Error is not null)
        {
            outcome = "error";
        }
        else
        {
            outcome = completedBeforeCancel ? "completed-before-cancel" : "completed";
        }

        var passed = outcome == "cancelled";
        var checks = new List<string>
        {
            $"outcome={outcome}",
            $"errorCode={errorCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>"}",
            $"cancelSentAfterMs={cancelSentAfterMs:0.###}",
            $"heavyVersion={heavyVersion}",
        };
        var canonical = new JsonObject
        {
            ["outcome"] = outcome,
            ["errorCode"] = errorCode,
        };
        var raw = new JsonObject
        {
            ["id"] = response.Id,
            ["hasResult"] = response.HasResult,
            ["result"] = response.Result?.DeepClone(),
            ["error"] = response.Error is null ? null : JsonDefaults.ToNode(response.Error),
        };
        AddStep(
            "cancel.request",
            "cancellation",
            "request.cancel",
            duration,
            response.LatencyMs,
            passed,
            checks,
            passed ? null : "References request was not cancelled with -32800/-32802.",
            canonical,
            raw,
            new JsonObject
            {
                ["cancelDelayMs"] = _options.CancelDelayMs,
                ["cancelSentAfterMs"] = Math.Round(cancelSentAfterMs, 4),
                ["heavyFillerLines"] = _options.CancelFillerLines,
                ["completedBeforeCancel"] = completedBeforeCancel,
            });
    }

    private void AddRpcErrorStep(
        string stepName,
        string latencyKey,
        string method,
        RpcResponse response,
        double duration,
        JsonNode canonical)
    {
        var code = response.Error!.Code;
        AddStep(
            stepName,
            "query",
            latencyKey,
            duration,
            response.LatencyMs,
            passed: false,
            checks: [$"jsonRpcError={code}"],
            error: response.Error.Message,
            canonical,
            raw: new JsonObject { ["error"] = JsonDefaults.ToNode(response.Error) },
            details: new JsonObject { ["method"] = method });
    }

    private static JsonObject BuildClientCapabilities() => new()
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
            ["diagnostic"] = new JsonObject
            {
                ["dynamicRegistration"] = false,
                ["relatedDocumentSupport"] = false,
            },
        },
    };

    private static JsonObject PositionParameters(string uri, LspPosition position) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = PathTools.PositionToJson(position),
    };

    private static LspPosition InteriorPosition(LspRange range) => new(
        range.Start.Line,
        range.Start.Character + Math.Min(2, Math.Max(0, range.End.Character - range.Start.Character - 1)));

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

    private static JsonNode? ExtractPullDiagnosticItems(JsonNode? result)
    {
        if (result is not JsonObject report ||
            JsonDefaults.GetString(report["kind"]) != "full" ||
            report["items"] is not JsonArray items)
        {
            throw new InvalidDataException("textDocument/diagnostic did not return a full diagnostic report.");
        }

        return items;
    }

    private List<DiagnosticRecord> ParseDiagnostics(JsonNode? diagnosticsNode, string uri)
    {
        var diagnostics = new List<DiagnosticRecord>();
        if (diagnosticsNode is not JsonArray items)
        {
            if (diagnosticsNode is null)
            {
                return diagnostics;
            }

            throw new InvalidDataException("Diagnostics payload is not an array.");
        }

        var relativePath = PathTools.RelativeUri(uri, _workspaceRoot);
        foreach (var itemNode in items)
        {
            if (itemNode is not JsonObject item)
            {
                continue;
            }

            var range = PathTools.ParseRange(item["range"]);
            var severity = JsonDefaults.GetInt(item["severity"]) ?? 1;
            var code = JsonDefaults.CodeToString(item["code"]);
            var message = JsonDefaults.GetString(item["message"]);
            var source = item["source"] is JsonValue sourceValue && sourceValue.TryGetValue<string>(out var sourceText)
                ? sourceText
                : null;
            var signature = new DiagnosticSignature(
                relativePath,
                range.Start.Line,
                range.Start.Character,
                range.End.Line,
                range.End.Character,
                severity,
                code);
            diagnostics.Add(new DiagnosticRecord(relativePath, signature, message, source));
        }

        diagnostics.Sort(CompareDiagnostics);
        return diagnostics;
    }

    private static int CompareDiagnostics(DiagnosticRecord left, DiagnosticRecord right)
    {
        var result = StringComparer.Ordinal.Compare(left.Path, right.Path);
        if (result != 0)
        {
            return result;
        }

        result = left.Signature.StartLine.CompareTo(right.Signature.StartLine);
        if (result != 0)
        {
            return result;
        }

        result = left.Signature.StartCharacter.CompareTo(right.Signature.StartCharacter);
        if (result != 0)
        {
            return result;
        }

        result = left.Signature.EndLine.CompareTo(right.Signature.EndLine);
        if (result != 0)
        {
            return result;
        }

        result = left.Signature.EndCharacter.CompareTo(right.Signature.EndCharacter);
        if (result != 0)
        {
            return result;
        }

        result = StringComparer.Ordinal.Compare(left.Signature.Code, right.Signature.Code);
        return result != 0 ? result : StringComparer.Ordinal.Compare(left.Message, right.Message);
    }

    private static JsonArray DiagnosticSignaturesNode(IReadOnlyList<DiagnosticRecord> diagnostics)
    {
        var array = new JsonArray();
        foreach (var diagnostic in diagnostics)
        {
            array.Add(new JsonObject
            {
                ["path"] = diagnostic.Signature.Path,
                ["startLine"] = diagnostic.Signature.StartLine,
                ["startCharacter"] = diagnostic.Signature.StartCharacter,
                ["endLine"] = diagnostic.Signature.EndLine,
                ["endCharacter"] = diagnostic.Signature.EndCharacter,
                ["severity"] = diagnostic.Signature.Severity,
                ["code"] = diagnostic.Signature.Code,
            });
        }

        return array;
    }

    private static (bool Passed, List<string> Checks) EvaluateDiagnostics(
        IReadOnlyList<DiagnosticRecord> diagnostics,
        ExpectedDiagnostic? expected,
        bool expectClean)
    {
        var checks = new List<string>();
        if (expectClean)
        {
            var passed = diagnostics.Count == 0;
            checks.Add(passed
                ? "0 diagnostics"
                : $"expected 0 diagnostics, got {diag(diagnostics)}");
            return (passed, checks);
        }

        if (expected is null)
        {
            checks.Add("missing diagnostic expectation");
            return (false, checks);
        }

        var countMatches = diagnostics.Count == expected.ExactCount;
        checks.Add(countMatches
            ? $"diagnostic count={diagnostics.Count}"
            : $"expected {expected.ExactCount} diagnostic(s), got {diagnostics.Count}: {diag(diagnostics)}");
        var matches = diagnostics.Where(item =>
            item.Path == expected.Path &&
            item.Signature.Code == expected.Code &&
            item.Signature.Severity == expected.Severity).ToArray();
        var candidatePassed = matches.Length == expected.ExactCount;
        checks.Add(candidatePassed
            ? $"matched path={expected.Path} code={expected.Code} severity={expected.Severity}"
            : $"no exact path/code/severity match for {expected.Path}/{expected.Code}/{expected.Severity}");
        if (!candidatePassed)
        {
            return (false, checks);
        }

        var item = matches[0];
        var rangePassed = true;
        if (expected.ExactRange is not null)
        {
            var actualRange = new LspRange(
                new LspPosition(item.Signature.StartLine, item.Signature.StartCharacter),
                new LspPosition(item.Signature.EndLine, item.Signature.EndCharacter));
            rangePassed = actualRange == expected.ExactRange;
            checks.Add(rangePassed
                ? $"range={PathTools.FormatPosition(actualRange.Start)}-{PathTools.FormatPosition(actualRange.End)}"
                : $"range mismatch: expected {expected.ExactRange.Start.Line}:{expected.ExactRange.Start.Character}-{expected.ExactRange.End.Line}:{expected.ExactRange.End.Character}; got {item.Signature.StartLine}:{item.Signature.StartCharacter}-{item.Signature.EndLine}:{item.Signature.EndCharacter}");
        }
        else
        {
            if (expected.StartLine.HasValue)
            {
                var linePassed = item.Signature.StartLine == expected.StartLine.Value;
                rangePassed &= linePassed;
                checks.Add(linePassed
                    ? $"startLine={item.Signature.StartLine}"
                    : $"startLine mismatch: expected {expected.StartLine}, got {item.Signature.StartLine}");
            }

            if (expected.EndLine.HasValue)
            {
                var linePassed = item.Signature.EndLine == expected.EndLine.Value;
                rangePassed &= linePassed;
                checks.Add(linePassed
                    ? $"endLine={item.Signature.EndLine}"
                    : $"endLine mismatch: expected {expected.EndLine}, got {item.Signature.EndLine}");
            }
        }

        if (expected.MessageContains is not null)
        {
            var messagePassed = item.Message.Contains(expected.MessageContains, StringComparison.OrdinalIgnoreCase);
            rangePassed &= messagePassed;
            checks.Add(messagePassed
                ? $"message contains '{expected.MessageContains}'"
                : $"message missing '{expected.MessageContains}'");
        }

        return (countMatches && rangePassed, checks);

        static string diag(IReadOnlyList<DiagnosticRecord> values) => values.Count == 0
            ? "<none>"
            : string.Join(", ", values.Select(static value =>
                $"{value.Path}@{value.Signature.StartLine}:{value.Signature.StartCharacter} TS{value.Signature.Code}"));
    }

    private static HoverRecord ParseHover(JsonNode? result)
    {
        if (result is not JsonObject hover)
        {
            return new HoverRecord(false, null, string.Empty);
        }

        LspRange? range = null;
        if (hover["range"] is JsonObject)
        {
            range = PathTools.ParseRange(hover["range"]);
        }

        var text = ExtractHoverText(hover["contents"]);
        return new HoverRecord(true, range, text);
    }

    private static string ExtractHoverText(JsonNode? contents)
    {
        switch (contents)
        {
            case null:
                return string.Empty;
            case JsonValue value when value.TryGetValue<string>(out var text):
                return text;
            case JsonObject markup when markup["value"] is JsonValue markupValue && markupValue.TryGetValue<string>(out var markupText):
                return markupText;
            case JsonArray array:
                return string.Join("\n", array.Select(ExtractHoverText));
            default:
                return contents.ToJsonString();
        }
    }

    private List<LocationRecord> ParseLocations(JsonNode? result)
    {
        var locations = new List<LocationRecord>();
        if (result is null)
        {
            return locations;
        }

        if (result is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is JsonObject location)
                {
                    locations.Add(ParseLocation(location));
                }
            }
        }
        else if (result is JsonObject single)
        {
            locations.Add(ParseLocation(single));
        }

        return SortLocations(locations);
    }

    private LocationRecord ParseLocation(JsonObject location)
    {
        string uri;
        JsonNode? rangeNode;
        if (location["targetUri"] is not null)
        {
            uri = JsonDefaults.GetString(location["targetUri"]);
            rangeNode = location["targetSelectionRange"] ?? location["targetRange"];
        }
        else
        {
            uri = JsonDefaults.GetString(location["uri"]);
            rangeNode = location["range"];
        }

        var range = PathTools.ParseRange(rangeNode);
        return new LocationRecord(
            PathTools.RelativeUri(uri, _workspaceRoot),
            range.Start.Line,
            range.Start.Character,
            range.End.Line,
            range.End.Character);
    }

    private static List<LocationRecord> SortLocations(IEnumerable<LocationRecord> locations)
    {
        return locations
            .OrderBy(static location => location.Path, StringComparer.Ordinal)
            .ThenBy(static location => location.StartLine)
            .ThenBy(static location => location.StartCharacter)
            .ThenBy(static location => location.EndLine)
            .ThenBy(static location => location.EndCharacter)
            .ToList();
    }

    private List<RenameEditRecord> ParseRenameEdits(JsonNode? result)
    {
        var edits = new List<RenameEditRecord>();
        if (result is not JsonObject workspaceEdit)
        {
            return edits;
        }

        if (workspaceEdit["changes"] is JsonObject changes)
        {
            foreach (var pair in changes)
            {
                if (pair.Value is not JsonArray fileEdits)
                {
                    continue;
                }

                foreach (var item in fileEdits)
                {
                    if (item is JsonObject textEdit)
                    {
                        edits.Add(new RenameEditRecord(
                            PathTools.RelativeUri(pair.Key, _workspaceRoot),
                            PathTools.ParseRange(textEdit["range"]),
                            JsonDefaults.GetString(textEdit["newText"])));
                    }
                }
            }
        }

        if (workspaceEdit["documentChanges"] is JsonArray documentChanges)
        {
            foreach (var changeNode in documentChanges)
            {
                if (changeNode is not JsonObject documentEdit ||
                    documentEdit["textDocument"] is not JsonObject textDocument ||
                    documentEdit["edits"] is not JsonArray documentEdits)
                {
                    continue;
                }

                var uri = JsonDefaults.GetString(textDocument["uri"]);
                foreach (var item in documentEdits)
                {
                    if (item is JsonObject textEdit)
                    {
                        edits.Add(new RenameEditRecord(
                            PathTools.RelativeUri(uri, _workspaceRoot),
                            PathTools.ParseRange(textEdit["range"]),
                            JsonDefaults.GetString(textEdit["newText"])));
                    }
                }
            }
        }

        return edits
            .OrderBy(static edit => edit.Path, StringComparer.Ordinal)
            .ThenBy(static edit => edit.Range.Start.Line)
            .ThenBy(static edit => edit.Range.Start.Character)
            .ThenBy(static edit => edit.NewText, StringComparer.Ordinal)
            .ToList();
    }

    private static string FormatLocations(IEnumerable<LocationRecord> locations) => string.Join(
        "; ",
        locations.Select(static location =>
            $"{location.Path}@{location.StartLine}:{location.StartCharacter}-{location.EndLine}:{location.EndCharacter}"));

    private void AddStep(
        string name,
        string category,
        string? latencyKey,
        double durationMs,
        double? latencyOverrideMs,
        bool passed,
        List<string> checks,
        string? error,
        JsonNode? canonical,
        JsonNode? raw,
        JsonObject? details)
    {
        var sample = latencyOverrideMs ?? durationMs;
        if (latencyKey is not null)
        {
            AddLatency(latencyKey, sample);
        }

        _steps.Add(new StepResult
        {
            Name = name,
            Category = category,
            LatencyKey = latencyKey,
            DurationMs = Math.Round(durationMs, 4),
            LatencySampleMs = latencyKey is null ? null : Math.Round(sample, 4),
            Passed = passed,
            Checks = checks,
            Error = error,
            Canonical = canonical,
            Raw = raw,
            Details = details,
        });
    }

    private void AddLatency(string key, double value)
    {
        if (!_latencySamples.TryGetValue(key, out var values))
        {
            values = [];
            _latencySamples.Add(key, values);
        }

        values.Add(value);
    }

    private void AddLatencySamples(string key, IEnumerable<double> values)
    {
        if (!_latencySamples.TryGetValue(key, out var target))
        {
            target = [];
            _latencySamples.Add(key, target);
        }

        target.AddRange(values);
    }

    private LspClient RequireClient() => _client ?? throw new InvalidOperationException("LSP client has not started.");

    private OpenDocumentState RequireDocument(string relativePath) =>
        _documents.TryGetValue(relativePath, out var document)
            ? document
            : throw new InvalidOperationException($"Document '{relativePath}' is not open.");

    private TimeSpan Timeout => TimeSpan.FromMilliseconds(_options.TimeoutMs);

    private static string DescribeException(Exception exception) => $"{exception.GetType().Name}: {exception.Message}";
}
