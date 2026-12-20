using System.Text.Json;
using DigitalBrain.Invocation;
using Orleans;
using Orleans.Serialization.Cloning;

namespace DigitalBrain.Runtime.Orleans.Hosting;

[GenerateSerializer, Alias("db.runtime-invocation")]
internal struct RuntimeInvocationSurrogate
{
    [Id(0)]
    public string Behavior;

    [Id(1)]
    public string Contract;

    [Id(2)]
    public string Key;

    [Id(3)]
    public string Method;

    [Id(4)]
    public byte[]?[] Arguments;

    [Id(5)]
    public bool? DeclaredInterleaved;
}

[RegisterCopier]
internal sealed class RuntimeInvocationCopier : IDeepCopier<RuntimeInvocation>
{
    public RuntimeInvocation? DeepCopy(RuntimeInvocation? input, CopyContext context) => input;
}

[RegisterConverter]
internal sealed class RuntimeInvocationSurrogateConverter : IConverter<RuntimeInvocation, RuntimeInvocationSurrogate>
{
    public RuntimeInvocation ConvertFromSurrogate(in RuntimeInvocationSurrogate surrogate)
        => new(surrogate.Behavior ?? string.Empty, surrogate.Contract ?? string.Empty, surrogate.Key ?? string.Empty, surrogate.Method ?? string.Empty,
            surrogate.Arguments is null ? [] : [.. surrogate.Arguments.Select(JsonElementSurrogateConverter.Parse)])
        {
            DeclaredInterleaved = surrogate.DeclaredInterleaved,
        };

    public RuntimeInvocationSurrogate ConvertToSurrogate(in RuntimeInvocation value) => new()
    {
        Behavior = value.Behavior,
        Contract = value.Contract,
        Key = value.Key,
        Method = value.Method,
        Arguments = value.Arguments is null ? [] : [.. value.Arguments.Select(JsonElementSurrogateConverter.Utf8)],
        DeclaredInterleaved = value.DeclaredInterleaved,
    };
}
