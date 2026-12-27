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
            var initialCompilation = await ProjectSnapshot.CreateForDiagnosticsAsync(
                projectArgument,
                cancellationToken: cancellation.Token).ConfigureAwait(false);
            currentSnapshot = initialCompilation.Snapshot;
            cancellation.Token.ThrowIfCancellationRequested();
            watchers.Reconcile(currentSnapshot.ProjectDirectory, currentSnapshot.Files.Keys);

            var initialResult = PrintCompilationResult(
                currentSnapshot,
                initialCompilation.Result,
                generation: 1,
                reason: "initial");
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

                var handled = changeEvents.MarkHandled();
                ProjectSnapshot? nextSnapshot = null;
                CompilationResult? nextResult = null;
                while (true)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    try
                    {
                        // RefreshForDiagnosticsAsync always rebuilds the complete snapshot,
                        // including when handled.RequiresFullRebuild latches a watcher overflow.
                        var nextCompilation = await currentSnapshot.RefreshForDiagnosticsAsync(
                            cancellationToken: cancellation.Token).ConfigureAwait(false);
                        nextSnapshot = nextCompilation.Snapshot;
                        cancellation.Token.ThrowIfCancellationRequested();
                        nextResult = PrintCompilationResult(
                            nextSnapshot,
                            nextCompilation.Result,
                            publishedSnapshots + 1,
                            "change");
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        nextSnapshot?.Dispose();
                        nextSnapshot = null;
                        nextResult = null;
                        throw;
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
                handledVersion = handled.Version;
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

    private static CompilationResult PrintCompilationResult(
        ProjectSnapshot snapshot,
        CompilationResult result,
        long generation,
        string reason)
    {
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

    private readonly record struct WatchBatch(long Version, bool RequiresFullRebuild);

    private sealed class WatchEventQueue : IDisposable
    {
        private readonly object _gate = new();
        private TaskCompletionSource<bool>? _waiter;
        private long _version;
        private bool _requiresFullRebuild;
        private bool _disposed;

        public long Version
        {
            get
            {
                lock (_gate)
                {
                    return _version;
                }
            }
        }

        // A burst collapses to one pending dirty state and at most one waiter wake-up while
        // the monotonic version still advances for every notification. Paths and event kinds
        // are intentionally not retained: every accepted batch refreshes the complete
        // ProjectSnapshot. Overflow latches a full rebuild so a bounded/coalesced notification
        // can never be downgraded to a partial refresh.
        public void Enqueue(bool requiresFullRebuild = false)
        {
            TaskCompletionSource<bool>? waiter;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _version++;
                _requiresFullRebuild |= requiresFullRebuild;
                waiter = _waiter;
                _waiter = null;
            }

            waiter?.TrySetResult(true);
        }

        public WatchBatch MarkHandled()
        {
            lock (_gate)
            {
                var batch = new WatchBatch(_version, _requiresFullRebuild);
                _requiresFullRebuild = false;
                return batch;
            }
        }

        public async Task<bool> WaitForChangeAsync(
            long handledVersion,
            int timeoutMs,
            CancellationToken cancellationToken)
        {
            TaskCompletionSource<bool> waiter;
            lock (_gate)
            {
                if (_version != handledVersion)
                {
                    return true;
                }

                if (_disposed)
                {
                    return false;
                }

                waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiter = waiter;
            }

            try
            {
                if (timeoutMs <= 0)
                {
                    return await waiter.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }

                return await waiter.Task
                    .WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                lock (_gate)
                {
                    return _version != handledVersion;
                }
            }
            finally
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_waiter, waiter))
                    {
                        _waiter = null;
                    }
                }
            }
        }

        public void Dispose()
        {
            TaskCompletionSource<bool>? waiter;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                waiter = _waiter;
                _waiter = null;
            }

            waiter?.TrySetResult(false);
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
                        _events.Enqueue();
                    }
                };
                watcher.Created += (_, _) => _events.Enqueue();
                watcher.Deleted += (_, _) => _events.Enqueue();
                watcher.Renamed += (_, _) => _events.Enqueue();
                watcher.Error += (_, _) => _events.Enqueue(requiresFullRebuild: true);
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
