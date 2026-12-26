using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using Orleans;

namespace IntoChat.Software.Assistant.Internal;

internal sealed class OrleansAgentTurnDispatcher(IGrainFactory grains) : IAgentTurnDispatcher
{
    public async Task DispatchAsync(
        BrainId brain,
        AgentTurnRequested turn,
        ChatTurnMessage[] history,
        CancellationToken ct = default)
    {
        var key = $"{brain.Value}/{Assistant.KeyFor(turn.AgentHandle, turn.ConversationId)}";
        var assistant = grains.GetGrain<IAiAsk>(key);
        await assistant.StartTurnAsync(turn, history, ct);
    }

    public async Task CancelAsync(BrainId brain, AgentTurnCancelled cancel, CancellationToken ct = default)
    {
        var key = $"{brain.Value}/{Assistant.KeyFor(ChatDefaults.DefaultAgentId, cancel.ConversationId)}";
        var assistant = grains.GetGrain<IAiAsk>(key);
        await assistant.CancelTurnAsync(cancel.RunId, ct);
    }
}
