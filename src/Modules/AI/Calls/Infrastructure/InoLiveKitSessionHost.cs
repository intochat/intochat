using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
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

internal enum CallControlCommandKind
{
    Unknown,
    Interrupt,
    PushToAsk,
}

internal readonly record struct CallControlCommand(CallControlCommandKind Kind, bool Active = false);

/// <summary>
/// In-process pure-C# LiveKit agent participant host running inside <c>IntoChat.OS.Kernel</c>.
/// Connects directly to LiveKit via <c>Livekit.Rtc.Dotnet</c>, resolves per-brain <see cref="IVoiceClients.Talk"/>
/// (OpenAI Realtime, Gemini Live, Azure AI Foundry, or LocalTalk), streams audio/video frames, executes curated
/// tools &amp; <c>run_brain_turn</c> in-process, and publishes call event DataPackets to Flutter clients.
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
    private static readonly TimeSpan VideoSampleInterval = TimeSpan.FromSeconds(1);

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
            // Another concurrent caller raced and connected first; keep the active one if still running.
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

    internal static bool TryParseControlCommand(ReadOnlySpan<byte> data, out CallControlCommand command)
    {
        command = default;
        if (data.IsEmpty)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(data.ToArray());
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("type", out var typeProp)
                || typeProp.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var type = typeProp.GetString()?.Trim().ToLowerInvariant();
            switch (type)
            {
                case "interrupt":
                    command = new CallControlCommand(CallControlCommandKind.Interrupt);
                    return true;

                case "push_to_ask":
                    var active = !doc.RootElement.TryGetProperty("active", out var activeProp)
                        || activeProp.ValueKind != JsonValueKind.False;
                    command = new CallControlCommand(CallControlCommandKind.PushToAsk, active);
                    return true;

                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static string BuildStateEventJson(string state)
        => JsonSerializer.Serialize(new { type = "state", state });

    internal static string BuildTranscriptEventJson(string speaker, string text, bool isFinal, string turnId)
        => JsonSerializer.Serialize(new { type = "transcript", speaker, text, isFinal, turnId });

    internal static string BuildToolEventJson(string callId, string name, string status, string? label)
        => JsonSerializer.Serialize(new { type = "tool", callId, name, status, label = label ?? name });

    internal static string BuildErrorEventJson(string message)
        => JsonSerializer.Serialize(new { type = "error", message });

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

        AudioSource? audioSource = null;
        LocalAudioTrack? localAudioTrack = null;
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
                await PublishEventAsync(room, BuildErrorEventJson(reason), CancellationToken.None).ConfigureAwait(false);
                return;
            }

            realtimeClient = talk.Client;
            var rawVoice = !string.IsNullOrWhiteSpace(voicePreferences?.Voice)
                ? VoiceSettings.NormalizeVoicePersona(voicePreferences.Voice)
                : await VoiceSettings.ReadVoicePersonaAsync(neuronProxies, hostBrain, ct).ConfigureAwait(false);
            var resolvedVoice = ResolveProviderVoice(talk.Model, rawVoice);
            var curatedTools = talk.RecordsItself ? null : TalkToolDispatcher.CreateCuratedVoiceTools(neuronProxies, hostBrain);
            var instructions = talk.RecordsItself ? null : await BuildInstructionsAsync(conversation, ct).ConfigureAwait(false);
            var sessionOptions = TalkEndpoint.BuildSessionOptions(talk, resolvedVoice, instructions, curatedTools);

            realtimeSession = await realtimeClient.CreateSessionAsync(sessionOptions, ct).ConfigureAwait(false);
            audioSource = new AudioSource(OutputSampleRate, 1, queueSizeMs: 0);
            localAudioTrack = LocalAudioTrack.Create($"{DefaultAgentId}-audio", audioSource);
            if (room.LocalParticipant is { } localParticipant)
            {
                await localParticipant.PublishTrackAsync(localAudioTrack, new TrackPublishOptions(), ct).ConfigureAwait(false);
            }

            var pushToAskActive = 0;
            var turnState = new SessionTurnState();
            var tools = new TalkToolDispatcher(
                (talkEvent, token) => ForwardTalkEventToLiveKitAsync(room, talkEvent, token),
                realtimeSession,
                (request, token, onTool) => TalkToolDispatcher.ExecuteBrainTurnAsync(conversation, brains, hostBrain.Value, request, token, onTool),
                logger,
                curatedTools: curatedTools?
                    .OfType<AIFunction>()
                    .Where(static f => !string.Equals(f.Name, TalkToolDispatcher.BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(static f => f.Name, StringComparer.OrdinalIgnoreCase));

            void OnDataReceived(object? _, DataReceivedEventArgs ev)
            {
                if (!string.Equals(ev.Topic, ControlTopic, StringComparison.Ordinal)
                    || !TryParseControlCommand(ev.Data, out var cmd))
                {
                    return;
                }

                if (cmd.Kind == CallControlCommandKind.Interrupt)
                {
                    audioSource.ClearQueue();
                    tools.CancelActive();
                    turnState.Reset();
                    _ = SendCancelSafeAsync(realtimeSession, ct);
                }
                else if (cmd.Kind == CallControlCommandKind.PushToAsk)
                {
                    Volatile.Write(ref pushToAskActive, cmd.Active ? 1 : 0);
                    if (cmd.Active)
                    {
                        audioSource.ClearQueue();
                        tools.CancelActive();
                        _ = SendCancelSafeAsync(realtimeSession, ct);
                    }
                    else
                    {
                        _ = SendCreateResponseSafeAsync(realtimeSession, ct);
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
                        () => PumpRemoteAudioAsync(remoteAudio, talk.InputRate, realtimeSession, ct),
                        CancellationToken.None));
                }
                else if (track is RemoteVideoTrack remoteVideo && videoFrameEncoder is not null)
                {
                    trackTasks.Add(Task.Run(
                        () => PumpRemoteVideoAsync(remoteVideo, videoFrameEncoder, realtimeSession, ct),
                        CancellationToken.None));
                }
            }

            void OnTrackSubscribed(object? _, TrackSubscribedEventArgs ev)
                => AttachRemoteTrack(ev.Track, ev.Participant);

            room.DataReceived += OnDataReceived;
            room.TrackSubscribed += OnTrackSubscribed;

            try
            {
                // Attach any remote tracks already subscribed before the handler was registered.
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

                await PublishEventAsync(room, BuildStateEventJson("listening"), ct).ConfigureAwait(false);

                // Trigger a brief initial greeting for 1:1 realtime sessions.
                if (CountHumans(room) <= 1 && !talk.RecordsItself)
                {
                    _ = SendCreateResponseSafeAsync(realtimeSession, ct);
                }

                await PumpRealtimeToLiveKitAsync(
                    room,
                    hostBrain,
                    roomId,
                    conversation,
                    talk,
                    realtimeSession,
                    audioSource,
                    tools,
                    turnState,
                    callRecord,
                    () => Interlocked.Exchange(ref pushToAskActive, 0) != 0,
                    ct).ConfigureAwait(false);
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
            await PublishEventAsync(room, BuildErrorEventJson(ex.Message), CancellationToken.None).ConfigureAwait(false);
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
            localAudioTrack?.Dispose();
            audioSource?.Dispose();
            await DisconnectAndDisposeRoomAsync(room).ConfigureAwait(false);

            if (_sessions.TryGetValue(roomId.Value, out var current) && ReferenceEquals(current, active))
            {
                _sessions.TryRemove(roomId.Value, out _);
            }

            active.Cts.Dispose();
        }
    }

    private async Task PumpRemoteAudioAsync(
        RemoteAudioTrack track,
        int targetSampleRate,
        IRealtimeClientSession session,
        CancellationToken ct)
    {
        try
        {
            await using var stream = AudioStream.FromTrack(track, (uint)targetSampleRate, numChannels: 1);
            await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
            {
                var bytes = frameEvent.Frame.DataBytes;
                if (bytes.Length == 0) { continue; }
                await session.SendAsync(
                    new InputAudioBufferAppendRealtimeClientMessage(new DataContent(bytes, "audio/pcm")),
                    ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogDebug("LiveKit audio stream pump cancelled.");
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "LiveKit audio stream pump ended.");
        }
    }

    private async Task PumpRemoteVideoAsync(
        RemoteVideoTrack track,
        IVideoFrameEncoder encoder,
        IRealtimeClientSession session,
        CancellationToken ct)
    {
        var lastSentAt = long.MinValue;
        try
        {
            await using var stream = VideoStream.FromTrack(track, format: LiveKit.Proto.VideoBufferType.Rgba, capacity: 2);
            await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
            {
                var now = clock.GetTimestamp();
                if (lastSentAt != long.MinValue && clock.GetElapsedTime(lastSentAt) < VideoSampleInterval)
                {
                    continue;
                }

                var frame = frameEvent.Frame;
                var jpeg = encoder.EncodeRgbaToJpeg(frame.Data, frame.Width, frame.Height);
                if (jpeg is not { Length: > 0 })
                {
                    continue;
                }

                lastSentAt = now;
                await session.SendAsync(
                    new CreateConversationItemRealtimeClientMessage(
                        new RealtimeConversationItem([new DataContent(jpeg, "image/jpeg")])),
                    ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogDebug("LiveKit video stream pump cancelled.");
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "LiveKit video stream pump ended.");
        }
    }

    private async Task PumpRealtimeToLiveKitAsync(
        Room room,
        BrainId hostBrain,
        CallId roomId,
        IConversation conversation,
        TalkVoice talk,
        IRealtimeClientSession session,
        AudioSource audioSource,
        TalkToolDispatcher tools,
        SessionTurnState turnState,
        CallRecord callRecord,
        Func<bool> consumePushToAsk,
        CancellationToken ct)
    {
        var turnCounter = 0;
        var pendingToolCalls = new List<FunctionCallContent>();

        await foreach (var message in session.GetStreamingResponseAsync(ct).ConfigureAwait(false))
        {
            if (IsBargeInSignal(message))
            {
                audioSource.ClearQueue();
                tools.CancelActive();
                turnState.Reset();
                pendingToolCalls.Clear();
                await PublishEventAsync(room, BuildStateEventJson("listening"), ct).ConfigureAwait(false);
                continue;
            }

            if (message.Type == LocalTalk.ToolEvent && message.RawRepresentation is TalkTool toolEvent)
            {
                await ForwardTalkEventToLiveKitAsync(room, toolEvent, ct).ConfigureAwait(false);
                continue;
            }

            if (message is ErrorRealtimeServerMessage errorMessage)
            {
                var text = string.IsNullOrWhiteSpace(errorMessage.Error?.Message)
                    ? "Voice session error."
                    : errorMessage.Error!.Message!;
                await PublishEventAsync(room, BuildErrorEventJson(text), ct).ConfigureAwait(false);
                continue;
            }

            if (message is InputAudioTranscriptionRealtimeServerMessage transcription
                && message.Type == RealtimeServerMessageType.InputAudioTranscriptionCompleted
                && !string.IsNullOrWhiteSpace(transcription.Transcription))
            {
                var heard = transcription.Transcription.Trim();
                var turnId = Guid.NewGuid().ToString("N")[..12];
                turnState.SetHeard(heard);
                callRecord.Heard(heard);
                await PublishEventAsync(room, BuildTranscriptEventJson("You", heard, isFinal: true, turnId), ct).ConfigureAwait(false);

                var humans = CountHumans(room);
                var pta = consumePushToAsk();
                if (humans > 1)
                {
                    var callRoom = neuronProxies.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, roomId.Value));
                    var shouldRespond = await callRoom.ShouldInoRespond(heard, pta, fallbackHumanCount: humans, ct: ct).ConfigureAwait(false);
                    if (!shouldRespond)
                    {
                        audioSource.ClearQueue();
                        await SendCancelSafeAsync(session, ct).ConfigureAwait(false);
                        continue;
                    }
                }

                await PublishEventAsync(room, BuildStateEventJson("thinking"), ct).ConfigureAwait(false);
                continue;
            }

            if (message is ResponseOutputItemRealtimeServerMessage outputItem
                && message.Type == RealtimeServerMessageType.ResponseOutputItemDone
                && outputItem.Item?.Contents is { Count: > 0 } itemContents)
            {
                pendingToolCalls.AddRange(itemContents.OfType<FunctionCallContent>());
                continue;
            }

            if (message is OutputTextAudioRealtimeServerMessage output)
            {
                if (message.Type == RealtimeServerMessageType.OutputAudioDelta && !string.IsNullOrWhiteSpace(output.Audio))
                {
                    byte[] pcm;
                    try { pcm = Convert.FromBase64String(output.Audio); }
                    catch (FormatException ex)
                    {
                        logger.LogDebug(ex, "Skipping malformed base64 audio delta in room {RoomId}.", roomId.Value);
                        continue;
                    }

                    if (pcm.Length >= 2)
                    {
                        if (turnState.MarkSpeaking())
                        {
                            await PublishEventAsync(room, BuildStateEventJson("speaking"), ct).ConfigureAwait(false);
                        }

                        var samplesPerChannel = pcm.Length / 2;
                        var frame = new AudioFrame(pcm, OutputSampleRate, numChannels: 1, samplesPerChannel: samplesPerChannel);
                        await audioSource.CaptureFrameAsync(frame, ct).ConfigureAwait(false);
                    }
                }
                else if (message.Type == RealtimeServerMessageType.OutputTextDelta && !string.IsNullOrEmpty(output.Text))
                {
                    turnState.AppendText(output.Text);
                }
                else if (message.Type == RealtimeServerMessageType.OutputAudioTranscriptionDelta && !string.IsNullOrEmpty(output.Text))
                {
                    turnState.AppendTranscript(output.Text);
                }

                continue;
            }

            if (message.Type == RealtimeServerMessageType.ResponseDone)
            {
                var done = message as ResponseCreatedRealtimeServerMessage;
                var allCalls = new List<FunctionCallContent>(pendingToolCalls);
                pendingToolCalls.Clear();
                if (done?.Items is { Count: > 0 })
                {
                    allCalls.AddRange(done.Items
                        .Where(static i => i.Contents is { Count: > 0 })
                        .SelectMany(static i => i.Contents.OfType<FunctionCallContent>()));
                }

                if (allCalls.Count > 0)
                {
                    callRecord.UsedTools(allCalls.Select(static c => c.Name));
                    tools.DispatchInBackground(allCalls.ToArray(), turnState.PeekHeard, turnState.MarkDelegatedToBrain, ct);
                    continue;
                }

                var (heard, reply, delegated) = turnState.Complete();
                if (!string.IsNullOrWhiteSpace(reply))
                {
                    callRecord.Replied(reply);
                    var replyTurnId = !string.IsNullOrWhiteSpace(done?.ResponseId) ? done.ResponseId : $"call-{++turnCounter}";
                    await PublishEventAsync(room, BuildTranscriptEventJson(AgentDisplayName, reply, isFinal: true, replyTurnId), ct).ConfigureAwait(false);

                    if (!talk.RecordsItself
                        && !delegated
                        && done?.Status != RealtimeResponseStatus.Cancelled
                        && !string.IsNullOrWhiteSpace(heard)
                        && talk.Model is { Value.Length: > 0 } model)
                    {
                        try
                        {
                            await conversation.Voiced(heard, reply, model, replyTurnId).WaitAsync(ct).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            logger.LogDebug(ex, "Could not persist voice exchange for room {RoomId}.", roomId.Value);
                        }
                    }
                }

                await PublishEventAsync(room, BuildStateEventJson("listening"), ct).ConfigureAwait(false);
            }
        }
    }

    private async Task ForwardTalkEventToLiveKitAsync(Room room, TalkEvent talkEvent, CancellationToken ct)
    {
        switch (talkEvent)
        {
            case TalkTool tool:
                await PublishEventAsync(room, BuildToolEventJson(tool.CallId, tool.Name, tool.Status, tool.Label), ct).ConfigureAwait(false);
                break;
            case TalkState state:
                await PublishEventAsync(room, BuildStateEventJson(state.State), ct).ConfigureAwait(false);
                break;
            case TalkError err:
                await PublishEventAsync(room, BuildErrorEventJson(err.Message), ct).ConfigureAwait(false);
                break;
        }
    }

    private async Task PublishEventAsync(Room room, string json, CancellationToken ct)
    {
        if (!room.IsConnected || room.LocalParticipant is not { } local)
        {
            return;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            await local.PublishDataAsync(bytes, new DataPublishOptions { Reliable = true, Topic = EventTopic }).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Failed to publish LiveKit call event DataPacket.");
        }
    }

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

    private async Task SendCancelSafeAsync(IRealtimeClientSession session, CancellationToken ct)
    {
        try
        {
#pragma warning disable OPENAI002
            await session.SendAsync(
                new RealtimeClientMessage { RawRepresentation = new OpenAI.Realtime.RealtimeClientCommandResponseCancel() },
                ct).ConfigureAwait(false);
#pragma warning restore OPENAI002
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Realtime interrupt/cancel signal failed.");
        }
    }

    private async Task SendCreateResponseSafeAsync(IRealtimeClientSession session, CancellationToken ct)
    {
        try
        {
            await session.SendAsync(new CreateResponseRealtimeClientMessage(), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Realtime response trigger failed.");
        }
    }

    private static bool IsBargeInSignal(RealtimeServerMessage message)
    {
        if (message.Type == LocalTalk.Interrupted) { return true; }
#pragma warning disable OPENAI002
        return message.RawRepresentation is OpenAI.Realtime.RealtimeServerUpdateInputAudioBufferSpeechStarted;
#pragma warning restore OPENAI002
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

    private sealed class ActiveSession(string roomId, Room room, CancellationTokenSource cts)
    {
        public string RoomId { get; } = roomId;
        public Room Room { get; } = room;
        public CancellationTokenSource Cts { get; } = cts;
        public Task RunTask { get; set; } = Task.CompletedTask;
    }

    private sealed class SessionTurnState
    {
        private readonly Lock _gate = new();
        private readonly StringBuilder _textReply = new();
        private readonly StringBuilder _transcriptReply = new();
        private string? _heard;
        private bool _speaking;
        private bool _delegatedToBrain;

        public void SetHeard(string heard) { lock (_gate) { ResetUnlocked(); _heard = heard; } }
        public string? PeekHeard() { lock (_gate) { return _heard; } }
        public void MarkDelegatedToBrain() { lock (_gate) { _delegatedToBrain = true; } }
        public void AppendText(string delta) { lock (_gate) { _textReply.Append(delta); } }
        public void AppendTranscript(string delta) { lock (_gate) { _transcriptReply.Append(delta); } }
        public void Reset() { lock (_gate) { ResetUnlocked(); } }

        public bool MarkSpeaking()
        {
            lock (_gate)
            {
                if (_speaking) { return false; }
                _speaking = true;
                return true;
            }
        }

        public (string? Heard, string Reply, bool DelegatedToBrain) Complete()
        {
            lock (_gate)
            {
                var result = (_heard, (_textReply.Length > 0 ? _textReply : _transcriptReply).ToString().Trim(), _delegatedToBrain);
                ResetUnlocked();
                return result;
            }
        }

        private void ResetUnlocked()
        {
            _heard = null;
            _textReply.Clear();
            _transcriptReply.Clear();
            _speaking = false;
            _delegatedToBrain = false;
        }
    }
}
