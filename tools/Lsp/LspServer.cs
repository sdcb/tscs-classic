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
    private readonly Dictionary<string, OpenDocument> _documents = new(PathComparer);
    private readonly Dictionary<string, ProjectSession> _activeSessions = new(PathComparer);
    private readonly List<ProjectSession> _allSessions = [];
    private readonly List<string> _workspaceRoots = [];
    private bool _shutdownRequested;

    public LspServer(JsonRpcTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    public async Task<int> RunAsync()
    {
        var exitCode = 0;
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
                    exitCode = _shutdownRequested ? 0 : 1;
                    break;
                }
            }
        }
        finally
        {
            CancelAllSessions();
            var workers = _allSessions.Select(static session => session.Completion).ToArray();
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

        if (_shutdownRequested && method != "exit")
        {
            if (hasId)
            {
                SendError(id, -32600, "Server is shutting down");
            }

            return MessageDisposition.Continue;
        }

        switch (method)
        {
            case "initialize":
                RespondResult(id, Initialize(message["params"]), hasId);
                return MessageDisposition.Continue;

            case "initialized":
                return MessageDisposition.Continue;

            case "shutdown":
                _shutdownRequested = true;
                CancelAllSessions();
                if (hasId)
                {
                    RespondResult(id, null);
                }

                return MessageDisposition.Continue;

            case "exit":
                return MessageDisposition.Exit;

            case "$/cancelRequest":
                if (hasId)
                {
                    RespondResult(id, null);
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
        session.OpenPaths.Remove(filePath);
        if (session.OpenPaths.Count == 0)
        {
            var previouslyPublished = StopSession(session);
            PublishEmptyDiagnostics(document.Uri);
            foreach (var previousPath in previouslyPublished)
            {
                if (PathComparer.Equals(previousPath, filePath))
                {
                    continue;
                }

                try
                {
                    PublishEmptyDiagnostics(FileUri.FromPath(previousPath));
                }
                catch (Exception exception) when (
                    exception is ArgumentException or UriFormatException or NotSupportedException)
                {
                    Log($"Cannot map cleared diagnostic path '{previousPath}' to a file URI: {exception.Message}");
                }
            }

            return;
        }

        session.CancelPending();
        PublishEmptyDiagnostics(document.Uri);
        ScheduleCompilation(session, forceCreate: false);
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

    private void ScheduleCompilation(ProjectSession session, bool forceCreate)
    {
        var overlay = FileOverlay.Create();
        var openDocuments = new Dictionary<string, OpenDocumentSnapshot>(PathComparer);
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
            session.RequestCompile(overlay, forceCreate, openDocuments);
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
        var publishPaths = new HashSet<string>(grouped.Keys, PathComparer);
        foreach (var openPath in request.OpenDocuments.Keys)
        {
            publishPaths.Add(openPath);
        }

        foreach (var previousPath in session.PublishedDiagnosticPaths)
        {
            publishPaths.Add(previousPath);
        }

        session.PublishedDiagnosticPaths = new HashSet<string>(grouped.Keys, PathComparer);

        foreach (var path in publishPaths.OrderBy(static path => path, StringComparer.Ordinal))
        {
            string uri;
            int? version = null;
            if (request.OpenDocuments.TryGetValue(path, out var openDocument))
            {
                uri = openDocument.Uri;
                version = openDocument.Version;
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
            if (grouped.TryGetValue(path, out var items))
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
                PublishEmptyDiagnostics(FileUri.FromPath(previousPath));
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

    private sealed class OpenDocument
    {
        public required string FilePath { get; init; }
        public required string Uri { get; init; }
        public required int Version { get; set; }
        public required string Text { get; set; }
        public required ProjectSession Session { get; init; }
    }
}
