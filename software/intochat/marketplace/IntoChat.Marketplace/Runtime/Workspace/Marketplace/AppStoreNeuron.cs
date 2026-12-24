using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Capabilities.Connections.Requests;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using HostAppRef = IntoChat.Host.Primitives.AppRef;

namespace IntoChat.Modules.Apps;

internal static class AppStoreBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IAppStore>(
            "apps.store",
            static (sp, id) => new AppStoreNeuron(
                id,
                sp.GetRequiredService<MarketplaceView>(),
                sp.GetRequiredService<AppInstaller>(),
                sp.GetRequiredService<ILogger<AppStoreNeuron>>(),
                sp.GetRequiredService<INeuronProxies>(),
                sp.GetRequiredService<IBrainObserver>(),
                sp.GetService<ICallerAmbient>()));
    }
}

[Neuron("apps.store"), StatelessNeuron]
[OwnerSurface]
internal sealed partial class AppStoreNeuron(
    NeuronId id,
    MarketplaceView marketplace,
    AppInstaller installer,
    ILogger<AppStoreNeuron> logger,
    INeuronProxies proxies,
    IBrainObserver observer,
    ICallerAmbient? callerAmbient = null) : INeuron, IAppStore
{
    private static readonly string[] Featured = ["gmail", "salesforce"];

    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    private Caller? CurrentCaller => callerAmbient?.Current;
    private string Scope => Id.Brain.Value;

    public async Task<IReadOnlyList<GalleryEntry>> List()
    {
        if (IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId() != Scope) { return []; }
        var account = CurrentCaller?.For?.Account;
        var listings = await marketplace.List(default).ConfigureAwait(true);
        var installed = await InstalledApps.Read(proxies, observer, Scope, default).ConfigureAwait(true);
        var held = installed.ToDictionary(static app => app.Name, static app => app.Snapshot, StringComparer.Ordinal);
        List<GalleryEntry> entries = [];
        HashSet<string> shown = new(StringComparer.Ordinal);
        foreach (var listing in listings)
        {
            held.TryGetValue(listing.Name, out var local);
            var entry = CatalogEntry.FromListing(listing, local, Scope);
            if (entry.IsInstalled) { shown.Add(listing.Name); }
            entries.Add(entry.ToGalleryEntry(account));
        }
        foreach (var (name, app) in installed.Where(app => app.Snapshot.Manifest.Title.Length > 0 && !shown.Contains(app.Name)))
        {
            entries.Add(CatalogEntry.FromInstalled(name, app, Scope, listings).ToGalleryEntry(account));
        }
        entries.AddRange(await ConnectionsAsync().ConfigureAwait(true));
        return entries;
    }

    internal static IEnumerable<ConnectorOffer> Ordered(IEnumerable<ConnectorOffer> offers)
        => offers.OrderBy(static offer => Array.IndexOf(Featured, offer.Id) is var at and >= 0 ? at : Featured.Length)
            .ThenBy(static offer => offer.DisplayName, StringComparer.OrdinalIgnoreCase);

    public async Task<AppInstallOutcome> Get(string publisher, string name) => await Answer(async () =>
    {
        if (IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId() != Scope) { return AppInstallOutcome.Refused("Apps install only into your own brain."); }
        if (CurrentCaller?.Actor is not Actor.Person) { return AppInstallOutcome.Refused("Only you can install apps."); }
        if (await marketplace.Read(publisher, name, default).ConfigureAwait(true) is { } l && !AppConsent.IsEmpty(l.Requires))
        { return AppInstallOutcome.Refused(AppInstaller.ReviewInApps); }
        var outcome = await installer.Install(new(new(publisher, name), AppConsent.Of(null), Guid.Empty), default).ConfigureAwait(true);
        return outcome.Status == AppInstallStatus.NeedsConsent ? AppInstallOutcome.Refused(AppInstaller.ReviewInApps) : outcome;
    }).ConfigureAwait(true);

    public Task<AppInstallOutcome> Install(AppInstallRequest request) => Answer(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        if (IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId() != Scope) { return AppInstallOutcome.Refused("Apps install only into your own brain."); }
        return CurrentCaller?.Actor is not Actor.Person
            ? AppInstallOutcome.Refused("Only you or the desktop can install apps.")
            : await installer.Install(request, default).ConfigureAwait(true);
    });

    public Task<AppInstallOutcome> Update(UpdateRequest request) => Answer(async () =>
    {
        ArgumentNullException.ThrowIfNull(request);
        if (IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId() != Scope) { return AppInstallOutcome.Refused("Apps update only in your own brain."); }
        return CurrentCaller?.Actor is not Actor.Person
            ? AppInstallOutcome.Refused("Only you or the desktop can update apps.")
            : await installer.Update(request, default).ConfigureAwait(true);
    });

    public Task<AppInstallOutcome> Remove(string name) => Answer(async () =>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (CurrentCaller is not { } caller || caller.Brain.Value != Scope) { return AppInstallOutcome.Refused("Only you can remove apps."); }
        return await installer.Remove(name, default).ConfigureAwait(true)
            ? AppInstallOutcome.Installed(name) : AppInstallOutcome.Refused($"No app named {name} exists in this brain.");
    });

    public async Task<AppDetail?> Describe(AppRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId() != Scope) { return null; }
        bool exact;
        try { exact = reference.IsExact(); } catch (ArgumentException) { return null; }
        var listing = await marketplace.Read(reference.Publisher, reference.App, default).ConfigureAwait(true);
        var bundle = await TryReadReleaseBundleAsync(reference, exact, listing).ConfigureAwait(true);
        var local = await proxies.Get<IApp>(HostAppRef.Of(Id.Brain, reference.App).Key).Read().ConfigureAwait(true);
        var installed = local.Manifest.Title.Length > 0 && local.Origin is { } o && o.Publisher == reference.Publisher && o.Name == reference.App ? local : null;
        return bundle is null && installed is null ? null : CatalogEntry.FromDetail(reference, listing, bundle, local).ToAppDetail(bundle is not null);
    }

    private async Task<SoftwareAppPackage?> TryReadReleaseBundleAsync(AppRef reference, bool exact, MarketplaceListing? listing)
    {
        try
        {
            if (exact && listing?.Source is AppSource.Brain pub)
            {
                var rel = await proxies.Get<IApp>(HostAppRef.Of(new DigitalBrain.BrainId(pub.Scope()!), reference.App).Key).ExportRelease(reference.Version!, reference.Digest!).ConfigureAwait(true);
                return rel.Version == reference.Version && AppPublicationDigest.Of(rel) == reference.Digest ? rel : null;
            }
            return !exact && listing is not null ? await installer.Bundle(listing.Source, listing.Publisher, reference.App, default).ConfigureAwait(true) : null;
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or InvalidDataException) { return null; }
    }

    private async Task<GalleryEntry[]> ConnectionsAsync()
    {
        ConnectorOffer[] offers;
        try { offers = await proxies.Get<IConnectionRequests>(IConnectionRequests.Key(Scope)).ListOffers().ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogConnectionCatalogFailed(logger, error, Scope);
            return [];
        }
        return [.. Ordered(offers).Select(static o => new GalleryEntry("others", "", o.Id, o.DisplayName,
            o.Connected ? "Connected." : o.Available ? "Connect your " + o.DisplayName + " account." : "Not available on this host.",
            null, o.Connected, false, null, "connection", o.Id, o.Available))];
    }

    private static async Task<AppInstallOutcome> Answer(Func<Task<AppInstallOutcome>> act)
    {
        try { return await act().ConfigureAwait(true); }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException or ArgumentException)
        { return AppInstallOutcome.Refused(ex.Message); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The gallery could not read the connection catalog of {Brain}; it shows apps only.")]
    private static partial void LogConnectionCatalogFailed(ILogger logger, Exception error, string brain);
}
