using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.Cloud.Mesh;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;

internal sealed partial class MarketplaceApp
{
    private async Task<MarketplaceAppState> LoadCatalogAsync(MarketplaceAppState basis)
    {
        var skills = OrderSkills(DeduplicateSkills(await LoadDirectoryListingsAsync(basis)));
        var (installedIds, inhibitedIds, installedPackCids) = await LoadSkillInstallStatesAsync(basis);
        var apps = await TryReadAppsAsync(basis.Apps ?? []);
        var (packs, packScores) = await TryReadRankedKnowledgePacksAsync(basis.KnowledgePacks ?? []);
        var sources = await TryReadSourcesAsync(basis.Sources ?? []);

        return basis with
        {
            Apps = DeduplicateApps(apps),
            Skills = skills,
            InstalledSkillIds = installedIds,
            InhibitedSkillIds = inhibitedIds,
            KnowledgePacks = packs,
            KnowledgePackTrustScores = packScores,
            InstalledKnowledgePackCids = installedPackCids,
            Sources = sources,
        };
    }

    private async Task<SoftwareSkillManifest[]> LoadDirectoryListingsAsync(MarketplaceAppState basis)
    {
        SoftwareSkillManifest[] skills = basis.Skills ?? [];
        if (MarketplaceDirectory is { } dir)
        {
            try { skills = await dir.ListSkills(); }
            catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "ListSkills"); }
        }

        if (_shippedSkills is not null)
        {
            var shipped = _shippedSkills.Select(static s => s.Bundle.Manifest).Where(static m => m is not null);
            skills = skills.Length == 0 ? [.. shipped] : [.. shipped, .. skills];
        }

        return skills;
    }

    private async Task<(string[] Installed, string[] Inhibited, string[] InstalledPacks)> LoadSkillInstallStatesAsync(
        MarketplaceAppState basis)
    {
        var installed = new HashSet<string>(
            (basis.InstalledSkillIds ?? []).Select(static id => SkillIdentityMigration.NormalizeId(id)),
            StringComparer.OrdinalIgnoreCase);

        if (BehaviorHost is { } host)
        {
            try
            {
                foreach (var script in await host.ListMountedAsync())
                {
                    if (!string.IsNullOrWhiteSpace(script.SoftwareKey))
                    {
                        installed.Add(SkillIdentityMigration.NormalizeId(script.SoftwareKey));
                    }
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogOptionalSkipped(_logger, error, "BehaviorHost.ListMounted");
            }
        }

        return ([.. installed], basis.InhibitedSkillIds ?? [], basis.InstalledKnowledgePackCids ?? []);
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
        TrustEdge[] positiveEdges = packs.Length >= 3
            ? [.. BuiltInKnowledgePacksAndPresets.DefaultPositiveTrustEdges.Select(static e => new TrustEdge(e.SourceIndex, e.TargetIndex, e.Weight))]
            : [];
        var ranked = RankKnowledgePacksByTrust(packs, positiveEdges, [], new HashSet<int>(), preTrust);
        return ([.. ranked.Select(static r => r.Pack)], [.. ranked.Select(static r => r.TrustScore)]);
    }

    private async Task<MarketplaceSourceDescriptor[]> TryReadSourcesAsync(MarketplaceSourceDescriptor[] fallback)
    {
        if (MarketplaceDirectory is { } dir)
        {
            try
            {
                var listed = await dir.ListSources();
                if (listed is { Length: > 0 }) { return listed; }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogOptionalSkipped(_logger, error, "ListSources");
            }
        }

        return fallback is { Length: > 0 } ? fallback : BuiltInKnowledgePacksAndPresets.DefaultSources;
    }

    private async Task<GalleryEntry[]> TryReadAppsAsync(GalleryEntry[] fallback)
    {
        if (AppStore is not { } store) { return fallback; }
        try { return [.. await store.List()]; }
        catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "AppStore.List"); return fallback; }
    }

    private async Task<SoftwareSkillPackage?> ReadSkillBundleAsync(string skillId)
    {
        var canonical = SkillIdentityMigration.NormalizeId(skillId);
        if (MarketplaceDirectory is { } dir)
        {
            try { if (await dir.ReadSkill(canonical) is { } bundle) { return bundle; } }
            catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "ReadSkill"); }
        }

        return _shippedSkills?.Select(static r => r.Bundle).FirstOrDefault(b => b?.Manifest is not null && string.Equals(SkillIdentityMigration.NormalizeId(b.Manifest.SkillId), canonical, StringComparison.OrdinalIgnoreCase));
    }

    private static SoftwareSkillManifest[] DeduplicateSkills(SoftwareSkillManifest[] skills)
    {
        if (skills is not { Length: > 0 }) { return []; }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<SoftwareSkillManifest>(skills.Length);
        foreach (var skill in skills)
        {
            if (skill is null || string.IsNullOrWhiteSpace(skill.SkillId)) { continue; }
            var canonical = SkillIdentityMigration.NormalizeId(skill.SkillId);
            if (seen.Add(canonical)) { result.Add(string.Equals(canonical, skill.SkillId, StringComparison.Ordinal) ? skill : skill with { SkillId = canonical }); }
        }

        return [.. result];
    }

    private static GalleryEntry[] DeduplicateApps(GalleryEntry[] apps)
        => apps is not { Length: > 0 } ? [] : CatalogAdapters.DeduplicateByKey(apps.Where(static a => !string.IsNullOrWhiteSpace(a.Name)), static a => $"{a.Publisher}/{a.Name}");

    private static SoftwareSkillManifest[] OrderSkills(SoftwareSkillManifest[] skills)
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