using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace IntoChat.OS.Modules.AI.Browser.Infrastructure;

public sealed partial class HttpBrowserSession(string sessionId, HttpClient? httpClient = null) : IBrowserSession
{
    private readonly HttpClient _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    private readonly bool _ownsClient = httpClient is null;
    private string _currentUrl = "about:blank";
    private string _lastHtml = string.Empty;
    private string _lastTitle = string.Empty;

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
        List<BrowserAccessibilityNode> links = [];
        foreach (Match m in LinkRegex().Matches(_lastHtml))
        {
            var href = m.Groups[1].Value.Trim();
            var label = StripTagsRegex().Replace(m.Groups[2].Value, string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(label)) { links.Add(new BrowserAccessibilityNode("link", label, href)); }
            if (links.Count >= 64) { break; }
        }

        var name = string.IsNullOrWhiteSpace(_lastTitle) ? _currentUrl : _lastTitle;
        return Task.FromResult(new BrowserAccessibilityNode("document", name, _currentUrl, Children: links));
    }

    public Task<BrowserViewportFrame> CaptureFrameAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new BrowserViewportFrame([], "image/png", 1280, 720, _currentUrl, DateTimeOffset.UtcNow));

    public ValueTask DisposeAsync()
    {
        if (_ownsClient) { _http.Dispose(); }
        return ValueTask.CompletedTask;
    }

    [GeneratedRegex("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleRegex();

    [GeneratedRegex("<a[^>]*href=[\"']([^\"']+)[\"'][^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex LinkRegex();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex StripTagsRegex();
}

public sealed class BrowserSessionRegistry : IAsyncDisposable
{
    private const int DefaultMaxSessions = 64;
    private static readonly TimeSpan DefaultIdleTtl = TimeSpan.FromMinutes(15);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, LinkedListNode<SessionEntry>> _index = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<SessionEntry> _lru = new();
    private readonly TimeProvider _clock;
    private readonly IHttpClientFactory? _httpClientFactory;
    private readonly IPlaywright? _playwright;
    private readonly HttpClient? _sharedClient;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _reaperTask;
    private bool _disposed;

    public BrowserSessionRegistry(
        IHttpClientFactory? httpClientFactory = null,
        TimeProvider? timeProvider = null,
        IPlaywright? playwright = null)
    {
        _httpClientFactory = httpClientFactory;
        _clock = timeProvider ?? TimeProvider.System;
        _playwright = playwright;
        if (_httpClientFactory is null && _playwright is null) { _sharedClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) }; }
        _reaperTask = ReapIdleAsync();
    }

    public IBrowserSession CreateSession(string? sessionId = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = string.IsNullOrWhiteSpace(sessionId) ? Guid.NewGuid().ToString("N")[..12] : sessionId;
        var session = BuildSession(id);
        IBrowserSession? evicted = null;
        lock (_gate)
        {
            if (_index.TryGetValue(id, out var existing))
            {
                evicted = existing.Value.Session;
                _lru.Remove(existing);
                _ = _index.Remove(id);
            }
            else if (_index.Count >= DefaultMaxSessions && _lru.Last is { } oldest)
            {
                evicted = oldest.Value.Session;
                _lru.RemoveLast();
                _ = _index.Remove(oldest.Value.Id);
            }

            _index[id] = _lru.AddFirst(new SessionEntry(id, session, _clock.GetUtcNow()));
        }

        if (evicted is not null) { _ = DisposeSessionQuietlyAsync(evicted); }
        return session;
    }

    private IBrowserSession BuildSession(string id)
    {
        if (_playwright is not null) { return new PlaywrightBrowserSession(id, _playwright, _clock); }
        var client = _httpClientFactory?.CreateClient("browser") ?? _sharedClient;
        return ChromiumHeadlessBrowserSession.TryFindLocalChromium() is { } chromium
            ? new ChromiumHeadlessBrowserSession(id, chromium, client)
            : new HttpBrowserSession(id, client);
    }

    public bool TryGet(string sessionId, out IBrowserSession session)
    {
        lock (_gate)
        {
            if (_index.TryGetValue(sessionId, out var node))
            {
                _lru.Remove(node);
                node.Value = node.Value with { LastUsedUtc = _clock.GetUtcNow() };
                _lru.AddFirst(node);
                session = node.Value.Session;
                return true;
            }
        }

        session = null!;
        return false;
    }

    public async ValueTask<bool> CloseAsync(string sessionId)
    {
        IBrowserSession? removed = null;
        lock (_gate)
        {
            if (_index.TryGetValue(sessionId, out var node))
            {
                removed = node.Value.Session;
                _lru.Remove(node);
                _ = _index.Remove(sessionId);
            }
        }

        if (removed is null) { return false; }
        await removed.DisposeAsync().ConfigureAwait(false);
        return true;
    }

    private async Task ReapIdleAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), _clock);
        try
        {
            while (await timer.WaitForNextTickAsync(_shutdown.Token).ConfigureAwait(false)) { await EvictExpiredAsync().ConfigureAwait(false); }
        }
        catch (OperationCanceledException ex) when (_shutdown.IsCancellationRequested) { Trace.WriteLine(ex.Message); }
    }

    private async Task EvictExpiredAsync()
    {
        var cutoff = _clock.GetUtcNow() - DefaultIdleTtl;
        List<IBrowserSession> expired = [];
        lock (_gate)
        {
            while (_lru.Last is { } tail && tail.Value.LastUsedUtc < cutoff)
            {
                expired.Add(tail.Value.Session);
                _lru.RemoveLast();
                _ = _index.Remove(tail.Value.Id);
            }
        }

        foreach (var session in expired) { await DisposeSessionQuietlyAsync(session).ConfigureAwait(false); }
    }

    private static async Task DisposeSessionQuietlyAsync(IBrowserSession session)
    {
        try { await session.DisposeAsync().ConfigureAwait(false); }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { Trace.WriteLine(ex.Message); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) { return; }
        _disposed = true;
        await _shutdown.CancelAsync().ConfigureAwait(false);
        await _reaperTask.ConfigureAwait(false);
        _shutdown.Dispose();

        IBrowserSession[] remaining;
        lock (_gate)
        {
            remaining = [.. _lru.Select(static e => e.Session)];
            _lru.Clear();
            _index.Clear();
        }

        foreach (var session in remaining) { await session.DisposeAsync().ConfigureAwait(false); }
        _sharedClient?.Dispose();
    }

    private record struct SessionEntry(string Id, IBrowserSession Session, DateTimeOffset LastUsedUtc);
}
