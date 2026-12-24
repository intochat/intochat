using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Kernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

internal static class InstalledAppsBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IInstalledApps>(
            "apps.installed",
            static (sp, id) => new InstalledAppsNeuron(
                id,
                sp.GetRequiredService<ILogger<InstalledAppsNeuron>>(),
                sp.GetService<FeatureCatalog>(),
                sp.GetService<INeuronProxies>(),
                sp.GetService<IBrainObserver>(),
                sp.GetService<IConfiguration>(),
                sp.GetService<ICallerAmbient>()));
    }
}

[Neuron("apps.installed"), StatelessNeuron]
internal sealed partial class InstalledAppsNeuron(
    NeuronId id,
    ILogger<InstalledAppsNeuron> logger,
    FeatureCatalog? catalog = null,
    INeuronProxies? proxies = null,
    IBrainObserver? observer = null,
    IConfiguration? configuration = null,
    ICallerAmbient? callerAmbient = null) : INeuron, IInstalledApps
{
    private readonly AppVisibilityPolicy _visibility = new(configuration);

    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    public async Task<AppTile[]> List()
    {
        var scope = Id.Brain.Value;
        var caller = callerAmbient?.Current;
        if (caller is not null && caller.Actor is not Actor.Kernel && !string.Equals(caller.Brain.Value, scope, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Caller from brain '{caller.Brain.Value}' may not read apps.installed for brain '{scope}'.");
        }
        return await ReadTilesAsync(proxies, observer, caller, scope, catalog ?? new FeatureCatalog([typeof(IntoChat.Marketplace.MarketplacePackage).Assembly]), _visibility, logger).ConfigureAwait(true);
    }

    internal static async Task<AppTile[]> ReadTilesAsync(
        INeuronProxies? proxies,
        IBrainObserver? observer,
        Caller? caller,
        string scope,
        FeatureCatalog? catalog,
        AppVisibilityPolicy visibility,
        ILogger logger,
        IReadOnlyCollection<string>? exclude = null)
    {
        var tiles = new List<AppTile>();
        var seen = new HashSet<string>(exclude ?? [], StringComparer.OrdinalIgnoreCase);
        if (catalog is not null) { await AppendCompiledTilesAsync(catalog, tiles, seen).ConfigureAwait(true); }
        if (proxies is not null && observer is not null) { await AppendRuntimeTilesAsync(proxies, observer, scope, tiles, seen, logger).ConfigureAwait(true); }
        return [.. tiles
            .Where(t => visibility.Visible(t.Id, t.Category, caller, scope))
            .OrderBy(static t => t.Dock ?? int.MaxValue)
            .ThenBy(static t => t.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static t => t.Id, StringComparer.Ordinal)];
    }

    private static async Task AppendCompiledTilesAsync(FeatureCatalog catalog, List<AppTile> tiles, HashSet<string> seen)
    {
        var bundles = await catalog.Bundles().ConfigureAwait(true);
        foreach (var ((owner, name), bundle) in bundles.OrderBy(static p => p.Key.Name, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(name) || BuiltInSoftware.Services.Contains(name)) { continue; }
            if (bundle.Manifest.Headless || await catalog.Availability(owner, name).ConfigureAwait(true) is not AppAvailability.Ready)
            {
                seen.Add(name);
                continue;
            }
            if (!seen.Add(name)) { continue; }
            tiles.Add(CreateCompiledTile(name, bundle));
        }
    }

    private static AppTile CreateCompiledTile(string name, SoftwareAppPackage bundle)
    {
        var m = bundle.Manifest;
        return new AppTile(
            name, string.IsNullOrWhiteSpace(m.Title) ? FormatTitle(name) : m.Title, NormalizeIcon(m.Icon), m.Category, m.Dock,
            m.Launch, "compiled", string.IsNullOrWhiteSpace(m.Description) ? null : m.Description, BuiltInSoftware.Publisher,
            string.IsNullOrWhiteSpace(bundle.Version) ? null : bundle.Version,
            CapabilityCount: (m.Requires?.Capabilities?.Length ?? 0) + (m.Requires?.SemanticTypes?.Length ?? 0));
    }

    private static async Task AppendRuntimeTilesAsync(
        INeuronProxies proxies, IBrainObserver observer, string scope, List<AppTile> tiles, HashSet<string> seen, ILogger logger)
    {
        try
        {
            var runtimeApps = await InstalledApps.Read(proxies, observer, scope, CancellationToken.None, skipNames: seen).ConfigureAwait(true);
            foreach (var (name, snapshot) in runtimeApps)
            {
                if (string.IsNullOrWhiteSpace(name) || BuiltInSoftware.Services.Contains(name)
                    || AppAliases.IsRetired(name) || snapshot.Manifest.Headless
                    || string.IsNullOrWhiteSpace(snapshot.Manifest.Title) || !seen.Add(name))
                {
                    continue;
                }
                tiles.Add(CreateRuntimeTile(name, snapshot));
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Runtime_IApp_enumeration_is_optional(logger, error);
        }
    }

    private static AppTile CreateRuntimeTile(string name, AppSnapshot snapshot)
    {
        var m = snapshot.Manifest;
        return new AppTile(
            name, m.Title, NormalizeIcon(m.Icon), string.IsNullOrWhiteSpace(m.Category) ? "Workspace" : m.Category, m.Dock,
            m.Launch, m.Agent is not null ? "agent" : "runtime", string.IsNullOrWhiteSpace(m.Description) ? null : m.Description,
            snapshot.Origin?.Publisher, string.IsNullOrWhiteSpace(snapshot.Version) ? snapshot.Origin?.Version : snapshot.Version,
            CapabilityCount: (m.Requires?.Capabilities?.Length ?? 0) + (m.Requires?.SemanticTypes?.Length ?? 0));
    }

    private static string? NormalizeIcon(string? icon)
        => string.IsNullOrWhiteSpace(icon) || string.Equals(icon, "icon.svg", StringComparison.OrdinalIgnoreCase) ? null : icon;

    private static string FormatTitle(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) { return "App"; }
        var parts = id.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? id : string.Join(' ', parts.Select(static p => char.ToUpperInvariant(p[0]) + p[1..]));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Runtime IApp enumeration is optional when running standalone.")]
    private static partial void Warn_Runtime_IApp_enumeration_is_optional(ILogger logger, Exception exception);
}
