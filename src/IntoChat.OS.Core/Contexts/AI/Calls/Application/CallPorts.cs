using DigitalBrain;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Calls.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Calls.Application;

internal sealed record AgentDispatchResult(bool Dispatched, string? Error = null);

internal sealed record CallVoicePreferences(
    string? ModelId = null,
    string? Voice = null,
    bool CaptionsOnly = false);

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
    Task<AgentDispatchResult> SummonAsync(
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        CancellationToken ct = default);
}

internal sealed record RoomJoinToken(
    string ServerUrl,
    string Token,
    string RoomName,
    string ParticipantIdentity,
    bool AgentDispatched = false,
    string? AgentDispatchError = null,
    string? HostBrain = null,
    string? ConversationBrain = null,
    bool CanSummonIno = false);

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

/// <summary>
/// Reads and mutates a call room. The port speaks the wire snapshot, never the domain aggregate: the
/// aggregate stays inside the neuron, and authorization is one <see cref="CallAuthority"/> decision.
/// </summary>
internal interface ICallRoomRepository
{
    Task<CallRoomSnapshot?> FindAsync(CallId callId, CancellationToken ct);
    Task<CallRoomSnapshot?> FindAsync(BrainId hostBrain, CallId callId, CancellationToken ct);
    Task<CallRoomSnapshot?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct);

    Task<CallRoomSnapshot> ConfigureAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        bool includeIno,
        CallMedia media,
        CancellationToken ct);

    Task<(CallRoomSnapshot Room, bool WasEmpty)> JoinParticipantAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        Participant participant,
        bool? includeIno,
        string? inviteCode,
        CancellationToken ct);

    Task LeaveParticipantAsync(BrainId hostBrain, CallId callId, ParticipantId participantId, CancellationToken ct);

    Task<CallRoomSnapshot> IncludeInoAsync(BrainId hostBrain, CallId callId, CancellationToken ct);

    Task MarkAgentDispatchedAsync(BrainId hostBrain, CallId callId, bool dispatched, string? error, CancellationToken ct);

    Task<CallInvite> IssueInviteAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct);

    Task<CallTranscriptLine[]> ReadTranscriptAsync(BrainId hostBrain, CallId callId, CancellationToken ct);
}

/// <summary>
/// Transport-agnostic port for connecting a participant to a call (LiveKit SFU, Cloud, or future P2P).
/// </summary>
internal interface ICallTransport
{
    Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct);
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

    Task<RoomJoinToken> ICallTransport.ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
        => IssueJoinTokenAsync(roomId, participant, ct);
}

internal sealed class JoinCallHandler(
    ICallRoomRepository rooms,
    ICallTransport transport,
    IInoCallAgentHost? agentHost = null,
    CallArchiveSync? archiveSync = null,
    IConfiguration? configuration = null,
    ILogger<JoinCallHandler>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<JoinCallHandler>.Instance;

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
        var shouldStartInProcessVoice = isHostJoin
            && (wasEmpty || !room.AgentDispatched || room.IncludeIno);
        var dispatched = room.AgentDispatched;
        var dispatchError = room.AgentDispatchError;

        if (shouldStartInProcessVoice)
        {
            AgentDispatchResult dispatch;
            if (room.IncludeIno && agentHost is not null)
            {
                // Idempotent: keeps a running assistant, replaces a caption-only session that served
                // a room started without it, or joins a fresh room. A later join that enables the
                // assistant must never leave a caption-only session in place.
                dispatch = await agentHost.SummonAsync(
                    resolvedHost,
                    callId,
                    conversationId,
                    room.Media == CallMediaKind.Video,
                    ct).ConfigureAwait(false);
            }
            else
            {
                dispatch = await JoinInoAgentAsync(
                    resolvedHost,
                    callId,
                    conversationId,
                    room.Media == CallMediaKind.Video,
                    modelId,
                    voice,
                    captionsOnly: !room.IncludeIno,
                    ct).ConfigureAwait(false);
            }

            dispatched = dispatch.Dispatched;
            dispatchError = dispatch.Error;
            await rooms.MarkAgentDispatchedAsync(resolvedHost, callId, dispatched, dispatchError, ct).ConfigureAwait(false);
        }

        var token = await transport.ConnectAsync(callId, human, ct).ConfigureAwait(false);
        if (archiveSync is not null && !isHostJoin)
        {
            await TrySyncArchiveAsync(archiveSync, _logger, callerBrain, callerBrain.Value, resolvedHost, ct).ConfigureAwait(false);
        }

        return token with
        {
            AgentDispatched = dispatched,
            AgentDispatchError = dispatchError,
            HostBrain = resolvedHost.Value,
            // Any participant may ask the host's assistant to join a room that is not answering.
            // The room repository decides the act and the host brain still runs and pays for it.
            CanSummonIno = true,
        };
    }

    public async Task<AgentDispatchResult> SummonInoAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        // The repository checks the Summon act even when the room already includes the assistant, so
        // a guest can never make the host's agent join or act.
        var room = await rooms.IncludeInoAsync(hostBrain, callId, ct).ConfigureAwait(false);
        if (agentHost is null)
        {
            return new AgentDispatchResult(Dispatched: false, Error: "The in-process assistant host is not available.");
        }

        var dispatch = await agentHost.SummonAsync(
            hostBrain,
            callId,
            room.ConversationId,
            room.Media == CallMediaKind.Video,
            ct).ConfigureAwait(false);
        await rooms.MarkAgentDispatchedAsync(hostBrain, callId, dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
        return dispatch;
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
        return room is null ? null : Status(room);
    }

    public Task<CallTranscriptLine[]> ReadTranscriptAsync(CallId callId, CancellationToken ct, BrainId? hostBrain = null)
        => rooms.ReadTranscriptAsync(hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId), callId, ct);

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
            JoinPath: JoinPathFor(invite.Code),
            ExpiresAtUtc: invite.ExpiresAtUtc);
    }

    /// <summary>
    /// A link a person can send is an absolute address on the deployment's public origin; a relative
    /// path resolves against whatever origin the sender's client happens to run on (localhost on a
    /// desktop build), which no third person can open. Configure <c>IntoChatOS:PublicUrl</c>.
    /// </summary>
    private string JoinPathFor(string code)
    {
        var relative = $"/join/{code}";
        var configured = configuration?["IntoChatOS:PublicUrl"]?.Trim();
        return string.IsNullOrWhiteSpace(configured)
            ? relative
            : $"{configured.TrimEnd('/')}{relative}";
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

        CallRoomSnapshot room;
        bool wasEmpty;
        BrainId hostBrain;

        var existing = await rooms.FindByInviteCodeAsync(trimmed, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
        if (existing is null) { return null; }

        if (CallInviteCode.TryParse(trimmed, out var parsedHost, out var parsedRoomId) && BrainId.IsValid(parsedHost))
        {
            hostBrain = new BrainId(parsedHost);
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
            hostBrain = !string.IsNullOrWhiteSpace(existing.HostBrain) && BrainId.IsValid(existing.HostBrain)
                ? new BrainId(existing.HostBrain)
                : new BrainId(IntoChatOSNames.DefaultOwnerBrainId);

            (room, wasEmpty) = await rooms.JoinParticipantAsync(
                hostBrain,
                CallId.From(existing.RoomId),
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
        var dispatched = room.AgentDispatched;
        var dispatchError = room.AgentDispatchError;

        if (shouldDispatchOnInvite)
        {
            var dispatch = await JoinInoAgentAsync(
                hostBrain,
                CallId.From(room.RoomId),
                room.ConversationId,
                room.Media == CallMediaKind.Video,
                modelId: null,
                voice: null,
                captionsOnly: !room.IncludeIno,
                ct).ConfigureAwait(false);
            dispatched = dispatch.Dispatched;
            dispatchError = dispatch.Error;
            await rooms.MarkAgentDispatchedAsync(hostBrain, CallId.From(room.RoomId), dispatched, dispatchError, ct).ConfigureAwait(false);
        }

        var token = await transport.ConnectAsync(CallId.From(room.RoomId), participant, ct).ConfigureAwait(false);
        if (archiveSync is not null
            && authenticatedParticipantId is { } guest
            && BrainId.IsValid(guest.Value)
            && !string.Equals(guest.Value, hostBrain.Value, StringComparison.Ordinal))
        {
            await TrySyncArchiveAsync(
                archiveSync,
                _logger,
                new BrainId(guest.Value),
                guest.Value,
                hostBrain,
                ct).ConfigureAwait(false);
        }

        return token with
        {
            AgentDispatched = dispatched,
            AgentDispatchError = dispatchError,
            HostBrain = hostBrain.Value,
            // The invitee is now a participant, so the assistant control is theirs to ask for; the
            // room repository still refuses a non-participant and the host brain executes the act.
            CanSummonIno = true,
        };
    }

    private static async Task TrySyncArchiveAsync(
        CallArchiveSync archiveSync,
        ILogger logger,
        BrainId me,
        string account,
        BrainId host,
        CancellationToken ct)
    {
        try
        {
            await archiveSync.SyncAsync(me, account, [host], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Call archive sync on join failed for brain {BrainId}.", me.Value);
        }
    }

    private static CallRoomStatus Status(CallRoomSnapshot room) => new(
        RoomId: room.RoomId,
        ConversationId: room.ConversationId,
        HumanCount: room.HumanCount,
        IsActive: room.HumanCount > 0,
        ParticipantNames: [.. room.Participants.Select(static p => p.DisplayName)],
        IncludeIno: room.IncludeIno,
        AgentDispatched: room.AgentDispatched,
        AgentDispatchError: room.AgentDispatchError,
        VideoEnabled: room.Media == CallMediaKind.Video,
        HostBrain: room.HostBrain);

    private Task<AgentDispatchResult> JoinInoAgentAsync(
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        string? modelId,
        string? voice,
        bool captionsOnly,
        CancellationToken ct)
    {
        if (agentHost is not null)
        {
            return agentHost.EnsureJoinedAsync(
                hostBrain,
                roomId,
                conversationId,
                videoEnabled,
                new CallVoicePreferences(modelId, voice, CaptionsOnly: captionsOnly),
                ct);
        }

        if (captionsOnly)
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
