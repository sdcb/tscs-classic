using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.Watch;

internal static class Program
{
    private const int RetryDelayMs = 150;
    private const int StdOutputHandle = -11;

    public static Task<int> Main(string[] args) => RunAsync(args, "tscs-watch");

    internal static async Task<int> RunAsync(
        string[] args,
        string diagnosticPrefix,
        Action<CompilerOptions>? applyProjectOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(diagnosticPrefix);
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        string? projectArgument = null;
        var maxEvents = -1;
        var debounceMs = 150;
        var idleExitMs = 0;
        var emitEnabled = false;
        var incrementalEnabled = false;
        var incrementalLocalEnabled = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--emit":
                    emitEnabled = true;
                    break;
                case "--incremental":
                    incrementalEnabled = true;
                    break;
                case "--incremental-local":
                    incrementalLocalEnabled = true;
                    break;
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
                        TryReportError(exception, diagnosticPrefix);
                        return 1;
                    }
                default:
                    if (projectArgument is null && !args[i].StartsWith("--", StringComparison.Ordinal))
                    {
                        projectArgument = args[i];
                    }
                    else
                    {
                        TryWriteStderr($"{diagnosticPrefix}: unrecognized argument '{args[i]}'.");
                        return 2;
                    }

                    break;
            }
        }

        if (incrementalEnabled && incrementalLocalEnabled)
        {
            TryWriteStderr($"{diagnosticPrefix}: --incremental and --incremental-local are mutually exclusive.");
            return 2;
        }

        if (emitEnabled && (incrementalEnabled || incrementalLocalEnabled))
        {
            var flag = incrementalLocalEnabled ? "--incremental-local" : "--incremental";
            TryWriteStderr($"{diagnosticPrefix}: {flag} is diagnostics-only and cannot be combined with --emit.");
            return 2;
        }

        incrementalEnabled |= incrementalLocalEnabled;

        projectArgument ??= ".";
        if (!incrementalEnabled)
        {
            return await RunProjectWatchAsync(
                projectArgument,
                emitEnabled,
                diagnosticPrefix,
                applyProjectOptions,
                maxEvents,
                debounceMs,
                idleExitMs).ConfigureAwait(false);
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;

        using var syntaxReuse = new SyntaxReuseSession(applyProjectOptions);
        SemanticIncrementalSession? incrementalSession = null;
        SemanticIncrementalGeneration? incrementalGeneration = null;
        long publishedSnapshots = 0;
        var steadyExitCode = 0;
        ProjectSnapshot? currentSnapshot = null;
        WatchEventQueue? changeEvents = null;
        ProjectWatchers? watchers = null;
        try
        {
            changeEvents = new WatchEventQueue();
            watchers = new ProjectWatchers(changeEvents, diagnosticPrefix);
            var startupDirectory = TryGetStartupWatchDirectory(projectArgument);
            if (startupDirectory is not null)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                watchers.SetRoot(startupDirectory);
            }

            cancellation.Token.ThrowIfCancellationRequested();
            int initialExitCode;
            if (emitEnabled)
            {
                var initialCompilation = await CreateInitialEmitAsync(
                    syntaxReuse,
                    projectArgument,
                    applyProjectOptions,
                    cancellationToken: cancellation.Token).ConfigureAwait(false);
                currentSnapshot = initialCompilation.Snapshot;
                cancellation.Token.ThrowIfCancellationRequested();
                watchers.Reconcile(currentSnapshot);

                var initialEmitOutcome = await WatchEmitter.EmitAsync(
                    currentSnapshot,
                    initialCompilation.Result,
                    watchers.RegisterIgnoredOutputs,
                    cancellation.Token).ConfigureAwait(false);
                watchers.RecheckSnapshot(currentSnapshot);
                var initialResult = PrintCompilationResult(
                    currentSnapshot,
                    initialEmitOutcome.Result,
                    generation: 1,
                    reason: "initial",
                    emitRequested: true,
                    emitOutcome: initialEmitOutcome);
                initialExitCode = CompilerExitCodes.FromResult(
                    initialResult,
                    currentSnapshot.Project.Options,
                    emitRequested: true);
            }
            else if (incrementalEnabled)
            {
                incrementalSession = new SemanticIncrementalSession(
                    enableExperimentalLocalReuse: incrementalLocalEnabled,
                    applyCommandLine: applyProjectOptions);
                var initialUpdate = await WatchIncrementalRunner.CreateAsync(
                    incrementalSession,
                    projectArgument,
                    cancellation.Token,
                    applyCommandLine: applyProjectOptions).ConfigureAwait(false);
                currentSnapshot = initialUpdate.Snapshot;
                cancellation.Token.ThrowIfCancellationRequested();
                watchers.Reconcile(currentSnapshot);
                watchers.RecheckSnapshot(currentSnapshot);
                if (initialUpdate.Generation is not null)
                {
                    incrementalGeneration = initialUpdate.Generation;
                    initialExitCode = PrintIncrementalResult(
                        currentSnapshot,
                        initialUpdate.Generation.Result,
                        generation: 1,
                        reason: "initial",
                        initialUpdate.Generation.Eligible,
                        incrementalLocalEnabled);
                }
                else
                {
                    initialExitCode = PrintIncrementalFullFallback(
                        currentSnapshot,
                        initialUpdate.FullFallback!.Result,
                        generation: 1,
                        reason: "initial",
                        decision: initialUpdate.RecoveryReason + "Fallback",
                        fallbackReason: initialUpdate.RecoveryReason!,
                        detail: initialUpdate.RecoveryDetail,
                        localReuseEnabled: incrementalLocalEnabled);
                    incrementalSession.Dispose();
                    incrementalSession = null;
                }
            }
            else
            {
                var initialCompilation = await CreateInitialDiagnosticsAsync(
                    syntaxReuse,
                    projectArgument,
                    cancellationToken: cancellation.Token).ConfigureAwait(false);
                currentSnapshot = initialCompilation.Snapshot;
                cancellation.Token.ThrowIfCancellationRequested();
                watchers.Reconcile(currentSnapshot);
                watchers.RecheckSnapshot(currentSnapshot);
                var initialResult = PrintCompilationResult(
                    currentSnapshot,
                    initialCompilation.Result,
                    generation: 1,
                    reason: "initial");
                initialExitCode = CompilerExitCodes.FromResult(
                    initialResult,
                    currentSnapshot.Project.Options,
                    emitRequested: false);
            }

            publishedSnapshots = 1;
            steadyExitCode = initialExitCode;

            if (maxEvents == 0)
            {
                PrintStopped(publishedSnapshots);
                return initialExitCode;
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
                        // A native watcher callback can be delayed past the idle timer. Recheck the
                        // queue and the captured snapshot before treating the timeout as quiescence.
                        if (changeEvents.Version == handledVersion &&
                            watchers.SnapshotMatchesDisk(currentSnapshot))
                        {
                            break;
                        }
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
                ProjectSnapshotCompilation? nextCompilation = null;
                WatchIncrementalUpdate? nextIncrementalUpdate = null;
                SemanticIncrementalGeneration? nextIncrementalGeneration = null;
                var resetIncrementalAfterCommit = false;
                int nextExitCode;
                while (true)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    nextCompilation = null;
                    nextIncrementalUpdate = null;
                    nextIncrementalGeneration = null;
                    resetIncrementalAfterCommit = false;
                    try
                    {
                        if (emitEnabled)
                        {
                            nextCompilation = await RefreshEmitAsync(
                                syntaxReuse,
                                currentSnapshot,
                                cancellationToken: cancellation.Token).ConfigureAwait(false);
                        }
                        else if (incrementalEnabled)
                        {
                            if (requiresFullRebuild)
                            {
                                // Watcher overflow/error remains an explicit full-refresh boundary.
                                nextCompilation = await RefreshDiagnosticsAsync(
                                    syntaxReuse,
                                    currentSnapshot,
                                    cancellationToken: cancellation.Token).ConfigureAwait(false);
                                resetIncrementalAfterCommit = true;
                            }
                            else if (incrementalSession is null || incrementalGeneration is null)
                            {
                                incrementalSession = new SemanticIncrementalSession(
                                    enableExperimentalLocalReuse: incrementalLocalEnabled,
                                    applyCommandLine: applyProjectOptions);
                                nextIncrementalUpdate = await WatchIncrementalRunner.CreateAsync(
                                    incrementalSession,
                                    projectArgument,
                                    cancellation.Token,
                                    applyCommandLine: applyProjectOptions).ConfigureAwait(false);
                                nextIncrementalGeneration = nextIncrementalUpdate.Generation;
                            }
                            else
                            {
                                nextIncrementalUpdate = await WatchIncrementalRunner.UpdateAsync(
                                    incrementalSession,
                                    incrementalGeneration,
                                    cancellation.Token).ConfigureAwait(false);
                                nextIncrementalGeneration = nextIncrementalUpdate.Generation;
                            }
                        }
                        else
                        {
                            nextCompilation = await RefreshDiagnosticsAsync(
                                    syntaxReuse,
                                    currentSnapshot,
                                    cancellationToken: cancellation.Token).ConfigureAwait(false);
                        }
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        if (incrementalEnabled && incrementalGeneration is null)
                        {
                            incrementalSession?.Dispose();
                            incrementalSession = null;
                        }

                        await Task.Delay(RetryDelayMs, cancellation.Token).ConfigureAwait(false);
                        continue;
                    }

                    nextSnapshot =
                        nextIncrementalGeneration?.Snapshot ??
                        nextIncrementalUpdate?.Snapshot ??
                        nextCompilation?.Snapshot ??
                        throw new InvalidOperationException("Refresh produced no snapshot.");
                    try
                    {
                        // Only refresh/capture I/O is retryable. Output, formatting, and watcher
                        // failures must terminate rather than re-enter the refresh retry loop.
                        cancellation.Token.ThrowIfCancellationRequested();
                        watchers.Reconcile(nextSnapshot);
                        if (emitEnabled)
                        {
                            var nextEmitOutcome = await WatchEmitter.EmitAsync(
                                nextSnapshot,
                                nextCompilation!.Result,
                                watchers.RegisterIgnoredOutputs,
                                cancellation.Token).ConfigureAwait(false);
                            nextResult = PrintCompilationResult(
                                nextSnapshot,
                                nextEmitOutcome.Result,
                                publishedSnapshots + 1,
                                "change",
                                emitRequested: true,
                                emitOutcome: nextEmitOutcome);
                            nextExitCode = CompilerExitCodes.FromResult(
                                nextResult,
                                nextSnapshot.Project.Options,
                                emitRequested: true);
                        }
                        else if (incrementalEnabled)
                        {
                            if (nextIncrementalGeneration is not null)
                            {
                                nextExitCode = PrintIncrementalResult(
                                    nextSnapshot,
                                    nextIncrementalGeneration.Result,
                                    publishedSnapshots + 1,
                                    "change",
                                    nextIncrementalGeneration.Eligible,
                                    incrementalLocalEnabled);
                            }
                            else if (nextIncrementalUpdate is not null)
                            {
                                nextExitCode = PrintIncrementalFullFallback(
                                    nextSnapshot,
                                    nextIncrementalUpdate.FullFallback!.Result,
                                    publishedSnapshots + 1,
                                    "change",
                                    decision: nextIncrementalUpdate.RecoveryReason + "Fallback",
                                    fallbackReason: nextIncrementalUpdate.RecoveryReason!,
                                    detail: nextIncrementalUpdate.RecoveryDetail,
                                    localReuseEnabled: incrementalLocalEnabled);
                                resetIncrementalAfterCommit = true;
                            }
                            else
                            {
                                nextExitCode = PrintIncrementalFullFallback(
                                    nextSnapshot,
                                    nextCompilation!.Result,
                                    publishedSnapshots + 1,
                                    "change",
                                    decision: "FullRebuild",
                                    fallbackReason: "WatcherFullRebuild",
                                    detail: "watcher overflow or error required a full rebuild",
                                    localReuseEnabled: incrementalLocalEnabled);
                                resetIncrementalAfterCommit = true;
                            }
                        }
                        else
                        {
                            nextResult = PrintCompilationResult(
                                nextSnapshot,
                                nextCompilation!.Result,
                                publishedSnapshots + 1,
                                "change");
                            nextExitCode = CompilerExitCodes.FromResult(
                                nextResult,
                                nextSnapshot.Project.Options,
                                emitRequested: false);
                        }
                    }
                    catch
                    {
                        nextSnapshot.Dispose();
                        nextSnapshot = null;
                        nextResult = null;
                        nextIncrementalGeneration = null;
                        throw;
                    }

                    break;
                }

                var previousSnapshot = currentSnapshot;
                currentSnapshot = nextSnapshot!;
                nextSnapshot = null;
                if (incrementalEnabled)
                {
                    if (resetIncrementalAfterCommit)
                    {
                        var previousIncrementalSnapshot = incrementalGeneration?.Snapshot;
                        incrementalGeneration = null;
                        incrementalSession?.Dispose();
                        incrementalSession = null;
                        if (previousIncrementalSnapshot is not null &&
                            !ReferenceEquals(previousIncrementalSnapshot, previousSnapshot))
                        {
                            previousIncrementalSnapshot.Dispose();
                        }
                    }
                    else if (nextIncrementalGeneration is not null)
                    {
                        incrementalGeneration = nextIncrementalGeneration;
                        nextIncrementalGeneration = null;
                    }
                }

                publishedSnapshots++;
                previousSnapshot.Dispose();
                handledVersion = handled.Version;
                steadyExitCode = nextExitCode;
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
                TryReportError(exception, diagnosticPrefix);
                return 1;
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or FileNotFoundException or
                JsonException or ArgumentException or ObjectDisposedException)
        {
            TryReportError(exception, diagnosticPrefix);
            return 1;
        }
        finally
        {
            watchers?.Dispose();
            changeEvents?.Dispose();
            Console.CancelKeyPress -= handler;
            incrementalSession?.Dispose();
            currentSnapshot?.Dispose();
        }
    }

    /// <summary>
    /// Minimal project-watch entry shared by the official CLI and standalone default/emit modes.
    /// It intentionally does not reference incremental-session types so Native AOT can trim the
    /// standalone-only incremental paths from the released CLI.
    /// </summary>
    internal static async Task<int> RunProjectWatchAsync(
        string projectPath,
        bool emitEnabled,
        string diagnosticPrefix,
        Action<CompilerOptions>? applyProjectOptions = null,
        int maxEvents = -1,
        int debounceMs = 150,
        int idleExitMs = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(diagnosticPrefix);
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;

        using var syntaxReuse = new SyntaxReuseSession(applyProjectOptions);
        long publishedSnapshots = 0;
        var steadyExitCode = 0;
        ProjectSnapshot? currentSnapshot = null;
        WatchEventQueue? changeEvents = null;
        ProjectWatchers? watchers = null;
        try
        {
            changeEvents = new WatchEventQueue();
            watchers = new ProjectWatchers(changeEvents, diagnosticPrefix);
            var startupDirectory = TryGetStartupWatchDirectory(projectPath);
            if (startupDirectory is not null)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                watchers.SetRoot(startupDirectory);
            }

            cancellation.Token.ThrowIfCancellationRequested();
            int initialExitCode;
            if (emitEnabled)
            {
                var initialCompilation = await CreateInitialEmitAsync(
                    syntaxReuse,
                    projectPath,
                    applyProjectOptions,
                    cancellationToken: cancellation.Token).ConfigureAwait(false);
                currentSnapshot = initialCompilation.Snapshot;
                cancellation.Token.ThrowIfCancellationRequested();
                watchers.Reconcile(currentSnapshot);
                var initialEmitOutcome = await WatchEmitter.EmitAsync(
                    currentSnapshot,
                    initialCompilation.Result,
                    watchers.RegisterIgnoredOutputs,
                    cancellation.Token).ConfigureAwait(false);
                watchers.RecheckSnapshot(currentSnapshot);
                var initialResult = PrintCompilationResult(
                    currentSnapshot,
                    initialEmitOutcome.Result,
                    generation: 1,
                    reason: "initial",
                    emitRequested: true,
                    emitOutcome: initialEmitOutcome);
                initialExitCode = CompilerExitCodes.FromResult(
                    initialResult,
                    currentSnapshot.Project.Options,
                    emitRequested: true);
            }
            else
            {
                var initialCompilation = await CreateInitialDiagnosticsAsync(
                    syntaxReuse,
                    projectPath,
                    cancellationToken: cancellation.Token).ConfigureAwait(false);
                currentSnapshot = initialCompilation.Snapshot;
                cancellation.Token.ThrowIfCancellationRequested();
                watchers.Reconcile(currentSnapshot);
                watchers.RecheckSnapshot(currentSnapshot);
                var initialResult = PrintCompilationResult(
                    currentSnapshot,
                    initialCompilation.Result,
                    generation: 1,
                    reason: "initial");
                initialExitCode = CompilerExitCodes.FromResult(
                    initialResult,
                    currentSnapshot.Project.Options,
                    emitRequested: false);
            }

            publishedSnapshots = 1;
            steadyExitCode = initialExitCode;
            if (maxEvents == 0)
            {
                PrintStopped(publishedSnapshots);
                return initialExitCode;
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
                        // A native watcher callback can be delayed past the idle timer. Recheck the
                        // queue and the captured snapshot before treating the timeout as quiescence.
                        if (changeEvents.Version == handledVersion &&
                            watchers.SnapshotMatchesDisk(currentSnapshot))
                        {
                            break;
                        }
                    }

                    if (debounceMs > 0)
                    {
                        await Task.Delay(debounceMs, cancellation.Token).ConfigureAwait(false);
                    }
                }

                var handled = changeEvents.MarkHandled();
                ProjectSnapshot? nextSnapshot = null;
                CompilationResult? nextResult = null;
                ProjectSnapshotCompilation? nextCompilation = null;
                int nextExitCode;
                while (true)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    nextCompilation = null;
                    try
                    {
                        nextCompilation = emitEnabled
                            ? await RefreshEmitAsync(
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
                        if (emitEnabled)
                        {
                            var nextEmitOutcome = await WatchEmitter.EmitAsync(
                                nextSnapshot,
                                nextCompilation.Result,
                                watchers.RegisterIgnoredOutputs,
                                cancellation.Token).ConfigureAwait(false);
                            nextResult = PrintCompilationResult(
                                nextSnapshot,
                                nextEmitOutcome.Result,
                                publishedSnapshots + 1,
                                "change",
                                emitRequested: true,
                                emitOutcome: nextEmitOutcome);
                            nextExitCode = CompilerExitCodes.FromResult(
                                nextResult,
                                nextSnapshot.Project.Options,
                                emitRequested: true);
                        }
                        else
                        {
                            nextResult = PrintCompilationResult(
                                nextSnapshot,
                                nextCompilation.Result,
                                publishedSnapshots + 1,
                                "change");
                            nextExitCode = CompilerExitCodes.FromResult(
                                nextResult,
                                nextSnapshot.Project.Options,
                                emitRequested: false);
                        }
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
                steadyExitCode = nextExitCode;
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
                TryReportError(exception, diagnosticPrefix);
                return 1;
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or FileNotFoundException or
                JsonException or ArgumentException or ObjectDisposedException)
        {
            TryReportError(exception, diagnosticPrefix);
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

    private static async Task<ProjectSnapshotCompilation> CreateInitialEmitAsync(
        SyntaxReuseSession syntaxReuse,
        string projectPath,
        Action<CompilerOptions>? applyProjectOptions,
        CancellationToken cancellationToken)
    {
        ProjectSnapshot? snapshot = null;
        try
        {
            using var generation = syntaxReuse.Cache.BeginGeneration();
            using var cacheScope = CompilationFileSystem.UseSyntaxCache(syntaxReuse.Cache);
            snapshot = await ProjectSnapshot.CreateAsync(
                projectPath,
                overlay: null,
                cancellationToken: cancellationToken,
                applyCommandLine: applyProjectOptions).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new ProjectSnapshotCompilation(
                snapshot,
                await syntaxReuse.CompileAsync(
                    snapshot,
                    emit: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false));
        }
        catch
        {
            snapshot?.Dispose();
            throw;
        }
    }

    private static async Task<ProjectSnapshotCompilation> RefreshEmitAsync(
        SyntaxReuseSession syntaxReuse,
        ProjectSnapshot currentSnapshot,
        CancellationToken cancellationToken)
    {
        ProjectSnapshot? snapshot = null;
        try
        {
            using var generation = syntaxReuse.Cache.BeginGeneration();
            using var cacheScope = CompilationFileSystem.UseSyntaxCache(syntaxReuse.Cache);
            snapshot = await currentSnapshot.RefreshAsync(
                cancellationToken: cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new ProjectSnapshotCompilation(
                snapshot,
                await syntaxReuse.CompileAsync(
                    snapshot,
                    emit: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false));
        }
        catch
        {
            snapshot?.Dispose();
            throw;
        }
    }

    private static CompilationResult PrintCompilationResult(
        ProjectSnapshot snapshot,
        CompilationResult result,
        long generation,
        string reason,
        bool emitRequested = false,
        WatchEmitOutcome? emitOutcome = null)
    {
        var exitCode = CompilerExitCodes.FromResult(result, snapshot.Project.Options, emitRequested);
        var sources = result.Files.ToDictionary(static file => file.Source.FilePath, static file => file.Source, PathComparer);
        var diagnosticCount = result.Diagnostics.Count();
        var header = $"=== snapshot {generation} reason={reason} exit={exitCode} diagnostics={diagnosticCount}";
        if (emitOutcome is not null)
        {
            header += $" emit=planned:{emitOutcome.PlannedCount},written:{emitOutcome.WrittenCount},unchanged:{emitOutcome.UnchangedCount}";
        }

        PrintDiagnosticBlock(
            snapshot,
            result.Diagnostics,
            sources,
            header + " ===",
            exitCode);
        return result;
    }

    private static int PrintIncrementalResult(
        ProjectSnapshot snapshot,
        SemanticIncrementalCompilationResult result,
        long generation,
        string reason,
        bool eligible,
        bool localReuseEnabled)
    {
        var sources = result.Files.ToDictionary(
            static file => file.FilePath,
            static file => file.Source,
            PathComparer);
        var header = $"=== snapshot {generation} reason={reason} exit={result.ExitCode} diagnostics={result.FullDiagnostics.Count} {FormatIncrementalStats(result.Stats, eligible, localReuseEnabled)} ===";
        return PrintDiagnosticBlock(
            snapshot,
            result.FullDiagnostics,
            sources,
            header,
            result.ExitCode);
    }

    private static int PrintIncrementalFullFallback(
        ProjectSnapshot snapshot,
        CompilationResult result,
        long generation,
        string reason,
        string decision,
        string fallbackReason,
        string? detail,
        bool localReuseEnabled = false)
    {
        var diagnostics = result.Diagnostics.ToArray();
        var exitCode = CompilerExitCodes.FromResult(result, snapshot.Project.Options, emitRequested: false);
        var sources = result.Files.ToDictionary(static file => file.Source.FilePath, static file => file.Source, PathComparer);
        var fileCount = result.Files.Count;
        var localReuse = localReuseEnabled
            ? ",localReuse=experimental-enabled,localReuseApplied=false"
            : string.Empty;
        var telemetry =
            $"incremental:decision={decision},eligible=false,modules={fileCount},parsed={fileCount}," +
            $"checked={fileCount},skipped=0,entries={fileCount},observed=false{localReuse}," +
            $"activeComponents=0,skippedComponents=0,cyclic=0," +
            $"fallbacks={fallbackReason}:1,planFallbacks=none,detail={FormatIncrementalDetail(detail)}";
        var header = $"=== snapshot {generation} reason={reason} exit={exitCode} diagnostics={diagnostics.Length} {telemetry} ===";
        return PrintDiagnosticBlock(snapshot, diagnostics, sources, header, exitCode);
    }

    private static int PrintDiagnosticBlock(
        ProjectSnapshot snapshot,
        IEnumerable<Diagnostic> diagnostics,
        IReadOnlyDictionary<string, SourceText> sources,
        string header,
        int exitCode)
    {
        var ordered = diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ToArray();
        var lines = new List<string>(ordered.Length + 1) { header };
        foreach (var diagnostic in ordered)
        {
            lines.Add(FormatDiagnostic(diagnostic, snapshot, sources));
        }

        WriteStdout(string.Join(Environment.NewLine, lines) + Environment.NewLine);
        return exitCode;
    }

    private static string FormatIncrementalStats(
        SemanticIncrementalStats stats,
        bool eligible,
        bool localReuseEnabled)
    {
        var fallbackReasons = stats.FallbackReasons.Count == 0
            ? "none"
            : string.Join("+", stats.FallbackReasons.Select(static item => $"{item.Reason}:{item.Count}"));
        var planFallbackReasons = stats.PlanFallbackReasons.Count == 0
            ? "none"
            : string.Join("+", stats.PlanFallbackReasons.Select(static item => $"{item.Reason}:{item.Count}"));
        var localReuse = localReuseEnabled
            ? $",localReuse=experimental-enabled,localReuseApplied={stats.LocalReuseApplied.ToString().ToLowerInvariant()}"
            : string.Empty;
        return
            $"incremental:decision={stats.Decision},eligible={eligible.ToString().ToLowerInvariant()}," +
            $"modules={stats.ModuleCount},parsed={stats.ParsedFileCount},checked={stats.CheckedFileCount}," +
            $"skipped={stats.SkippedFileCount},entries={stats.SemanticCheckEntryCount}," +
            $"observed={stats.SemanticCheckEntriesObserved.ToString().ToLowerInvariant()}{localReuse}," +
            $"activeComponents={stats.ActiveComponentCount},skippedComponents={stats.SkippedComponentCount}," +
            $"cyclic={stats.CyclicActiveComponentCount},fallbacks={fallbackReasons}," +
            $"planFallbacks={planFallbackReasons},detail={FormatIncrementalDetail(stats.FallbackDetail)}";
    }

    private static string FormatIncrementalDetail(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return "none";
        }

        var normalized = string.Join(
            " ",
            detail.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length <= 180 ? normalized : normalized[..180] + "...";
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

    private static void TryReportError(Exception exception, string diagnosticPrefix) =>
        TryWriteStderr($"{diagnosticPrefix}: {exception.Message}");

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
            "TypeScriptCS watch: full ProjectSnapshot diagnostics by default, with opt-in incremental diagnostics and emit.",
            "Usage: tscs-watch <project-or-tsconfig> [--emit | --incremental | --incremental-local] [--events N] [--debounce-ms N]",
            "  --emit         opt in to safe incremental emit (default is diagnostics-only)",
            "                 unchanged outputs are not rewritten; stale/removed outputs are retained",
            "  --incremental  opt in to SemanticIncrementalSession diagnostics; unchanged independent",
            "                 modules are skipped; cannot be combined with --emit (diagnostics-only)",
            "  --incremental-local  opt in to experimental local semantic reuse; still checks",
            "                 changed modules and stable exports; diagnostics-only",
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
                // Check the version and release the waiter under the same lock so a concurrent
                // Enqueue either wakes this wait or remains visible to the caller.
                lock (_gate)
                {
                    if (ReferenceEquals(_waiter, waiter))
                    {
                        _waiter = null;
                    }

                    return _version != handledVersion;
                }
            }
            catch
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_waiter, waiter))
                    {
                        _waiter = null;
                    }
                }

                throw;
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
        private readonly string _diagnosticPrefix;
        private readonly OutputPathFilter _ignoredOutputPaths = new();
        private readonly object _externalWatchersGate = new();
        private readonly Dictionary<string, ExternalWatcher> _externalWatchers = new(PathComparer);
        private readonly Dictionary<string, WatcherFailure> _watcherFailures = new(PathComparer);
        private readonly CancellationTokenSource _watcherRetryCancellation = new();
        private RootWatcher? _rootWatcher;
        private string? _rootDirectory;
        private bool _disposed;

        public ProjectWatchers(WatchEventQueue events)
            : this(events, "tscs-watch")
        {
        }

        public ProjectWatchers(WatchEventQueue events, string diagnosticPrefix)
        {
            _events = events;
            _diagnosticPrefix = diagnosticPrefix;
        }

        public void RegisterIgnoredOutputs(
            IReadOnlyList<string> filePaths,
            IReadOnlyList<string> directoryPaths) =>
            _ignoredOutputPaths.Add(filePaths, directoryPaths);

        public bool SetRoot(string directory)
        {
            if (_disposed)
            {
                return false;
            }

            var normalized = NormalizeDirectory(directory);
            if (_rootWatcher is not null && !_rootWatcher.IsInvalidated &&
                PathComparer.Equals(_rootDirectory, normalized))
            {
                return false;
            }

            var watcher = CreateRootWatcher(normalized);
            DisposeRootWatcher();
            _rootWatcher = watcher;
            _rootDirectory = normalized;
            return true;
        }

        public void Reconcile(ProjectSnapshot snapshot)
        {
            if (_disposed)
            {
                return;
            }

            // Output ownership belongs to the current generation only. A configuration or
            // include/exclude change can turn a previously emitted artifact into a project
            // input; retaining old paths here would silently swallow later edits to that input.
            // The emitter registers this generation's candidates again before any physical
            // write, so self-trigger suppression remains intact.
            _ignoredOutputPaths.Reset();
            var root = NormalizeDirectory(snapshot.ProjectDirectory);
            var rootCoverageChanged = SetRoot(root);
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

            RebuildExternalWatchers(groups, snapshot, root, rootCoverageChanged);
        }

        public void RecheckSnapshot(ProjectSnapshot snapshot)
        {
            // Close the snapshot-publication -> watcher-readiness window, including a root
            // watcher rebuild after invalidation, before the host begins waiting for events.
            if (!_disposed && !SnapshotMatchesDisk(snapshot))
            {
                _events.Enqueue();
            }
        }

        public bool SnapshotMatchesDisk(ProjectSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            if (_disposed)
            {
                return false;
            }

            var root = NormalizeDirectory(snapshot.ProjectDirectory);
            // Own emitted artifacts are not input changes. Filter them only when owned output
            // directories contain no other entries, so overlap sources remain visible while
            // this generation's output files/directories cannot manufacture a false refresh.
            return ObservationStillMatches(
                snapshot,
                root,
                includeRoot: true,
                _ignoredOutputPaths.Ignores);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DisposeRootWatcher();
            ExternalWatcher[] externalWatchers;
            lock (_externalWatchersGate)
            {
                externalWatchers = _externalWatchers.Values.ToArray();
                _externalWatchers.Clear();
            }

            foreach (var watcher in externalWatchers)
            {
                DisposeWatcher(watcher.Watcher);
            }

            _watcherFailures.Clear();
            _watcherRetryCancellation.Cancel();
            _watcherRetryCancellation.Dispose();
        }

        private void RebuildExternalWatchers(
            Dictionary<string, WatchGroup> groups,
            ProjectSnapshot snapshot,
            string root,
            bool rootCoverageChanged)
        {
            var desired = groups.Values
                .OrderBy(static group => group.Directory, StringComparer.Ordinal)
                .ToArray();
            var desiredDirectories = new HashSet<string>(
                desired.Select(static group => group.Directory),
                PathComparer);
            var coverageChanged = rootCoverageChanged;
            // Install/update all new coverage before releasing old watchers, minimizing gaps.
            foreach (var group in desired)
            {
                var filter = group.BuildFilter();
                ExternalWatcher? existing = null;
                ExternalWatcher? invalidated = null;
                lock (_externalWatchersGate)
                {
                    if (_externalWatchers.TryGetValue(group.Directory, out var candidate))
                    {
                        if (candidate.IsInvalidated)
                        {
                            _externalWatchers.Remove(group.Directory);
                            invalidated = candidate;
                        }
                        else
                        {
                            existing = candidate;
                        }
                    }
                }

                if (invalidated is not null)
                {
                    DisposeWatcher(invalidated.Watcher);
                }

                if (existing is not null)
                {
                    if (!existing.Filter.SameAs(filter))
                    {
                        existing.SetFilter(filter);
                        coverageChanged = true;
                    }

                    _watcherFailures.Remove(group.Directory);
                    continue;
                }

                try
                {
                    var created = CreateExternalWatcher(group.Directory, filter);
                    lock (_externalWatchersGate)
                    {
                        _externalWatchers[group.Directory] = created;
                    }

                    _watcherFailures.Remove(group.Directory);
                    coverageChanged = true;
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    RecordWatcherFailure(group.Directory, exception);
                }
            }

            var obsoleteWatchers = new List<ExternalWatcher>();
            lock (_externalWatchersGate)
            {
                foreach (var directory in _externalWatchers.Keys.ToArray())
                {
                    if (desiredDirectories.Contains(directory))
                    {
                        continue;
                    }

                    obsoleteWatchers.Add(_externalWatchers[directory]);
                    _externalWatchers.Remove(directory);
                }
            }

            foreach (var watcher in obsoleteWatchers)
            {
                DisposeWatcher(watcher.Watcher);
            }

            foreach (var directory in _watcherFailures.Keys.ToArray())
            {
                if (!desiredDirectories.Contains(directory))
                {
                    _watcherFailures.Remove(directory);
                }
            }

            // Close capture -> watcher-installation races. Re-resolve every negative probe (an
            // intermediate missing directory may have appeared) and re-check the affected
            // observation surface whenever root or external watcher coverage changed.
            var needsRaceRefresh = MissingProbesMoved(desired) ||
                                   (coverageChanged && !ObservationStillMatches(
                                       snapshot,
                                       root,
                                       includeRoot: rootCoverageChanged,
                                       _ignoredOutputPaths.Ignores));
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

        private void WriteWatcherError(string message)
        {
            try
            {
                Console.Error.WriteLine($"{_diagnosticPrefix}: {message}");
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

        private static bool ObservationStillMatches(
            ProjectSnapshot snapshot,
            string root,
            bool includeRoot,
            Func<string, bool> ignoresPath)
        {
            var outputDirectoryState = new Dictionary<string, bool>(PathComparer);
            foreach (var query in snapshot.Observation.Queries)
            {
                if (!TryNormalizePath(query.Path, out var normalized) ||
                    (!includeRoot && IsSameOrDescendant(normalized, root)))
                {
                    continue;
                }

                if (ignoresPath(normalized))
                {
                    if (!IsQuiescentOwnedOutput(normalized, ignoresPath, outputDirectoryState))
                    {
                        return false;
                    }

                    continue;
                }

                if (!QueryNowMatches(query, ignoresPath, outputDirectoryState))
                {
                    return false;
                }
            }

            foreach (var file in snapshot.Files.Values)
            {
                if (file.IsOverlay ||
                    !TryNormalizePath(file.Path, out var normalized) ||
                    (!includeRoot && IsSameOrDescendant(normalized, root)))
                {
                    continue;
                }

                if (!FileNowMatches(file))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool QueryNowMatches(
            SnapshotQueryObservation query,
            Func<string, bool> ignoresPath,
            Dictionary<string, bool> outputDirectoryState)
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

                        if (!Directory.Exists(query.Path))
                        {
                            return false;
                        }

                        var files = CollectUnignoredEntries(
                            query.Path,
                            enumerateDirectories: false,
                            ignoresPath,
                            outputDirectoryState);
                        return files is not null &&
                               files.SequenceEqual(
                                   query.Entries.Where(path => !ignoresPath(path)),
                                   StringComparer.Ordinal);
                    case SnapshotQueryKind.EnumerateDirectories:
                        if (!query.Succeeded)
                        {
                            return !IsMissingError(query.ErrorType) || !Directory.Exists(query.Path);
                        }

                        if (!Directory.Exists(query.Path))
                        {
                            return false;
                        }

                        var directories = CollectUnignoredEntries(
                            query.Path,
                            enumerateDirectories: true,
                            ignoresPath,
                            outputDirectoryState);
                        return directories is not null &&
                               directories.SequenceEqual(
                                   query.Entries.Where(path => !ignoresPath(path)),
                                   StringComparer.Ordinal);
                    default:
                        return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static List<string>? CollectUnignoredEntries(
            string directory,
            bool enumerateDirectories,
            Func<string, bool> ignoresPath,
            Dictionary<string, bool> outputDirectoryState)
        {
            IEnumerable<string> live = enumerateDirectories
                ? Directory.EnumerateDirectories(directory)
                : Directory.EnumerateFiles(directory);
            var entries = new List<string>();
            foreach (var candidate in live)
            {
                if (!TryNormalizePath(candidate, out var normalized))
                {
                    return null;
                }

                if (ignoresPath(normalized))
                {
                    // An owned output directory is ignored only while it contains nothing
                    // except this generation's emitted artifacts. Any other descendant is a
                    // real filesystem change and must not be hidden by output suppression.
                    if (!IsQuiescentOwnedOutput(normalized, ignoresPath, outputDirectoryState))
                    {
                        return null;
                    }

                    continue;
                }

                entries.Add(normalized);
            }

            entries.Sort(StringComparer.Ordinal);
            return entries;
        }

        private static bool IsQuiescentOwnedOutput(
            string path,
            Func<string, bool> ignoresPath,
            Dictionary<string, bool> outputDirectoryState)
        {
            if (!TryNormalizePath(path, out var normalized))
            {
                return false;
            }

            if (outputDirectoryState.TryGetValue(normalized, out var cached))
            {
                return cached;
            }

            if (!ignoresPath(normalized))
            {
                outputDirectoryState[normalized] = false;
                return false;
            }

            if (!Directory.Exists(normalized))
            {
                outputDirectoryState[normalized] = true;
                return true;
            }

            var pending = new Stack<string>();
            var visitedDirectories = new HashSet<string>(PathComparer) { normalized };
            pending.Push(normalized);
            try
            {
                var quiescent = true;
                while (pending.Count > 0)
                {
                    var directory = pending.Pop();
                    foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
                    {
                        if (!TryNormalizePath(entry, out var entryPath) || !ignoresPath(entryPath))
                        {
                            quiescent = false;
                            break;
                        }

                        if (Directory.Exists(entryPath))
                        {
                            if ((File.GetAttributes(entryPath) & FileAttributes.ReparsePoint) != 0 ||
                                !visitedDirectories.Add(entryPath))
                            {
                                quiescent = false;
                                break;
                            }

                            pending.Push(entryPath);
                        }
                    }

                    if (!quiescent)
                    {
                        break;
                    }
                }

                outputDirectoryState[normalized] = quiescent;
                return quiescent;
            }
            catch (Exception)
            {
                outputDirectoryState[normalized] = false;
                return false;
            }
        }

        private static bool FileNowMatches(ProjectSnapshotFile file)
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
                    AddDirectoryIdentitySubscription(groups, normalizedParent, root);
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
            AddDirectoryIdentitySubscription(groups, watchDirectory, root);
            if (anyChild)
            {
                group.AnyChild = true;
            }
            else if (!string.IsNullOrEmpty(leaf))
            {
                group.Leaves.Add(leaf);
            }
        }

        private static void AddDirectoryIdentitySubscription(
            Dictionary<string, WatchGroup> groups,
            string directory,
            string root)
        {
            // A FileSystemWatcher only reports its children reliably. If the external watched
            // directory itself is renamed or replaced, leaf filters reject the self event and the
            // retired handle cannot observe the replacement. Watch its parent identity as well so
            // positive external files (notably extended tsconfigs) re-resolve to missing probes.
            var parent = Path.GetDirectoryName(directory);
            if (string.IsNullOrEmpty(parent) ||
                !TryNormalizePath(parent, out var normalizedParent) ||
                PathComparer.Equals(normalizedParent, directory) ||
                IsSameOrDescendant(normalizedParent, root))
            {
                return;
            }

            var name = Path.GetFileName(directory);
            if (!string.IsNullOrEmpty(name))
            {
                GetOrAddGroup(groups, normalizedParent).Leaves.Add(name);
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
                    if (IsExistingFile(eventArgs.FullPath) && !_ignoredOutputPaths.Ignores(eventArgs.FullPath))
                    {
                        _events.Enqueue();
                    }
                };
                watcher.Created += (_, eventArgs) =>
                {
                    if (!_ignoredOutputPaths.Ignores(eventArgs.FullPath))
                    {
                        _events.Enqueue();
                    }
                };
                watcher.Deleted += (_, eventArgs) =>
                {
                    if (!_ignoredOutputPaths.Ignores(eventArgs.FullPath))
                    {
                        _events.Enqueue();
                    }
                };
                watcher.Renamed += (_, eventArgs) =>
                {
                    if (!_ignoredOutputPaths.Ignores(eventArgs.FullPath) ||
                        !_ignoredOutputPaths.Ignores(eventArgs.OldFullPath))
                    {
                        _events.Enqueue();
                    }
                };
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
                    if (IsExistingFile(eventArgs.FullPath) &&
                        external.Matches(eventArgs.FullPath) &&
                        !_ignoredOutputPaths.Ignores(eventArgs.FullPath))
                    {
                        _events.Enqueue();
                    }
                };
                watcher.Created += (_, eventArgs) =>
                {
                    if (external.Matches(eventArgs.FullPath) &&
                        !_ignoredOutputPaths.Ignores(eventArgs.FullPath))
                    {
                        InvalidateExternalWatchersAtPath(eventArgs.FullPath);
                        _events.Enqueue();
                    }
                };
                watcher.Deleted += (_, eventArgs) =>
                {
                    if (external.Matches(eventArgs.FullPath) &&
                        !_ignoredOutputPaths.Ignores(eventArgs.FullPath))
                    {
                        InvalidateExternalWatchersAtPath(eventArgs.FullPath);
                        _events.Enqueue();
                    }
                };
                watcher.Renamed += (_, eventArgs) =>
                {
                    if ((external.Matches(eventArgs.FullPath) &&
                         !_ignoredOutputPaths.Ignores(eventArgs.FullPath)) ||
                        (external.Matches(eventArgs.OldFullPath) &&
                         !_ignoredOutputPaths.Ignores(eventArgs.OldFullPath)))
                    {
                        InvalidateExternalWatchersAtPath(eventArgs.FullPath);
                        InvalidateExternalWatchersAtPath(eventArgs.OldFullPath);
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

        private void InvalidateExternalWatchersAtPath(string? path)
        {
            if (!TryNormalizePath(path, out var normalized))
            {
                return;
            }

            lock (_externalWatchersGate)
            {
                if (_externalWatchers.TryGetValue(normalized, out var watcher))
                {
                    watcher.Invalidate();
                }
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

        private sealed class OutputPathFilter
        {
            private readonly object _gate = new();
            private readonly HashSet<string> _filePaths = new(PathComparer);
            private readonly HashSet<string> _directoryPaths = new(PathComparer);

            public void Reset()
            {
                lock (_gate)
                {
                    _filePaths.Clear();
                    _directoryPaths.Clear();
                }
            }

            public void Add(IReadOnlyList<string> filePaths, IReadOnlyList<string> directoryPaths)
            {
                lock (_gate)
                {
                    foreach (var path in filePaths)
                    {
                        if (TryNormalizePath(path, out var normalized))
                        {
                            _filePaths.Add(normalized);
                        }
                    }

                    foreach (var path in directoryPaths)
                    {
                        if (TryNormalizePath(path, out var normalized))
                        {
                            _directoryPaths.Add(normalized);
                        }
                    }
                }
            }

            public bool Ignores(string? path)
            {
                if (!TryNormalizePath(path, out var normalized))
                {
                    return false;
                }

                lock (_gate)
                {
                    // Only suppress the exact output file or the exact directory creation event.
                    // Output directories may overlap include globs (for example when exclude is
                    // explicit []), so descendants such as newly created .ts sources must remain
                    // observable to the watcher.
                    return _filePaths.Contains(normalized) || _directoryPaths.Contains(normalized);
                }
            }
        }
    }
}
