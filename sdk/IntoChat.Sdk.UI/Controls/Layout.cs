using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Sdk.UI.Controls;

public static class Layout
{
    public static Panel Panel(string key, string? title = null, string? subtitle = null, string surface = SurfaceKind.Elevated, double padding = 16, params ReadOnlySpan<Node?> children)
        => new(key, Compact(children), title, subtitle, surface, padding);

    public static Panel Panel(string key, Node child, string? title = null, string? subtitle = null, string surface = SurfaceKind.Elevated, double padding = 16)
        => new(key, [child], title, subtitle, surface, padding);

    public static Column VStack(double gap, params ReadOnlySpan<Node?> children)
        => new(Compact(children)) { Gap = gap };

    public static Column VStack(params ReadOnlySpan<Node?> children)
        => new(Compact(children)) { Gap = Space.Md };

    public static Row HStack(double gap, params ReadOnlySpan<Node?> children)
        => new(Compact(children)) { Gap = gap };

    public static Row HStack(params ReadOnlySpan<Node?> children)
        => new(Compact(children)) { Gap = Space.Md };

    public static Grid Grid(int columns, double gap, params ReadOnlySpan<Node?> children)
        => new(Math.Max(1, columns), Compact(children), gap);

    private static IReadOnlyList<Node> Compact(ReadOnlySpan<Node?> children)
    {
        var list = new List<Node>(children.Length);
        foreach (var child in children)
        {
            if (child is not null) { list.Add(child); }
        }

        return list;
    }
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

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Align { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxWidth { get; init; }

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

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Justify { get; init; }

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
    double Gap = 16,
    bool ShellFrame = false) : Node;

public sealed record HeaderBar(
    string Key,
    string Title,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subtitle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Node>? Actions = null) : Node
{
    public bool Equals(HeaderBar? other) => other is not null && Key == other.Key && Title == other.Title && Subtitle == other.Subtitle && SequenceHash.Equal(Actions, other.Actions);
    public override int GetHashCode() => HashCode.Combine(Key, Title, Subtitle, Actions is null ? 0 : SequenceHash.Of(Actions));
}

public sealed record Divider(string? Label = null) : Node;

public sealed record MasterDetail(
    string Key,
    IReadOnlyList<Node> Master,
    IReadOnlyList<Node> Detail,
    double MasterWidth = 340,
    string? SearchKey = null,
    string? SearchValue = null,
    string? SearchPlaceholder = null,
    Command? OnSearch = null) : Node
{
    public bool Equals(MasterDetail? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Master, other.Master)
        && SequenceHash.Equal(Detail, other.Detail)
        && MasterWidth.Equals(other.MasterWidth)
        && SearchKey == other.SearchKey
        && SearchValue == other.SearchValue
        && SearchPlaceholder == other.SearchPlaceholder
        && Equals(OnSearch, other.OnSearch);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Master), SequenceHash.Of(Detail), MasterWidth, SearchKey);
}

public sealed record SettingSection(
    string Key,
    IReadOnlyList<Node> Children,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Eyebrow = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Node? Footer = null) : Node
{
    public bool Equals(SettingSection? other) =>
        other is not null
        && Key == other.Key
        && Eyebrow == other.Eyebrow
        && Equals(Footer, other.Footer)
        && SequenceHash.Equal(Children, other.Children);

    public override int GetHashCode() => HashCode.Combine(Key, Eyebrow, Footer, SequenceHash.Of(Children));
}

public sealed record SettingRow(
    string Key,
    string Title,
    Node Control,
    string? Description = null,
    string? Icon = null,
    bool ShowDivider = true) : Node;

public sealed record DockPanel(
    string Key,
    Node Center,
    Node? Top = null,
    Node? Bottom = null,
    Node? Left = null,
    Node? Right = null,
    double Gap = 0) : Node;

public sealed record ScrollViewer(
    string Key,
    Node Child,
    double? MaxContentWidth = null,
    double Padding = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool StickToBottom = false) : Node;

public sealed record Expander(
    string Key,
    string Title,
    Node Content,
    bool Expanded = false,
    string? Subtitle = null,
    string? Icon = null,
    Command? OnToggle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Node? Trailing = null) : Node;

public sealed record StepFlow(
    string Key,
    int CurrentStep,
    int TotalSteps,
    Node Content,
    string BrandLabel = "IntoChat",
    string BrandMonogram = "IC|",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StepLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FooterNote = null,
    double MaxContentWidth = 820,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Node? TopAction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Node? BackAction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Node? NextAction = null) : Node;
