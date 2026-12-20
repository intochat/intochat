using DigitalBrain;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal static partial class ChatWorkspaceQueryService
{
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
        ILogger logger,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var activeTask = TryReadAsync(() => listThreadsAsync(false), [], logger, "active-threads");
        var archivedTask = includeArchived ? TryReadAsync(() => listThreadsAsync(true), [], logger, "archived-threads") : Task.FromResult(Array.Empty<ThreadEntry>());
        var friendsTask = TryReadAsync(listFriendsAsync, [], logger, "friends");
        var pendingRequestsTask = TryReadAsync(countPendingFriendRequestsAsync, 0, logger, "pending-requests");
        var settingsTask = TryReadAsync(readSettingsAsync, null, logger, "user-settings");
        var catalogTask = TryReadAsync(readCatalogAsync, ([], []), logger, "model-catalog");

        await Task.WhenAll(activeTask, archivedTask, friendsTask, pendingRequestsTask, settingsTask, catalogTask).ConfigureAwait(true);

        var active = await activeTask.ConfigureAwait(true);
        var archived = await archivedTask.ConfigureAwait(true);
        var friends = await friendsTask.ConfigureAwait(true);
        var pendingRequests = await pendingRequestsTask.ConfigureAwait(true);
        var settings = await settingsTask.ConfigureAwait(true);
        var (cards, availability) = await catalogTask.ConfigureAwait(true);

        var modelCatalog = ChatWorkspaceDomain.BuildModelCatalog(settings, cards, availability);
        return ChatWorkspaceDomain.BuildShelf(ownBrain, persistedActiveThreadId, active, archived, pendingRequests, modelCatalog, now, friends);
    }

    public static async Task<ChatThreadPageDto> GetThreadAsync(
        BrainId ownBrain,
        string threadId,
        long sinceRevision,
        DateTimeOffset now,
        Func<string, Task<ThreadEntry?>> getThreadEntryAsync,
        Func<NeuronId, long?, Task<ConversationView>> readConversationAsync,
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
        var friends = listFriendsAsync is not null ? await TryReadAsync(listFriendsAsync, [], logger, "thread-friends").ConfigureAwait(true) : [];
        var profile = readProfileAsync is not null ? await TryReadAsync(readProfileAsync, null, logger, "thread-profile").ConfigureAwait(true) : null;
        var ownDisplay = !string.IsNullOrWhiteSpace(profile?.DisplayName) && !string.Equals(profile.DisplayName, "User", StringComparison.Ordinal) ? profile.DisplayName : null;
        var ownAvatar = !string.IsNullOrWhiteSpace(profile?.AvatarUrl) ? profile.AvatarUrl : null;

        var summary = BuildThreadSummary(ownBrain, cleanId, convId, entry, view, friends, now) with { MemberCount = view.Participants.Length };
        var messages = ChatWorkspaceDomain.ProjectMessages(view, viewerAccount, friends, ownDisplay, ownAvatar, viewerPrincipal, ownBrain.Value);
        var presence = ChatWorkspaceDomain.ProjectPresence(view, getTypingMap(cleanId), now, friends, viewerAccount, ownDisplay);
        var activeModelId = entry?.ModelChoice ?? view.SeatedAgents.FirstOrDefault(static a => a.IsLead)?.Model?.Value ?? view.SeatedAgents.FirstOrDefault(static a => a.Model is not null)?.Model?.Value;
        return new ChatThreadPageDto(summary, view.Revision, messages, view.Active is not null, view.Active?.RunId, view.Blocked, view.BlockedReason, view.SeatedAgents, presence, activeModelId);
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
        var friends = listFriendsAsync is not null ? await TryReadAsync(listFriendsAsync, [], logger, "presence-friends").ConfigureAwait(true) : [];
        return ChatWorkspaceDomain.ProjectPresence(view, getTypingMap(cleanId), now, friends, viewerAccount);
    }

    private static ChatThreadSummaryDto BuildThreadSummary(
        BrainId ownBrain, string cleanId, NeuronId convId, ThreadEntry? entry, ConversationView view, Friend[] friends, DateTimeOffset now)
    {
        if (entry is not null) { return ChatWorkspaceDomain.ToSummary(ownBrain, entry, friends); }
        if (ChatWorkspaceDomain.IsMain(cleanId)) { return ChatWorkspaceDomain.SynthesizeMainSummary(ownBrain, now); }
        var includeIno = view.Kind is ThreadKind.DirectAssistant or ThreadKind.Squad
            || view.SeatedAgents.Any(static a => string.Equals(a.AgentId, InoAssistantDefinition.DefaultAgentId, StringComparison.OrdinalIgnoreCase));
        return new ChatThreadSummaryDto(cleanId, string.IsNullOrWhiteSpace(view.Title) ? cleanId : view.Title, view.Kind, view.TrustPosture,
            now, null, 0, false, false, false, null, convId.Brain == ownBrain, null, convId.Brain.Value, true, null, false, includeIno,
            Thread: ThreadRef.From(convId).ToWire());
    }

    private static async Task<T> TryReadAsync<T>(Func<Task<T>> read, T fallback, ILogger logger, string context)
    {
        try { return await read().ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { LogOptionalReadSkipped(logger, error, context); return fallback; }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional chat query read skipped ({Context}).")]
    private static partial void LogOptionalReadSkipped(ILogger logger, Exception error, string context);
}
