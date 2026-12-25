using IntoChat.UI;
using IntoChat.UI.Host.Contracts.WorkspaceApps;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.WorkspaceApps;

[Signal("markdraw.upsert-node")]
public sealed partial record MarkdrawUpsertNodeSignal(string Id, string Label, double X, double Y, string Shape = "rectangle") : Signal;

[Signal("markdraw.connect")]
public sealed partial record MarkdrawConnectSignal(string FromId, string ToId, string? Label = null) : Signal;

[Signal("markdraw.clear")]
public sealed partial record MarkdrawClearSignal : Signal;

[GenerateSerializer, Alias("app.markdraw.state")]
public sealed partial record MarkdrawAppState(
    [property: Id(0)] int Revision,
    [property: Id(1)] MarkdrawNode[] Nodes,
    [property: Id(2)] MarkdrawEdge[] Edges,
    [property: Id(3)] string Status)
{
    public MarkdrawAppState() : this(0, [], [], "Canvas ready.") { }
}

[GrainType("app.markdraw"), Screen("app.markdraw", Title = "Markdraw", Icon = "pen-tool", Category = "Studio")]
public sealed partial class MarkdrawApp : WorkbenchScreenBase<MarkdrawAppState>
{
    private readonly MarkdrawCanvasNeuron _localCanvas = new();

    [ActivatorUtilitiesConstructor]
    public MarkdrawApp([PersistentState("app-markdraw", "brain-state")] IPersistentState<MarkdrawAppState> state)
        : base(state)
    {
    }

    internal MarkdrawApp() : this(new InMemoryPersistentState<MarkdrawAppState>()) { }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<MarkdrawApp>(
        "markdraw",
        "1.0.0",
        description: "Stateful vector diagram canvas for architecture sketches.",
        operations:
        [
            new("upsert-node", "Add or update a diagram node."),
            new("connect", "Connect two diagram nodes with a directed edge."),
            new("clear", "Clear all nodes and edges."),
        ]);

    public new MarkdrawAppState State => base.State;

    public View Render() => PreviewView(State);

    [On]
    public async Task UpsertNode(MarkdrawUpsertNodeSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var canvas = (IsAttached ? TryNeuron<IMarkdrawCanvas>("default") : null) ?? _localCanvas;
        var snap = await canvas.UpsertNode(new MarkdrawNode(signal.Id, signal.Label, signal.X, signal.Y, signal.Shape));
        await Show(new MarkdrawAppState(snap.Revision, snap.Nodes, snap.Edges, $"Updated node '{signal.Id}'."));
    }

    [On]
    public async Task Connect(MarkdrawConnectSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var canvas = (IsAttached ? TryNeuron<IMarkdrawCanvas>("default") : null) ?? _localCanvas;
        var snap = await canvas.Connect(signal.FromId, signal.ToId, signal.Label);
        await Show(new MarkdrawAppState(snap.Revision, snap.Nodes, snap.Edges, $"Connected '{signal.FromId}' -> '{signal.ToId}'."));
    }

    [On]
    public async Task Clear(MarkdrawClearSignal _)
    {
        var canvas = (IsAttached ? TryNeuron<IMarkdrawCanvas>("default") : null) ?? _localCanvas;
        var snap = await canvas.Clear();
        await Show(new MarkdrawAppState(snap.Revision, snap.Nodes, snap.Edges, "Cleared canvas."));
    }

    protected override Node RenderNode(MarkdrawAppState state)
    {
        var elements = state.Nodes
            .Select(static n => new CanvasElement(n.Id, ParseShape(n.Shape), n.Label, n.X, n.Y, Color: n.Color))
            .ToArray();
        var edges = state.Edges
            .Select(static e => new CanvasEdge(e.Id, e.FromId, e.ToId, e.Label))
            .ToArray();
        return VStack(
            Space.Md,
            new Heading("Markdraw", 2, state.Status),
            new DiagramCanvas("markdraw-canvas", state.Revision, elements, edges));
    }

    private static CanvasShape ParseShape(string shape) => shape.ToLowerInvariant() switch
    {
        "ellipse" => CanvasShape.Ellipse,
        "frame" => CanvasShape.Frame,
        "text" => CanvasShape.Text,
        "note" => CanvasShape.Note,
        _ => CanvasShape.Rect,
    };
}
