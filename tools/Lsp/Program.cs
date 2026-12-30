namespace TypeScriptCS.Lsp;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var incrementalDiagnostics = false;
        var incrementalLocalReuse = false;
        foreach (var argument in args)
        {
            if (string.Equals(argument, "--incremental", StringComparison.Ordinal))
            {
                incrementalDiagnostics = true;
                continue;
            }

            if (string.Equals(argument, "--incremental-local", StringComparison.Ordinal))
            {
                incrementalLocalReuse = true;
                continue;
            }

            Console.Error.WriteLine($"[tscs-lsp] unknown argument: {argument}");
            Console.Error.WriteLine("Usage: tscs-lsp [--incremental | --incremental-local]");
            return 2;
        }

        if (incrementalDiagnostics && incrementalLocalReuse)
        {
            Console.Error.WriteLine("[tscs-lsp] --incremental and --incremental-local are mutually exclusive.");
            Console.Error.WriteLine("Usage: tscs-lsp [--incremental | --incremental-local]");
            return 2;
        }

        var transport = new JsonRpcTransport(Console.OpenStandardInput(), Console.OpenStandardOutput());
        var server = new LspServer(
            transport,
            incrementalDiagnostics || incrementalLocalReuse,
            enableExperimentalLocalReuse: incrementalLocalReuse);
        try
        {
            return await server.RunAsync().ConfigureAwait(false);
        }
        catch (EndOfStreamException exception)
        {
            Console.Error.WriteLine($"[tscs-lsp] unexpected end of input: {exception.Message}");
            return 1;
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"[tscs-lsp] transport error: {exception.Message}");
            return 1;
        }
        catch (InvalidDataException exception)
        {
            Console.Error.WriteLine($"[tscs-lsp] invalid JSON-RPC frame: {exception.Message}");
            return 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"[tscs-lsp] fatal: {exception}");
            return 1;
        }
        finally
        {
            transport.Flush();
        }
    }
}
