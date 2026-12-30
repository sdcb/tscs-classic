using System.Diagnostics;
using System.Text.Json;
using TypeScriptCS.Harness;
using TypeScriptCS.Processes;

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

    [Fact]
    public void NoiseControlSummaryUsesActualSampleCountForP95()
    {
        var samples = Enumerable.Range(0, 31)
            .Select(index => new NoisePairSample
            {
                Iteration = index,
                Order = (index & 1) == 0 ? "oracle-first" : "control-first",
                FirstElapsedMs = 100 + index,
                SecondElapsedMs = 100 + index + (index + 1),
                FirstCpuMs = index,
                SecondCpuMs = index + 1,
                FirstPeakWorkingSetBytes = 1024 + index,
                SecondPeakWorkingSetBytes = 2048 + index,
                FirstJobAttachMs = 0.5,
                SecondJobAttachMs = 0.6,
                FirstPostExitCleanupMs = 0.7,
                SecondPostExitCleanupMs = 0.8,
                AbsoluteDifferenceMs = index + 1,
                RelativeDifference = (index + 1) / 100.0,
            })
            .ToArray();

        var summary = NoiseGroupSummary.From(samples);

        Assert.Equal(31, summary.Samples);
        Assert.Equal(30.0, summary.P95AbsoluteDifferenceMs!.Value);
        Assert.Equal(0.30, summary.P95RelativeDifference, 10);
        Assert.Equal(16.0, summary.MedianAbsoluteDifferenceMs);
        Assert.Equal(0.16, summary.MedianRelativeDifference, 10);
        Assert.Equal(31.0, summary.MaxAbsoluteDifferenceMs);
        Assert.NotNull(summary.RawSamples);
        Assert.Equal(31, summary.RawSamples!.Count);
        Assert.Equal("oracle-first", summary.RawSamples[0].Order);
        Assert.Equal("control-first", summary.RawSamples[1].Order);
    }

    [Fact]
    public void FastExitOutOfMemoryClassificationDoesNotRequireAttachedJob()
    {
        const string oomStderr = "Unhandled exception. System.OutOfMemoryException: simulated fast exit";
        Assert.False(TypeScriptCS.Harness.Program.ClassifyCompletedProcessMemoryFailure(
            job: null,
            memoryLimitsRequested: false,
            exitCode: 1,
            standardError: oomStderr));
        Assert.True(TypeScriptCS.Harness.Program.ClassifyCompletedProcessMemoryFailure(
            job: null,
            memoryLimitsRequested: true,
            exitCode: 1,
            standardError: oomStderr));
        Assert.True(TypeScriptCS.Harness.Program.ClassifyCompletedProcessMemoryFailure(
            job: null,
            memoryLimitsRequested: true,
            exitCode: unchecked((int)0xC0000017),
            standardError: null));
        Assert.False(TypeScriptCS.Harness.Program.ClassifyCompletedProcessMemoryFailure(
            job: null,
            memoryLimitsRequested: true,
            exitCode: 1,
            standardError: "ordinary failure"));

        var options = HarnessOptions.Parse(BaseArguments);
        var previousProcessLimit = ProcessTreeJob.DefaultProcessMemoryLimitBytes;
        var previousJobLimit = ProcessTreeJob.DefaultJobMemoryLimitBytes;
        try
        {
            ProcessTreeJob.DefaultProcessMemoryLimitBytes = 128L * 1024 * 1024;
            ProcessTreeJob.DefaultJobMemoryLimitBytes = 0;
            Assert.True(TypeScriptCS.Harness.Program.HasRequestedMemoryLimits(options));
        }
        finally
        {
            ProcessTreeJob.DefaultProcessMemoryLimitBytes = previousProcessLimit;
            ProcessTreeJob.DefaultJobMemoryLimitBytes = previousJobLimit;
        }
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task HarnessAcceptsFastProcessWithMemoryLimitsAndEmitsRawNoiseSamples()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var probe = SafetyTestPaths.OomProbeExecutable;
        var harness = SafetyTestPaths.HarnessExecutable;
        Assert.True(File.Exists(probe), $"Probe not found at '{probe}'.");
        Assert.True(File.Exists(harness), $"Harness not found at '{harness}'.");

        var tempRoot = Path.Combine(Path.GetTempPath(), "tscs-harness-fast-" + Guid.NewGuid().ToString("N"));
        var outputDirectory = Path.Combine(tempRoot, "out");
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
            foreach (var argument in new[]
            {
                "--oracle", probe,
                "--candidate", probe,
                "--samples", "2",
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
            Assert.Equal(0, result.ExitCode);
            var summaryPath = Path.Combine(outputDirectory, "summary.json");
            Assert.True(File.Exists(summaryPath), $"Harness did not write summary.json. stdout: {result.StdOut} stderr: {result.StdErr}");

            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(summaryPath));
            var root = document.RootElement;
            Assert.Equal("pass", root.GetProperty("Status").GetString());
            Assert.True(root.GetProperty("Passed").GetBoolean());
            Assert.False(root.GetProperty("TimedOut").GetBoolean());
            Assert.False(root.GetProperty("RuntimeBudgetExceeded").GetBoolean());
            Assert.False(root.GetProperty("MemoryLimitExceeded").GetBoolean());

            var noiseVersion = root.GetProperty("NoiseControl").GetProperty("Version");
            Assert.Equal(2, noiseVersion.GetProperty("Samples").GetInt32());
            Assert.True(noiseVersion.GetProperty("P95AbsoluteDifferenceMs").GetDouble() >= 0);
            var rawSamples = noiseVersion.GetProperty("RawSamples");
            Assert.Equal(2, rawSamples.GetArrayLength());
            Assert.Equal("oracle-first", rawSamples[0].GetProperty("Order").GetString());
            Assert.Equal("control-first", rawSamples[1].GetProperty("Order").GetString());
            Assert.True(rawSamples[0].GetProperty("FirstJobAttachMs").GetDouble() >= 0);
            Assert.True(rawSamples[0].GetProperty("FirstPostExitCleanupMs").GetDouble() >= 0);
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

    [Trait("Category", "Integration")]
    [Fact]
    public async Task HarnessEnforcesTimeoutWithMemoryLimits()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var probe = SafetyTestPaths.OomProbeExecutable;
        var harness = SafetyTestPaths.HarnessExecutable;
        Assert.True(File.Exists(probe), $"Probe not found at '{probe}'.");
        Assert.True(File.Exists(harness), $"Harness not found at '{harness}'.");

        var tempRoot = Path.Combine(Path.GetTempPath(), "tscs-harness-timeout-" + Guid.NewGuid().ToString("N"));
        var outputDirectory = Path.Combine(tempRoot, "out");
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
            startInfo.Environment["TSCS_OOM_PROBE_MODE"] = "hold-pipes";
            foreach (var argument in new[]
            {
                "--oracle", probe,
                "--candidate", probe,
                "--samples", "1",
                "--warmups", "0",
                "--filter", "^version$",
                "--output", outputDirectory,
                "--timeout-ms", "250",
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
            Assert.True(File.Exists(summaryPath), $"Harness did not write summary.json. stdout: {result.StdOut} stderr: {result.StdErr}");

            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(summaryPath));
            var root = document.RootElement;
            Assert.Equal("fail", root.GetProperty("Status").GetString());
            Assert.False(root.GetProperty("Passed").GetBoolean());
            Assert.True(root.GetProperty("TimedOut").GetBoolean());
            Assert.False(root.GetProperty("RuntimeBudgetExceeded").GetBoolean());
            Assert.False(root.GetProperty("MemoryLimitExceeded").GetBoolean());
            Assert.Contains("timed out after 250 ms", root.GetProperty("Failure").GetString());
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

    [Trait("Category", "Integration")]
    [Theory]
    [InlineData("oom")]
    [InlineData("oom-lingering-child")]
    [InlineData("fast-oom")]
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

    [Fact]
    public void RobustnessToolPayloadIncludesManagedWatchAssemblyAndTracksTampering()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "tscs-harness-payload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var names = new[]
            {
                "tscs.exe",
                "tscs.dll",
                "TypeScriptCS.Core.dll",
                "TypeScriptCS.Watch.Core.dll",
                "tscs.deps.json",
                "tscs.runtimeconfig.json",
            };
            for (var index = 0; index < names.Length; index++)
            {
                File.WriteAllBytes(
                    Path.Combine(root, names[index]),
                    new[] { (byte)(index + 1) });
            }

            var executable = Path.Combine(root, "tscs.dll");
            var before = RobustnessRunner.BuildToolPayload(executable, usesDotnet: true);
            Assert.Contains(before.Entries, static entry => entry.Name == "TypeScriptCS.Watch.Core.dll");

            File.AppendAllText(Path.Combine(root, "TypeScriptCS.Watch.Core.dll"), "tamper");
            var after = RobustnessRunner.BuildToolPayload(executable, usesDotnet: true);
            Assert.NotEqual(before.Digest, after.Digest);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
