using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Testing;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Software;
using Microsoft.Extensions.DependencyInjection;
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

    private SoftwareTestHarness(
        SoftwareRuntimeMode mode,
        BrainId defaultBrain,
        RecordingSignalStream signalRecorder,
        FakeCallerContext callerContext,
        FakeSecretStore secretStore,
        InMemorySoftwareRuntime? inMemoryRuntime,
        TestBrainHost? inMemoryHost,
        TestCluster? cluster)
    {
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

        if (mode == SoftwareRuntimeMode.InMemory)
        {
            TestBrainHost? host = null;
            var runtime = InMemorySoftwareRuntime.Build<TSoftware>(recorder, callerContext, secretStore, services =>
            {
                services.AddSingleton<IGrainBrainResolver>(new DelegateBrainResolver(() => host!.Brain));
                configureFakes?.Invoke(services);
            });
            host = TestBrainHost.Create(brainId.Value, neuronRuntime: runtime.Runtime, signalStream: recorder);
            ContractGrainBridge.BindBrain(host.Brain, runtime.Services);
            return new SoftwareTestHarness<TSoftware>(mode, brainId, recorder, callerContext, secretStore, runtime, host, cluster: null);
        }

        var builder = new TestClusterBuilder(1);
        _ = builder.AddSiloBuilderConfigurator<SoftwareSiloConfigurator<TSoftware>>();
        var cluster = builder.Build();
        await cluster.DeployAsync(ct).ConfigureAwait(false);
        return new SoftwareTestHarness<TSoftware>(mode, brainId, recorder, callerContext, secretStore, inMemoryRuntime: null, inMemoryHost: null, cluster);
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
            return _inMemoryHost!.Brain;
        }

        var services = ((InProcessSiloHandle)_cluster!.Primary!).SiloHost.Services;
        var resolved = services.GetRequiredService<OrleansBrainFactory>().CreateBrain(targetBrain);
        ContractGrainBridge.BindBrain(resolved, services);
        return resolved;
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
    }

    private sealed class DelegateBrainResolver(Func<IBrain> resolve) : IGrainBrainResolver
    {
        public IBrain ResolveBrain(BrainId brainId) => resolve();
    }
}
