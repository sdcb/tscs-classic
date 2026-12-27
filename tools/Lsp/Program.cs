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
