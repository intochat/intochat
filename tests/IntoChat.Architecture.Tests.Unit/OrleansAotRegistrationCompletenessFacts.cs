using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using IntoChat.Host.Orleans;
using IntoChat.Runtime.Orleans;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Serialization.Activators;
using Orleans.Serialization.Cloning;
using Orleans.Serialization.Codecs;

namespace IntoChat.Architecture.Tests.Unit;

/// <summary>
/// Architecture ratchet preventing Native AOT runtime <c>CallSiteFactory.VerifyOpenGenericAotCompatibility</c>
/// exceptions when Orleans resolves value-type or enum codecs/copiers/activators for neuron, grain, and
/// <c>[GenerateSerializer]</c> state contracts.
/// </summary>
public sealed class OrleansAotRegistrationCompletenessFacts
{
    [Fact]
    public void EveryValueTypeAndEnumInGrainAndSerializerContractsIsPreRegisteredForNativeAot()
    {
        var services = new ServiceCollection();
        services.AddIntoChatDigitalBrainRuntime();
        RegisterPerAssemblyOrleansAotCodecs(services);

        var registeredCodecs = new HashSet<Type>();
        var registeredCopiers = new HashSet<Type>();
        var registeredActivators = new HashSet<Type>();

        foreach (var descriptor in services)
        {
            if (!descriptor.ServiceType.IsGenericType)
            {
                continue;
            }

            var def = descriptor.ServiceType.GetGenericTypeDefinition();
            var arg = descriptor.ServiceType.GetGenericArguments()[0];
            if (def == typeof(IFieldCodec<>))
            {
                registeredCodecs.Add(arg);
            }
            else if (def == typeof(IDeepCopier<>))
            {
                registeredCopiers.Add(arg);
            }
            else if (def == typeof(IActivator<>))
            {
                registeredActivators.Add(arg);
            }
        }

        var requiredValueTypes = new HashSet<Type>();

        foreach (var type in ProductionArchitecture.Types)
        {
            if (type.IsGenericTypeDefinition)
            {
                continue;
            }

            // 1. Direct Orleans grain interfaces (IGrain / IGrainWithStringKey / etc.)
            if (type.IsInterface && typeof(IGrain).IsAssignableFrom(type))
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    CollectMethodValueTypes(method, requiredValueTypes);
                }
            }

            // 2. [GenerateSerializer] records/classes/structs and [Neuron] state records
            if (type.IsDefined(typeof(GenerateSerializerAttribute), inherit: false))
            {
                if (type.IsValueType && !IsCompilerOrOrleansSurrogate(type))
                {
                    AddRequiredValueType(type, requiredValueTypes);
                }

                foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (prop.IsDefined(typeof(IdAttribute), inherit: false))
                    {
                        CollectNestedValueTypes(prop.PropertyType, requiredValueTypes);
                    }
                }

                foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (field.IsDefined(typeof(IdAttribute), inherit: false))
                    {
                        CollectNestedValueTypes(field.FieldType, requiredValueTypes);
                    }
                }
            }

            // 3. Public enums and value types declared in Contracts/Boot/Custody surfaces returned by [Neuron] contracts
            if (type.IsClass && !type.IsAbstract && type.IsDefined(typeof(NeuronAttribute), inherit: false))
            {
                foreach (var face in type.GetInterfaces())
                {
                    if (face.Assembly == typeof(object).Assembly)
                    {
                        continue;
                    }

                    foreach (var method in face.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    {
                        if (UnwrapAsyncReturn(method.ReturnType) is { IsEnum: true } enumReturn)
                        {
                            AddRequiredValueType(enumReturn, requiredValueTypes);
                        }
                    }
                }
            }
        }

        // Explicitly require core Sovereign boot, custody, and mesh primitives.
        AddRequiredValueType(typeof(IntoChat.Host.Boot.SovereignBootMode), requiredValueTypes);
        AddRequiredValueType(typeof(IntoChat.Host.Custody.MasterKeyCustodyKind), requiredValueTypes);
        AddRequiredValueType(typeof(IntoChat.Capabilities.Mesh.CapabilityGrantFailure), requiredValueTypes);
        AddRequiredValueType(typeof(IntoChat.Capabilities.Mesh.ShardCid), requiredValueTypes);
        AddRequiredValueType(typeof(IntoChat.Capabilities.Mesh.CapabilityGrantDecision), requiredValueTypes);

        var missing = new List<string>();
        foreach (var vt in requiredValueTypes.OrderBy(static t => t.FullName, StringComparer.Ordinal))
        {
            var innerType = Nullable.GetUnderlyingType(vt) ?? vt;
            if (innerType.Namespace?.StartsWith("System", StringComparison.Ordinal) == true
                || innerType.Namespace?.StartsWith("DigitalBrain", StringComparison.Ordinal) == true)
            {
                continue;
            }

            if (vt.IsGenericType && vt.GetGenericTypeDefinition() == typeof(ValueTuple<,>))
            {
                continue;
            }

            var hasCodec = registeredCodecs.Contains(vt);
            var hasCopier = registeredCopiers.Contains(vt);
            var hasActivator = registeredActivators.Contains(vt);
            if (!hasCodec || !hasCopier || !hasActivator)
            {
                var targetFile = vt.Namespace?.StartsWith("DigitalBrain", StringComparison.Ordinal) == true
                    ? "OrleansRuntimeAot.cs"
                    : "OrleansAotResponses.cs";
                var helper = vt.IsEnum
                    ? $"AddEnum<{FormatCSharpType(vt)}>(services);"
                    : Nullable.GetUnderlyingType(vt) is { } inner
                        ? $"AddNullableValue<{FormatCSharpType(inner)}>(services);"
                        : $"AddValue<{FormatCSharpType(vt)}>(services);";
                missing.Add($"{FormatCSharpType(vt)} missing in {targetFile} (codec={hasCodec}, copier={hasCopier}, activator={hasActivator}) -> paste: {helper}");
            }
        }

        Assert.True(
            missing.Count == 0,
            "Unregistered value-type or enum for Orleans Native AOT serialization:\n" + string.Join('\n', missing));
    }

    private static void RegisterPerAssemblyOrleansAotCodecs(IServiceCollection services)
    {
        foreach (var assembly in ProductionArchitecture.Assemblies)
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.OfType<Type>().ToArray();
            }

            foreach (var type in types)
            {
                if (!type.IsClass || !type.IsAbstract || !type.IsSealed)
                {
                    continue;
                }

                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (!method.Name.StartsWith("Add", StringComparison.Ordinal)
                        || !method.Name.EndsWith("OrleansAotCodecs", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var parameters = method.GetParameters();
                    if (parameters.Length == 1 && parameters[0].ParameterType == typeof(IServiceCollection))
                    {
                        _ = method.Invoke(null, [services]);
                    }
                }
            }
        }
    }

    private static void CollectMethodValueTypes(MethodInfo method, HashSet<Type> into)
    {
        if (UnwrapAsyncReturn(method.ReturnType) is { } ret)
        {
            CollectNestedValueTypes(ret, into);
        }

        foreach (var param in method.GetParameters())
        {
            if (param.ParameterType != typeof(CancellationToken))
            {
                CollectNestedValueTypes(param.ParameterType, into);
            }
        }
    }

    private static Type? UnwrapAsyncReturn(Type returnType)
    {
        if (returnType == typeof(void) || returnType == typeof(Task) || returnType == typeof(ValueTask))
        {
            return null;
        }

        if (returnType.IsGenericType)
        {
            var def = returnType.GetGenericTypeDefinition();
            if (def == typeof(Task<>) || def == typeof(ValueTask<>) || def == typeof(IAsyncEnumerable<>))
            {
                return returnType.GetGenericArguments()[0];
            }
        }

        return returnType;
    }

    private static void CollectNestedValueTypes(Type type, HashSet<Type> into)
    {
        if (type.IsByRef)
        {
            type = type.GetElementType()!;
        }

        if (type.IsArray)
        {
            CollectNestedValueTypes(type.GetElementType()!, into);
            return;
        }

        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            AddRequiredValueType(underlying, into);
            AddRequiredValueType(type, into);
            return;
        }

        if (type.IsGenericType)
        {
            foreach (var arg in type.GetGenericArguments())
            {
                CollectNestedValueTypes(arg, into);
            }

            return;
        }

        if (type.IsValueType && type != typeof(CancellationToken) && !IsPrimitiveIntrinsicWithoutCustomRegistration(type))
        {
            AddRequiredValueType(type, into);
        }
    }

    private static void AddRequiredValueType(Type type, HashSet<Type> into)
    {
        if (!type.IsVisible && type.Assembly != typeof(IntoChat.Runtime.Orleans.OrleansAotResponses).Assembly)
        {
            return;
        }

        into.Add(type);
        if (Nullable.GetUnderlyingType(type) is null && !type.IsGenericType)
        {
            into.Add(typeof(Nullable<>).MakeGenericType(type));
        }
    }

    private static bool IsPrimitiveIntrinsicWithoutCustomRegistration(Type type)
        => type == typeof(nint) || type == typeof(nuint) || type == typeof(char)
            || type == typeof(short) || type == typeof(ushort) || type == typeof(sbyte)
            || type == typeof(uint) || type == typeof(ulong)
            || type == typeof(DateOnly) || type == typeof(TimeOnly) || type == typeof(DateTime);

    private static bool IsCompilerOrOrleansSurrogate(Type type)
        => type.Name.EndsWith("Surrogate", StringComparison.Ordinal);

    [return: NotNull]
    private static string FormatCSharpType(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            return FormatCSharpType(inner) + "?";
        }

        return (type.FullName ?? type.Name).Replace('+', '.');
    }
}
