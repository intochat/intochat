using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Nodes;

public static class SurfaceKind
{
    public const string Acrylic = "acrylic";
    public const string Elevated = "elevated";
    public const string Recessed = "recessed";
    public const string Subtle = "subtle";
}

public sealed record Panel(
    string Key,
    IReadOnlyList<Node> Children,
    string? Title = null,
    string? Subtitle = null,
    [property: JsonPropertyName("surfaceKind")] string Surface = SurfaceKind.Elevated,
    double Padding = 16) : Node
{
    public bool Equals(Panel? other) =>
        other is not null
        && Key == other.Key
        && Title == other.Title
        && Subtitle == other.Subtitle
        && Surface == other.Surface
        && Padding.Equals(other.Padding)
        && Children.SequenceEqual(other.Children);

    public override int GetHashCode() => HashCode.Combine(Key, Title, Surface, Children.Count);
}

public sealed record Column(IReadOnlyList<Node> Children) : Node
{
    public double Gap { get; init; } = 12;

    public double Padding { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? Extents { get; init; }

    public bool Equals(Column? other) =>
        other is not null
        && Children.SequenceEqual(other.Children)
        && Gap.Equals(other.Gap)
        && Padding.Equals(other.Padding)
        && ((Extents is null && other.Extents is null) || (Extents is not null && other.Extents is not null && Extents.SequenceEqual(other.Extents)));

    public override int GetHashCode() => Children.Count;
}

public sealed record Row(IReadOnlyList<Node> Children) : Node
{
    public double Gap { get; init; } = 12;

    public double Padding { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? Extents { get; init; }

    public bool Equals(Row? other) =>
        other is not null
        && Children.SequenceEqual(other.Children)
        && Gap.Equals(other.Gap)
        && Padding.Equals(other.Padding)
        && ((Extents is null && other.Extents is null) || (Extents is not null && other.Extents is not null && Extents.SequenceEqual(other.Extents)));

    public override int GetHashCode() => Children.Count;
}

public sealed record Grid(int Columns, IReadOnlyList<Node> Children, double Gap = 12) : Node
{
    public bool Equals(Grid? other) =>
        other is not null
        && Columns == other.Columns
        && Gap.Equals(other.Gap)
        && Children.SequenceEqual(other.Children);

    public override int GetHashCode() => HashCode.Combine(Columns, Children.Count);
}

public sealed record SplitPane(
    Node Leading,
    Node Trailing,
    double Ratio = 0.25,
    double LeadingExtent = 280,
    double Gap = 16) : Node;

public sealed record Divider(string? Label = null) : Node;
