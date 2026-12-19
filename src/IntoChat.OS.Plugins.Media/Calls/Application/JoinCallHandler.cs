using System.Security.Cryptography;
using DigitalBrain;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Calls.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Application;

internal sealed partial class JoinCallHandler(
    ICallRoomRepository rooms,
    ICallTransport transport,
    IInoCallAgentHost? agentHost = null,
    CallArchiveSync? archiveSync = null,
    IConfiguration? configuration = null,
    ILogger<JoinCallHandler>? logger = null)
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
        var resolvedHost = ResolveBrain(hostBrain, brainId);
        var callerBrain = ParseBrainOrDefault(brainId, resolvedHost);
        var (room, wasEmpty) = await rooms.JoinParticipantAsync(
            resolvedHost, callId, conversationId, human, includeIno, inviteCode: null, ct).ConfigureAwait(false);

        var isHostJoin = callerBrain == resolvedHost;
        var (dispatched, dispatchError) = await MaybeDispatchOnJoinAsync(
            isHostJoin, wasEmpty, room, resolvedHost, callId, conversationId, modelId, voice, ct).ConfigureAwait(false);

        var token = await transport.ConnectAsync(callId, human, ct).ConfigureAwait(false);
        if (archiveSync is not null && !isHostJoin)
        {
            await TrySyncArchiveAsync(archiveSync, logger, callerBrain, callerBrain.Value, resolvedHost, ct).ConfigureAwait(false);
        }

        return token with
        {
            AgentDispatched = dispatched,
            AgentDispatchError = dispatchError,
            HostBrain = resolvedHost.Value,
            CanSummonIno = true,
        };
    }

    public async Task<AgentDispatchResult> SummonInoAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        var room = await rooms.IncludeInoAsync(hostBrain, callId, ct).ConfigureAwait(false);
        if (agentHost is null)
        {
            return new AgentDispatchResult(Dispatched: false, Error: "The in-process assistant host is not available.");
        }

        var dispatch = await agentHost.SummonAsync(
            hostBrain, callId, room.ConversationId, room.Media == CallMediaKind.Video, ct).ConfigureAwait(false);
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
        var randomHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var code = CallInviteCode.Format(resolvedHost.Value, callId, randomHex);
        var expiresAt = DateTimeOffset.UtcNow.Add(ttl <= TimeSpan.Zero ? TimeSpan.FromHours(2) : ttl);
        var invite = await rooms.IssueInviteAsync(resolvedHost, callId, conversationId, code, expiresAt, ct).ConfigureAwait(false);
        return new CallInviteTicket(callId.Value, invite.Code, JoinPathFor(invite.Code), invite.ExpiresAtUtc);
    }

    public async Task<RoomJoinToken?> JoinByInviteAsync(
        string inviteCode,
        string displayName,
        CancellationToken ct,
        ParticipantId? authenticatedParticipantId = null)
    {
        if (string.IsNullOrWhiteSpace(inviteCode)) { return null; }
        var trimmed = inviteCode.Trim();
        var existing = await rooms.FindByInviteCodeAsync(trimmed, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
        if (existing is null) { return null; }

        var participantId = authenticatedParticipantId
            ?? ParticipantId.From($"guest-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}");
        var participant = new Participant(
            participantId,
            string.IsNullOrWhiteSpace(displayName) ? "Guest" : displayName.Trim(),
            ParticipantKind.Human);
        var (hostBrain, roomId) = ResolveInviteTarget(trimmed, existing);
        var (room, wasEmpty) = await rooms.JoinParticipantAsync(
            hostBrain, roomId, existing.ConversationId, participant, includeIno: null, inviteCode: trimmed, ct).ConfigureAwait(false);

        var (dispatched, dispatchError) = await MaybeDispatchInviteHostAsync(
            authenticatedParticipantId, hostBrain, room, wasEmpty, ct).ConfigureAwait(false);
        var token = await transport.ConnectAsync(CallId.From(room.RoomId), participant, ct).ConfigureAwait(false);
        await SyncGuestArchiveAsync(authenticatedParticipantId, hostBrain, ct).ConfigureAwait(false);
        return token with { AgentDispatched = dispatched, AgentDispatchError = dispatchError, HostBrain = hostBrain.Value, CanSummonIno = true };
    }

    private async Task<(bool Dispatched, string? Error)> MaybeDispatchOnJoinAsync(
        bool isHostJoin,
        bool wasEmpty,
        CallRoomSnapshot room,
        BrainId resolvedHost,
        CallId callId,
        string conversationId,
        string? modelId,
        string? voice,
        CancellationToken ct)
    {
        if (!isHostJoin || (!wasEmpty && room.AgentDispatched && !room.IncludeIno))
        {
            return (room.AgentDispatched, room.AgentDispatchError);
        }

        var dispatch = room.IncludeIno && agentHost is not null
            ? await agentHost.SummonAsync(resolvedHost, callId, conversationId, room.Media == CallMediaKind.Video, ct).ConfigureAwait(false)
            : await JoinInoAgentAsync(resolvedHost, callId, conversationId, room.Media == CallMediaKind.Video, modelId, voice, !room.IncludeIno, ct).ConfigureAwait(false);
        await rooms.MarkAgentDispatchedAsync(resolvedHost, callId, dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
        return (dispatch.Dispatched, dispatch.Error);
    }

    private async Task<(bool Dispatched, string? Error)> MaybeDispatchInviteHostAsync(
        ParticipantId? authenticatedParticipantId,
        BrainId hostBrain,
        CallRoomSnapshot room,
        bool wasEmpty,
        CancellationToken ct)
    {
        var isHost = authenticatedParticipantId is { } auth && string.Equals(auth.Value, hostBrain.Value, StringComparison.Ordinal);
        if (!isHost || agentHost is null || (!wasEmpty && room.AgentDispatched))
        {
            return (room.AgentDispatched, room.AgentDispatchError);
        }

        var dispatch = await JoinInoAgentAsync(
            hostBrain, CallId.From(room.RoomId), room.ConversationId, room.Media == CallMediaKind.Video, null, null, !room.IncludeIno, ct).ConfigureAwait(false);
        await rooms.MarkAgentDispatchedAsync(hostBrain, CallId.From(room.RoomId), dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
        return (dispatch.Dispatched, dispatch.Error);
    }

    private Task SyncGuestArchiveAsync(ParticipantId? guestId, BrainId hostBrain, CancellationToken ct)
    {
        if (archiveSync is null || guestId is not { } guest || !BrainId.IsValid(guest.Value)
            || string.Equals(guest.Value, hostBrain.Value, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        return TrySyncArchiveAsync(archiveSync, logger, new BrainId(guest.Value), guest.Value, hostBrain, ct);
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

    private string JoinPathFor(string code)
    {
        var relative = $"/join/{code}";
        var configured = configuration?["IntoChatOS:PublicUrl"]?.Trim();
        return string.IsNullOrWhiteSpace(configured) ? relative : $"{configured.TrimEnd('/')}{relative}";
    }

    private static BrainId ResolveBrain(BrainId? hostBrain, string? brainId)
        => hostBrain ?? ParseBrainOrDefault(brainId, new BrainId(IntoChatOSNames.DefaultOwnerBrainId));

    private static BrainId ParseBrainOrDefault(string? brainId, BrainId fallback)
        => !string.IsNullOrWhiteSpace(brainId) && BrainId.IsValid(brainId.Trim()) ? new BrainId(brainId.Trim()) : fallback;

    private static async Task TrySyncArchiveAsync(
        CallArchiveSync archiveSync,
        ILogger? logger,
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
            if (logger is not null) { LogArchiveSyncFailed(logger, ex, me.Value); }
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
                hostBrain, roomId, conversationId, videoEnabled, new CallVoicePreferences(modelId, voice, CaptionsOnly: captionsOnly), ct);
        }

        if (captionsOnly) { return Task.FromResult(new AgentDispatchResult(Dispatched: false)); }
        return transport.DispatchAgentAsync(roomId, hostBrain.Value, conversationId, new CallAgentDispatchOptions(modelId, voice, videoEnabled), ct);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Call archive sync on join failed for brain {BrainId}.")]
    private static partial void LogArchiveSyncFailed(ILogger logger, Exception error, string brainId);
}
