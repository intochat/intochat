using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using DigitalBrain;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.Devices.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Voice;

/// <summary>
/// Direct cascaded voice WebSocket bridge (<c>VAD -&gt; Hear STT -&gt; CascadedBrainResponder -&gt; WebSocket PCM</c>)
/// for <c>/ai/talk</c> when no native S2S <see cref="IRealtimeClient"/> is bound.
/// Replaces <c>LocalTalk</c> + <c>LocalTalkSession</c> without wrapping STT/LLM/TTS inside a fake <c>IRealtimeClient</c>.
/// </summary>
internal sealed partial class CascadedTalkWebSocketBridge(
    TalkWebSocketTransport transport,
    ISpeechToTextClient hear,
    ITextToSpeechClient speak,
    IVoiceActivityDetector vad,
    Func<Func<TalkTool, CancellationToken, Task>, CancellationToken, Task<IChatClient>> openChatAsync,
    IConversation conversation,
    BrainId hostBrain,
    string conversationId,
    string? voicePersona,
    TimeProvider clock,
    ILogger logger,
    CallRecordRecorder? recordRecorder = null,
    VoiceLocalePolicy? locale = null)
{
    private const int InputSampleRate = TalkEndpoint.ClientInputRate;
    private static readonly TimeSpan SilenceTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan BargeInDuration = TimeSpan.FromMilliseconds(120);
    private readonly VoiceLocalePolicy _locale = locale ?? VoiceLocalePolicy.DefaultEnglish;

    public async Task RunAsync(CancellationToken sessionLimitCt)
    {
        var callRecord = new CallRecord { Started = clock.GetTimestamp() };
        var startedAt = clock.GetUtcNow();
        var ledger = new List<IntoChat.OS.Modules.AI.Calls.CallTranscriptLine>();
        var ledgerGate = new Lock();

        using var activity = vad.Open(InputSampleRate);
        var audioOut = new WebSocketAudioOutput(transport);
        var eventSink = new WebSocketEventSink(transport);
        var transcriptWriter = new WebSocketTranscriptWriter(transport, ledger, ledgerGate);

        await using var responder = new CascadedBrainResponder(
            agentIdentity: "assistant",
            agentDisplayName: "Ino",
            openChatAsync: openChatAsync,
            speak: speak,
            audioOutput: audioOut,
            eventSink: eventSink,
            transcripts: transcriptWriter,
            callRecord: callRecord,
            clock: clock,
            voiceId: voicePersona,
            logger: logger);

        using var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(sessionLimitCt);
        var lastAudioTimestamp = clock.GetTimestamp();
        var buffer = new byte[16 * 1024];
        var turnSeq = 0;

        // Move STT + responder dispatch off the WebSocket receive loop so TalkInterrupt
        // frames and VAD barge-in are processed immediately without waiting behind STT.
        var sttChannel = Channel.CreateBounded<(ReadOnlyMemory<byte> Segment, int TurnSeq)>(
            new BoundedChannelOptions(8)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.DropOldest,
            });

        var sttWorkerTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var (segment, seq) in sttChannel.Reader.ReadAllAsync(pumpCts.Token).ConfigureAwait(false))
                {
                    await TranscribeAndRespondAsync(segment, seq, responder, callRecord, ledger, ledgerGate, pumpCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (pumpCts.IsCancellationRequested)
            {
            }
        }, CancellationToken.None);

        try
        {
            while (!pumpCts.IsCancellationRequested && transport.IsOpen)
            {
                var remainingSilence = SilenceTimeout - clock.GetElapsedTime(Volatile.Read(ref lastAudioTimestamp));
                if (remainingSilence <= TimeSpan.Zero)
                {
                    break;
                }

                using var silenceCts = CancellationTokenSource.CreateLinkedTokenSource(pumpCts.Token);
                silenceCts.CancelAfter(remainingSilence);

                var (messageType, payload) = await transport.ReceiveFrameAsync(buffer, silenceCts.Token).ConfigureAwait(false);
                if (messageType == WebSocketMessageType.Close)
                {
                    break;
                }

                if (messageType == WebSocketMessageType.Binary)
                {
                    if (payload.Length == 0) { continue; }
                    Volatile.Write(ref lastAudioTimestamp, clock.GetTimestamp());

                    var va = activity.Push(payload);
                    if (va.Speaking && va.SpeakingFor >= BargeInDuration && responder.IsSpeaking)
                    {
                        responder.Interrupt();
                        await transport.SendEventAsync(new TalkCancel(), pumpCts.Token).ConfigureAwait(false);
                    }

                    if (va.Ended is { Length: > 0 })
                    {
                        foreach (var segment in va.Ended)
                        {
                            if (segment.IsEmpty) { continue; }
                            sttChannel.Writer.TryWrite((segment, ++turnSeq));
                        }
                    }
                    continue;
                }

                if (messageType == WebSocketMessageType.Text && payload.Length > 0)
                {
                    TalkEvent? ev;
                    try { ev = JsonSerializer.Deserialize(payload, TalkJson.Default.TalkEvent); }
                    catch (JsonException) { continue; }

                    if (ev is TalkEnd)
                    {
                        break;
                    }

                    if (ev is TalkInterrupt)
                    {
                        responder.Interrupt();
                        await transport.SendEventAsync(new TalkCancel(), pumpCts.Token).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException ex)
        {
            Warn_reading_client_WebSocket_frame_in_Ca(logger, ex);
        }
        catch (InvalidDataException ex)
        {
            Warn_rejecting_oversized_client_frame_in_(logger, ex);
        }
        finally
        {
            sttChannel.Writer.TryComplete();
            await pumpCts.CancelAsync().ConfigureAwait(false);
            try { await sttWorkerTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        await transport.CloseSafelyAsync(WebSocketCloseStatus.NormalClosure, "Session ended.").ConfigureAwait(false);
        await FinalizeSessionAsync(callRecord, startedAt, ledger, ledgerGate).ConfigureAwait(false);
    }

    private async Task TranscribeAndRespondAsync(
        ReadOnlyMemory<byte> pcmSegment,
        int turnSeq,
        CascadedBrainResponder responder,
        CallRecord callRecord,
        List<IntoChat.OS.Modules.AI.Calls.CallTranscriptLine> ledger,
        Lock ledgerGate,
        CancellationToken ct)
    {
        string? heard;
        try
        {
            using var wavStream = new MemoryStream(Pcm16.Wav(pcmSegment.Span, InputSampleRate), writable: false);
            var sttOptions = new SpeechToTextOptions { SpeechLanguage = _locale.IsoCode };
            var speech = await hear.GetTextAsync(wavStream, sttOptions, ct).ConfigureAwait(false);
            heard = speech.Text?.Trim();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Warn_transcribing_audio_segment_in_Cascad(logger, ex);
            await transport.SendEventAsync(new TalkError(ex.Message), ct).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(heard))
        {
            return;
        }

        callRecord.Heard(heard);
        lock (ledgerGate)
        {
            ledger.Add(new IntoChat.OS.Modules.AI.Calls.CallTranscriptLine(
                $"talk-u-{turnSeq}",
                hostBrain.Value,
                hostBrain.Value,
                heard,
                clock.GetUtcNow(),
                IsFinal: true));
        }

        await transport.SendEventAsync(new TalkHeard(heard), ct).ConfigureAwait(false);
        responder.EnqueuePrompt(heard, ct);
    }

    private async Task FinalizeSessionAsync(
        CallRecord callRecord,
        DateTimeOffset startedAt,
        List<IntoChat.OS.Modules.AI.Calls.CallTranscriptLine> ledger,
        Lock ledgerGate)
    {
        var elapsed = clock.GetElapsedTime(callRecord.Started);
        var endedAt = clock.GetUtcNow();
        var callId = $"voice-call-{callRecord.Started}";

        IntoChat.OS.Modules.AI.Calls.CallTranscriptLine[] lines;
        lock (ledgerGate) { lines = [.. ledger]; }

        try
        {
            var view = await conversation.Read().ConfigureAwait(false);
            var agent = view.Entries.OfType<Said>().LastOrDefault(static s => s.By is IntoChat.OS.Modules.Flutter.Conversations.Participant.Assistant)?.Sender?.DisplayName;
            var assistantName = string.IsNullOrWhiteSpace(agent) ? "Assistant" : agent;
            var summary = callRecord.BuildSummary(callId, elapsed, endedAt, assistantName);
            if (summary is not null)
            {
                await conversation.PostCallSummary(summary, callId).ConfigureAwait(false);
            }

            if (recordRecorder is not null && lines.Length > 0)
            {
                await recordRecorder.RecordAsync(
                    hostBrain,
                    callId,
                    conversationId,
                    "voice",
                    startedAt,
                    endedAt,
                    [new CallRecordParticipantDto(hostBrain.Value, hostBrain.Value, hostBrain.Value, CallRecordParticipantDto.RoleHost)],
                    lines,
                    $"Voice call · {Math.Max(1, (int)Math.Round(elapsed.TotalSeconds))} s",
                    hostBrain.Value,
                    CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_finalizing_cascaded_voice_session(logger, ex);
        }
    }

    private sealed partial class WebSocketAudioOutput(TalkWebSocketTransport transport) : ICallAudioOutput
    {
        public Task PublishPcmAsync(byte[] pcm16, CancellationToken ct)
            => pcm16.Length > 0 ? transport.SendBinaryAsync(pcm16, ct) : Task.CompletedTask;

        public void ClearQueue() { }
    }

    private sealed partial class WebSocketEventSink(TalkWebSocketTransport transport) : ICallEventSink
    {
        public Task PublishStateAsync(string state, CancellationToken ct)
            => transport.SendEventAsync(new TalkState(state), ct);

        public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct)
            => transport.SendEventAsync(new TalkTool(callId, name, status, label), ct);

        public Task PublishErrorAsync(string message, CancellationToken ct)
            => transport.SendEventAsync(new TalkError(message), ct);

        public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct)
            => Task.CompletedTask;
    }

    private sealed partial class WebSocketTranscriptWriter(
        TalkWebSocketTransport transport,
        List<IntoChat.OS.Modules.AI.Calls.CallTranscriptLine> ledger,
        Lock ledgerGate) : ICallTranscriptWriter
    {
        private readonly Dictionary<string, int> _emittedLengthByTurn = new(StringComparer.Ordinal);

        public async Task WriteAsync(TranscriptSegment segment, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(segment.Text)) { return; }

            int prevLen;
            lock (ledgerGate)
            {
                _emittedLengthByTurn.TryGetValue(segment.SegmentId, out prevLen);
                if (segment.Text.Length > prevLen)
                {
                    _emittedLengthByTurn[segment.SegmentId] = segment.Text.Length;
                }

                if (segment.IsFinal)
                {
                    _emittedLengthByTurn.Remove(segment.SegmentId);
                    ledger.Add(new IntoChat.OS.Modules.AI.Calls.CallTranscriptLine(
                        segment.SegmentId,
                        segment.SpeakerId,
                        segment.SpeakerName,
                        segment.Text,
                        segment.At,
                        IsFinal: true));
                }
            }

            if (segment.Text.Length > prevLen)
            {
                var delta = segment.Text[prevLen..];
                await transport.SendEventAsync(new TalkReply(delta), ct).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading client WebSocket frame in CascadedTalkWebSocketBridge")]
    private static partial void Warn_reading_client_WebSocket_frame_in_Ca(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "rejecting oversized client frame in CascadedTalkWebSocketBridge")]
    private static partial void Warn_rejecting_oversized_client_frame_in_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "transcribing audio segment in CascadedTalkWebSocketBridge")]
    private static partial void Warn_transcribing_audio_segment_in_Cascad(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "finalizing cascaded voice session")]
    private static partial void Warn_finalizing_cascaded_voice_session(ILogger logger, Exception exception);
}
