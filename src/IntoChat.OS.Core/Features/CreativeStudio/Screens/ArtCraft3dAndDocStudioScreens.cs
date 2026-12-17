/*
# ArtCraft Standalone Studio Windows (3D, CAD, Materials & Productivity)
Role: Default
Shipped: true
Operations: open, edit, run-command, apply-preset, toggle-layer, switch-mode, ensure-bundle

Concrete compiled [Neuron] & [Screen] window registrations for PdfCraft, WordCraft, CADCraft, GridCraft,
TextureCraft, MaterialCraft, SolidCraft, and the isolated Blender 3D Wayland compartment (app.blender).
*/
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.CreativeStudio.Screens;

[Neuron("app.pdfcraft"), OwnerSurface]
[Screen("app.pdfcraft", Title = "PdfCraft", Icon = "artcraft:pdfcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class PdfCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public PdfCraftStudioScreen(ILogger<PdfCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("pdfcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<PdfCraftStudioScreen>("pdfcraft");
}

[Neuron("app.wordcraft"), OwnerSurface]
[Screen("app.wordcraft", Title = "WordCraft", Icon = "artcraft:wordcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class WordCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public WordCraftStudioScreen(ILogger<WordCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("wordcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<WordCraftStudioScreen>("wordcraft");
}

[Neuron("app.cadcraft"), OwnerSurface]
[Screen("app.cadcraft", Title = "CADCraft", Icon = "artcraft:cadcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class CadCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public CadCraftStudioScreen(ILogger<CadCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("cadcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<CadCraftStudioScreen>("cadcraft");
}

[Neuron("app.gridcraft"), OwnerSurface]
[Screen("app.gridcraft", Title = "GridCraft", Icon = "artcraft:gridcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class GridCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public GridCraftStudioScreen(ILogger<GridCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("gridcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<GridCraftStudioScreen>("gridcraft");
}

[Neuron("app.texturecraft"), OwnerSurface]
[Screen("app.texturecraft", Title = "TextureCraft", Icon = "artcraft:texturecraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class TextureCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public TextureCraftStudioScreen(ILogger<TextureCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("texturecraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<TextureCraftStudioScreen>("texturecraft");
}

[Neuron("app.materialcraft"), OwnerSurface]
[Screen("app.materialcraft", Title = "MaterialCraft", Icon = "artcraft:materialcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class MaterialCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public MaterialCraftStudioScreen(ILogger<MaterialCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("materialcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<MaterialCraftStudioScreen>("materialcraft");
}

[Neuron("app.solidcraft"), OwnerSurface]
[Screen("app.solidcraft", Title = "SolidCraft", Icon = "artcraft:solidcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class SolidCraftStudioScreen : ArtCraftStudioScreenBase
{
    [ActivatorUtilitiesConstructor]
    public SolidCraftStudioScreen(ILogger<SolidCraftStudioScreen> logger, IEgress? egress = null, IArtCraftWebBundleStore? bundleStore = null)
        : base("solidcraft", logger, egress, bundleStore) { }
    public static AppBundle Bundle => CreateStudioBundle<SolidCraftStudioScreen>("solidcraft");
}

public sealed record BlenderCompartmentState(
    string ActiveBlendDocument = "/work/scene.blend",
    string WaylandSocketPath = "/run/intochat/wayland-blender.sock",
    string Status = "Isolated Wayland DMA-BUF Compartment (--unshare-net)")
{
    public BlenderCompartmentState() : this("/work/scene.blend", "/run/intochat/wayland-blender.sock", "Isolated Wayland DMA-BUF Compartment (--unshare-net)") { }

    [Invariant("ActiveBlendDocument is non-empty."), System.Text.Json.Serialization.JsonIgnore]
    public bool NonEmptyDocument => !string.IsNullOrWhiteSpace(ActiveBlendDocument);
}

[Neuron("app.blender"), OwnerSurface]
[Screen("app.blender", Title = "Blender", Icon = "boxes", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class BlenderCompartmentScreen : AggregateScreen<BlenderCompartmentState>, INavigatedTo<string>
{
    public const string AppName = "blender";

    public static AppBundle Bundle => AppBundle.FromScreen<BlenderCompartmentScreen>(
        AppName,
        "4.3.0",
        description: "Isolated Wayland DMA-BUF Blender 3D & Cycles rendering compartment (--unshare-net).",
        operations: [new("open", "Open a .blend or .glb scene in the isolated Blender Wayland compartment.")]);

    public Task OnNavigatedTo(NavigationArrival<string> arrival, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        var doc = arrival?.Args?.Trim();
        return string.IsNullOrWhiteSpace(doc)
            ? Task.CompletedTask
            : Show(State with { ActiveBlendDocument = doc, Status = $"Blender compartment mounted {doc}." });
    }

    [On]
    public Task Open(CreativeStudioOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var doc = request.Document?.Trim() ?? request.Input?.Trim();
        return string.IsNullOrWhiteSpace(doc)
            ? Task.CompletedTask
            : Show(State with { ActiveBlendDocument = doc, Status = $"Blender compartment mounted {doc}." });
    }

    protected override Node Render(BlenderCompartmentState state)
    {
        var card = new DigitalBrain.UI.Card(
            "Blender 3D Compartment",
            state.Status,
            [
                HStack(
                    Space.Sm,
                    StatusPill(StatusKind.Done, "--unshare-net"),
                    new TagPill(state.WaylandSocketPath, "neutral", "cpu"),
                    MutedText(state.ActiveBlendDocument).Tabular().ToNode()).ToNode(),
            ])
        {
            Style = OsMixStyles.Card().Build(),
        };

        return AppShell(
            "studio-blender-shell",
            sidebar: null,
            body: (Column)VStack(Space.Md, card).ToNode() with { Padding = Space.Lg },
            toolbar: null,
            inspector: null,
            automationName: "Blender",
            edgeToEdge: true,
            paneToggles: false);
    }
}
