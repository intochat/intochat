using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.OS.Modules.Apps;

internal static class MarketplaceProjectionHelpers
{
    public static (SkillIndexEntry[] Skills, ExperienceIndexEntry[] Experiences, bool Changed) NormalizePersistedCatalog(
        SkillIndexEntry[]? rawSkills, ExperienceIndexEntry[]? rawExperiences)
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
        var expMap = new Dictionary<string, ExperienceIndexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in rawExperiences ?? [])
        {
            if (item?.Manifest?.ExperienceId is not { Length: > 0 } rawId) { anyChanged = true; continue; }
            var migrated = SkillIdentityMigration.TryMigrateLegacyId(rawId, out var canonicalId);
            if (migrated || expMap.ContainsKey(canonicalId)) { anyChanged = true; }
            expMap[canonicalId] = migrated ? item with { Manifest = item.Manifest with { ExperienceId = canonicalId } } : item;
        }
        var nextSkills = skillMap.Values.OrderBy(static s => s.Manifest.SkillId, StringComparer.OrdinalIgnoreCase).ToArray();
        var nextExperiences = expMap.Values.OrderBy(static e => e.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase).ToArray();
        var changed = anyChanged || nextSkills.Length != (rawSkills?.Length ?? 0) || nextExperiences.Length != (rawExperiences?.Length ?? 0);
        return (nextSkills, nextExperiences, changed);
    }

    public static SkillIndexEntry ProjectExperienceEntryToSkill(ExperienceIndexEntry exp, string canonicalId)
    {
        var m = exp.Manifest;
        var r = CapabilityRef.Parse(canonicalId);
        return new(new SkillManifest(canonicalId, r.Publisher, m.Version, m.Title, m.Summary, m.Icon,
            string.IsNullOrWhiteSpace(m.Category) ? "Skill" : m.Category, m.RequiredContracts ?? [],
            0, 0, 0, m.ScriptCount, m.FeatureCount, 0L, exp.Digest, m.PublishedAt ?? DateTimeOffset.UnixEpoch,
            m.ScreenAppKeys is { Length: > 0 } ? m.ScreenAppKeys : null, m.OwnerRuleCount), exp.CasHash, exp.Digest);
    }

    public static SkillBundle ProjectExperienceBundleToSkill(ExperienceBundle exp, string canonicalId)
    {
        var m = exp.Manifest;
        var r = CapabilityRef.Parse(canonicalId);
        var manifest = new SkillManifest(canonicalId, r.Publisher, m.Version, m.Title, m.Summary, m.Icon,
            string.IsNullOrWhiteSpace(m.Category) ? "Skill" : m.Category, m.RequiredContracts ?? [], 0,
            exp.Expertise?.Zettels?.Length ?? 0, exp.Expertise?.Rules?.Length ?? 0, exp.Scripts?.Length ?? 0, exp.FeatureFiles?.Length ?? 0,
            0L, string.Empty, m.PublishedAt ?? DateTimeOffset.UnixEpoch,
            m.ScreenAppKeys is { Length: > 0 } ? m.ScreenAppKeys : null, exp.OwnerRules?.Length ?? 0);
        var digest = SkillBundle.ComputeDigest(manifest, [], [], exp.Expertise, exp.Scripts, exp.FeatureFiles, exp.OwnerRules);
        var cert = new EvalCertificate(digest, 1, 1.0, 0.5, 0.5, 0.0, 0, exp.FeatureFiles?.Length ?? 0, exp.FeatureFiles?.Length ?? 0,
            manifest.PublishedAt, string.Empty, string.Empty);
        return new(manifest with { Sha256 = digest }, [], [], exp.Expertise, exp.Scripts ?? [], exp.FeatureFiles ?? [], cert,
            string.Empty, digest, exp.OwnerRules is { Length: > 0 } ? exp.OwnerRules : null);
    }

    public static ExperienceBundle ProjectSkillToExperience(SkillBundle skill)
    {
        var m = skill.Manifest;
        var manifest = new ExperienceManifest(m.SkillId, m.Publisher, m.Version, m.Title, m.Summary, m.Icon, m.Category,
            m.ScreenAppKeys ?? [], m.RequiredEntityContracts ?? [], string.Empty, skill.Scripts?.Length ?? 0,
            skill.FeatureFiles?.Length ?? 0, skill.OwnerRules?.Length ?? 0, true, m.PublishedAt);
        return new ExperienceBundle(manifest, skill.Scripts ?? [], skill.FeatureFiles ?? [], skill.OwnerRules ?? [], skill.Expertise).WithComputedDigest();
    }
}
