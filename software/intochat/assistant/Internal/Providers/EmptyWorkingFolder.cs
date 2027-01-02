namespace IntoChat.Software.Assistant.Internal.Providers;

/// <summary>
/// A new, empty folder in which one run of a vendor's program starts, so that it does not pick up the folder that
/// IntoChat runs in. This is no sandbox: the program runs as the person and can open any file by its full path.
/// </summary>
internal sealed class EmptyWorkingFolder : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("intochat-bridge-");

    public string Path => _folder.FullName;

    public void Dispose()
    {
        try
        {
            _folder.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = ex;
        }
    }
}
