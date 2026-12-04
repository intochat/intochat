using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Modules.AI.Calls.Application;

public sealed record RoomJoinToken(string ServerUrl, string Token, string RoomName, string ParticipantIdentity);

public interface ICallRoomRepository
{
    Task<CallRoom> GetOrCreateAsync(CallId callId, string conversationId, CancellationToken ct);
    Task<CallRoom?> FindAsync(CallId callId, CancellationToken ct);
    Task SaveAsync(CallRoom room, CancellationToken ct);
}

public interface IMediaRoomPort
{
    Task<RoomJoinToken> IssueJoinTokenAsync(CallId roomId, Participant participant, CancellationToken ct);
    Task DispatchAgentAsync(CallId roomId, string conversationId, CancellationToken ct);
}

public sealed class JoinCallHandler(ICallRoomRepository rooms, IMediaRoomPort media)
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
            await media.DispatchAgentAsync(callId, conversationId, ct).ConfigureAwait(false);
        }

        return await media.IssueJoinTokenAsync(callId, human, ct).ConfigureAwait(false);
    }

    public async Task LeaveAsync(CallId callId, ParticipantId participantId, CancellationToken ct)
    {
        var room = await rooms.FindAsync(callId, ct).ConfigureAwait(false);
        if (room is null) { return; }

        room.Leave(participantId);
        await rooms.SaveAsync(room, ct).ConfigureAwait(false);
    }
}
