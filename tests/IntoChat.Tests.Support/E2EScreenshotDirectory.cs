namespace IntoChat.Tests.Support;

public sealed class E2EScreenshotDirectory : IDisposable
{
    public const string DefaultEnvVar = "INTOCHAT_E2E_SCREENSHOT_DIR";

    private readonly bool _isTemp;

    private E2EScreenshotDirectory(string path, bool isTemp)
    {
        Path = path;
        _isTemp = isTemp;
    }

    public string Path { get; }

    public static E2EScreenshotDirectory Create(
        string tempPrefix = "intochat-e2e-",
        string envVarName = DefaultEnvVar)
    {
        var envDir = Environment.GetEnvironmentVariable(envVarName);
        if (string.IsNullOrWhiteSpace(envDir) && !string.Equals(envVarName, DefaultEnvVar, StringComparison.Ordinal))
        {
            envDir = Environment.GetEnvironmentVariable(DefaultEnvVar);
        }

        var isTemp = string.IsNullOrWhiteSpace(envDir);
        var screenshotDir = isTemp
            ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), tempPrefix + Guid.NewGuid().ToString("N")[..8])
            : System.IO.Path.GetFullPath(envDir!);
        Directory.CreateDirectory(screenshotDir);
        return new E2EScreenshotDirectory(screenshotDir, isTemp);
    }

    public string FilePath(string fileName) => System.IO.Path.Combine(Path, fileName);

    public void Dispose()
    {
        if (_isTemp && Directory.Exists(Path))
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
