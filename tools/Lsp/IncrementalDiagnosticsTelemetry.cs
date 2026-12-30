using TypeScriptCS.Session;

namespace TypeScriptCS.Lsp;

internal static class IncrementalDiagnosticsTelemetry
{
    internal static string Format(
        SemanticIncrementalGeneration generation,
        bool recoveredFromIncrementalFailure,
        bool localReuseEnabled = false)
    {
        var stats = generation.Result.Stats;
        var localReuse = localReuseEnabled
            ? $",localReuse=experimental-enabled,localReuseApplied={FormatFlag(stats.LocalReuseApplied)}"
            : string.Empty;
        return
            $"incremental:decision={stats.Decision}," +
            $"eligible={FormatFlag(generation.Eligible)}," +
            $"modules={stats.ModuleCount}," +
            $"parsed={stats.ParsedFileCount}," +
            $"checked={stats.CheckedFileCount}," +
            $"skipped={stats.SkippedFileCount}," +
            $"entries={stats.SemanticCheckEntryCount}," +
            $"observed={FormatFlag(stats.SemanticCheckEntriesObserved)}{localReuse}," +
            $"activeComponents={stats.ActiveComponentCount}," +
            $"skippedComponents={stats.SkippedComponentCount}," +
            $"cyclic={stats.CyclicActiveComponentCount}," +
            $"fallbacks={FormatFallbacks(stats.FallbackReasons)}," +
            $"planFallbacks={FormatPlanFallbacks(stats.PlanFallbackReasons)}," +
            $"recovery={(recoveredFromIncrementalFailure ? "UpdateFailure" : "None")}," +
            $"detail={FormatDetail(stats.FallbackDetail)}";
    }

    private static string FormatFlag(bool value) => value ? "true" : "false";

    private static string FormatFallbacks(IReadOnlyList<SemanticIncrementalFallbackReasonCount> reasons) =>
        reasons.Count == 0
            ? "none"
            : string.Join("+", reasons.Select(static item => $"{item.Reason}:{item.Count}"));

    private static string FormatPlanFallbacks(IReadOnlyList<IncrementalFallbackReasonCount> reasons) =>
        reasons.Count == 0
            ? "none"
            : string.Join("+", reasons.Select(static item => $"{item.Reason}:{item.Count}"));

    private static string FormatDetail(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return "none";
        }

        var normalized = string.Join(
            "_",
            detail.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length <= 180 ? normalized : normalized[..180] + "...";
    }
}
