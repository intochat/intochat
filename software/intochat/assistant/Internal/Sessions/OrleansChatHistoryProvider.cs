using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Assistant.Internal.Sessions;

/// <summary>
/// MAF <see cref="ChatHistoryProvider"/> backed by <see cref="InMemoryChatHistoryProvider"/> with
/// MEAI <see cref="MessageCountingChatReducer"/> and per-service-call durable persistence to
/// <c>IAgentThreadSession</c>.
/// </summary>
internal sealed class OrleansChatHistoryProvider(
    int maxMessages,
    Func<string, CancellationToken, Task>? persistSessionJson,
    ILogger? logger = null) : ChatHistoryProvider
{
    private readonly InMemoryChatHistoryProvider _inner = new(new InMemoryChatHistoryProviderOptions
    {
        ChatReducer = new MessageCountingChatReducer(maxMessages),
    });

    public override IReadOnlyList<string> StateKeys => _inner.StateKeys;

    protected override ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
        => _inner.InvokingAsync(context, cancellationToken);

    protected override async ValueTask StoreChatHistoryAsync(
        InvokedContext context,
        CancellationToken cancellationToken = default)
    {
        await _inner.InvokedAsync(context, cancellationToken);

        if (persistSessionJson is null || context.Session is null)
        {
            return;
        }

        try
        {
            var serialized = await context.Agent.SerializeSessionAsync(context.Session, cancellationToken: cancellationToken);
            await persistSessionJson(serialized.GetRawText(), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Failed to persist AgentThreadSession after service call.");
        }
    }
}
