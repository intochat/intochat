using System.Diagnostics.CodeAnalysis;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Software.Orleans.Serialization;
using Orleans;
using Orleans.Concurrency;
using Orleans.Providers;
using Orleans.Runtime;
using Orleans.Serialization;
using Orleans.Serialization.Activators;
using Orleans.Serialization.Cloning;
using Orleans.Serialization.Codecs;
using Orleans.Serialization.Serializers;

namespace Microsoft.Software.Orleans;

[GenerateSerializer, Alias("db.access.caller")]
public struct HostCallerWireSurrogate
{
    [Id(0)] public byte Actor;
    [Id(1)] public string? Principal;
    [Id(2)] public string? Account;
    [Id(3)] public string? Name;
    [Id(4)] public string Brain;
    [Id(5)] public string? Conversation;
    [Id(6)] public string? Via;
    [Id(7)] public bool Inside;
    [Id(8)] public string? Component;
    [Id(9)] public byte Standing;
    [Id(10)] public byte? Agency;
    [Id(11)] public string? AgencyName;
    [Id(12)] public bool AgencyOwnerPresentOrigin;
    [Id(14)] public bool RemoteVerified;
}

[RegisterConverter]
internal sealed class HostCallerWireSurrogateConverter : IConverter<HostCallerWire, HostCallerWireSurrogate>
{
    public HostCallerWire ConvertFromSurrogate(in HostCallerWireSurrogate surrogate) => new()
    {
        Actor = surrogate.Actor,
        Principal = surrogate.Principal,
        Account = surrogate.Account,
        Name = surrogate.Name,
        Brain = surrogate.Brain ?? string.Empty,
        Conversation = surrogate.Conversation,
        Via = surrogate.Via,
        Inside = surrogate.Inside,
        Component = surrogate.Component,
        Standing = surrogate.Standing,
        Agency = surrogate.Agency,
        AgencyName = surrogate.AgencyName,
        AgencyOwnerPresentOrigin = surrogate.AgencyOwnerPresentOrigin,
        RemoteVerified = surrogate.RemoteVerified,
    };

    public HostCallerWireSurrogate ConvertToSurrogate(in HostCallerWire value) => new()
    {
        Actor = value.Actor,
        Principal = value.Principal,
        Account = value.Account,
        Name = value.Name,
        Brain = value.Brain,
        Conversation = value.Conversation,
        Via = value.Via,
        Inside = value.Inside,
        Component = value.Component,
        Standing = value.Standing,
        Agency = value.Agency,
        AgencyName = value.AgencyName,
        AgencyOwnerPresentOrigin = value.AgencyOwnerPresentOrigin,
        RemoteVerified = value.RemoteVerified,
    };
}

[GenerateSerializer, Immutable]
public struct CapabilityGrantDecisionSurrogate
{
    [Id(0)] public bool Allowed;
    [Id(1)] public CapabilityGrantFailure Failure;
}

[RegisterConverter]
internal sealed class CapabilityGrantDecisionSurrogateConverter : IConverter<CapabilityGrantDecision, CapabilityGrantDecisionSurrogate>
{
    public CapabilityGrantDecision ConvertFromSurrogate(in CapabilityGrantDecisionSurrogate surrogate)
        => new(surrogate.Allowed, surrogate.Failure);

    public CapabilityGrantDecisionSurrogate ConvertToSurrogate(in CapabilityGrantDecision value)
        => new() { Allowed = value.Allowed, Failure = value.Failure };
}

internal static class IntoChatOSOrleansAotCodecs
{
    public static void AddIntoChatOSValueTypeOrleansAotCodecs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSerializer(static _ => { });
        AddValue<HostCallerWireSurrogate>(services);
        AddValue<CapabilityGrantDecision>(services);
        AddNullableValue<CapabilityGrantDecision>(services);
        AddValue<CapabilityGrantDecisionSurrogate>(services);
        AddValue<BrainStateSurrogate>(services);
        AddValue<ConnectionViewSurrogate>(services);
        AddValue<OAuthGrantSurrogate>(services);
        AddValue<ConnectionProbeResultSurrogate>(services);
        AddValue<IntegrationSnapshotSurrogate>(services);
        AddValue<ConfigureIntegrationSurrogate>(services);
        AddValue<ReleasedIntegrationSurrogate>(services);
        AddValue<AccountSurrogate>(services);
        AddValue<MemberSurrogate>(services);
        AddValue<BrainEntrySurrogate>(services);
        AddValue<BrainProvisionSurrogate>(services);
        AddValue<CallDecisionSurrogate>(services);
        AddValue<GrantSurrogate>(services);
        AddValue<CallerSurrogate>(services);
        AddValue<CallRequestSurrogate>(services);
        AddValue<BrainIdSurrogate>(services);
        AddValue<FeatureSurrogate>(services);
        AddValue<NeuronIdSurrogate>(services);
        AddValue<RuntimeInvocationSurrogate>(services);
        AddValue<BrainInstanceSurrogate>(services);
        AddValue<BrainTypeSurrogate>(services);
        AddValue<TraceSurrogate>(services);
        AddValue<OwnerSurrogate>(services);
        AddValue<SealedSecretSurrogate>(services);
        AddValue<SecretRefSurrogate>(services);
        AddValue<System.Text.Json.JsonElement>(services);
        AddNullableValue<System.Text.Json.JsonElement>(services);
        services.AddSingleton<IDeepCopier<ArraySegment<byte>>, ByteArraySegmentCopier>();
        services.AddSingleton<IDeepCopier<ArraySegment<byte>?>>(
            static sp => new NullableCopier<ArraySegment<byte>>(sp.GetRequiredService<IDeepCopier<ArraySegment<byte>>>()));
        AddValue<MemoryMessageData>(services);
        AddNullableValue<MemoryMessageData>(services);
        AddPrimitiveShallowCopiers(services);
    }

    private sealed class ByteArraySegmentCopier : IDeepCopier<ArraySegment<byte>>
    {
        public ArraySegment<byte> DeepCopy(ArraySegment<byte> input, CopyContext context)
        {
            if (input.Array is null)
            {
                return default;
            }

            var copy = new byte[input.Count];
            Buffer.BlockCopy(input.Array, input.Offset, copy, 0, input.Count);
            return new ArraySegment<byte>(copy, 0, input.Count);
        }
    }

    private static void AddPrimitiveShallowCopiers(IServiceCollection services)
    {
        AddShallowValueCopiers<bool>(services);
        AddShallowValueCopiers<byte>(services);
        AddShallowValueCopiers<sbyte>(services);
        AddShallowValueCopiers<short>(services);
        AddShallowValueCopiers<ushort>(services);
        AddShallowValueCopiers<int>(services);
        AddShallowValueCopiers<uint>(services);
        AddShallowValueCopiers<long>(services);
        AddShallowValueCopiers<ulong>(services);
        AddShallowValueCopiers<float>(services);
        AddShallowValueCopiers<double>(services);
        AddShallowValueCopiers<decimal>(services);
        AddShallowValueCopiers<char>(services);
        AddShallowValueCopiers<Guid>(services);
        AddShallowValueCopiers<DateTime>(services);
        AddShallowValueCopiers<DateTimeOffset>(services);
        AddShallowValueCopiers<TimeSpan>(services);
        AddShallowValueCopiers<SiloStatus>(services);
    }

    private static void AddShallowValueCopiers<TValue>(IServiceCollection services)
        where TValue : struct
    {
        services.AddSingleton<IDeepCopier<TValue>, ShallowValueCopier<TValue>>();
        services.AddSingleton<IDeepCopier<TValue?>>(static sp => new NullableCopier<TValue>(sp.GetRequiredService<IDeepCopier<TValue>>()));
    }

    private static void AddValue<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TValue>(IServiceCollection services)
        where TValue : struct
    {
        services.AddSingleton<IFieldCodec<TValue>>(static sp => sp.GetRequiredService<ICodecProvider>().GetCodec<TValue>());
        services.AddSingleton<IDeepCopier<TValue>>(static sp => sp.GetRequiredService<ICodecProvider>().GetDeepCopier<TValue>());
        services.AddSingleton<IActivator<TValue>, DefaultStructActivator<TValue>>();
    }

    private static void AddNullableValue<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TValue>(IServiceCollection services)
        where TValue : struct
    {
        services.AddSingleton<IFieldCodec<TValue?>>(static sp => new NullableCodec<TValue>(sp.GetRequiredService<IFieldCodec<TValue>>()));
        services.AddSingleton<IDeepCopier<TValue?>>(static sp => new NullableCopier<TValue>(sp.GetRequiredService<IDeepCopier<TValue>>()));
        services.AddSingleton<IActivator<TValue?>, DefaultStructActivator<TValue?>>();
    }

    private sealed class DefaultStructActivator<T> : IActivator<T>
    {
        public T Create() => default!;
    }

    private sealed class ShallowValueCopier<T> : IDeepCopier<T>
        where T : struct
    {
        public T DeepCopy(T input, CopyContext context) => input;
    }
}
