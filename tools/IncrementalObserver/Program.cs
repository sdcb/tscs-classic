using System.Globalization;
using System.Text;

namespace TypeScriptCS.IncrementalObserver;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            PrintHelp();
            return 0;
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;
        try
        {
            return args[0].ToLowerInvariant() switch
            {
                "scenario-suite" or "validate" => await RunScenarioSuiteAsync(args[1..], cancellation.Token).ConfigureAwait(false),
                "semantic-suite" => await RunSemanticSuiteAsync(args[1..], cancellation.Token).ConfigureAwait(false),
                "semantic-local-suite" => await RunSemanticLocalReuseSuiteAsync(args[1..], cancellation.Token).ConfigureAwait(false),
                "observe" => await RunObserveAsync(args[1..], cancellation.Token).ConfigureAwait(false),
                _ => throw new ArgumentException(
                    $"Unknown command '{args[0]}'. Use 'scenario-suite', 'validate', 'semantic-suite', 'semantic-local-suite', or 'observe'."),
            };
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine("canceled");
            return 130;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or FileNotFoundException or DirectoryNotFoundException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            return 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"fatal: {exception}");
            return 3;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static async Task<int> RunScenarioSuiteAsync(string[] args, CancellationToken cancellationToken)
    {
        string? outRoot = null;
        string? label = null;
        uint seed = 20261230;
        var longSteps = 56;
        var driverKind = ObserverDriverKind.SyntaxReuse;
        for (var index = 0; index < args.Length; index++)
        {
            var option = args[index];
            switch (option)
            {
                case "--out-root":
                    outRoot = RequireValue(args, ref index, option);
                    break;
                case "--label":
                    label = RequireValue(args, ref index, option);
                    break;
                case "--seed":
                    seed = ParseSeed(RequireValue(args, ref index, option));
                    break;
                case "--driver":
                    driverKind = ObserverDrivers.Parse(RequireValue(args, ref index, option));
                    break;
                case "--long-steps":
                    if (!int.TryParse(RequireValue(args, ref index, option), NumberStyles.Integer, CultureInfo.InvariantCulture, out longSteps))
                    {
                        throw new ArgumentException("--long-steps requires an integer.");
                    }

                    break;
                default:
                    throw new ArgumentException($"Unrecognized scenario-suite option '{option}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(outRoot))
        {
            throw new ArgumentException("scenario-suite requires --out-root <fresh-directory>.");
        }

        return await ScenarioSuite.RunCleanSuiteAsync(
            outRoot,
            seed,
            longSteps,
            label,
            cancellationToken,
            driverKind).ConfigureAwait(false);
    }

    private static async Task<int> RunSemanticSuiteAsync(string[] args, CancellationToken cancellationToken)
    {
        string? outRoot = null;
        string? label = null;
        uint seed = 20261230;
        var longSteps = 320;
        for (var index = 0; index < args.Length; index++)
        {
            var option = args[index];
            switch (option)
            {
                case "--out-root":
                    outRoot = RequireValue(args, ref index, option);
                    break;
                case "--label":
                    label = RequireValue(args, ref index, option);
                    break;
                case "--seed":
                    seed = ParseSeed(RequireValue(args, ref index, option));
                    break;
                case "--long-steps":
                    if (!int.TryParse(RequireValue(args, ref index, option), NumberStyles.Integer, CultureInfo.InvariantCulture, out longSteps))
                    {
                        throw new ArgumentException("--long-steps requires an integer.");
                    }

                    break;
                default:
                    throw new ArgumentException($"Unrecognized semantic-suite option '{option}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(outRoot))
        {
            throw new ArgumentException("semantic-suite requires --out-root <fresh-directory>.");
        }

        return await ScenarioSuite.RunSemanticSuiteAsync(
            outRoot,
            seed,
            longSteps,
            label,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> RunSemanticLocalReuseSuiteAsync(
        string[] args,
        CancellationToken cancellationToken)
    {
        string? outRoot = null;
        string? label = null;
        uint seed = 20261230;
        var longSteps = 320;
        for (var index = 0; index < args.Length; index++)
        {
            var option = args[index];
            switch (option)
            {
                case "--out-root":
                    outRoot = RequireValue(args, ref index, option);
                    break;
                case "--label":
                    label = RequireValue(args, ref index, option);
                    break;
                case "--seed":
                    seed = ParseSeed(RequireValue(args, ref index, option));
                    break;
                case "--long-steps":
                    if (!int.TryParse(RequireValue(args, ref index, option), NumberStyles.Integer, CultureInfo.InvariantCulture, out longSteps))
                    {
                        throw new ArgumentException("--long-steps requires an integer.");
                    }

                    break;
                default:
                    throw new ArgumentException($"Unrecognized semantic-local-suite option '{option}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(outRoot))
        {
            throw new ArgumentException("semantic-local-suite requires --out-root <fresh-directory>.");
        }

        return await ScenarioSuite.RunSemanticLocalReuseSuiteAsync(
            outRoot,
            seed,
            longSteps,
            label,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> RunObserveAsync(string[] args, CancellationToken cancellationToken)
    {
        string? project = null;
        string? sequence = null;
        string? outRoot = null;
        string? name = null;
        string? label = null;
        var driverKind = ObserverDriverKind.SyntaxReuse;
        for (var index = 0; index < args.Length; index++)
        {
            var option = args[index];
            switch (option)
            {
                case "--project":
                    project = RequireValue(args, ref index, option);
                    break;
                case "--sequence":
                    sequence = RequireValue(args, ref index, option);
                    break;
                case "--out-root":
                    outRoot = RequireValue(args, ref index, option);
                    break;
                case "--name":
                    name = RequireValue(args, ref index, option);
                    break;
                case "--label":
                    label = RequireValue(args, ref index, option);
                    break;
                case "--driver":
                    driverKind = ObserverDrivers.Parse(RequireValue(args, ref index, option));
                    break;
                default:
                    throw new ArgumentException($"Unrecognized observe option '{option}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(project) || string.IsNullOrWhiteSpace(sequence) || string.IsNullOrWhiteSpace(outRoot))
        {
            throw new ArgumentException("observe requires --project <path>, --sequence <json>, and --out-root <fresh-directory>.");
        }

        return await ScenarioSuite.RunObserveAsync(
            project,
            sequence,
            outRoot,
            name,
            label,
            cancellationToken,
            driverKind).ConfigureAwait(false);
    }

    private static string RequireValue(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException($"{option} requires a value.");
        }

        index++;
        return args[index];
    }

    private static uint ParseSeed(string value)
    {
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!uint.TryParse(value[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hexSeed))
            {
                throw new ArgumentException($"Invalid hexadecimal seed: {value}");
            }

            return hexSeed;
        }

        if (!uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seed))
        {
            throw new ArgumentException($"Invalid unsigned integer seed: {value}");
        }

        return seed;
    }

    private static void PrintHelp()
    {
        Console.WriteLine(string.Join(Environment.NewLine,
        [
            "tscs-incremental-observer - post-edit diagnostics differential observer",
            "",
            "The warm side uses a real ProjectSnapshot with SyntaxReuseSession (default), the explicit",
            "SemanticIncrementalSession driver, or its explicit semantic-local local-reuse driver; every",
            "generation is compared with a fresh cold ProjectSnapshot",
            "in DiagnosticsOnly capture mode.",
            "",
            "Commands:",
            "  scenario-suite --out-root <fresh-dir> [--long-steps N] [--seed N] [--driver syntax|semantic|semantic-local] [--label TEXT]",
            "      Materialize checked-in real fixtures under inputs/, run local/API/chain/cycle/",
            "      add-delete-modify/error-recovery/long-sequence cases, and write separated evidence.",
            "  validate ...",
            "      Alias of scenario-suite for a small initial correctness pass (for example --long-steps 14).",
            "  semantic-suite --out-root <fresh-dir> [--long-steps N] [--seed N] [--label TEXT]",
            "      Run semantic public-API/global/third-party/cycle/add-delete/recovery scenarios and a",
            "      seeded long sequence (default 320 edits, 321 generations) with the explicit semantic driver.",
            "  semantic-local-suite --out-root <fresh-dir> [--long-steps N] [--seed N] [--label TEXT]",
            "      Run explicit experimental semantic-local reuse scenarios and a seeded 320-edit",
            "      cold-differential sequence covering stable/nonstable APIs, expando, re-exports, cycles,",
            "      external dependencies, recovery, fallback and real checker-entry statistics.",
            "  observe --project <dir-or-tsconfig> --sequence <edits.json> --out-root <fresh-dir>",
            "          [--driver syntax|semantic|semantic-local] [--name NAME] [--label TEXT]",
            "      Run a user-provided real project fixture with a reusable JSON edit sequence.",
            "",
            "Default seed: 20261230; default long sequence: 56 edit generations.",
            "An existing non-empty evidence directory is rejected so prior evidence is never overwritten.",
        ]) + Environment.NewLine);
    }
}
