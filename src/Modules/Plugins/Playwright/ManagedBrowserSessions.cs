using Microsoft.Extensions.Logging;
using PlaywrightSdk = Microsoft.Playwright;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

internal sealed partial class ManagedBrowserSessions(
    PlaywrightModuleOptions options,
    Func<HttpClient> createHttpClient,
    TimeProvider clock,
    ILogger? logger = null) : IAsyncDisposable
{
    private readonly SemaphoreSlim _managedGate = new(1, 1);
    private readonly Dictionary<string, ManagedWorker> _workers = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _reaper;
    private bool _stopped;

    public async Task<IBrowserPageSession> StartAsync(string accountId, string sessionId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        options.Validate();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _shutdown.Token);
        await _managedGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_stopped, this);
            _reaper ??= ReapAsync();
            var worker = await GetOrLaunchWorkerAsync(accountId, linked.Token).ConfigureAwait(false);
            if (worker.Sessions.Count >= options.MaxManagedSessionsPerAccount)
            {
                throw new InvalidOperationException("Managed browser session capacity is full for this account.");
            }
            return await OpenContextSessionAsync(accountId, sessionId, worker, linked.Token).ConfigureAwait(false);
        }
        finally { _managedGate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        if (_reaper is not null) { await _reaper.ConfigureAwait(false); }
        PlaywrightPageSession[] sessions;
        await _managedGate.WaitAsync().ConfigureAwait(false);
        try { _stopped = true; sessions = [.. _workers.Values.SelectMany(static w => w.Sessions)]; }
        finally { _managedGate.Release(); }
        foreach (var session in sessions) { await session.DisposeAsync().ConfigureAwait(false); }
        GC.SuppressFinalize(this);
    }

    private async Task<ManagedWorker> GetOrLaunchWorkerAsync(string accountId, CancellationToken ct)
    {
        if (_workers.TryGetValue(accountId, out var existing)) { return existing; }
        if (_workers.Count >= options.MaxManagedAccounts) { throw new InvalidOperationException("Managed browser account capacity is full."); }
        var startup = PlaywrightSdk.Playwright.CreateAsync();
        PlaywrightSdk.IPlaywright driver;
        try { driver = await startup.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { _ = PlaywrightSessionProvider.DisposeLateDriverAsync(startup); throw; }
        return await LaunchBrowserWorkerAsync(accountId, driver, ct).ConfigureAwait(false);
    }

    private async Task<ManagedWorker> LaunchBrowserWorkerAsync(string accountId, PlaywrightSdk.IPlaywright driver, CancellationToken ct)
    {
        try
        {
            using var cancelled = ct.Register(driver.Dispose);
            var browser = await driver.Chromium.LaunchAsync(new()
            {
                Headless = true,
                ChromiumSandbox = true,
                ExecutablePath = options.ChromiumExecutablePath,
                Timeout = 15_000,
                Proxy = new() { Server = "http://127.0.0.1:9", Bypass = "<-loopback>" },
                Args = ["--proxy-bypass-list=<-loopback>", "--force-webrtc-ip-handling-policy=disable_non_proxied_udp", "--disable-quic"],
            }).WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var worker = new ManagedWorker(driver, browser);
            _workers.Add(accountId, worker);
            return worker;
        }
        catch (Exception) when (ct.IsCancellationRequested) { driver.Dispose(); throw new OperationCanceledException(ct); }
        catch { driver.Dispose(); throw; }
    }

    private async Task<IBrowserPageSession> OpenContextSessionAsync(string accountId, string sessionId, ManagedWorker worker, CancellationToken ct)
    {
        PlaywrightSdk.IBrowserContext? context = null;
        PlaywrightPageSession? session = null;
        var registered = false;
        try
        {
            context = await worker.Browser.NewContextAsync(new() { AcceptDownloads = false, ServiceWorkers = PlaywrightSdk.ServiceWorkerPolicy.Block }).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var page = await context.NewPageAsync().ConfigureAwait(false);
            context.Page += (_, popup) => { if (popup != page) { _ = popup.CloseAsync(); } };
            var ownedContext = context;
            session = new PlaywrightPageSession(worker.Driver, worker.Browser, page, new PlaywrightModuleOptions(), createHttpClient(),
                () => registered ? ReleaseAsync(accountId, worker, ownedContext, session!) : ownedContext.CloseAsync(), logger);
            await session.InitializeAsync().ConfigureAwait(false);
            await page.GotoAsync($"about:blank#intochat-os-{sessionId}").ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            worker.Sessions.Add(session);
            registered = true;
            return session;
        }
        catch { await CleanupFailedSessionAsync(accountId, worker, context, session).ConfigureAwait(false); throw; }
    }

    private async Task CleanupFailedSessionAsync(string accountId, ManagedWorker worker, PlaywrightSdk.IBrowserContext? context, PlaywrightPageSession? session)
    {
        try
        {
            if (session is not null) { await session.DisposeAsync().ConfigureAwait(false); }
            else if (context is not null) { await context.CloseAsync().ConfigureAwait(false); }
        }
        finally
        {
            if (worker.Sessions.Count == 0) { _workers.Remove(accountId); await CloseWorkerAsync(worker).ConfigureAwait(false); }
        }
    }

    private async Task ReleaseAsync(string accountId, ManagedWorker worker, PlaywrightSdk.IBrowserContext context, PlaywrightPageSession session)
    {
        await Task.WhenAny(context.CloseAsync()).ConfigureAwait(false);
        await _managedGate.WaitAsync().ConfigureAwait(false);
        try
        {
            worker.Sessions.Remove(session);
            if (worker.Sessions.Count == 0 && _workers.TryGetValue(accountId, out var current) && ReferenceEquals(current, worker))
            {
                _workers.Remove(accountId);
                await CloseWorkerAsync(worker).ConfigureAwait(false);
            }
        }
        finally { _managedGate.Release(); }
    }

    private async Task ReapAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(_shutdown.Token).ConfigureAwait(false))
            {
                PlaywrightPageSession[] expired;
                await _managedGate.WaitAsync(_shutdown.Token).ConfigureAwait(false);
                try
                {
                    expired = _workers.Values.SelectMany(static worker => worker.Sessions)
                        .Where(page => !page.Connected || Environment.TickCount64 - page.LastActivity >= options.ManagedSessionIdleTimeout.TotalMilliseconds)
                        .ToArray();
                }
                finally { _managedGate.Release(); }
                foreach (var page in expired) { await page.DisposeAsync().ConfigureAwait(false); }
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            if (logger is not null) { DebugReaperStopped(logger); }
        }
    }

    private static async Task CloseWorkerAsync(ManagedWorker worker)
    {
        try { await Task.WhenAny(worker.Browser.CloseAsync()).ConfigureAwait(false); }
        finally { worker.Driver.Dispose(); }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Managed browser session reaper stopped on shutdown.")]
    private static partial void DebugReaperStopped(ILogger logger);

    private sealed class ManagedWorker(PlaywrightSdk.IPlaywright driver, PlaywrightSdk.IBrowser browser)
    {
        public PlaywrightSdk.IPlaywright Driver { get; } = driver;
        public PlaywrightSdk.IBrowser Browser { get; } = browser;
        public HashSet<PlaywrightPageSession> Sessions { get; } = [];
    }
}
