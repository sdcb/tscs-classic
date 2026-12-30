using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace TypeScriptCS.IncrementalObserver;

internal static class ScenarioSuite
{
    internal static async Task<int> RunCleanSuiteAsync(
        string outRoot,
        uint seed,
        int longSteps,
        string? label,
        CancellationToken cancellationToken)
    {
        if (longSteps < 0 || longSteps > 512)
        {
            throw new ArgumentException("--long-steps must be between 0 and 512.");
        }

        var generatedAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var environment = EnvironmentProbe.Capture();
        var layout = EvidenceLayout.CreateFresh(outRoot);
        var definitions = ScenarioDefinitions.Build(seed, longSteps);
        var prepared = new List<PreparedScenario>(definitions.Count);

        foreach (var definition in definitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var editSteps = ScenarioDefinitions.NormalizeEditSteps(definition.EditSteps);
            var steps = SequencePlan.Normalize(editSteps);
            var workspace = layout.InputPath(definition.Name, "workspace");
            var initialFiles = FixtureCatalog.CopyWorkspace(workspace);
            var sequenceDocument = new InputSequenceDocument(
                ObserverSchema.Version,
                definition.Name,
                definition.Description,
                definition.Coverage,
                editSteps);
            var sequencePath = layout.InputPath(definition.Name, "sequence.json");
            JsonIo.Write(sequencePath, sequenceDocument);
            var inputSummary = new ScenarioInputSummary(
                definition.Name,
                definition.Description,
                definition.Coverage,
                $"inputs/{definition.Name}/workspace",
                $"inputs/{definition.Name}/sequence.json",
                editSteps.Count,
                initialFiles);
            JsonIo.Write(layout.InputPath(definition.Name, "input.json"), inputSummary);
            prepared.Add(new PreparedScenario(definition, workspace, inputSummary, steps));
        }

        var manifest = new InputManifest(
            ObserverSchema.Version,
            "scenario-suite-inputs",
            generatedAt,
            label,
            environment,
            ObserverSchema.CaptureMode,
            FormalPerformanceClaim: false,
            prepared.Select(static item => item.InputSummary).ToArray());
        JsonIo.Write(Path.Combine(layout.Inputs, "manifest.json"), manifest);

        var summaries = new List<ScenarioSummary>(prepared.Count);
        foreach (var item in prepared)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await ObservationRunner.RunAsync(
                item.Definition.Name,
                item.ProjectInput,
                item.InputSummary.ProjectInput,
                item.Steps,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var scenarioAssertions = item.Definition.SpecificAssertions(
                result.Baseline.Generations,
                result.Warm.Generations,
                result.Diffs.Generations);
            var summary = WriteScenarioEvidence(
                layout,
                item.Definition.Name,
                item.Definition.Description,
                item.Definition.Coverage,
                item.InputSummary.EditSteps,
                item.InputSummary.InitialInputFiles.Select(static file => file.RelativePath).ToArray(),
                result,
                scenarioAssertions);
            summaries.Add(summary);
            var marker = summary.Passed ? "PASS" : "FAIL";
            Console.WriteLine(
                $"[{marker}] {summary.Name}: generations={summary.Generations} assertions={summary.AssertionCount} " +
                $"reused={summary.TotalProjectFilesReused} reparsed={summary.TotalProjectFilesReparsed} " +
                $"cacheHits={summary.TotalCacheHitsDelta} cacheMisses={summary.TotalCacheMissesDelta}");
        }

        var finalHeap = MemorySampler.ForceGcCheckpoint();
        var totalAssertions = summaries.Sum(static summary => summary.AssertionCount);
        var failedAssertions = summaries.Sum(static summary => summary.FailedAssertionCount);
        var suite = new SuiteReport(
            ObserverSchema.Version,
            "scenario-suite",
            generatedAt,
            label,
            environment,
            seed,
            longSteps,
            FormalPerformanceClaim: false,
            summaries.All(static summary => summary.Passed),
            summaries.Count,
            summaries.Sum(static summary => summary.Generations),
            totalAssertions,
            failedAssertions,
            summaries.Sum(static summary => summary.TotalDiagnosticsCompared),
            summaries.Sum(static summary => summary.TotalProjectFilesReused),
            summaries.Sum(static summary => summary.TotalProjectFilesReparsed),
            summaries.Sum(static summary => summary.TotalCacheHitsDelta),
            summaries.Sum(static summary => summary.TotalCacheMissesDelta),
            finalHeap,
            summaries);
        JsonIo.Write(Path.Combine(layout.Outputs, "report.json"), suite);
        WriteSummaryMarkdown(Path.Combine(layout.Outputs, "summary.md"), suite);
        Console.WriteLine(
            $"[{(suite.Passed ? "PASS" : "FAIL")}] scenario suite: scenarios={suite.ScenarioCount} " +
            $"generations={suite.GenerationCount} assertions={suite.AssertionCount} failed={suite.FailedAssertionCount}");
        Console.WriteLine($"Evidence: {layout.Root}");
        return suite.Passed ? 0 : 1;
    }

    internal static async Task<int> RunObserveAsync(
        string projectInput,
        string sequenceInput,
        string outRoot,
        string? nameOverride,
        string? label,
        CancellationToken cancellationToken)
    {
        var projectFullPath = Path.GetFullPath(projectInput);
        if (!Directory.Exists(projectFullPath) && !File.Exists(projectFullPath))
        {
            throw new FileNotFoundException($"Observed project input was not found: {projectInput}", projectFullPath);
        }

        var sequenceFullPath = Path.GetFullPath(sequenceInput);
        if (!File.Exists(sequenceFullPath))
        {
            throw new FileNotFoundException($"Sequence file was not found: {sequenceInput}", sequenceFullPath);
        }

        var generatedAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var environment = EnvironmentProbe.Capture();
        var loaded = SequencePlan.LoadDocument(sequenceFullPath);
        var scenarioName = MakeSafeName(nameOverride ?? loaded.Name);
        var editSteps = ScenarioDefinitions.NormalizeEditSteps(loaded.Steps);
        var steps = SequencePlan.Normalize(editSteps);
        var layout = EvidenceLayout.CreateFresh(outRoot);
        var sequenceDocument = loaded with
        {
            Name = scenarioName,
            Coverage = loaded.Coverage ?? [],
            Steps = editSteps,
        };
        var sequencePath = layout.InputPath(scenarioName, "sequence.json");
        JsonIo.Write(sequencePath, sequenceDocument);

        var result = await ObservationRunner.RunAsync(
            scenarioName,
            projectFullPath,
            projectFullPath,
            steps,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var initialFiles = result.Baseline.Generations[0].Snapshot.Files
            .Select(static file => new InputFileDigest(
                file.RelativePath,
                file.Length,
                file.ContentVersion.StartsWith("sha256:", StringComparison.Ordinal)
                    ? file.ContentVersion[7..]
                    : file.ContentVersion))
            .ToArray();
        var inputSummary = new ScenarioInputSummary(
            scenarioName,
            loaded.Description,
            sequenceDocument.Coverage,
            projectFullPath,
            $"inputs/{scenarioName}/sequence.json",
            editSteps.Count,
            initialFiles);
        JsonIo.Write(layout.InputPath(scenarioName, "input.json"), inputSummary);
        JsonIo.Write(
            Path.Combine(layout.Inputs, "manifest.json"),
            new InputManifest(
                ObserverSchema.Version,
                "observe-inputs",
                generatedAt,
                label,
                environment,
                ObserverSchema.CaptureMode,
                FormalPerformanceClaim: false,
                [inputSummary]));

        var summary = WriteScenarioEvidence(
            layout,
            scenarioName,
            loaded.Description,
            sequenceDocument.Coverage,
            editSteps.Count,
            initialFiles.Select(static file => file.RelativePath).ToArray(),
            result,
            []);
        var suite = new SuiteReport(
            ObserverSchema.Version,
            "observe",
            generatedAt,
            label,
            environment,
            Seed: 0,
            LongSequenceSteps: editSteps.Count,
            FormalPerformanceClaim: false,
            summary.Passed,
            ScenarioCount: 1,
            GenerationCount: summary.Generations,
            AssertionCount: summary.AssertionCount,
            FailedAssertionCount: summary.FailedAssertionCount,
            TotalDiagnosticsCompared: summary.TotalDiagnosticsCompared,
            TotalProjectFilesReused: summary.TotalProjectFilesReused,
            TotalProjectFilesReparsed: summary.TotalProjectFilesReparsed,
            TotalCacheHitsDelta: summary.TotalCacheHitsDelta,
            TotalCacheMissesDelta: summary.TotalCacheMissesDelta,
            PostDisposeForcedGcManagedHeapBytes: summary.PostDisposeForcedGcManagedHeapBytes,
            [summary]);
        JsonIo.Write(Path.Combine(layout.Outputs, "report.json"), suite);
        WriteSummaryMarkdown(Path.Combine(layout.Outputs, "summary.md"), suite);
        Console.WriteLine(
            $"[{(suite.Passed ? "PASS" : "FAIL")}] observe {scenarioName}: generations={summary.Generations} " +
            $"assertions={summary.AssertionCount} failed={summary.FailedAssertionCount} reused={summary.TotalProjectFilesReused} " +
            $"cacheHits={summary.TotalCacheHitsDelta} cacheMisses={summary.TotalCacheMissesDelta}");
        Console.WriteLine($"Evidence: {layout.Root}");
        return suite.Passed ? 0 : 1;
    }

    private static ScenarioSummary WriteScenarioEvidence(
        EvidenceLayout layout,
        string name,
        string description,
        IReadOnlyList<string> coverage,
        int editSteps,
        IReadOnlyList<string> inputFiles,
        ObservationRunResult result,
        IReadOnlyList<AssertionObservation> scenarioAssertions)
    {
        var invariants = result.Diffs.Generations.SelectMany(static generation => generation.Assertions).ToArray();
        var allAssertions = invariants.Concat(scenarioAssertions).ToArray();
        var failed = allAssertions.Where(static assertion => !assertion.Passed).ToArray();
        var passed = failed.Length == 0;
        var baselinePath = layout.BaselinePath(name);
        var warmPath = layout.WarmOutputPath(name);
        var diffPath = layout.DiffPath(name);
        JsonIo.Write(baselinePath, result.Baseline);
        JsonIo.Write(warmPath, result.Warm);
        JsonIo.Write(diffPath, result.Diffs);
        var warmGenerations = result.Warm.Generations;
        var last = warmGenerations[^1].Compilation;
        var summary = new ScenarioSummary(
            name,
            description,
            coverage,
            editSteps,
            warmGenerations.Count,
            passed,
            allAssertions.Length,
            failed.Length,
            last.DiagnosticCounts.Total,
            last.DiagnosticCounts.Errors,
            result.Baseline.Generations.Sum(static generation => generation.DiagnosticCounts.Total) +
                warmGenerations.Sum(static generation => generation.Compilation.DiagnosticCounts.Total),
            warmGenerations.Sum(static generation => generation.ParseReuse?.ReusedCount ?? 0),
            warmGenerations.Sum(static generation => generation.ParseReuse?.ReparsedCount ?? 0),
            warmGenerations.Sum(static generation => generation.ParseReuse?.AddedCount ?? 0),
            warmGenerations.Sum(static generation => generation.ParseReuse?.DeletedCount ?? 0),
            warmGenerations.Sum(static generation => generation.SyntaxCache?.HitsDelta ?? 0),
            warmGenerations.Sum(static generation => generation.SyntaxCache?.MissesDelta ?? 0),
            warmGenerations.Sum(static generation => generation.Compilation.Timing.ElapsedMilliseconds),
            result.Baseline.Generations.Sum(static generation => generation.Timing.ElapsedMilliseconds),
            warmGenerations.Sum(static generation => generation.Compilation.Memory.AllocatedBytesDelta),
            result.Baseline.Generations.Sum(static generation => generation.Memory.AllocatedBytesDelta),
            result.PostDisposeForcedGcManagedHeapBytes,
            inputFiles,
            RelativeToRoot(layout.Root, baselinePath),
            RelativeToRoot(layout.Root, warmPath),
            RelativeToRoot(layout.Root, diffPath),
            allAssertions);
        JsonIo.Write(layout.ScenarioSummaryPath(name), summary);
        return summary;
    }

    private static void WriteSummaryMarkdown(string path, SuiteReport suite)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# tscs incremental diagnostics observation");
        builder.AppendLine();
        builder.AppendLine($"- Result: **{(suite.Passed ? "PASS" : "FAIL")}**");
        builder.AppendLine($"- Kind: `{suite.Kind}`");
        builder.AppendLine($"- Generated (UTC): `{suite.GeneratedAtUtc}`");
        if (!string.IsNullOrWhiteSpace(suite.Label))
        {
            builder.AppendLine($"- Label: {suite.Label}");
        }

        builder.AppendLine($"- Scope: serial single-pass correctness observation; `ProjectSnapshotCaptureMode={ObserverSchema.CaptureMode}`; warm side uses `SyntaxReuseSession`, cold side uses a fresh `ProjectSnapshot` for every generation.");
        builder.AppendLine("- Timing and memory are single serial observations of snapshot capture plus diagnostics compilation. They are not a formal performance sample and support no speedup claim.");
        builder.AppendLine($"- Seed: `{suite.Seed}`; seeded edit steps: `{suite.LongSequenceSteps}`");
        builder.AppendLine($"- Assertions: {suite.AssertionCount - suite.FailedAssertionCount}/{suite.AssertionCount} passed; generations: {suite.GenerationCount}; scenarios: {suite.ScenarioCount}");
        builder.AppendLine($"- Final forced-GC managed heap: {suite.PostDisposeForcedGcManagedHeapBytes.ToString("N0", CultureInfo.InvariantCulture)} bytes");
        builder.AppendLine();
        builder.AppendLine("| Scenario | Gens | Pass | Reused | Reparsed | Added | Deleted | Cache hits | Cache misses | Warm ms | Cold ms | Final errors |");
        builder.AppendLine("| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var scenario in suite.Scenarios)
        {
            builder.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"| {scenario.Name} | {scenario.Generations} | {(scenario.Passed ? "PASS" : "FAIL")} | {scenario.TotalProjectFilesReused} | {scenario.TotalProjectFilesReparsed} | {scenario.TotalProjectFilesAdded} | {scenario.TotalProjectFilesDeleted} | {scenario.TotalCacheHitsDelta} | {scenario.TotalCacheMissesDelta} | {scenario.WarmElapsedMillisecondsTotal:F3} | {scenario.ColdElapsedMillisecondsTotal:F3} | {scenario.FinalErrorCount} |"));
        }

        var failures = suite.Scenarios
            .SelectMany(scenario => scenario.ScenarioAssertions.Select(assertion => (scenario.Name, Assertion: assertion)))
            .Where(static item => !item.Assertion.Passed)
            .ToArray();
        if (failures.Length > 0)
        {
            builder.AppendLine();
            builder.AppendLine("## Failed assertions");
            builder.AppendLine();
            foreach (var (scenario, assertion) in failures)
            {
                builder.AppendLine($"- `{scenario}` / `{assertion.Name}`: {assertion.Detail}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("Evidence is separated into `inputs/` (fixture copies, normalized edit sequences and digests), `baselines/` (fresh cold `ProjectSnapshot` observations), and `outputs/` (warm `SyntaxReuseSession` observations, per-generation diagnostic diffs, summaries and final report).");
        MarkdownIo.Write(path, builder.ToString());
    }

    private static string MakeSafeName(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            return "observation";
        }

        var builder = new StringBuilder(Math.Min(trimmed.Length, 64));
        foreach (var character in trimmed)
        {
            if (builder.Length >= 64)
            {
                break;
            }

            builder.Append(char.IsLetterOrDigit(character) || character is '-' or '_' or '.' ? character : '-');
        }

        return builder.Length == 0 ? "observation" : builder.ToString();
    }

    private static string RelativeToRoot(string root, string path) =>
        Path.GetRelativePath(root, path).Replace('\\', '/');

    private sealed record PreparedScenario(
        ScenarioDefinition Definition,
        string ProjectInput,
        ScenarioInputSummary InputSummary,
        IReadOnlyList<SequenceStep> Steps);
}

internal static class EnvironmentProbe
{
    internal static EnvironmentObservation Capture() =>
        new(
            RuntimeInformation.OSDescription,
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.ProcessArchitecture.ToString(),
            Environment.ProcessorCount,
            System.Diagnostics.Stopwatch.Frequency,
            typeof(ScenarioSuite).Assembly.GetName().Version?.ToString() ?? "unknown");
}

internal static class MarkdownIo
{
    internal static void Write(string path, string markdown)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, markdown, new UTF8Encoding(false));
    }
}
