using System.Collections.Concurrent;
using System.Reflection;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Broker;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Contracts;
using DigitalBrain.Hosting;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Testing;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Kernel.Composition;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Kernel.Tests.E2E.Policies;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Views;
using IntoChat.Aspire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Runtime;
using Orleans.Serialization.Cloning;
using IntoChat.OS.Modules.Identity;

namespace IntoChat.OS.Kernel.Tests.E2E;

[CollectionDefinition(nameof(ProductHostCollection))]
public sealed class ProductHostCollection : ICollectionFixture<ProductHostFixture>;

public sealed class ProductHostFixture : IAsyncLifetime
{
    private readonly FakeStorage _storage = new("Workspace Disk");
    private readonly SingleStorageConnections _connections;
    private IInProcessHost? _host;
    private int _counter;

    public ProductHostFixture()
    {
        _storage.AddFolder(_storage.Root, "projects");
        _connections = new SingleStorageConnections("local-disk", "Workspace Disk", _storage);
    }

    public IServiceProvider Services => (_host ?? throw new InvalidOperationException("Silo host is not started.")).Services;

    public DigitalBrain.Access.EdgeAuthority Edge => Services.GetRequiredService<DigitalBrain.Access.EdgeAuthority>();

    public IReadOnlyList<(BrainId Brain, string ConnectionKey, string CallerApp)> BoundStorageCalls => _connections.BoundCalls;

    public string NewBrain(string prefix)
        => $"{prefix}{Interlocked.Increment(ref _counter)}";

    public async ValueTask InitializeAsync()
    {
        var signalAssemblies = new[]
        {
            typeof(DigitalBrain.Signal).Assembly,
            typeof(ProductHostTestModule).Assembly,
            typeof(ChargesTestModule).Assembly,
            typeof(AppsModule).Assembly,
            typeof(IntoChat.OS.Apps.Settings.SettingsApp).Assembly,
            typeof(IApp).Assembly,
            typeof(AuthorityPlainNeurons).Assembly,
            typeof(IConnectionRequests).Assembly,
            typeof(AIModule).Assembly,
            typeof(IMemory).Assembly,
            typeof(AspireModule).Assembly,
            typeof(IAspire).Assembly,
            typeof(FlutterModule).Assembly,
            typeof(IView).Assembly,
        }.Distinct().ToArray();

        var factory = new LocalSiloHostFactory(
            new BrainStorageRegistration(signalAssemblies),
            services =>
            {
                services.AddSingleton<ICapabilityConnections>(_connections);
                services.TryAddSingleton(TimeProvider.System);
                services.AddNeuronProxies();
                services.TryAddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder());
            });

        _host = await factory.Start(
            new InProcessHostOptions
            {
                Modules =
                [
                    typeof(ProductHostTestModule),
                    typeof(ChargesTestModule),
                    typeof(AppsModule),
                    typeof(IntoChat.OS.Apps.ShippedShellAppsModule),
                    typeof(IntoChat.OS.Modules.UI.UiModule),
                    typeof(IntoChat.OS.Modules.Runs.RunsModule),
                    typeof(IntoChat.OS.Modules.Authoring.AuthoringModule),
                    typeof(IntoChat.OS.Modules.Diagnostics.DiagnosticsModule),
                    typeof(AuthorityPlainNeurons),
                    typeof(AIModule),
                    typeof(AspireModule),
                    typeof(FlutterModule),
                ],
            },
            CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    private static readonly (string Type, string Key)[] SettingsSubScreens =
    [
        ("settings.general", "general"),
        ("settings.devices", "devices"),
        ("settings.connections", "connections"),
        ("settings.models", "models"),
        ("settings.workspace", "workspace"),
        ("settings.apps", "apps"),
    ];

    // An attached app runs outside the silo, so its calls to a child screen carry the parent stamp a hosted parent would get:
    // a child screen takes commands only from its parent.
    private sealed class FromParentScreen(IScreen inner, DigitalBrain.Access.EdgeAuthority edge, BrainId brain, NeuronId parent) : IScreen
    {
        private IDisposable AsParent() => edge.Enter(edge.RelayedPerson(brain.Value, brain.Value, brain, via: parent));

        public async Task<DigitalBrain.Units.PublishedView?> Open() { using (AsParent()) { return await inner.Open(); } }
        public async Task<DigitalBrain.Units.PublishedView?> Read(string? alias = null) { using (AsParent()) { return await inner.Read(alias); } }
        public async Task Request(string signal, System.Text.Json.JsonElement? args = null) { using (AsParent()) { await inner.Request(signal, args); } }
        public async Task Dispatch(DigitalBrain.UI.Command command) { using (AsParent()) { await inner.Dispatch(command); } }
        public async Task<DigitalBrain.Units.PublishedView?> ReadChild(string path) { using (AsParent()) { return await inner.ReadChild(path); } }
    }

    public TApp AttachSilo<TApp>(string brain) where TApp : class
        => AttachSilo(Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<TApp>(Services), brain);

    public TApp AttachSilo<TApp>(TApp app, string brain) where TApp : class
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app is Neuron neuron)
        {
            var brainId = new BrainId(brain);
            var neuronType = typeof(TApp).Name.ToLowerInvariant();
            var id = new NeuronId(brainId, neuronType, neuronType);
            var context = new FakeNeuronContext(id, Services);

            // Only a neuron type the silo hosts answers an optional slot; the rest stay unbound, as on a runtime without them.
            // This app runs in the test host, not as a silo grain. Its calls to its own [Internal] sub-neurons go as the
            // person relayed through app.ino from inside the cluster, which is the caller a real app.ino grain gives them.
            var inoScreen = new NeuronId(brainId, "app.ino", "default");
            void RegisterProxy<T>(string key, bool hosted = false, bool viaInoScreen = false) where T : class
            {
                try
                {
                    var type = PlainNeuronContracts.TypeOf(typeof(T))
                        ?? typeof(T).GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type
                        ?? typeof(T).GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias
                        ?? typeof(T).Name.ToLowerInvariant();
                    var neuronId = new NeuronId(brainId, type, key);
                    var proxy = SiloNeurons.Get<T>(Services, neuronId);
                    if (viaInoScreen)
                    {
                        proxy = InsideClusterRelay<T>.Wrap(proxy, () => Edge.Enter(Edge.RelayedPerson(brain, brain, brainId, via: inoScreen, conversation: null, inside: true)));
                    }
                    context.Proxies.Register(neuronId, proxy);
                    if (hosted) { context.RegisterClass(type, typeof(T)); }
                }
                catch
                {
                }
            }

            RegisterProxy<IntoChat.OS.Modules.Apps.IUserSettings>("settings", hosted: true);
            RegisterProxy<IntoChat.OS.Modules.Apps.IUserSettings>("default", hosted: true);
            RegisterProxy<IntoChat.OS.Modules.Apps.IProfile>("profile", hosted: true);
            RegisterProxy<IntoChat.OS.Modules.Apps.IProfile>("default", hosted: true);
            RegisterProxy<IntoChat.OS.Modules.Apps.IDesktopRecords>(IntoChat.OS.Modules.Apps.IDesktopRecords.Key);
            RegisterProxy<IntoChat.OS.Modules.Apps.IInoRecords>("apps/ino/records");
            RegisterProxy<IntoChat.OS.Modules.Apps.ISynapseStudio>("ino/synapses");
            RegisterProxy<IntoChat.OS.Modules.Apps.IData>("ino/data");
            RegisterProxy<IntoChat.OS.Modules.ArtCraft.IArtCraftStudio>("artcraft");
            RegisterProxy<IntoChat.OS.Modules.Apps.IArtCraftEngine>("apps/artcraft-engine", hosted: true);
            RegisterProxy<IntoChat.OS.Modules.Apps.IArtCraftEngine>("default");
            RegisterProxy<IntoChat.OS.Modules.AI.Agents.ILegacyAgent>("ino/conversations/default");
            RegisterProxy<IntoChat.OS.Modules.AI.Agents.ILegacyAgent>("ino/conversations/main");
            RegisterProxy<IntoChat.OS.Modules.AI.Agents.ILegacyAgent>("default");
            RegisterProxy<IAspire>("aspire");
            RegisterProxy<IAspire>("default");
            RegisterProxy<IMemory>("memory");
            RegisterProxy<IMemory>("default");
            RegisterProxy<IntoChat.OS.Apps.Ino.Contracts.IInoMessengerStore>(IntoChat.OS.Apps.Ino.InoMessengerStore.DefaultKey, hosted: true, viaInoScreen: true);
            RegisterProxy<IntoChat.OS.Apps.Ino.Contracts.IInoModelRuntime>(IntoChat.OS.Apps.Ino.InoModelRuntime.DefaultKey, hosted: true, viaInoScreen: true);
            RegisterProxy<IntoChat.OS.Apps.Ino.Contracts.IInoSpecialistsSquads>(IntoChat.OS.Apps.Ino.InoSpecialistsSquads.DefaultKey, hosted: true, viaInoScreen: true);
            RegisterProxy<IntoChat.OS.Apps.Ino.Contracts.IInoPrPreviewDrawer>(IntoChat.OS.Apps.Ino.InoPrPreviewDrawer.DefaultKey, hosted: true, viaInoScreen: true);
            RegisterProxy<IntoChat.OS.Apps.Ino.Contracts.IInoWorkspaceTools>(IntoChat.OS.Apps.Ino.InoWorkspaceTools.DefaultKey, hosted: true, viaInoScreen: true);

            // Settings composes five bounded sub-screens as its children; each is a real neuron on the silo.
            if (app is IntoChat.OS.Apps.Settings.SettingsApp)
            {
                foreach (var (type, key) in SettingsSubScreens)
                {
                    var childId = new NeuronId(brainId, type, ScreenExtensions.ChildAddress(id, key));
                    context.Proxies.Register<IScreen>(childId, new FromParentScreen(SiloNeurons.Get<IScreen>(Services, childId), Edge, brainId, id));
                }
            }

            var component = DigitalBrain.Components.ComponentRegistry.Of(typeof(TApp)) ?? new DigitalBrain.Components.ComponentId(neuronType);
            context.Bindings = DigitalBrain.Components.Slots.Resolve(brainId, component, DigitalBrain.Components.ComponentManifests.SlotsOf(typeof(TApp)), installed: null);
            NeuronAttachment.Attach(neuron, context);
            NeuronAttachment.Activate(neuron, CancellationToken.None).GetAwaiter().GetResult();
        }
        return app;
    }

    public async Task PublishAppViewToSiloAsync(string brain, string appName, View? side, View main)
    {
        ArgumentNullException.ThrowIfNull(main);
        var appKey = IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(brain), appName).Key;
        if (side is not null)
        {
            var sideNeuron = SiloNeurons.Get<IView>(Services, appKey + "/side");
            await sideNeuron.Publish(1, side);
        }
        var mainNeuron = SiloNeurons.Get<IView>(Services, appKey + "/view");
        await mainNeuron.Publish(1, main);
    }

    // Runs each call of T with the caller enter() sets, for the whole call including its awaited result.
    private class InsideClusterRelay<T> : DispatchProxy where T : class
    {
        private T _inner = null!;
        private Func<IDisposable> _enter = null!;

        public static T Wrap(T inner, Func<IDisposable> enter)
        {
            var proxy = Create<T, InsideClusterRelay<T>>();
            var relay = (InsideClusterRelay<T>)(object)proxy;
            relay._inner = inner;
            relay._enter = enter;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            var returns = targetMethod.ReturnType;
            if (returns == typeof(Task)) { return Run(targetMethod, args); }
            if (returns.IsGenericType && returns.GetGenericTypeDefinition() == typeof(Task<>))
            {
                return typeof(InsideClusterRelay<T>).GetMethod(nameof(RunOf), BindingFlags.NonPublic | BindingFlags.Instance)!
                    .MakeGenericMethod(returns.GetGenericArguments()[0]).Invoke(this, [targetMethod, args]);
            }

            using (_enter()) { return targetMethod.Invoke(_inner, args); }
        }

        private async Task Run(MethodInfo method, object?[]? args)
        {
            using (_enter()) { await ((Task)method.Invoke(_inner, args)!).ConfigureAwait(false); }
        }

        private async Task<TResult> RunOf<TResult>(MethodInfo method, object?[]? args)
        {
            using (_enter()) { return await ((Task<TResult>)method.Invoke(_inner, args)!).ConfigureAwait(false); }
        }
    }

    [DigitalBrain.Modules.Module("product.host.e2e")]
    private sealed class ProductHostTestModule : DigitalBrain.Modules.Module
    {
        public static ModuleManifest Manifest { get; } = new(
            Provides: [],
            Requires: [],
            Needs: [],
            Settings: [],
            Secrets: []);
    }

    private sealed class SingleStorageConnections(string key, string label, IStorage storage) : ICapabilityConnections
    {
        private readonly List<(BrainId Brain, string ConnectionKey, string CallerApp)> _boundCalls = [];

        public IReadOnlyList<(BrainId Brain, string ConnectionKey, string CallerApp)> BoundCalls => _boundCalls;

        public Task<IReadOnlyList<BrainConnection>> ListInOrder(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<BrainConnection>>(
                [new BrainConnection(key, label, true, [Capability.Storage.V1], null)]);

        public Task<TCapability> Bind<TCapability>(BrainId brain, string connectionKey, string callerApp, CancellationToken ct = default)
            where TCapability : class
        {
            _boundCalls.Add((brain, connectionKey, callerApp));
            return Task.FromResult((TCapability)(object)storage);
        }

        public Task RequestConnection(BrainId brain, CapabilityId capability, string callerApp, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
