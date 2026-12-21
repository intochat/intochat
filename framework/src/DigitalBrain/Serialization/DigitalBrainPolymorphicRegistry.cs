using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Decisions;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;

namespace DigitalBrain.Serialization;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ISynapse))]
[JsonSerializable(typeof(ISynapse[]))]
[JsonSerializable(typeof(IReadOnlyList<ISynapse>))]
[JsonSerializable(typeof(WeightedSynapse))]
[JsonSerializable(typeof(PlasticWeightedSynapse))]
[JsonSerializable(typeof(VetoSynapse))]
[JsonSerializable(typeof(RelaySynapse))]
[JsonSerializable(typeof(ModulatorySynapse))]
[JsonSerializable(typeof(DecisionHeadSynapse))]
[JsonSerializable(typeof(CalibratedDecisionHead))]
[JsonSerializable(typeof(INeuronSpecification))]
[JsonSerializable(typeof(AnyNeuronSpecification))]
[JsonSerializable(typeof(NeuronAddressSpecification))]
[JsonSerializable(typeof(NeuronTypeSpecification))]
[JsonSerializable(typeof(SemanticProximityNeuronSpecification))]
[JsonSerializable(typeof(CompositeAndNeuronSpecification))]
[JsonSerializable(typeof(ISignalSpecification))]
[JsonSerializable(typeof(AnySignalSpecification))]
[JsonSerializable(typeof(SignalContractSpecification))]
[JsonSerializable(typeof(SemanticProximitySignalSpecification))]
[JsonSerializable(typeof(TextContainsSignalSpecification))]
[JsonSerializable(typeof(CompositeAndSignalSpecification))]
[JsonSerializable(typeof(Signal))]
[JsonSerializable(typeof(Signal[]))]
[JsonSerializable(typeof(SignalEnvelope))]
[JsonSerializable(typeof(SignalEnvelope[]))]
[JsonSerializable(typeof(SynapseVetoed))]
public sealed partial class DigitalBrainJsonContext : JsonSerializerContext;

public sealed class DigitalBrainPolymorphicRegistry
{
    private readonly List<JsonDerivedType> _synapseTypes = [];
    private readonly List<JsonDerivedType> _neuronSpecifications = [];
    private readonly List<JsonDerivedType> _signalSpecifications = [];
    private readonly List<JsonDerivedType> _signalTypes = [];
    private readonly List<IJsonTypeInfoResolver> _additionalResolvers = [];

    public DigitalBrainPolymorphicRegistry()
    {
        _ = RegisterSynapse<WeightedSynapse>("weighted")
            .RegisterSynapse<PlasticWeightedSynapse>("plastic-weighted")
            .RegisterSynapse<VetoSynapse>("veto")
            .RegisterSynapse<RelaySynapse>("relay")
            .RegisterSynapse<ModulatorySynapse>("modulatory")
            .RegisterSynapse<DecisionHeadSynapse>("decision-head")
            .RegisterNeuronSpecification<AnyNeuronSpecification>("any")
            .RegisterNeuronSpecification<NeuronAddressSpecification>("address")
            .RegisterNeuronSpecification<NeuronTypeSpecification>("type")
            .RegisterNeuronSpecification<SemanticProximityNeuronSpecification>("semantic")
            .RegisterNeuronSpecification<CompositeAndNeuronSpecification>("and")
            .RegisterSignalSpecification<AnySignalSpecification>("any")
            .RegisterSignalSpecification<SignalContractSpecification>("contract")
            .RegisterSignalSpecification<SemanticProximitySignalSpecification>("semantic")
            .RegisterSignalSpecification<TextContainsSignalSpecification>("text-contains")
            .RegisterSignalSpecification<CompositeAndSignalSpecification>("and")
            .RegisterSignal<SynapseVetoed>(SynapseVetoed.ContractId.Value);
    }

    public static JsonSerializerOptions DefaultOptions { get; } = new DigitalBrainPolymorphicRegistry().CreateJsonSerializerOptions();

    public DigitalBrainPolymorphicRegistry RegisterSynapse<TSynapse>(
        string discriminator,
        IJsonTypeInfoResolver? typeInfoResolver = null) where TSynapse : class, ISynapse
    {
        RegisterDerivedType(_synapseTypes, typeof(TSynapse), discriminator, typeInfoResolver);
        return this;
    }

    public DigitalBrainPolymorphicRegistry RegisterNeuronSpecification<TSpec>(
        string discriminator,
        IJsonTypeInfoResolver? typeInfoResolver = null) where TSpec : class, INeuronSpecification
    {
        RegisterDerivedType(_neuronSpecifications, typeof(TSpec), discriminator, typeInfoResolver);
        return this;
    }

    public DigitalBrainPolymorphicRegistry RegisterSignalSpecification<TSpec>(
        string discriminator,
        IJsonTypeInfoResolver? typeInfoResolver = null) where TSpec : class, ISignalSpecification
    {
        RegisterDerivedType(_signalSpecifications, typeof(TSpec), discriminator, typeInfoResolver);
        return this;
    }

    public DigitalBrainPolymorphicRegistry RegisterSignal<TSignal>(
        string discriminator,
        IJsonTypeInfoResolver? typeInfoResolver = null) where TSignal : Signal
    {
        SignalTypeId.Register<TSignal>(new SignalTypeId(discriminator));
        RegisterDerivedType(_signalTypes, typeof(TSignal), discriminator, typeInfoResolver);
        return this;
    }

    public DigitalBrainPolymorphicRegistry AddTypeInfoResolver(IJsonTypeInfoResolver resolver)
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
        if (fallbackResolver is not null)
        {
            resolvers.Add(fallbackResolver);
        }

        var combined = JsonTypeInfoResolver.Combine([.. resolvers])
            .WithAddedModifier(ConfigurePolymorphism);

        return new JsonSerializerOptions
        {
            TypeInfoResolver = combined,
        };
    }

    public void ConfigurePolymorphism(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        if (typeInfo.Type == typeof(ISynapse))
        {
            typeInfo.PolymorphismOptions = BuildPolymorphismOptions("$synapse", _synapseTypes);
        }
        else if (typeInfo.Type == typeof(INeuronSpecification))
        {
            typeInfo.PolymorphismOptions = BuildPolymorphismOptions("$neuronSpec", _neuronSpecifications);
        }
        else if (typeInfo.Type == typeof(ISignalSpecification))
        {
            typeInfo.PolymorphismOptions = BuildPolymorphismOptions("$signalSpec", _signalSpecifications);
        }
        else if (typeInfo.Type == typeof(Signal))
        {
            typeInfo.PolymorphismOptions = BuildPolymorphismOptions("$signal", _signalTypes);
        }
    }

    private static JsonPolymorphismOptions BuildPolymorphismOptions(
        string discriminatorProperty,
        List<JsonDerivedType> derivedTypes)
    {
        var options = new JsonPolymorphismOptions
        {
            TypeDiscriminatorPropertyName = discriminatorProperty,
            UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization,
        };

        foreach (var derived in derivedTypes)
        {
            options.DerivedTypes.Add(derived);
        }

        return options;
    }

    private void RegisterDerivedType(
        List<JsonDerivedType> bucket,
        Type derivedType,
        string discriminator,
        IJsonTypeInfoResolver? resolver)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(discriminator);
        _ = bucket.RemoveAll(item =>
            item.DerivedType == derivedType
            || string.Equals(item.TypeDiscriminator as string, discriminator, StringComparison.Ordinal));

        bucket.Add(new JsonDerivedType(derivedType, discriminator));
        if (resolver is not null) { _additionalResolvers.Add(resolver); }
    }
}
