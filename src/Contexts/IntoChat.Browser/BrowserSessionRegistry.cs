using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.AI.Browser;

namespace IntoChat.OS.Modules.AI.Browser.Infrastructure;

public sealed partial class HttpBrowserSession : IBrowserSession
{
    private readonly HttpClient _http;
    private string _currentUrl = "about:blank";
    private string _lastHtml = string.Empty;
    private string _lastTitle = string.Empty;

    public HttpBrowserSession(string sessionId, HttpClient? httpClient = null)
    {
        SessionId = sessionId;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    public string SessionId { get; }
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
            _lastHtml = await _http.GetStringAsync(uri, cancellationToken).ConfigureAwait(false);
            _currentUrl = uri.ToString();
            var match = TitleRegex().Match(_lastHtml);
            _lastTitle = match.Success ? match.Groups[1].Value.Trim() : uri.Host;
            return new BrowserActionResult(true, _currentUrl);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new BrowserActionResult(false, _currentUrl, ex.Message);
        }
    }

    public Task<BrowserActionResult> ClickAsync(double nx, double ny, CancellationToken cancellationToken = default)
        => Task.FromResult(new BrowserActionResult(true, _currentUrl));

    public Task<BrowserActionResult> ClickSelectorAsync(string selector, CancellationToken cancellationToken = default)
        => Task.FromResult(new BrowserActionResult(!string.IsNullOrWhiteSpace(selector), _currentUrl));

    public Task<BrowserActionResult> TypeAsync(string text, bool pressEnter = false, CancellationToken cancellationToken = default)
        => Task.FromResult(new BrowserActionResult(true, _currentUrl));

    public Task<BrowserAccessibilityNode> SnapshotAccessibilityTreeAsync(CancellationToken cancellationToken = default)
    {
        var links = new List<BrowserAccessibilityNode>();
        foreach (Match m in LinkRegex().Matches(_lastHtml))
        {
            var href = m.Groups[1].Value.Trim();
            var label = StripTagsRegex().Replace(m.Groups[2].Value, string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(label))
            {
                links.Add(new BrowserAccessibilityNode("link", label, href));
            }
            if (links.Count >= 64)
            {
                break;
            }
        }

        var root = new BrowserAccessibilityNode(
            Role: "document",
            Name: string.IsNullOrWhiteSpace(_lastTitle) ? _currentUrl : _lastTitle,
            Selector: _currentUrl,
            Children: links);

        return Task.FromResult(root);
    }

    public Task<BrowserViewportFrame> CaptureFrameAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new BrowserViewportFrame([], "image/png", 1280, 720, _currentUrl, DateTimeOffset.UtcNow));

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [GeneratedRegex("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleRegex();

    [GeneratedRegex("<a[^>]*href=[\"']([^\"']+)[\"'][^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex LinkRegex();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex StripTagsRegex();
}

public sealed class BrowserSessionRegistry : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, IBrowserSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

    public IBrowserSession CreateSession(string? sessionId = null)
    {
        var id = string.IsNullOrWhiteSpace(sessionId) ? Guid.NewGuid().ToString("N")[..12] : sessionId;
        var chromium = ChromiumHeadlessBrowserSession.TryFindLocalChromium();
        IBrowserSession session = chromium is not null
            ? new ChromiumHeadlessBrowserSession(id, chromium)
            : new HttpBrowserSession(id);
        _sessions[id] = session;
        return session;
    }

    public bool TryGet(string sessionId, out IBrowserSession session)
        => _sessions.TryGetValue(sessionId, out session!);

    public async ValueTask<bool> CloseAsync(string sessionId)
    {
        if (_sessions.TryRemove(sessionId, out var session))
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return true;
        }
        return false;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var kvp in _sessions)
        {
            await kvp.Value.DisposeAsync().ConfigureAwait(false);
        }
        _sessions.Clear();
    }
}
