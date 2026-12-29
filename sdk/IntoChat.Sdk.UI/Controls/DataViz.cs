using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Sdk.UI.Controls;

public sealed record DataTable(
    string Title,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? Select = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Key = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SortColumn = null,
    bool SortAscending = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnSortColumn = null) : Node
{
    public bool Equals(DataTable? other) =>
        other is not null
        && Title == other.Title
        && Key == other.Key
        && Equals(Select, other.Select)
        && Columns.SequenceEqual(other.Columns)
        && Rows.Count == other.Rows.Count
        && Rows.Zip(other.Rows).All(pair => pair.First.SequenceEqual(pair.Second));

    public override int GetHashCode() => HashCode.Combine(Title, Columns.Count, Rows.Count);
}

public sealed record NeuronRef(
    [property: JsonPropertyName("refKind")] string Kind,
    string NeuronUri,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Props = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NeuronType = null) : Node
{
    public const string ChildKind = "child";
}

public sealed record ChartSeries(string Label, double Value, double? Target = null);

public sealed record GraphNodeItem(string Id, string Label, string Tone, double X, double Y);

public sealed record GraphEdgeItem(string FromId, string ToId, string Label);

public sealed record TreeItemNode(
    string Id,
    string Label,
    string? Icon = null,
    string? BrandAsset = null,
    string? Badge = null,
    bool Expanded = true,
    IReadOnlyList<TreeItemNode>? Children = null)
{
    public bool Equals(TreeItemNode? other) =>
        other is not null
        && Id == other.Id
        && Label == other.Label
        && Icon == other.Icon
        && BrandAsset == other.BrandAsset
        && Badge == other.Badge
        && Expanded == other.Expanded
        && SequenceHash.Equal(Children, other.Children);

    public override int GetHashCode() => HashCode.Combine(Id, Label, Icon, BrandAsset, Badge, Expanded, Children is null ? 0 : SequenceHash.Of(Children));
}

public sealed record PropertyGridRow(string Label, string Value, bool Copyable = false, string? Badge = null);

public sealed record ChartCard(
    string Key,
    string Title,
    [property: JsonPropertyName("chartKind")] string Kind,
    IReadOnlyList<ChartSeries> Series,
    Button? Action = null) : Node
{
    public bool Equals(ChartCard? other) =>
        other is not null
        && Key == other.Key
        && Title == other.Title
        && Kind == other.Kind
        && Equals(Action, other.Action)
        && SequenceHash.Equal(Series, other.Series);

    public override int GetHashCode() => HashCode.Combine(Key, Title, Kind, SequenceHash.Of(Series), Action);
}

public sealed record GraphCanvas(
    string Key,
    string QueryText,
    IReadOnlyList<GraphNodeItem> Nodes,
    IReadOnlyList<GraphEdgeItem> Edges) : Node
{
    public bool Equals(GraphCanvas? other) =>
        other is not null
        && Key == other.Key
        && QueryText == other.QueryText
        && SequenceHash.Equal(Nodes, other.Nodes)
        && SequenceHash.Equal(Edges, other.Edges);

    public override int GetHashCode() => HashCode.Combine(Key, QueryText, SequenceHash.Of(Nodes), SequenceHash.Of(Edges));
}

public sealed record TreeView(
    string Key,
    IReadOnlyList<TreeItemNode> Items,
    string? SelectedId = null,
    Command? OnSelect = null,
    bool Framed = true) : Node
{
    public bool Equals(TreeView? other) =>
        other is not null
        && Key == other.Key
        && SelectedId == other.SelectedId
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() => HashCode.Combine(Key, SelectedId, SequenceHash.Of(Items), OnSelect);
}

public sealed record PropertyGrid(
    string Key,
    IReadOnlyList<PropertyGridRow> Entries,
    string? Title = null) : Node
{
    public bool Equals(PropertyGrid? other) =>
        other is not null
        && Key == other.Key
        && Title == other.Title
        && SequenceHash.Equal(Entries, other.Entries);

    public override int GetHashCode() => HashCode.Combine(Key, Title, SequenceHash.Of(Entries));
}

public sealed record MetricCard(
    string Key,
    string Label,
    string Value,
    string? Delta = null,
    string DeltaTone = "neutral",
    string? Icon = null) : Node;


public sealed record MemoryMeter(
    string Key,
    string Label,
    double UsedGb,
    double TotalGb,
    string Accent = "primary",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subtitle = null) : Node;

public sealed record DownloadProgressRow(
    string Key,
    string ModelId,
    string DisplayName,
    string Phase,
    long BytesReceived = 0,
    long TotalBytes = 0,
    long SpeedBytesPerSec = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EtaSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LicenseBadge = null,
    bool Sha256Verified = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnInstall = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnPause = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnResume = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnCancel = null) : Node;
