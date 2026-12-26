using Microsoft.Extensions.DependencyInjection;
using IntoChat.Invocation;
using IntoChat.Chat;
using IntoChat.Chat.Contracts;

namespace IntoChat.Apps;

internal sealed partial class ChatShelfNeuron
{
    public async Task<ChatMessageDto> SendMessageAsync(string threadId, string text, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ct.ThrowIfCancellationRequested();

        var (existing, index) = await EnsureThreadEntryAsync(threadId).ConfigureAwait(true);
        var conversationId = ResolveConversationId(existing.Id, existing);
        var conversation = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IConversation>(conversationId);
        var message = await conversation.AppendUserMessageAsync(Id.Brain.Value, text, ct).ConfigureAwait(true);

        var updated = existing with
        {
            UpdatedAt = message.At,
            Preview = text.Length > 120 ? text[..120] : text,
        };
        var entries = (ThreadEntry[])State.Entries.Clone();
        entries[index] = updated;
        var nextRev = State.Revision + 1;
        await Store(State with { Revision = nextRev, ActiveThreadId = existing.Id, Entries = entries }).ConfigureAwait(true);

        var sent = new ChatMessageSent(
            ThreadId: existing.Id,
            RunId: null,
            Revision: nextRev,
            ModelId: existing.ModelChoice,
            EntryId: new EntryId(message.EntryId));
        await PublishSignalAsync(sent, ct);

        if (ResolveAgentHandleForTurn(existing, text) is { } agentHandle)
        {
            var turnRequested = new AgentTurnRequested(
                Thread: conversationId,
                AgentHandle: agentHandle,
                UserMessage: text,
                MessageId: message.EntryId,
                ModelId: existing.ModelChoice,
                OriginPersonAccount: Id.Brain.Value);
            await PublishSignalAsync(turnRequested, ct);
        }

        return message;
    }

    public async Task<ChatAck> RegenerateReplyAsync(string threadId, string replyEntryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyEntryId);
        ct.ThrowIfCancellationRequested();

        var (existing, _) = await EnsureThreadEntryAsync(threadId).ConfigureAwait(true);
        var conversationId = ResolveConversationId(existing.Id, existing);
        var conversation = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IConversation>(conversationId);
        var page = await conversation.ReadPageAsync(ct: ct).ConfigureAwait(true);
        var lastUser = page.Messages.LastOrDefault(static m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase) && !m.Deleted);
        if (lastUser is not null && ResolveAgentHandleForTurn(existing, lastUser.Text) is { } agentHandle)
        {
            await PublishSignalAsync(new AgentTurnRequested(
                Thread: conversationId,
                AgentHandle: agentHandle,
                UserMessage: lastUser.Text,
                MessageId: lastUser.EntryId,
                ModelId: existing.ModelChoice,
                OriginPersonAccount: Id.Brain.Value), ct);
        }

        return new ChatAck(existing.Id, page.Revision, 1, ChatWorkspaceDomain.ToSummary(Id.Brain, existing));
    }

    public async Task<ChatAck> StopTurnAsync(string threadId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (existing, _) = await EnsureThreadEntryAsync(threadId).ConfigureAwait(true);
        var conversationId = ResolveConversationId(existing.Id, existing);
        var conversation = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IConversation>(conversationId);
        await conversation.StopActiveTurnAsync(ct).ConfigureAwait(true);
        await PublishSignalAsync(new AgentTurnCancelled(conversationId, existing.Id), ct);
        return new ChatAck(existing.Id, State.Revision, 1);
    }

    private async Task PublishSignalAsync(Signal signal, CancellationToken ct)
    {
        await Emit(signal, ct);
        if (GrainContext is null && Services.GetService<IGrainSignalSink>() is { } sink)
        {
            await sink.PublishAsync(Id, signal, ephemeral: false, ct);
        }
    }

    public async Task<ChatAck> ReactMessageAsync(string threadId, string entryId, string emoji, bool remove = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (existing, _) = await EnsureThreadEntryAsync(threadId).ConfigureAwait(true);
        var conversation = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IConversation>(ResolveConversationId(existing.Id, existing));
        if (remove)
        {
            await conversation.RemoveReactionAsync(entryId, emoji, ct).ConfigureAwait(true);
        }
        else
        {
            await conversation.ReactAsync(entryId, emoji, ct).ConfigureAwait(true);
        }

        return new ChatAck(existing.Id, State.Revision, 1);
    }

    public async Task<ChatAck> EditMessageAsync(string threadId, string entryId, string text, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (existing, _) = await EnsureThreadEntryAsync(threadId).ConfigureAwait(true);
        var conversation = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IConversation>(ResolveConversationId(existing.Id, existing));
        await conversation.EditMessageAsync(entryId, text, ct).ConfigureAwait(true);
        return new ChatAck(existing.Id, State.Revision, 1);
    }

    public async Task<ChatAck> DeleteMessageAsync(string threadId, string entryId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (existing, _) = await EnsureThreadEntryAsync(threadId).ConfigureAwait(true);
        var conversation = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IConversation>(ResolveConversationId(existing.Id, existing));
        await conversation.DeleteMessageAsync(entryId, ct).ConfigureAwait(true);
        return new ChatAck(existing.Id, State.Revision, 1);
    }

    private static string? ResolveAgentHandleForTurn(ThreadEntry entry, string text)
    {
        if (entry.TrustPosture == ThreadTrustPosture.CrossBrainShared)
        {
            if (entry.IncludeIno == false || !SharedRoomAgentPolicy.IsMentioned(text))
            {
                return null;
            }

            var confined = SharedRoomAgentPolicy.CreateRoomAgent(entry.Title);
            SharedRoomAgentPolicy.AssertConfined(confined);
            return SharedRoomAgentPolicy.DefaultRoomAgentId;
        }

        if (entry.Kind == ThreadKind.DirectPerson && !SharedRoomAgentPolicy.IsMentioned(text))
        {
            return null;
        }

        return ChatDefaults.DefaultAgentId;
    }
}
