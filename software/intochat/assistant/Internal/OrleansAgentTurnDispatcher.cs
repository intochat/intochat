using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using Microsoft.Extensions.Logging;
using Orleans;

namespace IntoChat.Software.Assistant.Internal;

internal sealed class OrleansAgentTurnDispatcher(
    IGrainFactory grains,
    ILogger<OrleansAgentTurnDispatcher>? logger = null) : IAgentTurnDispatcher
{
    public Task DispatchAsync(
        BrainId brain,
        AgentTurnRequested turn,
        ChatTurnMessage[] history,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(turn);
        ct.ThrowIfCancellationRequested();
        _ = RunTurnAsync(brain, turn, history ?? []);
        return Task.CompletedTask;
    }

    public async Task CancelAsync(BrainId brain, AgentTurnCancelled cancel, CancellationToken ct = default)
    {
        var key = $"{brain.Value}:{Assistant.KeyFor(ChatDefaults.DefaultAgentId, cancel.ConversationId)}";
        var assistant = grains.GetGrain<IAiAsk>(key);
        await assistant.CancelTurnAsync(cancel.RunId, ct);
    }

    private async Task RunTurnAsync(BrainId brain, AgentTurnRequested turn, ChatTurnMessage[] history)
    {
        try
        {
            var key = $"{brain.Value}:{Assistant.KeyFor(turn.AgentHandle, turn.ConversationId)}";
            var assistant = grains.GetGrain<IAiAsk>(key);
            _ = await assistant.StartTurnAsync(turn, history, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger?.LogError(ex, "Assistant turn dispatch failed for conversation '{ConversationId}'.", turn.ConversationId);
        }
    }
}
