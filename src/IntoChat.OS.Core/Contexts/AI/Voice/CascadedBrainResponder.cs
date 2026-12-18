using System.Text;
using System.Threading.Channels;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Voice;

/// <summary>
/// Streaming cascaded voice responder (<c>IChatClient</c> / <c>ConversationChatClient</c> -&gt; <see cref="SentenceChunker"/> -&gt;
/// <c>ITextToSpeechClient</c> -&gt; <see cref="ICallAudioOutput"/>).
/// Replaces the retired fake <c>LocalTalk : IRealtimeClient</c> wrapper so 1:1 Local, DGX Spark, Cloud-without-S2S,
/// and ALL Group Calls execute real <c>AgentTurnEngineNeuron</c> turns without double-STT or base64 PCM-in-JSON overhead.
/// </summary>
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
    internal const int OutputSampleRate = 24_000;
    internal const int PcmChunkDurationMs = 20;
    internal const int PcmChunkBytes = OutputSampleRate * 2 * PcmChunkDurationMs / 1000; // 960 bytes = 10ms, 1920 bytes = 20ms
    private static readonly TimeSpan PcmChunkDuration = TimeSpan.FromMilliseconds(PcmChunkDurationMs);
    private const int PrebufferChunkCount = 2;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = logger ?? NullLogger.Instance;
    private readonly Lock _gate = new();
    private readonly List<ChatMessage> _standaloneHistory = [];

    private CancellationTokenSource? _activeTurnCts;
    private Task? _activeTurnTask;
    private int _turnCounter;
    private bool _speaking;
    private bool _disposed;

    public bool IsSpeaking
    {
        get { lock (_gate) { return _speaking; } }
    }

    public void Interrupt()
    {
        CancellationTokenSource? toCancel;
        lock (_gate)
        {
            toCancel = _activeTurnCts;
            _activeTurnCts = null;
            _speaking = false;
        }

        audioOutput.ClearQueue();
        CancelSafe(toCancel);
    }

    public void EnqueuePrompt(string prompt, CancellationToken sessionCt, string? instructions = null)
    {
        if (string.IsNullOrWhiteSpace(prompt) || Volatile.Read(ref _disposed))
        {
            return;
        }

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
        if (string.IsNullOrWhiteSpace(prompt) || Volatile.Read(ref _disposed))
        {
            return;
        }

        CancellationTokenSource? priorCts;
        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_gate)
        {
            priorCts = _activeTurnCts;
            _activeTurnCts = turnCts;
            _speaking = false;
        }

        audioOutput.ClearQueue();
        CancelSafe(priorCts);
        await RunTurnAsync(prompt.Trim(), instructions, turnCts, ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, true))
        {
            return;
        }

        Task? pending;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _activeTurnCts;
            _activeTurnCts = null;
            pending = _activeTurnTask;
            _activeTurnTask = null;
            _speaking = false;
        }

        audioOutput.ClearQueue();
        CancelSafe(cts);
        if (pending is not null)
        {
            try { await pending.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }

    private async Task RunTurnAsync(
        string prompt,
        string? instructions,
        CancellationTokenSource turnCts,
        CancellationToken sessionCt)
    {
        var ct = turnCts.Token;
        var replyTurnId = $"cascaded-{Interlocked.Increment(ref _turnCounter)}";

        try
        {
            await eventSink.PublishStateAsync("thinking", sessionCt).ConfigureAwait(false);

            var chat = await openChatAsync(
                (tool, token) =>
                {
                    callRecord?.UsedTools([tool.Name]);
                    return eventSink.PublishToolAsync(tool.CallId, tool.Name, tool.Status, tool.Label, token);
                },
                ct).ConfigureAwait(false);

            var messages = BuildMessages(chat, prompt, instructions);
            var pending = new StringBuilder();
            var fullReply = new StringBuilder();
            var sentences = Channel.CreateBounded<string>(new BoundedChannelOptions(8)
            {
                SingleReader = true,
                SingleWriter = true,
            });

            var ttsTask = Task.Run(async () =>
            {
                await foreach (var sentence in sentences.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    await SynthesizeAndPublishAsync(sentence, ct, sessionCt).ConfigureAwait(false);
                }
            }, ct);

            var emittedFirstChunk = false;
            try
            {
                await foreach (var update in chat.GetStreamingResponseAsync(messages, options: null, ct).ConfigureAwait(false))
                {
                    ct.ThrowIfCancellationRequested();
                    var delta = update.Text;
                    if (string.IsNullOrEmpty(delta))
                    {
                        continue;
                    }

                    fullReply.Append(delta);
                    pending.Append(delta);

                    if (transcripts is not null)
                    {
                        await transcripts.WriteAsync(
                            new TranscriptSegment(
                                replyTurnId,
                                ICallTranscript.AssistantSpeakerId,
                                agentDisplayName,
                                fullReply.ToString().Trim(),
                                IsFinal: false,
                                _clock.GetUtcNow(),
                                SenderIdentity: agentIdentity),
                            ct).ConfigureAwait(false);
                    }

                    foreach (var sentence in SentenceChunker.Complete(pending, allowFirstClauseSplit: !emittedFirstChunk))
                    {
                        emittedFirstChunk = true;
                        await sentences.Writer.WriteAsync(sentence, ct).ConfigureAwait(false);
                    }
                }

                var remainder = pending.ToString().Trim();
                if (remainder.Length > 0)
                {
                    await sentences.Writer.WriteAsync(remainder, ct).ConfigureAwait(false);
                }

                sentences.Writer.TryComplete();
                await ttsTask.ConfigureAwait(false);
            }
            catch
            {
                sentences.Writer.TryComplete();
                throw;
            }

            var finalText = fullReply.ToString().Trim();
            if (finalText.Length > 0)
            {
                callRecord?.Replied(finalText);
                if (chat is not Conversations.ConversationChatClient)
                {
                    lock (_gate)
                    {
                        _standaloneHistory.Add(new ChatMessage(ChatRole.User, prompt));
                        _standaloneHistory.Add(new ChatMessage(ChatRole.Assistant, finalText));
                    }
                }

                if (transcripts is not null)
                {
                    await transcripts.WriteAsync(
                        new TranscriptSegment(
                            replyTurnId,
                            ICallTranscript.AssistantSpeakerId,
                            agentDisplayName,
                            finalText,
                            IsFinal: true,
                            _clock.GetUtcNow(),
                            SenderIdentity: agentIdentity),
                        sessionCt).ConfigureAwait(false);
                }
            }

            lock (_gate)
            {
                if (ReferenceEquals(_activeTurnCts, turnCts))
                {
                    _speaking = false;
                }
            }

            await eventSink.PublishStateAsync("listening", sessionCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Interrupted by barge-in or session teardown.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cascaded voice turn failed.");
            await eventSink.PublishErrorAsync(ex.Message, CancellationToken.None).ConfigureAwait(false);
            if (!sessionCt.IsCancellationRequested)
            {
                await eventSink.PublishStateAsync("listening", CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_activeTurnCts, turnCts))
                {
                    _activeTurnCts = null;
                    _speaking = false;
                }
            }
        }
    }

    private async Task SynthesizeAndPublishAsync(string sentence, CancellationToken turnCt, CancellationToken sessionCt)
    {
        turnCt.ThrowIfCancellationRequested();
        var ttsOptions = string.IsNullOrWhiteSpace(voiceId) ? null : new TextToSpeechOptions { VoiceId = voiceId };
        var response = await speak.GetAudioAsync(sentence, ttsOptions, turnCt).ConfigureAwait(false);
        turnCt.ThrowIfCancellationRequested();

        var data = response.Contents.OfType<DataContent>().FirstOrDefault(static c => !c.Data.IsEmpty);
        if (data is null)
        {
            return;
        }

        var pcm = VoiceAudioDecoder.DecodeToMonoPcm16(data, OutputSampleRate);
        if (pcm.Length < 2)
        {
            return;
        }

        bool becameSpeaking;
        lock (_gate)
        {
            becameSpeaking = !_speaking;
            _speaking = true;
        }

        if (becameSpeaking)
        {
            await eventSink.PublishStateAsync("speaking", sessionCt).ConfigureAwait(false);
        }

        var chunkIndex = 0;
        for (var offset = 0; offset < pcm.Length; offset += PcmChunkBytes)
        {
            turnCt.ThrowIfCancellationRequested();

            var chunkLen = Math.Min(PcmChunkBytes, pcm.Length - offset);
            // Ensure even byte count for 16-bit PCM samples.
            chunkLen &= ~1;
            if (chunkLen <= 0)
            {
                break;
            }

            var chunk = new byte[chunkLen];
            Buffer.BlockCopy(pcm, offset, chunk, 0, chunkLen);

            var chunkStart = _clock.GetTimestamp();
            await audioOutput.PublishPcmAsync(chunk, turnCt).ConfigureAwait(false);

            if (offset + chunkLen < pcm.Length && chunkIndex >= PrebufferChunkCount)
            {
                var elapsed = _clock.GetElapsedTime(chunkStart);
                var remaining = PcmChunkDuration - elapsed;
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, _clock, turnCt).ConfigureAwait(false);
                }
            }

            chunkIndex++;
        }
    }

    private List<ChatMessage> BuildMessages(IChatClient chat, string prompt, string? instructions)
    {
        if (chat is Conversations.ConversationChatClient)
        {
            return [new ChatMessage(ChatRole.User, prompt)];
        }

        lock (_gate)
        {
            var list = new List<ChatMessage>(_standaloneHistory.Count + 2);
            if (!string.IsNullOrWhiteSpace(instructions))
            {
                list.Add(new ChatMessage(ChatRole.System, instructions));
            }
            list.AddRange(_standaloneHistory);
            list.Add(new ChatMessage(ChatRole.User, prompt));
            return list;
        }
    }

    private static void CancelSafe(CancellationTokenSource? cts)
    {
        if (cts is null) { return; }
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }
}
