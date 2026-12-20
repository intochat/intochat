using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed record TurnDispatchResult(
    string? SingleTool,
    string? ActualModelId,
    string? FailureError,
    GiTurnReceipt? GiReceipt,
    bool CancelledByStop);

internal static class TurnCommitter
{
    public static async Task ResetTypingSafeAsync(IConversation conversation, string replyId, ILogger logger)
    {
        try { await conversation.SetTyping(isTyping: false, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "SetTyping(false) skipped for {ReplyId}.", replyId); }
    }

    public static async Task<AgentTurnOutcome> CommitTurnAsync(
        IBrain brain, INeuronContext context, BrainId brainId, IConversation conversation, ReplyHandle replyHandle,
        string? turnWorkId, TurnDispatchResult result, bool isSharedRoom, ILogger logger, CancellationToken ct)
    {
        if (result.CancelledByStop)
        {
            await AgentTurnContextLoader.TryFinishTurnWorkAsync(brain, context, turnWorkId, "cancelled", error: null, logger, CancellationToken.None).ConfigureAwait(false);
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: null);
        }

        if (result.FailureError is not null)
        {
            await AgentTurnContextLoader.TryFinishTurnWorkAsync(brain, context, turnWorkId, "failed", result.FailureError, logger, CancellationToken.None).ConfigureAwait(false);
            await conversation.FailReply(replyHandle.ReplyId, result.FailureError, ct).ConfigureAwait(false);
            return new AgentTurnOutcome(false, ReplyMessageId: replyHandle.EntryId.Value, Error: result.FailureError);
        }

        await AgentTurnContextLoader.TryFinishTurnWorkAsync(brain, context, turnWorkId, "completed", error: null, logger, CancellationToken.None).ConfigureAwait(false);
        await AttachReceiptsAsync(brain, context, brainId, conversation, replyHandle.ReplyId, result.GiReceipt, isSharedRoom, logger, ct).ConfigureAwait(false);
        await conversation.CompleteReply(replyHandle.ReplyId, cards: null, singleTool: result.SingleTool, ct: ct, modelId: result.ActualModelId).ConfigureAwait(false);
        return new AgentTurnOutcome(true, ReplyMessageId: replyHandle.EntryId.Value);
    }

    public static async Task<TurnDispatchResult> ConsumeStreamAsync(
        IAsyncEnumerable<AgentTurnEvent> stream, IBrain brain, INeuronContext context, IConversation conversation, string replyId,
        string? turnWorkId, EdgeAuthority? edge, Caller? capturedCaller, ResonanceContextProvider provider, string? actualModelId, ILogger logger, CancellationToken turnCt)
    {
        var completedTools = new List<string>();
        var deltaBuffer = new StringBuilder();
        string? failureError = null;
        GiTurnReceipt? giReceipt = null;
        var cancelledByStop = false;
        await using var enumerator = stream.GetAsyncEnumerator(turnCt);
        while (await MoveNextScopedAsync(enumerator, edge, capturedCaller).ConfigureAwait(false))
        {
            (actualModelId, failureError, giReceipt, cancelledByStop) = await HandleEventAsync(
                enumerator.Current, brain, context, conversation, replyId, turnWorkId, deltaBuffer, completedTools, actualModelId, failureError, giReceipt, cancelledByStop, logger, turnCt).ConfigureAwait(false);
        }

        await FlushDeltaAsync(conversation, replyId, deltaBuffer, turnCt).ConfigureAwait(false);
        giReceipt ??= provider.CurrentReceipt;
        if (giReceipt is { UsedSystemOneFastPath: true } && !string.IsNullOrWhiteSpace(provider.FastPathModelId)) { actualModelId = provider.FastPathModelId; }
        return new TurnDispatchResult(completedTools.Count == 1 ? completedTools[0] : null, actualModelId, failureError, giReceipt, cancelledByStop);
    }

    private static async Task<bool> MoveNextScopedAsync(IAsyncEnumerator<AgentTurnEvent> enumerator, EdgeAuthority? edge, Caller? capturedCaller)
    {
        using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null) { return await enumerator.MoveNextAsync().ConfigureAwait(false); }
    }

    private static async Task FlushDeltaAsync(IConversation conversation, string replyId, StringBuilder deltaBuffer, CancellationToken turnCt)
    {
        if (deltaBuffer.Length == 0) { return; }
        var batch = deltaBuffer.ToString();
        deltaBuffer.Clear();
        await conversation.StreamDelta(replyId, batch, turnCt).ConfigureAwait(false);
    }

    private static async Task<(string? ActualModelId, string? FailureError, GiTurnReceipt? GiReceipt, bool CancelledByStop)> HandleEventAsync(
        AgentTurnEvent ev, IBrain brain, INeuronContext context, IConversation conversation, string replyId, string? turnWorkId, StringBuilder deltaBuffer,
        List<string> completedTools, string? actualModelId, string? failureError, GiTurnReceipt? giReceipt, bool cancelledByStop, ILogger logger, CancellationToken turnCt)
    {
        switch (ev)
        {
            case AgentTurnEvent.ModelSelected selected when !string.IsNullOrWhiteSpace(selected.Model.Model):
                return (selected.Model.Model, failureError, giReceipt, cancelledByStop);
            case AgentTurnEvent.TextChunk { Content.Length: > 0 } chunk:
                deltaBuffer.Append(chunk.Content);
                if (deltaBuffer.Length >= 48 || chunk.Content.IndexOfAny([' ', '\n', '.', '!', '?']) >= 0) { await FlushDeltaAsync(conversation, replyId, deltaBuffer, turnCt).ConfigureAwait(false); }
                return (actualModelId, failureError, giReceipt, cancelledByStop);
            default:
                await FlushDeltaAsync(conversation, replyId, deltaBuffer, turnCt).ConfigureAwait(false);
                return await HandleNonTextEventAsync(ev, brain, context, conversation, replyId, turnWorkId, completedTools, actualModelId, failureError, giReceipt, cancelledByStop, logger, turnCt).ConfigureAwait(false);
        }
    }

    private static async Task<(string? ActualModelId, string? FailureError, GiTurnReceipt? GiReceipt, bool CancelledByStop)> HandleNonTextEventAsync(
        AgentTurnEvent ev, IBrain brain, INeuronContext context, IConversation conversation, string replyId, string? turnWorkId,
        List<string> completedTools, string? actualModelId, string? failureError, GiTurnReceipt? giReceipt, bool cancelledByStop, ILogger logger, CancellationToken turnCt)
    {
        switch (ev)
        {
            case AgentTurnEvent.ToolStarted ts: await conversation.RecordToolCall(replyId, ts.CallId, ts.Name, ts.Arguments, turnCt).ConfigureAwait(false); break;
            case AgentTurnEvent.ToolCompleted tc:
                completedTools.Add(tc.Name);
                await conversation.RecordToolResult(replyId, tc.CallId, tc.Name, tc.Result, ok: true, turnCt).ConfigureAwait(false);
                await AgentTurnContextLoader.TryAdvanceTurnWorkAsync(brain, context, turnWorkId, completedTools.Count, logger, turnCt).ConfigureAwait(false);
                break;
            case AgentTurnEvent.ToolFailed tf: await conversation.RecordToolResult(replyId, tf.CallId, tf.Name, tf.Message, ok: false, turnCt).ConfigureAwait(false); break;
            case AgentTurnEvent.Completed completed: giReceipt ??= completed.GiReceipt; break;
            case AgentTurnEvent.TurnFailed { Cancelled: true }:
            case AgentTurnEvent.TurnFailed when AgentTurnHelpers.IsCallerStopMessage(((AgentTurnEvent.TurnFailed)ev).Message): cancelledByStop = true; break;
            case AgentTurnEvent.TurnFailed failed: failureError = AgentTurnHelpers.SanitizeTurnError(failed.Message); break;
        }
        return (actualModelId, failureError, giReceipt, cancelledByStop);
    }

    private static async Task AttachReceiptsAsync(IBrain brain, INeuronContext context, BrainId brainId, IConversation conversation, string replyId, GiTurnReceipt? giReceipt, bool isSharedRoom, ILogger logger, CancellationToken ct)
    {
        if (giReceipt is null) { return; }
        await conversation.AttachGiReceipt(replyId, giReceipt, ct).ConfigureAwait(false);
        if (!isSharedRoom && context.ClassOf("codebase.session") is not null)
        {
            try { _ = await brain.Get<ICodebaseSession>(ICodebaseSession.Key(brainId)).AttachGiReceipt(giReceipt, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogDebug(ex, "Optional codebase.session AttachGiReceipt skipped for {ReplyId}.", replyId); }
        }
    }
}
