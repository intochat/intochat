using System.Threading.Channels;
using IntoChat.Modules.AI.Calls.Application;
using IntoChat.Modules.AI.Calls.Domain;
using IntoChat.Modules.AI.Calls.Infrastructure;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.Devices.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Voice;

internal sealed partial class CascadedTalkWebSocketBridge(
    TalkWebSocketTransport transport,
    ISpeechToTextClient hear,
    ITextToSpeechClient speak,
    IVoiceActivityDetector vad,
    Func<Func<TalkTool, CancellationToken, Task>, CancellationToken, Task<IChatClient>> openChatAsync,
    ChatThreadHandle conversation,
    BrainId hostBrain,
    string conversationId,
    string? voicePersona,
    TimeProvider clock,
    ILogger logger,
    CallRecordRecorder? recordRecorder = null,
    VoiceLocalePolicy? locale = null) : RealtimeWebSocketSessionBase(transport, clock, logger)
{
    private const int InputSampleRate = TalkEndpoint.ClientInputRate;
    private static readonly TimeSpan BargeInDuration = TimeSpan.FromMilliseconds(120);
    private readonly VoiceLocalePolicy _locale = locale ?? VoiceLocalePolicy.DefaultEnglish;
    private int _turnSeq;

    public async Task RunAsync(CancellationToken sessionLimitCt)
    {
        var callRecord = new CallRecord { Started = Clock.GetTimestamp() };
        var startedAt = Clock.GetUtcNow();
        var ledger = new List<CallTranscriptLine>();
        var ledgerGate = new Lock();
        using var activity = vad.Open(InputSampleRate);
        await using var responder = CreateResponder(callRecord, ledger, ledgerGate);
        using var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(sessionLimitCt);
        var sttChannel = Channel.CreateBounded<(ReadOnlyMemory<byte> Segment, int TurnSeq)>(
            new BoundedChannelOptions(8) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.DropOldest });
        var sttWorker = RunSttWorkerAsync(sttChannel.Reader, responder, callRecord, ledger, ledgerGate, pumpCts.Token);
        try
        {
            await RunClientReceiveLoopAsync(
                (payload, ct) => HandleAudioFrameAsync(payload, activity, responder, sttChannel.Writer, ct),
                ct => InterruptResponderAsync(responder, ct), pumpCts).ConfigureAwait(false);
        }
        finally
        {
            sttChannel.Writer.TryComplete();
            await pumpCts.CancelAsync().ConfigureAwait(false);
            try { await sttWorker.ConfigureAwait(false); } catch (OperationCanceledException ex) { _ = ex; }
        }
        await CloseTransportSafelyAsync().ConfigureAwait(false);
        CallTranscriptLine[] lines;
        lock (ledgerGate) { lines = [.. ledger]; }
        await CallSummaryRecorder.PostVoiceSessionSummaryAsync(
            conversation, callRecord, lines, hostBrain.Value, conversationId, startedAt, Clock, recordRecorder, Logger).ConfigureAwait(false);
    }

    private CascadedBrainResponder CreateResponder(CallRecord callRecord, List<CallTranscriptLine> ledger, Lock ledgerGate)
        => new(
            "assistant", "Ino", openChatAsync, speak,
            new WebSocketAudioOutput(Transport), new WebSocketEventSink(Transport),
            new WebSocketTranscriptWriter(Transport, ledger, ledgerGate),
            callRecord, Clock, voicePersona, Logger);

    private async Task HandleAudioFrameAsync(
        byte[] payload, IVoiceActivity activity, CascadedBrainResponder responder,
        ChannelWriter<(ReadOnlyMemory<byte>, int)> sttWriter, CancellationToken ct)
    {
        var va = activity.Push(payload);
        if (va.Speaking && va.SpeakingFor >= BargeInDuration && responder.IsSpeaking)
        {
            await InterruptResponderAsync(responder, ct).ConfigureAwait(false);
        }

        if (va.Ended is { Length: > 0 })
        {
            foreach (var segment in va.Ended)
            {
                if (!segment.IsEmpty) { sttWriter.TryWrite((segment, ++_turnSeq)); }
            }
        }
    }

    private Task InterruptResponderAsync(CascadedBrainResponder responder, CancellationToken ct)
    {
        responder.Interrupt();
        return Transport.SendEventAsync(new TalkCancel(), ct);
    }

    private async Task RunSttWorkerAsync(
        ChannelReader<(ReadOnlyMemory<byte> Segment, int TurnSeq)> reader,
        CascadedBrainResponder responder, CallRecord callRecord, List<CallTranscriptLine> ledger, Lock ledgerGate, CancellationToken ct)
    {
        try
        {
            await foreach (var (segment, seq) in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await TranscribeAndRespondAsync(segment, seq, responder, callRecord, ledger, ledgerGate, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
    }

    private async Task TranscribeAndRespondAsync(
        ReadOnlyMemory<byte> pcmSegment, int turnSeq, CascadedBrainResponder responder,
        CallRecord callRecord, List<CallTranscriptLine> ledger, Lock ledgerGate, CancellationToken ct)
    {
        string? heard;
        try
        {
            using var wavStream = new MemoryStream(Pcm16.Wav(pcmSegment.Span, InputSampleRate), writable: false);
            var speech = await hear.GetTextAsync(wavStream, new SpeechToTextOptions { SpeechLanguage = _locale.IsoCode }, ct).ConfigureAwait(false);
            heard = speech.Text?.Trim();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException or System.ClientModel.ClientResultException) { WarnTranscribing(Logger, ex); await Transport.SendEventAsync(new TalkError(ex.Message), ct).ConfigureAwait(false); return; }

        if (string.IsNullOrWhiteSpace(heard)) { return; }
        callRecord.Heard(heard);
        lock (ledgerGate)
        {
            ledger.Add(new CallTranscriptLine($"talk-u-{turnSeq}", hostBrain.Value, hostBrain.Value, heard, Clock.GetUtcNow(), IsFinal: true));
        }
        await Transport.SendEventAsync(new TalkHeard(heard), ct).ConfigureAwait(false);
        responder.EnqueuePrompt(heard, ct);
    }

    private sealed class WebSocketAudioOutput(TalkWebSocketTransport transport) : ICallAudioOutput
    {
        public Task PublishPcmAsync(byte[] pcm16, CancellationToken ct) => pcm16.Length > 0 ? transport.SendBinaryAsync(pcm16, ct) : Task.CompletedTask;
        public void ClearQueue() { }
    }

    private sealed class WebSocketEventSink(TalkWebSocketTransport transport) : ICallEventSink
    {
        public Task PublishStateAsync(string state, CancellationToken ct) => transport.SendEventAsync(new TalkState(state), ct);
        public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct) => transport.SendEventAsync(new TalkTool(callId, name, status, label), ct);
        public Task PublishErrorAsync(string message, CancellationToken ct) => transport.SendEventAsync(new TalkError(message), ct);
        public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class WebSocketTranscriptWriter(TalkWebSocketTransport transport, List<CallTranscriptLine> ledger, Lock ledgerGate) : ICallTranscriptWriter
    {
        private readonly Dictionary<string, int> _emittedLengthByTurn = new(StringComparer.Ordinal);

        public async Task WriteAsync(Calls.Domain.TranscriptSegment segment, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(segment.Text)) { return; }
            int prevLen;
            lock (ledgerGate)
            {
                _emittedLengthByTurn.TryGetValue(segment.SegmentId, out prevLen);
                if (segment.Text.Length > prevLen) { _emittedLengthByTurn[segment.SegmentId] = segment.Text.Length; }
                if (segment.IsFinal)
                {
                    _emittedLengthByTurn.Remove(segment.SegmentId);
                    ledger.Add(new CallTranscriptLine(segment.SegmentId, segment.SpeakerId, segment.SpeakerName, segment.Text, segment.At, IsFinal: true));
                }
            }

            if (segment.Text.Length > prevLen) { await transport.SendEventAsync(new TalkReply(segment.Text[prevLen..]), ct).ConfigureAwait(false); }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "transcribing audio segment in CascadedTalkWebSocketBridge")]
    private static partial void WarnTranscribing(ILogger logger, Exception exception);
}
