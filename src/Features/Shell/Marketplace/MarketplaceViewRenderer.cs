using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Marketplace;

internal static class MarketplaceViewRenderer
{
    public static Node Render(MarketplaceAppState state, ScreenControlKit? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        var skills = CatalogAdapters.DeduplicateByKey(
            (state.Skills ?? []).Where(static s => s is not null && !string.IsNullOrWhiteSpace(s.SkillId))
                .Select(static s => s with { SkillId = SkillIdentityMigration.NormalizeId(s.SkillId) }),
            static s => s.SkillId);
        var skillIdSet = new HashSet<string>(skills.Select(static s => s.SkillId), StringComparer.OrdinalIgnoreCase);
        var microModels = skills.Where(static s => s.CompiledHeadCount > 0).ToArray();
        var capabilitySkills = skills.Where(static s => s.CompiledHeadCount <= 0).ToArray();
        var experiences = CatalogAdapters.DeduplicateByKey(
            (state.Experiences ?? []).Where(static e => e is not null && !string.IsNullOrWhiteSpace(e.ExperienceId))
                .Select(static e => e with { ExperienceId = SkillIdentityMigration.NormalizeId(e.ExperienceId) })
                .Where(e => !skillIdSet.Contains(e.ExperienceId)),
            static e => e.ExperienceId);
        var apps = CatalogAdapters.DeduplicateByKey(
            (state.Apps ?? []).Where(static a => a is not null && !string.Equals(a.Kind, "connection", StringComparison.OrdinalIgnoreCase)),
            static a => $"{a.Publisher}/{a.Name}");

        var (installedMap, installedSkillSet, inhibitedSkillSet) = BuildMembershipSets(state);
        var catalogItems = BuildCatalogItems(state, capabilitySkills, microModels, experiences, apps, installedMap, installedSkillSet, inhibitedSkillSet);
        var masterPane = VStack(Space.Md)[
            BuildSearchNode(state, controls),
            BuildTabsNode(state, capabilitySkills.Length + experiences.Length, microModels.Length, apps.Length, controls),
            BuildCatalogListNode(state, catalogItems, SelectedCompositeId(state), controls)
        ];

        return MasterDetail(
            key: "marketplace-shell",
            title: "Marketplace",
            subtitle: "Verified skills and workspace apps for your brain.",
            master: masterPane,
            detail: MarketplaceConsentRenderer.RenderInspector(state, installedMap, installedSkillSet, inhibitedSkillSet, controls),
            headerActions: GhostButton("Refresh", "refresh-cw").Small().Key("marketplace:refresh").Sends(new MarketplaceRefresh()).ToNode(),
            banner: BuildBannerStack(state),
            masterWidth: 348);
    }

    private static (Dictionary<string, InstalledExperienceRecord>, HashSet<string>, HashSet<string>) BuildMembershipSets(MarketplaceAppState state)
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
        foreach (var expId in installedMap.Keys)
        {
            installedSet.Add(expId);
        }

        var inhibitedSet = new HashSet<string>((state.InhibitedSkillIds ?? []).Select(SkillIdentityMigration.NormalizeId), StringComparer.OrdinalIgnoreCase);
        return (installedMap, installedSet, inhibitedSet);
    }

    private static List<ListBoxItem> BuildCatalogItems(
        MarketplaceAppState state,
        SkillManifest[] capabilitySkills,
        SkillManifest[] microModels,
        ExperienceManifest[] experiences,
        GalleryEntry[] apps,
        Dictionary<string, InstalledExperienceRecord> installedMap,
        HashSet<string> installedSet,
        HashSet<string> inhibitedSet)
    {
        var capAdapter = new SkillCatalogAdapter(installedSet, inhibitedSet, isMicroModel: false);
        var modelAdapter = new SkillCatalogAdapter(installedSet, inhibitedSet, isMicroModel: true);
        var expAdapter = new ExperienceCatalogAdapter(installedMap);
        var appAdapter = new AppCatalogAdapter();

        var items = new List<ListBoxItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (state.Tab is "all" or "experiences")
        {
            var caps = CatalogAdapters.FilterCatalogItems(capabilitySkills, state.SearchQuery, state.Category, capAdapter);
            var exps = CatalogAdapters.FilterCatalogItems(experiences, state.SearchQuery, state.Category, expAdapter);
            var group = $"Skills ({caps.Length + exps.Length})";
            AppendAdapted(items, seen, caps, capAdapter, group);
            AppendAdapted(items, seen, exps, expAdapter, group);
        }

        if (state.Tab is "all" or "skills")
        {
            var models = CatalogAdapters.FilterCatalogItems(microModels, state.SearchQuery, state.Category, modelAdapter);
            AppendAdapted(items, seen, models, modelAdapter, $"Micro-Models ({models.Length})");
        }

        if (state.Tab is "all" or "apps")
        {
            var filteredApps = CatalogAdapters.FilterCatalogItems(apps, state.SearchQuery, state.Category, appAdapter);
            AppendAdapted(items, seen, filteredApps, appAdapter, $"Apps ({filteredApps.Length})");
        }

        return items;
    }

    private static void AppendAdapted<T>(List<ListBoxItem> target, HashSet<string> seen, T[] items, ICatalogItemAdapter<T> adapter, string groupLabel)
    {
        foreach (var item in items)
        {
            var boxItem = adapter.ToListBoxItem(item, groupLabel);
            if (seen.Add(boxItem.Id))
            {
                target.Add(boxItem);
            }
        }
    }

    private static Node BuildSearchNode(MarketplaceAppState state, ScreenControlKit? controls)
        => controls is { } ui
            ? ui.SearchBox("marketplace:search", "Search skills and apps…", value: state.SearchQuery, onSearch: Sends(new MarketplaceSearch()))
            : SearchField("Search skills and apps…").Key("marketplace:search").NoLabel().Value(state.SearchQuery).SendsOnChange(Sends(new MarketplaceSearch()));

    private static Node BuildTabsNode(MarketplaceAppState state, int skillsCount, int modelsCount, int appsCount, ScreenControlKit? controls)
    {
        if (controls is { } ui)
        {
            TabStripItem[] items =
            [
                new("all", "All"),
                new("experiences", "Skills", Icon: "sparkles", Badge: $"{skillsCount}"),
                new("skills", "Micro-Models", Icon: "cpu", Badge: $"{modelsCount}"),
                new("apps", "Apps", Icon: "layout-grid", Badge: $"{appsCount}"),
            ];
            return ui.Tabs("marketplace:tabs", items, selectedId: state.Tab, onSelect: Sends(new MarketplaceSetTab()));
        }

        return HStack(Space.Xs)[
            TabPill("all", "All", state.Tab),
            TabPill("experiences", $"Skills ({skillsCount})", state.Tab),
            TabPill("skills", $"Micro-Models ({modelsCount})", state.Tab),
            TabPill("apps", $"Apps ({appsCount})", state.Tab)
        ];
    }

    private static Node TabPill(string id, string label, string active)
        => (string.Equals(id, active, StringComparison.OrdinalIgnoreCase) ? PrimaryButton(label) : GhostButton(label))
            .Small().Key($"marketplace:tab:{id}").Sends(new MarketplaceSetTab(id)).ToNode();

    private static Node BuildCatalogListNode(MarketplaceAppState state, List<ListBoxItem> items, string? selectedId, ScreenControlKit? controls)
    {
        if (items.Count == 0)
        {
            return VStack(Space.Md)[
                Lottie(MotionAssets.EmptyBrain, width: 52, height: 52, fallbackIcon: "sparkles", automationName: "Empty catalog"),
                Empty("No Matching Items", string.IsNullOrWhiteSpace(state.SearchQuery)
                    ? "Refresh the catalog to browse skills and workspace apps."
                    : $"Nothing matched '{state.SearchQuery}'.")
            ];
        }

        if (controls is { } ui)
        {
            return ui.ListView("marketplace:catalog", items, selectedId, showAppIcons: true, automationName: "Marketplace catalog", onSelect: Sends(new MarketplaceSelectCatalogItem()));
        }

        return VStack(Space.Xs, [.. items.Select(item => NavItem(
            key: item.Id, label: item.Title, icon: item.Icon ?? "layout-grid", action: item.Id,
            selected: string.Equals(item.Id, selectedId, StringComparison.OrdinalIgnoreCase),
            badge: item.Badge, command: Sends(new MarketplaceSelectCatalogItem(item.Id)), subtitle: item.Subtitle))]);
    }

    private static string? SelectedCompositeId(MarketplaceAppState state)
        => string.IsNullOrEmpty(state.SelectedId) ? null : state.SelectedKind switch
        {
            "skill" => $"marketplace:skill:{state.SelectedId}",
            "experience" => $"marketplace:exp:{state.SelectedId}",
            "app" => $"marketplace:app:{state.SelectedId}",
            _ => null,
        };

    private static Node? BuildBannerStack(MarketplaceAppState state)
    {
        var banners = new List<Node>();
        if (!string.IsNullOrWhiteSpace(state.Error))
        {
            banners.Add(Banner("Marketplace notice", state.Error!, tone: "error", key: "marketplace:error"));
        }
        else if (!string.IsNullOrWhiteSpace(state.Status))
        {
            banners.Add(Banner("Marketplace", state.Status!, tone: "done", key: "marketplace:status"));
        }

        if (state.ConsentSheet is { } sheet)
        {
            banners.Add(MarketplaceConsentRenderer.RenderConsentSheet(sheet));
        }

        return banners.Count switch { 0 => null, 1 => banners[0], _ => VStack(Space.Sm, [.. banners]) };
    }
}
