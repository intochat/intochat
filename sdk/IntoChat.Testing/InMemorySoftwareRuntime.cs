using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Engine;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Testing;

public sealed class TestNeuronStateStore : INeuronStateStore
{
    private readonly ConcurrentDictionary<NeuronId, string> _states = new();

    public string? Read(NeuronId id) => _states.TryGetValue(id, out var json) ? json : null;

    public void Write(NeuronId id, string json) => _states[id] = json;

    public void Clear(NeuronId id) => _states.TryRemove(id, out _);
}

public sealed class TestNeuronTypeCatalog : INeuronTypeCatalog
{
    private readonly ConcurrentDictionary<string, Type> _neuronClasses = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Type> _signalTypes = new(StringComparer.Ordinal);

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
        => !string.IsNullOrWhiteSpace(neuronType) && _neuronClasses.TryGetValue(neuronType, out var found) ? found : null;

    public IReadOnlyDictionary<string, Type> GetNeuronClasses() => _neuronClasses;

    public IReadOnlyCollection<Type> GetSignalTypes() => [.. _signalTypes.Values];

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Test catalog scans test and software assemblies.")]
    private void ScanAssembly(Assembly assembly)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = [.. ex.Types.Where(static t => t is not null)!]; }

        foreach (var type in types)
        {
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
}

public sealed class InMemorySoftwareRuntime : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    private InMemorySoftwareRuntime(
        ServiceProvider services,
        InMemoryNeuronRuntime runtime,
        TestNeuronTypeCatalog catalog,
        TestNeuronStateStore stateStore,
        IInvocationSink sink)
    {
        _services = services;
        Runtime = runtime;
        Catalog = catalog;
        StateStore = stateStore;
        Sink = sink;
    }

    public IServiceProvider Services => _services;
    public InMemoryNeuronRuntime Runtime { get; }
    public INeuronTypeCatalog Catalog { get; }
    public INeuronStateStore StateStore { get; }
    public IInvocationSink Sink { get; }

    public static InMemorySoftwareRuntime Build<TSoftware>(
        RecordingSignalStream signalStream,
        FakeCallerContext callerContext,
        FakeSecretStore secretStore,
        Action<IServiceCollection>? configureFakes = null)
        where TSoftware : ISoftware
    {
        var catalog = new TestNeuronTypeCatalog();
        var stateStore = new TestNeuronStateStore();
        var runtime = new InMemoryNeuronRuntime();
        var descriptor = TSoftware.Descriptor;

        foreach (var neuronType in descriptor.NeuronTypes)
        {
            var attr = neuronType.GetCustomAttribute<NeuronAttribute>(inherit: false);
            catalog.RegisterNeuron(attr?.Type ?? neuronType.Name, neuronType);
        }

        foreach (var screen in descriptor.Screens)
        {
            catalog.RegisterNeuron(screen.NeuronType, screen.ScreenType);
        }

        if (descriptor.NeuronTypes.Count == 0 && descriptor.Screens.Count == 0)
        {
            catalog.RegisterAssemblies([typeof(TSoftware).Assembly]);
        }

        var services = new ServiceCollection();
        _ = services.AddLogging()
            .AddSingleton<INeuronTypeCatalog>(catalog)
            .AddSingleton<INeuronStateStore>(stateStore)
            .AddSingleton<INeuronProxyBridge>(DefaultNeuronProxyBridge.Instance)
            .AddSingleton<ISignalStream>(signalStream)
            .AddSingleton<ICallerAmbient>(TestCallerScope.Instance)
            .AddSingleton(callerContext)
            .AddSingleton(secretStore)
            .AddSingleton(runtime)
            .AddSingleton<IInvocationSink>(sp => new NoOpInvocationSink());

        if (descriptor.ConfigureServicesAction is { } configure)
        {
            configure(services, new ConfigurationBuilder().Build());
        }

        configureFakes?.Invoke(services);
        var provider = services.BuildServiceProvider();
        return new InMemorySoftwareRuntime(provider, runtime, catalog, stateStore, provider.GetRequiredService<IInvocationSink>());
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private sealed class NoOpInvocationSink : IInvocationSink
    {
        public Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
            => throw new NotSupportedException($"No invocation handler registered for '{target}' ({call.Contract}.{call.Method}).");

        public Task Post(NeuronId target, RuntimeInvocation call)
            => throw new NotSupportedException($"No invocation handler registered for '{target}' ({call.Contract}.{call.Method}).");

        public async IAsyncEnumerable<JsonElement> Stream(
            NeuronId target,
            RuntimeInvocation call,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            throw new NotSupportedException($"No stream handler registered for '{target}' ({call.Contract}.{call.Method}).");
#pragma warning disable CS0162
            yield break;
#pragma warning restore CS0162
        }
    }
}
