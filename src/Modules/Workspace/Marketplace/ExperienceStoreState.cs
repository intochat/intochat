using IntoChat.OS.Modules.Apps.Installations;

namespace IntoChat.OS.Modules.Apps;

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
            var canonicalRef = CapabilityRef.Parse(canonicalId);
            var normalized = migrated || !string.Equals(item.Publisher, canonicalRef.Publisher, StringComparison.Ordinal)
                ? item with { ExperienceId = canonicalId, Publisher = canonicalRef.Publisher } : item;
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

    public static async Task<Dictionary<string, InstalledExperienceRecord>> MergeLedgerRecordsAsync(
        IInstallationStore? activeLedger, InstalledExperienceRecord[] legacyRecords, CancellationToken ct)
    {
        HashSet<string>? migratedSet = activeLedger is null ? null
            : new HashSet<string>(await activeLedger.ListMigrated(ct).ConfigureAwait(true), StringComparer.OrdinalIgnoreCase);
        var byId = new Dictionary<string, InstalledExperienceRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var legacy in legacyRecords)
        {
            if (string.IsNullOrWhiteSpace(legacy.ExperienceId)) { continue; }
            if (migratedSet is not null && (migratedSet.Contains("apps.experiences:legacy") || migratedSet.Contains($"experience:{legacy.ExperienceId}")))
            { continue; }
            byId[legacy.ExperienceId] = legacy;
        }
        if (activeLedger is null) { return byId; }
        foreach (var record in await activeLedger.List(ct).ConfigureAwait(true))
        {
            var canonicalId = SkillIdentityMigration.NormalizeId(record.Id.Key);
            var isPack = record.Kind == CapabilityKind.Skill
                && (SkillIdentityMigration.IsShippedCapabilityPack(canonicalId)
                    || (record.Requirements?.ScreenAppKeys?.Length ?? 0) > 0
                    || byId.ContainsKey(canonicalId));
            if (record.Kind != CapabilityKind.Experience && !isPack) { continue; }
            var r = CapabilityRef.Parse(canonicalId);
            byId.TryGetValue(canonicalId, out var existing);
            byId[canonicalId] = new InstalledExperienceRecord(canonicalId, r.Publisher, record.Version, record.Title ?? r.Slug,
                record.Consent ?? record.Digest, existing?.MountedScripts ?? [], existing?.ActivatedScreens ?? [],
                existing?.SeededRuleIds ?? [], record.InstalledAt);
        }
        return byId;
    }
}
