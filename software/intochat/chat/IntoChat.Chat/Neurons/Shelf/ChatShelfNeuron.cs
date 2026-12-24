using IntoChat.Chat;
using IntoChat.Chat.Contracts;
using IntoChat.Invocation;
using IntoChat.State;
using IntoChat.UI;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Modules.Apps;

[GenerateSerializer, Alias("chat.shelf-state")]
[ExportableState]
internal sealed record ChatShelfState
{
    [Id(0)] public long Revision { get; init; }
    [Id(1)] public string ActiveThreadId { get; init; } = ChatWorkspaceDomain.MainThreadId;
    [Id(2)] public ThreadEntry[] Entries { get; init; } = [];
}

internal interface IChatShelfGrain : IChatShelf, IGrainWithStringKey;

[GrainType(IChatShelf.TypeName)]
internal sealed class ChatShelfNeuron(
    [PersistentState("chat-shelf", "brain-state")] IPersistentState<ChatShelfState> state)
    : AggregateGrainBase<ChatShelfState>(state), IChatShelfGrain
{
    static ChatShelfNeuron()
    {
        RuntimeProtocol.Register(ChatContractsJsonContext.Default);
    }

    public Task<ChatThreadSummaryDto[]> ListThreadsAsync(bool includeArchived = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var results = State.Entries
            .Where(e => includeArchived || !e.Archived)
            .OrderByDescending(static e => e.IsPinned)
            .ThenByDescending(static e => e.UpdatedAt)
            .Select(e => ChatWorkspaceDomain.ToSummary(Id.Brain, e))
            .ToArray();
        return Task.FromResult(results);
    }

    public async Task<ChatThreadSummaryDto> CreateSessionAsync(string title, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ct.ThrowIfCancellationRequested();

        var threadId = $"t-{Guid.NewGuid():N}";
        var conversationId = new NeuronId(Id.Brain, IConversation.TypeName, threadId);
        var entry = new ThreadEntry(
            Id: threadId,
            Title: title.Trim(),
            UpdatedAt: Clock.GetUtcNow(),
            Archived: false,
            ModelChoice: null,
            Thread: conversationId,
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            Kind: ThreadKind.DirectAssistant,
            IsHost: true,
            IncludeIno: true);

        var next = State with
        {
            Revision = State.Revision + 1,
            ActiveThreadId = threadId,
            Entries = [.. State.Entries, entry],
        };
        await Save(next, new ChatShelfChanged("session-created", threadId)).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(Id.Brain, entry);
    }

    public async Task<ChatMessageDto> SendMessageAsync(string threadId, string text, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ct.ThrowIfCancellationRequested();

        var index = Array.FindIndex(State.Entries, e => string.Equals(e.Id, threadId, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new KeyNotFoundException($"Chat thread '{threadId}' does not exist.");
        }

        var existing = State.Entries[index];
        var conversationId = new NeuronId(Id.Brain, IConversation.TypeName, threadId);
        var conversation = Brain.Get<IConversation>(conversationId);
        var message = await conversation.AppendUserMessageAsync(Id.Brain.Value, text, ct).ConfigureAwait(true);

        var updated = existing with
        {
            UpdatedAt = message.At,
            Preview = text.Length > 120 ? text[..120] : text,
        };
        var entries = (ThreadEntry[])State.Entries.Clone();
        entries[index] = updated;
        await Store(State with { Revision = State.Revision + 1, Entries = entries }).ConfigureAwait(true);

        var sent = new ChatMessageSent(
            ThreadId: threadId,
            RunId: null,
            Revision: State.Revision,
            ModelId: existing.ModelChoice,
            EntryId: new EntryId(message.EntryId));
        var turnRequested = new AgentTurnRequested(
            Thread: conversationId,
            AgentHandle: "ino",
            UserMessage: text,
            MessageId: message.EntryId,
            ModelId: existing.ModelChoice,
            OriginPersonAccount: Id.Brain.Value);

        await Publish(sent).ConfigureAwait(true);
        await Publish(turnRequested).ConfigureAwait(true);
        return message;
    }

    public async Task SetPinnedAsync(string threadId, bool pinned, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        ct.ThrowIfCancellationRequested();

        var index = Array.FindIndex(State.Entries, e => string.Equals(e.Id, threadId, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new KeyNotFoundException($"Chat thread '{threadId}' does not exist.");
        }

        var entries = (ThreadEntry[])State.Entries.Clone();
        entries[index] = entries[index] with { IsPinned = pinned, UpdatedAt = Clock.GetUtcNow() };
        await Store(State with { Revision = State.Revision + 1, Entries = entries }).ConfigureAwait(true);
    }

    public async Task ArchiveAsync(string threadId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        ct.ThrowIfCancellationRequested();

        var index = Array.FindIndex(State.Entries, e => string.Equals(e.Id, threadId, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new KeyNotFoundException($"Chat thread '{threadId}' does not exist.");
        }

        var entries = (ThreadEntry[])State.Entries.Clone();
        entries[index] = entries[index] with { Archived = true, UpdatedAt = Clock.GetUtcNow() };
        await Store(State with { Revision = State.Revision + 1, Entries = entries }).ConfigureAwait(true);
    }
}
