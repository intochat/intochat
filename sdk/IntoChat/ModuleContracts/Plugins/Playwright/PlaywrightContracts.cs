using IntoChat.Contracts;
using IntoChat.Modules.Tools;

namespace IntoChat.Modules.Microsoft.Playwright;

public sealed record BrowserAttachment(int Port, string SessionId);

public sealed record BrowserSession(
    bool Connected,
    string? SessionId,
    string? Url,
    string? Title,
    bool Ready = false);

public sealed record BrowserObservation(string Url, string Title, string Text, BrowserLink[] Links);

public sealed record BrowserLink(string Text, string Url);

[IntoChat.Signal("playwright.ready")]
public sealed record BrowserReady(string SessionId) : DigitalBrain.Signal;

[IntoChat.Signal("playwright.unavailable")]
public sealed record BrowserUnavailable(string SessionId) : DigitalBrain.Signal;

public sealed class BrowserNotConnectedException()
    : InvalidOperationException("The browser is not connected. Open or reconnect the browser and retry.");

public interface IBrowserSessionProvider
{
    Task<IBrowserPageSession> StartAsync(string accountId, string sessionId, CancellationToken ct)
        => throw new NotSupportedException("Managed browsing is not configured.");

    Task<IBrowserPageSession> AttachAsync(BrowserAttachment attachment, CancellationToken ct);

    bool IsAppPage(string url) => false;
}

public interface IBrowserPageSession : IAsyncDisposable
{
    bool Connected { get; }
    string? Url { get; }
    string? Title { get; }
    Task<BrowserObservation> NavigateAsync(string url, CancellationToken ct);
    Task<BrowserObservation> SnapshotAsync(CancellationToken ct);
    Task<BrowserObservation> ClickAsync(string selector, CancellationToken ct);
    Task<BrowserObservation> FillAsync(string selector, string value, CancellationToken ct);
    Task<string> EvaluateAsync(string expression, CancellationToken ct);
}
