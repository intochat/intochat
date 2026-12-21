using DigitalBrain.Graph;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Marketplace;

internal static class MarketplaceCatalogItemBuilders
{
    internal static (SkillManifest[] Skills, ExperienceManifest[] Experiences, GalleryEntry[] Apps, KnowledgePackManifest[] Packs) DeduplicateCatalog(MarketplaceAppState state)
    {
        var skills = CatalogAdapters.DeduplicateByKey(
            (state.Skills ?? []).Where(static s => s is not null && !string.IsNullOrWhiteSpace(s.SkillId))
                .Select(static s => s with { SkillId = SkillIdentityMigration.NormalizeId(s.SkillId) }),
            static s => s.SkillId);
        var skillIdSet = new HashSet<string>(skills.Select(static s => s.SkillId), StringComparer.OrdinalIgnoreCase);
        var experiences = CatalogAdapters.DeduplicateByKey(
            (state.Experiences ?? []).Where(static e => e is not null && !string.IsNullOrWhiteSpace(e.ExperienceId))
                .Select(static e => e with { ExperienceId = SkillIdentityMigration.NormalizeId(e.ExperienceId) })
                .Where(e => !skillIdSet.Contains(e.ExperienceId)),
            static e => e.ExperienceId);
        var apps = CatalogAdapters.DeduplicateByKey(
            (state.Apps ?? []).Where(static a => a is not null && !string.Equals(a.Kind, "connection", StringComparison.OrdinalIgnoreCase)),
            static a => $"{a.Publisher}/{a.Name}");
        var packs = CatalogAdapters.DeduplicateByKey(
            (state.KnowledgePacks ?? []).Where(static p => p is not null && !string.IsNullOrWhiteSpace(p.PackCid.Value)),
            static p => p.PackCid.Value);
        return (skills, experiences, apps, packs);
    }

    internal static (Dictionary<string, InstalledExperienceRecord>, HashSet<string>, HashSet<string>) BuildMembershipSets(MarketplaceAppState state)
    {
        var installedMap = new Dictionary<string, InstalledExperienceRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var inst in state.InstalledExperiences ?? [])
        {
            if (inst is not null && !string.IsNullOrWhiteSpace(inst.ExperienceId))
            {
                installedMap[SkillIdentityMigration.NormalizeId(inst.ExperienceId)] = inst;
            }
        }

        var installedSet = new HashSet<string>((state.InstalledSkillIds ?? []).Select(SkillIdentityMigration.NormalizeId), StringComparer.OrdinalIgnoreCase);
        foreach (var expId in installedMap.Keys) { installedSet.Add(expId); }
        var inhibitedSet = new HashSet<string>((state.InhibitedSkillIds ?? []).Select(SkillIdentityMigration.NormalizeId), StringComparer.OrdinalIgnoreCase);
        return (installedMap, installedSet, inhibitedSet);
    }

    internal static List<ListBoxItem> BuildCatalogItems(
        MarketplaceAppState state, SkillManifest[] skills, ExperienceManifest[] experiences, GalleryEntry[] apps, KnowledgePackManifest[] packs,
        Dictionary<string, InstalledExperienceRecord> installedMap, HashSet<string> installedSet, HashSet<string> inhibitedSet)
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
            AppendFilteredSkills(items, seen, skills, experiences, state, installedMap, installedSet, inhibitedSet);
        }

        return items;
    }

    private static void AppendKnowledgePacks(List<ListBoxItem> items, HashSet<string> seen, KnowledgePackManifest[] packs, MarketplaceAppState state)
    {
        var q = state.SearchQuery?.Trim() ?? string.Empty;
        var installed = new HashSet<string>(state.InstalledKnowledgePackCids ?? [], StringComparer.OrdinalIgnoreCase);
        var filtered = packs.Where(p => CatalogAdapters.ContainsAny(q, p.Name, p.PackCid.Value, p.PublisherBrainId.Value, p.SchemaVersion)).ToArray();
        var group = $"Knowledge Packs ({filtered.Length})";
        foreach (var pack in filtered)
        {
            var id = $"marketplace:pack:{pack.PackCid.Value}";
            if (!seen.Add(id)) { continue; }
            var badge = installed.Contains(pack.PackCid.Value) ? "Installed" : $"v{pack.SchemaVersion}";
            items.Add(new ListBoxItem(id, pack.Name, $"{pack.NodeCount} nodes · {pack.EdgeCount} edges · @{pack.PublisherBrainId.Value}", group, "network", badge, installed.Contains(pack.PackCid.Value) ? "done" : "neutral"));
        }
    }

    private static void AppendFilteredSkills(
        List<ListBoxItem> items, HashSet<string> seen, SkillManifest[] skills, ExperienceManifest[] experiences,
        MarketplaceAppState state, Dictionary<string, InstalledExperienceRecord> installedMap, HashSet<string> installedSet, HashSet<string> inhibitedSet)
    {
        var filter = MarketplaceViewRenderer.NormalizeSkillFilter(state.SkillFilter);
        var filteredSkills = skills.Where(s => MatchesSkillFilter(s, filter)).ToArray();
        var microAdapter = new SkillCatalogAdapter(installedSet, inhibitedSet, isMicroModel: true);
        var capAdapter = new SkillCatalogAdapter(installedSet, inhibitedSet, isMicroModel: false);
        var expAdapter = new ExperienceCatalogAdapter(installedMap);
        var micro = CatalogAdapters.FilterCatalogItems(filteredSkills.Where(static s => s.CompiledHeadCount > 0).ToArray(), state.SearchQuery, state.Category, microAdapter);
        var caps = CatalogAdapters.FilterCatalogItems(filteredSkills.Where(static s => s.CompiledHeadCount <= 0).ToArray(), state.SearchQuery, state.Category, capAdapter);
        var exps = CatalogAdapters.FilterCatalogItems(experiences.Where(e => MatchesExperienceFilter(e, filter)).ToArray(), state.SearchQuery, state.Category, expAdapter);
        var label = $"Skills ({micro.Length + caps.Length + exps.Length})";
        AppendAdapted(items, seen, micro, microAdapter, label);
        AppendAdapted(items, seen, caps, capAdapter, label);
        AppendAdapted(items, seen, exps, expAdapter, label);
    }

    private static bool MatchesSkillFilter(SkillManifest s, string filter) => filter switch
    {
        "micro-model" => s.CompiledHeadCount > 0,
        "reactive" => s.CompiledHeadCount <= 0 && s.ScriptCount > 0,
        "playbook" => s.CompiledHeadCount <= 0 && s.ScriptCount == 0,
        _ => true,
    };

    private static bool MatchesExperienceFilter(ExperienceManifest e, string filter) => filter switch
    {
        "micro-model" => false,
        "reactive" => e.ScriptCount > 0,
        "playbook" => e.ScriptCount == 0,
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
        MarketplaceAppState state, IReadOnlyDictionary<string, InstalledExperienceRecord> installedMap,
        HashSet<string> installedSkillSet, HashSet<string> inhibitedSkillSet, ScreenControlKit? controls)
        => string.Equals(state.SelectedKind, "knowledge-pack", StringComparison.Ordinal) && state.SelectedKnowledgePack is { } pack
            ? RenderKnowledgePackDetail(pack, state)
            : MarketplaceConsentRenderer.RenderInspector(state, installedMap, installedSkillSet, inhibitedSkillSet, controls);

    private static Node RenderKnowledgePackDetail(KnowledgePackManifest pack, MarketplaceAppState state)
    {
        var isInstalled = (state.InstalledKnowledgePackCids ?? []).Any(c => string.Equals(c, pack.PackCid.Value, StringComparison.OrdinalIgnoreCase));
        var cta = isInstalled
            ? DangerButton("Uninstall", "trash-2").Small().Key($"marketplace:uninstall-pack:{pack.PackCid.Value}").Sends(new MarketplaceUninstallKnowledgePack(pack.PackCid.Value)).ToNode()
            : PrimaryButton("Install", "download").Small().Key($"marketplace:install-pack:{pack.PackCid.Value}").Sends(new MarketplaceInstallKnowledgePack(pack.PackCid.Value)).ToNode();
        return VStack(Space.Md)[
            Card(pack.Name, $"by @{pack.PublisherBrainId.Value} · Schema v{pack.SchemaVersion}")[
                RecordCard("Knowledge Pack", pack.Name,
                [
                    new("Pack CID", CatalogAdapters.ShortSha(pack.PackCid.Value)),
                    new("CSR Digest", CatalogAdapters.ShortSha(pack.CsrBinaryDigest.Value)),
                    new("Graph Size", $"{pack.NodeCount} nodes · {pack.EdgeCount} edges"),
                ]),
                cta
            ]
        ];
    }
}
