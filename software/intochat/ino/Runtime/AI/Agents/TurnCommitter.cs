using IntoChat.Chat;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Resonance;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Agents;

internal sealed record TurnDispatchResult(
    string? SingleTool,
    string? ActualModelId,
    string? FailureError,
    GiTurnReceipt? GiReceipt,
    bool CancelledByStop);

internal static class TurnCommitter
{
    public static async Task ResetTypingSafeAsync(
        IServiceProvider? services,
        NeuronId threadNeuronId,
        string threadId,
        string replyId,
        ILogger logger)
    {
        if (services is null) { return; }
        try
        {
            await ChatRuntimeDispatcher.DispatchAsThreadHostAsync(services, threadNeuronId, new SetChatTyping(threadId, IsTyping: false), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "SetTyping(false) skipped for {ReplyId}.", replyId);
        }
    }

    public static async Task<AgentTurnOutcome> CommitTurnAsync(
        IServiceProvider? services,
        NeuronId threadNeuronId,
        string threadId,
        ReplyHandle replyHandle,
        TurnDispatchResult result,
        CancellationToken ct)
    {
        if (result.CancelledByStop)
        {
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: null);
        }

        if (result.FailureError is not null)
        {
            await ChatRuntimeDispatcher.DispatchAsThreadHostAsync(services, threadNeuronId, new FailChatReply(threadId, replyHandle.ReplyId, result.FailureError), ct).ConfigureAwait(false);
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: result.FailureError);
        }

        await AttachReceiptsAsync(services, threadNeuronId, replyHandle.ReplyId, result.GiReceipt, ct).ConfigureAwait(false);
        await ChatRuntimeDispatcher.DispatchAsThreadHostAsync(
            services,
            threadNeuronId,
            new CompleteChatReply(threadId, replyHandle.ReplyId, Cards: null, SingleTool: result.SingleTool, ModelId: result.ActualModelId),
            ct).ConfigureAwait(false);
        return new AgentTurnOutcome(true, ReplyMessageId: replyHandle.EntryId.Value);
    }

    private static async Task AttachReceiptsAsync(
        IServiceProvider? services, NeuronId threadNeuronId,
        string replyId, GiTurnReceipt? giReceipt, CancellationToken ct)
    {
        if (giReceipt is null) { return; }
        await ChatRuntimeDispatcher.DispatchAsThreadHostAsync(services, threadNeuronId, new AttachGiReceiptInternal(replyId, giReceipt), ct).ConfigureAwait(false);
    }
}
