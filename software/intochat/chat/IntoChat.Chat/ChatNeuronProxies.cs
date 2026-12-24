using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using IntoChat.Chat.Contracts;

namespace IntoChat.Chat;

internal static class ChatNeuronProxies
{
    private static readonly ConditionalWeakTable<IBrain, ChatBrainStore> Stores = new();
    private static int _registered;

    public static void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        NeuronProxies.Register<IChatShelf>(static (brain, id) => new ChatShelfProxy(brain, id, Stores.GetOrCreateValue(brain)));
        NeuronProxies.Register<IConversation>(static (brain, id) => new ConversationProxy(brain, id, Stores.GetOrCreateValue(brain)));
    }

    private sealed record ProxyShelfState
    {
        public Dictionary<string, ChatThreadSummaryDto> Threads { get; init; } = new(StringComparer.Ordinal);
    }

    private sealed record ProxyConversationState
    {
        public long Revision { get; init; }
        public List<ChatMessageDto> Messages { get; init; } = [];
        public string? ActiveReplyId { get; init; }
        public string? ActiveAgentHandle { get; init; }
        public string ActiveReplyBuffer { get; init; } = string.Empty;
        public string? ActiveInReplyTo { get; init; }
    }

    private sealed class ChatBrainStore
    {
        public ConcurrentDictionary<NeuronId, ProxyShelfState> Shelves { get; } = new();
        public ConcurrentDictionary<NeuronId, ProxyConversationState> Conversations { get; } = new();
    }

    private sealed class ChatShelfProxy(IBrain brain, NeuronId id, ChatBrainStore store) : IChatShelf
    {
        private ProxyShelfState Current => store.Shelves.GetOrAdd(id, static _ => new ProxyShelfState());

        public Task<ChatThreadSummaryDto[]> ListThreadsAsync(bool includeArchived = false, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            var results = Current.Threads.Values
                .Where(t => includeArchived || !t.Archived)
                .OrderByDescending(static t => t.IsPinned)
                .ThenByDescending(static t => t.UpdatedAt)
                .ToArray();
            return Task.FromResult(results);
        }

        public Task<ChatThreadSummaryDto> CreateSessionAsync(string title, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(title);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            var threadId = $"t-{Guid.NewGuid():N}";
            var summary = new ChatThreadSummaryDto(
                Id: threadId,
                Title: title.Trim(),
                Kind: ThreadKind.DirectAssistant,
                TrustPosture: ThreadTrustPosture.OwnerTrusted,
                UpdatedAt: DateTimeOffset.UtcNow,
                Preview: null,
                UnreadCount: 0,
                IsPinned: false,
                IsFavourite: false,
                Archived: false,
                Folder: null,
                IsHost: true,
                ModelChoice: null,
                HostBrainId: id.Brain.Value,
                CanCall: false,
                ActiveCallRoomId: null,
                IsMain: state.Threads.Count == 0,
                IncludeIno: true,
                Thread: threadId);

            var next = new Dictionary<string, ChatThreadSummaryDto>(state.Threads, StringComparer.Ordinal)
            {
                [threadId] = summary,
            };
            store.Shelves[id] = state with { Threads = next };
            return Task.FromResult(summary);
        }

        public async Task<ChatMessageDto> SendMessageAsync(string threadId, string text, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            if (!state.Threads.TryGetValue(threadId, out var existing))
            {
                throw new KeyNotFoundException($"Chat thread '{threadId}' does not exist.");
            }

            var conversationId = new NeuronId(id.Brain, IConversation.TypeName, threadId);
            var conversation = brain.Get<IConversation>(conversationId);
            var message = await conversation.AppendUserMessageAsync(id.Brain.Value, text, ct).ConfigureAwait(false);

            var updated = existing with
            {
                UpdatedAt = message.At,
                Preview = text.Length > 120 ? text[..120] : text,
            };

            var next = new Dictionary<string, ChatThreadSummaryDto>(state.Threads, StringComparer.Ordinal)
            {
                [threadId] = updated,
            };
            store.Shelves[id] = state with { Threads = next };

            await brain.SendAsync(new ChatMessageSent(
                ThreadId: threadId,
                RunId: null,
                Revision: 1,
                ModelId: existing.ModelChoice,
                EntryId: new EntryId(message.EntryId)), ct).ConfigureAwait(false);

            await brain.SendAsync(new AgentTurnRequested(
                Thread: conversationId,
                AgentHandle: "ino",
                UserMessage: text,
                MessageId: message.EntryId,
                ModelId: existing.ModelChoice,
                OriginPersonAccount: id.Brain.Value), ct).ConfigureAwait(false);

            return message;
        }

        public Task SetPinnedAsync(string threadId, bool pinned, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            if (!state.Threads.TryGetValue(threadId, out var existing))
            {
                throw new KeyNotFoundException($"Chat thread '{threadId}' does not exist.");
            }

            var next = new Dictionary<string, ChatThreadSummaryDto>(state.Threads, StringComparer.Ordinal)
            {
                [threadId] = existing with { IsPinned = pinned, UpdatedAt = DateTimeOffset.UtcNow },
            };
            store.Shelves[id] = state with { Threads = next };
            return Task.CompletedTask;
        }

        public Task ArchiveAsync(string threadId, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            if (!state.Threads.TryGetValue(threadId, out var existing))
            {
                throw new KeyNotFoundException($"Chat thread '{threadId}' does not exist.");
            }

            var next = new Dictionary<string, ChatThreadSummaryDto>(state.Threads, StringComparer.Ordinal)
            {
                [threadId] = existing with { Archived = true, UpdatedAt = DateTimeOffset.UtcNow },
            };
            store.Shelves[id] = state with { Threads = next };
            return Task.CompletedTask;
        }
    }

    private sealed class ConversationProxy(IBrain brain, NeuronId id, ChatBrainStore store) : IConversation
    {
        private ProxyConversationState Current => store.Conversations.GetOrAdd(id, static _ => new ProxyConversationState());

        public Task<ChatThreadPageDto> ReadPageAsync(long sinceRevision = 0, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            _ = sinceRevision;
            _ = brain;
            var state = Current;

            var summary = new ChatThreadSummaryDto(
                Id: id.Key,
                Title: id.Key,
                Kind: ThreadKind.DirectAssistant,
                TrustPosture: ThreadTrustPosture.OwnerTrusted,
                UpdatedAt: state.Messages.Count > 0 ? state.Messages[^1].At : DateTimeOffset.UtcNow,
                Preview: state.Messages.Count > 0 ? state.Messages[^1].Text : null,
                UnreadCount: 0,
                IsPinned: false,
                IsFavourite: false,
                Archived: false,
                Folder: null,
                IsHost: true,
                ModelChoice: null,
                HostBrainId: id.Brain.Value,
                CanCall: false,
                ActiveCallRoomId: null,
                IsMain: false,
                IncludeIno: true,
                Thread: id.Key);

            return Task.FromResult(new ChatThreadPageDto(
                Thread: summary,
                Revision: state.Revision,
                Messages: [.. state.Messages],
                HasActiveRun: state.ActiveReplyId is not null,
                ActiveRunId: state.ActiveReplyId,
                Blocked: false,
                BlockedReason: null,
                SeatedAgents: [],
                Presence: [],
                ActiveModelId: null));
        }

        public Task<ChatMessageDto> AppendUserMessageAsync(string authorId, string text, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(authorId);
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            var entry = new ChatMessageDto(
                EntryId: $"m-{state.Messages.Count + 1}",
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

            var messages = new List<ChatMessageDto>(state.Messages) { entry };
            store.Conversations[id] = state with { Revision = state.Revision + 1, Messages = messages };
            return Task.FromResult(entry);
        }

        public Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            var replyId = $"r-{Guid.NewGuid():N}";
            store.Conversations[id] = state with
            {
                Revision = state.Revision + 1,
                ActiveReplyId = replyId,
                ActiveAgentHandle = agentHandle,
                ActiveReplyBuffer = string.Empty,
                ActiveInReplyTo = inReplyToEntryId,
            };
            return Task.FromResult(replyId);
        }

        public Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            if (!string.Equals(state.ActiveReplyId, replyId, StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            store.Conversations[id] = state with
            {
                Revision = state.Revision + 1,
                ActiveReplyBuffer = state.ActiveReplyBuffer + chunk,
            };
            return Task.CompletedTask;
        }

        public Task CompleteReplyAsync(string replyId, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            if (!string.Equals(state.ActiveReplyId, replyId, StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            var agent = state.ActiveAgentHandle ?? "ino";
            var message = new ChatMessageDto(
                EntryId: $"m-{state.Messages.Count + 1}",
                Role: "assistant",
                AuthorId: agent,
                AuthorName: agent,
                Text: state.ActiveReplyBuffer.Trim(),
                At: DateTimeOffset.UtcNow,
                ModelId: null,
                ReplyToEntryId: state.ActiveInReplyTo,
                Attachments: [],
                Reactions: [],
                EditedAt: null,
                Deleted: false,
                IsSelf: false);

            var messages = new List<ChatMessageDto>(state.Messages) { message };
            store.Conversations[id] = state with
            {
                Revision = state.Revision + 1,
                Messages = messages,
                ActiveReplyId = null,
                ActiveAgentHandle = null,
                ActiveReplyBuffer = string.Empty,
                ActiveInReplyTo = null,
            };
            return Task.CompletedTask;
        }

        public Task StopActiveTurnAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            var state = Current;
            if (state.ActiveReplyId is null)
            {
                return Task.CompletedTask;
            }

            store.Conversations[id] = state with
            {
                Revision = state.Revision + 1,
                ActiveReplyId = null,
                ActiveAgentHandle = null,
                ActiveReplyBuffer = string.Empty,
                ActiveInReplyTo = null,
            };
            return Task.CompletedTask;
        }

        public Task ReactAsync(string entryId, string emoji, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
            ArgumentException.ThrowIfNullOrWhiteSpace(emoji);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            var index = state.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
            if (index < 0)
            {
                throw new KeyNotFoundException($"Message '{entryId}' not found.");
            }

            var target = state.Messages[index];
            var reactions = new List<ChatReactionDto>(target.Reactions);
            var existingIdx = reactions.FindIndex(r => string.Equals(r.Emoji, emoji, StringComparison.Ordinal));
            if (existingIdx >= 0)
            {
                var existing = reactions[existingIdx];
                if (!existing.Accounts.Contains(id.Brain.Value, StringComparer.Ordinal))
                {
                    reactions[existingIdx] = existing with { Accounts = [.. existing.Accounts, id.Brain.Value] };
                }
            }
            else
            {
                reactions.Add(new ChatReactionDto(emoji, [id.Brain.Value]));
            }

            var messages = new List<ChatMessageDto>(state.Messages)
            {
                [index] = target with { Reactions = [.. reactions] },
            };
            store.Conversations[id] = state with { Revision = state.Revision + 1, Messages = messages };
            return Task.CompletedTask;
        }

        public Task EditMessageAsync(string entryId, string newText, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
            ArgumentException.ThrowIfNullOrWhiteSpace(newText);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            var index = state.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
            if (index < 0)
            {
                throw new KeyNotFoundException($"Message '{entryId}' not found.");
            }

            var messages = new List<ChatMessageDto>(state.Messages)
            {
                [index] = state.Messages[index] with { Text = newText, EditedAt = DateTimeOffset.UtcNow },
            };
            store.Conversations[id] = state with { Revision = state.Revision + 1, Messages = messages };
            return Task.CompletedTask;
        }

        public Task DeleteMessageAsync(string entryId, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
            ct.ThrowIfCancellationRequested();

            var state = Current;
            var index = state.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
            if (index < 0)
            {
                throw new KeyNotFoundException($"Message '{entryId}' not found.");
            }

            var messages = new List<ChatMessageDto>(state.Messages)
            {
                [index] = state.Messages[index] with { Deleted = true, Text = string.Empty },
            };
            store.Conversations[id] = state with { Revision = state.Revision + 1, Messages = messages };
            return Task.CompletedTask;
        }
    }
}
