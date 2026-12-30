using System.Security.Cryptography;
using System.Text;
using TypeScriptCS.Session;

namespace TypeScriptCS.IncrementalObserver;

internal sealed class CumulativeOverlay
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly string _projectDirectory;
    private readonly Dictionary<string, string?> _entries = new(PathComparer);

    internal CumulativeOverlay(string projectDirectory)
    {
        _projectDirectory = Path.GetFullPath(projectDirectory);
    }

    internal CumulativeOverlay(string projectDirectory, IEnumerable<SequenceStep> steps)
        : this(projectDirectory)
    {
        foreach (var step in steps)
        {
            Apply(step.Operations);
        }
    }

    internal void Apply(IReadOnlyList<EditOperation> operations)
    {
        foreach (var operation in operations)
        {
            var relativePath = NormalizeAndValidatePath(operation.Path);
            if (string.Equals(operation.Kind, "write", StringComparison.OrdinalIgnoreCase))
            {
                if (operation.Content is null)
                {
                    throw new ArgumentException($"write operation for '{operation.Path}' requires content.");
                }

                _entries[relativePath] = operation.Content;
            }
            else if (string.Equals(operation.Kind, "delete", StringComparison.OrdinalIgnoreCase))
            {
                if (operation.Content is not null)
                {
                    throw new ArgumentException($"delete operation for '{operation.Path}' must not include content.");
                }

                _entries[relativePath] = null;
            }
            else
            {
                throw new ArgumentException($"Unsupported edit operation kind '{operation.Kind}'. Expected 'write' or 'delete'.");
            }
        }
    }

    internal FileOverlay Build()
    {
        var overlay = FileOverlay.Create(_projectDirectory);
        foreach (var pair in _entries.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            overlay = pair.Value is null
                ? overlay.WithDelete(pair.Key)
                : overlay.WithFile(pair.Key, pair.Value);
        }

        return overlay;
    }

    internal IReadOnlyList<string> ChangedPaths => _entries.Keys.Order(StringComparer.Ordinal).ToArray();

    private string NormalizeAndValidatePath(string path)
    {
        var normalized = RelativePathGuard.Normalize(path);
        var fullPath = Path.GetFullPath(Path.Combine(_projectDirectory, normalized.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = _projectDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _projectDirectory
            : _projectDirectory + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullPath.StartsWith(prefix, comparison))
        {
            throw new ArgumentException($"Edit operation path escapes the fixture root: {path}");
        }

        return Path.GetRelativePath(_projectDirectory, fullPath).Replace('\\', '/');
    }
}

internal static class RelativePathGuard
{
    internal static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Edit operation path must not be empty.");
        }

        var normalized = path.Replace('\\', '/');
        if (Path.IsPathRooted(normalized) ||
            Path.IsPathFullyQualified(normalized) ||
            normalized.Contains(':', StringComparison.Ordinal))
        {
            throw new ArgumentException($"Edit operation path must be relative to the fixture: {path}");
        }

        var segments = normalized.Split('/');
        if (segments.Length == 0 ||
            segments.Any(static segment =>
                segment.Length == 0 ||
                segment is "." or ".." ||
                segment.Contains(':', StringComparison.Ordinal)))
        {
            throw new ArgumentException(
                $"Edit operation path must contain only explicit relative segments ('.' and '..' are forbidden): {path}");
        }

        return normalized;
    }
}

internal static class PathGuardValidator
{
    internal static PathGuardObservation Validate()
    {
        var root = Path.Combine(Environment.CurrentDirectory, ".path-guard-probe-root");
        var invalidPaths = new[]
        {
            ".",
            "..",
            "./src/a.ts",
            "src/./a.ts",
            "src/../a.ts",
            "../escape.ts",
            "/src/a.ts",
            "C:/src/a.ts",
            "src//a.ts",
        };
        var rejected = new List<string>();
        foreach (var path in invalidPaths)
        {
            var rejectedByOverlay = false;
            var rejectedBySequence = false;
            try
            {
                var overlay = new CumulativeOverlay(root);
                overlay.Apply([new EditOperation("write", path, "export const probe = 1;\n")]);
            }
            catch (ArgumentException)
            {
                rejectedByOverlay = true;
            }

            try
            {
                SequencePlan.NormalizeOperation(new EditOperation("write", path, "export const probe = 1;\n"));
            }
            catch (ArgumentException)
            {
                rejectedBySequence = true;
            }

            if (rejectedByOverlay && rejectedBySequence)
            {
                rejected.Add(path);
            }
        }

        var acceptedPath = "src/valid.ts";
        var accepted = true;
        try
        {
            var overlay = new CumulativeOverlay(root);
            overlay.Apply([new EditOperation("write", acceptedPath, "export const probe = 1;\n")]);
            SequencePlan.NormalizeOperation(new EditOperation("write", acceptedPath, "export const probe = 1;\n"));
        }
        catch (ArgumentException)
        {
            accepted = false;
        }

        return new PathGuardObservation(
            accepted && rejected.Count == invalidPaths.Length,
            rejected,
            acceptedPath);
    }
}

internal static class SequencePlan
{
    internal static IReadOnlyList<SequenceStep> Normalize(IEnumerable<SequenceStep> editSteps)
    {
        var normalized = new List<SequenceStep> { new("initial", ["initial"], []) };
        foreach (var step in editSteps)
        {
            if (string.IsNullOrWhiteSpace(step.Label))
            {
                throw new ArgumentException("Sequence step label must not be empty.");
            }

            var operations = step.Operations.Select(NormalizeOperation).ToArray();
            normalized.Add(new SequenceStep(step.Label.Trim(), step.Coverage.Distinct(StringComparer.Ordinal).ToArray(), operations));
        }

        return normalized;
    }

    internal static InputSequenceDocument LoadDocument(string path)
    {
        var document = JsonIo.Read<InputSequenceDocument>(path);
        if (document.SchemaVersion != ObserverSchema.Version)
        {
            throw new InvalidOperationException(
                $"Unsupported sequence schemaVersion {document.SchemaVersion}; expected {ObserverSchema.Version}.");
        }

        if (string.IsNullOrWhiteSpace(document.Name))
        {
            throw new InvalidOperationException("Sequence name must not be empty.");
        }

        if (document.Steps is null)
        {
            throw new InvalidOperationException("Sequence steps must not be null.");
        }

        return document with
        {
            Coverage = document.Coverage ?? [],
            Steps = document.Steps.Select(step => new SequenceStep(
                step.Label,
                step.Coverage ?? [],
                step.Operations ?? [])).ToArray(),
        };
    }

    internal static EditOperation NormalizeOperation(EditOperation operation)
    {
        var kind = operation.Kind?.ToLowerInvariant() switch
        {
            "write" => "write",
            "delete" => "delete",
            _ => throw new ArgumentException($"Unsupported edit operation kind '{operation.Kind}'."),
        };
        if (string.IsNullOrWhiteSpace(operation.Path))
        {
            throw new ArgumentException("Edit operation path must not be empty.");
        }

        var normalizedPath = RelativePathGuard.Normalize(operation.Path);

        string? hash = null;
        if (kind == "write")
        {
            if (operation.Content is null)
            {
                throw new ArgumentException($"write operation for '{operation.Path}' requires content.");
            }

            hash = Convert.ToHexString(SHA256.HashData(new UTF8Encoding(false).GetBytes(operation.Content))).ToLowerInvariant();
        }
        else if (operation.Content is not null)
        {
            throw new ArgumentException($"delete operation for '{operation.Path}' must not include content.");
        }

        return new EditOperation(kind, normalizedPath, operation.Content, hash);
    }
}
