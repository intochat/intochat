using System.Text.RegularExpressions;
using IntoChat.Contracts;
using IntoChat.Modules.Flutter.WebBrowser.Signals;
using IntoChat.Modules.Microsoft.Playwright;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Flutter.WebBrowser;

[Neuron(UIVocabulary.WebBrowserType), Reentrant(Justification = "All state updates and driver operations are sequenced using monotonic _generation counters and idempotent connection transitions.")]
internal sealed partial class WebBrowserNeuron(ILogger<WebBrowserNeuron> logger)
    : UiNeuron<WebBrowserState>, IWebBrowser, IWebBrowserConnector
{
    private const int ReasonClip = 200;
    private const string KeepAlive = "session";
    private static readonly TimeSpan KeepAliveEvery = TimeSpan.FromMinutes(5);

    private string? _session;
    private int _port;
    private BrowserConnection _connection;
    private string _error = "";
    private string _actualUrl = "";
    private long _generation;
    private Task? _connecting;
    private Task? _disconnecting;

    private string DriverKey => Snapshot.PlaywrightKey ?? FullKey;
    private IPlaywright Driver => Brain.Get<IPlaywright>(PlainNeuronContracts.IdOf(typeof(IPlaywright), DriverKey));

    public async Task Configure(string playwrightKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playwrightKey);
        if (Snapshot.PlaywrightKey == playwrightKey) { return; }
        if (_session is not null && DriverKey != playwrightKey) { throw new InvalidOperationException("Disconnect the browser before changing its driver."); }
        var current = Snapshot;
        await Save(new() { Name = current.Name, Version = current.Version, Uri = current.Uri, Title = current.Title, PlaywrightKey = playwrightKey }, new BrowserConfigured(FullKey, playwrightKey));
    }

    public Task Connect(int port, string sessionId)
    {
        if (port is < 1024 or > 65535) { throw new ArgumentOutOfRangeException(nameof(port)); }
        ValidateSession(sessionId);
        if (_session == sessionId && _port == port && _connecting is { } connecting) { return connecting; }
        return _connecting = Attach(port, sessionId);
    }

    public async Task Disconnect(string sessionId)
    {
        ValidateSession(sessionId);
        if (_session != sessionId) { return; }
        var disconnecting = _disconnecting ??= Detach(sessionId);
        try { await disconnecting; }
        finally { if (_disconnecting == disconnecting) { _disconnecting = null; } }
    }

    public async Task Unavailable(string reason)
    {
        var clipped = (reason ?? "").Length > ReasonClip ? reason![..ReasonClip] : reason ?? "";
        await Observe(BrowserConnection.Unavailable, clipped);
        await Review();
    }

    public async Task Navigate(string uri, string? title = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Navigate requires an absolute http(s) URI.", nameof(uri));
        }

        var next = Snapshot;
        next.Name = FullKey;
        next.Version++;
        next.Uri = parsed.AbsoluteUri;
        next.Title = string.IsNullOrWhiteSpace(title) ? parsed.Host : title.Trim();
        await Save(next, new BrowserNavigated(FullKey, next.Uri));
        if (_session is not null) { await Show(next.Uri); }
    }

    [Orleans.Concurrency.ReadOnly]
    public Task<WebBrowserView> Read() => Task.FromResult(new WebBrowserView
    {
        Name = FullKey,
        Version = Snapshot.Version,
        Uri = Snapshot.Uri,
        Title = Snapshot.Title,
        Connection = _connection,
        Error = _error,
        ActualUrl = _actualUrl,
    });

    protected override async Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        if (_session is { } session)
        {
            try { await Driver.Detach(session, cancellationToken).WaitAsync(cancellationToken); }
            catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException or OperationCanceledException) { WarnDetachingDriverSession(logger, error); }
        }
    }

    private async Task Attach(int port, string sessionId)
    {
        var generation = ++_generation;
        _disconnecting = null;
        var repeated = _session == sessionId && _port == port;
        _session = sessionId;
        _port = port;
        if (!repeated) { await Observe(BrowserConnection.Waiting, ""); }
        Context.Timers.Start(KeepAlive, KeepAliveEvery, KeepAliveEvery, keepAlive: true);

        await AttachDriverAsync(generation, port, sessionId, repeated);
        if (generation != _generation) { return; }
        await Observe(BrowserConnection.Attached, "");
        await Show(Snapshot.Uri);
        if (generation == _generation) { await Publish(new BrowserConnected(FullKey, sessionId)); }
    }

    private async Task AttachDriverAsync(long generation, int port, string sessionId, bool repeated)
    {
        try
        {
            if (repeated && (await Driver.Read()).Ready) { return; }
            if (generation != _generation) { return; }
            await Driver.Attach(new(port, sessionId));
        }
        catch (Exception error)
        {
            if (generation == _generation)
            {
                _session = null;
                _port = 0;
                await Observe(BrowserConnection.Unavailable, error.Message);
                Context.Timers.Stop(KeepAlive);
                if (generation == _generation) { await Publish(new BrowserDisconnected(FullKey, sessionId)); }
            }
            throw;
        }
        finally { if (generation == _generation) { _connecting = null; } }
    }

    private async Task Show(string uri)
    {
        if (_session is null) { return; }
        try
        {
            var observed = uri.Length == 0 ? await Driver.Snapshot() : await Driver.Navigate(uri);
            _actualUrl = observed.Url;
            if (_connection is not BrowserConnection.Attached || _error.Length > 0) { await Observe(BrowserConnection.Attached, ""); }
        }
        catch (Exception error) when (error is IOException or HttpRequestException or InvalidOperationException or TimeoutException or OperationCanceledException)
        {
            LogBrowserShowFailed(logger, error, uri);
            await Observe(BrowserConnection.Failed, uri.Length == 0 ? error.Message : $"Browser could not load {uri}: {error.Message}");
            await Review();
        }
    }

    private async Task Detach(string sessionId)
    {
        var generation = ++_generation;
        _connecting = null;
        await Driver.Detach(sessionId);
        if (generation != _generation) { return; }
        _session = null;
        _port = 0;
        await Observe(BrowserConnection.Waiting, "");
        Context.Timers.Stop(KeepAlive);
        if (generation == _generation) { await Publish(new BrowserDisconnected(FullKey, sessionId)); }
    }

    private Task Observe(BrowserConnection connection, string error)
    {
        if (_connection == connection && _error == error) { return Task.CompletedTask; }
        _connection = connection;
        _error = error;
        if (connection is BrowserConnection.Waiting or BrowserConnection.Unavailable) { _actualUrl = ""; }
        return Task.CompletedTask;
    }

    private Task Review() => Publish(new BrowserObservationChanged(FullKey));

    private static void ValidateSession(string sessionId)
    {
        if (sessionId is null || !SessionHexRegex().IsMatch(sessionId))
        {
            throw new ArgumentException("A browser session must be 32 lowercase hexadecimal characters.", nameof(sessionId));
        }
    }

    [GeneratedRegex(@"\A[a-f0-9]{32}\z")]
    private static partial Regex SessionHexRegex();

    [LoggerMessage(Level = LogLevel.Warning, Message = "detaching the driver session while deactivating")]
    private static partial void WarnDetachingDriverSession(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Browser failed showing '{Uri}'.")]
    private static partial void LogBrowserShowFailed(ILogger logger, Exception error, string uri);
}
