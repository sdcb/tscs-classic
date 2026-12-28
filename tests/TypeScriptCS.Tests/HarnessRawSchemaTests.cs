using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TypeScriptCS.Harness;
using TypeScriptCS.Processes;

namespace TypeScriptCS.Tests;

[Collection("ProcessSafety")]
public sealed class HarnessRawSchemaTests
{
    [Fact]
    public void HarnessReportRoundTripsV2RawSamplesAndSelfIdentity()
    {
        var identity = HarnessIdentity.Capture();
        var measured = Enumerable.Range(0, 2)
            .Select(index => CreateWorkloadPairSample(index, "measured", (index & 1) == 0 ? "oracle-first" : "candidate-first"))
            .ToList();
        var warmup = new List<WorkloadPairSample>
        {
            CreateWorkloadPairSample(0, "warmup", "oracle-first"),
        };
        var noiseMeasured = Enumerable.Range(0, 2)
            .Select(index => CreateNoisePairSample(index, "measured", index == 0 ? "oracle-first" : "control-first"))
            .ToList();
        var noiseWarmup = new List<NoisePairSample>
        {
            CreateNoisePairSample(0, "warmup", "oracle-first"),
        };
        const string sha = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
        var report = new HarnessReport
        {
            TimestampUtc = new DateTimeOffset(2026, 12, 28, 6, 0, 0, TimeSpan.Zero),
            HarnessSchemaVersion = HarnessIdentity.SchemaVersion,
            TimingProtocolVersion = HarnessIdentity.TimingProtocolVersion,
            HarnessExecutableSha256 = identity.ExecutableSha256,
            HarnessDllSha256 = identity.DllSha256,
            HarnessDepsSha256 = identity.DepsSha256,
            HarnessRuntimeConfigSha256 = identity.RuntimeConfigSha256,
            HarnessExecutableBytes = identity.ExecutableBytes,
            HarnessDllBytes = identity.DllBytes,
            HarnessDepsBytes = identity.DepsBytes,
            HarnessRuntimeConfigBytes = identity.RuntimeConfigBytes,
            HarnessAssemblyMvid = identity.AssemblyMvid,
            HarnessSourceCommit = identity.SourceCommit,
            HarnessInformationalVersion = identity.InformationalVersion,
            HarnessAssemblyVersion = identity.AssemblyVersion,
            HarnessIdentityUnchangedDuringRun = true,
            StopwatchFrequencyHz = identity.StopwatchFrequencyHz,
            OracleExecutable = "oracle.exe",
            CandidateExecutable = "candidate.exe",
            OracleExecutableBytes = 123,
            CandidateExecutableBytes = 456,
            OracleExecutableSha256 = sha,
            CandidateExecutableSha256 = sha,
            OraclePayloadDigest = sha,
            CandidatePayloadDigest = sha,
            OraclePayload = [new RobustnessPayloadEntry { Name = "oracle.exe", SizeBytes = 123, Sha256 = sha }],
            CandidatePayload = [new RobustnessPayloadEntry { Name = "candidate.exe", SizeBytes = 456, Sha256 = sha }],
            OraclePayloadUnchangedDuringRun = true,
            CandidatePayloadUnchangedDuringRun = true,
            Samples = 31,
            Warmups = 9,
            ServerGc = false,
            CandidateUsesDotnet = false,
            Machine = new MachineInfo
            {
                MachineName = "TEST",
                OperatingSystem = "TestOS",
                ProcessArchitecture = "X64",
                LogicalProcessorCount = 8,
                DotnetVersion = "11.0.0",
            },
            Workloads =
            [
                new WorkloadSummary
                {
                    Name = "version",
                    OracleElapsedMs = MetricSummary.From([10.0, 11.0]),
                    CandidateElapsedMs = MetricSummary.From([10.5, 11.5]),
                    OracleCpuMs = MetricSummary.From([1.0, 1.1]),
                    CandidateCpuMs = MetricSummary.From([1.2, 1.3]),
                    OraclePeakWorkingSetBytes = MetricSummary.From([1024, 2048]),
                    CandidatePeakWorkingSetBytes = MetricSummary.From([3072, 4096]),
                    ElapsedRatio = 1.05,
                    OutputFingerprint = sha,
                    RawSamples = measured,
                    WarmupSamples = warmup,
                },
            ],
            NoiseControl = new NoiseControlSummary
            {
                Version = NoiseGroupSummary.From(noiseMeasured, noiseWarmup, "oracle", sha),
                Medium = NoiseGroupSummary.CreateEmpty(),
                Declarations = NoiseGroupSummary.CreateEmpty(),
                HugeFile = NoiseGroupSummary.CreateEmpty(),
            },
            Status = "pass",
            Passed = true,
            TimedOut = false,
            RuntimeBudgetExceeded = false,
            MemoryLimitExceeded = false,
            TimeoutMs = 120000,
            MaxRuntimeMs = 1800000,
            ProcessMemoryLimitBytes = 2147483648,
            JobMemoryLimitBytes = 4294967296,
        };

        var json = JsonSerializer.Serialize(report, HarnessJsonContext.Default.HarnessReport);
        Assert.Contains("\"HarnessSchemaVersion\": 2", json, StringComparison.Ordinal);
        Assert.Contains("\"TimingProtocolVersion\": 2", json, StringComparison.Ordinal);
        Assert.Contains("\"RawSamples\"", json, StringComparison.Ordinal);
        Assert.Contains("\"WarmupSamples\"", json, StringComparison.Ordinal);
        Assert.Contains("\"FirstBackend\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Declarations\"", json, StringComparison.Ordinal);
        Assert.Contains("\"HugeFile\"", json, StringComparison.Ordinal);

        var roundTrip = JsonSerializer.Deserialize(json, HarnessJsonContext.Default.HarnessReport);
        Assert.NotNull(roundTrip);
        Assert.Equal(2, roundTrip!.HarnessSchemaVersion);
        Assert.Equal(2, roundTrip.TimingProtocolVersion);
        Assert.Equal(identity.ExecutableSha256, roundTrip.HarnessExecutableSha256);
        Assert.Equal(identity.DllSha256, roundTrip.HarnessDllSha256);
        Assert.Equal(identity.DepsSha256, roundTrip.HarnessDepsSha256);
        Assert.Equal(identity.RuntimeConfigSha256, roundTrip.HarnessRuntimeConfigSha256);
        Assert.Equal(identity.AssemblyMvid, roundTrip.HarnessAssemblyMvid);
        Assert.Equal(identity.StopwatchFrequencyHz, roundTrip.StopwatchFrequencyHz);

        var workload = Assert.Single(roundTrip.Workloads);
        Assert.NotNull(workload.RawSamples);
        Assert.Equal(2, workload.RawSamples!.Count);
        Assert.NotNull(workload.WarmupSamples);
        Assert.Single(workload.WarmupSamples!);
        var raw0 = workload.RawSamples[0];
        Assert.Equal(0, raw0.Iteration);
        Assert.Equal("measured", raw0.Phase);
        Assert.Equal("oracle-first", raw0.Order);
        Assert.Equal("oracle", raw0.FirstBackend);
        Assert.Equal("candidate", raw0.SecondBackend);
        Assert.Equal(0, raw0.FirstExitCode);
        Assert.Equal(0, raw0.SecondExitCode);
        Assert.Equal(10.0, raw0.FirstElapsedMs);
        Assert.Equal(11.0, raw0.SecondElapsedMs);
        Assert.Equal(1.25, raw0.FirstCpuMs);
        Assert.Equal(1.5, raw0.SecondCpuMs);
        Assert.Equal(1000, raw0.FirstPeakWorkingSetBytes);
        Assert.Equal(2000, raw0.SecondPeakWorkingSetBytes);
        Assert.Equal(0.1, raw0.FirstJobAttachMs);
        Assert.Equal(0.2, raw0.SecondJobAttachMs);
        Assert.Equal(0.3, raw0.FirstPostExitCleanupMs);
        Assert.Equal(0.4, raw0.SecondPostExitCleanupMs);
        Assert.Equal(sha, raw0.FirstOutputFingerprint);
        Assert.Equal(sha, raw0.SecondOutputFingerprint);
        Assert.Equal(sha, raw0.FirstStdoutSha256);
        Assert.Equal(sha, raw0.SecondStdoutSha256);
        Assert.Equal(sha, raw0.FirstStderrSha256);
        Assert.Equal(sha, raw0.SecondStderrSha256);
        Assert.Equal(sha, raw0.FirstArtifactsDigest);
        Assert.Equal(sha, raw0.SecondArtifactsDigest);
        Assert.Equal(10.0, raw0.OracleElapsedMs);
        Assert.Equal(11.0, raw0.CandidateElapsedMs);
        Assert.True(raw0.PairEquivalent);

        var noise = roundTrip.NoiseControl.Version;
        Assert.Equal(2, noise.Samples);
        Assert.Equal("oracle", noise.ControlRole);
        Assert.Equal(sha, noise.ExecutableSha256);
        Assert.Equal(2, noise.RawSamples!.Count);
        Assert.Single(noise.WarmupSamples!);
        Assert.Equal("measured", noise.RawSamples[0].Phase);
        Assert.Equal("oracle", noise.RawSamples[0].FirstBackend);
        Assert.Equal("control", noise.RawSamples[0].SecondBackend);
    }

    [Fact]
    public void HarnessIdentityMatchesOnDiskFilesAndAssemblyMetadata()
    {
        var identity = HarnessIdentity.Capture();
        Assert.Equal(2, HarnessIdentity.SchemaVersion);
        Assert.Equal(2, HarnessIdentity.TimingProtocolVersion);
        Assert.Equal(Stopwatch.Frequency, identity.StopwatchFrequencyHz);
        Assert.Equal(typeof(TypeScriptCS.Harness.Program).Assembly.ManifestModule.ModuleVersionId.ToString("D"), identity.AssemblyMvid);
        Assert.False(string.IsNullOrWhiteSpace(identity.InformationalVersion));
        Assert.False(string.IsNullOrWhiteSpace(identity.SourceCommit));

        var baseDirectory = AppContext.BaseDirectory;
        AssertFileIdentity(Path.Combine(baseDirectory, OperatingSystem.IsWindows() ? "tscs-harness.exe" : "tscs-harness"), identity.ExecutableBytes, identity.ExecutableSha256);
        AssertFileIdentity(Path.Combine(baseDirectory, "tscs-harness.dll"), identity.DllBytes, identity.DllSha256);
        AssertFileIdentity(Path.Combine(baseDirectory, "tscs-harness.deps.json"), identity.DepsBytes, identity.DepsSha256);
        AssertFileIdentity(Path.Combine(baseDirectory, "tscs-harness.runtimeconfig.json"), identity.RuntimeConfigBytes, identity.RuntimeConfigSha256);
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task HarnessEmitsV2WorkloadRawSamplesAndSelfIdentity()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var probe = SafetyTestPaths.OomProbeExecutable;
        var harness = SafetyTestPaths.HarnessExecutable;
        Assert.True(File.Exists(probe), $"Probe not found at '{probe}'.");
        Assert.True(File.Exists(harness), $"Harness not found at '{harness}'.");

        var tempRoot = Path.Combine(Path.GetTempPath(), "tscs-harness-raw-v2-" + Guid.NewGuid().ToString("N"));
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
                "--warmups", "1",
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

            var result = await RunHiddenWithJobAsync(startInfo, TimeSpan.FromSeconds(30));
            Assert.Equal(0, result.ExitCode);
            var summaryPath = Path.Combine(outputDirectory, "summary.json");
            Assert.True(File.Exists(summaryPath), $"Harness did not write summary.json. stdout: {result.StdOut} stderr: {result.StdErr}");

            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(summaryPath));
            var root = document.RootElement;
            Assert.Equal(2, root.GetProperty("HarnessSchemaVersion").GetInt32());
            Assert.Equal(2, root.GetProperty("TimingProtocolVersion").GetInt32());
            Assert.True(root.GetProperty("HarnessIdentityUnchangedDuringRun").GetBoolean());
            Assert.True(root.GetProperty("StopwatchFrequencyHz").GetInt64() > 0);
            Assert.True(Guid.TryParse(root.GetProperty("HarnessAssemblyMvid").GetString(), out _));
            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("HarnessInformationalVersion").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("HarnessSourceCommit").GetString()));

            var harnessDirectory = Path.GetDirectoryName(harness)!;
            Assert.Equal(FileSha256(harness), root.GetProperty("HarnessExecutableSha256").GetString());
            Assert.Equal(new FileInfo(harness).Length, root.GetProperty("HarnessExecutableBytes").GetInt64());
            Assert.Equal(FileSha256(Path.Combine(harnessDirectory, "tscs-harness.dll")), root.GetProperty("HarnessDllSha256").GetString());
            Assert.Equal(FileSha256(Path.Combine(harnessDirectory, "tscs-harness.deps.json")), root.GetProperty("HarnessDepsSha256").GetString());
            Assert.Equal(FileSha256(Path.Combine(harnessDirectory, "tscs-harness.runtimeconfig.json")), root.GetProperty("HarnessRuntimeConfigSha256").GetString());

            var workload = Assert.Single(root.GetProperty("Workloads").EnumerateArray().ToArray());
            Assert.Equal("version", workload.GetProperty("Name").GetString());
            var workloadFingerprint = workload.GetProperty("OutputFingerprint").GetString();
            Assert.NotNull(workloadFingerprint);

            var warmups = workload.GetProperty("WarmupSamples");
            Assert.Equal(1, warmups.GetArrayLength());
            var warmup = warmups[0];
            Assert.Equal(0, warmup.GetProperty("Iteration").GetInt32());
            Assert.Equal("warmup", warmup.GetProperty("Phase").GetString());
            Assert.Equal("oracle-first", warmup.GetProperty("Order").GetString());
            Assert.Equal("oracle", warmup.GetProperty("FirstBackend").GetString());
            Assert.Equal("candidate", warmup.GetProperty("SecondBackend").GetString());

            var rawSamples = workload.GetProperty("RawSamples");
            Assert.Equal(2, rawSamples.GetArrayLength());
            for (var index = 0; index < rawSamples.GetArrayLength(); index++)
            {
                var sample = rawSamples[index];
                var expectedOrder = ((1 + index) % 2) == 0 ? "oracle-first" : "candidate-first";
                Assert.Equal(index, sample.GetProperty("Iteration").GetInt32());
                Assert.Equal("measured", sample.GetProperty("Phase").GetString());
                Assert.Equal(expectedOrder, sample.GetProperty("Order").GetString());
                var firstBackend = sample.GetProperty("FirstBackend").GetString();
                var secondBackend = sample.GetProperty("SecondBackend").GetString();
                Assert.Equal(expectedOrder == "oracle-first" ? "oracle" : "candidate", firstBackend);
                Assert.Equal(expectedOrder == "oracle-first" ? "candidate" : "oracle", secondBackend);
                Assert.Equal(0, sample.GetProperty("FirstExitCode").GetInt32());
                Assert.Equal(0, sample.GetProperty("SecondExitCode").GetInt32());
                Assert.True(sample.GetProperty("FirstElapsedMs").GetDouble() > 0);
                Assert.True(sample.GetProperty("SecondElapsedMs").GetDouble() > 0);
                Assert.True(sample.GetProperty("FirstCpuMs").GetDouble() >= 0);
                Assert.True(sample.GetProperty("SecondCpuMs").GetDouble() >= 0);
                Assert.True(sample.GetProperty("FirstPeakWorkingSetBytes").GetInt64() >= 0);
                Assert.True(sample.GetProperty("SecondPeakWorkingSetBytes").GetInt64() >= 0);
                Assert.True(sample.GetProperty("FirstJobAttachMs").GetDouble() >= 0);
                Assert.True(sample.GetProperty("SecondJobAttachMs").GetDouble() >= 0);
                Assert.True(sample.GetProperty("FirstPostExitCleanupMs").GetDouble() >= 0);
                Assert.True(sample.GetProperty("SecondPostExitCleanupMs").GetDouble() >= 0);
                Assert.True(sample.GetProperty("PairEquivalent").GetBoolean());
                Assert.Equal(workloadFingerprint, sample.GetProperty("FirstOutputFingerprint").GetString());
                Assert.Equal(workloadFingerprint, sample.GetProperty("SecondOutputFingerprint").GetString());
                foreach (var hashField in new[] { "FirstStdoutSha256", "SecondStdoutSha256", "FirstStderrSha256", "SecondStderrSha256", "FirstArtifactsDigest", "SecondArtifactsDigest" })
                {
                    Assert.Equal(64, sample.GetProperty(hashField).GetString()!.Length);
                }

                var firstElapsed = sample.GetProperty("FirstElapsedMs").GetDouble();
                var secondElapsed = sample.GetProperty("SecondElapsedMs").GetDouble();
                Assert.Equal(firstBackend == "oracle" ? firstElapsed : secondElapsed, sample.GetProperty("OracleElapsedMs").GetDouble());
                Assert.Equal(firstBackend == "candidate" ? firstElapsed : secondElapsed, sample.GetProperty("CandidateElapsedMs").GetDouble());
            }

            var noiseControl = root.GetProperty("NoiseControl");
            var noiseVersion = noiseControl.GetProperty("Version");
            Assert.Equal(2, noiseVersion.GetProperty("Samples").GetInt32());
            Assert.Equal("oracle", noiseVersion.GetProperty("ControlRole").GetString());
            Assert.Equal(root.GetProperty("OracleExecutableSha256").GetString(), noiseVersion.GetProperty("ExecutableSha256").GetString());
            Assert.Equal(2, noiseVersion.GetProperty("RawSamples").GetArrayLength());
            Assert.Equal(1, noiseVersion.GetProperty("WarmupSamples").GetArrayLength());
            foreach (var groupName in new[] { "Medium", "Declarations", "HugeFile" })
            {
                Assert.Equal(0, noiseControl.GetProperty(groupName).GetProperty("Samples").GetInt32());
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

    private static WorkloadPairSample CreateWorkloadPairSample(int iteration, string phase, string order)
    {
        const string sha = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
        var oracleFirst = order == "oracle-first";
        return new WorkloadPairSample
        {
            Iteration = iteration,
            Phase = phase,
            Order = order,
            FirstBackend = oracleFirst ? "oracle" : "candidate",
            SecondBackend = oracleFirst ? "candidate" : "oracle",
            FirstExitCode = 0,
            SecondExitCode = 0,
            FirstElapsedMs = 10.0 + iteration,
            SecondElapsedMs = 11.0 + iteration,
            FirstCpuMs = 1.25 + iteration,
            SecondCpuMs = 1.5 + iteration,
            FirstPeakWorkingSetBytes = 1000 + iteration,
            SecondPeakWorkingSetBytes = 2000 + iteration,
            FirstJobAttachMs = 0.1 + iteration,
            SecondJobAttachMs = 0.2 + iteration,
            FirstPostExitCleanupMs = 0.3 + iteration,
            SecondPostExitCleanupMs = 0.4 + iteration,
            FirstOutputFingerprint = sha,
            SecondOutputFingerprint = sha,
            FirstStdoutSha256 = sha,
            SecondStdoutSha256 = sha,
            FirstStderrSha256 = sha,
            SecondStderrSha256 = sha,
            FirstArtifactsDigest = sha,
            SecondArtifactsDigest = sha,
            OracleElapsedMs = oracleFirst ? 10.0 + iteration : 11.0 + iteration,
            CandidateElapsedMs = oracleFirst ? 11.0 + iteration : 10.0 + iteration,
            PairEquivalent = true,
        };
    }

    private static NoisePairSample CreateNoisePairSample(int iteration, string phase, string order)
    {
        var oracleFirst = order == "oracle-first";
        return new NoisePairSample
        {
            Iteration = iteration,
            Phase = phase,
            Order = order,
            FirstBackend = oracleFirst ? "oracle" : "control",
            SecondBackend = oracleFirst ? "control" : "oracle",
            FirstElapsedMs = 10.0 + iteration,
            SecondElapsedMs = 10.5 + iteration,
            FirstCpuMs = 1.0 + iteration,
            SecondCpuMs = 1.1 + iteration,
            FirstPeakWorkingSetBytes = 1000 + iteration,
            SecondPeakWorkingSetBytes = 1001 + iteration,
            FirstJobAttachMs = 0.1 + iteration,
            SecondJobAttachMs = 0.2 + iteration,
            FirstPostExitCleanupMs = 0.3 + iteration,
            SecondPostExitCleanupMs = 0.4 + iteration,
            AbsoluteDifferenceMs = 0.5,
            RelativeDifference = 0.05,
        };
    }

    private static void AssertFileIdentity(string path, long expectedBytes, string expectedSha256)
    {
        var info = new FileInfo(path);
        Assert.True(info.Exists, $"Expected harness file '{path}'.");
        Assert.Equal(info.Length, expectedBytes);
        Assert.Equal(expectedBytes > 0, expectedSha256.Length == 64);
        Assert.Equal(FileSha256(path), expectedSha256);
    }

    private static string FileSha256(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunHiddenWithJobAsync(
        ProcessStartInfo startInfo,
        TimeSpan timeout)
    {
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Failed to start {startInfo.FileName}.");
        using var job = ProcessTreeJob.TryAttach(process);
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var timeoutCts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            job?.TerminateJobObject(124);
            try
            {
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
}
