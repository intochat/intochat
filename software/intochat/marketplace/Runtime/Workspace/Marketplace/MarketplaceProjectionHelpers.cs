using IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class MarketplaceProjectionHelpers
{
    public static (SkillIndexEntry[] Skills, bool Changed) NormalizePersistedCatalog(SkillIndexEntry[]? rawSkills)
    {
        var anyChanged = false;
        var skillMap = new Dictionary<string, SkillIndexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in rawSkills ?? [])
        {
            if (item?.Manifest?.SkillId is not { Length: > 0 } rawId) { anyChanged = true; continue; }
            var migrated = SkillIdentityMigration.TryMigrateLegacyId(rawId, out var canonicalId);
            if (migrated || skillMap.ContainsKey(canonicalId)) { anyChanged = true; }
            skillMap[canonicalId] = migrated ? item with { Manifest = item.Manifest with { SkillId = canonicalId } } : item;
        }
        var nextSkills = skillMap.Values.OrderBy(static s => s.Manifest.SkillId, StringComparer.OrdinalIgnoreCase).ToArray();
        var changed = anyChanged || nextSkills.Length != (rawSkills?.Length ?? 0);
        return (nextSkills, changed);
    }
}
