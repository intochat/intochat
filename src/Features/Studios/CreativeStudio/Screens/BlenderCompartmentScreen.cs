using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.CreativeStudio.Screens;

public sealed record BlenderCompartmentState(
    string ActiveBlendDocument = "/work/scene.blend",
    string WaylandSocketPath = "/run/intochat/wayland-blender.sock",
    string Status = "Isolated Wayland DMA-BUF Compartment (--unshare-net)")
{
    public BlenderCompartmentState() : this("/work/scene.blend", "/run/intochat/wayland-blender.sock", "Isolated Wayland DMA-BUF Compartment (--unshare-net)") { }

    [Invariant("ActiveBlendDocument is non-empty."), JsonIgnore]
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
        var card = new Card(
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
