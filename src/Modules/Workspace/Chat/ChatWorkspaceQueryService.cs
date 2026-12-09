using DigitalBrain;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Stateless CQRS read projection service for <see cref="ChatWorkspaceNeuron"/>.
/// Projects shelf snapshots, thread pages, model catalog options, and presence in single-pass calls.
/// </summary>
internal static class ChatWorkspaceQueryService
{
    private static async Task<T> TryReadAsync<T>(Func<Task<T>> read, T fallback, ILogger logger, string context)
    {
        try { return await read().ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Optional chat query read skipped ({Context}).", context);
            return fallback;
        }
    }

    public static async Task<ChatShelfDto> GetShelfAsync(
        BrainId ownBrain,
        string? persistedActiveThreadId,
        bool includeArchived,
        DateTimeOffset now,
        Func<bool, Task<ThreadEntry[]>> listThreadsAsync,
        Func<Task<Friend[]>> listFriendsAsync,
        Func<Task<int>> countPendingFriendRequestsAsync,
        Func<Task<UserSettingsState?>> readSettingsAsync,
        Func<Task<(ModelCard[] Cards, ModelAvailability[] Availability)>> readCatalogAsync,
        Func<string, Task<string?>> probeActiveCallRoomAsync,
        ILogger logger,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var active = await TryReadAsync(() => listThreadsAsync(false), [], logger, "active-threads").ConfigureAwait(true);
        var archived = includeArchived
            ? await TryReadAsync(() => listThreadsAsync(true), [], logger, "archived-threads").ConfigureAwait(true)
            : [];
        var friends = await TryReadAsync(listFriendsAsync, [], logger, "friends").ConfigureAwait(true);
        var pendingRequests = await TryReadAsync(countPendingFriendRequestsAsync, 0, logger, "pending-requests").ConfigureAwait(true);
        var settings = await TryReadAsync(readSettingsAsync, null, logger, "user-settings").ConfigureAwait(true);
        var (cards, availability) = await TryReadAsync(readCatalogAsync, ([], []), logger, "model-catalog").ConfigureAwait(true);

        var activeCallRooms = new Dictionary<string, string>(StringComparer.Ordinal);
        var activeId = string.IsNullOrWhiteSpace(persistedActiveThreadId) ? ChatWorkspaceDomain.MainThreadId : persistedActiveThreadId;
        var probeIds = active
            .Where(static e => !e.Archived && e.Kind is ThreadKind.DirectPerson or ThreadKind.SharedRoom)
            .Select(static e => e.Id)
            .Append(activeId)
            .Distinct(StringComparer.Ordinal)
            .Take(16)
            .ToArray();
        foreach (var probeId in probeIds)
        {
            if (await TryReadAsync(() => probeActiveCallRoomAsync(probeId), null, logger, "active-call-room").ConfigureAwait(true) is { Length: > 0 } roomId)
            {
                activeCallRooms[probeId] = roomId;
            }
        }

        var modelCatalog = ChatWorkspaceDomain.BuildModelCatalog(settings, cards, availability);
        return ChatWorkspaceDomain.BuildShelf(
            ownBrain,
            persistedActiveThreadId,
            active,
            archived,
            pendingRequests,
            modelCatalog,
            activeCallRooms,
            now,
            friends);
    }

    public static async Task<ChatThreadPageDto> GetThreadAsync(
        BrainId ownBrain,
        string threadId,
        long sinceRevision,
        DateTimeOffset now,
        Func<string, Task<ThreadEntry?>> getThreadEntryAsync,
        Func<NeuronId, long?, Task<ConversationView>> readConversationAsync,
        Func<string, Task<string?>> probeActiveCallRoomAsync,
        Func<string, IReadOnlyDictionary<string, DateTimeOffset>?> getTypingMap,
        ILogger logger,
        CancellationToken ct = default,
        string? viewerAccount = null,
        Func<Task<Friend[]>>? listFriendsAsync = null,
        Func<Task<ProfileState?>>? readProfileAsync = null,
        string? viewerPrincipal = null)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var entry = await TryReadAsync(() => getThreadEntryAsync(cleanId), null, logger, "thread-entry").ConfigureAwait(true);
        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(ownBrain, cleanId, entry);
        var view = await readConversationAsync(convId, sinceRevision > 0 ? sinceRevision : null).ConfigureAwait(true);
        var activeCallRoomId = await TryReadAsync(() => probeActiveCallRoomAsync(cleanId), null, logger, "thread-call-room").ConfigureAwait(true);
        var friends = listFriendsAsync is not null
            ? await TryReadAsync(listFriendsAsync, [], logger, "thread-friends").ConfigureAwait(true)
            : [];
        var profile = readProfileAsync is not null
            ? await TryReadAsync(readProfileAsync, null, logger, "thread-profile").ConfigureAwait(true)
            : null;
        var ownDisplay = !string.IsNullOrWhiteSpace(profile?.DisplayName) && !string.Equals(profile.DisplayName, "User", StringComparison.Ordinal)
            ? profile.DisplayName
            : null;
        var ownAvatar = !string.IsNullOrWhiteSpace(profile?.AvatarUrl) ? profile.AvatarUrl : null;

        var summary = entry is not null
            ? ChatWorkspaceDomain.ToSummary(ownBrain, entry, activeCallRoomId, friends)
            : (ChatWorkspaceDomain.IsMain(cleanId)
                ? ChatWorkspaceDomain.SynthesizeMainSummary(ownBrain, now, activeCallRoomId)
                : new ChatThreadSummaryDto(
                    Id: cleanId,
                    Title: string.IsNullOrWhiteSpace(view.Title) ? cleanId : view.Title,
                    Kind: view.Kind,
                    TrustPosture: view.TrustPosture,
                    UpdatedAt: now,
                    Preview: null,
                    UnreadCount: 0,
                    IsPinned: false,
                    IsFavourite: false,
                    Archived: false,
                    Folder: null,
                    IsHost: convId.Brain == ownBrain,
                    ModelChoice: null,
                    HostBrainId: convId.Brain.Value,
                    CanCall: true,
                    ActiveCallRoomId: activeCallRoomId,
                    IsMain: false,
                    IncludeIno: view.Kind is ThreadKind.DirectAssistant or ThreadKind.Squad
                        || view.SeatedAgents.Any(static a => string.Equals(a.AgentId, ChatAssistantDefinition.DefaultAgentId, StringComparison.OrdinalIgnoreCase))));

        var messages = ChatWorkspaceDomain.ProjectMessages(
            view,
            viewerAccount,
            friends,
            ownDisplay,
            ownAvatar,
            viewerPrincipal: viewerPrincipal,
            viewerBrainId: ownBrain.Value);
        var presence = ChatWorkspaceDomain.ProjectPresence(view, getTypingMap(cleanId), now, friends, viewerAccount, ownDisplay);
        var activeModelId = entry?.ModelChoice
            ?? view.SeatedAgents.FirstOrDefault(static a => a.IsLead)?.Model?.Value
            ?? view.SeatedAgents.FirstOrDefault(static a => a.Model is not null)?.Model?.Value;

        return new ChatThreadPageDto(
            Thread: summary,
            Revision: view.Revision,
            Messages: messages,
            HasActiveRun: view.Active is not null,
            ActiveRunId: view.Active?.RunId,
            Blocked: view.Blocked,
            BlockedReason: view.BlockedReason,
            SeatedAgents: view.SeatedAgents,
            Presence: presence,
            ActiveModelId: activeModelId);
    }

    public static async Task<ChatPresenceMemberDto[]> GetPresenceAsync(
        BrainId ownBrain,
        string threadId,
        DateTimeOffset now,
        Func<string, Task<ThreadEntry?>> getThreadEntryAsync,
        Func<NeuronId, Task<ConversationView>> readConversationAsync,
        Func<string, IReadOnlyDictionary<string, DateTimeOffset>?> getTypingMap,
        ILogger logger,
        CancellationToken ct = default,
        string? viewerAccount = null,
        Func<Task<Friend[]>>? listFriendsAsync = null)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var entry = await TryReadAsync(() => getThreadEntryAsync(cleanId), null, logger, "presence-thread-entry").ConfigureAwait(true);
        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(ownBrain, cleanId, entry);
        var view = await readConversationAsync(convId).ConfigureAwait(true);
        var friends = listFriendsAsync is not null
            ? await TryReadAsync(listFriendsAsync, [], logger, "presence-friends").ConfigureAwait(true)
            : [];
        return ChatWorkspaceDomain.ProjectPresence(view, getTypingMap(cleanId), now, friends, viewerAccount);
    }
}
