using System.Collections.Concurrent;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using LiveKit.Rtc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using CallParticipant = IntoChat.OS.Modules.AI.Calls.Domain.Participant;
using ConversationParticipant = IntoChat.OS.Modules.Flutter.Conversations.Participant;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

/// <summary>
/// Optional RGBA-to-JPEG video frame encoder seam for forwarding sampled live camera frames
/// from LiveKit video tracks into multimodal realtime providers (such as Gemini Live).
/// </summary>
internal interface IVideoFrameEncoder
{
    byte[]? EncodeRgbaToJpeg(ReadOnlySpan<byte> rgba, int width, int height);
}

/// <summary>
/// Thin in-process LiveKit agent participant orchestrator running inside <c>IntoChat.OS.Kernel</c>.
/// Connects to LiveKit, then delegates media I/O to <see cref="LiveKitAudioBridge"/>,
/// DataChannel wire encoding to <see cref="CallDataChannelCodec"/>, and turn-taking to
/// <see cref="RealtimeVoiceTurnEngine"/>.
/// </summary>
internal sealed class InoLiveKitSessionHost(
    IConfiguration configuration,
    IMediaRoomPort mediaRoom,
    IVoiceClients voiceClients,
    INeuronProxies neuronProxies,
    IIntoChatOSBrains brains,
    EdgeAuthority edge,
    TimeProvider clock,
    ILogger<InoLiveKitSessionHost> logger,
    IVideoFrameEncoder? videoFrameEncoder = null,
    ConversationDefaults? defaults = null) : IInoCallAgentHost, IAsyncDisposable
{
    private string DefaultAgentId => (defaults ?? ConversationDefaults.Generic).DefaultAgentId;
    internal string EventTopic => $"{DefaultAgentId}.call.events";
    internal string ControlTopic => $"{DefaultAgentId}.call.control";
    internal string AgentIdentity => $"agent-{DefaultAgentId}";
    internal string AgentDisplayName => DefaultAgentId.Length > 0
        ? string.Concat(char.ToUpperInvariant(DefaultAgentId[0]), DefaultAgentId[1..])
        : "Assistant";
    internal const int OutputSampleRate = 24_000;
    private static readonly TimeSpan HumanJoinTimeout = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, ActiveSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

    public async Task<AgentDispatchResult> EnsureJoinedAsync(
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        CallVoicePreferences? voicePreferences,
        CancellationToken ct = default)
    {
        var connectUrl = ResolveConnectUrl(configuration);
        if (string.IsNullOrWhiteSpace(connectUrl))
        {
            return new AgentDispatchResult(Dispatched: false, Error: "LiveKit ServerUrl is not configured.");
        }

        if (_sessions.TryGetValue(roomId.Value, out var existing) && !existing.RunTask.IsCompleted)
        {
            return new AgentDispatchResult(Dispatched: true);
        }

        RoomJoinToken joinToken;
        try
        {
            var agent = new CallParticipant(ParticipantId.From(AgentIdentity), AgentDisplayName, ParticipantKind.Agent);
            joinToken = await mediaRoom.IssueJoinTokenAsync(roomId, agent, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to mint LiveKit agent token for room {RoomId}.", roomId.Value);
            return new AgentDispatchResult(Dispatched: false, Error: ex.Message);
        }

        var room = new Room();
        try
        {
            await room.ConnectAsync(
                connectUrl,
                joinToken.Token,
                new RoomOptions { AutoSubscribe = true },
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "LiveKit assistant participant failed to connect to {Url} for room {RoomId}.", connectUrl, roomId.Value);
            SafeDisposeRoom(room);
            return new AgentDispatchResult(Dispatched: false, Error: ex.Message);
        }

        try
        {
            if (room.LocalParticipant is { } local)
            {
                await local.SetNameAsync(AgentDisplayName).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not set LiveKit display name for room {RoomId}.", roomId.Value);
        }

        var sessionCts = new CancellationTokenSource();
        var active = new ActiveSession(roomId.Value, room, sessionCts);
        if (!_sessions.TryAdd(roomId.Value, active))
        {
            if (_sessions.TryGetValue(roomId.Value, out var winner) && !winner.RunTask.IsCompleted)
            {
                await DisconnectAndDisposeRoomAsync(room).ConfigureAwait(false);
                sessionCts.Dispose();
                return new AgentDispatchResult(Dispatched: true);
            }

            _sessions[roomId.Value] = active;
        }

        active.RunTask = Task.Run(
            () => RunRoomSessionAsync(active, hostBrain, roomId, conversationId, videoEnabled, voicePreferences),
            CancellationToken.None);

        return new AgentDispatchResult(Dispatched: true);
    }

    public async Task LeaveAsync(CallId roomId, CancellationToken ct = default)
    {
        if (!_sessions.TryRemove(roomId.Value, out var active))
        {
            return;
        }

        await StopSessionAsync(active, ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        var all = _sessions.Values.ToArray();
        _sessions.Clear();
        foreach (var session in all)
        {
            await StopSessionAsync(session, CancellationToken.None).ConfigureAwait(false);
        }
    }

    internal static string? ResolveConnectUrl(IConfiguration config)
    {
        var raw = config[$"{LiveKitOptions.SectionName}:InternalUrl"];
        if (string.IsNullOrWhiteSpace(raw))
        {
            raw = config[$"{LiveKitOptions.SectionName}:ServerUrl"];
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return "wss://" + trimmed["https://".Length..];
        }

        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return "ws://" + trimmed["http://".Length..];
        }

        return trimmed;
    }

    internal static bool IsAgentIdentity(string? identity)
        => !string.IsNullOrWhiteSpace(identity)
            && identity.Trim().StartsWith("agent-", StringComparison.OrdinalIgnoreCase);

    private static bool HasOnlyOwnerParticipant(Room room, BrainId hostBrain)
    {
        foreach (var p in room.RemoteParticipants.Values)
        {
            if (IsAgentIdentity(p.Identity)) { continue; }
            if (!string.Equals(p.Identity, hostBrain.Value, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    // Thin forwarding helpers preserved for unit test compatibility.
    internal static bool TryParseControlCommand(ReadOnlySpan<byte> data, out CallControlCommand command)
        => CallDataChannelCodec.TryDecodeControl(data, out command);

    internal static string BuildStateEventJson(string state)
        => CallDataChannelCodec.EncodeStateJson(state);

    internal static string BuildTranscriptEventJson(string speaker, string text, bool isFinal, string turnId)
        => CallDataChannelCodec.EncodeTranscriptJson(speaker, text, isFinal, turnId);

    internal static string BuildToolEventJson(string callId, string name, string status, string? label)
        => CallDataChannelCodec.EncodeToolJson(callId, name, status, label);

    internal static string BuildErrorEventJson(string message)
        => CallDataChannelCodec.EncodeErrorJson(message);

    private async Task RunRoomSessionAsync(
        ActiveSession active,
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        CallVoicePreferences? voicePreferences)
    {
        var room = active.Room;
        var ct = active.Cts.Token;
        var disconnectedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var humanJoinedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var trackTasks = new ConcurrentBag<Task>();
        var callRecord = new CallRecord { Started = clock.GetTimestamp() };
        var eventSink = new RoomEventSink(room, EventTopic, logger);

        void OnDisconnected(object? _, LiveKit.Proto.DisconnectReason __)
        {
            disconnectedTcs.TrySetResult();
            active.Cts.Cancel();
        }

        void OnParticipantConnected(object? _, LiveKit.Rtc.Participant participant)
        {
            if (!IsAgentIdentity(participant.Identity))
            {
                humanJoinedTcs.TrySetResult();
            }
        }

        void OnParticipantDisconnected(object? _, LiveKit.Rtc.Participant participant)
        {
            if (!IsAgentIdentity(participant.Identity) && CountHumans(room) == 0)
            {
                logger.LogInformation("Last human participant left LiveKit room {RoomId}; stopping assistant session.", roomId.Value);
                active.Cts.Cancel();
            }
        }

        room.Disconnected += OnDisconnected;
        room.ParticipantConnected += OnParticipantConnected;
        room.ParticipantDisconnected += OnParticipantDisconnected;

        LiveKitAudioBridge? audioBridge = null;
        IRealtimeClient? realtimeClient = null;
        IRealtimeClientSession? realtimeSession = null;
        IConversation? conversation = null;

        try
        {
            using var callerScope = edge.Enter(edge.Person(hostBrain.Value, hostBrain.Value, hostBrain));

            if (CountHumans(room) == 0)
            {
                var joined = await WaitForHumanOrDisconnectAsync(room, humanJoinedTcs.Task, disconnectedTcs.Task, ct).ConfigureAwait(false);
                if (!joined || ct.IsCancellationRequested || !room.IsConnected)
                {
                    logger.LogInformation("LiveKit room {RoomId} ended before any human joined; exiting cleanly.", roomId.Value);
                    return;
                }
            }

            var convKey = CallsEndpoints.NormalizeConversationKey(conversationId, hostBrain.Value);
            var rawConvShort = convKey.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase)
                ? convKey["conversations/".Length..]
                : convKey;
            if (!ConversationId.TryParse(rawConvShort, out var parsedConv))
            {
                _ = ConversationId.TryParse("main", out parsedConv);
            }

            conversation = neuronProxies.Get<IConversation>(new NeuronId(hostBrain, IConversation.Type, convKey));
            var talk = await voiceClients.Talk(hostBrain.Value, parsedConv, ct).ConfigureAwait(false);
            if (talk.Client is null)
            {
                var reason = talk.Unavailable ?? "No configured voice provider is ready for this brain.";
                logger.LogWarning("Assistant LiveKit session for room {RoomId} cannot start: {Reason}", roomId.Value, reason);
                await eventSink.PublishErrorAsync(reason, CancellationToken.None).ConfigureAwait(false);
                return;
            }

            realtimeClient = talk.Client;
            var rawVoice = !string.IsNullOrWhiteSpace(voicePreferences?.Voice)
                ? VoiceSettings.NormalizeVoicePersona(voicePreferences.Voice)
                : await VoiceSettings.ReadVoicePersonaAsync(neuronProxies, hostBrain, ct).ConfigureAwait(false);
            var resolvedVoice = ResolveProviderVoice(talk.Model, rawVoice);
            var isSoloOwnerCall = CountHumans(room) <= 1 && HasOnlyOwnerParticipant(room, hostBrain);
            // Security Gate (Finding S4): Only expose private personal_memory_search / behavior_authoring / run_brain_turn
            // tools when the owner is alone in a 1:1 call. External guests or multi-human calls never get private brain tool access!
            var curatedTools = (talk.RecordsItself || !isSoloOwnerCall)
                ? null
                : TalkToolDispatcher.CreateCuratedVoiceTools(neuronProxies, hostBrain);
            var instructions = talk.RecordsItself ? null : await BuildInstructionsAsync(conversation, ct).ConfigureAwait(false);
            var sessionOptions = TalkEndpoint.BuildSessionOptions(talk, resolvedVoice, instructions, curatedTools);

            realtimeSession = await realtimeClient.CreateSessionAsync(sessionOptions, ct).ConfigureAwait(false);
            audioBridge = await LiveKitAudioBridge.CreateAndPublishAsync(
                room,
                trackName: $"{DefaultAgentId}-audio",
                outputSampleRate: OutputSampleRate,
                clock: clock,
                logger: logger,
                ct: ct).ConfigureAwait(false);

            var pushToAskActive = 0;
            var tools = new TalkToolDispatcher(
                (talkEvent, token) => ForwardTalkEventAsync(eventSink, talkEvent, token),
                realtimeSession,
                (request, token, onTool) => TalkToolDispatcher.ExecuteBrainTurnAsync(conversation, brains, hostBrain.Value, request, token, onTool),
                logger,
                curatedTools: curatedTools?
                    .OfType<AIFunction>()
                    .Where(static f => !string.Equals(f.Name, TalkToolDispatcher.BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(static f => f.Name, StringComparer.OrdinalIgnoreCase));

            var turnEngine = new RealtimeVoiceTurnEngine(
                hostBrain,
                roomId,
                AgentDisplayName,
                neuronProxies,
                conversation,
                talk,
                realtimeSession,
                audioBridge,
                eventSink,
                tools,
                callRecord,
                countHumans: () => CountHumans(room),
                consumePushToAsk: () => Interlocked.Exchange(ref pushToAskActive, 0) != 0,
                logger);

            void OnDataReceived(object? _, DataReceivedEventArgs ev)
            {
                if (!string.Equals(ev.Topic, ControlTopic, StringComparison.Ordinal)
                    || !CallDataChannelCodec.TryDecodeControl(ev.Data, out var cmd))
                {
                    return;
                }

                if (cmd.Kind == CallControlCommandKind.Interrupt)
                {
                    turnEngine.Interrupt();
                    _ = RealtimeVoiceTurnEngine.SendCancelSafeAsync(realtimeSession, logger, ct);
                }
                else if (cmd.Kind == CallControlCommandKind.PushToAsk)
                {
                    Volatile.Write(ref pushToAskActive, cmd.Active ? 1 : 0);
                    if (cmd.Active)
                    {
                        audioBridge.ClearQueue();
                        tools.CancelActive();
                        _ = RealtimeVoiceTurnEngine.SendCancelSafeAsync(realtimeSession, logger, ct);
                    }
                    else
                    {
                        _ = RealtimeVoiceTurnEngine.SendCreateResponseSafeAsync(realtimeSession, logger, ct);
                    }
                }
            }

            void AttachRemoteTrack(RemoteTrack track, RemoteParticipant participant)
            {
                if (IsAgentIdentity(participant.Identity))
                {
                    return;
                }

                if (track is RemoteAudioTrack remoteAudio)
                {
                    trackTasks.Add(Task.Run(
                        () => audioBridge.PumpRemoteAudioAsync(
                            remoteAudio,
                            talk.InputRate,
                            realtimeSession,
                            ct,
                            isAssistantSpeaking: () => turnEngine.IsSpeaking,
                            onLocalBargeInAsync: async () =>
                            {
                                turnEngine.Interrupt();
                                await RealtimeVoiceTurnEngine.SendCancelSafeAsync(realtimeSession, logger, ct).ConfigureAwait(false);
                                await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
                            }),
                        CancellationToken.None));
                }
                else if (track is RemoteVideoTrack remoteVideo && videoFrameEncoder is not null)
                {
                    trackTasks.Add(Task.Run(
                        () => audioBridge.PumpRemoteVideoAsync(remoteVideo, videoFrameEncoder, realtimeSession, ct),
                        CancellationToken.None));
                }
            }

            void OnTrackSubscribed(object? _, TrackSubscribedEventArgs ev)
                => AttachRemoteTrack(ev.Track, ev.Participant);

            room.DataReceived += OnDataReceived;
            room.TrackSubscribed += OnTrackSubscribed;

            try
            {
                foreach (var participant in room.RemoteParticipants.Values)
                {
                    if (IsAgentIdentity(participant.Identity)) { continue; }
                    foreach (var pub in participant.TrackPublications.Values)
                    {
                        if (pub.Track is RemoteTrack existingTrack)
                        {
                            AttachRemoteTrack(existingTrack, participant);
                        }
                    }
                }

                await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);

                if (CountHumans(room) <= 1 && !talk.RecordsItself)
                {
                    _ = RealtimeVoiceTurnEngine.SendCreateResponseSafeAsync(realtimeSession, logger, ct);
                }

                await turnEngine.RunAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                room.DataReceived -= OnDataReceived;
                room.TrackSubscribed -= OnTrackSubscribed;
                await tools.CancelAndDrainAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogDebug("Assistant LiveKit session cancelled for room {RoomId}.", roomId.Value);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Assistant LiveKit session error in room {RoomId}.", roomId.Value);
            await eventSink.PublishErrorAsync(ex.Message, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            room.Disconnected -= OnDisconnected;
            room.ParticipantConnected -= OnParticipantConnected;
            room.ParticipantDisconnected -= OnParticipantDisconnected;

            active.Cts.Cancel();
            try
            {
                await Task.WhenAll(trackTasks.ToArray()).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Track pump drain finished with notice for room {RoomId}.", roomId.Value);
            }

            if (conversation is not null)
            {
                using var summaryScope = edge.Enter(edge.Person(hostBrain.Value, hostBrain.Value, hostBrain));
                await PostCallSummarySafeAsync(conversation, roomId.Value, videoEnabled, callRecord).ConfigureAwait(false);
            }

            if (realtimeSession is not null)
            {
                try { await realtimeSession.DisposeAsync().ConfigureAwait(false); }
                catch (Exception ex) { logger.LogDebug(ex, "Error disposing realtime session for room {RoomId}.", roomId.Value); }
            }

            realtimeClient?.Dispose();
            audioBridge?.Dispose();
            await DisconnectAndDisposeRoomAsync(room).ConfigureAwait(false);

            if (_sessions.TryGetValue(roomId.Value, out var current) && ReferenceEquals(current, active))
            {
                _sessions.TryRemove(roomId.Value, out _);
            }

            active.Cts.Dispose();
        }
    }

    private static Task ForwardTalkEventAsync(ICallEventSink sink, TalkEvent talkEvent, CancellationToken ct)
        => talkEvent switch
        {
            TalkTool tool => sink.PublishToolAsync(tool.CallId, tool.Name, tool.Status, tool.Label, ct),
            TalkState state => sink.PublishStateAsync(state.State, ct),
            TalkError err => sink.PublishErrorAsync(err.Message, ct),
            _ => Task.CompletedTask,
        };

    private async Task<bool> WaitForHumanOrDisconnectAsync(
        Room room,
        Task humanJoinedTask,
        Task disconnectedTask,
        CancellationToken ct)
    {
        if (CountHumans(room) > 0)
        {
            return true;
        }

        var timeoutTask = Task.Delay(HumanJoinTimeout, ct);
        var winner = await Task.WhenAny(humanJoinedTask, disconnectedTask, timeoutTask).ConfigureAwait(false);
        if (winner == disconnectedTask || !room.IsConnected)
        {
            return false;
        }

        return CountHumans(room) > 0 || winner == humanJoinedTask;
    }

    private static int CountHumans(Room room)
        => room.RemoteParticipants.Values.Count(static p => !IsAgentIdentity(p.Identity));

    private static string? ResolveProviderVoice(ModelId? model, string? rawVoice)
    {
        var card = model is { Value.Length: > 0 } ? KnownModels.Find(model.Value.Value) : null;
        if (card?.Provider == AiProvider.Google)
        {
            return rawVoice;
        }

        return VoiceSettings.ResolveOpenAiRealtimeVoice(rawVoice);
    }

    private async Task<string> BuildInstructionsAsync(IConversation conversation, CancellationToken ct)
    {
        var sb = new StringBuilder(TalkEndpoint.DefaultPersona);
        sb.AppendLine();
        sb.Append("When the call begins, greet the user briefly in one natural sentence.");
        try
        {
            var view = await conversation.Read().WaitAsync(ct).ConfigureAwait(false);
            var recent = view.Entries.OfType<Said>().TakeLast(12).ToArray();
            if (recent.Length > 0)
            {
                sb.AppendLine().AppendLine().AppendLine("Recent conversation context:");
                foreach (var entry in recent)
                {
                    sb.Append(entry.By is ConversationParticipant.Human ? "User" : "Assistant").Append(": ").AppendLine(entry.Text);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not read recent conversation history for LiveKit call instructions.");
        }

        return sb.ToString();
    }

    private async Task PostCallSummarySafeAsync(IConversation conversation, string roomId, bool videoEnabled, CallRecord callRecord)
    {
        try
        {
            var elapsed = clock.GetElapsedTime(callRecord.Started);
            var summary = callRecord.BuildSummary(
                roomId: roomId,
                duration: elapsed,
                endedAt: clock.GetUtcNow(),
                assistantName: AgentDisplayName,
                mode: videoEnabled ? "video" : "voice");
            if (summary is null) { return; }
            await conversation.PostCallSummary(summary, $"livekit-call-{roomId}-{callRecord.Started}").ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Failed to post LiveKit call summary for room {RoomId}.", roomId);
        }
    }

    private async Task StopSessionAsync(ActiveSession session, CancellationToken ct)
    {
        try { await session.Cts.CancelAsync().ConfigureAwait(false); }
        catch (ObjectDisposedException ex)
        {
            logger.LogDebug(ex, "Session CTS already disposed for room {RoomId}.", session.RoomId);
        }

        try
        {
            await session.RunTask.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Timed out or noticed error stopping LiveKit session for room {RoomId}.", session.RoomId);
        }
    }

    private async Task DisconnectAndDisposeRoomAsync(Room room)
    {
        try
        {
            if (room.IsConnected)
            {
                await room.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Error disconnecting LiveKit room.");
        }
        finally
        {
            SafeDisposeRoom(room);
        }
    }

    private void SafeDisposeRoom(Room room)
    {
        try { room.Dispose(); }
        catch (Exception ex) { logger.LogDebug(ex, "Error disposing LiveKit room."); }
    }

    private sealed class RoomEventSink(Room room, string eventTopic, ILogger logger) : ICallEventSink
    {
        public Task PublishStateAsync(string state, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeStateJson(state), ct);

        public Task PublishTranscriptAsync(string speaker, string text, bool isFinal, string turnId, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeTranscriptJson(speaker, text, isFinal, turnId), ct);

        public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeToolJson(callId, name, status, label), ct);

        public Task PublishErrorAsync(string message, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeErrorJson(message), ct);

        private async Task PublishJsonAsync(string json, CancellationToken ct)
        {
            if (!room.IsConnected || room.LocalParticipant is not { } local)
            {
                return;
            }

            try
            {
                var bytes = CallDataChannelCodec.ToUtf8Bytes(json);
                await local.PublishDataAsync(bytes, new DataPublishOptions { Reliable = true, Topic = eventTopic }).WaitAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Failed to publish LiveKit call event DataPacket.");
            }
        }
    }

    private sealed class ActiveSession(string roomId, Room room, CancellationTokenSource cts)
    {
        public string RoomId { get; } = roomId;
        public Room Room { get; } = room;
        public CancellationTokenSource Cts { get; } = cts;
        public Task RunTask { get; set; } = Task.CompletedTask;
    }
}
