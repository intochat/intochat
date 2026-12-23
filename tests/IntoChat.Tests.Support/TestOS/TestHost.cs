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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Testing;

public sealed partial class TestHost : IAsyncDisposable, IBrainObserver
{
    private readonly ServiceCollection _serviceCollection = new();
    private readonly ConcurrentDictionary<BrainId, TestHostBrain> _brains = new();
    private readonly List<Assembly> _pendingAssemblies = [];
    private readonly List<(string NeuronType, Type ClrType)> _pendingNeurons = [];
    private readonly ConcurrentQueue<Exception> _failures = new();
    private ServiceProvider? _ownedProvider;
    private IServiceProvider? _effectiveServices;
    private readonly JournalingSignalStream _journaledSignals;
    private TestBrainHost? _brainHost;
    private TestHostBrain? _defaultBrain;

    private TestHost(TestHostOptions options)
    {
        Options = options;
        Clock = new TestClock(options.Start);
        Signals = new InMemorySignalStream();
        _journaledSignals = new JournalingSignalStream(Signals, RecordJournalImpulse);
        Edge = new CallerAuthority(TestCallerAmbient.Instance);
        IntoChat.Brains.CallerAdmission.Register(TestCallerAmbient.Instance);
        _ = _serviceCollection.AddLogging()
            .AddSingleton<TimeProvider>(Clock)
            .AddSingleton(Clock)
            .AddSingleton<ICallerAmbient>(TestCallerAmbient.Instance)
            .AddSingleton(Edge)
            .AddSingleton<ISignalStream>(_journaledSignals)
            .AddSingleton(Signals)
            .AddSingleton<Func<BrainId, IBrain>>(ForBrain)
            .AddNeuronProxies()
            .Replace(ServiceDescriptor.Singleton<IOrleansNeuronInvoker>(sp =>
                new LocalDigitalBrainNeuronInvoker(
                    Services,
                    sp.GetRequiredService<OsNeuronTypeCatalog>(),
                    sp.GetRequiredService<InMemoryNeuronRuntime>(),
                    _journaledSignals)));
    }

    public TestHostOptions Options { get; }
    public TestClock Clock { get; }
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
    public TestHostBrain Brain => _defaultBrain ??= ForBrain(Options.DefaultBrain);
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

    public TestHostBrain ForBrain(BrainId brain) => _brains.GetOrAdd(brain, id =>
    {
        var engine = id == Options.DefaultBrain
            ? BrainHost.Brain
            : new DigitalBrain.Engine.Brain(id, neuronRuntime: Runtime, signalStream: _journaledSignals);
        Services.GetService<DefaultBrainTopologyInitializer>()?.EnsureInMemoryWired(engine, Runtime);
        return new TestHostBrain(this, id, engine);
    });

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

    public ValueTask WaitUntilQuietAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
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
