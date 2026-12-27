using System.Diagnostics;
using TypeScriptCS.Processes;

namespace TypeScriptCS.Tests;

[Collection("ProcessSafety")]
public sealed class ProcessTreeJobTests
{
    private const long MiB = 1024L * 1024L;

    private static readonly string WindowsPowerShellPath = Path.Combine(
        Environment.SystemDirectory,
        "WindowsPowerShell",
        "v1.0",
        "powershell.exe");

    [Fact]
    public void NegativeMemoryLimitsAreRejected()
    {
        using var process = Process.GetCurrentProcess();
        Assert.Throws<ArgumentOutOfRangeException>(() => ProcessTreeJob.TryAttach(process, -1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProcessTreeJob.TryAttach(process, 0, -1));
    }

    [Trait("Category", "Integration")]
    [Fact]
    public void LegacyTryAttachUsesZeroDefaultsAndConfiguredDefaults()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var originalProcessLimit = ProcessTreeJob.DefaultProcessMemoryLimitBytes;
        var originalJobLimit = ProcessTreeJob.DefaultJobMemoryLimitBytes;
        try
        {
            ProcessTreeJob.DefaultProcessMemoryLimitBytes = 0;
            ProcessTreeJob.DefaultJobMemoryLimitBytes = 0;
            using (var sleeper = StartSleeper())
            using (var job = Assert.IsType<ProcessTreeJob>(ProcessTreeJob.TryAttach(sleeper)))
            {
                Assert.Equal(0, job.ProcessMemoryLimitBytes);
                Assert.Equal(0, job.JobMemoryLimitBytes);
                Assert.False(job.HasMemoryLimits);
                Assert.False(job.HasMemoryLimitExceeded);
                Assert.False(job.PollLimitNotifications());
                Assert.True(job.TerminateJobObject(0));
                Assert.True(sleeper.WaitForExit(5000));
            }

            ProcessTreeJob.DefaultProcessMemoryLimitBytes = 128 * MiB;
            ProcessTreeJob.DefaultJobMemoryLimitBytes = 256 * MiB;
            using (var sleeper = StartSleeper())
            using (var job = Assert.IsType<ProcessTreeJob>(ProcessTreeJob.TryAttach(sleeper)))
            {
                Assert.Equal(128 * MiB, job.ProcessMemoryLimitBytes);
                Assert.Equal(256 * MiB, job.JobMemoryLimitBytes);
                Assert.True(job.HasMemoryLimits);
                Assert.True(job.TerminateJobObject(0));
                Assert.True(sleeper.WaitForExit(5000));
            }
        }
        finally
        {
            ProcessTreeJob.DefaultProcessMemoryLimitBytes = originalProcessLimit;
            ProcessTreeJob.DefaultJobMemoryLimitBytes = originalJobLimit;
        }
    }

    [Trait("Category", "Integration")]
    [Fact]
    public void UnlimitedProcessTreeJobDoesNotInferOutOfMemory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var sleeper = StartSleeper();
        using var job = Assert.IsType<ProcessTreeJob>(ProcessTreeJob.TryAttach(sleeper, 0, 0));
        Assert.False(job.HasMemoryLimits);
        Assert.False(job.ClassifyMemoryLimitFailure(
            ProcessMemoryLimitDetector.ClrUnhandledExceptionExitCode,
            "Unhandled exception. System.OutOfMemoryException"));
        Assert.False(job.HasMemoryLimitExceeded);
        Assert.False(job.MemoryLimitFailureInferred);
        Assert.True(job.TerminateJobObject(0));
        Assert.True(sleeper.WaitForExit(5000));
    }

    [Trait("Category", "Integration")]
    [Fact]
    public void ActiveLimitRequiresNonzeroExitAndExplicitOutOfMemoryText()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var sleeper = StartSleeper();
        using var job = Assert.IsType<ProcessTreeJob>(ProcessTreeJob.TryAttach(sleeper, 256 * MiB, 512 * MiB));
        Assert.False(job.ClassifyMemoryLimitFailure(0, "test log: out of memory test passed"));
        Assert.False(job.ClassifyMemoryLimitFailure(2, "error: case name out of memory failed"));
        Assert.False(job.ClassifyMemoryLimitFailure(0, "Unhandled exception. System.OutOfMemoryException"));
        Assert.False(job.HasMemoryLimitExceeded);
        Assert.True(job.ClassifyMemoryLimitFailure(1, "Unhandled exception. System.OutOfMemoryException: actual failure"));
        Assert.True(job.HasMemoryLimitExceeded);
        Assert.True(job.MemoryLimitFailureInferred);
        Assert.True(job.TerminateJobObject(0));
        Assert.True(sleeper.WaitForExit(5000));
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task TerminateJobObjectKillsParentAndChildWithoutResidue()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tree = await StartParentChildTreeAsync(attachJob: true);
        try
        {
            Assert.NotNull(tree.Job);
            Assert.True(tree.Job!.TerminateJobObject(42));
            Assert.True(tree.Root.WaitForExit(5000));
            Assert.Equal(42, tree.Root.ExitCode);
            Assert.True(WaitForProcessExit(tree.ChildPid, TimeSpan.FromSeconds(5)));
        }
        finally
        {
            tree.Job?.Dispose();
            CleanupTree(tree);
        }
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task KillIfRunningKillsParentAndChildWithoutResidue()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tree = await StartParentChildTreeAsync();
        try
        {
            ProcessTreeJob.KillIfRunning(tree.Root);
            Assert.True(tree.Root.WaitForExit(5000));
            Assert.True(WaitForProcessExit(tree.ChildPid, TimeSpan.FromSeconds(5)));
        }
        finally
        {
            CleanupTree(tree);
        }
    }

    [Trait("Category", "Integration")]
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExplicitMemoryLimitsAreRecordedAndEnforced(bool triggerProcessLimit)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var processLimit = (triggerProcessLimit ? 128 : 512) * MiB;
        var jobLimit = (triggerProcessLimit ? 512 : 128) * MiB;
        using var process = StartMemoryAllocator();
        Task<string>? stdoutTask = null;
        var stderrTask = process.StandardError.ReadToEndAsync();
        ProcessTreeJob? job = null;
        try
        {
            var ready = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("READY", ready);
            stdoutTask = process.StandardOutput.ReadToEndAsync();

            job = ProcessTreeJob.TryAttach(process, processLimit, jobLimit);
            Assert.NotNull(job);
            Assert.Equal(processLimit, job!.ProcessMemoryLimitBytes);
            Assert.Equal(jobLimit, job.JobMemoryLimitBytes);
            Assert.True(job.HasMemoryLimits);

            process.StandardInput.WriteLine("GO");
            process.StandardInput.Close();

            var deadline = Stopwatch.StartNew();
            while (deadline.Elapsed < TimeSpan.FromSeconds(10))
            {
                if (job.PollLimitNotifications())
                {
                    break;
                }

                if (process.HasExited)
                {
                    job.PollLimitNotifications();
                    break;
                }

                Thread.Sleep(10);
            }

            job.PollLimitNotifications();
            var exitCode = process.HasExited ? process.ExitCode.ToString() : "running";
            var stdoutText = stdoutTask.IsCompletedSuccessfully ? await stdoutTask : "<pending>";
            var stderrText = stderrTask.IsCompletedSuccessfully ? await stderrTask : "<pending>";
            Assert.True(
                job.HasMemoryLimitExceeded,
                $"Expected a memory-limit notification for processLimit={processLimit}, jobLimit={jobLimit}; " +
                $"exitCode={exitCode}, peakProcess={job.PeakProcessMemoryUsedBytes}, peakJob={job.PeakJobMemoryUsedBytes}, " +
                $"processExceeded={job.ProcessMemoryLimitExceeded}, jobExceeded={job.JobMemoryLimitExceeded}, " +
                $"inferred={job.MemoryLimitFailureInferred}, stdout={Truncate(stdoutText)}, stderr={Truncate(stderrText)}.");
            Assert.Equal(triggerProcessLimit, job.ProcessMemoryLimitExceeded);
            Assert.Equal(!triggerProcessLimit, job.JobMemoryLimitExceeded);
            if (!process.HasExited)
            {
                job.TerminateJobObject(137);
            }

            Assert.True(process.WaitForExit(5000));
        }
        finally
        {
            job?.Dispose();
            CleanupProcess(process);
            var pending = stdoutTask is null ? (Task)stderrTask : Task.WhenAll(stdoutTask, stderrTask);
            await Task.WhenAny(pending, Task.Delay(TimeSpan.FromSeconds(5)));
        }
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task ModernDotNetOutOfMemoryBelowPeakThresholdIsClassified()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var probe = SafetyTestPaths.OomProbeExecutable;
        Assert.True(File.Exists(probe), $"OOM probe not found at '{probe}'.");
        var startInfo = new ProcessStartInfo
        {
            FileName = probe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.Environment["TSCS_OOM_PROBE_MODE"] = "oom";

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start OOM probe.");
        using var job = Assert.IsType<ProcessTreeJob>(ProcessTreeJob.TryAttach(process, 128 * MiB, 512 * MiB));
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            job.TerminateJobObject(137);
            process.WaitForExit(5000);
            throw new Xunit.Sdk.XunitException("Modern .NET OOM probe timed out.");
        }

        var stdout = await stdoutTask.WaitAsync(TimeSpan.FromSeconds(5));
        var stderr = await stderrTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(string.Empty, stdout);
        var exitCode = process.ExitCode;
        Assert.Equal(ProcessMemoryLimitDetector.ClrUnhandledExceptionExitCode, exitCode);
        Assert.Contains("OutOfMemoryException", stderr, StringComparison.OrdinalIgnoreCase);
        Assert.False(job.PollLimitNotifications(), "The modern .NET rejection path should not rely on completion-port notifications.");
        Assert.True(
            job.PeakProcessMemoryUsedBytes < 128 * MiB,
            $"Expected peak below limit, got {job.PeakProcessMemoryUsedBytes} bytes.");
        Assert.True(job.ClassifyMemoryLimitFailure(exitCode, stderr));
        Assert.True(job.HasMemoryLimitExceeded);
        Assert.True(job.MemoryLimitFailureInferred);
    }

    private static Process StartSleeper()
    {
        var startInfo = CreatePowerShellStartInfo("Start-Sleep -Seconds 30", redirectOutput: false);
        return Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start Windows PowerShell sleeper.");
    }

    private static Process StartMemoryAllocator()
    {
        const string script = "[Console]::WriteLine('READY'); [Console]::Out.Flush(); [void][Console]::ReadLine(); $chunks = [Collections.Generic.List[byte[]]]::new(); for ($offset = 0; $offset -lt 256; $offset += 4) { $b = [byte[]]::new(4 * 1024 * 1024); for ($i = 0; $i -lt $b.Length; $i += 4096) { $b[$i] = 1 }; $chunks.Add($b) }; Start-Sleep -Seconds 30";
        var startInfo = CreatePowerShellStartInfo(script, redirectOutput: true);
        startInfo.RedirectStandardInput = true;
        return Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start Windows PowerShell memory probe.");
    }

    private static string Truncate(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "<empty>";
        }

        const int maxLength = 400;
        return value.Length <= maxLength ? value : value[..maxLength] + "...";
    }

    private static async Task<TreeProcess> StartParentChildTreeAsync(bool attachJob = false)
    {
        const string script = "$child = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList @('-NoLogo','-NoProfile','-NonInteractive','-Command','Start-Sleep -Seconds 60') -PassThru -WindowStyle Hidden; [Console]::WriteLine(('{0} {1}' -f $PID, $child.Id)); [Console]::Out.Flush(); Start-Sleep -Seconds 60";
        var startInfo = CreatePowerShellStartInfo(script, redirectOutput: true);
        var root = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start Windows PowerShell parent process.");
        var job = attachJob ? ProcessTreeJob.TryAttach(root) : null;
        _ = root.StandardError.ReadToEndAsync();
        var lineTask = root.StandardOutput.ReadLineAsync();
        string? line;
        try
        {
            line = await lineTask.WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (TimeoutException)
        {
            job?.Dispose();
            CleanupProcess(root);
            throw new Xunit.Sdk.XunitException("Timed out waiting for parent/child process IDs.");
        }

        var parts = (line ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], out var rootPid) ||
            !int.TryParse(parts[1], out var childPid))
        {
            job?.Dispose();
            CleanupProcess(root);
            throw new Xunit.Sdk.XunitException($"Unexpected parent/child process line: '{line}'.");
        }

        Assert.Equal(root.Id, rootPid);
        return new TreeProcess(root, childPid, job);
    }

    private static ProcessStartInfo CreatePowerShellStartInfo(string script, bool redirectOutput)
    {
        Assert.True(File.Exists(WindowsPowerShellPath), $"Windows PowerShell not found at '{WindowsPowerShellPath}'.");
        var startInfo = new ProcessStartInfo
        {
            FileName = WindowsPowerShellPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = redirectOutput,
            RedirectStandardError = redirectOutput,
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add(script);
        return startInfo;
    }

    private static bool WaitForProcessExit(int processId, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            try
            {
                using var process = Process.GetProcessById(processId);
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

            Thread.Sleep(25);
        }

        return false;
    }

    private static void CleanupTree(TreeProcess tree)
    {
        CleanupProcess(tree.Root);
        try
        {
            using var child = Process.GetProcessById(tree.ChildPid);
            if (!child.HasExited &&
                string.Equals(child.ProcessName, "powershell", StringComparison.OrdinalIgnoreCase))
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit(5000);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static void CleanupProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
        }
    }

    private sealed record TreeProcess(Process Root, int ChildPid, ProcessTreeJob? Job);
}
