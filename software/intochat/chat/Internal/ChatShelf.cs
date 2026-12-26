using IntoChat.AI.Models;
using IntoChat.Sdk.AI;
using Microsoft.Extensions.Options;
using Orleans.Runtime;

namespace IntoChat.Chat.Internal;

[GenerateSerializer, Alias("chat.shelf-state")]
internal sealed record ChatShelfState(
    [property: Id(0)] Dictionary<string, ChatThreadSummaryDto> Threads,
    [property: Id(1)] long Revision)
{
    public ChatShelfState() : this(new Dictionary<string, ChatThreadSummaryDto>(StringComparer.OrdinalIgnoreCase), 0)
    {
    }
}

[GrainType(IChatShelf.TypeName)]
internal sealed partial class ChatShelf(
    [PersistentState("chat-shelf", "brain-state")] IPersistentState<ChatShelfState> state,
    IOptions<ChatOptions> options) : Neuron<ChatShelfState>(state), IChatShelf
{
    public Task<ChatShelfSnapshotDto> ReadShelfAsync(bool includeArchived = false, CancellationToken ct = default)
    {
        var items = State.Threads.Values
            .Where(t => includeArchived || !t.Archived)
            .OrderByDescending(t => t.Pinned)
            .ThenByDescending(t => t.UpdatedAt)
            .ToArray();

        return Task.FromResult(new ChatShelfSnapshotDto(items, State.Revision));
    }

    public Task<ChatThreadSummaryDto> CreateAssistantThreadAsync(
        string title,
        string agentHandle = ChatDefaults.DefaultAgentId,
        ModelId? model = null,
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
            model: model,
            ct: ct);
    }

    public Task<ChatThreadSummaryDto> CreateSpecialistThreadAsync(
        string title,
        string specialistHandle,
        ModelId? model = null,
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
            model: model,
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

    public async Task<ChatMessageDto> SendMessageAsync(string threadId, SendMessageRequest request, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        ArgumentNullException.ThrowIfNull(request);

        if (!State.Threads.TryGetValue(threadId, out var summary))
        {
            throw new KeyNotFoundException($"Chat thread '{threadId}' was not found.");
        }

        var conv = GetConversation(threadId);
        var msg = await conv.PostUserMessageAsync(new PostMessageCommand(
            Text: request.Text,
            ClientMessageId: request.ClientMessageId,
            TriggerAssistant: request.TriggerAssistant,
            MentionedHandles: request.MentionedHandles,
            AttachmentPaths: request.AttachmentPaths), ct);

        var preview = msg.Text.Length <= 80 ? msg.Text : msg.Text[..80];
        State.Threads[threadId] = summary with { LastPreview = preview, UpdatedAt = msg.At };
        var next = State with { Revision = State.Revision + 1 };
        await Save(next, new ChatShelfChanged(next.Revision));
        return msg;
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

    public Task ArchiveAsync(string threadId, bool archived = true, CancellationToken ct = default)
        => UpdateThreadAsync(threadId, t => t with { Archived = archived });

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

        var conv = GetConversation(threadId);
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
        await Save(next, new ChatShelfChanged(next.Revision));
        return summary;
    }

    private IConversation GetConversation(string threadId)
        => Get<IConversation>(new NeuronId(Id.Brain, IConversation.TypeName, threadId));

    private async Task UpdateThreadAsync(string threadId, Func<ChatThreadSummaryDto, ChatThreadSummaryDto> update)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        if (!State.Threads.TryGetValue(threadId, out var current))
        {
            throw new KeyNotFoundException($"Chat thread '{threadId}' was not found.");
        }

        State.Threads[threadId] = update(current) with { UpdatedAt = Clock.GetUtcNow() };
        var next = State with { Revision = State.Revision + 1 };
        await Save(next, new ChatShelfChanged(next.Revision));
    }
}
