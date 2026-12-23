using System.Runtime.CompilerServices;
using System.Threading.Channels;
using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Signals.Watch;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI.Conversations;

public sealed partial class ConversationChatClient : IChatClient
{
    private const int EventChannelCapacity = 256;
    private readonly Func<CancellationToken, Task<(ChatThreadHandle Conversation, ISignalWatch Watch)>> _open;
    private readonly Func<ConversationToolEvent, CancellationToken, Task>? _onToolEvent;
    private readonly AiResponseModality _modality;
    private readonly ILogger _logger;

    private ConversationChatClient(
        Func<CancellationToken, Task<(ChatThreadHandle Conversation, ISignalWatch Watch)>> open,
        Func<ConversationToolEvent, CancellationToken, Task>? onToolEvent,
        AiResponseModality modality,
        ILogger<ConversationChatClient>? logger = null)
    {
        _open = open;
        _onToolEvent = onToolEvent;
        _modality = modality;
        _logger = (ILogger?)logger ?? NullLogger<ConversationChatClient>.Instance;
    }

    internal ConversationChatClient(
        ChatThreadHandle conversation,
        ISignalWatch watch,
        Func<ConversationToolEvent, CancellationToken, Task>? onToolEvent = null,
        ILogger<ConversationChatClient>? logger = null,
        AiResponseModality modality = AiResponseModality.Voice)
        : this(_ => Task.FromResult((conversation, watch)), onToolEvent, modality, logger)
    {
        ArgumentNullException.ThrowIfNull(watch);
    }

    public AiResponseModality Modality => _modality;

    public static IChatClient PerTurn(Func<CancellationToken, Task<(ChatThreadHandle Conversation, ISignalWatch Watch)>> open, ILogger<ConversationChatClient>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        return new ConversationChatClient(open, onToolEvent: null, AiResponseModality.Text, logger);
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
        var events = Channel.CreateBounded<object>(new BoundedChannelOptions(EventChannelCapacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false });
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
            var voiceMsgId = _modality == AiResponseModality.Voice ? $"voice:{Guid.NewGuid():N}" : null;
            var since = (await conversation.ReadAsync(ct: cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false)).Revision;
            var runId = await conversation.SayAsync(text, messageId: voiceMsgId, ct: cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (runId is null) { Volatile.Write(ref completed, true); yield break; }
            Volatile.Write(ref sayStarted, true);
            if (cancellationToken.IsCancellationRequested) { await StopOnceAsync().ConfigureAwait(false); cancellationToken.ThrowIfCancellationRequested(); }

            await foreach (var update in ConversationChatClientStream.StreamRunEventsAsync(conversation, events.Reader, events.Writer, runId, since, () => Volatile.Write(ref completed, true), _onToolEvent, cancellationToken).ConfigureAwait(false))
            {
                yield return update;
            }
        }
        finally
        {
            if (Volatile.Read(ref sayStarted) && !Volatile.Read(ref completed)) { await StopOnceAsync().ConfigureAwait(false); }
            await streamCts.CancelAsync().ConfigureAwait(false);
            await AwaitPumpsAsync(deltaPump, changedPump).ConfigureAwait(false);
        }
    }

    internal static string FormatToolLabel(string toolName)
        => string.IsNullOrWhiteSpace(toolName) ? "Tool" : char.ToUpperInvariant(toolName.Trim()[0]) + toolName.Trim()[1..].Replace('_', ' ').Replace('-', ' ');

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() { }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Forwards watch pump failure to TaskCompletionSource and ChannelWriter consumers.")]
    private async Task PumpAsync<TSignal>(ChatThreadHandle conversation, ISignalWatch watch, TaskCompletionSource ready, ChannelWriter<object> writer, CancellationToken ct) where TSignal : Signal
    {
        try
        {
            await foreach (var signal in watch.On<TSignal>(conversation.Id, () => { ready.TrySetResult(); return Task.CompletedTask; }, ct).ConfigureAwait(false))
            {
                await writer.WriteAsync(signal, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { ready.TrySetCanceled(ct); }
        catch (Exception error) { LogSignalWatchFailed(_logger, error); ready.TrySetException(error); writer.TryComplete(error); }
    }

    private async Task StopBestEffortAsync(ChatThreadHandle conversation)
    {
        try { await conversation.StopAsync().ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException) { LogStopFailed(_logger, error); }
    }

    private async Task AwaitPumpsAsync(Task deltaPump, Task changedPump)
    {
        try { await Task.WhenAll(deltaPump, changedPump).ConfigureAwait(false); }
        catch (OperationCanceledException) { _logger.LogDebug("Conversation signal watch pump cancelled."); }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException or Orleans.Runtime.OrleansException) { LogPumpShutdownFailed(_logger, error); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "watching conversation signals for a conversation turn")]
    private static partial void LogSignalWatchFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "stopping conversation run after the turn was cancelled")]
    private static partial void LogStopFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "shutting down conversation signal watch pump")]
    private static partial void LogPumpShutdownFailed(ILogger logger, Exception exception);
}
