using IBrain = DigitalBrain.IBrain;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Conversations;

/// <summary>
/// Direct router for hosts or tests without an external Cortex router script.
/// </summary>
internal sealed class DirectConversationTurnRouter(ILogger<DirectConversationTurnRouter>? logger = null) : IConversationTurnRouter
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<DirectConversationTurnRouter>.Instance;
    public void DispatchTurn(
        IBrain brain,
        string conversationKey,
        string? leadAgentId,
        string? firstSeatedAgentId,
        UserMessagePosted signal,
        string defaultAgentId,
        bool isSharedRoomMention)
    {
        if (signal.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal)
            || signal.EntryId.Value.StartsWith("voice/", StringComparison.Ordinal))
        {
            return;
        }

        if (!isSharedRoomMention
            && signal.Attachments is { Length: > 0 } atts
            && atts.All(static a => Attachments.AttachmentValidator.IsSqliteMediaType(a.MediaType))
            && (string.IsNullOrWhiteSpace(signal.Text) || signal.Text.Contains("import", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var agentId = !string.IsNullOrWhiteSpace(leadAgentId)
            ? leadAgentId.Trim().TrimStart('@')
            : (!string.IsNullOrWhiteSpace(firstSeatedAgentId) ? firstSeatedAgentId : defaultAgentId);
        var target = signal.TargetAgentHandle?.Trim().TrimStart('@');
        if (!string.IsNullOrWhiteSpace(target)
            && (isSharedRoomMention || !string.Equals(target, agentId, StringComparison.OrdinalIgnoreCase)))
        {
            agentId = target;
        }

        var dispatch = brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest(
                agentId,
                conversationKey,
                signal.Text,
                signal.EntryId.Value,
                ModelId: signal.ModelId,
                OriginPersonAccount: signal.AuthorAccount));
        _ = dispatch.ContinueWith(
            t => _logger.LogWarning(t.Exception?.GetBaseException(), "DirectConversationTurnRouter dispatch failed for {ConversationKey}.", conversationKey),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
