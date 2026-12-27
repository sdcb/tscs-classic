using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.Watch;

internal static class Program
{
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
                case "--events" when i + 1 < args.Length && int.TryParse(args[++i], out var events) && events >= 0:
                    maxEvents = events;
                    break;
                case "--debounce-ms" when i + 1 < args.Length && int.TryParse(args[++i], out var debounce) && debounce >= 0:
                    debounceMs = debounce;
                    break;
                case "--idle-exit-ms" when i + 1 < args.Length && int.TryParse(args[++i], out var idle) && idle > 0:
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

        ProjectSnapshot snapshot;
        try
        {
            snapshot = await ProjectSnapshot.CreateAsync(projectArgument, cancellationToken: cancellation.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FileNotFoundException or JsonException or ArgumentException)
        {
            Console.Error.WriteLine($"tscs-watch: {exception.Message}");
            Console.CancelKeyPress -= handler;
            return 1;
        }

        var currentSnapshot = snapshot;
        try
        {
            var generation = 1L;
            var result = await CompileAndPrintAsync(currentSnapshot, generation, "initial", cancellation.Token).ConfigureAwait(false);
            if (maxEvents == 0)
            {
                PrintStopped(generation);
                Console.CancelKeyPress -= handler;
                return CompilerExitCodes.FromResult(result, currentSnapshot.Project.Options, emitRequested: false);
            }

            var changes = new ConcurrentQueue<string>();
            using var signal = new SemaphoreSlim(0);
            using var watcher = new FileSystemWatcher(currentSnapshot.ProjectDirectory)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                InternalBufferSize = 64 * 1024,
            };
            void Enqueue(string reason)
            {
                changes.Enqueue(reason);
                try
                {
                    signal.Release();
                }
                catch (SemaphoreFullException)
                {
                }
            }

            watcher.Changed += (_, e) => Enqueue($"changed:{e.FullPath}");
            watcher.Created += (_, e) => Enqueue($"created:{e.FullPath}");
            watcher.Deleted += (_, e) => Enqueue($"deleted:{e.FullPath}");
            watcher.Renamed += (_, e) => Enqueue($"renamed:{e.OldFullPath}->{e.FullPath}");
            watcher.Error += (_, _) => Enqueue("overflow");
            watcher.EnableRaisingEvents = true;

            var processed = 0;
            var exitCode = 0;
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    if (idleExitMs > 0)
                    {
                        if (!await signal.WaitAsync(idleExitMs, cancellation.Token).ConfigureAwait(false))
                        {
                            break;
                        }
                    }
                    else
                    {
                        await signal.WaitAsync(cancellation.Token).ConfigureAwait(false);
                    }

                    if (debounceMs > 0)
                    {
                        await Task.Delay(debounceMs, cancellation.Token).ConfigureAwait(false);
                    }

                    while (signal.CurrentCount > 0 && signal.Wait(0))
                    {
                    }

                    while (changes.TryDequeue(out _))
                    {
                    }

                    generation++;
                    var nextSnapshot = await currentSnapshot.RefreshAsync(cancellationToken: cancellation.Token).ConfigureAwait(false);
                    result = await CompileAndPrintAsync(nextSnapshot, generation, "change", cancellation.Token).ConfigureAwait(false);
                    currentSnapshot.Dispose();
                    currentSnapshot = nextSnapshot;
                    exitCode = CompilerExitCodes.FromResult(result, currentSnapshot.Project.Options, emitRequested: false);
                    processed++;
                    if (maxEvents >= 0 && processed >= maxEvents)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"tscs-watch: {exception.Message}");
                exitCode = 1;
            }
            finally
            {
                watcher.EnableRaisingEvents = false;
                PrintStopped(generation);
            }

            Console.CancelKeyPress -= handler;
            return exitCode;
        }
        finally
        {
            currentSnapshot.Dispose();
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
        Console.WriteLine($"=== snapshot {generation} reason={reason} exit={exitCode} diagnostics={diagnostics.Length} ===");
        var sources = result.Files.ToDictionary(static file => file.Source.FilePath, static file => file.Source, PathComparer);
        foreach (var diagnostic in diagnostics)
        {
            WriteDiagnostic(diagnostic, snapshot.ProjectDirectory, sources);
        }

        Console.Out.Flush();
        return result;
    }

    private static void WriteDiagnostic(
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
            Console.WriteLine($"{severity} TS{diagnostic.Code}: {diagnostic.Message}");
            return;
        }

        var source = sources.TryGetValue(diagnostic.FilePath, out var compiledSource)
            ? compiledSource
            : SourceText.FromFile(diagnostic.FilePath);
        var position = source.GetLinePosition(diagnostic.Span.Start);
        var displayPath = Path.GetRelativePath(projectDirectory, diagnostic.FilePath).Replace('\\', '/');
        Console.WriteLine($"{displayPath}({position.Line + 1},{position.Character + 1}): {severity} TS{diagnostic.Code}: {diagnostic.Message}");
    }

    private static void PrintStopped(long generation) => Console.WriteLine($"=== watch stopped snapshots={generation} ===");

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
}
