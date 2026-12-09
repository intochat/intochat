using DigitalBrain;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Modules.AI.Calls.Application;

internal sealed record AgentDispatchResult(bool Dispatched, string? Error = null);

internal sealed record CallVoicePreferences(
    string? ModelId = null,
    string? Voice = null,
    bool ScribeOnly = false);

internal sealed record CallAgentDispatchOptions(
    string? ModelId = null,
    string? Voice = null,
    bool VideoEnabled = false);

/// <summary>
/// In-process pure-C# LiveKit agent participant host that joins call rooms as the default assistant
/// using <see cref="VoiceClients"/>, per-brain Vault credentials, and curated tools directly inside the Kernel.
/// </summary>
internal interface IInoCallAgentHost
{
    Task<AgentDispatchResult> EnsureJoinedAsync(
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        CallVoicePreferences? voicePreferences,
        CancellationToken ct = default);

    Task LeaveAsync(CallId roomId, CancellationToken ct = default);
}

internal sealed record RoomJoinToken(
    string ServerUrl,
    string Token,
    string RoomName,
    string ParticipantIdentity,
    bool AgentDispatched = false,
    string? AgentDispatchError = null,
    string? HostBrain = null,
    string? ConversationBrain = null);

internal sealed record CallInviteTicket(
    string RoomId,
    string InviteCode,
    string JoinPath,
    DateTimeOffset ExpiresAtUtc);

internal sealed record CallRoomStatus(
    string RoomId,
    string ConversationId,
    int HumanCount,
    bool IsActive,
    IReadOnlyList<string> ParticipantNames,
    bool IncludeIno = true,
    bool AgentDispatched = false,
    string? AgentDispatchError = null,
    bool VideoEnabled = false,
    string? HostBrain = null);

internal interface ICallRoomRepository
{
    Task<CallRoom> GetOrCreateAsync(CallId callId, string conversationId, CancellationToken ct);
    Task<CallRoom?> FindAsync(CallId callId, CancellationToken ct);
    Task<CallRoom?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct);
    Task SaveAsync(CallRoom room, CancellationToken ct);

    Task<CallRoom> ConfigureAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        bool includeIno,
        CallMedia media,
        CancellationToken ct)
        => DefaultConfigureAsync(hostBrain, callId, conversationId, includeIno, media, ct);

    Task<(CallRoom Room, bool WasEmpty)> JoinParticipantAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        Participant participant,
        bool? includeIno,
        string? inviteCode,
        CancellationToken ct)
        => DefaultJoinParticipantAsync(hostBrain, callId, conversationId, participant, includeIno, ct);

    Task LeaveParticipantAsync(BrainId hostBrain, CallId callId, ParticipantId participantId, CancellationToken ct)
        => DefaultLeaveParticipantAsync(callId, participantId, ct);

    Task<CallRoom?> FindAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
        => FindAsync(callId, ct);

    Task MarkAgentDispatchedAsync(BrainId hostBrain, CallId callId, bool dispatched, string? error, CancellationToken ct)
        => DefaultMarkAgentDispatchedAsync(callId, dispatched, error, ct);

    Task<CallInvite> IssueInviteAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct)
        => DefaultIssueInviteAsync(hostBrain, callId, conversationId, code, expiresAtUtc, ct);

    private async Task<CallRoom> DefaultConfigureAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        bool includeIno,
        CallMedia media,
        CancellationToken ct)
    {
        var room = await GetOrCreateAsync(callId, conversationId, ct).ConfigureAwait(false);
        room.SetHostBrain(hostBrain.Value);
        room.SetIncludeIno(includeIno);
        if (media == CallMedia.Video) { room.EnableVideo(); }
        await SaveAsync(room, ct).ConfigureAwait(false);
        return room;
    }

    private async Task<(CallRoom Room, bool WasEmpty)> DefaultJoinParticipantAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        Participant participant,
        bool? includeIno,
        CancellationToken ct)
    {
        var room = await GetOrCreateAsync(callId, conversationId, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(room.HostBrain)) { room.SetHostBrain(hostBrain.Value); }
        if (includeIno.HasValue) { room.SetIncludeIno(includeIno.Value); }
        var wasEmpty = room.HumanCount == 0;
        room.Join(participant);
        await SaveAsync(room, ct).ConfigureAwait(false);
        return (room, wasEmpty);
    }

    private async Task DefaultLeaveParticipantAsync(CallId callId, ParticipantId participantId, CancellationToken ct)
    {
        var room = await FindAsync(callId, ct).ConfigureAwait(false);
        if (room is null) { return; }
        room.Leave(participantId);
        await SaveAsync(room, ct).ConfigureAwait(false);
    }

    private async Task DefaultMarkAgentDispatchedAsync(CallId callId, bool dispatched, string? error, CancellationToken ct)
    {
        var room = await FindAsync(callId, ct).ConfigureAwait(false);
        if (room is null) { return; }
        room.MarkAgentDispatched(dispatched, error);
        await SaveAsync(room, ct).ConfigureAwait(false);
    }

    private async Task<CallInvite> DefaultIssueInviteAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct)
    {
        var room = await GetOrCreateAsync(callId, conversationId, ct).ConfigureAwait(false);
        room.SetHostBrain(hostBrain.Value);
        var invite = room.IssueInvite(code, expiresAtUtc);
        await SaveAsync(room, ct).ConfigureAwait(false);
        return invite;
    }
}

/// <summary>
/// Transport-agnostic port for connecting a participant to a call (LiveKit SFU, Cloud, or future P2P).
/// </summary>
internal interface ICallTransport
{
    Task<RoomJoinToken> ConnectAsync(CallRoom room, Participant participant, CancellationToken ct);
    Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct);

    Task<AgentDispatchResult> DispatchAgentAsync(
        CallId roomId,
        string brainId,
        string conversationId,
        CallAgentDispatchOptions? options,
        CancellationToken ct)
        => DispatchAgentAsync(roomId, brainId, conversationId, ct);
}

internal interface IMediaRoomPort : ICallTransport
{
    bool IsConfigured => true;
    Task<RoomJoinToken> IssueJoinTokenAsync(CallId roomId, Participant participant, CancellationToken ct);

    Task<RoomJoinToken> ICallTransport.ConnectAsync(CallRoom room, Participant participant, CancellationToken ct)
        => IssueJoinTokenAsync(room.Id, participant, ct);
}

internal sealed class JoinCallHandler(ICallRoomRepository rooms, ICallTransport transport, IInoCallAgentHost? agentHost = null)
{
    public async Task<RoomJoinToken> HandleAsync(
        CallId callId,
        string conversationId,
        Participant human,
        CancellationToken ct,
        bool? includeIno = null,
        string? brainId = null,
        BrainId? hostBrain = null,
        string? modelId = null,
        string? voice = null)
    {
        var resolvedHost = hostBrain
            ?? (!string.IsNullOrWhiteSpace(brainId) && BrainId.IsValid(brainId.Trim())
                ? new BrainId(brainId.Trim())
                : new BrainId(IntoChatOSNames.DefaultOwnerBrainId));
        var callerBrain = !string.IsNullOrWhiteSpace(brainId) && BrainId.IsValid(brainId.Trim())
            ? new BrainId(brainId.Trim())
            : resolvedHost;

        var (room, wasEmpty) = await rooms.JoinParticipantAsync(
            resolvedHost,
            callId,
            conversationId,
            human,
            includeIno,
            inviteCode: null,
            ct).ConfigureAwait(false);

        // Only the call host's kernel may run the agent: the agent acts as that brain's owner
        // and spends that brain's voice credentials. A guest joining the room never dispatches it.
        var isHostJoin = callerBrain == resolvedHost;
        var shouldStartInProcessVoice = isHostJoin && (wasEmpty || !room.AgentDispatched);

        if (shouldStartInProcessVoice)
        {
            var dispatch = await JoinInoAgentAsync(
                resolvedHost,
                callId,
                conversationId,
                room.Media == CallMedia.Video,
                modelId,
                voice,
                scribeOnly: !room.IncludeIno,
                ct).ConfigureAwait(false);
            room.MarkAgentDispatched(dispatch.Dispatched, dispatch.Error);
            await rooms.MarkAgentDispatchedAsync(resolvedHost, callId, dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
        }

        var token = await transport.ConnectAsync(room, human, ct).ConfigureAwait(false);
        return token with
        {
            AgentDispatched = room.AgentDispatched,
            AgentDispatchError = room.AgentDispatchError,
            HostBrain = resolvedHost.Value,
        };
    }

    public async Task LeaveAsync(CallId callId, ParticipantId participantId, CancellationToken ct, BrainId? hostBrain = null)
    {
        var resolvedHost = hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
        await rooms.LeaveParticipantAsync(resolvedHost, callId, participantId, ct).ConfigureAwait(false);
        if (agentHost is not null)
        {
            var updated = await rooms.FindAsync(resolvedHost, callId, ct).ConfigureAwait(false);
            if (updated is null || updated.HumanCount == 0)
            {
                await agentHost.LeaveAsync(callId, ct).ConfigureAwait(false);
            }
        }
    }

    public async Task<CallRoomStatus?> GetRoomStatusAsync(CallId callId, CancellationToken ct, BrainId? hostBrain = null)
    {
        var room = hostBrain is { } host
            ? await rooms.FindAsync(host, callId, ct).ConfigureAwait(false)
            : await rooms.FindAsync(callId, ct).ConfigureAwait(false);
        if (room is null) { return null; }

        return new CallRoomStatus(
            RoomId: room.Id.Value,
            ConversationId: room.ConversationId,
            HumanCount: room.HumanCount,
            IsActive: room.HumanCount > 0,
            ParticipantNames: room.Participants.Select(static p => p.DisplayName).ToArray(),
            IncludeIno: room.IncludeIno,
            AgentDispatched: room.AgentDispatched,
            AgentDispatchError: room.AgentDispatchError,
            VideoEnabled: room.Media == CallMedia.Video,
            HostBrain: room.HostBrain);
    }

    public async Task<CallInviteTicket> CreateInviteAsync(
        CallId callId,
        string conversationId,
        TimeSpan ttl,
        CancellationToken ct,
        BrainId? hostBrain = null)
    {
        var resolvedHost = hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
        var randomHex = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var code = CallInviteCode.Format(resolvedHost.Value, callId, randomHex);
        var expiresAt = DateTimeOffset.UtcNow.Add(ttl <= TimeSpan.Zero ? TimeSpan.FromHours(2) : ttl);
        var invite = await rooms.IssueInviteAsync(resolvedHost, callId, conversationId, code, expiresAt, ct).ConfigureAwait(false);

        return new CallInviteTicket(
            RoomId: callId.Value,
            InviteCode: invite.Code,
            JoinPath: $"/join/{invite.Code}",
            ExpiresAtUtc: invite.ExpiresAtUtc);
    }

    public async Task<RoomJoinToken?> JoinByInviteAsync(
        string inviteCode,
        string displayName,
        CancellationToken ct,
        ParticipantId? authenticatedParticipantId = null)
    {
        if (string.IsNullOrWhiteSpace(inviteCode)) { return null; }
        var trimmed = inviteCode.Trim();
        var participantId = authenticatedParticipantId
            ?? ParticipantId.From($"guest-{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}");
        var participant = new Participant(
            participantId,
            string.IsNullOrWhiteSpace(displayName) ? "Guest" : displayName.Trim(),
            ParticipantKind.Human);

        CallRoom room;
        bool wasEmpty;
        BrainId hostBrain;

        if (CallInviteCode.TryParse(trimmed, out var parsedHost, out var parsedRoomId) && BrainId.IsValid(parsedHost))
        {
            hostBrain = new BrainId(parsedHost);
            var existing = await rooms.FindByInviteCodeAsync(trimmed, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
            if (existing is null) { return null; }

            (room, wasEmpty) = await rooms.JoinParticipantAsync(
                hostBrain,
                parsedRoomId,
                existing.ConversationId,
                participant,
                includeIno: null,
                inviteCode: trimmed,
                ct).ConfigureAwait(false);
        }
        else
        {
            var existing = await rooms.FindByInviteCodeAsync(trimmed, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
            if (existing is null) { return null; }

            hostBrain = !string.IsNullOrWhiteSpace(existing.HostBrain) && BrainId.IsValid(existing.HostBrain)
                ? new BrainId(existing.HostBrain)
                : new BrainId(IntoChatOSNames.DefaultOwnerBrainId);

            (room, wasEmpty) = await rooms.JoinParticipantAsync(
                hostBrain,
                existing.Id,
                existing.ConversationId,
                participant,
                includeIno: null,
                inviteCode: trimmed,
                ct).ConfigureAwait(false);
        }

        // Security Gate (Finding S4): NEVER allow an unauthenticated / anonymous invite redeem
        // to spawn or control the host owner's paid voice assistant. Only the call host's own
        // authenticated session may dispatch its agent; a guest only joins the media room.
        var isHostRedeemer = authenticatedParticipantId is not null
            && string.Equals(authenticatedParticipantId.Value.Value, hostBrain.Value, StringComparison.Ordinal);
        var shouldDispatchOnInvite = isHostRedeemer
            && agentHost is not null
            && (wasEmpty || !room.AgentDispatched);

        if (shouldDispatchOnInvite)
        {
            var dispatch = await JoinInoAgentAsync(
                hostBrain,
                room.Id,
                room.ConversationId,
                room.Media == CallMedia.Video,
                modelId: null,
                voice: null,
                scribeOnly: !room.IncludeIno,
                ct).ConfigureAwait(false);
            room.MarkAgentDispatched(dispatch.Dispatched, dispatch.Error);
            await rooms.MarkAgentDispatchedAsync(hostBrain, room.Id, dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
        }

        var token = await transport.ConnectAsync(room, participant, ct).ConfigureAwait(false);
        return token with
        {
            AgentDispatched = room.AgentDispatched,
            AgentDispatchError = room.AgentDispatchError,
            HostBrain = hostBrain.Value,
        };
    }

    private Task<AgentDispatchResult> JoinInoAgentAsync(
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        string? modelId,
        string? voice,
        bool scribeOnly,
        CancellationToken ct)
    {
        if (agentHost is not null)
        {
            return agentHost.EnsureJoinedAsync(
                hostBrain,
                roomId,
                conversationId,
                videoEnabled,
                new CallVoicePreferences(modelId, voice, ScribeOnly: scribeOnly),
                ct);
        }

        if (scribeOnly)
        {
            return Task.FromResult(new AgentDispatchResult(Dispatched: false));
        }

        var dispatchOptions = new CallAgentDispatchOptions(
            ModelId: modelId,
            Voice: voice,
            VideoEnabled: videoEnabled);
        return transport.DispatchAgentAsync(roomId, hostBrain.Value, conversationId, dispatchOptions, ct);
    }
}
