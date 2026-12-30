using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Sdk.UI.Controls;

public sealed record TabStripItem(string Id, string Label, string? Icon = null, string? Badge = null);

public sealed record NavItemNode(
    string Id,
    string Label,
    string Icon,
    bool Selected = false,
    bool Danger = false,
    bool DividerBefore = false,
    Command? OnSelect = null);

public sealed record BreadcrumbItem(
    string Id,
    string Label,
    string? Icon = null);

public sealed record NavigationView(
    string Key,
    IReadOnlyList<NavItemNode> Items,
    Node Content,
    double SidebarWidth = 248,
    string? SearchKey = null,
    string? SearchValue = null,
    string? SearchPlaceholder = "Search...",
    Command? OnSearch = null,
    Command? OnSelect = null,
    bool ContentFullViewport = false,
    bool Compact = false,
    bool ShowCaret = true) : Node
{
    public bool Equals(NavigationView? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Items, other.Items)
        && Equals(Content, other.Content)
        && SidebarWidth.Equals(other.SidebarWidth)
        && SearchKey == other.SearchKey
        && SearchValue == other.SearchValue
        && SearchPlaceholder == other.SearchPlaceholder
        && Equals(OnSearch, other.OnSearch)
        && Equals(OnSelect, other.OnSelect);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Items), Content, SidebarWidth, SearchKey);
}

public sealed record CommandBar(
    string Key,
    IReadOnlyList<Node> Primary,
    IReadOnlyList<Node>? Secondary = null) : Node
{
    public bool Equals(CommandBar? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Primary, other.Primary)
        && SequenceHash.Equal(Secondary, other.Secondary);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Primary), Secondary is null ? 0 : SequenceHash.Of(Secondary));
}

public sealed record BreadcrumbBar(
    string Key,
    IReadOnlyList<BreadcrumbItem> Segments,
    Command? OnSelect = null) : Node
{
    public bool Equals(BreadcrumbBar? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Segments, other.Segments)
        && Equals(OnSelect, other.OnSelect);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Segments), OnSelect);
}

public sealed record StatusBar(
    string Key,
    IReadOnlyList<Node> Leading,
    IReadOnlyList<Node> Trailing,
    bool Framed = false) : Node
{
    public bool Equals(StatusBar? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Leading, other.Leading)
        && SequenceHash.Equal(Trailing, other.Trailing);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Leading), SequenceHash.Of(Trailing));
}

public sealed record Tabs(string Key, string? SelectedId, IReadOnlyList<TabStripItem> Items, Command OnSelect) : Node
{
    public bool Equals(Tabs? other) =>
        other is not null
        && Key == other.Key
        && SelectedId == other.SelectedId
        && Equals(OnSelect, other.OnSelect)
        && Items.SequenceEqual(other.Items);

    public override int GetHashCode() => HashCode.Combine(Key, SelectedId, Items.Count);
}

public sealed record ColoredTab(string Id, string Label, string ColorHex, bool Selected = false, bool Renameable = true);

public sealed record ColoredTabStrip(
    string Key,
    IReadOnlyList<ColoredTab> Tabs,
    Command OnSelect,
    Command? OnRename = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnClose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnAdd = null) : Node
{
    public bool Equals(ColoredTabStrip? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Tabs, other.Tabs)
        && Equals(OnSelect, other.OnSelect)
        && Equals(OnRename, other.OnRename);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Tabs), OnSelect, OnRename);
}

public sealed record CommandPalette(
    string Key,
    string Title,
    string Query,
    IReadOnlyList<Node> Items,
    string? Placeholder = "Search apps, settings, or ask Assistant...",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ShortcutHint = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BrandAsset = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnQueryChanged = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnExecute = null,
    bool AutoFocus = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TabIndex = 0) : Node
{
    public bool Equals(CommandPalette? other) =>
        other is not null
        && Key == other.Key
        && Title == other.Title
        && Query == other.Query
        && Placeholder == other.Placeholder
        && ShortcutHint == other.ShortcutHint
        && BrandAsset == other.BrandAsset
        && AutoFocus == other.AutoFocus
        && TabIndex == other.TabIndex
        && Equals(OnQueryChanged, other.OnQueryChanged)
        && Equals(OnExecute, other.OnExecute)
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() => HashCode.Combine(Key, Title, Query, AutoFocus, TabIndex, SequenceHash.Of(Items));
}
