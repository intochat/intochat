using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Calls;

/// <summary>One person in a call, as the call record remembers them.</summary>
public sealed record CallRecordParticipantDto(
    string BrainId,
    string? Account,
    string DisplayName,
    string Role)
{
    public const string RoleHost = "host";
    public const string RoleParticipant = "participant";
    public const string RoleGuest = "guest";

    public bool IsRegistered => !string.IsNullOrWhiteSpace(BrainId);
}

/// <summary>
/// The call as an artifact: the durable transcript, who was in it, and the summary. The host brain
/// writes it once; every registered participant receives a share and indexes its own memory.
/// </summary>
public sealed record CallRecordDto(
    string CallId,
    string HostBrain,
    string ConversationId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    string Media,
    CallRecordParticipantDto[] Participants,
    CallTranscriptLine[] Transcript,
    string? Summary);

/// <summary>One record addressed to one registered participant brain.</summary>
public sealed record CallShareDto(
    string ShareId,
    string CallId,
    string HostBrain,
    string ToBrain,
    string ToAccount,
    DateTimeOffset CreatedAt);

/// <summary>Lightweight row for the local call archive list.</summary>
public sealed record CallArchiveItem(
    string CallId,
    string HostBrain,
    string ConversationId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    string Media,
    string[] Participants,
    int LineCount,
    string? Summary);

/// <summary>
/// The call archive of one brain: records it hosted and records shared with it. Writes are local
/// (the host records a hosted call, a participant imports a delivered share); cross-brain reads are
/// the host-side share inbox a participant pulls from.
/// </summary>
[NeuronAlias(ICallArchive.Type), DefaultNeuronType(ICallArchive.Type), DefaultNeuronKey(DefaultKey), Shareable]
public interface ICallArchive
{
    const string Type = "ai.call-archive";
    const string DefaultKey = "default";
    const int MaxRecords = 200;
    const int MaxShares = 1_000;

    static NeuronId IdOf(BrainId brain) => new(brain, Type, DefaultKey);

    /// <summary>The host records a call it hosted and enqueues one share per registered participant.</summary>
    [Shared]
    Task SaveHostedAsync(CallRecordDto record, CallShareDto[] shares, CancellationToken ct = default);

    /// <summary>A participant stores a record delivered to its own brain.</summary>
    [Shared]
    Task ImportAsync(CallRecordDto record, CancellationToken ct = default);

    /// <summary>Shares addressed to <paramref name="participant"/> that have not been delivered yet.</summary>
    [Shared, ReadOnlyCall]
    Task<CallShareDto[]> PendingForAsync(BrainId participant, CancellationToken ct = default);

    /// <summary>Reads a hosted record for a participant that has a pending share for it.</summary>
    [Shared, ReadOnlyCall]
    Task<CallRecordDto?> ReadForAsync(string callId, BrainId participant, CancellationToken ct = default);

    /// <summary>Marks a share delivered (idempotent).</summary>
    [Shared]
    Task MarkDeliveredAsync(string shareId, CancellationToken ct = default);

    /// <summary>This brain's recent calls, newest first.</summary>
    [Shared, ReadOnlyCall]
    Task<CallArchiveItem[]> ListAsync(int take = 50, CancellationToken ct = default);

    /// <summary>One record stored in this brain.</summary>
    [Shared, ReadOnlyCall]
    Task<CallRecordDto?> ReadAsync(string callId, CancellationToken ct = default);
}
