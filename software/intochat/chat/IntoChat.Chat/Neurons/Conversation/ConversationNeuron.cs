using Microsoft.Extensions.DependencyInjection;
using IntoChat.Invocation;
using System.Text;
using IntoChat.Chat;
using IntoChat.Chat.Contracts;
using IntoChat.UI;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.AI.Conversations;

[GenerateSerializer, Alias("chat.conversation-grain-state")]
internal sealed record ConversationGrainState
{
    public const int MaxRecentMessages = 200;

    [Id(0)] public long Revision { get; init; }
    [Id(1)] public ChatMessageDto[] Messages { get; init; } = [];
    [Id(2)] public string? ActiveReplyId { get; init; }
    [Id(3)] public string? ActiveAgentHandle { get; init; }
    [Id(4)] public string ActiveReplyBuffer { get; init; } = string.Empty;
    [Id(5)] public string? ActiveInReplyTo { get; init; }
    [Id(6)] public int TotalMessageCount { get; init; }
}

[GrainType(IConversation.TypeName)]
internal sealed class ConversationNeuron(
    [PersistentState("chat-conversation", "brain-state")] IPersistentState<ConversationGrainState> state)
    : Neuron<ConversationGrainState>(state), IConversation
{
    // Ephemeral activation-only streaming buffer: never persisted per token.
    private string? _activeReplyId;
    private string? _activeAgentHandle;
    private string? _activeInReplyTo;
    private readonly StringBuilder _activeReplyBuffer = new();
    private long _ephemeralRevision;

    private long CurrentRevision => Math.Max(State.Revision, _ephemeralRevision);

    private int NextMessageNumber => Math.Max(State.TotalMessageCount, State.Messages.Length) + 1;

    private static ChatMessageDto[] AppendBounded(ChatMessageDto[] existing, ChatMessageDto entry)
    {
        if (existing.Length < ConversationGrainState.MaxRecentMessages)
        {
            return [.. existing, entry];
        }

        var trimmed = new ChatMessageDto[ConversationGrainState.MaxRecentMessages];
        Array.Copy(existing, existing.Length - (ConversationGrainState.MaxRecentMessages - 1), trimmed, 0, ConversationGrainState.MaxRecentMessages - 1);
        trimmed[^1] = entry;
        return trimmed;
    }

    public Task<ChatThreadPageDto> ReadPageAsync(long sinceRevision = 0, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = sinceRevision;

        var summary = new ChatThreadSummaryDto(
            Id: Id.Key,
            Title: Id.Key,
            Kind: ThreadKind.DirectAssistant,
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            UpdatedAt: State.Messages.Length > 0 ? State.Messages[^1].At : Clock.GetUtcNow(),
            Preview: State.Messages.Length > 0 ? State.Messages[^1].Text : null,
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

        return Task.FromResult(new ChatThreadPageDto(
            Thread: summary,
            Revision: CurrentRevision,
            Messages: State.Messages,
            HasActiveRun: _activeReplyId is not null,
            ActiveRunId: _activeReplyId,
            Blocked: false,
            BlockedReason: null,
            SeatedAgents: [],
            Presence: [],
            ActiveModelId: null));
    }

    public async Task<ChatMessageDto> AppendUserMessageAsync(string authorId, string text, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ct.ThrowIfCancellationRequested();

        var nextTotal = NextMessageNumber;
        var entry = new ChatMessageDto(
            EntryId: $"m-{nextTotal}",
            Role: "user",
            AuthorId: authorId,
            AuthorName: authorId,
            Text: text,
            At: Clock.GetUtcNow(),
            ModelId: null,
            ReplyToEntryId: null,
            Attachments: [],
            Reactions: [],
            EditedAt: null,
            Deleted: false,
            IsSelf: true);

        var nextRev = CurrentRevision + 1;
        _ephemeralRevision = nextRev;
        await Store(State with
        {
            Revision = nextRev,
            Messages = AppendBounded(State.Messages, entry),
            TotalMessageCount = nextTotal,
        }).ConfigureAwait(true);

        return entry;
    }

    public Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        ct.ThrowIfCancellationRequested();

        var replyId = $"r-{Guid.NewGuid():N}";
        _activeReplyId = replyId;
        _activeAgentHandle = agentHandle;
        _activeInReplyTo = inReplyToEntryId;
        _activeReplyBuffer.Clear();
        _ephemeralRevision = CurrentRevision + 1;

        return Task.FromResult(replyId);
    }

    public async Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ct.ThrowIfCancellationRequested();

        if (!string.Equals(_activeReplyId, replyId, StringComparison.Ordinal))
        {
            return;
        }

        _activeReplyBuffer.Append(chunk);
        _ephemeralRevision = CurrentRevision + 1;
        await Emit(new ConversationDelta(Id.Key, replyId, chunk, _ephemeralRevision), ct);
    }

    public async Task CompleteReplyAsync(string replyId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ct.ThrowIfCancellationRequested();

        if (!string.Equals(_activeReplyId, replyId, StringComparison.Ordinal))
        {
            return;
        }

        var agent = _activeAgentHandle ?? "ino";
        var inReplyTo = _activeInReplyTo;
        var finalText = _activeReplyBuffer.ToString().Trim();
        _activeReplyId = null;
        _activeAgentHandle = null;
        _activeInReplyTo = null;
        _activeReplyBuffer.Clear();

        var nextTotal = NextMessageNumber;
        var message = new ChatMessageDto(
            EntryId: $"m-{nextTotal}",
            Role: "assistant",
            AuthorId: agent,
            AuthorName: agent,
            Text: finalText,
            At: Clock.GetUtcNow(),
            ModelId: null,
            ReplyToEntryId: inReplyTo,
            Attachments: [],
            Reactions: [],
            EditedAt: null,
            Deleted: false,
            IsSelf: false);

        var nextRev = CurrentRevision + 1;
        _ephemeralRevision = nextRev;
        await Store(State with
        {
            Revision = nextRev,
            Messages = AppendBounded(State.Messages, message),
            TotalMessageCount = nextTotal,
            ActiveReplyId = null,
            ActiveAgentHandle = null,
            ActiveReplyBuffer = string.Empty,
            ActiveInReplyTo = null,
        }).ConfigureAwait(true);
    }

    public Task StopActiveTurnAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_activeReplyId is null)
        {
            return Task.CompletedTask;
        }

        _activeReplyId = null;
        _activeAgentHandle = null;
        _activeInReplyTo = null;
        _activeReplyBuffer.Clear();
        _ephemeralRevision = CurrentRevision + 1;
        return Task.CompletedTask;
    }

    public async Task ReactAsync(string entryId, string emoji, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji);
        ct.ThrowIfCancellationRequested();

        var index = Array.FindIndex(State.Messages, m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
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

        var messages = (ChatMessageDto[])State.Messages.Clone();
        messages[index] = target with { Reactions = [.. reactions] };
        await Store(State with { Revision = State.Revision + 1, Messages = messages }).ConfigureAwait(true);
    }

    public async Task RemoveReactionAsync(string entryId, string emoji, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji);
        ct.ThrowIfCancellationRequested();

        var index = Array.FindIndex(State.Messages, m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' not found.");
        }

        var target = State.Messages[index];
        var reactions = new List<ChatReactionDto>(target.Reactions);
        var existingIdx = reactions.FindIndex(r => string.Equals(r.Emoji, emoji, StringComparison.Ordinal));
        if (existingIdx < 0)
        {
            return;
        }

        var remaining = reactions[existingIdx].Accounts
            .Where(a => !string.Equals(a, Id.Brain.Value, StringComparison.Ordinal))
            .ToArray();
        if (remaining.Length == 0)
        {
            reactions.RemoveAt(existingIdx);
        }
        else
        {
            reactions[existingIdx] = reactions[existingIdx] with { Accounts = remaining };
        }

        var messages = (ChatMessageDto[])State.Messages.Clone();
        messages[index] = target with { Reactions = [.. reactions] };
        await Store(State with { Revision = State.Revision + 1, Messages = messages }).ConfigureAwait(true);
    }

    public async Task EditMessageAsync(string entryId, string newText, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newText);
        ct.ThrowIfCancellationRequested();

        var index = Array.FindIndex(State.Messages, m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' not found.");
        }

        var messages = (ChatMessageDto[])State.Messages.Clone();
        messages[index] = messages[index] with { Text = newText, EditedAt = Clock.GetUtcNow() };
        await Store(State with { Revision = State.Revision + 1, Messages = messages }).ConfigureAwait(true);
    }

    public async Task DeleteMessageAsync(string entryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ct.ThrowIfCancellationRequested();

        var index = Array.FindIndex(State.Messages, m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (index < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' not found.");
        }

        var messages = (ChatMessageDto[])State.Messages.Clone();
        messages[index] = messages[index] with { Deleted = true, Text = string.Empty };
        await Store(State with { Revision = State.Revision + 1, Messages = messages }).ConfigureAwait(true);
    }
}
