using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Options;
using Microsoft.Extensions.Options;
using Orleans.Runtime;

namespace IntoChat.Software.Chat.Internal;

[GenerateSerializer, Alias("chat.history-state")]
internal sealed record ChatHistoryState(
    [property: Id(0)] Dictionary<string, ChatThreadSummaryDto> Threads,
    [property: Id(1)] long Revision)
{
    public ChatHistoryState() : this(new Dictionary<string, ChatThreadSummaryDto>(StringComparer.OrdinalIgnoreCase), 0)
    {
    }
}

[GrainType(IChatHistory.TypeName)]
internal sealed class ChatHistory(
    [PersistentState("chat-history", "brain-state")] IPersistentState<ChatHistoryState> state,
    IOptions<ChatOptions> options,
    IChatSearchIndex? searchIndex = null) : Neuron<ChatHistoryState>(state), IChatHistory
{
    public async Task<ChatSearchResultDto> SearchAsync(
        string query,
        ChatSearchScope scope = ChatSearchScope.Active,
        int limit = 20,
        CancellationToken ct = default)
    {
        var trimmed = (query ?? string.Empty).Trim();
        if (trimmed.Length == 0 || searchIndex is null)
        {
            return new ChatSearchResultDto(trimmed, scope, [], 0);
        }

        await EnsureBackfilledAsync(ct);
        return await searchIndex.SearchAsync(Id.Brain.Value, trimmed, scope, limit, ct);
    }

    public Task<ChatHistorySnapshotDto> ReadHistoryAsync(bool includeArchived = false, CancellationToken ct = default)
    {
        var items = State.Threads.Values
            .Where(t => includeArchived || !t.Archived)
            .OrderByDescending(t => t.Pinned)
            .ThenByDescending(t => t.UpdatedAt)
            .ToArray();

        return Task.FromResult(new ChatHistorySnapshotDto(items, State.Revision));
    }

    public Task<ChatThreadSummaryDto> CreateAssistantThreadAsync(
        string title,
        string agentHandle = ChatDefaults.DefaultAgentId,
        ModelId? explicitModel = null,
        CancellationToken ct = default)
    {
        var handle = string.IsNullOrWhiteSpace(agentHandle) ? options.Value.DefaultAgentHandle : agentHandle.Trim();
        return CreateThreadCoreAsync(
            title: title,
            kind: ThreadKind.DirectAssistant,
            posture: ThreadTrustPosture.OwnerTrusted,
            leadAgentHandle: handle,
            specialistHandles: [],
            participants: [],
            includeRoomOnlyIno: false,
            model: explicitModel,
            ct: ct);
    }

    public Task<ChatThreadSummaryDto> CreateSpecialistThreadAsync(
        string title,
        string specialistHandle,
        ModelId? explicitModel = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(specialistHandle);
        return CreateThreadCoreAsync(
            title: title,
            kind: ThreadKind.SpecialistAssistant,
            posture: ThreadTrustPosture.OwnerTrusted,
            leadAgentHandle: specialistHandle.Trim(),
            specialistHandles: [specialistHandle.Trim()],
            participants: [],
            includeRoomOnlyIno: false,
            model: explicitModel,
            ct: ct);
    }

    public Task<ChatThreadSummaryDto> CreateSquadRoomAsync(
        string title,
        string leadAgentHandle,
        string[] specialistHandles,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leadAgentHandle);
        var normalized = (specialistHandles ?? [])
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return CreateThreadCoreAsync(
            title: title,
            kind: ThreadKind.AgentSquad,
            posture: ThreadTrustPosture.OwnerTrusted,
            leadAgentHandle: leadAgentHandle.Trim(),
            specialistHandles: normalized,
            participants: [],
            includeRoomOnlyIno: false,
            model: null,
            ct: ct);
    }

    public Task<ChatThreadSummaryDto> CreateFriendDmAsync(
        AccountId friend,
        BrainId friendBrain,
        CancellationToken ct = default)
    {
        if (!options.Value.EnableE2eeRooms)
        {
            throw new InvalidOperationException("E2EE rooms are disabled in ChatOptions.");
        }

        var participant = new RoomParticipant(friend, friendBrain, friend.Value);
        return CreateThreadCoreAsync(
            title: friend.Value,
            kind: ThreadKind.DirectFriendE2ee,
            posture: ThreadTrustPosture.CrossBrainShared,
            leadAgentHandle: ChatDefaults.DefaultAgentId,
            specialistHandles: [],
            participants: [participant],
            includeRoomOnlyIno: false,
            model: null,
            ct: ct);
    }

    public Task<ChatThreadSummaryDto> CreateSharedRoomAsync(
        string title,
        RoomParticipant[] members,
        bool includeRoomOnlyIno = true,
        CancellationToken ct = default)
    {
        if (!options.Value.EnableE2eeRooms)
        {
            throw new InvalidOperationException("E2EE rooms are disabled in ChatOptions.");
        }

        return CreateThreadCoreAsync(
            title: title,
            kind: ThreadKind.SharedGroupRoomE2ee,
            posture: ThreadTrustPosture.CrossBrainShared,
            leadAgentHandle: ChatDefaults.DefaultAgentId,
            specialistHandles: [],
            participants: members ?? [],
            includeRoomOnlyIno: includeRoomOnlyIno,
            model: null,
            ct: ct);
    }

    public async Task TouchThreadAsync(string threadId, string? preview, DateTimeOffset updatedAt, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(threadId))
        {
            return;
        }

        var trimmedPreview = string.IsNullOrWhiteSpace(preview)
            ? null
            : preview.Length <= 80 ? preview : preview[..80];

        if (!State.Threads.TryGetValue(threadId, out var current))
        {
            current = CreateImplicitSummary(threadId, "New chat", updatedAt);
        }

        var updated = current with { LastPreview = trimmedPreview ?? current.LastPreview, UpdatedAt = updatedAt };
        State.Threads[threadId] = updated;
        var next = State with { Revision = State.Revision + 1 };
        await Save(next, new ChatHistoryChanged(next.Revision));

        if (searchIndex is not null)
        {
            await searchIndex.UpsertThreadAsync(Id.Brain.Value, threadId, updated.Title, updated.Archived, updated.UpdatedAt, ct);
        }
    }

    public async Task RenameThreadAsync(string threadId, string title, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var clean = title.Trim();
        await UpsertThreadAsync(threadId, clean, t => t with { Title = clean });
        if (searchIndex is not null)
        {
            await searchIndex.RenameThreadAsync(Id.Brain.Value, threadId, clean, ct);
        }
    }

    public Task SetPinnedAsync(string threadId, bool pinned, CancellationToken ct = default)
        => UpdateThreadAsync(threadId, t => t with { Pinned = pinned });

    public Task SetFavouriteAsync(string threadId, bool favourite, CancellationToken ct = default)
        => UpdateThreadAsync(threadId, t => t with { Favourite = favourite });

    public Task MoveToFolderAsync(string threadId, string? folder, CancellationToken ct = default)
    {
        var normalized = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
        return UpdateThreadAsync(threadId, t => t with { Folder = normalized });
    }

    public async Task ArchiveAsync(string threadId, bool archived = true, CancellationToken ct = default)
    {
        await UpdateThreadAsync(threadId, t => t with { Archived = archived });
        if (searchIndex is not null)
        {
            await searchIndex.SetArchivedAsync(Id.Brain.Value, threadId, archived, ct);
        }
    }

    public async Task DeleteThreadAsync(string threadId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        if (!State.Threads.Remove(threadId))
        {
            return;
        }

        var next = State with { Revision = State.Revision + 1 };
        await Save(next, new ChatHistoryChanged(next.Revision));
        if (searchIndex is not null)
        {
            await searchIndex.DeleteThreadAsync(Id.Brain.Value, threadId, ct);
        }
    }

    private async Task<ChatThreadSummaryDto> CreateThreadCoreAsync(
        string title,
        ThreadKind kind,
        ThreadTrustPosture posture,
        string leadAgentHandle,
        string[] specialistHandles,
        RoomParticipant[] participants,
        bool includeRoomOnlyIno,
        ModelId? model,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var threadId = ConversationId.New().Value;
        var now = Clock.GetUtcNow();
        var summary = new ChatThreadSummaryDto(
            Id: threadId,
            Title: title.Trim(),
            Kind: kind,
            TrustPosture: posture,
            LeadAgentHandle: leadAgentHandle,
            SpecialistHandles: specialistHandles,
            Participants: participants,
            IncludeRoomOnlyIno: includeRoomOnlyIno,
            Pinned: false,
            Favourite: false,
            Archived: false,
            Folder: null,
            LastPreview: null,
            UpdatedAt: now,
            ExplicitModel: model);

        var conv = Get<IConversation>(this.PeerId<IConversation>(threadId));
        await conv.InitializeAsync(new InitializeConversationCommand(
            Title: summary.Title,
            Kind: kind,
            TrustPosture: posture,
            OwnerBrainId: Id.Brain.Value,
            LeadAgentHandle: leadAgentHandle,
            SpecialistHandles: specialistHandles,
            Participants: participants,
            IncludeRoomOnlyIno: includeRoomOnlyIno,
            ExplicitModel: model), ct);

        State.Threads[threadId] = summary;
        var next = State with { Revision = State.Revision + 1 };
        await Save(next, new ChatHistoryChanged(next.Revision));
        if (searchIndex is not null)
        {
            await searchIndex.UpsertThreadAsync(Id.Brain.Value, summary.Id, summary.Title, summary.Archived, summary.UpdatedAt, ct);
        }

        return summary;
    }

    private async Task EnsureBackfilledAsync(CancellationToken ct)
    {
        if (searchIndex is null || State.Threads.Count == 0)
        {
            return;
        }

        var brainId = Id.Brain.Value;
        var backfilled = await searchIndex.HasCompletedBackfillAsync(brainId, ct);
        var indexedThreads = await searchIndex.GetIndexedThreadIdsAsync(brainId, ct);

        var threadsToBackfill = backfilled
            ? State.Threads.Values.Where(t => !indexedThreads.Contains(t.Id)).ToArray()
            : State.Threads.Values.ToArray();

        if (threadsToBackfill.Length == 0 && backfilled)
        {
            return;
        }

        var seeds = new List<ChatSearchThreadSeed>(threadsToBackfill.Length);
        foreach (var thread in threadsToBackfill)
        {
            ChatMessageDto[] messages = [];
            try
            {
                var conv = Get<IConversation>(this.PeerId<IConversation>(thread.Id));
                var page = await conv.ReadPageAsync(ct: ct);
                messages = page.Messages;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }

            seeds.Add(new ChatSearchThreadSeed(
                ThreadId: thread.Id,
                Title: thread.Title,
                Archived: thread.Archived,
                UpdatedAt: thread.UpdatedAt,
                Messages: messages));
        }

        await searchIndex.BackfillThreadsAsync(brainId, seeds, ct);
    }

    private async Task UpsertThreadAsync(string threadId, string fallbackTitle, Func<ChatThreadSummaryDto, ChatThreadSummaryDto> update)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        var now = Clock.GetUtcNow();
        var current = State.Threads.TryGetValue(threadId, out var existing)
            ? existing
            : CreateImplicitSummary(threadId, fallbackTitle, now);

        State.Threads[threadId] = update(current) with { UpdatedAt = now };
        var next = State with { Revision = State.Revision + 1 };
        await Save(next, new ChatHistoryChanged(next.Revision));
    }

    private ChatThreadSummaryDto CreateImplicitSummary(string threadId, string title, DateTimeOffset now) => new(
        Id: threadId,
        Title: string.IsNullOrWhiteSpace(title) ? "New chat" : title.Trim(),
        Kind: ThreadKind.DirectAssistant,
        TrustPosture: ThreadTrustPosture.OwnerTrusted,
        LeadAgentHandle: options.Value.DefaultAgentHandle,
        SpecialistHandles: [],
        Participants: [],
        IncludeRoomOnlyIno: false,
        Pinned: false,
        Favourite: false,
        Archived: false,
        Folder: null,
        LastPreview: null,
        UpdatedAt: now,
        ExplicitModel: null);

    private async Task UpdateThreadAsync(string threadId, Func<ChatThreadSummaryDto, ChatThreadSummaryDto> update)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        if (!State.Threads.TryGetValue(threadId, out var current))
        {
            throw new KeyNotFoundException($"Chat thread '{threadId}' was not found.");
        }

        State.Threads[threadId] = update(current) with { UpdatedAt = Clock.GetUtcNow() };
        var next = State with { Revision = State.Revision + 1 };
        await Save(next, new ChatHistoryChanged(next.Revision));
    }
}
