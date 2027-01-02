using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Catalog;

namespace IntoChat.Sdk.Sandbox.Apps;

/// <summary>
/// Which apps this device and this caller may see, for example developer tools only in developer mode.
/// A screen's own stage is not asked here: <see cref="ScreenTileFilter"/> reads it from the manifest.
/// </summary>
public interface IAppVisibility
{
    bool Visible(string id, string? category, Caller? caller, string brain);
}

/// <summary>
/// The one rule that turns compiled screens and registered tiles into the tiles a person sees.
/// Every tile list calls it, so the launcher, the desktop shell and Command Center cannot disagree.
/// </summary>
public static class ScreenTileFilter
{
    /// <summary>The tiles of everything in <see cref="ScreenPackageRegistry"/>, in display order.</summary>
    public static AppTile[] Registered(IAppVisibility? visibility, Caller? caller, string brain)
        => InOrder(Read(
            ScreenPackageRegistry.Registered.Values.Select(static bundle => bundle()),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase), visibility, caller, brain));

    /// <summary>
    /// Reads <paramref name="screens"/> and the registered tiles. Every name met goes into <paramref name="seen"/>, also the
    /// ones left out. A list that goes on to stored runtime apps needs that, or a hidden screen returns as its stored copy.
    /// </summary>
    public static List<AppTile> Read(
        IEnumerable<SoftwareAppPackage> screens, HashSet<string> seen, IAppVisibility? visibility, Caller? caller, string brain)
    {
        ArgumentNullException.ThrowIfNull(screens);
        ArgumentNullException.ThrowIfNull(seen);
        var tiles = new List<AppTile>();
        foreach (var screen in screens.OrderBy(static s => s.Name, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(screen.Name) || !seen.Add(screen.Name)
                || screen.Manifest.Headless || BuiltInSoftware.Services.Contains(screen.Name))
            {
                continue;
            }
            AddVisible(CompiledTile(screen));
        }

        foreach (var (_, factory) in ScreenPackageRegistry.RegisteredTiles.OrderBy(static t => t.Key, StringComparer.OrdinalIgnoreCase))
        {
            var tile = factory();
            if (string.IsNullOrWhiteSpace(tile.Id) || !seen.Add(tile.Id)) { continue; }
            AddVisible(tile);
        }

        return tiles;

        void AddVisible(AppTile tile)
        {
            if (!AppAliases.IsRetired(tile.Id) && (visibility?.Visible(tile.Id, tile.Category, caller, brain) ?? true)) { tiles.Add(tile); }
        }
    }

    public static AppTile[] InOrder(IEnumerable<AppTile> tiles)
        => [.. tiles
            .OrderBy(static t => t.Dock ?? int.MaxValue)
            .ThenBy(static t => t.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static t => t.Id, StringComparer.Ordinal)];

    public static string? IconName(string? icon)
        => string.IsNullOrWhiteSpace(icon) || string.Equals(icon, "icon.svg", StringComparison.OrdinalIgnoreCase) ? null : icon;

    private static AppTile CompiledTile(SoftwareAppPackage screen)
    {
        var m = screen.Manifest;
        return new AppTile(
            screen.Name, string.IsNullOrWhiteSpace(m.Title) ? TitleFrom(screen.Name) : m.Title, IconName(m.Icon), m.Category, m.Dock,
            m.Launch, "compiled", string.IsNullOrWhiteSpace(m.Description) ? null : m.Description, BuiltInSoftware.Publisher,
            string.IsNullOrWhiteSpace(screen.Version) ? null : screen.Version,
            CapabilityCount: (m.Requires?.Capabilities?.Length ?? 0) + (m.Requires?.SemanticTypes?.Length ?? 0),
            Window: m.Window, Preview: m.Preview);
    }

    private static string TitleFrom(string id)
    {
        var parts = id.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? id : string.Join(' ', parts.Select(static p => char.ToUpperInvariant(p[0]) + p[1..]));
    }
}
