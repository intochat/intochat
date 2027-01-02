using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Internal;

[GenerateSerializer, Alias("app.marketplace.state")]
internal sealed record MarketplaceScreenState(
    [property: Id(0)] string Tab = "discover",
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
    [property: Id(14)] string? ErrorMessage = null,
    [property: Id(15)] bool LinkModalOpen = false,
    [property: Id(16)] string LinkUrlInput = "",
    [property: Id(17)] string? LinkModalError = null,
    [property: Id(18)] MarketplaceCustomLinkItem[]? CustomLinkItems = null)
{
    public MarketplaceScreenState()
        : this(
            "discover",
            "all",
            "",
            null,
            [],
            [],
            [],
            [],
            BuiltInKnowledgePacksAndPresets.DefaultSources,
            null,
            [],
            null,
            null,
            null,
            null,
            false,
            "",
            null,
            [])
    { }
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

[Signal("marketplace.open-link-modal")]
public sealed record MarketplaceOpenLinkModal : Signal;

[Signal("marketplace.close-link-modal")]
public sealed record MarketplaceCloseLinkModal : Signal;

[Signal("marketplace.link-input")]
public sealed record MarketplaceLinkInput(string? Value = null) : Signal;

[Signal("marketplace.submit-link")]
public sealed record MarketplaceSubmitLink(string? Value = null) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MarketplaceScreenState))]
[JsonSerializable(typeof(MarketplaceCustomLinkItem))]
internal sealed partial class MarketplaceScreenJsonContext : JsonSerializerContext;

[GrainType("app.marketplace")]
[OwnerSurface]
[Screen("app.marketplace", Title = "Marketplace", Icon = "store", Category = "Workspace", Dock = 3)]
internal sealed class MarketplaceScreen(
    [PersistentState("app-marketplace", "brain-state")] IPersistentState<MarketplaceScreenState> state,
    MarketplaceView? marketplaceView = null,
    IGrainFactory? grains = null,
    IEnumerable<IConnectorDescriptor>? connectorDescriptors = null,
    IEnumerable<ISoftwarePackageProvisioner>? packageProvisioners = null,
    IRemoteSkillBundleFetcher? remoteBundleFetcher = null,
    ISkillSignerTrustStore? skillSignerTrustStore = null)
    : Screen<MarketplaceScreenState>(state), IMarketplaceScreen
{
    private ConnectorDescriptor[] _liveConnectors = [];

    static MarketplaceScreen()
    {
        RuntimeProtocol.Register(MarketplaceScreenJsonContext.Default);
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
    }

    public ISoftwareAllowancePolicy? AllowancePolicy { get; set; }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<MarketplaceScreen>(
        "marketplace",
        "2.2.0",
        description: "Clean 4-tab App Store for IntoChat apps, ArtCraft studios, and official connectors.",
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
        IntoChatTelemetry.MarketplaceTabViews.Add(1, new KeyValuePair<string, object?>("tab", NormalizeTab(State.Tab)));
    }

    protected override View Render(MarketplaceScreenState s)
    {
        var tab = NormalizeTab(s.Tab);
        var query = (s.SearchQuery ?? string.Empty).Trim();
        var allCards = MarketplaceStoreCatalog.BuildCatalog(s, _liveConnectors);
        var installed = new HashSet<string>(s.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase);
        var provStatuses = new Dictionary<string, SoftwareProvisionStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in allCards)
        {
            if (FindProvisioner(card.Id)?.GetStatus(card.Id) is { } ps)
            {
                provStatuses[card.Id] = ps;
                if (ps.IsInstalled)
                {
                    installed.Add(card.Id);
                }
            }
        }
        var visibleCards = MarketplaceStoreCatalog.FilterCards(allCards, tab, query, installed);

        var header = Layout.HStack(
            Space.Sm,
            new TextBox(
                "textbox:search",
                "Search",
                Kind: TextBoxKind.Search,
                Value: s.SearchQuery,
                Placeholder: "Search apps, ArtCraft studios & connectors...",
                LiveChange: true).Sends(new MarketplaceSearch()),
            new Tabs(
                "tabs:store",
                tab,
                [
                    new("discover", "Discover"),
                    new("apps", "Apps & Studios"),
                    new("connectors", "Connectors"),
                    new("installed", "Installed"),
                ],
                Sends(new MarketplaceSetTab())),
            new Button(
                "btn:install-link",
                "Install by Link",
                Variant: ButtonVariant.Secondary,
                Icon: "link-2").Sends(new MarketplaceOpenLinkModal()).WithSize(ControlSize.Sm),
            new IconButton("btn:refresh", Icons.RefreshCw, "Refresh catalog").Sends(new MarketplaceRefresh()));

        var rootNodes = new List<Node> { header };

        if (s.ErrorMessage is { Length: > 0 } err)
        {
            rootNodes.Add(new Banner(
                "banner:error",
                err,
                Tone: "danger",
                Title: "Marketplace notice",
                Action: new Button("btn:dismiss-error", "Dismiss", Variant: ButtonVariant.Secondary).Sends(new MarketplaceCancelConsent()).WithSize(ControlSize.Sm)));
        }

        if (s.LastUninstalledId is { Length: > 0 } removed)
        {
            var removedTitle = allCards.FirstOrDefault(c => string.Equals(c.Id, removed, StringComparison.OrdinalIgnoreCase))?.Title ?? removed;
            rootNodes.Add(new Banner(
                "banner:undo",
                $"Uninstalled {removedTitle}.",
                Tone: "info",
                Action: new Button("btn:undo-uninstall", "Undo", Variant: ButtonVariant.Soft).Sends(new MarketplaceUndoUninstall()).WithSize(ControlSize.Sm)));
        }

        if (visibleCards.Count == 0)
        {
            rootNodes.Add(Layout.Panel(
                "panel:no-results",
                title: "No matching packages",
                subtitle: "Clear your search filter or switch tabs to browse verified apps, ArtCraft studios, and official connectors.",
                surface: SurfaceKind.Recessed,
                children: [new Button("btn:clear-search", "Clear Search", Variant: ButtonVariant.Secondary).Sends(new MarketplaceSearch("")).WithSize(ControlSize.Sm)]));
        }
        else
        {
            rootNodes.Add(Layout.Grid(
                columns: 3,
                gap: 16,
                children: [.. visibleCards.Select(card => RenderStoreCard(card, installed, provStatuses.GetValueOrDefault(card.Id)))]));
        }

        if (s.PendingConsentId is { Length: > 0 } consentId
            && allCards.FirstOrDefault(c => string.Equals(c.Id, consentId, StringComparison.OrdinalIgnoreCase)) is { } consent)
        {
            var modalTitle = string.Equals(consent.CategoryTab, "connectors", StringComparison.OrdinalIgnoreCase)
                && !consent.Title.EndsWith("Connector", StringComparison.OrdinalIgnoreCase)
                ? $"Install {consent.Title} Connector?"
                : $"Install {consent.Title}?";

            rootNodes.Add(new ModalOverlay(
                Key: "modal:install-consent",
                Title: modalTitle,
                Content: RenderConsentSheet(consent),
                Width: 540,
                OnClose: ScreenCommands.Sends(new MarketplaceCancelConsent())));
        }
        else if (s.PendingUninstallId is { Length: > 0 } uninstallId
            && allCards.FirstOrDefault(c => string.Equals(c.Id, uninstallId, StringComparison.OrdinalIgnoreCase)) is { } uninstallCard)
        {
            rootNodes.Add(new ModalOverlay(
                Key: "modal:uninstall-confirm",
                Title: $"Uninstall {uninstallCard.Title}?",
                Content: RenderUninstallConfirmSheet(uninstallCard),
                Width: 480,
                OnClose: ScreenCommands.Sends(new MarketplaceCancelConsent())));
        }
        else if (s.LinkModalOpen)
        {
            rootNodes.Add(new ModalOverlay(
                Key: "modal:install-link",
                Title: "Install Package by Link",
                Content: RenderInstallLinkSheet(s),
                Width: 500,
                OnClose: ScreenCommands.Sends(new MarketplaceCloseLinkModal())));
        }

        return new View("Marketplace", Layout.VStack(Space.Lg, [.. rootNodes]));
    }

    private static Node RenderStoreCard(
        MarketplaceStoreCard card,
        HashSet<string> installed,
        SoftwareProvisionStatus? provisionStatus)
    {
        var isProvisionInstalled = provisionStatus?.IsInstalled == true;
        var isInstalled = card.IsBuiltIn || isProvisionInstalled || installed.Contains(card.Id);
        var subtitleVersion = provisionStatus?.InstalledVersion is { Length: > 0 } pv
            ? $"v{pv}"
            : (card.Version.Equals("Latest", StringComparison.OrdinalIgnoreCase) ? "Latest (GitHub)" : $"v{card.Version}");

        Node statusNode = isInstalled
            ? new StatusPill(
                StatusKind.Done,
                provisionStatus?.InstalledVersion is { Length: > 0 } iv
                    ? $"Installed · v{iv}"
                    : (card.IsBuiltIn ? "Built-in" : "Installed"))
            : card.IsZoneCIsolated
                ? new Badge($"Community · {card.LicenseSpdx ?? "GPL-3.0"}", Tone: "warning", Icon: Icons.TriangleAlert)
                : provisionStatus is not null
                    ? new Badge("Latest · GitHub", Tone: "accent", Icon: "download")
                    : card.IsCustomLink
                        ? new Badge("Verified Link", Tone: "accent", Icon: "shield-check")
                        : new Badge("Official · Verified", Tone: "accent", Icon: "shield-check");

        return Layout.Panel(
            key: $"card:{card.Id}",
            surface: SurfaceKind.Elevated,
            padding: 16,
            children:
            [
                Layout.HStack(
                    Space.Sm,
                    new BrandIcon($"brand:{card.Id}", card.BrandAsset, Size: 36, IsAppTile: card.IsAppTile),
                    new Heading(card.Title, 3, $"{card.PublisherLabel} · {subtitleVersion}")),
                new Text(card.Summary) { Tone = "muted" },
                Layout.HStack(
                    Space.Sm,
                    statusNode,
                    isInstalled
                        ? new Button($"btn:open:{card.Id}", "Open", Intent: new Intent(IntentKind.OpenWindow, card.OpenTarget), Variant: ButtonVariant.Primary).WithSize(ControlSize.Sm)
                        : new Button($"btn:install:{card.Id}", "Install", Variant: ButtonVariant.Primary).Sends(new MarketplaceRequestInstall(card.Id)).WithSize(ControlSize.Sm),
                    !isInstalled && provisionStatus is not null
                        ? new Button($"btn:open:{card.Id}", "Launch", Intent: new Intent(IntentKind.OpenWindow, card.OpenTarget), Variant: ButtonVariant.Secondary).WithSize(ControlSize.Sm)
                        : null,
                    !card.IsBuiltIn && isInstalled && provisionStatus is null
                        ? new Button($"btn:uninstall:{card.Id}", "Uninstall", Variant: ButtonVariant.Ghost).Sends(new MarketplaceRequestUninstall(card.Id)).WithSize(ControlSize.Sm)
                        : null),
            ]);
    }

    private static Node RenderConsentSheet(MarketplaceStoreCard consent)
    {
        var trustBadge = consent.IsZoneCIsolated
            ? $"Community Plugin · {consent.LicenseSpdx ?? "GPL-3.0-only"} · Isolated process"
            : consent.IsCustomLink
                ? "Verified Signature"
                : "Official · Verified";
        var nodes = new List<Node>
        {
            Layout.HStack(
                Space.Sm,
                new BrandIcon($"consent-brand:{consent.Id}", consent.BrandAsset, Size: 32, IsAppTile: consent.IsAppTile),
                new Text($"{consent.PublisherLabel} · v{consent.Version} · {trustBadge}") { Tone = "muted" }),
        };

        if (consent.IsZoneCIsolated)
        {
            var licenseSpdx = consent.LicenseSpdx ?? "GPL-3.0-only";
            nodes.Add(Layout.Panel(
                key: "panel:community-license-disclosure",
                surface: SurfaceKind.Recessed,
                padding: 12,
                children:
                [
                    new Badge($"Open-Source License Disclosure · {licenseSpdx}", Tone: "warning", Icon: Icons.TriangleAlert),
                    new Text($"This community plugin is licensed under {licenseSpdx} and runs in its own isolated background process, completely separate from core IntoChat."),
                ]));
        }

        for (var i = 0; i < consent.Permissions.Length; i++)
        {
            nodes.Add(Layout.Panel(
                key: $"perm:{consent.Id}:{i}",
                surface: SurfaceKind.Recessed,
                padding: 12,
                children: [new Text(consent.Permissions[i])]));
        }

        nodes.Add(Layout.HStack(
            Space.Sm,
            new Button("btn:cancel-consent", "Cancel", Variant: ButtonVariant.Secondary).Sends(new MarketplaceCancelConsent()),
            new Button("btn:confirm-install", "Install & Allow", Variant: ButtonVariant.Primary, Icon: Icons.Check).Sends(new MarketplaceConfirmInstall(consent.Id))));

        return Layout.VStack(Space.Md, [.. nodes]);
    }

    private static Node RenderUninstallConfirmSheet(MarketplaceStoreCard card)
        => Layout.VStack(
            Space.Md,
            new Text($"Remove {card.Title} from this workspace? You can reinstall it later from the Marketplace."),
            Layout.HStack(
                Space.Sm,
                new Button("btn:cancel-uninstall", "Cancel", Variant: ButtonVariant.Secondary).Sends(new MarketplaceCancelConsent()),
                new Button("btn:confirm-uninstall", "Uninstall", Variant: ButtonVariant.DangerPrimary, Icon: "trash-2").Sends(new MarketplaceConfirmUninstall(card.Id))));

    private static Node RenderInstallLinkSheet(MarketplaceScreenState s)
    {
        var nodes = new List<Node>
        {
            new Text("Paste a signed https:// or intochat:// package URL. IntoChat scans every bundle before asking for permission consent.") { Tone = "muted" },
            new TextBox(
                "textbox:install-link-url",
                "Package URL",
                Kind: TextBoxKind.Text,
                Value: s.LinkUrlInput,
                Placeholder: "https://packages.intochat.os/publisher/package.intochatskill",
                LiveChange: true).Sends(new MarketplaceLinkInput()),
        };

        if (s.LinkModalError is { Length: > 0 } err)
        {
            nodes.Add(new Badge(err, Tone: "danger", Icon: Icons.TriangleAlert));
        }

        nodes.Add(Layout.HStack(
            Space.Sm,
            new Button("btn:cancel-install-link", "Cancel", Variant: ButtonVariant.Secondary).Sends(new MarketplaceCloseLinkModal()),
            new Button("btn:submit-install-link", "Scan & Continue", Variant: ButtonVariant.Primary, Icon: "shield-check").Sends(new MarketplaceSubmitLink(s.LinkUrlInput))));

        return Layout.VStack(Space.Md, [.. nodes]);
    }

    private async Task HydrateCatalogAsync(CancellationToken ct)
    {
        try
        {
            var connectors = new List<ConnectorDescriptor>();
            foreach (var contributor in connectorDescriptors ?? [])
            {
                try
                {
                    connectors.Add(await contributor.DescribeConnectorAsync(ct));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _ = ex;
                }
            }

            _liveConnectors = [.. connectors];

            var apps = new List<MarketplaceListing>();
            var skills = new List<SoftwareSkillManifest>();
            var packs = new List<KnowledgePackManifest>();
            var notes = new List<MarketplaceListing>();

            if (marketplaceView is not null)
            {
                apps.AddRange(await marketplaceView.List(ct));
                notes.AddRange(await marketplaceView.ListInstallNotes(ct));
                skills.AddRange(await marketplaceView.ListSkills(ct));
            }
            else if (grains is not null)
            {
                var catalog = grains.GetGrain<IMarketplace>(IMarketplace.Key);
                var listed = await catalog.List();
                apps.AddRange(listed.Where(static l => !MarketplaceCatalog.IsInstallNote(l)));
                notes.AddRange(listed.Where(MarketplaceCatalog.IsInstallNote));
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
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _ = ex;
                }
            }

            var installed = new HashSet<string>(State.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase);
            installed.UnionWith(notes
                .Where(n => n.Source is AppSource.Brain owner && owner.BrainId == Id.Brain.Value)
                .Select(static n => n.Name));

            await Show(State with
            {
                Apps = [.. apps],
                Skills = [.. skills],
                KnowledgePacks = [.. packs],
                InstalledIds = [.. installed],
                ErrorMessage = null,
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Show(State with { ErrorMessage = ex.Message });
        }
    }

    [On]
    public Task On(MarketplaceOpen msg)
    {
        var tab = NormalizeTab(msg.Section ?? msg.View ?? msg.Input);
        IntoChatTelemetry.MarketplaceTabViews.Add(1, new KeyValuePair<string, object?>("tab", tab));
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
    public Task On(MarketplaceSetTab msg)
    {
        var tab = NormalizeTab(msg.Value ?? msg.Tab);
        IntoChatTelemetry.MarketplaceTabViews.Add(1, new KeyValuePair<string, object?>("tab", tab));
        return Show(State with { Tab = tab });
    }

    [On]
    public Task On(MarketplaceSetSkillFilter msg)
        => Show(State with { SkillFilter = string.IsNullOrWhiteSpace(msg.Filter) ? "all" : msg.Filter.Trim().ToLowerInvariant() });

    [On]
    public Task On(MarketplaceSelectItem msg)
        => Show(State with { SelectedId = msg.Id, PendingConsentId = null, PendingUninstallId = null });

    [On]
    public Task On(MarketplaceRequestInstall msg)
    {
        var card = FindCard(State, msg.Id);
        if (!IsInstallable(msg.Id, card)) { return ShowNotInstallableAsync(msg.Id); }

        var version = card?.Version ?? "1.0.0";
        if (AllowancePolicy is { } policy && !policy.Allows(msg.Id, version))
        {
            return Show(State with
            {
                PendingConsentId = null,
                ErrorMessage = $"Installation of '{card?.Title ?? msg.Id}' is blocked by organization software policy.",
            });
        }

        return Show(State with
        {
            PendingConsentId = msg.Id,
            PendingUninstallId = null,
            LinkModalOpen = false,
            ErrorMessage = null,
        });
    }

    [On]
    public async Task On(MarketplaceConfirmInstall msg)
    {
        var card = FindCard(State, msg.Id);
        if (!IsInstallable(msg.Id, card))
        {
            await ShowNotInstallableAsync(msg.Id);
            return;
        }

        var version = card?.Version ?? "1.0.0";
        if (AllowancePolicy is { } policy && !policy.Allows(msg.Id, version))
        {
            await Show(State with
            {
                PendingConsentId = null,
                ErrorMessage = $"Installation of '{card?.Title ?? msg.Id}' is blocked by organization software policy.",
            });
            return;
        }

        string statusText = "Installed & verified.";
        if (FindProvisioner(msg.Id) is { } provisioner)
        {
            var prov = await provisioner.EnsureInstalledAsync(msg.Id);
            if (!prov.IsInstalled)
            {
                await Show(State with
                {
                    PendingConsentId = null,
                    ErrorMessage = prov.Error ?? $"Failed to download {card?.Title ?? msg.Id} from GitHub.",
                });
                return;
            }

            statusText = $"Installed {card?.Title ?? msg.Id} v{prov.InstalledVersion} from GitHub.";
        }

        var next = new HashSet<string>(State.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase) { msg.Id };
        try
        {
            await PersistInstallToCatalogAsync(msg.Id, card);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Show(State with
            {
                PendingConsentId = null,
                ErrorMessage = $"Could not save installation for '{card?.Title ?? msg.Id}': {ex.Message} Please try again.",
            });
            return;
        }

        IntoChatTelemetry.MarketplaceInstalls.Add(1, new KeyValuePair<string, object?>("package_id", msg.Id));
        await Show(State with
        {
            InstalledIds = [.. next],
            PendingConsentId = null,
            LastUninstalledId = null,
            ErrorMessage = null,
            Status = statusText,
        });
    }

    [On]
    public Task On(MarketplaceCancelConsent _)
        => Show(State with { PendingConsentId = null, PendingUninstallId = null, ErrorMessage = null });

    [On]
    public Task On(MarketplaceRequestUninstall msg)
    {
        var card = FindCard(State, msg.Id);
        if (card?.IsBuiltIn == true)
        {
            return Task.CompletedTask;
        }

        return Show(State with
        {
            PendingUninstallId = msg.Id,
            PendingConsentId = null,
            LinkModalOpen = false,
            ErrorMessage = null,
        });
    }

    [On]
    public async Task On(MarketplaceConfirmUninstall msg)
    {
        var card = FindCard(State, msg.Id);
        if (card?.IsBuiltIn == true)
        {
            await Show(State with { PendingUninstallId = null });
            return;
        }

        var next = (State.InstalledIds ?? [])
            .Where(x => !string.Equals(x, msg.Id, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        try
        {
            await RemoveInstallFromCatalogAsync(msg.Id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Show(State with
            {
                PendingUninstallId = null,
                ErrorMessage = $"Could not uninstall '{card?.Title ?? msg.Id}': {ex.Message} Please try again.",
            });
            return;
        }

        await Show(State with
        {
            InstalledIds = next,
            PendingUninstallId = null,
            LastUninstalledId = msg.Id,
            ErrorMessage = null,
            Status = "Uninstalled.",
        });
    }

    [On]
    public async Task On(MarketplaceUndoUninstall _)
    {
        if (string.IsNullOrWhiteSpace(State.LastUninstalledId)) { return; }
        var restoredId = State.LastUninstalledId;
        var card = FindCard(State, restoredId);
        if (!IsInstallable(restoredId, card))
        {
            await ShowNotInstallableAsync(restoredId);
            return;
        }

        var next = new HashSet<string>(State.InstalledIds ?? [], StringComparer.OrdinalIgnoreCase) { restoredId };
        try
        {
            await PersistInstallToCatalogAsync(restoredId, card);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Show(State with
            {
                ErrorMessage = $"Could not restore '{card?.Title ?? restoredId}': {ex.Message} Please try again.",
            });
            return;
        }

        await Show(State with
        {
            InstalledIds = [.. next],
            LastUninstalledId = null,
            ErrorMessage = null,
            Status = "Restored.",
        });
    }

    [On]
    public Task On(MarketplaceOpenLinkModal _)
        => Show(State with { LinkModalOpen = true, LinkModalError = null, PendingConsentId = null, PendingUninstallId = null });

    [On]
    public Task On(MarketplaceCloseLinkModal _)
        => Show(State with { LinkModalOpen = false, LinkModalError = null });

    [On]
    public Task On(MarketplaceLinkInput msg)
        => Show(State with { LinkUrlInput = msg.Value ?? string.Empty, LinkModalError = null });

    [On]
    public async Task On(MarketplaceSubmitLink msg)
    {
        var rawUrl = (msg.Value ?? State.LinkUrlInput ?? string.Empty).Trim();
        IntoChatTelemetry.MarketplaceSafetyScans.Add(1);

        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
            || (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, "intochat", StringComparison.OrdinalIgnoreCase)))
        {
            await ShowLinkErrorAsync(rawUrl, "Only signed https:// or intochat:// package URLs are allowed.");
            return;
        }

        var findings = new List<string>();
        BundlePrivacyAndSafetyScanner.ScanText("installLink", rawUrl, findings);
        if (findings.Count > 0)
        {
            await ShowLinkErrorAsync(rawUrl, findings[0]);
            return;
        }

        if (string.Equals(uri.Scheme, "intochat", StringComparison.OrdinalIgnoreCase))
        {
            await HandleInternalLinkAsync(uri, rawUrl);
            return;
        }

        await HandleRemoteHttpsLinkAsync(uri, rawUrl);
    }

    private async Task HandleInternalLinkAsync(Uri uri, string rawUrl)
    {
        var candidate = ExtractInternalLinkTarget(uri);
        if (string.IsNullOrWhiteSpace(candidate))
        {
            await ShowLinkErrorAsync(rawUrl, "Enter a valid intochat:// package identifier.");
            return;
        }

        var existingCard = FindCard(State, candidate)
            ?? FindCard(State, $"skill:{candidate}")
            ?? FindCard(State, $"app:{candidate}");
        if (existingCard is not null)
        {
            if (AllowancePolicy is { } policy && !policy.Allows(existingCard.Id, existingCard.Version))
            {
                await ShowLinkErrorAsync(rawUrl, $"Installation of '{existingCard.Title}' is blocked by organization software policy.");
                return;
            }

            await Show(State with
            {
                LinkModalOpen = false,
                LinkModalError = null,
                LinkUrlInput = string.Empty,
                PendingConsentId = existingCard.Id,
                PendingUninstallId = null,
                ErrorMessage = null,
            });
            return;
        }

        SoftwareSkillPackage? localSkill = null;
        try
        {
            if (marketplaceView is not null)
            {
                localSkill = await marketplaceView.ReadSkill(candidate, CancellationToken.None);
            }
            else if (grains is not null)
            {
                localSkill = await grains.GetGrain<IMarketplace>(IMarketplace.Key).ReadSkill(candidate);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await ShowLinkErrorAsync(rawUrl, $"Could not look up '{candidate}' in the local catalog: {ex.Message}");
            return;
        }

        if (localSkill?.Manifest is null)
        {
            await ShowLinkErrorAsync(rawUrl, $"Package '{candidate}' was not found in the local catalog.");
            return;
        }

        var scan = BundlePrivacyAndSafetyScanner.Scan(
            localSkill,
            compiledPeBlobs: null,
            requireSigned: true,
            requireFeatureFiles: false,
            trustStore: skillSignerTrustStore);
        if (!scan.Passed)
        {
            await ShowLinkErrorAsync(rawUrl, $"Package failed verification: {string.Join("; ", scan.Findings)}");
            return;
        }

        await AdmitVerifiedBundleAsync(localSkill, scan.BundleSha256, rawUrl, sourceHost: "local catalog");
    }

    private async Task HandleRemoteHttpsLinkAsync(Uri uri, string rawUrl)
    {
        if (HttpRemoteSkillBundleFetcher.ValidateRemoteUri(uri) is { } uriError)
        {
            await ShowLinkErrorAsync(rawUrl, uriError);
            return;
        }

        if (remoteBundleFetcher is null)
        {
            await ShowLinkErrorAsync(rawUrl, "Remote package download is not available in this session.");
            return;
        }

        RemoteBundleFetchResult fetchResult;
        try
        {
            fetchResult = await remoteBundleFetcher.FetchAsync(uri, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await ShowLinkErrorAsync(rawUrl, $"Could not download package: {ex.Message}");
            return;
        }

        if (!fetchResult.Succeeded || fetchResult.Payload is null)
        {
            await ShowLinkErrorAsync(rawUrl, fetchResult.Error ?? "Could not download package. Check the URL and try again.");
            return;
        }

        SoftwareSkillPackage? bundle;
        string? expectedDigest;
        string? verifyError;
        try
        {
            (bundle, expectedDigest, verifyError) = SkillBundleHttpValidator.DeserializeAndVerifyWithMessage(fetchResult.Payload, skillSignerTrustStore);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            (bundle, expectedDigest, verifyError) = (null, null, "The package is damaged or not a package.");
        }

        if (bundle?.Manifest is null || string.IsNullOrWhiteSpace(expectedDigest) || verifyError is not null)
        {
            await ShowLinkErrorAsync(rawUrl, verifyError ?? "Package signature or safety verification failed.");
            return;
        }

        await AdmitVerifiedBundleAsync(bundle, expectedDigest, rawUrl, sourceHost: uri.Host);
    }

    private async Task AdmitVerifiedBundleAsync(
        SoftwareSkillPackage bundle,
        string verifiedDigest,
        string rawUrl,
        string sourceHost)
    {
        var manifest = bundle.Manifest;
        var canonicalSkillId = SkillIdentityMigration.NormalizeId(manifest.SkillId);
        var id = $"link:{canonicalSkillId}";
        var title = string.IsNullOrWhiteSpace(manifest.Title) ? canonicalSkillId : manifest.Title.Trim();
        var publisher = string.IsNullOrWhiteSpace(manifest.Publisher) ? sourceHost : manifest.Publisher.Trim();
        var version = string.IsNullOrWhiteSpace(manifest.Version) ? "1.0.0" : manifest.Version.Trim();
        var summary = string.IsNullOrWhiteSpace(manifest.Summary) ? $"Verified package from {publisher}." : manifest.Summary.Trim();

        if (AllowancePolicy is { } policy && !policy.Allows(canonicalSkillId, version))
        {
            await ShowLinkErrorAsync(rawUrl, $"Installation of '{title}' is blocked by organization software policy.");
            return;
        }

        var permissions = BuildBundlePermissions(bundle, verifiedDigest, sourceHost);
        var item = new MarketplaceCustomLinkItem(
            Id: id,
            Title: title,
            PublisherLabel: publisher,
            Version: version,
            SourceUrl: rawUrl,
            Summary: summary,
            Sha256: verifiedDigest,
            Permissions: permissions);

        var nextCustom = (State.CustomLinkItems ?? [])
            .Where(x => !string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))
            .Append(item)
            .ToArray();

        await Show(State with
        {
            CustomLinkItems = nextCustom,
            LinkModalOpen = false,
            LinkModalError = null,
            LinkUrlInput = string.Empty,
            PendingConsentId = id,
            PendingUninstallId = null,
            ErrorMessage = null,
        });
    }

    private ISoftwarePackageProvisioner? FindProvisioner(string id)
        => (packageProvisioners ?? []).FirstOrDefault(p => p.CanHandle(id));

    // Only a package the store shows, or one a provisioner downloads itself. A link gets its card when its bundle passed the check.
    private bool IsInstallable(string id, MarketplaceStoreCard? card) => card is not null || FindProvisioner(id) is not null;

    private Task ShowNotInstallableAsync(string id)
        => Show(State with
        {
            PendingConsentId = null,
            LastUninstalledId = null,
            ErrorMessage = $"'{id}' is not in the Marketplace. To install from a link, use Install by Link.",
        });

    private Task ShowLinkErrorAsync(string rawUrl, string error)
        => Show(State with
        {
            LinkModalOpen = true,
            LinkUrlInput = rawUrl,
            LinkModalError = error,
        });

    private static string ExtractInternalLinkTarget(Uri uri)
    {
        var host = (uri.Host ?? string.Empty).Trim('/');
        var path = uri.AbsolutePath.Trim('/');
        if (string.IsNullOrWhiteSpace(path))
        {
            return host;
        }

        if (string.Equals(host, "marketplace", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "package", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "skill", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "app", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        return $"{host}/{path}";
    }

    // Counts what the bundle holds. The counts in its manifest are not covered by the digest, so they prove nothing.
    private static string[] BuildBundlePermissions(SoftwareSkillPackage bundle, string verifiedDigest, string sourceHost)
    {
        var scripts = bundle.Scripts?.Length ?? 0;
        var knowledgeNotes = bundle.Expertise?.Zettels?.Length ?? 0;
        var rules = bundle.Expertise?.Rules?.Length ?? 0;
        var ownerRules = bundle.OwnerRules?.Length ?? 0;
        var permissions = new List<string>();
        foreach (var contract in bundle.Manifest.RequiredEntityContracts ?? [])
        {
            if (!string.IsNullOrWhiteSpace(contract))
            {
                permissions.Add($"Access workspace capability: {contract.Trim()}");
            }
        }

        if (scripts > 0)
        {
            permissions.Add($"Run {scripts} verified behavior script(s) inside the IntoChat sandbox");
        }

        if (knowledgeNotes > 0 || rules > 0)
        {
            permissions.Add($"Add {knowledgeNotes} knowledge note(s) and {rules} rule(s) to your workspace");
        }

        if (ownerRules > 0)
        {
            permissions.Add($"Apply {ownerRules} assistant behavior rule(s)");
        }

        if (permissions.Count == 0)
        {
            permissions.Add("Run within the IntoChat sandbox with no extra workspace entity permissions");
        }

        var shortDigest = verifiedDigest.Length > 16 ? $"{verifiedDigest[..16]}..." : verifiedDigest;
        permissions.Add($"Verified signature and SHA-256 digest ({shortDigest}) from {sourceHost}");
        return [.. permissions];
    }

    private MarketplaceStoreCard? FindCard(MarketplaceScreenState s, string id)
        => MarketplaceStoreCatalog.BuildCatalog(s, _liveConnectors)
            .FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    private async Task PersistInstallToCatalogAsync(string id, MarketplaceStoreCard? card)
    {
        var listing = new MarketplaceListing(
            Publisher: MarketplaceCatalog.InstalledPublisher,
            Source: new AppSource.Brain(string.Empty, Id.Brain.Value),
            Name: id,
            Title: card?.Title ?? id,
            Description: card?.Summary ?? "Installed package",
            Version: card?.Version ?? "1.6.0",
            Icon: card?.BrandAsset);

        if (marketplaceView is not null)
        {
            await marketplaceView.UpsertListing(listing, CancellationToken.None);
        }
        else if (grains is not null)
        {
            await grains.GetGrain<IMarketplace>(IMarketplace.Key).Upsert(listing);
        }
    }

    private async Task RemoveInstallFromCatalogAsync(string id)
    {
        if (marketplaceView is not null)
        {
            await marketplaceView.RemoveListing(MarketplaceCatalog.InstalledPublisher, id, CancellationToken.None);
        }
        else if (grains is not null)
        {
            await grains.GetGrain<IMarketplace>(IMarketplace.Key).Remove(MarketplaceCatalog.InstalledPublisher, id);
        }
    }

    private static string NormalizeTab(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "apps" or "studios" => "apps",
        "connectors" or "integrations" or "skills" or "presets" or "packs" or "knowledge" => "connectors",
        "installed" => "installed",
        _ => "discover",
    };
}
