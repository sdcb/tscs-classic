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

    internal static bool IsPathCasingProbe => PathCasingProbeDepth.Value > 0;

    internal static PathCasingProbeScope BeginPathCasingProbe()
    {
        var previous = PathCasingProbeDepth.Value;
        PathCasingProbeDepth.Value = previous + 1;
        return new PathCasingProbeScope(previous);
    }

    public static IFileSystem Current => State.Value?.FileSystem ?? PhysicalFileSystem.Instance;

    public static CancellationToken CancellationToken => State.Value?.CancellationToken ?? CancellationToken.None;

    public static Scope Use(IFileSystem fileSystem, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        var previous = State.Value;
        var current = new AmbientState(fileSystem, cancellationToken);
        State.Value = current;
        return new Scope(previous, current);
    }

    public static bool FileExists(string path)
    {
        CancellationToken.ThrowIfCancellationRequested();
        return Current.FileExists(path);
    }

    public static bool DirectoryExists(string path)
    {
        CancellationToken.ThrowIfCancellationRequested();
        return Current.DirectoryExists(path);
    }

    public static byte[] ReadAllBytes(string path)
    {
        CancellationToken.ThrowIfCancellationRequested();
        return Current.ReadAllBytes(path);
    }

    public static string[] EnumerateFiles(string directory)
    {
        CancellationToken.ThrowIfCancellationRequested();
        return Current.EnumerateFiles(directory).ToArray();
    }

    public static string[] EnumerateDirectories(string directory)
    {
        CancellationToken.ThrowIfCancellationRequested();
        return Current.EnumerateDirectories(directory).ToArray();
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

    internal readonly struct PathCasingProbeScope : IDisposable
    {
        private readonly int _previous;

        public PathCasingProbeScope(int previous) => _previous = previous;

        public void Dispose() => PathCasingProbeDepth.Value = _previous;
    }

    internal sealed record AmbientState(IFileSystem FileSystem, CancellationToken CancellationToken);
}
