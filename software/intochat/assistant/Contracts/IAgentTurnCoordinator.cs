using IntoChat.Sdk.AI.Agents;
using Orleans.Concurrency;

namespace IntoChat.Software.Assistant.Contracts;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IAgentTurnCoordinator : INeuron
{
    const string TypeName = "os.ai.turn-coordinator";

    Task DispatchAsync(AgentTurnRequested turn, ChatTurnMessage[] history, CancellationToken ct = default);

    [AlwaysInterleave]
    Task CancelAsync(string? runId = null, CancellationToken ct = default);
}
