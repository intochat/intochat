using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Brains;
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
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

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
    EdgeAuthority edge,
    TimeProvider clock,
    ILogger logger,
    IIdentityClient? identity,
    CallRecordRecorder? recordRecorder,
    NeuronSurface? surface,
    IVoiceActivityDetector? vad)
{
    private readonly ConcurrentBag<Task> _trackTasks = [];
    private LiveKitAudioBridge? _audioBridge;
    private LiveKitAudioEgressPipeline? _egress;
    private IRealtimeClient? _realtimeClient;
    private IRealtimeClientSession? _realtimeSession;
    private CascadedVoicePipeline? _cascadedPipeline;
    private Voice<ITextToSpeechClient>? _groupSpeak;
    private CascadedBrainResponder? _cascadedResponder;
    private TalkToolDispatcher? _tools;
    private RealtimeVoiceTurnEngine? _turnEngine;
    private IConversation? _conversation;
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

            var (convKey, parsedConv, convSlot) = ResolveConversation(conversationId);
            _conversation = convSlot;
            var talk = voicePreferences?.CaptionsOnly == true
                ? new TalkVoice(null, null, false, 24_000, "The assistant is not in this call.")
                : await voiceClients.Talk(hostBrain.Value, parsedConv, ct).ConfigureAwait(false);
            var locale = await VoiceLocalePolicy.ResolveForBrainAsync(neuronProxies, hostBrain, logger, ct).ConfigureAwait(false);
            var floor = new ConversationFloor(clock);
            _answerReason = talk.Unavailable;

            if (talk.IsReady) { await SetupVoiceAsync(convKey, convSlot, talk, locale, floor, ct).ConfigureAwait(false); }
            else { logger.LogInformation("LiveKit room {RoomId} runs captions only: {Reason}", roomId.Value, _answerReason ?? "no answering model is ready."); }

            await eventSink.PublishCapabilitiesAsync(tracker.Session.Answers, true, _answerReason, ct).ConfigureAwait(false);
            tracker.MarkCapabilitiesPublished(_answerReason);
            await RunTrackLoopAsync(talk, locale, floor, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { logger.LogDebug("Assistant LiveKit session cancelled for room {RoomId}.", roomId.Value); }
        catch (Exception ex) { logger.LogError(ex, "Assistant LiveKit session error in room {RoomId}.", roomId.Value); await eventSink.PublishErrorAsync(ex.Message, CancellationToken.None).ConfigureAwait(false); }
        finally { await CleanupAsync().ConfigureAwait(false); }
    }

    private (string ConvKey, ConversationId ParsedConv, IConversation Slot) ResolveConversation(string rawConvId)
    {
        var convKey = CallTargetResolver.NormalizeConversationKey(rawConvId, hostBrain.Value);
        var rawShort = convKey.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase) ? convKey["conversations/".Length..] : convKey;
        if (!ConversationId.TryParse(rawShort, out var parsedConv)) { _ = ConversationId.TryParse("main", out parsedConv); }
        return (convKey, parsedConv, neuronProxies.Get<IConversation>(new NeuronId(hostBrain, IConversation.Type, convKey)));
    }

    private async Task SetupVoiceAsync(
        string convKey, IConversation convSlot, TalkVoice talk, VoiceLocalePolicy locale, ConversationFloor floor, CancellationToken ct)
    {
        tracker.Session.Assistant = AssistantPresence.Answering;
        _answerReason = null;
        var rawVoice = !string.IsNullOrWhiteSpace(voicePreferences?.Voice)
            ? VoiceSettings.NormalizeVoicePersona(voicePreferences.Voice)
            : await VoiceSettings.ReadVoicePersonaAsync(neuronProxies, hostBrain, ct, logger).ConfigureAwait(false);
        _audioBridge = await LiveKitAudioBridge.CreateAndPublishAsync(
            active.Room, $"{host.AgentIdentity}-audio", InoLiveKitSessionHost.OutputSampleRate, clock, logger, ct: ct).ConfigureAwait(false);
        _egress = new LiveKitAudioEgressPipeline(_audioBridge, active.Room, host.EventTopic, logger);

        await AttachCascadedAsync(convSlot, talk, rawVoice, ct).ConfigureAwait(false);
        if (talk.Client is not null) { await AttachRealtimeAsync(convKey, convSlot, talk, rawVoice, locale, floor, ct).ConfigureAwait(false); }
    }

    private async Task AttachCascadedAsync(IConversation convSlot, TalkVoice talk, string? rawVoice, CancellationToken ct)
    {
        if (talk.Cascaded is { } cascaded)
        {
            _cascadedPipeline = cascaded;
            _cascadedResponder = new CascadedBrainResponder(
                host.AgentIdentity, host.AgentDisplayName, cascaded.OpenChatAsync, cascaded.Speak,
                _egress!, eventSink, transcripts, callRecord, clock, rawVoice, logger);
            return;
        }

        var speakVoice = await voiceClients.Speak(hostBrain.Value, ct).ConfigureAwait(false);
        if (speakVoice.Client is null) { return; }
        _groupSpeak = speakVoice;
        _cascadedResponder = new CascadedBrainResponder(
            host.AgentIdentity, host.AgentDisplayName,
            (onTool, _) => Task.FromResult<IChatClient>(new Conversations.ConversationChatClient(
                convSlot, brains.Open(hostBrain.Value),
                onTool is null ? null : (ev, token) => onTool(new TalkTool(ev.Id, ev.Name, ev.Status, ev.Label), token))),
            speakVoice.Client, _egress!, eventSink, transcripts, callRecord, clock, rawVoice, logger);
    }

    private async Task AttachRealtimeAsync(
        string convKey, IConversation convSlot, TalkVoice talk, string? rawVoice, VoiceLocalePolicy locale, ConversationFloor floor, CancellationToken ct)
    {
        _realtimeClient = talk.Client!;
        var resolvedVoice = ResolveProviderVoice(talk.Model, rawVoice);
        var curatedTools = await VoiceContextAssembler.BuildVoiceToolsAsync(neuronProxies, hostBrain, convKey, surface, edge, logger, ct).ConfigureAwait(false);
        var instructions = await VoiceContextAssembler.BuildInstructionsAsync(
            neuronProxies, hostBrain, convSlot, host.AgentDisplayName, tracker.Session.IsSoloOwnerCall, logger, ct, locale, edge).ConfigureAwait(false);
        var options = TalkEndpoint.BuildSessionOptions(talk, resolvedVoice, instructions, curatedTools, false, locale.IsoCode);
        _realtimeSession = await _realtimeClient.CreateSessionAsync(options, ct).ConfigureAwait(false);

        _tools = new TalkToolDispatcher(
            (ev, token) => LiveKitAudioEgressPipeline.ForwardTalkEventAsync(eventSink, ev, token),
            _realtimeSession,
            (req, token, onTool) => TalkToolDispatcher.ExecuteBrainTurnAsync(convSlot, brains, hostBrain.Value, req, token, onTool),
            logger,
            curatedTools: curatedTools.OfType<AIFunction>()
                .Where(static f => !string.Equals(f.Name, TalkToolDispatcher.BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(static f => f.Name, StringComparer.OrdinalIgnoreCase),
            allowPrivateOwnerTools: speakerId => CallTurnPolicy.MayUseOwnerTools(tracker.Session, speakerId));

        _turnEngine = new RealtimeVoiceTurnEngine(
            roomId, host.AgentIdentity, host.AgentDisplayName, convSlot, talk, _realtimeSession,
            _egress!, eventSink, transcripts, _tools, callRecord, clock, logger,
            () => Volatile.Read(ref _lastFinalUtterance), floor: floor);
    }

    private async Task RunTrackLoopAsync(TalkVoice talk, VoiceLocalePolicy locale, ConversationFloor floor, CancellationToken ct)
    {
        var ingress = new LiveKitAudioIngressPipeline(
            hostBrain, host.AgentIdentity.Replace("agent-", "", StringComparison.Ordinal), talk.InputRate, locale,
            tracker.Session, floor, callRecord, transcript, transcripts, eventSink, voiceClients, edge, clock, logger,
            text => Volatile.Write(ref _lastFinalUtterance, text),
            _audioBridge, _realtimeSession, _turnEngine, _cascadedResponder, _cascadedPipeline?.Vad ?? vad);

        void OnData(object? _, DataReceivedEventArgs ev) => LiveKitAudioEgressPipeline.HandleControlPacket(
            ev, host.ControlTopic, tracker.Session, floor, _cascadedResponder, _turnEngine, _egress ?? (ICallAudioOutput)_audioBridge!, _tools, _realtimeSession, eventSink, logger, ct);
        void OnSubscribed(object? _, TrackSubscribedEventArgs ev) => AttachTrack(ev.Track, ev.Participant, ingress, ct);

        active.Room.DataReceived += OnData;
        active.Room.TrackSubscribed += OnSubscribed;
        try
        {
            AttachExistingTracks(ingress, ct);
            await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
            if (_turnEngine is not null && _realtimeSession is not null && tracker.Session.IsSoloOwnerCall && !talk.RecordsItself)
            {
                _ = VoiceSessionTurnCoordinator.SendUserPromptAndCreateResponseSafeAsync(_realtimeSession, locale.BuildInitialGreetingPrompt(), logger, ct);
            }

            if (_turnEngine is not null) { await _turnEngine.RunAsync(ct).ConfigureAwait(false); }
            else { await Task.WhenAny(tracker.DisconnectedTask, Task.Delay(Timeout.InfiniteTimeSpan, clock, ct)).ConfigureAwait(false); }
        }
        finally
        {
            active.Room.DataReceived -= OnData;
            active.Room.TrackSubscribed -= OnSubscribed;
            if (_tools is not null) { await _tools.CancelAndDrainAsync().ConfigureAwait(false); }
        }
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
        catch (Exception ex) { logger.LogDebug(ex, "Track pump drain notice for room {RoomId}.", roomId.Value); }

        if (_conversation is not null && !active.SuppressSummary)
        {
            using var scope = edge.Enter(_sessionCaller ?? edge.Module(AIModule.ModuleName, hostBrain));
            var hostAccount = _sessionCaller?.For?.Account ?? hostBrain.Value;
            await CallSummaryRecorder.PostLiveKitSummaryAsync(
                _conversation, hostBrain, roomId, conversationId, videoEnabled, host.AgentDisplayName,
                callRecord, transcript, neuronProxies, hostAccount, tracker.ObservedHumans, clock, recordRecorder, logger).ConfigureAwait(false);
        }

        await DisposeResourcesAsync().ConfigureAwait(false);
        await host.DisconnectAndDisposeRoomAsync(active.Room).ConfigureAwait(false);
        host.RemoveIfActive(roomId.Value, active);
        active.Cts.Dispose();
    }

    private async Task DisposeResourcesAsync()
    {
        if (_cascadedResponder is not null)
        {
            try { await _cascadedResponder.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { logger.LogDebug(ex, "Error disposing cascaded responder for room {RoomId}.", roomId.Value); }
        }
        _cascadedPipeline?.Dispose();
        _groupSpeak?.Client?.Dispose();
        if (_realtimeSession is not null)
        {
            try { await _realtimeSession.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { logger.LogDebug(ex, "Error disposing realtime session for room {RoomId}.", roomId.Value); }
        }
        _realtimeClient?.Dispose();
        if (_egress is not null) { await _egress.DisposeAsync().ConfigureAwait(false); }
        else { _audioBridge?.Dispose(); }
    }

    private static string? ResolveProviderVoice(ModelId? model, string? rawVoice)
    {
        var card = model is { Value.Length: > 0 } ? KnownModels.Find(model.Value.Value) : null;
        return card?.Provider == AiProvider.Google ? rawVoice : VoiceSettings.ResolveOpenAiRealtimeVoice(rawVoice);
    }
}
