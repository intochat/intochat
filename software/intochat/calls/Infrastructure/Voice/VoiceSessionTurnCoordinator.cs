using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Presentation;
using IntoChat.Software.Calls.Infrastructure.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal interface IVoiceTurnCallbacks
{
    string? GetLastUtterance() => null;
    Task OnAssistantTextAsync(string turnId, string text, bool isFinal, CancellationToken ct) => Task.CompletedTask;
    Task OnInputTranscriptionAsync(string text, CancellationToken ct) => Task.CompletedTask;
    Task OnInterruptedAsync(CancellationToken ct) => Task.CompletedTask;
    Task OnAssistantReplyFinalAsync(string turnId, string text) => Task.CompletedTask;
}

internal sealed class VoiceSessionTurnCoordinator(
    IRealtimeClientSession session,
    ChatThreadHandle conversation,
    TalkVoice talk,
    ICallAudioOutput audioOutput,
    ICallEventSink eventSink,
    TalkToolDispatcher tools,
    CallRecord callRecord,
    TimeProvider clock,
    ILogger logger,
    ConversationFloor? floor = null,
    int outputSampleRate = 24_000,
    string turnIdPrefix = "call",
    IVoiceTurnCallbacks? callbacks = null)
{
    private readonly ConversationFloor _floor = floor ?? new ConversationFloor(clock);
    private readonly VoiceSessionTurnState _turnState = new();
    private int _turnCounter;

    public bool IsSpeaking => _floor.IsSpeaking;

    public void NoteHeardText(string heard, string? speakerId = null, bool resetReply = false)
        => _turnState.SetHeard(heard, speakerId, resetReply);

    public FloorTransition Interrupt()
    {
        var transition = _floor.BargeIn();
        audioOutput.ClearQueue();
        tools.CancelActive();
        return transition;
    }

    public async Task InterruptAndNotifyAsync(CancellationToken ct)
    {
        var transition = Interrupt();
        var (partialReply, activeTurnId, totalQueuedMs) = _turnState.InterruptAndSnapshot();
        if (!string.IsNullOrWhiteSpace(partialReply))
        {
            var truncated = ConversationFloor.TruncateInterruptedTranscript(partialReply, transition.TruncateAudioMs, totalQueuedMs);
            if (!string.IsNullOrWhiteSpace(truncated))
            {
                callRecord.Replied(truncated);
                if (callbacks is not null)
                {
                    var turnId = !string.IsNullOrWhiteSpace(activeTurnId) ? activeTurnId : $"reply-interrupted-{++_turnCounter}";
                    await callbacks.OnAssistantTextAsync(turnId, truncated, true, ct).ConfigureAwait(false);
                }
            }
        }

        await VoiceRealtimeSessionCommands.SendCancelAndTruncateSafeAsync(session, transition.InterruptedItemId, transition.TruncateAudioMs, logger, ct).ConfigureAwait(false);
        if (callbacks is not null) { await callbacks.OnInterruptedAsync(ct).ConfigureAwait(false); }
        await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await foreach (var message in session.GetStreamingResponseAsync(ct).ConfigureAwait(false))
        {
            await HandleMessageAsync(message, ct).ConfigureAwait(false);
        }
    }

    private async Task HandleMessageAsync(RealtimeServerMessage message, CancellationToken ct)
    {
        if (VoiceRealtimeSessionCommands.IsBargeInSignal(message)) { await InterruptAndNotifyAsync(ct).ConfigureAwait(false); return; }
        if (message.Type == VoiceRealtimeMessageTypes.ToolEvent && message.RawRepresentation is TalkTool toolEvent)
        {
            await eventSink.PublishToolAsync(toolEvent.CallId, toolEvent.Name, toolEvent.Status, toolEvent.Label, ct).ConfigureAwait(false);
            return;
        }
        if (message is ErrorRealtimeServerMessage err)
        {
            await eventSink.PublishErrorAsync(string.IsNullOrWhiteSpace(err.Error?.Message) ? "Voice session error." : err.Error!.Message!, ct).ConfigureAwait(false);
            return;
        }
        await HandleTurnMessageAsync(message, ct).ConfigureAwait(false);
    }

    private async Task HandleTurnMessageAsync(RealtimeServerMessage message, CancellationToken ct)
    {
        if (message is InputAudioTranscriptionRealtimeServerMessage input
            && message.Type == RealtimeServerMessageType.InputAudioTranscriptionCompleted
            && !string.IsNullOrWhiteSpace(input.Transcription)
            && callbacks is not null)
        {
            _floor.BeginThinking();
            await callbacks.OnInputTranscriptionAsync(input.Transcription.Trim(), ct).ConfigureAwait(false);
            return;
        }
        if (message is ResponseOutputItemRealtimeServerMessage outputItem
            && message.Type == RealtimeServerMessageType.ResponseOutputItemDone
            && outputItem.Item?.Contents is { Count: > 0 } itemContents)
        {
            _turnState.AddPendingToolCalls(itemContents.OfType<FunctionCallContent>());
            return;
        }
        if (message is OutputTextAudioRealtimeServerMessage output) { await HandleOutputDeltaAsync(message.Type, output, ct).ConfigureAwait(false); return; }
        if (message.Type == RealtimeServerMessageType.ResponseDone) { await HandleResponseDoneAsync(message as ResponseCreatedRealtimeServerMessage, ct).ConfigureAwait(false); }
    }

    private async Task HandleOutputDeltaAsync(RealtimeServerMessageType type, OutputTextAudioRealtimeServerMessage output, CancellationToken ct)
    {
        var activeEpoch = _turnState.BindOrReadEpoch(_floor.CurrentEpoch);
        if (activeEpoch != _floor.CurrentEpoch) { return; }

        if (type == RealtimeServerMessageType.OutputAudioDelta && !string.IsNullOrWhiteSpace(output.Audio))
        {
            await PublishAudioDeltaAsync(activeEpoch, output, ct).ConfigureAwait(false);
            return;
        }

        if (type == RealtimeServerMessageType.OutputTextDelta && !string.IsNullOrEmpty(output.Text))
        {
            var liveText = _turnState.AppendText(output.Text);
            if (!string.IsNullOrWhiteSpace(liveText) && callbacks is not null)
            {
                await callbacks.OnAssistantTextAsync(_turnState.EnsureReplyTurnId(turnIdPrefix, ref _turnCounter), output.Text, false, ct).ConfigureAwait(false);
            }
        }
        else if (type == RealtimeServerMessageType.OutputAudioTranscriptionDelta && !string.IsNullOrEmpty(output.Text)
            && _turnState.AppendTranscript(output.Text) is { Length: > 0 } && callbacks is not null)
        {
            await callbacks.OnAssistantTextAsync(_turnState.EnsureReplyTurnId(turnIdPrefix, ref _turnCounter), output.Text, false, ct).ConfigureAwait(false);
        }
    }

    private async Task PublishAudioDeltaAsync(long activeEpoch, OutputTextAudioRealtimeServerMessage output, CancellationToken ct)
    {
        byte[] pcm;
        try { pcm = Convert.FromBase64String(output.Audio!); }
        catch (FormatException ex) { logger.LogDebug(ex, "Skipping malformed base64 audio delta."); return; }

        if (pcm.Length < 2 || !_floor.TryAcceptOutboundAudio(activeEpoch, output.ItemId, pcm.Length, outputSampleRate, out var becameSpeaking))
        {
            return;
        }

        _turnState.AddQueuedAudio(pcm.Length, outputSampleRate);
        if (becameSpeaking) { await eventSink.PublishStateAsync("speaking", ct).ConfigureAwait(false); }
        await audioOutput.PublishPcmAsync(pcm, ct).ConfigureAwait(false);
    }

    private async Task HandleResponseDoneAsync(ResponseCreatedRealtimeServerMessage? done, CancellationToken ct)
    {
        if (done?.Status == RealtimeResponseStatus.Cancelled)
        {
            _turnState.Reset();
            await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
            return;
        }

        var allCalls = CollectToolCalls(done);
        if (allCalls.Count > 0)
        {
            _floor.BeginThinking();
            DispatchToolCalls(allCalls, ct);
            return;
        }

        await FinalizeReplyAsync(done, ct).ConfigureAwait(false);
        await eventSink.PublishStateAsync("listening", ct).ConfigureAwait(false);
    }

    private async Task FinalizeReplyAsync(ResponseCreatedRealtimeServerMessage? done, CancellationToken ct)
    {
        var (heard, reply, delegated, activeTurnId, completedEpoch) = _turnState.Complete();
        _floor.CompleteTurn(completedEpoch);
        if (string.IsNullOrWhiteSpace(reply)) { return; }

        callRecord.Replied(reply);
        var replyTurnId = !string.IsNullOrWhiteSpace(activeTurnId)
            ? activeTurnId
            : (!string.IsNullOrWhiteSpace(done?.ResponseId) ? done.ResponseId : $"{turnIdPrefix}-{++_turnCounter}");
        if (callbacks is not null)
        {
            await callbacks.OnAssistantTextAsync(replyTurnId, reply, true, ct).ConfigureAwait(false);
            _ = callbacks.OnAssistantReplyFinalAsync(replyTurnId, reply);
        }

        if (!talk.RecordsItself && !delegated && talk.Model is { Value.Length: > 0 } model)
        {
            var exchangeHeard = !string.IsNullOrWhiteSpace(heard) ? heard : callbacks?.GetLastUtterance();
            if (!string.IsNullOrWhiteSpace(exchangeHeard))
            {
                try { await conversation.VoicedAsync(exchangeHeard.Trim(), reply, model, replyTurnId, ct).WaitAsync(ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug(ex, "Could not persist voice exchange.");
                }
            }
        }
    }

    private List<FunctionCallContent> CollectToolCalls(ResponseCreatedRealtimeServerMessage? done)
    {
        var calls = new List<FunctionCallContent>(_turnState.TakePendingToolCalls());
        if (done?.Items is not { Count: > 0 } items) { return calls; }

        var seenIds = calls.Select(static c => c.CallId).Where(static id => !string.IsNullOrWhiteSpace(id)).ToHashSet(StringComparer.Ordinal);
        foreach (var fc in items.Where(static i => i.Contents is { Count: > 0 }).SelectMany(static i => i.Contents.OfType<FunctionCallContent>()))
        {
            if (string.IsNullOrWhiteSpace(fc.CallId) || seenIds.Add(fc.CallId)) { calls.Add(fc); }
        }
        return calls;
    }

    private void DispatchToolCalls(IReadOnlyList<FunctionCallContent> allCalls, CancellationToken ct)
    {
        callRecord.UsedTools(allCalls.Select(static c => c.Name));
        var heardAtDispatch = _turnState.PeekHeard();
        var speakerAtDispatch = _turnState.PeekHeardSpeaker();
        tools.DispatchInBackground(allCalls.ToArray(), () => heardAtDispatch, _turnState.MarkDelegatedToBrain, ct, () => speakerAtDispatch);
    }
}
