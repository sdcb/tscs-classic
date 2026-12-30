using TypeScriptCS.Session;
using TypeScriptCS.Project;

namespace TypeScriptCS.Watch;

internal sealed record WatchIncrementalUpdate(
    SemanticIncrementalGeneration? Generation,
    ProjectSnapshotCompilation? FullFallback,
    string? RecoveryReason,
    string? RecoveryDetail)
{
    internal ProjectSnapshot Snapshot =>
        Generation?.Snapshot ??
        FullFallback?.Snapshot ??
        throw new InvalidOperationException("Incremental update returned neither a generation nor a fallback compilation.");
}

/// <summary>
/// Executes one explicit Watch incremental diagnostics step against the real
/// <see cref="SemanticIncrementalSession"/>. Disk refresh is requested for every update so the
/// session compares the current physical project inputs. If the session cancels (without Watch
/// shutdown) or throws, this host falls back to a fresh full diagnostics snapshot so the caller
/// can publish a complete result and reset its session chain.
/// </summary>
internal static class WatchIncrementalRunner
{
    internal static async Task<WatchIncrementalUpdate> CreateAsync(
        SemanticIncrementalSession session,
        string projectPath,
        CancellationToken cancellationToken,
        CancellationToken sessionCancellationToken = default,
        Action<CompilerOptions>? applyCommandLine = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(projectPath);
        var operationToken = sessionCancellationToken.CanBeCanceled
            ? sessionCancellationToken
            : cancellationToken;
        try
        {
            var generation = await session.CreateForDiagnosticsAsync(
                projectPath,
                cancellationToken: operationToken).ConfigureAwait(false);
            return new WatchIncrementalUpdate(generation, FullFallback: null, RecoveryReason: null, RecoveryDetail: null);
        }
        catch (OperationCanceledException exception) when (IsRecoverable(exception, cancellationToken))
        {
            var fallback = await ProjectSnapshot.CreateForDiagnosticsAsync(
                projectPath,
                overlay: null,
                cancellationToken: cancellationToken,
                checkpointObserver: null,
                applyCommandLine: applyCommandLine).ConfigureAwait(false);
            return new WatchIncrementalUpdate(
                Generation: null,
                fallback,
                RecoveryReason: "Cancelled",
                RecoveryDetail: exception.GetType().Name + ": session operation canceled");
        }
        catch (Exception exception) when (IsRecoverable(exception, cancellationToken))
        {
            var fallback = await ProjectSnapshot.CreateForDiagnosticsAsync(
                projectPath,
                overlay: null,
                cancellationToken: cancellationToken,
                checkpointObserver: null,
                applyCommandLine: applyCommandLine).ConfigureAwait(false);
            return new WatchIncrementalUpdate(
                Generation: null,
                fallback,
                RecoveryReason: "Exception",
                RecoveryDetail: Describe(exception));
        }
    }

    internal static async Task<WatchIncrementalUpdate> UpdateAsync(
        SemanticIncrementalSession session,
        SemanticIncrementalGeneration previous,
        CancellationToken cancellationToken,
        Action<CompilationCheckpoint>? checkpointObserver = null,
        CancellationToken sessionCancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(previous);
        var operationToken = sessionCancellationToken.CanBeCanceled
            ? sessionCancellationToken
            : cancellationToken;
        try
        {
            var generation = await session.UpdateForDiagnosticsAsync(
                previous,
                overlay: null,
                cancellationToken: operationToken,
                checkpointObserver: checkpointObserver,
                refreshFromDisk: true).ConfigureAwait(false);
            return new WatchIncrementalUpdate(generation, FullFallback: null, RecoveryReason: null, RecoveryDetail: null);
        }
        catch (OperationCanceledException exception) when (IsRecoverable(exception, cancellationToken))
        {
            var fallback = await RefreshFallbackAsync(previous, cancellationToken).ConfigureAwait(false);
            return new WatchIncrementalUpdate(
                Generation: null,
                fallback,
                RecoveryReason: "Cancelled",
                RecoveryDetail: exception.GetType().Name + ": session operation canceled");
        }
        catch (Exception exception) when (IsRecoverable(exception, cancellationToken))
        {
            var fallback = await RefreshFallbackAsync(previous, cancellationToken).ConfigureAwait(false);
            return new WatchIncrementalUpdate(
                Generation: null,
                fallback,
                RecoveryReason: "Exception",
                RecoveryDetail: Describe(exception));
        }
    }

    private static Task<ProjectSnapshotCompilation> RefreshFallbackAsync(
        SemanticIncrementalGeneration previous,
        CancellationToken cancellationToken) =>
        previous.Snapshot.RefreshForDiagnosticsAsync(
            overlay: null,
            cancellationToken: cancellationToken);

    private static bool IsRecoverable(Exception exception, CancellationToken shutdownToken) =>
        !shutdownToken.IsCancellationRequested &&
        exception is not OutOfMemoryException and not AccessViolationException;

    private static string Describe(Exception exception)
    {
        var message = (exception.Message ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        return string.IsNullOrEmpty(message)
            ? exception.GetType().Name
            : exception.GetType().Name + ": " + message;
    }
}
