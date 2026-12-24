using System.Collections.Concurrent;
using System.Reflection;
using DigitalBrain.Engine;
using DigitalBrain.Testing;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Neurons;
using IntoChat.Host.Orleans;
using IntoChat.Host.Runtime;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Testing;

public sealed partial class TestHost : IAsyncDisposable, IBrainObserver
{
    private readonly ServiceCollection _serviceCollection = new();
    private readonly ConcurrentDictionary<BrainId, TestHostBrain> _brains = new();
    private readonly ConcurrentDictionary<NeuronId, byte> _trackedNeurons = new();
    private readonly List<Assembly> _pendingAssemblies = [];
    private readonly List<(string NeuronType, Type ClrType)> _pendingNeurons = [];
    private readonly List<SoftwareDescriptor> _mountedSoftware = [];
    private readonly ConcurrentQueue<Exception> _failures = new();
    private ServiceProvider? _ownedProvider;
    private IServiceProvider? _effectiveServices;
    private readonly JournalingSignalStream _journaledSignals;
    private TestBrainHost? _brainHost;
    private TestHostBrain? _defaultBrain;

    private TestHost(TestHostOptions options)
    {
        Options = options;
        Clock = options.Start is { } start ? new FakeTimeProvider(start) : new FakeTimeProvider();
        Signals = new InMemorySignalStream();
        _journaledSignals = new JournalingSignalStream(Signals, RecordJournalImpulse);
        Edge = new CallerAuthority(TestCallerAmbient.Instance);
        _ = _serviceCollection.AddLogging()
            .AddSingleton<TimeProvider>(Clock)
            .AddSingleton(Clock)
            .AddSingleton<ICallerAmbient>(TestCallerAmbient.Instance)
            .AddSingleton<ICallerCarrier>(TestCallerAmbient.Instance)
            .AddSingleton(Edge)
            .AddSingleton<ISignalStream>(_journaledSignals)
            .AddSingleton(Signals)
            .AddSingleton<Func<BrainId, IBrain>>(ForBrain)
            .AddSingleton<DefaultBrainTopologyInitializer>()
            .AddNeuronProxies();
        _serviceCollection.Replace(ServiceDescriptor.Singleton(_ =>
        {
            var assemblies = _pendingAssemblies
                .Concat(_pendingNeurons.Select(static n => n.ClrType.Assembly))
                .Append(typeof(TestHost).Assembly)
                .Distinct()
                .ToArray();
            return new IntoChat.Units.SynapseCatalogSource(IntoChat.Units.SynapseCatalog.Scan(assemblies));
        }));
        _serviceCollection.Replace(ServiceDescriptor.Singleton<IntoChat.Units.ISynapseCatalogSource>(static sp => sp.GetRequiredService<IntoChat.Units.SynapseCatalogSource>()));
        _serviceCollection.Replace(ServiceDescriptor.Singleton<IOrleansNeuronInvoker>(sp =>
                new TrackingOrleansNeuronInvoker(
                    new LocalDigitalBrainNeuronInvoker(
                        Services,
                        sp.GetRequiredService<OsNeuronTypeCatalog>(),
                        sp.GetRequiredService<InMemoryNeuronRuntime>(),
                        _journaledSignals),
                    _trackedNeurons)));
    }

    public TestHostOptions Options { get; }
    public FakeTimeProvider Clock { get; }
    public InMemorySignalStream Signals { get; }
    public ICallerAmbient Callers { get; } = TestCallerAmbient.Instance;
    public CallerAuthority Edge { get; }
    public ServiceProvider OwnedServices { get { _ = EnsureProvider(); return _ownedProvider!; } }
    public IServiceProvider Services => EnsureProvider();
    public INeuronProxies Proxies => OwnedServices.GetRequiredService<INeuronProxies>();
    public InMemoryNeuronRuntime Runtime => OwnedServices.GetRequiredService<InMemoryNeuronRuntime>();
    public InMemoryNeuronStateStore StateStore => OwnedServices.GetRequiredService<InMemoryNeuronStateStore>();
    public OsNeuronTypeCatalog Catalog => OwnedServices.GetRequiredService<OsNeuronTypeCatalog>();
    public TestBrainHost BrainHost => _brainHost ??= TestBrainHost.Create(Options.DefaultBrain.Value, neuronRuntime: Runtime, signalStream: _journaledSignals);
    public Brain EngineBrain => BrainHost.Brain;
    public TestHostBrain Brain
    {
        get
        {
            if (_defaultBrain is not null) { return _defaultBrain; }
            var brain = ForBrain(Options.DefaultBrain);
            brain.EnsureWired();
            _defaultBrain = brain;
            return brain;
        }
    }
    public IReadOnlyCollection<Exception> Failures => _failures;

    public static TestHost Local(Action<TestHostOptions>? configure = null)
    {
        var options = new TestHostOptions();
        configure?.Invoke(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.HistoryWindowSignals);
        return new TestHost(options);
    }

    public TestHost WithServices(Action<IServiceCollection> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        if (_ownedProvider is not null) { throw new InvalidOperationException("Cannot configure services after TestOS has been materialized."); }
        configure(_serviceCollection);
        return this;
    }

    public TestHost With<TCapability>(TCapability instance) where TCapability : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        return WithServices(s => s.AddSingleton(instance));
    }

    public TestHost With<TCapability>(string key, TCapability instance) where TCapability : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return With(instance);
    }

    public TestHost WithFakes(Action<FakeSet> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var fakes = new FakeSet();
        configure(fakes);
        return WithFakes(fakes);
    }

    public TestHost WithFakes(FakeSet fakes)
    {
        ArgumentNullException.ThrowIfNull(fakes);
        return WithServices(fakes.Apply);
    }

    public IReadOnlyList<SoftwareDescriptor> InstalledSoftware => _mountedSoftware;

    public TestHost WithSoftware<TSoftware>() where TSoftware : ISoftware
    {
        var descriptor = TSoftware.Descriptor;
        if (_mountedSoftware.Any(d => d.Id == descriptor.Id))
        {
            return this;
        }

        _mountedSoftware.Add(descriptor);
        foreach (var neuronType in descriptor.NeuronTypes)
        {
            _ = Register(neuronType);
        }

        foreach (var screen in descriptor.Screens)
        {
            _ = Register(screen.ScreenType, screen.NeuronType);
        }

        if (descriptor.NeuronTypes.Count == 0 && descriptor.Screens.Count == 0)
        {
            _ = RegisterAssembly(typeof(TSoftware).Assembly);
        }

        foreach (var seed in descriptor.TopologySeeds)
        {
            _ = WithServices(services => services.TryAddEnumerable(ServiceDescriptor.Singleton<IBrainTopologySeed>(seed)));
        }

        if (descriptor.ConfigureServicesAction is { } configure)
        {
            _ = WithServices(services => configure(services, new ConfigurationBuilder().Build()));
        }

        return this;
    }

    public TestHost WithModule<TModule>() where TModule : class
        => RegisterAssembly(typeof(TModule).Assembly);

    public TestHost RegisterModule(Type moduleType)
    {
        ArgumentNullException.ThrowIfNull(moduleType);
        return RegisterAssembly(moduleType.Assembly);
    }

    public TestHost RegisterAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (_ownedProvider is not null)
        {
            Catalog.RegisterAssemblies([assembly]);
        }
        else
        {
            _pendingAssemblies.Add(assembly);
        }

        return this;
    }

    public TestHost Register(Assembly assembly) => RegisterAssembly(assembly);

    public TestHost Register<TNeuron>() where TNeuron : Neuron
        => Register(typeof(TNeuron));

    public TestHost Register(Type neuronType)
    {
        ArgumentNullException.ThrowIfNull(neuronType);
        var attr = neuronType.GetCustomAttribute<NeuronAttribute>(inherit: false);
        var name = attr?.Type ?? neuronType.Name;
        if (_ownedProvider is not null)
        {
            Catalog.RegisterNeuron(name, neuronType);
        }
        else
        {
            _pendingNeurons.Add((name, neuronType));
        }

        return this;
    }

    public TestHostBrain ForBrain(BrainId brain)
    {
        if (_brains.TryGetValue(brain, out var existing))
        {
            return existing;
        }

        var engine = brain == Options.DefaultBrain
            ? BrainHost.Brain
            : new DigitalBrain.Engine.Brain(brain, neuronRuntime: Runtime, signalStream: _journaledSignals);
        var created = new TestHostBrain(this, brain, engine);
        return _brains.GetOrAdd(brain, created);
    }

    public TestHostBrain ForBrain(string brainId) => ForBrain(new BrainId(brainId));

    public T Get<T>() where T : class => Brain.Get<T>();

    public T Get<T>(string key) where T : class => Brain.Get<T>(key);

    public T Get<T>(NeuronId id) where T : class => ForBrain(id.Brain).Get<T>(id);

    public IDisposable As(Caller? caller) => TestCallerAmbient.Instance.Enter(caller);

    public IDisposable AsOwner(string? brain = null)
        => As(TestCallers.Owner(brain ?? Options.DefaultBrain.Value));

    public IDisposable AsGuest(string account = "guest", string? brain = null)
        => As(TestCallers.Guest(account, brain ?? Options.DefaultBrain.Value));

    public ValueTask<IReadOnlyList<Impulse<Signal>>> PropagateAndRecordAsync(Signal signal, CancellationToken ct = default)
        => BrainHost.PropagateAndRecordAsync(signal, ct);

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
        => EngineBrain.ConnectAsync(synapse, ct);

    public ValueTask LearnAsync(CauseId causeId, Outcome outcome, CancellationToken ct = default)
        => EngineBrain.LearnAsync(causeId, outcome, ct);

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => EngineBrain.GetSynapsesAsync(ct);

    internal bool HasServices => _ownedProvider is not null;

    internal IReadOnlyList<BrainId> KnownBrains()
        => [.. _brains.Keys.Append(Options.DefaultBrain).Distinct()];

    public async ValueTask WaitUntilQuietAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await Confirmations.DrainAutoDecisionsAsync(ct).ConfigureAwait(false);
    }

    public Task<System.Text.Json.JsonElement?> InvokeLocalAsync(NeuronId target, RuntimeInvocation call, CancellationToken ct = default)
        => OwnedServices.GetRequiredService<IInvocationSink>().Invoke(target, call, ct);

    public Task PostLocalAsync(NeuronId target, RuntimeInvocation call)
        => OwnedServices.GetRequiredService<IInvocationSink>().Post(target, call);

    public Task Idle() => WaitUntilQuietAsync(CancellationToken.None).AsTask();

    public async ValueTask DisposeAsync()
    {
        if (_brainHost is not null)
        {
            await _brainHost.DisposeAsync();
        }

        if (_ownedProvider is not null)
        {
            await _ownedProvider.DisposeAsync();
        }
    }

    private IServiceProvider EnsureProvider()
    {
        if (_effectiveServices is not null) { return _effectiveServices; }

        _ownedProvider = _serviceCollection.BuildServiceProvider();
        var catalog = _ownedProvider.GetRequiredService<OsNeuronTypeCatalog>();
        if (_pendingAssemblies.Count > 0)
        {
            catalog.RegisterAssemblies(_pendingAssemblies);
        }

        foreach (var (name, clrType) in _pendingNeurons)
        {
            catalog.RegisterNeuron(name, clrType);
        }

        var store = _ownedProvider.GetRequiredService<InMemoryNeuronStateStore>();
        foreach (var (id, json) in _seededState)
        {
            store.Write(id, json);
        }

        _effectiveServices = Options.Services is { } overrides
            ? new CompositeServiceProvider(overrides, _ownedProvider)
            : _ownedProvider;
        return _effectiveServices;
    }
}
