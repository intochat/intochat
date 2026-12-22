using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace DigitalBrain.Runtime.Orleans.Serialization;

[GenerateSerializer, Immutable, Alias("digitalbrain.utf8-payload")]
public readonly record struct OrleansUtf8Payload([property: Id(0)] byte[] Utf8Json);

[GenerateSerializer, Immutable, Alias("digitalbrain.sequenced-utf8-payload")]
public readonly record struct SequencedOrleansPayload(
    [property: Id(0)] long Cursor,
    [property: Id(1)] byte[] Utf8Json);

[GenerateSerializer, Immutable, Alias("digitalbrain.active-stimulus")]
public readonly record struct OrleansActiveStimulus(
    [property: Id(0)] OrleansUtf8Payload Envelope,
    [property: Id(1)] float SourceActivation);

[GenerateSerializer, Immutable, Alias("digitalbrain.activated-neuron")]
public readonly record struct OrleansActivatedNeuron(
    [property: Id(0)] string NeuronId,
    [property: Id(1)] float ActivationScore,
    [property: Id(2)] OrleansUtf8Payload PrimaryStimulus,
    [property: Id(3)] OrleansUtf8Payload[] TriggeringStimuli);

[GenerateSerializer, Immutable, Alias("digitalbrain.stream-subscription-snapshot")]
public readonly record struct StreamSubscriptionSnapshot(
    [property: Id(0)] long SequenceSnapshot,
    [property: Id(1)] SequencedOrleansPayload[] Replay);

[GenerateSerializer, Immutable, Alias("digitalbrain.learning-params")]
public readonly record struct OrleansLearningParams(
    [property: Id(0)] float Rate,
    [property: Id(1)] float HopDecay,
    [property: Id(2)] int MaxRetainedTraces);

public sealed class OrleansJsonCodec(JsonSerializerOptions options)
{
    public OrleansUtf8Payload Encode<T>(T value)
        => new(Serialize(value));

    public T Decode<T>(OrleansUtf8Payload payload)
        => Deserialize<T>(payload.Utf8Json);

    public byte[] Serialize<T>(T value)
    {
        var typeInfo = GetTypeInfo<T>();
        return JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
    }

    public T Deserialize<T>(ReadOnlySpan<byte> utf8Json)
    {
        var typeInfo = GetTypeInfo<T>();
        return JsonSerializer.Deserialize(utf8Json, typeInfo)
            ?? throw new InvalidOperationException($"Deserializing '{typeof(T).FullName}' returned null.");
    }

    private JsonTypeInfo<T> GetTypeInfo<T>()
        => (JsonTypeInfo<T>)options.GetTypeInfo<T>();
}
