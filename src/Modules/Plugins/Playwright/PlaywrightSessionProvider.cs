using System.Collections.Concurrent;
using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MicrosoftSdk = Microsoft;
using PlaywrightSdk = Microsoft.Playwright;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

internal sealed class PlaywrightSessionProvider : IBrowserSessionProvider, IAsyncDisposable
{
    internal const string HttpClientName = "IntoChat.OS.Modules.Playwright";

    private readonly MicrosoftSdk.Extensions.Options.IOptions<PlaywrightModuleOptions> _options;
    private readonly IEgress _egress;
    private readonly IHttpClientFactory? _clients;
    private readonly IConfiguration? _configuration;
    private readonly ILogger _logger;
    private readonly ManagedBrowserSessions _managed;
    private readonly ConcurrentDictionary<(int Port, string SessionId), string> _targets = new();

    public PlaywrightSessionProvider()
        : this(MicrosoftSdk.Extensions.Options.Options.Create(new PlaywrightModuleOptions())) { }

    [ActivatorUtilitiesConstructor]
    public PlaywrightSessionProvider(
        MicrosoftSdk.Extensions.Options.IOptions<PlaywrightModuleOptions> options,
        IEgress? egress = null,
        IHttpClientFactory? clients = null,
        TimeProvider? clock = null,
        ILogger<PlaywrightSessionProvider>? logger = null,
        IConfiguration? configuration = null)
    {
        _options = options;
        _egress = egress ?? Egress.PublicOnly;
        _clients = clients;
        _configuration = configuration;
        _logger = (ILogger?)logger ?? NullLogger<PlaywrightSessionProvider>.Instance;
        _managed = new ManagedBrowserSessions(options.Value, CreatePublicHttpClient, clock ?? TimeProvider.System, _logger);
    }

    public bool IsAppPage(string url) => _options.Value.IsAppPage(url);

    public Task<IBrowserPageSession> StartAsync(string accountId, string sessionId, CancellationToken ct)
    {
        if (_options.Value.PreferCloudSkyDive && TryResolveSkyDiveEndpoint(_configuration, out var wsUri, out var token))
        {
            return StartCloudSessionAsync(wsUri, token, ct);
        }

        return _managed.StartAsync(accountId, sessionId, ct);
    }

    public Task<IBrowserPageSession> StartCloudSessionAsync(Uri skyDiveWsUri, string computeEntitlementToken, CancellationToken ct)
        => PlaywrightPageSession.CreateCloudSessionAsync(skyDiveWsUri, computeEntitlementToken, _options.Value, ct);

    internal static bool TryResolveSkyDiveEndpoint(IConfiguration? config, out Uri wsUri, out string entitlementToken)
    {
        wsUri = null!;
        entitlementToken = config?["IntoChatOS:Cloud:ComputeEntitlementToken"]?.Trim() ?? string.Empty;
        var raw = config?["IntoChatOS:Cloud:SkyDiveWebSocketUrl"] ?? config?["IntoChatOS:Cloud:BaseUrl"];
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(entitlementToken) || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed)) { return false; }
        var scheme = parsed.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) || parsed.Scheme.Equals("wss", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
        var path = parsed.AbsolutePath.Contains("/compute/v1/skydive/session", StringComparison.OrdinalIgnoreCase) ? parsed.AbsolutePath : "/compute/v1/skydive/session";
        wsUri = new UriBuilder(parsed) { Scheme = scheme, Path = path }.Uri;
        return true;
    }

    public ValueTask DisposeAsync() => _managed.DisposeAsync();

    public async Task<IBrowserPageSession> AttachAsync(BrowserAttachment attachment, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var startup = PlaywrightSdk.Playwright.CreateAsync();
        PlaywrightSdk.IPlaywright playwright;
        try { playwright = await startup.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { _ = DisposeLateDriverAsync(startup); throw; }
        return await ConnectAttachedPageAsync(playwright, attachment, ct).ConfigureAwait(false);
    }

    internal static T SelectTarget<T>(IEnumerable<T> pages, Func<T, string> url, string sessionId)
    {
        var matches = pages.Where(page => url(page) == $"about:blank#intochat-os-{sessionId}").ToArray();
        if (matches.Length != 1) { throw new InvalidOperationException("The uniquely marked visible browser page was not found."); }
        return matches[0];
    }

    internal static async Task DisposeLateDriverAsync(Task<PlaywrightSdk.IPlaywright> startup)
    {
        await Task.WhenAny(startup).ConfigureAwait(false);
        if (startup.IsCompletedSuccessfully) { startup.Result.Dispose(); }
    }

    private HttpClient CreatePublicHttpClient()
        => _clients?.CreateClient(HttpClientName) ?? _egress.Client(HttpClientName);

    private async Task<IBrowserPageSession> ConnectAttachedPageAsync(PlaywrightSdk.IPlaywright playwright, BrowserAttachment attachment, CancellationToken ct)
    {
        try
        {
            using var cancelled = ct.Register(playwright.Dispose);
            var browser = await playwright.Chromium.ConnectOverCDPAsync($"http://127.0.0.1:{attachment.Port}", new() { Timeout = 15_000 }).WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var page = await SelectPageAsync(browser, attachment).WaitAsync(ct).ConfigureAwait(false);
            var session = new PlaywrightPageSession(playwright, browser, page, _options.Value, CreatePublicHttpClient(), logger: _logger);
            try { await session.InitializeAsync().WaitAsync(ct).ConfigureAwait(false); ct.ThrowIfCancellationRequested(); return session; }
            catch { await session.DisposeAsync().ConfigureAwait(false); throw; }
        }
        catch (Exception) when (ct.IsCancellationRequested) { playwright.Dispose(); throw new OperationCanceledException(ct); }
        catch { playwright.Dispose(); throw; }
    }

    private async Task<PlaywrightSdk.IPage> SelectPageAsync(PlaywrightSdk.IBrowser browser, BrowserAttachment attachment)
    {
        var pages = browser.Contexts.SelectMany(static c => c.Pages).ToArray();
        var targets = new Dictionary<string, PlaywrightSdk.IPage>(StringComparer.Ordinal);
        foreach (var page in pages) { targets[await TargetIdAsync(page).ConfigureAwait(false)] = page; }
        foreach (var entry in _targets) { if (entry.Key.Port == attachment.Port && !targets.ContainsKey(entry.Value)) { _targets.TryRemove(entry.Key, out _); } }
        var key = (attachment.Port, attachment.SessionId);
        var selected = ResolveSelectedPage(pages, targets, key, attachment.SessionId);
        if (_targets.Count >= 256 && !_targets.ContainsKey(key)) { throw new InvalidOperationException("Too many browser sessions."); }
        _targets[key] = await TargetIdAsync(selected).ConfigureAwait(false);
        return selected;
    }

    private PlaywrightSdk.IPage ResolveSelectedPage(
        PlaywrightSdk.IPage[] pages, Dictionary<string, PlaywrightSdk.IPage> targets, (int Port, string SessionId) key, string sessionId)
    {
        if (!_targets.TryGetValue(key, out var known)) { return SelectTarget(pages, static page => page.Url, sessionId); }
        if (targets.TryGetValue(known, out var selected)) { return selected; }
        _targets.TryRemove(key, out _);
        throw new InvalidOperationException("The previously attached visible page has closed.");
    }

    private static async Task<string> TargetIdAsync(PlaywrightSdk.IPage page)
    {
        var cdp = await page.Context.NewCDPSessionAsync(page).ConfigureAwait(false);
        try
        {
            var result = await cdp.SendAsync("Target.getTargetInfo").ConfigureAwait(false);
            return result!.Value.GetProperty("targetInfo").GetProperty("targetId").GetString()!;
        }
        finally { await cdp.DetachAsync().ConfigureAwait(false); }
    }
}
