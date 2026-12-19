namespace DigitalBrain.UI.Controls;

public sealed record CanvasState
{
    public const int MaxElements = 256;

    [Showcase("""{"kind":"canvasView","key":"arch","revision":2,"elements":[{"id":"api","shape":"Rect","label":"API Gateway","x":80,"y":100,"width":180,"height":72,"color":"#38bdf8"},{"id":"db","shape":"Ellipse","label":"Postgres","x":340,"y":100,"width":160,"height":72,"color":"#10b981"}],"edges":[{"id":"e-api-db","fromNodeId":"api","toNodeId":"db","label":"SQL","directed":true}],"selectedElementId":"api","error":null,"props":{"title":"System Architecture","document":"/work/architecture.markdraw","showGrid":true,"isEnabled":true,"automationName":"System Architecture"}}""")]
    public int Revision { get; init; } = 1;

    public IReadOnlyList<CanvasElement> Elements { get; init; } = [];

    public IReadOnlyList<CanvasEdge> Edges { get; init; } = [];

    public string? SelectedElementId { get; init; }

    public string? LastError { get; init; }

    public bool Equals(CanvasState? other) => other is not null && Revision == other.Revision
        && SelectedElementId == other.SelectedElementId && LastError == other.LastError
        && Elements.SequenceEqual(other.Elements) && Edges.SequenceEqual(other.Edges);

    public override int GetHashCode() => HashCode.Combine(Revision, SelectedElementId, LastError, SequenceHash.Of(Elements), SequenceHash.Of(Edges));
}

[ViewNode("canvasView")]
public sealed record CanvasView(
    string Key,
    int Revision,
    IReadOnlyList<CanvasElement> Elements,
    IReadOnlyList<CanvasEdge> Edges,
    string? SelectedElementId = null,
    string? Error = null) : Node
{
    public bool Equals(CanvasView? other) => other is not null && Key == other.Key && Revision == other.Revision
        && SelectedElementId == other.SelectedElementId && Error == other.Error
        && Elements.SequenceEqual(other.Elements) && Edges.SequenceEqual(other.Edges);

    public override int GetHashCode() => HashCode.Combine(Key, Revision, SelectedElementId, Error, SequenceHash.Of(Elements), SequenceHash.Of(Edges));
}
