using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Marketplace;

internal interface ICatalogItemAdapter<in TItem>
{
    bool Matches(TItem item, string query, string category, bool allCategories);
    ListBoxItem ToListBoxItem(TItem item, string groupLabel);
}

internal static class CatalogAdapters
{
    internal static T[] FilterCatalogItems<T>(T[] all, string query, string category, ICatalogItemAdapter<T> adapter)
    {
        var q = query?.Trim() ?? string.Empty;
        var allCategories = string.IsNullOrWhiteSpace(category) || string.Equals(category, "all", StringComparison.OrdinalIgnoreCase);
        return [.. all.Where(item => adapter.Matches(item, q, category, allCategories))];
    }

    internal static T[] DeduplicateByKey<T>(IEnumerable<T>? source, Func<T, string?> keySelector)
    {
        if (source is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<T>();
        foreach (var item in source)
        {
            if (item is not null && keySelector(item) is { } rawKey && !string.IsNullOrWhiteSpace(rawKey) && seen.Add(rawKey.Trim()))
            {
                result.Add(item);
            }
        }

        return [.. result];
    }

    internal static bool ContainsAny(string q, params string?[] fields)
        => q.Length == 0 || fields.Any(f => !string.IsNullOrEmpty(f) && f.Contains(q, StringComparison.OrdinalIgnoreCase));

    internal static string ResolveAppIcon(GalleryEntry app)
    {
        var name = app.Name.Trim().ToLowerInvariant();
        return !string.IsNullOrEmpty(name) ? name : (string.IsNullOrWhiteSpace(app.Icon) ? "app-window" : app.Icon);
    }

    internal static string ResolveCapabilityIcon(string id, string? icon)
    {
        if (id.Contains("creative-studio", StringComparison.OrdinalIgnoreCase))
        {
            return "artcraft:artcraft";
        }

        return id.Contains("aspire", StringComparison.OrdinalIgnoreCase)
            ? "brand:aspire"
            : (string.IsNullOrWhiteSpace(icon) ? "sparkles" : icon);
    }

    internal static string FormatPermissionLabel(string contract) => contract.Trim().ToLowerInvariant() switch
    {
        "entity.docs.official" => $"Official docs ({contract})",
        "entity.vcs" => $"Source code & Git ({contract})",
        "entity.canvas.raster" => $"ArtCraft canvas ({contract})",
        "files.read" => $"Read files ({contract})",
        "files.write" => $"Edit files ({contract})",
        "rooms.edit" => $"Edit shared rooms ({contract})",
        _ => contract,
    };

    internal static string FormatBundleSize(long bytes) => bytes <= 0
        ? "0 KiB"
        : bytes >= 1024L * 1024L
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):F2} MB")
            : string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:F1} KiB");

    internal static string ShortSha(string? sha)
        => string.IsNullOrWhiteSpace(sha) ? "none" : (sha.Length <= 12 ? sha : sha[..12]);
}

internal sealed class SkillCatalogAdapter(
    HashSet<string> installedIds,
    HashSet<string> inhibitedIds,
    bool isMicroModel) : ICatalogItemAdapter<SkillManifest>
{
    public bool Matches(SkillManifest s, string q, string category, bool allCategories)
        => (allCategories || string.Equals(s.Category, category, StringComparison.OrdinalIgnoreCase))
            && CatalogAdapters.ContainsAny(q, s.Title, s.Summary, s.SkillId, s.Publisher, s.Category);

    public ListBoxItem ToListBoxItem(SkillManifest skill, string groupLabel)
    {
        var isInstalled = installedIds.Contains(skill.SkillId);
        var isInhibited = inhibitedIds.Contains(skill.SkillId);
        var badgeText = isInhibited ? "Paused" : isInstalled ? "Installed" : $"v{skill.Version}";
        var badgeTone = isInhibited ? "working" : isInstalled ? "done" : (isMicroModel ? "accent" : "neutral");
        var defaultSummary = isMicroModel
            ? $"Instant local capability · {CatalogAdapters.FormatBundleSize(skill.TotalSizeBytes)}"
            : "Ready-to-use workspace skill.";
        var icon = isMicroModel
            ? (string.IsNullOrWhiteSpace(skill.Icon) ? "cpu" : skill.Icon)
            : CatalogAdapters.ResolveCapabilityIcon(skill.SkillId, skill.Icon);
        return new ListBoxItem(
            Id: $"marketplace:skill:{skill.SkillId}",
            Title: skill.Title,
            Subtitle: !string.IsNullOrWhiteSpace(skill.Summary) ? skill.Summary : defaultSummary,
            Group: groupLabel,
            Icon: icon,
            Badge: badgeText,
            BadgeTone: badgeTone);
    }
}

internal sealed class ExperienceCatalogAdapter(
    IReadOnlyDictionary<string, InstalledExperienceRecord> installedMap) : ICatalogItemAdapter<ExperienceManifest>
{
    public bool Matches(ExperienceManifest e, string q, string category, bool allCategories)
        => (allCategories || string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase))
            && CatalogAdapters.ContainsAny(q, e.Title, e.Summary, e.ExperienceId, e.Publisher, e.Category);

    public ListBoxItem ToListBoxItem(ExperienceManifest exp, string groupLabel)
    {
        var isInstalled = installedMap.TryGetValue(exp.ExperienceId, out var inst);
        var hasUpdate = isInstalled && (!string.Equals(inst!.Sha256, exp.Sha256, StringComparison.OrdinalIgnoreCase)
            || AppVersions.Compare(exp.Version, inst.Version) > 0);
        return new ListBoxItem(
            Id: $"marketplace:exp:{exp.ExperienceId}",
            Title: exp.Title,
            Subtitle: !string.IsNullOrWhiteSpace(exp.Summary) ? exp.Summary : "Verified workspace skill.",
            Group: groupLabel,
            Icon: CatalogAdapters.ResolveCapabilityIcon(exp.ExperienceId, exp.Icon),
            Badge: hasUpdate ? "Update" : isInstalled ? "Installed" : $"v{exp.Version}",
            BadgeTone: hasUpdate ? "accent" : isInstalled ? "done" : "neutral");
    }
}

internal sealed class AppCatalogAdapter : ICatalogItemAdapter<GalleryEntry>
{
    public bool Matches(GalleryEntry a, string q, string category, bool allCategories)
    {
        var appCat = string.IsNullOrWhiteSpace(a.Kind) ? string.Empty
            : string.Equals(a.Kind, "app", StringComparison.OrdinalIgnoreCase) ? "Apps" : a.Kind.Trim();
        return (allCategories || string.Equals(appCat, category, StringComparison.OrdinalIgnoreCase) || string.Equals(a.Kind, category, StringComparison.OrdinalIgnoreCase))
            && CatalogAdapters.ContainsAny(q, a.Title, a.Description, a.Name, a.Publisher);
    }

    public ListBoxItem ToListBoxItem(GalleryEntry app, string groupLabel)
    {
        var appId = $"{app.Publisher}/{app.Name}";
        return new ListBoxItem(
            Id: $"marketplace:app:{appId}",
            Title: app.Title,
            Subtitle: !string.IsNullOrWhiteSpace(app.Description) ? app.Description : (string.IsNullOrWhiteSpace(app.Publisher) ? app.Name : appId),
            Group: groupLabel,
            Icon: CatalogAdapters.ResolveAppIcon(app),
            Badge: app.UpdateAvailable ? "Update" : app.Installed ? "Installed" : null,
            BadgeTone: app.UpdateAvailable ? "accent" : app.Installed ? "done" : "neutral");
    }
}
