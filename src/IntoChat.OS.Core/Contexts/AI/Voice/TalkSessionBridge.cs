using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Voice;

// Full-duplex realtime audio/event bridge between a TalkWebSocketTransport and an IRealtimeClientSession,
// backed by ConversationFloor so barge-in epochs, tool cancellation, and played-audio truncation stay consistent.
internal sealed partial class TalkSessionBridge(
    TalkWebSocketTransport transport,
    IRealtimeClientSession session,
    IConversation conversation,
    IIntoChatOSBrains brains,
    string brainId,
    TalkVoice talk,
    TimeProvider clock,
    ILogger logger,
    IReadOnlyList<AITool>? curatedTools = null,
    ILoggerFactory? loggerFactory = null,
    string? conversationId = null,
    Calls.Application.CallRecordRecorder? recordRecorder = null)
{
    private static readonly TimeSpan SilenceTimeout = TimeSpan.FromMinutes(2);

    private readonly ConversationFloor _floor = new(clock);
    private readonly TalkToolDispatcher _tools = TalkToolDispatcher.ForSession(transport, session, conversation, brains, brainId, logger, curatedTools, loggerFactory);
    private readonly TurnAccumulator _turnState = new();
    private readonly CallRecord _call = new();
    private readonly List<Calls.CallTranscriptLine> _transcriptLedger = [];
    private readonly Lock _ledgerGate = new();
    private DateTimeOffset _startedAt;

    internal CallRecord Call => _call;

    public async Task RunAsync(CancellationToken sessionLimitCt)
    {
        _call.Started = clock.GetTimestamp();
        _startedAt = clock.GetUtcNow();
        using var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(sessionLimitCt);
        var lastAudioTimestamp = clock.GetTimestamp();

        var inbound = PumpClientToSessionAsync(
            () => Volatile.Write(ref lastAudioTimestamp, clock.GetTimestamp()),
            () => Volatile.Read(ref lastAudioTimestamp),
            pumpCts);

        var outbound = PumpSessionToClientAsync(pumpCts);

        try
        {
            await Task.WhenAll(inbound, outbound).ConfigureAwait(false);
        }
        finally
        {
            await _tools.CancelAndDrainAsync().ConfigureAwait(false);
        }

        await transport.CloseSafelyAsync(WebSocketCloseStatus.NormalClosure, "Session ended.").ConfigureAwait(false);
        await PostSummaryAsync().ConfigureAwait(false);
    }

    private async Task PostSummaryAsync()
    {
        var elapsed = clock.GetElapsedTime(_call.Started);
        var callId = $"voice-call-{_call.Started}";
        try
        {
            var view = await conversation.Read().ConfigureAwait(false);
            var agent = view.Entries.OfType<Said>().LastOrDefault(static s => s.By is IntoChat.OS.Modules.Flutter.Conversations.Participant.Assistant)?.Sender?.DisplayName;
            var assistantName = string.IsNullOrWhiteSpace(agent) ? "Assistant" : agent;
            var endedAt = clock.GetUtcNow();
            var summary = _call.BuildSummary(
                roomId: callId,
                duration: elapsed,
                endedAt: endedAt,
                assistantName: assistantName);
            if (summary is not null)
            {
                await conversation.PostCallSummary(summary, callId).ConfigureAwait(false);
            }

            Calls.CallTranscriptLine[] lines;
            lock (_ledgerGate) { lines = [.. _transcriptLedger]; }
            if (recordRecorder is not null && lines.Length > 0 && !string.IsNullOrWhiteSpace(brainId))
            {
                var hostBrain = new DigitalBrain.BrainId(brainId);
                await recordRecorder.RecordAsync(
                    hostBrain,
                    callId,
                    conversationId ?? "main",
                    "voice",
                    _startedAt,
                    endedAt,
                    [new Calls.CallRecordParticipantDto(brainId, brainId, brainId, Calls.CallRecordParticipantDto.RoleHost)],
                    lines,
                    $"Voice call · {Math.Max(1, (int)Math.Round(elapsed.TotalSeconds))} s",
                    brainId,
                    CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_posting_the_voice_call_summary_into_(logger, error);
        }
    }

    private async Task PumpClientToSessionAsync(Action markAudio, Func<long> readLastAudio, CancellationTokenSource pumpCts)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (!pumpCts.IsCancellationRequested && transport.IsOpen)
            {
                var remainingSilence = SilenceTimeout - clock.GetElapsedTime(readLastAudio());
                if (remainingSilence <= TimeSpan.Zero)
                {
                    await pumpCts.CancelAsync().ConfigureAwait(false);
                    return;
                }

                using var silenceCts = CancellationTokenSource.CreateLinkedTokenSource(pumpCts.Token);
                silenceCts.CancelAfter(remainingSilence);

                var (messageType, payload) = await transport.ReceiveFrameAsync(buffer, silenceCts.Token).ConfigureAwait(false);
                if (messageType == WebSocketMessageType.Close)
                {
                    await pumpCts.CancelAsync().ConfigureAwait(false);
                    return;
                }

                if (messageType == WebSocketMessageType.Binary)
                {
                    if (payload.Length == 0) { continue; }
                    markAudio();
                    var pcm = talk.InputRate == TalkEndpoint.ClientInputRate
                        ? payload
                        : Pcm16.Resample(payload, TalkEndpoint.ClientInputRate, talk.InputRate);
                    await session.SendAsync(new InputAudioBufferAppendRealtimeClientMessage(new DataContent(pcm, "audio/pcm")), pumpCts.Token).ConfigureAwait(false);
                    continue;
                }

                if (messageType == WebSocketMessageType.Text && payload.Length > 0)
                {
                    TalkEvent? ev;
                    try { ev = JsonSerializer.Deserialize(payload, TalkJson.Default.TalkEvent); }
                    catch (JsonException) { continue; }

                    switch (ev)
                    {
                        case TalkEnd:
                            await pumpCts.CancelAsync().ConfigureAwait(false);
                            return;

                        case TalkInterrupt:
                            var transition = _floor.BargeIn();
                            _tools.CancelActive();
                            RecordInterruptedPartialReply(transition.TruncateAudioMs);
                            await RealtimeVoiceTurnEngine.SendCancelAndTruncateSafeAsync(
                                session,
                                transition.InterruptedItemId,
                                transition.TruncateAudioMs,
                                logger,
                                pumpCts.Token).ConfigureAwait(false);
                            await transport.SendEventAsync(new TalkCancel(), pumpCts.Token).ConfigureAwait(false);
                            await transport.SendEventAsync(new TalkState("listening"), pumpCts.Token).ConfigureAwait(false);
                            break;
                    }
                }
            }
        }
        catch (OperationCanceledException) { await pumpCts.CancelAsync().ConfigureAwait(false); }
        catch (WebSocketException error)
        {
            Warn_reading_client_WebSocket_frame_in_Ta(logger, error);
            await pumpCts.CancelAsync().ConfigureAwait(false);
        }
        catch (InvalidDataException error)
        {
            Warn_rejecting_oversized_client_frame_in_(logger, error);
            await pumpCts.CancelAsync().ConfigureAwait(false);
        }
    }

    private async Task PumpSessionToClientAsync(CancellationTokenSource pumpCts)
    {
        var turnCounter = 0;
        var pendingToolCalls = new List<FunctionCallContent>();
        try
        {
            await foreach (var message in session.GetStreamingResponseAsync(pumpCts.Token).ConfigureAwait(false))
            {
                if (RealtimeVoiceTurnEngine.IsBargeInSignal(message))
                {
                    var transition = _floor.BargeIn();
                    _tools.CancelActive();
                    RecordInterruptedPartialReply(transition.TruncateAudioMs);
                    pendingToolCalls.Clear();
                    await RealtimeVoiceTurnEngine.SendCancelAndTruncateSafeAsync(
                        session,
                        transition.InterruptedItemId,
                        transition.TruncateAudioMs,
                        logger,
                        pumpCts.Token).ConfigureAwait(false);
                    await transport.SendEventAsync(new TalkCancel(), pumpCts.Token).ConfigureAwait(false);
                    continue;
                }

                if (message.Type == VoiceRealtimeMessageTypes.ToolEvent && message.RawRepresentation is TalkTool toolEvent)
                {
                    await transport.SendEventAsync(toolEvent, pumpCts.Token).ConfigureAwait(false);
                    continue;
                }

                if (message is ErrorRealtimeServerMessage errorMessage)
                {
                    var text = errorMessage.Error?.Message;
                    await transport.SendEventAsync(new TalkError(string.IsNullOrWhiteSpace(text) ? "Voice session error." : text), pumpCts.Token).ConfigureAwait(false);
                    continue;
                }

                if (message is InputAudioTranscriptionRealtimeServerMessage transcription
                    && message.Type == RealtimeServerMessageType.InputAudioTranscriptionCompleted
                    && !string.IsNullOrWhiteSpace(transcription.Transcription))
                {
                    var heard = transcription.Transcription.Trim();
                    _turnState.SetHeard(heard);
                    _call.Heard(heard);
                    lock (_ledgerGate)
                    {
                        _transcriptLedger.Add(new Calls.CallTranscriptLine(
                            $"heard-{_transcriptLedger.Count + 1}",
                            brainId,
                            brainId,
                            heard,
                            clock.GetUtcNow(),
                            IsFinal: true));
                    }
                    _floor.BeginThinking();
                    await transport.SendEventAsync(new TalkHeard(heard), pumpCts.Token).ConfigureAwait(false);
                    await transport.SendEventAsync(new TalkState("thinking"), pumpCts.Token).ConfigureAwait(false);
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
                    await HandleOutputDeltaAsync(message.Type, output, pumpCts.Token).ConfigureAwait(false);
                    continue;
                }

                if (message.Type == RealtimeServerMessageType.ResponseDone)
                {
                    await HandleResponseDoneAsync(message as ResponseCreatedRealtimeServerMessage, pendingToolCalls, ++turnCounter, pumpCts.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            Warn_pumping_realtime_session_messages_to(logger, error);
            await transport.SendEventAsync(new TalkError(error.Message), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            await pumpCts.CancelAsync().ConfigureAwait(false);
        }
    }

    private void RecordInterruptedPartialReply(int playedAudioMs)
    {
        var (partial, totalMs) = _turnState.InterruptAndSnapshot();
        if (string.IsNullOrWhiteSpace(partial))
        {
            return;
        }

        var truncated = ConversationFloor.TruncateInterruptedTranscript(partial, playedAudioMs, totalMs);
        if (string.IsNullOrWhiteSpace(truncated))
        {
            return;
        }

        _call.Replied(truncated);
        lock (_ledgerGate)
        {
            _transcriptLedger.Add(new Calls.CallTranscriptLine(
                $"reply-interrupted-{_transcriptLedger.Count + 1}",
                Calls.ICallTranscript.AssistantSpeakerId,
                "Assistant",
                truncated,
                clock.GetUtcNow(),
                IsFinal: true));
        }
    }

    private async Task HandleOutputDeltaAsync(RealtimeServerMessageType type, OutputTextAudioRealtimeServerMessage output, CancellationToken ct)
    {
        var activeEpoch = _turnState.BindOrReadEpoch(_floor.CurrentEpoch);
        if (activeEpoch != _floor.CurrentEpoch)
        {
            return;
        }

        if (type == RealtimeServerMessageType.OutputAudioDelta && !string.IsNullOrWhiteSpace(output.Audio))
        {
            byte[] pcm;
            try { pcm = Convert.FromBase64String(output.Audio); }
            catch (FormatException error)
            {
                Warn_decoding_output_audio_delta_in_TalkS(logger, error);
                return;
            }

            if (pcm.Length > 0)
            {
                if (!_floor.TryAcceptOutboundAudio(activeEpoch, output.ItemId, pcm.Length, TalkEndpoint.ClientOutputRate, out var becameSpeaking))
                {
                    return;
                }

                _turnState.AddQueuedAudio(pcm.Length, TalkEndpoint.ClientOutputRate);
                if (becameSpeaking)
                {
                    await transport.SendEventAsync(new TalkState("speaking"), ct).ConfigureAwait(false);
                }

                await transport.SendBinaryAsync(pcm, ct).ConfigureAwait(false);
            }

            return;
        }

        if (type == RealtimeServerMessageType.OutputTextDelta && !string.IsNullOrEmpty(output.Text))
        {
            _turnState.AppendText(output.Text);
            await transport.SendEventAsync(new TalkReply(output.Text), ct).ConfigureAwait(false);
        }
        else if (type == RealtimeServerMessageType.OutputAudioTranscriptionDelta && !string.IsNullOrEmpty(output.Text) && _turnState.AppendTranscript(output.Text))
        {
            await transport.SendEventAsync(new TalkReply(output.Text), ct).ConfigureAwait(false);
        }
    }

    private async Task HandleResponseDoneAsync(
        ResponseCreatedRealtimeServerMessage? done,
        List<FunctionCallContent> pendingToolCalls,
        int turnCounter,
        CancellationToken ct)
    {
        if (done?.Status == RealtimeResponseStatus.Cancelled)
        {
            pendingToolCalls.Clear();
            _turnState.Reset();
            await transport.SendEventAsync(new TalkState("listening"), ct).ConfigureAwait(false);
            return;
        }

        var allCalls = new List<FunctionCallContent>(pendingToolCalls);
        pendingToolCalls.Clear();
        if (done?.Items is { Count: > 0 })
        {
            var seenIds = allCalls
                .Select(static c => c.CallId)
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var fc in done.Items
                .Where(static i => i.Contents is { Count: > 0 })
                .SelectMany(static i => i.Contents.OfType<FunctionCallContent>()))
            {
                if (string.IsNullOrWhiteSpace(fc.CallId) || seenIds.Add(fc.CallId))
                {
                    allCalls.Add(fc);
                }
            }
        }

        if (allCalls.Count > 0)
        {
            _floor.BeginThinking();
            _call.UsedTools(allCalls.Select(static c => c.Name));
            _tools.DispatchInBackground(allCalls.ToArray(), _turnState.PeekHeard, _turnState.MarkDelegatedToBrain, ct);
            return;
        }

        var (heard, reply, delegated, completedEpoch) = _turnState.Complete();
        _floor.CompleteTurn(completedEpoch);
        _call.Replied(reply);
        if (!string.IsNullOrWhiteSpace(reply))
        {
            lock (_ledgerGate)
            {
                _transcriptLedger.Add(new Calls.CallTranscriptLine(
                    $"reply-{turnCounter}",
                    Calls.ICallTranscript.AssistantSpeakerId,
                    "Assistant",
                    reply,
                    clock.GetUtcNow(),
                    IsFinal: true));
            }
        }
        if (!talk.RecordsItself
            && !delegated
            && !string.IsNullOrWhiteSpace(heard)
            && !string.IsNullOrWhiteSpace(reply)
            && talk.Model is { Value.Length: > 0 } model)
        {
            var responseId = !string.IsNullOrWhiteSpace(done?.ResponseId) ? done.ResponseId : $"voice-{turnCounter}";
            try
            {
                await conversation.Voiced(heard, reply, model, responseId).WaitAsync(ct).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_recording_cloud_voice_exchange_into_(logger, error);
                await transport.SendEventAsync(new TalkError("Could not save the spoken exchange."), ct).ConfigureAwait(false);
            }
        }

        await transport.SendEventAsync(new TalkState("listening"), ct).ConfigureAwait(false);
    }

    private sealed partial class TurnAccumulator
    {
        private readonly Lock _gate = new();
        private readonly StringBuilder _textReply = new();
        private readonly StringBuilder _transcriptReply = new();
        private string? _heard;
        private long _boundEpoch;
        private double _queuedAudioMs;
        private bool _delegatedToBrain;

        public void SetHeard(string heard)
        {
            lock (_gate)
            {
                ResetUnlocked();
                _heard = heard;
            }
        }

        public long BindOrReadEpoch(long floorEpoch)
        {
            lock (_gate)
            {
                if (_boundEpoch == 0)
                {
                    _boundEpoch = floorEpoch;
                }

                return _boundEpoch;
            }
        }

        public void AddQueuedAudio(int pcmByteCount, int sampleRate)
        {
            if (sampleRate <= 0 || pcmByteCount < 2) { return; }
            lock (_gate)
            {
                _queuedAudioMs += pcmByteCount / 2.0 * 1000.0 / sampleRate;
            }
        }

        public string? PeekHeard() { lock (_gate) { return _heard; } }
        public void MarkDelegatedToBrain() { lock (_gate) { _delegatedToBrain = true; } }
        public void AppendText(string delta) { lock (_gate) { _textReply.Append(delta); } }
        public void Reset() { lock (_gate) { ResetUnlocked(); } }

        public bool AppendTranscript(string delta)
        {
            lock (_gate)
            {
                _transcriptReply.Append(delta);
                return _textReply.Length == 0;
            }
        }

        public (string PartialReply, int TotalQueuedMs) InterruptAndSnapshot()
        {
            lock (_gate)
            {
                var partial = (_textReply.Length > 0 ? _textReply : _transcriptReply).ToString().Trim();
                var totalMs = (int)Math.Round(_queuedAudioMs);
                ResetUnlocked();
                return (partial, totalMs);
            }
        }

        public (string? Heard, string Reply, bool DelegatedToBrain, long Epoch) Complete()
        {
            lock (_gate)
            {
                var result = (
                    _heard,
                    (_textReply.Length > 0 ? _textReply : _transcriptReply).ToString().Trim(),
                    _delegatedToBrain,
                    _boundEpoch);
                ResetUnlocked();
                return result;
            }
        }

        private void ResetUnlocked()
        {
            _heard = null;
            _boundEpoch = 0;
            _queuedAudioMs = 0;
            _textReply.Clear();
            _transcriptReply.Clear();
            _delegatedToBrain = false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "posting the voice call summary into the conversation")]
    private static partial void Warn_posting_the_voice_call_summary_into_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "reading client WebSocket frame in TalkSessionBridge")]
    private static partial void Warn_reading_client_WebSocket_frame_in_Ta(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "rejecting oversized client frame in TalkSessionBridge")]
    private static partial void Warn_rejecting_oversized_client_frame_in_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "pumping realtime session messages to WebSocket client")]
    private static partial void Warn_pumping_realtime_session_messages_to(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "decoding output audio delta in TalkSessionBridge")]
    private static partial void Warn_decoding_output_audio_delta_in_TalkS(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "recording cloud voice exchange into conversation")]
    private static partial void Warn_recording_cloud_voice_exchange_into_(ILogger logger, Exception exception);
}
