using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Modules.AI.Agents.Context.Signals;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Behaviors;
using IntoChat.Neurons;

namespace IntoChat.Modules.AI.Conversations;

internal sealed partial class ConversationNeuron
{
    [On]
    public Task On(ReadChatConversation req) => GuardedAsync(async () =>
    {
        var view = await Sup.BuildViewAsync(State, ConvId, Presence, Replies, req.SinceRevision, IsSameBrainCaller(), CallerAccountId().Value);
        await Publish(new ChatConversationSnapshot(view));
    });

    [On]
    public Task On(ReadChatSeatedAgent req) => GuardedAsync(async () =>
    {
        RequireSameBrain();
        var token = req.AgentId?.Trim().TrimStart('@') ?? string.Empty;
        var match = token.Length == 0
            ? null
            : State.Agents.FirstOrDefault(a =>
                string.Equals(a.AgentId, token, StringComparison.OrdinalIgnoreCase)
                || string.Equals(a.Definition.Handle?.TrimStart('@'), token, StringComparison.OrdinalIgnoreCase))?.Definition;
        await Publish(new ChatSeatedAgentSnapshot(match));
    });

    [On]
    public Task On(SendChatMessage req, CancellationToken ct) => GuardedAsync(async () =>
    {
        EntryId? replyTo = string.IsNullOrWhiteSpace(req.ReplyToEntryId) ? null : new EntryId(req.ReplyToEntryId.Trim());
        var (entry, runId) = await TurnService.PostUserMessageCoreAsync(req.Text, req.Model, req.Attachments, req.ClientMessageId, replyTo, req.StartTurn, ct);
        await Publish(new ChatMessageSent(req.ThreadId, runId, State.Revision, req.Model?.Value, entry.Id));
    });

    [On]
    public Task On(StopChatTurn req) => GuardedAsync(async () =>
    {
        await TurnService.StopAsync();
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(RegenerateChatReply req, CancellationToken ct) => GuardedAsync(async () =>
    {
        var runId = await TurnService.RegenerateAsync(new EntryId(req.ReplyEntryId.Trim()), ct);
        await Publish(new ChatMessageSent(req.ThreadId, runId, State.Revision, null));
    });

    [On]
    public Task On(PostChatAssistantReply req, CancellationToken ct) => GuardedAsync(async () =>
    {
        _ = await TurnService.PostReplyAsync(req.AgentHandle, req.Text, req.Cards, ct);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(PostChatNote req) => GuardedAsync(async () =>
    {
        await TurnService.PostAsync(req.Text, req.Id, req.Visibility, req.RunId);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(PostChatCallSummary req) => GuardedAsync(async () =>
    {
        await TurnService.PostCallSummaryAsync(req.Summary, req.PostId);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(RecordChatVoiceExchange req) => GuardedAsync(async () =>
    {
        await TurnService.VoicedAsync(req.Heard, req.Reply, req.Model, req.ExchangeId);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(NotifyChatCallActivity req) => GuardedAsync(async () =>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(req.RoomId);
        if (!IsSameBrainCaller()) { await Sup.Room.RequireSeat(State, requireEditor: false); }
        await Sup.Room.NotifyCallActivityAsync(State, IsSameBrainCaller() ? Id.Brain : RequireCaller().Brain, req.RoomId.Trim(), req.Active, req.VideoEnabled, req.HostBrain);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(EditChatMessage req) => GuardedAsync(async () =>
    {
        await Membership.EditAsync(new EntryId(req.EntryId.Trim()), req.Text);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(DeleteChatMessage req) => GuardedAsync(async () =>
    {
        await TurnService.CommitEntryMutationAsync(new EntryId(req.EntryId.Trim()), (said, account) => ConversationEdits.ApplyDeleteToSaid(said, account, IsSameBrainCaller(), Clock.GetUtcNow()));
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(ReactChatMessage req) => GuardedAsync(async () =>
    {
        await Membership.ReactAsync(new EntryId(req.EntryId.Trim()), req.Emoji, req.Remove);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(ConfigureChatThread req) => GuardedAsync(async () =>
    {
        await Membership.ConfigureAsync(req.Posture, req.Kind, req.Title, req.LeadAgentId);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(SeatChatAgent req) => GuardedAsync(async () =>
    {
        await Membership.SeatAsync(req.AgentId, req.Definition);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(InviteChatMembers req) => GuardedAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(req.Accounts);
        foreach (var account in req.Accounts)
        {
            await Membership.InviteAsync(account, req.ExplicitFriendBrain, req.Role);
        }
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(RemoveChatMember req) => GuardedAsync(async () =>
    {
        await Membership.RemoveMemberAsync(req.Account);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(ManageChatThread req) => GuardedAsync(async () =>
    {
        switch (req.Action)
        {
            case ChatThreadAction.Rename:
                RequireSameBrain();
                await CommitStateAsync(State with { Title = Threads.ValidTitle(req.Value) }, announce: true);
                break;
            case ChatThreadAction.Archive:
            case ChatThreadAction.Restore:
                RequireSameBrain();
                await CommitStateAsync(State with { Archived = req.Action == ChatThreadAction.Archive }, announce: true);
                break;
            case ChatThreadAction.Leave:
                await Membership.LeaveAsync();
                break;
        }
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(PinChatScreen req) => GuardedAsync(async () =>
    {
        await Membership.PinAsync(req.ScreenType, req.ScreenKey);
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(ActOnChatPinnedScreen req) => GuardedAsync(async () =>
    {
        var view = await Membership.ActAsync(req.ScreenType, req.ScreenKey, req.Command);
        await Publish(new ChatPinnedScreenResult(view));
    });

    [On]
    public Task On(SetChatTyping req) => GuardedAsync(async () =>
    {
        var account = await Sup.Room.RequireSeat(State, requireEditor: false);
        Presence[account] = Clock.GetUtcNow();
        await PublishEphemeral(new ConversationTyping(ConvId, account, req.IsTyping));
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });

    [On]
    public Task On(HeartbeatChatPresence req) => GuardedAsync(async () =>
    {
        Presence[await Sup.Room.RequireSeat(State, requireEditor: false)] = Clock.GetUtcNow();
        await Publish(new ChatAck(req.ThreadId, State.Revision));
    });
}
