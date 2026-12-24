using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Agents;

internal sealed partial class ToolCallRecoveryChatClient(IChatClient inner, ILogger? logger = null) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (options?.Tools is not { Count: > 0 } tools)
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }

        var opts = ToolCallRecoveryParser.ClampSampling(options);
        var resp = await base.GetResponseAsync(messages, opts, cancellationToken).ConfigureAwait(false);
        var msg = resp.Messages.LastOrDefault(static m => m.Role == ChatRole.Assistant);
        if (msg is null || msg.Contents.OfType<FunctionCallContent>().Any() || string.IsNullOrWhiteSpace(msg.Text))
        {
            return resp;
        }

        if (ToolCallRecoveryParser.TryRecover(msg.Text, tools, LogMalformedPseudoToolCallJson, out var calls, out var clean))
        {
            ToolCallRecoveryParser.Apply(msg, calls, clean);
            resp.FinishReason = ChatFinishReason.ToolCalls;
            return resp;
        }

        if (!ToolCallRecoveryParser.IsBareToolNameOrPseudoCall(msg.Text, tools)) { return resp; }
        LogRetryingResponseRecovery();
        var retry = await base.GetResponseAsync([.. messages, msg, ToolCallRecoveryParser.Feedback(tools)], opts, cancellationToken).ConfigureAwait(false);
        ToolCallRecoveryParser.ApplyRetryRecovery(retry, tools, LogMalformedPseudoToolCallJson);
        if (retry.Messages.LastOrDefault(static m => m.Role == ChatRole.Assistant)?.Contents.OfType<FunctionCallContent>().Any() == true)
        {
            retry.FinishReason = ChatFinishReason.ToolCalls;
        }
        return retry;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (options?.Tools is not { Count: > 0 } tools)
        {
            await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false)) { yield return update; }
            yield break;
        }

        var opts = ToolCallRecoveryParser.ClampSampling(options);
        var attempt1 = await BufferStreamingPassAsync(messages, opts, cancellationToken).ConfigureAwait(false);
        if (ToolCallRecoveryParser.TryBuildRecoveredUpdates(attempt1, tools, LogMalformedPseudoToolCallJson, out var firstUpdates))
        {
            foreach (var update in firstUpdates) { yield return update; }
            yield break;
        }

        LogRetryingStreamingRecovery();
        var attempt2 = await BufferStreamingPassAsync([.. messages, new(ChatRole.Assistant, attempt1.Text), ToolCallRecoveryParser.Feedback(tools)], opts, cancellationToken).ConfigureAwait(false);
        foreach (var update in ToolCallRecoveryParser.ResolveSecondStreamingPass(attempt2, tools, LogMalformedPseudoToolCallJson)) { yield return update; }
    }

    internal static bool IsBareToolNameOrPseudoCall(string text, IList<AITool> tools)
        => ToolCallRecoveryParser.IsBareToolNameOrPseudoCall(text, tools);

    internal static ChatOptions ClampSampling(ChatOptions options)
        => ToolCallRecoveryParser.ClampSampling(options);

    private async Task<(List<ChatResponseUpdate> Updates, string Text, bool HasCall)> BufferStreamingPassAsync(
        IEnumerable<ChatMessage> messages, ChatOptions opts, CancellationToken cancellationToken)
    {
        var updates = new List<ChatResponseUpdate>();
        var sb = new StringBuilder();
        var hasCall = false;
        await foreach (var u in base.GetStreamingResponseAsync(messages, opts, cancellationToken).ConfigureAwait(false))
        {
            hasCall |= u.Contents.OfType<FunctionCallContent>().Any();
            if (!string.IsNullOrEmpty(u.Text)) { sb.Append(u.Text); }
            updates.Add(u);
        }

        return (updates, sb.ToString(), hasCall);
    }

    private void LogRetryingResponseRecovery() { if (logger is not null) { LogResponseRecoveryRetry(logger); } }
    private void LogRetryingStreamingRecovery() { if (logger is not null) { LogStreamRecoveryRetry(logger); } }
    private void LogMalformedPseudoToolCallJson(Exception exception) { if (logger is not null) { LogMalformedRecoveredToolCall(logger, exception); } }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Local model emitted unmounted pseudo-call or bare tool name; retrying once with tool_unavailable feedback.")]
    private static partial void LogResponseRecoveryRetry(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Local model emitted unmounted pseudo-call or bare tool name in stream; retrying once with tool_unavailable feedback.")]
    private static partial void LogStreamRecoveryRetry(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Failed to parse pseudo-tool call JSON block during tool call recovery.")]
    private static partial void LogMalformedRecoveredToolCall(ILogger logger, Exception exception);
}
