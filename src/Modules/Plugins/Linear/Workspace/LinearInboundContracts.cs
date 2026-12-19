using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;

namespace IntoChat.OS.Modules.Linear;

[GenerateSerializer, Alias("linear.hook-delivery")]
internal sealed record LinearHookDelivery([property: Id(0)] string Hook, [property: Id(1)] string DeliveryId, [property: Id(2)] byte[] Body, [property: Id(3)] string? Signature);

[NeuronAlias("linear.inbound"), DefaultNeuronType(LinearModule.ManifestName)]
internal interface ILinearInbound
{
    Task<WebhookOutcome> AcceptHook(LinearHookDelivery delivery, CancellationToken cancellationToken = default);
    Task RefreshHook(bool force);
    Task<bool> RebindMcp();
    Task RetryRevoke();
    Task<string?> BeginSignIn(CancellationToken cancellationToken = default);
    Task<LinearConnectionView> Sync(CancellationToken cancellationToken = default);
    [ReadOnlyCall] Task<LinearConnectionView> ReadConnection(CancellationToken cancellationToken = default);
    [ReadOnlyCall] Task<LinearTwinResult> Query(LinearTwinOp op, CancellationToken ct = default);
    Task<LinearTwinResult> Mutate(LinearTwinOp op, CancellationToken ct = default);
}

internal enum LinearTwinOpKind { ReadIssue, ReadProject, ReadTeam, CreateIssue, TransitionIssue, UpdateIssueSpec, AssignIssue, CreateComment, EnsureMilestone }

[GenerateSerializer, Alias("linear.twin-op")]
internal sealed record LinearTwinOp(
    [property: Id(0)] LinearTwinOpKind Kind, [property: Id(1)] string Key = "", [property: Id(2)] string? TextA = null,
    [property: Id(3)] string? TextB = null, [property: Id(4)] string? TextC = null, [property: Id(5)] string? TextD = null,
    [property: Id(6)] string? TextE = null, [property: Id(7)] int Priority = 0, [property: Id(8)] string[]? Items = null);

[GenerateSerializer, Alias("linear.twin-result")]
internal sealed record LinearTwinResult(
    [property: Id(0)] LinearIssueState? Issue = null, [property: Id(1)] LinearProjectState? Project = null,
    [property: Id(2)] LinearTeamState? Team = null, [property: Id(3)] LinearCommentEntry? Comment = null, [property: Id(4)] LinearMilestoneSummary? Milestone = null);
