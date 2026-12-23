using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Agents.Context.Signals;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Behaviors;
using IntoChat.Neurons;

namespace IntoChat.Modules.AI.Conversations;

internal sealed partial class ConversationNeuron
{
    [On]
    public Task On(BeginChatReply req) => GuardedAsync(async () =>
    {
        var handle = await TurnService.BeginReplyAsync(req.AgentHandle, req.InReplyToId);
        await Publish(new ChatReplyStarted(handle));
    });

    [On]
    public Task On(BeginTurnSliceInternal req) => GuardedAsync(async () =>
    {
        var slice = await TurnService.BeginTurnSliceAsync(req.AgentHandle, req.InReplyToId);
        await Publish(new TurnSliceInternal(slice));
    });

    [On]
    public Task On(StreamChatDelta req, CancellationToken ct) => GuardedAsync(async () =>
    {
        await TurnService.StreamDeltaAsync(req.ReplyId, req.TextDelta, ct);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(CompleteChatReply req, CancellationToken ct) => GuardedAsync(async () =>
    {
        await TurnService.CompleteReplyAsync(req.ReplyId, req.Cards, req.SingleTool, ct, req.ModelId);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(FailChatReply req) => GuardedAsync(async () =>
    {
        await TurnService.FailReplyAsync(req.ReplyId, req.Error);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(AppendCompactionInternal req) => GuardedAsync(() => TurnService.AppendCompactionCheckpointAsync(req.AgentHandle, req.UpTo, req.SummaryMarkdown));

    [On]
    public Task On(RecordToolCallInternal req) => GuardedAsync(() => TurnService.RecordToolCallAsync(req.ReplyId, req.CallId, req.ToolName, req.ArgumentsJson));

    [On]
    public Task On(RecordToolResultInternal req) => GuardedAsync(() => TurnService.RecordToolResultAsync(req.ReplyId, req.CallId, req.ToolName, req.ResultJson, req.Ok));

    [On]
    public Task On(AttachGiReceiptInternal req) => GuardedAsync(() => TurnService.AttachGiReceiptAsync(req.ReplyId, req.Receipt));

    [On]
    public Task On(AgentRequestRouted routed) => GuardedAsync(() =>
    {
        LaunchBackgroundTurn(new AgentTurnRequest(
            routed.TargetHandle,
            Id.FullKey(),
            routed.Text,
            routed.EntryId,
            ModelId: routed.ModelId,
            OriginPersonAccount: routed.OriginPersonAccount));
        return Task.CompletedTask;
    });

    [On]
    public async Task On(ContextUpdated updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        if (!updated.Ignored && State.ActiveRun is not null && await Sup.ActiveInterruptReasonAsync(State) is not null)
        {
            await TurnService.StopAsync();
        }
    }

    [On]
    public async Task On(FriendRemoved removed)
    {
        ArgumentNullException.ThrowIfNull(removed);
        Presence.Remove(removed.Account.Value);
        if (await Sup.Room.RevokeMemberAsync(State, removed.Account.Value) is { } next)
        {
            await CommitStateAsync(next, announce: false);
        }
    }
}
