using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Engine;
using DigitalBrain.Engine.Serialization;
using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Runtime.Orleans.Serialization;

[GenerateSerializer, Immutable, Alias("digitalbrain.typed-payload")]
public readonly record struct OrleansTypedPayload(
    [property: Id(0)] string TypeName,
    [property: Id(1)] byte[] Utf8Json);

[GenerateSerializer, Immutable, Alias("digitalbrain.active-impulse")]
public readonly record struct OrleansActiveImpulse(
    [property: Id(0)] string CauseId,
    [property: Id(1)] string? SourceNeuronId,
    [property: Id(2)] OrleansTypedPayload Signal,
    [property: Id(3)] float Activation);

[GenerateSerializer, Immutable, Alias("digitalbrain.activated-target")]
public readonly record struct OrleansActivatedTarget(
    [property: Id(0)] string NeuronId,
    [property: Id(1)] float Activation,
    [property: Id(2)] OrleansTypedPayload[] Signals);

[GenerateSerializer, Immutable, Alias("digitalbrain.stream-item")]
public readonly record struct OrleansStreamItem(
    [property: Id(0)] long Cursor,
    [property: Id(1)] string CauseId,
    [property: Id(2)] string? SourceNeuronId,
    [property: Id(3)] string SignalType,
    [property: Id(4)] byte[] SignalUtf8);

[GenerateSerializer, Immutable, Alias("digitalbrain.stream-subscription-snapshot")]
public readonly record struct StreamSubscriptionSnapshot(
    [property: Id(0)] long SequenceSnapshot,
    [property: Id(1)] OrleansStreamItem[] Replay);

public sealed class OrleansJsonRegistry
{
    private readonly List<IJsonTypeInfoResolver> _resolvers = [EngineJsonContext.Default];
    private readonly Dictionary<string, Type> _signalTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Type> _synapseTypes = new(StringComparer.Ordinal);

    public OrleansJsonRegistry()
    {
        _ = RegisterSynapse<WeightedSynapse>();
    }

    public OrleansJsonRegistry AddResolver(IJsonTypeInfoResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _resolvers.Add(resolver);
        return this;
    }

    public OrleansJsonRegistry RegisterSignal<TSignal>() where TSignal : Signal
    {
        _signalTypes[SignalName.Of<TSignal>()] = typeof(TSignal);
        return this;
    }

    public OrleansJsonRegistry RegisterSynapse<TSynapse>() where TSynapse : ISynapse
    {
        var type = typeof(TSynapse);
        _synapseTypes[type.FullName ?? type.Name] = type;
        return this;
    }

    public JsonSerializerOptions CreateOptions()
        => new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            TypeInfoResolver = JsonTypeInfoResolver.Combine([.. _resolvers]),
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

    internal IReadOnlyDictionary<string, Type> SignalTypesMap => _signalTypes;
    internal IReadOnlyDictionary<string, Type> SynapseTypesMap => _synapseTypes;
}

public sealed class OrleansJsonCodec
{
    private readonly JsonSerializerOptions _options;
    private readonly Dictionary<string, Type> _signalTypes;
    private readonly Dictionary<string, Type> _synapseTypes;

    public OrleansJsonCodec(OrleansJsonRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _options = registry.CreateOptions();
        _signalTypes = new Dictionary<string, Type>(registry.SignalTypesMap, StringComparer.Ordinal);
        _synapseTypes = new Dictionary<string, Type>(registry.SynapseTypesMap, StringComparer.Ordinal);
    }

    public OrleansTypedPayload EncodeSignal(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var type = signal.GetType();
        var typeName = SignalName.Of(signal);
        var typeInfo = _options.GetTypeInfo(type);
        return new OrleansTypedPayload(typeName, JsonSerializer.SerializeToUtf8Bytes(signal, typeInfo));
    }

    public Signal DecodeSignal(OrleansTypedPayload payload)
    {
        if (!_signalTypes.TryGetValue(payload.TypeName, out var type))
        {
            throw new InvalidOperationException($"Signal type '{payload.TypeName}' is not registered in OrleansJsonRegistry.");
        }

        var typeInfo = _options.GetTypeInfo(type);
        return JsonSerializer.Deserialize(payload.Utf8Json, typeInfo) as Signal
            ?? throw new InvalidOperationException($"Deserializing signal '{payload.TypeName}' returned null.");
    }

    public TSignal DecodeSignal<TSignal>(ReadOnlySpan<byte> utf8Json) where TSignal : Signal
    {
        var typeInfo = (JsonTypeInfo<TSignal>)_options.GetTypeInfo<TSignal>();
        return JsonSerializer.Deserialize(utf8Json, typeInfo)
            ?? throw new InvalidOperationException($"Deserializing '{typeof(TSignal).FullName}' returned null.");
    }

    public OrleansTypedPayload EncodeSynapse(ISynapse synapse)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        var type = synapse.GetType();
        var typeName = type.FullName ?? type.Name;
        var typeInfo = _options.GetTypeInfo(type);
        return new OrleansTypedPayload(typeName, JsonSerializer.SerializeToUtf8Bytes(synapse, typeInfo));
    }

    public ISynapse DecodeSynapse(OrleansTypedPayload payload)
    {
        if (!_synapseTypes.TryGetValue(payload.TypeName, out var type))
        {
            throw new InvalidOperationException($"Synapse type '{payload.TypeName}' is not registered in OrleansJsonRegistry.");
        }

        var typeInfo = _options.GetTypeInfo(type);
        return JsonSerializer.Deserialize(payload.Utf8Json, typeInfo) as ISynapse
            ?? throw new InvalidOperationException($"Deserializing synapse '{payload.TypeName}' returned null.");
    }

    public byte[] Serialize<T>(T value)
        => JsonSerializer.SerializeToUtf8Bytes(value, (JsonTypeInfo<T>)_options.GetTypeInfo<T>());

    public T Deserialize<T>(ReadOnlySpan<byte> utf8Json)
        => JsonSerializer.Deserialize(utf8Json, (JsonTypeInfo<T>)_options.GetTypeInfo<T>())
            ?? throw new InvalidOperationException($"Deserializing '{typeof(T).FullName}' returned null.");
}
