namespace DigitalBrain.UI.Commands;

[Signal("control.addNode")]
public sealed record AddNode(
    string Id,
    string Shape,
    string Label,
    double X,
    double Y,
    double Width = 160,
    double Height = 64,
    string? Color = null) : Signal;

[Signal("control.connectEdge")]
public sealed record ConnectEdge(
    string Id,
    string FromNodeId,
    string ToNodeId,
    string? Label = null,
    bool Directed = true) : Signal;

[Signal("control.updateElement")]
public sealed record UpdateElement(
    string Id,
    double? X = null,
    double? Y = null,
    string? Label = null,
    int? ExpectedRevision = null) : Signal;

[Signal("control.clear")]
public sealed record Clear : Signal;

[Signal("control.importMermaid")]
public sealed record ImportMermaid(string MermaidSource) : Signal;

[Signal("canvas.sync")]
public sealed record SyncCanvas(string Markdraw = "", int? Revision = null) : Signal;

[Signal("control.canvasElementAdded")]
public sealed record CanvasElementAdded(string Id, int Revision) : Signal;

[Signal("control.canvasEdgeConnected")]
public sealed record CanvasEdgeConnected(string Id, string FromNodeId, string ToNodeId, int Revision) : Signal;

[Signal("control.canvasElementUpdated")]
public sealed record CanvasElementUpdated(string Id, int Revision) : Signal;

[Signal("control.canvasSceneImported")]
public sealed record CanvasSceneImported(int NodeCount, int EdgeCount, int Revision) : Signal;

[Signal("control.canvasCleared")]
public sealed record CanvasCleared(int Revision) : Signal;
