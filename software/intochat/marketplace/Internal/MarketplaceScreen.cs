using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Internal;

[GenerateSerializer, Alias("app.marketplace.state")]
internal sealed record MarketplaceScreenState(
    [property: Id(0)] string Tab = "apps",
    [property: Id(1)] string SkillFilter = "all",
    [property: Id(2)] string SearchQuery = "",
    [property: Id(3)] string? SelectedId = null,
    [property: Id(4)] MarketplaceListing[]? Apps = null,
    [property: Id(5)] SoftwareSkillManifest[]? Skills = null,
    [property: Id(6)] KnowledgePackManifest[]? KnowledgePacks = null,
    [property: Id(7)] double[]? KnowledgePackTrustScores = null,
    [property: Id(8)] MarketplaceSourceDescriptor[]? Sources = null,
    [property: Id(9)] string? Status = null)
{
    public MarketplaceScreenState() : this("apps", "all", "", null, [], [], [], [], BuiltInKnowledgePacksAndPresets.DefaultSources, null) { }
}

[Signal("marketplace.open")]
public sealed record MarketplaceOpen(string? Input = null, string? View = null, string? Section = null) : Signal;

[Signal("marketplace.refresh")]
public sealed record MarketplaceRefresh : Signal;

[Signal("marketplace.search")]
public sealed record MarketplaceSearch(string? Value = null) : Signal;

[Signal("marketplace.set-tab")]
public sealed record MarketplaceSetTab(string? Value = null, string? Tab = null) : Signal;

[Signal("marketplace.set-skill-filter")]
public sealed record MarketplaceSetSkillFilter(string Filter = "all") : Signal;

[Signal("marketplace.select")]
public sealed record MarketplaceSelectItem(string Id) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MarketplaceScreenState))]
internal sealed partial class MarketplaceScreenJsonContext : JsonSerializerContext;

[GrainType("app.marketplace")]
[OwnerSurface]
[Screen("app.marketplace", Title = "Marketplace", Icon = "store", Category = "Workspace", Dock = 3)]
internal sealed class MarketplaceScreen(
    [PersistentState("app-marketplace", "brain-state")] IPersistentState<MarketplaceScreenState> state,
    IGrainFactory? grains = null)
    : Screen<MarketplaceScreenState>(state)
{
    static MarketplaceScreen()
    {
        RuntimeProtocol.Register(MarketplaceScreenJsonContext.Default);
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
    }

    public ISoftwareAllowancePolicy? AllowancePolicy { get; set; }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<MarketplaceScreen>(
        "marketplace",
        "2.0.0",
        description: "Browse SHA-verified software, knowledge packs, and skills.",
        operations:
        [
            new("open", "Open Marketplace on the requested tab."),
            new("refresh", "Refresh Marketplace listings."),
        ]);

    public View Render() => Preview(State);

    protected override View Render(MarketplaceScreenState s)
    {
        var apps = s.Apps ?? [];
        var packs = s.KnowledgePacks ?? [];
        var skills = s.Skills ?? [];
        var query = (s.SearchQuery ?? string.Empty).Trim();

        var tabItems = new TabStripItem[]
        {
            new("apps", $"Apps ({apps.Length})"),
            new("packs", $"Knowledge Packs ({packs.Length})"),
            new("skills", $"Skills & Presets ({skills.Length})"),
        };

        var listNodes = new List<Node>();
        if (s.Tab == "skills")
        {
            listNodes.Add(Ui.HStack(
                Space.Xs,
                FilterBtn("all", "All", s.SkillFilter),
                FilterBtn("skill", "Skills", s.SkillFilter),
                FilterBtn("preset", "Presets", s.SkillFilter)));

            foreach (var sk in skills)
            {
                var isPreset = string.Equals(sk.Category, "Preset", StringComparison.OrdinalIgnoreCase);
                if (s.SkillFilter == "preset" && !isPreset) { continue; }
                if (s.SkillFilter == "skill" && isPreset) { continue; }
                if (query.Length > 0 && !sk.Title.Contains(query, StringComparison.OrdinalIgnoreCase) && !sk.SkillId.Contains(query, StringComparison.OrdinalIgnoreCase)) { continue; }
                listNodes.Add(ItemBtn($"skill:{sk.SkillId}", sk.Title, s.SelectedId));
            }
        }
        else if (s.Tab == "packs")
        {
            foreach (var pack in packs)
            {
                if (query.Length > 0 && !pack.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) { continue; }
                listNodes.Add(ItemBtn($"pack:{pack.PackCid.Value}", pack.Name, s.SelectedId));
            }
        }
        else
        {
            foreach (var app in apps)
            {
                if (query.Length > 0 && !app.Title.Contains(query, StringComparison.OrdinalIgnoreCase) && !app.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) { continue; }
                listNodes.Add(ItemBtn($"app:{app.Publisher}/{app.Name}", app.Title, s.SelectedId));
            }
        }

        if (listNodes.Count == 0)
        {
            listNodes.Add(Ui.EmptyState("No matching items", "Try clearing your search or switching tabs."));
        }

        var sourcesLabel = FormatSources(s.Sources);
        var master = Ui.Panel(
            key: "panel:catalog",
            title: "Marketplace",
            subtitle: sourcesLabel,
            surface: SurfaceKind.Recessed,
            child: Ui.VStack(
                Space.Sm,
                Ui.Text(sourcesLabel, tone: "subtle"),
                Ui.HStack(
                    Space.Xs,
                    Ui.TextBox(key: "textbox:search", label: "Search", onSubmit: new MarketplaceSearch(), kind: TextBoxKind.Search, value: s.SearchQuery, placeholder: "Search apps, packs, skills...", liveChange: true),
                    Ui.Button(key: "btn:refresh", label: "Refresh", signal: new MarketplaceRefresh(), variant: ButtonVariant.Ghost, icon: Icons.RefreshCw, small: true)),
                Ui.Tabs(key: "tabs:catalog", selectedId: s.Tab, items: tabItems, signal: new MarketplaceSetTab()),
                Ui.VStack(Space.Xs, [.. listNodes])));

        var detail = Ui.Panel(
            key: "panel:detail",
            title: s.SelectedId ?? "Catalog Overview",
            child: Ui.VStack(
                Space.Md,
                Ui.Heading(s.SelectedId ?? "Select an item", 2, s.Status ?? "Inspect verified software, skills, and knowledge packs."),
                s.Status is { Length: > 0 } st ? Ui.StatusPill(StatusKind.Done, st) : null));

        return new View("Marketplace", Ui.SplitPane(master, detail, ratio: 0.36));
    }

    private static Button FilterBtn(string filter, string label, string active)
        => Ui.Button($"btn:filter-{filter}", label, new MarketplaceSetSkillFilter(filter),
            variant: string.Equals(active, filter, StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Soft : ButtonVariant.Ghost,
            small: true);

    private static Button ItemBtn(string id, string title, string? selectedId)
        => Ui.Button($"btn:item-{id}", title, new MarketplaceSelectItem(id),
            variant: string.Equals(selectedId, id, StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Soft : ButtonVariant.Ghost);

    private static string FormatSources(MarketplaceSourceDescriptor[]? sources)
    {
        var list = sources is { Length: > 0 } ? sources : BuiltInKnowledgePacksAndPresets.DefaultSources;
        var names = list.Select(static s => s.RequireBddVerification ? $"{s.DisplayName} (BDD Verified)" : s.DisplayName);
        return $"Sources: {string.Join(" · ", names)}";
    }

    [On]
    public Task On(MarketplaceOpen msg)
    {
        var tab = NormalizeTab(msg.Section ?? msg.View ?? msg.Input);
        return Show(State with { Tab = tab });
    }

    [On]
    public async Task On(MarketplaceRefresh _)
    {
        var apps = State.Apps ?? [];
        var skills = State.Skills ?? [];
        if (grains is not null)
        {
            try
            {
                var catalog = grains.GetGrain<Contracts.Marketplace.IMarketplace>(Contracts.Marketplace.IMarketplace.Key);
                apps = await catalog.List();
                skills = await catalog.ListSkills();
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
        }
        await Show(State with { Apps = apps, Skills = skills, Status = "Marketplace refreshed." });
    }

    [On]
    public Task On(MarketplaceSearch msg) => Show(State with { SearchQuery = msg.Value?.Trim() ?? string.Empty });

    [On]
    public Task On(MarketplaceSetTab msg) => Show(State with { Tab = NormalizeTab(msg.Value ?? msg.Tab) });

    [On]
    public Task On(MarketplaceSetSkillFilter msg) => Show(State with { SkillFilter = string.IsNullOrWhiteSpace(msg.Filter) ? "all" : msg.Filter.Trim().ToLowerInvariant() });

    [On]
    public Task On(MarketplaceSelectItem msg) => Show(State with { SelectedId = msg.Id });

    private static string NormalizeTab(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "packs" or "knowledge" => "packs",
        "skills" or "presets" => "skills",
        _ => "apps",
    };
}
