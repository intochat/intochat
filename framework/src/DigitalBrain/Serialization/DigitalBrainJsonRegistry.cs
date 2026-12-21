using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DigitalBrain.Serialization;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ISynapse))]
[JsonSerializable(typeof(ISynapse[]))]
[JsonSerializable(typeof(IReadOnlyList<ISynapse>))]
[JsonSerializable(typeof(Synapse))]
[JsonSerializable(typeof(VetoSynapse))]
[JsonSerializable(typeof(NeuronTarget))]
[JsonSerializable(typeof(NeuronTarget.Any))]
[JsonSerializable(typeof(NeuronTarget.Exact))]
[JsonSerializable(typeof(NeuronTarget.ByType))]
[JsonSerializable(typeof(NeuronTarget.Near))]
[JsonSerializable(typeof(Embedding))]
[JsonSerializable(typeof(Signal))]
[JsonSerializable(typeof(Signal[]))]
[JsonSerializable(typeof(SignalEnvelope))]
[JsonSerializable(typeof(SignalEnvelope[]))]
public sealed partial class DigitalBrainJsonContext : JsonSerializerContext;

public sealed class DigitalBrainJsonRegistry
{
    private readonly List<JsonDerivedType> _synapseTypes = [];
    private readonly List<JsonDerivedType> _signalTypes = [];
    private readonly List<IJsonTypeInfoResolver> _additionalResolvers = [];

    public DigitalBrainJsonRegistry()
    {
        _ = RegisterSynapse<Synapse>("synapse")
            .RegisterSynapse<VetoSynapse>("veto");
    }

    public static JsonSerializerOptions DefaultOptions { get; } = new DigitalBrainJsonRegistry().CreateJsonSerializerOptions();

    public DigitalBrainJsonRegistry RegisterSynapse<TSynapse>(
        string discriminator,
        IJsonTypeInfoResolver? resolver = null) where TSynapse : class, ISynapse
    {
        RegisterDerivedType(_synapseTypes, typeof(TSynapse), discriminator, resolver);
        return this;
    }

    public DigitalBrainJsonRegistry RegisterSignal<TSignal>(
        string discriminator,
        IJsonTypeInfoResolver? resolver = null) where TSignal : Signal
    {
        SignalTypes.Register<TSignal>(discriminator);
        RegisterDerivedType(_signalTypes, typeof(TSignal), discriminator, resolver);
        return this;
    }

    public DigitalBrainJsonRegistry AddTypeInfoResolver(IJsonTypeInfoResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _additionalResolvers.Add(resolver);
        return this;
    }

    public JsonSerializerOptions CreateJsonSerializerOptions(IJsonTypeInfoResolver? fallbackResolver = null)
    {
        var resolvers = new List<IJsonTypeInfoResolver>(_additionalResolvers.Count + 2)
        {
            DigitalBrainJsonContext.Default,
        };
        resolvers.AddRange(_additionalResolvers);
        if (fallbackResolver is not null) { resolvers.Add(fallbackResolver); }

        var combined = JsonTypeInfoResolver.Combine([.. resolvers])
            .WithAddedModifier(ConfigurePolymorphism);
        return new JsonSerializerOptions { TypeInfoResolver = combined };
    }

    public void ConfigurePolymorphism(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        if (typeInfo.Type == typeof(ISynapse))
        {
            typeInfo.PolymorphismOptions = BuildPolymorphismOptions("$synapse", _synapseTypes);
        }
        else if (typeInfo.Type == typeof(Signal))
        {
            typeInfo.PolymorphismOptions = BuildPolymorphismOptions("$signal", _signalTypes);
        }
    }

    private static JsonPolymorphismOptions BuildPolymorphismOptions(string discriminatorProperty, List<JsonDerivedType> derivedTypes)
    {
        var options = new JsonPolymorphismOptions
        {
            TypeDiscriminatorPropertyName = discriminatorProperty,
            UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization,
        };
        foreach (var derived in derivedTypes) { options.DerivedTypes.Add(derived); }
        return options;
    }

    private void RegisterDerivedType(List<JsonDerivedType> bucket, Type derivedType, string discriminator, IJsonTypeInfoResolver? resolver)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(discriminator);
        _ = bucket.RemoveAll(item =>
            item.DerivedType == derivedType
            || string.Equals(item.TypeDiscriminator as string, discriminator, StringComparison.Ordinal));
        bucket.Add(new JsonDerivedType(derivedType, discriminator));
        if (resolver is not null) { _additionalResolvers.Add(resolver); }
    }
}
