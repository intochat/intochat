using System.Text.RegularExpressions;
using IntoChat.Contracts;
using IntoChat.UI.Protocol.WebBrowser.Signals;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.UI.Protocol.WebBrowser;

internal interface IWebBrowserGrain : IWebBrowser, IWebBrowserConnector, IGrainWithStringKey;

[GrainType(UIVocabulary.WebBrowserType), global::Orleans.Concurrency.Reentrant]
internal sealed partial class WebBrowserNeuron(
    [PersistentState("web-browser", "brain-state")] IPersistentState<WebBrowserState> state,
    ILogger<WebBrowserNeuron> logger)
    : UiNeuron<WebBrowserState>(state), IWebBrowserGrain
{
    private const int ReasonClip = 200;

    private string? _session;
    private BrowserConnection _connection;
    private string _error = "";
    private string _actualUrl = "";

    public async Task Configure(string playwrightKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playwrightKey);
        if (Snapshot.PlaywrightKey == playwrightKey) { return; }
        if (_session is not null && (Snapshot.PlaywrightKey ?? FullKey) != playwrightKey)
        {
            throw new InvalidOperationException("Disconnect the browser before changing its driver.");
        }
        var current = Snapshot;
        await Save(new() { Name = current.Name, Version = current.Version, Uri = current.Uri, Title = current.Title, PlaywrightKey = playwrightKey }, new BrowserConfigured(FullKey, playwrightKey));
    }

    public async Task Connect(int port, string sessionId)
    {
        if (port is < 1024 or > 65535) { throw new ArgumentOutOfRangeException(nameof(port)); }
        ValidateSession(sessionId);
        _ = logger;
        _session = sessionId;
        _actualUrl = Snapshot.Uri;
        await Observe(BrowserConnection.Attached, "");
        await Publish(new BrowserConnected(FullKey, sessionId));
    }

    public async Task Disconnect(string sessionId)
    {
        ValidateSession(sessionId);
        if (_session != sessionId) { return; }
        _session = null;
        await Observe(BrowserConnection.Waiting, "");
        await Publish(new BrowserDisconnected(FullKey, sessionId));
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
        if (_session is not null) { _actualUrl = next.Uri; }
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
}
