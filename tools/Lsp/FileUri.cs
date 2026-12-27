namespace TypeScriptCS.Lsp;

internal static class FileUri
{
    public static bool TryGetFilePath(string uriText, out string filePath)
    {
        filePath = string.Empty;
        if (string.IsNullOrWhiteSpace(uriText) ||
            !Uri.TryCreate(uriText, UriKind.Absolute, out var uri) ||
            !uri.IsFile)
        {
            return false;
        }

        var localPath = uri.LocalPath;
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return false;
        }

        try
        {
            filePath = Path.GetFullPath(localPath);
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static string FromPath(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        return new Uri(fullPath).AbsoluteUri;
    }
}
