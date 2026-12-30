using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace TypeScriptCS.LspScenarios;

internal static class PathTools
{
    public static string ToFileUri(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;

    public static string RelativeUri(string uriText, string workspaceRoot)
    {
        if (!Uri.TryCreate(uriText, UriKind.Absolute, out var uri) || !uri.IsFile)
        {
            return uriText;
        }

        var localPath = uri.LocalPath;
        if (OperatingSystem.IsWindows() &&
            localPath.Length >= 3 &&
            localPath[0] == '/' &&
            char.IsLetter(localPath[1]) &&
            localPath[2] == ':')
        {
            localPath = localPath[1..];
        }

        var relative = Path.GetRelativePath(Path.GetFullPath(workspaceRoot), Path.GetFullPath(localPath));
        return relative.Replace('\\', '/');
    }

    public static string RelativePath(string path, string workspaceRoot)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(workspaceRoot), Path.GetFullPath(path));
        return relative.Replace('\\', '/');
    }

    public static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static string Sha256Text(string text)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    public static string FormatPosition(LspPosition position) => $"{position.Line}:{position.Character}";

    public static LspRange ParseRange(JsonNode? rangeNode)
    {
        if (rangeNode is not JsonObject range)
        {
            throw new InvalidDataException("Missing LSP range object.");
        }

        return new LspRange(ParsePosition(range["start"]), ParsePosition(range["end"]));
    }

    public static LspPosition ParsePosition(JsonNode? positionNode)
    {
        if (positionNode is not JsonObject position ||
            JsonDefaults.GetInt(position["line"]) is not { } line ||
            JsonDefaults.GetInt(position["character"]) is not { } character)
        {
            throw new InvalidDataException("Missing LSP position.");
        }

        return new LspPosition(line, character);
    }

    public static JsonObject RangeToJson(LspRange range) => new()
    {
        ["start"] = new JsonObject
        {
            ["line"] = range.Start.Line,
            ["character"] = range.Start.Character,
        },
        ["end"] = new JsonObject
        {
            ["line"] = range.End.Line,
            ["character"] = range.End.Character,
        },
    };

    public static JsonObject PositionToJson(LspPosition position) => new()
    {
        ["line"] = position.Line,
        ["character"] = position.Character,
    };

    public static bool IsWithin(string path, string root)
    {
        var fullPath = Path.GetFullPath(path);
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (string.Equals(fullPath, fullRoot, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return true;
        }

        var prefix = Path.EndsInDirectorySeparator(fullRoot) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
