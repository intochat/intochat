using System.Collections.Frozen;
using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Apps;

// One table of the app names the OS has retired or renamed, and of the screen each name's app shows.
// A stored workspace keeps the name a tab was opened with; a click resolves that name to the screen that
// owns it now, and the installed list drops a retired runtime app. Every surface reads this table instead
// of keeping a list of its own, so the stored ids and the screens they reach cannot drift apart.
public static class AppAliases
{
    // Legacy Creative Studio screen and the ArtCraft suite hub screen.
    public const string CreativeStudioScreen = "app.creative-studio";
    public const string ArtCraftHubScreen = "app.artcraft";

    // A name's current app id (what the workspace stores) and the screen that app shows. A retired name is
    // an app a previous build shipped and this build no longer runs; its id still names the tab a person kept.
    public sealed record AppAlias(string Id, string CurrentId, string ScreenId, bool Retired = false);

    // The names that are not an ArtCraft studio id: an old first-party app and what replaced it, or the
    // marketplace's legacy "apps" name. ArtCraft names come from ArtCraftCatalog.All, never from this list.
    private static readonly AppAlias[] Named =
    [
        new("widgetbook", "gallery", "app.gallery", Retired: true),
        new("uikit", "gallery", "app.gallery"),
        new("vault", "settings", "app.settings", Retired: true),
        new("engineer-workbench", "engineer", "app.engineer", Retired: true),
        new("swe-board", "engineer", "app.engineer", Retired: true),
        new("swe-arch", "engineer", "app.engineer", Retired: true),
        new("swe-dev", "engineer", "app.engineer", Retired: true),
        new("swe-qa", "engineer", "app.engineer", Retired: true),
        new("orleans", "devui", "app.devui", Retired: true),
        new("calculator", "calculator", "app.calculator", Retired: true),
        new("apps", "marketplace", "app.marketplace"),
    ];

    private static readonly FrozenDictionary<string, AppAlias> ByName = Build();

    private static FrozenDictionary<string, AppAlias> Build()
    {
        var entries = new Dictionary<string, AppAlias>(StringComparer.OrdinalIgnoreCase);
        // Each ArtCraft studio owns its own independent compiled OS window screen ("app.<studioId>").
        foreach (var studio in ArtCraftCatalog.All)
        {
            entries[studio.Id] = new(studio.Id, studio.Id, ScreenOfStudio(studio));
        }
        foreach (var entry in Named)
        {
            entries[entry.Id] = entry;
        }
        return entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static string ScreenOfStudio(ArtCraftAppDescriptor studio) => "app." + studio.Id;

    // The id the app is known by now: "widgetbook" is "gallery", a studio keeps its own id.
    public static string Normalize(string? id)
    {
        var name = Bare(id);
        return Lookup(name)?.CurrentId ?? name;
    }

    // The screen an app name shows: "widgetbook"/"uikit" is app.gallery, each ArtCraft studio is app.{studioId},
    // and any other name is app.{name} (a name that already carries a type keeps it).
    public static string ScreenAlias(string? id)
    {
        var name = Bare(id);
        if (Lookup(name) is { } entry)
        {
            return entry.ScreenId;
        }
        return name.Length == 0 || name.Contains('.', StringComparison.Ordinal) ? name : "app." + name;
    }

    // Whether the OS shipped this app under a name this build no longer runs.
    public static bool IsRetired(string? id) => Lookup(Bare(id))?.Retired ?? false;

    private static AppAlias? Lookup(string name)
        => ByName.TryGetValue(name, out var entry) ? entry
            : ArtCraftCatalog.TryGet(name, out var studio) ? new(studio.Id, studio.Id, ScreenOfStudio(studio))
            : null;

    // A name without the screen type's "app." prefix: "app.gallery" and "gallery" name the same app.
    private static string Bare(string? id)
    {
        var name = (id ?? string.Empty).Trim();
        const string prefix = "app.";
        return name.StartsWith(prefix, StringComparison.Ordinal) ? name[prefix.Length..] : name;
    }
}
