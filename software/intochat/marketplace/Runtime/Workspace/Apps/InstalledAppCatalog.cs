using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Kernel;
using IntoChat.Sdk.Sandbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

[Neuron("apps.installed", Stateless = true)]
internal sealed partial class InstalledAppCatalog(
    NeuronId id,
    ILogger<InstalledAppCatalog> logger,
    FeatureCatalog? catalog = null,
    INeuronProxies? proxies = null,
    IBrainObserver? observer = null,
    IConfiguration? configuration = null,
    ICallerAmbient? callerAmbient = null) : IInstalledApps
{
    private readonly AppVisibilityPolicy _visibility = new(configuration);

    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> _, CancellationToken __ = default)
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
        return await ReadTilesAsync(proxies, observer, caller, scope, catalog ?? new FeatureCatalog([typeof(IntoChat.Software.Marketplace.MarketplacePackage).Assembly]), _visibility, logger).ConfigureAwait(true);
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
        var seen = new HashSet<string>(exclude ?? [], StringComparer.OrdinalIgnoreCase);
        var screens = catalog is null ? [] : await ReadAvailableScreensAsync(catalog, seen).ConfigureAwait(true);
        var tiles = ScreenTileFilter.Read(screens, seen, visibility, caller, scope);
        if (proxies is not null && observer is not null)
        {
            await AppendRuntimeTilesAsync(proxies, observer, scope, caller, visibility, tiles, seen, logger).ConfigureAwait(true);
        }
        return ScreenTileFilter.InOrder(tiles);
    }

    private static async Task<List<SoftwareAppPackage>> ReadAvailableScreensAsync(FeatureCatalog catalog, HashSet<string> seen)
    {
        var screens = new List<SoftwareAppPackage>();
        foreach (var ((owner, name), bundle) in await catalog.Bundles().ConfigureAwait(true))
        {
            if (await catalog.Availability(owner, name).ConfigureAwait(true) is AppAvailability.Ready) { screens.Add(bundle); }
            else { seen.Add(name); }
        }
        return screens;
    }

    private static async Task AppendRuntimeTilesAsync(
        INeuronProxies proxies, IBrainObserver observer, string scope, Caller? caller, AppVisibilityPolicy visibility,
        List<AppTile> tiles, HashSet<string> seen, ILogger logger)
    {
        try
        {
            var runtimeApps = await InstalledApps.Read(proxies, observer, scope, CancellationToken.None, skipNames: seen).ConfigureAwait(true);
            foreach (var (name, snapshot) in runtimeApps)
            {
                if (string.IsNullOrWhiteSpace(name) || BuiltInSoftware.Services.Contains(name)
                    || AppAliases.IsRetired(name) || snapshot.Manifest.Headless
                    || string.IsNullOrWhiteSpace(snapshot.Manifest.Title) || !seen.Add(name)
                    || !visibility.Visible(name, RuntimeCategory(snapshot.Manifest), caller, scope))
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
            name, m.Title, ScreenTileFilter.IconName(m.Icon), RuntimeCategory(m), m.Dock,
            m.Launch, m.Agent is not null ? "agent" : "runtime", string.IsNullOrWhiteSpace(m.Description) ? null : m.Description,
            snapshot.Origin?.Publisher, string.IsNullOrWhiteSpace(snapshot.Version) ? snapshot.Origin?.Version : snapshot.Version,
            CapabilityCount: (m.Requires?.Capabilities?.Length ?? 0) + (m.Requires?.SemanticTypes?.Length ?? 0),
            Window: m.Window, Preview: m.Preview);
    }

    private static string RuntimeCategory(SoftwareScreenSpec manifest)
        => string.IsNullOrWhiteSpace(manifest.Category) ? "Workspace" : manifest.Category;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Runtime IApp enumeration is optional when running standalone.")]
    private static partial void Warn_Runtime_IApp_enumeration_is_optional(ILogger logger, Exception exception);
}
