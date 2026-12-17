using System.Diagnostics;
using IntoChat.OS.Modules.AI.Browser;

namespace IntoChat.OS.Modules.AI.Browser.Infrastructure;

public sealed class ChromiumHeadlessBrowserSession : IBrowserSession
{
    private readonly string _chromiumPath;
    private readonly HttpBrowserSession _domFallback;
    private string _currentUrl = "about:blank";

    public ChromiumHeadlessBrowserSession(string sessionId, string chromiumPath, HttpClient? httpClient = null)
    {
        SessionId = sessionId;
        _chromiumPath = chromiumPath;
        _domFallback = new HttpBrowserSession(sessionId, httpClient);
    }

    public string SessionId { get; }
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

        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }
        return null;
    }

    public async Task<BrowserActionResult> OpenAsync(string url, CancellationToken cancellationToken = default)
    {
        var result = await _domFallback.OpenAsync(url, cancellationToken).ConfigureAwait(false);
        if (result.Succeeded)
        {
            _currentUrl = result.Url;
        }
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
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = _chromiumPath,
                    Arguments = $"--headless=new --disable-gpu --window-size=1280,720 --screenshot=\"{tempPng}\" \"{_currentUrl}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
            };

            process.Start();
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            var bytes = File.Exists(tempPng)
                ? await File.ReadAllBytesAsync(tempPng, cancellationToken).ConfigureAwait(false)
                : [];

            return new BrowserViewportFrame(bytes, "image/png", 1280, 720, _currentUrl, DateTimeOffset.UtcNow);
        }
        finally
        {
            if (File.Exists(tempPng))
            {
                File.Delete(tempPng);
            }
        }
    }

    public ValueTask DisposeAsync() => _domFallback.DisposeAsync();
}
