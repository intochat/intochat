using System.Runtime.CompilerServices;
using DigitalBrain.Access;
using IntoChat.OS.Modules.AI.Agents;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal sealed class SystemOneFastPathChatClient(
    IChatClient innerClient,
    ResonanceContextProvider resonanceProvider,
    IServiceProvider? scopedServices,
    EdgeAuthority? edge,
    Caller? capturedCaller,
    string conversationKey,
    string replyId,
    AgentDefinition? seated,
    Func<AgentTurnEvent, CancellationToken, Task>? onEventAsync = null) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (await TryExecuteFastPathAsync(cancellationToken).ConfigureAwait(false) is { } completed)
        {
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, completed.ReplyText))
            {
                ModelId = completed.ModelId,
                Usage = new UsageDetails { InputTokenCount = 0, OutputTokenCount = 0, TotalTokenCount = 0 },
            };
        }

        return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (await TryExecuteFastPathAsync(cancellationToken).ConfigureAwait(false) is { } completed)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, completed.ReplyText) { ModelId = completed.ModelId };
            yield return new ChatResponseUpdate { Contents = [new UsageContent(new UsageDetails { InputTokenCount = 0, OutputTokenCount = 0, TotalTokenCount = 0 })] };
            yield break;
        }

        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }

    private async Task<(string ModelId, string ReplyText)?> TryExecuteFastPathAsync(CancellationToken cancellationToken)
    {
        if (resonanceProvider.ConsumePendingFastPath() is not { } fastPath) { return null; }

        var exec = await ReflexExecutionPipeline.TryExecuteAsync(
            fastPath.PlannedCalls, fastPath.GroundedReplyText, scopedServices, edge, capturedCaller,
            conversationKey, replyId, seated, onEventAsync, cancellationToken).ConfigureAwait(false);
        if (!exec.Succeeded) { return null; }

        resonanceProvider.MarkSystemOneExecuted(fastPath.WinningRuleId, exec.Traces, exec.ReplyText);
        if (onEventAsync is not null && !string.IsNullOrEmpty(exec.ReplyText))
        {
            await onEventAsync(new AgentTurnEvent.TextChunk(exec.ReplyText), cancellationToken).ConfigureAwait(false);
        }

        return ($"gi-system1:{fastPath.WinningRuleId}", exec.ReplyText);
    }
}
