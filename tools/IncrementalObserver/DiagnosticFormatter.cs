using System.Globalization;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.IncrementalObserver;

internal static class DiagnosticFormatter
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static IReadOnlyList<DiagnosticObservation> Observe(
        CompilationResult result,
        ProjectSnapshot snapshot)
    {
        var sources = new Dictionary<string, SourceText>(PathComparer);
        foreach (var file in result.Files)
        {
            sources[file.Source.FilePath] = file.Source;
        }

        return Observe(result.Diagnostics, snapshot, sources);
    }

    internal static IReadOnlyList<DiagnosticObservation> Observe(
        IEnumerable<Diagnostic> diagnostics,
        ProjectSnapshot snapshot,
        IReadOnlyDictionary<string, SourceText> sources)
    {
        var observations = new List<DiagnosticObservation>();
        foreach (var diagnostic in diagnostics)
        {
            observations.Add(ToObservation(diagnostic, snapshot, sources));
        }

        observations.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Key, right.Key));
        return observations;
    }

    internal static DiagnosticCounts Count(IReadOnlyList<DiagnosticObservation> diagnostics)
    {
        var errors = 0;
        var warnings = 0;
        var messages = 0;
        var suggestions = 0;
        foreach (var diagnostic in diagnostics)
        {
            switch (diagnostic.Severity)
            {
                case "error":
                    errors++;
                    break;
                case "warning":
                    warnings++;
                    break;
                case "message":
                    messages++;
                    break;
                case "suggestion":
                    suggestions++;
                    break;
            }
        }

        return new DiagnosticCounts(diagnostics.Count, errors, warnings, messages, suggestions);
    }

    internal static IReadOnlyList<DiagnosticObservation> Diff(
        IReadOnlyList<DiagnosticObservation> left,
        IReadOnlyList<DiagnosticObservation> right)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var diagnostic in left)
        {
            counts[diagnostic.Key] = counts.TryGetValue(diagnostic.Key, out var count) ? count + 1 : 1;
        }

        var onlyRight = new List<DiagnosticObservation>();
        foreach (var diagnostic in right)
        {
            if (counts.TryGetValue(diagnostic.Key, out var count) && count > 0)
            {
                counts[diagnostic.Key] = count - 1;
            }
            else
            {
                onlyRight.Add(diagnostic);
            }
        }

        return onlyRight;
    }

    internal static bool MultisetEquals(
        IReadOnlyList<DiagnosticObservation> left,
        IReadOnlyList<DiagnosticObservation> right) =>
        left.Count == right.Count && Diff(left, right).Count == 0;

    private static DiagnosticObservation ToObservation(
        Diagnostic diagnostic,
        ProjectSnapshot snapshot,
        IReadOnlyDictionary<string, SourceText> sources)
    {
        var relativePath = string.IsNullOrEmpty(diagnostic.FilePath)
            ? string.Empty
            : Path.GetRelativePath(snapshot.ProjectDirectory, diagnostic.FilePath).Replace('\\', '/');
        DiagnosticLocationObservation? location = null;
        if (!string.IsNullOrEmpty(diagnostic.FilePath) &&
            TryGetSource(diagnostic.FilePath, snapshot, sources, out var source))
        {
            var max = source.Length;
            var start = Math.Clamp(diagnostic.Span.Start, 0, max);
            var requestedLength = Math.Max(0, diagnostic.Span.Length);
            var end = (int)Math.Clamp((long)start + requestedLength, start, max);
            var startPosition = source.GetLinePosition(start);
            var endPosition = source.GetLinePosition(end);
            location = new DiagnosticLocationObservation(
                diagnostic.Span.Start,
                diagnostic.Span.Length,
                startPosition.Line,
                startPosition.Character,
                startPosition.Line + 1,
                startPosition.Character + 1,
                endPosition.Line,
                endPosition.Character,
                endPosition.Line + 1,
                endPosition.Character + 1);
        }

        var severity = diagnostic.Severity switch
        {
            DiagnosticSeverity.Error => "error",
            DiagnosticSeverity.Warning => "warning",
            DiagnosticSeverity.Message => "message",
            DiagnosticSeverity.Suggestion => "suggestion",
            _ => diagnostic.Severity.ToString().ToLowerInvariant(),
        };
        var key = BuildKey(relativePath, diagnostic, severity, location);
        return new DiagnosticObservation(
            key,
            diagnostic.FilePath,
            relativePath,
            severity,
            diagnostic.Code,
            diagnostic.Message,
            location);
    }

    private static bool TryGetSource(
        string filePath,
        ProjectSnapshot snapshot,
        IReadOnlyDictionary<string, SourceText> sources,
        out SourceText source)
    {
        if (sources.TryGetValue(filePath, out source!))
        {
            return true;
        }

        try
        {
            var bytes = snapshot.FileSystem.ReadAllBytes(filePath);
            source = SourceText.FromUtf8(SourceTextDecoder.DecodeBytes(bytes), filePath);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            source = null!;
            return false;
        }
    }

    private static string BuildKey(
        string relativePath,
        Diagnostic diagnostic,
        string severity,
        DiagnosticLocationObservation? location) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{relativePath}|{diagnostic.Span.Start}|{diagnostic.Span.Length}|{location?.StartLine}|{location?.StartCharacter}|{location?.EndLine}|{location?.EndCharacter}|{severity}|TS{diagnostic.Code}|{diagnostic.Message}");
}
