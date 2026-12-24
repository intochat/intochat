using IntoChat.Access;
using IntoChat.Behaviors;
using IntoChat.Invocation;

namespace IntoChat.Modules.Apps.Scripts;

[GenerateSerializer, Alias("behavior.topology-state")]
internal sealed record BehaviorTopologyState
{
    [Id(0)] public Dictionary<string, SynapsePatchRequest> Patches { get; init; } = new(StringComparer.Ordinal);
}

[Signal("behavior.topology.patched")]
[GenerateSerializer, Alias("behavior.topology.patched")]
public sealed record BehaviorTopologyPatched(
    [property: Id(0)] SynapsePatchRequest Request) : Signal;

[Signal("behavior.topology.removed")]
[GenerateSerializer, Alias("behavior.topology.removed")]
public sealed record BehaviorTopologyRemoved(
    [property: Id(0)] string SynapseId) : Signal;

[Neuron(IBehaviorTopology.TypeName)]
[OwnerSurface]
[Publishes(typeof(BehaviorTopologyPatched))]
[Publishes(typeof(BehaviorTopologyRemoved))]
internal sealed class BehaviorTopologyNeuron : Neuron<BehaviorTopologyState>, IBehaviorTopology
{
    public async Task PatchAsync(SynapsePatchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SynapseId);
        ct.ThrowIfCancellationRequested();

        var next = new Dictionary<string, SynapsePatchRequest>(State.Patches, StringComparer.Ordinal)
        {
            [request.SynapseId] = request,
        };

        await Save(State with { Patches = next }, new BehaviorTopologyPatched(request)).ConfigureAwait(true);
    }

    public async Task RemoveAsync(string synapseId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(synapseId);
        ct.ThrowIfCancellationRequested();

        if (!State.Patches.ContainsKey(synapseId))
        {
            return;
        }

        var next = new Dictionary<string, SynapsePatchRequest>(State.Patches, StringComparer.Ordinal);
        _ = next.Remove(synapseId);

        await Save(State with { Patches = next }, new BehaviorTopologyRemoved(synapseId)).ConfigureAwait(true);
    }
}
