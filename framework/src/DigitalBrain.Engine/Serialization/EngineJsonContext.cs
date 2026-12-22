using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DigitalBrain.Engine;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters =
    [
        typeof(ParsableJsonConverter<BrainId>),
        typeof(ParsableJsonConverter<NeuronId>),
        typeof(ParsableJsonConverter<SynapseId>),
        typeof(ParsableJsonConverter<CauseId>),
        typeof(ParsableJsonConverter<KnowledgeId>),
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
            TypeInfoResolver = JsonTypeInfoResolver.Combine(resolvers)
        };
        AddIdConverters(Options.Converters);
    }

    public JsonSerializerOptions Options { get; }

    public static void AddIdConverters(IList<JsonConverter> converters)
    {
        ArgumentNullException.ThrowIfNull(converters);
        converters.Add(new ParsableJsonConverter<BrainId>());
        converters.Add(new ParsableJsonConverter<NeuronId>());
        converters.Add(new ParsableJsonConverter<SynapseId>());
        converters.Add(new ParsableJsonConverter<CauseId>());
        converters.Add(new ParsableJsonConverter<KnowledgeId>());
        converters.Add(new NeuronTargetJsonConverter());
        converters.Add(new OutcomeJsonConverter());
    }

    public string Serialize<T>(T value)
        => JsonSerializer.Serialize(value, (JsonTypeInfo<T>)Options.GetTypeInfo<T>());

    public T? Deserialize<T>(string json)
        => JsonSerializer.Deserialize(json, (JsonTypeInfo<T>)Options.GetTypeInfo<T>());
}
