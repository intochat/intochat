using IntoChat.Chat.Contracts;
using IntoChat.Neurons;

namespace IntoChat.Chat;

internal sealed class ChatSignalResponder : IBrainSignalResponder
{
    public bool CanHandle(Signal signal) => signal is
        ReadChatShelf
        or ReadChatThread
        or CreateChatSession
        or CreateChatDm
        or CreateChatRoom
        or ConfigureChatThread
        or InviteChatMembers
        or RemoveChatMember
        or ManageChatThread
        or SendChatMessage
        or RegenerateChatReply
        or StopChatTurn
        or ReactChatMessage
        or EditChatMessage
        or DeleteChatMessage;

    public async ValueTask<Signal?> HandleAsync(
        BrainId brainId,
        IBrain brain,
        Signal signal,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(signal);

        var shelf = brain.Get<IChatShelf>(new NeuronId(brainId, IChatShelf.TypeName, IChatShelf.DefaultKey));

        return signal switch
        {
            ReadChatShelf s => new ChatShelfSnapshot(await shelf.ReadShelfAsync(s.IncludeArchived, ct).ConfigureAwait(false)),
            ReadChatThread s => new ChatThreadSnapshot(await shelf.ReadThreadAsync(s.ThreadId, s.SinceRevision, ct).ConfigureAwait(false)),
            CreateChatSession s => new ChatThreadResult(await shelf.CreateSessionAsync(string.IsNullOrWhiteSpace(s.Title) ? "New Chat" : s.Title, ct).ConfigureAwait(false)),
            CreateChatDm s => new ChatThreadResult(await shelf.CreateDmAsync(s.FriendAccount.Value, ct).ConfigureAwait(false)),
            CreateChatRoom s => new ChatThreadResult(await shelf.CreateRoomAsync(
                s.Title,
                s.FriendAccounts.Select(static a => a.Value).ToArray(),
                s.IncludeAssistant,
                s.ThreadKey,
                ct).ConfigureAwait(false)),
            ConfigureChatThread s => new ChatThreadResult(await shelf.ConfigureThreadAsync(
                s.ThreadId,
                (int)s.Posture,
                (int)s.Kind,
                s.Title,
                s.LeadAgentId,
                ct).ConfigureAwait(false)),
            InviteChatMembers s => await shelf.InviteMembersAsync(
                s.ThreadId,
                s.Accounts.Select(static a => a.Value).ToArray(),
                s.ExplicitFriendBrain?.Value,
                ct).ConfigureAwait(false),
            RemoveChatMember s => await shelf.RemoveMemberAsync(s.ThreadId, s.Account.Value, ct).ConfigureAwait(false),
            ManageChatThread s => await shelf.ManageThreadAsync(s.ThreadId, (int)s.Action, s.Value, s.Flag, s.Revision, ct).ConfigureAwait(false),
            SendChatMessage s => await HandleSendAsync(shelf, s, ct).ConfigureAwait(false),
            RegenerateChatReply s => await shelf.RegenerateReplyAsync(s.ThreadId, s.ReplyEntryId, ct).ConfigureAwait(false),
            StopChatTurn s => await shelf.StopTurnAsync(s.ThreadId, ct).ConfigureAwait(false),
            ReactChatMessage s => await shelf.ReactMessageAsync(s.ThreadId, s.EntryId, s.Emoji, s.Remove, ct).ConfigureAwait(false),
            EditChatMessage s => await shelf.EditMessageAsync(s.ThreadId, s.EntryId, s.Text, ct).ConfigureAwait(false),
            DeleteChatMessage s => await shelf.DeleteMessageAsync(s.ThreadId, s.EntryId, ct).ConfigureAwait(false),
            _ => null,
        };
    }

    private static async Task<Signal> HandleSendAsync(IChatShelf shelf, SendChatMessage s, CancellationToken ct)
    {
        var msg = await shelf.SendMessageAsync(s.ThreadId, s.Text, ct).ConfigureAwait(false);
        return new ChatMessageSent(
            ThreadId: string.IsNullOrWhiteSpace(s.ThreadId) ? ChatDefaults.MainThreadId : s.ThreadId,
            RunId: null,
            Revision: 0,
            ModelId: s.Model?.Value,
            EntryId: new EntryId(msg.EntryId));
    }
}
