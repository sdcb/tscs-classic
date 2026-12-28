using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TypeScriptCS.Processes;

namespace TypeScriptCS.Harness;

internal static class Program
{
    private static readonly Regex WorkMetricsLinePattern = new(
        @"^work modules=(?<modules>\d+) libraries=(?<libraries>\d+) statements=(?<statements>\d+) types=(?<types>\d+) values=(?<values>\d+) diagnostics=(?<diagnostics>\d+) emitted=(?<emitted>\d+)\r?$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    // Worst-case cleanup wait: exit grace (5s) + stdout drain (5s) + stderr drain (5s).
    private static readonly TimeSpan CleanupGracePeriod = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan OutputDrainTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MemoryLimitPollInterval = TimeSpan.FromMilliseconds(10);

    public static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "robustness", StringComparison.OrdinalIgnoreCase))
        {
            return await RobustnessRunner.RunAsync(args[1..]);
        }

        if (args.Contains("--help") || args.Contains("-h"))
        {
            PrintHelp();
            return 0;
        }

        HarnessOptions options;
        try
        {
            options = HarnessOptions.Parse(args);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (!File.Exists(options.OracleExecutable))
        {
            Console.Error.WriteLine($"Oracle executable not found: {options.OracleExecutable}");
            return 2;
        }

        if (!File.Exists(options.CandidateExecutable))
        {
            Console.Error.WriteLine($"Candidate executable not found: {options.CandidateExecutable}");
            return 2;
        }

        var oracleBefore = RobustnessRunner.CreateToolInfo(options.OracleExecutable, usesDotnet: false);
        var candidateBefore = RobustnessRunner.CreateToolInfo(options.CandidateExecutable, options.CandidateUsesDotnet);
        var harnessIdentityBefore = HarnessIdentity.Capture();

        var workRoot = Path.GetFullPath(options.OutputDirectory);
        Directory.CreateDirectory(workRoot);
        var workloads = Workload.All.Where(workload => options.Filter.IsMatch(workload.Name)).ToArray();
        if (workloads.Length == 0)
        {
            Console.Error.WriteLine("No workloads matched --filter.");
            return 2;
        }

        var summaries = new List<WorkloadSummary>();
        var noiseControl = NoiseControlSummary.CreateEmpty();
        string? failure = null;
        var timedOut = false;
        var runtimeBudgetExceeded = false;
        var memoryLimitExceeded = false;
        var totalStopwatch = Stopwatch.StartNew();
        try
        {
            var budget = new RuntimeBudget(options, totalStopwatch);
            noiseControl = await RunNoiseControlAsync(options, workRoot, budget, oracleBefore.ExecutableSha256);
            var noiseParts = new List<string>();
            foreach (var noiseSpec in new[]
            {
                ("version", noiseControl.Version),
                ("medium", noiseControl.Medium),
                ("declarations", noiseControl.Declarations),
                ("huge-file", noiseControl.HugeFile),
            })
            {
                if (noiseSpec.Item2.Samples > 0)
                {
                    noiseParts.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{noiseSpec.Item1} p95 {noiseSpec.Item2.P95RelativeDifference * 100:F1}%"));
                }
            }

            Console.WriteLine("Noise control (oracle vs itself): " + string.Join(", ", noiseParts));
            foreach (var workload in workloads)
            {
                Console.WriteLine($"Preparing {workload.Name}...");
                var workloadDirectory = Path.Combine(workRoot, workload.Name);
                FixtureBuilder.Prepare(workload, workloadDirectory);
                var workMetrics = await RunWorkMetricsGateAsync(workload, options, workloadDirectory, budget);
                var observations = new List<RunObservation>();
                var rawSamples = new List<WorkloadPairSample>();
                var warmupSamples = new List<WorkloadPairSample>();
                var totalRuns = options.Warmups + options.Samples;
                for (var iteration = 0; iteration < totalRuns; iteration++)
                {
                    var oracleFirst = (iteration & 1) == 0;
                    var first = oracleFirst ? "oracle" : "candidate";
                    var second = oracleFirst ? "candidate" : "oracle";
                    var firstObservation = await ExecuteAsync(
                        workload,
                        first,
                        GetExecutable(options, first),
                        Path.Combine(workloadDirectory, first),
                        options.ServerGc,
                        options.CandidateUsesDotnet && first == "candidate",
                        options,
                        budget);
                    var secondObservation = await ExecuteAsync(
                        workload,
                        second,
                        GetExecutable(options, second),
                        Path.Combine(workloadDirectory, second),
                        options.ServerGc,
                        options.CandidateUsesDotnet && second == "candidate",
                        options,
                        budget);
                    var pairEquivalent = EnsureEquivalent(workload, firstObservation, secondObservation);
                    var warmup = iteration < options.Warmups;
                    var pair = CreateWorkloadPairSample(
                        warmup ? iteration : iteration - options.Warmups,
                        warmup,
                        oracleFirst,
                        firstObservation,
                        secondObservation,
                        pairEquivalent);
                    if (iteration >= options.Warmups)
                    {
                        observations.Add(firstObservation);
                        observations.Add(secondObservation);
                        rawSamples.Add(pair);
                    }
                    else
                    {
                        warmupSamples.Add(pair);
                    }
                }

                var summary = Summarize(workload, observations, workMetrics, rawSamples, warmupSamples);
                summaries.Add(summary);
                PrintSummary(summary);
            }

            budget.ThrowIfExceeded("performance harness");
        }
        catch (HarnessRunFailureException exception)
        {
            failure = exception.Message;
            timedOut = exception.TimedOut;
            runtimeBudgetExceeded = exception.RuntimeBudgetExceeded;
            memoryLimitExceeded = exception.MemoryLimitExceeded;
            Console.Error.WriteLine($"Harness failed: {failure}");
        }
        catch (Exception exception)
        {
            failure = exception.Message;
            Console.Error.WriteLine($"Harness failed: {failure}");
        }

        totalStopwatch.Stop();
        var harnessIdentityAfter = HarnessIdentity.Capture();
        var harnessIdentityUnchanged = harnessIdentityBefore.Matches(harnessIdentityAfter);
        if (!harnessIdentityUnchanged)
        {
            const string harnessFailure = "Harness files changed during run.";
            failure = string.IsNullOrEmpty(failure) ? harnessFailure : $"{failure} {harnessFailure}";
            Console.Error.WriteLine(harnessFailure);
        }

        var oraclePayloadUnchanged = string.Equals(
            oracleBefore.PayloadDigest,
            RobustnessRunner.CreateToolInfo(options.OracleExecutable, usesDotnet: false).PayloadDigest,
            StringComparison.Ordinal);
        var candidatePayloadUnchanged = string.Equals(
            candidateBefore.PayloadDigest,
            RobustnessRunner.CreateToolInfo(options.CandidateExecutable, options.CandidateUsesDotnet).PayloadDigest,
            StringComparison.Ordinal);
        if (!oraclePayloadUnchanged || !candidatePayloadUnchanged)
        {
            var payloadFailure =
                $"Binary payload changed during run: oracle={oraclePayloadUnchanged}, candidate={candidatePayloadUnchanged}.";
            failure = string.IsNullOrEmpty(failure) ? payloadFailure : $"{failure} {payloadFailure}";
            Console.Error.WriteLine(payloadFailure);
        }

        var report = new HarnessReport
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            HarnessSchemaVersion = HarnessIdentity.SchemaVersion,
            TimingProtocolVersion = HarnessIdentity.TimingProtocolVersion,
            HarnessExecutableSha256 = harnessIdentityBefore.ExecutableSha256,
            HarnessDllSha256 = harnessIdentityBefore.DllSha256,
            HarnessDepsSha256 = harnessIdentityBefore.DepsSha256,
            HarnessRuntimeConfigSha256 = harnessIdentityBefore.RuntimeConfigSha256,
            HarnessExecutableBytes = harnessIdentityBefore.ExecutableBytes,
            HarnessDllBytes = harnessIdentityBefore.DllBytes,
            HarnessDepsBytes = harnessIdentityBefore.DepsBytes,
            HarnessRuntimeConfigBytes = harnessIdentityBefore.RuntimeConfigBytes,
            HarnessAssemblyMvid = harnessIdentityBefore.AssemblyMvid,
            HarnessSourceCommit = harnessIdentityBefore.SourceCommit,
            HarnessInformationalVersion = harnessIdentityBefore.InformationalVersion,
            HarnessAssemblyVersion = harnessIdentityBefore.AssemblyVersion,
            HarnessIdentityUnchangedDuringRun = harnessIdentityUnchanged,
            StopwatchFrequencyHz = harnessIdentityBefore.StopwatchFrequencyHz,
            OracleExecutable = Path.GetFullPath(options.OracleExecutable),
            CandidateExecutable = Path.GetFullPath(options.CandidateExecutable),
            OracleExecutableBytes = oracleBefore.ExecutableBytes,
            CandidateExecutableBytes = candidateBefore.ExecutableBytes,
            OracleExecutableSha256 = oracleBefore.ExecutableSha256,
            CandidateExecutableSha256 = candidateBefore.ExecutableSha256,
            OraclePayloadDigest = oracleBefore.PayloadDigest,
            CandidatePayloadDigest = candidateBefore.PayloadDigest,
            OraclePayload = oracleBefore.Payload,
            CandidatePayload = candidateBefore.Payload,
            OraclePayloadUnchangedDuringRun = oraclePayloadUnchanged,
            CandidatePayloadUnchangedDuringRun = candidatePayloadUnchanged,
            Samples = options.Samples,
            Warmups = options.Warmups,
            ServerGc = options.ServerGc,
            CandidateUsesDotnet = options.CandidateUsesDotnet,
            Machine = new MachineInfo
            {
                MachineName = Environment.MachineName,
                OperatingSystem = RuntimeInformation.OSDescription,
                ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                LogicalProcessorCount = Environment.ProcessorCount,
                DotnetVersion = Environment.Version.ToString(),
            },
            Workloads = summaries,
            NoiseControl = noiseControl,
            Status = failure is null ? "pass" : "fail",
            Passed = failure is null,
            Failure = failure,
            TimedOut = timedOut,
            RuntimeBudgetExceeded = runtimeBudgetExceeded,
            MemoryLimitExceeded = memoryLimitExceeded,
            TimeoutMs = options.TimeoutMs,
            MaxRuntimeMs = options.MaxRuntimeMs,
            ProcessMemoryLimitBytes = options.ProcessMemoryLimitBytes,
            JobMemoryLimitBytes = options.JobMemoryLimitBytes,
        };
        var reportPath = Path.Combine(workRoot, "summary.json");
        await File.WriteAllTextAsync(
            reportPath,
            JsonSerializer.Serialize(report, HarnessJsonContext.Default.HarnessReport),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine();
        Console.WriteLine($"Report: {reportPath}");
        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Binary size: Go {report.OracleExecutableBytes / 1048576.0:F2} MiB, C# {report.CandidateExecutableBytes / 1048576.0:F2} MiB"));
        return failure is null ? 0 : 1;
    }

    private static async Task<NoiseControlSummary> RunNoiseControlAsync(
        HarnessOptions options,
        string workRoot,
        RuntimeBudget budget,
        string oracleExecutableSha256)
    {
        var results = new Dictionary<string, NoiseGroupSummary>(StringComparer.Ordinal);
        foreach (var workload in Workload.All)
        {
            if (!options.Filter.IsMatch(workload.Name))
            {
                continue;
            }

            results[workload.Name] = await RunNoiseGroupAsync(
                workload,
                options,
                Path.Combine(workRoot, "_noise-control", workload.Name),
                budget,
                oracleExecutableSha256);
        }

        static NoiseGroupSummary GetOrDefault(IReadOnlyDictionary<string, NoiseGroupSummary> source, string name) =>
            source.TryGetValue(name, out var value) ? value : NoiseGroupSummary.CreateEmpty();

        return new NoiseControlSummary
        {
            Version = GetOrDefault(results, "version"),
            Medium = GetOrDefault(results, "medium"),
            Declarations = GetOrDefault(results, "declarations"),
            HugeFile = GetOrDefault(results, "huge-file"),
        };
    }

    private static async Task<NoiseGroupSummary> RunNoiseGroupAsync(
        Workload workload,
        HarnessOptions options,
        string directory,
        RuntimeBudget budget,
        string oracleExecutableSha256)
    {
        FixtureBuilder.Prepare(workload, directory);
        var pairSamples = new List<NoisePairSample>();
        var warmupSamples = new List<NoisePairSample>();
        for (var iteration = 0; iteration < options.Warmups + options.Samples; iteration++)
        {
            var oracleFirst = (iteration & 1) == 0;
            var firstLabel = oracleFirst ? "oracle" : "control";
            var secondLabel = oracleFirst ? "control" : "oracle";
            var first = await ExecuteAsync(
                workload,
                firstLabel,
                options.OracleExecutable,
                Path.Combine(directory, "oracle"),
                options.ServerGc,
                candidateUsesDotnet: false,
                options,
                budget);
            var second = await ExecuteAsync(
                workload,
                secondLabel,
                options.OracleExecutable,
                Path.Combine(directory, "candidate"),
                options.ServerGc,
                candidateUsesDotnet: false,
                options,
                budget);
            EnsureEquivalent(workload, first, second);
            var warmup = iteration < options.Warmups;
            var sample = CreateNoisePairSample(
                warmup ? iteration : iteration - options.Warmups,
                warmup,
                oracleFirst,
                first,
                second);
            if (warmup)
            {
                warmupSamples.Add(sample);
            }
            else
            {
                pairSamples.Add(sample);
            }
        }

        return NoiseGroupSummary.From(pairSamples, warmupSamples, "oracle", oracleExecutableSha256);
    }

    private static NoisePairSample CreateNoisePairSample(
        int iteration,
        bool warmup,
        bool oracleFirst,
        RunObservation first,
        RunObservation second)
    {
        var absoluteDifference = Math.Abs(first.ElapsedMilliseconds - second.ElapsedMilliseconds);
        var relativeDifference = absoluteDifference / Math.Max(first.ElapsedMilliseconds, 0.001);
        return new NoisePairSample
        {
            Iteration = iteration,
            Phase = warmup ? "warmup" : "measured",
            Order = oracleFirst ? "oracle-first" : "control-first",
            FirstBackend = first.Backend,
            SecondBackend = second.Backend,
            FirstElapsedMs = first.ElapsedMilliseconds,
            SecondElapsedMs = second.ElapsedMilliseconds,
            FirstCpuMs = first.ProcessorMilliseconds,
            SecondCpuMs = second.ProcessorMilliseconds,
            FirstPeakWorkingSetBytes = first.PeakWorkingSetBytes,
            SecondPeakWorkingSetBytes = second.PeakWorkingSetBytes,
            FirstJobAttachMs = first.JobAttachMilliseconds,
            SecondJobAttachMs = second.JobAttachMilliseconds,
            FirstPostExitCleanupMs = first.PostExitCleanupMilliseconds,
            SecondPostExitCleanupMs = second.PostExitCleanupMilliseconds,
            AbsoluteDifferenceMs = absoluteDifference,
            RelativeDifference = relativeDifference,
        };
    }

    private static WorkloadPairSample CreateWorkloadPairSample(
        int iteration,
        bool warmup,
        bool oracleFirst,
        RunObservation first,
        RunObservation second,
        bool pairEquivalent)
    {
        return new WorkloadPairSample
        {
            Iteration = iteration,
            Phase = warmup ? "warmup" : "measured",
            Order = oracleFirst ? "oracle-first" : "candidate-first",
            FirstBackend = first.Backend,
            SecondBackend = second.Backend,
            FirstExitCode = first.ExitCode,
            SecondExitCode = second.ExitCode,
            FirstElapsedMs = first.ElapsedMilliseconds,
            SecondElapsedMs = second.ElapsedMilliseconds,
            FirstCpuMs = first.ProcessorMilliseconds,
            SecondCpuMs = second.ProcessorMilliseconds,
            FirstPeakWorkingSetBytes = first.PeakWorkingSetBytes,
            SecondPeakWorkingSetBytes = second.PeakWorkingSetBytes,
            FirstJobAttachMs = first.JobAttachMilliseconds,
            SecondJobAttachMs = second.JobAttachMilliseconds,
            FirstPostExitCleanupMs = first.PostExitCleanupMilliseconds,
            SecondPostExitCleanupMs = second.PostExitCleanupMilliseconds,
            FirstOutputFingerprint = first.OutputFingerprint,
            SecondOutputFingerprint = second.OutputFingerprint,
            FirstStdoutSha256 = DigestUtf8(first.StandardOutput),
            SecondStdoutSha256 = DigestUtf8(second.StandardOutput),
            FirstStderrSha256 = DigestUtf8(first.StandardError),
            SecondStderrSha256 = DigestUtf8(second.StandardError),
            FirstArtifactsDigest = DigestArtifacts(first.Artifacts),
            SecondArtifactsDigest = DigestArtifacts(second.Artifacts),
            OracleElapsedMs = GetBackendElapsedMilliseconds(first, second, "oracle"),
            CandidateElapsedMs = GetBackendElapsedMilliseconds(first, second, "candidate"),
            PairEquivalent = pairEquivalent,
        };
    }

    private static double GetBackendElapsedMilliseconds(RunObservation first, RunObservation second, string backend)
    {
        if (string.Equals(first.Backend, backend, StringComparison.Ordinal))
        {
            return first.ElapsedMilliseconds;
        }

        if (string.Equals(second.Backend, backend, StringComparison.Ordinal))
        {
            return second.ElapsedMilliseconds;
        }

        throw new InvalidOperationException($"Pair does not contain backend '{backend}'.");
    }

    private static string DigestUtf8(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string DigestArtifacts(IReadOnlyDictionary<string, string> artifacts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var artifact in artifacts)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(artifact.Key));
            hash.AppendData("\0"u8);
            hash.AppendData(Encoding.UTF8.GetBytes(artifact.Value));
            hash.AppendData("\n"u8);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string GetExecutable(HarnessOptions options, string backend) => backend == "oracle" ? options.OracleExecutable : options.CandidateExecutable;

    private static async Task<RunObservation> ExecuteAsync(
        Workload workload,
        string backend,
        string executable,
        string directory,
        bool serverGc,
        bool candidateUsesDotnet,
        HarnessOptions options,
        RuntimeBudget budget)
    {
        var outputDirectory = Path.Combine(directory, "out");
        if (Directory.Exists(outputDirectory))
        {
            Directory.Delete(outputDirectory, recursive: true);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = candidateUsesDotnet ? "dotnet" : executable,
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (candidateUsesDotnet)
        {
            startInfo.ArgumentList.Add(executable);
        }

        foreach (var argument in workload.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["DOTNET_gcServer"] = serverGc ? "1" : "0";
        startInfo.Environment["COMPlus_gcServer"] = serverGc ? "1" : "0";
        var result = await RunProcessAsync(startInfo, options, budget, $"{workload.Name}/{backend}").ConfigureAwait(false);
        if (result.FailureReason is not null)
        {
            throw new HarnessRunFailureException(
                result.FailureReason,
                result.TimedOut,
                result.RuntimeBudgetExceeded,
                result.MemoryLimitExceeded);
        }

        var stdout = NormalizeText(result.StandardOutput, directory);
        var stderr = NormalizeText(result.StandardError, directory);
        var artifacts = SnapshotArtifacts(outputDirectory);
        return new RunObservation
        {
            Backend = backend,
            ExitCode = result.ExitCode,
            ElapsedMilliseconds = result.ElapsedMilliseconds,
            ProcessorMilliseconds = result.ProcessorMilliseconds,
            PeakWorkingSetBytes = result.PeakWorkingSetBytes,
            JobAttachMilliseconds = result.JobAttachMilliseconds,
            PostExitCleanupMilliseconds = result.PostExitCleanupMilliseconds,
            StandardOutput = stdout,
            StandardError = stderr,
            Artifacts = artifacts,
            OutputFingerprint = ComputeFingerprint(result.ExitCode, stdout, stderr, artifacts),
        };
    }

    internal static bool ShouldFailMemoryLimitAttach(
        bool hasMemoryLimits,
        bool jobAttached,
        bool processAlreadyExited)
    {
        // A very short process (for example the version workload) can exit between
        // Process.Start and AssignProcessToJobObject. On Windows that is a completed
        // run, not an unavailable Job Object. Non-Windows still fails closed for any
        // requested non-zero memory limit.
        return hasMemoryLimits && !jobAttached &&
            (!OperatingSystem.IsWindows() || !processAlreadyExited);
    }

    private static async Task<ProcessExecutionResult> RunProcessAsync(
        ProcessStartInfo startInfo,
        HarnessOptions options,
        RuntimeBudget budget,
        string description)
    {
        var effectiveTimeoutMs = budget.GetEffectiveTimeoutMs(options.TimeoutMs, out var deadlineIsOverallBudget);
        if (effectiveTimeoutMs == 0 && deadlineIsOverallBudget)
        {
            throw new HarnessRunFailureException(
                $"{description}: runtime budget of {options.MaxRuntimeMs} ms exhausted before process start.",
                runtimeBudgetExceeded: true);
        }

        using var process = new Process { StartInfo = startInfo };
        var elapsedTimer = new ProcessElapsedTimer();
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => elapsedTimer.MarkExit();
        if (!process.Start())
        {
            throw new InvalidOperationException($"{description}: process failed to start.");
        }

        ProcessTreeJob? job = null;
        Task? exitTask = null;
        Task<string>? stdoutTask = null;
        Task<string>? stderrTask = null;
        var cleanupDone = false;
        try
        {
            // Register the async root-exit observation immediately after Start as a
            // fallback to the synchronous Exited handler above. The measured timer stops
            // even while Job attach/watchdog polling continue with the still-live process.
            exitTask = ObserveProcessExitAsync(process, elapsedTimer);
            stdoutTask = process.StandardOutput.ReadToEndAsync();
            stderrTask = process.StandardError.ReadToEndAsync();

            var jobAttachStarted = Stopwatch.GetTimestamp();
            job = options.HasMemoryLimits
                ? ProcessTreeJob.TryAttach(process, options.ProcessMemoryLimitBytes, options.JobMemoryLimitBytes)
                : ProcessTreeJob.TryAttach(process);
            var jobAttachMilliseconds = Stopwatch.GetElapsedTime(jobAttachStarted).TotalMilliseconds;

            if (ShouldFailMemoryLimitAttach(options.HasMemoryLimits, job is not null, process.HasExited))
            {
                throw new HarnessRunFailureException(
                    $"{description}: failed to attach a process-tree Job Object for requested memory limits (Windows Job Objects are unavailable on non-Windows hosts; nonzero limits fail closed).");
            }

            var memoryLimitsRequested = HasRequestedMemoryLimits(options);
            var memoryLimitsActive = job is { HasMemoryLimits: true };
            var waitOutcome = await WaitForProcessAsync(
                process,
                job,
                exitTask,
                elapsedTimer,
                effectiveTimeoutMs,
                deadlineIsOverallBudget,
                memoryLimitsActive).ConfigureAwait(false);
            var timedOut = waitOutcome is ProcessWaitOutcome.TimedOut or ProcessWaitOutcome.RuntimeBudgetExceeded;
            var runtimeBudgetExceeded = waitOutcome == ProcessWaitOutcome.RuntimeBudgetExceeded;
            var memoryLimitExceeded = waitOutcome == ProcessWaitOutcome.MemoryLimitExceeded;

            if (waitOutcome != ProcessWaitOutcome.Exited)
            {
                TerminateProcessTree(process, job, memoryLimitExceeded ? 137 : 124);
                await WaitForExitBoundedAsync(process).ConfigureAwait(false);
                await AwaitExitObservationBoundedAsync(exitTask, elapsedTimer).ConfigureAwait(false);
            }
            else
            {
                await exitTask.ConfigureAwait(false);
            }

            // The measured timer is now frozen. Job polling, descendant cleanup,
            // output drain, and metric collection stay outside product elapsed.
            var cleanupStarted = Stopwatch.GetTimestamp();
            if (job is not null && job.PollLimitNotifications())
            {
                memoryLimitExceeded = true;
            }

            if (memoryLimitExceeded && waitOutcome == ProcessWaitOutcome.Exited)
            {
                TerminateProcessTree(process, job, 137);
                await WaitForExitBoundedAsync(process).ConfigureAwait(false);
            }
            else if (!memoryLimitExceeded && waitOutcome == ProcessWaitOutcome.Exited && job is not null)
            {
                // The root exited but descendants may still hold inherited stdout/
                // stderr pipes. Terminate them while keeping the job handle alive so
                // EOF completes and the root's buffered OOM output is not lost.
                try
                {
                    job.TerminateJobObject(1);
                }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }
            }

            var actualProcessMemoryLimit = job?.ProcessMemoryLimitBytes ?? options.ProcessMemoryLimitBytes;
            var actualJobMemoryLimit = job?.JobMemoryLimitBytes ?? options.JobMemoryLimitBytes;
            var stderr = await AwaitOutputBoundedAsync(stderrTask).ConfigureAwait(false);
            var exitCode = TryGetExitCode(process) ?? -1;
            if (memoryLimitsRequested &&
                waitOutcome == ProcessWaitOutcome.Exited &&
                !memoryLimitExceeded &&
                ClassifyCompletedProcessMemoryFailure(job, memoryLimitsRequested, exitCode, stderr))
            {
                memoryLimitExceeded = true;
            }

            var processMemoryLimitExceeded = job?.ProcessMemoryLimitExceeded == true;
            var jobMemoryLimitExceeded = job?.JobMemoryLimitExceeded == true;
            job?.Dispose();
            cleanupDone = true;

            var stdout = await AwaitOutputBoundedAsync(stdoutTask).ConfigureAwait(false);

            var processorMilliseconds = 0.0;
            try
            {
                if (process.HasExited)
                {
                    processorMilliseconds = process.TotalProcessorTime.TotalMilliseconds;
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }

            long peakWorkingSet = 0;
            try
            {
                if (process.HasExited)
                {
                    process.Refresh();
                    peakWorkingSet = OperatingSystem.IsWindows()
                        ? WindowsProcessMetrics.GetPeakWorkingSet(process.Handle)
                        : process.PeakWorkingSet64;
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                peakWorkingSet = 0;
            }

            string? failureReason = null;
            if (memoryLimitExceeded)
            {
                var hitLimit = (processMemoryLimitExceeded, jobMemoryLimitExceeded) switch
                {
                    (true, true) => "process and job memory limits",
                    (true, false) => "process memory limit",
                    (false, true) => "job memory limit",
                    _ => "memory limit",
                };
                failureReason =
                    $"{description}: {hitLimit} exceeded (processLimit={actualProcessMemoryLimit} B, jobLimit={actualJobMemoryLimit} B).";
            }
            else if (runtimeBudgetExceeded)
            {
                failureReason = $"{description}: runtime budget of {options.MaxRuntimeMs} ms exceeded.";
            }
            else if (timedOut)
            {
                failureReason = $"{description}: process timed out after {effectiveTimeoutMs} ms.";
            }

            var postExitCleanupMilliseconds = Stopwatch.GetElapsedTime(cleanupStarted).TotalMilliseconds;
            return new ProcessExecutionResult
            {
                ExitCode = exitCode,
                ElapsedMilliseconds = elapsedTimer.ElapsedMilliseconds,
                ProcessorMilliseconds = processorMilliseconds,
                PeakWorkingSetBytes = peakWorkingSet,
                JobAttachMilliseconds = jobAttachMilliseconds,
                PostExitCleanupMilliseconds = postExitCleanupMilliseconds,
                StandardOutput = stdout,
                StandardError = stderr,
                TimedOut = timedOut,
                RuntimeBudgetExceeded = runtimeBudgetExceeded,
                MemoryLimitExceeded = memoryLimitExceeded,
                FailureReason = failureReason,
            };
        }
        finally
        {
            try
            {
                if (!cleanupDone)
                {
                    TerminateProcessTree(process, job, 124);
                    await WaitForExitBoundedAsync(process).ConfigureAwait(false);
                    if (exitTask is not null)
                    {
                        await AwaitExitObservationBoundedAsync(exitTask, elapsedTimer).ConfigureAwait(false);
                    }

                    if (stdoutTask is not null)
                    {
                        ObserveFault(stdoutTask);
                    }

                    if (stderrTask is not null)
                    {
                        ObserveFault(stderrTask);
                    }
                }
            }
            finally
            {
                job?.Dispose();
            }
        }
    }

    internal static bool ClassifyCompletedProcessMemoryFailure(
        ProcessTreeJob? job,
        bool memoryLimitsRequested,
        int exitCode,
        string? standardError)
    {
        if (!memoryLimitsRequested)
        {
            return false;
        }

        return job is not null
            ? job.ClassifyMemoryLimitFailure(exitCode, standardError)
            : ProcessTreeJob.IsConfirmedOutOfMemoryExit(exitCode, standardError);
    }

    internal static bool HasRequestedMemoryLimits(HarnessOptions options) =>
        options.HasMemoryLimits ||
        ProcessTreeJob.DefaultProcessMemoryLimitBytes > 0 ||
        ProcessTreeJob.DefaultJobMemoryLimitBytes > 0;

    private static async Task ObserveProcessExitAsync(Process process, ProcessElapsedTimer elapsedTimer)
    {
        await process.WaitForExitAsync().ConfigureAwait(false);
        elapsedTimer.MarkExit();
    }

    private static async Task<ProcessWaitOutcome> WaitForProcessAsync(
        Process process,
        ProcessTreeJob? job,
        Task exitTask,
        ProcessElapsedTimer elapsedTimer,
        int effectiveTimeoutMs,
        bool deadlineIsOverallBudget,
        bool memoryLimitsActive)
    {
        if (exitTask.IsCompleted)
        {
            await exitTask.ConfigureAwait(false);
            return ProcessWaitOutcome.Exited;
        }

        var remainingTimeoutMs = GetRemainingTimeoutMs(elapsedTimer, effectiveTimeoutMs);
        if (effectiveTimeoutMs > 0 && remainingTimeoutMs <= 0)
        {
            if (exitTask.IsCompleted || process.HasExited)
            {
                await exitTask.ConfigureAwait(false);
                return ProcessWaitOutcome.Exited;
            }

            return deadlineIsOverallBudget
                ? ProcessWaitOutcome.RuntimeBudgetExceeded
                : ProcessWaitOutcome.TimedOut;
        }

        if (!memoryLimitsActive || job is null)
        {
            if (effectiveTimeoutMs <= 0)
            {
                await exitTask.ConfigureAwait(false);
                return ProcessWaitOutcome.Exited;
            }

            using var timeoutCts = new CancellationTokenSource();
            var timeoutTask = Task.Delay(remainingTimeoutMs, timeoutCts.Token);
            var completed = await Task.WhenAny(exitTask, timeoutTask).ConfigureAwait(false);
            timeoutCts.Cancel();
            if (completed == exitTask)
            {
                await exitTask.ConfigureAwait(false);
                return ProcessWaitOutcome.Exited;
            }

            if (exitTask.IsCompleted || process.HasExited)
            {
                await exitTask.ConfigureAwait(false);
                return ProcessWaitOutcome.Exited;
            }

            return deadlineIsOverallBudget
                ? ProcessWaitOutcome.RuntimeBudgetExceeded
                : ProcessWaitOutcome.TimedOut;
        }

        using var watchdogCts = new CancellationTokenSource();
        var watchdogTask = WatchMemoryLimitsAsync(job, watchdogCts.Token);
        var budgetTimeoutTask = effectiveTimeoutMs > 0
            ? Task.Delay(remainingTimeoutMs, watchdogCts.Token)
            : Task.Delay(Timeout.InfiniteTimeSpan, watchdogCts.Token);
        try
        {
            var completed = await Task.WhenAny(exitTask, watchdogTask, budgetTimeoutTask).ConfigureAwait(false);
            if (completed == exitTask)
            {
                await exitTask.ConfigureAwait(false);
                return ProcessWaitOutcome.Exited;
            }

            if (completed == watchdogTask)
            {
                return await watchdogTask.ConfigureAwait(false)
                    ? ProcessWaitOutcome.MemoryLimitExceeded
                    : ProcessWaitOutcome.Exited;
            }

            if (exitTask.IsCompleted || process.HasExited)
            {
                await exitTask.ConfigureAwait(false);
                return ProcessWaitOutcome.Exited;
            }

            return deadlineIsOverallBudget
                ? ProcessWaitOutcome.RuntimeBudgetExceeded
                : ProcessWaitOutcome.TimedOut;
        }
        finally
        {
            watchdogCts.Cancel();
            try
            {
                await watchdogTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private static async Task<bool> WatchMemoryLimitsAsync(
        ProcessTreeJob job,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            if (job.PollLimitNotifications())
            {
                return true;
            }

            await Task.Delay(MemoryLimitPollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private static int GetRemainingTimeoutMs(ProcessElapsedTimer elapsedTimer, int effectiveTimeoutMs)
    {
        if (effectiveTimeoutMs <= 0)
        {
            return 0;
        }

        var elapsedMs = Math.Min(elapsedTimer.ElapsedMilliseconds, effectiveTimeoutMs);
        return Math.Max(0, effectiveTimeoutMs - (int)elapsedMs);
    }

    private static void TerminateProcessTree(Process process, ProcessTreeJob? job, int exitCode)
    {
        try
        {
            job?.TerminateJobObject(exitCode);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (Exception nestedException) when (nestedException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
            }
        }
    }

    private static async Task WaitForExitBoundedAsync(Process process)
    {
        using var timeoutCts = new CancellationTokenSource(CleanupGracePeriod);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static async Task AwaitExitObservationBoundedAsync(Task exitTask, ProcessElapsedTimer elapsedTimer)
    {
        try
        {
            await exitTask.WaitAsync(CleanupGracePeriod).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            elapsedTimer.MarkExit();
            ObserveFault(exitTask);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or ObjectDisposedException)
        {
            elapsedTimer.MarkExit();
        }
    }

    private static async Task<string> AwaitOutputBoundedAsync(Task<string> task)
    {
        try
        {
            return await task.WaitAsync(OutputDrainTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            ObserveFault(task);
            return "";
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            return "";
        }
    }

    private static void ObserveFault(Task task)
    {
        _ = task.ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static int? TryGetExitCode(Process process)
    {
        try
        {
            return process.HasExited ? process.ExitCode : null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static async Task<WorkMetricsSummary?> RunWorkMetricsGateAsync(
        Workload workload,
        HarnessOptions options,
        string workloadDirectory,
        RuntimeBudget budget)
    {
        if (workload.Name == "version")
        {
            return null;
        }

        var directory = Path.Combine(workloadDirectory, "candidate");
        var outputDirectory = Path.Combine(directory, "out");
        if (Directory.Exists(outputDirectory))
        {
            Directory.Delete(outputDirectory, recursive: true);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = options.CandidateUsesDotnet ? "dotnet" : options.CandidateExecutable,
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (options.CandidateUsesDotnet)
        {
            startInfo.ArgumentList.Add(options.CandidateExecutable);
        }

        foreach (var argument in workload.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.ArgumentList.Add("--workMetrics");
        startInfo.Environment["DOTNET_gcServer"] = options.ServerGc ? "1" : "0";
        startInfo.Environment["COMPlus_gcServer"] = options.ServerGc ? "1" : "0";
        var result = await RunProcessAsync(
            startInfo,
            options,
            budget,
            $"{workload.Name}/work-metrics").ConfigureAwait(false);
        if (result.FailureReason is not null)
        {
            throw new HarnessRunFailureException(
                result.FailureReason,
                result.TimedOut,
                result.RuntimeBudgetExceeded,
                result.MemoryLimitExceeded);
        }

        var stdout = result.StandardOutput;
        var stderr = result.StandardError;
        if (result.ExitCode != 0 || !string.IsNullOrWhiteSpace(stdout))
        {
            throw new InvalidOperationException(
                $"{workload.Name}: work-metrics preflight failed (exit {result.ExitCode}).\nstdout:\n{stdout}\nstderr:\n{stderr}");
        }

        var match = WorkMetricsLinePattern.Match(stderr);
        if (!match.Success)
        {
            throw new InvalidOperationException(
                $"{workload.Name}: work-metrics preflight did not produce the expected metrics line.\nstderr:\n{stderr}");
        }

        var metrics = new WorkMetricsSummary
        {
            Modules = int.Parse(match.Groups["modules"].Value, CultureInfo.InvariantCulture),
            Libraries = int.Parse(match.Groups["libraries"].Value, CultureInfo.InvariantCulture),
            TopLevelStatements = int.Parse(match.Groups["statements"].Value, CultureInfo.InvariantCulture),
            TypeSymbols = int.Parse(match.Groups["types"].Value, CultureInfo.InvariantCulture),
            ValueSymbols = int.Parse(match.Groups["values"].Value, CultureInfo.InvariantCulture),
            Diagnostics = int.Parse(match.Groups["diagnostics"].Value, CultureInfo.InvariantCulture),
            EmittedFiles = int.Parse(match.Groups["emitted"].Value, CultureInfo.InvariantCulture),
        };
        var artifacts = SnapshotArtifacts(outputDirectory);
        var expectedModules = workload.Name switch
        {
            "medium" => workload.MediumFileCount,
            "declarations" => workload.MediumFileCount + (workload.IncludeGeneric ? 1 : 0),
            "huge-file" => 1,
            _ => workload.MediumFileCount + (workload.IncludeGeneric ? 1 : 0) + (workload.HugeFileLines > 0 ? 1 : 0),
        };
        var minimumStatements = workload.MediumFileCount > 0
            ? workload.MediumFileCount * 48 + (workload.IncludeGeneric ? 3 : 0)
            : workload.HugeFileLines;
        if (metrics.Modules != expectedModules ||
            metrics.TopLevelStatements < minimumStatements ||
            metrics.TypeSymbols < workload.MediumFileCount * 24 ||
            metrics.ValueSymbols < workload.MediumFileCount * 24 + workload.HugeFileLines ||
            metrics.Diagnostics != 0 ||
            metrics.EmittedFiles == 0 ||
            metrics.EmittedFiles != artifacts.Count)
        {
            throw new InvalidOperationException(
                $"{workload.Name}: work-metrics gate failed: modules={metrics.Modules}/{expectedModules} statements={metrics.TopLevelStatements}/{minimumStatements} types={metrics.TypeSymbols}/{workload.MediumFileCount * 24} values={metrics.ValueSymbols}/{workload.MediumFileCount * 24 + workload.HugeFileLines} diagnostics={metrics.Diagnostics} emitted={metrics.EmittedFiles}/{artifacts.Count}.");
        }

        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Work metrics gate: modules={metrics.Modules} libraries={metrics.Libraries} statements={metrics.TopLevelStatements} types={metrics.TypeSymbols} values={metrics.ValueSymbols} diagnostics={metrics.Diagnostics} emitted={metrics.EmittedFiles}"));
        return metrics;
    }

    private static bool EnsureEquivalent(Workload workload, RunObservation first, RunObservation second)
    {
        if (first.ExitCode != second.ExitCode)
        {
            throw new InvalidOperationException($"{workload.Name}: exit codes differ ({first.Backend}={first.ExitCode}, {second.Backend}={second.ExitCode}).");
        }

        if (!string.Equals(first.StandardOutput, second.StandardOutput, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{workload.Name}: standard output differs between {first.Backend} and {second.Backend}.\n--- {first.Backend} ---\n{first.StandardOutput}\n--- {second.Backend} ---\n{second.StandardOutput}");
        }

        if (!string.Equals(first.StandardError, second.StandardError, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{workload.Name}: standard error differs between {first.Backend} and {second.Backend}.");
        }

        if (!ArtifactsEqual(first.Artifacts, second.Artifacts))
        {
            var firstKeys = string.Join(", ", first.Artifacts.Keys);
            var secondKeys = string.Join(", ", second.Artifacts.Keys);
            var different = first.Artifacts.Keys.Concat(second.Artifacts.Keys).Distinct()
                .Where(path => !first.Artifacts.TryGetValue(path, out var left) || !second.Artifacts.TryGetValue(path, out var right) || left != right);
            throw new InvalidOperationException($"{workload.Name}: emitted artifacts differ ({first.Backend}: [{firstKeys}], {second.Backend}: [{secondKeys}]). Different paths: {string.Join(", ", different)}");
        }

        if (!string.Equals(first.OutputFingerprint, second.OutputFingerprint, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{workload.Name}: output fingerprints differ between {first.Backend} and {second.Backend}.");
        }

        return true;
    }

    private static WorkloadSummary Summarize(
        Workload workload,
        IReadOnlyList<RunObservation> observations,
        WorkMetricsSummary? workMetrics,
        IReadOnlyList<WorkloadPairSample> rawSamples,
        IReadOnlyList<WorkloadPairSample> warmupSamples)
    {
        var oracle = observations.Where(static item => item.Backend == "oracle").ToArray();
        var candidate = observations.Where(static item => item.Backend == "candidate").ToArray();
        return new WorkloadSummary
        {
            Name = workload.Name,
            OracleElapsedMs = MetricSummary.From(oracle.Select(static item => item.ElapsedMilliseconds)),
            CandidateElapsedMs = MetricSummary.From(candidate.Select(static item => item.ElapsedMilliseconds)),
            OracleCpuMs = MetricSummary.From(oracle.Select(static item => item.ProcessorMilliseconds)),
            CandidateCpuMs = MetricSummary.From(candidate.Select(static item => item.ProcessorMilliseconds)),
            OraclePeakWorkingSetBytes = MetricSummary.From(oracle.Select(static item => (double)item.PeakWorkingSetBytes)),
            CandidatePeakWorkingSetBytes = MetricSummary.From(candidate.Select(static item => (double)item.PeakWorkingSetBytes)),
            ElapsedRatio = MetricSummary.From(candidate.Select(static item => item.ElapsedMilliseconds)).Median /
                            MetricSummary.From(oracle.Select(static item => item.ElapsedMilliseconds)).Median,
            OutputFingerprint = oracle[0].OutputFingerprint,
            WorkMetrics = workMetrics,
            RawSamples = rawSamples.ToList(),
            WarmupSamples = warmupSamples.ToList(),
        };
    }

    private static void PrintSummary(WorkloadSummary summary)
    {
        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{summary.Name,-14} Go {summary.OracleElapsedMs.Median,8:F2} ms  C# {summary.CandidateElapsedMs.Median,8:F2} ms  ratio {summary.ElapsedRatio,5:F3}  RSS {summary.CandidatePeakWorkingSetBytes.Median / 1048576,6:F1} / {summary.OraclePeakWorkingSetBytes.Median / 1048576,6:F1} MiB"));
    }

    private static string NormalizeText(string text, string directory)
    {
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var normalizedDirectory = directory.Replace('\\', '/');
        text = text.Replace(directory, "<workspace>", StringComparison.OrdinalIgnoreCase)
            .Replace(normalizedDirectory, "<workspace>", StringComparison.OrdinalIgnoreCase);
        if (text.StartsWith("Version ", StringComparison.Ordinal))
        {
            text = "Version <compiler>" + text[(text.IndexOf('\n') is var newline && newline >= 0 ? newline : text.Length)..];
        }

        return text;
    }

    private static SortedDictionary<string, string> SnapshotArtifacts(string outputDirectory)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(outputDirectory))
        {
            return result;
        }

        foreach (var file in Directory.EnumerateFiles(outputDirectory, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".tsbuildinfo", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = Path.GetRelativePath(outputDirectory, file).Replace('\\', '/');
            result[relative] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        }

        return result;
    }

    private static bool ArtifactsEqual(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right) =>
        left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && value == pair.Value);

    private static string ComputeFingerprint(int exitCode, string stdout, string stderr, IReadOnlyDictionary<string, string> artifacts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(exitCode.ToString(CultureInfo.InvariantCulture)));
        hash.AppendData(Encoding.UTF8.GetBytes(stdout));
        hash.AppendData(Encoding.UTF8.GetBytes(stderr));
        foreach (var artifact in artifacts)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(artifact.Key));
            hash.AppendData(Encoding.UTF8.GetBytes(artifact.Value));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void PrintHelp()
    {
        Console.WriteLine("TypeScriptCS differential performance harness");
        Console.WriteLine();
        Console.WriteLine("Performance:");
        Console.WriteLine("  tscs-harness --oracle <tsgo> --candidate <tscs> [options]");
        Console.WriteLine("  --samples <n>   Measured paired samples (default 5).");
        Console.WriteLine("  --warmups <n>   Warmup pairs persisted in WarmupSamples (default 3).");
        Console.WriteLine("  --output <dir>  Fixture, raw artifact, and summary directory.");
        Console.WriteLine("  --filter <re>   Workload regex (version, medium, declarations, huge-file).");
        Console.WriteLine("  --server-gc     Request Server GC from .NET executables.");
        Console.WriteLine("  --candidate-dotnet  Run --candidate as a managed DLL with dotnet.");
        Console.WriteLine("  --timeout-ms <n>                 Per-process timeout in ms; 0 disables (default 0).");
        Console.WriteLine("  --max-runtime-ms <n>             Overall run budget in ms; 0 disables (default 0).");
        Console.WriteLine("  --process-memory-limit-mib <n>   Per-process committed-memory cap; 0 disables (default 0).");
        Console.WriteLine("  --job-memory-limit-mib <n>       Whole-job committed-memory cap; 0 disables (default 0).");
        Console.WriteLine("  --memory-limit-mib <n>           Alias for --job-memory-limit-mib.");
        Console.WriteLine("  Non-Windows hosts fail closed when either memory limit is nonzero (Windows Job Objects are required).");
        Console.WriteLine();
        Console.WriteLine("Robustness:");
        Console.WriteLine("  tscs-harness robustness --oracle <tsgo> --candidate <tscs> [options]");
        Console.WriteLine("  --profile <sample|full>  Deterministic corpus subset (default full).");
        Console.WriteLine("  --seed <n>              Corpus seed in decimal or 0x form (default 20261225).");
        Console.WriteLine("  --timeout-ms <n>        Per-process timeout (default 10000).");
        Console.WriteLine("  --max-runtime-ms <n>    Overall runtime budget; 0 disables (default 60000).");
        Console.WriteLine("  --filter <re>           Robustness case-ID regex.");
        Console.WriteLine("  --output <dir>          Generated corpus and robustness.json directory.");
        Console.WriteLine("  --candidate-dotnet      Run --candidate as a managed DLL with dotnet.");
    }
}

internal static class HarnessIdentity
{
    public const int SchemaVersion = 2;
    public const int TimingProtocolVersion = 2;

    public static HarnessIdentitySnapshot Capture()
    {
        var assembly = typeof(Program).Assembly;
        var baseDirectory = AppContext.BaseDirectory;
        var executablePath = Path.Combine(baseDirectory, OperatingSystem.IsWindows() ? "tscs-harness.exe" : "tscs-harness");
        var dllPath = string.IsNullOrEmpty(assembly.Location)
            ? Path.Combine(baseDirectory, "tscs-harness.dll")
            : assembly.Location;
        var depsPath = Path.ChangeExtension(dllPath, ".deps.json");
        var runtimeConfigPath = Path.ChangeExtension(dllPath, ".runtimeconfig.json");
        var (executableSha256, executableBytes) = GetFileIdentity(executablePath);
        var (dllSha256, dllBytes) = GetFileIdentity(dllPath);
        var (depsSha256, depsBytes) = GetFileIdentity(depsPath);
        var (runtimeConfigSha256, runtimeConfigBytes) = GetFileIdentity(runtimeConfigPath);
        var informationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;
        return new HarnessIdentitySnapshot
        {
            ExecutableSha256 = executableSha256,
            ExecutableBytes = executableBytes,
            DllSha256 = dllSha256,
            DllBytes = dllBytes,
            DepsSha256 = depsSha256,
            DepsBytes = depsBytes,
            RuntimeConfigSha256 = runtimeConfigSha256,
            RuntimeConfigBytes = runtimeConfigBytes,
            AssemblyMvid = assembly.ManifestModule.ModuleVersionId.ToString("D"),
            SourceCommit = ExtractSourceCommit(informationalVersion),
            InformationalVersion = informationalVersion,
            AssemblyVersion = assembly.GetName().Version?.ToString() ?? string.Empty,
            StopwatchFrequencyHz = Stopwatch.Frequency,
        };
    }

    private static (string Sha256, long Bytes) GetFileIdentity(string path)
    {
        if (!File.Exists(path))
        {
            return (string.Empty, 0);
        }

        var length = new FileInfo(path).Length;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return (Convert.ToHexString(SHA256.HashData(stream)), length);
    }

    private static string ExtractSourceCommit(string informationalVersion)
    {
        var delimiter = informationalVersion.IndexOf('+');
        if (delimiter >= 0 && delimiter + 1 < informationalVersion.Length)
        {
            return informationalVersion[(delimiter + 1)..].Trim();
        }

        return "unknown";
    }
}

internal sealed class HarnessIdentitySnapshot
{
    public required string ExecutableSha256 { get; init; }
    public required long ExecutableBytes { get; init; }
    public required string DllSha256 { get; init; }
    public required long DllBytes { get; init; }
    public required string DepsSha256 { get; init; }
    public required long DepsBytes { get; init; }
    public required string RuntimeConfigSha256 { get; init; }
    public required long RuntimeConfigBytes { get; init; }
    public required string AssemblyMvid { get; init; }
    public required string SourceCommit { get; init; }
    public required string InformationalVersion { get; init; }
    public required string AssemblyVersion { get; init; }
    public required long StopwatchFrequencyHz { get; init; }

    public bool Matches(HarnessIdentitySnapshot other) =>
        string.Equals(ExecutableSha256, other.ExecutableSha256, StringComparison.Ordinal) &&
        ExecutableBytes == other.ExecutableBytes &&
        string.Equals(DllSha256, other.DllSha256, StringComparison.Ordinal) &&
        DllBytes == other.DllBytes &&
        string.Equals(DepsSha256, other.DepsSha256, StringComparison.Ordinal) &&
        DepsBytes == other.DepsBytes &&
        string.Equals(RuntimeConfigSha256, other.RuntimeConfigSha256, StringComparison.Ordinal) &&
        RuntimeConfigBytes == other.RuntimeConfigBytes &&
        string.Equals(AssemblyMvid, other.AssemblyMvid, StringComparison.Ordinal) &&
        string.Equals(SourceCommit, other.SourceCommit, StringComparison.Ordinal) &&
        string.Equals(InformationalVersion, other.InformationalVersion, StringComparison.Ordinal) &&
        string.Equals(AssemblyVersion, other.AssemblyVersion, StringComparison.Ordinal) &&
        StopwatchFrequencyHz == other.StopwatchFrequencyHz;
}

internal sealed class HarnessOptions
{
    public required string OracleExecutable { get; init; }
    public required string CandidateExecutable { get; init; }
    public required string OutputDirectory { get; init; }
    public int Samples { get; init; } = 5;
    public int Warmups { get; init; } = 3;
    public bool ServerGc { get; init; }
    public bool CandidateUsesDotnet { get; init; }
    public Regex Filter { get; init; } = new(".*", RegexOptions.CultureInvariant);
    public int TimeoutMs { get; init; }
    public int MaxRuntimeMs { get; init; }
    public long ProcessMemoryLimitBytes { get; init; }
    public long JobMemoryLimitBytes { get; init; }
    public bool HasMemoryLimits => ProcessMemoryLimitBytes > 0 || JobMemoryLimitBytes > 0;

    public static HarnessOptions Parse(string[] args)
    {
        string? oracle = null;
        string? candidate = null;
        var output = Path.Combine(Environment.CurrentDirectory, "artifacts", "harness");
        var samples = 5;
        var warmups = 3;
        var serverGc = false;
        var candidateUsesDotnet = false;
        var filter = new Regex(".*", RegexOptions.CultureInvariant);
        var timeoutMs = 0;
        var maxRuntimeMs = 0;
        var processMemoryLimitBytes = 0L;
        var jobMemoryLimitBytes = 0L;
        for (var i = 0; i < args.Length; i++)
        {
            var argument = args[i];
            switch (argument)
            {
                case "--oracle":
                    oracle = TakeValue(args, ref i, argument);
                    break;
                case "--candidate":
                    candidate = TakeValue(args, ref i, argument);
                    break;
                case "--output":
                    output = TakeValue(args, ref i, argument);
                    break;
                case "--samples":
                    samples = int.Parse(TakeValue(args, ref i, argument), CultureInfo.InvariantCulture);
                    break;
                case "--warmups":
                    warmups = int.Parse(TakeValue(args, ref i, argument), CultureInfo.InvariantCulture);
                    break;
                case "--filter":
                    filter = new Regex(TakeValue(args, ref i, argument), RegexOptions.CultureInvariant);
                    break;
                case "--server-gc":
                    serverGc = true;
                    break;
                case "--candidate-dotnet":
                    candidateUsesDotnet = true;
                    break;
                case "--timeout-ms":
                    timeoutMs = ParseNonNegativeInt(TakeValue(args, ref i, argument), argument);
                    break;
                case "--max-runtime-ms":
                    maxRuntimeMs = ParseNonNegativeInt(TakeValue(args, ref i, argument), argument);
                    break;
                case "--process-memory-limit-mib":
                    processMemoryLimitBytes = ParseMemoryLimitMiB(TakeValue(args, ref i, argument), argument);
                    break;
                case "--job-memory-limit-mib":
                case "--memory-limit-mib":
                    jobMemoryLimitBytes = ParseMemoryLimitMiB(TakeValue(args, ref i, argument), argument);
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{argument}'.");
            }
        }

        if (oracle is null || candidate is null)
        {
            throw new ArgumentException("--oracle and --candidate are required.");
        }

        if (samples <= 0 || warmups < 0)
        {
            throw new ArgumentException("--samples must be positive and --warmups must be non-negative.");
        }

        return new HarnessOptions
        {
            OracleExecutable = Path.GetFullPath(oracle),
            CandidateExecutable = Path.GetFullPath(candidate),
            OutputDirectory = Path.GetFullPath(output),
            Samples = samples,
            Warmups = warmups,
            ServerGc = serverGc,
            CandidateUsesDotnet = candidateUsesDotnet,
            Filter = filter,
            TimeoutMs = timeoutMs,
            MaxRuntimeMs = maxRuntimeMs,
            ProcessMemoryLimitBytes = processMemoryLimitBytes,
            JobMemoryLimitBytes = jobMemoryLimitBytes,
        };
    }

    private static int ParseNonNegativeInt(string text, string option)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 0)
        {
            throw new ArgumentException($"Option '{option}' expects a non-negative integer.");
        }

        return value;
    }

    private static long ParseMemoryLimitMiB(string text, string option)
    {
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ||
            value < 0 ||
            value > long.MaxValue / 1048576L)
        {
            throw new ArgumentException($"Option '{option}' expects a non-negative MiB value within the 64-bit byte range.");
        }

        return value * 1048576L;
    }

    private static string TakeValue(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"Option '{option}' expects a value.");
        }

        return args[++index];
    }
}

internal sealed record Workload(string Name, string[] Arguments, int MediumFileCount, bool IncludeGeneric, int HugeFileLines)
{
    public static readonly Workload[] All =
    [
        new("version", ["--version"], 0, false, 0),
        new("medium", ["--project", ".", "--pretty", "false"], 64, false, 0),
        new("declarations", ["--project", ".", "--pretty", "false"], 64, true, 0),
        new("huge-file", ["--project", ".", "--pretty", "false"], 0, false, 16384),
    ];
}

internal static class FixtureBuilder
{
    public static void Prepare(Workload workload, string root)
    {
        Directory.CreateDirectory(root);
        if (workload.Name == "version")
        {
            Directory.CreateDirectory(Path.Combine(root, "oracle"));
            Directory.CreateDirectory(Path.Combine(root, "candidate"));
            return;
        }

        foreach (var backend in new[] { "oracle", "candidate" })
        {
            var directory = Path.Combine(root, backend);
            Directory.CreateDirectory(Path.Combine(directory, "src"));
            var emitDeclarationOnly = workload.Name == "declarations";
            var config = new FixtureConfig
            {
                CompilerOptions = new FixtureCompilerOptions
                {
                    Target = "es2022",
                    Module = "esnext",
                    ModuleResolution = "bundler",
                    Lib = ["es5"],
                    Strict = true,
                    SkipLibCheck = true,
                    Declaration = true,
                    EmitDeclarationOnly = emitDeclarationOnly ? true : null,
                    RootDir = "src",
                    OutDir = "out",
                },
                Include = ["src/**/*.ts"],
            };
            File.WriteAllText(
                Path.Combine(directory, "tsconfig.json"),
                JsonSerializer.Serialize(config, FixtureJsonContext.Default.FixtureConfig),
                new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(directory, "package.json"), "{\"private\":true,\"type\":\"module\"}", new UTF8Encoding(false));
            if (workload.MediumFileCount > 0)
            {
                for (var file = 0; file < workload.MediumFileCount; file++)
                {
                    var builder = new StringBuilder();
                    for (var item = 0; item < 24; item++)
                    {
                        builder.Append(CultureInfo.InvariantCulture, $"export interface Item{item} {{ name: string; count: number; values: readonly number[] }}\n");
                        builder.Append(CultureInfo.InvariantCulture, $"export const value{item}: Item{item} = {{ name: '日本語😀', count: {item}, values: [1, 2, 3] }};\n");
                    }

                    File.WriteAllText(Path.Combine(directory, "src", $"f{file}.ts"), builder.ToString(), new UTF8Encoding(false));
                }
            }

            if (workload.IncludeGeneric)
            {
                File.WriteAllText(
                    Path.Combine(directory, "src", "generic.ts"),
                    "export type Flatten<T> = T extends readonly (infer U)[] ? Flatten<U> : T;\n" +
                    "export type Values<T> = { [K in keyof T]: { key: K; value: Flatten<T[K]> } }[keyof T];\n" +
                    "export type Model = Values<{ a: number[]; b: string[][]; c: { x: boolean } }>;\n",
                    new UTF8Encoding(false));
            }

            if (workload.HugeFileLines > 0)
            {
                var builder = new StringBuilder(workload.HugeFileLines * 120);
                for (var index = 0; index < workload.HugeFileLines; index++)
                {
                    builder.Append(CultureInfo.InvariantCulture, $"export const value{index}: {{ count: number; text: string }} = {{ count: {index}, text: '日本語😀' }};\n");
                }

                File.WriteAllText(Path.Combine(directory, "src", "index.ts"), builder.ToString(), new UTF8Encoding(false));
            }
        }
    }
}

internal sealed class RuntimeBudget
{
    private readonly int maxRuntimeMs;
    private readonly Func<long> elapsedMillisecondsProvider;

    public RuntimeBudget(HarnessOptions options, Stopwatch stopwatch)
        : this(options, () => stopwatch.ElapsedMilliseconds)
    {
    }

    internal RuntimeBudget(HarnessOptions options, Func<long> elapsedMillisecondsProvider)
    {
        ArgumentNullException.ThrowIfNull(elapsedMillisecondsProvider);
        maxRuntimeMs = options.MaxRuntimeMs;
        this.elapsedMillisecondsProvider = elapsedMillisecondsProvider;
    }

    public bool IsEnabled => maxRuntimeMs > 0;

    public bool IsExhausted => maxRuntimeMs > 0 && elapsedMillisecondsProvider() >= maxRuntimeMs;

    public int GetEffectiveTimeoutMs(int perProcessTimeoutMs, out bool deadlineIsOverallBudget)
    {
        deadlineIsOverallBudget = false;
        if (maxRuntimeMs <= 0)
        {
            return perProcessTimeoutMs;
        }

        var remainingMs = maxRuntimeMs - elapsedMillisecondsProvider();
        if (remainingMs <= 0)
        {
            deadlineIsOverallBudget = true;
            return 0;
        }

        var remainingClamped = (int)Math.Min(remainingMs, int.MaxValue);
        if (perProcessTimeoutMs > 0 && perProcessTimeoutMs <= remainingClamped)
        {
            return perProcessTimeoutMs;
        }

        deadlineIsOverallBudget = true;
        return remainingClamped;
    }

    public void ThrowIfExceeded(string description)
    {
        if (IsExhausted)
        {
            throw new HarnessRunFailureException(
                $"{description}: runtime budget of {maxRuntimeMs} ms exceeded.",
                runtimeBudgetExceeded: true);
        }
    }
}

internal sealed class HarnessRunFailureException : Exception
{
    public HarnessRunFailureException(
        string message,
        bool timedOut = false,
        bool runtimeBudgetExceeded = false,
        bool memoryLimitExceeded = false)
        : base(message)
    {
        TimedOut = timedOut;
        RuntimeBudgetExceeded = runtimeBudgetExceeded;
        MemoryLimitExceeded = memoryLimitExceeded;
    }

    public bool TimedOut { get; }

    public bool RuntimeBudgetExceeded { get; }

    public bool MemoryLimitExceeded { get; }
}

internal sealed class ProcessExecutionResult
{
    public required int ExitCode { get; init; }
    public required double ElapsedMilliseconds { get; init; }
    public required double ProcessorMilliseconds { get; init; }
    public required long PeakWorkingSetBytes { get; init; }
    public required double JobAttachMilliseconds { get; init; }
    public required double PostExitCleanupMilliseconds { get; init; }
    public required string StandardOutput { get; init; }
    public required string StandardError { get; init; }
    public required bool TimedOut { get; init; }
    public required bool RuntimeBudgetExceeded { get; init; }
    public required bool MemoryLimitExceeded { get; init; }
    public string? FailureReason { get; init; }
}

internal sealed class ProcessElapsedTimer
{
    private readonly long startTimestamp = Stopwatch.GetTimestamp();
    private long stopTimestamp;

    public double ElapsedMilliseconds
    {
        get
        {
            var end = Volatile.Read(ref stopTimestamp);
            if (end == 0)
            {
                end = Stopwatch.GetTimestamp();
            }

            return Stopwatch.GetElapsedTime(startTimestamp, end).TotalMilliseconds;
        }
    }

    public void MarkExit() => Interlocked.CompareExchange(ref stopTimestamp, Stopwatch.GetTimestamp(), 0);
}

internal enum ProcessWaitOutcome
{
    Exited,
    TimedOut,
    RuntimeBudgetExceeded,
    MemoryLimitExceeded,
}

internal sealed class RunObservation
{
    public required string Backend { get; init; }
    public required int ExitCode { get; init; }
    public required double ElapsedMilliseconds { get; init; }
    public required double ProcessorMilliseconds { get; init; }
    public required long PeakWorkingSetBytes { get; init; }
    public required double JobAttachMilliseconds { get; init; }
    public required double PostExitCleanupMilliseconds { get; init; }
    public required string StandardOutput { get; init; }
    public required string StandardError { get; init; }
    public required SortedDictionary<string, string> Artifacts { get; init; }
    public required string OutputFingerprint { get; init; }
}

internal sealed class HarnessReport
{
    public required DateTimeOffset TimestampUtc { get; init; }
    public required int HarnessSchemaVersion { get; init; }
    public required int TimingProtocolVersion { get; init; }
    public required string HarnessExecutableSha256 { get; init; }
    public required string HarnessDllSha256 { get; init; }
    public required string HarnessDepsSha256 { get; init; }
    public required string HarnessRuntimeConfigSha256 { get; init; }
    public required long HarnessExecutableBytes { get; init; }
    public required long HarnessDllBytes { get; init; }
    public required long HarnessDepsBytes { get; init; }
    public required long HarnessRuntimeConfigBytes { get; init; }
    public required string HarnessAssemblyMvid { get; init; }
    public required string HarnessSourceCommit { get; init; }
    public required string HarnessInformationalVersion { get; init; }
    public required string HarnessAssemblyVersion { get; init; }
    public required bool HarnessIdentityUnchangedDuringRun { get; init; }
    public required long StopwatchFrequencyHz { get; init; }
    public required string OracleExecutable { get; init; }
    public required string CandidateExecutable { get; init; }
    public required long OracleExecutableBytes { get; init; }
    public required long CandidateExecutableBytes { get; init; }
    public required string OracleExecutableSha256 { get; init; }
    public required string CandidateExecutableSha256 { get; init; }
    public required string OraclePayloadDigest { get; init; }
    public required string CandidatePayloadDigest { get; init; }
    public required List<RobustnessPayloadEntry> OraclePayload { get; init; }
    public required List<RobustnessPayloadEntry> CandidatePayload { get; init; }
    public required bool OraclePayloadUnchangedDuringRun { get; init; }
    public required bool CandidatePayloadUnchangedDuringRun { get; init; }
    public required int Samples { get; init; }
    public required int Warmups { get; init; }
    public required bool ServerGc { get; init; }
    public required bool CandidateUsesDotnet { get; init; }
    public required MachineInfo Machine { get; init; }
    public required List<WorkloadSummary> Workloads { get; init; }
    public required NoiseControlSummary NoiseControl { get; init; }
    public required string Status { get; init; }
    public required bool Passed { get; init; }
    public string? Failure { get; init; }
    public required bool TimedOut { get; init; }
    public required bool RuntimeBudgetExceeded { get; init; }
    public required bool MemoryLimitExceeded { get; init; }
    public required int TimeoutMs { get; init; }
    public required int MaxRuntimeMs { get; init; }
    public required long ProcessMemoryLimitBytes { get; init; }
    public required long JobMemoryLimitBytes { get; init; }
}

internal sealed class NoiseControlSummary
{
    public required NoiseGroupSummary Version { get; init; }
    public required NoiseGroupSummary Medium { get; init; }
    public required NoiseGroupSummary Declarations { get; init; }
    public required NoiseGroupSummary HugeFile { get; init; }

    public static NoiseControlSummary CreateEmpty() => new()
    {
        Version = NoiseGroupSummary.CreateEmpty(),
        Medium = NoiseGroupSummary.CreateEmpty(),
        Declarations = NoiseGroupSummary.CreateEmpty(),
        HugeFile = NoiseGroupSummary.CreateEmpty(),
    };
}

internal sealed class NoiseGroupSummary
{
    public required int Samples { get; init; }
    public required double P95RelativeDifference { get; init; }
    public double? P95AbsoluteDifferenceMs { get; init; }
    public required double MedianRelativeDifference { get; init; }
    public required double MedianAbsoluteDifferenceMs { get; init; }
    public required double MaxAbsoluteDifferenceMs { get; init; }
    public List<NoisePairSample>? RawSamples { get; init; }
    public List<NoisePairSample>? WarmupSamples { get; init; }
    public string? ControlRole { get; init; }
    public string? ExecutableSha256 { get; init; }

    public static NoiseGroupSummary CreateEmpty() => new()
    {
        Samples = 0,
        P95RelativeDifference = 0,
        P95AbsoluteDifferenceMs = null,
        MedianRelativeDifference = 0,
        MedianAbsoluteDifferenceMs = 0,
        MaxAbsoluteDifferenceMs = 0,
        RawSamples = null,
        WarmupSamples = null,
        ControlRole = null,
        ExecutableSha256 = null,
    };

    public static NoiseGroupSummary From(
        IReadOnlyList<NoisePairSample> samples,
        IReadOnlyList<NoisePairSample>? warmupSamples = null,
        string? controlRole = null,
        string? executableSha256 = null)
    {
        if (samples.Count == 0)
        {
            return CreateEmpty();
        }

        var sortedRelative = samples.Select(static sample => sample.RelativeDifference).Order().ToArray();
        var sortedAbsolute = samples.Select(static sample => sample.AbsoluteDifferenceMs).Order().ToArray();
        // Nearest-rank p95 over the actual measured pairs. With 15 pairs this is
        // the maximum; calibration and formal runs should use at least 31 pairs.
        var p95Index = Math.Clamp((int)Math.Ceiling(sortedRelative.Length * 0.95) - 1, 0, sortedRelative.Length - 1);
        return new NoiseGroupSummary
        {
            Samples = samples.Count,
            P95RelativeDifference = sortedRelative[p95Index],
            P95AbsoluteDifferenceMs = sortedAbsolute[p95Index],
            MedianRelativeDifference = Median(sortedRelative),
            MedianAbsoluteDifferenceMs = Median(sortedAbsolute),
            MaxAbsoluteDifferenceMs = sortedAbsolute[^1],
            RawSamples = samples.ToList(),
            WarmupSamples = warmupSamples?.ToList(),
            ControlRole = controlRole,
            ExecutableSha256 = executableSha256,
        };
    }

    private static double Median(IReadOnlyList<double> sortedValues)
    {
        var middle = sortedValues.Count / 2;
        return (sortedValues.Count & 1) == 0
            ? (sortedValues[middle - 1] + sortedValues[middle]) / 2
            : sortedValues[middle];
    }
}

internal sealed class NoisePairSample
{
    public required int Iteration { get; init; }
    public required string Order { get; init; }
    public string? Phase { get; init; }
    public string? FirstBackend { get; init; }
    public string? SecondBackend { get; init; }
    public required double FirstElapsedMs { get; init; }
    public required double SecondElapsedMs { get; init; }
    public required double FirstCpuMs { get; init; }
    public required double SecondCpuMs { get; init; }
    public required long FirstPeakWorkingSetBytes { get; init; }
    public required long SecondPeakWorkingSetBytes { get; init; }
    public double? FirstJobAttachMs { get; init; }
    public double? SecondJobAttachMs { get; init; }
    public double? FirstPostExitCleanupMs { get; init; }
    public double? SecondPostExitCleanupMs { get; init; }
    public required double AbsoluteDifferenceMs { get; init; }
    public required double RelativeDifference { get; init; }
}

internal sealed class WorkloadPairSample
{
    public required int Iteration { get; init; }
    public required string Phase { get; init; }
    public required string Order { get; init; }
    public required string FirstBackend { get; init; }
    public required string SecondBackend { get; init; }
    public required int FirstExitCode { get; init; }
    public required int SecondExitCode { get; init; }
    public required double FirstElapsedMs { get; init; }
    public required double SecondElapsedMs { get; init; }
    public required double FirstCpuMs { get; init; }
    public required double SecondCpuMs { get; init; }
    public required long FirstPeakWorkingSetBytes { get; init; }
    public required long SecondPeakWorkingSetBytes { get; init; }
    public required double FirstJobAttachMs { get; init; }
    public required double SecondJobAttachMs { get; init; }
    public required double FirstPostExitCleanupMs { get; init; }
    public required double SecondPostExitCleanupMs { get; init; }
    public required string FirstOutputFingerprint { get; init; }
    public required string SecondOutputFingerprint { get; init; }
    public required string FirstStdoutSha256 { get; init; }
    public required string SecondStdoutSha256 { get; init; }
    public required string FirstStderrSha256 { get; init; }
    public required string SecondStderrSha256 { get; init; }
    public required string FirstArtifactsDigest { get; init; }
    public required string SecondArtifactsDigest { get; init; }
    public required double OracleElapsedMs { get; init; }
    public required double CandidateElapsedMs { get; init; }
    public required bool PairEquivalent { get; init; }
}

internal sealed class MachineInfo
{
    public required string MachineName { get; init; }
    public required string OperatingSystem { get; init; }
    public required string ProcessArchitecture { get; init; }
    public required int LogicalProcessorCount { get; init; }
    public required string DotnetVersion { get; init; }
}

internal sealed class WorkloadSummary
{
    public required string Name { get; init; }
    public required MetricSummary OracleElapsedMs { get; init; }
    public required MetricSummary CandidateElapsedMs { get; init; }
    public required MetricSummary OracleCpuMs { get; init; }
    public required MetricSummary CandidateCpuMs { get; init; }
    public required MetricSummary OraclePeakWorkingSetBytes { get; init; }
    public required MetricSummary CandidatePeakWorkingSetBytes { get; init; }
    public required double ElapsedRatio { get; init; }
    public required string OutputFingerprint { get; init; }
    public WorkMetricsSummary? WorkMetrics { get; init; }
    public List<WorkloadPairSample>? RawSamples { get; init; }
    public List<WorkloadPairSample>? WarmupSamples { get; init; }
}

internal sealed class WorkMetricsSummary
{
    public required int Modules { get; init; }
    public required int Libraries { get; init; }
    public required int TopLevelStatements { get; init; }
    public required int TypeSymbols { get; init; }
    public required int ValueSymbols { get; init; }
    public required int Diagnostics { get; init; }
    public required int EmittedFiles { get; init; }
}

internal sealed class MetricSummary
{
    public required double Median { get; init; }
    public required double Mean { get; init; }
    public required double Min { get; init; }
    public required double Max { get; init; }

    public static MetricSummary From(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0)
        {
            throw new ArgumentException("At least one value is required.", nameof(values));
        }

        var middle = sorted.Length / 2;
        var median = (sorted.Length & 1) == 0 ? (sorted[middle - 1] + sorted[middle]) / 2 : sorted[middle];
        return new MetricSummary
        {
            Median = median,
            Mean = sorted.Average(),
            Min = sorted[0],
            Max = sorted[^1],
        };
    }
}

internal sealed class FixtureConfig
{
    public required FixtureCompilerOptions CompilerOptions { get; init; }
    public required string[] Include { get; init; }
}

internal sealed class FixtureCompilerOptions
{
    public required string Target { get; init; }
    public required string Module { get; init; }
    public required string ModuleResolution { get; init; }
    public required string[] Lib { get; init; }
    public required bool Strict { get; init; }
    public required bool SkipLibCheck { get; init; }
    public required bool Declaration { get; init; }
    public bool? EmitDeclarationOnly { get; init; }
    public required string RootDir { get; init; }
    public required string OutDir { get; init; }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = true)]
[JsonSerializable(typeof(HarnessReport))]
[JsonSerializable(typeof(FixtureConfig))]
internal sealed partial class HarnessJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(FixtureConfig))]
internal sealed partial class FixtureJsonContext : JsonSerializerContext;

internal static class WindowsProcessMetrics
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCounters
    {
        public uint Size;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
    }

    public static long GetPeakWorkingSet(nint processHandle)
    {
        var counters = new ProcessMemoryCounters { Size = (uint)Marshal.SizeOf<ProcessMemoryCounters>() };
        if (!GetProcessMemoryInfo(processHandle, ref counters, counters.Size))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        return checked((long)counters.PeakWorkingSetSize);
    }

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessMemoryInfo(nint process, ref ProcessMemoryCounters counters, uint size);
}
