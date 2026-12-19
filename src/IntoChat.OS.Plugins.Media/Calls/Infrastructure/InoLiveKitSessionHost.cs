using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Devices.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using LiveKit.Rtc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using CallParticipant = IntoChat.OS.Modules.AI.Calls.Domain.Participant;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal sealed class InoLiveKitSessionHost(
    IConfiguration configuration,
    IMediaRoomPort mediaRoom,
    IVoiceClients voiceClients,
    INeuronProxies neuronProxies,
    IIntoChatOSBrains brains,
    EdgeAuthority edge,
    TimeProvider clock,
    ILogger<InoLiveKitSessionHost> logger,
    ConversationDefaults? defaults = null,
    IIdentityClient? identity = null,
    CallRecordRecorder? recordRecorder = null,
    NeuronSurface? surface = null,
    IVoiceActivityDetector? vad = null) : IInoCallAgentHost, IAsyncDisposable
{
    private string DefaultAgentId => (defaults ?? ConversationDefaults.Generic).DefaultAgentId;
    internal string EventTopic => $"{DefaultAgentId}.call.events";
    internal string ControlTopic => $"{DefaultAgentId}.call.control";
    internal string AgentIdentity => $"agent-{DefaultAgentId}";
    internal string AgentDisplayName => DefaultAgentId.Length > 0
        ? string.Concat(char.ToUpperInvariant(DefaultAgentId[0]), DefaultAgentId[1..])
        : "Assistant";
    internal const int OutputSampleRate = 24_000;

    private readonly ConcurrentDictionary<string, ActiveSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

    public async Task<AgentDispatchResult> EnsureJoinedAsync(
        BrainId hostBrain, CallId roomId, string conversationId, bool videoEnabled, CallVoicePreferences? voicePreferences, CancellationToken ct = default)
    {
        var connectUrl = ResolveConnectUrl(configuration);
        if (string.IsNullOrWhiteSpace(connectUrl)) { return new AgentDispatchResult(false, "LiveKit ServerUrl is not configured."); }
        if (_sessions.TryGetValue(roomId.Value, out var existing) && !existing.RunTask.IsCompleted) { return new AgentDispatchResult(true); }

        var (room, error) = await TryConnectRoomAsync(connectUrl, roomId, ct).ConfigureAwait(false);
        if (room is null) { return new AgentDispatchResult(false, error); }

        var active = RegisterActiveSession(roomId, room, voicePreferences?.CaptionsOnly == true);
        if (active is null) { await DisconnectAndDisposeRoomAsync(room).ConfigureAwait(false); return new AgentDispatchResult(true); }

        active.RunTask = Task.Run(() => RunRoomSessionAsync(active, hostBrain, roomId, conversationId, videoEnabled, voicePreferences), CancellationToken.None);
        return new AgentDispatchResult(true);
    }

    public async Task LeaveAsync(CallId roomId, CancellationToken ct = default)
    {
        if (_sessions.TryRemove(roomId.Value, out var active)) { await StopSessionAsync(active, ct).ConfigureAwait(false); }
    }

    public async Task<AgentDispatchResult> SummonAsync(BrainId hostBrain, CallId roomId, string conversationId, bool videoEnabled, CancellationToken ct = default)
    {
        if (_sessions.TryGetValue(roomId.Value, out var existing) && !existing.RunTask.IsCompleted)
        {
            if (!existing.CaptionsOnly) { return new AgentDispatchResult(true); }
            existing.SuppressSummary = true;
            await StopSessionAsync(existing, ct).ConfigureAwait(false);
            _sessions.TryRemove(roomId.Value, out _);
        }

        return await EnsureJoinedAsync(hostBrain, roomId, conversationId, videoEnabled, new CallVoicePreferences(), ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        var all = _sessions.Values.ToArray();
        _sessions.Clear();
        foreach (var session in all) { await StopSessionAsync(session, CancellationToken.None).ConfigureAwait(false); }
    }

    internal static string? ResolveConnectUrl(IConfiguration config)
    {
        var raw = config[$"{LiveKitOptions.SectionName}:InternalUrl"];
        if (string.IsNullOrWhiteSpace(raw)) { raw = config[$"{LiveKitOptions.SectionName}:ServerUrl"]; }
        if (string.IsNullOrWhiteSpace(raw)) { return null; }

        var trimmed = raw.Trim();
        if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { return "wss://" + trimmed["https://".Length..]; }
        return trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "ws://" + trimmed["http://".Length..] : trimmed;
    }

    internal static bool IsAgentIdentity(string? id) => LiveKitRoomParticipantTracker.IsAgentIdentity(id);
    internal static bool TryParseControlCommand(ReadOnlySpan<byte> data, out CallControlCommand command) => CallDataChannelCodec.TryDecodeControl(data, out command);
    internal static string BuildStateEventJson(string state) => CallDataChannelCodec.EncodeStateJson(state);
    internal static string BuildStateEventJson(string state, int turnEpoch) => CallDataChannelCodec.EncodeStateJson(state, turnEpoch);
    internal static string BuildToolEventJson(string callId, string name, string status, string? label) => CallDataChannelCodec.EncodeToolJson(callId, name, status, label);
    internal static string BuildErrorEventJson(string message) => CallDataChannelCodec.EncodeErrorJson(message);

    internal static CallRecordParticipantDto[] BuildRecordParticipants(
        CallRoomSnapshot? room, BrainId host, string hostAccount, IReadOnlyDictionary<string, string>? observedHumans = null)
        => LiveKitRoomParticipantTracker.BuildRecordParticipants(room, host, hostAccount, observedHumans);

    private async Task<(Room? Room, string? Error)> TryConnectRoomAsync(string connectUrl, CallId roomId, CancellationToken ct)
    {
        RoomJoinToken joinToken;
        try
        {
            joinToken = await mediaRoom.IssueJoinTokenAsync(roomId, new CallParticipant(ParticipantId.From(AgentIdentity), AgentDisplayName, ParticipantKind.Agent), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Failed to mint LiveKit agent token for room {RoomId}.", roomId.Value); return (null, ex.Message); }

        var room = new Room();
        try { await room.ConnectAsync(connectUrl, joinToken.Token, new RoomOptions { AutoSubscribe = true }, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "LiveKit assistant failed to connect to {Url} for room {RoomId}.", connectUrl, roomId.Value); SafeDisposeRoom(room); return (null, ex.Message); }

        try { if (room.LocalParticipant is { } local) { await local.SetNameAsync(AgentDisplayName).ConfigureAwait(false); } }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Could not set LiveKit display name for room {RoomId}.", roomId.Value); }
        return (room, null);
    }

    private ActiveSession? RegisterActiveSession(CallId roomId, Room room, bool captionsOnly)
    {
        var active = new ActiveSession(roomId.Value, room, new CancellationTokenSource(), captionsOnly);
        if (_sessions.TryAdd(roomId.Value, active)) { return active; }
        if (_sessions.TryGetValue(roomId.Value, out var winner) && !winner.RunTask.IsCompleted) { active.Cts.Dispose(); return null; }
        _sessions[roomId.Value] = active;
        return active;
    }

    private async Task RunRoomSessionAsync(ActiveSession active, BrainId hostBrain, CallId roomId, string conversationId, bool videoEnabled, CallVoicePreferences? voicePreferences)
    {
        var ct = active.Cts.Token;
        var callRecord = new CallRecord { Started = clock.GetTimestamp() };
        var tracker = new LiveKitRoomParticipantTracker(active.Room, roomId, hostBrain, callRecord, clock, logger, active.Cts);
        var transcript = neuronProxies.Get<ICallTranscript>(ICallTranscript.IdOf(hostBrain, roomId.Value));
        var transcripts = new LiveKitTranscriptWriter(transcript, active.Room, logger);
        var fallbackSink = new RoomDataChannelEventSink(active.Room, EventTopic, logger);
        tracker.AttachEvents(fallbackSink);
        var runtime = new LiveKitSessionRunner(
            this, active, hostBrain, roomId, conversationId, videoEnabled, voicePreferences, callRecord, tracker, transcript, transcripts, fallbackSink,
            voiceClients, neuronProxies, brains, edge, clock, logger, identity, recordRecorder, surface, vad);
        await runtime.RunAsync(ct).ConfigureAwait(false);
    }

    internal void RemoveIfActive(string roomId, ActiveSession active)
    {
        if (_sessions.TryGetValue(roomId, out var current) && ReferenceEquals(current, active)) { _sessions.TryRemove(roomId, out _); }
    }

    private async Task StopSessionAsync(ActiveSession session, CancellationToken ct)
    {
        try { await session.Cts.CancelAsync().ConfigureAwait(false); }
        catch (ObjectDisposedException ex) { logger.LogDebug(ex, "Session CTS already disposed for room {RoomId}.", session.RoomId); }

        try { await session.RunTask.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Error stopping LiveKit session for room {RoomId}.", session.RoomId); }
    }

    internal async Task DisconnectAndDisposeRoomAsync(Room room)
    {
        try { if (room.IsConnected) { await room.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); } }
        catch (Exception ex) { logger.LogDebug(ex, "Error disconnecting LiveKit room."); }
        finally { SafeDisposeRoom(room); }
    }

    private void SafeDisposeRoom(Room room)
    {
        try { room.Dispose(); }
        catch (Exception ex) { logger.LogDebug(ex, "Error disposing LiveKit room."); }
    }

    internal sealed class ActiveSession(string roomId, Room room, CancellationTokenSource cts, bool captionsOnly)
    {
        public string RoomId { get; } = roomId;
        public Room Room { get; } = room;
        public CancellationTokenSource Cts { get; } = cts;
        public bool CaptionsOnly { get; } = captionsOnly;
        public bool SuppressSummary { get; set; }
        public Task RunTask { get; set; } = Task.CompletedTask;
    }
}
