using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.Watch;

internal static class Program
{
    private const int RetryDelayMs = 150;
    private const int StdOutputHandle = -11;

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
                    try
                    {
                        PrintHelp();
                        return 0;
                    }
                    catch (Exception exception) when (IsControlledOutputFailure(exception))
                    {
                        TryReportError(exception);
                        return 1;
                    }
                default:
                    if (projectArgument is null && !args[i].StartsWith("--", StringComparison.Ordinal))
                    {
                        projectArgument = args[i];
                    }
                    else
                    {
                        TryWriteStderr($"tscs-watch: unrecognized argument '{args[i]}'.");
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

        using var syntaxReuse = new SyntaxReuseSession();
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
            var initialCompilation = await CreateInitialDiagnosticsAsync(
                syntaxReuse,
                projectArgument,
                cancellationToken: cancellation.Token).ConfigureAwait(false);
            currentSnapshot = initialCompilation.Snapshot;
            cancellation.Token.ThrowIfCancellationRequested();
            watchers.Reconcile(currentSnapshot);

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
                var requiresFullRebuild = handled.RequiresFullRebuild;
                ProjectSnapshot? nextSnapshot = null;
                CompilationResult? nextResult = null;
                while (true)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    ProjectSnapshotCompilation nextCompilation;
                    try
                    {
                        // Phase 0 has no incremental/no-op refresh path: both branches always
                        // capture a complete snapshot. Keep the overflow/Error latch explicit so
                        // any future fast path cannot silently downgrade a required full rebuild.
                        nextCompilation = requiresFullRebuild
                            ? await RefreshDiagnosticsAsync(
                                syntaxReuse,
                                currentSnapshot,
                                cancellationToken: cancellation.Token).ConfigureAwait(false)
                            : await RefreshDiagnosticsAsync(
                                syntaxReuse,
                                currentSnapshot,
                                cancellationToken: cancellation.Token).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        await Task.Delay(RetryDelayMs, cancellation.Token).ConfigureAwait(false);
                        continue;
                    }

                    nextSnapshot = nextCompilation.Snapshot;
                    try
                    {
                        // Only refresh/capture I/O is retryable. Output, formatting, and watcher
                        // failures must terminate rather than re-enter the refresh retry loop.
                        cancellation.Token.ThrowIfCancellationRequested();
                        watchers.Reconcile(nextSnapshot);
                        nextResult = PrintCompilationResult(
                            nextSnapshot,
                            nextCompilation.Result,
                            publishedSnapshots + 1,
                            "change");
                    }
                    catch
                    {
                        nextSnapshot.Dispose();
                        nextSnapshot = null;
                        nextResult = null;
                        throw;
                    }

                    break;
                }

                var previousSnapshot = currentSnapshot;
                currentSnapshot = nextSnapshot!;
                nextSnapshot = null;
                publishedSnapshots++;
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
            try
            {
                PrintStopped(publishedSnapshots);
                return steadyExitCode;
            }
            catch (Exception exception) when (IsControlledOutputFailure(exception))
            {
                TryReportError(exception);
                return 1;
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or FileNotFoundException or
                JsonException or ArgumentException or ObjectDisposedException)
        {
            TryReportError(exception);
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

    private static Task<ProjectSnapshotCompilation> CreateInitialDiagnosticsAsync(
        SyntaxReuseSession syntaxReuse,
        string projectPath,
        CancellationToken cancellationToken) =>
        syntaxReuse.CreateForDiagnosticsAsync(
            projectPath,
            cancellationToken: cancellationToken);

    private static Task<ProjectSnapshotCompilation> RefreshDiagnosticsAsync(
        SyntaxReuseSession syntaxReuse,
        ProjectSnapshot currentSnapshot,
        CancellationToken cancellationToken) =>
        syntaxReuse.RefreshForDiagnosticsAsync(
            currentSnapshot,
            cancellationToken: cancellationToken);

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
            lines.Add(FormatDiagnostic(diagnostic, snapshot, sources));
        }

        var block = string.Join(Environment.NewLine, lines) + Environment.NewLine;
        WriteStdout(block);
        return result;
    }

    private static string FormatDiagnostic(
        Diagnostic diagnostic,
        ProjectSnapshot snapshot,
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

        var displayPath = Path.GetRelativePath(snapshot.ProjectDirectory, diagnostic.FilePath).Replace('\\', '/');
        SourceText source;
        if (!sources.TryGetValue(diagnostic.FilePath, out source!))
        {
            try
            {
                // Closed-world formatting: config diagnostics (e.g. tsconfig.json) come from
                // the snapshot's captured FS bytes, never the live disk.
                var capturedBytes = snapshot.FileSystem.ReadAllBytes(diagnostic.FilePath);
                source = SourceText.FromUtf8(
                    SourceTextDecoder.DecodeBytes(capturedBytes),
                    diagnostic.FilePath);
            }
            catch (Exception exception) when (
                exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return $"{displayPath}: {severity} TS{diagnostic.Code}: {diagnostic.Message}";
            }
        }

        var position = source.GetLinePosition(diagnostic.Span.Start);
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
        WriteStdout($"=== watch stopped snapshots={generation} ==={Environment.NewLine}");
    }

    private static void WriteStdout(string text)
    {
        if (OperatingSystem.IsWindows() && Console.IsOutputRedirected)
        {
            var handle = GetStdHandle(StdOutputHandle);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                throw new IOException("Standard output handle is unavailable.");
            }

            var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
            using var safeHandle = new SafeFileHandle(handle, ownsHandle: false);
            using var stream = new FileStream(safeHandle, FileAccess.Write);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
            return;
        }

        Console.Out.Write(text);
        Console.Out.Flush();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    private static bool IsControlledOutputFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ObjectDisposedException;

    private static void TryReportError(Exception exception) =>
        TryWriteStderr($"tscs-watch: {exception.Message}");

    private static void TryWriteStderr(string message)
    {
        try
        {
            Console.Error.WriteLine(message);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
        }
    }

    private static void PrintHelp()
    {
        WriteStdout(string.Join(Environment.NewLine,
        [
            "TypeScriptCS watch (Phase 0): full ProjectSnapshot rebuild on every source/config change.",
            "Usage: tscs-watch <project-or-tsconfig> [--events N] [--debounce-ms N]",
            "  --events 0     compile once and exit",
            "  --events N     exit after N change-triggered rebuilds (default: run until Ctrl+C)",
            "  --idle-exit-ms N  exit after N ms without further file events (0 disables)",
        ]) + Environment.NewLine);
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
        private const int MaxWatcherCreateRetries = 3;
        private const int WatcherRetryBaseDelayMs = 250;

        private readonly WatchEventQueue _events;
        private readonly Dictionary<string, ExternalWatcher> _externalWatchers = new(PathComparer);
        private readonly Dictionary<string, WatcherFailure> _watcherFailures = new(PathComparer);
        private readonly CancellationTokenSource _watcherRetryCancellation = new();
        private RootWatcher? _rootWatcher;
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
            if (_rootWatcher is not null && !_rootWatcher.IsInvalidated &&
                PathComparer.Equals(_rootDirectory, normalized))
            {
                return;
            }

            var watcher = CreateRootWatcher(normalized);
            DisposeRootWatcher();
            _rootWatcher = watcher;
            _rootDirectory = normalized;
        }

        public void Reconcile(ProjectSnapshot snapshot)
        {
            if (_disposed)
            {
                return;
            }

            var root = NormalizeDirectory(snapshot.ProjectDirectory);
            SetRoot(root);
            var groups = new Dictionary<string, WatchGroup>(PathComparer);

            // Every generation projects watch subscriptions from the current snapshot.
            // Removed imports/configs release old handles, and watcher count is bounded by the
            // current query surface rather than by edit history. All external positive and
            // negative queries participate regardless of project depth/location; unrelated
            // churn is rejected by non-recursive per-directory leaf filters before enqueueing.
            foreach (var filePath in snapshot.Files.Keys)
            {
                if (TryNormalizePath(filePath, out var normalized) && !IsSameOrDescendant(normalized, root))
                {
                    AddCapturedFileSubscription(groups, normalized, root);
                }
            }

            foreach (var query in snapshot.Observation.Queries)
            {
                if (!TryNormalizePath(query.Path, out var normalized) ||
                    IsSameOrDescendant(normalized, root))
                {
                    continue;
                }

                switch (query.Kind)
                {
                    case SnapshotQueryKind.FileExists:
                    case SnapshotQueryKind.ReadAllBytes:
                    case SnapshotQueryKind.DirectoryExists:
                        AddSubscription(groups, normalized, watchContents: false, root);
                        break;
                    case SnapshotQueryKind.EnumerateFiles:
                    case SnapshotQueryKind.EnumerateDirectories:
                        AddSubscription(groups, normalized, watchContents: false, root);
                        AddSubscription(groups, normalized, watchContents: true, root);
                        break;
                }

                if (IsMissingQuery(query))
                {
                    AddMissingProbe(groups, normalized, root, query.Kind);
                }
            }

            RebuildExternalWatchers(groups, snapshot, root);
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
                DisposeWatcher(watcher.Watcher);
            }

            _externalWatchers.Clear();
            _watcherFailures.Clear();
            _watcherRetryCancellation.Cancel();
            _watcherRetryCancellation.Dispose();
        }

        private void RebuildExternalWatchers(
            Dictionary<string, WatchGroup> groups,
            ProjectSnapshot snapshot,
            string root)
        {
            var desired = groups.Values
                .OrderBy(static group => group.Directory, StringComparer.Ordinal)
                .ToArray();
            var desiredDirectories = new HashSet<string>(
                desired.Select(static group => group.Directory),
                PathComparer);
            var coverageChanged = false;
            // Install/update all new coverage before releasing old watchers, minimizing gaps.
            foreach (var group in desired)
            {
                var filter = group.BuildFilter();
                if (_externalWatchers.TryGetValue(group.Directory, out var existing))
                {
                    if (!existing.IsInvalidated)
                    {
                        if (!existing.Filter.SameAs(filter))
                        {
                            existing.SetFilter(filter);
                            coverageChanged = true;
                        }

                        _watcherFailures.Remove(group.Directory);
                        continue;
                    }

                    DisposeWatcher(existing.Watcher);
                    _externalWatchers.Remove(group.Directory);
                }

                try
                {
                    _externalWatchers.Add(
                        group.Directory,
                        CreateExternalWatcher(group.Directory, filter));
                    _watcherFailures.Remove(group.Directory);
                    coverageChanged = true;
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    RecordWatcherFailure(group.Directory, exception);
                }
            }

            foreach (var directory in _externalWatchers.Keys.ToArray())
            {
                if (desiredDirectories.Contains(directory))
                {
                    continue;
                }

                DisposeWatcher(_externalWatchers[directory].Watcher);
                _externalWatchers.Remove(directory);
            }

            foreach (var directory in _watcherFailures.Keys.ToArray())
            {
                if (!desiredDirectories.Contains(directory))
                {
                    _watcherFailures.Remove(directory);
                }
            }

            // Close the capture -> watcher-installation race. Re-resolve every negative probe
            // (an intermediate missing directory may have appeared) and re-check the snapshot's
            // external query/file answers whenever watcher coverage changed in this generation.
            var needsRaceRefresh = MissingProbesMoved(desired) ||
                                   (coverageChanged && !ExternalObservationStillMatches(snapshot, root));
            if (needsRaceRefresh)
            {
                _events.Enqueue();
            }
        }

        private void RecordWatcherFailure(string directory, Exception exception)
        {
            if (!_watcherFailures.TryGetValue(directory, out var failure))
            {
                failure = new WatcherFailure();
                _watcherFailures.Add(directory, failure);
            }

            failure.Attempts++;
            if (failure.Attempts > MaxWatcherCreateRetries)
            {
                // A later filesystem event still retries reconciliation; avoid log spam and
                // unbounded automatic refresh loops after the bounded backoff is exhausted.
                return;
            }

            var finalAttempt = failure.Attempts == MaxWatcherCreateRetries;
            WriteWatcherError(
                $"cannot watch '{directory}' ({exception.Message}); " +
                (finalAttempt
                    ? "automatic retries exhausted; waiting for the next filesystem change."
                    : $"retry {failure.Attempts}/{MaxWatcherCreateRetries} scheduled."));
            if (!finalAttempt)
            {
                var delayMs = WatcherRetryBaseDelayMs << (failure.Attempts - 1);
                _ = RetryWatcherReconcileAsync(delayMs);
            }
        }

        private async Task RetryWatcherReconcileAsync(int delayMs)
        {
            try
            {
                await Task.Delay(delayMs, _watcherRetryCancellation.Token).ConfigureAwait(false);
                if (!_disposed)
                {
                    _events.Enqueue();
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private static void WriteWatcherError(string message)
        {
            try
            {
                Console.Error.WriteLine($"tscs-watch: {message}");
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
            }
        }

        private static bool MissingProbesMoved(IEnumerable<WatchGroup> groups)
        {
            foreach (var group in groups)
            {
                foreach (var probe in group.MissingProbes)
                {
                    if (ProbeNowExists(probe.Path, probe.Kind))
                    {
                        return true;
                    }

                    if (!TryResolveSubscription(
                            probe.Path,
                            watchContents: false,
                            out var currentDirectory,
                            out var currentLeaf,
                            out _) ||
                        !PathComparer.Equals(currentDirectory, probe.WatchDirectory) ||
                        !string.Equals(currentLeaf ?? string.Empty, probe.Leaf ?? string.Empty, PathComparison))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool ExternalObservationStillMatches(ProjectSnapshot snapshot, string root)
        {
            foreach (var query in snapshot.Observation.Queries)
            {
                if (!TryNormalizePath(query.Path, out var normalized) ||
                    IsSameOrDescendant(normalized, root))
                {
                    continue;
                }

                if (!ExternalQueryNowMatches(query))
                {
                    return false;
                }
            }

            foreach (var file in snapshot.Files.Values)
            {
                if (file.IsOverlay ||
                    !TryNormalizePath(file.Path, out var normalized) ||
                    IsSameOrDescendant(normalized, root))
                {
                    continue;
                }

                if (!ExternalFileNowMatches(file))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool ExternalQueryNowMatches(SnapshotQueryObservation query)
        {
            try
            {
                switch (query.Kind)
                {
                    case SnapshotQueryKind.FileExists:
                        return !query.Succeeded || File.Exists(query.Path) == (query.BooleanResult == true);
                    case SnapshotQueryKind.DirectoryExists:
                        return !query.Succeeded || Directory.Exists(query.Path) == (query.BooleanResult == true);
                    case SnapshotQueryKind.ReadAllBytes:
                        if (!query.Succeeded)
                        {
                            return !IsMissingError(query.ErrorType) || !File.Exists(query.Path);
                        }

                        return File.Exists(query.Path) &&
                               string.Equals(
                                   SnapshotHash.Sha256Version(File.ReadAllBytes(query.Path)),
                                   query.ContentVersion,
                                   StringComparison.Ordinal);
                    case SnapshotQueryKind.EnumerateFiles:
                        if (!query.Succeeded)
                        {
                            return !IsMissingError(query.ErrorType) || !Directory.Exists(query.Path);
                        }

                        return Directory.Exists(query.Path) &&
                               Directory.EnumerateFiles(query.Path)
                                   .Select(static path => Path.GetFullPath(path))
                                   .OrderBy(static path => path, StringComparer.Ordinal)
                                   .SequenceEqual(query.Entries, StringComparer.Ordinal);
                    case SnapshotQueryKind.EnumerateDirectories:
                        if (!query.Succeeded)
                        {
                            return !IsMissingError(query.ErrorType) || !Directory.Exists(query.Path);
                        }

                        return Directory.Exists(query.Path) &&
                               Directory.EnumerateDirectories(query.Path)
                                   .Select(static path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))
                                   .OrderBy(static path => path, StringComparer.Ordinal)
                                   .SequenceEqual(query.Entries, StringComparer.Ordinal);
                    default:
                        return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool ExternalFileNowMatches(ProjectSnapshotFile file)
        {
            try
            {
                return File.Exists(file.Path) &&
                       new FileInfo(file.Path).Length == file.Length &&
                       string.Equals(
                           SnapshotHash.Sha256Version(File.ReadAllBytes(file.Path)),
                           file.ContentVersion,
                           StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsMissingError(string? errorType) =>
            errorType is null or "" or "FileNotFoundException" or "DirectoryNotFoundException";

        private void AddCapturedFileSubscription(
            Dictionary<string, WatchGroup> groups,
            string filePath,
            string root)
        {
            var parent = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(parent))
            {
                var normalizedParent = NormalizeDirectory(parent);
                if (Directory.Exists(normalizedParent) && !IsSameOrDescendant(normalizedParent, root))
                {
                    GetOrAddGroup(groups, normalizedParent).AnyChild = true;
                    return;
                }
            }

            AddSubscription(groups, filePath, watchContents: false, root);
        }

        private void AddSubscription(
            Dictionary<string, WatchGroup> groups,
            string targetPath,
            bool watchContents,
            string root)
        {
            if (!TryResolveSubscription(targetPath, watchContents, out var watchDirectory, out var leaf, out var anyChild) ||
                IsSameOrDescendant(watchDirectory, root))
            {
                return;
            }

            var group = GetOrAddGroup(groups, watchDirectory);
            if (anyChild)
            {
                group.AnyChild = true;
            }
            else if (!string.IsNullOrEmpty(leaf))
            {
                group.Leaves.Add(leaf);
            }
        }

        private void AddMissingProbe(
            Dictionary<string, WatchGroup> groups,
            string targetPath,
            string root,
            SnapshotQueryKind queryKind)
        {
            if (!TryResolveSubscription(targetPath, watchContents: false, out var watchDirectory, out var leaf, out _) ||
                IsSameOrDescendant(watchDirectory, root))
            {
                return;
            }

            var kind = queryKind is SnapshotQueryKind.FileExists or SnapshotQueryKind.ReadAllBytes
                ? ExternalProbeKind.File
                : ExternalProbeKind.Directory;
            GetOrAddGroup(groups, watchDirectory).MissingProbes.Add(
                new ExternalProbe(targetPath, kind, watchDirectory, leaf));
        }

        private static WatchGroup GetOrAddGroup(Dictionary<string, WatchGroup> groups, string watchDirectory)
        {
            if (!groups.TryGetValue(watchDirectory, out var group))
            {
                group = new WatchGroup(watchDirectory);
                groups.Add(watchDirectory, group);
            }

            return group;
        }

        private RootWatcher CreateRootWatcher(string directory)
        {
            var watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = true,
                NotifyFilter =
                    NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite |
                    NotifyFilters.Size | NotifyFilters.CreationTime,
                InternalBufferSize = 64 * 1024,
            };
            var rootWatcher = new RootWatcher(watcher);
            try
            {
                watcher.Changed += (_, eventArgs) =>
                {
                    // Directory metadata updates (including reads during startup) are not input edits;
                    // file creation/deletion/rename emits its own event.
                    if (IsExistingFile(eventArgs.FullPath))
                    {
                        _events.Enqueue();
                    }
                };
                watcher.Created += (_, _) => _events.Enqueue();
                watcher.Deleted += (_, _) => _events.Enqueue();
                watcher.Renamed += (_, _) => _events.Enqueue();
                watcher.Error += (_, _) =>
                {
                    rootWatcher.Invalidate();
                    _events.Enqueue(requiresFullRebuild: true);
                };
                watcher.EnableRaisingEvents = true;
                return rootWatcher;
            }
            catch
            {
                watcher.Dispose();
                throw;
            }
        }

        private ExternalWatcher CreateExternalWatcher(string directory, ExternalFilter filter)
        {
            var watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = false,
                NotifyFilter =
                    NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite |
                    NotifyFilters.Size | NotifyFilters.CreationTime,
                InternalBufferSize = 64 * 1024,
            };
            try
            {
                var external = new ExternalWatcher(watcher, filter);
                watcher.Changed += (_, eventArgs) =>
                {
                    if (IsExistingFile(eventArgs.FullPath) && external.Matches(eventArgs.FullPath))
                    {
                        _events.Enqueue();
                    }
                };
                watcher.Created += (_, eventArgs) =>
                {
                    if (external.Matches(eventArgs.FullPath))
                    {
                        _events.Enqueue();
                    }
                };
                watcher.Deleted += (_, eventArgs) =>
                {
                    if (external.Matches(eventArgs.FullPath))
                    {
                        _events.Enqueue();
                    }
                };
                watcher.Renamed += (_, eventArgs) =>
                {
                    if (external.Matches(eventArgs.FullPath) || external.Matches(eventArgs.OldFullPath))
                    {
                        _events.Enqueue();
                    }
                };
                watcher.Error += (_, _) =>
                {
                    external.Invalidate();
                    _events.Enqueue(requiresFullRebuild: true);
                };
                watcher.EnableRaisingEvents = true;
                return external;
            }
            catch
            {
                watcher.Dispose();
                throw;
            }
        }

        private static bool IsMissingQuery(SnapshotQueryObservation query) => query.Kind switch
        {
            SnapshotQueryKind.FileExists or SnapshotQueryKind.DirectoryExists =>
                query.Succeeded && query.BooleanResult == false,
            SnapshotQueryKind.ReadAllBytes or SnapshotQueryKind.EnumerateFiles or
                SnapshotQueryKind.EnumerateDirectories =>
                !query.Succeeded && IsMissingError(query.ErrorType),
            _ => false,
        };

        private static bool TryResolveSubscription(
            string targetPath,
            bool watchContents,
            out string watchDirectory,
            out string? leaf,
            out bool anyChild)
        {
            watchDirectory = string.Empty;
            leaf = null;
            anyChild = false;
            if (watchContents && Directory.Exists(targetPath))
            {
                watchDirectory = targetPath;
                anyChild = true;
                return true;
            }

            var parent = Path.GetDirectoryName(targetPath);
            if (string.IsNullOrEmpty(parent))
            {
                return false;
            }

            var targetName = Path.GetFileName(targetPath);
            if (string.IsNullOrEmpty(targetName))
            {
                return false;
            }

            if (Directory.Exists(parent))
            {
                watchDirectory = NormalizeDirectory(parent);
                leaf = targetName;
                return true;
            }

            var firstMissing = targetName;
            var current = parent;
            while (!string.IsNullOrEmpty(current) && !Directory.Exists(current))
            {
                var name = Path.GetFileName(current);
                if (!string.IsNullOrEmpty(name))
                {
                    firstMissing = name;
                }

                var next = Path.GetDirectoryName(current);
                if (string.IsNullOrEmpty(next) || PathComparer.Equals(next, current))
                {
                    return false;
                }

                current = next;
            }

            if (!Directory.Exists(current))
            {
                return false;
            }

            watchDirectory = NormalizeDirectory(current);
            leaf = firstMissing;
            return true;
        }

        private static bool ProbeNowExists(string path, ExternalProbeKind kind)
        {
            try
            {
                return kind == ExternalProbeKind.File
                    ? File.Exists(path)
                    : Directory.Exists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsExistingFile(string path)
        {
            try
            {
                return File.Exists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryNormalizePath(string? path, out string normalized)
        {
            normalized = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            try
            {
                normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
                return true;
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }

        private void DisposeRootWatcher()
        {
            if (_rootWatcher is null)
            {
                return;
            }

            DisposeWatcher(_rootWatcher.Watcher);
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

        private enum ExternalProbeKind
        {
            File,
            Directory,
        }

        private sealed record ExternalProbe(
            string Path,
            ExternalProbeKind Kind,
            string WatchDirectory,
            string? Leaf);

        private sealed class WatcherFailure
        {
            public int Attempts { get; set; }
        }

        private sealed class WatchGroup(string directory)
        {
            public string Directory { get; } = directory;

            public bool AnyChild { get; set; }

            public HashSet<string> Leaves { get; } = new(PathComparer);

            public List<ExternalProbe> MissingProbes { get; } = [];

            public ExternalFilter BuildFilter() =>
                AnyChild ? ExternalFilter.AnyChildFilter : ExternalFilter.ForLeaves(Leaves);
        }

        private sealed class ExternalFilter
        {
            public static readonly ExternalFilter AnyChildFilter = new(anyChild: true, []);

            private ExternalFilter(bool anyChild, IEnumerable<string> leaves)
            {
                AnyChild = anyChild;
                Leaves = new HashSet<string>(leaves, PathComparer);
            }

            public bool AnyChild { get; }

            public HashSet<string> Leaves { get; }

            public static ExternalFilter ForLeaves(IEnumerable<string> leaves) =>
                new(anyChild: false, leaves);

            public bool SameAs(ExternalFilter other) =>
                AnyChild == other.AnyChild &&
                (AnyChild || Leaves.SetEquals(other.Leaves));
        }

        private sealed class ExternalWatcher
        {
            private ExternalFilter _filter;
            private int _invalidated;

            public ExternalWatcher(FileSystemWatcher watcher, ExternalFilter filter)
            {
                Watcher = watcher;
                _filter = filter;
            }

            public FileSystemWatcher Watcher { get; }

            public ExternalFilter Filter => Volatile.Read(ref _filter);

            public bool IsInvalidated => Volatile.Read(ref _invalidated) != 0;

            public void Invalidate() => Volatile.Write(ref _invalidated, 1);

            public void SetFilter(ExternalFilter filter) => Volatile.Write(ref _filter, filter);

            public bool Matches(string? path)
            {
                var filter = Volatile.Read(ref _filter);
                if (filter.AnyChild)
                {
                    return true;
                }

                if (!TryNormalizePath(path, out var normalized))
                {
                    return false;
                }

                try
                {
                    var leaf = Path.GetFileName(normalized);
                    return !string.IsNullOrEmpty(leaf) && filter.Leaves.Contains(leaf);
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        private sealed class RootWatcher
        {
            private int _invalidated;

            public RootWatcher(FileSystemWatcher watcher)
            {
                Watcher = watcher;
            }

            public FileSystemWatcher Watcher { get; }

            public bool IsInvalidated => Volatile.Read(ref _invalidated) != 0;

            public void Invalidate() => Volatile.Write(ref _invalidated, 1);
        }
    }
}
