using DigitalBrain.Capabilities.Mesh;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Serialization;

[GenerateSerializer, Alias("mesh.shard-cid")]
internal struct ShardCidSurrogate
{
    [Id(0)] public string Value;
}

[RegisterConverter]
internal sealed class ShardCidSurrogateConverter : IConverter<ShardCid, ShardCidSurrogate>
{
    public ShardCid ConvertFromSurrogate(in ShardCidSurrogate surrogate)
        => string.IsNullOrEmpty(surrogate.Value) ? default : new ShardCid(surrogate.Value);

    public ShardCidSurrogate ConvertToSurrogate(in ShardCid value)
        => new() { Value = value.Value };
}

[GenerateSerializer, Alias("mesh.grant-decision")]
internal struct CapabilityGrantDecisionSurrogate
{
    [Id(0)] public bool Allowed;
    [Id(1)] public CapabilityGrantFailure Failure;
}

[RegisterConverter]
internal sealed class CapabilityGrantDecisionSurrogateConverter : IConverter<CapabilityGrantDecision, CapabilityGrantDecisionSurrogate>
{
    public CapabilityGrantDecision ConvertFromSurrogate(in CapabilityGrantDecisionSurrogate surrogate)
        => new(surrogate.Allowed, surrogate.Failure);

    public CapabilityGrantDecisionSurrogate ConvertToSurrogate(in CapabilityGrantDecision value)
        => new() { Allowed = value.Allowed, Failure = value.Failure };
}

[GenerateSerializer, Alias("brain.id")]
internal struct BrainIdSurrogate
{
    [Id(0)] public string Value;
}

[RegisterConverter]
internal sealed class BrainIdSurrogateConverter : IConverter<BrainId, BrainIdSurrogate>
{
    public BrainId ConvertFromSurrogate(in BrainIdSurrogate surrogate)
        => string.IsNullOrEmpty(surrogate.Value) ? default : new BrainId(surrogate.Value);

    public BrainIdSurrogate ConvertToSurrogate(in BrainId value)
        => new() { Value = value.Value };
}
