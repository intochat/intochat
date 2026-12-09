using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Conversations;

/// <summary>
/// Domain port for routing a posted user message to an agent turn without relying on a 2-second watchdog timer.
/// </summary>
internal interface IConversationTurnRouter
{
    void DispatchTurn(
        IBrain brain,
        string conversationKey,
        ConversationState state,
        UserMessagePosted signal,
        string defaultAgentId,
        bool isSharedRoomMention);
}

/// <summary>
/// Direct router for hosts/tests without an external Cortex router script (<c>ino-router.cs</c>).
/// </summary>
internal sealed class DirectConversationTurnRouter(ILogger<DirectConversationTurnRouter>? logger = null) : IConversationTurnRouter
{
    public void DispatchTurn(
        IBrain brain,
        string conversationKey,
        ConversationState state,
        UserMessagePosted signal,
        string defaultAgentId,
        bool isSharedRoomMention)
    {
        if (signal.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal)
            || signal.EntryId.Value.StartsWith("voice/", StringComparison.Ordinal))
        {
            return;
        }

        var agentId = !string.IsNullOrWhiteSpace(state.LeadAgentId)
            ? state.LeadAgentId.Trim().TrimStart('@')
            : (state.Agents.FirstOrDefault()?.AgentId ?? defaultAgentId);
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
            t => logger?.LogWarning(t.Exception?.GetBaseException(), "DirectConversationTurnRouter dispatch failed for {ConversationKey}.", conversationKey),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
