using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TypeScriptCS.LspScenarios;

internal static class PinConstants
{
    public const string GoCommit = "89d5d5b2849a0db0957065889ca58536fa6d2e4a";
    public const string TsgoSha256 = "28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5";
    public const int SchemaVersion = 1;
}

internal sealed record ToolOptions(
    string RepoRoot,
    string TscsLspPath,
    string TsgoPath,
    string GoTreePath,
    string ArtifactRoot,
    string? RequestedRunId,
    int Iterations,
    int Warmup,
    int TimeoutMs,
    int CancelFillerLines,
    int CancelDelayMs,
    int RapidChars,
    bool Quiet);

internal sealed record LspProcessSpec(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    string DisplayName);

internal sealed record LspPosition(int Line, int Character);

internal sealed record LspRange(LspPosition Start, LspPosition End);

internal sealed record RpcError(int Code, string Message);

internal sealed record RpcResponse(int Id, JsonNode? Result, bool HasResult, RpcError? Error, double LatencyMs);

internal sealed record DiagnosticSignature(
    string Path,
    int StartLine,
    int StartCharacter,
    int EndLine,
    int EndCharacter,
    int Severity,
    string Code);

internal sealed record DiagnosticRecord(
    string Path,
    DiagnosticSignature Signature,
    string Message,
    string? Source);

internal sealed record LocationRecord(
    string Path,
    int StartLine,
    int StartCharacter,
    int EndLine,
    int EndCharacter);

internal sealed record RenameEditRecord(string Path, LspRange Range, string NewText);

internal sealed record HoverRecord(bool Present, LspRange? Range, string Text);

internal sealed record LatencyStats(
    int Count,
    double MinMs,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    double MeanMs)
{
    public static LatencyStats? Create(IEnumerable<double> rawValues)
    {
        var values = rawValues.Where(static value => double.IsFinite(value) && value >= 0)
            .OrderBy(static value => value)
            .ToArray();
        if (values.Length == 0)
        {
            return null;
        }

        return new LatencyStats(
            values.Length,
            Round(values[0]),
            Round(PercentileNearestRank(values, 0.50)),
            Round(PercentileNearestRank(values, 0.95)),
            Round(PercentileNearestRank(values, 0.99)),
            Round(values[^1]),
            Round(values.Average()));
    }

    private static double PercentileNearestRank(double[] sorted, double percentile)
    {
        var rank = (int)Math.Ceiling(percentile * sorted.Length);
        var index = Math.Clamp(rank - 1, 0, sorted.Length - 1);
        return sorted[index];
    }

    private static double Round(double value) => Math.Round(value, 4);
}

internal sealed class CounterSnapshot
{
    public long MessagesWritten { get; set; }
    public long MessagesRead { get; set; }
    public long BytesWritten { get; set; }
    public long BytesRead { get; set; }
    public long RequestsSent { get; set; }
    public long ResponsesReceived { get; set; }
    public long NotificationsSent { get; set; }
    public long NotificationsReceived { get; set; }
    public long ServerRequestsReceived { get; set; }
    public long ServerRequestsAnswered { get; set; }
    public long DidOpen { get; set; }
    public long DidChange { get; set; }
    public long DidClose { get; set; }
    public long DiagnosticPushes { get; set; }
    public long DiagnosticPulls { get; set; }
    public long QueryRequests { get; set; }
    public long CancelsSent { get; set; }
    public long CancellationResponses { get; set; }
    public long ServerErrorResponses { get; set; }
    public long MalformedFrames { get; set; }
    public long Timeouts { get; set; }

    public void Add(CounterSnapshot other)
    {
        MessagesWritten += other.MessagesWritten;
        MessagesRead += other.MessagesRead;
        BytesWritten += other.BytesWritten;
        BytesRead += other.BytesRead;
        RequestsSent += other.RequestsSent;
        ResponsesReceived += other.ResponsesReceived;
        NotificationsSent += other.NotificationsSent;
        NotificationsReceived += other.NotificationsReceived;
        ServerRequestsReceived += other.ServerRequestsReceived;
        ServerRequestsAnswered += other.ServerRequestsAnswered;
        DidOpen += other.DidOpen;
        DidChange += other.DidChange;
        DidClose += other.DidClose;
        DiagnosticPushes += other.DiagnosticPushes;
        DiagnosticPulls += other.DiagnosticPulls;
        QueryRequests += other.QueryRequests;
        CancelsSent += other.CancelsSent;
        CancellationResponses += other.CancellationResponses;
        ServerErrorResponses += other.ServerErrorResponses;
        MalformedFrames += other.MalformedFrames;
        Timeouts += other.Timeouts;
    }
}

internal sealed record ResourceSample(
    string Label,
    double AtMs,
    long? WorkingSetBytes,
    long? PrivateMemoryBytes,
    long? PeakWorkingSetBytes,
    double? CpuMs,
    int? ThreadCount,
    int? HandleCount,
    int? ActiveProcesses);

internal sealed record ProcessExitRecord(
    bool Exited,
    int? ExitCode,
    bool ShutdownTimedOut,
    bool ForcedTreeCleanup,
    bool ResourceReclaimed,
    int? ActiveProcesses,
    IReadOnlyList<int> ResidualDescendantPids,
    string GuardKind);

internal static class JsonDefaults
{
    public static readonly JsonNodeOptions NodeOptions = new()
    {
        PropertyNameCaseInsensitive = false,
    };

    public static readonly JsonDocumentOptions DocumentOptions = new()
    {
        MaxDepth = 128,
    };

    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static readonly JsonSerializerOptions CompactSerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    public static JsonNode? ToNode<T>(T value) => JsonSerializer.SerializeToNode(value, SerializerOptions);

    public static string ToCompactJson(JsonNode node) => node.ToJsonString(CompactSerializerOptions);

    public static string GetString(JsonNode? node)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
        {
            return text;
        }

        return node?.ToJsonString() ?? string.Empty;
    }

    public static int? GetInt(JsonNode? node)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue<int>(out var integer))
            {
                return integer;
            }

            if (value.TryGetValue<long>(out var wide) && wide is >= int.MinValue and <= int.MaxValue)
            {
                return (int)wide;
            }
        }

        return null;
    }

    public static string CodeToString(JsonNode? codeNode)
    {
        if (codeNode is JsonValue value)
        {
            if (value.TryGetValue<string>(out var text))
            {
                return text;
            }

            if (value.TryGetValue<int>(out var integer))
            {
                return integer.ToString(CultureInfo.InvariantCulture);
            }

            if (value.TryGetValue<long>(out var wide))
            {
                return wide.ToString(CultureInfo.InvariantCulture);
            }
        }

        return codeNode?.ToJsonString() ?? string.Empty;
    }
}
