using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.Watch;

internal static class Program
{
    private const int RetryDelayMs = 150;

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        string? projectArgument = null;
        var maxEvents = -1;
        var debounceMs = 150;
        var idleExitMs = 0;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--events" when i + 1 < args.Length && int.TryParse(args[++i], out var eventCount) && eventCount >= 0:
                    maxEvents = eventCount;
                    break;
                case "--debounce-ms" when i + 1 < args.Length && int.TryParse(args[++i], out var debounce) && debounce >= 0:
                    debounceMs = debounce;
                    break;
                case "--idle-exit-ms" when i + 1 < args.Length && int.TryParse(args[++i], out var idle) && idle >= 0:
                    idleExitMs = idle;
                    break;
                case "--help" or "-h":
                    PrintHelp();
                    return 0;
                default:
                    if (projectArgument is null && !args[i].StartsWith("--", StringComparison.Ordinal))
                    {
                        projectArgument = args[i];
                    }
                    else
                    {
                        Console.Error.WriteLine($"tscs-watch: unrecognized argument '{args[i]}'.");
                        return 2;
                    }

                    break;
            }
        }

        projectArgument ??= ".";
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;

        long publishedSnapshots = 0;
        var steadyExitCode = 0;
        ProjectSnapshot? currentSnapshot = null;
        WatchEventQueue? changeEvents = null;
        ProjectWatchers? watchers = null;
        try
        {
            changeEvents = new WatchEventQueue();
            watchers = new ProjectWatchers(changeEvents);
            var startupDirectory = TryGetStartupWatchDirectory(projectArgument);
            if (startupDirectory is not null)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                watchers.SetRoot(startupDirectory);
            }

            cancellation.Token.ThrowIfCancellationRequested();
            currentSnapshot = await ProjectSnapshot.CreateAsync(
                projectArgument,
                cancellationToken: cancellation.Token).ConfigureAwait(false);
            watchers.Reconcile(currentSnapshot.ProjectDirectory, currentSnapshot.Files.Keys);

            var initialResult = await CompileAndPrintAsync(
                currentSnapshot,
                generation: 1,
                reason: "initial",
                cancellation.Token).ConfigureAwait(false);
            publishedSnapshots = 1;

            if (maxEvents == 0)
            {
                PrintStopped(publishedSnapshots);
                return CompilerExitCodes.FromResult(initialResult, currentSnapshot.Project.Options, emitRequested: false);
            }

            var handledVersion = 0L;
            var processed = 0;
            var startupPending = changeEvents.Version != handledVersion;
            while (!cancellation.IsCancellationRequested)
            {
                if (startupPending)
                {
                    startupPending = false;
                }
                else
                {
                    if (!await changeEvents.WaitForChangeAsync(handledVersion, idleExitMs, cancellation.Token).ConfigureAwait(false))
                    {
                        break;
                    }

                    if (debounceMs > 0)
                    {
                        await Task.Delay(debounceMs, cancellation.Token).ConfigureAwait(false);
                    }
                }

                var attemptVersion = changeEvents.MarkHandled();
                ProjectSnapshot? nextSnapshot = null;
                CompilationResult? nextResult = null;
                while (true)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    try
                    {
                        nextSnapshot = await currentSnapshot.RefreshAsync(
                            cancellationToken: cancellation.Token).ConfigureAwait(false);
                        nextResult = await CompileAndPrintAsync(
                            nextSnapshot,
                            publishedSnapshots + 1,
                            "change",
                            cancellation.Token).ConfigureAwait(false);
                        break;
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        nextSnapshot?.Dispose();
                        nextSnapshot = null;
                        nextResult = null;
                        await Task.Delay(RetryDelayMs, cancellation.Token).ConfigureAwait(false);
                    }
                }

                var previousSnapshot = currentSnapshot;
                currentSnapshot = nextSnapshot!;
                publishedSnapshots++;
                watchers.Reconcile(currentSnapshot.ProjectDirectory, currentSnapshot.Files.Keys);
                previousSnapshot.Dispose();
                handledVersion = attemptVersion;
                steadyExitCode = CompilerExitCodes.FromResult(
                    nextResult!,
                    currentSnapshot.Project.Options,
                    emitRequested: false);
                processed++;
                if (maxEvents >= 0 && processed >= maxEvents)
                {
                    break;
                }
            }

            PrintStopped(publishedSnapshots);
            return steadyExitCode;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            PrintStopped(publishedSnapshots);
            return steadyExitCode;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or FileNotFoundException or
                JsonException or ArgumentException)
        {
            Console.Error.WriteLine($"tscs-watch: {exception.Message}");
            return 1;
        }
        finally
        {
            watchers?.Dispose();
            changeEvents?.Dispose();
            Console.CancelKeyPress -= handler;
            currentSnapshot?.Dispose();
        }
    }

    private static async Task<CompilationResult> CompileAndPrintAsync(
        ProjectSnapshot snapshot,
        long generation,
        string reason,
        CancellationToken cancellationToken)
    {
        var result = await snapshot.CompileAsync(emit: false, cancellationToken).ConfigureAwait(false);
        var diagnostics = result.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ToArray();
        var exitCode = CompilerExitCodes.FromResult(result, snapshot.Project.Options, emitRequested: false);
        var sources = result.Files.ToDictionary(static file => file.Source.FilePath, static file => file.Source, PathComparer);
        var lines = new List<string>(diagnostics.Length + 1)
        {
            $"=== snapshot {generation} reason={reason} exit={exitCode} diagnostics={diagnostics.Length} ===",
        };
        foreach (var diagnostic in diagnostics)
        {
            lines.Add(FormatDiagnostic(diagnostic, snapshot.ProjectDirectory, sources));
        }

        foreach (var line in lines)
        {
            Console.WriteLine(line);
        }

        Console.Out.Flush();
        return result;
    }

    private static string FormatDiagnostic(
        Diagnostic diagnostic,
        string projectDirectory,
        IReadOnlyDictionary<string, SourceText> sources)
    {
        var severity = diagnostic.Severity switch
        {
            DiagnosticSeverity.Error => "error",
            DiagnosticSeverity.Warning => "warning",
            _ => "message",
        };
        if (string.IsNullOrEmpty(diagnostic.FilePath))
        {
            return $"{severity} TS{diagnostic.Code}: {diagnostic.Message}";
        }

        var source = sources.TryGetValue(diagnostic.FilePath, out var compiledSource)
            ? compiledSource
            : SourceText.FromFile(diagnostic.FilePath);
        var position = source.GetLinePosition(diagnostic.Span.Start);
        var displayPath = Path.GetRelativePath(projectDirectory, diagnostic.FilePath).Replace('\\', '/');
        return $"{displayPath}({position.Line + 1},{position.Character + 1}): {severity} TS{diagnostic.Code}: {diagnostic.Message}";
    }

    private static string? TryGetStartupWatchDirectory(string projectArgument)
    {
        try
        {
            var fullPath = Path.GetFullPath(projectArgument);
            if (Directory.Exists(fullPath))
            {
                return Path.TrimEndingDirectorySeparator(fullPath);
            }

            if (File.Exists(fullPath))
            {
                return Path.GetDirectoryName(fullPath);
            }
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
        }

        return null;
    }

    private static void PrintStopped(long generation)
    {
        Console.WriteLine($"=== watch stopped snapshots={generation} ===");
        Console.Out.Flush();
    }

    private static void PrintHelp()
    {
        Console.WriteLine("TypeScriptCS watch (Phase 0): full ProjectSnapshot rebuild on every source/config change.");
        Console.WriteLine("Usage: tscs-watch <project-or-tsconfig> [--events N] [--debounce-ms N]");
        Console.WriteLine("  --events 0     compile once and exit");
        Console.WriteLine("  --events N     exit after N change-triggered rebuilds (default: run until Ctrl+C)");
        Console.WriteLine("  --idle-exit-ms N  exit after N ms without further file events (0 disables)");
    }

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private sealed class WatchEventQueue : IDisposable
    {
        private readonly ConcurrentQueue<string> _changes = new();
        private readonly SemaphoreSlim _signal = new(0);
        private long _version;
        private int _disposed;

        public long Version => Interlocked.Read(ref _version);

        public void Enqueue(string reason)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            _changes.Enqueue(reason);
            Interlocked.Increment(ref _version);
            try
            {
                _signal.Release();
            }
            catch (Exception exception) when (exception is SemaphoreFullException or ObjectDisposedException)
            {
            }
        }

        public long MarkHandled()
        {
            var version = Version;
            while (_changes.TryDequeue(out _))
            {
            }

            while (true)
            {
                try
                {
                    if (!_signal.Wait(0))
                    {
                        break;
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }

            return version;
        }

        public async Task<bool> WaitForChangeAsync(
            long handledVersion,
            int timeoutMs,
            CancellationToken cancellationToken)
        {
            if (Version != handledVersion)
            {
                return true;
            }

            if (timeoutMs <= 0)
            {
                while (Version == handledVersion)
                {
                    await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);
                }

                return true;
            }

            var stopwatch = Stopwatch.StartNew();
            while (true)
            {
                if (Version != handledVersion)
                {
                    return true;
                }

                var remaining = timeoutMs - stopwatch.ElapsedMilliseconds;
                if (remaining <= 0)
                {
                    return Version != handledVersion;
                }

                var waitMs = (int)Math.Min(remaining, int.MaxValue);
                if (!await _signal.WaitAsync(waitMs, cancellationToken).ConfigureAwait(false))
                {
                    return Version != handledVersion;
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            while (_changes.TryDequeue(out _))
            {
            }

            _signal.Dispose();
        }
    }

    private sealed class ProjectWatchers : IDisposable
    {
        private readonly WatchEventQueue _events;
        private readonly Dictionary<string, FileSystemWatcher> _externalWatchers = new(PathComparer);
        private FileSystemWatcher? _rootWatcher;
        private string? _rootDirectory;
        private bool _disposed;

        public ProjectWatchers(WatchEventQueue events)
        {
            _events = events;
        }

        public void SetRoot(string directory)
        {
            if (_disposed)
            {
                return;
            }

            var normalized = NormalizeDirectory(directory);
            if (_rootWatcher is not null && PathComparer.Equals(_rootDirectory, normalized))
            {
                return;
            }

            var watcher = CreateWatcher(normalized, includeSubdirectories: true, internalBufferSize: 64 * 1024);
            DisposeRootWatcher();
            _rootWatcher = watcher;
            _rootDirectory = normalized;
        }

        public void Reconcile(string projectDirectory, IEnumerable<string> capturedFiles)
        {
            if (_disposed)
            {
                return;
            }

            var root = NormalizeDirectory(projectDirectory);
            SetRoot(root);

            // Files contains positively captured inputs (sources, configs, package metadata,
            // declarations). Negative existence probes and unresolved directory candidates are
            // not enumerable here, so external watch coverage is bounded by these captured files.
            var desiredDirectories = new HashSet<string>(PathComparer);
            foreach (var filePath in capturedFiles)
            {
                string? directory;
                try
                {
                    directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
                }
                catch (Exception exception) when (
                    exception is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(directory))
                {
                    continue;
                }

                directory = NormalizeDirectory(directory);
                if (IsSameOrDescendant(directory, root))
                {
                    continue;
                }

                if (Directory.Exists(directory))
                {
                    desiredDirectories.Add(directory);
                }
            }

            foreach (var directory in _externalWatchers.Keys.ToArray())
            {
                if (desiredDirectories.Contains(directory))
                {
                    continue;
                }

                DisposeWatcher(_externalWatchers[directory]);
                _externalWatchers.Remove(directory);
            }

            foreach (var directory in desiredDirectories)
            {
                if (_externalWatchers.ContainsKey(directory))
                {
                    continue;
                }

                try
                {
                    var watcher = CreateWatcher(directory, includeSubdirectories: false, internalBufferSize: 16 * 1024);
                    _externalWatchers.Add(directory, watcher);
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException or ArgumentException)
                {
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DisposeRootWatcher();
            foreach (var watcher in _externalWatchers.Values)
            {
                DisposeWatcher(watcher);
            }

            _externalWatchers.Clear();
        }

        private FileSystemWatcher CreateWatcher(string directory, bool includeSubdirectories, int internalBufferSize)
        {
            var watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = includeSubdirectories,
                NotifyFilter =
                    NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite |
                    NotifyFilters.Size | NotifyFilters.CreationTime,
                InternalBufferSize = internalBufferSize,
            };
            try
            {
                watcher.Changed += (_, eventArgs) =>
                {
                    // Directory metadata updates (including reads during startup) are not input edits;
                    // file creation/deletion/rename emits its own event.
                    if (File.Exists(eventArgs.FullPath))
                    {
                        _events.Enqueue($"changed:{eventArgs.FullPath}");
                    }
                };
                watcher.Created += (_, eventArgs) => _events.Enqueue($"created:{eventArgs.FullPath}");
                watcher.Deleted += (_, eventArgs) => _events.Enqueue($"deleted:{eventArgs.FullPath}");
                watcher.Renamed += (_, eventArgs) => _events.Enqueue($"renamed:{eventArgs.OldFullPath}->{eventArgs.FullPath}");
                watcher.Error += (_, _) => _events.Enqueue("overflow");
                watcher.EnableRaisingEvents = true;
                return watcher;
            }
            catch
            {
                watcher.Dispose();
                throw;
            }
        }

        private void DisposeRootWatcher()
        {
            if (_rootWatcher is null)
            {
                return;
            }

            DisposeWatcher(_rootWatcher);
            _rootWatcher = null;
            _rootDirectory = null;
        }

        private static void DisposeWatcher(FileSystemWatcher watcher)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
            }

            watcher.Dispose();
        }

        private static string NormalizeDirectory(string directory) =>
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

        private static bool IsSameOrDescendant(string directory, string root)
        {
            if (PathComparer.Equals(directory, root))
            {
                return true;
            }

            var prefix = root.EndsWith(Path.DirectorySeparatorChar)
                ? root
                : root + Path.DirectorySeparatorChar;
            return directory.StartsWith(prefix, PathComparison);
        }
    }
}
