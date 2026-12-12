namespace DigitalBrain.UI.Commands;

/// <summary>Adds or replaces a shape element on a canvas.</summary>
/// <param name="Id">Element identifier.</param>
/// <param name="Shape">Shape kind name (rect, diamond, ellipse, frame, text, note, freedraw).</param>
/// <param name="Label">Display label.</param>
/// <param name="X">Canvas X position.</param>
/// <param name="Y">Canvas Y position.</param>
/// <param name="Width">Element width.</param>
/// <param name="Height">Element height.</param>
/// <param name="Color">Optional hex color.</param>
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

/// <summary>Connects two existing canvas elements with an edge.</summary>
/// <param name="Id">Edge identifier.</param>
/// <param name="FromNodeId">Source element id.</param>
/// <param name="ToNodeId">Target element id.</param>
/// <param name="Label">Optional edge label.</param>
/// <param name="Directed">True for a directed arrow.</param>
[Signal("control.connectEdge")]
public sealed record ConnectEdge(
    string Id,
    string FromNodeId,
    string ToNodeId,
    string? Label = null,
    bool Directed = true) : Signal;

/// <summary>Updates an existing canvas element's position or label with optional optimistic concurrency revision check.</summary>
/// <param name="Id">Element identifier.</param>
/// <param name="X">New X coordinate, if changed.</param>
/// <param name="Y">New Y coordinate, if changed.</param>
/// <param name="Label">New label, if changed.</param>
/// <param name="ExpectedRevision">Optional revision expected by the caller.</param>
[Signal("control.updateElement")]
public sealed record UpdateElement(
    string Id,
    double? X = null,
    double? Y = null,
    string? Label = null,
    int? ExpectedRevision = null) : Signal;

/// <summary>Clears all elements and edges from the canvas.</summary>
[Signal("control.clear")]
public sealed record Clear : Signal;

/// <summary>Imports a Mermaid flowchart/graph diagram into the canvas with deterministic layered layout.</summary>
/// <param name="MermaidSource">Mermaid flowchart or graph source text.</param>
[Signal("control.importMermaid")]
public sealed record ImportMermaid(string MermaidSource) : Signal;

/// <summary>Synchronizes serialized Markdraw scene text from the interactive client canvas control.</summary>
/// <param name="Markdraw">Serialized Markdraw DSL content.</param>
/// <param name="Revision">Revision observed by the client prior to the edit.</param>
[Signal("canvas.sync")]
public sealed record SyncCanvas(string Markdraw = "", int? Revision = null) : Signal;

/// <summary>Published after a canvas element is added.</summary>
/// <param name="Id">Added element id.</param>
/// <param name="Revision">Canvas revision after the add.</param>
[Signal("control.canvasElementAdded")]
public sealed record CanvasElementAdded(string Id, int Revision) : Signal;

/// <summary>Published after two canvas elements are connected by an edge.</summary>
/// <param name="Id">Edge id.</param>
/// <param name="FromNodeId">Source element id.</param>
/// <param name="ToNodeId">Target element id.</param>
/// <param name="Revision">Canvas revision after the connection.</param>
[Signal("control.canvasEdgeConnected")]
public sealed record CanvasEdgeConnected(string Id, string FromNodeId, string ToNodeId, int Revision) : Signal;

/// <summary>Published after an existing canvas element is updated.</summary>
/// <param name="Id">Updated element id.</param>
/// <param name="Revision">Canvas revision after the update.</param>
[Signal("control.canvasElementUpdated")]
public sealed record CanvasElementUpdated(string Id, int Revision) : Signal;

/// <summary>Published after a Mermaid scene is imported onto the canvas.</summary>
/// <param name="NodeCount">Number of imported nodes.</param>
/// <param name="EdgeCount">Number of imported edges.</param>
/// <param name="Revision">Canvas revision after the import.</param>
[Signal("control.canvasSceneImported")]
public sealed record CanvasSceneImported(int NodeCount, int EdgeCount, int Revision) : Signal;

/// <summary>Published after the canvas is cleared.</summary>
/// <param name="Revision">Canvas revision after clearing.</param>
[Signal("control.canvasCleared")]
public sealed record CanvasCleared(int Revision) : Signal;
