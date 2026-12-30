namespace TypeScriptCS.Session;

/// <summary>
/// Unified read-only file access boundary for compilation inputs. The default one-shot
/// compiler path uses <see cref="PhysicalFileSystem.Instance"/>; session hosts can bind a
/// snapshot or overlay implementation through <see cref="CompilationFileSystem.Use"/>.
/// </summary>
public interface IFileSystem
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    byte[] ReadAllBytes(string path);
    IEnumerable<string> EnumerateFiles(string directory);
    IEnumerable<string> EnumerateDirectories(string directory);

    /// <summary>
    /// Returns the first direct child file of <paramref name="directory"/> whose name matches
    /// <paramref name="searchPattern"/>, or <c>null</c> when no child matches. The default
    /// implementation keeps overlays, snapshots and recordings on their existing full-enumeration
    /// semantics by filtering <see cref="EnumerateFiles"/> with case-insensitive simple matching;
    /// physical storage overrides it with a filtered platform enumeration that stops at the first
    /// match.
    /// </summary>
    string? FindFile(string directory, string searchPattern) =>
        FindFirstMatch(EnumerateFiles(directory), searchPattern);

    /// <summary>
    /// Returns the first direct child directory of <paramref name="directory"/> whose name matches
    /// <paramref name="searchPattern"/>, or <c>null</c> when no child matches.
    /// </summary>
    string? FindDirectory(string directory, string searchPattern) =>
        FindFirstMatch(EnumerateDirectories(directory), searchPattern);

    private static string? FindFirstMatch(IEnumerable<string> children, string searchPattern)
    {
        ArgumentNullException.ThrowIfNull(searchPattern);
        foreach (var child in children)
        {
            if (System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(
                    searchPattern.AsSpan(),
                    Path.GetFileName(child.AsSpan()),
                    ignoreCase: true))
            {
                return child;
            }
        }

        return null;
    }
}

public sealed class PhysicalFileSystem : IFileSystem
{
    public static PhysicalFileSystem Instance { get; } = new();

    private PhysicalFileSystem()
    {
    }

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public IEnumerable<string> EnumerateFiles(string directory) => Directory.EnumerateFiles(directory);

    public IEnumerable<string> EnumerateDirectories(string directory) => Directory.EnumerateDirectories(directory);

    public string? FindFile(string directory, string searchPattern) =>
        Directory.EnumerateFiles(directory, searchPattern).FirstOrDefault();

    public string? FindDirectory(string directory, string searchPattern) =>
        Directory.EnumerateDirectories(directory, searchPattern).FirstOrDefault();
}

internal enum CompilationCheckpoint
{
    SemanticCheckEntry,
    BundledLibrarySemanticCheckEntry,
    TopLevelStatements,
    ModuleParse,
    ModuleGraph,
    ModuleBind,
    BundledLibraryLoad,
}

internal static class CompilationCheckpointKinds
{
    internal static bool IsSemanticCheckEntry(CompilationCheckpoint checkpoint) => checkpoint switch
    {
        CompilationCheckpoint.SemanticCheckEntry or
        CompilationCheckpoint.BundledLibrarySemanticCheckEntry => true,
        CompilationCheckpoint.TopLevelStatements or
        CompilationCheckpoint.ModuleParse or
        CompilationCheckpoint.ModuleGraph or
        CompilationCheckpoint.ModuleBind or
        CompilationCheckpoint.BundledLibraryLoad => false,
        _ => throw new ArgumentOutOfRangeException(nameof(checkpoint), checkpoint, "Unclassified compilation checkpoint."),
    };

    internal static bool IsProjectSemanticCheckEntry(CompilationCheckpoint checkpoint) => checkpoint switch
    {
        CompilationCheckpoint.SemanticCheckEntry => true,
        CompilationCheckpoint.BundledLibrarySemanticCheckEntry or
        CompilationCheckpoint.TopLevelStatements or
        CompilationCheckpoint.ModuleParse or
        CompilationCheckpoint.ModuleGraph or
        CompilationCheckpoint.ModuleBind or
        CompilationCheckpoint.BundledLibraryLoad => false,
        _ => throw new ArgumentOutOfRangeException(nameof(checkpoint), checkpoint, "Unclassified compilation checkpoint."),
    };
}

internal sealed class SemanticCheckEntryCounter
{
    private int _total;
    private int _project;
    private int _bundledLibrary;

    internal int Total => Volatile.Read(ref _total);

    internal int Project => Volatile.Read(ref _project);

    internal int BundledLibrary => Volatile.Read(ref _bundledLibrary);

    internal void Observe(CompilationCheckpoint checkpoint)
    {
        if (CompilationFileSystem.IsQueryIndexRecovery ||
            !CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint))
        {
            return;
        }

        Interlocked.Increment(ref _total);
        if (CompilationCheckpointKinds.IsProjectSemanticCheckEntry(checkpoint))
        {
            Interlocked.Increment(ref _project);
        }
        else
        {
            Interlocked.Increment(ref _bundledLibrary);
        }
    }
}

/// <summary>
/// Ambient scope used by the existing synchronous compiler pipeline. It is an execution-context
/// boundary, not a request cache: no compilation output or mutable checker state is stored here.
/// When no scope is active all reads go to the physical file system, preserving one-shot CLI
/// behavior.
/// </summary>
public static class CompilationFileSystem
{
    private static readonly AsyncLocal<AmbientState?> State = new();
    private static readonly AsyncLocal<int> PathCasingProbeDepth = new();
    private static readonly AsyncLocal<int> BundledLibrarySemanticCheckDepth = new();
    private static readonly AsyncLocal<int> QueryIndexRecoveryDepth = new();
    private static readonly AsyncLocal<Compilation.SourceSyntaxCache?> SyntaxCacheState = new();

    internal static bool IsPathCasingProbe => PathCasingProbeDepth.Value > 0;

    internal static bool IsQueryIndexRecovery => QueryIndexRecoveryDepth.Value > 0;

    internal static PathCasingProbeScope BeginPathCasingProbe()
    {
        var previous = PathCasingProbeDepth.Value;
        PathCasingProbeDepth.Value = previous + 1;
        return new PathCasingProbeScope(previous);
    }

    public static IFileSystem Current => State.Value?.FileSystem ?? PhysicalFileSystem.Instance;

    public static CancellationToken CancellationToken => State.Value?.CancellationToken ?? CancellationToken.None;

    internal static Compilation.SourceSyntaxCache? CurrentSyntaxCache => SyntaxCacheState.Value;

    internal static Action<CompilationCheckpoint>? CurrentCheckpointObserver => State.Value?.CheckpointObserver;

    internal static SyntaxCacheScope UseSyntaxCache(Compilation.SourceSyntaxCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);
        var previous = SyntaxCacheState.Value;
        SyntaxCacheState.Value = cache;
        return new SyntaxCacheScope(previous);
    }

    /// <summary>
    /// Marks semantic checks performed while lazily loading compiler-owned bundled libraries. The
    /// default checkpoint remains unclassified/project so only this explicit scope can exclude a
    /// bundled-library entry from the active project-file contract.
    /// </summary>
    internal static BundledLibrarySemanticCheckScope UseBundledLibrarySemanticCheck()
    {
        var previous = BundledLibrarySemanticCheckDepth.Value;
        BundledLibrarySemanticCheckDepth.Value = previous + 1;
        return new BundledLibrarySemanticCheckScope(previous);
    }

    /// <summary>
    /// Marks checker entry performed solely to populate an optional query index on a snapshot
    /// whose diagnostics skip semantic checking. Diagnostic checker-entry counters must not
    /// count this work, while raw checkpoint observers and cancellation still observe it.
    /// </summary>
    internal static QueryIndexRecoveryScope UseQueryIndexRecovery()
    {
        var previous = QueryIndexRecoveryDepth.Value;
        QueryIndexRecoveryDepth.Value = previous + 1;
        return new QueryIndexRecoveryScope(previous);
    }

    internal static void CheckSemanticCheckEntry()
    {
        var state = State.Value;
        if (state is null)
        {
            return;
        }

        CheckCancellation(
            state,
            BundledLibrarySemanticCheckDepth.Value > 0
                ? CompilationCheckpoint.BundledLibrarySemanticCheckEntry
                : CompilationCheckpoint.SemanticCheckEntry);
    }

    public static Scope Use(IFileSystem fileSystem, CancellationToken cancellationToken = default) =>
        Use(fileSystem, cancellationToken, State.Value?.CheckpointObserver);

    internal static Scope Use(
        IFileSystem fileSystem,
        CancellationToken cancellationToken,
        Action<CompilationCheckpoint>? checkpointObserver)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        var previous = State.Value;
        var current = new AmbientState(fileSystem, cancellationToken, checkpointObserver);
        State.Value = current;
        return new Scope(previous, current);
    }

    /// <summary>
    /// Coarse cancellation checkpoint for synchronous checker work. With no observer installed this
    /// is only the ambient token check; an internal observer may hold a deterministic test barrier
    /// before that product cancellation check runs.
    /// </summary>
    internal static void CheckCancellation(CompilationCheckpoint checkpoint)
    {
        var state = State.Value;
        if (state is null)
        {
            return;
        }

        CheckCancellation(state, checkpoint);
    }

    private static void CheckCancellation(AmbientState state, CompilationCheckpoint checkpoint)
    {
        state.CheckpointObserver?.Invoke(checkpoint);
        state.CancellationToken.ThrowIfCancellationRequested();
    }

    private static void ThrowIfCancellationRequested(AmbientState? state)
    {
        if (state is not null)
        {
            state.CancellationToken.ThrowIfCancellationRequested();
        }
    }

    public static bool FileExists(string path)
    {
        var state = State.Value;
        ThrowIfCancellationRequested(state);
        return (state?.FileSystem ?? PhysicalFileSystem.Instance).FileExists(path);
    }

    public static bool DirectoryExists(string path)
    {
        var state = State.Value;
        ThrowIfCancellationRequested(state);
        return (state?.FileSystem ?? PhysicalFileSystem.Instance).DirectoryExists(path);
    }

    public static byte[] ReadAllBytes(string path)
    {
        var state = State.Value;
        ThrowIfCancellationRequested(state);
        return (state?.FileSystem ?? PhysicalFileSystem.Instance).ReadAllBytes(path);
    }

    public static string[] EnumerateFiles(string directory)
    {
        var state = State.Value;
        ThrowIfCancellationRequested(state);
        return (state?.FileSystem ?? PhysicalFileSystem.Instance).EnumerateFiles(directory).ToArray();
    }

    public static string[] EnumerateDirectories(string directory)
    {
        var state = State.Value;
        ThrowIfCancellationRequested(state);
        return (state?.FileSystem ?? PhysicalFileSystem.Instance).EnumerateDirectories(directory).ToArray();
    }

    public static string? FindFile(string directory, string searchPattern)
    {
        var state = State.Value;
        ThrowIfCancellationRequested(state);
        return (state?.FileSystem ?? PhysicalFileSystem.Instance).FindFile(directory, searchPattern);
    }

    public static string? FindDirectory(string directory, string searchPattern)
    {
        var state = State.Value;
        ThrowIfCancellationRequested(state);
        return (state?.FileSystem ?? PhysicalFileSystem.Instance).FindDirectory(directory, searchPattern);
    }

    public sealed class Scope : IDisposable
    {
        private readonly AmbientState? _previous;
        private readonly AmbientState _current;
        private int _disposed;

        internal Scope(AmbientState? previous, AmbientState current)
        {
            _previous = previous;
            _current = current;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            if (ReferenceEquals(State.Value, _current))
            {
                State.Value = _previous;
            }
        }
    }

    internal readonly struct BundledLibrarySemanticCheckScope : IDisposable
    {
        private readonly int _previous;

        internal BundledLibrarySemanticCheckScope(int previous) => _previous = previous;

        public void Dispose() => BundledLibrarySemanticCheckDepth.Value = _previous;
    }

    internal readonly struct QueryIndexRecoveryScope : IDisposable
    {
        private readonly int _previous;

        internal QueryIndexRecoveryScope(int previous) => _previous = previous;

        public void Dispose() => QueryIndexRecoveryDepth.Value = _previous;
    }

    internal readonly struct PathCasingProbeScope : IDisposable
    {
        private readonly int _previous;

        public PathCasingProbeScope(int previous) => _previous = previous;

        public void Dispose() => PathCasingProbeDepth.Value = _previous;
    }

    internal sealed class SyntaxCacheScope : IDisposable
    {
        private readonly Compilation.SourceSyntaxCache? _previous;
        private int _disposed;

        internal SyntaxCacheScope(Compilation.SourceSyntaxCache? previous) => _previous = previous;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                SyntaxCacheState.Value = _previous;
            }
        }
    }

    internal sealed record AmbientState(
        IFileSystem FileSystem,
        CancellationToken CancellationToken,
        Action<CompilationCheckpoint>? CheckpointObserver);
}
