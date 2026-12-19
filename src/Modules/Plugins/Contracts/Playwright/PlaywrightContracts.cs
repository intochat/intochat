using DigitalBrain.Contracts;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

public sealed record BrowserAttachment(int Port, string SessionId);

public sealed record BrowserSession(
    bool Connected,
    string? SessionId,
    string? Url,
    string? Title,
    bool Ready = false);

public sealed record BrowserObservation(string Url, string Title, string Text, BrowserLink[] Links);

public sealed record BrowserLink(string Text, string Url);

[DigitalBrain.Signal("playwright.ready")]
public sealed record BrowserReady(string SessionId) : DigitalBrain.Signal;

[DigitalBrain.Signal("playwright.unavailable")]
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

[NeuronAlias("playwright.page-tools"), DefaultNeuronType("playwright.page-tools")]
public interface IPageTools : IToolSource
{
    Task<PageToolsState> Configure(PageToolsSpec spec, CancellationToken ct = default);

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<PageToolsState> Read();
}

public sealed record PageToolsSpec(string Title, string Driver, string Api);

public sealed record PageToolsState(string Title, string Driver, string Api, bool Configured);

[DigitalBrain.Signal("playwright.page-tools-changed")]
public sealed record PageToolsChanged(PageToolsState State) : DigitalBrain.Signal;

[NeuronAlias("playwright"), DefaultNeuronType("playwright")]
public interface IPlaywright
{
    Task Start(CancellationToken ct = default);
    Task Stop(CancellationToken ct = default);
    Task Attach(BrowserAttachment attachment, CancellationToken ct = default);
    Task Detach(string sessionId, CancellationToken ct = default);
    Task<BrowserObservation> Navigate(string url, CancellationToken ct = default);
    Task<BrowserObservation> Snapshot(CancellationToken ct = default);
    Task<BrowserObservation> Click(string selector, CancellationToken ct = default);
    Task<BrowserObservation> Fill(string selector, string value, CancellationToken ct = default);
    Task<string> Evaluate(string expression, CancellationToken ct = default);
    Task<BrowserSession> Read();
}
