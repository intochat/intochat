using DigitalBrain.UI;
using IntoChat.OS.UI.Dispatch;

namespace IntoChat.OS.UI;

public static partial class Kit
{
    // ── Layout ───────────────────────────────────────────────────────────────

    /// <summary>Vertical stack (<see cref="Column"/>). Supports both <c>VStack(a, b)</c> and <c>VStack(gap: Space.Sm)[ a, b ]</c>.</summary>
    public static StackBuilder VStack(double gap, params Node?[] children)
        => new(vertical: true, gap: gap, padding: 0, children: children);

    /// <summary>Vertical stack (<see cref="Column"/>) with default 12px gap.</summary>
    public static StackBuilder VStack(params Node?[] children)
        => new(vertical: true, gap: Space.Md, padding: 0, children: children);

    /// <summary>Horizontal stack (<see cref="Row"/>). Supports both <c>HStack(a, b)</c> and <c>HStack(gap: Space.Sm)[ a, b ]</c>.</summary>
    public static StackBuilder HStack(double gap, params Node?[] children)
        => new(vertical: false, gap: gap, padding: 0, children: children);

    /// <summary>Horizontal stack (<see cref="Row"/>) with default 12px gap.</summary>
    public static StackBuilder HStack(params Node?[] children)
        => new(vertical: false, gap: Space.Md, padding: 0, children: children);

    /// <summary>Multi-column grid (<see cref="DigitalBrain.UI.Grid"/>).</summary>
    public static GridBuilder Grid(int columns, double gap = Space.Md, params Node?[] children)
        => new(columns, gap, children);

    /// <summary>Two-pane desktop split view (<see cref="DigitalBrain.UI.SplitPane"/>).</summary>
    public static SplitPane Split(Node leading, Node trailing, double leadingExtent = 280, double gap = Space.Lg)
    {
        ArgumentNullException.ThrowIfNull(leading);
        ArgumentNullException.ThrowIfNull(trailing);
        return new SplitPane(leading, trailing, leadingExtent, gap);
    }

    /// <summary>Enhanced two-pane split view (<see cref="DigitalBrain.UI.SplitPane"/>) with optional collapsible sidebar, drag bounds, and persisted extent key.</summary>
    [DesignComponent(
        "Layout/SplitPane",
        flutterSymbol: "UiSplitPane",
        csharpSnippet: """SplitPane(leading, trailing, leadingExtent: 280, sidebarCollapsible: true, minLeadingExtent: 220, maxLeadingExtent: 420)""",
        flutterTemplate: """UiSplitPane(leading: leading, trailing: trailing, leadingExtent: {LeadingExtent}, sidebarCollapsible: {SidebarCollapsible})""",
        CatalogKind = "splitPane")]
    public static SplitPane SplitPane(
        Node leading,
        Node trailing,
        double leadingExtent = 280,
        double gap = Space.Lg,
        bool? trailingDrawer = null,
        double? collapseBreakpoint = null,
        double? trailingFraction = null,
        bool? sidebarCollapsible = null,
        double? minLeadingExtent = null,
        double? maxLeadingExtent = null,
        string? extentStorageKey = null)
    {
        ArgumentNullException.ThrowIfNull(leading);
        ArgumentNullException.ThrowIfNull(trailing);
        return new SplitPane(leading, trailing, leadingExtent, gap, trailingDrawer, collapseBreakpoint, trailingFraction)
        {
            SidebarCollapsible = sidebarCollapsible,
            MinLeadingExtent = minLeadingExtent,
            MaxLeadingExtent = maxLeadingExtent,
            ExtentStorageKey = extentStorageKey,
        };
    }

    /// <summary>Responsive two-pane split view (<see cref="DigitalBrain.UI.SplitPane"/>) collapsing cleanly on narrow viewports in the renderer.</summary>
    public static SplitPane ResponsiveSplit(Node leading, Node trailing, double leadingExtent = 260, double gap = Space.Lg)
        => Split(leading, trailing, leadingExtent, gap);

    /// <summary>Elevated card container (<see cref="DigitalBrain.UI.Card"/>). Supports <c>Card("Title", "Subtitle")[ ... ]</c>.</summary>
    [DesignComponent(
        "Card",
        flutterSymbol: "UiMixSurface",
        csharpSnippet: """Card("{Title}", "{Subtitle}")[ Heading("{Title}"), Text("{Body}") ]""",
        flutterTemplate: """UiMixSurface(child: child)""",
        CatalogKind = "card")]
    [DesignComponent(
        "Surface/CardShell",
        flutterSymbol: "UiMixSurface",
        csharpSnippet: """Card("{Title}", "{Subtitle}")[ {Header}, {Body}, {Footer} ]""",
        flutterTemplate: """UiMixSurface(variant: UiMixSurfaceVariant.card, child: child)""")]
    public static CardBuilder Card(string title, string subtitle = "", params Node?[] children)
        => new(title, subtitle, children);

    /// <summary>Materiality surface container (<see cref="DigitalBrain.UI.Surface"/>).</summary>
    [DesignComponent(
        "Overlay/Popover",
        flutterSymbol: "UiPopover",
        csharpSnippet: """Surface(SurfaceKind.Elevated, title, subtitle)[ body ]""",
        flutterTemplate: """UiPopover(trigger: trigger, popoverBuilder: (_) => {Body})""",
        CatalogKind = "surface")]
    public static SurfaceBuilder Surface(
        string kind = SurfaceKind.Elevated,
        string? title = null,
        string? subtitle = null,
        double padding = 18,
        params Node?[] children)
        => new(kind, title, subtitle, padding, children);

    /// <summary>Modal sheet frame container (<see cref="DigitalBrain.UI.Surface"/> with <c>kind: "sheet"</c>).</summary>
    [DesignComponent(
        "Surface/SheetFrame",
        flutterSymbol: "UiSheet",
        csharpSnippet: """Sheet(title, subtitle)[ body ]""",
        flutterTemplate: """UiSheet(title: title, child: {Body}, footer: {Footer})""",
        CatalogKind = "surface")]
    public static SurfaceBuilder Sheet(
        string title,
        string? subtitle = null,
        double padding = 20,
        params Node?[] children)
        => new("sheet", title, subtitle, padding, children);

    /// <summary>Standard window/section header bar pairing a display heading with trailing action controls.</summary>
    public static Row HeaderBar(string title, string? subtitle = null, params Node?[] actions)
    {
        var trailing = StackBuilder.FilterNulls(actions);
        if (trailing.Count == 0)
        {
            return new Row([new Heading(title, 2, subtitle)]) { Gap = Space.Md };
        }

        return new Row([new Heading(title, 2, subtitle), new Spacer(0), .. trailing]) { Gap = Space.Sm };
    }

    /// <summary>Flexible horizontal/vertical spacer (<c>size: 0</c>) that expands to push trailing items to the far edge.</summary>
    public static Spacer FlexSpacer()
        => new(0);

    /// <summary>Left-aligned uppercase eyebrow section header (<c>level: 6</c>) that never clips inside narrow sidebars.</summary>
    public static Heading SectionHeader(string title, string? subtitle = null)
        => new(title, 6, subtitle);

    /// <summary>Compact WinUI-style command toolbar strip (<c>Surface("toolbar")</c>).</summary>
    [DesignComponent(
        "Overlay/Menu",
        flutterSymbol: "UiMenu",
        csharpSnippet: """Toolbar(items)""",
        flutterTemplate: """UiMenu(node: menuNode, action: resolveAction)""")]
    public static Surface Toolbar(params Node?[] items)
        => new(StackBuilder.FilterNulls(items), "toolbar", Padding: 8);

    /// <summary>Overflow-safe horizontal action row (<see cref="ActionRowNode"/>) preserving intrinsic button label widths and spilling trailing actions into an overflow menu.</summary>
    [DesignComponent(
        "Actions/OverflowSafeActionRow",
        flutterSymbol: "UiOverflowSafeActionRow",
        csharpSnippet: """OverflowSafeActionRow([PrimaryButton("Install"), Button("Inspect"), DangerButton("Uninstall")], maxVisible: 2)""",
        flutterTemplate: """UiOverflowSafeActionRow(actions: actions, maxVisible: {MaxVisible}, overflowLabel: "{OverflowLabel}")""",
        CatalogKind = "actionRow")]
    public static ActionRowNode OverflowSafeActionRow(
        IReadOnlyList<Node> actions,
        int maxVisible = 3,
        string overflowLabel = "More",
        string gap = "sm",
        string alignment = "start",
        string automationName = "")
        => new(actions ?? [], maxVisible, overflowLabel ?? "More", gap ?? "sm", alignment ?? "start", automationName ?? "");

    /// <summary>Responsive section/detail toolbar pairing a heading/subtitle with an overflow-safe action row.</summary>
    [DesignComponent(
        "Navigation/AdaptiveToolbar",
        flutterSymbol: "UiAdaptiveToolbar",
        csharpSnippet: """AdaptiveToolbar("Skills", subtitle: "Installed capabilities", actions: [PrimaryButton("Install"), Button("Inspect")])""",
        flutterTemplate: """UiAdaptiveToolbar(title: "{Title}", subtitle: "{Subtitle}", actions: actions)""")]
    public static Surface AdaptiveToolbar(
        string title,
        string? subtitle = null,
        IReadOnlyList<Node>? actions = null,
        int maxVisibleActions = 3,
        string overflowLabel = "More",
        string automationName = "")
    {
        var items = new List<Node>();
        if (!string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(subtitle))
        {
            items.Add(new Heading(title ?? string.Empty, 4, subtitle));
        }

        if (actions is { Count: > 0 })
        {
            if (items.Count > 0)
            {
                items.Add(new Spacer(0));
            }
            items.Add(OverflowSafeActionRow(actions, maxVisibleActions, overflowLabel, alignment: "end", automationName: automationName));
        }

        return new Surface(
            items.Count > 1 ? [new Row(items) { Gap = Space.Sm }] : items,
            SurfaceKind.Subtle,
            Padding: 10);
    }

    /// <summary>WinUI-style navigation breadcrumb bar separating items with chevron dividers (<c>Surface("breadcrumb")</c>).</summary>
    public static Surface Breadcrumb(params Node?[] segments)
        => new(StackBuilder.FilterNulls(segments), "breadcrumb", Padding: 0);

    /// <summary>An image from a URL or a <c>data:image/*;base64,...</c> URL (<see cref="DigitalBrain.UI.Image"/>); zoom and rotation stay in the client.</summary>
    public static Image Image(string url, string caption = "", double height = 320, ImageFit fit = ImageFit.Contain)
        => new(url ?? string.Empty, caption ?? string.Empty, height, fit);

    /// <summary>Read-only JSON drawn as a tree (<see cref="DigitalBrain.UI.JsonTree"/>); expanding and filtering stay in the client.</summary>
    public static JsonTree JsonTree(string title, string json)
        => new(title ?? string.Empty, json ?? string.Empty);

    /// <summary>Recessed monospace code viewer with line numbers and one-click copy (<c>Surface("code:...")</c>).</summary>
    public static Surface CodeBlock(string title, string code, string language = "csharp", double maxHeight = 360)
        => new([], $"code:{language}", title, code, maxHeight);

    /// <summary>Structured code and Gherkin feature viewer (<see cref="CodeBlockNode"/>) rendered with tabular Inter typography, line numbers, and copy support.</summary>
    [DesignComponent(
        "Display/CodeFeatureBlock",
        flutterSymbol: "UiCodeFeatureBlock",
        csharpSnippet: """CodeFeatureBlock("skill.feature", gherkinSource, language: "gherkin")""",
        flutterTemplate: """UiCodeFeatureBlock(title: "{Title}", code: code, language: "{Language}", showLineNumbers: {ShowLineNumbers}, allowCopy: {AllowCopy})""",
        CatalogKind = "codeBlock")]
    public static CodeBlockNode CodeFeatureBlock(
        string? title,
        string code,
        string language = "gherkin",
        bool showLineNumbers = true,
        bool allowCopy = true,
        double maxHeight = 360,
        string automationName = "")
        => new(code ?? string.Empty, language ?? "text", title, showLineNumbers, allowCopy, maxHeight, automationName ?? "");

    /// <summary>Bounded scrollable container (<c>Surface("scroll")</c>).</summary>
    public static Surface ScrollBox(Node child, double maxHeight = 360)
    {
        ArgumentNullException.ThrowIfNull(child);
        return new Surface([child], "scroll", Padding: maxHeight);
    }

    /// <summary>Live App Studio device/viewport frame (<c>Surface("studio-frame:...")</c>) for previewing mounted apps or units.</summary>
    public static Surface StudioFrame(string title, string? subtitle, double? viewportWidth, params Node?[] children)
    {
        var kind = viewportWidth is > 0
            ? $"studio-frame:{viewportWidth.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
            : "studio-frame";
        return new Surface(StackBuilder.FilterNulls(children), kind, title, subtitle, 16);
    }

    /// <summary>Fixed spacer (<see cref="DigitalBrain.UI.Spacer"/>).</summary>
    public static Spacer Spacer(double size = Space.Md)
        => new(size);

    /// <summary>Hairline section divider (<see cref="DigitalBrain.UI.Divider"/>).</summary>
    public static Divider Divider(string? label = null)
        => new(label);

}
