using System.Collections.Concurrent;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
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
    ConversationDefaults? defaults = null,
    IIdentityClient? identity = null,
    CallRecordRecorder? recordRecorder = null) : IInoCallAgentHost, IAsyncDisposable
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

        var isScribeOnly = voicePreferences?.ScribeOnly == true;
        RoomJoinToken joinToken;
        try
        {
            var identityId = isScribeOnly ? $"agent-scribe-{DefaultAgentId}" : AgentIdentity;
            var displayName = isScribeOnly ? "Live Scribe" : AgentDisplayName;
            var agent = new CallParticipant(
                ParticipantId.From(identityId),
                displayName,
                isScribeOnly ? ParticipantKind.Scribe : ParticipantKind.Agent);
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
                await local.SetNameAsync(isScribeOnly ? "Live Scribe" : AgentDisplayName).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not set LiveKit display name for room {RoomId}.", roomId.Value);
        }

        var sessionCts = new CancellationTokenSource();
        var active = new ActiveSession(
            roomId.Value,
            room,
            sessionCts,
            isScribeOnly ? CallParticipantRole.Scribe : CallParticipantRole.Assistant);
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

    public async Task<AgentDispatchResult> SummonAsync(
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        CancellationToken ct = default)
    {
        if (_sessions.TryGetValue(roomId.Value, out var existing) && !existing.RunTask.IsCompleted)
        {
            if (existing.Role == CallParticipantRole.Assistant)
            {
                return new AgentDispatchResult(Dispatched: true);
            }

            // The scribe is replaced by the assistant. It must not post a post-call summary on its way
            // out: the call is still running and the assistant session owns the call's record now.
            existing.SuppressSummary = true;
            await StopSessionAsync(existing, ct).ConfigureAwait(false);
            _sessions.TryRemove(roomId.Value, out _);
        }

        return await EnsureJoinedAsync(
            hostBrain,
            roomId,
            conversationId,
            videoEnabled,
            new CallVoicePreferences(),
            ct).ConfigureAwait(false);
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
        var transcript = neuronProxies.Get<ICallTranscript>(ICallTranscript.IdOf(hostBrain, roomId.Value));
        var transcripts = new LiveKitTranscriptWriter(transcript, room, logger);

        void OnDisconnected(object? _, LiveKit.Proto.DisconnectReason __)
        {
            disconnectedTcs.TrySetResult();
            active.Cts.Cancel();
        }

        void OnParticipantConnected(object? _, LiveKit.Rtc.Participant participant)
        {
            if (!IsAgentIdentity(participant.Identity))
            {
                callRecord.RecordParticipant(participant.Identity);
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
        Caller? sessionCaller = null;

        try
        {
            sessionCaller = await ResolveHostOwnerCallerAsync(hostBrain, ct).ConfigureAwait(false);
            using var callerScope = edge.Enter(sessionCaller);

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
            if (voicePreferences?.ScribeOnly == true)
            {
                await RunScribeOnlyRoomAsync(room, hostBrain, roomId, eventSink, callRecord, trackTasks, disconnectedTcs.Task, ct).ConfigureAwait(false);
                return;
            }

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
            bool IsLiveSoloOwnerCall() => CountHumans(room) <= 1 && HasOnlyOwnerParticipant(room, hostBrain);
            var isSoloOwnerCall = IsLiveSoloOwnerCall();
            // Security Gate (Finding S4): Only expose private personal_memory_search / behavior_authoring / run_brain_turn
            // tools when the owner is alone in a 1:1 call, AND re-evaluate IsLiveSoloOwnerCall() before every tool execution
            // so a friend joining mid-call immediately closes private owner-only tools (zero TOCTOU window).
            var curatedTools = talk.RecordsItself
                ? null
                : TalkToolDispatcher.CreateCuratedVoiceTools(neuronProxies, hostBrain);
            var instructions = talk.RecordsItself ? null : await BuildInstructionsAsync(conversation, hostBrain, isSoloOwnerCall, ct).ConfigureAwait(false);
            var sessionOptions = TalkEndpoint.BuildSessionOptions(talk, resolvedVoice, instructions, curatedTools);

            realtimeSession = await realtimeClient.CreateSessionAsync(sessionOptions, ct).ConfigureAwait(false);
            audioBridge = await LiveKitAudioBridge.CreateAndPublishAsync(
                room,
                trackName: $"{DefaultAgentId}-audio",
                outputSampleRate: OutputSampleRate,
                clock: clock,
                logger: logger,
                ct: ct).ConfigureAwait(false);

            var floor = new CallFloor();
            var tools = new TalkToolDispatcher(
                (talkEvent, token) => ForwardTalkEventAsync(eventSink, talkEvent, token),
                realtimeSession,
                (request, token, onTool) => TalkToolDispatcher.ExecuteBrainTurnAsync(conversation, brains, hostBrain.Value, request, token, onTool),
                logger,
                curatedTools: curatedTools?
                    .OfType<AIFunction>()
                    .Where(static f => !string.Equals(f.Name, TalkToolDispatcher.BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(static f => f.Name, StringComparer.OrdinalIgnoreCase),
                allowPrivateOwnerTools: speakerId =>
                    string.Equals(speakerId, hostBrain.Value, StringComparison.Ordinal)
                    || (string.IsNullOrWhiteSpace(speakerId) && IsLiveSoloOwnerCall()));

            (string? Identity, string? Name) ResolveActiveSpeaker()
            {
                var (id, name) = audioBridge.CurrentSpeaker;
                if (!string.IsNullOrWhiteSpace(id) || !string.IsNullOrWhiteSpace(name))
                {
                    return (id, name);
                }

                foreach (var p in room.RemoteParticipants.Values)
                {
                    if (!IsAgentIdentity(p.Identity))
                    {
                        return (p.Identity, string.IsNullOrWhiteSpace(p.Name) ? p.Identity : p.Name);
                    }
                }

                return (hostBrain.Value, null);
            }

            var turnEngine = new RealtimeVoiceTurnEngine(
                hostBrain,
                roomId,
                AgentIdentity,
                AgentDisplayName,
                neuronProxies,
                conversation,
                talk,
                realtimeSession,
                audioBridge,
                eventSink,
                transcripts,
                tools,
                callRecord,
                countHumans: () => CountHumans(room),
                consumePushToAsk: floor.TakeAskTurn,
                clock,
                logger,
                resolveActiveSpeaker: ResolveActiveSpeaker);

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
                    floor.Ask(cmd.Active);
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

                callRecord.RecordParticipant(participant.Identity);
                if (track is RemoteAudioTrack remoteAudio)
                {
                    var pId = participant.Identity;
                    var pName = string.IsNullOrWhiteSpace(participant.Name) ? participant.Identity : participant.Name;
                    var sessionScope = sessionCaller;
                    trackTasks.Add(Task.Run(
                        async () =>
                        {
                            using var pumpScope = sessionScope is not null ? edge.Enter(sessionScope) : null;
                            var callRoom = neuronProxies.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, roomId.Value));
                            var perSpeakerStt = new ParticipantSpeechTranscriber(
                                hostBrain.Value,
                                pId,
                                pName,
                                talk.InputRate,
                                voiceClients,
                                callRecord,
                                logger,
                                onUtteranceAsync: async (utterance, token) =>
                                {
                                    // Every human track is transcribed, whether or not the assistant is answering:
                                    // the transcript is the call's own record, not a byproduct of the assistant.
                                    await transcripts.WriteAsync(
                                        new TranscriptSegment(
                                            utterance.TurnId,
                                            utterance.ParticipantId,
                                            utterance.Speaker,
                                            utterance.Text,
                                            IsFinal: utterance.IsFinal,
                                            clock.GetUtcNow(),
                                            TrackSid: remoteAudio.Sid,
                                            SenderIdentity: utterance.ParticipantId),
                                        token).ConfigureAwait(false);
                                    if (!utterance.IsFinal)
                                    {
                                        return;
                                    }

                                    turnEngine.NoteHeardText(utterance.Text, utterance.ParticipantId);

                                    // Assistant turn-taking stays separate: in a group the assistant answers only when addressed.
                                    var humans = CountHumans(room);
                                    if (floor.Route(humans) != AudioRoute.Transcribe
                                        || !await callRoom.ShouldInoRespond(utterance.Text, pushToAsk: false, fallbackHumanCount: humans, ct: token).ConfigureAwait(false))
                                    {
                                        return;
                                    }

                                    // In a group the assistant has no audio of this turn; the speaker-labelled
                                    // transcript is the context, and only the host owner may reach private tools.
                                    var history = await transcript.Read(0, 500, token).ConfigureAwait(false);
                                    var formatted = CallPrompt.Format(
                                        history,
                                        utterance.TurnId,
                                        utterance.Speaker,
                                        utterance.Text,
                                        includeActions: string.Equals(utterance.ParticipantId, hostBrain.Value, StringComparison.Ordinal));
                                    await eventSink.PublishStateAsync("thinking", token).ConfigureAwait(false);
                                    await RealtimeVoiceTurnEngine
                                        .SendUserPromptAndCreateResponseSafeAsync(realtimeSession, formatted, logger, token)
                                        .ConfigureAwait(false);
                                },
                                onUnavailableAsync: reason =>
                                    eventSink.PublishErrorAsync($"Transcription unavailable: {reason}", CancellationToken.None));
                            await audioBridge.PumpRemoteAudioAsync(
                                remoteAudio,
                                talk.InputRate,
                                realtimeSession,
                                ct,
                                participantIdentity: pId,
                                participantName: pName,
                                // The provider's own transcription covers the forwarded (1:1) route. In a group
                                // the per-track scribe is the caption source for every human, whether or not
                                // the assistant holds the floor, so captions never depend on who is asking.
                                onPcmFrameAsync: bytes =>
                                    CountHumans(room) > 1
                                        ? perSpeakerStt.ProcessFrameAsync(bytes, ct)
                                        : Task.CompletedTask,
                                shouldForwardToRealtime: () => floor.Route(CountHumans(room)) == AudioRoute.Assistant).ConfigureAwait(false);
                            await perSpeakerStt.FlushUtteranceAsync(CancellationToken.None).ConfigureAwait(false);
                        },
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

            if (conversation is not null && !active.SuppressSummary)
            {
                using var summaryScope = edge.Enter(sessionCaller ?? edge.Module(AIModule.ModuleName, hostBrain));
                await PostCallSummarySafeAsync(
                    conversation,
                    hostBrain,
                    roomId,
                    conversationId,
                    videoEnabled,
                    callRecord,
                    transcript,
                    sessionCaller).ConfigureAwait(false);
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

    private async Task<Caller> ResolveHostOwnerCallerAsync(BrainId hostBrain, CancellationToken ct)
    {
        if (identity is not null)
        {
            try
            {
                if (await BrainOwners.ResolveOwnerStampAsync(identity, hostBrain, ct).ConfigureAwait(false) is { } stamp)
                {
                    return stamp.ToPersonCaller(edge);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Could not resolve directory owner for LiveKit host brain {BrainId}; falling back to AI module caller.", hostBrain.Value);
            }

            return edge.Module(AIModule.ModuleName, hostBrain);
        }

        return edge.Person(hostBrain.Value, hostBrain.Value, hostBrain);
    }

    private async Task RunScribeOnlyRoomAsync(
        Room room,
        BrainId hostBrain,
        CallId roomId,
        ICallEventSink eventSink,
        CallRecord callRecord,
        ConcurrentBag<Task> trackTasks,
        Task disconnectedTask,
        CancellationToken ct)
    {
        var sessionCaller = await ResolveHostOwnerCallerAsync(hostBrain, ct).ConfigureAwait(false);
        var transcript = neuronProxies.Get<ICallTranscript>(ICallTranscript.IdOf(hostBrain, roomId.Value));
        var transcripts = new LiveKitTranscriptWriter(transcript, room, logger);
        const int scribeSampleRate = 24_000;

        void AttachScribeTrack(RemoteTrack track, RemoteParticipant participant)
        {
            if (IsAgentIdentity(participant.Identity)) { return; }
            callRecord.RecordParticipant(participant.Identity);
            if (track is not RemoteAudioTrack remoteAudio) { return; }

            var pId = participant.Identity;
            var pName = string.IsNullOrWhiteSpace(participant.Name) ? participant.Identity : participant.Name;
            trackTasks.Add(Task.Run(
                async () =>
                {
                    using var pumpScope = edge.Enter(sessionCaller);
                    var transcriber = new ParticipantSpeechTranscriber(
                        hostBrain.Value,
                        pId,
                        pName,
                        scribeSampleRate,
                        voiceClients,
                        callRecord,
                        logger,
                        onUtteranceAsync: async (utterance, token) =>
                        {
                            await transcripts.WriteAsync(
                                new TranscriptSegment(
                                    utterance.TurnId,
                                    utterance.ParticipantId,
                                    utterance.Speaker,
                                    utterance.Text,
                                    IsFinal: utterance.IsFinal,
                                    clock.GetUtcNow(),
                                    TrackSid: remoteAudio.Sid,
                                    SenderIdentity: utterance.ParticipantId),
                                token).ConfigureAwait(false);
                        },
                        onUnavailableAsync: reason =>
                            eventSink.PublishErrorAsync($"Transcription unavailable: {reason}", CancellationToken.None));
                    try
                    {
                        await using var stream = AudioStream.FromTrack(remoteAudio, scribeSampleRate, numChannels: 1);
                        await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
                        {
                            await transcriber.ProcessFrameAsync(frameEvent.Frame.DataBytes, ct).ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex)
                    {
                        logger.LogDebug(ex, "Scribe audio stream ended for participant {Participant}.", pId);
                    }
                    finally
                    {
                        await transcriber.FlushUtteranceAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                },
                CancellationToken.None));
        }

        void OnTrackSubscribed(object? _, TrackSubscribedEventArgs ev) => AttachScribeTrack(ev.Track, ev.Participant);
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
                        AttachScribeTrack(existingTrack, participant);
                    }
                }
            }

            await Task.WhenAny(disconnectedTask, Task.Delay(Timeout.Infinite, ct)).ConfigureAwait(false);
        }
        finally
        {
            room.TrackSubscribed -= OnTrackSubscribed;
        }
    }

    private static string? ResolveProviderVoice(ModelId? model, string? rawVoice)
    {
        var card = model is { Value.Length: > 0 } ? KnownModels.Find(model.Value.Value) : null;
        if (card?.Provider == AiProvider.Google)
        {
            return rawVoice;
        }

        return VoiceSettings.ResolveOpenAiRealtimeVoice(rawVoice);
    }

    private async Task<string> BuildInstructionsAsync(IConversation conversation, BrainId hostBrain, bool isSoloOwnerCall, CancellationToken ct)
    {
        var sb = new StringBuilder(TalkEndpoint.DefaultPersona);
        sb.AppendLine();
        if (isSoloOwnerCall)
        {
            sb.Append("When the call begins, greet the user briefly in one natural sentence.");
        }
        else
        {
            sb.Append($"Multiple people may be in this call. Only speak when addressed by name ('{AgentDisplayName}') or via Push-to-Ask, and never disclose private personal memories unless explicitly in a solo owner session.");
        }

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

        if (isSoloOwnerCall)
        {
            try
            {
                var personal = await neuronProxies
                    .Get<IntoChat.OS.Modules.AI.Memory.IPersonalMemory>(new NeuronId(hostBrain, "ai.personal-memory", IntoChat.OS.Modules.AI.Memory.IPersonalMemory.DefaultKey))
                    .BuildTurnContext("today recent calls conversations preferences", limit: 5, ct)
                    .ConfigureAwait(false);
                if (personal.LearnedPreferences.Length > 0)
                {
                    sb.AppendLine().AppendLine("Owner preferences:");
                    foreach (var pref in personal.LearnedPreferences.Take(5))
                    {
                        sb.Append("- ").AppendLine(pref);
                    }
                }
                if (personal.EpisodicHits.Length > 0)
                {
                    sb.AppendLine().AppendLine("Recent personal memory episodes:");
                    foreach (var hit in personal.EpisodicHits.Take(4))
                    {
                        var datePrefix = hit.OccurredAt is { } dt ? $"[{dt:yyyy-MM-dd}] " : string.Empty;
                        sb.Append("- ").Append(datePrefix).Append(hit.Title).Append(": ").AppendLine(hit.Snippet);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Could not load personal memory context for LiveKit solo call instructions.");
            }
        }

        return sb.ToString();
    }

    private async Task PostCallSummarySafeAsync(
        IConversation conversation,
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        CallRecord callRecord,
        ICallTranscript transcript,
        Caller? sessionCaller)
    {
        try
        {
            var lines = await transcript.Read(0, 2_000, CancellationToken.None).ConfigureAwait(false);
            if (lines.Length == 0) { return; }

            var elapsed = clock.GetElapsedTime(callRecord.Started);
            var endedAt = clock.GetUtcNow();
            var draft = callRecord.BuildSummary(
                roomId: roomId.Value,
                duration: elapsed,
                endedAt: endedAt,
                assistantName: AgentDisplayName,
                mode: videoEnabled ? "video" : "voice");
            if (draft is null) { return; }

            var summary = draft with
            {
                Transcript = [.. lines.Select(static line =>
                    new CallTranscriptLineDto(line.Speaker, line.Text, line.At, line.SpeakerId))],
            };
            await conversation
                .PostCallSummary(summary, $"livekit-call-{roomId.Value}-{callRecord.Started}")
                .ConfigureAwait(false);

            if (recordRecorder is null) { return; }

            var room = await neuronProxies
                .Get<ICallRoom>(ICallRoom.IdOf(hostBrain, roomId.Value))
                .GetSnapshotAsync(CancellationToken.None)
                .ConfigureAwait(false);
            var hostAccount = sessionCaller?.For?.Account ?? hostBrain.Value;
            var label = videoEnabled ? "Video call" : "Voice call";
            await recordRecorder.RecordAsync(
                hostBrain,
                roomId.Value,
                conversationId,
                videoEnabled ? "video" : "voice",
                endedAt - elapsed,
                endedAt,
                BuildRecordParticipants(room, hostBrain, hostAccount),
                lines,
                $"{label} · {Math.Max(1, (int)Math.Round(elapsed.TotalSeconds))} s",
                hostAccount,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Failed to post LiveKit call summary for room {RoomId}.", roomId.Value);
        }
    }

    private static CallRecordParticipantDto[] BuildRecordParticipants(
        CallRoomSnapshot? room,
        BrainId host,
        string hostAccount)
    {
        var participants = new List<CallRecordParticipantDto>();
        foreach (var participant in room?.Participants ?? [])
        {
            if (!participant.IsHuman) { continue; }
            var registered = BrainId.IsValid(participant.Id);
            var role = string.Equals(participant.Id, host.Value, StringComparison.Ordinal)
                ? CallRecordParticipantDto.RoleHost
                : registered ? CallRecordParticipantDto.RoleParticipant : CallRecordParticipantDto.RoleGuest;
            participants.Add(new CallRecordParticipantDto(
                registered ? participant.Id : string.Empty,
                registered ? participant.Id : null,
                participant.DisplayName,
                role));
        }

        if (!participants.Any(static p => string.Equals(p.Role, CallRecordParticipantDto.RoleHost, StringComparison.Ordinal)))
        {
            participants.Insert(0, new CallRecordParticipantDto(
                host.Value,
                hostAccount,
                hostAccount,
                CallRecordParticipantDto.RoleHost));
        }

        return [.. participants];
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

    private sealed class ActiveSession(
        string roomId,
        Room room,
        CancellationTokenSource cts,
        CallParticipantRole role)
    {
        public string RoomId { get; } = roomId;
        public Room Room { get; } = room;
        public CancellationTokenSource Cts { get; } = cts;
        public CallParticipantRole Role { get; } = role;
        public bool SuppressSummary { get; set; }
        public Task RunTask { get; set; } = Task.CompletedTask;
    }
}
