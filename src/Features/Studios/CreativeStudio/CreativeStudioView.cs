using IntoChat.OS.UI;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Modules.ArtCraft;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.CreativeStudio;

internal sealed record CreativeStudioCategoryGroup(string Id, string Title, string Subtitle, string[] StudioIds);

internal static class CreativeStudioView
{
    public static readonly IReadOnlyList<CreativeStudioCategoryGroup> CraftCategories =
    [
        new("photo-raster", "Photo & Raster", "Layered photo editing, RAW grading, and procedural PBR textures", ["photocraft", "lightcraft", "texturecraft", "materialcraft"]),
        new("video-audio", "Video & Audio", "Non-linear editing, motion compositing, and multi-track audio mastering", ["filmcraft", "effectcraft", "soundcraft"]),
        new("vector-layout-ui", "Vector, Layout & UI", "Bézier illustration, UI design systems, editorial spreads, and slide decks", ["vectorcraft", "figcraft", "designcraft", "deckcraft"]),
        new("3d-cad-documents", "3D, CAD & Documents", "Polygonal 3D scenes, parametric CAD solids, PDFs, docs, and spreadsheets", ["solidcraft", "cadcraft", "pdfcraft", "wordcraft", "gridcraft"]),
    ];

    public static Node RenderFramelessWasmStudio(CreativeStudioAppState state, ArtCraftAppDescriptor descriptor, string mode)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(descriptor);
        var safeWebUrl = CreativeStudioRuntime.BuildDocumentAwareWebUrl(descriptor, state.WebUrl, state.ActiveDocument);
        var browser = WebBrowser(safeWebUrl, $"{descriptor.Title} WASM Studio", $"studio-{descriptor.Id}-wasm", height: 920, executionMode: mode, automationName: $"{descriptor.Title} WASM Studio", chrome: "frameless");

        Node body = !string.IsNullOrWhiteSpace(state.LastError)
            ? VStack(Space.Sm)[
                ErrorBoundaryCard($"{descriptor.Title} bundle warning", state.LastError!, detail: $"Resolved URL: {safeWebUrl}", retryLabel: "Retry", retryCommand: Sends(new CreativeStudioEnsureBundle(descriptor.Id))),
                browser
            ]
            : browser;

        return AppShell($"studio-{descriptor.Id}-shell", sidebar: null, body: body, toolbar: null, inspector: null, automationName: descriptor.Title, edgeToEdge: string.IsNullOrWhiteSpace(state.LastError), paneToggles: false);
    }

    public static Node RenderMcpStudio(CreativeStudioAppState state, ArtCraftAppDescriptor descriptor, string mode, bool standaloneStudioWindow = true)
        => CreativeStudioMcpView.RenderMcpStudio(state, descriptor, mode, standaloneStudioWindow);
}
