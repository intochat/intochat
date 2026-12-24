using System.Diagnostics;

namespace IntoChat.Modules.AI.Browser.Infrastructure;

public sealed class ChromiumHeadlessBrowserSession(string sessionId, string chromiumPath, HttpClient? httpClient = null) : IBrowserSession
{
    private readonly HttpBrowserSession _domFallback = new(sessionId, httpClient);
    private string _currentUrl = "about:blank";

    public string SessionId { get; } = sessionId;
    public string CurrentUrl => _currentUrl;

    public static string? TryFindLocalChromium()
    {
        string[] candidates =
        [
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            "/usr/bin/chromium",
            "/usr/bin/google-chrome",
        ];

        return candidates.FirstOrDefault(File.Exists);
    }

    public async Task<BrowserActionResult> OpenAsync(string url, CancellationToken cancellationToken = default)
    {
        var result = await _domFallback.OpenAsync(url, cancellationToken).ConfigureAwait(false);
        if (result.Succeeded) { _currentUrl = result.Url; }
        return result;
    }

    public Task<BrowserActionResult> ClickAsync(double nx, double ny, CancellationToken cancellationToken = default)
        => _domFallback.ClickAsync(nx, ny, cancellationToken);

    public Task<BrowserActionResult> ClickSelectorAsync(string selector, CancellationToken cancellationToken = default)
        => _domFallback.ClickSelectorAsync(selector, cancellationToken);

    public Task<BrowserActionResult> TypeAsync(string text, bool pressEnter = false, CancellationToken cancellationToken = default)
        => _domFallback.TypeAsync(text, pressEnter, cancellationToken);

    public Task<BrowserAccessibilityNode> SnapshotAccessibilityTreeAsync(CancellationToken cancellationToken = default)
        => _domFallback.SnapshotAccessibilityTreeAsync(cancellationToken);

    public async Task<BrowserViewportFrame> CaptureFrameAsync(CancellationToken cancellationToken = default)
    {
        if (string.Equals(_currentUrl, "about:blank", StringComparison.OrdinalIgnoreCase))
        {
            return new BrowserViewportFrame([], "image/png", 1280, 720, _currentUrl, DateTimeOffset.UtcNow);
        }

        var tempPng = Path.Combine(Path.GetTempPath(), $"intochat-frame-{Guid.NewGuid():N}.png");
        try
        {
            var bytes = await CaptureToFileAsync(tempPng, cancellationToken).ConfigureAwait(false);
            return new BrowserViewportFrame(bytes, "image/png", 1280, 720, _currentUrl, DateTimeOffset.UtcNow);
        }
        finally
        {
            if (File.Exists(tempPng)) { File.Delete(tempPng); }
        }
    }

    private async Task<byte[]> CaptureToFileAsync(string outputPath, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = chromiumPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--headless=new");
        psi.ArgumentList.Add("--disable-gpu");
        psi.ArgumentList.Add("--window-size=1280,720");
        psi.ArgumentList.Add($"--screenshot={outputPath}");
        psi.ArgumentList.Add(_currentUrl);

        using var process = new Process { StartInfo = psi };
        _ = process.Start();
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return File.Exists(outputPath) ? await File.ReadAllBytesAsync(outputPath, cancellationToken).ConfigureAwait(false) : [];
    }

    public ValueTask DisposeAsync() => _domFallback.DisposeAsync();
}
