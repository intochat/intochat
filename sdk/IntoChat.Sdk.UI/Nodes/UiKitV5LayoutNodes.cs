using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Nodes;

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
    Command? OnSelect = null) : Node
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

public sealed record DockPanel(
    string Key,
    Node Center,
    Node? Top = null,
    Node? Bottom = null,
    Node? Left = null,
    Node? Right = null,
    double Gap = 0) : Node;

public sealed record ModalOverlay(
    string Key,
    string Title,
    Node Content,
    double Width = 520,
    bool SecureCaptureGuard = false,
    Command? OnClose = null) : Node;

public sealed record Drawer(
    string Key,
    string Title,
    Node Content,
    double Width = 380,
    Command? OnClose = null) : Node;

public sealed record Popover(
    string Key,
    Node Anchor,
    Node Content,
    bool Open = false,
    Command? OnDismiss = null) : Node;

public sealed record ScrollViewer(
    string Key,
    Node Child,
    double? MaxContentWidth = null,
    double Padding = 0) : Node;

public sealed record Expander(
    string Key,
    string Title,
    Node Content,
    bool Expanded = false,
    string? Subtitle = null,
    string? Icon = null,
    Command? OnToggle = null) : Node;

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
    IReadOnlyList<Node> Trailing) : Node
{
    public bool Equals(StatusBar? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Leading, other.Leading)
        && SequenceHash.Equal(Trailing, other.Trailing);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Leading), SequenceHash.Of(Trailing));
}
