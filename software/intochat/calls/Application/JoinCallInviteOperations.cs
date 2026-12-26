using IntoChat.Software.Calls.Contracts;
using System.Security.Cryptography;
using IntoChat.Software.Calls.Domain;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Software.Calls.Application;

internal static class JoinCallInviteOperations
{
    internal static async Task<CallInviteTicket> CreateInviteAsync(
        ICallRoomRepository rooms,
        IConfiguration? configuration,
        CallId callId,
        string conversationId,
        TimeSpan ttl,
        BrainId resolvedHost,
        CancellationToken ct,
        TimeProvider? clock = null)
    {
        var randomHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var code = CallInviteCode.Format(resolvedHost.Value, callId, randomHex);
        var expiresAt = (clock ?? TimeProvider.System).GetUtcNow().Add(ttl <= TimeSpan.Zero ? TimeSpan.FromHours(2) : ttl);
        var invite = await rooms.IssueInviteAsync(resolvedHost, callId, conversationId, code, expiresAt, ct).ConfigureAwait(false);
        return new CallInviteTicket(callId.Value, invite.Code, JoinPathFor(configuration, invite.Code), invite.ExpiresAtUtc);
    }

    internal static async Task<RoomJoinToken?> JoinByInviteAsync(
        ICallRoomRepository rooms, ICallTransport transport, IInoCallAgentHost? agentHost, string inviteCode, string displayName,
        ParticipantId? authenticatedParticipantId, Func<BrainId, CallId, string, bool, CancellationToken, Task<AgentDispatchResult>> joinInoAgentAsync,
        Func<ParticipantId?, BrainId, CancellationToken, Task> syncGuestArchiveAsync, CancellationToken ct, TimeProvider? clock = null)
    {
        if (string.IsNullOrWhiteSpace(inviteCode)) { return null; }
        var trimmed = inviteCode.Trim();
        var existing = await rooms.FindByInviteCodeAsync(trimmed, (clock ?? TimeProvider.System).GetUtcNow(), ct).ConfigureAwait(false);
        if (existing is null) { return null; }

        var participantId = authenticatedParticipantId ?? ParticipantId.From($"guest-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}");
        var participant = new Participant(participantId, string.IsNullOrWhiteSpace(displayName) ? "Guest" : displayName.Trim(), ParticipantKind.Human);
        var (hostBrain, roomId) = ResolveInviteTarget(trimmed, existing);
        var (room, wasEmpty) = await rooms.JoinParticipantAsync(hostBrain, roomId, existing.ConversationId, participant, includeIno: null, inviteCode: trimmed, ct).ConfigureAwait(false);
        var (dispatched, dispatchError) = await MaybeDispatchInviteHostAsync(
            rooms, agentHost, authenticatedParticipantId, hostBrain, room, wasEmpty, joinInoAgentAsync, ct).ConfigureAwait(false);
        var token = await transport.ConnectAsync(CallId.From(room.RoomId), participant, ct).ConfigureAwait(false);
        await syncGuestArchiveAsync(authenticatedParticipantId, hostBrain, ct).ConfigureAwait(false);
        return token with { AgentDispatched = dispatched, AgentDispatchError = dispatchError, HostBrain = hostBrain.Value, CanSummonIno = true };
    }

    private static async Task<(bool Dispatched, string? Error)> MaybeDispatchInviteHostAsync(
        ICallRoomRepository rooms,
        IInoCallAgentHost? agentHost,
        ParticipantId? authenticatedParticipantId,
        BrainId hostBrain,
        CallRoomSnapshot room,
        bool wasEmpty,
        Func<BrainId, CallId, string, bool, CancellationToken, Task<AgentDispatchResult>> joinInoAgentAsync,
        CancellationToken ct)
    {
        var isHost = authenticatedParticipantId is { } auth && string.Equals(auth.Value, hostBrain.Value, StringComparison.Ordinal);
        if (!isHost || agentHost is null || (!wasEmpty && room.AgentDispatched))
        {
            return (room.AgentDispatched, room.AgentDispatchError);
        }

        var dispatch = await joinInoAgentAsync(
            hostBrain, CallId.From(room.RoomId), room.ConversationId, room.Media == CallMediaKind.Video, ct).ConfigureAwait(false);
        await rooms.MarkAgentDispatchedAsync(hostBrain, CallId.From(room.RoomId), dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
        return (dispatch.Dispatched, dispatch.Error);
    }

    private static (BrainId HostBrain, CallId RoomId) ResolveInviteTarget(string code, CallRoomSnapshot existing)
    {
        if (CallInviteCode.TryParse(code, out var parsedHost, out var parsedRoomId) && BrainId.IsValid(parsedHost))
        {
            return (new BrainId(parsedHost), parsedRoomId);
        }

        var host = !string.IsNullOrWhiteSpace(existing.HostBrain) && BrainId.IsValid(existing.HostBrain)
            ? new BrainId(existing.HostBrain)
            : new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
        return (host, CallId.From(existing.RoomId));
    }

    private static string JoinPathFor(IConfiguration? configuration, string code)
    {
        var relative = $"/join/{code}";
        var configured = configuration?["IntoChatOS:PublicUrl"]?.Trim();
        return string.IsNullOrWhiteSpace(configured) ? relative : $"{configured.TrimEnd('/')}{relative}";
    }
}
