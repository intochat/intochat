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
using IntoChat.OS.Modules.Devices.Voice;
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
    CallRecordRecorder? recordRecorder = null,
    DigitalBrain.Runtime.Http.Surface.NeuronSurface? surface = null,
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
            var agent = new CallParticipant(
                ParticipantId.From(AgentIdentity),
                AgentDisplayName,
                ParticipantKind.Agent);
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
        var active = new ActiveSession(
            roomId.Value,
            room,
            sessionCts,
            captionsOnly: voicePreferences?.CaptionsOnly == true);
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
            if (!existing.CaptionsOnly)
            {
                return new AgentDispatchResult(Dispatched: true);
            }

            // A caption-only session is replaced by an answering one. It must not post a post-call
            // summary on its way out: the call is still running and the new session owns its record.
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

    private static bool OwnerInRoom(Room room, BrainId hostBrain)
        => room.RemoteParticipants.Values.Any(p => string.Equals(p.Identity, hostBrain.Value, StringComparison.Ordinal));

    // Thin forwarding helpers preserved for unit test compatibility.
    internal static bool TryParseControlCommand(ReadOnlySpan<byte> data, out CallControlCommand command)
        => CallDataChannelCodec.TryDecodeControl(data, out command);

    internal static string BuildStateEventJson(string state)
        => CallDataChannelCodec.EncodeStateJson(state);

    internal static string BuildStateEventJson(string state, int turnEpoch)
        => $"{{\"type\":\"state\",\"state\":\"{state}\",\"turnEpoch\":{turnEpoch}}}";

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
        var observedHumans = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var callRecord = new CallRecord { Started = clock.GetTimestamp() };
        var call = new CallSession(hostBrain);
        foreach (var existingHuman in room.RemoteParticipants.Values)
        {
            if (IsAgentIdentity(existingHuman.Identity)) { continue; }
            observedHumans[existingHuman.Identity] = string.IsNullOrWhiteSpace(existingHuman.Name)
                ? existingHuman.Identity
                : existingHuman.Name;
        }
        call.Seed(CountHumans(room), OwnerInRoom(room, hostBrain));
        string? lastFinalUtterance = null;
        // Whether the session has published its capabilities at least once. A person who joins after
        // that needs the same facts, or their client cannot tell a scribe from an answering assistant.
        var capabilitiesPublished = false;
        string? answerReason = null;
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
                observedHumans[participant.Identity] = string.IsNullOrWhiteSpace(participant.Name)
                    ? participant.Identity
                    : participant.Name;
                call.Joined(participant.Identity);
                callRecord.RecordParticipant(participant.Identity);
                humanJoinedTcs.TrySetResult();
                if (capabilitiesPublished)
                {
                    _ = eventSink.PublishCapabilitiesAsync(call.Answers, captions: true, answerReason, CancellationToken.None);
                }
            }
        }

        void OnParticipantDisconnected(object? _, LiveKit.Rtc.Participant participant)
        {
            if (IsAgentIdentity(participant.Identity)) { return; }

            // The transcript, the record and the episode belong to the call, not to the assistant:
            // they keep running until the last human leaves.
            call.Left(participant.Identity);
            if (CountHumans(room) == 0)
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
        CascadedVoicePipeline? cascadedPipeline = null;
        Voice<ITextToSpeechClient>? groupSpeak = null;
        CascadedBrainResponder? cascadedResponder = null;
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

            var convKey = CallTargetResolver.NormalizeConversationKey(conversationId, hostBrain.Value);
            var rawConvShort = convKey.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase)
                ? convKey["conversations/".Length..]
                : convKey;
            if (!ConversationId.TryParse(rawConvShort, out var parsedConv))
            {
                _ = ConversationId.TryParse("main", out parsedConv);
            }

            var conversationSlot = neuronProxies.Get<IConversation>(new NeuronId(hostBrain, IConversation.Type, convKey));
            conversation = conversationSlot;

            // One session path for every call. A call without the assistant is the same session with
            // Assistant = CaptionsOnly: same agent participant, same per-track ear, no answering.
            var captionOnly = voicePreferences?.CaptionsOnly == true;
            var talk = captionOnly
                ? new TalkVoice(null, null, RecordsItself: false, InputRate: 24_000,
                    Unavailable: "The assistant is not in this call.")
                : await voiceClients.Talk(hostBrain.Value, parsedConv, ct).ConfigureAwait(false);
            var inputRate = talk.InputRate;
            var locale = await VoiceLocalePolicy.ResolveForBrainAsync(neuronProxies, hostBrain, logger, ct).ConfigureAwait(false);
            var floor = new ConversationFloor(clock);
            TalkToolDispatcher? tools = null;
            RealtimeVoiceTurnEngine? turnEngine = null;
            answerReason = talk.Unavailable;

            if (!talk.IsReady)
            {
                logger.LogInformation(
                    "LiveKit room {RoomId} runs captions only: {Reason}",
                    roomId.Value,
                    answerReason ?? "no answering model is ready.");
            }
            else
            {
                call.Assistant = AssistantPresence.Answering;
                answerReason = null;
                var rawVoice = !string.IsNullOrWhiteSpace(voicePreferences?.Voice)
                    ? VoiceSettings.NormalizeVoicePersona(voicePreferences.Voice)
                    : await VoiceSettings.ReadVoicePersonaAsync(neuronProxies, hostBrain, ct, logger).ConfigureAwait(false);
                audioBridge = await LiveKitAudioBridge.CreateAndPublishAsync(
                    room,
                    trackName: $"{DefaultAgentId}-audio",
                    outputSampleRate: OutputSampleRate,
                    clock: clock,
                    logger: logger,
                    ct: ct).ConfigureAwait(false);

                // Always attach CascadedBrainResponder when Speak TTS is available so Group Calls, Local/Ollama,
                // and DGX Spark run full AgentTurnEngineNeuron turns without double-STT or S2S text-prompt misuse.
                if (talk.Cascaded is { } cascaded)
                {
                    cascadedPipeline = cascaded;
                    cascadedResponder = new CascadedBrainResponder(
                        AgentIdentity,
                        AgentDisplayName,
                        cascaded.OpenChatAsync,
                        cascaded.Speak,
                        audioBridge,
                        eventSink,
                        transcripts,
                        callRecord,
                        clock,
                        rawVoice,
                        logger);
                }
                else
                {
                    var speakVoice = await voiceClients.Speak(hostBrain.Value, ct).ConfigureAwait(false);
                    if (speakVoice.Client is not null)
                    {
                        groupSpeak = speakVoice;
                        cascadedResponder = new CascadedBrainResponder(
                            AgentIdentity,
                            AgentDisplayName,
                            (onTool, _) =>
                            {
                                var watch = brains.Open(hostBrain.Value);
                                IChatClient chat = new Conversations.ConversationChatClient(conversationSlot, watch, onTool is null ? null : (ev, token) => onTool(new TalkTool(ev.Id, ev.Name, ev.Status, ev.Label), token));
                                return Task.FromResult(chat);
                            },
                            speakVoice.Client,
                            audioBridge,
                            eventSink,
                            transcripts,
                            callRecord,
                            clock,
                            rawVoice,
                            logger);
                    }
                }

                if (talk.Client is not null)
                {
                    realtimeClient = talk.Client;
                    var resolvedVoice = ResolveProviderVoice(talk.Model, rawVoice);
                    var curatedTools = await VoiceContextAssembler
                        .BuildVoiceToolsAsync(neuronProxies, hostBrain, convKey, surface, edge, logger, ct)
                        .ConfigureAwait(false);
                    var instructions = await VoiceContextAssembler
                        .BuildInstructionsAsync(neuronProxies, hostBrain, conversationSlot, AgentDisplayName, call.IsSoloOwnerCall, logger, ct, locale, edge)
                        .ConfigureAwait(false);
                    var sessionOptions = TalkEndpoint.BuildSessionOptions(
                        talk,
                        resolvedVoice,
                        instructions,
                        curatedTools,
                        enableInputTranscription: false,
                        speechLanguage: locale.IsoCode);

                    realtimeSession = await realtimeClient.CreateSessionAsync(sessionOptions, ct).ConfigureAwait(false);
                    var answerer = realtimeSession;
                    tools = new TalkToolDispatcher(
                        (talkEvent, token) => ForwardTalkEventAsync(eventSink, talkEvent, token),
                        answerer,
                        (request, token, onTool) => TalkToolDispatcher.ExecuteBrainTurnAsync(conversationSlot, brains, hostBrain.Value, request, token, onTool),
                        logger,
                        curatedTools: curatedTools
                            .OfType<AIFunction>()
                            .Where(static f => !string.Equals(f.Name, TalkToolDispatcher.BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
                            .ToDictionary(static f => f.Name, StringComparer.OrdinalIgnoreCase),
                        allowPrivateOwnerTools: speakerId => CallTurnPolicy.MayUseOwnerTools(call, speakerId));

                    turnEngine = new RealtimeVoiceTurnEngine(
                        roomId,
                        AgentIdentity,
                        AgentDisplayName,
                        conversationSlot,
                        talk,
                        answerer,
                        audioBridge,
                        eventSink,
                        transcripts,
                        tools,
                        callRecord,
                        clock,
                        logger,
                        lastUtterance: () => Volatile.Read(ref lastFinalUtterance),
                        floor: floor);
                }
            }

            await eventSink
                .PublishCapabilitiesAsync(answer: call.Answers, captions: true, answerReason: answerReason, ct: ct)
                .ConfigureAwait(false);
            capabilitiesPublished = true;

            void OnDataReceived(object? _, DataReceivedEventArgs ev)
            {
                if (turnEngine is null && cascadedResponder is null) { return; }
                if (!string.Equals(ev.Topic, ControlTopic, StringComparison.Ordinal)
                    || !CallDataChannelCodec.TryDecodeControl(ev.Data, out var cmd))
                {
                    return;
                }

                if (cmd.Kind == CallControlCommandKind.Interrupt)
                {
                    cascadedResponder?.Interrupt();
                    _ = turnEngine is not null
                        ? turnEngine.InterruptAndNotifyAsync(ct)
                        : eventSink.PublishStateAsync("listening", ct);
                }
                else if (cmd.Kind == CallControlCommandKind.PushToAsk)
                {
                    floor.Ask(cmd.Active, out var interrupted);
                    if (cmd.Active)
                    {
                        cascadedResponder?.Interrupt();
                        audioBridge?.ClearQueue();
                        tools?.CancelActive();
                        if (turnEngine is not null && interrupted is not null)
                        {
                            _ = turnEngine.InterruptAndNotifyAsync(ct);
                        }
                    }
                    else if (realtimeSession is not null && call.Audience is CallAudience.SoloOwner)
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
                    observedHumans[pId] = pName;
                    var sessionScope = sessionCaller;
                    trackTasks.Add(Task.Run(
                        async () =>
                        {
                            using var pumpScope = sessionScope is not null ? edge.Enter(sessionScope) : null;
                            var perSpeakerStt = new ParticipantSpeechTranscriber(
                                hostBrain.Value,
                                pId,
                                pName,
                                inputRate,
                                voiceClients,
                                callRecord,
                                logger,
                                speechLanguage: locale.IsoCode,
                                onUtteranceAsync: async (utterance, token) =>
                                {
                                    // Every human track is transcribed, whether or not the assistant is
                                    // answering: the transcript is the call's own record, not a byproduct.
                                    var nowUtc = clock.GetUtcNow();
                                    await transcripts.WriteAsync(
                                        new TranscriptSegment(
                                            utterance.TurnId,
                                            utterance.ParticipantId,
                                            utterance.Speaker,
                                            utterance.Text,
                                            IsFinal: utterance.IsFinal,
                                            nowUtc,
                                            TrackSid: remoteAudio.Sid,
                                            SenderIdentity: utterance.ParticipantId),
                                        token).ConfigureAwait(false);
                                    if (!utterance.IsFinal)
                                    {
                                        // Local track energy + interim speech detected while Ino is speaking:
                                        // immediately barge in on BOTH cascaded TTS and Realtime S2S (in solo calls)!
                                        if (cascadedResponder is { IsSpeaking: true })
                                        {
                                            cascadedResponder.Interrupt();
                                            await eventSink.PublishStateAsync("listening", token).ConfigureAwait(false);
                                        }
                                        else if (turnEngine is { IsSpeaking: true } && call.Audience is CallAudience.SoloOwner)
                                        {
                                            await turnEngine.InterruptAndNotifyAsync(token).ConfigureAwait(false);
                                        }

                                        return;
                                    }

                                    if (turnEngine is null && cascadedResponder is null)
                                    {
                                        return;
                                    }

                                    Volatile.Write(ref lastFinalUtterance, utterance.Text);
                                    turnEngine?.NoteHeardText(utterance.Text, utterance.ParticipantId);

                                    var action = CallTurnPolicy.Decide(
                                        call,
                                        addressed: CallTurnPolicy.Addressed(DefaultAgentId, utterance.Text),
                                        asked: floor.TakeAskTurn());
                                    if (action is TurnAction.Capture)
                                    {
                                        return;
                                    }

                                    // 1:1 SoloOwner with a native S2S model: audio was already streamed to realtimeSession.
                                    if (action is TurnAction.AnswerFromAudio && realtimeSession is not null)
                                    {
                                        return;
                                    }

                                    // Group calls OR 1:1 calls without native S2S (Local, DGX Spark, Cloud TTS):
                                    // respond directly via CascadedBrainResponder (AgentTurnEngineNeuron + Speak TTS),
                                    // avoiding double-STT and expensive S2S text-prompt misuse.
                                    if (cascadedResponder is not null)
                                    {
                                        if (call.Audience is CallAudience.SoloOwner)
                                        {
                                            cascadedResponder.EnqueuePrompt(utterance.Text, ct);
                                            return;
                                        }

                                        var history = await transcript.Read(0, 500, token).ConfigureAwait(false);
                                        var formatted = CallPrompt.Format(
                                            history,
                                            utterance.TurnId,
                                            utterance.Speaker,
                                            utterance.Text,
                                            includeActions: CallTurnPolicy.MayUseOwnerTools(call, utterance.ParticipantId));
                                        cascadedResponder.EnqueuePrompt(formatted, ct);
                                        return;
                                    }

                                    if (realtimeSession is not null)
                                    {
                                        var fallbackHistory = await transcript.Read(0, 500, token).ConfigureAwait(false);
                                        var fallbackPrompt = CallPrompt.Format(
                                            fallbackHistory,
                                            utterance.TurnId,
                                            utterance.Speaker,
                                            utterance.Text,
                                            includeActions: CallTurnPolicy.MayUseOwnerTools(call, utterance.ParticipantId));
                                        await eventSink.PublishStateAsync("thinking", token).ConfigureAwait(false);
                                        await RealtimeVoiceTurnEngine
                                            .SendUserPromptAndCreateResponseSafeAsync(realtimeSession, fallbackPrompt, logger, token)
                                            .ConfigureAwait(false);
                                    }
                                },
                                onUnavailableAsync: reason =>
                                    eventSink.PublishErrorAsync($"Transcription unavailable: {reason}", CancellationToken.None));
                            if (audioBridge is null)
                            {
                                // No answering model: the ear still reads the track directly.
                                try
                                {
                                    await using var stream = AudioStream.FromTrack(remoteAudio, (uint)inputRate, numChannels: 1);
                                    await foreach (var frameEvent in stream.WithCancellation(ct).ConfigureAwait(false))
                                    {
                                        await perSpeakerStt.ProcessFrameAsync(frameEvent.Frame.DataBytes, ct).ConfigureAwait(false);
                                    }
                                }
                                catch (OperationCanceledException) { }
                                catch (Exception ex)
                                {
                                    logger.LogDebug(ex, "Caption audio stream ended for participant {Participant}.", pId);
                                }
                                finally
                                {
                                    await perSpeakerStt.FlushUtteranceAsync(CancellationToken.None).ConfigureAwait(false);
                                }

                                return;
                            }

                            var bargeInVadDetector = cascadedPipeline?.Vad ?? vad;
                            using var trackVad = bargeInVadDetector?.Open(inputRate);
                            await audioBridge.PumpRemoteAudioAsync(
                                remoteAudio,
                                inputRate,
                                realtimeSession,
                                ct,
                                // One caption source per call: this person's own track. The assistant's
                                // model transcription is no longer a caption source in any call.
                                onPcmFrameAsync: bytes => perSpeakerStt.ProcessFrameAsync(bytes, ct),
                                shouldForwardToRealtime: () =>
                                    realtimeSession is not null && call.Audience is CallAudience.SoloOwner && call.Answers,
                                voiceActivity: trackVad,
                                onBargeInAsync: async () =>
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
                                }).ConfigureAwait(false);
                            await perSpeakerStt.FlushUtteranceAsync(CancellationToken.None).ConfigureAwait(false);
                        },
                        CancellationToken.None));
                }
                else if (track is RemoteVideoTrack remoteVideo
                    && videoFrameEncoder is not null
                    && audioBridge is not null
                    && realtimeSession is not null)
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

                if (turnEngine is not null && realtimeSession is not null && call.IsSoloOwnerCall && !talk.RecordsItself)
                {
                    // Send an explicit language-pinned greeting prompt rather than an empty-buffer response.create
                    // so mic unmuting noise/clicks never cause the model to hallucinate Spanish or Finnish!
                    _ = RealtimeVoiceTurnEngine.SendUserPromptAndCreateResponseSafeAsync(
                        realtimeSession,
                        locale.BuildInitialGreetingPrompt(),
                        logger,
                        ct);
                }

                if (turnEngine is not null)
                {
                    await turnEngine.RunAsync(ct).ConfigureAwait(false);
                }
                else
                {
                    // Captions only: listen until the room empties.
                    await Task.WhenAny(disconnectedTcs.Task, Task.Delay(Timeout.Infinite, ct)).ConfigureAwait(false);
                }
            }
            finally
            {
                room.DataReceived -= OnDataReceived;
                room.TrackSubscribed -= OnTrackSubscribed;
                if (tools is not null)
                {
                    await tools.CancelAndDrainAsync().ConfigureAwait(false);
                }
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
                    sessionCaller,
                    observedHumans).ConfigureAwait(false);
            }

            if (cascadedResponder is not null)
            {
                try { await cascadedResponder.DisposeAsync().ConfigureAwait(false); }
                catch (Exception ex) { logger.LogDebug(ex, "Error disposing cascaded responder for room {RoomId}.", roomId.Value); }
            }

            cascadedPipeline?.Dispose();
            groupSpeak?.Client?.Dispose();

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

    private static string? ResolveProviderVoice(ModelId? model, string? rawVoice)
    {
        var card = model is { Value.Length: > 0 } ? KnownModels.Find(model.Value.Value) : null;
        if (card?.Provider == AiProvider.Google)
        {
            return rawVoice;
        }

        return VoiceSettings.ResolveOpenAiRealtimeVoice(rawVoice);
    }

    private async Task PostCallSummarySafeAsync(
        IConversation conversation,
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        CallRecord callRecord,
        ICallTranscript transcript,
        Caller? sessionCaller,
        IReadOnlyDictionary<string, string>? observedHumans = null)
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
                BuildRecordParticipants(room, hostBrain, hostAccount, observedHumans),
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

    internal static CallRecordParticipantDto[] BuildRecordParticipants(
        CallRoomSnapshot? room,
        BrainId host,
        string hostAccount,
        IReadOnlyDictionary<string, string>? observedHumans = null)
    {
        var merged = new Dictionary<string, CallRoomParticipant>(StringComparer.Ordinal);
        foreach (var attendee in room?.Attendees ?? [])
        {
            if (attendee.IsHuman && !string.IsNullOrWhiteSpace(attendee.Id))
            {
                merged[attendee.Id] = attendee;
            }
        }
        foreach (var active in room?.Participants ?? [])
        {
            if (active.IsHuman && !string.IsNullOrWhiteSpace(active.Id))
            {
                merged[active.Id] = active;
            }
        }
        if (observedHumans is not null)
        {
            foreach (var (id, displayName) in observedHumans)
            {
                if (!string.IsNullOrWhiteSpace(id) && !IsAgentIdentity(id) && !merged.ContainsKey(id))
                {
                    merged[id] = new CallRoomParticipant(id, string.IsNullOrWhiteSpace(displayName) ? id : displayName, IsHuman: true);
                }
            }
        }

        var participants = new List<CallRecordParticipantDto>(merged.Count + 1);
        foreach (var participant in merged.Values)
        {
            var registered = BrainId.IsValid(participant.Id);
            var role = string.Equals(participant.Id, host.Value, StringComparison.Ordinal)
                ? CallRecordParticipantDto.RoleHost
                : registered ? CallRecordParticipantDto.RoleParticipant : CallRecordParticipantDto.RoleGuest;
            participants.Add(new CallRecordParticipantDto(
                registered ? participant.Id : string.Empty,
                registered ? (string.Equals(participant.Id, host.Value, StringComparison.Ordinal) ? hostAccount : participant.Id) : null,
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
        private int _turnEpoch;

        public Task PublishStateAsync(string state, CancellationToken ct)
        {
            if (string.Equals(state, "speaking", StringComparison.Ordinal))
            {
                var epoch = Interlocked.Increment(ref _turnEpoch);
                return PublishJsonAsync(BuildStateEventJson(state, epoch), ct);
            }

            return PublishJsonAsync(CallDataChannelCodec.EncodeStateJson(state), ct);
        }

        public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeToolJson(callId, name, status, label), ct);

        public Task PublishErrorAsync(string message, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeErrorJson(message), ct);

        public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct)
            => PublishJsonAsync(CallDataChannelCodec.EncodeCapabilitiesJson(answer, captions, answerReason), ct);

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
        bool captionsOnly)
    {
        public string RoomId { get; } = roomId;
        public Room Room { get; } = room;
        public CancellationTokenSource Cts { get; } = cts;
        public bool CaptionsOnly { get; } = captionsOnly;
        public bool SuppressSummary { get; set; }
        public Task RunTask { get; set; } = Task.CompletedTask;
    }
}
