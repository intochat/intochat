using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents;

/// <summary>
/// Idiomatic <see cref="ChatHistoryProvider"/> backed by a conversation slice or pre-projected message list.
/// Stamps <see cref="EntryIdKey"/> onto projected <see cref="ChatMessage.AdditionalProperties"/> so
/// <see cref="CheckpointingCompactionStrategy"/> checkpoints the exact last excluded <see cref="EntryId"/>
/// without ever dropping preserved recent turns.
/// </summary>
internal sealed class ConversationGrainHistoryProvider : ChatHistoryProvider
{
    internal const string EntryIdKey = "intochat.entry_id";

    private readonly IReadOnlyList<ChatMessage> _messages;

    public ConversationGrainHistoryProvider(
        IReadOnlyList<ChatMessage> historyMessages,
        IReadOnlyList<ChatMessage>? knowledgeMessages = null)
    {
        ArgumentNullException.ThrowIfNull(historyMessages);
        if (knowledgeMessages is { Count: > 0 })
        {
            var combined = new List<ChatMessage>(knowledgeMessages.Count + historyMessages.Count);
            combined.AddRange(knowledgeMessages);
            combined.AddRange(historyMessages);
            _messages = combined;
        }
        else
        {
            _messages = historyMessages;
        }
    }

    public static List<ChatMessage> ProjectWindowMessages(ModelWindow window, string? summaryOverride = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        var summary = !string.IsNullOrWhiteSpace(summaryOverride) ? summaryOverride : window.Summary;
        var messages = new List<ChatMessage>(window.Messages.Length + 1);
        if (!string.IsNullOrWhiteSpace(summary))
        {
            messages.Add(new ChatMessage(ChatRole.System, "Earlier conversation summary:\n" + summary.Trim()));
        }

        for (var i = 0; i < window.Messages.Length; i++)
        {
            var msg = InferenceMapping.ToChatMessage(window.Messages[i]);
            if (i < window.Sources.Length && !string.IsNullOrWhiteSpace(window.Sources[i].Value))
            {
                (msg.AdditionalProperties ??= [])[EntryIdKey] = window.Sources[i].Value;
            }

            messages.Add(msg);
        }

        return messages;
    }

    public static EntryId? TryGetEntryId(ChatMessage message)
    {
        if (message.AdditionalProperties is not null
            && message.AdditionalProperties.TryGetValue(EntryIdKey, out var raw)
            && raw is string s
            && !string.IsNullOrWhiteSpace(s))
        {
            return new EntryId(s);
        }

        return null;
    }

    protected override ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
        => new(_messages);
}
