using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Calls;

public sealed record CallRecordParticipantDto(string BrainId, string? Account, string DisplayName, string Role)
{
    public const string RoleHost = "host";
    public const string RoleParticipant = "participant";
    public const string RoleGuest = "guest";
    public bool IsRegistered => !string.IsNullOrWhiteSpace(BrainId);
}

public sealed record CallRecordDto(
    string CallId, string HostBrain, string ConversationId, DateTimeOffset StartedAt, DateTimeOffset EndedAt,
    string Media, CallRecordParticipantDto[] Participants, CallTranscriptLine[] Transcript, string? Summary);

public sealed record CallShareDto(string ShareId, string CallId, string HostBrain, string ToBrain, string ToAccount, DateTimeOffset CreatedAt);

public sealed record CallArchiveItem(
    string CallId, string HostBrain, string ConversationId, DateTimeOffset StartedAt, DateTimeOffset EndedAt,
    string Media, string[] Participants, int LineCount, string? Summary);

[NeuronAlias(ICallArchive.Type), DefaultNeuronType(ICallArchive.Type), DefaultNeuronKey(DefaultKey), Shareable]
public interface ICallArchive
{
    const string Type = "ai.call-archive";
    const string DefaultKey = "default";
    const int MaxRecords = 200;
    const int MaxShares = 1_000;

    static NeuronId IdOf(BrainId brain) => new(brain, Type, DefaultKey);

    [Shared] Task SaveHostedAsync(CallRecordDto record, CallShareDto[] shares, CancellationToken ct = default);
    [Shared] Task ImportAsync(CallRecordDto record, CancellationToken ct = default);
    [Shared, ReadOnlyCall] Task<CallShareDto[]> PendingForAsync(BrainId participant, CancellationToken ct = default);
    [Shared, ReadOnlyCall] Task<CallRecordDto?> ReadForAsync(string callId, BrainId participant, CancellationToken ct = default);
    [Shared] Task MarkDeliveredAsync(string shareId, CancellationToken ct = default);
    [Shared, ReadOnlyCall] Task<CallArchiveItem[]> ListAsync(int take = 50, CancellationToken ct = default);
    [Shared, ReadOnlyCall] Task<CallRecordDto?> ReadAsync(string callId, CancellationToken ct = default);
}
