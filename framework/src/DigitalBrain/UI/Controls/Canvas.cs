using System.Text.Json.Serialization;

namespace DigitalBrain.UI
{
    /// <summary>The shape kind of an element on a <see cref="Controls.CanvasView"/>.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<CanvasShape>))]
    public enum CanvasShape
    {
        /// <summary>A rectangle or rounded card.</summary>
        Rect,

        /// <summary>A decision diamond.</summary>
        Diamond,

        /// <summary>An ellipse or circle.</summary>
        Ellipse,

        /// <summary>A grouping frame or subgraph container.</summary>
        Frame,

        /// <summary>A standalone text label.</summary>
        Text,

        /// <summary>A sticky note.</summary>
        Note,

        /// <summary>A freehand stroke placeholder.</summary>
        Freedraw,
    }

    /// <summary>A shape element placed on a <see cref="Controls.CanvasView"/>.</summary>
    /// <param name="Id">Unique element identifier.</param>
    /// <param name="Shape">Geometric shape kind.</param>
    /// <param name="Label">Display label drawn inside or beside the shape.</param>
    /// <param name="X">Canvas X coordinate.</param>
    /// <param name="Y">Canvas Y coordinate.</param>
    /// <param name="Width">Element width in canvas units.</param>
    /// <param name="Height">Element height in canvas units.</param>
    /// <param name="Color">Optional stroke or accent hex color.</param>
    public sealed record CanvasElement(
        string Id,
        CanvasShape Shape,
        string Label,
        double X,
        double Y,
        double Width = 160,
        double Height = 64,
        string? Color = null);

    /// <summary>A connector edge between two elements on a <see cref="Controls.CanvasView"/>.</summary>
    /// <param name="Id">Unique edge identifier.</param>
    /// <param name="FromNodeId">Source element identifier.</param>
    /// <param name="ToNodeId">Target element identifier.</param>
    /// <param name="Label">Optional edge label.</param>
    /// <param name="Directed">True to draw an arrowhead toward <paramref name="ToNodeId"/>.</param>
    public sealed record CanvasEdge(
        string Id,
        string FromNodeId,
        string ToNodeId,
        string? Label = null,
        bool Directed = true);

    /// <summary>The refusal reasons of commands routed to a canvas control.</summary>
    public static class CanvasRefusals
    {
        /// <summary>An update's <c>expectedRevision</c> did not match the canvas revision.</summary>
        public const string RevisionConflict = "control.revisionConflict";

        /// <summary>A referenced node id does not exist on the canvas.</summary>
        public const string UnknownNode = "control.unknownNode";

        /// <summary>A Mermaid source string could not be parsed into any nodes.</summary>
        public const string InvalidMermaid = "control.invalidMermaid";
    }

    /// <summary>The props of a canvas control: what its parent decides.</summary>
    /// <param name="Title">Canvas header title.</param>
    /// <param name="Document">Logical document path displayed in the header.</param>
    /// <param name="ShowGrid">True to draw the background grid.</param>
    /// <param name="IsEnabled">False draws the canvas read-only; its parent refuses commands to it.</param>
    /// <param name="AutomationName">The accessible name; null falls back to the title.</param>
    /// <param name="SelectedElementId">Set when the parent owns the selection; null leaves selection to the canvas.</param>
    public sealed record CanvasProps(
        string Title = "Canvas",
        string Document = "/work/architecture.markdraw",
        bool ShowGrid = true,
        bool IsEnabled = true,
        string? AutomationName = null,
        string? SelectedElementId = null)
        : ControlProps(IsEnabled, AutomationName);
}

namespace DigitalBrain.UI.Controls
{
    /// <summary>The state of a canvas neuron: its revision, elements, edges, and selection.</summary>
    public sealed record CanvasState
    {
        /// <summary>Maximum number of elements held on one canvas.</summary>
        public const int MaxElements = 256;

        /// <summary>Monotonically increasing revision counter for optimistic concurrency.</summary>
        [Showcase("""{"kind":"canvasView","key":"arch","revision":2,"elements":[{"id":"api","shape":"Rect","label":"API Gateway","x":80,"y":100,"width":180,"height":72,"color":"#38bdf8"},{"id":"db","shape":"Ellipse","label":"Postgres","x":340,"y":100,"width":160,"height":72,"color":"#10b981"}],"edges":[{"id":"e-api-db","fromNodeId":"api","toNodeId":"db","label":"SQL","directed":true}],"selectedElementId":"api","error":null,"props":{"title":"System Architecture","document":"/work/architecture.markdraw","showGrid":true,"isEnabled":true,"automationName":"System Architecture"}}""")]
        public int Revision { get; init; } = 1;

        /// <summary>The elements currently on the canvas.</summary>
        public IReadOnlyList<CanvasElement> Elements { get; init; } = [];

        /// <summary>The edges currently connecting elements on the canvas.</summary>
        public IReadOnlyList<CanvasEdge> Edges { get; init; } = [];

        /// <summary>The canvas-owned selected element id, if any.</summary>
        public string? SelectedElementId { get; init; }

        /// <summary>The last error message surfaced by a canvas command, or null.</summary>
        public string? LastError { get; init; }

        /// <inheritdoc />
        public bool Equals(CanvasState? other) => other is not null && Revision == other.Revision
            && SelectedElementId == other.SelectedElementId && LastError == other.LastError
            && Elements.SequenceEqual(other.Elements) && Edges.SequenceEqual(other.Edges);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Revision, SelectedElementId, LastError, SequenceHash.Of(Elements), SequenceHash.Of(Edges));
    }

    /// <summary>What a canvas neuron draws: its key, revision, elements, edges, and selection.</summary>
    /// <param name="Key">The neuron's key, by which the client finds the control.</param>
    /// <param name="Revision">Current canvas revision for optimistic concurrency checks.</param>
    /// <param name="Elements">The elements on the canvas.</param>
    /// <param name="Edges">The edges on the canvas.</param>
    /// <param name="SelectedElementId">Currently selected element id, or null.</param>
    /// <param name="Error">Optional non-fatal error message.</param>
    [ViewNode("canvasView")]
    public sealed record CanvasView(
        string Key,
        int Revision,
        IReadOnlyList<CanvasElement> Elements,
        IReadOnlyList<CanvasEdge> Edges,
        string? SelectedElementId = null,
        string? Error = null) : Node
    {
        /// <inheritdoc />
        public bool Equals(CanvasView? other) => other is not null && Key == other.Key && Revision == other.Revision
            && SelectedElementId == other.SelectedElementId && Error == other.Error
            && Elements.SequenceEqual(other.Elements) && Edges.SequenceEqual(other.Edges);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Key, Revision, SelectedElementId, Error, SequenceHash.Of(Elements), SequenceHash.Of(Edges));
    }
}

namespace DigitalBrain.UI.Commands
{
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
}
