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
    public static async Task<ChatShelfDto> GetShelfAsync(
        BrainId ownBrain,
        string? persistedActiveThreadId,
        bool includeArchived,
        DateTimeOffset now,
        Func<bool, Task<ThreadEntry[]>> listThreadsAsync,
        Func<Task<int>> countPendingFriendRequestsAsync,
        Func<Task<UserSettingsState?>> readSettingsAsync,
        Func<Task<(ModelCard[] Cards, ModelAvailability[] Availability)>> readCatalogAsync,
        Func<string, Task<string?>> probeActiveCallRoomAsync,
        ILogger logger,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        ThreadEntry[] active = [];
        try
        {
            active = await listThreadsAsync(false).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Thread directory active listing unavailable for brain '{Brain}'.", ownBrain.Value);
        }

        ThreadEntry[] archived = [];
        if (includeArchived)
        {
            try
            {
                archived = await listThreadsAsync(true).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogDebug(error, "Thread directory archived listing unavailable for brain '{Brain}'.", ownBrain.Value);
            }
        }

        var pendingRequests = 0;
        try
        {
            pendingRequests = await countPendingFriendRequestsAsync().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Pending friend request count skipped for brain '{Brain}'.", ownBrain.Value);
        }

        UserSettingsState? settings = null;
        try
        {
            settings = await readSettingsAsync().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "User settings read skipped while building chat shelf for brain '{Brain}'.", ownBrain.Value);
        }

        ModelCard[] cards = [];
        ModelAvailability[] availability = [];
        try
        {
            (cards, availability) = await readCatalogAsync().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Model catalog read skipped while building chat shelf for brain '{Brain}'.", ownBrain.Value);
        }

        var activeCallRooms = new Dictionary<string, string>(StringComparer.Ordinal);
        var activeId = string.IsNullOrWhiteSpace(persistedActiveThreadId) ? ChatWorkspaceDomain.MainThreadId : persistedActiveThreadId;
        try
        {
            if (await probeActiveCallRoomAsync(activeId).ConfigureAwait(true) is { Length: > 0 } roomId)
            {
                activeCallRooms[activeId] = roomId;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Active call room probe skipped for thread '{ThreadId}'.", activeId);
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
            now);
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
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();

        ThreadEntry? entry = null;
        try
        {
            entry = await getThreadEntryAsync(cleanId).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Thread directory lookup skipped for '{ThreadId}'.", cleanId);
        }

        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(ownBrain, cleanId, entry);
        var view = await readConversationAsync(convId, sinceRevision > 0 ? sinceRevision : null).ConfigureAwait(true);

        string? activeCallRoomId = null;
        try
        {
            activeCallRoomId = await probeActiveCallRoomAsync(cleanId).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Active call room probe skipped for thread '{ThreadId}'.", cleanId);
        }

        var summary = entry is not null
            ? ChatWorkspaceDomain.ToSummary(ownBrain, entry, activeCallRoomId)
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

        var messages = ChatWorkspaceDomain.ProjectMessages(view);
        var presence = ChatWorkspaceDomain.ProjectPresence(view, getTypingMap(cleanId), now);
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
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        ThreadEntry? entry = null;
        try
        {
            entry = await getThreadEntryAsync(cleanId).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Thread directory lookup skipped during GetPresence for '{ThreadId}'.", cleanId);
        }

        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(ownBrain, cleanId, entry);
        var view = await readConversationAsync(convId).ConfigureAwait(true);
        return ChatWorkspaceDomain.ProjectPresence(view, getTypingMap(cleanId), now);
    }
}
