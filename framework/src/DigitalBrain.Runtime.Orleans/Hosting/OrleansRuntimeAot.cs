using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Runtime.Orleans.Capabilities;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Serialization.Activators;
using Orleans.Serialization.Cloning;
using Orleans.Serialization.Codecs;
using Orleans.Serialization.Configuration;
using Orleans.Serialization.Invocation;
using Orleans.Serialization.Serializers;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal sealed record OrleansRuntimeAotMarker;

public static partial class OrleansRuntimeAot
{
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    public static void Register(IServiceCollection services)
    {
        RegisterCoreEnums(services);
        RegisterCapabilityEnums(services);
        RegisterValueTypes(services);
        RegisterSurrogates(services);
        RegisterPrimitives(services);
        RegisterOrleansInfrastructure(services);
        ConfigureTypeManifest(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void ConfigureTypeManifest(IServiceCollection services)
        => services.Configure<TypeManifestOptions>(options =>
        {
            _ = options.Copiers.RemoveWhere(static t => t.Name.StartsWith("PooledResponseCopier", StringComparison.Ordinal));
            _ = options.Serializers.RemoveWhere(static t => t.Name.StartsWith("PooledResponseCodec", StringComparison.Ordinal));
            _ = options.Activators.RemoveWhere(static t => t.Name.StartsWith("PooledResponseActivator", StringComparison.Ordinal));
            _ = options.Copiers.RemoveWhere(static t => t.Name.StartsWith("SurrogateCopier", StringComparison.Ordinal));
            _ = options.Copiers.Add(typeof(ClosedResponseCopier<>));
            _ = options.Serializers.Add(typeof(ClosedResponseCodec<>));
            _ = options.Activators.Add(typeof(ClosedResponseActivator<>));
            _ = options.Copiers.Add(typeof(ClosedSurrogateCopier<,,>));
        });

    internal static void Add<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult>(IServiceCollection services)
    {
        _ = ResponsePool.Get<TResult>();
        services.AddSingleton<IDeepCopier<TResult>>(static sp => sp.GetRequiredService<ICodecProvider>().GetDeepCopier<TResult>());
        services.AddSingleton<IFieldCodec<TResult>>(static sp => sp.GetRequiredService<ICodecProvider>().GetCodec<TResult>());
        services.AddSingleton<IDeepCopier<Response<TResult>>, ClosedResponseCopier<TResult>>();
        services.AddSingleton<IFieldCodec<Response<TResult>>, ClosedResponseCodec<TResult>>();
        services.AddSingleton<IActivator<Response<TResult>>, ClosedResponseActivator<TResult>>();
        services.AddSingleton<ClosedResponseCopier<TResult>>();
        services.AddSingleton<ClosedResponseCodec<TResult>>();
        services.AddSingleton<ClosedResponseActivator<TResult>>();
    }

    internal static void AddEnum<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TEnum>(IServiceCollection services)
        where TEnum : struct, Enum
    {
        services.AddSingleton<IFieldCodec<TEnum>, ClosedEnumCodec<TEnum>>();
        services.AddSingleton<ShallowCopier<TEnum>>();
        services.AddSingleton<IDeepCopier<TEnum>>(static sp => sp.GetRequiredService<ShallowCopier<TEnum>>());
        services.AddSingleton<IActivator<TEnum>, ClosedStructActivator<TEnum>>();
        AddNullableValue<TEnum>(services);
    }

    internal static void AddValue<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TValue>(IServiceCollection services)
        where TValue : struct
    {
        services.AddSingleton<IFieldCodec<TValue>>(static sp => sp.GetRequiredService<ICodecProvider>().GetCodec<TValue>());
        services.AddSingleton<IDeepCopier<TValue>>(static sp => sp.GetRequiredService<ICodecProvider>().GetDeepCopier<TValue>());
        services.AddSingleton<IActivator<TValue>, ClosedStructActivator<TValue>>();
    }

    internal static void AddNullableValue<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TValue>(IServiceCollection services)
        where TValue : struct
    {
        services.AddSingleton<IFieldCodec<TValue?>>(static sp => new NullableCodec<TValue>(sp.GetRequiredService<IFieldCodec<TValue>>()));
        services.AddSingleton<IDeepCopier<TValue?>>(static sp => new NullableCopier<TValue>(sp.GetRequiredService<IDeepCopier<TValue>>()));
        services.AddSingleton<IActivator<TValue?>, ClosedStructActivator<TValue?>>();
    }

    internal static void AddClassSurrogate<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TField,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TSurrogate,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TConverter>(IServiceCollection services)
        where TField : class
        where TSurrogate : struct
        where TConverter : class, IConverter<TField, TSurrogate>, new()
    {
        services.AddSingleton<TConverter>();
        services.AddSingleton<IConverter<TField, TSurrogate>>(static sp => sp.GetRequiredService<TConverter>());
        services.AddSingleton<IDeepCopier<TSurrogate>>(static sp => sp.GetRequiredService<ICodecProvider>().GetDeepCopier<TSurrogate>());
        services.AddSingleton<IFieldCodec<TSurrogate>>(static sp => sp.GetRequiredService<ICodecProvider>().GetCodec<TSurrogate>());
        services.AddSingleton<IValueSerializer<TSurrogate>>(static sp => sp.GetRequiredService<ICodecProvider>().GetValueSerializer<TSurrogate>());
        services.AddSingleton<SurrogateCodec<TField, TSurrogate, TConverter>>();
        services.AddSingleton<IFieldCodec<TField>>(static sp => sp.GetRequiredService<SurrogateCodec<TField, TSurrogate, TConverter>>());
        services.AddSingleton<IBaseCodec<TField>>(static sp => sp.GetRequiredService<SurrogateCodec<TField, TSurrogate, TConverter>>());
        services.AddSingleton<ClosedSurrogateCopier<TField, TSurrogate, TConverter>>();
        services.AddSingleton<IDeepCopier<TField>>(static sp => sp.GetRequiredService<ClosedSurrogateCopier<TField, TSurrogate, TConverter>>());
    }

    internal static void AddValueSurrogate<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TField,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TSurrogate,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TConverter>(IServiceCollection services)
        where TField : struct
        where TSurrogate : struct
        where TConverter : class, IConverter<TField, TSurrogate>, new()
    {
        services.AddSingleton<TConverter>();
        services.AddSingleton<IConverter<TField, TSurrogate>>(static sp => sp.GetRequiredService<TConverter>());
        services.AddSingleton<IDeepCopier<TSurrogate>>(static sp => sp.GetRequiredService<ICodecProvider>().GetDeepCopier<TSurrogate>());
        services.AddSingleton<IFieldCodec<TSurrogate>>(static sp => sp.GetRequiredService<ICodecProvider>().GetCodec<TSurrogate>());
        services.AddSingleton<IValueSerializer<TSurrogate>>(static sp => sp.GetRequiredService<ICodecProvider>().GetValueSerializer<TSurrogate>());
        services.AddSingleton<ValueTypeSurrogateCodec<TField, TSurrogate, TConverter>>();
        services.AddSingleton<IFieldCodec<TField>>(static sp => sp.GetRequiredService<ValueTypeSurrogateCodec<TField, TSurrogate, TConverter>>());
        services.AddSingleton<IValueSerializer<TField>>(static sp => sp.GetRequiredService<ValueTypeSurrogateCodec<TField, TSurrogate, TConverter>>());
        services.AddSingleton<ClosedSurrogateCopier<TField, TSurrogate, TConverter>>();
        services.AddSingleton<IDeepCopier<TField>>(static sp => sp.GetRequiredService<ClosedSurrogateCopier<TField, TSurrogate, TConverter>>());
        services.AddSingleton<IActivator<TField>, ClosedStructActivator<TField>>();
        AddNullableValue<TField>(services);
    }
}
