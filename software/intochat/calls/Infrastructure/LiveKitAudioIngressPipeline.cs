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

namespace IntoChat.Software.Calls.Infrastructure;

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
