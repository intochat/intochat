using IntoChat.Contracts;
using Orleans;

namespace IntoChat.Browser.Contracts;

[GenerateSerializer, Alias("intochat.browser.skydive-proposal")]
public sealed record SkyDiveActionProposal(
    [property: Id(0)] string ProposalId,
    [property: Id(1)] string ActionKind,
    [property: Id(2)] string Target,
    [property: Id(3)] string Reason,
    [property: Id(4)] DateTimeOffset ProposedAtUtc,
    [property: Id(5)] bool Approved = false,
    [property: Id(6)] bool Rejected = false);

[GenerateSerializer, Alias("intochat.browser.skydive-state")]
public sealed record SkyDiveState(
    [property: Id(0)] string CurrentUrl,
    [property: Id(1)] double CursorX,
    [property: Id(2)] double CursorY,
    [property: Id(3)] bool IsPaused,
    [property: Id(4)] bool BargeInActive,
    [property: Id(5)] SkyDiveActionProposal? PendingProposal,
    [property: Id(6)] DateTimeOffset UpdatedAtUtc);

[NeuronAlias("browser.skydive"), DefaultNeuronType("browser.skydive"), DefaultNeuronKey("default")]
public interface ISkyDiveSession : IGrainWithStringKey
{
    Task<SkyDiveState> GetState(CancellationToken ct = default);

    Task<SkyDiveState> Navigate(string url, CancellationToken ct = default);

    Task<SkyDiveState> MoveCursor(double x, double y, CancellationToken ct = default);

    Task<SkyDiveState> ProposeAction(string actionKind, string target, string reason, CancellationToken ct = default);

    Task<SkyDiveState> ApproveProposal(string proposalId, CancellationToken ct = default);

    Task<SkyDiveState> RejectProposal(string proposalId, CancellationToken ct = default);

    Task<SkyDiveState> BargeIn(CancellationToken ct = default);

    Task<SkyDiveState> Resume(CancellationToken ct = default);
}
