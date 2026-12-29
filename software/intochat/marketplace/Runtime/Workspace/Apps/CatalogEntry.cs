using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal enum CatalogGroup
{
    Builtin,
    Mine,
    Others,
}

internal sealed class CatalogEntry
{
    public string Publisher { get; }
    public AppSource Source { get; }
    public string Name { get; }
    public string Title { get; }
    public string Description { get; }
    public string Version { get; }
    public string? Icon { get; }
    public AppRequirements? Requires { get; }
    public IReadOnlyList<AppOperation> Operations { get; }
    public IReadOnlyList<AppSlot> Slots { get; }
    public AppPresentation? Presentation { get; }
    public AppSnapshot? InstalledSnapshot { get; }
    public bool IsInstalled { get; }
    public string? InstalledVersion { get; }
    public string? InstalledName { get; }
    public bool IsEdited { get; }
    public bool IsForked { get; }
    public bool HasUpdate { get; }
    public AppRequirements? Consented { get; }
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? Name : Title;

    public CatalogEntry(
        string publisher, AppSource source, string name, string title, string description, string version,
        string? icon = null, AppRequirements? requires = null, IReadOnlyList<AppOperation>? operations = null,
        IReadOnlyList<AppSlot>? slots = null, AppPresentation? presentation = null, AppSnapshot? installedSnapshot = null,
        bool isInstalled = false, string? installedVersion = null, string? installedName = null,
        bool isEdited = false, bool isForked = false, bool hasUpdate = false, AppRequirements? consented = null)
    {
        Publisher = publisher ?? string.Empty;
        Source = source ?? throw new ArgumentNullException(nameof(source));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Title = title ?? string.Empty;
        Description = description ?? string.Empty;
        Version = version ?? "0.0.0";
        Icon = icon;
        Requires = requires;
        Operations = operations ?? [];
        Slots = slots ?? [];
        Presentation = presentation;
        InstalledSnapshot = installedSnapshot;
        IsInstalled = isInstalled;
        InstalledVersion = installedVersion;
        InstalledName = installedName;
        IsEdited = isEdited;
        IsForked = isForked;
        HasUpdate = hasUpdate;
        Consented = consented;
    }

    public static CatalogEntry FromListing(MarketplaceListing listing, AppSnapshot? local = null, string? scope = null)
    {
        ArgumentNullException.ThrowIfNull(listing);
        var (installed, hasUpdate, edited, forked, instName, instVer, consented) = ResolveListingState(listing, local, scope);
        var description = (forked && local?.Manifest is not null) ? local.Manifest.Description : listing.Description;
        var icon = (forked && local?.Manifest is not null) ? local.Manifest.Icon : listing.Icon;
        return new CatalogEntry(
            listing.Publisher, listing.Source, listing.Name, listing.Title, description, listing.Version, icon,
            listing.Requires, local?.Manifest?.Operations, local?.Manifest?.Slots, local?.Presentation, local,
            installed, instVer, instName, edited, forked, hasUpdate, consented);
    }

    private static (bool Installed, bool HasUpdate, bool Edited, bool Forked, string? Name, string? Ver, AppRequirements? Consented)
        ResolveListingState(MarketplaceListing listing, AppSnapshot? local, string? scope)
    {
        if (scope is not null && listing.Source.Scope() == scope)
        {
            return (true, false, false, false, listing.Name, listing.Version, null);
        }
        if (local is { Manifest.Title.Length: > 0, Origin: { } origin }
            && string.Equals(origin.Publisher, listing.Publisher, StringComparison.Ordinal)
            && string.Equals(origin.Name, listing.Name, StringComparison.Ordinal))
        {
            var forked = local.Edited;
            var hasUpdate = !local.Edited && AppVersions.Compare(listing.Version, origin.Version) > 0;
            return (true, hasUpdate, local.Edited, forked, local.Name, origin.Version ?? local.Version, origin.Consented ?? local.Manifest.Requires);
        }
        return (false, false, false, false, null, null, null);
    }

    public static CatalogEntry FromInstalled(string name, AppSnapshot snapshot, string scope, IReadOnlyList<MarketplaceListing>? listings = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(snapshot);
        var manifest = snapshot.Manifest;
        var publisher = snapshot.Origin?.Publisher ?? string.Empty;
        var source = snapshot.Origin?.Source ?? new AppSource.Brain(string.Empty, scope);
        var forked = snapshot.Origin is not null && snapshot.Edited;
        var hasUpdate = listings is not null && IsUpdateAvailable(snapshot, listings);
        return new CatalogEntry(
            publisher, source, name, manifest.Title, manifest.Description, snapshot.Version, manifest.Icon,
            manifest.Requires, manifest.Operations, manifest.Slots, snapshot.Presentation, snapshot, true,
            snapshot.Version, name, snapshot.Edited, forked, hasUpdate, snapshot.Origin?.Consented ?? manifest.Requires);
    }

    public static CatalogEntry FromSnapshot(string name, AppSnapshot snapshot, string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(snapshot);
        var manifest = snapshot.Manifest ?? new SoftwareScreenSpec(name, string.Empty, [], [], []);
        return new CatalogEntry(
            snapshot.Origin?.Publisher ?? string.Empty, snapshot.Origin?.Source ?? new AppSource.Brain(string.Empty, scope),
            name, manifest.Title, manifest.Description, snapshot.Version, manifest.Icon, manifest.Requires,
            manifest.Operations, manifest.Slots, snapshot.Presentation, snapshot, true, snapshot.Version, name,
            snapshot.Edited, snapshot.Origin is not null && snapshot.Edited, false, snapshot.Origin?.Consented ?? manifest.Requires);
    }

    public static CatalogEntry FromDetail(AppRef reference, MarketplaceListing? listing, SoftwareAppPackage? bundle, AppSnapshot? local)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var installed = local is { Manifest.Title.Length: > 0, Origin: { } origin }
            && string.Equals(origin.Publisher, reference.Publisher, StringComparison.Ordinal)
            && string.Equals(origin.Name, reference.App, StringComparison.Ordinal)
            ? local : null;
        var manifest = bundle?.Manifest ?? installed?.Manifest ?? new SoftwareScreenSpec(reference.App, string.Empty, [], [], []);
        var version = listing?.Version ?? installed?.Version ?? bundle?.Version ?? "0.0.0";
        var isInstalled = installed is not null;
        var isEdited = installed?.Edited ?? false;
        var hasUpdate = isInstalled && !isEdited && listing is not null && AppVersions.Compare(listing.Version, installed!.Origin!.Version) > 0;
        var consented = installed is null ? null : installed.Origin!.Consented ?? installed.Manifest.Requires ?? new AppRequirements();
        var source = listing?.Source ?? installed?.Origin?.Source ?? new AppSource.Brain(string.Empty, string.Empty);
        return new CatalogEntry(
            reference.Publisher, source, reference.App, manifest.Title, manifest.Description, version, manifest.Icon,
            manifest.Requires ?? new AppRequirements(), manifest.Operations, manifest.Slots, installed?.Presentation,
            installed, isInstalled, installed?.Version, installed?.Name, isEdited, isInstalled && installed!.Origin is not null && isEdited, hasUpdate, consented);
    }

    public CatalogGroup Group(string? currentAccountId)
    {
        if (Source is AppSource.Shipped) { return CatalogGroup.Builtin; }
        if (Source is AppSource.Brain brain && string.Equals(brain.AccountId, currentAccountId, StringComparison.Ordinal)) { return CatalogGroup.Mine; }
        if (IsForked) { return CatalogGroup.Mine; }
        if (InstalledSnapshot is not null && (InstalledSnapshot.Origin is null || InstalledSnapshot.Edited)) { return CatalogGroup.Mine; }
        return CatalogGroup.Others;
    }

    public string GroupName(string? currentAccountId) => Group(currentAccountId) switch
    {
        CatalogGroup.Builtin => "builtin",
        CatalogGroup.Mine => "mine",
        _ => "others",
    };

    public string DetermineStatus(bool releaseAvailable = true)
    {
        if (!releaseAvailable && !IsInstalled) { return "unavailable"; }
        if (!IsInstalled) { return "available"; }
        return HasUpdate ? "update" : "installed";
    }

    public MarketplaceListing ToMarketplaceListing() => new(Publisher, Source, Name, Title, Description, Version, Icon, Requires);

    public GalleryEntry ToGalleryEntry(string? currentAccountId)
        => new(
            GroupName(currentAccountId),
            Publisher,
            Name,
            DisplayTitle,
            Description,
            Icon,
            IsInstalled,
            HasUpdate,
            IsInstalled ? (InstalledName ?? Name) : null);

    public AppDetail ToAppDetail(bool releaseAvailable = true, string? reason = null)
        => new(
            Publisher,
            Name,
            Title,
            Description,
            Icon,
            Version,
            InstalledName,
            InstalledVersion,
            IsEdited,
            Requires ?? new AppRequirements(),
            Consented,
            [.. Slots],
            DetermineStatus(releaseAvailable),
            reason ?? (!releaseAvailable ? "This release is no longer available." : null));

    public static bool IsUpdateAvailable(AppSnapshot snapshot, IReadOnlyList<MarketplaceListing> listings)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(listings);
        return snapshot.Origin is { } source && !snapshot.Edited
            && listings.FirstOrDefault(l => string.Equals(l.Publisher, source.Publisher, StringComparison.Ordinal)
                && string.Equals(l.Name, source.Name, StringComparison.Ordinal)) is { } listed
            && AppVersions.Compare(listed.Version, source.Version) > 0;
    }

    public static string? ResolveOwnerKey(MarketplaceListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (listing.Source is AppSource.Brain brain && string.IsNullOrWhiteSpace(brain.AccountId))
        {
            return string.IsNullOrWhiteSpace(brain.BrainId) ? null : IntoChat.Sdk.Sandbox.Primitives.AppRef.Of(new DigitalBrain.BrainId(brain.BrainId), listing.Name).Key;
        }
        return listing.Source.Scope() is { } scope ? IntoChat.Sdk.Sandbox.Primitives.AppRef.Of(new DigitalBrain.BrainId(scope), listing.Name).Key : null;
    }
}
