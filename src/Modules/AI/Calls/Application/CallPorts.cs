using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Modules.AI.Calls.Application;

public sealed record RoomJoinToken(string ServerUrl, string Token, string RoomName, string ParticipantIdentity);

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
    IReadOnlyList<string> ParticipantNames);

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
    Task DispatchAgentAsync(CallId roomId, string conversationId, CancellationToken ct);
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
        CancellationToken ct)
    {
        var room = await rooms.GetOrCreateAsync(callId, conversationId, ct).ConfigureAwait(false);
        var wasEmpty = room.HumanCount == 0;
        room.Join(human);
        await rooms.SaveAsync(room, ct).ConfigureAwait(false);

        if (wasEmpty)
        {
            await transport.DispatchAgentAsync(callId, conversationId, ct).ConfigureAwait(false);
        }

        return await transport.ConnectAsync(room, human, ct).ConfigureAwait(false);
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
            ParticipantNames: room.Participants.Select(static p => p.DisplayName).ToArray());
    }

    public async Task<CallInviteTicket> CreateInviteAsync(
        CallId callId,
        string conversationId,
        TimeSpan ttl,
        CancellationToken ct)
    {
        var room = await rooms.GetOrCreateAsync(callId, conversationId, ct).ConfigureAwait(false);
        var code = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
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
        await rooms.SaveAsync(room, ct).ConfigureAwait(false);

        if (wasEmpty)
        {
            await transport.DispatchAgentAsync(room.Id, room.ConversationId, ct).ConfigureAwait(false);
        }

        return await transport.ConnectAsync(room, guest, ct).ConfigureAwait(false);
    }
}
