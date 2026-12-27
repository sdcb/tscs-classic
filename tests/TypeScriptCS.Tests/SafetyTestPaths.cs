using System.Diagnostics;

namespace TypeScriptCS.Tests;

internal static class SafetyTestPaths
{
    public static string RepoRoot { get; } = FindRepoRoot();

    public static string ConfigurationName { get; } = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ?? "Release";

    public static string OomProbeExecutable => Path.Combine(
        RepoRoot,
        "tests",
        "TypeScriptCS.Tests.OomProbe",
        "bin",
        ConfigurationName,
        "net11.0",
        OperatingSystem.IsWindows() ? "tscs-oom-probe.exe" : "tscs-oom-probe");

    public static string HarnessExecutable => Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "tscs-harness.exe" : "tscs-harness");

    public static string FindPowerShell()
    {
        var executable = OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh";
        var path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(path))
        {
            foreach (var entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(entry.Trim(), executable);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        if (OperatingSystem.IsWindows())
        {
            var powerShellRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell");
            if (Directory.Exists(powerShellRoot))
            {
                foreach (var directory in Directory.GetDirectories(powerShellRoot).OrderDescending())
                {
                    var candidate = Path.Combine(directory, executable);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }

        return executable;
    }

    public static async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(
        ProcessStartInfo startInfo,
        TimeSpan timeout)
    {
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Failed to start {startInfo.FileName}.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var timeoutCts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }

            throw new TimeoutException($"Process '{startInfo.FileName}' timed out after {timeout}.");
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        return (process.ExitCode, stdout, stderr);
    }

    public static async Task<(int ExitCode, string StdOut, byte[] StdErrBytes)> RunProcessRawErrorAsync(
        ProcessStartInfo startInfo,
        TimeSpan timeout)
    {
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Failed to start {startInfo.FileName}.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        using var errorBuffer = new MemoryStream();
        var stderrTask = process.StandardError.BaseStream.CopyToAsync(errorBuffer);
        using var timeoutCts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }

            throw new TimeoutException($"Process '{startInfo.FileName}' timed out after {timeout}.");
        }

        var stdout = await stdoutTask;
        await stderrTask;
        return (process.ExitCode, stdout, errorBuffer.ToArray());
    }

    public static async Task<bool> WaitForPidFileAndExitAsync(string pidFile, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            if (File.Exists(pidFile))
            {
                var text = await File.ReadAllTextAsync(pidFile);
                if (int.TryParse(text.Trim(), out var pid))
                {
                    try
                    {
                        using var process = Process.GetProcessById(pid);
                        if (process.HasExited)
                        {
                            return true;
                        }
                    }
                    catch (ArgumentException)
                    {
                        return true;
                    }
                    catch (InvalidOperationException)
                    {
                        return true;
                    }
                }
            }

            await Task.Delay(50);
        }

        return false;
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException($"Could not locate TypeScriptCS.slnx from '{AppContext.BaseDirectory}'.");
    }
}
