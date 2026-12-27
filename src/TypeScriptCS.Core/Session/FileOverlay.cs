using System.Text;

namespace TypeScriptCS.Session;

/// <summary>
/// Immutable set of unsaved buffers and deletions over a project snapshot. Relative paths are
/// resolved against the overlay base directory when one was supplied, otherwise against the
/// project directory of the snapshot the overlay is applied to. Overlay content never writes to
/// disk and a new overlay instance is produced for every change.
/// </summary>
public sealed class FileOverlay
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    public static FileOverlay Empty { get; } = new(new Dictionary<string, byte[]?>(PathComparer), baseDirectory: null);

    private readonly Dictionary<string, byte[]?> _entries;

    private FileOverlay(Dictionary<string, byte[]?> entries, string? baseDirectory)
    {
        _entries = entries;
        BaseDirectory = baseDirectory;
    }

    public string? BaseDirectory { get; }

    public int Count => _entries.Count;

    public IEnumerable<string> Paths => _entries.Keys;

    public static FileOverlay Create(string? baseDirectory = null) =>
        new(new Dictionary<string, byte[]?>(PathComparer), string.IsNullOrWhiteSpace(baseDirectory) ? null : Path.GetFullPath(baseDirectory));

    public FileOverlay WithFile(string path, string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return WithBytes(path, Utf8NoBom.GetBytes(content));
    }

    public FileOverlay WithBytes(string path, ReadOnlySpan<byte> content)
    {
        var key = NormalizeKey(path);
        var copy = new Dictionary<string, byte[]?>(_entries, PathComparer)
        {
            [key] = content.ToArray(),
        };
        return new FileOverlay(copy, BaseDirectory);
    }

    public FileOverlay WithDelete(string path)
    {
        var key = NormalizeKey(path);
        var copy = new Dictionary<string, byte[]?>(_entries, PathComparer)
        {
            [key] = null,
        };
        return new FileOverlay(copy, BaseDirectory);
    }

    public FileOverlay Remove(string path)
    {
        var key = NormalizeKey(path);
        var copy = new Dictionary<string, byte[]?>(_entries, PathComparer);
        copy.Remove(key);
        return new FileOverlay(copy, BaseDirectory);
    }

    internal bool TryGetEntry(string path, out byte[]? content) => _entries.TryGetValue(path, out content);

    internal IReadOnlyDictionary<string, byte[]?> Resolve(string projectDirectory)
    {
        var resolved = new Dictionary<string, byte[]?>(PathComparer);
        foreach (var pair in _entries)
        {
            var candidate = BaseDirectory is null && !Path.IsPathRooted(pair.Key)
                ? Path.Combine(projectDirectory, pair.Key)
                : pair.Key;
            resolved[Path.GetFullPath(candidate)] = pair.Value;
        }

        return resolved;
    }

    private string NormalizeKey(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Overlay path must not be empty.", nameof(path));
        }

        if (BaseDirectory is not null)
        {
            return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(BaseDirectory, path));
        }

        return Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
    }
}

/// <summary>
/// Read-only file system view that layers immutable overlay buffers and deletions over a base
/// file system. Directories are synthesized for newly added overlay files so project discovery
/// sees them exactly as if they had been written to disk.
/// </summary>
public sealed class OverlayFileSystem : IFileSystem
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly IFileSystem _inner;
    private readonly IReadOnlyDictionary<string, byte[]?> _entries;

    public OverlayFileSystem(IFileSystem inner, FileOverlay overlay, string projectDirectory)
        : this(inner, overlay.Resolve(projectDirectory))
    {
    }

    internal OverlayFileSystem(IFileSystem inner, IReadOnlyDictionary<string, byte[]?> entries)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _entries = entries ?? throw new ArgumentNullException(nameof(entries));
    }

    public bool FileExists(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (_entries.TryGetValue(fullPath, out var content))
        {
            return content is not null;
        }

        return _inner.FileExists(path);
    }

    public bool DirectoryExists(string path)
    {
        var fullPath = NormalizeDirectory(path);
        if (_inner.DirectoryExists(path))
        {
            return true;
        }

        foreach (var pair in _entries)
        {
            if (pair.Value is not null && IsUnderDirectory(pair.Key, fullPath))
            {
                return true;
            }
        }

        return false;
    }

    public byte[] ReadAllBytes(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (_entries.TryGetValue(fullPath, out var content))
        {
            if (content is null)
            {
                throw new FileNotFoundException("The file is deleted by the active overlay.", path);
            }

            return (byte[])content.Clone();
        }

        return _inner.ReadAllBytes(path);
    }

    public IEnumerable<string> EnumerateFiles(string directory)
    {
        var fullDirectory = NormalizeDirectory(directory);
        var seen = new HashSet<string>(PathComparer);
        var results = new List<string>();
        if (_inner.DirectoryExists(directory))
        {
            foreach (var file in _inner.EnumerateFiles(directory))
            {
                var fullFile = Path.GetFullPath(file);
                if (_entries.TryGetValue(fullFile, out var overlaid) && overlaid is null)
                {
                    continue;
                }

                if (seen.Add(fullFile))
                {
                    results.Add(fullFile);
                }
            }
        }

        foreach (var pair in _entries)
        {
            if (pair.Value is null)
            {
                continue;
            }

            var parent = NormalizeDirectory(Path.GetDirectoryName(pair.Key) ?? string.Empty);
            if (PathComparer.Equals(parent, fullDirectory) && seen.Add(pair.Key))
            {
                results.Add(pair.Key);
            }
        }

        return results;
    }

    public IEnumerable<string> EnumerateDirectories(string directory)
    {
        var fullDirectory = NormalizeDirectory(directory);
        var seen = new HashSet<string>(PathComparer);
        var results = new List<string>();
        if (_inner.DirectoryExists(directory))
        {
            foreach (var child in _inner.EnumerateDirectories(directory))
            {
                var fullChild = NormalizeDirectory(child);
                if (seen.Add(fullChild))
                {
                    results.Add(fullChild);
                }
            }
        }

        var prefix = fullDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? fullDirectory
            : fullDirectory + Path.DirectorySeparatorChar;
        foreach (var pair in _entries)
        {
            if (pair.Value is null || !pair.Key.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                continue;
            }

            var relative = pair.Key[prefix.Length..];
            var separator = relative.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
            if (separator <= 0)
            {
                continue;
            }

            var child = NormalizeDirectory(Path.Combine(fullDirectory, relative[..separator]));
            if (seen.Add(child))
            {
                results.Add(child);
            }
        }

        return results;
    }

    private static string NormalizeDirectory(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return Path.TrimEndingDirectorySeparator(fullPath);
    }

    private static bool IsUnderDirectory(string filePath, string fullDirectory)
    {
        var prefix = fullDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? fullDirectory
            : fullDirectory + Path.DirectorySeparatorChar;
        return filePath.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
