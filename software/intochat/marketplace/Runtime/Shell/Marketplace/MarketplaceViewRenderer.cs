using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Models;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;

internal static class MarketplaceViewRenderer
{
    public static Node Render(MarketplaceAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (skills, apps, packs) = MarketplaceCatalogItemBuilders.DeduplicateCatalog(state);
        var (installedSkillSet, inhibitedSkillSet) = MarketplaceCatalogItemBuilders.BuildMembershipSets(state);
        var catalogItems = MarketplaceCatalogItemBuilders.BuildCatalogItems(state, skills, apps, packs, installedSkillSet, inhibitedSkillSet);
        var masterNodes = new List<Node>
        {
            BuildSearchNode(state),
            BuildSourcesStrip(state.Sources),
            BuildTabsNode(state, apps.Length, packs.Length, skills.Length),
        };
        if (string.Equals(NormalizeActiveTab(state.Tab), "skills", StringComparison.Ordinal))
        {
            masterNodes.Add(BuildSkillFilterRow(state.SkillFilter));
        }
        masterNodes.Add(BuildCatalogListNode(state, catalogItems, SelectedCompositeId(state)));

        var master = VStack(Space.Md, [.. masterNodes]);
        var detail = MarketplaceCatalogItemBuilders.RenderDetailPane(state, installedSkillSet, inhibitedSkillSet);
        var header = HStack(
            Space.Sm,
            new Heading("Marketplace", 2, "Install apps, knowledge packs, and skills."),
            new Spacer(0),
            Kit.Button("Refresh", new MarketplaceRefresh(), ButtonVariant.Ghost, "refresh-cw", "marketplace:refresh", small: true));
        return VStack(
            Space.Sm,
            header,
            BuildBannerStack(state),
            new SplitPane(master, detail, 348) { ExtentStorageKey = "marketplace-shell" });
    }

    internal static string NormalizeActiveTab(string? tab) => tab?.Trim().ToLowerInvariant() switch
    {
        "knowledge packs" or "knowledge-packs" or "knowledgepacks" or "packs" => "knowledge packs",
        "skills" or "micro-models" => "skills",
        _ => "apps",
    };

    internal static string NormalizeSkillFilter(string? filter) => filter?.Trim().ToLowerInvariant() switch
    {
        "reactive" => "reactive",
        "micro-model" or "micromodel" => "micro-model",
        "playbook" => "playbook",
        "preset" or "presets" => "preset",
        _ => "all",
    };

    private static Node BuildSourcesStrip(MarketplaceSourceDescriptor[]? sources)
    {
        var names = sources is { Length: > 0 }
            ? sources.Where(static s => s.Enabled).Select(static s => s.DisplayName).ToArray()
            : ["Local", "Private", "Official Store (BDD Verified)"];
        var label = names.Length > 0
            ? $"Sources: {string.Join(" · ", names)}"
            : "Sources: Local · Private · Official Store (BDD Verified)";
        return new Text(label);
    }

    private static Node BuildSearchNode(MarketplaceAppState state)
        => (Field("Search", FieldKind.Search, "Search apps, knowledge packs, and skills…", "marketplace:search") with { Value = state.SearchQuery }).SendsOnChange(new MarketplaceSearch());

    private static Node BuildTabsNode(MarketplaceAppState state, int appsCount, int packsCount, int skillsCount)
    {
        var active = NormalizeActiveTab(state.Tab);
        return HStack(
            Space.Xs,
            TabPill("apps", $"Apps ({appsCount})", active),
            TabPill("knowledge packs", $"Knowledge Packs ({packsCount})", active),
            TabPill("skills", $"Skills & Presets ({skillsCount})", active));
    }

    private static Node BuildSkillFilterRow(string? currentFilter)
    {
        var active = NormalizeSkillFilter(currentFilter);
        return HStack(
            Space.Xs,
            FilterPill("all", "All", active),
            FilterPill("reactive", "Reactive", active),
            FilterPill("micro-model", "Micro-Model", active),
            FilterPill("playbook", "Playbook", active),
            FilterPill("preset", "Presets", active));
    }

    private static Node TabPill(string id, string label, string active)
        => Kit.Button(
            label,
            new MarketplaceSetTab(id),
            string.Equals(id, active, StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Primary : ButtonVariant.Ghost,
            key: $"marketplace:tab:{id}",
            small: true);

    private static Node FilterPill(string id, string label, string active)
        => Kit.Button(
            label,
            new MarketplaceSetSkillFilter(id),
            string.Equals(id, active, StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Primary : ButtonVariant.Ghost,
            key: $"marketplace:skill-filter:{id}",
            small: true);

    private static Node BuildCatalogListNode(MarketplaceAppState state, List<ListBoxItem> items, string? selectedId)
    {
        if (items.Count == 0)
        {
            return VStack(
                Space.Md,
                new LottieNode(MotionAssets.EmptyBrain, Width: 52, Height: 52, FallbackIcon: "sparkles", AutomationName: "Empty catalog"),
                new EmptyStateNode("No Matching Items", string.IsNullOrWhiteSpace(state.SearchQuery)
                    ? "Refresh the catalog to browse apps, knowledge packs, and skills."
                    : $"Nothing matched '{state.SearchQuery}'."));
        }

        return VStack(Space.Xs, [.. items.Select(item => (Node)new NavItemNode(
            item.Id, item.Title, item.Icon ?? "layout-grid", item.Id,
            Selected: string.Equals(item.Id, selectedId, StringComparison.OrdinalIgnoreCase),
            Badge: item.Badge, Command: Sends(new MarketplaceSelectCatalogItem(item.Id)), Subtitle: item.Subtitle))]);
    }

    private static string? SelectedCompositeId(MarketplaceAppState state)
        => string.IsNullOrEmpty(state.SelectedId) ? null : state.SelectedKind switch
        {
            "skill" => $"marketplace:skill:{state.SelectedId}",
            "knowledge-pack" => $"marketplace:pack:{state.SelectedId}",
            "app" => $"marketplace:app:{state.SelectedId}",
            _ => null,
        };

    private static Node? BuildBannerStack(MarketplaceAppState state)
    {
        var banners = new List<Node>();
        if (!string.IsNullOrWhiteSpace(state.Error)) { banners.Add(new InfoBar("Marketplace notice", state.Error!, "error", Key: "marketplace:error")); }
        else if (!string.IsNullOrWhiteSpace(state.Status)) { banners.Add(new InfoBar("Marketplace", state.Status!, "done", Key: "marketplace:status")); }
        if (state.ConsentSheet is { } sheet) { banners.Add(MarketplaceConsentRenderer.RenderConsentSheet(sheet)); }
        return banners.Count switch { 0 => null, 1 => banners[0], _ => VStack(Space.Sm, [.. banners]) };
    }
}
