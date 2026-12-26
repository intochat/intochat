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

namespace IntoChat.Software.Calls.Infrastructure;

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
                callRecord, transcript, neuronProxies, hostAccount, tracker.ObservedHumans, clock, recordRecorder, logger).ConfigureAwait(false);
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
