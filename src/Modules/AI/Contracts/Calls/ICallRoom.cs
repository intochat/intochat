using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Calls;

[NeuronAlias(ICallRoom.Type), DefaultNeuronType(ICallRoom.Type), Shareable]
public interface ICallRoom
{
    const string Type = "ai.call-room";
    static NeuronId IdOf(BrainId hostBrain, string roomId) => new(hostBrain, Type, roomId);

    [Shared, ReadOnlyCall]
    Task<CallRoomSnapshot?> GetSnapshotAsync(CancellationToken ct = default);

    [Shared]
    Task<CallRoomSnapshot> ConfigureAsync(
        string conversationId,
        bool includeIno,
        CallMediaKind media = CallMediaKind.Audio,
        CancellationToken ct = default);

    [Shared]
    Task<CallRoomJoinResult> JoinAsync(
        string conversationId,
        string participantId,
        string displayName,
        bool isHuman,
        bool? includeIno = null,
        string? inviteCode = null,
        CancellationToken ct = default);

    [Shared]
    Task LeaveAsync(string participantId, CancellationToken ct = default);

    /// <summary>Brings the assistant into a room started without it, replacing the scribe. Host only.</summary>
    [Shared]
    Task<CallRoomSnapshot> IncludeInoAsync(CancellationToken ct = default);

    Task MarkAgentDispatchedAsync(bool dispatched, string? error = null, CancellationToken ct = default);

    [Shared]
    Task<CallRoomInvite> IssueInviteAsync(
        string conversationId,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct = default);

    [Shared, ReadOnlyCall]
    Task<bool> IsInviteValidAsync(string code, DateTimeOffset nowUtc, CancellationToken ct = default);

    [Shared, ReadOnlyCall]
    Task<bool> ShouldInoRespond(string? transcript, bool pushToAsk, int? fallbackHumanCount = null, CancellationToken ct = default);

    /// <summary>
    /// The durable transcript of this call, read through the room so the room's own participant/friend
    /// check authorizes it. Host, friends and invited participants may read.
    /// </summary>
    [Shared, ReadOnlyCall]
    Task<CallTranscriptLine[]> ReadTranscriptAsync(int skip = 0, int take = 500, CancellationToken ct = default);
}
