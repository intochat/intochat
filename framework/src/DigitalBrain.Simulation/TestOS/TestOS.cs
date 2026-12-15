using DigitalBrain.Limits;
using DigitalBrain.Modules;
using DigitalBrain.Scheduling;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Time;
using DigitalBrain.Units;

namespace DigitalBrain.Testing;

/// <summary>What a <see cref="TestOS"/> does: history retention for <see cref="TestOS.ForceCheckpoint(BrainId)"/>, delivery faults and call limits.</summary>
public sealed class TestOSOptions
{
    /// <summary>The default brain exposed by <see cref="TestOS.Brain"/>. Default <c>"owner"</c>.</summary>
    public BrainId DefaultBrain { get; set; } = new("owner");

    /// <summary>Signals per publisher a checkpoint keeps at least. Default 10 000, as on the host runtime.</summary>
    public int HistoryWindowSignals { get; set; } = 10_000;

    /// <summary>Signals younger than this survive a checkpoint. Default 7 days.</summary>
    public TimeSpan HistoryWindowAge { get; set; } = TimeSpan.FromDays(7);

    /// <summary>A cursor not advanced for this long stops pinning the floor. Default 7 days.</summary>
    public TimeSpan StaleCursorAfter { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Delivers every signal reference twice, as an at-least-once stream may; reactions must still see each signal once.</summary>
    public bool DuplicateDelivery { get; set; }

    /// <summary>How long an awaited call waits on the TestOS clock before it fails with <see cref="TimeoutException"/>. Default 30 seconds.</summary>
    public TimeSpan CallTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The clock's start, or 2026-01-01 UTC.</summary>
    public DateTimeOffset? Start { get; set; }

    /// <summary>The services neuron constructors and <c>Context.Services</c> resolve from.</summary>
    public IServiceProvider? Services { get; set; }

    /// <summary>
    /// A test-only delay before a gate's <c>Committed</c> turn: awaited with the gate neuron and the published signal before each
    /// allowing gate is told the publisher's append is durable, so a fact can force gate commits out of order. Default null (no delay).
    /// </summary>
    public Func<NeuronId, Signal, Task>? BeforeGateCommit { get; set; }
}

/// <summary>
/// The in-process test runtime: hosts plain <see cref="Neuron"/> classes with the framework's turn semantics and delivery contract,
/// with no actor framework, no network and a clock that moves only when told. One reaction or call at a time per neuron unless the neutral
/// scheduling attributes say otherwise; reactions ordered per source and deduped by cursor; timers and reminders as turns.
/// There is no background checkpoint: <see cref="ForceCheckpoint(BrainId)"/> moves the history floor.
/// </summary>
public sealed class TestOS : IAsyncDisposable, IBrainObserver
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
    private int _outstanding;
    private string? _failNextPublish;
    private TaskCompletionSource _quiet = Quiet();
    private readonly Lazy<DigitalBrain.Runtime.Synapses.SynapseCompiler> _compiler =
        new(static () => DigitalBrain.Runtime.Synapses.SynapseCompiler.Default);
    private readonly ConcurrentDictionary<string, ActionDescriptor> _actions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Assembly, byte> _scannedModules = new();
    private readonly ConcurrentDictionary<string, Type> _signalTypes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(BrainId Brain, string SourceKey), IReadOnlyList<string>> _sourceAliases = new();
    private readonly ConcurrentDictionary<BrainId, IBrain> _brains = new();
    private IBrain? _defaultBrain;

    internal IBrainActivityTap? ActivityTap => Options.Services?.GetService(typeof(IBrainActivityTap)) as IBrainActivityTap;

    internal IReadOnlyList<BrainId> AllBrains => [.. _hosts.Keys.Select(h => h.Brain).Union(_journals.Keys).Distinct()];

    internal Type? TypeOf(string alias)
    {
        if (_signalTypes.TryGetValue(alias, out var type)) { return type; }
        foreach (var desc in Source.Static.Synapses)
        {
            if (desc.Signal is { } signalType && SignalAliases.Of(signalType) == alias)
            {
                _signalTypes[alias] = signalType;
                return signalType;
            }
        }
        if (StaticSignalTypes.TryGetValue(alias, out var cachedSignal))
        {
            _signalTypes[alias] = cachedSignal;
            return cachedSignal;
        }
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || assembly.IsCollectible) { continue; }
            foreach (var t in Loadable(assembly))
            {
                if (typeof(Signal).IsAssignableFrom(t) && !t.IsAbstract && SignalAliases.Of(t) == alias)
                {
                    if (!t.IsCollectible)
                    {
                        _signalTypes[alias] = t;
                        StaticSignalTypes.TryAdd(alias, t);
                    }
                    return t;
                }
            }
        }
        foreach (var desc in Catalog.Synapses)
        {
            if (desc.Signal is { } signalType && SignalAliases.Of(signalType) == alias)
            {
                return signalType;
            }
        }
        return null;
    }

    private TestOS(TestOSOptions options)
    {
        Options = options;
        Clock = new TestClock(options.Start);
        Capabilities = new CapabilityFakes();
        Loader = new DigitalBrain.Runtime.Synapses.UnitLoader();
        LiveBindings = new LiveBindings();
        Source = new SynapseCatalogSource(EmptyCatalog.Value, () => Loader);
        Synapses = new DigitalBrain.Runtime.Synapses.UnitDeployer(
            _compiler.Value,
            Loader,
            id => Get<ISources>(id),
            id => Get<IUnitDeployment>(id),
            id => Get<IInstalls>(id));
        Resolver = new UnitResolver(
            Loader,
            Source,
            LiveBindings,
            id => Get<ISources>(id),
            id => Get<IUnitDeployment>(id),
            () => _compiler.Value.ContractAbiHash,
            rebuilder: Synapses);
        Delivery = new SynapseRegistry(this);
        Listeners = new TestClusterListeners(this);
        Transport = options.Services?.GetService(typeof(IBrainTransport)) as IBrainTransport;
        Access = new AccessGate(
            TestCallerAmbient.Instance,
            async (target, account, ct) =>
            {
                if (string.Equals(target.Type, AccessGate.OffersType, StringComparison.Ordinal)) { return null; }
                using (TestCallerAmbient.Instance.Enter(Caller.OfScheduler(target.Brain)))
                {
                    return await Get<IOffers>(new NeuronId(target.Brain, AccessGate.OffersType, IOffers.DefaultKey))
                        .RoleOf(target, account, ct)
                        .ConfigureAwait(false);
                }
            },
            () => options.Services?.GetService(typeof(IEnumerable<IAccessAdmissionStage>)) as IEnumerable<IAccessAdmissionStage> ?? []);
        DigitalBrain.Brains.CallerAdmission.Register(TestCallerAmbient.Instance);
        Edge = new EdgeAuthority(TestCallerAmbient.Instance);
        Proxies = new TestNeuronProxies(this);
        Confirmations = new TestConfirmations(this);
        AskProgress = new AskProgressHub(Clock);
        Services = new TestOSServices(Capabilities, new TestScriptRunnerFallback(options.Services ?? EmptyServices.Instance), new TestInstallHooks(this), Source, () => [.. _actions.Values], () => Loader, () => Resolver, () => LiveBindings, () => _compiler.Value, () => Synapses, () => new DigitalBrain.Confirmation.ConfirmationPolicies { DefaultPolicy = Confirmations.Policy }, AskProgress, Edge, Callers, Proxies);
        Register<InstallsNeuron>();
        Register<OffersNeuron>();
        Register<SourcesNeuron>();
        Register<PoliciesNeuron>();
        Register<TimeNeuron>();
        Register<DigitalBrain.Operations.OperationNeuron>();
        Register<DigitalBrain.Confirmation.ConfirmationsNeuron>();
        Register<UnitDeployment>();

        _ = Listeners.Listen<Deployed>("testos.live.catalog", async (pub, s, ct) =>
        {
            _sourceAliases[(pub.Brain, s.SourceKey)] = s.Aliases;
            LiveBindings.Set(pub.Brain, new BuildRef(s.SourceKey, s.Hash));
            foreach (var alias in s.Aliases)
            {
                await DropHosts(pub.Brain, alias).ConfigureAwait(false);
            }
        });

        _ = Listeners.Listen<Undeployed>("testos.live.catalog", async (pub, s, ct) =>
        {
            LiveBindings.Retire(pub.Brain, s.SourceKey);
            if (_sourceAliases.TryRemove((pub.Brain, s.SourceKey), out var aliases))
            {
                foreach (var alias in aliases)
                {
                    await DropHosts(pub.Brain, alias).ConfigureAwait(false);
                }
            }
        });
    }

    /// <summary>The <c>[State]</c> records and synapse functions in force now: <see cref="Source"/>'s static catalog plus live unit catalogs.</summary>
    public SynapseCatalog Catalog
    {
        get
        {
            var cat = Source.Static;
            foreach (var brain in AllBrains)
            {
                try
                {
                    var brainCatalogs = Resolver.Catalogs(brain).GetAwaiter().GetResult();
                    foreach (var c in brainCatalogs)
                    {
                        if (!ReferenceEquals(c, Source.Static))
                        {
                            cat = cat.Merge(c);
                        }
                    }
                }
                catch { }
            }
            return cat;
        }
    }

    /// <summary>
    /// The live catalog every state neuron, the installs neuron and <see cref="Gates"/> read on each turn or call, so a change reaches
    /// neurons activated before it. <see cref="Register(Assembly)"/> merges into it and <see cref="Unregister(string)"/> removes from it.
    /// </summary>
    public SynapseCatalogSource Source { get; }

    /// <summary>The unit loader managing collectible unit contexts on this TestOS.</summary>
    public IUnitLoader Loader { get; private set; }

    /// <summary>The unit resolver mapping (brain, alias) to executable unit handles.</summary>
    public UnitResolver Resolver { get; private set; }

    /// <summary>Silo-local live bindings hint.</summary>
    public LiveBindings LiveBindings { get; private set; }

    /// <summary>
    /// The synapse host of this TestOS: compiles and deploys generated sources.
    /// </summary>
    public DigitalBrain.Runtime.Synapses.UnitDeployer Synapses { get; private set; }

    /// <summary>Host-level listeners on the signals of every brain of this TestOS (04-19); they survive <see cref="Restart"/>.</summary>
    public DigitalBrain.Kernel.IClusterListeners ClusterListeners => Listeners;

    /// <summary>The edge minting authority of this TestOS.</summary>
    public EdgeAuthority Edge { get; }

    /// <summary>The ambient the stamped caller of a call on this TestOS is read from (what ports and capabilities read).</summary>
    public ICallerAmbient Callers { get; } = TestCallerAmbient.Instance;

    /// <summary>Typed proxies to neurons hosted on this TestOS.</summary>
    public INeuronProxies Proxies { get; }

    /// <summary>The default <see cref="IBrain"/> of this TestOS (<see cref="TestOSOptions.DefaultBrain"/>).</summary>
    public IBrain Brain => _defaultBrain ??= ForBrain(Options.DefaultBrain);

    /// <summary>Returns an <see cref="IBrain"/> handle scoped to <paramref name="brain"/>.</summary>
    public IBrain ForBrain(BrainId brain) => _brains.GetOrAdd(brain, id => new TestOSBrain(this, id));

    /// <summary>Returns an <see cref="IBrain"/> handle scoped to <paramref name="brainId"/>.</summary>
    public IBrain ForBrain(string brainId) => ForBrain(new BrainId(brainId));

    /// <summary>The access admission gate of this TestOS.</summary>
    internal AccessGate Access { get; }

    /// <summary>Optional cross-cluster transport for brains hosted outside this TestOS.</summary>
    public IBrainTransport? Transport { get; }

    internal TestClusterListeners Listeners { get; }

    /// <summary>The confirmation gate every neuron's <c>Context.Confirm</c> asks (07 D-03); set its policy and answer as a person here.</summary>
    public TestConfirmations Confirmations { get; }

    /// <summary>The in-memory ephemeral progress hub for in-flight asks on this TestOS.</summary>
    public IAskProgress AskProgress { get; }

    /// <summary>The options this TestOS runs with.</summary>
    public TestOSOptions Options { get; }

    /// <summary>The clock every neuron, timer, reminder and call timeout runs on.</summary>
    public TestClock Clock { get; }

    /// <summary>The services neurons and apps resolve from: bound capability fakes, an <see cref="DigitalBrain.Capabilities.ICapabilityBroker"/> over them, then <see cref="TestOSOptions.Services"/>.</summary>
    public IServiceProvider Services { get; }

    /// <summary>The capability fakes bound with <see cref="With{TCapability}(string, TCapability)"/>.</summary>
    public CapabilityFakes Capabilities { get; }

    /// <summary>Errors of work nobody awaited: one-way calls, deferred work, timer ticks and reactions.</summary>
    public IReadOnlyCollection<Exception> Failures => _failures;

    /// <summary>How many duplicate signal references the cursor dedupe dropped.</summary>
    public long DuplicatesDropped => Delivery.DuplicatesDropped;

    internal NeuronBinder Binder { get; } = new();

    internal SynapseRegistry Delivery { get; }

    internal DeclarativeReactsIndex DeclarativeReacts { get; } = new();

    /// <summary>A local TestOS.</summary>
    public static TestOS Local(Action<TestOSOptions>? configure = null)
    {
        var options = new TestOSOptions();
        configure?.Invoke(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.HistoryWindowSignals);
        return new TestOS(options);
    }

    /// <summary>Registers a <c>[Neuron("type")]</c> class.</summary>
    /// <exception cref="ArgumentException">The class has no <see cref="NeuronAttribute"/>, or its type name is taken by another class.</exception>
    public TestOS Register<TNeuron>() where TNeuron : Neuron => Register(typeof(TNeuron));

    /// <summary>Registers <typeparamref name="TNeuron"/> explicitly under <paramref name="neuronType"/> (for test/scenario stubs without assembly-wide <c>[Neuron]</c> attributes).</summary>
    public TestOS Register<TNeuron>(string neuronType) where TNeuron : Neuron
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronType);
        return RegisterExplicit(neuronType.Trim(), typeof(TNeuron));
    }

    /// <summary>
    /// Registers every concrete <c>[Neuron("type")]</c> class of <paramref name="assembly"/>, merges its <c>[State]</c> records and synapse
    /// functions into <see cref="Catalog"/>, and hosts each state alias as a <see cref="UnitNeuron{TState}"/>.
    /// </summary>
    /// <exception cref="SynapseShapeException">A synapse of unsupported shape, or a state alias already in <see cref="Catalog"/>.</exception>
    public TestOS Register(Assembly assembly) => Register(assembly, []);

    /// <summary>
    /// Registers the concrete <c>[Neuron("type")]</c> classes of <paramref name="assembly"/> owned by <paramref name="selectedModules"/>
    /// (matching <c>NeuronTypeRegistry</c> disjoint-namespace module scoping when an assembly hosts multiple modules).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "TestOS assembly registration runs over AotPreservationGenerator-rooted assemblies or JIT simulation.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "TestOS state records and neuron classes are preserved by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "TestOS state records and UnitNeuron<T> are preserved by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Dynamic UnitNeuron<T> instantiation is used in JIT simulation.")]
    public TestOS Register(Assembly assembly, IEnumerable<Type> selectedModules)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(selectedModules);
        ScanModuleActions(assembly);
        var scanned = IsCacheable(assembly)
            ? AssemblyCatalogs.GetOrAdd(assembly, static a => SynapseCatalog.Scan(a))
            : SynapseCatalog.Scan(assembly);
        Source.Merge(scanned);
        foreach (var (alias, record) in scanned.States)
        {
            if (record.IsAbstract || record.GetConstructor(Type.EmptyTypes) is null) { continue; }
            var neuron = typeof(UnitNeuron<>).MakeGenericType(record);
            var registered = _types.GetOrAdd(alias, neuron);
            if (registered != neuron) { throw new ArgumentException($"State alias '{alias}' is already registered for {registered.FullName}.", nameof(assembly)); }
        }
        var neuronTypes = IsCacheable(assembly)
            ? AssemblyNeuronTypes.GetOrAdd(assembly, static a => [.. a.GetTypes().Where(static type => type is { IsAbstract: false, IsClass: true } && typeof(Neuron).IsAssignableFrom(type) && type.IsDefined(typeof(NeuronAttribute), false))])
            : assembly.GetTypes().Where(static type => type is { IsAbstract: false, IsClass: true } && typeof(Neuron).IsAssignableFrom(type) && type.IsDefined(typeof(NeuronAttribute), false));

        var selected = selectedModules.Where(m => m.Assembly == assembly).ToHashSet();
        if (selected.Count > 0)
        {
            var declaredModules = assembly.GetTypes()
                .Where(static t => t is { IsClass: true, IsAbstract: false }
                    && typeof(DigitalBrain.Modules.Module).IsAssignableFrom(t)
                    && t.IsDefined(typeof(ModuleAttribute), inherit: false))
                .ToArray();
            if (HasDisjointModuleNamespaces(declaredModules))
            {
                neuronTypes = neuronTypes.Where(t =>
                {
                    var owners = OwningModules(t, declaredModules);
                    return owners.Count == 0 || owners.Any(selected.Contains);
                });
            }
        }

        foreach (var type in neuronTypes)
        {
            Register(type);
        }
        return this;
    }

    private static bool HasDisjointModuleNamespaces(Type[] declaredModules)
    {
        var namespaces = declaredModules
            .Select(static m => m.Namespace)
            .Where(static ns => !string.IsNullOrEmpty(ns))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (namespaces.Length <= 1) { return false; }
        for (var i = 0; i < namespaces.Length; i++)
        {
            var a = namespaces[i]!;
            for (var j = 0; j < namespaces.Length; j++)
            {
                if (i == j) { continue; }
                var b = namespaces[j]!;
                if (b.Length > a.Length && b[a.Length] == '.' && b.StartsWith(a, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static List<Type> OwningModules(Type type, Type[] declaredModules)
    {
        if (declaredModules.Length <= 1 || string.IsNullOrEmpty(type.Namespace)) { return []; }
        var ns = type.Namespace;
        var bestLength = -1;
        var best = new List<Type>();
        foreach (var module in declaredModules)
        {
            var modNs = module.Namespace;
            if (string.IsNullOrEmpty(modNs)) { continue; }
            var matches = string.Equals(ns, modNs, StringComparison.Ordinal)
                || (ns.Length > modNs.Length && ns[modNs.Length] == '.' && ns.StartsWith(modNs, StringComparison.Ordinal));
            if (!matches) { continue; }
            if (modNs.Length > bestLength)
            {
                bestLength = modNs.Length;
                best.Clear();
                best.Add(module);
            }
            else if (modNs.Length == bestLength)
            {
                best.Add(module);
            }
        }
        return best;
    }

    /// <summary>
    /// Removes the state alias <paramref name="alias"/> from <see cref="Source"/> and its state neuron class, so its gates and synapses stop
    /// at once; activations already hosted stay until they end. A plain <c>[Neuron]</c> type name or an unknown alias only leaves the catalog.
    /// </summary>
    /// <param name="alias">The state alias.</param>
    /// <returns>This TestOS.</returns>
    public TestOS Unregister(string alias)
    {
        ArgumentNullException.ThrowIfNull(alias);
        Source.Remove(alias);
        if (_types.TryGetValue(alias, out var type) && type.IsGenericType && type.GetGenericTypeDefinition() == typeof(UnitNeuron<>))
        {
            _ = _types.TryRemove(new KeyValuePair<string, Type>(alias, type));
            foreach (var host in _hosts.Values.Where(host => host.Id.Type == alias).ToList())
            {
                if (_hosts.TryRemove(new KeyValuePair<NeuronId, TestNeuronHost>(host.Id, host)))
                {
                    Delivery.RemoveSubscriber(host.Id);
                    host.Dispose();
                }
            }
        }
        return this;
    }

    /// <summary>A typed proxy to <paramref name="id"/>. Calls go through <see cref="NeuronProxy"/> and <see cref="NeuronBinder"/> as JSON.</summary>
    /// <exception cref="InvalidOperationException">No class is registered for the id's type.</exception>
    public T Get<T>(NeuronId id) where T : class
    {
        if (Transport?.IsRemote(id.Brain) != true)
        {
            _ = Host(id);
        }
        return NeuronProxy.Create<T>(id, new CallerSink(this, null));
    }

    /// <summary>Dispatches a raw invocation to a local neuron host through this TestOS's access gate.</summary>
    public Task<JsonElement?> InvokeLocalAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken = default)
        => Host(target).Invoke(call, cancellationToken);

    /// <summary>Dispatches a one-way raw invocation to a local neuron host through this TestOS's access gate.</summary>
    public Task PostLocalAsync(NeuronId target, RuntimeInvocation call)
        => Host(target).Post(call);

    /// <summary>Activates <paramref name="id"/> if it is not active; on activation it catches up on its synapses.</summary>
    public Task Activate(NeuronId id) => Track(Host(id).Activate());

    /// <summary>Ends the activation of <paramref name="id"/> after its current turn; state, synapses and reminders survive.</summary>
    public Task Deactivate(NeuronId id) => Track(Host(id).Deactivate(DeactivationCause.Requested));

    /// <summary>True when <paramref name="id"/> has a live activation.</summary>
    public bool IsActive(NeuronId id) => _hosts.TryGetValue(id, out var host) && host.IsActive;

    /// <summary>In-process neurons whose class is <typeparamref name="T"/> or whose type name <typeparamref name="T"/> declares.</summary>
    public async IAsyncEnumerable<BrainInstance> Instances<T>([EnumeratorCancellation] CancellationToken cancellationToken) where T : class
    {
        var named = typeof(T).GetCustomAttribute<NeuronAttribute>(false)?.Type
            ?? typeof(T).GetCustomAttribute<DefaultNeuronTypeAttribute>(false)?.Type;
        foreach (var host in _hosts.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (typeof(T) == typeof(object) || typeof(T).IsAssignableFrom(host.Class) || named is not null && host.Id.Type == named)
            { yield return InstanceOf(host); }
        }
        await Task.CompletedTask;
    }

    /// <summary>In-process neurons, or those of one neuron type when <paramref name="type"/> is set.</summary>
    public async IAsyncEnumerable<BrainInstance> Instances(string? type, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var host in _hosts.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (type is null || host.Id.Type == type) { yield return InstanceOf(host); }
        }
        await Task.CompletedTask;
    }

    /// <summary>The neuron classes registered on this TestOS.</summary>
    public Task<BrainType[]> Types(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_types.Select(pair => new BrainType(
            pair.Value.FullName ?? pair.Key, pair.Key, TypeKind.Neuron, "test", "", [], [])).ToArray());
    }

    /// <summary>Brains that have an in-process neuron.</summary>
    public Task<string[]> Brains(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_hosts.Keys.Select(id => id.Brain.Value!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>Every synapse this TestOS holds. A TestOS has no stamped caller, so the list is not limited to one brain.</summary>
    Task<ObservedWire[]> IBrainObserver.Wires(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Delivery.All());
    }

    /// <summary>Deliveries from now on, across every brain of this TestOS.</summary>
    public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => _deliveries.Listen(cancellationToken);

    /// <summary>Inspects the live state of an in-process neuron.</summary>
    Task<System.Text.Json.JsonElement?> IBrainObserver.State(NeuronId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_hosts.TryGetValue(id, out var host) && host.CurrentNeuron is IStateInspectable inspectable)
        {
            return inspectable.InspectState(cancellationToken);
        }
        return Task.FromResult<System.Text.Json.JsonElement?>(null);
    }

    private readonly DeliveryFanout _deliveries = new();

    internal void NoteDelivery(SignalDelivery delivery) => _deliveries.Publish(delivery);

    private static BrainInstance InstanceOf(TestNeuronHost host)
        => new(host.Id.Type, host.Id.ToString(), host.Created, null);

    /// <summary>Completes once no turn, delivery, tick or deferred work is queued or running.</summary>
    public async Task Idle()
    {
        while (true)
        {
            Task quiet;
            lock (_gate) { quiet = _quiet.Task; }
            await quiet.ConfigureAwait(false);
            await Task.Yield();
            lock (_gate)
            {
                if (_outstanding == 0) { return; }
            }
        }
    }

    /// <summary>
    /// Seeds the raw stored state of <paramref name="id"/>, as a store written by an earlier version would hold it: the neuron loads it on
    /// its next activation (seed before it activates, or after <see cref="Restart"/>). No signal is journaled.
    /// </summary>
    /// <param name="id">The neuron.</param>
    /// <param name="json">The stored state as JSON, in the wire shape the runtime saves (camelCase).</param>
    public void SeedStoredState(NeuronId id, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json);
        Journal(id.Brain).Seed(id, document.RootElement);
    }

    /// <summary>The journal of <paramref name="brain"/>.</summary>
    internal Type? ClassOf(string neuronType) => _types.TryGetValue(neuronType, out var type) ? type : null;

    internal bool IsContractHosted(Type contract) => contract is not null && _types.Values.Any(contract.IsAssignableFrom);

    public TestJournal Journal(BrainId brain) => _journals.GetOrAdd(brain, key => new TestJournal(key, Clock));

    /// <summary>
    /// Runs a checkpoint of <paramref name="brain"/> now: each publisher's floor moves to
    /// <c>max(0, min(lowest live cursor, last - max(HistoryWindowSignals, signals newer than HistoryWindowAge)))</c>, ages on <see cref="Clock"/>.
    /// </summary>
    public void ForceCheckpoint(BrainId brain)
    {
        var journal = Journal(brain);
        foreach (var publisher in journal.Publishers())
        {
            journal.Checkpoint(publisher, Options, Delivery.LowestLiveCursor(publisher));
        }
    }

    /// <summary>
    /// Makes exactly the next journal append of <paramref name="publisher"/> send no signal references and the saving call throw
    /// after the append is durable, as a host killed between write and publish would. Subscribers catch up on activation or
    /// <see cref="Restart"/>.
    /// </summary>
    public void FailNextPublishAfterAppend(NeuronId publisher) => Volatile.Write(ref _failNextPublish, publisher.ToString());

    /// <summary>
    /// Stops every activation, as a host restart does, keeping the journal, synapses, cursors and reminders; then wakes each
    /// subscriber whose cursor is behind a source's last signal, as the runtime's start-up reconcile does. The loaded generated sources
    /// are forgotten (their aliases leave the registry and <see cref="Synapses"/>), so the next activation of one restores it.
    /// </summary>
    public async Task Restart()
    {
        await Idle().ConfigureAwait(false);
        foreach (var host in _hosts.Values.Where(host => host.IsActive).ToList())
        {
            await Track(host.Deactivate(DeactivationCause.Shutdown)).ConfigureAwait(false);
        }
        foreach (var host in _hosts.Values.ToList())
        {
            if (_hosts.TryRemove(new KeyValuePair<NeuronId, TestNeuronHost>(host.Id, host)))
            {
                Delivery.RemoveSubscriber(host.Id);
                host.Dispose();
            }
        }
        _signalTypes.Clear();
        _sourceAliases.Clear();

        Loader = new DigitalBrain.Runtime.Synapses.UnitLoader();
        LiveBindings = new LiveBindings();
        Synapses = new DigitalBrain.Runtime.Synapses.UnitDeployer(
            _compiler.Value,
            Loader,
            id => Get<ISources>(id),
            id => Get<IUnitDeployment>(id),
            id => Get<IInstalls>(id));
        Resolver = new UnitResolver(
            Loader,
            Source,
            LiveBindings,
            id => Get<ISources>(id),
            id => Get<IUnitDeployment>(id),
            () => _compiler.Value.ContractAbiHash,
            rebuilder: Synapses);

        foreach (var subscriber in Delivery.Behind())
        {
            if (TryHost(subscriber, out var host))
            {
                await Track(host.Activate()).ConfigureAwait(false);
            }
        }
        await Idle().ConfigureAwait(false);
    }

    internal bool TakePublishFault(NeuronId publisher)
    {
        var armed = Volatile.Read(ref _failNextPublish);
        return armed is not null && armed == publisher.ToString() && Interlocked.CompareExchange(ref _failNextPublish, null, armed) == armed;
    }

    /// <summary>The synapses <paramref name="subscriber"/> holds.</summary>
    public IReadOnlyList<Wire> SynapsesOf(NeuronId subscriber) => Delivery.Of(subscriber);

    /// <summary>The last sequence of <paramref name="source"/> that <paramref name="subscriber"/> has reacted to, or null without a synapse.</summary>
    public long? Cursor(NeuronId subscriber, NeuronId source) => Delivery.Cursor(subscriber, source);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var host in _hosts.Values)
        {
            try { await host.Deactivate(DeactivationCause.Shutdown).ConfigureAwait(false); }
            catch (Exception error) when (error is not OutOfMemoryException) { Fail(error); }
            host.Dispose();
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2076", Justification = "UnitNeuron<T> state records are preserved in TestOS.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Dynamic UnitNeuron<T> instantiation is used in JIT simulation.")]
    internal TestNeuronHost Host(NeuronId id)
    {
        if (_hosts.TryGetValue(id, out var host)) { return host; }
        UnitHandle? handle = null;
        if (!_types.TryGetValue(id.Type, out var type))
        {
            handle = Resolver.Resolve(id.Brain, id.Type, UnitView.Live, CancellationToken.None).GetAwaiter().GetResult();
            if (handle is not null)
            {
                type = typeof(UnitNeuron<>).MakeGenericType(handle.StateOf(id.Type));
            }
            else
            {
                throw new InvalidOperationException($"No neuron class is registered for type '{id.Type}'. Call Register<TNeuron>() first.");
            }
        }
        var created = new TestNeuronHost(this, id, type, handle);
        var added = _hosts.GetOrAdd(id, created);
        if (!ReferenceEquals(added, created)) { created.Dispose(); }
        return added;
    }

    // Hosts alias as the unit neuron of record from now on.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "UnitNeuron<T> state records are preserved in TestOS.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Dynamic UnitNeuron<T> instantiation is used in JIT simulation.")]
    internal void ReplaceStateType(string alias, Type record) => _types[alias] = typeof(UnitNeuron<>).MakeGenericType(record);

    // Ends and forgets every host of alias in brain, so the next call constructs the class registered then; state and synapses survive.
    internal async Task DropHosts(BrainId brain, string alias)
    {
        foreach (var host in _hosts.Values.Where(host => host.Id.Brain == brain && host.Id.Type == alias).ToList())
        {
            await Track(host.Deactivate(DeactivationCause.Requested)).ConfigureAwait(false);
            if (_hosts.TryRemove(new KeyValuePair<NeuronId, TestNeuronHost>(host.Id, host)))
            {
                host.Dispose();
            }
        }
    }

    private const string InstallsType = "synapse.installs";

    private const string SourcesType = "synapse.sources";

    internal bool HasHost(NeuronId id) => _hosts.ContainsKey(id);

    internal bool TryHost(NeuronId id, out TestNeuronHost host)
    {
        if (_hosts.TryGetValue(id, out host!)) { return true; }
        try
        {
            host = Host(id);
            return true;
        }
        catch (InvalidOperationException)
        {
            host = null!;
            return false;
        }
    }

    internal T Proxy<T>(NeuronId caller, NeuronId target) where T : class
    {
        if (Transport?.IsRemote(target.Brain) != true)
        {
            _ = Host(target);
        }
        return NeuronProxy.Create<T>(target, new CallerSink(this, caller));
    }

    internal void Fail(Exception error) => _failures.Enqueue(error);

    // Counts the work toward Idle and records the errors nobody else will observe.
    internal Task Track(Task work) => TrackCore(work);

    internal Task<T> Track<T>(Task<T> work)
    {
        _ = TrackCore(work);
        return work;
    }

    private Task TrackCore(Task work)
    {
        lock (_gate)
        {
            if (_outstanding++ == 0) { _quiet = new(TaskCreationOptions.RunContinuationsAsynchronously); }
        }
        _ = work.ContinueWith(_ =>
        {
            lock (_gate)
            {
                if (--_outstanding == 0) { _quiet.TrySetResult(); }
            }
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return work;
    }

    private TestOS Register(Type type)
    {
        if (!typeof(Neuron).IsAssignableFrom(type) || type.IsAbstract) { throw new ArgumentException($"{type.FullName} is not a concrete neuron class.", nameof(type)); }
        var name = type.GetCustomAttribute<NeuronAttribute>(false)?.Type
            ?? throw new ArgumentException($"{type.FullName} has no [Neuron(\"type\")] attribute.", nameof(type));
        return RegisterExplicit(name, type);
    }

    private TestOS RegisterExplicit(string name, Type type)
    {
        if (!typeof(Neuron).IsAssignableFrom(type) || type.IsAbstract) { throw new ArgumentException($"{type.FullName} is not a concrete neuron class.", nameof(type)); }
        var registered = _types.GetOrAdd(name, type);
        if (registered != type) { throw new ArgumentException($"Neuron type '{name}' is already registered for {registered.FullName}.", nameof(type)); }
        DeclarativeReacts.Register(name, type);
        _ = CallMarkers.Predicate(type);
        if (type.Assembly != typeof(Neuron).Assembly) { ScanModuleActions(type.Assembly); }
        return this;
    }

    private void ScanModuleActions(Assembly assembly)
    {
        if (!_scannedModules.TryAdd(assembly, 0)) { return; }
        var actions = IsCacheable(assembly)
            ? AssemblyModuleActions.GetOrAdd(assembly, static a => LoadModuleActions(a))
            : LoadModuleActions(assembly);
        foreach (var action in actions)
        {
            _ = _actions.TryAdd(action.Name, action);
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Module classes are preserved by AotPreservationGenerator.")]
    private static ActionDescriptor[] LoadModuleActions(Assembly assembly)
    {
        var actions = new List<ActionDescriptor>();
        foreach (var moduleType in assembly.GetTypes().Where(static type => type is { IsAbstract: false, IsClass: true } && typeof(DigitalBrain.Modules.Module).IsAssignableFrom(type) && type.IsDefined(typeof(ModuleAttribute), false)))
        {
            try
            {
                actions.AddRange(ModuleManifest.Of(moduleType).Actions);
            }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException) { _ = error; }
        }
        return [.. actions];
    }

    private static bool IsCacheable(Assembly assembly) => !assembly.IsDynamic && !assembly.IsCollectible;

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "TestOS assembly types are preserved by AotPreservationGenerator.")]
    private static IEnumerable<Type> Loadable(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException error) { return error.Types.OfType<Type>(); }
    }

    private static TaskCompletionSource Quiet()
    {
        var quiet = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        quiet.SetResult();
        return quiet;
    }

    // The proxy's sink: stamps the caller, then hands the call to the target's host (or remote transport).
    private sealed class CallerSink(TestOS os, NeuronId? caller) : IInvocationSink
    {
        public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
        {
            if (os.ActivityTap is not { IsEnabled: true } tap)
            {
                using var frame = Hop(target);
                if (os.Transport is { } transport && transport.IsRemote(target.Brain))
                {
                    return await transport.InvokeRemoteAsync(target, Stamp(call), cancellationToken).ConfigureAwait(false);
                }
                return await os.Host(target).Invoke(Stamp(call), cancellationToken).ConfigureAwait(false);
            }

            var sourceNeuron = caller ?? TestCallerAmbient.Instance.Current?.Via;
            var traceId = TestCause.Stamp().TraceId;
            var start = Stopwatch.GetTimestamp();
            try
            {
                JsonElement? result;
                using (Hop(target))
                {
                    result = os.Transport is { } transport && transport.IsRemote(target.Brain)
                        ? await transport.InvokeRemoteAsync(target, Stamp(call), cancellationToken).ConfigureAwait(false)
                        : await os.Host(target).Invoke(Stamp(call), cancellationToken).ConfigureAwait(false);
                }

                tap.Record(new BrainActivityEvent(
                    BrainActivityKind.NeuronInvoke,
                    target.Brain,
                    sourceNeuron,
                    target,
                    call.Contract,
                    call.Method,
                    traceId,
                    (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
                    IsError: false,
                    os.Clock.GetUtcNow()));
                return result;
            }
            catch
            {
                tap.Record(new BrainActivityEvent(
                    BrainActivityKind.NeuronInvoke,
                    target.Brain,
                    sourceNeuron,
                    target,
                    call.Contract,
                    call.Method,
                    traceId,
                    (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
                    IsError: true,
                    os.Clock.GetUtcNow()));
                throw;
            }
        }

        public async Task Post(NeuronId target, RuntimeInvocation call)
        {
            if (os.ActivityTap is not { IsEnabled: true } tap)
            {
                using var frame = Hop(target);
                if (os.Transport is { } transport && transport.IsRemote(target.Brain))
                {
                    await transport.PostRemoteAsync(target, Stamp(call)).ConfigureAwait(false);
                    return;
                }
                await os.Host(target).Post(Stamp(call)).ConfigureAwait(false);
                return;
            }

            var sourceNeuron = caller ?? TestCallerAmbient.Instance.Current?.Via;
            var traceId = TestCause.Stamp().TraceId;
            var start = Stopwatch.GetTimestamp();
            try
            {
                using (Hop(target))
                {
                    if (os.Transport is { } transport && transport.IsRemote(target.Brain))
                    {
                        await transport.PostRemoteAsync(target, Stamp(call)).ConfigureAwait(false);
                    }
                    else
                    {
                        await os.Host(target).Post(Stamp(call)).ConfigureAwait(false);
                    }
                }

                tap.Record(new BrainActivityEvent(
                    BrainActivityKind.NeuronInvoke,
                    target.Brain,
                    sourceNeuron,
                    target,
                    call.Contract,
                    call.Method,
                    traceId,
                    (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
                    IsError: false,
                    os.Clock.GetUtcNow()));
            }
            catch
            {
                tap.Record(new BrainActivityEvent(
                    BrainActivityKind.NeuronInvoke,
                    target.Brain,
                    sourceNeuron,
                    target,
                    call.Contract,
                    call.Method,
                    traceId,
                    (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
                    IsError: true,
                    os.Clock.GetUtcNow()));
                throw;
            }
        }

        public IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
            => StreamInternal(target, call, cancellationToken);

        private async IAsyncEnumerable<JsonElement> StreamInternal(NeuronId target, RuntimeInvocation call, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            using var frame = Hop(target);
            await foreach (var item in os.Host(target).Stream(Stamp(call), cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }

        private IDisposable Hop(NeuronId target)
        {
            var current = TestCallerAmbient.Instance.Current;
            var inside = caller is not null || (current?.Inside ?? false) || (current?.Actor is Actor.Kernel or Actor.Scheduler or Actor.Module);
            var callerClass = caller is { } id ? os.ClassOf(id.Type) : null;
            var component = callerClass is not null ? ComponentRegistry.Of(callerClass) : null;
            return TestCallerAmbient.Instance.Enter(current?.Hop(via: caller ?? current.Via, inside: inside, component: component, from: caller, fromClass: callerClass));
        }

        private RuntimeInvocation Stamp(RuntimeInvocation call) => call with { Behavior = caller?.ToString() ?? string.Empty };
    }

    private sealed class TestNeuronProxies(TestOS os) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);
    }

    private sealed class TestOSBrain(TestOS os, BrainId brain) : IBrain
    {
        public BrainId Id => brain;

        public T Get<T>() where T : class => Get<T>(BrainAddress.IdOf(brain, typeof(T)));

        public T Get<T>(string key) where T : class => Get<T>(BrainAddress.IdOf(brain, typeof(T), key));

        public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);

        public async ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
        {
            ArgumentNullException.ThrowIfNull(signal);
            ct.ThrowIfCancellationRequested();
            var publisher = TestCallerAmbient.Instance.Current?.Via is { } via && via.Brain == brain
                ? via
                : new NeuronId(brain, DigitalBrain.Brains.IBrain.Type, "main");
            if (signal.GetType().IsDefined(typeof(EphemeralSignalAttribute), inherit: false))
            {
                os.Listeners.Offered(publisher, [signal]);
                return;
            }

            var (traceId, causationId) = TestCause.Stamp();
            var journal = (IBrainJournal)os.Journal(brain);
            var start = Stopwatch.GetTimestamp();
            var commit = new Commit(publisher, State: null, [signal], Cursor: null, new Stamp(traceId, causationId));
            var result = await journal.Append(commit, ct).ConfigureAwait(false);
            if (os.ActivityTap is { IsEnabled: true } tap)
            {
                tap.Record(new BrainActivityEvent(
                    BrainActivityKind.SignalPublished,
                    brain,
                    publisher,
                    publisher,
                    SignalAliases.Of(signal),
                    Method: null,
                    traceId,
                    (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
                    IsError: false,
                    os.Clock.GetUtcNow()));
            }
            await os.Delivery.NudgeFor(brain).Appended(publisher, result.Journaled(commit), result.FirstPosition, ct).ConfigureAwait(false);
        }

        public IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(string? from = null, CancellationToken ct = default)
            where TSignal : Signal
            => BrainSignalStream.On<TSignal>(os.Journal(brain), from, ct);

        public IAsyncEnumerable<BrainEvent<Signal>> On(Type[] signalTypes, string? from = null, CancellationToken ct = default)
            => BrainSignalStream.On(os.Journal(brain), signalTypes, from, ct);
    }

    private sealed class TestScriptRunnerFallback(IServiceProvider inner) : IServiceProvider
    {
        public object? GetService(Type serviceType)
            => inner.GetService(serviceType)
               ?? (serviceType == typeof(DigitalBrain.Scripting.ISimulatedScriptRunner)
                   ? DigitalBrain.Runtime.Synapses.SimulationScriptRunner.Instance
                   : null);
    }

    /// <summary>Binds <paramref name="fake"/> as the <c>[Capability]</c> contract <typeparamref name="TCapability"/> named <paramref name="name"/>.</summary>
    /// <exception cref="ArgumentException">The contract is not a <c>[Capability]</c> interface, or the (contract, name) pair is already bound.</exception>
    public TestOS With<TCapability>(string name, TCapability fake) where TCapability : class
    {
        Capabilities.Bind(name, fake);
        return this;
    }

    /// <summary>Binds <paramref name="fake"/> as <typeparamref name="TCapability"/> under the capability's own name.</summary>
    /// <exception cref="ArgumentException">The contract is not a <c>[Capability]</c> interface, or it is already bound under that name.</exception>
    public TestOS With<TCapability>(TCapability fake) where TCapability : class
        => With(CapabilityFakes.IdOf(typeof(TCapability)).Name, fake);

    /// <summary>Removes the fake bound as <typeparamref name="TCapability"/> named <paramref name="name"/>; a slot bound to it then fails closed.</summary>
    public TestOS Without<TCapability>(string name) where TCapability : class
    {
        _ = Capabilities.Unbind<TCapability>(name);
        return this;
    }

    private sealed class EmptyServices : IServiceProvider
    {
        internal static readonly EmptyServices Instance = new();

        public object? GetService(Type serviceType) => null;
    }
}
