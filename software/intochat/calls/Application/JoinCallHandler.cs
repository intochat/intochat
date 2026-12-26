using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Infrastructure.Voice;
using IntoChat.Software.Calls.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Application;

internal sealed partial class JoinCallHandler(
    INeuronProxies brains,
    ICallTransport transport,
    IInoCallAgentHost? agentHost = null,
    CallArchiveSync? archiveSync = null,
    IConfiguration? configuration = null,
    ILogger<JoinCallHandler>? logger = null)
{
    private ICallRoom RoomProxy(BrainId hostBrain, CallId callId) => brains.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, callId.Value));

    public async Task<RoomJoinToken> HandleAsync(
        CallId callId, string conversationId, Participant human, CancellationToken ct,
        bool? includeIno = null, string? brainId = null, BrainId? hostBrain = null, string? modelId = null, string? voice = null)
    {
        var resolvedHost = ResolveBrain(hostBrain, brainId);
        var callerBrain = ParseBrainOrDefault(brainId, resolvedHost);
        var joined = await RoomProxy(resolvedHost, callId).JoinAsync(
            conversationId, human.Id.Value, human.DisplayName, human.Kind == ParticipantKind.Human, includeIno, inviteCode: null, ct).ConfigureAwait(false);
        var room = joined.Snapshot;
        var wasEmpty = joined.WasEmpty;
        var isHostJoin = callerBrain == resolvedHost;
        var (dispatched, dispatchError) = await MaybeDispatchOnJoinAsync(
            isHostJoin, wasEmpty, room, resolvedHost, callId, conversationId, modelId, voice, ct).ConfigureAwait(false);
        var token = await transport.ConnectAsync(callId, human, ct).ConfigureAwait(false);
        if (archiveSync is not null && !isHostJoin)
        {
            await TrySyncArchiveAsync(archiveSync, logger, callerBrain, callerBrain.Value, resolvedHost, ct).ConfigureAwait(false);
        }

        return token with { AgentDispatched = dispatched, AgentDispatchError = dispatchError, HostBrain = resolvedHost.Value, CanSummonIno = true };
    }

    public async Task<AgentDispatchResult> SummonInoAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        var proxy = RoomProxy(hostBrain, callId);
        var room = await proxy.IncludeInoAsync(ct).ConfigureAwait(false);
        if (agentHost is null)
        {
            return new AgentDispatchResult(Dispatched: false, Error: "The in-process assistant host is not available.");
        }

        var dispatch = await agentHost.SummonAsync(
            hostBrain, callId, room.ConversationId, room.Media == CallMediaKind.Video, ct).ConfigureAwait(false);
        await proxy.MarkAgentDispatchedAsync(dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
        return dispatch;
    }

    public async Task LeaveAsync(CallId callId, ParticipantId participantId, CancellationToken ct, BrainId? hostBrain = null)
    {
        var resolvedHost = hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
        var proxy = RoomProxy(resolvedHost, callId);
        await proxy.LeaveAsync(participantId.Value, ct).ConfigureAwait(false);
        if (agentHost is not null)
        {
            var updated = await proxy.GetSnapshotAsync(ct).ConfigureAwait(false);
            if (updated is null || updated.HumanCount == 0)
            {
                await agentHost.LeaveAsync(callId, ct).ConfigureAwait(false);
            }
        }
    }

    public async Task<CallRoomStatus?> GetRoomStatusAsync(CallId callId, CancellationToken ct, BrainId? hostBrain = null)
    {
        var resolvedHost = hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);
        var room = await RoomProxy(resolvedHost, callId).GetSnapshotAsync(ct).ConfigureAwait(false);
        return room is null ? null : Status(room);
    }

    public Task<CallTranscriptLine[]> ReadTranscriptAsync(CallId callId, CancellationToken ct, BrainId? hostBrain = null)
        => RoomProxy(hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId), callId).ReadTranscriptAsync(ct: ct);

    public Task<CallInviteTicket> CreateInviteAsync(
        CallId callId,
        string conversationId,
        TimeSpan ttl,
        CancellationToken ct,
        BrainId? hostBrain = null)
        => JoinCallInviteOperations.CreateInviteAsync(
            brains, configuration, callId, conversationId, ttl, hostBrain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId), ct);

    public Task<RoomJoinToken?> JoinByInviteAsync(
        string inviteCode,
        string displayName,
        CancellationToken ct,
        ParticipantId? authenticatedParticipantId = null)
        => JoinCallInviteOperations.JoinByInviteAsync(
            brains, transport, agentHost, inviteCode, displayName, authenticatedParticipantId,
            (host, roomId, convId, video, token) => JoinInoAgentAsync(host, roomId, convId, video, null, null, false, token),
            SyncGuestArchiveAsync,
            ct);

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
        await RoomProxy(resolvedHost, callId).MarkAgentDispatchedAsync(dispatch.Dispatched, dispatch.Error, ct).ConfigureAwait(false);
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
