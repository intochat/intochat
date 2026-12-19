using IntoChat.OS.Modules.Apps.Routing;

namespace IntoChat.OS.Modules.Apps;

internal static class CatalogEntryProjections
{
    internal static CatalogGroup Group(CatalogEntry entry, string? currentAccountId)
    {
        if (entry.Source is AppSource.Shipped) { return CatalogGroup.Builtin; }
        if (entry.Source is AppSource.Brain brain && string.Equals(brain.AccountId, currentAccountId, StringComparison.Ordinal)) { return CatalogGroup.Mine; }
        if (entry.IsForked) { return CatalogGroup.Mine; }
        if (entry.InstalledSnapshot is not null && (entry.InstalledSnapshot.Origin is null || entry.InstalledSnapshot.Edited)) { return CatalogGroup.Mine; }
        return CatalogGroup.Others;
    }

    internal static string GroupName(CatalogEntry entry, string? currentAccountId) => Group(entry, currentAccountId) switch
    {
        CatalogGroup.Builtin => "builtin",
        CatalogGroup.Mine => "mine",
        _ => "others",
    };

    internal static string DetermineStatus(CatalogEntry entry, bool releaseAvailable)
    {
        if (!releaseAvailable && !entry.IsInstalled) { return "unavailable"; }
        if (!entry.IsInstalled) { return "available"; }
        return entry.HasUpdate ? "update" : "installed";
    }

    internal static GalleryEntry ToGalleryEntry(CatalogEntry entry, string? currentAccountId)
        => new(
            GroupName(entry, currentAccountId),
            entry.Publisher,
            entry.Name,
            entry.DisplayTitle,
            entry.Description,
            entry.Icon,
            entry.IsInstalled,
            entry.HasUpdate,
            entry.IsInstalled ? (entry.InstalledName ?? entry.Name) : null);

    internal static AppDetail ToAppDetail(CatalogEntry entry, bool releaseAvailable, string? reason)
        => new(
            entry.Publisher,
            entry.Name,
            entry.Title,
            entry.Description,
            entry.Icon,
            entry.Version,
            entry.InstalledName,
            entry.InstalledVersion,
            entry.IsEdited,
            entry.Requires ?? new AppRequirements(),
            entry.Consented,
            [.. entry.Slots],
            DetermineStatus(entry, releaseAvailable),
            reason ?? (!releaseAvailable ? "This release is no longer available." : null));

    internal static IReadOnlyList<MenuOperation> ToMenuOperations(CatalogEntry entry)
        => [.. entry.Operations.Select(op => new MenuOperation(
            entry.Name,
            op.Name,
            string.IsNullOrWhiteSpace(op.Description) ? null : op.Description))];

    internal static bool IsUpdateAvailable(AppSnapshot snapshot, IReadOnlyList<MarketplaceListing> listings)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(listings);
        return snapshot.Origin is { } source && !snapshot.Edited
            && listings.FirstOrDefault(l => string.Equals(l.Publisher, source.Publisher, StringComparison.Ordinal)
                && string.Equals(l.Name, source.Name, StringComparison.Ordinal)) is { } listed
            && AppVersions.Compare(listed.Version, source.Version) > 0;
    }

    internal static string? ResolveOwnerKey(MarketplaceListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (listing.Source is AppSource.Brain brain && string.IsNullOrWhiteSpace(brain.AccountId))
        {
            return string.IsNullOrWhiteSpace(brain.BrainId) ? null : IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(brain.BrainId), listing.Name).Key;
        }
        return listing.Source.Scope() is { } scope ? IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(scope), listing.Name).Key : null;
    }
}
