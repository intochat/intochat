using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Assistant.Contracts;
using Orleans;

namespace IntoChat.Software.Assistant.Internal;

internal sealed class OrleansAgentTurnDispatcher(
    IGrainFactory grains,
    INeuronProxies? neuronProxies = null) : IAgentTurnDispatcher
{
    public Task DispatchAsync(
        BrainId brain,
        AgentTurnRequested turn,
        ChatTurnMessage[] history,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(turn);
        return GetCoordinator(brain, turn.ConversationId).DispatchAsync(turn, history ?? [], ct);
    }

    public Task CancelAsync(BrainId brain, AgentTurnCancelled cancel, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cancel);
        return GetCoordinator(brain, cancel.ConversationId).CancelAsync(cancel.RunId, ct);
    }

    private IAgentTurnCoordinator GetCoordinator(BrainId brain, string conversationId)
    {
        var key = string.IsNullOrWhiteSpace(conversationId) ? ChatDefaults.MainThreadId : conversationId.Trim();
        var id = new NeuronId(brain, IAgentTurnCoordinator.TypeName, key);
        return neuronProxies is not null
            ? neuronProxies.Get<IAgentTurnCoordinator>(id)
            : grains.GetGrain<IAgentTurnCoordinator>(id.ToString());
    }
}
