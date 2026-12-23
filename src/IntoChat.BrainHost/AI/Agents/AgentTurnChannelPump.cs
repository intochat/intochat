using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance.Application;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Agents;

internal static class AgentTurnChannelPump
{
    public const int Capacity = 256;

    public static Channel<(AgentTurnEvent Event, TaskCompletionSource? Ack)> CreateChannel()
        => Channel.CreateBounded<(AgentTurnEvent Event, TaskCompletionSource? Ack)>(
            new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false });

    public static async Task EmitAckAsync(ChannelWriter<(AgentTurnEvent Event, TaskCompletionSource? Ack)> writer, AgentTurnEvent ev, CancellationToken token)
    {
        var ack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await writer.WriteAsync((ev, ack), token).ConfigureAwait(false);
        await ack.Task.WaitAsync(token).ConfigureAwait(false);
    }

    public static async ValueTask EmitBufferedAsync(ChannelWriter<(AgentTurnEvent Event, TaskCompletionSource? Ack)> writer, AgentTurnEvent ev, CancellationToken token)
    {
        if (!writer.TryWrite((ev, null)))
        {
            await writer.WriteAsync((ev, null), token).ConfigureAwait(false);
        }
    }

    public static async Task RunAgentTaskAsync(
        ChatClientAgent agent,
        ChatMessage inputMessage,
        bool streaming,
        ResonanceContextProvider provider,
        ChannelWriter<(AgentTurnEvent Event, TaskCompletionSource? Ack)> writer,
        Func<AgentTurnEvent, CancellationToken, ValueTask> emitBufferedAsync,
        Activity? turn,
        CancellationToken runCt)
    {
        if (turn is not null) { Activity.Current = turn; }
        var modelStart = Stopwatch.GetTimestamp();
        var firstTokenRecorded = false;
        ValueTask EmitTextAsync(string? text, string? modelId)
        {
            if (string.IsNullOrEmpty(text) || modelId?.StartsWith("gi-system1:", StringComparison.Ordinal) == true) { return ValueTask.CompletedTask; }
            if (!firstTokenRecorded) { firstTokenRecorded = true; AgentTelemetry.FirstToken(turn ?? Activity.Current, Stopwatch.GetElapsedTime(modelStart)); }
            return emitBufferedAsync(new AgentTurnEvent.TextChunk(text), runCt);
        }

        try
        {
            var session = await agent.CreateSessionAsync(runCt).ConfigureAwait(false);
            var finalResponse = await RunAgentSessionAsync(agent, inputMessage, session, streaming, EmitTextAsync, runCt).ConfigureAwait(false);
            runCt.ThrowIfCancellationRequested();
            ValidateAgentResponse(finalResponse);
            var usage = finalResponse.Usage;
            await emitBufferedAsync(new AgentTurnEvent.Completed(
                [.. finalResponse.Messages.Select(InferenceMapping.FromChatMessage)],
                usage is null ? null : new(usage.InputTokenCount, usage.OutputTokenCount, usage.TotalTokenCount))
            { GiReceipt = provider.CurrentReceipt }, runCt).ConfigureAwait(false);
            await emitBufferedAsync(new AgentTurnEvent.Finished(), runCt).ConfigureAwait(false);
        }
        finally { writer.TryComplete(); }
    }

    private static async Task<ChatResponse> RunAgentSessionAsync(
        ChatClientAgent agent, ChatMessage inputMessage, AgentSession session, bool streaming,
        Func<string?, string?, ValueTask> emitTextAsync, CancellationToken runCt)
    {
        if (!streaming)
        {
            var agentResponse = await agent.RunAsync([inputMessage], session, options: null, runCt).ConfigureAwait(false);
            var response = new ChatResponse([.. agentResponse.Messages]) { Usage = agentResponse.Usage };
            await emitTextAsync(StripToolCallMarkup(response.Text), response.ModelId).ConfigureAwait(false);
            return response;
        }

        var updates = new List<AgentResponseUpdate>();
        await foreach (var update in agent.RunStreamingAsync([inputMessage], session, options: null, runCt).ConfigureAwait(false))
        {
            updates.Add(update);
            await emitTextAsync(StripToolCallMarkup(update.Text), update.AsChatResponseUpdate().ModelId).ConfigureAwait(false);
        }

        return updates.Select(static u => u.AsChatResponseUpdate()).ToChatResponse();
    }

    internal static string StripToolCallMarkup(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("<tool_call", StringComparison.OrdinalIgnoreCase)) { return text ?? string.Empty; }
        var pattern = "<tool_call\\b[^>]*>[\\s\\S]*?(?:</" + "tool_call>|$)";
        return System.Text.RegularExpressions.Regex.Replace(text, pattern, string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
    }

    private static void ValidateAgentResponse(ChatResponse finalResponse)
    {
        if (finalResponse.Messages.Count == 0)
        {
            throw new InvalidOperationException("The provider returned no messages.");
        }

        if (finalResponse.Messages.LastOrDefault()?.Contents.OfType<FunctionCallContent>().Any() == true)
        {
            finalResponse.Messages.Add(new ChatMessage(ChatRole.Assistant, "[Reached step budget for this turn; send 'continue' to resume from current progress.]"));
        }
    }

    public static async IAsyncEnumerable<AgentTurnEvent> DrainChannelAsync(
        Channel<(AgentTurnEvent Event, TaskCompletionSource? Ack)> channel,
        Task runTask,
        CancellationTokenSource runCts,
        ILogger logger,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var runTaskAwaited = false;
        TaskCompletionSource? pendingAck = null;
        try
        {
            while (await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                while (channel.Reader.TryRead(out var item))
                {
                    pendingAck = item.Ack;
                    yield return item.Event;
                    pendingAck?.TrySetResult();
                    pendingAck = null;
                }
            }

            runTaskAwaited = true;
            await runTask.ConfigureAwait(false);
        }
        finally
        {
            pendingAck?.TrySetCanceled(CancellationToken.None);
            await runCts.CancelAsync().ConfigureAwait(false);
            await AwaitRunCleanupAsync(runTask, runTaskAwaited, logger).ConfigureAwait(false);
        }
    }

    private static async Task AwaitRunCleanupAsync(Task runTask, bool runTaskAwaited, ILogger logger)
    {
        if (runTaskAwaited) { return; }
        try { await runTask.ConfigureAwait(false); }
        catch (OperationCanceledException) { logger.LogDebug("Background ChatClientAgent turn cleanup cancelled."); }
        catch (Exception ex) { logger.LogDebug(ex, "Background ChatClientAgent turn cleanup faulted."); }
    }
}
