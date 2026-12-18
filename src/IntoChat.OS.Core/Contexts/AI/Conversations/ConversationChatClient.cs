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

// Thin IChatClient adapter over IConversation (Voice and DevUI).
public sealed partial class ConversationChatClient : IChatClient
{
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

    public static IChatClient PerTurn(
        Func<CancellationToken, Task<(IConversation Conversation, ISignalWatch Watch)>> open,
        ILogger<ConversationChatClient>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        return new ConversationChatClient(open, onToolEvent: null, ResponseModality.Text, logger);
    }

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false)) { updates.Add(update); }
        return updates.ToChatResponse();
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var text = messages.LastOrDefault(static m => m.Role == ChatRole.User)?.Text;
        if (string.IsNullOrWhiteSpace(text)) { yield break; }

        var (conversation, watch) = await _open(cancellationToken).ConfigureAwait(false);
        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var events = Channel.CreateUnbounded<object>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        var deltaReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var changedReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deltaPump = PumpAsync<TextDelta>(conversation, watch, deltaReady, events.Writer, streamCts.Token);
        var changedPump = PumpAsync<ConversationChanged>(conversation, watch, changedReady, events.Writer, streamCts.Token);

        var sayStarted = false;
        var completed = false;
        var stopRequested = 0;
        Task StopOnceAsync() => Interlocked.Exchange(ref stopRequested, 1) == 0 ? StopBestEffortAsync(conversation) : Task.CompletedTask;
        using var cancelReg = cancellationToken.Register(() => { if (Volatile.Read(ref sayStarted) && !Volatile.Read(ref completed)) { _ = StopOnceAsync(); } });

        try
        {
            await Task.WhenAll(deltaReady.Task, changedReady.Task).WaitAsync(cancellationToken).ConfigureAwait(false);
            var initialView = await conversation.Read().WaitAsync(cancellationToken).ConfigureAwait(false);
            var since = initialView.Revision;
            var isVoice = _modality == ResponseModality.Voice;
            var voiceMsgId = isVoice ? $"{VoiceSpeechSanitizer.VoiceMessageIdPrefix}{Guid.NewGuid():N}" : null;
            using var voiceScope = isVoice ? VoiceSpeechSanitizer.BeginVoiceTurnScope(initialView.Id.Value is { Length: > 0 } id ? $"conversations/{id}" : null) : null;

            var runId = await conversation.Say(text, messageId: voiceMsgId).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (runId is null) { Volatile.Write(ref completed, true); yield break; }
            Volatile.Write(ref sayStarted, true);
            if (cancellationToken.IsCancellationRequested) { await StopOnceAsync().ConfigureAwait(false); cancellationToken.ThrowIfCancellationRequested(); }

            events.Writer.TryWrite(Check);
            var replyEntry = EntryIds.Reply(runId);
            var emittedLength = 0;
            Said? finalReply = null;
            HashSet<string> startedTools = new(StringComparer.Ordinal), finishedTools = new(StringComparer.Ordinal);

            await foreach (var item in events.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                var delta = item as TextDelta;
                if (delta is not null && delta.Entry != replyEntry) { continue; }
                if (delta is null || delta.At > emittedLength)
                {
                    var view = await conversation.Read(since).WaitAsync(cancellationToken).ConfigureAwait(false);
                    if (view.Revision > since) { since = view.Revision; }
                    var ours = view.Entries.Where(e => EntryIds.RunOf(e.Id) == runId).ToArray();
                    finalReply = ours.OfType<Said>().LastOrDefault(e => e.Id == replyEntry) ?? finalReply;
                    foreach (var entry in ours)
                    {
                        if (entry is Called c && startedTools.Add(c.Id.Value))
                        {
                            yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent($"Using {c.Tool} {c.ArgsJson}")]);
                            if (_onToolEvent is not null) { await _onToolEvent(new TalkTool(EntryIds.CallOf(c.Id) ?? c.Id.Value, c.Tool, "running", FormatToolLabel(c.Tool)), cancellationToken).ConfigureAwait(false); }
                        }
                        else if (entry is Returned r && finishedTools.Add(r.Id.Value))
                        {
                            if (!r.Ok) { yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent($"{r.Tool} failed: {r.ResultJson}")]); }
                            if (_onToolEvent is not null) { await _onToolEvent(new TalkTool(EntryIds.CallOf(r.Id) ?? r.Id.Value, r.Tool, r.Ok ? "done" : "failed", FormatToolLabel(r.Tool)), cancellationToken).ConfigureAwait(false); }
                        }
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
                        if (rest is { Length: > 0 } && rest.Length > emittedLength) { yield return new ChatResponseUpdate(ChatRole.Assistant, rest[emittedLength..]); }
                        Volatile.Write(ref completed, true);
                        if (finalReply is null && closed.Status is AgentRunStatus.Failed or AgentRunStatus.Interrupted) { throw new InvalidOperationException(closed.Error ?? "Conversation turn failed."); }
                        yield break;
                    }
                }
                if (delta is not null && delta.At <= emittedLength && delta.At + delta.Delta.Length > emittedLength)
                {
                    var slice = delta.At == emittedLength ? delta.Delta : delta.Delta[(emittedLength - delta.At)..];
                    if (slice.Length > 0) { yield return new ChatResponseUpdate(ChatRole.Assistant, slice); emittedLength = delta.At + delta.Delta.Length; }
                }
            }
        }
        finally
        {
            if (Volatile.Read(ref sayStarted) && !Volatile.Read(ref completed)) { await StopOnceAsync().ConfigureAwait(false); }
            await streamCts.CancelAsync().ConfigureAwait(false);
            try { await Task.WhenAll(deltaPump, changedPump).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception error) { LogPumpShutdownFailed(_logger, error); }
        }
    }

    private async Task PumpAsync<TSignal>(IConversation conversation, ISignalWatch watch, TaskCompletionSource ready, ChannelWriter<object> writer, CancellationToken ct) where TSignal : Signal
    {
        try
        {
            await foreach (var signal in watch.On<TSignal>(conversation, () => { ready.TrySetResult(); return Task.CompletedTask; }, ct).ConfigureAwait(false)) { writer.TryWrite(signal); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { ready.TrySetCanceled(ct); }
        catch (Exception error) { LogSignalWatchFailed(_logger, error); ready.TrySetException(error); writer.TryComplete(error); }
    }

    private async Task StopBestEffortAsync(IConversation conversation)
    {
        try { await conversation.Stop().ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException) { LogStopFailed(_logger, error); }
    }

    internal static string FormatToolLabel(string toolName)
        => string.IsNullOrWhiteSpace(toolName) ? "Tool" : char.ToUpperInvariant(toolName.Trim()[0]) + toolName.Trim()[1..].Replace('_', ' ').Replace('-', ' ');

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() { }

    [LoggerMessage(Level = LogLevel.Warning, Message = "watching conversation signals for a conversation turn")]
    private static partial void LogSignalWatchFailed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "stopping conversation run after the turn was cancelled")]
    private static partial void LogStopFailed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "shutting down conversation signal watch pump")]
    private static partial void LogPumpShutdownFailed(ILogger logger, Exception exception);
}
