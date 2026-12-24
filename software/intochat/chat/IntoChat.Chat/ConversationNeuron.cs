using IntoChat.Chat.Contracts;
using IntoChat.Invocation;

namespace IntoChat.Chat;

[GenerateSerializer, Alias("chat.conversation-state")]
public sealed record ConversationState
{
    [Id(0)] public long Revision { get; init; }
    [Id(1)] public List<ChatMessageDto> Messages { get; init; } = [];
    [Id(2)] public string? ActiveReplyId { get; init; }
    [Id(3)] public string? ActiveAgentHandle { get; init; }
    [Id(4)] public string ActiveReplyBuffer { get; init; } = string.Empty;
    [Id(5)] public string? ActiveInReplyTo { get; init; }
}

[Neuron(IConversation.TypeName)]
public sealed class ConversationNeuron : Neuron<ConversationState>, IConversation
{
    public Task<ChatThreadPageDto> ReadPageAsync(long sinceRevision = 0, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = sinceRevision;

        var summary = new ChatThreadSummaryDto(
            Id: Id.Key,
            Title: Id.Key,
            Kind: ThreadKind.DirectAssistant,
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            UpdatedAt: State.Messages.Count > 0 ? State.Messages[^1].At : DateTimeOffset.UtcNow,
            Preview: State.Messages.Count > 0 ? State.Messages[^1].Text : null,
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
            IsMain: false,
            IncludeIno: true,
            Thread: Id.Key);

        var page = new ChatThreadPageDto(
            Thread: summary,
            Revision: State.Revision,
            Messages: [.. State.Messages],
            HasActiveRun: State.ActiveReplyId is not null,
            ActiveRunId: State.ActiveReplyId,
            Blocked: false,
            BlockedReason: null,
            SeatedAgents: [],
            Presence: [],
            ActiveModelId: null);

        return Task.FromResult(page);
    }

    public async Task<ChatMessageDto> AppendUserMessageAsync(string authorId, string text, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ct.ThrowIfCancellationRequested();

        var entry = new ChatMessageDto(
            EntryId: $"m-{State.Messages.Count + 1}",
            Role: "user",
            AuthorId: authorId,
            AuthorName: authorId,
            Text: text,
            At: DateTimeOffset.UtcNow,
            ModelId: null,
            ReplyToEntryId: null,
            Attachments: [],
            Reactions: [],
            EditedAt: null,
            Deleted: false,
            IsSelf: true);

        var messages = new List<ChatMessageDto>(State.Messages) { entry };
        await Save(State with { Revision = State.Revision + 1, Messages = messages }, Array.Empty<Signal>()).ConfigureAwait(true);
        return entry;
    }

    public async Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        ct.ThrowIfCancellationRequested();

        var replyId = $"r-{Guid.NewGuid():N}";
        await Save(State with
        {
            Revision = State.Revision + 1,
            ActiveReplyId = replyId,
            ActiveAgentHandle = agentHandle,
            ActiveReplyBuffer = string.Empty,
            ActiveInReplyTo = inReplyToEntryId,
        }, Array.Empty<Signal>()).ConfigureAwait(true);

        return replyId;
    }

    public async Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ct.ThrowIfCancellationRequested();

        if (!string.Equals(State.ActiveReplyId, replyId, StringComparison.Ordinal))
        {
            return;
        }

        await Save(State with
        {
            Revision = State.Revision + 1,
            ActiveReplyBuffer = State.ActiveReplyBuffer + chunk,
        }, Array.Empty<Signal>()).ConfigureAwait(true);
    }

    public async Task CompleteReplyAsync(string replyId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ct.ThrowIfCancellationRequested();

        if (!string.Equals(State.ActiveReplyId, replyId, StringComparison.Ordinal))
        {
            return;
        }

        var agent = State.ActiveAgentHandle ?? "ino";
        var message = new ChatMessageDto(
            EntryId: $"m-{State.Messages.Count + 1}",
            Role: "assistant",
            AuthorId: agent,
            AuthorName: agent,
            Text: State.ActiveReplyBuffer.Trim(),
            At: DateTimeOffset.UtcNow,
            ModelId: null,
            ReplyToEntryId: State.ActiveInReplyTo,
            Attachments: [],
            Reactions: [],
            EditedAt: null,
            Deleted: false,
            IsSelf: false);

        var messages = new List<ChatMessageDto>(State.Messages) { message };
        await Save(State with
        {
            Revision = State.Revision + 1,
            Messages = messages,
            ActiveReplyId = null,
            ActiveAgentHandle = null,
            ActiveReplyBuffer = string.Empty,
            ActiveInReplyTo = null,
        }, Array.Empty<Signal>()).ConfigureAwait(true);
    }

    public async Task StopActiveTurnAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (State.ActiveReplyId is null)
        {
            return;
        }

        await Save(State with
        {
            Revision = State.Revision + 1,
            ActiveReplyId = null,
            ActiveAgentHandle = null,
            ActiveReplyBuffer = string.Empty,
            ActiveInReplyTo = null,
        }, Array.Empty<Signal>()).ConfigureAwait(true);
    }

    public async Task ReactAsync(string entryId, string emoji, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji);
        ct.ThrowIfCancellationRequested();

        var index = State.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' not found.");
        }

        var target = State.Messages[index];
        var reactions = new List<ChatReactionDto>(target.Reactions);
        var existingIdx = reactions.FindIndex(r => string.Equals(r.Emoji, emoji, StringComparison.Ordinal));
        if (existingIdx >= 0)
        {
            var existing = reactions[existingIdx];
            if (!existing.Accounts.Contains(Id.Brain.Value, StringComparer.Ordinal))
            {
                reactions[existingIdx] = existing with { Accounts = [.. existing.Accounts, Id.Brain.Value] };
            }
        }
        else
        {
            reactions.Add(new ChatReactionDto(emoji, [Id.Brain.Value]));
        }

        var messages = new List<ChatMessageDto>(State.Messages)
        {
            [index] = target with { Reactions = [.. reactions] },
        };

        await Save(State with { Revision = State.Revision + 1, Messages = messages }, Array.Empty<Signal>()).ConfigureAwait(true);
    }

    public async Task EditMessageAsync(string entryId, string newText, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newText);
        ct.ThrowIfCancellationRequested();

        var index = State.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' not found.");
        }

        var messages = new List<ChatMessageDto>(State.Messages)
        {
            [index] = State.Messages[index] with { Text = newText, EditedAt = DateTimeOffset.UtcNow },
        };

        await Save(State with { Revision = State.Revision + 1, Messages = messages }, Array.Empty<Signal>()).ConfigureAwait(true);
    }

    public async Task DeleteMessageAsync(string entryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ct.ThrowIfCancellationRequested();

        var index = State.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' not found.");
        }

        var messages = new List<ChatMessageDto>(State.Messages)
        {
            [index] = State.Messages[index] with { Deleted = true, Text = string.Empty },
        };

        await Save(State with { Revision = State.Revision + 1, Messages = messages }, Array.Empty<Signal>()).ConfigureAwait(true);
    }
}
