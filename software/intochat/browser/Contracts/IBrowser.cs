using Orleans.Concurrency;

namespace IntoChat.Software.Browser.Contracts;

[GenerateSerializer, Immutable, Alias("browser.search.hit")]
public sealed record WebSearchHit(
    [property: Id(0)] string Title,
    [property: Id(1)] string Url,
    [property: Id(2)] string Snippet);

[GenerateSerializer, Immutable, Alias("browser.search.result")]
public sealed record WebSearchResult(
    [property: Id(0)] string Query,
    [property: Id(1)] string Provider,
    [property: Id(2)] WebSearchHit[] Hits);

internal sealed class WebSearchUnavailableException : InvalidOperationException
{
    public WebSearchUnavailableException()
        : base("All configured external web search providers failed.")
    {
    }

    public WebSearchUnavailableException(string message)
        : base(message)
    {
    }

    public WebSearchUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

[GenerateSerializer, Immutable, Alias("browser.reader.document")]
public sealed record WebPageDocument(
    [property: Id(0)] string Url,
    [property: Id(1)] string Title,
    [property: Id(2)] string MarkdownContent);

[GenerateSerializer, Immutable, Alias("browser.skydive.proposal")]
public sealed record SkyDiveActionProposal(
    [property: Id(0)] string Id,
    [property: Id(1)] string ActionKind,
    [property: Id(2)] string Target,
    [property: Id(3)] string Reason,
    [property: Id(4)] DateTimeOffset ProposedAtUtc,
    [property: Id(5)] bool Approved = false,
    [property: Id(6)] bool Rejected = false);

[GenerateSerializer, Immutable, Alias("browser.skydive.state")]
public sealed record SkyDiveState(
    [property: Id(0)] string CurrentUrl = "",
    [property: Id(1)] string? LastScreenshotCid = null,
    [property: Id(2)] bool IsPaused = false,
    [property: Id(3)] bool BargeInActive = false,
    [property: Id(4)] SkyDiveActionProposal? PendingProposal = null,
    [property: Id(5)] double CursorX = 0,
    [property: Id(6)] double CursorY = 0,
    [property: Id(7)] DateTimeOffset UpdatedAtUtc = default)
{
    public SkyDiveState()
        : this("", null, false, false, null, 0, 0, default)
    {
    }
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IWebSearch : INeuron
{
    const string TypeName = "intochat.browser.search";
    const string DefaultKey = "default";

    [ReadOnly]
    Task<WebSearchResult> SearchAsync(string query, int maxResults = 5, CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IWebReader : INeuron
{
    const string TypeName = "intochat.browser.reader";
    const string DefaultKey = "default";

    [ReadOnly]
    Task<WebPageDocument> ReadAsync(string url, CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface ISkyDiveSession : INeuron
{
    const string TypeName = "intochat.browser.skydive";
    const string DefaultKey = "default";

    Task<SkyDiveState> NavigateAsync(string url, CancellationToken ct = default);

    Task<SkyDiveState> ProposeActionAsync(string actionKind, string target, string reason, CancellationToken ct = default);

    Task<SkyDiveState> ApproveProposalAsync(string proposalId, CancellationToken ct = default);

    Task<SkyDiveState> BargeInAsync(CancellationToken ct = default);

    Task<SkyDiveState> MoveCursorAsync(double x, double y, CancellationToken ct = default);

    [ReadOnly]
    Task<SkyDiveState> ReadStateAsync(CancellationToken ct = default);
}

[NeuronAlias("app.browser"), DefaultNeuronType("app.browser")]
public interface IBrowserScreen : IntoChat.Sdk.UI.Screens.IScreen;
