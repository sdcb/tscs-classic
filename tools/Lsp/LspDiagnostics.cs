using System.Globalization;
using System.Text.Json.Nodes;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.Lsp;

internal sealed record LspDiagnostic(
    int StartLine,
    int StartCharacter,
    int EndLine,
    int EndCharacter,
    int Severity,
    int Code,
    string Message)
{
    public JsonObject ToJson() => new()
    {
        ["range"] = new JsonObject
        {
            ["start"] = new JsonObject
            {
                ["line"] = StartLine,
                ["character"] = StartCharacter,
            },
            ["end"] = new JsonObject
            {
                ["line"] = EndLine,
                ["character"] = EndCharacter,
            },
        },
        ["severity"] = Severity,
        ["code"] = Code,
        ["source"] = "tscs",
        ["message"] = Message,
    };
}

internal static class LspDiagnostics
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    public static Dictionary<string, List<LspDiagnostic>> Build(CompilationResult result, ProjectSnapshot snapshot) =>
        BuildCore(
            snapshot,
            result.Project.ConfigPath,
            result.Files
                .Select(static file => new DiagnosticFile(file.Source, file.Diagnostics.Diagnostics))
                .ToArray(),
            result.ProjectDiagnostics);

    public static Dictionary<string, List<LspDiagnostic>> Build(
        SemanticIncrementalCompilationResult result,
        ProjectSnapshot snapshot) =>
        BuildCore(
            snapshot,
            snapshot.Project.ConfigPath,
            result.Files
                .Select(static file => new DiagnosticFile(file.Source, file.Diagnostics))
                .ToArray(),
            result.ProjectDiagnostics);

    private static Dictionary<string, List<LspDiagnostic>> BuildCore(
        ProjectSnapshot snapshot,
        string? resultConfigPath,
        IReadOnlyList<DiagnosticFile> files,
        IReadOnlyList<Diagnostic> projectDiagnostics)
    {
        var projectDirectory = snapshot.ProjectDirectory;
        var defaultConfigPath = Path.Combine(projectDirectory, "tsconfig.json");
        var configPath = ResolvePath(snapshot.ProjectPath, projectDirectory, defaultConfigPath);
        if (!string.IsNullOrWhiteSpace(resultConfigPath))
        {
            configPath = ResolvePath(resultConfigPath, projectDirectory, configPath);
        }

        var diagnostics = new Dictionary<string, List<LspDiagnostic>>(PathComparer);
        var dedupe = new Dictionary<string, HashSet<string>>(PathComparer);
        var sources = new Dictionary<string, SourceText>(PathComparer);

        foreach (var file in files)
        {
            var sourcePath = ResolvePath(file.Source.FilePath, projectDirectory, configPath);
            sources[sourcePath] = file.Source;
        }

        foreach (var file in files)
        {
            var fallbackPath = ResolvePath(file.Source.FilePath, projectDirectory, configPath);
            foreach (var diagnostic in file.Diagnostics)
            {
                var diagnosticPath = string.IsNullOrWhiteSpace(diagnostic.FilePath)
                    ? fallbackPath
                    : ResolvePath(diagnostic.FilePath, projectDirectory, configPath);
                var source = sources.TryGetValue(diagnosticPath, out var matchedSource)
                    ? matchedSource
                    : file.Source;
                AddDiagnostic(diagnostics, dedupe, diagnosticPath, source, diagnostic);
            }
        }

        foreach (var diagnostic in projectDiagnostics)
        {
            var diagnosticPath = ResolvePath(diagnostic.FilePath, projectDirectory, configPath);
            var source = sources.TryGetValue(diagnosticPath, out var matchedSource)
                ? matchedSource
                : TryCreateSource(snapshot, diagnosticPath);
            AddDiagnostic(diagnostics, dedupe, diagnosticPath, source, diagnostic);
        }

        foreach (var list in diagnostics.Values)
        {
            list.Sort(CompareDiagnostics);
        }

        return diagnostics;
    }

    private sealed record DiagnosticFile(SourceText Source, IReadOnlyList<Diagnostic> Diagnostics);

    private static void AddDiagnostic(
        Dictionary<string, List<LspDiagnostic>> diagnostics,
        Dictionary<string, HashSet<string>> dedupe,
        string filePath,
        SourceText? source,
        Diagnostic diagnostic)
    {
        LinePosition start;
        LinePosition end;
        if (source is null)
        {
            start = new LinePosition(0, 0);
            end = start;
        }
        else
        {
            var startByte = Math.Clamp(diagnostic.Span.Start, 0, source.Length);
            var endByte = diagnostic.Span.Length > 0
                ? (int)Math.Clamp((long)diagnostic.Span.Start + diagnostic.Span.Length, startByte, source.Length)
                : startByte;
            start = source.GetLinePosition(startByte);
            end = source.GetLinePosition(endByte);
        }

        var item = new LspDiagnostic(
            start.Line,
            start.Character,
            end.Line,
            end.Character,
            ToLspSeverity(diagnostic.Severity),
            diagnostic.Code,
            diagnostic.Message);
        var key = string.Create(
            CultureInfo.InvariantCulture,
            $"{item.StartLine}:{item.StartCharacter}:{item.EndLine}:{item.EndCharacter}:{item.Severity}:{item.Code}:{item.Message}");

        if (!dedupe.TryGetValue(filePath, out var seen))
        {
            seen = new HashSet<string>(StringComparer.Ordinal);
            dedupe.Add(filePath, seen);
        }

        if (!seen.Add(key))
        {
            return;
        }

        if (!diagnostics.TryGetValue(filePath, out var list))
        {
            list = [];
            diagnostics.Add(filePath, list);
        }

        list.Add(item);
    }

    private static SourceText? TryCreateSource(ProjectSnapshot snapshot, string filePath)
    {
        try
        {
            var bytes = snapshot.FileSystem.ReadAllBytes(filePath);
            return SourceText.FromUtf8(SourceTextDecoder.DecodeBytes(bytes), filePath);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static string ResolvePath(string? rawPath, string projectDirectory, string fallbackPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return fallbackPath;
        }

        try
        {
            var candidate = Path.IsPathFullyQualified(rawPath)
                ? rawPath
                : Path.Combine(projectDirectory, rawPath);
            return Path.GetFullPath(candidate);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return fallbackPath;
        }
    }

    private static int ToLspSeverity(DiagnosticSeverity severity) => severity switch
    {
        DiagnosticSeverity.Error => 1,
        DiagnosticSeverity.Warning => 2,
        DiagnosticSeverity.Message => 3,
        DiagnosticSeverity.Suggestion => 4,
        _ => 1,
    };

    private static int CompareDiagnostics(LspDiagnostic left, LspDiagnostic right)
    {
        var result = left.StartLine.CompareTo(right.StartLine);
        if (result != 0)
        {
            return result;
        }

        result = left.StartCharacter.CompareTo(right.StartCharacter);
        if (result != 0)
        {
            return result;
        }

        result = left.EndLine.CompareTo(right.EndLine);
        if (result != 0)
        {
            return result;
        }

        result = left.EndCharacter.CompareTo(right.EndCharacter);
        if (result != 0)
        {
            return result;
        }

        result = left.Code.CompareTo(right.Code);
        return result != 0 ? result : StringComparer.Ordinal.Compare(left.Message, right.Message);
    }
}
