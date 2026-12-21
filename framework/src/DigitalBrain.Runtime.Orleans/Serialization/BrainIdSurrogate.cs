using Orleans;

namespace DigitalBrain.Runtime.Orleans.Serialization;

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
