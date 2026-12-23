using DigitalBrain;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Graph;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Prompts;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Behaviors;
using IntoChat.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

internal sealed partial class ChatShelfNeuron
{
    [On]
    public async Task On(CreateChatSession req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var cleanTitle = string.IsNullOrWhiteSpace(req.Title) ? Threads.NewChat : Threads.ValidTitle(req.Title);
        var id = "c-" + Guid.NewGuid().ToString("N");
        var threadId = ChatDefaults.ThreadId(Id.Brain, id);
        var modelChoice = req.Model is { Value.Length: > 0 } m ? m.Value.Trim() : null;
        var entry = new ThreadEntry(id, cleanTitle, NextTimestamp(), false, ModelChoice: modelChoice, Thread: threadId, TrustPosture: ThreadTrustPosture.OwnerTrusted, Kind: ThreadKind.DirectAssistant, IsHost: true);

        await SendThreadAsync(threadId, new ConfigureChatThread(id, ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, cleanTitle, InoAssistantDefinition.DefaultAgentId), ct);
        await EnsureAssistantSeatedAsync(threadId, req.Model, forceReseat: true, ct);
        await WriteShelfStateAsync([.. State.Entries, entry], id, threadId, "created", "session-created", id);
        await Publish(new ChatThreadResult(ChatWorkspaceDomain.ToSummary(Id.Brain, entry)));
    }

    [On]
    public async Task On(CreateChatDm req, CancellationToken ct)
    {
        RequireOwnerBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(req.FriendAccount.Value);
        var friends = await Friends.List();
        var friend = friends.FirstOrDefault(f =>
            string.Equals(f.Account.Value, req.FriendAccount.Value.Trim(), StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Brain.Value, req.FriendAccount.Value.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Friend '{req.FriendAccount.Value}' was not found.");

        var directEntries = State.Entries.Where(static e => !e.Archived && e.Kind == ThreadKind.DirectPerson).ToArray();
        var existingId = FriendsDomain.ResolveDirectThreadId(Id.Brain, friend, directEntries);
        if (!string.IsNullOrWhiteSpace(existingId) && directEntries.FirstOrDefault(e => string.Equals(e.Id, existingId, StringComparison.Ordinal)) is { } existingEntry)
        {
            var adopted = existingEntry.Thread is { } t ? ThreadRef.From(t) : ThreadRef.Local(Id.Brain, existingEntry.Id);
            await Friends.LinkDirectThread(friend.Account, adopted.ToWire());
            await OpenEntryCoreAsync(existingEntry.Id, "thread-opened");
            await Publish(new ChatThreadResult(ChatWorkspaceDomain.ToSummary(Id.Brain, existingEntry, friends)));
            return;
        }

        var title = string.IsNullOrWhiteSpace(friend.Name) ? friend.Account.Value : friend.Name;
        var (entry, roomId) = await CreateSharedEntryCoreAsync(title, ThreadKind.DirectPerson, null, includeIno: false);
        await SendThreadAsync(roomId, new ConfigureChatThread(entry.Id, ThreadTrustPosture.CrossBrainShared, ThreadKind.DirectPerson, title), ct);
        await SendThreadAsync(roomId, new InviteChatMembers(entry.Id, [friend.Account], friend.Brain), ct);
        await Friends.LinkDirectThread(friend.Account, ThreadRef.From(roomId).ToWire());
        var opened = await OpenEntryCoreAsync(entry.Id, "dm-created");
        await Publish(new ChatThreadResult(ChatWorkspaceDomain.ToSummary(Id.Brain, opened, friends)));
    }

    [On]
    public async Task On(CreateChatRoom req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var (entry, roomId) = await CreateSharedEntryCoreAsync(req.Title, ThreadKind.SharedRoom, req.ThreadKey, req.IncludeAssistant);
        await SendThreadAsync(roomId, new ConfigureChatThread(entry.Id, ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, entry.Title, req.IncludeAssistant ? InoAssistantDefinition.DefaultAgentId : null), ct);
        if (req.FriendAccounts is { Length: > 0 })
        {
            var friends = await Friends.List();
            foreach (var acc in req.FriendAccounts.Distinct())
            {
                var f = friends.FirstOrDefault(x => string.Equals(x.Account.Value, acc.Value, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Brain.Value, acc.Value, StringComparison.OrdinalIgnoreCase))
                    ?? throw new KeyNotFoundException($"Friend '{acc.Value}' was not found.");
                await SendThreadAsync(roomId, new InviteChatMembers(entry.Id, [f.Account], f.Brain), ct);
            }
        }

        if (req.IncludeAssistant)
        {
            var settings = OptionalUserSettings is { } s ? await SafeReadSettingsAsync(s) : null;
            await SendThreadAsync(roomId, new SeatChatAgent(entry.Id, InoAssistantDefinition.DefaultAgentId, SharedRoomAgentPolicy.Confine(InoAssistantDefinition.For(settings))), ct);
        }

        var opened = await OpenEntryCoreAsync(entry.Id, "room-created");
        await Publish(new ChatThreadResult(ChatWorkspaceDomain.ToSummary(Id.Brain, opened)));
    }

    [On]
    public async Task On(ConfigureChatThread req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(SeatChatAgent req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(InviteChatMembers req, CancellationToken ct)
    {
        RequireOwnerBrain();
        ArgumentNullException.ThrowIfNull(req.Accounts);
        var entry = FindEntry(req.ThreadId);
        if (req.ExplicitFriendBrain is not null)
        {
            var directAck = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId, entry), req, ct);
            if (entry is not null) { await Publish(new ChatThreadResult(ChatWorkspaceDomain.ToSummary(Id.Brain, entry))); }
            await Publish(directAck);
            return;
        }

        if (entry is null) { throw new KeyNotFoundException($"No thread '{req.ThreadId}' is indexed."); }
        if (entry.Kind != ThreadKind.SharedRoom) { throw new InvalidOperationException("Only a room takes more members; a direct message is between two people."); }
        var friends = await Friends.List();
        var convId = ResolveThreadNeuronId(req.ThreadId, entry);
        foreach (var account in req.Accounts.Distinct())
        {
            var friend = friends.FirstOrDefault(f => string.Equals(f.Account.Value, account.Value, StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"Friend '{account.Value}' was not found.");
            await SendThreadAsync(convId, new InviteChatMembers(req.ThreadId, [friend.Account], friend.Brain, req.Role), ct);
        }

        await Publish(new ChatShelfChanged("members-added", entry.Id));
        var summary = ChatWorkspaceDomain.ToSummary(Id.Brain, entry, friends);
        await Publish(new ChatThreadResult(summary));
        await Publish(new ChatAck(entry.Id, State.Revision, Thread: summary));
    }

    [On]
    public async Task On(RemoveChatMember req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var entry = FindEntry(req.ThreadId);
        if (entry is not null && entry.Kind != ThreadKind.SharedRoom)
        {
            throw new InvalidOperationException("Only a room removes members; a direct message is ended by either person.");
        }

        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId, entry), req, ct);
        if (entry is not null)
        {
            await Publish(new ChatShelfChanged("member-removed", entry.Id));
            var summary = ChatWorkspaceDomain.ToSummary(Id.Brain, entry);
            await Publish(new ChatThreadResult(summary));
        }
        await Publish(ack);
    }

    [On]
    public Task On(ManageChatThread req, CancellationToken ct) => HandleManageThreadAsync(req, ct);

    [On]
    public async Task On(PinChatScreen req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(ActOnChatPinnedScreen req, CancellationToken ct)
    {
        var view = await AskThreadAsync<ChatPinnedScreenResult>(ResolveTargetForReadOrForward(req.ThreadId), req, ct);
        await Publish(view);
    }

    [On]
    public async Task On(SetChatTyping req, CancellationToken ct)
    {
        var cleanId = string.IsNullOrWhiteSpace(req.ThreadId) ? ChatWorkspaceDomain.MainThreadId : req.ThreadId.Trim();
        if (IsSameBrainCaller()) { RecordTyping(cleanId, ViewerAccount, req.IsTyping); }
        var ack = await AskThreadAsync<ChatAck>(ResolveTargetForReadOrForward(cleanId), req with { ThreadId = cleanId }, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(HeartbeatChatPresence req, CancellationToken ct)
    {
        var cleanId = string.IsNullOrWhiteSpace(req.ThreadId) ? ChatWorkspaceDomain.MainThreadId : req.ThreadId.Trim();
        var ack = await AskThreadAsync<ChatAck>(ResolveTargetForReadOrForward(cleanId), req with { ThreadId = cleanId }, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(BeginChatReply req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var started = await AskThreadAsync<ChatReplyStarted>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(started);
    }

    [On]
    public async Task On(StreamChatDelta req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(CompleteChatReply req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(FailChatReply req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(AgentRequestRouted req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var convId = ResolveThreadNeuronId(req.ConversationId);
        if (string.IsNullOrWhiteSpace(req.TargetHandle) || string.Equals(req.TargetHandle.Trim().TrimStart('@'), ChatDefaults.DefaultAgentId, StringComparison.OrdinalIgnoreCase))
        {
            ModelId? model = string.IsNullOrWhiteSpace(req.ModelId) ? null : new ModelId(req.ModelId.Trim());
            await EnsureAssistantSeatedAsync(convId, model, forceReseat: false, ct);
        }
        await SendThreadAsync(convId, req, ct);
    }
}
