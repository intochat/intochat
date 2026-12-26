using IntoChat.Software.Calls.Contracts;
using System.Security.Cryptography;
using IntoChat.Software.Calls.Domain;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Software.Calls.Application;

internal static class JoinCallInviteOperations
{
    internal static async Task<CallInviteTicket> CreateInviteAsync(
        INeuronProxies brains,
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
        var proxy = brains.Get<ICallRoom>(ICallRoom.IdOf(resolvedHost, callId.Value));
        var invite = await proxy.IssueInviteAsync(conversationId, code, expiresAt, ct).ConfigureAwait(false);
        return new CallInviteTicket(callId.Value, invite.Code, JoinPathFor(configuration, invite.Code), invite.ExpiresAtUtc);
    }

    internal static async Task<RoomJoinToken?> JoinByInviteAsync(
        INeuronProxies brains, ICallTransport transport, IInoCallAgentHost? agentHost, string inviteCode, string displayName,
        ParticipantId? authenticatedParticipantId, Func<BrainId, CallId, string, bool, CancellationToken, Task<AgentDispatchResult>> joinInoAgentAsync,
        Func<ParticipantId?, BrainId, CancellationToken, Task> syncGuestArchiveAsync, CancellationToken ct, TimeProvider? clock = null)
    {
        if (string.IsNullOrWhiteSpace(inviteCode)) { return null; }
        var trimmed = inviteCode.Trim();
        var (hostBrain, roomId) = ParseInviteTarget(trimmed);
        if (roomId == default) { return null; }

        var proxy = brains.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, roomId.Value));
        var nowUtc = (clock ?? TimeProvider.System).GetUtcNow();
        if (!await proxy.IsInviteValidAsync(trimmed, nowUtc, ct).ConfigureAwait(false)) { return null; }
        var existing = await proxy.GetSnapshotAsync(ct).ConfigureAwait(false);
        if (existing is null) { return null; }

        var participantId = authenticatedParticipantId ?? ParticipantId.From($"guest-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}");
        var participant = new Participant(participantId, string.IsNullOrWhiteSpace(displayName) ? "Guest" : displayName.Trim(), ParticipantKind.Human);
        var joined = await proxy.JoinAsync(existing.ConversationId, participant.Id.Value, participant.DisplayName, isHuman: true, includeIno: null, inviteCode: trimmed, ct).ConfigureAwait(false);
        var (dispatched, dispatchError) = await MaybeDispatchInviteHostAsync(
            proxy, agentHost, authenticatedParticipantId, hostBrain, joined.Snapshot, joined.WasEmpty, joinInoAgentAsync, ct).ConfigureAwait(false);
        var token = await transport.ConnectAsync(CallId.From(joined.Snapshot.RoomId), participant, ct).ConfigureAwait(false);
        await syncGuestArchiveAsync(authenticatedParticipantId, hostBrain, ct).ConfigureAwait(false);
        return token with { AgentDispatched = dispatched, AgentDispatchError = dispatchError, HostBrain = hostBrain.Value, CanSummonIno = true };
    }

    private static async Task<(bool Dispatched, string? Error)> MaybeDispatchInviteHostAsync(
        ICallRoom proxy,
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
        await proxy.MarkAgentDispatchedAsync(dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
        return (dispatch.Dispatched, dispatch.Error);
    }

    private static (BrainId HostBrain, CallId RoomId) ParseInviteTarget(string trimmed)
    {
        if (CallInviteCode.TryParse(trimmed, out var parsedHost, out var parsedRoomId) && BrainId.IsValid(parsedHost))
        {
            return (new BrainId(parsedHost), parsedRoomId);
        }

        var dot = trimmed.LastIndexOf('.');
        return dot <= 0 ? (default, default) : (new BrainId(IntoChatOSNames.DefaultOwnerBrainId), CallId.From(trimmed[..dot]));
    }

    private static string JoinPathFor(IConfiguration? configuration, string code)
    {
        var relative = $"/join/{code}";
        var configured = configuration?["IntoChatOS:PublicUrl"]?.Trim();
        return string.IsNullOrWhiteSpace(configured) ? relative : $"{configured.TrimEnd('/')}{relative}";
    }
}
