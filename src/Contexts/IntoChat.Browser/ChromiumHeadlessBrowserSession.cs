using System.Diagnostics;
using Microsoft.Playwright;

namespace IntoChat.OS.Modules.AI.Browser.Infrastructure;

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

internal sealed class PlaywrightBrowserSession(string sessionId, IPlaywright playwright, TimeProvider clock) : IBrowserSession
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IBrowser? _browser;
    private IPage? _page;
    private string _currentUrl = "about:blank";

    public string SessionId { get; } = sessionId;
    public string CurrentUrl => _currentUrl;

    public async Task<BrowserActionResult> OpenAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return new BrowserActionResult(false, _currentUrl, "URL must be absolute http:// or https://");
        }

        try
        {
            var page = await EnsurePageAsync(cancellationToken).ConfigureAwait(false);
            _ = await page.GotoAsync(uri.ToString()).ConfigureAwait(false);
            _currentUrl = page.Url;
            return new BrowserActionResult(true, _currentUrl);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new BrowserActionResult(false, _currentUrl, ex.Message);
        }
    }

    public async Task<BrowserActionResult> ClickAsync(double nx, double ny, CancellationToken cancellationToken = default)
    {
        var page = await EnsurePageAsync(cancellationToken).ConfigureAwait(false);
        await page.Mouse.ClickAsync((float)(nx * 1280), (float)(ny * 720)).ConfigureAwait(false);
        _currentUrl = page.Url;
        return new BrowserActionResult(true, _currentUrl);
    }

    public async Task<BrowserActionResult> ClickSelectorAsync(string selector, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(selector)) { return new BrowserActionResult(false, _currentUrl); }
        var page = await EnsurePageAsync(cancellationToken).ConfigureAwait(false);
        await page.Locator(selector).First.ClickAsync().ConfigureAwait(false);
        _currentUrl = page.Url;
        return new BrowserActionResult(true, _currentUrl);
    }

    public async Task<BrowserActionResult> TypeAsync(string text, bool pressEnter = false, CancellationToken cancellationToken = default)
    {
        var page = await EnsurePageAsync(cancellationToken).ConfigureAwait(false);
        await page.Keyboard.TypeAsync(text).ConfigureAwait(false);
        if (pressEnter) { await page.Keyboard.PressAsync("Enter").ConfigureAwait(false); }
        return new BrowserActionResult(true, _currentUrl);
    }

    public async Task<BrowserAccessibilityNode> SnapshotAccessibilityTreeAsync(CancellationToken cancellationToken = default)
    {
        var page = await EnsurePageAsync(cancellationToken).ConfigureAwait(false);
        var title = await page.TitleAsync().ConfigureAwait(false);
        var rows = await page.EvaluateAsync<string[]>(
            "() => Array.from(document.querySelectorAll('a[href]')).slice(0, 64).map(a => (a.innerText || '').trim() + '\\n' + a.href)")
            .ConfigureAwait(false);
        var links = rows
            .Select(static r => r.Split('\n', 2))
            .Where(static parts => parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[0]))
            .Select(static parts => new BrowserAccessibilityNode("link", parts[0], parts[1]))
            .ToArray();
        return new BrowserAccessibilityNode("document", string.IsNullOrWhiteSpace(title) ? _currentUrl : title, _currentUrl, Children: links);
    }

    public async Task<BrowserViewportFrame> CaptureFrameAsync(CancellationToken cancellationToken = default)
    {
        var page = await EnsurePageAsync(cancellationToken).ConfigureAwait(false);
        var bytes = await page.ScreenshotAsync(new() { Type = ScreenshotType.Png }).ConfigureAwait(false);
        return new BrowserViewportFrame(bytes, "image/png", 1280, 720, _currentUrl, clock.GetUtcNow());
    }

    private async Task<IPage> EnsurePageAsync(CancellationToken cancellationToken)
    {
        if (_page is not null) { return _page; }
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _browser ??= await playwright.Chromium.LaunchAsync(new() { Headless = true }).ConfigureAwait(false);
            _page ??= await _browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 720 } }).ConfigureAwait(false);
            return _page;
        }
        finally { _ = _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_page is not null) { await _page.CloseAsync().ConfigureAwait(false); }
        if (_browser is not null) { await _browser.CloseAsync().ConfigureAwait(false); }
        _gate.Dispose();
    }
}
