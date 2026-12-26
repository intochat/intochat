using System.Text;
using System.Threading.Channels;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Presentation;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal sealed class CascadedBrainResponder(
    string agentIdentity,
    string agentDisplayName,
    Func<Func<TalkTool, CancellationToken, Task>, CancellationToken, Task<IChatClient>> openChatAsync,
    ITextToSpeechClient speak,
    ICallAudioOutput audioOutput,
    ICallEventSink eventSink,
    ICallTranscriptWriter? transcripts = null,
    CallRecord? callRecord = null,
    TimeProvider? clock = null,
    string? voiceId = null,
    ILogger? logger = null) : IAsyncDisposable
{
    internal const int OutputSampleRate = CascadedPcmPacer.OutputSampleRate;
    internal const int PcmChunkDurationMs = CascadedPcmPacer.PcmChunkDurationMs;
    internal const int PcmChunkBytes = CascadedPcmPacer.PcmChunkBytes;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly List<ChatMessage> _standaloneHistory = [];

    private CancellationTokenSource? _activeTurnCts;
    private Task? _activeTurnTask;
    private int _turnCounter;
    private bool _speaking;
    private bool _disposed;

    public bool IsSpeaking { get { lock (_gate) { return _speaking; } } }

    public void Interrupt()
    {
        CancellationTokenSource? toCancel;
        lock (_gate) { toCancel = _activeTurnCts; _activeTurnCts = null; _speaking = false; }
        audioOutput.ClearQueue();
        CancelSafe(toCancel);
    }

    public void EnqueuePrompt(string prompt, CancellationToken sessionCt, string? instructions = null)
    {
        if (string.IsNullOrWhiteSpace(prompt) || Volatile.Read(ref _disposed)) { return; }

        CancellationTokenSource? priorCts;
        var turnCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCt);
        lock (_gate)
        {
            priorCts = _activeTurnCts;
            _activeTurnCts = turnCts;
            _speaking = false;
            _activeTurnTask = Task.Run(() => RunTurnAsync(prompt.Trim(), instructions, turnCts, sessionCt), CancellationToken.None);
        }

        audioOutput.ClearQueue();
        CancelSafe(priorCts);
    }

    public async Task RespondAsync(string prompt, CancellationToken ct, string? instructions = null)
    {
        if (string.IsNullOrWhiteSpace(prompt) || Volatile.Read(ref _disposed)) { return; }

        CancellationTokenSource? priorCts;
        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_gate) { priorCts = _activeTurnCts; _activeTurnCts = turnCts; _speaking = false; }

        audioOutput.ClearQueue();
        CancelSafe(priorCts);
        await RunTurnAsync(prompt.Trim(), instructions, turnCts, ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, true)) { return; }
        Task? pending;
        CancellationTokenSource? cts;
        lock (_gate) { cts = _activeTurnCts; _activeTurnCts = null; pending = _activeTurnTask; _activeTurnTask = null; _speaking = false; }

        audioOutput.ClearQueue();
        CancelSafe(cts);
        if (pending is not null)
        {
            try { await pending.ConfigureAwait(false); }
            catch (OperationCanceledException ex) { _ = ex; }
        }
    }

    private async Task RunTurnAsync(string prompt, string? instructions, CancellationTokenSource turnCts, CancellationToken sessionCt)
    {
        var ct = turnCts.Token;
        var replyTurnId = $"cascaded-{Interlocked.Increment(ref _turnCounter)}";
        try
        {
            await eventSink.PublishStateAsync("thinking", sessionCt).ConfigureAwait(false);
            var chat = await openChatAsync((tool, token) =>
            {
                callRecord?.UsedTools([tool.Name]);
                return eventSink.PublishToolAsync(tool.CallId, tool.Name, tool.Status, tool.Label, token);
            }, ct).ConfigureAwait(false);

            var finalText = await StreamChatAndTtsAsync(chat, BuildMessages(chat, prompt, instructions), replyTurnId, ct, sessionCt).ConfigureAwait(false);
            await FinalizeTurnAsync(chat, prompt, finalText, replyTurnId, turnCts, sessionCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException or System.ClientModel.ClientResultException)
        {
            logger?.LogWarning(ex, "Cascaded voice turn failed.");
            await eventSink.PublishErrorAsync(ex.Message, CancellationToken.None).ConfigureAwait(false);
            if (!sessionCt.IsCancellationRequested) { await eventSink.PublishStateAsync("listening", CancellationToken.None).ConfigureAwait(false); }
        }
        finally { ClearActiveTurnIfCurrent(turnCts); }
    }

    private async Task<string> StreamChatAndTtsAsync(
        IChatClient chat, List<ChatMessage> messages, string replyTurnId, CancellationToken ct, CancellationToken sessionCt)
    {
        var pending = new StringBuilder();
        var fullReply = new StringBuilder();
        var sentences = Channel.CreateBounded<string>(new BoundedChannelOptions(8) { SingleReader = true, SingleWriter = true });
        var ttsTask = Task.Run(() => ConsumeSentencesAsync(sentences.Reader, ct, sessionCt), ct);
        var emittedFirst = false;
        try
        {
            await foreach (var update in chat.GetStreamingResponseAsync(messages, null, ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(update.Text)) { continue; }
                fullReply.Append(update.Text);
                pending.Append(update.Text);
                await WriteTranscriptSegmentAsync(replyTurnId, fullReply.ToString().Trim(), isFinal: false, ct).ConfigureAwait(false);
                foreach (var s in SentenceChunker.Complete(pending, allowFirstClauseSplit: !emittedFirst)) { emittedFirst = true; await sentences.Writer.WriteAsync(s, ct).ConfigureAwait(false); }
            }
            var remainder = pending.ToString().Trim();
            if (remainder.Length > 0) { await sentences.Writer.WriteAsync(remainder, ct).ConfigureAwait(false); }
            sentences.Writer.TryComplete();
            await ttsTask.ConfigureAwait(false);
            return fullReply.ToString().Trim();
        }
        catch { sentences.Writer.TryComplete(); throw; }
    }

    private async Task ConsumeSentencesAsync(ChannelReader<string> reader, CancellationToken ct, CancellationToken sessionCt)
    {
        await foreach (var sentence in reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            await CascadedPcmPacer.SynthesizeAndPublishAsync(
                sentence, voiceId, speak, audioOutput, _clock, () => MarkSpeakingAsync(sessionCt), ct).ConfigureAwait(false);
        }
    }

    private async Task MarkSpeakingAsync(CancellationToken sessionCt)
    {
        bool becameSpeaking;
        lock (_gate) { becameSpeaking = !_speaking; _speaking = true; }
        if (becameSpeaking) { await eventSink.PublishStateAsync("speaking", sessionCt).ConfigureAwait(false); }
    }

    private async Task FinalizeTurnAsync(
        IChatClient chat, string prompt, string finalText, string replyTurnId, CancellationTokenSource turnCts, CancellationToken sessionCt)
    {
        if (finalText.Length > 0)
        {
            callRecord?.Replied(finalText);
            if (chat is not ConversationChatClient)
            {
                lock (_gate) { _standaloneHistory.Add(new ChatMessage(ChatRole.User, prompt)); _standaloneHistory.Add(new ChatMessage(ChatRole.Assistant, finalText)); }
            }
            await WriteTranscriptSegmentAsync(replyTurnId, finalText, isFinal: true, sessionCt).ConfigureAwait(false);
        }

        lock (_gate) { if (ReferenceEquals(_activeTurnCts, turnCts)) { _speaking = false; } }
        await eventSink.PublishStateAsync("listening", sessionCt).ConfigureAwait(false);
    }

    private Task WriteTranscriptSegmentAsync(string turnId, string text, bool isFinal, CancellationToken ct)
        => transcripts is null
            ? Task.CompletedTask
            : transcripts.WriteAsync(new TranscriptSegment(turnId, ICallTranscript.AssistantSpeakerId, agentDisplayName, text, isFinal, _clock.GetUtcNow(), SenderIdentity: agentIdentity), ct);

    private void ClearActiveTurnIfCurrent(CancellationTokenSource turnCts)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_activeTurnCts, turnCts)) { _activeTurnCts = null; _speaking = false; }
        }
    }

    private List<ChatMessage> BuildMessages(IChatClient chat, string prompt, string? instructions)
    {
        if (chat is ConversationChatClient) { return [new ChatMessage(ChatRole.User, prompt)]; }
        lock (_gate)
        {
            var list = new List<ChatMessage>(_standaloneHistory.Count + 2);
            if (!string.IsNullOrWhiteSpace(instructions)) { list.Add(new ChatMessage(ChatRole.System, instructions)); }
            list.AddRange(_standaloneHistory);
            list.Add(new ChatMessage(ChatRole.User, prompt));
            return list;
        }
    }

    private static void CancelSafe(CancellationTokenSource? cts)
    {
        if (cts is null) { return; }
        try { cts.Cancel(); }
        catch (ObjectDisposedException ex) { _ = ex; }
    }
}
