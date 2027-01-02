namespace IntoChat.Software.Assistant.Internal.Providers;

/// <summary>A new, empty folder for one run of a vendor's program, so that the program finds no files of the person.</summary>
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
