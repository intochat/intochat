using System.Text;
using DigitalBrain;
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
    Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct);
    Task PublishErrorAsync(string message, CancellationToken ct);
    Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct);
}

/// <summary>
/// The answering half of a call: turn-taking between <see cref="IRealtimeClientSession"/>,
/// <see cref="ICallAudioOutput"/> and <see cref="TalkToolDispatcher"/>, plus the assistant's own
/// speech. Human captions are not produced here: every human track is transcribed by
/// <see cref="ParticipantSpeechTranscriber"/>, so the transcript never depends on this engine.
/// </summary>
internal sealed class RealtimeVoiceTurnEngine(
    CallId roomId,
    string agentIdentity,
    string agentDisplayName,
    IConversation conversation,
    TalkVoice talk,
    IRealtimeClientSession session,
    ICallAudioOutput audioOutput,
    ICallEventSink eventSink,
    ICallTranscriptWriter transcripts,
    TalkToolDispatcher tools,
    CallRecord callRecord,
    TimeProvider clock,
    ILogger logger,
    Func<string?>? lastUtterance = null,
    Func<string, string, Task>? onAssistantReplyFinalAsync = null)
{
    private readonly SessionTurnState _turnState = new();
    private int _turnCounter;

    public bool IsSpeaking => _turnState.IsSpeaking;

    /// <summary>Called for every final human utterance, whichever speaker produced it.</summary>
    public void NoteHeardText(string heard, string? speakerId = null) => _turnState.SetHeard(heard, speakerId);

    public void Interrupt()
    {
        audioOutput.ClearQueue();
        tools.CancelActive();
        _turnState.Reset();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await foreach (var message in session.GetStreamingResponseAsync(ct).ConfigureAwait(false))
        {
            if (IsBargeInSignal(message))
            {
                Interrupt();
                await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
                continue;
            }

            if (message.Type == VoiceRealtimeMessageTypes.ToolEvent && message.RawRepresentation is TalkTool toolEvent)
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

            if (message is ResponseOutputItemRealtimeServerMessage outputItem
                && message.Type == RealtimeServerMessageType.ResponseOutputItemDone
                && outputItem.Item?.Contents is { Count: > 0 } itemContents)
            {
                _turnState.AddPendingToolCalls(itemContents.OfType<FunctionCallContent>());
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
                        await WriteAssistantSegmentAsync(liveText, isFinal: false, ct).ConfigureAwait(false);
                    }
                }
                else if (message.Type == RealtimeServerMessageType.OutputAudioTranscriptionDelta && !string.IsNullOrEmpty(output.Text))
                {
                    var liveTranscript = _turnState.AppendTranscript(output.Text);
                    if (liveTranscript is { Length: > 0 })
                    {
                        await WriteAssistantSegmentAsync(liveTranscript, isFinal: false, ct).ConfigureAwait(false);
                    }
                }

                continue;
            }

            if (message.Type == RealtimeServerMessageType.ResponseDone)
            {
                var done = message as ResponseCreatedRealtimeServerMessage;
                var allCalls = CollectToolCalls(done);
                if (allCalls.Count > 0)
                {
                    DispatchToolCalls(allCalls, ct);
                    continue;
                }

                var (heard, reply, delegated, activeTurnId) = _turnState.Complete();
                if (!string.IsNullOrWhiteSpace(reply))
                {
                    callRecord.Replied(reply);
                    var replyTurnId = !string.IsNullOrWhiteSpace(activeTurnId)
                        ? activeTurnId
                        : (!string.IsNullOrWhiteSpace(done?.ResponseId) ? done.ResponseId : $"call-{++_turnCounter}");
                    await transcripts.WriteAsync(
                        new TranscriptSegment(
                            replyTurnId,
                            ICallTranscript.AssistantSpeakerId,
                            agentDisplayName,
                            reply,
                            IsFinal: true,
                            clock.GetUtcNow(),
                            SenderIdentity: agentIdentity),
                        ct).ConfigureAwait(false);
                    if (onAssistantReplyFinalAsync is not null && done?.Status != RealtimeResponseStatus.Cancelled)
                    {
                        _ = onAssistantReplyFinalAsync(replyTurnId, reply);
                    }

                    if (!talk.RecordsItself
                        && !delegated
                        && done?.Status != RealtimeResponseStatus.Cancelled
                        && talk.Model is { Value.Length: > 0 } model)
                    {
                        // The transcript line lands just after the reply in a solo call; fall back to
                        // the last human utterance so the exchange is still persisted.
                        var exchangeHeard = !string.IsNullOrWhiteSpace(heard) ? heard : lastUtterance?.Invoke();
                        if (!string.IsNullOrWhiteSpace(exchangeHeard))
                        {
                            try
                            {
                                await conversation.Voiced(exchangeHeard.Trim(), reply, model, replyTurnId).WaitAsync(ct).ConfigureAwait(false);
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException)
                            {
                                logger.LogDebug(ex, "Could not persist voice exchange for room {RoomId}.", roomId.Value);
                            }
                        }
                    }
                }

                await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
            }
        }
    }

    private List<FunctionCallContent> CollectToolCalls(ResponseCreatedRealtimeServerMessage? done)
    {
        var calls = new List<FunctionCallContent>(_turnState.TakePendingToolCalls());
        if (done?.Items is { Count: > 0 } items)
        {
            calls.AddRange(items
                .Where(static i => i.Contents is { Count: > 0 })
                .SelectMany(static i => i.Contents.OfType<FunctionCallContent>()));
        }

        return calls;
    }

    private void DispatchToolCalls(IReadOnlyList<FunctionCallContent> allCalls, CancellationToken ct)
    {
        callRecord.UsedTools(allCalls.Select(static c => c.Name));
        var heardAtDispatch = _turnState.PeekHeard();
        var speakerAtDispatch = _turnState.PeekHeardSpeaker();
        tools.DispatchInBackground(
            allCalls.ToArray(),
            () => heardAtDispatch,
            _turnState.MarkDelegatedToBrain,
            ct,
            () => speakerAtDispatch);
    }

    private Task WriteAssistantSegmentAsync(string text, bool isFinal, CancellationToken ct)
        => transcripts.WriteAsync(
            new TranscriptSegment(
                _turnState.EnsureReplyTurnId(ref _turnCounter),
                ICallTranscript.AssistantSpeakerId,
                agentDisplayName,
                text,
                isFinal,
                clock.GetUtcNow(),
                SenderIdentity: agentIdentity),
            ct);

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
        if (message.Type == VoiceRealtimeMessageTypes.Interrupted) { return true; }
#pragma warning disable OPENAI002
        return message.RawRepresentation is OpenAI.Realtime.RealtimeServerUpdateInputAudioBufferSpeechStarted;
#pragma warning restore OPENAI002
    }

    private sealed class SessionTurnState
    {
        private readonly Lock _gate = new();
        private readonly StringBuilder _textReply = new();
        private readonly StringBuilder _transcriptReply = new();
        private readonly List<FunctionCallContent> _pendingToolCalls = [];
        private string? _heard;
        private string? _heardSpeaker;
        private string? _replyTurnId;
        private bool _speaking;
        private bool _delegatedToBrain;

        public void SetHeard(string heard, string? speakerId = null)
        {
            // The per-track final can land while the assistant is already answering this turn, so
            // recording what was heard must not clear the reply in flight. `Complete` clears it.
            lock (_gate)
            {
                _heard = heard;
                _heardSpeaker = speakerId;
            }
        }

        public string? PeekHeard() { lock (_gate) { return _heard; } }
        public string? PeekHeardSpeaker() { lock (_gate) { return _heardSpeaker; } }
        public bool IsSpeaking { get { lock (_gate) { return _speaking; } } }
        public void MarkDelegatedToBrain() { lock (_gate) { _delegatedToBrain = true; } }

        public FunctionCallContent[] TakePendingToolCalls()
        {
            lock (_gate)
            {
                var calls = _pendingToolCalls.ToArray();
                _pendingToolCalls.Clear();
                return calls;
            }
        }

        public void AddPendingToolCalls(IEnumerable<FunctionCallContent> calls)
        {
            lock (_gate) { _pendingToolCalls.AddRange(calls); }
        }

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
            _heardSpeaker = null;
            _replyTurnId = null;
            _textReply.Clear();
            _transcriptReply.Clear();
            _speaking = false;
            _delegatedToBrain = false;
            _pendingToolCalls.Clear();
        }
    }
}
