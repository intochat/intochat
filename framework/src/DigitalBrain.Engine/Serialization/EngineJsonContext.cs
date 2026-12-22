using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Serialization;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters =
    [
        typeof(BrainIdJsonConverter),
        typeof(NeuronIdJsonConverter),
        typeof(SynapseIdJsonConverter),
        typeof(CauseIdJsonConverter),
        typeof(KnowledgeIdJsonConverter),
        typeof(NeuronTargetJsonConverter),
        typeof(OutcomeJsonConverter)
    ])]
[JsonSerializable(typeof(BrainId))]
[JsonSerializable(typeof(NeuronId))]
[JsonSerializable(typeof(SynapseId))]
[JsonSerializable(typeof(CauseId))]
[JsonSerializable(typeof(KnowledgeId))]
[JsonSerializable(typeof(NeuronTarget))]
[JsonSerializable(typeof(Outcome))]
[JsonSerializable(typeof(WeightedSynapse))]
[JsonSerializable(typeof(WeightedSynapse[]))]
[JsonSerializable(typeof(VennSynapse))]
[JsonSerializable(typeof(VennSynapse[]))]
public sealed partial class EngineJsonContext : JsonSerializerContext;

public sealed class EngineJsonCodec
{
    public EngineJsonCodec(params IJsonTypeInfoResolver[] additionalResolvers)
    {
        var resolvers = new IJsonTypeInfoResolver[additionalResolvers.Length + 1];
        resolvers[0] = EngineJsonContext.Default;
        for (var i = 0; i < additionalResolvers.Length; i++)
        {
            resolvers[i + 1] = additionalResolvers[i];
        }

        Options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            TypeInfoResolver = JsonTypeInfoResolver.Combine(resolvers),
            Converters =
            {
                new BrainIdJsonConverter(),
                new NeuronIdJsonConverter(),
                new SynapseIdJsonConverter(),
                new CauseIdJsonConverter(),
                new KnowledgeIdJsonConverter(),
                new NeuronTargetJsonConverter(),
                new OutcomeJsonConverter()
            }
        };
    }

    public JsonSerializerOptions Options { get; }

    public string Serialize<T>(T value)
        => JsonSerializer.Serialize(value, (JsonTypeInfo<T>)Options.GetTypeInfo<T>());

    public T? Deserialize<T>(string json)
        => JsonSerializer.Deserialize(json, (JsonTypeInfo<T>)Options.GetTypeInfo<T>());
}
