using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using Orleans;

namespace IntoChat.Software.Calls.Contracts;

[GenerateSerializer]
public sealed record CallRecordParticipantDto(
    [property: Id(0)] string BrainId,
    [property: Id(1)] string? Account,
    [property: Id(2)] string DisplayName,
    [property: Id(3)] string Role)
{
    public const string RoleHost = "host";
    public const string RoleParticipant = "participant";
    public const string RoleGuest = "guest";
    public bool IsRegistered => !string.IsNullOrWhiteSpace(BrainId);
}

[GenerateSerializer]
public sealed record CallRecordDto(
    [property: Id(0)] string CallId,
    [property: Id(1)] string HostBrain,
    [property: Id(2)] string ConversationId,
    [property: Id(3)] DateTimeOffset StartedAt,
    [property: Id(4)] DateTimeOffset EndedAt,
    [property: Id(5)] string Media,
    [property: Id(6)] CallRecordParticipantDto[] Participants,
    [property: Id(7)] CallTranscriptLine[] Transcript,
    [property: Id(8)] string? Summary);

[GenerateSerializer]
public sealed record CallShareDto(
    [property: Id(0)] string ShareId,
    [property: Id(1)] string CallId,
    [property: Id(2)] string HostBrain,
    [property: Id(3)] string ToBrain,
    [property: Id(4)] string ToAccount,
    [property: Id(5)] DateTimeOffset CreatedAt);

[GenerateSerializer]
public sealed record CallArchiveItem(
    [property: Id(0)] string CallId,
    [property: Id(1)] string HostBrain,
    [property: Id(2)] string ConversationId,
    [property: Id(3)] DateTimeOffset StartedAt,
    [property: Id(4)] DateTimeOffset EndedAt,
    [property: Id(5)] string Media,
    [property: Id(6)] string[] Participants,
    [property: Id(7)] int LineCount,
    [property: Id(8)] string? Summary);

[NeuronAlias(ICallArchive.Type), DefaultNeuronType(ICallArchive.Type), DefaultNeuronKey(DefaultKey), Shareable]
public interface ICallArchive : Orleans.IGrainWithStringKey
{
    const string Type = "ai.call-archive";
    const string DefaultKey = "default";
    const int MaxRecords = 200;
    const int MaxShares = 1_000;

    static NeuronId IdOf(BrainId brain) => new(brain, Type, DefaultKey);

    [Shared] Task SaveHostedAsync(CallRecordDto record, CallShareDto[] shares, CancellationToken ct = default);
    [Shared] Task ImportAsync(CallRecordDto record, CancellationToken ct = default);
    [Shared, Orleans.Concurrency.ReadOnly] Task<CallShareDto[]> PendingForAsync(BrainId participant, CancellationToken ct = default);
    [Shared, Orleans.Concurrency.ReadOnly] Task<CallRecordDto?> ReadForAsync(string callId, BrainId participant, CancellationToken ct = default);
    [Shared] Task MarkDeliveredAsync(string shareId, CancellationToken ct = default);
    [Shared, Orleans.Concurrency.ReadOnly] Task<CallArchiveItem[]> ListAsync(int take = 50, CancellationToken ct = default);
    [Shared, Orleans.Concurrency.ReadOnly] Task<CallRecordDto?> ReadAsync(string callId, CancellationToken ct = default);
}
