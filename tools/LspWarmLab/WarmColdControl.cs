using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using TypeScriptCS.LspScenarios;

namespace TypeScriptCS.LspWarmLab;

internal sealed record WarmColdDiagnosticComparison(
    bool Passed,
    bool SignatureCanonicalEqual,
    bool FullCanonicalEqual,
    string? Error);

internal static class WarmColdControl
{
    public static async Task<WarmColdControlResult> RunAsync(
        string stepName,
        int processRound,
        LspProcessSpec coldSpec,
        WarmScenarioDefinition scenario,
        string workspaceRoot,
        IReadOnlyDictionary<string, string> overlayTexts,
        JsonObject warmCanonical,
        JsonObject warmFullCanonical,
        string coldDirectory,
        WarmToolOptions options,
        CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var protocolPath = Path.Combine(coldDirectory, "session.protocol.jsonl");
        var stderrPath = Path.Combine(coldDirectory, "session.stderr.log");
        Directory.CreateDirectory(coldDirectory);
        LspClient? client = null;
        ProcessExitRecord? exit = null;
        string? error = null;
        int? syncKind = null;
        string? diagnosticMode = null;
        int? processId = null;
        JsonObject? coldCanonical = null;
        JsonObject? coldFullCanonical = null;
        var comparison = new WarmColdDiagnosticComparison(false, false, false, null);
        try
        {
            client = LspClient.Start(coldSpec, protocolPath, stderrPath, workspaceRoot);
            processId = client.ProcessId;
            var timeout = TimeSpan.FromMilliseconds(options.TimeoutMs);
            var projectUri = PathTools.ToFileUri(Path.Combine(workspaceRoot, scenario.ProjectKey));
            var parameters = new JsonObject
            {
                ["processId"] = Environment.ProcessId,
                ["clientInfo"] = new JsonObject
                {
                    ["name"] = "tscs-lsp-warmlab-cold-control",
                    ["version"] = "1.0.0",
                },
                ["rootUri"] = PathTools.ToFileUri(workspaceRoot),
                ["rootPath"] = workspaceRoot,
                ["workspaceFolders"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["uri"] = projectUri,
                        ["name"] = scenario.ProjectKey,
                    },
                },
                ["capabilities"] = WarmSessionRunner.BuildClientCapabilities(),
            };
            var initialize = await client.RequestResponseAsync(
                "initialize",
                parameters,
                timeout,
                cancellationToken).ConfigureAwait(false);
            if (initialize.Error is not null || initialize.Result is not JsonObject initializedResult)
            {
                throw new InvalidDataException(
                    $"cold control initialize failed: {(initialize.Error is null ? "missing result" : $"{initialize.Error.Code} {initialize.Error.Message}")}");
            }

            var capabilities = initializedResult["capabilities"] as JsonObject;
            var positionEncoding = capabilities is null
                ? "utf-16"
                : JsonDefaults.GetString(capabilities["positionEncoding"]) is { Length: > 0 } encoding
                    ? encoding
                    : "utf-16";
            if (!string.Equals(positionEncoding, "utf-16", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"cold control positionEncoding is '{positionEncoding}', expected utf-16");
            }

            syncKind = ParseSyncKind(capabilities?["textDocumentSync"]);
            var pullDiagnostics = capabilities?["diagnosticProvider"] is not null;
            diagnosticMode = pullDiagnostics ? "pull" : "push";
            await client.SendNotificationAsync("initialized", new JsonObject(), cancellationToken).ConfigureAwait(false);

            var opened = new Dictionary<string, SessionDocument>(StringComparer.Ordinal);
            var observedByPath = new Dictionary<string, List<WarmDiagnosticRecord>>(StringComparer.Ordinal);
            foreach (var documentKey in scenario.OpenOrder)
            {
                var uri = PathTools.ToFileUri(Path.Combine(
                    workspaceRoot,
                    documentKey.Replace('/', Path.DirectorySeparatorChar)));
                var text = overlayTexts[documentKey];
                var document = new SessionDocument(documentKey, uri, 1, text);
                opened.Add(documentKey, document);
                var afterSequence = client.LastNotificationSequence;
                var actionStart = client.NowMs;
                await client.SendNotificationAsync(
                    "textDocument/didOpen",
                    new JsonObject
                    {
                        ["textDocument"] = new JsonObject
                        {
                            ["uri"] = uri,
                            ["languageId"] = "typescript",
                            ["version"] = document.Version,
                            ["text"] = document.Text,
                        },
                    },
                    cancellationToken).ConfigureAwait(false);

                observedByPath.Clear();
                foreach (var openDocument in opened.Values.OrderBy(static item => item.Key, StringComparer.Ordinal))
                {
                    observedByPath[openDocument.Key] = pullDiagnostics
                        ? await PullDiagnosticsAsync(
                            client,
                            openDocument,
                            workspaceRoot,
                            timeout,
                            cancellationToken).ConfigureAwait(false)
                        : await PushDiagnosticsAsync(
                            client,
                            openDocument,
                            workspaceRoot,
                            afterSequence,
                            actionStart,
                            timeout,
                            cancellationToken).ConfigureAwait(false);
                }
            }

            coldCanonical = WarmProtocol.BuildBatchCanonical(observedByPath, opened.Keys);
            coldFullCanonical = WarmProtocol.BuildBatchFullCanonical(observedByPath, opened.Keys);
            comparison = CompareDiagnostics(warmCanonical, warmFullCanonical, coldCanonical, coldFullCanonical);
            if (!comparison.Passed)
            {
                error = comparison.Error;
            }

            exit = await client.ShutdownAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            error = error is null
                ? $"{exception.GetType().Name}: {exception.Message}"
                : $"{error}; {exception.GetType().Name}: {exception.Message}";
        }
        finally
        {
            if (client is not null)
            {
                try
                {
                    if (exit is null)
                    {
                        exit = await client.ForceStopAsync().ConfigureAwait(false);
                    }

                    await client.CompleteEvidenceAsync().ConfigureAwait(false);
                    await client.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception cleanupException)
                {
                    error = error is null
                        ? $"cleanup: {cleanupException.GetType().Name}: {cleanupException.Message}"
                        : $"{error}; cleanup: {cleanupException.GetType().Name}: {cleanupException.Message}";
                }
            }
        }

        if (!File.Exists(protocolPath))
        {
            File.WriteAllText(protocolPath, string.Empty, new System.Text.UTF8Encoding(false));
        }

        if (!File.Exists(stderrPath))
        {
            File.WriteAllText(stderrPath, string.Empty, new System.Text.UTF8Encoding(false));
        }

        var normalExit = exit is
        {
            Exited: true,
            ExitCode: 0,
            ShutdownTimedOut: false,
            ForcedTreeCleanup: false,
            ResourceReclaimed: true,
            ResidualDescendantPids.Count: 0,
        };
        if (!normalExit && error is null)
        {
            error = string.Create(
                CultureInfo.InvariantCulture,
                $"cold control did not exit cleanly: exitCode={exit?.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "<none>"}, shutdownTimedOut={exit?.ShutdownTimedOut}, forcedTreeCleanup={exit?.ForcedTreeCleanup}, resourceReclaimed={exit?.ResourceReclaimed}, residualDescendants={exit?.ResidualDescendantPids.Count}");
        }

        if (normalExit && error is null && (coldCanonical is null || coldFullCanonical is null))
        {
            error = "cold control produced no canonical diagnostics";
        }

        clock.Stop();
        var evidencePath = Path.Combine(coldDirectory, "result.json");
        var result = new WarmColdControlResult
        {
            StepName = stepName,
            ProcessRound = processRound,
            Passed = error is null && normalExit,
            Error = error,
            DurationMs = clock.Elapsed.TotalMilliseconds,
            ProcessId = processId,
            SyncKind = syncKind,
            DiagnosticMode = diagnosticMode,
            WorkspacePath = workspaceRoot,
            ProtocolPath = protocolPath,
            StderrPath = stderrPath,
            EvidencePath = evidencePath,
            WarmCanonical = (JsonObject)warmCanonical.DeepClone(),
            ColdCanonical = coldCanonical?.DeepClone() as JsonObject,
            WarmFullCanonical = (JsonObject)warmFullCanonical.DeepClone(),
            ColdFullCanonical = coldFullCanonical?.DeepClone() as JsonObject,
            SignatureCanonicalEqual = comparison.SignatureCanonicalEqual,
            FullCanonicalEqual = comparison.FullCanonicalEqual,
            OverlaySha256 = overlayTexts.ToDictionary(
                static pair => pair.Key,
                static pair => PathTools.Sha256Text(pair.Value),
                StringComparer.Ordinal),
            Exit = exit,
        };
        Directory.CreateDirectory(coldDirectory);
        File.WriteAllText(
            evidencePath,
            result.ToJson().ToJsonString(JsonDefaults.SerializerOptions) + "\n",
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return result;
    }

    internal static WarmColdDiagnosticComparison CompareDiagnostics(
        JsonObject warmCanonical,
        JsonObject warmFullCanonical,
        JsonObject coldCanonical,
        JsonObject coldFullCanonical)
    {
        var signatureEqual = JsonNode.DeepEquals(coldCanonical, warmCanonical);
        var fullEqual = JsonNode.DeepEquals(coldFullCanonical, warmFullCanonical);
        if (!signatureEqual)
        {
            return new WarmColdDiagnosticComparison(
                false,
                false,
                fullEqual,
                "cold control diagnostic signatures differ from the warm local-reuse generation");
        }

        if (!fullEqual)
        {
            return new WarmColdDiagnosticComparison(
                false,
                true,
                false,
                "cold control complete diagnostic fields differ from the warm local-reuse generation");
        }

        return new WarmColdDiagnosticComparison(true, true, true, null);
    }

    private static async Task<List<WarmDiagnosticRecord>> PullDiagnosticsAsync(
        LspClient client,
        SessionDocument document,
        string workspaceRoot,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var response = await client.RequestResponseAsync(
            "textDocument/diagnostic",
            new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = document.Uri },
            },
            timeout,
            cancellationToken).ConfigureAwait(false);
        if (response.Error is not null)
        {
            throw new InvalidDataException(
                $"cold control pull diagnostic failed with {response.Error.Code}: {response.Error.Message}");
        }

        var validation = DiagnosticCorrelation.ValidatePullReport(response.Result);
        if (!validation.Valid || validation.Items is null)
        {
            throw new InvalidDataException(validation.Error ?? "cold control pull report was invalid");
        }

        return WarmProtocol.ParseDiagnostics(validation.Items, document.Uri, workspaceRoot);
    }

    private static async Task<List<WarmDiagnosticRecord>> PushDiagnosticsAsync(
        LspClient client,
        SessionDocument document,
        string workspaceRoot,
        long afterSequence,
        double actionStart,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var push = await client.WaitForPublishDiagnosticsAsync(
            document.Uri,
            document.Version,
            afterSequence,
            actionStart,
            timeout,
            cancellationToken).ConfigureAwait(false);
        var receivedVersion = JsonDefaults.GetInt(push.Parameters["version"]);
        if (!DiagnosticCorrelation.IsFreshPush(
                push.Sequence,
                receivedVersion,
                document.Version,
                afterSequence))
        {
            throw new InvalidDataException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"cold control received stale push sequence={push.Sequence}, version={receivedVersion?.ToString(CultureInfo.InvariantCulture) ?? "<none>"}, expected={document.Version}"));
        }

        return WarmProtocol.ParseDiagnostics(push.Parameters["diagnostics"], document.Uri, workspaceRoot);
    }

    private static int ParseSyncKind(JsonNode? syncNode)
    {
        if (JsonDefaults.GetInt(syncNode) is { } numeric)
        {
            return numeric;
        }

        return syncNode is JsonObject options ? JsonDefaults.GetInt(options["change"]) ?? 0 : 0;
    }

    private sealed class SessionDocument
    {
        public SessionDocument(string key, string uri, int version, string text)
        {
            Key = key;
            Uri = uri;
            Version = version;
            Text = text;
        }

        public string Key { get; }
        public string Uri { get; }
        public int Version { get; }
        public string Text { get; }
    }
}
