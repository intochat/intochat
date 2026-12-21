using DigitalBrain.Capabilities.Mesh;
using Orleans;

namespace IntoChat.OS.Contracts.Mesh;

[GenerateSerializer, Alias("mesh.shard-cid")]
public struct ShardCidSurrogate
{
    [Id(0)] public string Value;
}

[RegisterConverter]
public sealed class ShardCidSurrogateConverter : IConverter<ShardCid, ShardCidSurrogate>
{
    public ShardCid ConvertFromSurrogate(in ShardCidSurrogate surrogate)
        => string.IsNullOrEmpty(surrogate.Value) ? default : new ShardCid(surrogate.Value);

    public ShardCidSurrogate ConvertToSurrogate(in ShardCid value)
        => new() { Value = value.Value };
}

[GenerateSerializer, Alias("mesh.grant-decision")]
public struct CapabilityGrantDecisionSurrogate
{
    [Id(0)] public bool Allowed;
    [Id(1)] public CapabilityGrantFailure Failure;
}

[RegisterConverter]
public sealed class CapabilityGrantDecisionSurrogateConverter : IConverter<CapabilityGrantDecision, CapabilityGrantDecisionSurrogate>
{
    public CapabilityGrantDecision ConvertFromSurrogate(in CapabilityGrantDecisionSurrogate surrogate)
        => new(surrogate.Allowed, surrogate.Failure);

    public CapabilityGrantDecisionSurrogate ConvertToSurrogate(in CapabilityGrantDecision value)
        => new() { Allowed = value.Allowed, Failure = value.Failure };
}
