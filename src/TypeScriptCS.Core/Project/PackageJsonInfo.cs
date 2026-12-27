using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using TypeScriptCS.Session;

namespace TypeScriptCS.Project;

internal sealed class PackageJsonInfo
{
    public required string PackageDirectory { get; init; }

    public required string PackageJsonPath { get; init; }

    public bool Exists { get; init; }

    public JsonElement? Exports { get; init; }

    public JsonElement? Imports { get; init; }

    public JsonElement? TypesVersions { get; init; }

    public string? Name { get; init; }

    public string? Version { get; init; }

    public string? Type { get; init; }

    public string? Main { get; init; }

    public string? Types { get; init; }

    public string? Typings { get; init; }

    public bool HasActiveExports => IsTruthy(Exports);

    public static bool IsTruthy(JsonElement? value)
    {
        if (value is not { } element)
        {
            return false;
        }

        return element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False => false,
            JsonValueKind.True => true,
            JsonValueKind.String => !string.IsNullOrEmpty(element.GetString()),
            JsonValueKind.Number => element.TryGetDouble(out var number) && number != 0,
            _ => true,
        };
    }
}

internal sealed class PackageJsonLookup
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 1024,
    };

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed class BoundaryCache
    {
        public ConcurrentDictionary<string, PackageJsonInfo> Packages { get; } = new(PathComparer);

        public ConcurrentDictionary<string, string> ScopeTypes { get; } = new(PathComparer);
    }

    // ModuleResolver.Default is shared between calls, so keep package lookups scoped to the
    // active compilation file-system boundary instead of leaking them across snapshots/overlays.
    private readonly ConditionalWeakTable<IFileSystem, BoundaryCache> _boundaryCaches = new();

    private BoundaryCache GetBoundaryCache() =>
        CompilationFileSystem.Current is PhysicalFileSystem
            ? new BoundaryCache()
            : _boundaryCaches.GetValue(CompilationFileSystem.Current, static _ => new BoundaryCache());

    public PackageJsonInfo Get(string packageDirectory)
    {
        var cache = GetBoundaryCache();
        return GetNormalized(PathUtilities.GetFullPath(packageDirectory), cache);
    }

    private PackageJsonInfo GetNormalized(string normalizedDirectory, BoundaryCache cache)
    {
        if (cache.Packages.TryGetValue(normalizedDirectory, out var cached))
        {
            return cached;
        }

        var packageJsonPath = Path.Combine(normalizedDirectory, "package.json");
        PackageJsonInfo info;
        if (!CompilationFileSystem.FileExists(packageJsonPath))
        {
            info = new PackageJsonInfo
            {
                PackageDirectory = normalizedDirectory,
                PackageJsonPath = packageJsonPath,
                Exists = false,
            };
        }
        else
        {
            try
            {
                using var document = JsonDocument.Parse(CompilationFileSystem.ReadAllBytes(packageJsonPath), ParseOptions);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    info = new PackageJsonInfo
                    {
                        PackageDirectory = normalizedDirectory,
                        PackageJsonPath = packageJsonPath,
                        Exists = true,
                    };
                    return cache.Packages.GetOrAdd(normalizedDirectory, info);
                }

                info = new PackageJsonInfo
                {
                    PackageDirectory = normalizedDirectory,
                    PackageJsonPath = packageJsonPath,
                    Exists = true,
                    Name = ReadString(root, "name"),
                    Version = ReadString(root, "version"),
                    Type = ReadString(root, "type"),
                    Main = ReadString(root, "main"),
                    Types = ReadString(root, "types"),
                    Typings = ReadString(root, "typings"),
                    Exports = CloneIfPresent(root, "exports"),
                    Imports = CloneIfPresent(root, "imports"),
                    TypesVersions = CloneIfPresent(root, "typesVersions"),
                };
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                info = new PackageJsonInfo
                {
                    PackageDirectory = normalizedDirectory,
                    PackageJsonPath = packageJsonPath,
                    Exists = true,
                };
            }
        }

        return cache.Packages.GetOrAdd(normalizedDirectory, info);
    }

    public PackageJsonInfo? GetScopeForDirectory(string directory)
    {
        var cache = GetBoundaryCache();
        return GetScopeForDirectory(directory, cache);
    }

    private PackageJsonInfo? GetScopeForDirectory(string directory, BoundaryCache cache)
    {
        var current = PathUtilities.GetFullPath(directory);
        while (!string.IsNullOrEmpty(current))
        {
            var info = GetNormalized(current, cache);
            if (info.Exists)
            {
                return info;
            }

            var parent = Directory.GetParent(current)?.FullName;
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, PathComparison))
            {
                break;
            }

            current = parent;
        }

        return null;
    }

    public string? GetPackageScopeType(string filePath)
    {
        var directory = Path.GetDirectoryName(PathUtilities.GetFullPath(filePath));
        if (string.IsNullOrEmpty(directory))
        {
            return null;
        }

        var cache = GetBoundaryCache();
        if (cache.ScopeTypes.TryGetValue(directory, out var cached))
        {
            return cached.Length == 0 ? null : cached;
        }

        var packageType = GetScopeForDirectory(directory, cache)?.Type ?? string.Empty;
        packageType = cache.ScopeTypes.GetOrAdd(directory, packageType);
        return packageType.Length == 0 ? null : packageType;
    }

    private static string? ReadString(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static JsonElement? CloneIfPresent(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) ? value.Clone() : null;

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
