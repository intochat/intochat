using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Software.Calls.Contracts;

[NeuronAlias(ICallRoom.Type), DefaultNeuronType(ICallRoom.Type), Shareable]
public interface ICallRoom : Orleans.IGrainWithStringKey
{
    const string Type = "ai.call-room";
    static NeuronId IdOf(BrainId hostBrain, string roomId) => new(hostBrain, Type, roomId);

    [Shared, Orleans.Concurrency.ReadOnly] Task<CallRoomSnapshot?> GetSnapshotAsync(CancellationToken ct = default);
    [Shared] Task<CallRoomSnapshot> ConfigureAsync(string conversationId, bool includeIno, CallMediaKind media = CallMediaKind.Audio, CancellationToken ct = default);
    [Shared]
    Task<CallRoomJoinResult> JoinAsync(
        string conversationId, string participantId, string displayName, bool isHuman,
        bool? includeIno = null, string? inviteCode = null, CancellationToken ct = default);
    [Shared] Task LeaveAsync(string participantId, CancellationToken ct = default);
    [Shared] Task<CallRoomSnapshot> IncludeInoAsync(CancellationToken ct = default);
    Task MarkAgentDispatchedAsync(bool dispatched, string? error = null, CancellationToken ct = default);
    [Shared] Task<CallRoomInvite> IssueInviteAsync(string conversationId, string code, DateTimeOffset expiresAtUtc, CancellationToken ct = default);
    [Shared, Orleans.Concurrency.ReadOnly] Task<bool> IsInviteValidAsync(string code, DateTimeOffset nowUtc, CancellationToken ct = default);
    [Shared, Orleans.Concurrency.ReadOnly] Task<bool> ShouldInoRespond(string? transcript, bool pushToAsk, int? fallbackHumanCount = null, CancellationToken ct = default);
    [Shared, Orleans.Concurrency.ReadOnly] Task<CallTranscriptLine[]> ReadTranscriptAsync(int skip = 0, int take = 500, CancellationToken ct = default);
}
