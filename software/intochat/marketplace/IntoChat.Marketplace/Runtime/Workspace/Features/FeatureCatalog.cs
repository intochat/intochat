using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using IntoChat.BrainHost.Runtime;
using IntoChat.Host.Kernel;
using IntoChat.Host.Orleans;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Software;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

public sealed class FeatureCatalog : IHostedAppTypes
{
    internal static readonly ActivitySource Telemetry = new("IntoChat.Modules.Apps.Features");

    private static readonly ConcurrentDictionary<Type, Func<SoftwareAppPackage>> RegisteredScreenBundles = new();
    private static readonly ConcurrentDictionary<Type, SoftwareDescriptor> RegisteredDescriptors = new();

    private readonly Assembly[] _modules;
    private readonly Func<string, bool>? _isNeuronTypeHosted;
    private readonly Func<Type, bool>? _isContractHosted;
    private readonly HashSet<string> _skillOwnedScreens;
    private readonly Lazy<Loaded> _loaded;

    internal FeatureCatalog(Assembly? modules) : this(modules is null ? [] : [modules]) { }

    public FeatureCatalog(
        IEnumerable<Assembly> modules,
        Func<string, bool>? isNeuronTypeHosted = null,
        Func<Type, bool>? isContractHosted = null,
        IEnumerable<string>? experienceOwnedScreens = null)
    {
        _modules = [.. (modules ?? []).Where(a => a is not null).Distinct()];
        _isNeuronTypeHosted = isNeuronTypeHosted;
        _isContractHosted = isContractHosted;
        _skillOwnedScreens = new(
            (experienceOwnedScreens ?? [])
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Select(static s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);
        _loaded = new(Load);
    }

    public static void RegisterDescriptor(SoftwareDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.SoftwareType is not null)
        {
            RegisteredDescriptors[descriptor.SoftwareType] = descriptor;
        }

        foreach (var screen in descriptor.Screens)
        {
            ScreenOperationsCatalog.RegisterScreenType(screen.ScreenType);
        }
    }

    public static void RegisterScreen(Type screenType, Func<SoftwareAppPackage> bundleFactory)
    {
        ArgumentNullException.ThrowIfNull(screenType);
        ArgumentNullException.ThrowIfNull(bundleFactory);
        RegisteredScreenBundles[screenType] = bundleFactory;
        ScreenOperationsCatalog.RegisterScreenType(screenType);
    }

    internal static FeatureCatalog From(IServiceProvider services)
    {
        var inventory = services.GetService<IntoChat.Host.Modules.ModuleInventory>();
        var registered = (inventory?.ModuleAssemblies() ?? []).ToList();
        if (!registered.Contains(typeof(IntoChat.Marketplace.MarketplacePackage).Assembly)) { registered.Insert(0, typeof(IntoChat.Marketplace.MarketplacePackage).Assembly); }
        var hosted = services.GetService<IHostedNeuronTypes>();
        Func<string, bool>? isHosted = hosted is not null ? hosted.IsHosted : null;
        Func<Type, bool>? isContractHosted = hosted is not null ? hosted.IsContractHosted : null;
        var skillOwnedScreens = services.GetServices<BuiltInSkillRegistration>()
            .SelectMany(static reg => reg?.Bundle?.Manifest?.ScreenAppKeys ?? [])
            .Where(static key => !string.IsNullOrWhiteSpace(key))
            .Select(static key => key.Trim());
        return new(registered, isHosted, isContractHosted, skillOwnedScreens);
    }

    public bool IsHostLoaded(string appKey)
    {
        if (string.IsNullOrWhiteSpace(appKey)) { return false; }
        var name = IntoChat.Host.Primitives.AppRef.TryParse(appKey, out var app)
            ? app.Name
            : !appKey.Contains('/', StringComparison.Ordinal) ? appKey : null;
        return name is not null && IsCompiledHostApp(name);
    }

    public Task<SoftwareAppPackage?> Find(string owner, string name)
        => Task.FromResult(_loaded.Value.Bundles.GetValueOrDefault((owner, name)));

    public Task<bool> IsOwner(string publisher)
        => Task.FromResult(
            string.Equals(publisher, BuiltInSoftware.Publisher, StringComparison.OrdinalIgnoreCase)
            || _loaded.Value.Bundles.Keys.Any(key => key.Owner == publisher));

    public Task<IReadOnlyList<MarketplaceListing>> Listings()
        => Task.FromResult<IReadOnlyList<MarketplaceListing>>([.. _loaded.Value.Bundles
            .Where(entry => !IsSkillOwnedScreen(entry.Key.Name))
            .Select(entry => new MarketplaceListing(
                entry.Key.Owner, new AppSource.Shipped(), entry.Key.Name,
                entry.Value.Manifest.Title, entry.Value.Manifest.Description, entry.Value.Version, entry.Value.Manifest.Icon, entry.Value.Manifest.Requires))]);

    internal Assembly? Origin(string owner, string name) => _loaded.Value.Origins.GetValueOrDefault((owner, name));

    internal bool IsCompiledHostApp(string name)
        => !string.IsNullOrWhiteSpace(name) && _loaded.Value.Origins.ContainsKey((BuiltInSoftware.Publisher, name));

    public Task<AppAvailability> Availability(string owner, string name)
        => Task.FromResult(_loaded.Value.Availabilities.GetValueOrDefault((owner, name), AppAvailability.Ready.Instance));

    public Task<IReadOnlyList<(string Publisher, string Name)>> BootSet()
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (owner, name) in _loaded.Value.Origins.Keys)
        {
            if (owner != BuiltInSoftware.Publisher || IsSkillOwnedScreen(name)) { continue; }
            if (_loaded.Value.Availabilities.GetValueOrDefault((owner, name), AppAvailability.Ready.Instance) is not AppAvailability.Ready) { continue; }
            names.Add(name);
        }
        foreach (var root in BuiltInSoftware.Roots) { names.Add(root); }
        return Task.FromResult<IReadOnlyList<(string Publisher, string Name)>>([.. names.Select(name => (BuiltInSoftware.Publisher, name))]);
    }

    private bool IsSkillOwnedScreen(string name)
        => _skillOwnedScreens.Contains(name) && !BuiltInSoftware.Roots.Contains(name);

    internal Task<IReadOnlyDictionary<(string Owner, string Name), SoftwareAppPackage>> Bundles() => Task.FromResult(_loaded.Value.Bundles);

    internal static IEnumerable<(string Owner, SoftwareAppPackage Bundle, Assembly Origin, Type AppType)> DiscoverScreens(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var emitted = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (type, factory) in RegisteredScreenBundles.OrderBy(static kv => kv.Key.FullName, StringComparer.Ordinal))
        {
            if (type.Assembly != assembly) { continue; }
            var bundle = factory();
            if (bundle.Name.Length == 0 || !emitted.Add(bundle.Name)) { continue; }
            ScreenOperationsCatalog.RegisterScreenType(type);
            yield return (BuiltInSoftware.Publisher, bundle with { CompiledType = bundle.CompiledType ?? type.AssemblyQualifiedName }, assembly, type);
        }

        foreach (var descriptor in RegisteredDescriptors.Values.Where(d => d.SoftwareType?.Assembly == assembly))
        {
            foreach (var screen in descriptor.Screens)
            {
                if (screen.AppName.Length == 0 || !emitted.Add(screen.AppName)) { continue; }
                ScreenOperationsCatalog.RegisterScreenType(screen.ScreenType);
                yield return (BuiltInSoftware.Publisher, ResolveScreenBundle(screen), assembly, screen.ScreenType);
            }
        }
    }

    private static SoftwareAppPackage ResolveScreenBundle(ScreenDescriptor screen)
    {
        var overlay = screen.BundleAccessor?.Invoke() as SoftwareAppPackage
            ?? new SoftwareAppPackage(
                screen.AppName,
                "1.0.0",
                new SoftwareScreenSpec(
                    screen.Title,
                    screen.Description,
                    [],
                    [],
                    [],
                    Icon: screen.Icon,
                    Dock: screen.Dock,
                    Studio: screen.IsStudio,
                    Category: screen.Category,
                    Launch: (IntoChat.UI.AppLaunch)screen.LaunchMode),
                string.Empty,
                new Dictionary<string, string>(StringComparer.Ordinal),
                screen.ScreenType.AssemblyQualifiedName);
        return overlay with { CompiledType = overlay.CompiledType ?? screen.ScreenType.AssemblyQualifiedName };
    }

    private Loaded Load()
    {
        using var load = Telemetry.StartActivity("features.load");
        var bundles = new SortedDictionary<(string Owner, string Name), SoftwareAppPackage>();
        var origins = new Dictionary<(string Owner, string Name), Assembly>();
        var availabilities = new Dictionary<(string Owner, string Name), AppAvailability>();
        var twice = new HashSet<(string Owner, string Name)>();
        foreach (var moduleAssembly in _modules)
        {
            foreach (var discovered in DiscoverScreens(moduleAssembly))
            {
                AddDiscovered(discovered, bundles, origins, availabilities, twice);
            }
        }
        load?.SetTag("features.count", bundles.Count);
        return new(bundles, origins, availabilities);
    }

    private void AddDiscovered(
        (string Owner, SoftwareAppPackage Bundle, Assembly Origin, Type AppType) discovered,
        SortedDictionary<(string Owner, string Name), SoftwareAppPackage> bundles,
        Dictionary<(string Owner, string Name), Assembly> origins,
        Dictionary<(string Owner, string Name), AppAvailability> availabilities,
        HashSet<(string Owner, string Name)> twice)
    {
        var key = (discovered.Owner, discovered.Bundle.Name);
        if (twice.Contains(key)) { return; }
        if (bundles.ContainsKey(key))
        {
            bundles.Remove(key);
            origins.Remove(key);
            availabilities.Remove(key);
            twice.Add(key);
            return;
        }
        bundles[key] = discovered.Bundle;
        origins[key] = discovered.Origin;
        availabilities[key] = AppAvailability.Evaluate(discovered.AppType, _isNeuronTypeHosted, _isContractHosted);
    }

    private sealed record Loaded(
        IReadOnlyDictionary<(string Owner, string Name), SoftwareAppPackage> Bundles,
        IReadOnlyDictionary<(string Owner, string Name), Assembly> Origins,
        IReadOnlyDictionary<(string Owner, string Name), AppAvailability> Availabilities);
}

public sealed class FeatureLoader(IServiceProvider plain)
{
    public Task<AppSnapshot> Create(string brain, string name, SoftwareAppPackage bundle, AppOrigin origin, AppInstallReceipt installation, CancellationToken ct)
        => AppIn(brain, name).Import(bundle with { Name = name }, origin, installation).WaitAsync(ct);

    public async Task<AppSnapshot> Load(string brain, string name, SoftwareAppPackage bundle, AppOrigin origin, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(origin);
        using var span = FeatureCatalog.Telemetry.StartActivity("feature.assign");
        span?.SetTag("feature.brain", brain);
        span?.SetTag("feature.owner", origin.Publisher);
        span?.SetTag("feature.name", name);
        span?.SetTag("feature.version", bundle.Version);
        var target = AppIn(brain, name);
        var named = bundle with { Name = name };
        var held = origin with { Version = bundle.Version };
        return (await target.Read().WaitAsync(ct)).Manifest.Title.Length == 0
            ? await target.Import(named, held).WaitAsync(ct)
            : await target.Replace(named, held).WaitAsync(ct);
    }

    private IApp AppIn(string brain, string name)
    {
        var app = IntoChat.Host.Primitives.AppRef.Of(new BrainId(brain), name);
        return plain.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
            ? proxies.Get<IApp>(app.Neuron)
            : SiloNeurons.Get<IApp>(plain, app.Neuron);
    }
}

public static partial class ShippedInstall
{
    public static async Task Missing(
        FeatureCatalog catalog, FeatureLoader loader, string brainId,
        Func<string, Task<AppSnapshot>> read, Action<Exception, string>? failed, CancellationToken ct, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(read);
        foreach (var (publisher, name) in await catalog.BootSet())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if ((await read(name).WaitAsync(ct)).Manifest.Title.Length > 0) { continue; }
                var bundle = await catalog.Find(publisher, name)
                    ?? throw new InvalidOperationException($"{publisher}/{name} is not in the catalog.");
                await loader.Load(brainId, name, bundle, new AppOrigin(publisher, new AppSource.Shipped(), name, bundle.Version), ct);
            }
            catch (Exception error) when (error is not OperationCanceledException && !ct.IsCancellationRequested)
            {
                if (logger is not null) { LogInstallFailed(logger, error, publisher, name); }
                failed?.Invoke(error, $"{publisher}/{name}");
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed installing shipped app '{Publisher}/{Name}'.")]
    private static partial void LogInstallFailed(ILogger logger, Exception error, string publisher, string name);
}
