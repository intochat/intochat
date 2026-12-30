using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Gallery.Contracts;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Gallery.Internal;

[GenerateSerializer, Alias("gallery.ui-asset")]
internal sealed record GalleryUiAsset(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] string Category,
    [property: Id(3)] string ThumbnailAsset,
    [property: Id(4)] string StorageUri,
    [property: Id(5)] string MountLabel,
    [property: Id(6)] string StudioId,
    [property: Id(7)] string OcrSummary,
    [property: Id(8)] string[] Tags);

[GenerateSerializer, Alias("gallery.screen-state")]
internal sealed record GalleryScreenState(
    [property: Id(0)] string SearchQuery = "",
    [property: Id(1)] string ActiveFilter = "all",
    [property: Id(2)] string? LightboxItemId = null,
    [property: Id(3)] string DraftTag = "",
    [property: Id(4)] GalleryUiAsset[]? Assets = null,
    [property: Id(5)] string? StatusBanner = null)
{
    public GalleryScreenState() : this("", "all", null, "", null, null) { }
}

[Signal("gallery.ui.search")]
public sealed record GallerySearch(string? Value = null) : Signal;

[Signal("gallery.ui.filter")]
public sealed record GalleryFilter(string? Value = null) : Signal;

[Signal("gallery.ui.open-lightbox")]
public sealed record GalleryOpenLightbox(string AssetId) : Signal;

[Signal("gallery.ui.close-lightbox")]
public sealed record GalleryCloseLightbox : Signal;

[Signal("gallery.ui.set-tag")]
public sealed record GallerySetDraftTag(string? Value = null) : Signal;

[Signal("gallery.ui.add-tag")]
public sealed record GalleryAddTag(string? Tag = null) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(GalleryScreenState))]
[JsonSerializable(typeof(GalleryUiAsset))]
internal sealed partial class GalleryScreenJsonContext : JsonSerializerContext;

[GrainType("app.gallery")]
[OwnerSurface]
[Screen("app.gallery", Title = "Smart Gallery", Icon = "images", Category = "Creative", Dock = 8, Role = WindowRole.Studio)]
internal sealed class GalleryScreen(
    [PersistentState("gallery-screen-v5", "brain-state")] IPersistentState<GalleryScreenState> state)
    : Screen<GalleryScreenState>(state), IGalleryScreen
{
    private static readonly GalleryUiAsset[] DefaultAssets =
    [
        new(
            "asset-hero-psd",
            "hero-mascot-ino.psd",
            "photos",
            "assets/icons/mascots/ino.png",
            "storage://local/photos/hero-mascot-ino.psd",
            "Local · Pictures",
            "photocraft",
            "OCR: IntoChat OS v1.6 Launch Keyframe",
            ["mascot", "photocraft", "hero"]),
        new(
            "asset-bot-glb",
            "companion-bot.glb",
            "3d",
            "assets/icons/mascots/nyx.png",
            "storage://gdrive/scenes/companion-bot.glb",
            "Google Drive",
            "solidcraft",
            "3D Mesh · 42k tris · PBR Metallic",
            ["3d", "solidcraft", "robot"]),
        new(
            "asset-demo-mp4",
            "keynote-demo.mp4",
            "video",
            "assets/icons/mascots/kumo.png",
            "storage://cloud/clips/keynote-demo.mp4",
            "IntoChat Cloud",
            "filmcraft",
            "4K60 H.265 · Whisper Transcript Indexed",
            ["video", "filmcraft", "keynote"]),
        new(
            "asset-arch-svg",
            "system-topology.markdraw",
            "vector",
            "assets/icons/apps/markdraw.png",
            "storage://local/diagrams/system-topology.markdraw",
            "Local · Docs",
            "vectorcraft",
            "OCR: Ring-0 Custody -> Orleans Silo -> Flutter UI v5",
            ["diagram", "vector", "architecture"]),
    ];

    static GalleryScreen()
    {
        RuntimeProtocol.Register(GalleryScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<GalleryScreen>(
        "gallery",
        "1.6.0",
        description: "Multi-mount Smart Gallery with natural-language OCR/AI search, MediaGrid, GalleryLightbox, and 1-click ArtCraft studio launch.",
        operations:
        [
            new("open", "Open Smart Gallery."),
        ]);

    public View Render() => Preview(State);

    protected override View Render(GalleryScreenState s)
    {
        var assets = s.Assets is { Length: > 0 } stored ? stored : DefaultAssets;
        var filtered = assets
            .Where(a => string.Equals(s.ActiveFilter, "all", StringComparison.OrdinalIgnoreCase)
                || string.Equals(a.Category, s.ActiveFilter, StringComparison.OrdinalIgnoreCase))
            .Where(a => string.IsNullOrWhiteSpace(s.SearchQuery)
                || a.Title.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase)
                || a.OcrSummary.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase)
                || a.StudioId.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase)
                || a.Tags.Any(t => t.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        var gridItems = filtered
            .Select(a => new MediaGridItem(
                a.Id,
                a.Title,
                a.ThumbnailAsset,
                Subtitle: $"{a.MountLabel} · {string.Join(", ", a.Tags.Take(3))}",
                OnSelect: Sends(new GalleryOpenLightbox(a.Id))))
            .ToArray();

        var rootNodes = new List<Node>
        {
            new Heading("Smart Gallery", Level: 2, Subtitle: "Multi-mount media library with OCR/AI Smart Search and 1-click ArtCraft Studio launch."),
            Layout.HStack(
                Space.Sm,
                new TextBox(
                    "textbox:gallery-search",
                    "Smart Search",
                    Kind: TextBoxKind.Search,
                    Value: s.SearchQuery,
                    Placeholder: "Search by scene, OCR text, AI tag, or studio...",
                    LiveChange: true).Sends(new GallerySearch()),
                new FilterChipBar(
                    "chips:gallery-filter",
                    [
                        new FilterChipItem("all", "All", Selected: string.Equals(s.ActiveFilter, "all", StringComparison.OrdinalIgnoreCase), Count: assets.Length),
                        new FilterChipItem("photos", "Photos & PSD", Selected: string.Equals(s.ActiveFilter, "photos", StringComparison.OrdinalIgnoreCase)),
                        new FilterChipItem("video", "Video & Audio", Selected: string.Equals(s.ActiveFilter, "video", StringComparison.OrdinalIgnoreCase)),
                        new FilterChipItem("3d", "3D & CAD", Selected: string.Equals(s.ActiveFilter, "3d", StringComparison.OrdinalIgnoreCase)),
                        new FilterChipItem("vector", "Vector & UI", Selected: string.Equals(s.ActiveFilter, "vector", StringComparison.OrdinalIgnoreCase)),
                    ],
                    Sends(new GalleryFilter()))),
        };

        if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            rootNodes.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
        }

        rootNodes.Add(new MediaGrid("grid:gallery-media", gridItems, Columns: 3));

        if (!string.IsNullOrWhiteSpace(s.LightboxItemId)
            && assets.FirstOrDefault(a => string.Equals(a.Id, s.LightboxItemId, StringComparison.OrdinalIgnoreCase)) is { } selected)
        {
            var lightboxContent = Layout.VStack(
                Space.Sm,
                Layout.HStack(
                    Space.Sm,
                    new BrandIcon($"lightbox:thumb:{selected.Id}", selected.ThumbnailAsset, Size: 48),
                    Layout.VStack(
                        Space.Xs,
                        new Heading(selected.Title, Level: 3),
                        new Badge(selected.MountLabel, "info"))),
                new PropertyGrid(
                    "grid:lightbox-meta",
                    [
                        new PropertyGridRow("StorageUri", selected.StorageUri, Copyable: true),
                        new PropertyGridRow("OCR / Vision", selected.OcrSummary),
                        new PropertyGridRow("AI Tags", string.Join(", ", selected.Tags)),
                        new PropertyGridRow("ArtCraft Studio", selected.StudioId),
                    ]),
                Layout.HStack(
                    Space.Xs,
                    new TextBox("textbox:gallery-tag", "Add AI Tag", Value: s.DraftTag, Placeholder: "e.g. approved-v16", LiveChange: true).Sends(new GallerySetDraftTag()),
                    new Button("btn:add-gallery-tag", "Add Tag", Command: Sends(new GalleryAddTag()), Icon: "tag", Variant: ButtonVariant.Secondary)),
                Layout.HStack(
                    Space.Sm,
                    new Button("btn:open-in-studio", $"Open in {selected.StudioId}", Intent: new Intent(IntentKind.OpenWindow, selected.StudioId), Icon: "external-link", Variant: ButtonVariant.Primary),
                    new Button("btn:close-lightbox", "Close", Command: Sends(new GalleryCloseLightbox()), Variant: ButtonVariant.Secondary)));

            rootNodes.Add(new ModalOverlay(
                "modal:gallery-lightbox",
                $"Gallery Lightbox · {selected.Title}",
                lightboxContent,
                Width: 560,
                OnClose: Sends(new GalleryCloseLightbox())));
        }

        return new View("Smart Gallery", Layout.VStack(Space.Md, [.. rootNodes]));
    }

    [On]
    public Task On(GallerySearch msg)
    {
        IntoChatTelemetry.GallerySmartSearches.Add(1, new KeyValuePair<string, object?>("source", "gallery-screen"));
        return ShowEphemeral(State with { SearchQuery = msg.Value?.Trim() ?? string.Empty });
    }

    [On]
    public Task On(GalleryFilter msg)
        => Show(State with { ActiveFilter = string.IsNullOrWhiteSpace(msg.Value) ? "all" : msg.Value.Trim().ToLowerInvariant() });

    [On]
    public Task On(GalleryOpenLightbox msg)
        => Show(State with { LightboxItemId = msg.AssetId });

    [On]
    public Task On(GalleryCloseLightbox _)
        => Show(State with { LightboxItemId = null });

    [On]
    public Task On(GallerySetDraftTag msg)
        => Show(State with { DraftTag = msg.Value ?? string.Empty });

    [On]
    public Task On(GalleryAddTag msg)
    {
        var tag = string.IsNullOrWhiteSpace(msg.Tag) ? State.DraftTag.Trim() : msg.Tag.Trim();
        if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(State.LightboxItemId))
        {
            return Task.CompletedTask;
        }

        var assets = (State.Assets is { Length: > 0 } stored ? stored : DefaultAssets)
            .Select(a => string.Equals(a.Id, State.LightboxItemId, StringComparison.OrdinalIgnoreCase)
                ? a with { Tags = a.Tags.Append(tag).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() }
                : a)
            .ToArray();

        return Show(State with { Assets = assets, DraftTag = "", StatusBanner = $"Added AI tag '{tag}'." });
    }
}

internal sealed class GallerySettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: GallerySoftware.PackageId,
        SectionTitle: "Smart Gallery & OCR",
        Icon: "images",
        Fields:
        [
            new SettingField("MaxIndexedItems", "Max Indexed Media Items", "number", "Upper bound for reactive gallery index."),
        ],
        Section: SettingsSectionId.Files);
}
