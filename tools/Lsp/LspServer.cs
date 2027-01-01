using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Compilation;
using TypeScriptCS.Session;

namespace TypeScriptCS.Lsp;

internal sealed class LspServer
{
    private static readonly TimeSpan CleanupGracePeriod = TimeSpan.FromSeconds(2);
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;
    // Same relevant watched-file extensions as pinned typescript-go
    // internal/project/snapshotfs.go isRelevantExtension.
    private static readonly HashSet<string> RelevantWatchedFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".js", ".jsx", ".mjs", ".cjs", ".ts", ".tsx", ".mts", ".cts", ".json",
    };

    private readonly JsonRpcTransport _transport;
    private readonly TimeProvider? _cleanupTimeProvider;
    private readonly Action<Exception>? _taskFaultObserver;
    private readonly bool _incrementalDiagnostics;
    private readonly bool _enableExperimentalLocalReuse;
    private readonly SemaphoreSlim _compileGate = new(1, 1);
    private readonly object _sessionGate = new();
    private readonly object _queryGate = new();
    private readonly object _clientRequestGate = new();
    private readonly Dictionary<string, QueryRequestState> _queryRequests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PendingServerRequest> _pendingServerRequests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OpenDocument> _documents = new(PathComparer);
    private readonly Dictionary<string, ProjectSession> _activeSessions = new(PathComparer);
    private Dictionary<string, string> _documentUris = new(PathComparer);
    private readonly List<ProjectSession> _allSessions = [];
    private readonly List<string> _workspaceRoots = [];
    private LifecycleState _lifecycleState = LifecycleState.Uninitialized;
    private long _nextServerRequestSequence;
    private bool _clientSupportsDynamicWatchedFilesRegistration;
    private bool _clientSupportsHierarchicalDocumentSymbols;
    private bool _initializedNotificationReceived;
    private string? _registeredWatchRootsKey;
    private string? _activeWatchRegistrationId;
    private int _watchRegistrationRevision;
    private bool _closing;

    public LspServer(
        JsonRpcTransport transport,
        bool incrementalDiagnostics = false,
        bool enableExperimentalLocalReuse = false)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _incrementalDiagnostics = incrementalDiagnostics || enableExperimentalLocalReuse;
        _enableExperimentalLocalReuse = enableExperimentalLocalReuse;
    }

    internal LspServer(
        JsonRpcTransport transport,
        TimeProvider? cleanupTimeProvider,
        Action<Exception>? taskFaultObserver)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _cleanupTimeProvider = cleanupTimeProvider;
        _taskFaultObserver = taskFaultObserver;
        _incrementalDiagnostics = false;
        _enableExperimentalLocalReuse = false;
    }

    public async Task<int> RunAsync()
    {
        var exitCode = 1;
        try
        {
            while (true)
            {
                var payload = await _transport.ReadPayloadAsync(CancellationToken.None).ConfigureAwait(false);
                if (payload is null)
                {
                    break;
                }

                if (HandlePayload(payload) == MessageDisposition.Exit)
                {
                    exitCode = _lifecycleState == LifecycleState.ShutdownRequested ? 0 : 1;
                    break;
                }
            }
        }
        finally
        {
            try
            {
                Task[] queryTasks;
                lock (_queryGate)
                {
                    _closing = true;
                    CancelAllQueryRequestsLocked();
                    queryTasks = _queryRequests.Values
                        .Select(static state => state.Task)
                        .Where(static task => task is not null)
                        .Select(static task => task!)
                        .ToArray();
                }

                CancelAllSessions();
                var workers = GetCleanupWorkers(queryTasks);
                if (workers.Length > 0)
                {
                    var allWorkers = Task.WhenAll(workers);
                    ObserveCleanupWorkerFault(allWorkers, _taskFaultObserver);
                    var cleanupTimeProvider = _cleanupTimeProvider;
                    var graceDelay = cleanupTimeProvider is null
                        ? Task.Delay(CleanupGracePeriod)
                        : Task.Delay(CleanupGracePeriod, cleanupTimeProvider);
                    await Task.WhenAny(allWorkers, graceDelay).ConfigureAwait(false);
                }

                _transport.Flush();
            }
            finally
            {
                ClearRetainedState();
            }
        }

        return exitCode;
    }

    private MessageDisposition HandlePayload(byte[] payload)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonRpcTransport.ParsePayload(payload);
        }
        catch (Exception exception) when (exception is JsonException or System.Text.DecoderFallbackException or ArgumentException)
        {
            Log($"Malformed JSON-RPC payload: {exception.Message}");
            SendError(null, -32700, "Parse error");
            return MessageDisposition.Continue;
        }

        if (parsed is not JsonObject message)
        {
            SendError(null, -32600, "Invalid Request");
            return MessageDisposition.Continue;
        }

        var hasId = message.TryGetPropertyValue("id", out var idNode);
        var id = idNode?.DeepClone();
        if (!TryGetString(message["jsonrpc"], out var jsonRpcVersion) || jsonRpcVersion != "2.0")
        {
            if (hasId)
            {
                SendError(id, -32600, "Invalid Request");
            }

            return MessageDisposition.Continue;
        }

        if (!message.TryGetPropertyValue("method", out var methodNode))
        {
            HandleClientResponse(hasId, idNode, message);
            return MessageDisposition.Continue;
        }

        if (!TryGetString(methodNode, out var method))
        {
            if (hasId)
            {
                SendError(id, -32600, "Invalid Request");
            }

            return MessageDisposition.Continue;
        }

        if (_lifecycleState == LifecycleState.Uninitialized)
        {
            if (method == "initialize")
            {
                if (hasId)
                {
                    _lifecycleState = LifecycleState.Initialized;
                    RespondResult(id, Initialize(message["params"]));
                }

                return MessageDisposition.Continue;
            }

            if (method == "exit" && !hasId)
            {
                return MessageDisposition.Exit;
            }

            if (hasId)
            {
                SendError(id, -32002, "Server not initialized");
            }

            return MessageDisposition.Continue;
        }

        if (_lifecycleState == LifecycleState.ShutdownRequested)
        {
            if (method == "exit")
            {
                return MessageDisposition.Exit;
            }

            if (hasId)
            {
                SendError(id, -32600, "Server is shutting down");
            }

            return MessageDisposition.Continue;
        }

        if (method == "initialize")
        {
            if (hasId)
            {
                SendError(id, -32600, "Initialize request received after initialization");
            }

            return MessageDisposition.Continue;
        }

        switch (method)
        {
            case "initialized":
                _initializedNotificationReceived = true;
                UpdateWatchedFilesRegistrationIfNeeded();
                return MessageDisposition.Continue;

            case "shutdown":
                lock (_queryGate)
                {
                    _lifecycleState = LifecycleState.ShutdownRequested;
                    CancelAllQueryRequestsLocked();
                }

                CancelAllSessions();
                if (hasId)
                {
                    RespondResult(id, null);
                }

                return MessageDisposition.Continue;

            case "exit":
                return MessageDisposition.Exit;

            case "$/cancelRequest":
                if (message["params"] is JsonObject cancelParameters &&
                    cancelParameters.TryGetPropertyValue("id", out var cancelId))
                {
                    CancelQueryRequest(cancelId);
                }

                if (hasId)
                {
                    RespondResult(id, null);
                }

                return MessageDisposition.Continue;

            case "textDocument/hover":
                if (hasId)
                {
                    StartQueryRequest(id, message["params"], QueryRequestKind.Hover);
                }

                return MessageDisposition.Continue;

            case "textDocument/definition":
                if (hasId)
                {
                    StartQueryRequest(id, message["params"], QueryRequestKind.Definition);
                }

                return MessageDisposition.Continue;

            case "textDocument/typeDefinition":
                if (hasId)
                {
                    StartQueryRequest(id, message["params"], QueryRequestKind.TypeDefinition);
                }

                return MessageDisposition.Continue;

            case "textDocument/references":
                if (hasId)
                {
                    StartQueryRequest(id, message["params"], QueryRequestKind.References);
                }

                return MessageDisposition.Continue;

            case "textDocument/rename":
                if (hasId)
                {
                    StartQueryRequest(id, message["params"], QueryRequestKind.Rename);
                }

                return MessageDisposition.Continue;

            case "textDocument/completion":
                if (hasId)
                {
                    StartQueryRequest(id, message["params"], QueryRequestKind.Completion);
                }

                return MessageDisposition.Continue;

            case "textDocument/signatureHelp":
                if (hasId)
                {
                    StartQueryRequest(id, message["params"], QueryRequestKind.SignatureHelp);
                }

                return MessageDisposition.Continue;

            case "textDocument/documentSymbol":
                if (hasId)
                {
                    StartQueryRequest(id, message["params"], QueryRequestKind.DocumentSymbol);
                }

                return MessageDisposition.Continue;

            case "textDocument/didOpen":
                HandleDidOpen(message["params"]);
                return MessageDisposition.Continue;

            case "textDocument/didChange":
                HandleDidChange(message["params"]);
                return MessageDisposition.Continue;

            case "textDocument/didClose":
                HandleDidClose(message["params"]);
                return MessageDisposition.Continue;

            case "workspace/didChangeWorkspaceFolders":
                HandleWorkspaceFoldersChanged(message["params"]);
                return MessageDisposition.Continue;

            case "workspace/didChangeWatchedFiles":
                HandleDidChangeWatchedFiles(message["params"]);
                return MessageDisposition.Continue;

            default:
                if (hasId)
                {
                    SendError(id, -32601, $"Method not found: {method}");
                }

                return MessageDisposition.Continue;
        }
    }

    private JsonObject Initialize(JsonNode? parametersNode)
    {
        _workspaceRoots.Clear();
        _clientSupportsDynamicWatchedFilesRegistration = SupportsDynamicWatchedFilesRegistration(parametersNode);
        _clientSupportsHierarchicalDocumentSymbols = SupportsHierarchicalDocumentSymbols(parametersNode);
        _initializedNotificationReceived = false;
        _registeredWatchRootsKey = null;
        _activeWatchRegistrationId = null;
        _watchRegistrationRevision = 0;
        if (parametersNode is JsonObject parameters)
        {
            if (parameters["workspaceFolders"] is JsonArray folders)
            {
                foreach (var folderNode in folders)
                {
                    if (folderNode is JsonObject folder &&
                        TryGetString(folder["uri"], out var folderUri) &&
                        FileUri.TryGetFilePath(folderUri, out var folderPath))
                    {
                        AddWorkspaceRoot(folderPath);
                    }
                }
            }

            if (_workspaceRoots.Count == 0 &&
                TryGetString(parameters["rootUri"], out var rootUri) &&
                FileUri.TryGetFilePath(rootUri, out var rootPathFromUri))
            {
                AddWorkspaceRoot(rootPathFromUri);
            }

            if (_workspaceRoots.Count == 0 &&
                TryGetString(parameters["rootPath"], out var rootPathText))
            {
                AddWorkspaceRoot(rootPathText);
            }
        }

        return new JsonObject
        {
            ["capabilities"] = new JsonObject
            {
                // Pinned Go server.go advertises incremental sync (2); tscs keeps Full (1)
                // as the default and enables range sync only for the opt-in host mode.
                ["textDocumentSync"] = _incrementalDiagnostics ? 2 : 1,
                ["positionEncoding"] = "utf-16",
                ["hoverProvider"] = true,
                ["definitionProvider"] = true,
                ["typeDefinitionProvider"] = true,
                ["referencesProvider"] = true,
                ["renameProvider"] = true,
                ["documentSymbolProvider"] = true,
                ["completionProvider"] = new JsonObject
                {
                    ["resolveProvider"] = false,
                    ["triggerCharacters"] = new JsonArray("."),
                },
                ["signatureHelpProvider"] = new JsonObject
                {
                    ["triggerCharacters"] = new JsonArray("(", ",", "<"),
                    ["retriggerCharacters"] = new JsonArray(")"),
                },
                ["workspace"] = new JsonObject
                {
                    ["workspaceFolders"] = new JsonObject
                    {
                        ["supported"] = true,
                        ["changeNotifications"] = true,
                    },
                },
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "tscs-lsp",
                ["version"] = "0.7.0",
            },
        };
    }

    private void HandleDidOpen(JsonNode? parametersNode)
    {
        if (parametersNode is not JsonObject parameters ||
            parameters["textDocument"] is not JsonObject textDocument ||
            !TryGetString(textDocument["uri"], out var uri) ||
            !TryGetString(textDocument["text"], out var text))
        {
            Log("Ignoring malformed textDocument/didOpen notification.");
            return;
        }

        if (!FileUri.TryGetFilePath(uri, out var filePath))
        {
            Log($"Ignoring non-file document URI '{uri}'.");
            return;
        }

        var version = TryGetInt(textDocument["version"], out var parsedVersion) ? parsedVersion : 0;
        if (_documents.TryGetValue(filePath, out var existingDocument))
        {
            CancelInFlightQueriesForDocumentChange(existingDocument.Session);
            existingDocument.Session.OpenPaths.Remove(filePath);
            _documents.Remove(filePath);
            if (existingDocument.Session.OpenPaths.Count == 0)
            {
                StopSession(existingDocument.Session);
            }
            else
            {
                existingDocument.Session.CancelPending();
                ScheduleCompilation(existingDocument.Session, forceCreate: false);
            }
        }

        var projectPath = FindProjectPath(filePath);
        lock (_sessionGate)
        {
            while (true)
            {
                if (!_activeSessions.TryGetValue(projectPath, out var session) || session.IsStopping)
                {
                    session = CreateSession(projectPath);
                    _activeSessions[projectPath] = session;
                    _allSessions.Add(session);
                }

                var document = new OpenDocument
                {
                    FilePath = filePath,
                    Uri = uri,
                    Version = version,
                    Text = text,
                    Session = session,
                };
                session.OpenPaths.Add(filePath);
                _documents.Add(filePath, document);
                // Publish a fresh map so a query task retiring after RunAsync cleanup can
                // finish its lookup against an immutable dictionary instance.
                _documentUris = new Dictionary<string, string>(_documentUris, PathComparer)
                {
                    [filePath] = uri,
                };
                CancelInFlightQueriesForDocumentChange(session);
                if (ScheduleCompilation(session, forceCreate: true, quietIfStopping: true))
                {
                    session.KnownPaths.Add(filePath);
                    break;
                }

                // A close compile committed retirement between the stop check and enqueue.
                // Detach this document and retry on a fresh session; the old worker's exit
                // callback removes only that old session instance.
                session.OpenPaths.Remove(filePath);
                _documents.Remove(filePath);
                if (_activeSessions.TryGetValue(projectPath, out var active) &&
                    ReferenceEquals(active, session))
                {
                    _activeSessions.Remove(projectPath);
                }
            }
        }
    }

    private void HandleDidChange(JsonNode? parametersNode)
    {
        if (_incrementalDiagnostics)
        {
            HandleIncrementalDidChange(parametersNode);
            return;
        }

        if (parametersNode is not JsonObject parameters ||
            parameters["textDocument"] is not JsonObject textDocument ||
            !TryGetString(textDocument["uri"], out var uri) ||
            !TryGetInt(textDocument["version"], out var version) ||
            parameters["contentChanges"] is not JsonArray contentChanges ||
            contentChanges.Count == 0)
        {
            Log("Ignoring malformed textDocument/didChange notification.");
            return;
        }

        string? text = null;
        foreach (var changeNode in contentChanges)
        {
            if (changeNode is JsonObject change && TryGetString(change["text"], out var changeText))
            {
                text = changeText;
            }
        }

        if (text is null)
        {
            Log("Ignoring didChange without full document text; this server advertises Full sync.");
            return;
        }

        if (!FileUri.TryGetFilePath(uri, out var filePath) ||
            !_documents.TryGetValue(filePath, out var document))
        {
            Log($"Ignoring didChange for unopened document '{uri}'.");
            return;
        }

        if (version <= document.Version)
        {
            Log($"Ignoring out-of-order didChange for '{uri}': version {version} <= current version {document.Version}.");
            return;
        }

        document.Version = version;
        document.Text = text;
        CancelInFlightQueriesForDocumentChange(document.Session);
        ScheduleCompilation(document.Session, forceCreate: false);
    }

    private void HandleIncrementalDidChange(JsonNode? parametersNode)
    {
        if (parametersNode is not JsonObject parameters ||
            parameters["textDocument"] is not JsonObject textDocument ||
            !TryGetString(textDocument["uri"], out var uri) ||
            !TryGetInt(textDocument["version"], out var version) ||
            parameters["contentChanges"] is not JsonArray contentChanges ||
            contentChanges.Count == 0)
        {
            Log("Ignoring malformed textDocument/didChange notification.");
            return;
        }

        if (!FileUri.TryGetFilePath(uri, out var filePath) ||
            !_documents.TryGetValue(filePath, out var document))
        {
            Log($"Ignoring didChange for unopened document '{uri}'.");
            return;
        }

        if (version <= document.Version)
        {
            Log($"Ignoring out-of-order didChange for '{uri}': version {version} <= current version {document.Version}.");
            return;
        }

        if (!TextDocumentChangeApplier.TryApply(document.Text, contentChanges, out var text, out var error))
        {
            Log($"Ignoring invalid incremental didChange for '{uri}': {error}.");
            return;
        }

        document.Version = version;
        document.Text = text;
        CancelInFlightQueriesForDocumentChange(document.Session);
        ScheduleCompilation(document.Session, forceCreate: false);
    }

    private void HandleDidClose(JsonNode? parametersNode)
    {
        if (parametersNode is not JsonObject parameters ||
            parameters["textDocument"] is not JsonObject textDocument ||
            !TryGetString(textDocument["uri"], out var uri))
        {
            Log("Ignoring malformed textDocument/didClose notification.");
            return;
        }

        if (!FileUri.TryGetFilePath(uri, out var filePath) ||
            !_documents.Remove(filePath, out var document))
        {
            Log($"Ignoring didClose for unopened document '{uri}'.");
            return;
        }

        var session = document.Session;
        CancelInFlightQueriesForDocumentChange(session);
        session.OpenPaths.Remove(filePath);
        session.CancelPending();
        ScheduleCompilation(
            session,
            forceCreate: false,
            affectedPath: filePath,
            retireAfterCompile: session.OpenPaths.Count == 0,
            refreshFromDisk: true);
    }

    private void HandleWorkspaceFoldersChanged(JsonNode? parametersNode)
    {
        if (parametersNode is not JsonObject parameters ||
            parameters["event"] is not JsonObject changeEvent)
        {
            Log("Ignoring malformed workspace/didChangeWorkspaceFolders notification.");
            return;
        }

        if (changeEvent["removed"] is JsonArray removed)
        {
            foreach (var folderNode in removed)
            {
                if (folderNode is JsonObject folder &&
                    TryGetString(folder["uri"], out var folderUri) &&
                    FileUri.TryGetFilePath(folderUri, out var folderPath))
                {
                    var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
                    _workspaceRoots.RemoveAll(root => PathComparer.Equals(root, fullPath));
                }
            }
        }

        if (changeEvent["added"] is JsonArray added)
        {
            foreach (var folderNode in added)
            {
                if (folderNode is JsonObject folder &&
                    TryGetString(folder["uri"], out var folderUri) &&
                    FileUri.TryGetFilePath(folderUri, out var folderPath))
                {
                    AddWorkspaceRoot(folderPath);
                }
            }
        }

        UpdateWatchedFilesRegistrationIfNeeded();
    }

    private void HandleDidChangeWatchedFiles(JsonNode? parametersNode)
    {
        if (parametersNode is not JsonObject parameters ||
            parameters["changes"] is not JsonArray changes)
        {
            Log("Ignoring malformed workspace/didChangeWatchedFiles notification.");
            return;
        }

        var sessions = new HashSet<ProjectSession>();
        foreach (var changeNode in changes)
        {
            if (changeNode is not JsonObject change ||
                !TryGetString(change["uri"], out var uri) ||
                !FileUri.TryGetFilePath(uri, out var filePath))
            {
                continue;
            }

            foreach (var session in GetActiveSessionsSnapshot())
            {
                if (session.OpenPaths.Count != 0 &&
                    IsRelevantWatchedFile(session, filePath))
                {
                    sessions.Add(session);
                }
            }
        }

        foreach (var session in sessions)
        {
            ScheduleCompilation(session, forceCreate: false, refreshFromDisk: true);
        }
    }

    private void UpdateWatchedFilesRegistrationIfNeeded()
    {
        if (!_clientSupportsDynamicWatchedFilesRegistration ||
            !_initializedNotificationReceived ||
            _lifecycleState != LifecycleState.Initialized ||
            _closing)
        {
            return;
        }

        var roots = GetDynamicWatchRoots();
        var rootsKey = string.Join("\n", roots);
        if (string.Equals(_registeredWatchRootsKey, rootsKey, StringComparison.Ordinal))
        {
            return;
        }

        if (!string.IsNullOrEmpty(_activeWatchRegistrationId))
        {
            // LSP's UnregistrationParams JSON field is spelled "unregisterations".
            SendClientRequest(
                "client/unregisterCapability",
                new JsonObject
                {
                    ["unregisterations"] = new JsonArray(
                        new JsonObject
                        {
                            ["id"] = _activeWatchRegistrationId,
                            ["method"] = "workspace/didChangeWatchedFiles",
                        }),
                });
            _activeWatchRegistrationId = null;
        }

        _registeredWatchRootsKey = rootsKey;
        if (roots.Count == 0)
        {
            return;
        }

        var revision = ++_watchRegistrationRevision;
        var registrationId = $"tscs-lsp-watched-files-{revision}";
        // Registration is bounded to client-declared workspace roots and the same
        // extension filter that gates server-side explicit watched-file notifications.
        var watchers = new JsonArray();
        foreach (var root in roots)
        {
            var baseUri = FileUri.FromPath(root);
            foreach (var extension in RelevantWatchedFileExtensions.OrderBy(static item => item, StringComparer.Ordinal))
            {
                watchers.Add(new JsonObject
                {
                    ["globPattern"] = new JsonObject
                    {
                        ["baseUri"] = baseUri,
                        ["pattern"] = $"**/*{extension}",
                    },
                    ["kind"] = 7,
                });
            }
        }

        _activeWatchRegistrationId = registrationId;
        SendClientRequest(
            "client/registerCapability",
            new JsonObject
            {
                ["registrations"] = new JsonArray(
                    new JsonObject
                    {
                        ["id"] = registrationId,
                        ["method"] = "workspace/didChangeWatchedFiles",
                        ["registerOptions"] = new JsonObject
                        {
                            ["watchers"] = watchers,
                        },
                    }),
            },
            registrationId);
    }

    private List<string> GetDynamicWatchRoots()
    {
        var roots = new List<string>();
        var seen = new HashSet<string>(PathComparer);
        foreach (var root in _workspaceRoots)
        {
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(root);
                if (File.Exists(fullPath))
                {
                    // A file root cannot be promoted to its parent directory: that would
                    // watch paths the client never declared.
                    continue;
                }

                fullPath = Path.TrimEndingDirectorySeparator(fullPath);
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(fullPath) && seen.Add(fullPath))
            {
                roots.Add(fullPath);
            }
        }

        roots.Sort(StringComparer.Ordinal);
        return roots;
    }

    private string SendClientRequest(string method, JsonNode? parameters, string? registrationId = null)
    {
        var id = $"tscs-lsp-request-{Interlocked.Increment(ref _nextServerRequestSequence)}";
        var key = GetRequestKey(JsonValue.Create(id));
        lock (_clientRequestGate)
        {
            _pendingServerRequests[key] = new PendingServerRequest(method, registrationId);
        }

        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
        };
        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        try
        {
            _transport.Send(message);
        }
        catch
        {
            lock (_clientRequestGate)
            {
                _pendingServerRequests.Remove(key);
            }

            throw;
        }

        return id;
    }

    private void HandleClientResponse(bool hasId, JsonNode? idNode, JsonObject message)
    {
        if (!hasId)
        {
            SendError(null, -32600, "Invalid Request");
            return;
        }

        if (idNode is null)
        {
            Log("Ignoring JSON-RPC response with null id.");
            return;
        }

        var key = GetRequestKey(idNode);
        PendingServerRequest? pending;
        lock (_clientRequestGate)
        {
            _pendingServerRequests.Remove(key, out pending);
        }

        if (pending is null)
        {
            Log($"Ignoring JSON-RPC response with unknown id {key}.");
            return;
        }

        var hasResult = message.TryGetPropertyValue("result", out _);
        var hasError = message.TryGetPropertyValue("error", out var errorNode);
        if (hasResult == hasError)
        {
            ClearRejectedRegistration(pending);
            Log($"Ignoring malformed JSON-RPC response for '{pending.Method}'.");
            return;
        }

        if (!hasError)
        {
            return;
        }

        ClearRejectedRegistration(pending);
        if (errorNode is not JsonObject errorObject)
        {
            Log($"Ignoring malformed JSON-RPC error response for '{pending.Method}'.");
            return;
        }

        var errorCode = errorObject["code"]?.ToJsonString() ?? "unknown";
        var errorMessage = TryGetString(errorObject["message"], out var text) ? text : "unknown error";
        Log($"JSON-RPC client request '{pending.Method}' failed ({errorCode}): {errorMessage}");
    }

    private void ClearRejectedRegistration(PendingServerRequest pending)
    {
        if (pending.RegistrationId is null ||
            !string.Equals(_activeWatchRegistrationId, pending.RegistrationId, StringComparison.Ordinal))
        {
            return;
        }

        _activeWatchRegistrationId = null;
        _registeredWatchRootsKey = null;
    }

    private static bool SupportsDynamicWatchedFilesRegistration(JsonNode? parametersNode) =>
        parametersNode is JsonObject parameters &&
        parameters["capabilities"] is JsonObject capabilities &&
        capabilities["workspace"] is JsonObject workspace &&
        workspace["didChangeWatchedFiles"] is JsonObject watchedFiles &&
        watchedFiles["dynamicRegistration"] is JsonValue dynamicRegistration &&
        dynamicRegistration.TryGetValue<bool>(out var supported) &&
        supported;

    private static bool SupportsHierarchicalDocumentSymbols(JsonNode? parametersNode) =>
        parametersNode is JsonObject parameters &&
        parameters["capabilities"] is JsonObject capabilities &&
        capabilities["textDocument"] is JsonObject textDocument &&
        textDocument["documentSymbol"] is JsonObject documentSymbol &&
        documentSymbol["hierarchicalDocumentSymbolSupport"] is JsonValue hierarchical &&
        hierarchical.TryGetValue<bool>(out var supported) &&
        supported;

    private bool IsRelevantWatchedFile(ProjectSession session, string filePath)
    {
        var projectDirectory = Path.GetDirectoryName(session.ProjectPath);
        if (projectDirectory is not null && IsPathWithin(filePath, projectDirectory))
        {
            return true;
        }

        if (session.IsKnownInputPath(
                filePath,
                allowBeforeFirstSnapshot: IsRelevantWatchedFileExtension(filePath)))
        {
            return true;
        }

        return FindContainingWorkspaceRoot(filePath) is not null;
    }

    private static bool IsRelevantWatchedFileExtension(string filePath) =>
        RelevantWatchedFileExtensions.Contains(Path.GetExtension(filePath));

    private bool ScheduleCompilation(
        ProjectSession session,
        bool forceCreate,
        string? affectedPath = null,
        bool retireAfterCompile = false,
        bool refreshFromDisk = false,
        bool quietIfStopping = false)
    {
        var overlay = FileOverlay.Create();
        var openDocuments = new Dictionary<string, OpenDocumentSnapshot>(PathComparer);
        var knownUris = new Dictionary<string, string>(_documentUris, PathComparer);
        var affectedPaths = new List<string>();
        if (affectedPath is not null)
        {
            affectedPaths.Add(affectedPath);
        }

        foreach (var path in session.OpenPaths.OrderBy(static path => path, StringComparer.Ordinal))
        {
            if (!_documents.TryGetValue(path, out var document))
            {
                continue;
            }

            overlay = overlay.WithFile(document.FilePath, document.Text);
            openDocuments.Add(path, new OpenDocumentSnapshot(document.FilePath, document.Uri, document.Version));
        }

        try
        {
            if (session.TryRequestCompile(
                    overlay,
                    forceCreate,
                    openDocuments,
                    knownUris,
                    affectedPaths,
                    retireAfterCompile,
                    refreshFromDisk))
            {
                return true;
            }

            if (!quietIfStopping)
            {
                Log($"Project session '{session.ProjectPath}' is stopping.");
            }

            return false;
        }
        catch (InvalidOperationException exception)
        {
            Log(exception.Message);
            return false;
        }
    }

    private void OnCompiled(
        ProjectSession session,
        CompileRequest request,
        CompilationResult result,
        ProjectSnapshot snapshot)
    {
        var grouped = LspDiagnostics.Build(result, snapshot);
        PublishDiagnostics(session, request, grouped);
    }

    private void OnIncrementalCompiled(
        ProjectSession session,
        CompileRequest request,
        ProjectCompilationOutcome outcome)
    {
        var result = outcome.IncrementalResult
            ?? throw new InvalidOperationException("Incremental project session published a full compilation outcome.");
        var grouped = LspDiagnostics.Build(result, outcome.Snapshot);
        PublishDiagnostics(session, request, grouped);
    }

    private void PublishDiagnostics(
        ProjectSession session,
        CompileRequest request,
        Dictionary<string, List<LspDiagnostic>> grouped)
    {
        var publishPaths = new HashSet<string>(PathComparer);
        if (!request.RetireAfterCompile)
        {
            foreach (var groupedPath in grouped.Keys)
            {
                publishPaths.Add(groupedPath);
            }
        }

        foreach (var openPath in request.OpenDocuments.Keys)
        {
            publishPaths.Add(openPath);
        }

        var affectedPaths = new HashSet<string>(request.AffectedPaths, PathComparer);
        foreach (var affectedPath in request.AffectedPaths)
        {
            publishPaths.Add(affectedPath);
        }

        foreach (var previousPath in session.PublishedDiagnosticPaths)
        {
            publishPaths.Add(previousPath);
        }

        if (request.RetireAfterCompile)
        {
            var retainedPaths = new HashSet<string>(PathComparer);
            foreach (var affectedPath in affectedPaths)
            {
                if (grouped.ContainsKey(affectedPath))
                {
                    retainedPaths.Add(affectedPath);
                }
            }

            session.PublishedDiagnosticPaths = retainedPaths;
        }
        else
        {
            session.PublishedDiagnosticPaths = new HashSet<string>(grouped.Keys, PathComparer);
        }

        foreach (var path in publishPaths.OrderBy(static path => path, StringComparer.Ordinal))
        {
            string uri;
            int? version = null;
            if (request.OpenDocuments.TryGetValue(path, out var openDocument))
            {
                uri = openDocument.Uri;
                version = openDocument.Version;
            }
            else if (request.KnownUris.TryGetValue(path, out var knownUri))
            {
                uri = knownUri;
            }
            else
            {
                try
                {
                    uri = FileUri.FromPath(path);
                }
                catch (Exception exception) when (exception is ArgumentException or UriFormatException or NotSupportedException)
                {
                    Log($"Cannot map diagnostic path '{path}' to a file URI: {exception.Message}");
                    continue;
                }
            }

            var diagnostics = new JsonArray();
            if ((!request.RetireAfterCompile || affectedPaths.Contains(path)) &&
                grouped.TryGetValue(path, out var items))
            {
                foreach (var item in items)
                {
                    diagnostics.Add(item.ToJson());
                }
            }

            var parameters = new JsonObject
            {
                ["uri"] = uri,
                ["diagnostics"] = diagnostics,
            };
            if (version.HasValue)
            {
                parameters["version"] = version.Value;
            }

            _transport.Send(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "textDocument/publishDiagnostics",
                ["params"] = parameters,
            });
        }
    }

    private void OnFailed(ProjectSession session, CompileRequest request, Exception exception)
    {
        var previousPaths = session.PublishedDiagnosticPaths;
        session.PublishedDiagnosticPaths = new HashSet<string>(request.OpenDocuments.Keys, PathComparer);

        foreach (var pair in request.OpenDocuments.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            var document = pair.Value;
            var diagnostic = new LspDiagnostic(
                0,
                0,
                0,
                0,
                1,
                -32002,
                $"Failed to compile project: {exception.Message}");
            var diagnostics = new JsonArray { diagnostic.ToJson() };
            _transport.Send(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "textDocument/publishDiagnostics",
                ["params"] = new JsonObject
                {
                    ["uri"] = document.Uri,
                    ["version"] = document.Version,
                    ["diagnostics"] = diagnostics,
                },
            });
        }

        foreach (var previousPath in previousPaths)
        {
            if (request.OpenDocuments.ContainsKey(previousPath))
            {
                continue;
            }

            try
            {
                var uri = request.KnownUris.TryGetValue(previousPath, out var knownUri)
                    ? knownUri
                    : FileUri.FromPath(previousPath);
                PublishEmptyDiagnostics(uri);
            }
            catch (Exception uriException) when (
                uriException is ArgumentException or UriFormatException or NotSupportedException)
            {
                Log($"Cannot map cleared diagnostic path '{previousPath}' to a file URI: {uriException.Message}");
            }
        }
    }

    private void PublishEmptyDiagnostics(string uri)
    {
        _transport.Send(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "textDocument/publishDiagnostics",
            ["params"] = new JsonObject
            {
                ["uri"] = uri,
                ["diagnostics"] = new JsonArray(),
            },
        });
    }

    private void StartQueryRequest(JsonNode? id, JsonNode? parametersNode, QueryRequestKind kind)
    {
        if (!TryParseQuery(parametersNode, kind, out var request))
        {
            SendError(id, -32602, "Invalid params");
            return;
        }

        if (!_documents.TryGetValue(request.FilePath, out var document))
        {
            RespondResult(id, null);
            return;
        }

        var key = GetRequestKey(id);
        var session = document.Session;
        var state = new QueryRequestState
        {
            Kind = kind,
            FilePath = request.FilePath,
            Session = session,
            Cancellation = new CancellationTokenSource(),
        };
        var frontier = session.LatestSequence;
        session.RequestQueryAnalysis(frontier);
        QueryRequestState? previousToCancel = null;

        lock (_queryGate)
        {
            if (_closing || _lifecycleState != LifecycleState.Initialized)
            {
                state.Cancellation.Dispose();
                return;
            }

            if (_queryRequests.TryGetValue(key, out var previous))
            {
                previous.ReturnNullOnCancellation = true;
                previousToCancel = previous;
            }

            _queryRequests[key] = state;
        }

        if (previousToCancel is not null)
        {
            // Publish the replacement before cancelling so a synchronous cancellation
            // continuation re-entering SendQueryResponse observes the new state and
            // suppresses the superseded request's response.
            CancelNoThrow(previousToCancel.Cancellation);
        }

        // A cached analysis makes every await inside the query path complete
        // synchronously. Dispatch through Task.Run so the stdio loop can keep
        // reading $/cancelRequest, didChange, didClose, and shutdown messages.
        var task = Task.Run(() => RunQueryRequestAsync(key, id, state, session, frontier, request));
        ObserveQueryTaskFault(task, kind, _taskFaultObserver);
        lock (_queryGate)
        {
            state.Task = task;
        }
    }

    private static void ObserveQueryTaskFault(
        Task task,
        QueryRequestKind kind,
        Action<Exception>? observer)
    {
        if (observer is null)
        {
            _ = task.ContinueWith(
                static (Task completed, object? state) =>
                    ObserveQueryTaskFaultCore(completed, (QueryRequestKind)state!, observer: null),
                kind,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return;
        }

        _ = task.ContinueWith(
            static (Task completed, object? state) =>
            {
                var faultState = (QueryFaultObserverState)state!;
                ObserveQueryTaskFaultCore(completed, faultState.Kind, faultState.Observer);
            },
            new QueryFaultObserverState(kind, observer),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static void ObserveQueryTaskFaultCore(
        Task completed,
        QueryRequestKind kind,
        Action<Exception>? observer)
    {
        var exception = completed.Exception;
        if (exception is null)
        {
            return;
        }

        try
        {
            var baseException = exception.GetBaseException();
            Log($"{kind} query task faulted: {baseException.Message}");
            observer?.Invoke(baseException);
        }
        catch
        {
            // Fault observation must never create a new unobserved task failure.
        }
    }

    private static void ObserveCleanupWorkerFault(Task task, Action<Exception>? observer)
    {
        _ = task.ContinueWith(
            static (Task completed, object? state) =>
            {
                var observer = (Action<Exception>?)state;
                var exception = completed.Exception;
                if (exception is null)
                {
                    return;
                }

                try
                {
                    var baseException = exception.GetBaseException();
                    Log($"LSP cleanup worker task faulted: {baseException.Message}");
                    observer?.Invoke(baseException);
                }
                catch
                {
                    // Fault observation must never create a new unobserved task failure.
                }
            },
            observer,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task RunQueryRequestAsync(
        string key,
        JsonNode? id,
        QueryRequestState state,
        ProjectSession session,
        long frontier,
        ParsedQuery request)
    {
        try
        {
            var lease = await session.AcquireAnalysisAsync(frontier, state.Cancellation.Token)
                .ConfigureAwait(false);
            if (lease is null)
            {
                SendQueryResponse(key, state, id, result: null, cancelled: false);
                return;
            }

            using (lease)
            {
                JsonNode? result = state.Kind switch
                {
                    QueryRequestKind.Hover => await lease.HoverAsync(
                        new HoverRequest(request.FilePath, request.Line, request.Character),
                        state.Cancellation.Token).ConfigureAwait(false) is { } hover
                            ? ToHoverResponse(hover)
                            : null,
                    QueryRequestKind.Definition => ToDefinitionResponse(await lease.DefinitionAsync(
                        new DefinitionRequest(request.FilePath, request.Line, request.Character),
                        state.Cancellation.Token).ConfigureAwait(false), state.Cancellation.Token),
                    QueryRequestKind.TypeDefinition => ToTypeDefinitionResponse(await lease.TypeDefinitionAsync(
                        new TypeDefinitionRequest(request.FilePath, request.Line, request.Character),
                        state.Cancellation.Token).ConfigureAwait(false), state.Cancellation.Token),
                    QueryRequestKind.References => ToReferencesResponse(await lease.ReferencesAsync(
                        new ReferencesRequest(
                            request.FilePath,
                            request.Line,
                            request.Character,
                            request.IncludeDeclaration),
                        state.Cancellation.Token).ConfigureAwait(false), state.Cancellation.Token),
                    QueryRequestKind.Rename => ToRenameResponse(await lease.RenameAsync(
                        new RenameRequest(
                            request.FilePath,
                            request.Line,
                            request.Character,
                            request.NewName ?? string.Empty),
                        state.Cancellation.Token).ConfigureAwait(false), state.Cancellation.Token),
                    QueryRequestKind.Completion => ToCompletionResponse(await lease.CompletionAsync(
                        new CompletionRequest(
                            request.FilePath,
                            request.Line,
                            request.Character),
                        state.Cancellation.Token).ConfigureAwait(false), state.Cancellation.Token),
                    QueryRequestKind.SignatureHelp => ToSignatureHelpResponse(await lease.SignatureHelpAsync(
                        new SignatureHelpRequest(
                            request.FilePath,
                            request.Line,
                            request.Character,
                            request.TriggerCharacter,
                            request.IsRetrigger,
                            request.RestrictToSyntacticOwners),
                        state.Cancellation.Token).ConfigureAwait(false), state.Cancellation.Token),
                    QueryRequestKind.DocumentSymbol => ToDocumentSymbolResponse(
                        await lease.DocumentSymbolsAsync(
                            new DocumentSymbolRequest(request.FilePath),
                            state.Cancellation.Token).ConfigureAwait(false),
                        state.Cancellation.Token,
                        ResolveDocumentUri(request.FilePath)),
                    _ => null,
                };
                state.Cancellation.Token.ThrowIfCancellationRequested();
                SendQueryResponse(key, state, id, result, cancelled: false);
            }
        }
        catch (OperationCanceledException)
        {
            SendQueryResponse(key, state, id, result: null, cancelled: true);
        }
        catch (QueryRequestFailedException failure)
        {
            Log($"{state.Kind} request rejected: {failure.Message}");
            SendQueryError(key, state, id, failure.Code, failure.Message);
        }
        catch (ObjectDisposedException)
        {
            SendQueryResponse(key, state, id, result: null, cancelled: false);
        }
        catch (Exception exception)
        {
            Log($"{state.Kind} request failed: {exception.Message}");
            SendQueryResponse(key, state, id, result: null, cancelled: false);
        }
        finally
        {
            lock (_queryGate)
            {
                if (_queryRequests.TryGetValue(key, out var current) && ReferenceEquals(current, state))
                {
                    _queryRequests.Remove(key);
                }

                state.Cancellation.Dispose();
            }
        }
    }

    private void SendQueryResponse(
        string key,
        QueryRequestState state,
        JsonNode? id,
        JsonNode? result,
        bool cancelled)
    {
        lock (_queryGate)
        {
            if (_closing ||
                _lifecycleState != LifecycleState.Initialized ||
                !_queryRequests.TryGetValue(key, out var current) ||
                !ReferenceEquals(current, state))
            {
                return;
            }

            if (cancelled && !state.ReturnNullOnCancellation)
            {
                SendError(id, -32800, "Request cancelled");
            }
            else
            {
                RespondResult(id, result);
            }
        }
    }

    private void SendQueryError(
        string key,
        QueryRequestState state,
        JsonNode? id,
        int code,
        string message)
    {
        lock (_queryGate)
        {
            if (_closing ||
                _lifecycleState != LifecycleState.Initialized ||
                !_queryRequests.TryGetValue(key, out var current) ||
                !ReferenceEquals(current, state))
            {
                return;
            }

            SendError(id, code, message);
        }
    }

    private void CancelQueryRequest(JsonNode? id)
    {
        var key = GetRequestKey(id);
        lock (_queryGate)
        {
            if (_queryRequests.TryGetValue(key, out var state))
            {
                state.ReturnNullOnCancellation = false;
                CancelNoThrow(state.Cancellation);
            }
        }
    }

    private void CancelInFlightQueriesForDocumentChange(ProjectSession session)
    {
        lock (_queryGate)
        {
            foreach (var state in _queryRequests.Values)
            {
                if (ReferenceEquals(state.Session, session))
                {
                    state.ReturnNullOnCancellation = true;
                    CancelNoThrow(state.Cancellation);
                }
            }
        }
    }

    private void CancelAllQueryRequestsLocked()
    {
        foreach (var state in _queryRequests.Values)
        {
            CancelNoThrow(state.Cancellation);
        }
    }

    private void CancelNoThrow(CancellationTokenSource cancellation)
    {
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (AggregateException exception)
        {
            Log($"Query cancellation callback failed: {exception.Message}");
        }
    }

    private static bool TryParseQuery(
        JsonNode? parametersNode,
        QueryRequestKind kind,
        out ParsedQuery request)
    {
        request = null!;
        if (parametersNode is not JsonObject parameters ||
            parameters["textDocument"] is not JsonObject textDocument ||
            !TryGetString(textDocument["uri"], out var uri) ||
            !FileUri.TryGetFilePath(uri, out var filePath))
        {
            return false;
        }

        var line = 0;
        var character = 0;
        if (kind != QueryRequestKind.DocumentSymbol)
        {
            if (parameters["position"] is not JsonObject position ||
                !TryGetInt(position["line"], out line) ||
                line < 0 ||
                !TryGetInt(position["character"], out character) ||
                character < 0)
            {
                return false;
            }
        }

        var includeDeclaration = false;
        if (kind == QueryRequestKind.References)
        {
            if (parameters["context"] is not JsonObject context ||
                context["includeDeclaration"] is not JsonValue includeDeclarationNode ||
                !includeDeclarationNode.TryGetValue<bool>(out includeDeclaration))
            {
                return false;
            }
        }

        string? newName = null;
        if (kind == QueryRequestKind.Rename)
        {
            if (!TryGetString(parameters["newName"], out newName))
            {
                return false;
            }
        }

        string? triggerCharacter = null;
        var isRetrigger = false;
        var triggerKind = 0;
        var restrictToSyntacticOwners = false;
        if (kind == QueryRequestKind.SignatureHelp &&
            parameters["context"] is { } contextNode)
        {
            if (contextNode is not JsonObject context)
            {
                return false;
            }

            if (context.TryGetPropertyValue("triggerCharacter", out var triggerNode) &&
                triggerNode is not null &&
                !TryGetString(triggerNode, out triggerCharacter))
            {
                return false;
            }

            if (context.TryGetPropertyValue("isRetrigger", out var retriggerNode) &&
                retriggerNode is not null &&
                (retriggerNode is not JsonValue retriggerValue ||
                 !retriggerValue.TryGetValue<bool>(out isRetrigger)))
            {
                return false;
            }

            if (context.TryGetPropertyValue("triggerKind", out var triggerKindNode) &&
                triggerKindNode is not null &&
                !TryGetInt(triggerKindNode, out triggerKind))
            {
                return false;
            }

            restrictToSyntacticOwners = !isRetrigger &&
                (triggerKind == 3 || triggerKind == 2 && !string.IsNullOrEmpty(triggerCharacter));
        }

        request = new ParsedQuery(
            filePath,
            line,
            character,
            includeDeclaration,
            newName,
            triggerCharacter,
            isRetrigger,
            restrictToSyntacticOwners);
        return true;
    }

    private JsonNode? ToDefinitionResponse(DefinitionResult result, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return result.Locations.Count == 0 ? null : ToLocationArray(result.Locations, cancellationToken);
    }

    private JsonNode? ToTypeDefinitionResponse(TypeDefinitionResult result, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return result.Locations.Count == 0 ? null : ToLocationArray(result.Locations, cancellationToken);
    }

    private JsonNode ToReferencesResponse(ReferencesResult result, CancellationToken cancellationToken)
    {
        ThrowIfQueryGaps(result.Gaps);
        cancellationToken.ThrowIfCancellationRequested();
        return ToLocationArray(result.Locations, cancellationToken);
    }

    private JsonNode? ToRenameResponse(RenameResult result, CancellationToken cancellationToken)
    {
        ThrowIfQueryGaps(result.Gaps);
        cancellationToken.ThrowIfCancellationRequested();
        if (result.Edits.Count == 0)
        {
            return null;
        }

        var changes = new JsonObject();
        foreach (var group in result.Edits.GroupBy(
                     static edit => edit.FilePath,
                     PathComparer))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var uri = ResolveDocumentUri(group.Key);
            var edits = new JsonArray();
            foreach (var edit in group)
            {
                cancellationToken.ThrowIfCancellationRequested();
                edits.Add(new JsonObject
                {
                    ["range"] = ToRange(edit.Range),
                    ["newText"] = edit.NewText,
                });
            }

            changes[uri] = edits;
        }

        return new JsonObject { ["changes"] = changes };
    }

    private static void ThrowIfQueryGaps(IReadOnlyList<QueryGap> gaps)
    {
        if (gaps.Count == 0)
        {
            return;
        }

        QueryGap? unsupported = null;
        QueryGap? invalid = null;
        QueryGap? other = null;
        foreach (var item in gaps)
        {
            if (item.Kind == QueryGapKind.NoSymbol)
            {
                continue;
            }

            if (item.Kind == QueryGapKind.UnsupportedConstruct)
            {
                unsupported ??= item;
            }
            else if (item.Kind is QueryGapKind.InvalidNewName or QueryGapKind.InvalidPosition)
            {
                invalid ??= item;
            }
            else
            {
                other ??= item;
            }
        }

        var gap = unsupported ?? invalid ?? other;
        if (gap is null)
        {
            return;
        }

        var code = gap.Kind is QueryGapKind.InvalidNewName or QueryGapKind.InvalidPosition
            ? -32602
            : -32803;
        throw new QueryRequestFailedException(code, gap.Message);
    }

    private sealed class QueryRequestFailedException(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }

    private static JsonObject ToCompletionResponse(
        CompletionResult result,
        CancellationToken cancellationToken)
    {
        var items = new JsonArray();
        for (var index = 0; index < result.Items.Count; index++)
        {
            if ((index & 255) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var item = result.Items[index];
            var json = new JsonObject
            {
                ["label"] = item.Label,
                ["kind"] = ToCompletionItemKind(item.Kind),
                ["insertText"] = item.NewText,
                ["textEdit"] = new JsonObject
                {
                    ["range"] = ToRange(item.Range),
                    ["newText"] = item.NewText,
                },
            };
            if (!string.IsNullOrWhiteSpace(item.Detail))
            {
                json["detail"] = item.Detail;
            }

            items.Add(json);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new JsonObject
        {
            ["isIncomplete"] = false,
            ["items"] = items,
        };
    }

    private static JsonNode? ToSignatureHelpResponse(
        SignatureHelpResult result,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (result.Signatures.Count == 0)
        {
            return null;
        }

        var signatures = new JsonArray();
        for (var index = 0; index < result.Signatures.Count; index++)
        {
            if ((index & 255) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var signature = result.Signatures[index];
            var parameters = new JsonArray();
            for (var parameterIndex = 0; parameterIndex < signature.Parameters.Count; parameterIndex++)
            {
                var parameter = signature.Parameters[parameterIndex];
                var parameterJson = new JsonObject
                {
                    ["label"] = parameter.Label,
                };
                if (!string.IsNullOrWhiteSpace(parameter.Documentation))
                {
                    parameterJson["documentation"] = parameter.Documentation;
                }

                parameters.Add(parameterJson);
            }

            var signatureJson = new JsonObject
            {
                ["label"] = signature.Label,
                ["parameters"] = parameters,
            };
            if (!string.IsNullOrWhiteSpace(signature.Documentation))
            {
                signatureJson["documentation"] = signature.Documentation;
            }

            if (signature.ActiveParameter is { } activeParameter && activeParameter >= 0)
            {
                signatureJson["activeParameter"] = activeParameter;
            }

            signatures.Add(signatureJson);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var response = new JsonObject
        {
            ["signatures"] = signatures,
            ["activeSignature"] = Math.Max(0, result.ActiveSignature),
        };
        if (result.ActiveParameter >= 0)
        {
            response["activeParameter"] = result.ActiveParameter;
        }

        return response;
    }

    private static int ToCompletionItemKind(CompletionItemKind kind) => kind switch
    {
        CompletionItemKind.Method => 2,
        CompletionItemKind.Function => 3,
        CompletionItemKind.Property => 10,
        CompletionItemKind.Variable or CompletionItemKind.Parameter => 6,
        CompletionItemKind.Class => 7,
        CompletionItemKind.Interface or CompletionItemKind.TypeAlias => 8,
        CompletionItemKind.Namespace => 9,
        CompletionItemKind.Enum => 13,
        CompletionItemKind.Constant => 21,
        CompletionItemKind.TypeParameter => 25,
        _ => 1,
    };

    private JsonArray ToLocationArray(
        IReadOnlyList<QueryLocation> locations,
        CancellationToken cancellationToken)
    {
        var array = new JsonArray();
        for (var index = 0; index < locations.Count; index++)
        {
            if ((index & 255) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var location = locations[index];
            array.Add(new JsonObject
            {
                ["uri"] = ResolveDocumentUri(location.FilePath),
                ["range"] = ToRange(location.Range),
            });
        }

        cancellationToken.ThrowIfCancellationRequested();
        return array;
    }

    private string ResolveDocumentUri(string filePath)
    {
        var documentUris = _documentUris;
        return documentUris.TryGetValue(filePath, out var uri) ? uri : FileUri.FromPath(filePath);
    }

    private JsonNode ToDocumentSymbolResponse(
        DocumentSymbolResult result,
        CancellationToken cancellationToken,
        string documentUri)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_clientSupportsHierarchicalDocumentSymbols)
        {
            var symbols = new JsonArray();
            foreach (var symbol in result.Symbols)
            {
                cancellationToken.ThrowIfCancellationRequested();
                symbols.Add(ToHierarchicalDocumentSymbol(symbol, cancellationToken));
            }

            return symbols;
        }

        var flatSymbols = new JsonArray();
        AppendFlatDocumentSymbols(
            result.Symbols,
            containerName: null,
            documentUri,
            flatSymbols,
            cancellationToken);
        return flatSymbols;
    }

    private static JsonObject ToHierarchicalDocumentSymbol(
        DocumentSymbolItem symbol,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var children = new JsonArray();
        foreach (var child in symbol.Children)
        {
            cancellationToken.ThrowIfCancellationRequested();
            children.Add(ToHierarchicalDocumentSymbol(child, cancellationToken));
        }

        return new JsonObject
        {
            ["name"] = symbol.Name,
            ["kind"] = (int)symbol.Kind,
            ["range"] = ToRange(symbol.Range),
            ["selectionRange"] = ToRange(symbol.SelectionRange),
            ["children"] = children,
        };
    }

    private static void AppendFlatDocumentSymbols(
        IReadOnlyList<DocumentSymbolItem> symbols,
        string? containerName,
        string documentUri,
        JsonArray output,
        CancellationToken cancellationToken)
    {
        foreach (var symbol in symbols)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = new JsonObject
            {
                ["name"] = symbol.Name,
                ["kind"] = (int)symbol.Kind,
            };
            if (containerName is not null)
            {
                item["containerName"] = containerName;
            }

            item["location"] = new JsonObject
            {
                ["uri"] = documentUri,
                ["range"] = ToRange(symbol.Range),
            };
            output.Add(item);
            if (symbol.Children.Count > 0)
            {
                AppendFlatDocumentSymbols(
                    symbol.Children,
                    symbol.Name,
                    documentUri,
                    output,
                    cancellationToken);
            }
        }
    }

    private static JsonObject ToHoverResponse(HoverResult hover) => new()
    {
        ["contents"] = new JsonObject
        {
            ["kind"] = "plaintext",
            ["value"] = hover.PlainText,
        },
        ["range"] = new JsonObject
        {
            ["start"] = new JsonObject
            {
                ["line"] = hover.Range.StartLine,
                ["character"] = hover.Range.StartCharacter,
            },
            ["end"] = new JsonObject
            {
                ["line"] = hover.Range.EndLine,
                ["character"] = hover.Range.EndCharacter,
            },
        },
    };

    private static JsonObject ToRange(QueryRange range) => new()
    {
        ["start"] = new JsonObject
        {
            ["line"] = range.StartLine,
            ["character"] = range.StartCharacter,
        },
        ["end"] = new JsonObject
        {
            ["line"] = range.EndLine,
            ["character"] = range.EndCharacter,
        },
    };

    private static string GetRequestKey(JsonNode? id) => id?.ToJsonString() ?? "null";

    private string FindProjectPath(string filePath)
    {
        var boundary = FindContainingWorkspaceRoot(filePath);
        var directory = Path.GetDirectoryName(filePath);
        while (!string.IsNullOrEmpty(directory))
        {
            var configPath = Path.Combine(directory, "tsconfig.json");
            if (File.Exists(configPath))
            {
                return Path.GetFullPath(configPath);
            }

            if (boundary is not null && PathComparer.Equals(directory, boundary))
            {
                break;
            }

            var parent = Directory.GetParent(directory)?.FullName;
            if (parent is null || PathComparer.Equals(parent, directory))
            {
                break;
            }

            directory = parent;
        }

        if (boundary is not null &&
            File.Exists(boundary) &&
            boundary.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return boundary;
        }

        var fallbackRoot = boundary ?? Path.GetDirectoryName(filePath) ?? Environment.CurrentDirectory;
        return Path.GetFullPath(Path.Combine(fallbackRoot, "tsconfig.json"));
    }

    private string? FindContainingWorkspaceRoot(string filePath)
    {
        string? best = null;
        foreach (var root in _workspaceRoots)
        {
            if (IsPathWithin(filePath, root) && (best is null || root.Length > best.Length))
            {
                best = root;
            }
        }

        return best;
    }

    private static bool IsPathWithin(string path, string root)
    {
        var fullPath = Path.GetFullPath(path);
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (PathComparer.Equals(fullPath, fullRoot))
        {
            return true;
        }

        var prefix = Path.EndsInDirectorySeparator(fullRoot)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(prefix, PathComparison);
    }

    private void AddWorkspaceRoot(string path)
    {
        try
        {
            var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (!_workspaceRoots.Any(existing => PathComparer.Equals(existing, fullPath)))
            {
                _workspaceRoots.Add(fullPath);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Log($"Ignoring invalid workspace root '{path}': {exception.Message}");
        }
    }

    private string[] StopSession(ProjectSession session)
    {
        var publishedPaths = session.StopAndGetPublishedPaths();
        lock (_sessionGate)
        {
            if (_activeSessions.TryGetValue(session.ProjectPath, out var active) && ReferenceEquals(active, session))
            {
                _activeSessions.Remove(session.ProjectPath);
            }
        }

        return publishedPaths;
    }

    private ProjectSession CreateSession(string projectPath) =>
        _incrementalDiagnostics
            ? new ProjectSession(
                projectPath,
                _compileGate,
                OnIncrementalCompiled,
                OnFailed,
                Log,
                incrementalDiagnostics: true,
                enableExperimentalLocalReuse: _enableExperimentalLocalReuse,
                onExited: RemoveSession)
            : new ProjectSession(
                projectPath,
                _compileGate,
                OnCompiled,
                OnFailed,
                Log,
                onExited: RemoveSession);

    private void RemoveSession(ProjectSession session)
    {
        lock (_sessionGate)
        {
            if (_activeSessions.TryGetValue(session.ProjectPath, out var active) &&
                ReferenceEquals(active, session))
            {
                _activeSessions.Remove(session.ProjectPath);
            }

            _allSessions.Remove(session);

            var retainedPaths = new HashSet<string>(PathComparer);
            foreach (var other in _activeSessions.Values)
            {
                retainedPaths.UnionWith(other.KnownPaths);
            }

            if (session.KnownPaths.Any(path => !retainedPaths.Contains(path)))
            {
                var retainedUris = new Dictionary<string, string>(_documentUris, PathComparer);
                foreach (var path in session.KnownPaths)
                {
                    if (!retainedPaths.Contains(path))
                    {
                        retainedUris.Remove(path);
                    }
                }

                _documentUris = retainedUris;
            }

            session.KnownPaths.Clear();
        }
    }

    private ProjectSession[] GetActiveSessionsSnapshot()
    {
        lock (_sessionGate)
        {
            return _activeSessions.Values.ToArray();
        }
    }

    private Task[] GetCleanupWorkers(Task[] queryTasks)
    {
        lock (_sessionGate)
        {
            return _allSessions.Select(static session => session.Completion)
                .Concat(queryTasks)
                .ToArray();
        }
    }

    private void CancelAllSessions()
    {
        ProjectSession[] sessions;
        lock (_sessionGate)
        {
            sessions = _allSessions.ToArray();
        }

        foreach (var session in sessions)
        {
            session.Stop();
        }
    }

    private void ClearRetainedState()
    {
        lock (_queryGate)
        {
            // Query tasks may still be unwinding after the bounded wait. Keep _closing
            // and lifecycle state set so any late response remains suppressed.
            _queryRequests.Clear();
        }

        lock (_clientRequestGate)
        {
            _pendingServerRequests.Clear();
        }

        lock (_sessionGate)
        {
            _documentUris = new Dictionary<string, string>(PathComparer);
            _allSessions.Clear();
            _activeSessions.Clear();
        }

        _documents.Clear();
        _workspaceRoots.Clear();
        _clientSupportsDynamicWatchedFilesRegistration = false;
        _clientSupportsHierarchicalDocumentSymbols = false;
        _initializedNotificationReceived = false;
        _registeredWatchRootsKey = null;
        _activeWatchRegistrationId = null;
    }

    private void RespondResult(JsonNode? id, JsonNode? result, bool hasId = true)
    {
        if (!hasId)
        {
            return;
        }

        _transport.Send(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["result"] = result,
        });
    }

    private void SendError(JsonNode? id, int code, string message)
    {
        _transport.Send(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message,
            },
        });
    }

    private static bool TryGetString(JsonNode? node, out string value)
    {
        if (node is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var text))
        {
            value = text;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetInt(JsonNode? node, out int value)
    {
        if (node is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue<int>(out value))
            {
                return true;
            }

            if (jsonValue.TryGetValue<long>(out var longValue) &&
                longValue is >= int.MinValue and <= int.MaxValue)
            {
                value = (int)longValue;
                return true;
            }
        }

        value = 0;
        return false;
    }

    private static void Log(string message)
    {
        Console.Error.WriteLine($"[tscs-lsp] {message}");
    }

    private enum MessageDisposition
    {
        Continue,
        Exit,
    }

    private enum LifecycleState
    {
        Uninitialized,
        Initialized,
        ShutdownRequested,
    }

    private enum QueryRequestKind
    {
        Hover,
        Definition,
        TypeDefinition,
        References,
        Rename,
        Completion,
        SignatureHelp,
        DocumentSymbol,
    }

    private sealed class OpenDocument
    {
        public required string FilePath { get; init; }
        public required string Uri { get; init; }
        public required int Version { get; set; }
        public required string Text { get; set; }
        public required ProjectSession Session { get; init; }
    }

    private sealed record ParsedQuery(
        string FilePath,
        int Line,
        int Character,
        bool IncludeDeclaration,
        string? NewName,
        string? TriggerCharacter,
        bool IsRetrigger,
        bool RestrictToSyntacticOwners);

    private sealed record QueryFaultObserverState(
        QueryRequestKind Kind,
        Action<Exception> Observer);

    private sealed record PendingServerRequest(string Method, string? RegistrationId);

    private sealed class QueryRequestState
    {
        public required QueryRequestKind Kind { get; init; }
        public required string FilePath { get; init; }
        public required ProjectSession Session { get; init; }
        public required CancellationTokenSource Cancellation { get; init; }
        public Task? Task { get; set; }
        public bool ReturnNullOnCancellation { get; set; }
    }
}
