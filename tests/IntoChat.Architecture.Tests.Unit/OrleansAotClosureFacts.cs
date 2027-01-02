using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using IntoChat.Generated;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Orleans.Hosting;
using Orleans.Runtime;
using Orleans.Serialization;
using Orleans.Serialization.Activators;
using Orleans.Serialization.Cloning;
using Orleans.Serialization.Codecs;
using Orleans.Serialization.Configuration;
using Orleans.Serialization.Invocation;
using Orleans.Serialization.Serializers;

namespace IntoChat.Architecture.Tests.Unit;

/// <summary>
/// The published Native AOT kernel has no code for a generic that Orleans closes over a value type at run time,
/// unless <c>OrleansAotClosureGenerator</c> lists it. These facts ask Orleans itself which ones it closes.
/// </summary>
public sealed class OrleansAotClosureFacts
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly Type[] DependencyInjected =
    [
        typeof(IFieldCodec<>), typeof(IBaseCodec<>), typeof(IValueSerializer<>), typeof(IActivator<>),
        typeof(IDeepCopier<>), typeof(IBaseCopier<>),
    ];

    // Serializable types hold or extend these two, which lack [GenerateSerializer]. Orleans refuses them with a JIT too.
    private static readonly string[] WithoutCodecOnAnyRuntime =
    [
        "IntoChat.Sdk.Identity.Keys.BrainPublicKeys", "IntoChat.Sdk.Connectors.Connections.ConnectionState",
    ];

    private static readonly Assembly[] KernelAssemblies = ReadKernelAssemblies();
    private static readonly HashSet<string> Kept = [.. OrleansAotClosures.Implementations().Select(SharedCodeName)];
    private static readonly HashSet<Type> Registered = ReadRegisteredServices();

    [Fact]
    public void EveryValueTypedGrainResultIsCovered()
    {
        var results = ValueTypedGrainResults();
        Assert.Contains(typeof(bool), results);

        var missing = results.Where(static result => !IsCovered(result)).Select(static result => result.ToString()).ToArray();
        Assert.True(missing.Length == 0, "Grain results without native code in the published kernel:\n" + string.Join('\n', missing));
    }

    [Fact]
    public void AValueTypedGrainResultThatIsNotListedIsReported()
        => Assert.False(IsCovered(typeof(NotListed)));

    [Fact]
    public void EveryCodecOrleansBuildsIsCovered()
    {
        using var silo = BuildSilo();
        var provider = silo.Services.GetRequiredService<ICodecProvider>();
        var manifest = silo.Services.GetRequiredService<IOptions<TypeManifestOptions>>().Value;
        var registeredGenerics = RegisteredGenerics(manifest);
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var unserializable = new SortedSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);

        var fields = RegisteredFieldTypes(manifest)
            .Concat(ValueTypedGrainResults().Select(static result => typeof(Response<>).MakeGenericType(result)))
            .Concat(ClosedGenericGrainCalls())
            .Concat(ContractsOfSerializedValues().SelectMany(contract => RegisteredBehind(contract, registeredGenerics)))
            .Distinct();
        foreach (var field in fields)
        {
            try
            {
                Check(provider.TryGetCodec(field), visited, missing);
                Check(provider.TryGetDeepCopier(field), visited, missing);
            }
            catch (Exception ex) when (ex is CodecNotFoundException or KeyNotFoundException)
            {
                if (!WithoutCodecOnAnyRuntime.Any(type => ex.Message.Contains(type, StringComparison.Ordinal)))
                {
                    _ = unserializable.Add($"{field}: {ex.Message}");
                }
            }
        }

        Assert.True(visited.Count > 500, $"Only {visited.Count} codecs were checked.");
        Assert.True(unserializable.Count == 0, string.Join('\n', unserializable));
        Assert.True(missing.Count == 0, "Orleans builds these at run time, but the published kernel has no native code for them:\n" + string.Join('\n', missing));
    }

    private static bool IsCovered(Type result)
        => Kept.Contains(SharedCodeName(PooledResponse("Copier", result)))
            && Kept.Contains(SharedCodeName(PooledResponse("Codec", result)))
            && Kept.Contains(SharedCodeName(PooledResponse("Activator", result)))
            && Registered.Contains(typeof(IDeepCopier<>).MakeGenericType(result))
            && Registered.Contains(typeof(IFieldCodec<>).MakeGenericType(result));

    private static Type PooledResponse(string kind, Type result)
        => typeof(Response).Assembly.GetType($"Orleans.Serialization.Invocation.PooledResponse{kind}`1", throwOnError: true)!.MakeGenericType(result);

    private static HashSet<Type> ValueTypedGrainResults()
    {
        var results = new HashSet<Type>();
        foreach (var method in GrainCalls())
        {
            if (method.ReturnType is { IsGenericType: true } task
                && task.GetGenericArguments() is [{ IsValueType: true, ContainsGenericParameters: false } result])
            {
                _ = results.Add(result);
            }
        }

        return results;
    }

    private static IEnumerable<Type> RegisteredFieldTypes(TypeManifestOptions manifest)
        => RegisteredTypes(manifest).Where(static field => !field.ContainsGenericParameters).Distinct();

    private static HashSet<Type> RegisteredGenerics(TypeManifestOptions manifest)
        => [.. RegisteredTypes(manifest)
            .Where(static field => field.IsGenericType && field.ContainsGenericParameters)
            .Select(static field => field.GetGenericTypeDefinition())];

    private static IEnumerable<Type> RegisteredTypes(TypeManifestOptions manifest)
        => manifest.Serializers.Concat(manifest.Copiers).Concat(manifest.Converters)
            .Where(static type => KernelAssemblies.Contains(type.Assembly))
            .SelectMany(static type => type.GetInterfaces())
            .Where(static face => face.IsGenericType
                && (DependencyInjected.Contains(face.GetGenericTypeDefinition()) || face.GetGenericTypeDefinition() == typeof(IConverter<,>)))
            .Select(static face => face.GetGenericArguments()[0]);

    /// <summary>The closed interfaces that serialized members and grain calls are typed as.</summary>
    private static IEnumerable<Type> ContractsOfSerializedValues()
        => KernelAssemblies.SelectMany(Types)
            .Where(static type => type.GetCustomAttributes().Any(static attribute => attribute is GenerateSerializerAttribute))
            .SelectMany(static type => type.GetFields(AnyInstance).Select(static field => field.FieldType))
            .Concat(GrainCalls().Concat(GenericGrainCalls()).SelectMany(static call => call.GetParameters().Select(static parameter => parameter.ParameterType)
                .Concat(call.ReturnType.GetGenericArguments())))
            .Where(static type => type is { IsInterface: true, IsGenericType: true, ContainsGenericParameters: false })
            .Distinct();

    /// <summary>What Orleans can find in a member typed as an interface, such as a list in an <c>IReadOnlyList</c>.</summary>
    private static IEnumerable<Type> RegisteredBehind(Type contract, HashSet<Type> registeredGenerics)
        => registeredGenerics
            .Where(definition => definition.GetGenericArguments().Length == contract.GetGenericArguments().Length)
            .Select(definition => TryClose(definition, contract.GetGenericArguments()))
            .OfType<Type>()
            .Where(closed => !closed.IsInterface && contract.IsAssignableFrom(closed));

    private static IEnumerable<MethodInfo> GrainCalls()
        => KernelAssemblies.SelectMany(Types)
            .Where(static type => type.IsInterface && typeof(IAddressable).IsAssignableFrom(type))
            .SelectMany(static type => type.GetMethods());

    /// <summary>Calls to generic grain methods, closed as the caller closes them.</summary>
    private static IEnumerable<MethodInfo> GenericGrainCalls()
        => KernelAssemblies.SelectMany(ClosedGenericMethods)
            .Where(static method => method.DeclaringType is { IsInterface: true } contract && typeof(IAddressable).IsAssignableFrom(contract))
            .Distinct();

    /// <summary>The request and the result of each call to a generic grain method, closed as its caller closes it.</summary>
    private static IEnumerable<Type> ClosedGenericGrainCalls()
    {
        var requests = KernelAssemblies.SelectMany(Types)
            .Where(static type => type.IsGenericTypeDefinition && typeof(RequestBase).IsAssignableFrom(type))
            .ToArray();
        foreach (var call in GenericGrainCalls())
        {
            foreach (var request in requests.Where(request => request.GetCustomAttributes<CompoundTypeAliasAttribute>().Any(alias => alias.Components.Contains(call.DeclaringType))
                && request.GetGenericArguments().Length == call.GetGenericArguments().Length))
            {
                if (TryClose(request, call.GetGenericArguments()) is { } closed)
                {
                    yield return closed;
                }
            }

            if (call.ReturnType is { IsGenericType: true } task)
            {
                yield return typeof(Response<>).MakeGenericType(task.GetGenericArguments());
            }
        }
    }

    private static Type? TryClose(Type request, Type[] arguments)
    {
        try
        {
            return request.MakeGenericType(arguments);
        }
        catch (ArgumentException)
        {
            // The request of another method on the same interface, with a constraint these arguments do not meet.
            return null;
        }
    }

    private static List<MethodInfo> ClosedGenericMethods(Assembly assembly)
    {
        var methods = new List<MethodInfo>();
        using var image = new PEReader(File.OpenRead(assembly.Location));
        for (var row = 1; row <= image.GetMetadataReader().GetTableRowCount(TableIndex.MethodSpec); row++)
        {
            try
            {
                if (assembly.ManifestModule.ResolveMethod(((int)TableIndex.MethodSpec << 24) | row) is MethodInfo { ContainsGenericParameters: false } method)
                {
                    methods.Add(method);
                }
            }
            catch (Exception ex) when (ex is BadImageFormatException or ArgumentException)
            {
                // The call passes on a type parameter of the type or method around it, so it is not closed.
            }
        }

        return methods;
    }

    /// <summary>Visits a codec that Orleans built, and the codecs it holds.</summary>
    private static void Check(object? codec, HashSet<object> visited, SortedSet<string> missing)
    {
        if (codec is null || !visited.Add(codec))
        {
            return;
        }

        if (codec.GetType().IsGenericType && !IsClosedByTheCompiler(codec.GetType()) && !Kept.Contains(SharedCodeName(codec.GetType())))
        {
            _ = missing.Add(codec.GetType().ToString());
        }

        for (var type = codec.GetType(); type is not null && type != typeof(object); type = type.BaseType!)
        {
            foreach (var field in type.GetFields(AnyInstance))
            {
                if (field.FieldType.IsGenericType && DependencyInjected.Contains(field.FieldType.GetGenericTypeDefinition())
                    && field.FieldType.GetGenericArguments()[0].IsValueType && !Registered.Contains(field.FieldType))
                {
                    _ = missing.Add(field.FieldType.ToString());
                }

                if (field.GetValue(codec) is { } held && held.GetType().GetInterfaces().Any(static face =>
                    face == typeof(IFieldCodec) || face == typeof(IDeepCopier) || (face.IsGenericType && DependencyInjected.Contains(face.GetGenericTypeDefinition()))))
                {
                    Check(held, visited, missing);
                }
            }
        }
    }

    /// <summary><c>CodecProvider</c> creates these with <c>new</c> in a method over the same type argument.</summary>
    private static bool IsClosedByTheCompiler(Type type)
        => type.GetGenericTypeDefinition() is var definition
            && (definition == typeof(ShallowCopier<>) || definition.Name is "UntypedCodecWrapper`1" or "UntypedCopierWrapper`1" or "AbstractTypeSerializerWrapper`1");

    /// <summary>The services of a silo. It is never started.</summary>
    private static IHost BuildSilo()
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(settings: null);
        _ = builder.UseOrleans(static silo => silo.UseLocalhostClustering().Services.AddSerializer(static serializer =>
        {
            foreach (var assembly in KernelAssemblies)
            {
                _ = serializer.AddAssembly(assembly);
            }
        }));
        return builder.Build();
    }

    private static HashSet<Type> ReadRegisteredServices()
    {
        var services = new ServiceCollection();
        OrleansAotClosures.AddServices(services);
        return [.. services.Select(static service => service.ServiceType)];
    }

    /// <summary>What the kernel links, which is what its AOT build compiles.</summary>
    private static Assembly[] ReadKernelAssemblies()
    {
        var found = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        var pending = new Queue<Assembly>([typeof(IntoChat.Kernel.RuntimeModules).Assembly]);
        while (pending.TryDequeue(out var assembly))
        {
            if (found.TryAdd(assembly.GetName().Name!, assembly))
            {
                foreach (var reference in assembly.GetReferencedAssemblies().Where(static reference => IsOurs(reference.Name!)))
                {
                    pending.Enqueue(Assembly.Load(reference));
                }
            }
        }

        return [.. found.Values];
    }

    private static bool IsOurs(string assembly)
        => assembly != "Orleans.TestingHost" && assembly != "IntoChat.Testing"
            && (assembly.StartsWith("Orleans.", StringComparison.Ordinal) || assembly.StartsWith("IntoChat", StringComparison.Ordinal)
                || assembly.StartsWith("DigitalBrain", StringComparison.Ordinal) || assembly.Contains(".Software.", StringComparison.Ordinal));

    private static Type[] Types(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return [.. ex.Types.OfType<Type>()];
        }
    }

    /// <summary>Two closed forms that differ only in reference types run the same native code.</summary>
    private static string SharedCodeName(Type type)
        => type.IsGenericType
            ? type.GetGenericTypeDefinition().FullName + "<" + string.Join(',', type.GetGenericArguments().Select(static argument => argument.IsValueType ? SharedCodeName(argument) : "class")) + ">"
            : type.FullName!;

    private readonly record struct NotListed;
}
