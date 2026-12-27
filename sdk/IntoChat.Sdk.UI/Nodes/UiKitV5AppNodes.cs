using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Nodes;

public sealed record TaskProgressStep(string Label, string Status);

public sealed record ChartSeries(string Label, double Value, double? Target = null);

public sealed record ColoredTab(string Id, string Label, string ColorHex, bool Selected = false, bool Renameable = true);

public sealed record MediaGridItem(string Id, string Title, string ThumbnailUri, string? Subtitle = null, Command? OnSelect = null);

public sealed record CallDockAction(string Key, string Icon, string Tooltip, string? Label = null, string Tone = "neutral", Command? Command = null);

public sealed record GraphNodeItem(string Id, string Label, string Tone, double X, double Y);

public sealed record GraphEdgeItem(string FromId, string ToId, string Label);

public sealed record FilterChipItem(string Id, string Label, bool Selected = false, int? Count = null, string? ColorHex = null);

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

public sealed record BrandIcon(string Key, string AssetId, double Size = 24, bool IsAppTile = false) : Node;

public sealed record KeyCap(string Label, bool Flat = false, IReadOnlyList<string>? Keys = null) : Node
{
    public bool Equals(KeyCap? other) =>
        other is not null
        && Label == other.Label
        && Flat == other.Flat
        && SequenceHash.Equal(Keys, other.Keys);

    public override int GetHashCode() => HashCode.Combine(Label, Flat, Keys is null ? 0 : SequenceHash.Of(Keys));
}

public sealed record HyperlinkPill : ActionControl
{
    [JsonConstructor]
    public HyperlinkPill(
        string Key,
        string Label,
        string? AppIcon,
        string? BrandAsset,
        Intent? Intent = null,
        Command? Command = null,
        bool InlineLink = false)
        : base(Key)
    {
        this.Label = Label;
        this.AppIcon = AppIcon;
        this.BrandAsset = BrandAsset;
        this.Intent = Intent;
        this.Command = Command;
        this.InlineLink = InlineLink;
    }

    public string Label { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AppIcon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BrandAsset { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Intent? Intent { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? Command { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool InlineLink { get; init; }
}

public sealed record TaskProgressCard(
    string Key,
    string Title,
    IReadOnlyList<TaskProgressStep> Steps,
    bool Collapsible = true) : Node
{
    public bool Equals(TaskProgressCard? other) =>
        other is not null
        && Key == other.Key
        && Title == other.Title
        && Collapsible == other.Collapsible
        && SequenceHash.Equal(Steps, other.Steps);

    public override int GetHashCode() => HashCode.Combine(Key, Title, Collapsible, SequenceHash.Of(Steps));
}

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

public sealed record MarkdrawCard(
    string Key,
    string DiagramId,
    long Revision,
    string SvgMarkup,
    Button? OpenAction = null) : Node;

public sealed record VoiceClipCard(
    string Key,
    string ClipId,
    string DurationLabel,
    string? TranscriptExcerpt,
    Command? OnPlay = null) : Node;

public sealed record ColoredTabStrip(
    string Key,
    IReadOnlyList<ColoredTab> Tabs,
    Command OnSelect,
    Command? OnRename = null) : Node
{
    public bool Equals(ColoredTabStrip? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Tabs, other.Tabs)
        && Equals(OnSelect, other.OnSelect)
        && Equals(OnRename, other.OnRename);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Tabs), OnSelect, OnRename);
}

public sealed record MediaGrid(
    string Key,
    IReadOnlyList<MediaGridItem> Items,
    int Columns = 3) : Node
{
    public bool Equals(MediaGrid? other) =>
        other is not null
        && Key == other.Key
        && Columns == other.Columns
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() => HashCode.Combine(Key, Columns, SequenceHash.Of(Items));
}

public sealed record CallDock(
    string Key,
    IReadOnlyList<CallDockAction> Actions) : Node
{
    public bool Equals(CallDock? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Actions, other.Actions);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Actions));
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

public sealed record FilterChipBar : InputControl
{
    [JsonConstructor]
    public FilterChipBar(
        string Key,
        IReadOnlyList<FilterChipItem> Chips,
        Command OnToggle,
        Command? OnClearAll = null)
        : base(Key)
    {
        this.Chips = Chips;
        this.OnToggle = OnToggle;
        this.OnClearAll = OnClearAll;
    }

    public IReadOnlyList<FilterChipItem> Chips { get; init; }
    public Command OnToggle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnClearAll { get; init; }

    public bool Equals(FilterChipBar? other) =>
        other is not null
        && base.Equals(other)
        && SequenceHash.Equal(Chips, other.Chips)
        && Equals(OnToggle, other.OnToggle)
        && Equals(OnClearAll, other.OnClearAll);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SequenceHash.Of(Chips), OnToggle, OnClearAll);
}

public sealed record TreeView(
    string Key,
    IReadOnlyList<TreeItemNode> Items,
    string? SelectedId = null,
    Command? OnSelect = null) : Node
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
