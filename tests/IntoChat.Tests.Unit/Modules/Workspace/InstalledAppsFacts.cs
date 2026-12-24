using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Kernel;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.UI;
using IntoChat.Units;
using IntoChat.Apps.Gallery;
using IntoChat.Apps.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Apps.Tests.Unit;

public sealed class InstalledAppsFacts
{
    private sealed class FakeBrainObserver(params BrainInstance[] instances) : IBrainObserver
    {
        public async IAsyncEnumerable<BrainInstance> Instances<TInterface>([EnumeratorCancellation] CancellationToken cancellationToken = default)
            where TInterface : class
        {
            await Task.Yield();
            foreach (var instance in instances)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return instance;
            }
        }

        public IAsyncEnumerable<BrainInstance> Instances(string? typeName, CancellationToken cancellationToken = default)
            => Instances<object>(cancellationToken);

        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult<BrainType[]>([]);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<SignalDelivery>();
        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<JsonElement?>(null);
    }

    private sealed class FakeNeuronProxies(IReadOnlyDictionary<string, IApp> apps) : INeuronProxies
    {
        public TInterface Get<TInterface>(string key) where TInterface : class
            => typeof(TInterface) == typeof(IApp) && (apps.TryGetValue(key, out var app) || apps.TryGetValue("local/" + key, out app))
                ? (TInterface)app
                : throw new KeyNotFoundException($"No fake neuron for {typeof(TInterface).Name} '{key}'.");

        public TInterface Get<TInterface>(NeuronId id) where TInterface : class
            => Get<TInterface>(id.Key);
    }

    private class FakeAppProxy : DispatchProxy
    {
        public AppSnapshot Snapshot { get; set; } = null!;
        public int ReadCount { get; private set; }

        public static (IApp Proxy, FakeAppProxy State) Create(AppSnapshot snapshot)
        {
            var proxy = DispatchProxy.Create<IApp, FakeAppProxy>();
            var state = (FakeAppProxy)(object)proxy;
            state.Snapshot = snapshot;
            return (proxy, state);
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IApp.Read))
            {
                ReadCount++;
                return Task.FromResult(Snapshot);
            }
            throw new NotSupportedException($"Unexpected call to {targetMethod?.Name}");
        }
    }

    private static AppSnapshot SnapshotFor(string name, SoftwareScreenSpec manifest)
        => new(name, manifest, "", new(), new(), new(), "1.0.0", default, [], []);

    [Fact]
    public async Task ListMergesCompiledRuntimeAndUnitsExcludesServicesAndHeadlessAndSkipsCompiledGrainReads()
    {
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(
            IntoChat.Tests.TestEdge.Authority.Person("local", "local", new BrainId("local")));
        RuntimeHelpers.RunModuleConstructor(typeof(SettingsApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(GalleryApp).Assembly.ManifestModule.ModuleHandle);
        RuntimeHelpers.RunModuleConstructor(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly.ManifestModule.ModuleHandle);

        var brainId = new BrainId("local");
        var (notesAppProxy, notesApp) = FakeAppProxy.Create(SnapshotFor("notes", new SoftwareScreenSpec(
            Title: "Quick Notes",
            Description: "Personal scratchpad",
            Operations: [],
            Settings: [],
            Slots: [],
            Icon: "file-text",
            Category: "Workspace",
            Launch: AppLaunch.Windowed)));
        var (headlessAppProxy, _) = FakeAppProxy.Create(SnapshotFor("bg-sync", new SoftwareScreenSpec(
            Title: "Background Sync",
            Description: "Headless worker",
            Operations: [],
            Settings: [],
            Slots: [],
            Headless: true)));
        var (compiledInoAppProxy, compiledInoApp) = FakeAppProxy.Create(SnapshotFor("ino", new SoftwareScreenSpec(
            Title: "Should Not Be Read",
            Description: "",
            Operations: [],
            Settings: [],
            Slots: [])));

        var notesKey = IntoChat.Host.Primitives.AppRef.Of(brainId, "notes").Key;
        var headlessKey = IntoChat.Host.Primitives.AppRef.Of(brainId, "bg-sync").Key;
        var inoKey = IntoChat.Host.Primitives.AppRef.Of(brainId, "ino").Key;

        var catalog = new FeatureCatalog([typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly, typeof(SettingsApp).Assembly, typeof(GalleryApp).Assembly]);
        var proxies = new FakeNeuronProxies(new Dictionary<string, IApp>(StringComparer.Ordinal)
        {
            [notesKey] = notesAppProxy,
            [headlessKey] = headlessAppProxy,
            [inoKey] = compiledInoAppProxy,
        });
        var now = DateTimeOffset.UtcNow;
        var observer = new FakeBrainObserver(
            new BrainInstance("app", notesKey, now, null),
            new BrainInstance("app", headlessKey, now, null),
            new BrainInstance("app", inoKey, now, null));

        var sp = new ServiceCollection()
            .AddSingleton(catalog)
            .AddSingleton<INeuronProxies>(proxies)
            .AddSingleton<IBrainObserver>(observer)
            .BuildServiceProvider();

        await using var os = TestHost.Local(o => o.Services = sp);
        os.Register<InstalledAppsNeuron>();

        var installed = os.Get<IInstalledApps>(new NeuronId(brainId, "apps.installed", IInstalledApps.DefaultKey));
        var tiles = await installed.List();

        // Excludes ShippedApps.Services ("desktop") and Headless ("bg-sync")
        Assert.DoesNotContain(tiles, t => t.Id == "desktop");
        Assert.DoesNotContain(tiles, t => t.Id == "bg-sync");

        // Compiled apps include standalone and [Screen] + Bundle entries ("settings", "marketplace", "media", "ino")
        var settings = Assert.Single(tiles, t => t.Id == "settings");
        Assert.Equal("Settings", settings.Title);
        Assert.Equal("System", settings.Category);
        Assert.Equal(5, settings.Dock);
        Assert.Equal("compiled", settings.Kind);

        Assert.DoesNotContain(tiles, t => t.Id == "creative-studio");
        Assert.DoesNotContain(tiles, t => t.Id == "artcraft");

        var media = Assert.Single(tiles, t => t.Id == "media");
        Assert.Equal("Gallery", media.Title);
        Assert.Equal("Workspace", media.Category);
        Assert.Null(media.Dock);
        Assert.Equal(AppLaunch.Maximized, media.Launch);
        Assert.Equal("compiled", media.Kind);

        var linear = Assert.Single(tiles, t => t.Id == "linear");
        Assert.Equal("Linear", linear.Title);
        Assert.Equal("compiled", linear.Kind);

        // Runtime app appears once with Kind == "runtime"
        var notes = Assert.Single(tiles, t => t.Id == "notes");
        Assert.Equal("Quick Notes", notes.Title);
        Assert.Equal("file-text", notes.Icon);
        Assert.Equal("Workspace", notes.Category);
        Assert.Equal("runtime", notes.Kind);
        Assert.Equal(1, notesApp.ReadCount);

        // Compiled IDs are skipped during runtime IApp grain reads (0 grain hops for "ino")
        Assert.Equal(0, compiledInoApp.ReadCount);
        var ino = Assert.Single(tiles, t => t.Id == "ino");
        Assert.Equal("compiled", ino.Kind);
        Assert.Equal(1, ino.Dock);

        // Docked apps come first in Dock order
        var docked = tiles.Where(t => t.Dock is not null).ToArray();
        Assert.True(docked.Length >= 3);
        for (var i = 1; i < docked.Length; i++)
        {
            Assert.True(docked[i - 1].Dock <= docked[i].Dock);
        }
    }
}
