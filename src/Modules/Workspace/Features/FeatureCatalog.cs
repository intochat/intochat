using System.Diagnostics;
using System.Reflection;
using DigitalBrain;
using IntoChat.OS.Components;
using IntoChat.OS.Host.Orleans;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

public sealed class FeatureCatalog
{
    internal static readonly ActivitySource Telemetry = new("IntoChat.OS.Modules.Apps.Features");

    private readonly Assembly[] _modules;
    private readonly Func<string, bool>? _isNeuronTypeHosted;
    private readonly Func<Type, bool>? _isContractHosted;
    private readonly HashSet<string> _experienceOwnedScreens;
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
        _experienceOwnedScreens = new(
            (experienceOwnedScreens ?? [])
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Select(static s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);
        _loaded = new(Load);
    }

    internal static FeatureCatalog From(IServiceProvider services)
    {
        var inventory = services.GetService<IntoChat.OS.Host.Modules.ModuleInventory>();
        var registered = (inventory?.ModuleAssemblies() ?? []).ToList();
        if (!registered.Contains(typeof(WorkspaceModule).Assembly)) { registered.Insert(0, typeof(WorkspaceModule).Assembly); }
        var hosted = services.GetService<IHostedNeuronTypes>();
        Func<string, bool>? isHosted = hosted is not null ? hosted.IsHosted : null;
        Func<Type, bool>? isContractHosted = hosted is not null ? hosted.IsContractHosted : null;
        var skillOwnedScreens = services.GetServices<ShippedSkillRegistration>()
            .SelectMany(static reg => reg?.Bundle?.Manifest?.ScreenAppKeys ?? [])
            .Where(static key => !string.IsNullOrWhiteSpace(key))
            .Select(static key => key.Trim());
        return new(registered, isHosted, isContractHosted, skillOwnedScreens);
    }

    internal Task<IReadOnlyList<FeatureFailure>> Failures() => Task.FromResult<IReadOnlyList<FeatureFailure>>(_loaded.Value.Failures);
    public async Task<AppBundle?> Find(string owner, string name) => (await Bundles()).GetValueOrDefault((owner, name));

    public async Task<bool> IsOwner(string publisher)
        => string.Equals(publisher, ShippedApps.Publisher, StringComparison.OrdinalIgnoreCase)
            || (await Bundles()).Keys.Any(key => key.Owner == publisher);

    public async Task<IReadOnlyList<MarketplaceListing>> Listings()
        => [.. (await Bundles())
            .Where(entry => !IsExperienceOwnedScreen(entry.Key.Name))
            .Select(entry => new MarketplaceListing(
                entry.Key.Owner, new AppSource.Shipped(), entry.Key.Name,
                entry.Value.Manifest.Title, entry.Value.Manifest.Description, entry.Value.Version, entry.Value.Manifest.Icon, entry.Value.Manifest.Requires))];

    internal Task<FeatureOrigin?> Origin(string owner, string name) => Task.FromResult(_loaded.Value.Origins.GetValueOrDefault((owner, name)));

    internal bool IsCompiledHostApp(string name)
        => !string.IsNullOrWhiteSpace(name)
            && _loaded.Value.Origins.TryGetValue((ShippedApps.Publisher, name), out var origin)
            && origin is FeatureOrigin.ModuleSource;

    public Task<AppAvailability> Availability(string owner, string name)
        => Task.FromResult(_loaded.Value.Availabilities.GetValueOrDefault((owner, name), AppAvailability.Ready.Instance));

    public Task<IReadOnlyList<(string Publisher, string Name)>> BootSet()
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (owner, name) in _loaded.Value.Origins.Keys)
        {
            if (owner != ShippedApps.Publisher || IsExperienceOwnedScreen(name)) { continue; }
            if (_loaded.Value.Availabilities.GetValueOrDefault((owner, name), AppAvailability.Ready.Instance) is not AppAvailability.Ready) { continue; }
            names.Add(name);
        }
        foreach (var root in ShippedApps.Roots) { names.Add(root); }
        return Task.FromResult<IReadOnlyList<(string Publisher, string Name)>>([.. names.Select(name => (ShippedApps.Publisher, name))]);
    }

    private bool IsExperienceOwnedScreen(string name)
        => _experienceOwnedScreens.Contains(name) && !ShippedApps.Roots.Contains(name);

    public Task<AppBundle?> Reload(string owner, string name) => Find(owner, name);
    internal Task<IReadOnlyDictionary<(string Owner, string Name), AppBundle>> Bundles() => Task.FromResult(_loaded.Value.Bundles);

    private Loaded Load()
    {
        using var load = Telemetry.StartActivity("features.load");
        var bundles = new SortedDictionary<(string Owner, string Name), AppBundle>();
        var origins = new Dictionary<(string Owner, string Name), FeatureOrigin>();
        var availabilities = new Dictionary<(string Owner, string Name), AppAvailability>();
        var twice = new HashSet<(string Owner, string Name)>();
        List<FeatureFailure> failures = [];
        foreach (var moduleAssembly in _modules)
        {
            foreach (var compiled in CompiledApps.Of(moduleAssembly))
            {
                AddCompiled(compiled, bundles, origins, availabilities, twice, failures);
            }
        }
        load?.SetTag("features.count", bundles.Count);
        load?.SetTag("features.failed", failures.Count);
        return new(bundles, [.. failures], origins, availabilities);
    }

    private void AddCompiled(
        CompiledApps.Compiled compiled,
        SortedDictionary<(string Owner, string Name), AppBundle> bundles,
        Dictionary<(string Owner, string Name), FeatureOrigin> origins,
        Dictionary<(string Owner, string Name), AppAvailability> availabilities,
        HashSet<(string Owner, string Name)> twice,
        List<FeatureFailure> failures)
    {
        var key = (compiled.Owner, compiled.Bundle.Name);
        if (twice.Contains(key)) { return; }
        if (bundles.ContainsKey(key))
        {
            var reason = $"{compiled.Owner}/{compiled.Bundle.Name} ships twice: {((FeatureOrigin.ModuleSource)origins[key]).Assembly.GetName().Name} and {compiled.Origin.Assembly.GetName().Name}.";
            failures.Add(new(compiled.Owner, compiled.Bundle.Name, compiled.Bundle.Version, reason));
            bundles.Remove(key);
            origins.Remove(key);
            availabilities.Remove(key);
            twice.Add(key);
            return;
        }
        bundles[key] = compiled.Bundle;
        origins[key] = compiled.Origin;
        availabilities[key] = AppAvailability.Evaluate(compiled.AppType, _isNeuronTypeHosted, _isContractHosted);
    }

    private sealed record Loaded(
        IReadOnlyDictionary<(string Owner, string Name), AppBundle> Bundles,
        FeatureFailure[] Failures,
        IReadOnlyDictionary<(string Owner, string Name), FeatureOrigin> Origins,
        IReadOnlyDictionary<(string Owner, string Name), AppAvailability> Availabilities);
}

internal sealed record FeatureFailure(string Owner, string Name, string Version, string Reason);

public sealed class FeatureLoader(IServiceProvider plain)
{
    public Task<AppSnapshot> Create(string brain, string name, AppBundle bundle, AppOrigin origin, AppInstallReceipt installation, CancellationToken ct)
        => AppIn(brain, name).Import(bundle with { Name = name }, origin, installation).WaitAsync(ct);

    public async Task<AppSnapshot> Load(string brain, string name, AppBundle bundle, AppOrigin origin, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(origin);
        using var span = FeatureCatalog.Telemetry.StartActivity("feature.assign");
        span?.SetTag("feature.brain", brain);
        span?.SetTag("feature.owner", origin.Publisher);
        span?.SetTag("feature.name", name);
        span?.SetTag("feature.version", bundle.Version);
        IApp target = AppIn(brain, name);
        var named = bundle with { Name = name };
        var held = origin with { Version = bundle.Version };
        return (await target.Read().WaitAsync(ct)).Manifest.Title.Length == 0
            ? await target.Import(named, held).WaitAsync(ct)
            : await target.Replace(named, held).WaitAsync(ct);
    }

    private IApp AppIn(string brain, string name)
    {
        var app = IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(brain), name);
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
