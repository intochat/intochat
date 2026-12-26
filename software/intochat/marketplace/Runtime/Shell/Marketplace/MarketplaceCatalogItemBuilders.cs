using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.AI.Knowledge;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;

internal static class MarketplaceCatalogItemBuilders
{
    internal static (SoftwareSkillManifest[] Skills, GalleryEntry[] Apps, KnowledgePackManifest[] Packs) DeduplicateCatalog(MarketplaceAppState state)
    {
        var skills = CatalogAdapters.DeduplicateByKey(
            (state.Skills ?? []).Where(static s => s is not null && !string.IsNullOrWhiteSpace(s.SkillId))
                .Select(static s => s with { SkillId = SkillIdentityMigration.NormalizeId(s.SkillId) }),
            static s => s.SkillId);
        var apps = CatalogAdapters.DeduplicateByKey(
            (state.Apps ?? []).Where(static a => a is not null && !string.Equals(a.Kind, "connection", StringComparison.OrdinalIgnoreCase)),
            static a => $"{a.Publisher}/{a.Name}");
        var packs = CatalogAdapters.DeduplicateByKey(
            (state.KnowledgePacks ?? []).Where(static p => p is not null && !string.IsNullOrWhiteSpace(p.PackCid.Value)),
            static p => p.PackCid.Value);
        return (skills, apps, packs);
    }

    internal static (HashSet<string>, HashSet<string>) BuildMembershipSets(MarketplaceAppState state)
    {
        var installedSet = new HashSet<string>((state.InstalledSkillIds ?? []).Select(SkillIdentityMigration.NormalizeId), StringComparer.OrdinalIgnoreCase);
        var inhibitedSet = new HashSet<string>((state.InhibitedSkillIds ?? []).Select(SkillIdentityMigration.NormalizeId), StringComparer.OrdinalIgnoreCase);
        return (installedSet, inhibitedSet);
    }

    internal static List<ListBoxItem> BuildCatalogItems(
        MarketplaceAppState state, SoftwareSkillManifest[] skills, GalleryEntry[] apps, KnowledgePackManifest[] packs,
        HashSet<string> installedSet, HashSet<string> inhibitedSet)
    {
        var items = new List<ListBoxItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var activeTab = MarketplaceViewRenderer.NormalizeActiveTab(state.Tab);
        if (activeTab == "apps")
        {
            var appAdapter = new AppCatalogAdapter();
            var filteredApps = CatalogAdapters.FilterCatalogItems(apps, state.SearchQuery, state.Category, appAdapter);
            AppendAdapted(items, seen, filteredApps, appAdapter, $"Apps ({filteredApps.Length})");
        }
        else if (activeTab == "knowledge packs")
        {
            AppendKnowledgePacks(items, seen, packs, state);
        }
        else
        {
            AppendFilteredSkills(items, seen, skills, state, installedSet, inhibitedSet);
        }

        return items;
    }

    private static void AppendKnowledgePacks(List<ListBoxItem> items, HashSet<string> seen, KnowledgePackManifest[] packs, MarketplaceAppState state)
    {
        var q = state.SearchQuery?.Trim() ?? string.Empty;
        var installed = new HashSet<string>(state.InstalledKnowledgePackCids ?? [], StringComparer.OrdinalIgnoreCase);
        var trustByCid = BuildTrustScoreMap(state);
        var filtered = packs.Where(p => CatalogAdapters.ContainsAny(q, p.Name, p.PackCid.Value, p.PublisherBrainId.Value, p.SchemaVersion)).ToArray();
        var group = $"Knowledge Packs ({filtered.Length})";
        foreach (var pack in filtered)
        {
            var id = $"marketplace:pack:{pack.PackCid.Value}";
            if (!seen.Add(id)) { continue; }
            var badge = installed.Contains(pack.PackCid.Value) ? "Installed" : $"v{pack.SchemaVersion}";
            var trustSuffix = trustByCid.TryGetValue(pack.PackCid.Value, out var score) ? $" · Trust {score:0.00}" : string.Empty;
            items.Add(new ListBoxItem(id, pack.Name, $"{pack.NodeCount} nodes · {pack.EdgeCount} edges{trustSuffix} · @{pack.PublisherBrainId.Value}", group, "network", badge, installed.Contains(pack.PackCid.Value) ? "done" : "neutral"));
        }
    }

    private static Dictionary<string, double> BuildTrustScoreMap(MarketplaceAppState state)
    {
        var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (state.KnowledgePacks is not { Length: > 0 } packs || state.KnowledgePackTrustScores is not { Length: > 0 } scores)
        {
            return map;
        }

        var count = Math.Min(packs.Length, scores.Length);
        for (var i = 0; i < count; i++)
        {
            if (!string.IsNullOrWhiteSpace(packs[i]?.PackCid.Value))
            {
                map[packs[i].PackCid.Value] = scores[i];
            }
        }

        return map;
    }

    private static void AppendFilteredSkills(
        List<ListBoxItem> items, HashSet<string> seen, SoftwareSkillManifest[] skills,
        MarketplaceAppState state, HashSet<string> installedSet, HashSet<string> inhibitedSet)
    {
        var filter = MarketplaceViewRenderer.NormalizeSkillFilter(state.SkillFilter);
        var filteredSkills = skills.Where(s => MatchesSkillFilter(s, filter)).ToArray();
        var microAdapter = new SkillCatalogAdapter(installedSet, inhibitedSet, isMicroModel: true);
        var capAdapter = new SkillCatalogAdapter(installedSet, inhibitedSet, isMicroModel: false);
        var micro = CatalogAdapters.FilterCatalogItems(filteredSkills.Where(static s => s.CompiledHeadCount > 0).ToArray(), state.SearchQuery, state.Category, microAdapter);
        var caps = CatalogAdapters.FilterCatalogItems(filteredSkills.Where(static s => s.CompiledHeadCount <= 0).ToArray(), state.SearchQuery, state.Category, capAdapter);
        var label = $"Skills ({micro.Length + caps.Length})";
        AppendAdapted(items, seen, micro, microAdapter, label);
        AppendAdapted(items, seen, caps, capAdapter, label);
    }

    private static bool MatchesSkillFilter(SoftwareSkillManifest s, string filter) => filter switch
    {
        "micro-model" => s.CompiledHeadCount > 0,
        "reactive" => s.CompiledHeadCount <= 0 && s.ScriptCount > 0,
        "playbook" => s.CompiledHeadCount <= 0 && s.ScriptCount == 0,
        "preset" => string.Equals(s.Category, "Preset", StringComparison.OrdinalIgnoreCase),
        _ => true,
    };

    private static void AppendAdapted<T>(List<ListBoxItem> target, HashSet<string> seen, T[] items, ICatalogItemAdapter<T> adapter, string groupLabel)
    {
        foreach (var item in items)
        {
            var boxItem = adapter.ToListBoxItem(item, groupLabel);
            if (seen.Add(boxItem.Id)) { target.Add(boxItem); }
        }
    }

    internal static Node RenderDetailPane(
        MarketplaceAppState state,
        HashSet<string> installedSkillSet,
        HashSet<string> inhibitedSkillSet)
        => string.Equals(state.SelectedKind, "knowledge-pack", StringComparison.Ordinal) && state.SelectedKnowledgePack is { } pack
            ? RenderKnowledgePackDetail(pack, state)
            : MarketplaceConsentRenderer.RenderInspector(state, installedSkillSet, inhibitedSkillSet);

    private static Node RenderKnowledgePackDetail(KnowledgePackManifest pack, MarketplaceAppState state)
    {
        var isInstalled = (state.InstalledKnowledgePackCids ?? []).Any(c => string.Equals(c, pack.PackCid.Value, StringComparison.OrdinalIgnoreCase));
        var trustByCid = BuildTrustScoreMap(state);
        var trustDisplay = trustByCid.TryGetValue(pack.PackCid.Value, out var score) ? score.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "N/A";
        var cta = isInstalled
            ? Kit.Button("Uninstall", new MarketplaceUninstallKnowledgePack(pack.PackCid.Value), ButtonVariant.DangerSecondary, "trash-2", $"marketplace:uninstall-pack:{pack.PackCid.Value}", small: true)
            : Kit.Button("Install", new MarketplaceInstallKnowledgePack(pack.PackCid.Value), ButtonVariant.Primary, "download", $"marketplace:install-pack:{pack.PackCid.Value}", small: true);
        return VStack(
            Space.Md,
            new Card(pack.Name, $"by @{pack.PublisherBrainId.Value} · Schema v{pack.SchemaVersion}",
            [
                new DataTable($"Knowledge Pack · {pack.Name}", ["Field", "Value"],
                [
                    ["Pack CID", CatalogAdapters.ShortSha(pack.PackCid.Value)],
                    ["CSR Digest", CatalogAdapters.ShortSha(pack.CsrBinaryDigest.Value)],
                    ["Graph Size", $"{pack.NodeCount} nodes · {pack.EdgeCount} edges"],
                    ["EigenTrust", trustDisplay],
                ]),
                cta
            ]));
    }
}
