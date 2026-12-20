using System.Collections.Concurrent;
using System.Reflection;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Limits;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Units;

namespace DigitalBrain.Testing;

public sealed partial class TestOS : IAsyncDisposable, IBrainObserver
{
    private static readonly Lazy<SynapseCatalog> EmptyCatalog = new(static () => SynapseCatalog.Scan());
    private static readonly ConcurrentDictionary<Assembly, SynapseCatalog> AssemblyCatalogs = new();
    private static readonly ConcurrentDictionary<Assembly, ActionDescriptor[]> AssemblyModuleActions = new();
    private static readonly ConcurrentDictionary<Assembly, Type[]> AssemblyNeuronTypes = new();
    private static readonly ConcurrentDictionary<string, Type> StaticSignalTypes = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, Type> _types = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<NeuronId, TestNeuronHost> _hosts = new();
    private readonly ConcurrentDictionary<BrainId, TestJournal> _journals = new();
    private readonly ConcurrentQueue<Exception> _failures = new();
    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<string, ActionDescriptor> _actions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Assembly, byte> _scannedModules = new();
    private readonly ConcurrentDictionary<string, Type> _signalTypes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<BrainId, IBrain> _brains = new();
    private readonly DeliveryFanout _deliveries = new();
    private int _outstanding;
    private string? _failNextPublish;
    private TaskCompletionSource _quiet = Quiet();
    private IBrain? _defaultBrain;

    private TestOS(TestOSOptions options)
    {
        Options = options;
        Clock = new TestClock(options.Start);
        Capabilities = new CapabilityFakes();
        Source = new SynapseCatalogSource(EmptyCatalog.Value);
        Delivery = new SynapseRegistry(this);
        Listeners = new TestClusterListeners(this);
        Transport = options.Services?.GetService(typeof(IBrainTransport)) as IBrainTransport;
        Access = CreateAccessGate(options);
        DigitalBrain.Brains.CallerAdmission.Register(TestCallerAmbient.Instance);
        Edge = new EdgeAuthority(TestCallerAmbient.Instance);
        Proxies = new TestNeuronProxies(this);
        Confirmations = new TestConfirmations(this);
        AskProgress = new AskProgressHub(Clock);
        Services = CreateServices(options);
        RegisterBuiltinNeurons();
    }

    public SynapseCatalog Catalog => Source.Static;

    public SynapseCatalogSource Source { get; }

    public IClusterListeners ClusterListeners => Listeners;

    public EdgeAuthority Edge { get; }

    public ICallerAmbient Callers { get; } = TestCallerAmbient.Instance;

    public INeuronProxies Proxies { get; }

    public IBrain Brain => _defaultBrain ??= ForBrain(Options.DefaultBrain);

    public IBrainTransport? Transport { get; }

    public TestConfirmations Confirmations { get; }

    public IAskProgress AskProgress { get; }

    public TestOSOptions Options { get; }

    public TestClock Clock { get; }

    public IServiceProvider Services { get; }

    public CapabilityFakes Capabilities { get; }

    public IReadOnlyCollection<Exception> Failures => _failures;

    public long DuplicatesDropped => Delivery.DuplicatesDropped;

    internal IBrainActivityTap? ActivityTap => Options.Services?.GetService(typeof(IBrainActivityTap)) as IBrainActivityTap;

    internal IReadOnlyList<BrainId> AllBrains => [.. _hosts.Keys.Select(h => h.Brain).Union(_journals.Keys).Distinct()];

    internal AccessGate Access { get; }

    internal TestClusterListeners Listeners { get; }

    internal NeuronBinder Binder { get; } = new();

    internal SynapseRegistry Delivery { get; }

    internal DeclarativeReactsIndex DeclarativeReacts { get; } = new();

    public static TestOS Local(Action<TestOSOptions>? configure = null)
    {
        var options = new TestOSOptions();
        configure?.Invoke(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.HistoryWindowSignals);
        return new TestOS(options);
    }

    public IBrain ForBrain(BrainId brain) => _brains.GetOrAdd(brain, id => new TestOSBrain(this, id));

    public IBrain ForBrain(string brainId) => ForBrain(new BrainId(brainId));

    public async ValueTask DisposeAsync()
    {
        foreach (var host in _hosts.Values)
        {
            try { await host.Deactivate(DeactivationCause.Shutdown).ConfigureAwait(false); }
            catch (Exception error) when (error is not OutOfMemoryException) { Fail(error); }
            host.Dispose();
        }
    }

    private AccessGate CreateAccessGate(TestOSOptions options) => new(
        TestCallerAmbient.Instance,
        async (target, account, ct) =>
        {
            if (string.Equals(target.Type, AccessGate.OffersType, StringComparison.Ordinal)) { return null; }
            using (TestCallerAmbient.Instance.Enter(Caller.OfScheduler(target.Brain)))
            {
                return await Get<IOffers>(new NeuronId(target.Brain, AccessGate.OffersType, IOffers.DefaultKey)).RoleOf(target, account, ct).ConfigureAwait(false);
            }
        },
        () => options.Services?.GetService(typeof(IEnumerable<IAccessAdmissionStage>)) as IEnumerable<IAccessAdmissionStage> ?? []);

    private TestOSServices CreateServices(TestOSOptions options) => new(
        Capabilities,
        new TestScriptRunnerFallback(options.Services ?? EmptyServices.Instance),
        Source,
        () => [.. _actions.Values],
        confirmationPolicies: () => new ConfirmationPolicies { DefaultPolicy = Confirmations.Policy },
        askProgress: AskProgress,
        edge: Edge,
        callers: Callers,
        proxies: Proxies);

    private void RegisterBuiltinNeurons()
    {
        Register<InstallsNeuron>();
        Register<OffersNeuron>();
        Register<PoliciesNeuron>();
        Register<Operations.OperationNeuron>();
        Register<ConfirmationsNeuron>();
    }
}
