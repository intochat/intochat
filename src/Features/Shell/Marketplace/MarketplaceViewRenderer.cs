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
        var (skills, experiences, apps, packs) = MarketplaceCatalogItemBuilders.DeduplicateCatalog(state);
        var (installedMap, installedSkillSet, inhibitedSkillSet) = MarketplaceCatalogItemBuilders.BuildMembershipSets(state);
        var catalogItems = MarketplaceCatalogItemBuilders.BuildCatalogItems(state, skills, experiences, apps, packs, installedMap, installedSkillSet, inhibitedSkillSet);
        var masterNodes = new List<Node>
        {
            BuildSearchNode(state, controls),
            BuildTabsNode(state, apps.Length, packs.Length, skills.Length + experiences.Length, controls),
        };
        if (string.Equals(NormalizeActiveTab(state.Tab), "skills", StringComparison.Ordinal))
        {
            masterNodes.Add(BuildSkillFilterRow(state.SkillFilter));
        }
        masterNodes.Add(BuildCatalogListNode(state, catalogItems, SelectedCompositeId(state), controls));

        return MasterDetail(
            key: "marketplace-shell",
            title: "Marketplace",
            subtitle: "Install apps, knowledge packs, and skills.",
            master: VStack(Space.Md, [.. masterNodes]),
            detail: MarketplaceCatalogItemBuilders.RenderDetailPane(state, installedMap, installedSkillSet, inhibitedSkillSet, controls),
            headerActions: GhostButton("Refresh", "refresh-cw").Small().Key("marketplace:refresh").Sends(new MarketplaceRefresh()).ToNode(),
            banner: BuildBannerStack(state),
            masterWidth: 348);
    }

    internal static string NormalizeActiveTab(string? tab) => tab?.Trim().ToLowerInvariant() switch
    {
        "knowledge packs" or "knowledge-packs" or "knowledgepacks" or "packs" => "knowledge packs",
        "skills" or "micro-models" or "experiences" => "skills",
        _ => "apps",
    };

    internal static string NormalizeSkillFilter(string? filter) => filter?.Trim().ToLowerInvariant() switch
    {
        "reactive" => "reactive",
        "micro-model" or "micromodel" => "micro-model",
        "playbook" => "playbook",
        _ => "all",
    };

    private static Node BuildSearchNode(MarketplaceAppState state, ScreenControlKit? controls)
        => controls is { } ui
            ? ui.SearchBox("marketplace:search", "Search apps, knowledge packs, and skills…", value: state.SearchQuery, onSearch: Sends(new MarketplaceSearch()))
            : SearchField("Search apps, knowledge packs, and skills…").Key("marketplace:search").NoLabel().Value(state.SearchQuery).SendsOnChange(Sends(new MarketplaceSearch()));

    private static Node BuildTabsNode(MarketplaceAppState state, int appsCount, int packsCount, int skillsCount, ScreenControlKit? controls)
    {
        var active = NormalizeActiveTab(state.Tab);
        if (controls is { } ui)
        {
            TabStripItem[] items =
            [
                new("apps", "Apps", Icon: "layout-grid", Badge: $"{appsCount}"),
                new("knowledge packs", "Knowledge Packs", Icon: "network", Badge: $"{packsCount}"),
                new("skills", "Skills", Icon: "sparkles", Badge: $"{skillsCount}"),
            ];
            return ui.Tabs("marketplace:tabs", items, selectedId: active, onSelect: Sends(new MarketplaceSetTab()));
        }

        return HStack(Space.Xs)[
            TabPill("apps", $"Apps ({appsCount})", active),
            TabPill("knowledge packs", $"Knowledge Packs ({packsCount})", active),
            TabPill("skills", $"Skills ({skillsCount})", active)
        ];
    }

    private static Node BuildSkillFilterRow(string? currentFilter)
    {
        var active = NormalizeSkillFilter(currentFilter);
        return HStack(Space.Xs)[
            FilterPill("all", "All", active),
            FilterPill("reactive", "Reactive", active),
            FilterPill("micro-model", "Micro-Model", active),
            FilterPill("playbook", "Playbook", active)
        ];
    }

    private static Node TabPill(string id, string label, string active)
        => (string.Equals(id, active, StringComparison.OrdinalIgnoreCase) ? PrimaryButton(label) : GhostButton(label))
            .Small().Key($"marketplace:tab:{id}").Sends(new MarketplaceSetTab(id)).ToNode();

    private static Node FilterPill(string id, string label, string active)
        => (string.Equals(id, active, StringComparison.OrdinalIgnoreCase) ? PrimaryButton(label) : GhostButton(label))
            .Small().Key($"marketplace:skill-filter:{id}").Sends(new MarketplaceSetSkillFilter(id)).ToNode();

    private static Node BuildCatalogListNode(MarketplaceAppState state, List<ListBoxItem> items, string? selectedId, ScreenControlKit? controls)
    {
        if (items.Count == 0)
        {
            return VStack(Space.Md)[
                Lottie(MotionAssets.EmptyBrain, width: 52, height: 52, fallbackIcon: "sparkles", automationName: "Empty catalog"),
                Empty("No Matching Items", string.IsNullOrWhiteSpace(state.SearchQuery)
                    ? "Refresh the catalog to browse apps, knowledge packs, and skills."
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
            "knowledge-pack" => $"marketplace:pack:{state.SelectedId}",
            "app" => $"marketplace:app:{state.SelectedId}",
            _ => null,
        };

    private static Node? BuildBannerStack(MarketplaceAppState state)
    {
        var banners = new List<Node>();
        if (!string.IsNullOrWhiteSpace(state.Error)) { banners.Add(Banner("Marketplace notice", state.Error!, tone: "error", key: "marketplace:error")); }
        else if (!string.IsNullOrWhiteSpace(state.Status)) { banners.Add(Banner("Marketplace", state.Status!, tone: "done", key: "marketplace:status")); }
        if (state.ConsentSheet is { } sheet) { banners.Add(MarketplaceConsentRenderer.RenderConsentSheet(sheet)); }
        return banners.Count switch { 0 => null, 1 => banners[0], _ => VStack(Space.Sm, [.. banners]) };
    }
}
