using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Host.Orleans;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Kernel;
using IntoChat.Sdk.Sandbox;
using IntoChat.Neurons;
using IntoChat.Runtime.Hosting;
using IntoChat.Sdk.Orleans.Serialization;
using IntoChat.Runtime.Relay;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Testing;

public sealed class RingZeroTestSoftware : ISoftware
{
    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("test", "ring-zero"), "1.0.0");
}

public sealed class EmptyBrainObserver : IBrainObserver
{
    public static EmptyBrainObserver Instance { get; } = new();

    public async IAsyncEnumerable<BrainInstance> Instances<T>([EnumeratorCancellation] CancellationToken ct = default) where T : class
    {
        await Task.CompletedTask;
        yield break;
    }

    public Task<JsonElement?> State(NeuronId id, CancellationToken ct = default) => Task.FromResult<JsonElement?>(null);

    public async IAsyncEnumerable<BrainInstance> Instances(string? type = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        yield break;
    }

    public Task<BrainType[]> Types(CancellationToken ct = default) => Task.FromResult(Array.Empty<BrainType>());
    public Task<string[]> Brains(CancellationToken ct = default) => Task.FromResult(Array.Empty<string>());
    public Task<ObservedWire[]> Wires(CancellationToken ct = default) => Task.FromResult(Array.Empty<ObservedWire>());

    public async IAsyncEnumerable<SignalDelivery> Deliveries([EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        yield break;
    }
}

public sealed class RingZeroTestHarness : IAsyncDisposable, IBrainObserver
{
    private readonly ServiceProvider _ownedProvider;
    private readonly IServiceProvider _services;
    private readonly SoftwareTestHarness<RingZeroTestSoftware>? _softwareHarness;

    private RingZeroTestHarness(IServiceProvider? extraServices, BrainId defaultBrain, DateTimeOffset? start)
    {
        DefaultBrain = defaultBrain;
        Clock = start is { } s ? new FakeTimeProvider(s) : new FakeTimeProvider();
        Edge = new CallerAuthority(TestCallerAmbient.Instance);
        _softwareHarness = SoftwareTestHarness<RingZeroTestSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain.Value).GetAwaiter().GetResult();

        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddSingleton<TimeProvider>(Clock);
        sc.AddSingleton(Clock);
        sc.AddSingleton<ICallerAmbient>(TestCallerAmbient.Instance);
        sc.AddSingleton<ICallerCarrier>(TestCallerAmbient.Instance);
        sc.AddSingleton(Edge);
        sc.AddSingleton<INeuronProxies>(_ => new OrleansNeuronProxies(_services!));
        _ownedProvider = sc.BuildServiceProvider();
        _services = extraServices is null ? _ownedProvider : new CompositeProvider(extraServices, _ownedProvider);
    }

    public BrainId DefaultBrain { get; }
    public FakeTimeProvider Clock { get; }
    public ICallerAmbient Callers => TestCallerAmbient.Instance;
    public CallerAuthority Edge { get; }
    public IServiceProvider Services => _services;
    public INeuronProxies Proxies => _ownedProvider.GetRequiredService<INeuronProxies>();

    public static RingZeroTestHarness Create(IServiceProvider? services = null, BrainId? defaultBrain = null, DateTimeOffset? start = null)
        => new(services, defaultBrain ?? new BrainId("owner"), start);

    public T Get<T>(NeuronId id) where T : class => SiloNeurons.Get<T>(_services, id);
    public T Get<T>(string key) where T : class => SiloNeurons.Get<T>(_services, key);
    public T Get<T>() where T : class => SiloNeurons.Get<T>(_services, $"{DefaultBrain.Value}/main");

    public void SeedStoredState(NeuronId id, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        _ = id;
    }

    public Task<JsonElement?> InvokeLocalAsync(NeuronId target, RuntimeInvocation call, CancellationToken ct = default)
        => ContractBridgeRuntimeInvoker.InvokeLocalAsync(_services, target, call, ct);

    public Task PostLocalAsync(NeuronId target, RuntimeInvocation call)
        => ContractBridgeRuntimeInvoker.InvokeLocalAsync(_services, target, call, CancellationToken.None);

    public static CallerAuthority DefaultEdge { get; } = new(TestCallerAmbient.Instance);
    public RingZeroTestHarness Register<T>() where T : class => this;
    public RingZeroTestHarness Register(Type _) => this;
    public RingZeroTestHarness Register(System.Reflection.Assembly _) => this;
    public Task Idle() => Task.CompletedTask;

    IAsyncEnumerable<BrainInstance> IBrainObserver.Instances<T>(CancellationToken ct) => EmptyBrainObserver.Instance.Instances<T>(ct);
    IAsyncEnumerable<BrainInstance> IBrainObserver.Instances(string? type, CancellationToken ct) => EmptyBrainObserver.Instance.Instances(type, ct);
    Task<JsonElement?> IBrainObserver.State(NeuronId id, CancellationToken ct) => EmptyBrainObserver.Instance.State(id, ct);
    Task<BrainType[]> IBrainObserver.Types(CancellationToken ct) => EmptyBrainObserver.Instance.Types(ct);
    Task<string[]> IBrainObserver.Brains(CancellationToken ct) => EmptyBrainObserver.Instance.Brains(ct);
    Task<ObservedWire[]> IBrainObserver.Wires(CancellationToken ct) => EmptyBrainObserver.Instance.Wires(ct);
    IAsyncEnumerable<SignalDelivery> IBrainObserver.Deliveries(CancellationToken ct) => EmptyBrainObserver.Instance.Deliveries(ct);

    public async ValueTask DisposeAsync()
    {
        if (_softwareHarness is not null)
        {
            await _softwareHarness.DisposeAsync().ConfigureAwait(false);
        }

        await _ownedProvider.DisposeAsync().ConfigureAwait(false);
    }

    private sealed class CompositeProvider(IServiceProvider primary, IServiceProvider fallback) : IServiceProvider
    {
        public object? GetService(Type serviceType) => primary.GetService(serviceType) ?? fallback.GetService(serviceType);
    }
}
