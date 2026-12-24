using System.ComponentModel;
using IntoChat.Contracts;
using Orleans;

namespace IntoChat.Behaviors;

[GenerateSerializer, Alias("behavior.synapse-patch")]
public sealed record SynapsePatchRequest(
    [property: Id(0)] string SynapseId,
    [property: Id(1)] string SourceNeuronType,
    [property: Id(2)] string TargetNeuronType,
    [property: Id(3)] string SignalAlias,
    [property: Id(4)] float Weight,
    [property: Id(5)] bool IsPlastic = false);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
[Description("Reprograms live DigitalBrain synapse topology on the fly without requiring DigitalBrain.Engine.")]
public interface IBehaviorTopology
{
    const string TypeName = "behavior.topology";
    const string DefaultKey = "default";

    Task PatchAsync(SynapsePatchRequest request, CancellationToken ct = default);

    Task RemoveAsync(string synapseId, CancellationToken ct = default);
}
