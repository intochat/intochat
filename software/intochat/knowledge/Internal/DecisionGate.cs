using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using Orleans.Runtime;

namespace IntoChat.Software.Knowledge.Internal;

[GenerateSerializer]
internal sealed class DecisionGateState
{
    [Id(0)] public Dictionary<string, int> OutcomesByDomain { get; set; } = new(StringComparer.Ordinal);
    [Id(1)] public HashSet<string> InhibitedSkills { get; set; } = new(StringComparer.Ordinal);
    [Id(2)] public int GateVersion { get; set; }
}

[GrainType(IDecisionGate.TypeName)]
internal sealed class DecisionGate(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<DecisionGateState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses,
    TimeProvider clock)
    : Neuron<DecisionGateState>(state, synapses), IDecisionGate
{
    public Task<GiTurnReceipt> EvaluateTurnAsync(
        string conversationId,
        string agentHandle,
        string prompt,
        CancellationToken ct = default)
    {
        var inhibited = State.InhibitedSkills.Contains(agentHandle);
        var receipt = new GiTurnReceipt(
            TurnId: $"{conversationId}:{State.GateVersion}",
            Allowed: !inhibited,
            Reason: inhibited ? "skill-inhibited" : "calibrated",
            EvaluatedUtc: clock.GetUtcNow());
        return Task.FromResult(receipt);
    }
}
