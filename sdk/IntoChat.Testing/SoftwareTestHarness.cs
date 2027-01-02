using System.Collections.Concurrent;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Testing;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Runtime;
using Orleans.Streams;
using Orleans.TestingHost;

namespace IntoChat.Testing;

public enum SoftwareRuntimeMode
{
    InMemory = 0,
    OrleansTestCluster = 1,
}

public sealed class SoftwareTestHarness<TSoftware> : IAsyncDisposable
    where TSoftware : ISoftware
{
    private readonly SoftwareRuntimeMode _mode;
    private readonly BrainId _defaultBrain;
    private readonly RecordingSignalStream _signalRecorder;
    private readonly InMemorySoftwareRuntime? _inMemoryRuntime;
    private readonly TestBrainHost? _inMemoryHost;
    private readonly TestCluster? _cluster;
    private readonly SovereignHome _home;

    private SoftwareTestHarness(
        SoftwareRuntimeMode mode,
        BrainId defaultBrain,
        RecordingSignalStream signalRecorder,
        FakeCallerContext callerContext,
        FakeSecretStore secretStore,
        InMemorySoftwareRuntime? inMemoryRuntime,
        TestBrainHost? inMemoryHost,
        TestCluster? cluster,
        SovereignHome home)
    {
        _home = home;
        _mode = mode;
        _defaultBrain = defaultBrain;
        _signalRecorder = signalRecorder;
        CallerContext = callerContext;
        Secrets = secretStore;
        _inMemoryRuntime = inMemoryRuntime;
        _inMemoryHost = inMemoryHost;
        _cluster = cluster;
    }

    public SoftwareRuntimeMode Mode => _mode;
    public FakeCallerContext CallerContext { get; }
    public FakeSecretStore Secrets { get; }
    public IBrain Brain => GetBrain(null);

    public IServiceProvider Services => _mode == SoftwareRuntimeMode.InMemory
        ? _inMemoryRuntime!.Services
        : ((InProcessSiloHandle)_cluster!.Primary!).SiloHost.Services;

    public static async Task<SoftwareTestHarness<TSoftware>> StartAsync(
        SoftwareRuntimeMode mode = SoftwareRuntimeMode.InMemory,
        string defaultBrain = "alice",
        Action<IServiceCollection>? configureFakes = null,
        CancellationToken ct = default)
    {
        var brainId = new BrainId(defaultBrain);
        var recorder = new RecordingSignalStream();
        var callerContext = new FakeCallerContext(brainId, defaultBrain);
        var secretStore = new FakeSecretStore();
        var home = TestSovereignHome.Temporary();

        if (mode == SoftwareRuntimeMode.InMemory)
        {
            TestBrainHost? host = null;
            InMemorySoftwareRuntime? runtime = null;
            runtime = InMemorySoftwareRuntime.Build<TSoftware>(recorder, callerContext, secretStore, services =>
            {
                services.AddSingleton<IGrainBrainResolver>(new DelegateBrainResolver(() => new ContractResolvingBrain(host!.Brain, runtime!.Services)));
                services.AddSingleton(home);
                configureFakes?.Invoke(services);
            });
            host = TestBrainHost.Create(brainId.Value, neuronRuntime: runtime.Runtime, signalStream: recorder);
            return new SoftwareTestHarness<TSoftware>(mode, brainId, recorder, callerContext, secretStore, runtime, host, cluster: null, home);
        }

        var token = Guid.NewGuid().ToString("N");
        PendingClusterHooks[token] = (recorder, home, configureFakes);
        CurrentClusterToken.Value = token;
        try
        {
            var builder = new TestClusterBuilder(1);
            _ = builder.AddSiloBuilderConfigurator<SoftwareSiloConfigurator<TSoftware>>();
            _ = builder.AddSiloBuilderConfigurator<HarnessSiloConfigurator>();
            var cluster = builder.Build();
            await cluster.DeployAsync(ct).ConfigureAwait(false);
            var streamProvider = ((InProcessSiloHandle)cluster.Primary!).SiloHost.Services
                .GetKeyedService<IStreamProvider>(BrainStorage.StreamProvider);
            if (streamProvider is not null)
            {
                var allStream = streamProvider.GetStream<Impulse<Signal>>(StreamId.Create(brainId.Value, "*"));
                _ = await allStream.SubscribeAsync(async (impulse, _) =>
                {
                    await recorder.PublishAsync(brainId, impulse, CancellationToken.None).ConfigureAwait(false);
                }).ConfigureAwait(false);
            }

            return new SoftwareTestHarness<TSoftware>(mode, brainId, recorder, callerContext, secretStore, inMemoryRuntime: null, inMemoryHost: null, cluster, home);
        }
        finally
        {
            CurrentClusterToken.Value = null;
            PendingClusterHooks.TryRemove(token, out _);
        }
    }

    public async Task DeactivateGrainAsync<TContract>(CancellationToken ct = default)
        where TContract : class
    {
        if (_mode != SoftwareRuntimeMode.OrleansTestCluster || _cluster is null)
        {
            return;
        }

        var management = _cluster.GrainFactory.GetGrain<IManagementGrain>(0);
        await management.ForceActivationCollection(TimeSpan.Zero, ct).ConfigureAwait(false);
    }

    private static readonly AsyncLocal<string?> CurrentClusterToken = new();
    private static readonly ConcurrentDictionary<string, (RecordingSignalStream Recorder, SovereignHome Home, Action<IServiceCollection>? ConfigureFakes)> PendingClusterHooks = new();

    private sealed class HarnessSiloConfigurator : ISiloConfigurator
    {
        public void Configure(ISiloBuilder siloBuilder)
        {
            var token = CurrentClusterToken.Value;
            _ = siloBuilder.ConfigureServices(services =>
            {
                services.TryAddSingleton(TimeProvider.System);
                if (token is not null && PendingClusterHooks.TryGetValue(token, out var hooks))
                {
                    services.Replace(ServiceDescriptor.Singleton<ISignalStream>(hooks.Recorder));
                    services.Replace(ServiceDescriptor.Singleton<IGrainSignalSink>(new RecordingGrainSignalSink(hooks.Recorder)));
                    services.AddSingleton(hooks.Home);
                    hooks.ConfigureFakes?.Invoke(services);
                }
            });
        }
    }

    public TContract Get<TContract>(string key = "default", string? brain = null) where TContract : class
    {
        var targetBrain = brain is null ? _defaultBrain : new BrainId(brain);
        var id = new NeuronId(targetBrain, NeuronProxy.ContractName(typeof(TContract)), key);
        return Get<TContract>(id);
    }

    public TContract Get<TContract>(NeuronId id) where TContract : class
    {
        if (_mode == SoftwareRuntimeMode.InMemory)
        {
            if (ContractGrainBridge.TryResolve(_inMemoryRuntime!.Services, typeof(TContract), id, out var bridged) && bridged is TContract typed)
            {
                return typed;
            }

            return NeuronProxy.Create<TContract>(id, _inMemoryRuntime.Sink);
        }

        return GetBrain(id.Brain.Value).Get<TContract>(id);
    }

    public IBrain GetBrain(string? brain = null)
    {
        var targetBrain = brain is null ? _defaultBrain : new BrainId(brain);
        if (_mode == SoftwareRuntimeMode.InMemory)
        {
            return new ContractResolvingBrain(_inMemoryHost!.Brain, _inMemoryRuntime!.Services);
        }

        var services = ((InProcessSiloHandle)_cluster!.Primary!).SiloHost.Services;
        var resolved = services.GetRequiredService<OrleansBrainFactory>().CreateBrain(targetBrain);
        return new ContractResolvingBrain(resolved, services);
    }

    public IDisposable AsPerson(string handle, string? brain = null)
        => TestCallerScope.EnterPerson(handle, brain ?? _defaultBrain.Value);

    public IReadOnlyList<TSignal> EmittedSignals<TSignal>() where TSignal : Signal
        => _signalRecorder.OfType<TSignal>();

    public async ValueTask DisposeAsync()
    {
        if (_inMemoryHost is not null) { await _inMemoryHost.DisposeAsync().ConfigureAwait(false); }
        if (_inMemoryRuntime is not null) { await _inMemoryRuntime.DisposeAsync().ConfigureAwait(false); }
        if (_cluster is not null)
        {
            await _cluster.StopAllSilosAsync().ConfigureAwait(false);
            await _cluster.DisposeAsync().ConfigureAwait(false);
        }

        if (Directory.Exists(_home.RootPath))
        {
            Directory.Delete(_home.RootPath, recursive: true);
        }
    }

    private sealed class RecordingGrainSignalSink(RecordingSignalStream recorder) : IGrainSignalSink
    {
        public Task PublishAsync(NeuronId source, Signal signal, bool ephemeral, CancellationToken ct = default)
            => recorder.PublishAsync(source.Brain, new Impulse<Signal>(CauseId.New(), source, signal), ct).AsTask();
    }

    private sealed class DelegateBrainResolver(Func<IBrain> resolve) : IGrainBrainResolver
    {
        public IBrain ResolveBrain(BrainId brainId) => resolve();
    }

    internal sealed class ContractResolvingBrain(IBrain inner, IServiceProvider services) : IBrain
    {
        public BrainId Id => inner.Id;
        public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default) => inner.GetSynapsesAsync(ct);
        public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default) => inner.ConnectAsync(synapse, ct);
        public ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default) => inner.DisconnectAsync(id, ct);
        public ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default) => inner.SendAsync(signal, ct);
        public ValueTask<CauseId> SendAsync(NeuronId target, Signal signal, CancellationToken ct = default) => inner.SendAsync(target, signal, ct);
        public ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal => inner.AskAsync<TReply>(request, ct);
        public ValueTask<Impulse<TReply>> AskAsync<TReply>(NeuronId target, Signal request, CancellationToken ct = default) where TReply : Signal => inner.AskAsync<TReply>(target, request, ct);
        public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, CancellationToken ct = default) => inner.PropagateAsync(signal, ct);
        public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(NeuronId target, Signal signal, CancellationToken ct = default) => inner.PropagateAsync(target, signal, ct);
        public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default) where TSignal : Signal => inner.On<TSignal>(ct);
        public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, CancellationToken ct = default) where TSignal : Signal => inner.On<TSignal>(source, ct);
        public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default) => inner.LearnAsync(cause, outcome, ct);
        public T Get<T>(NeuronId id) where T : class
            => ContractGrainBridge.TryResolve(services, typeof(T), id, out var bridged) && bridged is T typed
                ? typed
                : inner.Get<T>(id);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
