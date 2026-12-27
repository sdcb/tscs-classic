using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Compilation;
using TypeScriptCS.Session;

namespace TypeScriptCS.Lsp;

internal sealed class LspServer
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private readonly JsonRpcTransport _transport;
    private readonly SemaphoreSlim _compileGate = new(1, 1);
    private readonly object _hoverGate = new();
    private readonly Dictionary<string, HoverRequestState> _hoverRequests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OpenDocument> _documents = new(PathComparer);
    private readonly Dictionary<string, ProjectSession> _activeSessions = new(PathComparer);
    private readonly Dictionary<string, string> _documentUris = new(PathComparer);
    private readonly List<ProjectSession> _allSessions = [];
    private readonly List<string> _workspaceRoots = [];
    private LifecycleState _lifecycleState = LifecycleState.Uninitialized;
    private bool _closing;

    public LspServer(JsonRpcTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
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
            Task[] hoverTasks;
            lock (_hoverGate)
            {
                _closing = true;
                CancelAllHoverRequestsLocked();
                hoverTasks = _hoverRequests.Values
                    .Select(static state => state.Task)
                    .Where(static task => task is not null)
                    .Select(static task => task!)
                    .ToArray();
            }

            CancelAllSessions();
            var workers = _allSessions.Select(static session => session.Completion)
                .Concat(hoverTasks)
                .ToArray();
            if (workers.Length > 0)
            {
                var allWorkers = Task.WhenAll(workers);
                await Task.WhenAny(allWorkers, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            }

            _transport.Flush();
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

        if (!TryGetString(message["method"], out var method))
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
                return MessageDisposition.Continue;

            case "shutdown":
                lock (_hoverGate)
                {
                    _lifecycleState = LifecycleState.ShutdownRequested;
                    CancelAllHoverRequestsLocked();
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
                    CancelHoverRequest(cancelId);
                }

                if (hasId)
                {
                    RespondResult(id, null);
                }

                return MessageDisposition.Continue;

            case "textDocument/hover":
                if (hasId)
                {
                    StartHoverRequest(id, message["params"]);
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
                ["textDocumentSync"] = 1,
                ["positionEncoding"] = "utf-16",
                ["hoverProvider"] = true,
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
                ["version"] = "0.4.0",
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
        if (!_activeSessions.TryGetValue(projectPath, out var session))
        {
            session = new ProjectSession(
                projectPath,
                _compileGate,
                OnCompiled,
                OnFailed,
                Log);
            _activeSessions.Add(projectPath, session);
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
        _documentUris[filePath] = uri;
        ScheduleCompilation(session, forceCreate: true);
    }

    private void HandleDidChange(JsonNode? parametersNode)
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
        CancelHoverRequestsForPath(filePath);
        session.OpenPaths.Remove(filePath);
        session.CancelPending();
        ScheduleCompilation(
            session,
            forceCreate: false,
            affectedPath: filePath,
            retireAfterCompile: session.OpenPaths.Count == 0);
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
    }

    private void ScheduleCompilation(
        ProjectSession session,
        bool forceCreate,
        string? affectedPath = null,
        bool retireAfterCompile = false)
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
            session.RequestCompile(
                overlay,
                forceCreate,
                openDocuments,
                knownUris,
                affectedPaths,
                retireAfterCompile);
        }
        catch (InvalidOperationException exception)
        {
            Log(exception.Message);
        }
    }

    private void OnCompiled(
        ProjectSession session,
        CompileRequest request,
        CompilationResult result,
        ProjectSnapshot snapshot)
    {
        var grouped = LspDiagnostics.Build(result, snapshot);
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

    private void StartHoverRequest(JsonNode? id, JsonNode? parametersNode)
    {
        if (!TryParseHover(parametersNode, out var request, out var filePath) ||
            !_documents.TryGetValue(filePath, out var document))
        {
            RespondResult(id, null);
            return;
        }

        var key = GetRequestKey(id);
        var state = new HoverRequestState
        {
            FilePath = filePath,
            Cancellation = new CancellationTokenSource(),
        };
        var frontier = document.Session.LatestSequence;

        lock (_hoverGate)
        {
            if (_closing || _lifecycleState != LifecycleState.Initialized)
            {
                state.Cancellation.Dispose();
                return;
            }

            if (_hoverRequests.TryGetValue(key, out var previous))
            {
                previous.ReturnNullOnCancellation = true;
                CancelNoThrow(previous.Cancellation);
            }

            _hoverRequests[key] = state;
        }

        var task = RunHoverRequestAsync(key, id, state, document.Session, frontier, request);
        lock (_hoverGate)
        {
            state.Task = task;
        }
    }

    private async Task RunHoverRequestAsync(
        string key,
        JsonNode? id,
        HoverRequestState state,
        ProjectSession session,
        long frontier,
        HoverRequest request)
    {
        try
        {
            var lease = await session.AcquireAnalysisAsync(frontier, state.Cancellation.Token)
                .ConfigureAwait(false);
            if (lease is null)
            {
                SendHoverResponse(key, state, id, result: null, cancelled: false);
                return;
            }

            using (lease)
            {
                var hover = await lease.HoverAsync(request, state.Cancellation.Token)
                    .ConfigureAwait(false);
                SendHoverResponse(
                    key,
                    state,
                    id,
                    hover is null ? null : ToHoverResponse(hover),
                    cancelled: false);
            }
        }
        catch (OperationCanceledException)
        {
            SendHoverResponse(key, state, id, result: null, cancelled: true);
        }
        catch (ObjectDisposedException)
        {
            SendHoverResponse(key, state, id, result: null, cancelled: false);
        }
        catch (Exception exception)
        {
            Log($"Hover request failed: {exception.Message}");
            SendHoverResponse(key, state, id, result: null, cancelled: false);
        }
        finally
        {
            lock (_hoverGate)
            {
                if (_hoverRequests.TryGetValue(key, out var current) && ReferenceEquals(current, state))
                {
                    _hoverRequests.Remove(key);
                }

                state.Cancellation.Dispose();
            }
        }
    }

    private void SendHoverResponse(
        string key,
        HoverRequestState state,
        JsonNode? id,
        JsonNode? result,
        bool cancelled)
    {
        lock (_hoverGate)
        {
            if (_closing ||
                _lifecycleState != LifecycleState.Initialized ||
                !_hoverRequests.TryGetValue(key, out var current) ||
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

    private void CancelHoverRequest(JsonNode? id)
    {
        var key = GetRequestKey(id);
        lock (_hoverGate)
        {
            if (_hoverRequests.TryGetValue(key, out var state))
            {
                state.ReturnNullOnCancellation = false;
                CancelNoThrow(state.Cancellation);
            }
        }
    }

    private void CancelHoverRequestsForPath(string filePath)
    {
        lock (_hoverGate)
        {
            foreach (var state in _hoverRequests.Values)
            {
                if (PathComparer.Equals(state.FilePath, filePath))
                {
                    state.ReturnNullOnCancellation = true;
                    CancelNoThrow(state.Cancellation);
                }
            }
        }
    }

    private void CancelAllHoverRequestsLocked()
    {
        foreach (var state in _hoverRequests.Values)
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
            Log($"Hover cancellation callback failed: {exception.Message}");
        }
    }

    private static bool TryParseHover(
        JsonNode? parametersNode,
        out HoverRequest request,
        out string filePath)
    {
        request = null!;
        filePath = string.Empty;
        if (parametersNode is not JsonObject parameters ||
            parameters["textDocument"] is not JsonObject textDocument ||
            !TryGetString(textDocument["uri"], out var uri) ||
            parameters["position"] is not JsonObject position ||
            !TryGetInt(position["line"], out var line) ||
            !TryGetInt(position["character"], out var character) ||
            !FileUri.TryGetFilePath(uri, out filePath))
        {
            return false;
        }

        request = new HoverRequest(filePath, line, character);
        return true;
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
        if (_activeSessions.TryGetValue(session.ProjectPath, out var active) && ReferenceEquals(active, session))
        {
            _activeSessions.Remove(session.ProjectPath);
        }

        return publishedPaths;
    }

    private void CancelAllSessions()
    {
        foreach (var session in _allSessions)
        {
            session.Stop();
        }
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

    private sealed class OpenDocument
    {
        public required string FilePath { get; init; }
        public required string Uri { get; init; }
        public required int Version { get; set; }
        public required string Text { get; set; }
        public required ProjectSession Session { get; init; }
    }

    private sealed class HoverRequestState
    {
        public required string FilePath { get; init; }
        public required CancellationTokenSource Cancellation { get; init; }
        public Task? Task { get; set; }
        public bool ReturnNullOnCancellation { get; set; }
    }
}
