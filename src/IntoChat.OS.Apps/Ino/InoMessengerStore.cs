using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Apps.AgentApp;
using IntoChat.OS.Apps.Ino.Contracts;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Ino;

[Neuron("ino.messenger")]
internal sealed partial class InoMessengerStore : Neuron, IInoMessengerStore
{
    public const string DefaultKey = "ino/messenger";
    private const string ApprovalsKey = "approvals/index";

    [Slot] private partial SlotCollection<IConversation> Conversations { get; }
    [Slot(Key = IThreadDirectory.DefaultKey)] private partial IThreadDirectory SessionList { get; }
    [Slot(Key = IInoRecords.Key)] private partial IInoRecords Records { get; }
    [Slot(Key = ApprovalsKey)] private partial IApprovals Approvals { get; }
    [Slot(Key = IGrantsNeuron.DefaultKey)] private partial IGrantsNeuron Grants { get; }

    private ILogger<InoMessengerStore>? Logger { get; }

    public InoMessengerStore() : this(null) { }

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public InoMessengerStore(ILogger<InoMessengerStore>? logger = null) => Logger = logger;

    public Task<ConversationView?> ReadConversationAsync(string conversationId)
        => ReadOptionalAsync<ConversationView?>("conversation-read", null, async () =>
            await Conversations[InoModel.ConversationKeyOf(conversationId)].Read());

    public Task SayAsync(string conversationId, string prompt, ModelId? model = null)
        => Conversations[InoModel.ConversationKeyOf(conversationId)].Say(prompt, model);

    public Task StopAsync(string conversationId)
        => TryOptionalAsync("conversation-stop", () => Conversations[InoModel.ConversationKeyOf(conversationId)].Stop());

    public Task RegenerateAsync(string conversationId, EntryId reply)
        => Conversations[InoModel.ConversationKeyOf(conversationId)].Regenerate(reply);

    public Task PostAsync(string conversationId, string text, string postId)
        => Conversations[InoModel.ConversationKeyOf(conversationId)].Post(text, postId);

    public Task SeatInoAsync(string conversationId, UserSettingsState settings, string? effectiveModel)
    {
        if (conversationId.StartsWith("squad-", StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        var effectiveSettings = string.IsNullOrWhiteSpace(effectiveModel)
            ? settings
            : settings with { DefaultModel = effectiveModel.Trim() };
        var definition = InoAgentDefinition.For(effectiveSettings);
        return TryOptionalAsync("conversation-seat", () =>
            Conversations[InoModel.ConversationKeyOf(conversationId)].Seat("ino", definition));
    }

    public Task ConfigureSharedRoomAsync(string conversationKey, ThreadTrustPosture posture, ThreadKind kind, string title)
        => TryOptionalAsync("configure-shared-room", () =>
            Conversations[conversationKey].Configure(posture, kind, title));

    public async Task PasteLinkAsync(string conversationId, Guid requestId, string app, string input, string text)
    {
        var id = requestId.ToString("N");
        var kept = await Records.Read();
        if (!kept.Links.Any(link => link.Request == id))
        {
            await Records.Write(kept with { Links = [.. kept.Links.TakeLast(InoLinkCard.MaxLinksKept - 1), new InoLink(id, app, input)] });
        }

        await Conversations[InoModel.ConversationKeyOf(conversationId)]
            .Post(string.IsNullOrWhiteSpace(text) ? app : text, InoLinkCard.LinkPostId(requestId));
    }

    public Task<string?> ReadLinksJsonAsync()
        => ReadOptionalAsync<string?>("ino-links", null, async () =>
        {
            var records = await Records.Read();
            return records.Links.Length == 0 ? null : InoLinkCard.SerializeLinks(records.Links);
        });

    public Task<ThreadShelf?> ReadShelfAsync()
        => ReadOptionalAsync<ThreadShelf?>("thread-shelf", null, async () => await SessionList.Shelf());

    public Task<ThreadPage?> ReadSessionsAsync(int take = 20)
        => ReadOptionalAsync<ThreadPage?>("sessions-list", null, async () => await SessionList.List(archived: false, skip: 0, take: take));

    public Task<ThreadPage?> ReadArchivedSessionsAsync(int take = 50)
        => ReadOptionalAsync<ThreadPage?>("thread-history", null, async () => await SessionList.List(archived: true, skip: 0, take: take));

    public Task<string[]?> ReadRecentConversationsAsync()
        => ReadOptionalAsync<string[]?>("sessions-recent", null, async () =>
        {
            var page = await SessionList.List(archived: false, skip: 0, take: InoAppState.MaxRecentConversations);
            return [.. page.Entries.Select(static e => e.Id)];
        });

    public async Task OpenSessionAsync(string conversationId, string? specialistTitle = null)
    {
        if (Threads.IsLocalId(conversationId))
        {
            await TryOptionalAsync("session-open", () => SessionList.Open(conversationId));
            return;
        }

        if (AgentAppPolicy.TryAppIdOf(conversationId, out var appId))
        {
            var title = string.IsNullOrWhiteSpace(specialistTitle) ? appId : specialistTitle.Trim();
            await TryOptionalAsync("session-open", async () =>
            {
                await SessionList.Create(conversationId, title, ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant);
                await SessionList.Open(conversationId);
            });
        }
    }

    public Task MarkReadAsync(string conversationId, long revision)
        => revision <= 0 || string.IsNullOrWhiteSpace(conversationId)
            ? Task.CompletedTask
            : TryOptionalAsync("thread-mark-read", () => SessionList.MarkRead(conversationId, revision));

    public Task RenameSessionAsync(string conversationId, string title)
        => Threads.IsLocalId(conversationId)
            ? TryOptionalAsync("session-rename", () => SessionList.Rename(conversationId, title))
            : Task.CompletedTask;

    public Task SetSessionModelAsync(string conversationId, string modelId)
        => Threads.IsLocalId(conversationId) || AgentAppPolicy.IsSpecialistConversationId(conversationId)
            ? TryOptionalAsync("session-model", () => SessionList.SetModel(conversationId, modelId))
            : Task.CompletedTask;

    public Task SetFavouriteAsync(string conversationId, bool favourite)
        => TryOptionalAsync("thread-favourite", () => SessionList.SetFavourite(conversationId, favourite));

    public Task SetPinnedAsync(string conversationId, bool pinned)
        => TryOptionalAsync("thread-pin", () => SessionList.SetPinned(conversationId, pinned));

    public Task SetFolderAsync(string conversationId, string? folder)
        => TryOptionalAsync("thread-folder", () => SessionList.SetFolder(conversationId, folder));

    public Task ArchiveAsync(string conversationId)
        => TryOptionalAsync("thread-archive", () => SessionList.Archive(conversationId));

    public Task UnarchiveAsync(string conversationId)
        => TryOptionalAsync("thread-unarchive", () => SessionList.Unarchive(conversationId));

    public async Task ClearTodayAsync()
    {
        var shelf = await ReadShelfAsync();
        if (shelf is null) { return; }
        var today = shelf.Entries
            .Where(static e => e.Kind == ThreadKind.DirectAssistant && !e.IsFavourite && !e.IsPinned && string.IsNullOrWhiteSpace(e.Folder))
            .ToArray();
        foreach (var entry in today)
        {
            await TryOptionalAsync("thread-clear-today", () => SessionList.Archive(entry.Id));
        }
    }

    public Task<NeuronId?> CreateSharedRoomAsync(string title, ThreadKind kind)
        => ReadOptionalAsync<NeuronId?>("create-shared-room", null, async () => await SessionList.CreateShared(title, kind));

    public Task RegisterSquadSessionAsync(string conversationId, string title)
        => TryOptionalAsync("squad-session-register", () =>
            SessionList.Create(conversationId, title, ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad));

    public Task<Approval[]?> ReadApprovalsAsync()
        => ReadOptionalAsync<Approval[]?>("approvals", null, async () => [.. await Approvals.Pending()]);

    public Task<string[]?> ReadGrantSummariesAsync()
        => ReadOptionalAsync<string[]?>("grants", null, async () =>
        {
            var grants = await Grants.List();
            return InoModel.SummarizeGrants(grants, CallerApps.Assistant);
        });

    private async Task TryOptionalAsync(string target, Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, target); }
        }
    }

    private async Task<T> ReadOptionalAsync<T>(string target, T fallback, Func<Task<T>> action)
    {
        try { return await action(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, target); }
            return fallback;
        }
    }
}
