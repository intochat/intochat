// Consolidated by IntoChat OS v1.6 Slice 10.

// Source: Infrastructure/InoLiveKitSessionHost.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using System.Collections.Concurrent;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Sdk.AI.Agents;
    using IntoChat.Sdk.AI.Knowledge;
    using IntoChat.Sdk.AI.Models;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Sdk.AI.Voice;
    using IntoChat.Sdk.AI.Devices.Voice;
    using LiveKit.Rtc;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;
    using CallParticipant = IntoChat.Software.Calls.Domain.Participant;

    internal sealed class InoLiveKitSessionHost(
        IConfiguration configuration,
        IMediaRoomPort mediaRoom,
        IVoiceClients voiceClients,
        INeuronProxies neuronProxies,
        IIntoChatOSBrains brains,
        CallerAuthority edge,
        TimeProvider clock,
        ILogger<InoLiveKitSessionHost> logger,
        object? identity = null,
        CallRecordRecorder? recordRecorder = null,
        object? surface = null,
        IVoiceActivityDetector? vad = null,
        [FromKeyedServices("intochat.assistant")] IChatClient? assistantChat = null) : IInoCallAgentHost, IAsyncDisposable
    {
        internal IChatClient? SummaryChatClient => assistantChat;
        private string DefaultAgentId => ChatDefaults.DefaultAgentId;
        internal string EventTopic => $"{DefaultAgentId}.call.events";
        internal string ControlTopic => $"{DefaultAgentId}.call.control";
        internal string AgentIdentity => $"agent-{DefaultAgentId}";
        internal string AgentDisplayName => "Ino";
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
            var callRecord = new CallRecord(clock) { Started = clock.GetTimestamp() };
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
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException or InvalidOperationException or ObjectDisposedException) { logger.LogDebug(ex, "Error disconnecting LiveKit room."); }
            finally { SafeDisposeRoom(room); }
        }

        private void SafeDisposeRoom(Room room)
        {
            try { room.Dispose(); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { logger.LogDebug(ex, "Error disposing LiveKit room."); }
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
}

// Source: Infrastructure/LiveKitAudioEgressPipeline.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using IntoChat.Software.Calls.Infrastructure.Media;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using System.Threading.Channels;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Sdk.AI.Voice;
    using LiveKit.Rtc;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Logging;

    internal sealed class LiveKitAudioEgressPipeline : ICallAudioOutput, ICallEventSink, IAsyncDisposable
    {
        private const int OutboundChannelCapacity = 64;

        private readonly LiveKitAudioBridge _bridge;
        private readonly Room _room;
        private readonly string _eventTopic;
        private readonly ILogger _logger;
        private readonly Channel<(byte[] Pcm, long Generation)> _outbound;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _pumpTask;
        private long _generation;
        private int _turnEpoch;

        public LiveKitAudioEgressPipeline(LiveKitAudioBridge bridge, Room room, string eventTopic, ILogger logger)
        {
            _bridge = bridge;
            _room = room;
            _eventTopic = eventTopic;
            _logger = logger;
            _outbound = Channel.CreateBounded<(byte[], long)>(new BoundedChannelOptions(OutboundChannelCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait,
            });
            _pumpTask = Task.Run(PumpOutboundAsync);
        }

        public async Task PublishPcmAsync(byte[] pcm16, CancellationToken ct)
        {
            if (pcm16.Length < 2) { return; }
            var gen = Volatile.Read(ref _generation);
            await _outbound.Writer.WriteAsync((pcm16, gen), ct).ConfigureAwait(false);
        }

        public void ClearQueue()
        {
            Interlocked.Increment(ref _generation);
            while (_outbound.Reader.TryRead(out _)) { }
            _bridge.ClearQueue();
        }

        public Task PublishStateAsync(string state, CancellationToken ct)
        {
            var json = string.Equals(state, "speaking", StringComparison.Ordinal)
                ? CallDataChannelCodec.EncodeStateJson(state, Interlocked.Increment(ref _turnEpoch))
                : CallDataChannelCodec.EncodeStateJson(state);
            return PublishJsonAsync(json, ct);
        }

        public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeToolJson(callId, name, status, label), ct);

        public Task PublishErrorAsync(string message, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeErrorJson(message), ct);

        public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeCapabilitiesJson(answer, captions, answerReason), ct);

        public static Task ForwardTalkEventAsync(ICallEventSink sink, TalkEvent talkEvent, CancellationToken ct)
            => talkEvent switch
            {
                TalkTool tool => sink.PublishToolAsync(tool.CallId, tool.Name, tool.Status, tool.Label, ct),
                TalkState state => sink.PublishStateAsync(state.State, ct),
                TalkError err => sink.PublishErrorAsync(err.Message, ct),
                _ => Task.CompletedTask,
            };

        public static void HandleControlPacket(
            DataReceivedEventArgs ev, string controlTopic, CallSession call, ConversationFloor floor,
            CascadedBrainResponder? cascaded, RealtimeVoiceTurnEngine? turnEngine, ICallAudioOutput? audioOutput,
            TalkToolDispatcher? tools, IRealtimeClientSession? realtimeSession, ICallEventSink eventSink, ILogger logger, CancellationToken ct)
        {
            if ((turnEngine is null && cascaded is null) || !string.Equals(ev.Topic, controlTopic, StringComparison.Ordinal)
                || !CallDataChannelCodec.TryDecodeControl(ev.Data, out var cmd))
            {
                return;
            }

            if (cmd.Kind == CallControlCommandKind.Interrupt)
            {
                cascaded?.Interrupt();
                _ = turnEngine is not null ? turnEngine.InterruptAndNotifyAsync(ct) : eventSink.PublishStateAsync("listening", ct);
                return;
            }

            if (cmd.Kind == CallControlCommandKind.PushToAsk)
            {
                HandlePushToAsk(cmd.Active, call, floor, cascaded, turnEngine, audioOutput, tools, realtimeSession, logger, ct);
            }
        }

        private static void HandlePushToAsk(
            bool active, CallSession call, ConversationFloor floor, CascadedBrainResponder? cascaded,
            RealtimeVoiceTurnEngine? turnEngine, ICallAudioOutput? audioOutput, TalkToolDispatcher? tools,
            IRealtimeClientSession? realtimeSession, ILogger logger, CancellationToken ct)
        {
            floor.Ask(active, out var interrupted);
            if (active)
            {
                cascaded?.Interrupt();
                audioOutput?.ClearQueue();
                tools?.CancelActive();
                if (turnEngine is not null && interrupted is not null) { _ = turnEngine.InterruptAndNotifyAsync(ct); }
            }
            else if (realtimeSession is not null && call.Audience is CallAudience.SoloOwner)
            {
                _ = VoiceRealtimeSessionCommands.SendCreateResponseSafeAsync(realtimeSession, logger, ct);
            }
        }

        private async Task PumpOutboundAsync()
        {
            try
            {
                await foreach (var (pcm, gen) in _outbound.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
                {
                    if (gen != Volatile.Read(ref _generation)) { continue; }
                    await _bridge.PublishPcmAsync(pcm, _cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException or TimeoutException) { _logger.LogDebug(ex, "LiveKit outbound audio pump stopped."); }
        }

        private async Task PublishJsonAsync(string json, CancellationToken ct)
        {
            if (!_room.IsConnected || _room.LocalParticipant is not { } local) { return; }
            try
            {
                var bytes = CallDataChannelCodec.ToUtf8Bytes(json);
                await local.PublishDataAsync(bytes, new DataPublishOptions { Reliable = true, Topic = _eventTopic }).WaitAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Failed to publish LiveKit call event DataPacket.");
            }
        }

        public async ValueTask DisposeAsync()
        {
            _outbound.Writer.TryComplete();
            await _cts.CancelAsync().ConfigureAwait(false);
            try { await _pumpTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            finally
            {
                _cts.Dispose();
                _bridge.Dispose();
            }
        }
    }

    internal sealed class RoomDataChannelEventSink(Room room, string eventTopic, ILogger logger) : ICallEventSink
    {
        private int _turnEpoch;

        public Task PublishStateAsync(string state, CancellationToken ct)
        {
            var json = string.Equals(state, "speaking", StringComparison.Ordinal)
                ? CallDataChannelCodec.EncodeStateJson(state, Interlocked.Increment(ref _turnEpoch))
                : CallDataChannelCodec.EncodeStateJson(state);
            return PublishJsonAsync(json, ct);
        }

        public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeToolJson(callId, name, status, label), ct);

        public Task PublishErrorAsync(string message, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeErrorJson(message), ct);

        public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeCapabilitiesJson(answer, captions, answerReason), ct);

        private async Task PublishJsonAsync(string json, CancellationToken ct)
        {
            if (!room.IsConnected || room.LocalParticipant is not { } local) { return; }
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
}

// Source: Infrastructure/LiveKitAudioIngressPipeline.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Media;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using System.Threading.Channels;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Sdk.AI.Voice;
    using IntoChat.Sdk.AI.Devices.Voice;
    using LiveKit.Rtc;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Logging;

    internal sealed class LiveKitAudioIngressPipeline(
        BrainId hostBrain,
        string defaultAgentId,
        int inputRate,
        VoiceLocalePolicy locale,
        CallSession call,
        ConversationFloor floor,
        CallRecord callRecord,
        ICallTranscript transcript,
        ICallTranscriptWriter transcripts,
        ICallEventSink eventSink,
        IVoiceClients voiceClients,
        CallerAuthority edge,
        TimeProvider clock,
        ILogger logger,
        Action<string> setLastUtterance,
        LiveKitAudioBridge? audioBridge = null,
        IRealtimeClientSession? realtimeSession = null,
        RealtimeVoiceTurnEngine? turnEngine = null,
        CascadedBrainResponder? cascadedResponder = null,
        IVoiceActivityDetector? vadDetector = null)
    {
        private const int AudioFrameChannelCapacity = 64;

        public async Task RunTrackAsync(
            RemoteAudioTrack remoteAudio,
            string participantId,
            string participantName,
            Caller? sessionScope,
            CancellationToken ct)
        {
            using var pumpScope = sessionScope is not null ? edge.Enter(sessionScope) : null;
            var stt = CreateTranscriber(remoteAudio, participantId, participantName, ct);
            using var trackVad = audioBridge is not null ? vadDetector?.Open(inputRate) : null;
            var frames = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(AudioFrameChannelCapacity)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.DropOldest,
            });

            var consumer = ConsumeFramesAsync(frames.Reader, stt, trackVad, ct);
            try
            {
                await ReadLiveKitFramesAsync(remoteAudio, frames.Writer, ct).ConfigureAwait(false);
            }
            finally
            {
                frames.Writer.TryComplete();
                await consumer.ConfigureAwait(false);
                await stt.FlushUtteranceAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }

        private async Task ReadLiveKitFramesAsync(RemoteAudioTrack track, ChannelWriter<byte[]> writer, CancellationToken ct)
        {
            try
            {
                await using var stream = AudioStream.FromTrack(track, (uint)inputRate, numChannels: 1);
                await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
                {
                    var bytes = frameEvent.Frame.DataBytes;
                    if (bytes.Length > 0) { writer.TryWrite(bytes); }
                }
            }
            catch (OperationCanceledException) { logger.LogDebug("LiveKit ingress stream cancelled."); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException or TimeoutException) { logger.LogDebug(ex, "LiveKit ingress stream ended."); }
        }

        private async Task ConsumeFramesAsync(
            ChannelReader<byte[]> reader, ParticipantSpeechTranscriber stt, IVoiceActivity? trackVad, CancellationToken ct)
        {
            var bargeInTriggered = false;
            try
            {
                await foreach (var bytes in reader.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    if (trackVad is not null && LiveKitAudioBridge.CheckVadBargeIn(trackVad, bytes, LiveKitAudioBridge.DefaultBargeInDuration, ref bargeInTriggered))
                    {
                        await BargeInAsync(ct).ConfigureAwait(false);
                    }

                    await stt.ProcessFrameAsync(bytes, ct).ConfigureAwait(false);
                    if (realtimeSession is not null && call.Audience is CallAudience.SoloOwner && call.Answers)
                    {
                        await realtimeSession.SendAsync(new InputAudioBufferAppendRealtimeClientMessage(new DataContent(bytes, "audio/pcm")), ct).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or ObjectDisposedException or TimeoutException or System.Net.WebSockets.WebSocketException) { logger.LogDebug(ex, "LiveKit ingress consumer stopped."); }
        }

        private ParticipantSpeechTranscriber CreateTranscriber(
            RemoteAudioTrack remoteAudio, string participantId, string participantName, CancellationToken ct)
            => new(
                hostBrain.Value, participantId, participantName, inputRate, voiceClients, callRecord, logger,
                sink: new TrackTranscriptionSink(this, remoteAudio.Sid, ct),
                speechLanguage: locale.IsoCode);

        private sealed class TrackTranscriptionSink(
            LiveKitAudioIngressPipeline owner,
            string? trackSid,
            CancellationToken sessionCt) : IParticipantTranscriptionSink
        {
            public Task OnUtteranceAsync(ParticipantUtterance utterance, CancellationToken ct)
                => owner.HandleUtteranceAsync(trackSid, utterance, ct, sessionCt);

            public Task OnUnavailableAsync(string reason)
                => owner.NotifyTranscriptionUnavailableAsync(reason);
        }

        private Task NotifyTranscriptionUnavailableAsync(string reason)
            => eventSink.PublishErrorAsync($"Transcription unavailable: {reason}", CancellationToken.None);

        private async Task HandleUtteranceAsync(string? trackSid, ParticipantUtterance utterance, CancellationToken token, CancellationToken sessionCt)
        {
            await transcripts.WriteAsync(
                new TranscriptSegment(
                    utterance.TurnId, utterance.ParticipantId, utterance.Speaker, utterance.Text,
                    utterance.IsFinal, clock.GetUtcNow(), trackSid, utterance.ParticipantId),
                token).ConfigureAwait(false);

            if (!utterance.IsFinal)
            {
                await BargeInAsync(token).ConfigureAwait(false);
                return;
            }

            if (turnEngine is null && cascadedResponder is null) { return; }

            setLastUtterance(utterance.Text);
            turnEngine?.NoteHeardText(utterance.Text, utterance.ParticipantId);
            var action = CallTurnPolicy.Decide(call, CallTurnPolicy.Addressed(defaultAgentId, utterance.Text), floor.TakeAskTurn());
            if (action is TurnAction.Capture || (action is TurnAction.AnswerFromAudio && realtimeSession is not null)) { return; }

            await DispatchResponseAsync(utterance, token, sessionCt).ConfigureAwait(false);
        }

        private async Task DispatchResponseAsync(ParticipantUtterance utterance, CancellationToken token, CancellationToken sessionCt)
        {
            if (cascadedResponder is not null)
            {
                if (call.Audience is CallAudience.SoloOwner) { cascadedResponder.EnqueuePrompt(utterance.Text, sessionCt); return; }
                var history = await transcript.Read(0, 500, token).ConfigureAwait(false);
                var formatted = CallPrompt.Format(
                    history, utterance.TurnId, utterance.Speaker, utterance.Text,
                    CallTurnPolicy.MayUseOwnerTools(call, utterance.ParticipantId));
                cascadedResponder.EnqueuePrompt(formatted, sessionCt);
                return;
            }

            if (realtimeSession is not null)
            {
                var history = await transcript.Read(0, 500, token).ConfigureAwait(false);
                var prompt = CallPrompt.Format(
                    history, utterance.TurnId, utterance.Speaker, utterance.Text,
                    CallTurnPolicy.MayUseOwnerTools(call, utterance.ParticipantId));
                await eventSink.PublishStateAsync("thinking", token).ConfigureAwait(false);
                await VoiceRealtimeSessionCommands.SendUserPromptAndCreateResponseSafeAsync(realtimeSession, prompt, logger, token).ConfigureAwait(false);
            }
        }

        private async Task BargeInAsync(CancellationToken ct)
        {
            if (cascadedResponder is { IsSpeaking: true })
            {
                cascadedResponder.Interrupt();
                await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
            }
            else if (turnEngine is { IsSpeaking: true } && call.Audience is CallAudience.SoloOwner)
            {
                await turnEngine.InterruptAndNotifyAsync(ct).ConfigureAwait(false);
            }
        }
    }
}

// Source: Infrastructure/LiveKitHealthCheck.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using System.Net;
    using System.Net.Http.Headers;
    using System.Text;
    using IntoChat.Sdk.Connectors.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Diagnostics.HealthChecks;
    using Microsoft.Extensions.Logging;

    internal sealed partial class LiveKitHealthCheck(
        IConfiguration configuration,
        IEgress egress,
        TimeProvider clock,
        ILogger<LiveKitHealthCheck>? logger = null) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            var rawServerUrl = configuration[$"{LiveKitOptions.SectionName}:ServerUrl"];
            var rawInternalUrl = configuration[$"{LiveKitOptions.SectionName}:InternalUrl"];
            var topology = configuration[IntoChatOSNames.TopologyKey];

            if (string.IsNullOrWhiteSpace(rawServerUrl) && string.IsNullOrWhiteSpace(rawInternalUrl))
            {
                return string.Equals(topology, IntoChatOSNames.TopologyCloud, StringComparison.OrdinalIgnoreCase)
                    ? HealthCheckResult.Degraded("LiveKit is not configured on cloud topology.")
                    : HealthCheckResult.Healthy("LiveKit is not configured; direct local 1:1 UDS/WebSocket voice transport is active.");
            }

            if (IsSovereignDefaultLoopback(topology, rawServerUrl, rawInternalUrl))
            {
                return HealthCheckResult.Healthy("Sovereign OS uses containerless direct UDS audio transport for 1:1 Ino voice.");
            }

            var options = new LiveKitOptions();
            configuration.GetSection(LiveKitOptions.SectionName).Bind(options);
            try { options.EnsureSecureCredentials(); }
            catch (InvalidOperationException ex) { return HealthCheckResult.Degraded(ex.Message); }

            return await ProbeLiveKitAsync(options, cancellationToken).ConfigureAwait(false);
        }

        private bool IsSovereignDefaultLoopback(string? topology, string? rawServerUrl, string? rawInternalUrl)
            => IntoChatOSNames.IsSovereignTopology(topology)
                && string.IsNullOrWhiteSpace(rawInternalUrl)
                && Uri.TryCreate(rawServerUrl?.Trim(), UriKind.Absolute, out var candidate)
                && candidate.IsLoopback
                && string.Equals(
                    configuration[$"{LiveKitOptions.SectionName}:ApiKey"] ?? LiveKitOptions.DefaultDevKey,
                    LiveKitOptions.DefaultDevKey,
                    StringComparison.Ordinal);

        private async Task<HealthCheckResult> ProbeLiveKitAsync(LiveKitOptions options, CancellationToken ct)
        {
            var targetBase = string.IsNullOrWhiteSpace(options.InternalUrl) ? options.ServerUrl : options.InternalUrl;
            var httpBase = targetBase.Replace("wss://", "https://", StringComparison.OrdinalIgnoreCase)
                .Replace("ws://", "http://", StringComparison.OrdinalIgnoreCase).TrimEnd('/');
            var now = clock.GetUtcNow();
            var adminJwt = LiveKitMediaRoomAdapter.CreateLiveKitAdminJwt(
                options.ApiKey, options.ApiSecret, string.Empty,
                now.AddSeconds(-30).ToUnixTimeSeconds(), now.AddMinutes(2).ToUnixTimeSeconds(), roomList: true);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"{httpBase}/twirp/livekit.RoomService/ListRooms")
                {
                    Content = new StringContent("{\"names\":[\"__intochat_healthcheck__\"]}", Encoding.UTF8, "application/json"),
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
                using var client = egress.Client(LiveKitMediaRoomAdapter.HttpClientName);
                using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
                return EvaluateProbeResponse(httpBase, options.ApiKey, response.StatusCode, response.IsSuccessStatusCode);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (logger is not null) { LogHealthCheckUnreachable(logger, ex, httpBase); }
                return HealthCheckResult.Degraded($"LiveKit '{httpBase}' unreachable: {ex.Message}");
            }
        }

        private static HealthCheckResult EvaluateProbeResponse(string httpBase, string apiKey, HttpStatusCode status, bool ok)
        {
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                var keyPrefix = apiKey.Length <= 6 ? apiKey : apiKey[..6] + "…";
                return HealthCheckResult.Unhealthy(
                    $"LiveKit server '{httpBase}' rejected token ({(int)status}). Verify LiveKit:ServerUrl matches LiveKit:ApiKey ('{keyPrefix}') and LiveKit:ApiSecret.");
            }

            return ok
                ? HealthCheckResult.Healthy($"LiveKit '{httpBase}' authenticated.")
                : HealthCheckResult.Degraded($"LiveKit '{httpBase}' returned HTTP {(int)status}.");
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "LiveKit '{HttpBase}' health check unreachable")]
        private static partial void LogHealthCheckUnreachable(ILogger logger, Exception error, string httpBase);
    }
}

// Source: Infrastructure/LiveKitMediaRoomAdapter.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using System.Buffers.Text;
    using System.Net.Http.Headers;
    using System.Security.Cryptography;
    using System.Text;
    using IntoChat.Sdk.Connectors.Http;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Sdk.AI.Media;
    using IntoChat.Sdk.AI.Voice;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Logging;

    internal sealed partial class LiveKitMediaRoomAdapter(
        IConfiguration configuration,
        IEgress egress,
        TimeProvider clock,
        ILogger<LiveKitMediaRoomAdapter> logger) : IMediaRoomPort
    {
        internal const string HttpClientName = "ai.calls.livekit";

        public bool IsConfigured => !string.IsNullOrWhiteSpace(configuration[$"{LiveKitOptions.SectionName}:ServerUrl"]);

        private LiveKitOptions ReadOptions()
        {
            var options = new LiveKitOptions();
            configuration.GetSection(LiveKitOptions.SectionName).Bind(options);
            options.EnsureSecureCredentials();
            return options;
        }

        public Task<RoomJoinToken> IssueJoinTokenAsync(CallId roomId, Participant participant, CancellationToken ct)
        {
            var options = ReadOptions();
            var now = clock.GetUtcNow();
            var jwt = CreateLiveKitJwt(
                options.ApiKey.Trim(),
                options.ApiSecret.Trim(),
                roomId.Value,
                participant.Id.Value,
                participant.DisplayName,
                now.AddSeconds(-30).ToUnixTimeSeconds(),
                now.Add(options.TokenTtl).ToUnixTimeSeconds(),
                participant.Kind == ParticipantKind.Agent ? CallParticipantRole.Assistant : CallParticipantRole.Human);

            IntoChat.Telemetry.IntoChatTelemetry.CallsTransportMode.Add(
                1,
                new KeyValuePair<string, object?>("mode", "livekit_sframe"),
                new KeyValuePair<string, object?>("room", roomId.Value));

            return Task.FromResult(new RoomJoinToken(options.ServerUrl, jwt, roomId.Value, participant.Id.Value));
        }

        public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
            => DispatchAgentAsync(roomId, brainId, conversationId, options: null, ct);

        public async Task<AgentDispatchResult> DispatchAgentAsync(
            CallId roomId, string brainId, string conversationId, CallAgentDispatchOptions? options, CancellationToken ct)
        {
            var liveKit = ReadOptions();
            var dispatchBase = string.IsNullOrWhiteSpace(liveKit.InternalUrl) ? liveKit.ServerUrl : liveKit.InternalUrl;
            var httpBase = dispatchBase
                .Replace("wss://", "https://", StringComparison.OrdinalIgnoreCase)
                .Replace("ws://", "http://", StringComparison.OrdinalIgnoreCase)
                .TrimEnd('/');

            var now = clock.GetUtcNow();
            var adminJwt = CreateLiveKitAdminJwt(
                liveKit.ApiKey, liveKit.ApiSecret, roomId.Value,
                now.AddSeconds(-5).ToUnixTimeSeconds(), now.AddMinutes(5).ToUnixTimeSeconds());

            using var request = BuildDispatchRequest(httpBase, adminJwt, roomId, brainId, conversationId, options);
            return await SendDispatchAsync(request, roomId, ct).ConfigureAwait(false);
        }

        private HttpRequestMessage BuildDispatchRequest(
            string httpBase, string adminJwt, CallId roomId, string brainId, string conversationId, CallAgentDispatchOptions? options)
        {
            var rawVoice = string.IsNullOrWhiteSpace(options?.Voice) ? configuration["OpenAI:RealtimeVoice"] : options.Voice;
            var voiceAgentName = configuration["LiveKit:VoiceAgentName"];
            if (string.IsNullOrWhiteSpace(voiceAgentName))
            {
                voiceAgentName = $"{IntoChat.Sdk.AI.Agents.ChatDefaults.DefaultAgentId}-voice";
            }

            var metadata = JsonSerializer.Serialize(
                new LiveKitDispatchMetadataWire(
                    brainId, conversationId, roomId.Value, true, options?.VideoEnabled ?? false,
                    string.IsNullOrWhiteSpace(options?.ModelId) ? null : options.ModelId.Trim(),
                    configuration["OpenAI:RealtimeModel"],
                    VoiceSettings.ResolveOpenAiRealtimeVoice(rawVoice)),
                PluginsMediaJsonContext.Default.LiveKitDispatchMetadataWire);

            var body = JsonSerializer.Serialize(
                new LiveKitDispatchWireRequest(voiceAgentName, roomId.Value, metadata),
                PluginsMediaJsonContext.Default.LiveKitDispatchWireRequest);

            var request = new HttpRequestMessage(HttpMethod.Post, $"{httpBase}/twirp/livekit.AgentDispatchService/CreateDispatch")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            return request;
        }

        private async Task<AgentDispatchResult> SendDispatchAsync(HttpRequestMessage request, CallId roomId, CancellationToken ct)
        {
            try
            {
                using var client = egress.Client(HttpClientName);
                using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var error = $"LiveKit agent dispatch returned {(int)response.StatusCode}: {body}".Trim();
                    LogDispatchStatus(logger, (int)response.StatusCode, roomId.Value);
                    return new AgentDispatchResult(Dispatched: false, Error: error);
                }

                return new AgentDispatchResult(Dispatched: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogDispatchFailed(logger, ex, roomId.Value);
                return new AgentDispatchResult(Dispatched: false, Error: ex.Message);
            }
        }

        internal static string CreateLiveKitAdminJwt(string apiKey, string apiSecret, string roomName, long nbf, long exp, bool roomList = false)
        {
            var payloadJson = JsonSerializer.Serialize(
                new LiveKitAdminJwtWire(apiKey.Trim(), nbf, exp, new LiveKitAdminVideoGrantWire(true, true, roomList ? true : null, roomName)),
                PluginsMediaJsonContext.Default.LiveKitAdminJwtWire);
            return SignJwt(apiSecret.Trim(), payloadJson);
        }

        internal static string CreateLiveKitJwt(
            string apiKey, string apiSecret, string roomName, string identity, string displayName,
            long nbf, long exp, CallParticipantRole role = CallParticipantRole.Human)
        {
            var video = role == CallParticipantRole.Human
                ? new LiveKitParticipantVideoGrantWire(true, roomName, true, true, true)
                : new LiveKitParticipantVideoGrantWire(true, roomName, true, true, true, true, "agent");
            var attributes = role == CallParticipantRole.Human
                ? null
                : new Dictionary<string, string>(StringComparer.Ordinal) { [CallParticipantRoleAttributes.Attribute] = role.Wire() };
            var payloadJson = JsonSerializer.Serialize(
                new LiveKitParticipantJwtWire(apiKey.Trim(), identity, displayName, nbf, exp, attributes, video),
                PluginsMediaJsonContext.Default.LiveKitParticipantJwtWire);
            return SignJwt(apiSecret.Trim(), payloadJson);
        }

        private static string SignJwt(string secret, string payloadJson)
        {
            const string headerJson = """{"alg":"HS256","typ":"JWT"}""";
            var signingInput = $"{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(headerJson))}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payloadJson))}";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var signature = hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput));
            return $"{signingInput}.{Base64Url.EncodeToString(signature)}";
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "LiveKit agent dispatch returned {StatusCode} for room {RoomId}.")]
        private static partial void LogDispatchStatus(ILogger logger, int statusCode, string roomId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "LiveKit agent dispatch failed for room {RoomId}.")]
        private static partial void LogDispatchFailed(ILogger logger, Exception error, string roomId);
    }
}

// Source: Infrastructure/LiveKitOptions.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using System.Collections.Concurrent;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;

    public sealed class LiveKitOptions
    {
        public const string SectionName = "LiveKit";
        public const string DefaultDevKey = "devkey";
        public const string DefaultDevSecret = "secret";

        public string ServerUrl { get; set; } = string.Empty;
        public string? InternalUrl { get; set; }
        public string ApiKey { get; set; } = DefaultDevKey;
        public string ApiSecret { get; set; } = DefaultDevSecret;
        public TimeSpan TokenTtl { get; set; } = TimeSpan.FromHours(1);

        public void EnsureSecureCredentials()
        {
            ServerUrl = ServerUrl?.Trim() ?? string.Empty;
            InternalUrl = string.IsNullOrWhiteSpace(InternalUrl) ? null : InternalUrl.Trim();
            ApiKey = ApiKey?.Trim() ?? string.Empty;
            ApiSecret = ApiSecret?.Trim() ?? string.Empty;

            if (Uri.TryCreate(ServerUrl, UriKind.Absolute, out var uri)
                && !uri.IsLoopback
                && !string.Equals(uri.Host, "livekit", StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(ApiKey)
                    || string.IsNullOrWhiteSpace(ApiSecret)
                    || string.Equals(ApiKey, DefaultDevKey, StringComparison.Ordinal)
                    || string.Equals(ApiSecret, DefaultDevSecret, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException(
                    "Remote LiveKit servers cannot use empty or default 'devkey'/'secret' credentials. Configure LiveKit:ApiKey and a strong LiveKit:ApiSecret.");
            }
        }
    }
}

// Source: Infrastructure/LiveKitRoomParticipantTracker.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using System.Collections.Concurrent;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Sdk.AI.Voice;
    using LiveKit.Rtc;
    using Microsoft.Extensions.Logging;

    internal sealed class LiveKitRoomParticipantTracker
    {
        private static readonly TimeSpan HumanJoinTimeout = TimeSpan.FromSeconds(30);

        private readonly Room _room;
        private readonly CallId _roomId;
        private readonly BrainId _hostBrain;
        private readonly CallRecord _callRecord;
        private readonly TimeProvider _clock;
        private readonly ILogger _logger;
        private readonly CancellationTokenSource _sessionCts;
        private readonly TaskCompletionSource _disconnectedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _humanJoinedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentDictionary<string, string> _observedHumans = new(StringComparer.Ordinal);
        private ICallEventSink? _eventSink;
        private bool _capabilitiesPublished;
        private string? _answerReason;

        public LiveKitRoomParticipantTracker(
            Room room, CallId roomId, BrainId hostBrain, CallRecord callRecord, TimeProvider clock, ILogger logger, CancellationTokenSource sessionCts)
        {
            _room = room;
            _roomId = roomId;
            _hostBrain = hostBrain;
            _callRecord = callRecord;
            _clock = clock;
            _logger = logger;
            _sessionCts = sessionCts;
            Session = new CallSession(hostBrain);
            SeedExistingParticipants();
        }

        public CallSession Session { get; }
        public IReadOnlyDictionary<string, string> ObservedHumans => _observedHumans;
        public Task DisconnectedTask => _disconnectedTcs.Task;

        public void AttachEvents(ICallEventSink eventSink)
        {
            _eventSink = eventSink;
            _room.Disconnected += OnDisconnected;
            _room.ParticipantConnected += OnParticipantConnected;
            _room.ParticipantDisconnected += OnParticipantDisconnected;
        }

        public void DetachEvents()
        {
            _room.Disconnected -= OnDisconnected;
            _room.ParticipantConnected -= OnParticipantConnected;
            _room.ParticipantDisconnected -= OnParticipantDisconnected;
        }

        public void MarkCapabilitiesPublished(string? answerReason)
        {
            _answerReason = answerReason;
            _capabilitiesPublished = true;
        }

        public void ObserveParticipant(string identity, string? name)
            => _observedHumans[identity] = string.IsNullOrWhiteSpace(name) ? identity : name;

        public async Task<bool> WaitForHumanOrDisconnectAsync(CancellationToken ct)
        {
            if (CountHumans(_room) > 0) { return true; }
            var winner = await Task.WhenAny(_humanJoinedTcs.Task, _disconnectedTcs.Task, Task.Delay(HumanJoinTimeout, _clock, ct)).ConfigureAwait(false);
            return winner != _disconnectedTcs.Task && _room.IsConnected && (CountHumans(_room) > 0 || winner == _humanJoinedTcs.Task);
        }

        public static bool IsAgentIdentity(string? identity)
            => !string.IsNullOrWhiteSpace(identity) && identity.Trim().StartsWith("agent-", StringComparison.OrdinalIgnoreCase);

        public static int CountHumans(Room room)
            => room.RemoteParticipants.Values.Count(static p => !IsAgentIdentity(p.Identity));

        public static Task<Caller> ResolveHostOwnerCallerAsync(
            BrainId hostBrain, CallerAuthority edge, object? identity, ILogger logger, CancellationToken ct)
        {
            _ = identity;
            _ = logger;
            _ = ct;
            return Task.FromResult(edge.Person(hostBrain.Value, hostBrain.Value, hostBrain));
        }

        public static CallRecordParticipantDto[] BuildRecordParticipants(
            CallRoomSnapshot? room, BrainId host, string hostAccount, IReadOnlyDictionary<string, string>? observedHumans = null)
        {
            var merged = MergeHumanParticipants(room, observedHumans);
            var list = new List<CallRecordParticipantDto>(merged.Count + 1);
            foreach (var p in merged.Values)
            {
                var registered = BrainId.IsValid(p.Id);
                var role = string.Equals(p.Id, host.Value, StringComparison.Ordinal)
                    ? CallRecordParticipantDto.RoleHost
                    : registered ? CallRecordParticipantDto.RoleParticipant : CallRecordParticipantDto.RoleGuest;
                list.Add(new CallRecordParticipantDto(
                    registered ? p.Id : string.Empty,
                    registered ? (string.Equals(p.Id, host.Value, StringComparison.Ordinal) ? hostAccount : p.Id) : null,
                    p.DisplayName,
                    role));
            }

            if (!list.Any(static p => string.Equals(p.Role, CallRecordParticipantDto.RoleHost, StringComparison.Ordinal)))
            {
                list.Insert(0, new CallRecordParticipantDto(host.Value, hostAccount, hostAccount, CallRecordParticipantDto.RoleHost));
            }

            return [.. list];
        }

        private static Dictionary<string, CallRoomParticipant> MergeHumanParticipants(
            CallRoomSnapshot? room, IReadOnlyDictionary<string, string>? observedHumans)
        {
            var merged = new Dictionary<string, CallRoomParticipant>(StringComparer.Ordinal);
            foreach (var p in (room?.Attendees ?? []).Concat(room?.Participants ?? []))
            {
                if (p.IsHuman && !string.IsNullOrWhiteSpace(p.Id)) { merged[p.Id] = p; }
            }

            if (observedHumans is not null)
            {
                foreach (var (id, display) in observedHumans)
                {
                    if (!string.IsNullOrWhiteSpace(id) && !IsAgentIdentity(id) && !merged.ContainsKey(id))
                    {
                        merged[id] = new CallRoomParticipant(id, string.IsNullOrWhiteSpace(display) ? id : display, true);
                    }
                }
            }

            return merged;
        }

        private void SeedExistingParticipants()
        {
            foreach (var existing in _room.RemoteParticipants.Values)
            {
                if (!IsAgentIdentity(existing.Identity)) { ObserveParticipant(existing.Identity, existing.Name); }
            }

            var ownerPresent = _room.RemoteParticipants.Values.Any(p => string.Equals(p.Identity, _hostBrain.Value, StringComparison.Ordinal));
            Session.Seed(CountHumans(_room), ownerPresent);
        }

        private void OnDisconnected(object? _, LiveKit.Proto.DisconnectReason __)
        {
            _disconnectedTcs.TrySetResult();
            _sessionCts.Cancel();
        }

        private void OnParticipantConnected(object? _, LiveKit.Rtc.Participant participant)
        {
            if (IsAgentIdentity(participant.Identity)) { return; }
            ObserveParticipant(participant.Identity, participant.Name);
            Session.Joined(participant.Identity);
            _callRecord.RecordParticipant(participant.Identity);
            _humanJoinedTcs.TrySetResult();
            if (_capabilitiesPublished && _eventSink is not null)
            {
                _ = _eventSink.PublishCapabilitiesAsync(Session.Answers, true, _answerReason, CancellationToken.None);
            }
        }

        private void OnParticipantDisconnected(object? _, LiveKit.Rtc.Participant participant)
        {
            if (IsAgentIdentity(participant.Identity)) { return; }
            Session.Left(participant.Identity);
            if (CountHumans(_room) == 0)
            {
                _logger.LogInformation("Last human participant left LiveKit room {RoomId}; stopping assistant session.", _roomId.Value);
                _sessionCts.Cancel();
            }
        }
    }
}

// Source: Infrastructure/LiveKitSessionRunner.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Infrastructure.Media;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using System.Collections.Concurrent;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Sdk.AI.Voice;
    using IntoChat.Sdk.AI.Devices.Voice;
    using LiveKit.Rtc;
    using Microsoft.Extensions.Logging;

    internal sealed class LiveKitSessionRunner(
        InoLiveKitSessionHost host,
        InoLiveKitSessionHost.ActiveSession active,
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        CallVoicePreferences? voicePreferences,
        CallRecord callRecord,
        LiveKitRoomParticipantTracker tracker,
        ICallTranscript transcript,
        LiveKitTranscriptWriter transcripts,
        RoomDataChannelEventSink eventSink,
        IVoiceClients voiceClients,
        INeuronProxies neuronProxies,
        IIntoChatOSBrains brains,
        CallerAuthority edge,
        TimeProvider clock,
        ILogger logger,
        object? identity,
        CallRecordRecorder? recordRecorder,
        object? surface,
        IVoiceActivityDetector? vad)
    {
        private readonly ConcurrentBag<Task> _trackTasks = [];
        private LiveKitVoiceSetupResult? _voice;
        private ChatThreadHandle? _conversation;
        private Caller? _sessionCaller;
        private string? _lastFinalUtterance;
        private string? _answerReason;

        public async Task RunAsync(CancellationToken ct)
        {
            try
            {
                _sessionCaller = await LiveKitRoomParticipantTracker.ResolveHostOwnerCallerAsync(hostBrain, edge, identity, logger, ct).ConfigureAwait(false);
                using var callerScope = edge.Enter(_sessionCaller);
                if (!await tracker.WaitForHumanOrDisconnectAsync(ct).ConfigureAwait(false)) { return; }

                var (convKey, parsedConv, convSlot) = LiveKitSessionSetup.ResolveConversation(neuronProxies, hostBrain, conversationId);
                _conversation = convSlot;
                var talk = voicePreferences?.CaptionsOnly == true
                    ? new TalkVoice(null, null, false, 24_000, "The assistant is not in this call.")
                    : await voiceClients.Talk(hostBrain.Value, parsedConv, ct).ConfigureAwait(false);
                await InitializeAndRunLoopAsync(convKey, convSlot, talk, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { logger.LogDebug("Assistant LiveKit session cancelled for room {RoomId}.", roomId.Value); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TimeoutException or ObjectDisposedException or System.Net.WebSockets.WebSocketException or Orleans.Runtime.OrleansException) { logger.LogError(ex, "Assistant LiveKit session error in room {RoomId}.", roomId.Value); await eventSink.PublishErrorAsync(ex.Message, CancellationToken.None).ConfigureAwait(false); }
            finally { await CleanupAsync().ConfigureAwait(false); }
        }

        private async Task InitializeAndRunLoopAsync(string convKey, ChatThreadHandle convSlot, TalkVoice talk, CancellationToken ct)
        {
            var locale = await VoiceLocalePolicy.ResolveForBrainAsync(neuronProxies, hostBrain, logger, ct).ConfigureAwait(false);
            var floor = new ConversationFloor(clock);
            _answerReason = talk.Unavailable;
            if (talk.IsReady)
            {
                _voice = await LiveKitSessionSetup.SetupVoiceAsync(
                    host, active, hostBrain, roomId, convKey, convSlot, talk, voicePreferences, locale, floor,
                    callRecord, tracker, transcripts, eventSink, voiceClients, neuronProxies, brains, edge, clock,
                    logger, surface, () => Volatile.Read(ref _lastFinalUtterance), ct).ConfigureAwait(false);
                _answerReason = null;
            }
            else { logger.LogInformation("LiveKit room {RoomId} runs captions only: {Reason}", roomId.Value, _answerReason ?? "no answering model is ready."); }
            await eventSink.PublishCapabilitiesAsync(tracker.Session.Answers, true, _answerReason, ct).ConfigureAwait(false);
            tracker.MarkCapabilitiesPublished(_answerReason);
            await RunTrackLoopAsync(talk, locale, floor, ct).ConfigureAwait(false);
        }

        private async Task RunTrackLoopAsync(TalkVoice talk, VoiceLocalePolicy locale, ConversationFloor floor, CancellationToken ct)
        {
            var ingress = new LiveKitAudioIngressPipeline(
                hostBrain, host.AgentIdentity.Replace("agent-", "", StringComparison.Ordinal), talk.InputRate, locale,
                tracker.Session, floor, callRecord, transcript, transcripts, eventSink, voiceClients, edge, clock, logger,
                text => Volatile.Write(ref _lastFinalUtterance, text),
                _voice?.AudioBridge, _voice?.RealtimeSession, _voice?.TurnEngine, _voice?.CascadedResponder, _voice?.CascadedPipeline?.Vad ?? vad);
            void OnData(object? _, DataReceivedEventArgs ev) => LiveKitAudioEgressPipeline.HandleControlPacket(
                ev, host.ControlTopic, tracker.Session, floor, _voice?.CascadedResponder, _voice?.TurnEngine,
                _voice?.Egress ?? (ICallAudioOutput?)_voice?.AudioBridge, _voice?.Tools, _voice?.RealtimeSession, eventSink, logger, ct);
            void OnSubscribed(object? _, TrackSubscribedEventArgs ev) => AttachTrack(ev.Track, ev.Participant, ingress, ct);
            active.Room.DataReceived += OnData;
            active.Room.TrackSubscribed += OnSubscribed;
            try { await PumpActiveRoomAsync(ingress, talk, locale, ct).ConfigureAwait(false); }
            finally { active.Room.DataReceived -= OnData; active.Room.TrackSubscribed -= OnSubscribed; if (_voice?.Tools is not null) { await _voice.Tools.CancelAndDrainAsync().ConfigureAwait(false); } }
        }

        private async Task PumpActiveRoomAsync(LiveKitAudioIngressPipeline ingress, TalkVoice talk, VoiceLocalePolicy locale, CancellationToken ct)
        {
            AttachExistingTracks(ingress, ct);
            await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
            if (_voice?.TurnEngine is not null && _voice.RealtimeSession is not null && tracker.Session.IsSoloOwnerCall && !talk.RecordsItself)
            {
                _ = VoiceRealtimeSessionCommands.SendUserPromptAndCreateResponseSafeAsync(_voice.RealtimeSession, locale.BuildInitialGreetingPrompt(), logger, ct);
            }
            if (_voice?.TurnEngine is not null) { await _voice.TurnEngine.RunAsync(ct).ConfigureAwait(false); }
            else { await Task.WhenAny(tracker.DisconnectedTask, Task.Delay(Timeout.InfiniteTimeSpan, clock, ct)).ConfigureAwait(false); }
        }

        private void AttachExistingTracks(LiveKitAudioIngressPipeline ingress, CancellationToken ct)
        {
            foreach (var p in active.Room.RemoteParticipants.Values)
            {
                if (LiveKitRoomParticipantTracker.IsAgentIdentity(p.Identity)) { continue; }
                foreach (var pub in p.TrackPublications.Values)
                {
                    if (pub.Track is RemoteTrack track) { AttachTrack(track, p, ingress, ct); }
                }
            }
        }

        private void AttachTrack(RemoteTrack track, RemoteParticipant participant, LiveKitAudioIngressPipeline ingress, CancellationToken ct)
        {
            if (LiveKitRoomParticipantTracker.IsAgentIdentity(participant.Identity)) { return; }
            callRecord.RecordParticipant(participant.Identity);
            if (track is not RemoteAudioTrack remoteAudio) { return; }

            var pName = string.IsNullOrWhiteSpace(participant.Name) ? participant.Identity : participant.Name;
            tracker.ObserveParticipant(participant.Identity, pName);
            _trackTasks.Add(Task.Run(() => ingress.RunTrackAsync(remoteAudio, participant.Identity, pName, _sessionCaller, ct), CancellationToken.None));
        }

        private async Task CleanupAsync()
        {
            tracker.DetachEvents();
            active.Cts.Cancel();
            try { await Task.WhenAll(_trackTasks.ToArray()).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException) { logger.LogDebug(ex, "Track pump drain notice for room {RoomId}.", roomId.Value); }

            if (_conversation is { } conv && !active.SuppressSummary)
            {
                using var scope = edge.Enter(_sessionCaller ?? edge.Module("ino", hostBrain));
                var hostAccount = _sessionCaller?.For?.Account ?? hostBrain.Value;
                await CallSummaryRecorder.PostLiveKitSummaryAsync(
                    conv, hostBrain, roomId, conversationId, videoEnabled, host.AgentDisplayName,
                    callRecord, transcript, neuronProxies, hostAccount, tracker.ObservedHumans, clock, recordRecorder, logger,
                    host.SummaryChatClient).ConfigureAwait(false);
            }

            await DisposeResourcesAsync().ConfigureAwait(false);
            await host.DisconnectAndDisposeRoomAsync(active.Room).ConfigureAwait(false);
            host.RemoveIfActive(roomId.Value, active);
            active.Cts.Dispose();
        }

        private async Task DisposeResourcesAsync()
        {
            if (_voice is null) { return; }
            await DisposeBestEffortAsync(_voice.CascadedResponder, "cascaded responder").ConfigureAwait(false);
            _voice.CascadedPipeline?.Dispose();
            _voice.GroupSpeak?.Client?.Dispose();
            await DisposeBestEffortAsync(_voice.RealtimeSession, "realtime session").ConfigureAwait(false);
            _voice.RealtimeClient?.Dispose();
            await _voice.Egress.DisposeAsync().ConfigureAwait(false);
        }

        private async ValueTask DisposeBestEffortAsync(IAsyncDisposable? resource, string name)
        {
            if (resource is null) { return; }
            try { await resource.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException or TimeoutException)
            {
                logger.LogDebug(ex, "Error disposing {ResourceName} for room {RoomId}.", name, roomId.Value);
            }
        }
    }
}

// Source: Infrastructure/LiveKitSessionSetup.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Sdk.AI.Agents;
    using IntoChat.Software.Calls.Infrastructure.Media;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Software.Calls.Presentation;
    using IntoChat.Sdk.AI;
    using IntoChat.Sdk.AI.Models;
    using IntoChat.Sdk.AI.Voice;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Logging;

    internal sealed record LiveKitVoiceSetupResult(
        LiveKitAudioBridge AudioBridge,
        LiveKitAudioEgressPipeline Egress,
        CascadedVoicePipeline? CascadedPipeline,
        Voice<ITextToSpeechClient>? GroupSpeak,
        CascadedBrainResponder? CascadedResponder,
        IRealtimeClient? RealtimeClient,
        IRealtimeClientSession? RealtimeSession,
        TalkToolDispatcher? Tools,
        RealtimeVoiceTurnEngine? TurnEngine);

    internal static class LiveKitSessionSetup
    {
        internal static (string ConvKey, ConversationId ParsedConv, ChatThreadHandle Slot) ResolveConversation(
            INeuronProxies neuronProxies, BrainId hostBrain, string rawConvId)
        {
            var convKey = CallTargetResolver.NormalizeConversationKey(rawConvId, hostBrain.Value);
            var rawShort = convKey.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase) ? convKey["conversations/".Length..] : convKey;
            if (!ConversationId.TryParse(rawShort, out var parsedConv)) { _ = ConversationId.TryParse("main", out parsedConv); }
            return (convKey, parsedConv, ChatThreadHandle.For(neuronProxies, hostBrain, convKey));
        }

        internal static async Task<LiveKitVoiceSetupResult> SetupVoiceAsync(
            InoLiveKitSessionHost host, InoLiveKitSessionHost.ActiveSession active, BrainId hostBrain, CallId roomId,
            string convKey, ChatThreadHandle convSlot, TalkVoice talk, CallVoicePreferences? voicePreferences,
            VoiceLocalePolicy locale, ConversationFloor floor, CallRecord callRecord, LiveKitRoomParticipantTracker tracker,
            LiveKitTranscriptWriter transcripts, RoomDataChannelEventSink eventSink, IVoiceClients voiceClients,
            INeuronProxies neuronProxies, IIntoChatOSBrains brains, CallerAuthority edge, TimeProvider clock,
            ILogger logger, object? surface, Func<string?> lastUtterance, CancellationToken ct)
        {
            tracker.Session.Assistant = AssistantPresence.Answering;
            var rawVoice = !string.IsNullOrWhiteSpace(voicePreferences?.Voice)
                ? VoiceSettings.NormalizeVoicePersona(voicePreferences.Voice)
                : await VoiceSettings.ReadVoicePersonaAsync(neuronProxies, hostBrain, ct, logger).ConfigureAwait(false);
            var audioBridge = await LiveKitAudioBridge.CreateAndPublishAsync(
                active.Room, $"{host.AgentIdentity}-audio", InoLiveKitSessionHost.OutputSampleRate, clock, logger, ct: ct).ConfigureAwait(false);
            var egress = new LiveKitAudioEgressPipeline(audioBridge, active.Room, host.EventTopic, logger);

            var (cascadedPipeline, groupSpeak, cascadedResponder) = await AttachCascadedAsync(
                host, hostBrain, convSlot, talk, rawVoice, egress, eventSink, transcripts, voiceClients, brains, callRecord, clock, logger, ct).ConfigureAwait(false);
            if (talk.Client is null)
            {
                return new LiveKitVoiceSetupResult(audioBridge, egress, cascadedPipeline, groupSpeak, cascadedResponder, null, null, null, null);
            }

            var (realtimeClient, realtimeSession, tools, turnEngine) = await AttachRealtimeAsync(
                host, hostBrain, roomId, convKey, convSlot, talk, rawVoice, locale, floor, callRecord,
                tracker, transcripts, eventSink, egress, neuronProxies, brains, edge, clock, logger, surface, lastUtterance, ct).ConfigureAwait(false);
            return new LiveKitVoiceSetupResult(
                audioBridge, egress, cascadedPipeline, groupSpeak, cascadedResponder, realtimeClient, realtimeSession, tools, turnEngine);
        }

        private static async Task<(CascadedVoicePipeline? Pipeline, Voice<ITextToSpeechClient>? GroupSpeak, CascadedBrainResponder? Responder)> AttachCascadedAsync(
            InoLiveKitSessionHost host, BrainId hostBrain, ChatThreadHandle convSlot, TalkVoice talk, string? rawVoice,
            LiveKitAudioEgressPipeline egress, RoomDataChannelEventSink eventSink, LiveKitTranscriptWriter transcripts,
            IVoiceClients voiceClients, IIntoChatOSBrains brains, CallRecord callRecord, TimeProvider clock, ILogger logger, CancellationToken ct)
        {
            if (talk.Cascaded is { } cascaded)
            {
                var responder = new CascadedBrainResponder(
                    host.AgentIdentity, host.AgentDisplayName, cascaded.OpenChatAsync, cascaded.Speak,
                    egress, eventSink, transcripts, callRecord, clock, rawVoice, logger);
                return (cascaded, null, responder);
            }

            var speakVoice = await voiceClients.Speak(hostBrain.Value, ct).ConfigureAwait(false);
            if (speakVoice.Client is null) { return (null, null, null); }
            var groupResponder = new CascadedBrainResponder(
                host.AgentIdentity, host.AgentDisplayName,
                (onTool, _) => Task.FromResult<IChatClient>(new ConversationChatClient(
                    convSlot, brains.Open(hostBrain.Value),
                    onTool is null ? null : (ev, token) => onTool(new TalkTool(ev.Id, ev.Name, ev.Status, ev.Label), token))),
                speakVoice.Client, egress, eventSink, transcripts, callRecord, clock, rawVoice, logger);
            return (null, speakVoice, groupResponder);
        }

        private static async Task<(IRealtimeClient Client, IRealtimeClientSession Session, TalkToolDispatcher Tools, RealtimeVoiceTurnEngine Engine)> AttachRealtimeAsync(
            InoLiveKitSessionHost host, BrainId hostBrain, CallId roomId, string convKey, ChatThreadHandle convSlot,
            TalkVoice talk, string? rawVoice, VoiceLocalePolicy locale, ConversationFloor floor, CallRecord callRecord,
            LiveKitRoomParticipantTracker tracker, LiveKitTranscriptWriter transcripts, RoomDataChannelEventSink eventSink,
            LiveKitAudioEgressPipeline egress, INeuronProxies neuronProxies, IIntoChatOSBrains brains, CallerAuthority edge,
            TimeProvider clock, ILogger logger, object? surface, Func<string?> lastUtterance, CancellationToken ct)
        {
            var client = talk.Client!;
            var resolvedVoice = ResolveProviderVoice(talk.Model, rawVoice);
            var curatedTools = await VoiceContextAssembler.BuildVoiceToolsAsync(neuronProxies, hostBrain, convKey, surface, edge, logger, ct).ConfigureAwait(false);
            var instructions = await VoiceContextAssembler.BuildInstructionsAsync(
                neuronProxies, hostBrain, convSlot, host.AgentDisplayName, tracker.Session.IsSoloOwnerCall, logger, ct, locale, edge).ConfigureAwait(false);
            var options = TalkEndpoint.BuildSessionOptions(talk, resolvedVoice, instructions, curatedTools, false, locale.IsoCode);
            var session = await client.CreateSessionAsync(options, ct).ConfigureAwait(false);

            var tools = new TalkToolDispatcher(
                new LiveKitTalkToolCallbacks(eventSink, convSlot, brains, hostBrain.Value, tracker),
                session,
                logger,
                curatedTools: curatedTools.OfType<AIFunction>()
                    .Where(static f => !string.Equals(f.Name, TalkToolDispatcher.BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(static f => f.Name, StringComparer.OrdinalIgnoreCase));

            var engine = new RealtimeVoiceTurnEngine(
                roomId, host.AgentIdentity, host.AgentDisplayName, convSlot, talk, session,
                egress, eventSink, transcripts, tools, callRecord, clock, logger, lastUtterance, floor: floor);
            return (client, session, tools, engine);
        }

        private static string? ResolveProviderVoice(ModelId? model, string? rawVoice)
        {
            var card = model is { Value.Length: > 0 } ? KnownModels.Find(model.Value.Value) : null;
            return card?.Provider == AiProvider.Google ? rawVoice : VoiceSettings.ResolveOpenAiRealtimeVoice(rawVoice);
        }

        private sealed class LiveKitTalkToolCallbacks(
            RoomDataChannelEventSink eventSink,
            ChatThreadHandle convSlot,
            IIntoChatOSBrains brains,
            string hostBrainId,
            LiveKitRoomParticipantTracker tracker) : ITalkToolSessionCallbacks
        {
            public Task SendEventAsync(TalkEvent ev, CancellationToken ct)
                => LiveKitAudioEgressPipeline.ForwardTalkEventAsync(eventSink, ev, ct);

            public Task<string> ExecuteBrainTurnAsync(string request, CancellationToken ct, Func<TalkTool, CancellationToken, Task> onTool)
                => TalkToolDispatcher.ExecuteBrainTurnAsync(convSlot, brains, hostBrainId, request, ct, onTool);

            public bool AllowPrivateOwnerTools(string? speakerId)
                => CallTurnPolicy.MayUseOwnerTools(tracker.Session, speakerId);
        }
    }
}

// Source: Infrastructure/LiveKitTranscriptWriter.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using LiveKit.Rtc;
    using Microsoft.Extensions.Logging;

    internal sealed partial class LiveKitTranscriptWriter(
        ICallTranscript durable,
        Room? room,
        ILogger logger) : ICallTranscriptWriter
    {
        internal const string Topic = "lk.transcription";
        internal const string SegmentAttribute = "lk.segment_id";
        internal const string FinalAttribute = "lk.transcription_final";
        internal const string TrackAttribute = "lk.transcribed_track_id";
        internal const string SpeakerAttribute = "intoChat.speaker";

        public async Task WriteAsync(TranscriptSegment segment, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(segment.Text)) { return; }
            if (segment.IsFinal)
            {
                var line = new CallTranscriptLine(
                    segment.SegmentId, segment.SpeakerId, segment.SpeakerName, segment.Text.Trim(), segment.At, IsFinal: true);
                await durable.Append([line], ct).ConfigureAwait(false);
            }
            if (room is not { IsConnected: true } || room.LocalParticipant is not { } local) { return; }

            var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [SegmentAttribute] = segment.SegmentId,
                [FinalAttribute] = segment.IsFinal ? "true" : "false",
                [SpeakerAttribute] = segment.Sender,
            };
            if (!string.IsNullOrWhiteSpace(segment.TrackSid)) { attributes[TrackAttribute] = segment.TrackSid; }
            try
            {
                await using var writer = await local
                    .StreamTextAsync(Topic, attributes, null, Guid.NewGuid().ToString("N"), segment.Sender, null)
                    .WaitAsync(ct).ConfigureAwait(false);
                await writer.WriteAsync(segment.Text, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogPublishFailed(logger, ex, segment.SegmentId); }
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "lk.transcription publish failed for segment {SegmentId}.")]
        private static partial void LogPublishFailed(ILogger logger, Exception error, string segmentId);
    }
}

// Source: Infrastructure/LiveKitVideoFramePump.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using System.Threading.Channels;
    using LiveKit.Rtc;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Logging;

    internal sealed class LiveKitVideoFramePump(TimeProvider clock, ILogger logger)
    {
        private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(1);

        private readonly record struct VideoSample(byte[] Rgba, int Width, int Height);

        public async Task PumpAsync(
            RemoteVideoTrack track,
            Func<byte[], int, int, byte[]?> encodeRgbaToJpeg,
            IRealtimeClientSession session,
            CancellationToken ct)
        {
            var channel = Channel.CreateBounded<VideoSample>(new BoundedChannelOptions(2)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.DropOldest,
            });

            var sender = SendSamplesAsync(channel.Reader, encodeRgbaToJpeg, session, ct);
            try
            {
                await ReadFramesAsync(track, channel.Writer, ct).ConfigureAwait(false);
            }
            finally
            {
                channel.Writer.TryComplete();
                await sender.ConfigureAwait(false);
            }
        }

        private async Task ReadFramesAsync(RemoteVideoTrack track, ChannelWriter<VideoSample> writer, CancellationToken ct)
        {
            var lastSampledAt = long.MinValue;
            try
            {
                await using var stream = VideoStream.FromTrack(track, format: LiveKit.Proto.VideoBufferType.Rgba, capacity: 2);
                await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
                {
                    var now = clock.GetTimestamp();
                    if (lastSampledAt != long.MinValue && clock.GetElapsedTime(lastSampledAt) < SampleInterval) { continue; }
                    lastSampledAt = now;
                    var frame = frameEvent.Frame;
                    if (frame.Data is { Length: > 0 }) { writer.TryWrite(new VideoSample(frame.Data.ToArray(), frame.Width, frame.Height)); }
                }
            }
            catch (OperationCanceledException) { logger.LogDebug("LiveKit video stream pump cancelled."); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException or TimeoutException) { logger.LogDebug(ex, "LiveKit video stream pump ended."); }
        }

        private async Task SendSamplesAsync(
            ChannelReader<VideoSample> reader,
            Func<byte[], int, int, byte[]?> encodeRgbaToJpeg,
            IRealtimeClientSession session,
            CancellationToken ct)
        {
            try
            {
                await foreach (var sample in reader.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    var jpeg = encodeRgbaToJpeg(sample.Rgba, sample.Width, sample.Height);
                    if (jpeg is not { Length: > 0 }) { continue; }

                    await session.SendAsync(
                        new CreateConversationItemRealtimeClientMessage(new RealtimeConversationItem([new DataContent(jpeg, "image/jpeg")])),
                        ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or ObjectDisposedException or TimeoutException or System.Net.WebSockets.WebSocketException) { logger.LogDebug(ex, "LiveKit video encoder stage stopped."); }
        }
    }
}

// Source: Infrastructure/Media/LiveKitAudioBridge.cs
namespace IntoChat.Software.Calls.Infrastructure.Media
{
    using IntoChat.Sdk.AI.Devices.Voice;
    using LiveKit.Rtc;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Logging;

    internal interface ICallAudioOutput
    {
        Task PublishPcmAsync(byte[] pcm16, CancellationToken ct);
        void ClearQueue();
    }

    internal sealed class LiveKitAudioBridge : ICallAudioOutput, IDisposable
    {
        internal const int DefaultQueueSizeMs = 200;
        internal static readonly TimeSpan DefaultBargeInDuration = TimeSpan.FromMilliseconds(110);
        private const int SpeechEnergyThreshold = 320;

        private readonly AudioSource _audioSource;
        private readonly LocalAudioTrack _localAudioTrack;
        private readonly int _outputSampleRate;
        private readonly ILogger _logger;

        private LiveKitAudioBridge(
            AudioSource audioSource,
            LocalAudioTrack localAudioTrack,
            int outputSampleRate,
            ILogger logger)
        {
            _audioSource = audioSource;
            _localAudioTrack = localAudioTrack;
            _outputSampleRate = outputSampleRate;
            _logger = logger;
        }

        public static async Task<LiveKitAudioBridge> CreateAndPublishAsync(
            Room room,
            string trackName,
            int outputSampleRate,
            TimeProvider clock,
            ILogger logger,
            int queueSizeMs = DefaultQueueSizeMs,
            CancellationToken ct = default)
        {
            _ = clock;
            var source = new AudioSource(outputSampleRate, numChannels: 1, queueSizeMs: queueSizeMs);
            var track = LocalAudioTrack.Create(trackName, source);
            try
            {
                if (room.LocalParticipant is { } localParticipant)
                {
                    await localParticipant.PublishTrackAsync(track, new TrackPublishOptions(), ct).ConfigureAwait(false);
                }

                return new LiveKitAudioBridge(source, track, outputSampleRate, logger);
            }
            catch
            {
                track.Dispose();
                source.Dispose();
                throw;
            }
        }

        public async Task PublishPcmAsync(byte[] pcm16, CancellationToken ct)
        {
            if (pcm16.Length < 2) { return; }
            var frame = new AudioFrame(pcm16, _outputSampleRate, numChannels: 1, samplesPerChannel: pcm16.Length / 2);
            await _audioSource.CaptureFrameAsync(frame, ct).ConfigureAwait(false);
        }

        public void ClearQueue() => _audioSource.ClearQueue();

        public async Task PumpRemoteAudioAsync(
            RemoteAudioTrack track,
            int targetSampleRate,
            IRealtimeClientSession? session,
            CancellationToken ct,
            Func<byte[], Task>? onPcmFrameAsync = null,
            Func<bool>? shouldForwardToRealtime = null,
            IVoiceActivity? voiceActivity = null,
            Func<Task>? onBargeInAsync = null,
            TimeSpan? bargeInDuration = null)
        {
            var threshold = bargeInDuration ?? DefaultBargeInDuration;
            var bargeInTriggered = false;
            try
            {
                await using var stream = AudioStream.FromTrack(track, (uint)targetSampleRate, numChannels: 1);
                await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
                {
                    var bytes = frameEvent.Frame.DataBytes;
                    if (bytes.Length == 0) { continue; }
                    await ProcessFrameAsync(bytes, session, onPcmFrameAsync, shouldForwardToRealtime, voiceActivity, onBargeInAsync, threshold, b => bargeInTriggered = b, bargeInTriggered, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { _logger.LogDebug("LiveKit audio stream pump cancelled."); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException or TimeoutException or System.Net.WebSockets.WebSocketException) { _logger.LogDebug(ex, "LiveKit audio stream pump ended."); }
        }

        private static async Task ProcessFrameAsync(
            byte[] bytes,
            IRealtimeClientSession? session,
            Func<byte[], Task>? onPcmFrameAsync,
            Func<bool>? shouldForwardToRealtime,
            IVoiceActivity? voiceActivity,
            Func<Task>? onBargeInAsync,
            TimeSpan threshold,
            Action<bool> setBargeIn,
            bool bargeInTriggered,
            CancellationToken ct)
        {
            if (voiceActivity is not null && onBargeInAsync is not null
                && CheckVadBargeIn(voiceActivity, bytes, threshold, ref bargeInTriggered))
            {
                setBargeIn(bargeInTriggered);
                await onBargeInAsync().ConfigureAwait(false);
            }
            else
            {
                setBargeIn(bargeInTriggered);
            }

            if (onPcmFrameAsync is not null) { await onPcmFrameAsync(bytes).ConfigureAwait(false); }
            if (session is not null && (shouldForwardToRealtime?.Invoke() ?? true))
            {
                await session.SendAsync(new InputAudioBufferAppendRealtimeClientMessage(new DataContent(bytes, "audio/pcm")), ct).ConfigureAwait(false);
            }
        }

        internal static bool CheckVadBargeIn(
            IVoiceActivity voiceActivity, ReadOnlySpan<byte> pcm16Le, TimeSpan threshold, ref bool bargeInTriggered)
        {
            var va = voiceActivity.Push(pcm16Le);
            if (va.Speaking && va.SpeakingFor >= threshold)
            {
                if (!bargeInTriggered) { bargeInTriggered = true; return true; }
                return false;
            }

            if (!va.Speaking) { bargeInTriggered = false; }
            return false;
        }

        internal static bool HasSpeechEnergy(ReadOnlySpan<byte> pcm16Le)
        {
            if (pcm16Le.Length < 4) { return false; }
            long sumAbs = 0;
            var sampleCount = 0;
            for (var i = 0; i + 1 < pcm16Le.Length; i += 4)
            {
                var sample = (short)(pcm16Le[i] | (pcm16Le[i + 1] << 8));
                sumAbs += sample == short.MinValue ? short.MaxValue : Math.Abs(sample);
                sampleCount++;
            }

            return sampleCount > 0 && (sumAbs / sampleCount) >= SpeechEnergyThreshold;
        }

        public void Dispose()
        {
            _localAudioTrack.Dispose();
            _audioSource.Dispose();
        }
    }
}

// Source: Infrastructure/ParticipantSpeechTranscriber.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Infrastructure.Media;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Sdk.AI.Voice;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Logging;

    internal sealed record ParticipantUtterance(
        string Speaker,
        string ParticipantId,
        string Text,
        string TurnId,
        bool IsFinal);

    internal interface IParticipantTranscriptionSink
    {
        Task OnUtteranceAsync(ParticipantUtterance utterance, CancellationToken ct);
        Task OnUnavailableAsync(string reason);
    }

    internal sealed class ParticipantSpeechTranscriber(
        string brainId,
        string participantIdentity,
        string participantName,
        int sampleRate,
        IVoiceClients voiceClients,
        CallRecord callRecord,
        ILogger logger,
        IParticipantTranscriptionSink? sink = null,
        string? speechLanguage = null)
    {
        private const int SilenceTailFrames = 22;
        private const int MinSpeechBytes = 9_600;
        private const int MaxSpeechBytes = 24_000 * 2 * 18;

        private readonly MemoryStream _buffer = new();
        private readonly int _interimEveryBytes = Math.Max(16_000, sampleRate * 2);
        private readonly string _resolvedLanguage = string.IsNullOrWhiteSpace(speechLanguage)
            ? VoiceLocalePolicy.DefaultEnglish.IsoCode
            : speechLanguage.Trim();

        private int _silenceFrames;
        private bool _inSpeech;
        private bool _unavailableLogged;
        private bool _failureNotified;
        private string _turnId = string.Empty;
        private int _lastInterimBytes;
        private CancellationTokenSource? _interimCts;
        private Task? _interimTask;
        private ISpeechToTextClient? _client;
        private SpeechToTextOptions? _options;

        private string Speaker => string.IsNullOrWhiteSpace(participantName) ? participantIdentity : participantName;

        public async Task ProcessFrameAsync(byte[] pcm16Le, CancellationToken ct)
        {
            if (pcm16Le.Length == 0) { return; }
            if (LiveKitAudioBridge.HasSpeechEnergy(pcm16Le))
            {
                await HandleSpeechFrameAsync(pcm16Le, ct).ConfigureAwait(false);
                return;
            }

            if (!_inSpeech) { return; }
            _silenceFrames++;
            _buffer.Write(pcm16Le, 0, pcm16Le.Length);
            if (_silenceFrames >= SilenceTailFrames) { await FlushUtteranceAsync(ct).ConfigureAwait(false); }
        }

        private async Task HandleSpeechFrameAsync(byte[] pcm16Le, CancellationToken ct)
        {
            if (!_inSpeech)
            {
                _inSpeech = true;
                _turnId = $"stt-{Guid.NewGuid().ToString("N")[..12]}";
                _lastInterimBytes = 0;
                if (sink is not null)
                {
                    await sink.OnUtteranceAsync(new ParticipantUtterance(Speaker, participantIdentity, string.Empty, _turnId, false), ct).ConfigureAwait(false);
                }
            }

            _silenceFrames = 0;
            _buffer.Write(pcm16Le, 0, pcm16Le.Length);
            if (_buffer.Length >= MaxSpeechBytes) { await FlushUtteranceAsync(ct).ConfigureAwait(false); return; }
            MaybeStartInterim((int)_buffer.Length, ct);
        }

        public async Task FlushUtteranceAsync(CancellationToken ct)
        {
            if (!_inSpeech) { _buffer.SetLength(0); return; }

            _inSpeech = false;
            _silenceFrames = 0;
            CancelPendingInterim();

            if (_buffer.Length < MinSpeechBytes) { _buffer.SetLength(0); return; }

            var pcmBytes = _buffer.ToArray();
            _buffer.SetLength(0);
            var turnId = _turnId;
            _turnId = string.Empty;
            await TranscribeAsync(pcmBytes, turnId, isFinal: true, ct).ConfigureAwait(false);
        }

        private void CancelPendingInterim()
        {
            var cts = _interimCts;
            _interimCts = null;
            _interimTask = null;
            if (cts is null) { return; }

            try { cts.Cancel(); cts.Dispose(); }
            catch (ObjectDisposedException ex) { _ = ex; }
        }

        private void MaybeStartInterim(int bufferedBytes, CancellationToken ct)
        {
            if (_interimTask is { IsCompleted: false } || bufferedBytes - _lastInterimBytes < _interimEveryBytes || bufferedBytes < _interimEveryBytes)
            {
                return;
            }

            _lastInterimBytes = bufferedBytes;
            var pcm = _buffer.ToArray();
            var turnId = _turnId;
            CancelPendingInterim();
            var interimCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _interimCts = interimCts;
            _interimTask = TranscribeAsync(pcm, turnId, isFinal: false, interimCts.Token);
        }

        private async Task TranscribeAsync(byte[] pcmBytes, string turnId, bool isFinal, CancellationToken ct)
        {
            if (!await EnsureClientAsync(ct).ConfigureAwait(false)) { return; }
            try
            {
                using var wavStream = Pcm16Wav.Wrap(pcmBytes, sampleRate);
                var response = await _client!.GetTextAsync(wavStream, _options, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                var text = response.Text?.Trim();
                if (string.IsNullOrWhiteSpace(text)) { return; }

                if (isFinal) { callRecord.HeardFrom(Speaker, text, participantIdentity); }
                if (sink is not null)
                {
                    await sink.OnUtteranceAsync(new ParticipantUtterance(Speaker, participantIdentity, text, turnId, isFinal), ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException or System.ClientModel.ClientResultException)
            {
                DisposeClient();
                logger.LogWarning(ex, "Per-participant live STT failed for participant {Participant}.", participantIdentity);
                if (!_failureNotified) { _failureNotified = true; await NotifyUnavailableAsync($"speech-to-text failed: {ex.Message}").ConfigureAwait(false); }
            }
        }

        private async Task<bool> EnsureClientAsync(CancellationToken ct)
        {
            if (_client is not null) { return true; }
            var hear = await voiceClients.Hear(brainId, ct).ConfigureAwait(false);
            if (hear.Client is null)
            {
                if (!_unavailableLogged)
                {
                    _unavailableLogged = true;
                    var reason = hear.Unavailable ?? "no speech-to-text model is ready.";
                    logger.LogWarning("Call transcription is unavailable for brain {BrainId}: {Reason}", brainId, reason);
                    await NotifyUnavailableAsync(reason).ConfigureAwait(false);
                }
                return false;
            }

            _client = hear.Client;
            _options = new SpeechToTextOptions { ModelId = hear.Model?.Value, SpeechLanguage = _resolvedLanguage };
            return true;
        }

        private async Task NotifyUnavailableAsync(string reason)
        {
            if (sink is null) { return; }
            try { await sink.OnUnavailableAsync(reason).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Publishing the transcription-unavailable notice failed.");
            }
        }

        private void DisposeClient()
        {
            _client?.Dispose();
            _client = null;
            _options = null;
        }
    }
}

// Source: Infrastructure/RealtimeVoiceTurnEngine.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Media;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Sdk.AI.Voice;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Logging;

    internal interface ICallEventSink
    {
        Task PublishStateAsync(string state, CancellationToken ct);
        Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct);
        Task PublishErrorAsync(string message, CancellationToken ct);
        Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct);
    }

    internal sealed class RealtimeVoiceTurnEngine(
        CallId roomId,
        string agentIdentity,
        string agentDisplayName,
        ChatThreadHandle conversation,
        TalkVoice talk,
        IRealtimeClientSession session,
        ICallAudioOutput audioOutput,
        ICallEventSink eventSink,
        ICallTranscriptWriter transcripts,
        TalkToolDispatcher tools,
        CallRecord callRecord,
        TimeProvider clock,
        ILogger logger,
        Func<string?>? lastUtterance = null,
        ConversationFloor? floor = null)
    {
        private readonly VoiceSessionTurnCoordinator _coordinator = new(
            session,
            conversation,
            talk,
            audioOutput,
            eventSink,
            tools,
            callRecord,
            clock,
            logger,
            floor: floor,
            outputSampleRate: 24_000,
            turnIdPrefix: "call",
            callbacks: new TurnCallbacks(transcripts, agentIdentity, agentDisplayName, clock, lastUtterance));

        private sealed class TurnCallbacks(
            ICallTranscriptWriter transcripts,
            string agentIdentity,
            string agentDisplayName,
            TimeProvider clock,
            Func<string?>? lastUtterance) : IVoiceTurnCallbacks
        {
            public string? GetLastUtterance() => lastUtterance?.Invoke();

            public Task OnAssistantTextAsync(string turnId, string text, bool isFinal, CancellationToken ct)
                => transcripts.WriteAsync(
                    new TranscriptSegment(
                        turnId,
                        ICallTranscript.AssistantSpeakerId,
                        agentDisplayName,
                        text,
                        isFinal,
                        clock.GetUtcNow(),
                        SenderIdentity: agentIdentity),
                    ct);
        }

        public bool IsSpeaking => _coordinator.IsSpeaking;

        public void NoteHeardText(string heard, string? speakerId = null)
            => _coordinator.NoteHeardText(heard, speakerId);

        public FloorTransition Interrupt() => _coordinator.Interrupt();

        public Task InterruptAndNotifyAsync(CancellationToken ct) => _coordinator.InterruptAndNotifyAsync(ct);

        public Task RunAsync(CancellationToken ct)
        {
            _ = roomId;
            return _coordinator.RunAsync(ct);
        }

        internal static Task SendCancelSafeAsync(IRealtimeClientSession session, ILogger logger, CancellationToken ct)
            => VoiceRealtimeSessionCommands.SendCancelAndTruncateSafeAsync(session, null, 0, logger, ct);

        internal static Task SendCancelAndTruncateSafeAsync(
            IRealtimeClientSession session, string? interruptedItemId, int playedAudioMs, ILogger logger, CancellationToken ct)
            => VoiceRealtimeSessionCommands.SendCancelAndTruncateSafeAsync(session, interruptedItemId, playedAudioMs, logger, ct);

        internal static Task SendCreateResponseSafeAsync(IRealtimeClientSession session, ILogger logger, CancellationToken ct)
            => VoiceRealtimeSessionCommands.SendCreateResponseSafeAsync(session, logger, ct);

        internal static Task SendUserPromptAndCreateResponseSafeAsync(
            IRealtimeClientSession session, string prompt, ILogger logger, CancellationToken ct)
            => VoiceRealtimeSessionCommands.SendUserPromptAndCreateResponseSafeAsync(session, prompt, logger, ct);

        internal static bool IsBargeInSignal(RealtimeServerMessage message)
            => VoiceRealtimeSessionCommands.IsBargeInSignal(message);
    }
}
