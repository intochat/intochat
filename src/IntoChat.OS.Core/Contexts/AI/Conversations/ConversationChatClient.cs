using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Signals.Watch;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Conversations;

// The one IChatClient over a conversation (voice and DevUI): a turn is IConversation.Say, and the client follows exactly the run
// Say returns. It streams that run's TextDelta, heals gaps with Read, reports its tool calls as reasoning updates, and ends when
// the run closes. Cancelling the stream stops the run.
public sealed partial class ConversationChatClient : IChatClient
{
    // Marks "read and check the run now", queued once right after Say so a run that already closed (a messageId repeat) still ends.
    private static readonly object Check = new();

    private readonly Func<CancellationToken, Task<(IConversation Conversation, ISignalWatch Watch)>> _open;
    private readonly Func<TalkTool, CancellationToken, Task>? _onToolEvent;
    private readonly ResponseModality _modality;
    private readonly ILogger _logger;

    private ConversationChatClient(
        Func<CancellationToken, Task<(IConversation Conversation, ISignalWatch Watch)>> open,
        Func<TalkTool, CancellationToken, Task>? onToolEvent,
        ResponseModality modality,
        ILogger<ConversationChatClient>? logger = null)
    {
        _open = open;
        _onToolEvent = onToolEvent;
        _modality = modality;
        _logger = (ILogger?)logger ?? NullLogger<ConversationChatClient>.Instance;
    }

    internal ConversationChatClient(
        IConversation conversation,
        ISignalWatch watch,
        Func<TalkTool, CancellationToken, Task>? onToolEvent = null,
        ILogger<ConversationChatClient>? logger = null,
        ResponseModality modality = ResponseModality.Voice)
        : this(_ => Task.FromResult((conversation, watch)), onToolEvent, modality, logger)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(watch);
    }

    public ResponseModality Modality => _modality;

    // A client whose conversation is resolved for each turn, for hosts that serve whoever is calling (DevUI's current conversation).
    public static IChatClient PerTurn(
        Func<CancellationToken, Task<(IConversation Conversation, ISignalWatch Watch)>> open,
        ILogger<ConversationChatClient>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        return new ConversationChatClient(open, onToolEvent: null, ResponseModality.Text, logger);
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            updates.Add(update);
        }

        return updates.ToChatResponse();
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var text = messages.LastOrDefault(static m => m.Role == ChatRole.User)?.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            yield break;
        }

        var (conversation, watch) = await _open(cancellationToken).ConfigureAwait(false);
        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var events = Channel.CreateUnbounded<object>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });

        var deltaReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var changedReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var deltaPump = PumpAsync<TextDelta>(conversation, watch, deltaReady, events.Writer, streamCts.Token);
        var changedPump = PumpAsync<ConversationChanged>(conversation, watch, changedReady, events.Writer, streamCts.Token);

        var sayStarted = false;
        var completed = false;
        var stopRequested = 0;

        Task StopOnceAsync()
        {
            if (Interlocked.Exchange(ref stopRequested, 1) != 0)
            {
                return Task.CompletedTask;
            }

            return StopConversationBestEffortAsync(conversation);
        }

        using var cancelRegistration = cancellationToken.Register(() =>
        {
            if (Volatile.Read(ref sayStarted) && !Volatile.Read(ref completed))
            {
                _ = StopOnceAsync();
            }
        });

        try
        {
            await Task.WhenAll(deltaReady.Task, changedReady.Task).WaitAsync(cancellationToken).ConfigureAwait(false);

            var initialView = await conversation.Read().WaitAsync(cancellationToken).ConfigureAwait(false);
            var since = initialView.Revision;
            var isVoice = _modality == ResponseModality.Voice;
            var voiceMessageId = isVoice ? $"{VoiceSpeechSanitizer.VoiceMessageIdPrefix}{Guid.NewGuid():N}" : null;
            using var voiceTurnScope = isVoice
                ? VoiceSpeechSanitizer.BeginVoiceTurnScope(
                    initialView.Id.Value is { Length: > 0 } convId ? $"conversations/{convId}" : null)
                : null;
            var runId = await conversation.Say(text, messageId: voiceMessageId).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (runId is null)
            {
                // A shared thread starts no owner run, so there is no turn to follow.
                Volatile.Write(ref completed, true);
                yield break;
            }

            Volatile.Write(ref sayStarted, true);
            if (cancellationToken.IsCancellationRequested)
            {
                await StopOnceAsync().ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }

            events.Writer.TryWrite(Check);
            var replyEntry = EntryIds.Reply(runId);
            var emittedLength = 0;
            Said? finalReply = null;
            var emittedToolStarts = new HashSet<string>(StringComparer.Ordinal);
            var emittedToolFinishes = new HashSet<string>(StringComparer.Ordinal);

            await foreach (var item in events.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                var delta = item as TextDelta;
                if (delta is not null && delta.Entry != replyEntry)
                {
                    continue;
                }

                if (delta is null || delta.At > emittedLength)
                {
                    var view = await conversation.Read(since).WaitAsync(cancellationToken).ConfigureAwait(false);
                    if (view.Revision > since) { since = view.Revision; }
                    var ours = view.Entries.Where(e => EntryIds.RunOf(e.Id) == runId).ToArray();
                    finalReply = ours.OfType<Said>().LastOrDefault(e => e.Id == replyEntry) ?? finalReply;
                    foreach (var update in await ToolUpdatesAsync(ours, emittedToolStarts, emittedToolFinishes, cancellationToken).ConfigureAwait(false))
                    {
                        yield return update;
                    }

                    if (view.Active is { } active && active.RunId == runId)
                    {
                        if (active.Reply is { Length: > 0 } stored && stored.Length > emittedLength)
                        {
                            yield return new ChatResponseUpdate(ChatRole.Assistant, stored[emittedLength..]);
                            emittedLength = stored.Length;
                        }
                    }
                    else if (view.Runs.LastOrDefault(r => r.RunId == runId) is { } closed)
                    {
                        var rest = finalReply?.Text ?? closed.Reply;
                        if (rest is { Length: > 0 } && rest.Length > emittedLength)
                        {
                            yield return new ChatResponseUpdate(ChatRole.Assistant, rest[emittedLength..]);
                        }

                        Volatile.Write(ref completed, true);
                        if (finalReply is null && closed.Status is AgentRunStatus.Failed or AgentRunStatus.Interrupted)
                        {
                            throw new InvalidOperationException(closed.Error ?? "Conversation turn failed.");
                        }

                        yield break;
                    }
                }

                if (delta is not null && delta.At <= emittedLength && delta.At + delta.Delta.Length > emittedLength)
                {
                    var slice = delta.At == emittedLength ? delta.Delta : delta.Delta[(emittedLength - delta.At)..];
                    if (slice.Length > 0)
                    {
                        yield return new ChatResponseUpdate(ChatRole.Assistant, slice);
                        emittedLength = delta.At + delta.Delta.Length;
                    }
                }
            }
        }
        finally
        {
            if (Volatile.Read(ref sayStarted) && !Volatile.Read(ref completed))
            {
                await StopOnceAsync().ConfigureAwait(false);
            }

            await streamCts.CancelAsync().ConfigureAwait(false);
            await AwaitPumpAsync(deltaPump).ConfigureAwait(false);
            await AwaitPumpAsync(changedPump).ConfigureAwait(false);
        }
    }

    private async Task PumpAsync<TSignal>(
        IConversation conversation,
        ISignalWatch watch,
        TaskCompletionSource ready,
        ChannelWriter<object> writer,
        CancellationToken ct) where TSignal : Signal
    {
        try
        {
            await foreach (var signal in watch.On<TSignal>(conversation, () =>
            {
                ready.TrySetResult();
                return Task.CompletedTask;
            }, ct).ConfigureAwait(false))
            {
                writer.TryWrite(signal);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            ready.TrySetCanceled(ct);
        }
        catch (Exception error)
        {
            Warn_watching_conversation_signals_for_a_(_logger, error);
            ready.TrySetException(error);
            writer.TryComplete(error);
        }
    }

    private async Task StopConversationBestEffortAsync(IConversation conversation)
    {
        try
        {
            await conversation.Stop().ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_stopping_conversation_run_after_the_(_logger, error);
        }
    }

    private async Task AwaitPumpAsync(Task pump)
    {
        try
        {
            await pump.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Warn_shutting_down_conversation_signal_wa(_logger, error);
        }
    }

    // The run's tool calls as reasoning updates (shown by DevUI, ignored by Text) and, for voice, as TalkTool events.
    private async Task<List<ChatResponseUpdate>> ToolUpdatesAsync(
        ConversationEntry[] entries,
        HashSet<string> emittedStarts,
        HashSet<string> emittedFinishes,
        CancellationToken ct)
    {
        var updates = new List<ChatResponseUpdate>();
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case Called called when emittedStarts.Add(called.Id.Value):
                    updates.Add(new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent($"Using {called.Tool} {called.ArgsJson}")]));
                    await ToolEventAsync(new TalkTool(EntryIds.CallOf(called.Id) ?? called.Id.Value, called.Tool, "running", FormatToolLabel(called.Tool)), ct).ConfigureAwait(false);
                    break;

                case Returned returned when emittedFinishes.Add(returned.Id.Value):
                    if (!returned.Ok)
                    {
                        updates.Add(new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent($"{returned.Tool} failed: {returned.ResultJson}")]));
                    }

                    await ToolEventAsync(new TalkTool(EntryIds.CallOf(returned.Id) ?? returned.Id.Value, returned.Tool, returned.Ok ? "done" : "failed", FormatToolLabel(returned.Tool)), ct).ConfigureAwait(false);
                    break;
            }
        }

        return updates;
    }

    private Task ToolEventAsync(TalkTool tool, CancellationToken ct)
        => _onToolEvent is null ? Task.CompletedTask : _onToolEvent(tool, ct);

    internal static string FormatToolLabel(string toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return "Tool";
        }

        var normalized = toolName.Trim().Replace('_', ' ').Replace('-', ' ');
        return char.ToUpperInvariant(normalized[0]) + normalized[1..];
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() { }

    [LoggerMessage(Level = LogLevel.Warning, Message = "watching conversation signals for a conversation turn")]
    private static partial void Warn_watching_conversation_signals_for_a_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "stopping conversation run after the turn was cancelled")]
    private static partial void Warn_stopping_conversation_run_after_the_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "shutting down conversation signal watch pump")]
    private static partial void Warn_shutting_down_conversation_signal_wa(ILogger logger, Exception exception);
}
