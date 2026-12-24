using IntoChat.Access;
using IntoChat.Chat.Contracts;
using IntoChat.Invocation;

namespace IntoChat.Chat;

[GenerateSerializer, Alias("chat.shelf-state")]
public sealed record ChatShelfState
{
    [Id(0)] public Dictionary<string, ChatThreadSummaryDto> Threads { get; init; } = new(StringComparer.Ordinal);
}

[Neuron(IChatShelf.TypeName)]
public sealed class ChatShelfNeuron : Neuron<ChatShelfState>, IChatShelf
{
    public Task<ChatThreadSummaryDto[]> ListThreadsAsync(bool includeArchived = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var results = State.Threads.Values
            .Where(t => includeArchived || !t.Archived)
            .OrderByDescending(static t => t.IsPinned)
            .ThenByDescending(static t => t.UpdatedAt)
            .ToArray();
        return Task.FromResult(results);
    }

    public async Task<ChatThreadSummaryDto> CreateSessionAsync(string title, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ct.ThrowIfCancellationRequested();

        var id = $"t-{Guid.NewGuid():N}";
        var now = DateTimeOffset.UtcNow;
        var summary = new ChatThreadSummaryDto(
            Id: id,
            Title: title.Trim(),
            Kind: ThreadKind.DirectAssistant,
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            UpdatedAt: now,
            Preview: null,
            UnreadCount: 0,
            IsPinned: false,
            IsFavourite: false,
            Archived: false,
            Folder: null,
            IsHost: true,
            ModelChoice: null,
            HostBrainId: Id.Brain.Value,
            CanCall: false,
            ActiveCallRoomId: null,
            IsMain: State.Threads.Count == 0,
            IncludeIno: true,
            Thread: id);

        var next = new Dictionary<string, ChatThreadSummaryDto>(State.Threads, StringComparer.Ordinal)
        {
            [id] = summary,
        };

        await Save(State with { Threads = next }, Array.Empty<Signal>()).ConfigureAwait(true);
        return summary;
    }

    public async Task<ChatMessageDto> SendMessageAsync(string threadId, string text, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ct.ThrowIfCancellationRequested();

        if (!State.Threads.TryGetValue(threadId, out var existing))
        {
            throw new KeyNotFoundException($"Chat thread '{threadId}' does not exist.");
        }

        var conversationId = new NeuronId(Id.Brain, IConversation.TypeName, threadId);
        var conversation = Brain.Get<IConversation>(conversationId);
        var message = await conversation.AppendUserMessageAsync(Id.Brain.Value, text, ct).ConfigureAwait(true);

        var updated = existing with
        {
            UpdatedAt = message.At,
            Preview = text.Length > 120 ? text[..120] : text,
        };

        var next = new Dictionary<string, ChatThreadSummaryDto>(State.Threads, StringComparer.Ordinal)
        {
            [threadId] = updated,
        };

        var sentSignal = new ChatMessageSent(
            ThreadId: threadId,
            RunId: null,
            Revision: 1,
            ModelId: existing.ModelChoice,
            EntryId: new EntryId(message.EntryId));

        var turnSignal = new AgentTurnRequested(
            Thread: conversationId,
            AgentHandle: "ino",
            UserMessage: text,
            MessageId: message.EntryId,
            ModelId: existing.ModelChoice,
            OriginPersonAccount: Id.Brain.Value);

        await Save(State with { Threads = next }, sentSignal, turnSignal).ConfigureAwait(true);
        return message;
    }

    public async Task SetPinnedAsync(string threadId, bool pinned, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        ct.ThrowIfCancellationRequested();

        if (!State.Threads.TryGetValue(threadId, out var existing))
        {
            throw new KeyNotFoundException($"Chat thread '{threadId}' does not exist.");
        }

        var next = new Dictionary<string, ChatThreadSummaryDto>(State.Threads, StringComparer.Ordinal)
        {
            [threadId] = existing with { IsPinned = pinned, UpdatedAt = DateTimeOffset.UtcNow },
        };

        await Save(State with { Threads = next }, Array.Empty<Signal>()).ConfigureAwait(true);
    }

    public async Task ArchiveAsync(string threadId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        ct.ThrowIfCancellationRequested();

        if (!State.Threads.TryGetValue(threadId, out var existing))
        {
            throw new KeyNotFoundException($"Chat thread '{threadId}' does not exist.");
        }

        var next = new Dictionary<string, ChatThreadSummaryDto>(State.Threads, StringComparer.Ordinal)
        {
            [threadId] = existing with { Archived = true, UpdatedAt = DateTimeOffset.UtcNow },
        };

        await Save(State with { Threads = next }, Array.Empty<Signal>()).ConfigureAwait(true);
    }
}
