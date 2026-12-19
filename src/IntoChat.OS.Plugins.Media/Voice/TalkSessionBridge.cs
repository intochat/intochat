using IntoChat.OS.Host.Brains;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Voice;

internal sealed partial class TalkSessionBridge : RealtimeWebSocketSessionBase
{
    private readonly IRealtimeClientSession _session;
    private readonly IConversation _conversation;
    private readonly string _brainId;
    private readonly TalkVoice _talk;
    private readonly string? _conversationId;
    private readonly CallRecordRecorder? _recordRecorder;
    private readonly TalkToolDispatcher _tools;
    private readonly CallRecord _call = new();
    private readonly List<CallTranscriptLine> _transcriptLedger = [];
    private readonly Lock _ledgerGate = new();
    private readonly VoiceSessionTurnCoordinator _coordinator;
    private DateTimeOffset _startedAt;

    public TalkSessionBridge(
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
        CallRecordRecorder? recordRecorder = null)
        : base(transport, clock, logger)
    {
        _session = session;
        _conversation = conversation;
        _brainId = brainId;
        _talk = talk;
        _conversationId = conversationId;
        _recordRecorder = recordRecorder;
        _tools = TalkToolDispatcher.ForSession(transport, session, conversation, brains, brainId, logger, curatedTools, loggerFactory);
        _coordinator = new VoiceSessionTurnCoordinator(
            session, conversation, talk,
            new WsAudioOutput(transport), new WsEventSink(transport),
            _tools, _call, clock, logger,
            outputSampleRate: TalkEndpoint.ClientOutputRate,
            turnIdPrefix: "voice",
            onAssistantTextAsync: HandleAssistantTextAsync,
            onInputTranscriptionAsync: HandleInputTranscriptionAsync,
            onInterruptedAsync: ct => transport.SendEventAsync(new TalkCancel(), ct));
    }

    internal CallRecord Call => _call;

    public async Task RunAsync(CancellationToken sessionLimitCt)
    {
        _call.Started = Clock.GetTimestamp();
        _startedAt = Clock.GetUtcNow();
        using var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(sessionLimitCt);

        var inbound = RunClientReceiveLoopAsync(ForwardAudioAsync, _coordinator.InterruptAndNotifyAsync, pumpCts);
        var outbound = PumpSessionAsync(pumpCts);

        try { await Task.WhenAll(inbound, outbound).ConfigureAwait(false); }
        finally { await _tools.CancelAndDrainAsync().ConfigureAwait(false); }

        await CloseTransportSafelyAsync().ConfigureAwait(false);
        CallTranscriptLine[] lines;
        lock (_ledgerGate) { lines = [.. _transcriptLedger]; }
        await CallSummaryRecorder.PostVoiceSessionSummaryAsync(
            _conversation, _call, lines, _brainId, _conversationId ?? "main", _startedAt, Clock, _recordRecorder, Logger).ConfigureAwait(false);
    }

    private Task ForwardAudioAsync(byte[] payload, CancellationToken ct)
    {
        var pcm = _talk.InputRate == TalkEndpoint.ClientInputRate
            ? payload
            : Pcm16.Resample(payload, TalkEndpoint.ClientInputRate, _talk.InputRate);
        return _session.SendAsync(new InputAudioBufferAppendRealtimeClientMessage(new DataContent(pcm, "audio/pcm")), ct);
    }

    private async Task PumpSessionAsync(CancellationTokenSource pumpCts)
    {
        try { await _coordinator.RunAsync(pumpCts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            WarnPumpFailed(Logger, error);
            await Transport.SendEventAsync(new TalkError(error.Message), CancellationToken.None).ConfigureAwait(false);
        }
        finally { await pumpCts.CancelAsync().ConfigureAwait(false); }
    }

    private Task HandleInputTranscriptionAsync(string heard, CancellationToken ct)
    {
        _coordinator.NoteHeardText(heard, resetReply: true);
        _call.Heard(heard);
        lock (_ledgerGate)
        {
            _transcriptLedger.Add(new CallTranscriptLine($"heard-{_transcriptLedger.Count + 1}", _brainId, _brainId, heard, Clock.GetUtcNow(), IsFinal: true));
        }

        return SendHeardAndThinkingAsync(heard, ct);
    }

    private async Task SendHeardAndThinkingAsync(string heard, CancellationToken ct)
    {
        await Transport.SendEventAsync(new TalkHeard(heard), ct).ConfigureAwait(false);
        await Transport.SendEventAsync(new TalkState("thinking"), ct).ConfigureAwait(false);
    }

    private Task HandleAssistantTextAsync(string turnId, string text, bool isFinal, CancellationToken ct)
    {
        if (!isFinal) { return Transport.SendEventAsync(new TalkReply(text), ct); }
        lock (_ledgerGate)
        {
            _transcriptLedger.Add(new CallTranscriptLine(turnId, ICallTranscript.AssistantSpeakerId, "Assistant", text, Clock.GetUtcNow(), IsFinal: true));
        }
        return Task.CompletedTask;
    }

    private sealed class WsAudioOutput(TalkWebSocketTransport transport) : ICallAudioOutput
    {
        public Task PublishPcmAsync(byte[] pcm16, CancellationToken ct) => transport.SendBinaryAsync(pcm16, ct);
        public void ClearQueue() { }
    }

    private sealed class WsEventSink(TalkWebSocketTransport transport) : ICallEventSink
    {
        public Task PublishStateAsync(string state, CancellationToken ct) => transport.SendEventAsync(new TalkState(state), ct);
        public Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct) => transport.SendEventAsync(new TalkTool(callId, name, status, label), ct);
        public Task PublishErrorAsync(string message, CancellationToken ct) => transport.SendEventAsync(new TalkError(message), ct);
        public Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct) => Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "pumping realtime session messages to WebSocket client")]
    private static partial void WarnPumpFailed(ILogger logger, Exception exception);
}
