using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;
/// <summary>Children laid out top to bottom.</summary>
[ViewNode("column")]
public sealed record Column(IReadOnlyList<Node> Children) : Node
{
    /// <summary>Vertical spacing between children in logical pixels.</summary>
    public double Gap { get; init; } = 12;

    /// <summary>Optional inner padding in logical pixels.</summary>
    public double Padding { get; init; }

    /// <summary>Optional fixed/flex extents per child.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? Extents { get; init; }

    /// <inheritdoc />
    public bool Equals(Column? other) => other is not null && Children.SequenceEqual(other.Children) && Gap.Equals(other.Gap) && Padding.Equals(other.Padding) && ((Extents is null && other.Extents is null) || (Extents is not null && other.Extents is not null && Extents.SequenceEqual(other.Extents)));

    /// <inheritdoc />
    public override int GetHashCode() => Children.Count;
}

/// <summary>Children laid out left to right.</summary>
[ViewNode("row")]
public sealed record Row(IReadOnlyList<Node> Children) : Node
{
    /// <summary>Horizontal spacing between children in logical pixels.</summary>
    public double Gap { get; init; } = 12;

    /// <summary>Optional inner padding in logical pixels.</summary>
    public double Padding { get; init; }

    /// <summary>Optional fixed/flex extents per child.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? Extents { get; init; }

    /// <inheritdoc />
    public bool Equals(Row? other) => other is not null && Children.SequenceEqual(other.Children) && Gap.Equals(other.Gap) && Padding.Equals(other.Padding) && ((Extents is null && other.Extents is null) || (Extents is not null && other.Extents is not null && Extents.SequenceEqual(other.Extents)));

    /// <inheritdoc />
    public override int GetHashCode() => Children.Count;
}

/// <summary>Children arranged in a multi-column grid.</summary>
[ViewNode("grid")]
public sealed record Grid(int Columns, IReadOnlyList<Node> Children, double Gap = 12) : Node
{
    /// <inheritdoc />
    public bool Equals(Grid? other) => other is not null && Columns == other.Columns && Gap.Equals(other.Gap) && Children.SequenceEqual(other.Children);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Columns, Children.Count);
}

/// <summary>Two-pane desktop split view.</summary>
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
    /// <summary>True when the leading sidebar pane can be collapsed on desktop.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SidebarCollapsible { get; init; }

    /// <summary>Optional minimum leading pane width in logical pixels.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinLeadingExtent { get; init; }

    /// <summary>Optional maximum leading pane width in logical pixels.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxLeadingExtent { get; init; }

    /// <summary>Optional client persistence key for dragged split-pane extent.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExtentStorageKey { get; init; }
}

/// <summary>Known surface materiality kinds.</summary>
public static class SurfaceKind
{
    /// <summary>Frosted glass / acrylic surface.</summary>
    public const string Acrylic = "acrylic";

    /// <summary>Elevated card surface.</summary>
    public const string Elevated = "elevated";

    /// <summary>Recessed / sunk well surface.</summary>
    public const string Recessed = "recessed";

    /// <summary>Subtle inset / quiet well surface.</summary>
    public const string Subtle = "subtle";
}

/// <summary>A glassmorphic, elevated, or recessed container surface.</summary>
[ViewNode("surface")]
public sealed record Surface(
    IReadOnlyList<Node> Children,
    [property: JsonPropertyName("surfaceKind")] string Kind = SurfaceKind.Acrylic,
    string? Title = null,
    string? Subtitle = null,
    double Padding = 18) : Node
{
    private readonly UiStyle? _style;

    /// <summary>Optional visual style authored via <see cref="Mix.Style()"/>.</summary>
    [JsonIgnore]
    public UiStyle? Style
    {
        get => _style;
        init => _style = value;
    }

    /// <summary>Wire representation of <see cref="Style"/>; omitted when unset.</summary>
    [JsonPropertyName("style")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? StyleWire
    {
        get => _style?.ToWireJsonElement();
        init => _style = value is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined }
            ? UiStyle.FromWireJsonElement(value)
            : null;
    }

    /// <inheritdoc />
    public bool Equals(Surface? other) => other is not null && Kind == other.Kind && Title == other.Title && Subtitle == other.Subtitle && Padding.Equals(other.Padding) && Equals(_style, other._style) && Children.SequenceEqual(other.Children);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Kind, Title, Children.Count, _style);
}

/// <summary>A hairline section divider with an optional label.</summary>
[ViewNode("divider")]
public sealed record Divider(string? Label = null) : Node;

/// <summary>Fixed empty space between elements.</summary>
[ViewNode("spacer")]
public sealed record Spacer(double Size = 12) : Node;

/// <summary>A list of entries.</summary>

/// <summary>Studio-grade desktop application shell with optional Acrylic sidebar, top toolbar, main body, and right-hand inspector.</summary>
/// <param name="WindowStatus">The status dot the hosting window shows in its title bar: <c>ok</c>, <c>working</c>, <c>error</c>, or empty for none.</param>
/// <param name="WindowStatusLabel">What the status dot says on hover.</param>
/// <param name="ExternalUrl">An address the hosting window's menu offers as "Open in browser"; empty for none.</param>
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
    /// <summary>The accessible name: the given one, or <see cref="Key"/> when none was given.</summary>
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName) ? AutomationName : Key ?? "";
}

/// <summary>Navigation rail / sidebar item with icon, active indicator, and optional count/status badge.</summary>
/// <param name="Subtitle">A second line under the label (a thread's latest message); null draws one line.</param>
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
    // Reads stored views and fixtures written before nav items carried commands: a legacy "emit" reads as a command to ".".
    [JsonConstructor]
    private NavItemNode(string key, string label, string icon, string action, bool selected, string? badge, Command? command, string automationName, Command? legacyEmit, string? subtitle)
        : this(key, label, icon, action, selected, badge, command ?? legacyEmit, automationName ?? "", subtitle)
    {
    }

    [JsonInclude, JsonPropertyName("emit"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
#pragma warning disable CA1822
    private Command? LegacyEmit => null;
#pragma warning restore CA1822

    /// <summary>The accessible name: the given one, or <see cref="Key"/> when none was given.</summary>
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;
}

/// <summary>Overflow-safe horizontal action bar that preserves intrinsic button widths and moves trailing excess actions into an overflow menu.</summary>
/// <param name="Actions">Action nodes in priority order; leading <paramref name="MaxVisible"/> items stay visible when space allows.</param>
/// <param name="MaxVisible">Maximum number of inline actions before spilling trailing items into the overflow menu.</param>
/// <param name="OverflowLabel">Accessible label for the overflow menu trigger.</param>
/// <param name="Gap">Spacing token (<c>"xs"</c>, <c>"sm"</c>, <c>"md"</c>).</param>
/// <param name="Alignment">Horizontal alignment (<c>"start"</c>, <c>"end"</c>, <c>"space-between"</c>).</param>
/// <param name="AutomationName">Accessible label for the action row container.</param>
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
    /// <inheritdoc />
    public bool Equals(ActionRowNode? other) =>
        other is not null
        && MaxVisible == other.MaxVisible
        && OverflowLabel == other.OverflowLabel
        && Gap == other.Gap
        && Alignment == other.Alignment
        && AutomationName == other.AutomationName
        && Actions.SequenceEqual(other.Actions);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(MaxVisible, OverflowLabel, Gap, Alignment, Actions.Count);
}

/// <summary>Compact KPI / telemetry card with tabular-numeral (<c>tnum</c>) metric value and optional delta pill.</summary>
