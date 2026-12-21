using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Serialization;

[GenerateSerializer, Immutable, Alias("digitalbrain.utf8-payload")]
public readonly record struct OrleansUtf8Payload([property: Id(0)] byte[] Utf8Json);

[GenerateSerializer, Immutable, Alias("digitalbrain.sequenced-utf8-payload")]
public readonly record struct SequencedOrleansPayload(
    [property: Id(0)] long Sequence,
    [property: Id(1)] byte[] Utf8Json);

public sealed class OrleansJsonCodec(JsonSerializerOptions options)
{
    private readonly JsonSerializerOptions _options = options ?? throw new ArgumentNullException(nameof(options));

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
        => (JsonTypeInfo<T>)_options.GetTypeInfo<T>();
}
