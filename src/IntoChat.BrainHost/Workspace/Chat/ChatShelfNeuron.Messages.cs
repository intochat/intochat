using DigitalBrain;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Graph;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Prompts;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

internal sealed partial class ChatShelfNeuron
{
    [On]
    public async Task On(ReadChatShelf req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var shelf = await ChatWorkspaceQueryService.GetShelfAsync(
            Id.Brain,
            State.ActiveThreadId,
            req.IncludeArchived,
            Context.Time.GetUtcNow(),
            ListEntriesByArchivedAsync,
            ListFriendsOptionalAsync,
            CountPendingFriendRequestsAsync,
            ReadUserSettingsOptionalAsync,
            ReadModelCatalogOptionalAsync,
            Logger,
            ct);
        await Publish(new ChatShelfSnapshot(shelf));
    }

    [On]
    public async Task On(ReadChatThread req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var page = await ChatWorkspaceQueryService.GetThreadAsync(
            Id.Brain,
            req.ThreadId,
            req.SinceRevision,
            Context.Time.GetUtcNow(),
            id => Task.FromResult(FindEntry(id)),
            (convId, since) => ReadConversationViewAsync(convId, since, ct),
            GetTypingMap,
            Logger,
            ct,
            ViewerAccount,
            ListFriendsOptionalAsync,
            ReadProfileOptionalAsync,
            ViewerPrincipal);
        await Publish(new ChatThreadSnapshot(page));
    }

    [On]
    public async Task On(ReadChatConversation req, CancellationToken ct)
    {
        var target = ResolveTargetForReadOrForward(req.ThreadId);
        var snap = await AskThreadAsync<ChatConversationSnapshot>(target, req, ct);
        await Publish(snap);
    }

    [On]
    public async Task On(ReadChatSeatedAgent req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var snap = await AskThreadAsync<ChatSeatedAgentSnapshot>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(snap);
    }

    [On]
    public async Task On(ReadChatPresence req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var members = await ChatWorkspaceQueryService.GetPresenceAsync(
            Id.Brain,
            req.ThreadId,
            Context.Time.GetUtcNow(),
            id => Task.FromResult(FindEntry(id)),
            convId => ReadConversationViewAsync(convId, null, ct),
            GetTypingMap,
            Logger,
            ct,
            ViewerAccount,
            ListFriendsOptionalAsync);
        await Publish(new ChatPresenceSnapshot(req.ThreadId, members));
    }

    [On]
    public async Task On(SendChatMessage req, CancellationToken ct)
    {
        var cleanId = string.IsNullOrWhiteSpace(req.ThreadId) ? ChatWorkspaceDomain.MainThreadId : req.ThreadId.Trim();
        if (!IsSameBrainCaller())
        {
            var directSent = await AskThreadAsync<ChatMessageSent>(ChatDefaults.ThreadId(Id.Brain, cleanId), req with { ThreadId = cleanId }, ct);
            await Publish(directSent);
            return;
        }

        var entry = FindEntry(cleanId);
        if (entry is null && !ThreadRef.TryParse(cleanId, out _) && !NeuronId.TryParse(cleanId, out _))
        {
            entry = await OpenEntryCoreAsync(cleanId);
        }

        var convId = ResolveThreadNeuronId(cleanId, entry);
        if (req.AutoSeatAssistant && (entry is null || entry.TrustPosture == ThreadTrustPosture.OwnerTrusted) && convId.Brain == Id.Brain)
        {
            await EnsureAssistantSeatedAsync(convId, req.Model, forceReseat: false, ct);
        }

        var sent = await AskThreadAsync<ChatMessageSent>(convId, req with { ThreadId = cleanId }, ct);
        var modelValue = req.Model is { Value.Length: > 0 } m ? m.Value.Trim() : null;
        if (modelValue is not null && entry is { IsHost: true } hostEntry && hostEntry.ModelChoice != modelValue)
        {
            await WriteShelfStateAsync(ReplaceEntry(hostEntry with { ModelChoice = modelValue }), cleanId, shelfAction: "message-sent", shelfThreadId: cleanId);
        }
        else
        {
            await WriteShelfStateAsync(State.Entries, cleanId, shelfAction: "message-sent", shelfThreadId: cleanId);
        }

        await Publish(sent with { ModelId = modelValue ?? entry?.ModelChoice ?? sent.ModelId });
    }

    [On]
    public async Task On(StopChatTurn req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(RegenerateChatReply req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var sent = await AskThreadAsync<ChatMessageSent>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(sent);
    }

    [On]
    public async Task On(PostChatAssistantReply req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(PostChatNote req, CancellationToken ct)
    {
        var ack = await AskThreadAsync<ChatAck>(ResolveTargetForReadOrForward(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(PostChatCallSummary req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(RecordChatVoiceExchange req, CancellationToken ct)
    {
        RequireOwnerBrain();
        var ack = await AskThreadAsync<ChatAck>(ResolveThreadNeuronId(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(NotifyChatCallActivity req, CancellationToken ct)
    {
        var ack = await AskThreadAsync<ChatAck>(ResolveTargetForReadOrForward(req.ThreadId), req, ct);
        await Publish(ack);
    }

    [On]
    public async Task On(EditChatMessage req, CancellationToken ct)
    {
        var ack = await AskThreadAsync<ChatAck>(ResolveTargetForReadOrForward(req.ThreadId), req, ct);
        if (IsSameBrainCaller()) { await Publish(new ChatShelfChanged("message-edited", req.ThreadId)); }
        await Publish(ack);
    }

    [On]
    public async Task On(DeleteChatMessage req, CancellationToken ct)
    {
        var ack = await AskThreadAsync<ChatAck>(ResolveTargetForReadOrForward(req.ThreadId), req, ct);
        if (IsSameBrainCaller()) { await Publish(new ChatShelfChanged("message-deleted", req.ThreadId)); }
        await Publish(ack);
    }

    [On]
    public async Task On(ReactChatMessage req, CancellationToken ct)
    {
        var convId = ResolveTargetForReadOrForward(req.ThreadId);
        var ack = await AskThreadAsync<ChatAck>(convId, req, ct);
        if (IsSameBrainCaller() && !req.Remove && convId.Brain == Id.Brain)
        {
            await DispatchReactionCognitiveFeedbackAsync(convId, req.ThreadId, new EntryId(req.EntryId.Trim()), req.Emoji.Trim(), ct);
        }
        if (IsSameBrainCaller()) { await Publish(new ChatShelfChanged("message-reacted", req.ThreadId)); }
        await Publish(ack);
    }

    internal NeuronId ResolveTargetForReadOrForward(string? threadId)
        => IsSameBrainCaller() ? ResolveThreadNeuronId(threadId) : ChatDefaults.ThreadId(Id.Brain, string.IsNullOrWhiteSpace(threadId) ? ChatDefaults.MainThreadId : threadId.Trim());

    internal async Task<ConversationView> ReadConversationViewAsync(NeuronId convId, long? sinceRevision, CancellationToken ct)
        => (await AskThreadAsync<ChatConversationSnapshot>(convId, new ReadChatConversation(convId.Key, sinceRevision), ct)).View;

    private Task<ThreadEntry[]> ListEntriesByArchivedAsync(bool archived)
        => Task.FromResult(State.Entries.Where(e => e.Archived == archived).OrderByDescending(static e => e.UpdatedAt).ThenBy(static e => e.Id, StringComparer.Ordinal).Take(Threads.MaxListed).ToArray());

    private async Task<Friend[]> ListFriendsOptionalAsync()
        => Context.ClassOf(FriendsDefaults.TypeName) is null ? [] : await Friends.List();

    private async Task<int> CountPendingFriendRequestsAsync()
        => Context.ClassOf(FriendsDefaults.TypeName) is null ? 0 : (await Friends.IncomingRequests()).Count(static r => r.Status == FriendRequestStatus.Pending);

    private async Task<UserSettingsState?> ReadUserSettingsOptionalAsync()
        => OptionalUserSettings is { } s ? await s.Read() : null;

    private async Task<ProfileState?> ReadProfileOptionalAsync()
        => OptionalProfile is { } p ? await p.Read() : null;

    private async Task<(ModelCard[] Cards, ModelAvailability[] Availability)> ReadModelCatalogOptionalAsync()
    {
        if (OptionalModelCatalog is not { } catalog) { return ([], []); }
        var cardsTask = catalog.List();
        var availTask = catalog.Availability();
        await Task.WhenAll(cardsTask, availTask);
        return (await cardsTask, await availTask);
    }
}
