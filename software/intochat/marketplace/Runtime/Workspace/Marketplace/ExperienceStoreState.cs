using IntoChat.Apps.Marketplace;

namespace IntoChat.Modules.Apps;

[GenerateSerializer, Alias("apps.experience-store-state")]
internal sealed record ExperienceStoreState
{
    [Id(0)] public InstalledExperienceRecord[] Installed { get; init; } = [];
}

internal static class ExperienceStoreStateHelpers
{
    public static InstalledExperienceRecord[] NormalizeLegacyRecords(InstalledExperienceRecord[]? raw, out bool changed)
    {
        if (raw is not { Length: > 0 }) { changed = false; return []; }
        var byId = new Dictionary<string, InstalledExperienceRecord>(StringComparer.OrdinalIgnoreCase);
        var anyChanged = false;
        foreach (var item in raw)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.ExperienceId)) { anyChanged = true; continue; }
            var migrated = SkillIdentityMigration.TryMigrateLegacyId(item.ExperienceId, out var canonicalId);
            var (publisher, _) = SkillIdentityMigration.ParseCapabilityKey(canonicalId);
            var normalized = migrated || !string.Equals(item.Publisher, publisher, StringComparison.Ordinal)
                ? item with { ExperienceId = canonicalId, Publisher = publisher } : item;
            if (migrated) { anyChanged = true; }
            if (byId.TryGetValue(canonicalId, out var existing))
            {
                anyChanged = true;
                if (normalized.InstalledAt >= existing.InstalledAt) { byId[canonicalId] = normalized; }
            }
            else { byId[canonicalId] = normalized; }
        }
        changed = anyChanged || byId.Count != raw.Length;
        return [.. byId.Values.OrderBy(static r => r.Title, StringComparer.OrdinalIgnoreCase)];
    }
}
