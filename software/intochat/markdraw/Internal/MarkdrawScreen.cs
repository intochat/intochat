using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Software.Markdraw.Contracts;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Markdraw.Internal;

internal sealed record MarkdrawComposeCardPayload(string DiagramId, int Revision, string SvgMarkup);

[GenerateSerializer, Alias("markdraw.screen-state")]
internal sealed record MarkdrawScreenState(
    [property: Id(0)] string BoardId = "arch-v1",
    [property: Id(1)] string ActiveTool = "select",
    [property: Id(2)] int Revision = 1,
    [property: Id(3)] string DraftNodeLabel = "New Service",
    [property: Id(4)] MarkdrawNode[]? Nodes = null,
    [property: Id(5)] MarkdrawEdge[]? Edges = null,
    [property: Id(6)] string? ConflictBanner = null,
    [property: Id(7)] string? StatusBanner = null)
{
    public MarkdrawScreenState() : this("arch-v1", "select", 1, "New Service", null, null, null, null) { }
}

[Signal("markdraw.open")]
public sealed record MarkdrawOpen(string? BoardId = null) : Signal;

[Signal("markdraw.ui.select-tool")]
public sealed record MarkdrawSelectTool(string? Value = null) : Signal;

[Signal("markdraw.ui.set-draft-label")]
public sealed record MarkdrawSetDraftLabel(string? Value = null) : Signal;

[Signal("markdraw.ui.add-node")]
public sealed record MarkdrawAddNode(string? Label = null, int? BaseRevision = null) : Signal;

[Signal("markdraw.ui.seed-revision")]
public sealed record MarkdrawSeedRevision(int Revision) : Signal;

[Signal("markdraw.ui.export-svg")]
public sealed record MarkdrawExportSvg : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MarkdrawScreenState))]
[JsonSerializable(typeof(MarkdrawNode))]
[JsonSerializable(typeof(MarkdrawEdge))]
[JsonSerializable(typeof(MarkdrawComposeCardPayload))]
internal sealed partial class MarkdrawScreenJsonContext : JsonSerializerContext;

[GrainType("app.markdraw")]
[OwnerSurface]
[Screen("app.markdraw", Title = "Markdraw", Icon = "pen-tool", Category = "Creative", Dock = 10, Role = WindowRole.Studio)]
internal sealed class MarkdrawScreen(
    [PersistentState("markdraw-screen-v5", "brain-state")] IPersistentState<MarkdrawScreenState> state)
    : Screen<MarkdrawScreenState>(state), IMarkdrawScreen
{
    private static readonly MarkdrawNode[] DefaultNodes =
    [
        new("kernel", "IntoChat Kernel", 160, 140),
        new("orleans", "Orleans Grains", 440, 140),
        new("brain", "DigitalBrain", 720, 140),
    ];

    private static readonly MarkdrawEdge[] DefaultEdges =
    [
        new("kernel", "orleans", "State"),
        new("orleans", "brain", "Signals"),
    ];

    static MarkdrawScreen()
    {
        RuntimeProtocol.Register(MarkdrawScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<MarkdrawScreen>(
        "markdraw",
        "1.6.0",
        description: "UI v5 Markdraw vector diagram canvas with monotonic Revision #N optimistic concurrency and SVG export.",
        operations:
        [
            new("open", "Open Markdraw diagram canvas."),
        ]);

    public View Render() => Preview(State);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (State.Nodes is not { Length: > 0 })
        {
            await Show(State with { Nodes = DefaultNodes, Edges = DefaultEdges, Revision = Math.Max(1, State.Revision) });
        }
    }

    protected override View Render(MarkdrawScreenState s)
    {
        var nodes = s.Nodes is { Length: > 0 } storedNodes ? storedNodes : DefaultNodes;
        var edges = s.Edges is not null ? s.Edges : DefaultEdges;
        var svg = Encoding.UTF8.GetString(MarkdrawSvgRenderer.RenderUtf8(new MarkdrawCanvasState
        {
            Nodes = nodes,
            Edges = edges,
            Revision = s.Revision,
        }));

        var commandBar = new CommandBar(
            "cmd:markdraw-tools",
            Primary:
            [
                new Tabs(
                    "tabs:markdraw-tool",
                    s.ActiveTool,
                    [
                        new TabStripItem("select", "Select"),
                        new TabStripItem("rect", "Rectangle"),
                        new TabStripItem("diamond", "Decision"),
                        new TabStripItem("arrow", "Connector"),
                        new TabStripItem("text", "Text"),
                    ],
                    Sends(new MarkdrawSelectTool())),
                new Button("btn:markdraw-add-node", "+ Add Node", Command: Sends(new MarkdrawAddNode()), Icon: "plus", Variant: ButtonVariant.Primary),
                new Button("btn:markdraw-export-svg", "Export SVG", Command: Sends(new MarkdrawExportSvg()), Icon: "download", Variant: ButtonVariant.Secondary),
            ],
            Secondary:
            [
                new StatusPill(string.IsNullOrWhiteSpace(s.ConflictBanner) ? StatusKind.Done : StatusKind.Idle, $"Revision #{s.Revision} · Synced"),
            ]);

        var canvasNodes = new List<Node>
        {
            new GraphCanvas(
                "canvas:markdraw",
                $"Board: {s.BoardId} (Revision #{s.Revision})",
                [.. nodes.Select(n => new GraphNodeItem(n.Id, n.Label, "accent", n.X, n.Y))],
                [.. edges.Select(e => new GraphEdgeItem(e.FromNodeId, e.ToNodeId, e.Label))]),
            new MarkdrawCard("card:markdraw-svg", s.BoardId, s.Revision, svg),
        };

        var inspector = new Panel(
            "panel:markdraw-inspector",
            [
                Layout.VStack(
                    Space.Sm,
                    new TextBox(
                        "textbox:node-label",
                        "Node Label",
                        Value: s.DraftNodeLabel,
                        Placeholder: "Service or component name...",
                        LiveChange: true).Sends(new MarkdrawSetDraftLabel()),
                    new PropertyGrid(
                        "grid:markdraw-meta",
                        [
                            new PropertyGridRow("Board", s.BoardId),
                            new PropertyGridRow("Revision", $"#{s.Revision}"),
                            new PropertyGridRow("Nodes", nodes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                            new PropertyGridRow("Edges", edges.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        ])),
            ],
            Title: "Diagram Inspector");

        var root = new List<Node> { commandBar };
        if (!string.IsNullOrWhiteSpace(s.ConflictBanner))
        {
            root.Add(new Banner("banner:markdraw-conflict", s.ConflictBanner, Tone: "warning"));
        }
        else if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            root.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
        }

        root.Add(new SplitPane(
            Leading: Layout.VStack(Space.Sm, [.. canvasNodes]),
            Trailing: inspector,
            Ratio: 0.72, ShellFrame: true));

        return new View("Markdraw", Layout.VStack(Space.Md, [.. root]));
    }

    [On]
    public Task On(MarkdrawOpen msg)
    {
        var nodes = State.Nodes is { Length: > 0 } storedNodes ? storedNodes : DefaultNodes;
        var edges = State.Edges is not null ? State.Edges : DefaultEdges;
        var boardId = string.IsNullOrWhiteSpace(msg.BoardId) ? State.BoardId : msg.BoardId.Trim();
        return Show(State with { BoardId = boardId, Nodes = nodes, Edges = edges });
    }

    [On]
    public Task On(MarkdrawSelectTool msg)
        => Show(State with { ActiveTool = string.IsNullOrWhiteSpace(msg.Value) ? "select" : msg.Value.Trim().ToLowerInvariant() });

    [On]
    public Task On(MarkdrawSetDraftLabel msg)
        => Show(State with { DraftNodeLabel = msg.Value ?? string.Empty });

    [On]
    public Task On(MarkdrawSeedRevision msg)
    {
        var nodes = State.Nodes is { Length: > 0 } storedNodes ? storedNodes : DefaultNodes;
        var edges = State.Edges is not null ? State.Edges : DefaultEdges;
        return Show(State with { Revision = Math.Max(msg.Revision, State.Revision), Nodes = nodes, Edges = edges, ConflictBanner = null });
    }

    [On]
    public Task On(MarkdrawAddNode msg)
    {
        if (msg.BaseRevision is { } expected && expected != State.Revision)
        {
            return Show(State with
            {
                ConflictBanner = $"Rejected stale update (baseRevision {expected} != Revision #{State.Revision}).",
            });
        }

        var nodes = (State.Nodes is { Length: > 0 } storedNodes ? storedNodes : DefaultNodes).ToList();
        var edges = (State.Edges is not null ? State.Edges : DefaultEdges).ToList();
        var label = string.IsNullOrWhiteSpace(msg.Label) ? State.DraftNodeLabel : msg.Label.Trim();
        if (string.IsNullOrWhiteSpace(label)) { label = $"Node {nodes.Count + 1}"; }
        var id = $"node-{nodes.Count + 1}";
        var lastId = nodes[^1].Id;
        nodes.Add(new MarkdrawNode(id, label, 160 + nodes.Count % 4 * 200, 260));
        edges.Add(new MarkdrawEdge(lastId, id, "calls"));
        var nextRev = State.Revision + 1;
        IntoChatTelemetry.MarkdrawRevisions.Add(1, new KeyValuePair<string, object?>("board", State.BoardId));

        return Show(State with
        {
            Nodes = [.. nodes],
            Edges = [.. edges],
            Revision = nextRev,
            ConflictBanner = null,
            StatusBanner = $"Committed Revision #{nextRev} ({label}).",
        });
    }

    [On]
    public Task On(MarkdrawExportSvg _)
        => Show(State with { StatusBanner = $"Exported SVG snapshot at Revision #{State.Revision}." });
}
