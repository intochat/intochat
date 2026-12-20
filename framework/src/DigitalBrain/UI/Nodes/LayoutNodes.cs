using System.ComponentModel;
using System.Text.Json;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

[ViewNode("column")]
public sealed record Column(IReadOnlyList<Node> Children) : Node
{
    public double Gap { get; init; } = 12;

    public double Padding { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? Extents { get; init; }

    public bool Equals(Column? other) => other is not null && Children.SequenceEqual(other.Children) && Gap.Equals(other.Gap) && Padding.Equals(other.Padding) && ((Extents is null && other.Extents is null) || (Extents is not null && other.Extents is not null && Extents.SequenceEqual(other.Extents)));

    public override int GetHashCode() => Children.Count;
}

[ViewNode("row")]
public sealed record Row(IReadOnlyList<Node> Children) : Node
{
    public double Gap { get; init; } = 12;

    public double Padding { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? Extents { get; init; }

    public bool Equals(Row? other) => other is not null && Children.SequenceEqual(other.Children) && Gap.Equals(other.Gap) && Padding.Equals(other.Padding) && ((Extents is null && other.Extents is null) || (Extents is not null && other.Extents is not null && Extents.SequenceEqual(other.Extents)));

    public override int GetHashCode() => Children.Count;
}

[ViewNode("grid")]
public sealed record Grid(int Columns, IReadOnlyList<Node> Children, double Gap = 12) : Node
{
    public bool Equals(Grid? other) => other is not null && Columns == other.Columns && Gap.Equals(other.Gap) && Children.SequenceEqual(other.Children);

    public override int GetHashCode() => HashCode.Combine(Columns, Children.Count);
}

[ViewNode("splitPane")]
public sealed record SplitPane(
    Node Leading,
    Node Trailing,
    double LeadingExtent = 280,
    double Gap = 16,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? TrailingDrawer = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? CollapseBreakpoint = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? TrailingFraction = null) : Node
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SidebarCollapsible { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinLeadingExtent { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxLeadingExtent { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExtentStorageKey { get; init; }
}

public static class SurfaceKind
{
    public const string Acrylic = "acrylic";

    public const string Elevated = "elevated";

    public const string Recessed = "recessed";

    public const string Subtle = "subtle";
}

[ViewNode("surface")]
public sealed record Surface(
    IReadOnlyList<Node> Children,
    [property: JsonPropertyName("surfaceKind")] string Kind = SurfaceKind.Acrylic,
    string? Title = null,
    string? Subtitle = null,
    double Padding = 18) : Node
{
    private readonly UiStyle? _style;

    [JsonIgnore]
    public UiStyle? Style
    {
        get => _style;
        init => _style = value;
    }

    [JsonPropertyName("style")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? StyleWire
    {
        get => _style?.ToWireJsonElement();
        init => _style = value is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined }
            ? UiStyle.FromWireJsonElement(value)
            : null;
    }

    public bool Equals(Surface? other) => other is not null && Kind == other.Kind && Title == other.Title && Subtitle == other.Subtitle && Padding.Equals(other.Padding) && Equals(_style, other._style) && Children.SequenceEqual(other.Children);

    public override int GetHashCode() => HashCode.Combine(Kind, Title, Children.Count, _style);
}

[ViewNode("divider")]
public sealed record Divider(string? Label = null) : Node;

[ViewNode("spacer")]
public sealed record Spacer(double Size = 12) : Node;


[ViewNode("appShell")]
public sealed record AppShellNode(
    string Key,
    Node? Sidebar,
    Node Body,
    Node? Toolbar = null,
    Node? Inspector = null,
    string AutomationName = "",
    string Transition = "",
    bool EdgeToEdge = false,
    string WindowStatus = "",
    string WindowStatusLabel = "",
    string ExternalUrl = "",
    bool SidebarResizable = true,
    bool PaneToggles = true) : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName) ? AutomationName : Key ?? "";
}

[ViewNode("navItem")]
public sealed record NavItemNode(
    string Key,
    string Label,
    string Icon,
    string Action,
    bool Selected = false,
    string? Badge = null,
    Command? Command = null,
    string AutomationName = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subtitle = null) : Node
{
    [JsonConstructor]
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Bound by System.Text.Json deserialization.")]
    private NavItemNode(string key, string label, string icon, string action, bool selected, string? badge, Command? command, string automationName, Command? legacyEmit, string? subtitle)
        : this(key, label, icon, action, selected, badge, command ?? legacyEmit, automationName ?? "", subtitle)
    {
    }

    [JsonInclude, JsonPropertyName("emit"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance member required by JsonConstructor parameter binding.")]
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Bound by JsonConstructor for legacy wire views.")]
    private Command? LegacyEmit => null;

    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;
}

[ViewNode("actionRow")]
public sealed record ActionRowNode(
    [Showcase("""{"kind":"actionRow","maxVisible":2,"overflowLabel":"More","gap":"sm","alignment":"start","automationName":"Skill actions","actions":[{"kind":"button","key":"install","label":"Install","command":{"target":".","signal":"Install"},"tone":"accent","automationName":"Install"},{"kind":"button","key":"inspect","label":"Inspect","command":{"target":".","signal":"Inspect"},"tone":"neutral","automationName":"Inspect"},{"kind":"button","key":"uninstall","label":"Uninstall","command":{"target":".","signal":"Uninstall"},"tone":"neutral","automationName":"Uninstall"}]}""")]
    IReadOnlyList<Node> Actions,
    int MaxVisible = 3,
    string OverflowLabel = "More",
    string Gap = "sm",
    string Alignment = "start",
    string AutomationName = "") : Node
{
    public bool Equals(ActionRowNode? other) =>
        other is not null
        && MaxVisible == other.MaxVisible
        && OverflowLabel == other.OverflowLabel
        && Gap == other.Gap
        && Alignment == other.Alignment
        && AutomationName == other.AutomationName
        && Actions.SequenceEqual(other.Actions);

    public override int GetHashCode() => HashCode.Combine(MaxVisible, OverflowLabel, Gap, Alignment, Actions.Count);
}

