using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace TypeScriptCS.LspScenarios;

internal sealed class ScenarioTimeoutException : Exception
{
    public ScenarioTimeoutException(string message)
        : base(message)
    {
    }
}

internal sealed class PendingRequest
{
    private readonly object _gate = new();
    private readonly TaskCompletionSource<RpcResponse> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private double _startMs = -1;

    public PendingRequest(int id, string method)
    {
        Id = id;
        Method = method;
    }

    public int Id { get; }
    public string Method { get; }
    public Task<RpcResponse> Completion => _completion.Task;

    public double StartMs
    {
        get
        {
            lock (_gate)
            {
                return _startMs;
            }
        }
    }

    public void MarkStarted(double timestampMs)
    {
        lock (_gate)
        {
            _startMs = timestampMs;
        }
    }

    public void Complete(RpcResponse response) => _completion.TrySetResult(response);
    public void Fail(Exception exception) => _completion.TrySetException(exception);
    public void Cancel() => _completion.TrySetCanceled();
}

internal sealed record NotificationEntry(long Sequence, string Method, JsonObject? Parameters, double ReceivedAtMs);

internal sealed record PushDiagnosticsObservation(JsonObject Parameters, double ReceivedAtMs, long Sequence);

internal sealed record ProtocolRecord(long Sequence, double AtMs, string Direction, string MessageJson);

internal sealed class LspClient : IAsyncDisposable
{
    private const int MaxHeaderLineBytes = 64 * 1024;
    private const long MaxPayloadBytes = 64L * 1024 * 1024;
    private const int MaxStderrChars = 4 * 1024 * 1024;

    private readonly ProcessMonitor _monitor;
    private readonly Process _process;
    private readonly string _workspaceRoot;
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly object _pendingGate = new();
    private readonly Dictionary<int, PendingRequest> _pending = [];
    private readonly object _notificationGate = new();
    private readonly List<NotificationEntry> _notifications = [];
    private TaskCompletionSource _notificationPulse = CreateSignal();
    private readonly object _statsGate = new();
    private readonly CounterSnapshot _counters = new();
    private readonly Dictionary<string, List<double>> _requestLatencies = new(StringComparer.Ordinal);
    private readonly Channel<ProtocolRecord> _protocolChannel = Channel.CreateUnbounded<ProtocolRecord>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly Task _protocolWriterTask;
    private readonly Task _stderrTask;
    private readonly Task _readerTask;
    private readonly object _evidenceGate = new();
    private Task? _completeEvidenceTask;
    private EndOfStreamException? _readerFault;
    private int _nextId;
    private long _protocolSequence;
    private long _notificationSequence;
    private bool _stdinClosed;

    private LspClient(LspProcessSpec spec, string protocolPath, string stderrPath, string workspaceRoot)
    {
        _workspaceRoot = Path.GetFullPath(workspaceRoot);
        var startInfo = new ProcessStartInfo
        {
            FileName = spec.FileName,
            WorkingDirectory = spec.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in spec.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        _process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true,
        };
        if (!_process.Start())
        {
            throw new InvalidOperationException($"Failed to start {spec.DisplayName}.");
        }

        _monitor = new ProcessMonitor(_process);
        _input = _process.StandardOutput.BaseStream;
        _output = _process.StandardInput.BaseStream;

        Directory.CreateDirectory(Path.GetDirectoryName(protocolPath)!);
        var protocolFile = new FileStream(
            protocolPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.Read,
            bufferSize: 64 * 1024,
            FileOptions.SequentialScan);
        var protocolWriter = new StreamWriter(protocolFile, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _protocolWriterTask = RunProtocolWriterAsync(protocolWriter, _protocolChannel.Reader);
        _stderrTask = RunStderrPumpAsync(_process.StandardError, stderrPath);
        _readerTask = RunReaderLoopAsync();
    }

    public static LspClient Start(
        LspProcessSpec spec,
        string protocolPath,
        string stderrPath,
        string workspaceRoot)
    {
        return new LspClient(spec, protocolPath, stderrPath, workspaceRoot);
    }

    public int ProcessId => _monitor.ProcessId;
    public double NowMs => _monitor.NowMs;

    public long LastNotificationSequence
    {
        get
        {
            lock (_notificationGate)
            {
                return _notificationSequence;
            }
        }
    }

    public ResourceSample SampleResources(string label) => _monitor.Sample(label);

    public CounterSnapshot GetCounters()
    {
        lock (_statsGate)
        {
            return new CounterSnapshot
            {
                MessagesWritten = _counters.MessagesWritten,
                MessagesRead = _counters.MessagesRead,
                BytesWritten = _counters.BytesWritten,
                BytesRead = _counters.BytesRead,
                RequestsSent = _counters.RequestsSent,
                ResponsesReceived = _counters.ResponsesReceived,
                NotificationsSent = _counters.NotificationsSent,
                NotificationsReceived = _counters.NotificationsReceived,
                ServerRequestsReceived = _counters.ServerRequestsReceived,
                ServerRequestsAnswered = _counters.ServerRequestsAnswered,
                DidOpen = _counters.DidOpen,
                DidChange = _counters.DidChange,
                DidClose = _counters.DidClose,
                DiagnosticPushes = _counters.DiagnosticPushes,
                DiagnosticPulls = _counters.DiagnosticPulls,
                QueryRequests = _counters.QueryRequests,
                CancelsSent = _counters.CancelsSent,
                CancellationResponses = _counters.CancellationResponses,
                ServerErrorResponses = _counters.ServerErrorResponses,
                MalformedFrames = _counters.MalformedFrames,
                Timeouts = _counters.Timeouts,
            };
        }
    }

    public Dictionary<string, List<double>> GetRequestLatencies()
    {
        lock (_statsGate)
        {
            return _requestLatencies.ToDictionary(
                static pair => pair.Key,
                static pair => new List<double>(pair.Value),
                StringComparer.Ordinal);
        }
    }

    public async Task<JsonNode?> SendRequestAsync(
        string method,
        JsonNode? parameters,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var response = await RequestResponseAsync(method, parameters, timeout, cancellationToken).ConfigureAwait(false);
        if (response.Error is not null)
        {
            throw new InvalidDataException($"{method} failed with JSON-RPC error {response.Error.Code}: {response.Error.Message}");
        }

        return response.Result;
    }

    public async Task<RpcResponse> RequestResponseAsync(
        string method,
        JsonNode? parameters,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var pending = await BeginRequestAsync(method, parameters, cancellationToken).ConfigureAwait(false);
        return await AwaitRequestAsync(pending, timeout, cancellationToken).ConfigureAwait(false);
    }

    public async Task<PendingRequest> BeginRequestAsync(
        string method,
        JsonNode? parameters,
        CancellationToken cancellationToken = default)
    {
        var id = Interlocked.Increment(ref _nextId);
        var pending = new PendingRequest(id, method);
        lock (_pendingGate)
        {
            _pending.Add(id, pending);
        }

        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
        };
        if (parameters is not null)
        {
            message["params"] = parameters.DeepClone();
        }

        try
        {
            await SendFrameAsync(message, pending, cancellationToken).ConfigureAwait(false);
            return pending;
        }
        catch
        {
            RemovePending(id);
            pending.Cancel();
            throw;
        }
    }

    public async Task<RpcResponse> AwaitRequestAsync(
        PendingRequest pending,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var elapsed = pending.StartMs >= 0 ? Math.Max(0, NowMs - pending.StartMs) : 0;
        var remainingMs = timeout.TotalMilliseconds - elapsed;
        if (remainingMs <= 0)
        {
            RemovePending(pending.Id);
            IncrementTimeout();
            throw new ScenarioTimeoutException(
                $"Timed out after {timeout.TotalMilliseconds:0} ms waiting for {pending.Method} (id {pending.Id}).");
        }

        try
        {
            return await pending.Completion.WaitAsync(TimeSpan.FromMilliseconds(remainingMs), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            RemovePending(pending.Id);
            IncrementTimeout();
            throw new ScenarioTimeoutException(
                $"Timed out after {timeout.TotalMilliseconds:0} ms waiting for {pending.Method} (id {pending.Id}).");
        }
    }

    public Task SendNotificationAsync(string method, JsonNode? parameters, CancellationToken cancellationToken = default)
    {
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
        };
        if (parameters is not null)
        {
            message["params"] = parameters.DeepClone();
        }

        return SendFrameAsync(message, pending: null, cancellationToken);
    }

    public async Task<PushDiagnosticsObservation> WaitForPublishDiagnosticsAsync(
        string uri,
        int? expectedVersion,
        long afterSequence,
        double actionStartMs,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var deadlineMs = NowMs + timeout.TotalMilliseconds;
        var expectedRelative = PathTools.RelativeUri(uri, _workspaceRoot);
        while (true)
        {
            Task pulse;
            lock (_notificationGate)
            {
                foreach (var entry in _notifications)
                {
                    if (entry.Sequence <= afterSequence ||
                        !string.Equals(entry.Method, "textDocument/publishDiagnostics", StringComparison.Ordinal) ||
                        entry.Parameters is null ||
                        !TryMatchDiagnostics(entry.Parameters, expectedRelative, expectedVersion))
                    {
                        continue;
                    }

                    return new PushDiagnosticsObservation(
                        (JsonObject)entry.Parameters.DeepClone(),
                        entry.ReceivedAtMs,
                        entry.Sequence);
                }

                if (_readerFault is not null)
                {
                    throw new EndOfStreamException("LSP server output ended while waiting for diagnostics.", _readerFault);
                }

                pulse = _notificationPulse.Task;
            }

            var remainingMs = deadlineMs - NowMs;
            if (remainingMs <= 0)
            {
                IncrementTimeout();
                throw new ScenarioTimeoutException(
                    $"Timed out after {timeout.TotalMilliseconds:0} ms waiting for publishDiagnostics for {expectedRelative}.");
            }

            try
            {
                await pulse.WaitAsync(TimeSpan.FromMilliseconds(remainingMs), cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                IncrementTimeout();
                throw new ScenarioTimeoutException(
                    $"Timed out after {timeout.TotalMilliseconds:0} ms waiting for publishDiagnostics for {expectedRelative}.");
            }
        }
    }

    public async Task<ProcessExitRecord> ShutdownAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var shutdown = await RequestResponseAsync("shutdown", parameters: null, timeout, cancellationToken).ConfigureAwait(false);
        LastShutdownRequestLatencyMs = shutdown.LatencyMs;
        if (!shutdown.HasResult || shutdown.Result is not null)
        {
            throw new InvalidDataException("shutdown response must contain result: null.");
        }

        await SendExitAndCloseInputAsync(cancellationToken).ConfigureAwait(false);

        var shutdownTimedOut = false;
        var forcedCleanup = false;
        if (!await WaitForProcessExitAsync(timeout, cancellationToken).ConfigureAwait(false))
        {
            shutdownTimedOut = true;
            forcedCleanup = true;
            CloseStandardInput();
            _monitor.TerminateTrackedTree();
            if (!await WaitForProcessExitAsync(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false))
            {
                _monitor.KillViaJobClose();
                await WaitForProcessExitAsync(TimeSpan.FromMilliseconds(500), CancellationToken.None).ConfigureAwait(false);
            }
        }

        if (!shutdownTimedOut)
        {
            var residualCleared = await WaitForTrackedResidualsAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            if (!residualCleared)
            {
                forcedCleanup = true;
                _monitor.TerminateTrackedTree();
                await WaitForTrackedResidualsAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
            }
        }

        if (!await WaitForTaskAsync(_readerTask, TimeSpan.FromMilliseconds(shutdownTimedOut ? 500 : 1500)).ConfigureAwait(false))
        {
            forcedCleanup = true;
            _monitor.TerminateTrackedTree();
            await WaitForTaskAsync(_readerTask, TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
        }

        var exit = _monitor.QueryExit(shutdownTimedOut, forcedCleanup);
        await CompleteEvidenceAsync(force: shutdownTimedOut || forcedCleanup).ConfigureAwait(false);
        return exit;
    }

    public double? LastShutdownRequestLatencyMs { get; private set; }

    public async Task<ProcessExitRecord> ForceStopAsync()
    {
        if (!IsProcessExited())
        {
            _monitor.TerminateTrackedTree();
        }

        CloseStandardInput();
        if (!await WaitForProcessExitAsync(TimeSpan.FromSeconds(1.5), CancellationToken.None).ConfigureAwait(false))
        {
            _monitor.KillViaJobClose();
            await WaitForProcessExitAsync(TimeSpan.FromMilliseconds(500), CancellationToken.None).ConfigureAwait(false);
        }

        if (!await WaitForTrackedResidualsAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false))
        {
            _monitor.TerminateTrackedTree();
            await WaitForTrackedResidualsAsync(TimeSpan.FromMilliseconds(200)).ConfigureAwait(false);
        }

        await WaitForTaskAsync(_readerTask, TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
        var exit = _monitor.QueryExit(shutdownTimedOut: true, forcedTreeCleanup: true);
        await CompleteEvidenceAsync(force: true).ConfigureAwait(false);
        return exit;
    }

    public Task CompleteEvidenceAsync(bool force = false)
    {
        lock (_evidenceGate)
        {
            _completeEvidenceTask ??= CompleteEvidenceCoreAsync(force);
            return _completeEvidenceTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!IsProcessExited())
        {
            await ForceStopAsync().ConfigureAwait(false);
        }
        else
        {
            await CompleteEvidenceAsync(force: false).ConfigureAwait(false);
        }

        CloseStandardInput();
        try
        {
            _input.Dispose();
        }
        catch (IOException)
        {
        }

        _writeGate.Dispose();
        _monitor.Dispose();
    }

    private async Task CompleteEvidenceCoreAsync(bool force)
    {
        await WaitForTaskAsync(_readerTask, TimeSpan.FromMilliseconds(force ? 500 : 1500)).ConfigureAwait(false);
        _protocolChannel.Writer.TryComplete();
        await WaitForTaskAsync(_protocolWriterTask, TimeSpan.FromMilliseconds(1500)).ConfigureAwait(false);
        await WaitForTaskAsync(_stderrTask, TimeSpan.FromMilliseconds(1500)).ConfigureAwait(false);
    }

    private async Task SendFrameAsync(
        JsonObject message,
        PendingRequest? pending,
        CancellationToken cancellationToken)
    {
        var json = JsonDefaults.ToCompactJson(message);
        var payload = Encoding.UTF8.GetBytes(json);
        var headerBytes = Encoding.ASCII.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"Content-Length: {payload.Length}\r\n\r\n"));

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            pending?.MarkStarted(NowMs);
            await _output.WriteAsync(headerBytes, cancellationToken).ConfigureAwait(false);
            await _output.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await _output.FlushAsync(cancellationToken).ConfigureAwait(false);

            var hasMethod = message["method"] is not null;
            var hasId = message["id"] is not null;
            var method = hasMethod ? JsonDefaults.GetString(message["method"]) : string.Empty;
            lock (_statsGate)
            {
                _counters.MessagesWritten++;
                _counters.BytesWritten += headerBytes.Length + payload.Length;
                if (pending is not null)
                {
                    _counters.RequestsSent++;
                    CountOutboundMethodLocked(method, isRequest: true);
                }
                else if (hasMethod && !hasId)
                {
                    _counters.NotificationsSent++;
                    CountOutboundMethodLocked(method, isRequest: false);
                }
            }

            RecordProtocol("c2s", json);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task SendExitAndCloseInputAsync(CancellationToken cancellationToken)
    {
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "exit",
        };
        var json = JsonDefaults.ToCompactJson(message);
        var payload = Encoding.UTF8.GetBytes(json);
        var headerBytes = Encoding.ASCII.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"Content-Length: {payload.Length}\r\n\r\n"));

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _output.Write(headerBytes);
            _output.Write(payload);
            _output.Flush();
            // Close stdin before yielding to the server dispatch loop. Without this synchronous
            // edge, the fixed Go tsgo server can observe exit cancellation before pipe EOF and
            // return exit code 1 after a successful shutdown response.
            CloseStandardInput();
            lock (_statsGate)
            {
                _counters.MessagesWritten++;
                _counters.BytesWritten += headerBytes.Length + payload.Length;
                _counters.NotificationsSent++;
            }

            RecordProtocol("c2s", json);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private void CountOutboundMethodLocked(string method, bool isRequest)
    {
        if (isRequest)
        {
            if (method == "textDocument/diagnostic")
            {
                _counters.DiagnosticPulls++;
            }
            else if (IsQueryMethod(method))
            {
                _counters.QueryRequests++;
            }
            else if (method == "$/cancelRequest")
            {
                _counters.CancelsSent++;
            }

            return;
        }

        switch (method)
        {
            case "textDocument/didOpen":
                _counters.DidOpen++;
                break;
            case "textDocument/didChange":
                _counters.DidChange++;
                break;
            case "textDocument/didClose":
                _counters.DidClose++;
                break;
            case "$/cancelRequest":
                _counters.CancelsSent++;
                break;
        }
    }

    private async Task RunReaderLoopAsync()
    {
        var reader = new FramedReader(_input);
        EndOfStreamException? fault = null;
        try
        {
            while (true)
            {
                var frame = await reader.ReadFrameAsync(CancellationToken.None).ConfigureAwait(false);
                if (frame is null)
                {
                    break;
                }

                var receivedAtMs = NowMs;
                var json = Encoding.UTF8.GetString(frame.Value.Payload);
                RecordProtocol("s2c", json);
                lock (_statsGate)
                {
                    _counters.MessagesRead++;
                    _counters.BytesRead += frame.Value.TotalBytes;
                }

                JsonNode? parsed;
                try
                {
                    parsed = JsonNode.Parse(
                        json,
                        JsonDefaults.NodeOptions,
                        JsonDefaults.DocumentOptions);
                }
                catch (JsonException)
                {
                    lock (_statsGate)
                    {
                        _counters.MalformedFrames++;
                    }

                    continue;
                }

                if (parsed is not JsonObject message)
                {
                    lock (_statsGate)
                    {
                        _counters.MalformedFrames++;
                    }

                    continue;
                }

                if (message["id"] is not null && message["method"] is not null)
                {
                    lock (_statsGate)
                    {
                        _counters.ServerRequestsReceived++;
                    }

                    _ = RespondToServerRequestAsync(
                        message["id"]!.DeepClone(),
                        JsonDefaults.GetString(message["method"]),
                        message["params"]?.DeepClone());
                }
                else if (message["id"] is not null)
                {
                    CompleteResponse(message, receivedAtMs);
                }
                else if (message["method"] is not null)
                {
                    HandleNotification(message, receivedAtMs);
                }
                else
                {
                    lock (_statsGate)
                    {
                        _counters.MalformedFrames++;
                    }
                }
            }
        }
        catch (Exception exception) when (exception is IOException or EndOfStreamException or InvalidDataException or ObjectDisposedException)
        {
            fault = exception as EndOfStreamException ?? new EndOfStreamException(exception.Message, exception);
        }
        finally
        {
            var terminal = fault ?? new EndOfStreamException("LSP server closed stdout before answering pending requests.");
            FailAllPending(terminal);
            lock (_notificationGate)
            {
                _readerFault ??= terminal;
                var signal = _notificationPulse;
                _notificationPulse = CreateSignal();
                signal.TrySetResult();
            }
        }
    }

    private void CompleteResponse(JsonObject message, double receivedAtMs)
    {
        var id = JsonDefaults.GetInt(message["id"]);
        if (id is null)
        {
            lock (_statsGate)
            {
                _counters.MalformedFrames++;
            }

            return;
        }

        PendingRequest? pending;
        lock (_pendingGate)
        {
            if (!_pending.Remove(id.Value, out pending))
            {
                pending = null;
            }
        }

        RpcError? error = null;
        if (message["error"] is JsonObject errorObject)
        {
            error = new RpcError(
                JsonDefaults.GetInt(errorObject["code"]) ?? -32603,
                JsonDefaults.GetString(errorObject["message"]));
        }

        var hasResult = message.TryGetPropertyValue("result", out var resultNode);
        var latencyMs = pending is null ? 0 : Math.Max(0, receivedAtMs - pending.StartMs);
        var response = new RpcResponse(
            id.Value,
            resultNode?.DeepClone(),
            hasResult,
            error,
            latencyMs);

        lock (_statsGate)
        {
            _counters.ResponsesReceived++;
            if (error is not null)
            {
                if (error.Code is -32800 or -32802)
                {
                    _counters.CancellationResponses++;
                }
                else
                {
                    _counters.ServerErrorResponses++;
                }
            }

            if (pending is not null)
            {
                if (!_requestLatencies.TryGetValue(pending.Method, out var samples))
                {
                    samples = [];
                    _requestLatencies.Add(pending.Method, samples);
                }

                samples.Add(latencyMs);
            }
        }

        pending?.Complete(response);
    }

    private void HandleNotification(JsonObject message, double receivedAtMs)
    {
        var method = JsonDefaults.GetString(message["method"]);
        var parameters = message["params"] as JsonObject;
        var parametersClone = parameters is null ? null : (JsonObject)parameters.DeepClone();
        lock (_statsGate)
        {
            _counters.NotificationsReceived++;
            if (method == "textDocument/publishDiagnostics")
            {
                _counters.DiagnosticPushes++;
            }
        }

        lock (_notificationGate)
        {
            var sequence = ++_notificationSequence;
            _notifications.Add(new NotificationEntry(sequence, method, parametersClone, receivedAtMs));
            var signal = _notificationPulse;
            _notificationPulse = CreateSignal();
            signal.TrySetResult();
        }
    }

    private async Task RespondToServerRequestAsync(JsonNode idNode, string method, JsonNode? parameters)
    {
        JsonObject response = new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = idNode,
        };
        switch (method)
        {
            case "workspace/configuration":
                var count = parameters?["items"] is JsonArray items ? items.Count : 0;
                var values = new JsonArray();
                for (var index = 0; index < count; index++)
                {
                    values.Add(null);
                }

                response["result"] = values;
                break;
            case "workspace/applyEdit":
                response["result"] = new JsonObject
                {
                    ["applied"] = false,
                    ["failureReason"] = "lsp-scenarios client is read-only",
                };
                break;
            case "client/registerCapability":
            case "client/unregisterCapability":
            case "window/workDoneProgress/create":
            case "window/showMessageRequest":
            case "workspace/diagnostic/refresh":
            case "workspace/inlayHint/refresh":
            case "workspace/codeLens/refresh":
            case "workspace/semanticTokens/refresh":
            case "workspace/foldingRange/refresh":
                response["result"] = null;
                break;
            default:
                response["error"] = new JsonObject
                {
                    ["code"] = -32601,
                    ["message"] = $"Method not found: {method}",
                };
                break;
        }

        try
        {
            await SendFrameAsync(response, pending: null, CancellationToken.None).ConfigureAwait(false);
            lock (_statsGate)
            {
                _counters.ServerRequestsAnswered++;
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private bool TryMatchDiagnostics(JsonObject parameters, string expectedRelativeUri, int? expectedVersion)
    {
        if (parameters["uri"] is null)
        {
            return false;
        }

        var actualUri = JsonDefaults.GetString(parameters["uri"]);
        var actualRelative = PathTools.RelativeUri(actualUri, _workspaceRoot);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(actualRelative, expectedRelativeUri, comparison))
        {
            return false;
        }

        if (!expectedVersion.HasValue)
        {
            return true;
        }

        return JsonDefaults.GetInt(parameters["version"]) == expectedVersion.Value;
    }

    private void FailAllPending(Exception exception)
    {
        PendingRequest[] pending;
        lock (_pendingGate)
        {
            pending = _pending.Values.ToArray();
            _pending.Clear();
        }

        foreach (var request in pending)
        {
            request.Fail(exception);
        }
    }

    private void RemovePending(int id)
    {
        lock (_pendingGate)
        {
            _pending.Remove(id);
        }
    }

    private void IncrementTimeout()
    {
        lock (_statsGate)
        {
            _counters.Timeouts++;
        }
    }

    private async Task<bool> WaitForTrackedResidualsAsync(TimeSpan timeout)
    {
        var deadlineMs = NowMs + timeout.TotalMilliseconds;
        while (true)
        {
            var active = _monitor.GetActiveProcessCount();
            var residual = _monitor.GetResidualDescendantPids();
            if ((!active.HasValue || active.Value == 0) && residual.Count == 0)
            {
                return true;
            }

            if (NowMs >= deadlineMs)
            {
                return false;
            }

            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    private async Task<bool> WaitForProcessExitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (IsProcessExited())
        {
            return true;
        }

        try
        {
            await _process.WaitForExitAsync(cancellationToken)
                .WaitAsync(timeout, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private static async Task<bool> WaitForTaskAsync(Task task, TimeSpan timeout)
    {
        if (task.IsCompleted)
        {
            return true;
        }

        try
        {
            await task.WaitAsync(timeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or EndOfStreamException or InvalidDataException or ObjectDisposedException)
        {
            return true;
        }
    }

    private bool IsProcessExited()
    {
        try
        {
            return _process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private void CloseStandardInput()
    {
        if (_stdinClosed)
        {
            return;
        }

        _stdinClosed = true;
        try
        {
            _process.StandardInput.Close();
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private void RecordProtocol(string direction, string messageJson)
    {
        var sequence = Interlocked.Increment(ref _protocolSequence);
        _protocolChannel.Writer.TryWrite(
            new ProtocolRecord(sequence, NowMs, direction, messageJson));
    }

    private static async Task RunProtocolWriterAsync(
        StreamWriter writer,
        ChannelReader<ProtocolRecord> reader)
    {
        try
        {
            await foreach (var record in reader.ReadAllAsync().ConfigureAwait(false))
            {
                var line = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{{\"sequence\":{record.Sequence},\"atMs\":{record.AtMs:R},\"direction\":\"{record.Direction}\",\"message\":{record.MessageJson}}}\n");
                await writer.WriteAsync(line).ConfigureAwait(false);
            }
        }
        finally
        {
            await writer.FlushAsync().ConfigureAwait(false);
            await writer.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task RunStderrPumpAsync(StreamReader reader, string stderrPath)
    {
        var builder = new StringBuilder();
        var buffer = new char[4096];
        var truncated = false;
        try
        {
            while (true)
            {
                var read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                var remaining = MaxStderrChars - builder.Length;
                if (remaining > 0)
                {
                    builder.Append(buffer.AsSpan(0, Math.Min(read, remaining)));
                }

                if (read > remaining)
                {
                    truncated = true;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
        }
        finally
        {
            if (truncated)
            {
                builder.Append("\n[stderr truncated at ");
                builder.Append(MaxStderrChars);
                builder.Append(" chars]\n");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(stderrPath)!);
            await File.WriteAllTextAsync(stderrPath, builder.ToString(), new UTF8Encoding(false)).ConfigureAwait(false);
            reader.Dispose();
        }
    }

    private static bool IsQueryMethod(string method) => method is
        "textDocument/hover" or
        "textDocument/definition" or
        "textDocument/typeDefinition" or
        "textDocument/references" or
        "textDocument/rename";

    private static TaskCompletionSource CreateSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class FramedReader
    {
        private readonly Stream _stream;
        private readonly byte[] _buffer = new byte[8192];
        private int _offset;
        private int _count;

        public FramedReader(Stream stream)
        {
            _stream = stream;
        }

        public async Task<(byte[] Payload, int TotalBytes)?> ReadFrameAsync(CancellationToken cancellationToken)
        {
            var headerBytes = 0;
            long? contentLength = null;
            while (true)
            {
                var line = await ReadHeaderLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    if (headerBytes == 0)
                    {
                        return null;
                    }

                    throw new EndOfStreamException("Unexpected end of input in an LSP header.");
                }

                headerBytes += Encoding.ASCII.GetByteCount(line) + 2;
                if (line.Length == 0)
                {
                    break;
                }

                var separator = line.IndexOf(':');
                if (separator <= 0)
                {
                    throw new InvalidDataException($"Malformed LSP header line: {line}");
                }

                var name = line[..separator];
                var value = line[(separator + 1)..].Trim();
                if (!string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (contentLength.HasValue)
                {
                    throw new InvalidDataException("Duplicate Content-Length header.");
                }

                if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ||
                    parsed < 0 ||
                    parsed > MaxPayloadBytes)
                {
                    throw new InvalidDataException($"Invalid Content-Length header: {line}");
                }

                contentLength = parsed;
            }

            if (!contentLength.HasValue)
            {
                throw new InvalidDataException("LSP frame is missing Content-Length.");
            }

            var length = checked((int)contentLength.Value);
            var payload = new byte[length];
            var written = 0;
            while (written < length)
            {
                if (_offset < _count)
                {
                    var take = Math.Min(_count - _offset, length - written);
                    Buffer.BlockCopy(_buffer, _offset, payload, written, take);
                    _offset += take;
                    written += take;
                    if (_offset == _count)
                    {
                        _offset = 0;
                        _count = 0;
                    }

                    continue;
                }

                if (length - written >= _buffer.Length)
                {
                    var read = await _stream.ReadAsync(payload.AsMemory(written), cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        throw new EndOfStreamException("Unexpected end of input in an LSP payload.");
                    }

                    written += read;
                    continue;
                }

                _count = await _stream.ReadAsync(_buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                _offset = 0;
                if (_count == 0)
                {
                    throw new EndOfStreamException("Unexpected end of input in an LSP payload.");
                }
            }

            return (payload, headerBytes + length);
        }

        private async Task<string?> ReadHeaderLineAsync(CancellationToken cancellationToken)
        {
            var bytes = new List<byte>(32);
            while (true)
            {
                var next = await ReadByteAsync(cancellationToken).ConfigureAwait(false);
                if (next < 0)
                {
                    if (bytes.Count == 0)
                    {
                        return null;
                    }

                    throw new EndOfStreamException("Unexpected end of input in an LSP header line.");
                }

                if (next == '\n')
                {
                    break;
                }

                bytes.Add((byte)next);
                if (bytes.Count > MaxHeaderLineBytes)
                {
                    throw new InvalidDataException("LSP header line exceeded the maximum length.");
                }
            }

            if (bytes.Count > 0 && bytes[^1] == '\r')
            {
                bytes.RemoveAt(bytes.Count - 1);
            }

            return Encoding.ASCII.GetString(bytes.ToArray());
        }

        private async ValueTask<int> ReadByteAsync(CancellationToken cancellationToken)
        {
            if (_offset == _count)
            {
                _count = await _stream.ReadAsync(_buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                _offset = 0;
                if (_count == 0)
                {
                    return -1;
                }
            }

            return _buffer[_offset++];
        }
    }
}
