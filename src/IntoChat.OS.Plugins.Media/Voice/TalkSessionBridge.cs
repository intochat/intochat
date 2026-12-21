using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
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
        TalkWebSocketTransport transport, IRealtimeClientSession session, IConversation conversation,
        IIntoChatOSBrains brains, string brainId, TalkVoice talk, TimeProvider clock, ILogger logger,
        IReadOnlyList<AITool>? curatedTools = null, ILoggerFactory? loggerFactory = null,
        string? conversationId = null, CallRecordRecorder? recordRecorder = null,
        IBrainCapabilityPolicy? capabilityPolicy = null, Caller? caller = null)
        : base(transport, clock, logger)
    {
        _session = session;
        _conversation = conversation;
        _brainId = brainId;
        _talk = talk;
        _conversationId = conversationId;
        _recordRecorder = recordRecorder;
        _tools = TalkToolDispatcher.ForSession(transport, session, conversation, brains, brainId, logger, curatedTools, loggerFactory, capabilityPolicy, caller);
        _coordinator = new VoiceSessionTurnCoordinator(
            session, conversation, talk, new WsAudioOutput(transport), new WsEventSink(transport), _tools, _call, clock, logger,
            outputSampleRate: TalkEndpoint.ClientOutputRate, turnIdPrefix: "voice",
            onAssistantTextAsync: HandleAssistantTextAsync, onInputTranscriptionAsync: HandleInputTranscriptionAsync,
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

    internal static string BuildCloudSetupFrameJson(string? instructions, IReadOnlyList<AITool>? curatedTools)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "setup");
            writer.WriteString("instructions", instructions ?? string.Empty);
            writer.WriteStartArray("tools");
            WriteToolDecl(writer, TalkToolDispatcher.BrainTurnToolName, "Execute local OS turn inside local brain policy");
            foreach (var fn in (curatedTools ?? []).OfType<AIFunctionDeclaration>().Where(static f => !string.Equals(f.Name, TalkToolDispatcher.BrainTurnToolName, StringComparison.OrdinalIgnoreCase)))
            {
                WriteToolDecl(writer, fn.Name, fn.Description ?? string.Empty);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteToolDecl(Utf8JsonWriter writer, string name, string description)
    {
        writer.WriteStartObject();
        writer.WriteString("name", name);
        writer.WriteString("description", description);
        writer.WriteEndObject();
    }

    internal static async Task<(bool Allowed, string? DenialReason)> EnforceLocalToolPolicyAsync(
        IBrainCapabilityPolicy? capabilityPolicy, BrainId brainId, Caller? caller, string toolName, bool requiresPersonWrite, CancellationToken ct)
    {
        if (requiresPersonWrite && (caller is null || !caller.IsPersonInPerson(brainId)))
        {
            return (false, "Denied locally: WritePlan.RequiresPerson requires an active person in brain.");
        }
        if (capabilityPolicy is not null)
        {
            var decision = await capabilityPolicy.EvaluateAsync(brainId.Value, BrainCapability.AssistantTurn, toolName, ct).ConfigureAwait(false);
            if (!decision.Allowed) { return (false, $"Denied locally: {decision.Code} {decision.Message}".Trim()); }
        }
        return (true, null);
    }

    private Task ForwardAudioAsync(byte[] payload, CancellationToken ct)
    {
        var pcm = _talk.InputRate == TalkEndpoint.ClientInputRate ? payload : Pcm16.Resample(payload, TalkEndpoint.ClientInputRate, _talk.InputRate);
        return _session.SendAsync(new InputAudioBufferAppendRealtimeClientMessage(new DataContent(pcm, "audio/pcm")), ct);
    }

    private async Task PumpSessionAsync(CancellationTokenSource pumpCts)
    {
        try { await _coordinator.RunAsync(pumpCts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        catch (Exception error) { WarnPumpFailed(Logger, error); await Transport.SendEventAsync(new TalkError(error.Message), CancellationToken.None).ConfigureAwait(false); }
        finally { await pumpCts.CancelAsync().ConfigureAwait(false); }
    }

    private Task HandleInputTranscriptionAsync(string heard, CancellationToken ct)
    {
        _coordinator.NoteHeardText(heard, resetReply: true);
        _call.Heard(heard);
        lock (_ledgerGate) { _transcriptLedger.Add(new CallTranscriptLine($"heard-{_transcriptLedger.Count + 1}", _brainId, _brainId, heard, Clock.GetUtcNow(), IsFinal: true)); }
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
        lock (_ledgerGate) { _transcriptLedger.Add(new CallTranscriptLine(turnId, ICallTranscript.AssistantSpeakerId, "Assistant", text, Clock.GetUtcNow(), IsFinal: true)); }
        return Task.CompletedTask;
    }

    internal sealed class CloudTalkWebSocketSession : IRealtimeClientSession
    {
        private readonly ClientWebSocket _ws = new();
        private readonly Channel<RealtimeServerMessage> _channel = Channel.CreateUnbounded<RealtimeServerMessage>();
        private readonly CancellationTokenSource _cts = new();
        private Task _receiveTask = Task.CompletedTask;
        public RealtimeSessionOptions? Options => null;

        public async Task ConnectAndSetupAsync(Uri wsUri, string entitlementToken, string setupJson, CancellationToken ct)
        {
            _ws.Options.SetRequestHeader("Authorization", $"Bearer {entitlementToken}");
            await _ws.ConnectAsync(wsUri, ct).ConfigureAwait(false);
            await _ws.SendAsync(Encoding.UTF8.GetBytes(setupJson), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
            _receiveTask = Task.Run(() => ReceiveLoopAsync(_cts.Token), CancellationToken.None);
        }

        public async Task SendAsync(RealtimeClientMessage message, CancellationToken cancellationToken = default)
        {
            if (_ws.State != WebSocketState.Open) { return; }
            if (message is InputAudioBufferAppendRealtimeClientMessage audio && !audio.Content.Data.IsEmpty)
            { await _ws.SendAsync(audio.Content.Data.ToArray(), WebSocketMessageType.Binary, true, cancellationToken).ConfigureAwait(false); }
            else if (message is CreateConversationItemRealtimeClientMessage item && item.Item?.Contents is { Count: > 0 } contents)
            {
                foreach (var fnRes in contents.OfType<FunctionResultContent>())
                { await _ws.SendAsync(Encoding.UTF8.GetBytes(BuildToolResponseJson(fnRes.CallId, fnRes.Result?.ToString() ?? string.Empty)), WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false); }
            }
        }
        public IAsyncEnumerable<RealtimeServerMessage> GetStreamingResponseAsync(CancellationToken cancellationToken = default) => _channel.Reader.ReadAllAsync(cancellationToken);
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            try { if (_ws.State == WebSocketState.Open) { await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false); } } catch (WebSocketException ex) { _ = ex; }
            try { await _receiveTask.ConfigureAwait(false); } catch (OperationCanceledException ex) { _ = ex; }
            _ = _channel.Writer.TryComplete();
            _ws.Dispose();
            _cts.Dispose();
        }
        private async Task ReceiveLoopAsync(CancellationToken ct)
        {
            var buf = new byte[64 * 1024];
            try
            {
                while (_ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var res = await _ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
                    if (res.MessageType == WebSocketMessageType.Close) { break; }
                    if (res.MessageType == WebSocketMessageType.Binary && res.Count > 0) { _ = _channel.Writer.TryWrite(new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputAudioDelta) { Audio = Convert.ToBase64String(buf, 0, res.Count) }); }
                    else if (res.MessageType == WebSocketMessageType.Text && res.Count > 0) { TryEnqueueServerJson(Encoding.UTF8.GetString(buf, 0, res.Count)); }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { _ = ex; }
            finally { _ = _channel.Writer.TryComplete(); }
        }
        private void TryEnqueueServerJson(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("type", out var t) && t.GetString() == "tool_call" && root.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                {
                    var callId = root.TryGetProperty("callId", out var id) ? id.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                    var call = new FunctionCallContent(callId, name, new Dictionary<string, object?> { ["request"] = root.TryGetProperty("request", out var r) ? r.GetString() : string.Empty });
                    _ = _channel.Writer.TryWrite(new ResponseOutputItemRealtimeServerMessage(RealtimeServerMessageType.ResponseOutputItemDone) { Item = new RealtimeConversationItem([call]) });
                    _ = _channel.Writer.TryWrite(new ResponseCreatedRealtimeServerMessage(RealtimeServerMessageType.ResponseDone) { Status = RealtimeResponseStatus.Completed });
                }
                else if (root.TryGetProperty("type", out var et) && et.GetString() == "error")
                { _ = _channel.Writer.TryWrite(new ErrorRealtimeServerMessage { Type = RealtimeServerMessageType.Error, Error = new ErrorContent(root.TryGetProperty("message", out var m) ? m.GetString() : "Cloud voice error") }); }
            }
            catch (JsonException ex) { _ = ex; }
        }
        private static string BuildToolResponseJson(string callId, string result)
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer)) { writer.WriteStartObject(); writer.WriteString("type", "tool_response"); writer.WriteString("callId", callId); writer.WriteString("result", result); writer.WriteEndObject(); }
            return Encoding.UTF8.GetString(buffer.ToArray());
        }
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
