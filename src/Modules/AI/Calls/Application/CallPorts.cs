using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Modules.AI.Calls.Application;

public sealed record AgentDispatchResult(bool Dispatched, string? Error = null);

public sealed record RoomJoinToken(
    string ServerUrl,
    string Token,
    string RoomName,
    string ParticipantIdentity,
    bool AgentDispatched = false,
    string? AgentDispatchError = null);

public sealed record CallInviteTicket(
    string RoomId,
    string InviteCode,
    string JoinPath,
    DateTimeOffset ExpiresAtUtc);

public sealed record CallRoomStatus(
    string RoomId,
    string ConversationId,
    int HumanCount,
    bool IsActive,
    IReadOnlyList<string> ParticipantNames,
    bool IncludeIno = true,
    bool AgentDispatched = false,
    string? AgentDispatchError = null);

public interface ICallRoomRepository
{
    Task<CallRoom> GetOrCreateAsync(CallId callId, string conversationId, CancellationToken ct);
    Task<CallRoom?> FindAsync(CallId callId, CancellationToken ct);
    Task<CallRoom?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct);
    Task SaveAsync(CallRoom room, CancellationToken ct);
}

/// <summary>
/// Transport-agnostic port for connecting a participant to a call (LiveKit SFU, Cloud, or future P2P).
/// </summary>
public interface ICallTransport
{
    Task<RoomJoinToken> ConnectAsync(CallRoom room, Participant participant, CancellationToken ct);
    Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct);
}

public interface IMediaRoomPort : ICallTransport
{
    Task<RoomJoinToken> IssueJoinTokenAsync(CallId roomId, Participant participant, CancellationToken ct);

    Task<RoomJoinToken> ICallTransport.ConnectAsync(CallRoom room, Participant participant, CancellationToken ct)
        => IssueJoinTokenAsync(room.Id, participant, ct);
}

public sealed class JoinCallHandler(ICallRoomRepository rooms, ICallTransport transport)
{
    public async Task<RoomJoinToken> HandleAsync(
        CallId callId,
        string conversationId,
        Participant human,
        CancellationToken ct,
        bool? includeIno = null,
        string? brainId = null)
    {
        var room = await rooms.GetOrCreateAsync(callId, conversationId, ct).ConfigureAwait(false);
        if (includeIno.HasValue)
        {
            room.SetIncludeIno(includeIno.Value);
        }

        var wasEmpty = room.HumanCount == 0;
        room.Join(human);

        if (room.IncludeIno && (wasEmpty || !room.AgentDispatched))
        {
            var resolvedBrain = string.IsNullOrWhiteSpace(brainId) ? human.Id.Value : brainId.Trim();
            var dispatch = await transport.DispatchAgentAsync(callId, resolvedBrain, conversationId, ct).ConfigureAwait(false);
            room.MarkAgentDispatched(dispatch.Dispatched, dispatch.Error);
        }

        await rooms.SaveAsync(room, ct).ConfigureAwait(false);

        var token = await transport.ConnectAsync(room, human, ct).ConfigureAwait(false);
        return token with
        {
            AgentDispatched = room.AgentDispatched,
            AgentDispatchError = room.AgentDispatchError,
        };
    }

    public async Task LeaveAsync(CallId callId, ParticipantId participantId, CancellationToken ct)
    {
        var room = await rooms.FindAsync(callId, ct).ConfigureAwait(false);
        if (room is null) { return; }

        room.Leave(participantId);
        await rooms.SaveAsync(room, ct).ConfigureAwait(false);
    }

    public async Task<CallRoomStatus?> GetRoomStatusAsync(CallId callId, CancellationToken ct)
    {
        var room = await rooms.FindAsync(callId, ct).ConfigureAwait(false);
        if (room is null) { return null; }

        return new CallRoomStatus(
            RoomId: room.Id.Value,
            ConversationId: room.ConversationId,
            HumanCount: room.HumanCount,
            IsActive: room.HumanCount > 0,
            ParticipantNames: room.Participants.Select(static p => p.DisplayName).ToArray(),
            IncludeIno: room.IncludeIno,
            AgentDispatched: room.AgentDispatched,
            AgentDispatchError: room.AgentDispatchError);
    }

    public async Task<CallInviteTicket> CreateInviteAsync(
        CallId callId,
        string conversationId,
        TimeSpan ttl,
        CancellationToken ct)
    {
        var room = await rooms.GetOrCreateAsync(callId, conversationId, ct).ConfigureAwait(false);
        var randomHex = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var code = $"{room.Id.Value}.{randomHex}";
        var expiresAt = DateTimeOffset.UtcNow.Add(ttl <= TimeSpan.Zero ? TimeSpan.FromHours(2) : ttl);
        var invite = room.IssueInvite(code, expiresAt);
        await rooms.SaveAsync(room, ct).ConfigureAwait(false);

        return new CallInviteTicket(
            RoomId: room.Id.Value,
            InviteCode: invite.Code,
            JoinPath: $"/join/{invite.Code}",
            ExpiresAtUtc: invite.ExpiresAtUtc);
    }

    public async Task<RoomJoinToken?> JoinByInviteAsync(
        string inviteCode,
        string displayName,
        CancellationToken ct)
    {
        var room = await rooms.FindByInviteCodeAsync(inviteCode, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
        if (room is null) { return null; }

        var guestId = ParticipantId.From($"guest-{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}");
        var guest = new Participant(guestId, string.IsNullOrWhiteSpace(displayName) ? "Guest" : displayName.Trim(), ParticipantKind.Human);
        var wasEmpty = room.HumanCount == 0;
        room.Join(guest);

        if (room.IncludeIno && (wasEmpty || !room.AgentDispatched))
        {
            var dispatch = await transport.DispatchAgentAsync(room.Id, guestId.Value, room.ConversationId, ct).ConfigureAwait(false);
            room.MarkAgentDispatched(dispatch.Dispatched, dispatch.Error);
        }

        await rooms.SaveAsync(room, ct).ConfigureAwait(false);

        var token = await transport.ConnectAsync(room, guest, ct).ConfigureAwait(false);
        return token with
        {
            AgentDispatched = room.AgentDispatched,
            AgentDispatchError = room.AgentDispatchError,
        };
    }
}
