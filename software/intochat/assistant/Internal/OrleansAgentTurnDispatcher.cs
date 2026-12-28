using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Software.Assistant.Internal.Work;
using Orleans;

namespace IntoChat.Software.Assistant.Internal;

internal sealed class OrleansAgentTurnDispatcher(
    AgentTurnWorkQueue workQueue,
    IGrainFactory grains,
    INeuronProxies? neuronProxies = null) : IAgentTurnDispatcher
{
    public async Task DispatchAsync(
        BrainId brain,
        AgentTurnRequested turn,
        ChatTurnMessage[] history,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(turn);
        await workQueue.Writer.WriteAsync(new AgentTurnWorkItem(brain, turn, history ?? [], OrleansCallerAmbient.Instance.Current), ct);
    }

    public async Task CancelAsync(BrainId brain, AgentTurnCancelled cancel, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cancel);
        _ = workQueue.TryCancel(brain, cancel.ConversationId, cancel.RunId);
        var id = new NeuronId(brain, IAiAsk.TypeName, Assistant.KeyFor(ChatDefaults.DefaultAgentId, cancel.ConversationId));
        var assistant = neuronProxies is not null ? neuronProxies.Get<IAiAsk>(id) : grains.GetGrain<IAiAsk>(id.ToString());
        await assistant.CancelTurnAsync(cancel.RunId, ct);
    }
}
