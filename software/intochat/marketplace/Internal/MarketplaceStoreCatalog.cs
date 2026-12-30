using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using Orleans;

namespace IntoChat.Software.Marketplace.Internal;

[GenerateSerializer, Alias("app.marketplace.custom_link_item")]
internal sealed record MarketplaceCustomLinkItem(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] string PublisherLabel,
    [property: Id(3)] string Version,
    [property: Id(4)] string SourceUrl,
    [property: Id(5)] string Summary,
    [property: Id(6)] string? Sha256 = null,
    [property: Id(7)] string[]? Permissions = null,
    [property: Id(8)] string? PublisherId = null,
    [property: Id(9)] string? Icon = null);

internal sealed record MarketplaceStoreCard(
    string Id,
    string Title,
    string PublisherLabel,
    string Version,
    string CategoryTab,
    string Summary,
    string BrandAsset,
    bool IsAppTile,
    bool IsBuiltIn,
    string OpenTarget,
    string[] Permissions,
    bool IsFeatured = false,
    string? LicenseSpdx = null,
    bool IsZoneCIsolated = false,
    AppSource? PackageSource = null,
    bool IsCustomLink = false);

internal static class MarketplaceStoreCatalog
{
    public const int MaxVisibleCards = 40;

    private static readonly MarketplaceStoreCard[] CuratedCards =
    [
        new(
            Id: "gridcraft",
            Title: "GridCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Local-first XLSX spreadsheet & formula studio with live Assistant cell citations.",
            BrandAsset: "assets/brands/artcraft/gridcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "gridcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/gridcraft",
                "Open and save local .xlsx workbooks in your consented workspace folders",
                "Expose cell range citations to Chat & Assistant threads",
            ],
            IsFeatured: true),
        new(
            Id: "photocraft",
            Title: "PhotoCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Layered raster & photo studio with local GPU/WASM brushes, masks, and filters.",
            BrandAsset: "assets/brands/artcraft/photocraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "photocraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/photocraft",
                "Open and save local images and layered .photocraft projects in consented folders",
                "Process layers locally in sandboxed WASM with zero cloud upload",
            ],
            IsFeatured: true),
        new(
            Id: "figcraft",
            Title: "FigCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Interactive UI design, token system, and prototyping canvas.",
            BrandAsset: "assets/brands/artcraft/figcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "figcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/figcraft",
                "Open and save local .figcraft design documents",
                "Export design tokens and component specs into workspace folders",
            ],
            IsFeatured: true),
        new(
            Id: "github",
            Title: "GitHub",
            PublisherLabel: "Official Connector",
            Version: "1.6.0",
            CategoryTab: "connectors",
            Summary: "Repositories, pull requests, issues, and workflow review tools.",
            BrandAsset: "assets/icons/brands/github.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "settings",
            Permissions:
            [
                "Read issues, PRs & repositories",
                "Create comments & branches",
                "Store OAuth token in PIN-Vault (never visible to chat messages)",
            ],
            IsFeatured: true),
        new(
            Id: "community-tinyasr",
            Title: "TinyASR Speech-to-Text",
            PublisherLabel: "Community · GPL-3.0-only",
            Version: "1.0.0",
            CategoryTab: "connectors",
            Summary: "Optional GPL-3.0 community speech recognizer running in an isolated background process.",
            BrandAsset: "assets/icons/svg/intochat.svg",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "settings",
            Permissions:
            [
                "License Disclosure: Distributed under GPL-3.0-only as an optional community plugin, downloaded separately",
                "Process Isolation: Runs in a separate background process isolated from IntoChat",
                "Core Separation: Kept separate from core IntoChat and built-in services",
            ],
            IsFeatured: false,
            LicenseSpdx: "GPL-3.0-only",
            IsZoneCIsolated: true,
            PackageSource: new AppSource.Brain("community", "community-tinyasr")),
        new(
            Id: "linear",
            Title: "Linear",
            PublisherLabel: "Official Connector",
            Version: "1.6.0",
            CategoryTab: "connectors",
            Summary: "Cycles, engineering triage, and bidirectional issue sync.",
            BrandAsset: "assets/icons/brands/linear.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "settings",
            Permissions:
            [
                "Read workspace teams, cycles & assigned issues",
                "Update issue state and post completion comments",
                "Store API key in PIN-Vault (never visible to chat messages)",
            ],
            IsFeatured: true),
        new(
            Id: "google-drive",
            Title: "Google Drive",
            PublisherLabel: "Official Connector",
            Version: "1.6.0",
            CategoryTab: "connectors",
            Summary: "Mount Google Drive folders directly inside IntoChat Files.",
            BrandAsset: "assets/icons/brands/gdrive.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "files",
            Permissions:
            [
                "Mount selected Google Drive folders in Files Explorer",
                "Read and write files explicitly opened by you",
                "Store OAuth refresh token in PIN-Vault (never visible to chat messages)",
            ],
            IsFeatured: true),
        new(
            Id: "vaultwarden",
            Title: "Vaultwarden",
            PublisherLabel: "Official Connector",
            Version: "1.6.0",
            CategoryTab: "connectors",
            Summary: "Self-hosted Bitwarden-compatible zero-knowledge vault sync.",
            BrandAsset: "assets/icons/brands/vaultwarden.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "settings",
            Permissions:
            [
                "Verify self-hosted Vaultwarden server health",
                "Sync encrypted vault item metadata on owner request",
                "Store master client credentials exclusively in PIN-Vault",
            ],
            IsFeatured: true),
        new(
            Id: "vectorcraft",
            Title: "VectorCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Precision SVG vector illustration and icon authoring studio.",
            BrandAsset: "assets/brands/artcraft/vectorcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "vectorcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/vectorcraft",
                "Open and save local .svg and .vcraft vector documents",
                "Export crisp PNG and SVG assets to workspace folders",
            ],
            IsFeatured: true),
        new(
            Id: "wordcraft",
            Title: "WordCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Structured rich document and specification studio.",
            BrandAsset: "assets/brands/artcraft/wordcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "wordcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/wordcraft",
                "Open and save local .docx and .wcraft documents",
                "Store revision snapshots in local FastCDC custody",
            ]),
        new(
            Id: "deckcraft",
            Title: "DeckCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Slide presentation and narrative storyboard studio.",
            BrandAsset: "assets/brands/artcraft/deckcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "deckcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/deckcraft",
                "Open and save local .pptx and .dcraft decks",
                "Export PDF handouts to consented folders",
            ]),
        new(
            Id: "filmcraft",
            Title: "FilmCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Non-linear timeline video and motion editing studio.",
            BrandAsset: "assets/brands/artcraft/filmcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "filmcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/filmcraft",
                "Read and render media clips from consented workspace folders",
                "Save timeline project files with atomic rollback custody",
            ],
            IsFeatured: true),
        new(
            Id: "effectcraft",
            Title: "EffectCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Node & timeline VFX compositor and motion graphics studio.",
            BrandAsset: "assets/brands/artcraft/effectcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "effectcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/effectcraft",
                "Open and export .ecproj motion compositions in consented folders",
            ]),
        new(
            Id: "lightcraft",
            Title: "LightCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Non-destructive RAW photo development and color grading studio.",
            BrandAsset: "assets/brands/artcraft/lightcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "lightcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/lightcraft",
                "Develop RAW photographs locally with zero cloud upload",
            ]),
        new(
            Id: "designcraft",
            Title: "DesignCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Page layout, editorial typography, and desktop publishing studio.",
            BrandAsset: "assets/brands/artcraft/designcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "designcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/designcraft",
                "Open and export print-ready layouts in consented folders",
            ]),
        new(
            Id: "pdfcraft",
            Title: "PdfCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "PDF editor, page organizer, form signer, and redactor.",
            BrandAsset: "assets/brands/artcraft/pdfcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "pdfcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/pdfcraft",
                "Edit and redact local .pdf documents securely",
            ]),
        new(
            Id: "soundcraft",
            Title: "SoundCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Multi-track digital audio workstation, synth & mastering studio.",
            BrandAsset: "assets/brands/artcraft/soundcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "soundcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/soundcraft",
                "Process local .wav, .flac, and .mp3 tracks cleanly",
            ]),
        new(
            Id: "cadcraft",
            Title: "CADCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Parametric 2D/3D CAD drafting and STEP/STL workbench.",
            BrandAsset: "assets/brands/artcraft/cadcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "cadcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/cadcraft",
                "Open and export STEP, DXF, and STL engineering models locally",
            ]),
        new(
            Id: "texturecraft",
            Title: "TextureCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "3D PBR texture painting and UV baking studio.",
            BrandAsset: "assets/brands/artcraft/texturecraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "texturecraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/texturecraft",
                "Export baked PBR maps to consented workspace folders",
            ]),
        new(
            Id: "materialcraft",
            Title: "MaterialCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "Latest",
            CategoryTab: "apps",
            Summary: "Procedural PBR material node graph authoring studio.",
            BrandAsset: "assets/brands/artcraft/materialcraft.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "materialcraft",
            Permissions:
            [
                "Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/materialcraft",
                "Compile procedural materials locally in WASM",
            ]),
        new(
            Id: "solidcraft",
            Title: "SolidCraft",
            PublisherLabel: "ArtCraft Suite",
            Version: "1.6.0",
            CategoryTab: "apps",
            Summary: "3D polygonal modeling, sculpting, and glTF scene studio.",
            BrandAsset: "assets/brands/artcraft/solidcraft.png",
            IsAppTile: false,
            IsBuiltIn: true,
            OpenTarget: "solidcraft",
            Permissions:
            [
                "Load and edit .glb/.gltf/.obj meshes in consented workspace folders",
                "Export optimized 3D scenes locally",
            ]),
        new(
            Id: "sculta",
            Title: "Sculta",
            PublisherLabel: "ArtCraft Suite",
            Version: "1.6.0",
            CategoryTab: "apps",
            Summary: "Headless B-Rep 3D CAD and live glTF viewport.",
            BrandAsset: "assets/brands/artcraft/solidcraft.png",
            IsAppTile: false,
            IsBuiltIn: true,
            OpenTarget: "sculta",
            Permissions:
            [
                "Inspect and generate parametric B-Rep models in local workspace",
            ]),
        new(
            Id: "markdraw",
            Title: "Markdraw",
            PublisherLabel: "IntoChat OS",
            Version: "1.6.0",
            CategoryTab: "apps",
            Summary: "Architecture & whiteboard diagramming synchronized with inline chat cards.",
            BrandAsset: "assets/icons/apps/markdraw.png",
            IsAppTile: true,
            IsBuiltIn: true,
            OpenTarget: "markdraw",
            Permissions:
            [
                "Store diagram revisions inside local Brain state",
                "Render live inline SVG previews inside Chat threads",
                "Export clean SVG and PNG diagrams on demand",
            ],
            IsFeatured: true),
        new(
            Id: "notes",
            Title: "Notes",
            PublisherLabel: "IntoChat OS",
            Version: "1.6.0",
            CategoryTab: "apps",
            Summary: "Colored notebook tabs, slash commands, and voice-note episodic memory.",
            BrandAsset: "assets/icons/apps/notes.png",
            IsAppTile: true,
            IsBuiltIn: true,
            OpenTarget: "notes",
            Permissions:
            [
                "Persist notebooks and sections in local encrypted Brain state",
                "Index long voice notes into episodic Brain Memory",
                "Link notes to Tasks, Spaces, and Chat threads",
            ]),
        new(
            Id: "tasks",
            Title: "Tasks",
            PublisherLabel: "IntoChat OS",
            Version: "1.6.0",
            CategoryTab: "apps",
            Summary: "Kanban & lifecycle task board linked to Assistant workflows.",
            BrandAsset: "assets/icons/apps/tasks.png",
            IsAppTile: true,
            IsBuiltIn: true,
            OpenTarget: "tasks",
            Permissions:
            [
                "Persist Kanban tasks and artifacts in local Brain state",
                "Gate sensitive task escalations behind owner approval",
                "Surface active task progress in Chat & Command Center",
            ]),
        new(
            Id: "data-studio",
            Title: "Data Studio",
            PublisherLabel: "IntoChat OS",
            Version: "1.6.0",
            CategoryTab: "apps",
            Summary: "Unified SQL, Qdrant vector, and RelateDB graph workbench.",
            BrandAsset: "assets/icons/apps/data_studio.png",
            IsAppTile: true,
            IsBuiltIn: true,
            OpenTarget: "data-studio",
            Permissions:
            [
                "Query configured Postgres, SQLite, ClickHouse, Qdrant & RelateDB engines",
                "Read connection credentials exclusively from PIN-Vault",
                "Render query tables and graph visualizations locally",
            ],
            IsFeatured: true),
        new(
            Id: "1password",
            Title: "1Password Connect",
            PublisherLabel: "Official Connector",
            Version: "1.6.0",
            CategoryTab: "connectors",
            Summary: "Bridge enterprise 1Password Connect vaults into PIN-Vault.",
            BrandAsset: "assets/icons/brands/1password.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "settings",
            Permissions:
            [
                "Connect to your 1Password Connect server endpoint",
                "Resolve masked secret references without exposing plaintext to chat",
                "Store Connect bearer token exclusively in PIN-Vault",
            ],
            IsFeatured: true),
        new(
            Id: "gmail",
            Title: "Gmail",
            PublisherLabel: "Official Connector",
            Version: "1.6.0",
            CategoryTab: "connectors",
            Summary: "Triage threads, summarize inbox digests, and draft replies with approval.",
            BrandAsset: "assets/icons/brands/gmail.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "settings",
            Permissions:
            [
                "Read inbox threads and labels you authorize",
                "Create draft replies gated by explicit owner approval",
                "Store OAuth token in PIN-Vault (never visible to chat messages)",
            ]),
        new(
            Id: "salesforce",
            Title: "Salesforce CRM",
            PublisherLabel: "Official Connector",
            Version: "1.6.0",
            CategoryTab: "connectors",
            Summary: "Accounts, pipeline opportunities, and customer activity context.",
            BrandAsset: "assets/icons/brands/salesforce.png",
            IsAppTile: false,
            IsBuiltIn: false,
            OpenTarget: "settings",
            Permissions:
            [
                "Read CRM accounts, contacts & pipeline opportunities",
                "Log owner-approved call summaries and follow-up tasks",
                "Store connected-app credentials in PIN-Vault",
            ]),
    ];

    public static IReadOnlyList<MarketplaceStoreCard> BuildCatalog(
        MarketplaceScreenState s,
        IReadOnlyList<ConnectorDescriptor>? liveConnectors = null)
    {
        var cards = new List<MarketplaceStoreCard>(CuratedCards.Length + 16);
        var byId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        void AddOrMerge(MarketplaceStoreCard card)
        {
            if (byId.TryGetValue(card.Id, out var existingIndex))
            {
                var existing = cards[existingIndex];
                cards[existingIndex] = existing with
                {
                    Summary = string.IsNullOrWhiteSpace(existing.Summary) ? card.Summary : existing.Summary,
                    BrandAsset = string.IsNullOrWhiteSpace(existing.BrandAsset) ? card.BrandAsset : existing.BrandAsset,
                };
                return;
            }

            byId[card.Id] = cards.Count;
            cards.Add(card);
        }

        foreach (var card in CuratedCards)
        {
            AddOrMerge(card);
        }

        foreach (var connector in liveConnectors ?? [])
        {
            if (string.IsNullOrWhiteSpace(connector.Id)) { continue; }
            var id = NormalizeConnectorId(connector.Id);
            AddOrMerge(new MarketplaceStoreCard(
                Id: id,
                Title: connector.DisplayName,
                PublisherLabel: "Official Connector",
                Version: "1.6.0",
                CategoryTab: "connectors",
                Summary: connector.Summary,
                BrandAsset: string.IsNullOrWhiteSpace(connector.BrandAsset) ? "assets/icons/apps/marketplace.png" : connector.BrandAsset,
                IsAppTile: false,
                IsBuiltIn: false,
                OpenTarget: "settings",
                Permissions:
                [
                    $"Connect {connector.DisplayName} capabilities to your local workspace",
                    "Require explicit owner confirmation for write actions",
                    "Store credentials exclusively in PIN-Vault (never visible to chat messages)",
                ]));
        }

        foreach (var link in s.CustomLinkItems ?? [])
        {
            if (string.IsNullOrWhiteSpace(link.Id)) { continue; }
            var permissions = link.Permissions is { Length: > 0 }
                ? link.Permissions
                :
                [
                    $"Install verified package from {link.SourceUrl}",
                    "Execute within sandboxed IntoChat OS capabilities",
                    "Revoke or uninstall cleanly at any time",
                ];
            var publisherId = string.IsNullOrWhiteSpace(link.PublisherId) ? link.PublisherLabel : link.PublisherId;
            AddOrMerge(new MarketplaceStoreCard(
                Id: link.Id,
                Title: link.Title,
                PublisherLabel: link.PublisherLabel,
                Version: link.Version,
                CategoryTab: "connectors",
                Summary: link.Summary,
                BrandAsset: "assets/icons/apps/marketplace.png",
                IsAppTile: true,
                IsBuiltIn: false,
                OpenTarget: "marketplace",
                Permissions: permissions,
                PackageSource: new AppSource.Brain(publisherId, link.SourceUrl),
                IsCustomLink: true));
        }

        foreach (var app in s.Apps ?? [])
        {
            if (string.Equals(app.Publisher, "installed", StringComparison.OrdinalIgnoreCase)) { continue; }
            var slug = app.Name.Trim().ToLowerInvariant();
            if (byId.ContainsKey(slug)) { continue; }
            var id = $"app:{app.Publisher}/{app.Name}";
            var isArtCraft = string.Equals(app.Publisher, "artcraft", StringComparison.OrdinalIgnoreCase);
            AddOrMerge(new MarketplaceStoreCard(
                Id: id,
                Title: string.IsNullOrWhiteSpace(app.Title) ? app.Name : app.Title,
                PublisherLabel: isArtCraft ? "ArtCraft Suite" : app.Publisher,
                Version: string.IsNullOrWhiteSpace(app.Version) ? "1.0.0" : app.Version,
                CategoryTab: "apps",
                Summary: string.IsNullOrWhiteSpace(app.Description) ? "Verified IntoChat application." : app.Description,
                BrandAsset: isArtCraft ? $"assets/brands/artcraft/{slug}.png" : "assets/icons/apps/marketplace.png",
                IsAppTile: !isArtCraft,
                IsBuiltIn: app.Source is AppSource.Shipped,
                OpenTarget: app.Name,
                Permissions:
                [
                    $"Run {app.Title} inside a dedicated IntoChat OS window",
                    "Persist app state inside your local encrypted Brain store",
                    "Access only explicitly consented workspace files",
                ],
                PackageSource: app.Source));
        }

        foreach (var sk in s.Skills ?? [])
        {
            var id = $"skill:{sk.SkillId}";
            AddOrMerge(new MarketplaceStoreCard(
                Id: id,
                Title: sk.Title,
                PublisherLabel: string.Equals(sk.Category, "Preset", StringComparison.OrdinalIgnoreCase) ? "Verified Preset" : $"{sk.Publisher} Skill",
                Version: string.IsNullOrWhiteSpace(sk.Version) ? "1.0.0" : sk.Version,
                CategoryTab: "connectors",
                Summary: string.IsNullOrWhiteSpace(sk.Summary) ? "Verified sandboxed skill package." : sk.Summary,
                BrandAsset: "assets/icons/apps/brain.png",
                IsAppTile: true,
                IsBuiltIn: false,
                OpenTarget: "chat",
                Permissions:
                [
                    $"Activate {sk.Title} behaviors for your Assistant",
                    "Run strictly inside the IntoChat Sandbox safety boundary",
                    "Keep private vault secrets inaccessible to skill scripts",
                ],
                PackageSource: new AppSource.Brain(string.IsNullOrWhiteSpace(sk.Publisher) ? "marketplace" : sk.Publisher, sk.SkillId)));
        }

        foreach (var pack in s.KnowledgePacks ?? [])
        {
            var id = $"pack:{pack.PackCid.Value}";
            AddOrMerge(new MarketplaceStoreCard(
                Id: id,
                Title: pack.Name,
                PublisherLabel: "Knowledge Pack",
                Version: string.IsNullOrWhiteSpace(pack.SchemaVersion) ? "1.0.0" : pack.SchemaVersion,
                CategoryTab: "connectors",
                Summary: $"Signed local knowledge pack ({pack.PackCid.Value[..Math.Min(12, pack.PackCid.Value.Length)]}).",
                BrandAsset: "assets/icons/apps/brain.png",
                IsAppTile: true,
                IsBuiltIn: false,
                OpenTarget: "memory",
                Permissions:
                [
                    $"Mount {pack.Name} read-only zettels into local Brain Memory",
                    "Verify SHA-256 content digest before indexing",
                    "Zero external network calls required at query time",
                ],
                PackageSource: new AppSource.Brain("knowledge-pack", pack.PackCid.Value)));
        }

        return cards;
    }

    public static IReadOnlyList<MarketplaceStoreCard> FilterCards(
        IReadOnlyList<MarketplaceStoreCard> allCards,
        string tab,
        string query,
        HashSet<string> installed)
    {
        IEnumerable<MarketplaceStoreCard> filtered = tab switch
        {
            "apps" => allCards.Where(static c => string.Equals(c.CategoryTab, "apps", StringComparison.OrdinalIgnoreCase)),
            "connectors" => allCards.Where(static c => string.Equals(c.CategoryTab, "connectors", StringComparison.OrdinalIgnoreCase)),
            "installed" => allCards
                .Where(c => c.IsBuiltIn || installed.Contains(c.Id))
                .OrderByDescending(c => !c.IsBuiltIn && installed.Contains(c.Id))
                .ThenByDescending(static c => c.IsFeatured),
            _ => allCards
                .OrderByDescending(static c => c.IsFeatured),
        };

        if (!string.IsNullOrWhiteSpace(query))
        {
            filtered = filtered.Where(c =>
                c.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || c.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                || c.PublisherLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
                || c.Summary.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        return [.. filtered.Take(MaxVisibleCards)];
    }

    private static string NormalizeConnectorId(string raw)
    {
        var lower = raw.Trim().ToLowerInvariant();
        return lower switch
        {
            "onepassword" or "1password-connect" => "1password",
            "gdrive" or "google_drive" => "google-drive",
            "vaultwarden-server" => "vaultwarden",
            _ => lower,
        };
    }
}
