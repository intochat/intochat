using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Serialization;
using IntoChat.Host.Kernel;
using IntoChat.Invocation;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Runtime;

public sealed class OsNeuronTypeCatalog : INeuronTypeCatalog, IHostNeuronTypeResolver
{
    private readonly ConcurrentDictionary<string, Type> _neuronClasses = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Type> _signalTypes = new(StringComparer.Ordinal);
    private bool _scannedAppDomain;

    public OsNeuronTypeCatalog(CompiledTypes? compiledTypes = null)
    {
        ScanAssembly(typeof(OsNeuronTypeCatalog).Assembly);
        ScanAssembly(typeof(HostAmbientContext).Assembly);
        ScanAssembly(typeof(Neuron).Assembly);
        if (compiledTypes is not null)
        {
            RegisterAssemblies(compiledTypes.Assemblies);
        }
    }

    public void RegisterAssemblies(IEnumerable<Assembly> assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        foreach (var assembly in assemblies)
        {
            ScanAssembly(assembly);
        }
    }

    public void RegisterNeuron(string neuronType, Type clrType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronType);
        ArgumentNullException.ThrowIfNull(clrType);
        _neuronClasses[neuronType] = clrType;
    }

    public Type? ResolveClass(string neuronType)
    {
        if (string.IsNullOrWhiteSpace(neuronType)) { return null; }
        if (_neuronClasses.TryGetValue(neuronType, out var found)) { return found; }
        EnsureAppDomainScanned();
        return _neuronClasses.TryGetValue(neuronType, out found) ? found : null;
    }

    public IReadOnlyDictionary<string, Type> GetNeuronClasses()
    {
        EnsureAppDomainScanned();
        return _neuronClasses;
    }

    public IReadOnlyCollection<Type> GetSignalTypes()
    {
        EnsureAppDomainScanned();
        return [.. _signalTypes.Values];
    }

    public void PopulateJsonRegistry(OrleansJsonRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _ = registry
            .AddResolver(OsRuntimeBridgeJsonContext.Default)
            .RegisterSignal<OsNeuronRpcInvokeSignal>()
            .RegisterSignal<OsNeuronRpcReplySignal>()
            .RegisterSignal<OsNeuronReminderSignal>();

        if (RuntimeProtocol.Json.TypeInfoResolver is { } protocolResolver)
        {
            _ = registry.AddResolver(protocolResolver);
        }

        foreach (var signalType in GetSignalTypes())
        {
            RegisterSignalDynamic(registry, signalType);
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Neuron implementation constructors are preserved by AotPreservationGenerator.")]
    public INeuron CreateHostedNeuron(IServiceProvider services, NeuronId id, Type clrType)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(clrType);

        var instance = InstantiateNeuron(services, clrType);
        var proxies = services.GetRequiredService<INeuronProxies>();
        var fallbackStore = services.GetRequiredService<InMemoryNeuronStateStore>();
        var grainFactory = services.GetService<IGrainFactory>();
        var signalStream = services.GetService<ISignalStream>();
        var dispatcher = services.GetRequiredService<INeuronTurnDispatcher>();
        Neuron.TurnDispatcher ??= dispatcher;

        var context = new OrleansHostNeuronContext(id, services, proxies, this, fallbackStore, grainFactory, signalStream);
        OsNeuronTurnDispatcher.RegisterContext(instance, context);
        NeuronAttachment.Attach(instance, context);
        return new OsHostedNeuron(instance, dispatcher);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron implementation constructors are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Neuron implementation constructors are preserved by AotPreservationGenerator.")]
    private static Neuron InstantiateNeuron(IServiceProvider services, Type clrType)
    {
        var ctors = clrType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .OrderByDescending(static c => c.IsDefined(typeof(ActivatorUtilitiesConstructorAttribute), inherit: false))
            .ThenByDescending(static c => c.GetParameters().Length)
            .ToArray();

        foreach (var ctor in ctors)
        {
            var parameters = ctor.GetParameters();
            var args = new object?[parameters.Length];
            var ok = true;
            for (var i = 0; i < parameters.Length; i++)
            {
                var p = parameters[i];
                var resolved = p.ParameterType == typeof(IServiceProvider) ? services : services.GetService(p.ParameterType);
                if (resolved is not null)
                {
                    args[i] = resolved;
                }
                else if (p.HasDefaultValue)
                {
                    args[i] = p.DefaultValue;
                }
                else
                {
                    ok = false;
                    break;
                }
            }

            if (ok)
            {
                return (Neuron)ctor.Invoke(args);
            }
        }

        return (Neuron)ActivatorUtilities.CreateInstance(services, clrType);
    }

    private void EnsureAppDomainScanned()
    {
        if (_scannedAppDomain) { return; }
        _scannedAppDomain = true;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic) { continue; }
            ScanAssembly(assembly);
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Neuron and signal types are preserved by AotPreservationGenerator.")]
    private void ScanAssembly(Assembly assembly)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = [.. ex.Types.Where(static t => t is not null)!]; }
        catch { return; }

        for (var i = 0; i < types.Length; i++)
        {
            var type = types[i];
            if (type.IsAbstract || !type.IsClass) { continue; }

            if (typeof(Neuron).IsAssignableFrom(type)
                && type.GetCustomAttribute<NeuronAttribute>(inherit: false) is { Type.Length: > 0 } neuronAttr)
            {
                _ = _neuronClasses.TryAdd(neuronAttr.Type, type);
            }
            else if (typeof(Signal).IsAssignableFrom(type)
                && type != typeof(Signal)
                && type.IsDefined(typeof(SignalAttribute), inherit: false))
            {
                _ = _signalTypes.TryAdd(type.FullName ?? type.Name, type);
            }
        }
    }

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "TSignal is always a reference type inheriting Signal (canonical __Canon in NativeAOT).")]
    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "OrleansJsonRegistry.RegisterSignal<T> is preserved.")]
    private static void RegisterSignalDynamic(OrleansJsonRegistry registry, Type signalType)
    {
        var method = typeof(OrleansJsonRegistry).GetMethod(nameof(OrleansJsonRegistry.RegisterSignal));
        _ = method?.MakeGenericMethod(signalType).Invoke(registry, null);
    }
}
