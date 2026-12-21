using DigitalBrain.Graph;
using IntoChat.Mesh;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Marketplace;

public sealed partial class MarketplaceApp
{
    private async Task<MarketplaceAppState> LoadCatalogAsync(MarketplaceAppState basis)
    {
        var (experiences, skills) = await LoadDirectoryListingsAsync(basis);
        skills = OrderSkills(DeduplicateSkills(skills));
        var skillIds = new HashSet<string>(skills.Select(static s => s.SkillId), StringComparer.OrdinalIgnoreCase);
        experiences = [.. DeduplicateExperiences(experiences).Where(e => !skillIds.Contains(SkillIdentityMigration.NormalizeId(e.ExperienceId)))];

        var installedExps = await TryReadInstalledExperiencesAsync(basis.InstalledExperiences ?? []);
        var (installedIds, inhibitedIds, installedPackCids) = await LoadSkillInstallStatesAsync(installedExps);
        var sharedCards = await TryReadSharedCardsAsync(basis.SharedSkillCards ?? []);
        var apps = await TryReadAppsAsync(basis.Apps ?? []);
        var (packs, packScores) = await TryReadRankedKnowledgePacksAsync(basis.KnowledgePacks ?? []);

        return basis with
        {
            Experiences = experiences,
            InstalledExperiences = installedExps,
            Apps = DeduplicateApps(apps),
            Skills = skills,
            InstalledSkillIds = installedIds,
            InhibitedSkillIds = inhibitedIds,
            SharedSkillCards = sharedCards,
            KnowledgePacks = packs,
            KnowledgePackTrustScores = packScores,
            InstalledKnowledgePackCids = installedPackCids,
        };
    }

    private async Task<(ExperienceManifest[] Experiences, SkillManifest[] Skills)> LoadDirectoryListingsAsync(MarketplaceAppState basis)
    {
        ExperienceManifest[] experiences = basis.Experiences ?? [];
        SkillManifest[] skills = basis.Skills ?? [];
        if (MarketplaceDirectory is { } dir)
        {
            try { experiences = await dir.ListExperiences(); }
            catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "ListExperiences"); }
            try { skills = await dir.ListSkills(); }
            catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "ListSkills"); }
        }

        if (_shippedSkills is not null)
        {
            var shipped = _shippedSkills.Select(static s => s.Bundle.Manifest).Where(static m => m is not null);
            skills = skills.Length == 0 ? [.. shipped] : [.. shipped, .. skills];
        }

        return (experiences, skills);
    }

    private async Task<InstalledExperienceRecord[]> TryReadInstalledExperiencesAsync(InstalledExperienceRecord[] fallback)
    {
        if (ExperienceStore is not { } store)
        {
            return fallback;
        }

        try { return await store.ListInstalled(); }
        catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "ListInstalled"); return fallback; }
    }

    private async Task<(string[] Installed, string[] Inhibited, string[] InstalledPacks)> LoadSkillInstallStatesAsync(InstalledExperienceRecord[] installedExps)
    {
        var installed = new HashSet<string>(installedExps.Where(static e => e is not null && !string.IsNullOrWhiteSpace(e.ExperienceId)).Select(static e => SkillIdentityMigration.NormalizeId(e.ExperienceId)), StringComparer.OrdinalIgnoreCase);
        var inhibited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var installedPacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Installations is not { } store)
        {
            return ([.. installed], [.. inhibited], []);
        }

        try
        {
            foreach (var i in await store.List())
            {
                if (i.Kind == CapabilityKind.Package && string.Equals(i.Id.Publisher, "pack", StringComparison.OrdinalIgnoreCase)) { installedPacks.Add(i.Id.Slug); continue; }
                if (i.Kind is not (CapabilityKind.Skill or CapabilityKind.Experience)) { continue; }
                var normId = SkillIdentityMigration.NormalizeId(i.Id.Key);
                if (string.IsNullOrWhiteSpace(normId)) { continue; }
                installed.Add(normId);
                if (!i.Enabled) { inhibited.Add(normId); }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "Installations.List(Skill)"); }

        return ([.. installed], [.. inhibited], [.. installedPacks]);
    }

    private async Task<(KnowledgePackManifest[] Packs, double[] Scores)> TryReadRankedKnowledgePacksAsync(KnowledgePackManifest[] fallback)
    {
        var packs = fallback;
        if (MarketplaceDirectory is { } dir)
        {
            try { packs = await dir.ListKnowledgePacks(); }
            catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "ListKnowledgePacks"); }
        }

        if (packs.Length == 0) { return ([], []); }
        var preTrust = new double[packs.Length];
        Array.Fill(preTrust, 1.0 / packs.Length);
        var ranked = RankKnowledgePacksByTrust(packs, [], [], new HashSet<int>(), preTrust);
        return ([.. ranked.Select(static r => r.Pack)], [.. ranked.Select(static r => r.TrustScore)]);
    }

    private async Task<MeshSharedSkillCard[]> TryReadSharedCardsAsync(MeshSharedSkillCard[] fallback)
    {
        if (MeshDirectory is not { } mesh) { return fallback; }
        try { return await mesh.ListSharedSkills(); }
        catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "Mesh.ListSharedSkills"); return fallback; }
    }

    private async Task<GalleryEntry[]> TryReadAppsAsync(GalleryEntry[] fallback)
    {
        if (AppStore is not { } store) { return fallback; }
        try { return [.. await store.List()]; }
        catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "AppStore.List"); return fallback; }
    }

    private async Task<SkillBundle?> ReadSkillBundleAsync(string skillId)
    {
        var canonical = SkillIdentityMigration.NormalizeId(skillId);
        if (MarketplaceDirectory is { } dir)
        {
            try { if (await dir.ReadSkill(canonical) is { } bundle) { return bundle; } }
            catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "ReadSkill"); }
        }

        return _shippedSkills?.Select(static r => r.Bundle).FirstOrDefault(b => b?.Manifest is not null && string.Equals(SkillIdentityMigration.NormalizeId(b.Manifest.SkillId), canonical, StringComparison.OrdinalIgnoreCase));
    }

    private static SkillManifest[] DeduplicateSkills(SkillManifest[] skills)
    {
        if (skills is not { Length: > 0 }) { return []; }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<SkillManifest>(skills.Length);
        foreach (var skill in skills)
        {
            if (skill is null || string.IsNullOrWhiteSpace(skill.SkillId)) { continue; }
            var canonical = SkillIdentityMigration.NormalizeId(skill.SkillId);
            if (seen.Add(canonical)) { result.Add(string.Equals(canonical, skill.SkillId, StringComparison.Ordinal) ? skill : skill with { SkillId = canonical }); }
        }

        return [.. result];
    }

    private static ExperienceManifest[] DeduplicateExperiences(ExperienceManifest[] experiences)
        => experiences is not { Length: > 0 } ? [] : CatalogAdapters.DeduplicateByKey(experiences, static e => SkillIdentityMigration.NormalizeId(e.ExperienceId));

    private static GalleryEntry[] DeduplicateApps(GalleryEntry[] apps)
        => apps is not { Length: > 0 } ? [] : CatalogAdapters.DeduplicateByKey(apps.Where(static a => !string.IsNullOrWhiteSpace(a.Name)), static a => $"{a.Publisher}/{a.Name}");

    private static SkillManifest[] OrderSkills(SkillManifest[] skills)
    {
        static int Priority(string id) => id.ToLowerInvariant() switch
        {
            "intochat/codebase-guardian" => 0,
            "intochat/senior-csharp-ddd-architect" => 1,
            "intochat/remove-background" => 2,
            "intochat/meeting-zettelkasten" => 3,
            "intochat/sales-icp-qualifier" => 4,
            "intochat/creative-studio" => 5,
            "intochat/lottie-creator" => 6,
            "intochat/software-engineering" => 7,
            _ => 10,
        };

        return [.. skills.OrderBy(static s => Priority(s.SkillId)).ThenBy(static s => s.Title, StringComparer.OrdinalIgnoreCase)];
    }

    public static IReadOnlyList<(KnowledgePackManifest Pack, double TrustScore)> RankKnowledgePacksByTrust(
        IReadOnlyList<KnowledgePackManifest> packs,
        IReadOnlyList<TrustEdge> positiveEdges,
        IReadOnlyList<TrustEdge> negativeEdges,
        IReadOnlySet<int> revokedNodes,
        ReadOnlySpan<double> preTrust)
    {
        ArgumentNullException.ThrowIfNull(packs);
        if (packs.Count == 0)
        {
            return [];
        }

        var scores = TrustGraphRanking.ComputeEigenTrust(packs.Count, positiveEdges, negativeEdges, revokedNodes, preTrust);
        var ranked = new (KnowledgePackManifest Pack, double TrustScore)[packs.Count];
        for (var i = 0; i < packs.Count; i++)
        {
            ranked[i] = (packs[i], scores[i]);
        }

        Array.Sort(ranked, static (a, b) => b.TrustScore.CompareTo(a.TrustScore));
        return ranked;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional Marketplace query skipped for '{Operation}'.")]
    private static partial void LogOptionalSkipped(ILogger logger, Exception error, string operation);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Micro-model skill install failed for '{SkillId}'.")]
    private static partial void LogSkillInstallFailed(ILogger logger, Exception error, string skillId);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Micro-model skill inhibit failed for '{SkillId}'.")]
    private static partial void LogSkillInhibitFailed(ILogger logger, Exception error, string skillId);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Micro-model skill uninstall failed for '{SkillId}'.")]
    private static partial void LogSkillUninstallFailed(ILogger logger, Exception error, string skillId);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Micro-model skill publish failed for '{SkillId}'.")]
    private static partial void LogSkillPublishFailed(ILogger logger, Exception error, string skillId);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Micro-model skill share failed for '{SkillId}'.")]
    private static partial void LogSkillShareFailed(ILogger logger, Exception error, string skillId);
}
