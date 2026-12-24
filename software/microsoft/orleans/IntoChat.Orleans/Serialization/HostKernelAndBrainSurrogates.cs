using System.Runtime.InteropServices;
using System.Text.Json;
using IntoChat.Capabilities.Compute;
using IntoChat.Capabilities.Secrets;
using IntoChat.Invocation;
using IntoChat.Kernel;
using Orleans.Serialization.Cloning;

namespace IntoChat.Host.Runtime.Serialization;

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

[GenerateSerializer]
internal struct FeatureSurrogate
{
    [Id(0)] public string Name;
    [Id(1)] public string Version;
    [Id(2)] public string Owner;
}

[RegisterConverter]
internal sealed class FeatureSurrogateConverter : IConverter<IntoChat.Host.Kernel.Feature, FeatureSurrogate>
{
    public IntoChat.Host.Kernel.Feature ConvertFromSurrogate(in FeatureSurrogate surrogate)
        => new(surrogate.Name ?? "", surrogate.Version ?? "", surrogate.Owner ?? "");

    public FeatureSurrogate ConvertToSurrogate(in IntoChat.Host.Kernel.Feature value)
        => new() { Name = value.Name, Version = value.Version, Owner = value.Owner };
}

[GenerateSerializer]
internal struct NeuronIdSurrogate
{
    [Id(0)] public string Value;
}

[RegisterConverter]
internal sealed class NeuronIdSurrogateConverter : IConverter<NeuronId, NeuronIdSurrogate>
{
    public NeuronId ConvertFromSurrogate(in NeuronIdSurrogate surrogate)
        => string.IsNullOrEmpty(surrogate.Value) ? default : NeuronId.Parse(surrogate.Value);

    public NeuronIdSurrogate ConvertToSurrogate(in NeuronId value)
        => new() { Value = value.ToString() };
}

[GenerateSerializer, Alias("db.json-element")]
internal struct JsonElementSurrogate
{
    [Id(0)] public byte[]? Utf8;
}

[RegisterCopier]
internal sealed class JsonElementCopier : IDeepCopier<JsonElement>
{
    public JsonElement DeepCopy(JsonElement input, CopyContext context) => input;
}

[RegisterConverter]
internal sealed class JsonElementSurrogateConverter : IConverter<JsonElement, JsonElementSurrogate>
{
    public JsonElement ConvertFromSurrogate(in JsonElementSurrogate surrogate) => Parse(surrogate.Utf8);

    public JsonElementSurrogate ConvertToSurrogate(in JsonElement value) => new() { Utf8 = Utf8(value) };

    internal static byte[]? Utf8(JsonElement value) => value.ValueKind == JsonValueKind.Undefined ? null : JsonMarshal.GetRawUtf8Value(value).ToArray();

    internal static JsonElement Parse(byte[]? utf8) => utf8 is null ? default : JsonElement.Parse(utf8);
}

[GenerateSerializer, Alias("db.runtime-invocation")]
internal struct RuntimeInvocationSurrogate
{
    [Id(0)] public string Behavior;
    [Id(1)] public string Contract;
    [Id(2)] public string Key;
    [Id(3)] public string Method;
    [Id(4)] public byte[]?[] Arguments;
    [Id(5)] public bool? DeclaredInterleaved;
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

[GenerateSerializer, Alias("kernel.instance")]
internal struct BrainInstanceSurrogate
{
    [Id(0)] public string Type;
    [Id(1)] public string Key;
    [Id(2)] public DateTimeOffset Created;
    [Id(3)] public string? Creator;
}

[RegisterConverter]
internal sealed class BrainInstanceSurrogateConverter : IConverter<BrainInstance, BrainInstanceSurrogate>
{
    public BrainInstance ConvertFromSurrogate(in BrainInstanceSurrogate surrogate)
        => new(surrogate.Type, surrogate.Key, surrogate.Created, surrogate.Creator);

    public BrainInstanceSurrogate ConvertToSurrogate(in BrainInstance value)
        => new() { Type = value.Type, Key = value.Key, Created = value.Created, Creator = value.Creator };
}

[GenerateSerializer, Alias("kernel.type-kind")]
internal enum TypeKindSurrogate { Neuron, Signal, Connector }

[RegisterConverter]
internal sealed class TypeKindSurrogateConverter : IConverter<TypeKind, TypeKindSurrogate>
{
    public TypeKind ConvertFromSurrogate(in TypeKindSurrogate surrogate) => (TypeKind)(int)surrogate;
    public TypeKindSurrogate ConvertToSurrogate(in TypeKind value) => (TypeKindSurrogate)(int)value;
}

[GenerateSerializer, Alias("kernel.type-entry")]
internal struct BrainTypeSurrogate
{
    [Id(0)] public string Name;
    [Id(1)] public string Alias;
    [Id(2)] public TypeKindSurrogate Kind;
    [Id(3)] public string Origin;
    [Id(4)] public string Description;
    [Id(5)] public string[] Shape;
    [Id(6)] public string[] Implements;
}

[RegisterConverter]
internal sealed class BrainTypeSurrogateConverter : IConverter<BrainType, BrainTypeSurrogate>
{
    public BrainType ConvertFromSurrogate(in BrainTypeSurrogate surrogate)
        => new(surrogate.Name, surrogate.Alias, (TypeKind)(int)surrogate.Kind, surrogate.Origin, surrogate.Description, surrogate.Shape, surrogate.Implements);

    public BrainTypeSurrogate ConvertToSurrogate(in BrainType value) => new()
    {
        Name = value.Name,
        Alias = value.Alias,
        Kind = (TypeKindSurrogate)(int)value.Kind,
        Origin = value.Origin,
        Description = value.Description,
        Shape = value.Shape,
        Implements = value.Implements,
    };
}

[GenerateSerializer, Alias("brain.trace")]
internal struct TraceSurrogate
{
    [Id(0)] public string TraceId;
    [Id(1)] public string PayerAccountId;
    [Id(2)] public string BrainId;
    [Id(3)] public NeuronId Origin;
    [Id(4)] public long? BudgetMicros;
}

[RegisterConverter]
internal sealed class TraceSurrogateConverter : IConverter<Trace, TraceSurrogate>
{
    public Trace ConvertFromSurrogate(in TraceSurrogate surrogate) => new()
    {
        TraceId = surrogate.TraceId,
        PayerAccountId = surrogate.PayerAccountId,
        BrainId = surrogate.BrainId,
        Origin = surrogate.Origin,
        BudgetMicros = surrogate.BudgetMicros,
    };

    public TraceSurrogate ConvertToSurrogate(in Trace value) => new()
    {
        TraceId = value.TraceId,
        PayerAccountId = value.PayerAccountId,
        BrainId = value.BrainId,
        Origin = value.Origin,
        BudgetMicros = value.BudgetMicros,
    };
}

[GenerateSerializer, Alias("brain.owner")]
internal struct OwnerSurrogate
{
    [Id(0)] public string AccountId;
}

[RegisterConverter]
internal sealed class OwnerSurrogateConverter : IConverter<Owner, OwnerSurrogate>
{
    public Owner ConvertFromSurrogate(in OwnerSurrogate surrogate) => new(surrogate.AccountId);
    public OwnerSurrogate ConvertToSurrogate(in Owner value) => new() { AccountId = value.AccountId };
}

[GenerateSerializer, Alias("sealed-secret")]
internal struct SealedSecretSurrogate
{
    [Id(0)] public string Cipher;
    [Id(1)] public string KeyId;
}

[RegisterConverter]
internal sealed class SealedSecretSurrogateConverter : IConverter<SealedSecret, SealedSecretSurrogate>
{
    public SealedSecret ConvertFromSurrogate(in SealedSecretSurrogate surrogate) => new() { Cipher = surrogate.Cipher, KeyId = surrogate.KeyId };
    public SealedSecretSurrogate ConvertToSurrogate(in SealedSecret value) => new() { Cipher = value.Cipher, KeyId = value.KeyId };
}

[GenerateSerializer, Alias("semantic.secret-ref")]
internal struct SecretRefSurrogate
{
    [Id(0)] public string Reference;
    [Id(1)] public string Label;
    [Id(2)] public SecretStatus Status;
}

[RegisterConverter]
internal sealed class SecretRefSurrogateConverter : IConverter<SecretRef, SecretRefSurrogate>
{
    public SecretRef ConvertFromSurrogate(in SecretRefSurrogate surrogate) => new() { Reference = surrogate.Reference, Label = surrogate.Label, Status = surrogate.Status };
    public SecretRefSurrogate ConvertToSurrogate(in SecretRef value) => new() { Reference = value.Reference, Label = value.Label, Status = value.Status };
}
