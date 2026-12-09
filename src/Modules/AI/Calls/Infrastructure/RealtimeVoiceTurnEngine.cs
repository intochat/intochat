using System.Text;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

/// <summary>
/// Outbound call event sink seam so <see cref="RealtimeVoiceTurnEngine"/> has zero LiveKit.Rtc dependencies.
/// </summary>
internal interface ICallEventSink
{
    Task PublishStateAsync(string state, CancellationToken ct);
    Task PublishTranscriptAsync(string speaker, string text, bool isFinal, string turnId, CancellationToken ct);
    Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct);
    Task PublishErrorAsync(string message, CancellationToken ct);
}

/// <summary>
/// Pure turn-taking engine between <see cref="IRealtimeClientSession"/>, <see cref="ICallAudioOutput"/>,
/// <see cref="ICallEventSink"/>, and <see cref="TalkToolDispatcher"/>.
/// Handles barge-in, group wake-word gating, PCM audio output, tool dispatch, and turn persistence.
/// </summary>
internal sealed class RealtimeVoiceTurnEngine(
    BrainId hostBrain,
    CallId roomId,
    string agentDisplayName,
    INeuronProxies neuronProxies,
    IConversation conversation,
    TalkVoice talk,
    IRealtimeClientSession session,
    ICallAudioOutput audioOutput,
    ICallEventSink eventSink,
    TalkToolDispatcher tools,
    CallRecord callRecord,
    Func<int> countHumans,
    Func<bool> consumePushToAsk,
    ILogger logger,
    Func<(string? Identity, string? Name)>? resolveActiveSpeaker = null,
    Func<string, string, CancellationToken, Task>? onReplyFinal = null)
{
    private readonly SessionTurnState _turnState = new();

    public bool IsSpeaking => _turnState.IsSpeaking;

    public void NoteHeardText(string heard) => _turnState.SetHeard(heard);

    public void Interrupt()
    {
        audioOutput.ClearQueue();
        tools.CancelActive();
        _turnState.Reset();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var turnCounter = 0;
        var pendingToolCalls = new List<FunctionCallContent>();

        await foreach (var message in session.GetStreamingResponseAsync(ct).ConfigureAwait(false))
        {
            if (IsBargeInSignal(message))
            {
                Interrupt();
                pendingToolCalls.Clear();
                await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
                continue;
            }

            if (message.Type == LocalTalk.ToolEvent && message.RawRepresentation is TalkTool toolEvent)
            {
                await eventSink.PublishToolAsync(toolEvent.CallId, toolEvent.Name, toolEvent.Status, toolEvent.Label, ct).ConfigureAwait(false);
                continue;
            }

            if (message is ErrorRealtimeServerMessage errorMessage)
            {
                var text = string.IsNullOrWhiteSpace(errorMessage.Error?.Message)
                    ? "Voice session error."
                    : errorMessage.Error!.Message!;
                await eventSink.PublishErrorAsync(text, ct).ConfigureAwait(false);
                continue;
            }

            if (message is InputAudioTranscriptionRealtimeServerMessage transcription
                && message.Type == RealtimeServerMessageType.InputAudioTranscriptionCompleted
                && !string.IsNullOrWhiteSpace(transcription.Transcription))
            {
                var heard = transcription.Transcription.Trim();
                var turnId = Guid.NewGuid().ToString("N")[..12];
                var humans = countHumans();
                var (speakerId, speakerName) = resolveActiveSpeaker?.Invoke() ?? (null, null);
                var effectiveSpeaker = humans <= 1
                    ? (string.IsNullOrWhiteSpace(speakerName) ? "You" : speakerName)
                    : (!string.IsNullOrWhiteSpace(speakerName) ? speakerName : (speakerId ?? "Participant"));
                _turnState.SetHeard(heard);
                callRecord.HeardFrom(effectiveSpeaker, heard, speakerId);
                var pta = consumePushToAsk();
                if (humans > 1)
                {
                    var callRoom = neuronProxies.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, roomId.Value));
                    var shouldRespond = await callRoom.ShouldInoRespond(heard, pta, fallbackHumanCount: humans, ct: ct).ConfigureAwait(false);
                    if (!shouldRespond)
                    {
                        audioOutput.ClearQueue();
                        await SendCancelSafeAsync(session, logger, ct).ConfigureAwait(false);
                        continue;
                    }

                    if (pta)
                    {
                        await eventSink.PublishTranscriptAsync(effectiveSpeaker, heard, isFinal: true, turnId, ct).ConfigureAwait(false);
                    }
                }
                else
                {
                    await eventSink.PublishTranscriptAsync(effectiveSpeaker, heard, isFinal: true, turnId, ct).ConfigureAwait(false);
                }

                await eventSink.PublishStateAsync("thinking", ct).ConfigureAwait(false);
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
                if (message.Type == RealtimeServerMessageType.OutputAudioDelta && !string.IsNullOrWhiteSpace(output.Audio))
                {
                    byte[] pcm;
                    try { pcm = Convert.FromBase64String(output.Audio); }
                    catch (FormatException ex)
                    {
                        logger.LogDebug(ex, "Skipping malformed base64 audio delta in room {RoomId}.", roomId.Value);
                        continue;
                    }

                    if (pcm.Length >= 2)
                    {
                        if (_turnState.MarkSpeaking())
                        {
                            await eventSink.PublishStateAsync("speaking", ct).ConfigureAwait(false);
                        }

                        await audioOutput.PublishPcmAsync(pcm, ct).ConfigureAwait(false);
                    }
                }
                else if (message.Type == RealtimeServerMessageType.OutputTextDelta && !string.IsNullOrEmpty(output.Text))
                {
                    var liveText = _turnState.AppendText(output.Text);
                    if (!string.IsNullOrWhiteSpace(liveText))
                    {
                        await eventSink.PublishTranscriptAsync(agentDisplayName, liveText, isFinal: false, _turnState.EnsureReplyTurnId(ref turnCounter), ct).ConfigureAwait(false);
                    }
                }
                else if (message.Type == RealtimeServerMessageType.OutputAudioTranscriptionDelta && !string.IsNullOrEmpty(output.Text))
                {
                    var liveTranscript = _turnState.AppendTranscript(output.Text);
                    if (liveTranscript is { Length: > 0 })
                    {
                        await eventSink.PublishTranscriptAsync(agentDisplayName, liveTranscript, isFinal: false, _turnState.EnsureReplyTurnId(ref turnCounter), ct).ConfigureAwait(false);
                    }
                }

                continue;
            }

            if (message.Type == RealtimeServerMessageType.ResponseDone)
            {
                var done = message as ResponseCreatedRealtimeServerMessage;
                var allCalls = new List<FunctionCallContent>(pendingToolCalls);
                pendingToolCalls.Clear();
                if (done?.Items is { Count: > 0 })
                {
                    allCalls.AddRange(done.Items
                        .Where(static i => i.Contents is { Count: > 0 })
                        .SelectMany(static i => i.Contents.OfType<FunctionCallContent>()));
                }

                if (allCalls.Count > 0)
                {
                    callRecord.UsedTools(allCalls.Select(static c => c.Name));
                    tools.DispatchInBackground(allCalls.ToArray(), _turnState.PeekHeard, _turnState.MarkDelegatedToBrain, ct);
                    continue;
                }

                var (heard, reply, delegated, activeTurnId) = _turnState.Complete();
                if (!string.IsNullOrWhiteSpace(reply))
                {
                    callRecord.Replied(reply);
                    var replyTurnId = !string.IsNullOrWhiteSpace(activeTurnId)
                        ? activeTurnId
                        : (!string.IsNullOrWhiteSpace(done?.ResponseId) ? done.ResponseId : $"call-{++turnCounter}");
                    await eventSink.PublishTranscriptAsync(agentDisplayName, reply, isFinal: true, replyTurnId, ct).ConfigureAwait(false);
                    if (onReplyFinal is not null)
                    {
                        await onReplyFinal(replyTurnId, reply, ct).ConfigureAwait(false);
                    }

                    if (!talk.RecordsItself
                        && !delegated
                        && done?.Status != RealtimeResponseStatus.Cancelled
                        && !string.IsNullOrWhiteSpace(heard)
                        && talk.Model is { Value.Length: > 0 } model)
                    {
                        try
                        {
                            await conversation.Voiced(heard, reply, model, replyTurnId).WaitAsync(ct).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            logger.LogDebug(ex, "Could not persist voice exchange for room {RoomId}.", roomId.Value);
                        }
                    }
                }

                await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
            }
        }
    }

    internal static async Task SendCancelSafeAsync(IRealtimeClientSession session, ILogger logger, CancellationToken ct)
    {
        try
        {
#pragma warning disable OPENAI002
            await session.SendAsync(
                new RealtimeClientMessage { RawRepresentation = new OpenAI.Realtime.RealtimeClientCommandResponseCancel() },
                ct).ConfigureAwait(false);
#pragma warning restore OPENAI002
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Realtime interrupt/cancel signal failed.");
        }
    }

    internal static async Task SendCreateResponseSafeAsync(IRealtimeClientSession session, ILogger logger, CancellationToken ct)
    {
        try
        {
            await session.SendAsync(new CreateResponseRealtimeClientMessage(), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Realtime response trigger failed.");
        }
    }

    internal static async Task SendUserPromptAndCreateResponseSafeAsync(
        IRealtimeClientSession session,
        string prompt,
        ILogger logger,
        CancellationToken ct)
    {
        try
        {
            var item = new RealtimeConversationItem([new TextContent(prompt)], role: ChatRole.User);
            await session.SendAsync(new CreateConversationItemRealtimeClientMessage(item), ct).ConfigureAwait(false);
            await session.SendAsync(new CreateResponseRealtimeClientMessage(), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Realtime text-prompt response trigger failed.");
        }
    }

    internal static bool IsBargeInSignal(RealtimeServerMessage message)
    {
        if (message.Type == LocalTalk.Interrupted) { return true; }
#pragma warning disable OPENAI002
        return message.RawRepresentation is OpenAI.Realtime.RealtimeServerUpdateInputAudioBufferSpeechStarted;
#pragma warning restore OPENAI002
    }

    private sealed class SessionTurnState
    {
        private readonly Lock _gate = new();
        private readonly StringBuilder _textReply = new();
        private readonly StringBuilder _transcriptReply = new();
        private string? _heard;
        private string? _replyTurnId;
        private bool _speaking;
        private bool _delegatedToBrain;

        public void SetHeard(string heard) { lock (_gate) { ResetUnlocked(); _heard = heard; } }
        public string? PeekHeard() { lock (_gate) { return _heard; } }
        public bool IsSpeaking { get { lock (_gate) { return _speaking; } } }
        public void MarkDelegatedToBrain() { lock (_gate) { _delegatedToBrain = true; } }

        public string EnsureReplyTurnId(ref int turnCounter)
        {
            lock (_gate)
            {
                return _replyTurnId ??= $"call-{++turnCounter}";
            }
        }

        public string AppendText(string delta)
        {
            lock (_gate)
            {
                _textReply.Append(delta);
                return _textReply.ToString().Trim();
            }
        }

        public string? AppendTranscript(string delta)
        {
            lock (_gate)
            {
                _transcriptReply.Append(delta);
                return _textReply.Length == 0 ? _transcriptReply.ToString().Trim() : null;
            }
        }

        public void Reset() { lock (_gate) { ResetUnlocked(); } }

        public bool MarkSpeaking()
        {
            lock (_gate)
            {
                if (_speaking) { return false; }
                _speaking = true;
                return true;
            }
        }

        public (string? Heard, string Reply, bool DelegatedToBrain, string? ReplyTurnId) Complete()
        {
            lock (_gate)
            {
                var result = (_heard, (_textReply.Length > 0 ? _textReply : _transcriptReply).ToString().Trim(), _delegatedToBrain, _replyTurnId);
                ResetUnlocked();
                return result;
            }
        }

        private void ResetUnlocked()
        {
            _heard = null;
            _replyTurnId = null;
            _textReply.Clear();
            _transcriptReply.Clear();
            _speaking = false;
            _delegatedToBrain = false;
        }
    }
}
