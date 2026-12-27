namespace TypeScriptCS.Lsp;

internal static class Program
{
    public static async Task<int> Main()
    {
        var transport = new JsonRpcTransport(Console.OpenStandardInput(), Console.OpenStandardOutput());
        var server = new LspServer(transport);
        try
        {
            return await server.RunAsync().ConfigureAwait(false);
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"[tscs-lsp] transport closed: {exception.Message}");
            return 0;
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
