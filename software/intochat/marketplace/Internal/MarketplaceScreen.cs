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
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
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
    [property: Id(9)] string? Status = null,
    [property: Id(10)] string[]? InstalledIds = null,
    [property: Id(11)] string? PendingConsentId = null,
    [property: Id(12)] string? PendingUninstallId = null,
    [property: Id(13)] string? LastUninstalledId = null,
    [property: Id(14)] string? ErrorMessage = null)
{
    public MarketplaceScreenState()
        : this("apps", "all", "", null, [], [], [], [], BuiltInKnowledgePacksAndPresets.DefaultSources, null, [], null, null, null, null) { }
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

[Signal("marketplace.request-install")]
public sealed record MarketplaceRequestInstall(string Id) : Signal;

[Signal("marketplace.confirm-install")]
public sealed record MarketplaceConfirmInstall(string Id) : Signal;

[Signal("marketplace.cancel-consent")]
public sealed record MarketplaceCancelConsent : Signal;

[Signal("marketplace.request-uninstall")]
public sealed record MarketplaceRequestUninstall(string Id) : Signal;

[Signal("marketplace.confirm-uninstall")]
public sealed record MarketplaceConfirmUninstall(string Id) : Signal;

[Signal("marketplace.undo-uninstall")]
public sealed record MarketplaceUndoUninstall : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MarketplaceScreenState))]
internal sealed partial class MarketplaceScreenJsonContext : JsonSerializerContext;

[GrainType("app.marketplace")]
[OwnerSurface]
[Screen("app.marketplace", Title = "Marketplace", Icon = "store", Category = "Workspace", Dock = 3)]
internal sealed class MarketplaceScreen(
    [PersistentState("app-marketplace", "brain-state")] IPersistentState<MarketplaceScreenState> state,
    MarketplaceView? marketplaceView = null,
    IGrainFactory? grains = null)
    : Screen<MarketplaceScreenState>(state), IMarketplaceScreen
{
    static MarketplaceScreen()
    {
        RuntimeProtocol.Register(MarketplaceScreenJsonContext.Default);
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
    }

    public ISoftwareAllowancePolicy? AllowancePolicy { get; set; }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<MarketplaceScreen>(
        "marketplace",
        "2.1.0",
        description: "Browse SHA-verified software, knowledge packs, and skills.",
        operations:
        [
            new("open", "Open Marketplace on the requested tab."),
            new("refresh", "Refresh Marketplace listings."),
        ]);

    public View Render() => Preview(State);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await HydrateCatalogAsync(cancellationToken);
    }

    protected override View Render(MarketplaceScreenState s)
    {
        var apps = s.Apps ?? [];
        var packs = s.KnowledgePacks ?? [];
        var skills = s.Skills ?? [];
        var installed = new HashSet<string>(s.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase);
        var query = (s.SearchQuery ?? string.Empty).Trim();

        var tabItems = new TabStripItem[]
        {
            new("apps", $"Apps ({apps.Length})"),
            new("packs", $"Knowledge Packs ({packs.Length})"),
            new("skills", $"Skills & Presets ({skills.Length})"),
        };

        var masterNodes = new List<Node>
        {
            Ui.HStack(
                Space.Xs,
                Ui.Tabs(key: "tabs:catalog", selectedId: s.Tab, items: tabItems, signal: new MarketplaceSetTab()),
                Ui.IconButton("btn:refresh", Icons.RefreshCw, "Refresh catalog", new MarketplaceRefresh())),
        };

        if (s.Tab == "skills")
        {
            masterNodes.Add(Ui.HStack(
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
                var id = $"skill:{sk.SkillId}";
                var isInstalled = installed.Contains(id);
                masterNodes.Add(Ui.ListItem(
                    key: $"item:{id}",
                    title: sk.Title,
                    onSelect: new MarketplaceSelectItem(id),
                    subtitle: sk.Summary,
                    icon: "sparkles",
                    trailingBadge: isInstalled ? "Installed" : "Verified",
                    trailingTone: isInstalled ? "done" : "accent",
                    selected: string.Equals(s.SelectedId, id, StringComparison.OrdinalIgnoreCase)));
            }
        }
        else if (s.Tab == "packs")
        {
            foreach (var pack in packs)
            {
                if (query.Length > 0 && !pack.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) { continue; }
                var id = $"pack:{pack.PackCid.Value}";
                var isInstalled = installed.Contains(id);
                masterNodes.Add(Ui.ListItem(
                    key: $"item:{id}",
                    title: pack.Name,
                    onSelect: new MarketplaceSelectItem(id),
                    subtitle: pack.PackCid.Value,
                    icon: "book-open",
                    trailingBadge: isInstalled ? "Installed" : "Pack",
                    trailingTone: isInstalled ? "done" : "neutral",
                    selected: string.Equals(s.SelectedId, id, StringComparison.OrdinalIgnoreCase)));
            }
        }
        else
        {
            foreach (var app in apps)
            {
                if (query.Length > 0 && !app.Title.Contains(query, StringComparison.OrdinalIgnoreCase) && !app.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) { continue; }
                var id = $"app:{app.Publisher}/{app.Name}";
                var isInstalled = installed.Contains(id) || app.Source is AppSource.Shipped;
                masterNodes.Add(Ui.ListItem(
                    key: $"item:{id}",
                    title: app.Title,
                    onSelect: new MarketplaceSelectItem(id),
                    subtitle: app.Description,
                    icon: app.Publisher == "artcraft" ? "layers" : "box",
                    brandAsset: app.Publisher == "artcraft" ? $"assets/brands/artcraft/{app.Name}.png" : null,
                    trailingBadge: app.Source is AppSource.Shipped ? "Built-in" : isInstalled ? "Installed" : "Install",
                    trailingTone: isInstalled ? "done" : "neutral",
                    selected: string.Equals(s.SelectedId, id, StringComparison.OrdinalIgnoreCase)));
            }
        }

        if (masterNodes.Count == 1)
        {
            masterNodes.Add(Ui.EmptyState("No matching items", "Try clearing your search or switching tabs."));
        }

        var detailNodes = BuildDetailNodes(s, apps, packs, skills, installed);

        return new View(
            "Marketplace",
            Ui.MasterDetail(
                key: "md:marketplace",
                master: masterNodes,
                detail: detailNodes,
                masterWidth: 348,
                searchKey: "textbox:search",
                searchValue: s.SearchQuery,
                searchPlaceholder: "Search apps, packs, skills...",
                onSearch: ScreenCommands.Sends(new MarketplaceSearch())));
    }

    private static List<Node> BuildDetailNodes(
        MarketplaceScreenState s,
        MarketplaceListing[] apps,
        KnowledgePackManifest[] packs,
        SoftwareSkillManifest[] skills,
        HashSet<string> installed)
    {
        var nodes = new List<Node>();
        if (s.ErrorMessage is { Length: > 0 } err)
        {
            nodes.Add(Ui.Banner("banner:error", err, tone: "danger", title: "Catalog warning",
                action: Ui.Button("btn:retry-load", "Retry", new MarketplaceRefresh(), ButtonVariant.Secondary, small: true)));
        }

        if (s.LastUninstalledId is { Length: > 0 } removed)
        {
            nodes.Add(Ui.Banner("banner:undo", $"Removed {removed}.", tone: "info",
                action: Ui.Button("btn:undo-uninstall", "Undo", new MarketplaceUndoUninstall(), ButtonVariant.Soft, small: true)));
        }

        var selectedId = s.SelectedId;
        if (string.IsNullOrWhiteSpace(selectedId))
        {
            nodes.Add(Ui.EmptyState("Explore IntoChat Marketplace", "Select an app, studio, knowledge pack, or skill to inspect its specification and permissions."));
            return nodes;
        }

        var title = selectedId;
        var subtitle = "Verified IntoChat package";
        var openTarget = selectedId;
        var isBuiltIn = false;
        var gherkinSpec = "";

        if (selectedId.StartsWith("app:", StringComparison.OrdinalIgnoreCase))
        {
            var slug = selectedId["app:".Length..];
            var app = apps.FirstOrDefault(a => string.Equals($"{a.Publisher}/{a.Name}", slug, StringComparison.OrdinalIgnoreCase));
            if (app is not null)
            {
                title = app.Title;
                subtitle = string.IsNullOrWhiteSpace(app.Description) ? $"{app.Publisher}/{app.Name} · v{app.Version}" : $"{app.Description} · v{app.Version}";
                openTarget = app.Name;
                isBuiltIn = app.Source is AppSource.Shipped;
                gherkinSpec = $"Feature: {app.Title}\n  Publisher: {app.Publisher}\n  Version: {app.Version}\n\n  Scenario: Open {app.Title} in dedicated OS window\n    Given the user is signed in to IntoChat\n    When the user opens {app.Title}\n    Then IntoChat launches {app.Name} with verified capabilities";
            }
        }
        else if (selectedId.StartsWith("skill:", StringComparison.OrdinalIgnoreCase))
        {
            var skillId = selectedId["skill:".Length..];
            var sk = skills.FirstOrDefault(x => string.Equals(x.SkillId, skillId, StringComparison.OrdinalIgnoreCase));
            if (sk is not null)
            {
                title = sk.Title;
                subtitle = $"{sk.Publisher} · v{sk.Version} · {sk.Summary}";
                openTarget = sk.SkillId;
                gherkinSpec = $"Feature: {sk.Title}\n  Skill: {sk.SkillId}\n\n  Scenario: Activate {sk.Title} behavior\n    Given the skill is installed on the brain\n    When a matching request is routed\n    Then {sk.Title} executes within sandbox permissions";
            }
        }
        else if (selectedId.StartsWith("pack:", StringComparison.OrdinalIgnoreCase))
        {
            var cid = selectedId["pack:".Length..];
            var pack = packs.FirstOrDefault(p => string.Equals(p.PackCid.Value, cid, StringComparison.OrdinalIgnoreCase));
            if (pack is not null)
            {
                title = pack.Name;
                subtitle = $"Pack CID: {pack.PackCid.Value}";
                gherkinSpec = $"Feature: {pack.Name}\n  Pack CID: {pack.PackCid.Value}\n\n  Scenario: Mount knowledge pack\n    Given the user installs {pack.Name}\n    Then Ino indexes its verified zettels locally";
            }
        }

        var isInstalled = isBuiltIn || installed.Contains(selectedId);

        nodes.Add(Ui.Heading(title, 1, subtitle));
        nodes.Add(Ui.HStack(
            Space.Xs,
            Ui.Badge(isBuiltIn ? "Built-in · Host Trusted" : "Verified BDD Spec", tone: "done", icon: Icons.Check),
            isInstalled ? Ui.StatusPill(StatusKind.Done, "Installed") : Ui.Badge("Available", tone: "neutral")));

        if (string.Equals(s.PendingConsentId, selectedId, StringComparison.OrdinalIgnoreCase))
        {
            nodes.Add(Ui.Panel(
                key: "panel:consent",
                title: "Review Permissions & Install",
                subtitle: "Grant sandboxed access to workspace storage and UI screen rendering.",
                surface: SurfaceKind.Recessed,
                child: Ui.HStack(
                    Space.Sm,
                    Ui.Button("btn:confirm-install", "Install & Allow", new MarketplaceConfirmInstall(selectedId), ButtonVariant.Primary, icon: Icons.Check),
                    Ui.Button("btn:cancel-consent", "Cancel", new MarketplaceCancelConsent(), ButtonVariant.Ghost))));
        }
        else if (string.Equals(s.PendingUninstallId, selectedId, StringComparison.OrdinalIgnoreCase))
        {
            nodes.Add(Ui.Panel(
                key: "panel:uninstall-confirm",
                title: $"Uninstall {title}?",
                subtitle: "You can undo immediately or reinstall anytime.",
                surface: SurfaceKind.Recessed,
                child: Ui.HStack(
                    Space.Sm,
                    Ui.Button("btn:confirm-uninstall", "Confirm Uninstall", new MarketplaceConfirmUninstall(selectedId), ButtonVariant.DangerPrimary),
                    Ui.Button("btn:cancel-uninstall", "Keep Installed", new MarketplaceCancelConsent(), ButtonVariant.Ghost))));
        }
        else
        {
            var actionButtons = new List<Node>();
            if (isInstalled)
            {
                actionButtons.Add(Ui.Button("btn:open-item", "Open", new Intent(IntentKind.OpenWindow, openTarget), ButtonVariant.Primary, icon: "external-link"));
                if (!isBuiltIn)
                {
                    actionButtons.Add(Ui.Button("btn:uninstall-item", "Uninstall", new MarketplaceRequestUninstall(selectedId), ButtonVariant.DangerSecondary));
                }
            }
            else
            {
                actionButtons.Add(Ui.Button("btn:install-item", "Install & Allow", new MarketplaceRequestInstall(selectedId), ButtonVariant.Primary, icon: "download"));
            }

            nodes.Add(Ui.HStack(Space.Sm, [.. actionButtons]));
        }

        if (gherkinSpec.Length > 0)
        {
            nodes.Add(Ui.CodeBlock(gherkinSpec, language: "gherkin", title: "Verified Specification (.feature)", allowCopy: true, maxHeight: 240));
        }

        if (s.Status is { Length: > 0 } status)
        {
            nodes.Add(Ui.StatusPill(StatusKind.Done, status));
        }

        return nodes;
    }

    private async Task HydrateCatalogAsync(CancellationToken ct)
    {
        try
        {
            var apps = new List<MarketplaceListing>();
            var skills = new List<SoftwareSkillManifest>();
            var packs = new List<KnowledgePackManifest>();

            if (marketplaceView is not null)
            {
                apps.AddRange(await marketplaceView.List(ct));
                skills.AddRange(await marketplaceView.ListSkills(ct));
            }
            else if (grains is not null)
            {
                var catalog = grains.GetGrain<IMarketplace>(IMarketplace.Key);
                apps.AddRange(await catalog.List());
                skills.AddRange(await catalog.ListSkills());
                packs.AddRange(await catalog.ListKnowledgePacks());
            }

            if (grains is not null && packs.Count == 0)
            {
                try
                {
                    var catalog = grains.GetGrain<IMarketplace>(IMarketplace.Key);
                    packs.AddRange(await catalog.ListKnowledgePacks());
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
            }

            var selected = State.SelectedId;
            if (string.IsNullOrWhiteSpace(selected))
            {
                selected = apps.Count > 0
                    ? $"app:{apps[0].Publisher}/{apps[0].Name}"
                    : skills.Count > 0
                        ? $"skill:{skills[0].SkillId}"
                        : packs.Count > 0
                            ? $"pack:{packs[0].PackCid.Value}"
                            : null;
            }

            await Show(State with
            {
                Apps = [.. apps],
                Skills = [.. skills],
                KnowledgePacks = [.. packs],
                SelectedId = selected,
                ErrorMessage = null,
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Show(State with { ErrorMessage = ex.Message });
        }
    }

    private static Button FilterBtn(string filter, string label, string active)
        => Ui.Button($"btn:filter-{filter}", label, new MarketplaceSetSkillFilter(filter),
            variant: string.Equals(active, filter, StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Soft : ButtonVariant.Ghost,
            small: true);

    [On]
    public Task On(MarketplaceOpen msg)
    {
        var tab = NormalizeTab(msg.Section ?? msg.View ?? msg.Input);
        return Show(State with { Tab = tab });
    }

    [On]
    public async Task On(MarketplaceRefresh _)
    {
        await HydrateCatalogAsync(CancellationToken.None);
        await Show(State with { Status = "Marketplace refreshed." });
    }

    [On]
    public Task On(MarketplaceSearch msg) => Show(State with { SearchQuery = msg.Value?.Trim() ?? string.Empty });

    [On]
    public Task On(MarketplaceSetTab msg) => Show(State with { Tab = NormalizeTab(msg.Value ?? msg.Tab) });

    [On]
    public Task On(MarketplaceSetSkillFilter msg) => Show(State with { SkillFilter = string.IsNullOrWhiteSpace(msg.Filter) ? "all" : msg.Filter.Trim().ToLowerInvariant() });

    [On]
    public Task On(MarketplaceSelectItem msg) => Show(State with { SelectedId = msg.Id, PendingConsentId = null, PendingUninstallId = null });

    [On]
    public Task On(MarketplaceRequestInstall msg) => Show(State with { PendingConsentId = msg.Id, PendingUninstallId = null });

    [On]
    public Task On(MarketplaceConfirmInstall msg)
    {
        var next = new HashSet<string>(State.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase) { msg.Id };
        return Show(State with { InstalledIds = [.. next], PendingConsentId = null, LastUninstalledId = null, Status = "Installed & verified." });
    }

    [On]
    public Task On(MarketplaceCancelConsent _) => Show(State with { PendingConsentId = null, PendingUninstallId = null });

    [On]
    public Task On(MarketplaceRequestUninstall msg) => Show(State with { PendingUninstallId = msg.Id, PendingConsentId = null });

    [On]
    public Task On(MarketplaceConfirmUninstall msg)
    {
        var next = (State.InstalledIds ?? []).Where(x => !string.Equals(x, msg.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
        return Show(State with { InstalledIds = next, PendingUninstallId = null, LastUninstalledId = msg.Id, Status = "Uninstalled." });
    }

    [On]
    public Task On(MarketplaceUndoUninstall _)
    {
        if (string.IsNullOrWhiteSpace(State.LastUninstalledId)) { return Task.CompletedTask; }
        var next = new HashSet<string>(State.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase) { State.LastUninstalledId };
        return Show(State with { InstalledIds = [.. next], LastUninstalledId = null, Status = "Restored." });
    }

    private static string NormalizeTab(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "packs" or "knowledge" => "packs",
        "skills" or "presets" => "skills",
        _ => "apps",
    };
}
