using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Conversations;

internal sealed class ConversationHistoryProvider(
    IConversationStore store,
    BrainId brain,
    ConversationId conversationId,
    string? summaryOverride = null) : ChatHistoryProvider
{
    protected override async ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        var entries = await store.ReadAsync(brain, conversationId, ct: cancellationToken).ConfigureAwait(false);
        var window = ModelContext.From(entries);
        return ConversationGrainHistoryProvider.ProjectWindowMessages(window, summaryOverride);
    }
}
