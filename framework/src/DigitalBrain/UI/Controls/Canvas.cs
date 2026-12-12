namespace DigitalBrain.UI.Controls;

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
