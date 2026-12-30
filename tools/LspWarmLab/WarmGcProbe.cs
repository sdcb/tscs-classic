using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TypeScriptCS.LspWarmLab;

internal static partial class WarmGcProbe
{
    public static async Task<WarmGcProbeResult> RunAsync(
        string server,
        int processId,
        string gcDirectory,
        bool enabled,
        CancellationToken cancellationToken)
    {
        var applicable = string.Equals(server, "tscs", StringComparison.Ordinal);
        if (!applicable)
        {
            return new WarmGcProbeResult
            {
                Applicable = false,
                Attempted = false,
                Available = false,
                Reason = "dotnet-gcdump is a .NET diagnostics tool; the pinned Go server is not a .NET target.",
            };
        }

        if (!enabled)
        {
            return new WarmGcProbeResult
            {
                Applicable = true,
                Attempted = false,
                Available = false,
                Reason = "disabled by --no-gc-probe.",
            };
        }

        var version = await RunProcessAsync(
            "dotnet-gcdump",
            ["--version"],
            TimeSpan.FromSeconds(10),
            cancellationToken).ConfigureAwait(false);
        if (!version.Started || version.TimedOut || version.ExitCode != 0)
        {
            return new WarmGcProbeResult
            {
                Applicable = true,
                Attempted = true,
                Available = false,
                Succeeded = false,
                Tool = "dotnet-gcdump",
                Reason = version.Started ? "dotnet-gcdump --version failed or timed out." : "dotnet-gcdump was not found on PATH.",
                Error = version.Error ?? FirstNonEmpty(version.Stderr, version.Stdout),
            };
        }

        Directory.CreateDirectory(gcDirectory);
        var dumpPath = Path.Combine(gcDirectory, $"tscs-{processId}.gcdump");
        var reportPath = Path.Combine(gcDirectory, "heapstat.txt");
        var collectClock = Stopwatch.StartNew();
        var collect = await RunProcessAsync(
            "dotnet-gcdump",
            ["collect", "--process-id", processId.ToString(CultureInfo.InvariantCulture), "--output", dumpPath, "--timeout", "15"],
            TimeSpan.FromSeconds(30),
            cancellationToken).ConfigureAwait(false);
        collectClock.Stop();

        long? dumpBytes = File.Exists(dumpPath) ? new FileInfo(dumpPath).Length : null;
        double? reportDurationMs = null;
        ProcessRunResult? report = null;
        long? totalBytes = null;
        long? totalObjects = null;
        string? reportPreview = null;
        if (collect.ExitCode == 0 && dumpBytes.HasValue)
        {
            var reportClock = Stopwatch.StartNew();
            report = await RunProcessAsync(
                "dotnet-gcdump",
                ["report", dumpPath],
                TimeSpan.FromSeconds(30),
                cancellationToken).ConfigureAwait(false);
            reportClock.Stop();
            reportDurationMs = reportClock.Elapsed.TotalMilliseconds;
            if (report.ExitCode == 0)
            {
                var reportText = report.Stdout;
                await File.WriteAllTextAsync(reportPath, reportText, new UTF8Encoding(false), cancellationToken)
                    .ConfigureAwait(false);
                reportPreview = string.Join("\n", reportText.Split('\n').Take(8));
                (totalBytes, totalObjects) = ParseHeapStatTotals(reportText);
            }
        }

        var succeeded = collect.ExitCode == 0 && dumpBytes.HasValue && report is { ExitCode: 0 };
        var error = succeeded
            ? null
            : string.Join(" | ", new[]
            {
                collect.Error,
                FirstNonEmpty(collect.Stderr, collect.Stdout),
                report?.Error,
                report is null ? null : FirstNonEmpty(report.Stderr, report.Stdout),
            }.Where(static text => !string.IsNullOrWhiteSpace(text)));
        return new WarmGcProbeResult
        {
            Applicable = true,
            Attempted = true,
            Available = true,
            Succeeded = succeeded,
            Tool = "dotnet-gcdump",
            Reason = succeeded ? "post-timing GC heap snapshot collected without perturbing measured operations." : "GC heap snapshot collection failed.",
            CollectDurationMs = collectClock.Elapsed.TotalMilliseconds,
            ReportDurationMs = reportDurationMs,
            CollectExitCode = collect.ExitCode,
            ReportExitCode = report?.ExitCode,
            DumpPath = File.Exists(dumpPath) ? dumpPath : null,
            ReportPath = File.Exists(reportPath) ? reportPath : null,
            DumpBytes = dumpBytes,
            HeapStatTotalBytes = totalBytes,
            HeapStatTotalObjects = totalObjects,
            ReportPreview = reportPreview,
            Error = error,
        };
    }

    private static (long? TotalBytes, long? TotalObjects) ParseHeapStatTotals(string reportText)
    {
        long? totalBytes = null;
        long? totalObjects = null;
        foreach (var line in reportText.Split('\n'))
        {
            if (line.Contains("GC Heap bytes", StringComparison.OrdinalIgnoreCase))
            {
                var match = NumberRegex().Match(line);
                if (match.Success && long.TryParse(
                    match.Value.Replace(",", string.Empty, StringComparison.Ordinal),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var bytes))
                {
                    totalBytes = bytes;
                }

                continue;
            }

            if (line.Contains("GC Heap objects", StringComparison.OrdinalIgnoreCase))
            {
                var match = NumberRegex().Match(line);
                if (match.Success && long.TryParse(
                    match.Value.Replace(",", string.Empty, StringComparison.Ordinal),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var objects))
                {
                    totalObjects = objects;
                }

                continue;
            }

            if (!line.Contains("Total", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var numbers = NumberRegex().Matches(line)
                .Select(static match => long.TryParse(
                    match.Value.Replace(",", string.Empty, StringComparison.Ordinal),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var value)
                    ? value
                    : (long?)null)
                .Where(static value => value.HasValue)
                .Select(static value => value!.Value)
                .ToArray();
            if (numbers.Length >= 2)
            {
                totalBytes = numbers[0];
                totalObjects = numbers[1];
            }
            else if (numbers.Length == 1)
            {
                totalBytes = numbers[0];
            }
        }

        return (totalBytes, totalObjects);
    }

    private static async Task<ProcessRunResult> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process? process = null;
        try
        {
            process = Process.Start(startInfo);
            if (process is null)
            {
                return new ProcessRunResult(false, null, false, string.Empty, string.Empty, "process did not start");
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                return new ProcessRunResult(true, null, true, string.Empty, string.Empty, $"timed out after {timeout.TotalSeconds:0}s");
            }

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return new ProcessRunResult(true, process.ExitCode, false, stdout, stderr, null);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException or OperationCanceledException)
        {
            return new ProcessRunResult(
                process is not null,
                null,
                false,
                string.Empty,
                string.Empty,
                $"{exception.GetType().Name}: {exception.Message}");
        }
        finally
        {
            process?.Dispose();
        }
    }

    private static string? FirstNonEmpty(string primary, string secondary)
    {
        var trimmed = primary.Trim();
        if (trimmed.Length > 0)
        {
            return trimmed;
        }

        trimmed = secondary.Trim();
        return trimmed.Length > 0 ? trimmed : null;
    }

    [GeneratedRegex(@"[0-9][0-9,]*")]
    private static partial Regex NumberRegex();

    private sealed record ProcessRunResult(
        bool Started,
        int? ExitCode,
        bool TimedOut,
        string Stdout,
        string Stderr,
        string? Error);
}
