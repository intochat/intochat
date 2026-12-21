using System.Net;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PlaywrightSdk = Microsoft.Playwright;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

internal sealed partial class PlaywrightPageSession(
    PlaywrightSdk.IPlaywright driver,
    PlaywrightSdk.IBrowser browser,
    PlaywrightSdk.IPage page,
    PlaywrightModuleOptions apps,
    HttpClient http,
    Func<Task>? release = null,
    ILogger? logger = null) : IBrowserPageSession
{
    private const int MaxRedirects = 8;
    private const int MaxResponseBytes = 8 * 1024 * 1024;
    private const string SnapshotScript = """
        () => {
            const links = [];
            const seen = new Set();
            for (const a of document.querySelectorAll('a[href]')) {
                const url = a.href;
                if (url.length > 2048 || !/^(https?:|mailto:)/i.test(url) || seen.has(url)) continue;
                seen.add(url);
                links.push({text: (a.innerText || a.getAttribute('aria-label') || '').trim().slice(0,160), url});
                if (links.length === 80) break;
            }
            return {url: location.href, title: document.title.slice(0,300),
                text: (document.body?.innerText || '').trim().slice(0,16000), links};
        }
        """;

    private readonly ILogger _logger = logger ?? NullLogger<PlaywrightPageSession>.Instance;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _closeLock = new();
    private int _disposed;
    private Task? _closing;
    private BrowserActivityBudget _budget = new();
    private string? _title;

    public long LastActivity { get; private set; } = Environment.TickCount64;
    public bool Connected => Volatile.Read(ref _disposed) == 0 && browser.IsConnected && !page.IsClosed;
    public string? Url => Connected ? page.Url : null;
    public string? Title => Connected ? _title : null;

    internal async Task InitializeAsync()
    {
        page.SetDefaultTimeout(15_000);
        page.SetDefaultNavigationTimeout(20_000);
        if (release is null)
        {
            await page.RouteAsync("**/*", RouteAsync).ConfigureAwait(false);
            await page.RouteWebSocketAsync("**/*", static socket => socket.CloseAsync()).ConfigureAwait(false);
            return;
        }
        await page.Context.RouteAsync("**/*", RouteAsync).ConfigureAwait(false);
        await page.Context.RouteWebSocketAsync("**/*", static socket => socket.CloseAsync()).ConfigureAwait(false);
    }

    public Task<BrowserObservation> NavigateAsync(string url, CancellationToken ct) => ExecuteAsync(async () =>
    {
        _budget = new BrowserActivityBudget();
        if (apps.IsAppPage(url))
        {
            await page.GotoAsync(url, new() { WaitUntil = PlaywrightSdk.WaitUntilState.DOMContentLoaded }).ConfigureAwait(false);
            return;
        }
        var uri = PublicBrowserNetwork.PublicUri(url);
        await PublicBrowserNetwork.ResolvePublicAsync(uri.IdnHost, ct).ConfigureAwait(false);
        uri = await ResolveNavigationAsync(uri, ct).ConfigureAwait(false);
        await page.GotoAsync(uri.AbsoluteUri, new() { WaitUntil = PlaywrightSdk.WaitUntilState.DOMContentLoaded }).ConfigureAwait(false);
    }, ct);

    public Task<BrowserObservation> SnapshotAsync(CancellationToken ct) => ExecuteAsync(static () => Task.CompletedTask, ct);

    public Task<BrowserObservation> ClickAsync(string selector, CancellationToken ct)
    {
        ValidateSelector(selector);
        return ExecuteAsync(() => { _budget = new BrowserActivityBudget(); return page.Locator(selector).ClickAsync(); }, ct);
    }

    public Task<BrowserObservation> FillAsync(string selector, string value, CancellationToken ct)
    {
        ValidateSelector(selector);
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > 16_000) { throw new ArgumentException("Input is too long.", nameof(value)); }
        return ExecuteAsync(() => { _budget = new BrowserActivityBudget(); return page.Locator(selector).FillAsync(value); }, ct);
    }

    public async Task<string> EvaluateAsync(string expression, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        if (expression.Length > 64_000) { throw new ArgumentException("Expression is too long.", nameof(expression)); }
        if (!Connected) { throw new InvalidOperationException("The visible browser is disconnected."); }
        if (!apps.IsAppPage(page.Url)) { throw new InvalidOperationException("Evaluate runs only on the deployment's app pages."); }
        LastActivity = Environment.TickCount64;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        var json = await page.EvaluateAsync<string>(
            "async () => { const value = await (" + expression + "\n); return value === undefined ? 'null' : JSON.stringify(value); }")
            .WaitAsync(linked.Token).ConfigureAwait(false);
        return json.Length <= 256 * 1024 ? json : throw new InvalidOperationException("The evaluated result exceeds 256 KB.");
    }

    public async ValueTask DisposeAsync()
    {
        Disconnect();
        http.Dispose();
        Task? closing;
        lock (_closeLock) { closing = _closing; }
        if (closing is not null) { await closing.ConfigureAwait(false); }
    }

    private async Task<BrowserObservation> ExecuteAsync(Func<Task> action, CancellationToken ct)
    {
        LastActivity = Environment.TickCount64;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        linked.Token.ThrowIfCancellationRequested();
        using var cancelled = linked.Token.Register(Disconnect);
        try
        {
            if (!Connected) { throw new InvalidOperationException("The visible browser is disconnected."); }
            await action().WaitAsync(linked.Token).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
            if (!page.Url.StartsWith("about:blank#intochat-os-", StringComparison.Ordinal) && !apps.IsAppPage(page.Url))
            {
                PublicBrowserNetwork.PublicUri(page.Url);
            }
            return await CaptureObservationAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception) when (linked.IsCancellationRequested) { Disconnect(); throw new OperationCanceledException(linked.Token); }
    }

    private async Task<BrowserObservation> CaptureObservationAsync(CancellationToken ct)
    {
        var snapshot = await page.EvaluateAsync<JsonElement>(SnapshotScript).WaitAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        _title = snapshot.GetProperty("title").GetString()!;
        var links = snapshot.GetProperty("links").EnumerateArray()
            .Select(static link => new BrowserLink(link.GetProperty("text").GetString()!, link.GetProperty("url").GetString()!))
            .ToArray();
        return new(snapshot.GetProperty("url").GetString()!, _title, snapshot.GetProperty("text").GetString()!, links);
    }

    private Task<Uri> ResolveNavigationAsync(Uri uri, CancellationToken ct)
        => Egress.Follow(http, uri, static hop => { PublicBrowserNetwork.PublicUri(hop.AbsoluteUri); return true; }, MaxRedirects, static (final, _) => Task.FromResult(final), ct);

    private async Task RouteAsync(PlaywrightSdk.IRoute route)
    {
        if (apps.IsAppPage(route.Request.Url) && (route.Request.IsNavigationRequest || apps.IsAppPage(page.Url)))
        {
            await route.ContinueAsync().ConfigureAwait(false);
            return;
        }
        var budget = _budget;
        try
        {
            if (!budget.TryRequest() || !PlaywrightRouteForwarder.TryParseHttpMethod(route.Request.Method, out var method))
            {
                await route.AbortAsync("blockedbyclient").ConfigureAwait(false);
                return;
            }
            await PlaywrightRouteForwarder.ForwardPublicRouteAsync(http, route, PublicBrowserNetwork.PublicUri(route.Request.Url), method, budget, _lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or System.Net.Sockets.SocketException or ArgumentException
            or InvalidOperationException or OperationCanceledException or PlaywrightSdk.PlaywrightException)
        {
            WarnAbortingRoutedRequest(_logger, error);
            await Task.WhenAny(route.AbortAsync("blockedbyclient")).ConfigureAwait(false);
        }
    }

    internal static async Task<IBrowserPageSession> CreateCloudSessionAsync(
        Uri skyDiveWsUri,
        string computeEntitlementToken,
        PlaywrightModuleOptions options,
        CancellationToken ct)
    {
        var transport = new CloudSkyDiveBrowserTransport(skyDiveWsUri, computeEntitlementToken, options);
        await transport.ConnectAsync(ct).ConfigureAwait(false);
        return transport;
    }

    private static void ValidateSelector(string selector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selector);
        if (selector.Length > 2048) { throw new ArgumentException("Selector is too long.", nameof(selector)); }
    }

    private void Disconnect()
    {
        lock (_closeLock)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }
            _lifetime.Cancel();
            if (release is null) { driver.Dispose(); } else { _closing = release(); }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Aborting routed Playwright browser request.")]
    private static partial void WarnAbortingRoutedRequest(ILogger logger, Exception exception);
}
