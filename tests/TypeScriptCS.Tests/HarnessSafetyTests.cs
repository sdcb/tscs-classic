using System.Diagnostics;
using System.Text.Json;
using TypeScriptCS.Harness;

namespace TypeScriptCS.Tests;

[Collection("ProcessSafety")]
public sealed class HarnessSafetyTests
{
    private static readonly string[] BaseArguments =
    [
        "--oracle", "tsgo.exe",
        "--candidate", "tscs.exe",
    ];

    [Fact]
    public void OptionsDefaultToUnlimitedAndDisableMemoryLimits()
    {
        var options = HarnessOptions.Parse(BaseArguments);

        Assert.Equal(0, options.TimeoutMs);
        Assert.Equal(0, options.MaxRuntimeMs);
        Assert.Equal(0, options.ProcessMemoryLimitBytes);
        Assert.Equal(0, options.JobMemoryLimitBytes);
        Assert.False(options.HasMemoryLimits);
    }

    [Fact]
    public void OptionsParseExplicitBudgetsAndMemoryAlias()
    {
        var options = HarnessOptions.Parse(
        [
            .. BaseArguments,
            "--timeout-ms", "120000",
            "--max-runtime-ms", "1800000",
            "--process-memory-limit-mib", "256",
            "--job-memory-limit-mib", "512",
        ]);

        Assert.Equal(120000, options.TimeoutMs);
        Assert.Equal(1800000, options.MaxRuntimeMs);
        Assert.Equal(256L * 1048576L, options.ProcessMemoryLimitBytes);
        Assert.Equal(512L * 1048576L, options.JobMemoryLimitBytes);
        Assert.True(options.HasMemoryLimits);

        var alias = HarnessOptions.Parse([.. BaseArguments, "--memory-limit-mib", "768"]);
        Assert.Equal(0, alias.ProcessMemoryLimitBytes);
        Assert.Equal(768L * 1048576L, alias.JobMemoryLimitBytes);
        Assert.True(alias.HasMemoryLimits);
    }

    [Theory]
    [InlineData("--timeout-ms", "-1")]
    [InlineData("--max-runtime-ms", "not-a-number")]
    [InlineData("--process-memory-limit-mib", "-1")]
    [InlineData("--job-memory-limit-mib", "8796093022208")]
    [InlineData("--memory-limit-mib", "1.5")]
    public void OptionsRejectInvalidResourceValues(string option, string value)
    {
        var arguments = BaseArguments.Append(option).Append(value).ToArray();
        Assert.Throws<ArgumentException>(() => HarnessOptions.Parse(arguments));
    }

    [Fact]
    public void RuntimeBudgetSelectsSmallerDeadlineAndClassifiesExhaustion()
    {
        var configured = HarnessOptions.Parse(
        [
            .. BaseArguments,
            "--timeout-ms", "250",
            "--max-runtime-ms", "1000",
        ]);
        var elapsedMs = 10L;
        var budget = new RuntimeBudget(configured, () => elapsedMs);

        Assert.True(budget.IsEnabled);
        Assert.Equal(250, budget.GetEffectiveTimeoutMs(250, out var overallDeadline));
        Assert.False(overallDeadline);
        var overallTimeout = budget.GetEffectiveTimeoutMs(0, out overallDeadline);
        Assert.True(overallDeadline);
        Assert.Equal(990, overallTimeout);

        var expired = HarnessOptions.Parse([.. BaseArguments, "--max-runtime-ms", "1"]);
        elapsedMs = 0;
        var expiredBudget = new RuntimeBudget(expired, () => elapsedMs);
        Assert.False(expiredBudget.IsExhausted);
        expiredBudget.ThrowIfExceeded("test harness");
        elapsedMs = 1;
        Assert.True(expiredBudget.IsExhausted);
        var failure = Assert.Throws<HarnessRunFailureException>(() => expiredBudget.ThrowIfExceeded("test harness"));
        Assert.True(failure.RuntimeBudgetExceeded);
        Assert.False(failure.TimedOut);
        Assert.False(failure.MemoryLimitExceeded);
        Assert.Equal("test harness: runtime budget of 1 ms exceeded.", failure.Message);

        var memoryFailure = new HarnessRunFailureException("memory", memoryLimitExceeded: true);
        Assert.True(memoryFailure.MemoryLimitExceeded);
        Assert.False(memoryFailure.TimedOut);
        Assert.False(memoryFailure.RuntimeBudgetExceeded);
    }

    [Fact]
    public void FastProcessExitBeforeMemoryAttachOnlyFailsOnUnsupportedHost()
    {
        var windows = OperatingSystem.IsWindows();
        Assert.False(TypeScriptCS.Harness.Program.ShouldFailMemoryLimitAttach(true, jobAttached: true, processAlreadyExited: false));
        Assert.False(TypeScriptCS.Harness.Program.ShouldFailMemoryLimitAttach(false, jobAttached: false, processAlreadyExited: true));
        Assert.True(TypeScriptCS.Harness.Program.ShouldFailMemoryLimitAttach(true, jobAttached: false, processAlreadyExited: false));
        Assert.Equal(!windows, TypeScriptCS.Harness.Program.ShouldFailMemoryLimitAttach(true, jobAttached: false, processAlreadyExited: true));
    }

    [Trait("Category", "Integration")]
    [Theory]
    [InlineData("oom")]
    [InlineData("oom-lingering-child")]
    public async Task HarnessClassifiesBelowLimitDotNetOutOfMemoryInSummary(string probeMode)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var probe = SafetyTestPaths.OomProbeExecutable;
        Assert.True(File.Exists(probe), $"OOM probe not found at '{probe}'.");
        var harness = SafetyTestPaths.HarnessExecutable;
        Assert.True(File.Exists(harness), $"Harness not found at '{harness}'.");

        var tempRoot = Path.Combine(Path.GetTempPath(), "tscs-harness-oom-" + Guid.NewGuid().ToString("N"));
        var outputDirectory = Path.Combine(tempRoot, "out");
        var pidFile = Path.Combine(tempRoot, "oom-child.pid");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = harness,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.Environment["TSCS_OOM_PROBE_MODE"] = probeMode;
            if (probeMode == "oom-lingering-child")
            {
                startInfo.Environment["TSCS_OOM_PROBE_PIDFILE"] = pidFile;
            }
            foreach (var argument in new[]
            {
                "--oracle", probe,
                "--candidate", probe,
                "--samples", "1",
                "--warmups", "0",
                "--filter", "^version$",
                "--output", outputDirectory,
                "--timeout-ms", "10000",
                "--max-runtime-ms", "30000",
                "--process-memory-limit-mib", "128",
                "--job-memory-limit-mib", "512",
            })
            {
                startInfo.ArgumentList.Add(argument);
            }

            var result = await SafetyTestPaths.RunProcessAsync(startInfo, TimeSpan.FromSeconds(30));
            Assert.Equal(1, result.ExitCode);
            var summaryPath = Path.Combine(outputDirectory, "summary.json");
            Assert.True(
                File.Exists(summaryPath),
                $"Harness did not write summary.json. stdout: {result.StdOut} stderr: {result.StdErr}");

            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(summaryPath));
            var root = document.RootElement;
            Assert.Equal("fail", root.GetProperty("Status").GetString());
            Assert.False(root.GetProperty("Passed").GetBoolean());
            Assert.False(root.GetProperty("TimedOut").GetBoolean());
            Assert.False(root.GetProperty("RuntimeBudgetExceeded").GetBoolean());
            Assert.True(root.GetProperty("MemoryLimitExceeded").GetBoolean());
            Assert.Equal(128L * 1048576L, root.GetProperty("ProcessMemoryLimitBytes").GetInt64());
            Assert.Equal(512L * 1048576L, root.GetProperty("JobMemoryLimitBytes").GetInt64());
            var failure = root.GetProperty("Failure").GetString();
            Assert.NotNull(failure);
            Assert.Contains("memory limit", failure, StringComparison.OrdinalIgnoreCase);
            if (probeMode == "oom-lingering-child")
            {
                Assert.True(
                    await SafetyTestPaths.WaitForPidFileAndExitAsync(pidFile, TimeSpan.FromSeconds(5)),
                    "Harness left a lingering descendant or lost its PID file.");
            }
        }
        finally
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
