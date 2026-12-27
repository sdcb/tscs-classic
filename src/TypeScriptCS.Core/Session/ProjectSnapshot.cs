using System.Collections.ObjectModel;
using System.Security.Cryptography;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Session;

public sealed record ProjectSnapshotFile(string Path, long Length, string ContentVersion, bool IsOverlay);

/// <summary>
/// Immutable compilation snapshot: captured project configuration, source/dependency bytes,
/// overlay state, resolved module path list and a frozen file system view. Compiling a snapshot
/// performs a full rebuild under the captured inputs without cross-call mutable caches.
/// Updating an overlay produces a new snapshot; existing snapshots remain usable.
/// </summary>
public sealed class ProjectSnapshot : IDisposable
{
    private readonly SnapshotFileSystem _baseFileSystem;
    private readonly IFileSystem _effectiveFileSystem;
    private readonly IReadOnlyDictionary<string, ProjectSnapshotFile> _files;
    private readonly CompilerProject _project;
    private int _disposed;

    private ProjectSnapshot(
        string projectPath,
        string projectDirectory,
        CompilerProject project,
        FileOverlay overlay,
        IFileSystem effectiveFileSystem,
        SnapshotFileSystem baseFileSystem,
        IReadOnlyList<string> modulePaths,
        IReadOnlyDictionary<string, ProjectSnapshotFile> files,
        long generation)
    {
        ProjectPath = projectPath;
        ProjectDirectory = projectDirectory;
        _project = SnapshotProjectCloner.Clone(project);
        Overlay = overlay;
        _effectiveFileSystem = effectiveFileSystem;
        _baseFileSystem = baseFileSystem;
        ModulePaths = modulePaths;
        _files = files;
        Generation = generation;
    }

    public string ProjectPath { get; }

    public string ProjectDirectory { get; }

    public CompilerProject Project => SnapshotProjectCloner.Clone(_project);

    public FileOverlay Overlay { get; }

    public long Generation { get; }

    public IReadOnlyList<string> ModulePaths { get; }

    public IReadOnlyDictionary<string, ProjectSnapshotFile> Files => _files;

    public IFileSystem FileSystem => _effectiveFileSystem;

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public static ProjectSnapshot Create(string projectPath, FileOverlay? overlay = null)
        => CreateAsync(projectPath, overlay, CancellationToken.None).GetAwaiter().GetResult();

    public static Task<ProjectSnapshot> CreateAsync(
        string projectPath,
        FileOverlay? overlay = null,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(projectPath);
        var baseDirectory = Directory.Exists(fullPath)
            ? fullPath
            : Path.GetDirectoryName(fullPath) ?? Environment.CurrentDirectory;
        return Task.Run(() => CreateCore(fullPath, baseDirectory, overlay ?? FileOverlay.Empty, generation: 0, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Derive a new snapshot from the same immutable captured base and a replacement overlay
    /// (null or empty means the untouched captured base). This snapshot is not modified.
    /// </summary>
    public ProjectSnapshot Update(FileOverlay? overlay = null)
    {
        ThrowIfDisposed();
        var nextOverlay = overlay ?? FileOverlay.Empty;
        var resolved = nextOverlay.Resolve(ProjectDirectory);
        var effective = new OverlayFileSystem(_baseFileSystem, resolved);
        using (CompilationFileSystem.Use(effective))
        {
            var project = ProjectLoader.Load(ProjectPath);
            var graph = ModuleGraph.Build(project, new ModuleResolver(project.Options));
            _ = CompilerOptionValidator.Validate(project);
            var modulePaths = graph.Modules.Select(static module => module.FilePath).ToArray();
            var files = BuildFileTable(_baseFileSystem, resolved);
            return new ProjectSnapshot(
                ProjectPath,
                project.Directory,
                project,
                nextOverlay,
                effective,
                _baseFileSystem,
                modulePaths,
                files,
                Generation + 1);
        }
    }

    public ProjectSnapshot WithOverlay(FileOverlay overlay) => Update(overlay);

    /// <summary>
    /// Re-read the project from disk into a fresh snapshot. Existing snapshots keep their
    /// captured content; this is the entry used by watch workflows after disk edits.
    /// </summary>
    public Task<ProjectSnapshot> RefreshAsync(FileOverlay? overlay = null, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return Task.Run(
            () => CreateCore(ProjectPath, ProjectDirectory, overlay ?? FileOverlay.Empty, Generation + 1, cancellationToken),
            cancellationToken);
    }

    public Task<CompilationResult> CompileAsync(bool emit = false, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (CompilationFileSystem.Use(_effectiveFileSystem, cancellationToken))
                {
                    var result = Compiler.CompileProject(_project, emit);
                    cancellationToken.ThrowIfCancellationRequested();
                    return result;
                }
            },
            cancellationToken);
    }

    public Task<CompilationResult> CompileSnapshotAsync(
        FileOverlay? overlay = null,
        bool emit = false,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        var target = overlay is null ? this : Update(overlay);
        return target.CompileAsync(emit, cancellationToken);
    }

    public CompilationResult CompileSnapshot(FileOverlay? overlay = null, bool emit = false)
        => CompileSnapshotAsync(overlay, emit, CancellationToken.None).GetAwaiter().GetResult();

    public void Dispose()
    {
        Interlocked.Exchange(ref _disposed, 1);
    }

    private static ProjectSnapshot CreateCore(
        string projectPath,
        string baseDirectory,
        FileOverlay overlay,
        long generation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resolved = overlay.Resolve(baseDirectory);
        var recording = new RecordingFileSystem(PhysicalFileSystem.Instance, cancellationToken);
        var overlayFileSystem = new OverlayFileSystem(recording, resolved);
        using (CompilationFileSystem.Use(overlayFileSystem, cancellationToken))
        {
            var project = ProjectLoader.Load(projectPath);
            var graph = ModuleGraph.Build(project, new ModuleResolver(project.Options));
            _ = CompilerOptionValidator.Validate(project);
            cancellationToken.ThrowIfCancellationRequested();
            var baseFileSystem = recording.CreateSnapshot();
            var effective = new OverlayFileSystem(baseFileSystem, resolved);
            var modulePaths = graph.Modules.Select(static module => module.FilePath).ToArray();
            var files = BuildFileTable(baseFileSystem, resolved);
            var configPath = string.IsNullOrEmpty(project.ConfigPath) ? projectPath : project.ConfigPath;
            return new ProjectSnapshot(
                configPath,
                project.Directory,
                project,
                overlay,
                effective,
                baseFileSystem,
                modulePaths,
                files,
                generation);
        }
    }

    private static IReadOnlyDictionary<string, ProjectSnapshotFile> BuildFileTable(
        SnapshotFileSystem baseFileSystem,
        IReadOnlyDictionary<string, byte[]?> overlayEntries)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = new Dictionary<string, ProjectSnapshotFile>(comparer);
        foreach (var pair in baseFileSystem.CapturedFiles)
        {
            if (overlayEntries.TryGetValue(pair.Key, out var overlaid) && overlaid is null)
            {
                continue;
            }

            var bytes = overlaid ?? pair.Value;
            files[pair.Key] = new ProjectSnapshotFile(pair.Key, bytes.LongLength, ComputeVersion(bytes), overlaid is not null);
        }

        foreach (var pair in overlayEntries)
        {
            if (pair.Value is null || files.ContainsKey(pair.Key))
            {
                continue;
            }

            files[pair.Key] = new ProjectSnapshotFile(pair.Key, pair.Value.LongLength, ComputeVersion(pair.Value), IsOverlay: true);
        }

        return new ReadOnlyDictionary<string, ProjectSnapshotFile>(files);
    }

    private static string ComputeVersion(byte[] bytes) =>
        "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private void ThrowIfDisposed()
    {
        if (IsDisposed)
        {
            throw new ObjectDisposedException(nameof(ProjectSnapshot));
        }
    }
}

internal sealed class RecordingFileSystem : IFileSystem
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly IFileSystem _inner;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<string, bool> _fileExists = new(PathComparer);
    private readonly Dictionary<string, bool> _directoryExists = new(PathComparer);
    private readonly Dictionary<string, byte[]> _files = new(PathComparer);
    private readonly Dictionary<string, string[]> _enumeratedFiles = new(PathComparer);
    private readonly Dictionary<string, string[]> _enumeratedDirectories = new(PathComparer);

    public RecordingFileSystem(IFileSystem inner, CancellationToken cancellationToken = default)
    {
        _inner = inner;
        _cancellationToken = cancellationToken;
    }

    public bool FileExists(string path)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var key = Path.GetFullPath(path);
        if (_files.ContainsKey(key))
        {
            return true;
        }

        if (_fileExists.TryGetValue(key, out var exists))
        {
            return exists;
        }

        exists = _inner.FileExists(path);
        _fileExists[key] = exists;
        return exists;
    }

    public bool DirectoryExists(string path)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (_directoryExists.TryGetValue(key, out var exists))
        {
            return exists;
        }

        exists = _inner.DirectoryExists(path);
        _directoryExists[key] = exists;
        return exists;
    }

    public byte[] ReadAllBytes(string path)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var key = Path.GetFullPath(path);
        var bytes = _inner.ReadAllBytes(path);
        _files[key] = bytes.ToArray();
        _fileExists[key] = true;
        return bytes;
    }

    public IEnumerable<string> EnumerateFiles(string directory)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (_enumeratedFiles.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var result = _inner.EnumerateFiles(directory).Select(Path.GetFullPath).ToArray();
        _enumeratedFiles[key] = result;
        return result;
    }

    public IEnumerable<string> EnumerateDirectories(string directory)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (_enumeratedDirectories.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var result = _inner.EnumerateDirectories(directory).Select(Path.GetFullPath).ToArray();
        _enumeratedDirectories[key] = result;
        return result;
    }

    public SnapshotFileSystem CreateSnapshot() =>
        new(_files, _fileExists, _directoryExists, _enumeratedFiles, _enumeratedDirectories);
}

/// <summary>
/// Immutable replay of all file queries observed while building a snapshot. Uncached queries
/// fall back to the physical file system so newly reachable inputs remain readable; project
/// configuration and all root/module inputs observed during capture are replayed from memory.
/// </summary>
public sealed class SnapshotFileSystem : IFileSystem
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly IReadOnlyDictionary<string, byte[]> _files;
    private readonly IReadOnlyDictionary<string, bool> _fileExists;
    private readonly IReadOnlyDictionary<string, bool> _directoryExists;
    private readonly IReadOnlyDictionary<string, string[]> _enumeratedFiles;
    private readonly IReadOnlyDictionary<string, string[]> _enumeratedDirectories;

    internal SnapshotFileSystem(
        Dictionary<string, byte[]> files,
        Dictionary<string, bool> fileExists,
        Dictionary<string, bool> directoryExists,
        Dictionary<string, string[]> enumeratedFiles,
        Dictionary<string, string[]> enumeratedDirectories)
    {
        _files = new ReadOnlyDictionary<string, byte[]>(new Dictionary<string, byte[]>(files, PathComparer));
        _fileExists = new ReadOnlyDictionary<string, bool>(new Dictionary<string, bool>(fileExists, PathComparer));
        _directoryExists = new ReadOnlyDictionary<string, bool>(new Dictionary<string, bool>(directoryExists, PathComparer));
        _enumeratedFiles = new ReadOnlyDictionary<string, string[]>(new Dictionary<string, string[]>(enumeratedFiles, PathComparer));
        _enumeratedDirectories = new ReadOnlyDictionary<string, string[]>(new Dictionary<string, string[]>(enumeratedDirectories, PathComparer));
    }

    internal IReadOnlyDictionary<string, byte[]> CapturedFiles => _files;

    public int CapturedFileCount => _files.Count;

    public bool FileExists(string path)
    {
        var key = Path.GetFullPath(path);
        if (_files.ContainsKey(key))
        {
            return true;
        }

        return _fileExists.TryGetValue(key, out var exists) ? exists : PhysicalFileSystem.Instance.FileExists(path);
    }

    public bool DirectoryExists(string path)
    {
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return _directoryExists.TryGetValue(key, out var exists) ? exists : PhysicalFileSystem.Instance.DirectoryExists(path);
    }

    public byte[] ReadAllBytes(string path)
    {
        var key = Path.GetFullPath(path);
        if (_files.TryGetValue(key, out var bytes))
        {
            return (byte[])bytes.Clone();
        }

        return PhysicalFileSystem.Instance.ReadAllBytes(path);
    }

    public IEnumerable<string> EnumerateFiles(string directory)
    {
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        return _enumeratedFiles.TryGetValue(key, out var files)
            ? (string[])files.Clone()
            : PhysicalFileSystem.Instance.EnumerateFiles(directory);
    }

    public IEnumerable<string> EnumerateDirectories(string directory)
    {
        var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        return _enumeratedDirectories.TryGetValue(key, out var directories)
            ? (string[])directories.Clone()
            : PhysicalFileSystem.Instance.EnumerateDirectories(directory);
    }
}
