using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using System.Collections.Frozen;

namespace IntoChat.Sdk.Sandbox.Apps;

public static class AppAliases
{
    public sealed record AppAlias(string Id, string CurrentId, string ScreenId, bool Retired = false);

    private static readonly AppAlias[] Named =
    [
        new("creative-studio", "figcraft", "app.figcraft", Retired: true),
        new("artcraft", "figcraft", "app.figcraft", Retired: true),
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
        new("chat", "ino", "app.ino"),
    ];

    private static readonly FrozenDictionary<string, AppAlias> ByName = Build();

    private static FrozenDictionary<string, AppAlias> Build()
    {
        var entries = new Dictionary<string, AppAlias>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Named)
        {
            entries[entry.Id] = entry;
        }
        return entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public static string Normalize(string? id)
    {
        var name = Bare(id);
        return Lookup(name)?.CurrentId ?? name;
    }

    public static string ScreenAlias(string? id)
    {
        var name = Bare(id);
        if (Lookup(name) is { } entry)
        {
            return entry.ScreenId;
        }
        return name.Length == 0 || name.Contains('.', StringComparison.Ordinal) ? name : "app." + name;
    }

    public static bool IsRetired(string? id) => Lookup(Bare(id))?.Retired ?? false;

    private static AppAlias? Lookup(string name)
        => ByName.TryGetValue(name, out var entry) ? entry : null;

    private static string Bare(string? id)
    {
        var name = (id ?? string.Empty).Trim();
        const string prefix = "app.";
        return name.StartsWith(prefix, StringComparison.Ordinal) ? name[prefix.Length..] : name;
    }
}
