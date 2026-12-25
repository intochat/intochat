using IntoChat.Invocation;
using Orleans.Serialization;
using Orleans.Serialization.Serializers;
using Orleans.Storage;

namespace IntoChat.Runtime.Hosting;

internal sealed class HybridOrleansGrainStorageSerializer(
    Serializer orleansSerializer,
    ICodecProvider codecProvider) : IGrainStorageSerializer
{
    private readonly OrleansGrainStorageSerializer _binary = new(orleansSerializer);

    public BinaryData Serialize<T>(T? input)
        => codecProvider.TryGetCodec<T>() is not null
            ? _binary.Serialize(input)
            : new BinaryData(RuntimeProtocol.SerializeToUtf8Bytes(input, typeof(T)));

    public T Deserialize<T>(BinaryData input)
        => codecProvider.TryGetCodec<T>() is not null
            ? _binary.Deserialize<T>(input)!
            : (T)RuntimeProtocol.Deserialize(input.ToMemory().Span, typeof(T))!;
}
