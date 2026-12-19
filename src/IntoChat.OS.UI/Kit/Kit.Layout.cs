using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public static partial class Kit
{
    public static StackBuilder VStack(double gap, params Node?[] children)
        => new(true, gap, 0, children);

    public static StackBuilder VStack(params Node?[] children)
        => new(true, Space.Md, 0, children);

    public static StackBuilder HStack(double gap, params Node?[] children)
        => new(false, gap, 0, children);

    public static StackBuilder HStack(params Node?[] children)
        => new(false, Space.Md, 0, children);

    public static GridBuilder Grid(int columns, double gap = Space.Md, params Node?[] children)
        => new(columns, gap, children);

    public static SplitPane Split(Node leading, Node trailing, double leadingExtent = 280, double gap = Space.Lg)
    {
        ArgumentNullException.ThrowIfNull(leading);
        ArgumentNullException.ThrowIfNull(trailing);
        return new SplitPane(leading, trailing, leadingExtent, gap);
    }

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

    public static SplitPane ResponsiveSplit(Node leading, Node trailing, double leadingExtent = 260, double gap = Space.Lg)
        => Split(leading, trailing, leadingExtent, gap);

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

    public static Row HeaderBar(string title, string? subtitle = null, params Node?[] actions)
    {
        var trailing = StackBuilder.FilterNulls(actions);
        return trailing.Count == 0
            ? new Row([new Heading(title, 2, subtitle)]) { Gap = Space.Md }
            : new Row([new Heading(title, 2, subtitle), new Spacer(0), .. trailing]) { Gap = Space.Sm };
    }

    public static Spacer FlexSpacer() => new(0);

    public static Heading SectionHeader(string title, string? subtitle = null) => new(title, 6, subtitle);

    [DesignComponent(
        "Overlay/Menu",
        flutterSymbol: "UiMenu",
        csharpSnippet: """Toolbar(items)""",
        flutterTemplate: """UiMenu(node: menuNode, action: resolveAction)""")]
    public static Surface Toolbar(params Node?[] items)
        => new(StackBuilder.FilterNulls(items), "toolbar", Padding: 8);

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
            if (items.Count > 0) { items.Add(new Spacer(0)); }
            items.Add(OverflowSafeActionRow(actions, maxVisibleActions, overflowLabel, alignment: "end", automationName: automationName));
        }
        return new Surface(items.Count > 1 ? [new Row(items) { Gap = Space.Sm }] : items, SurfaceKind.Subtle, Padding: 10);
    }

    public static Surface Breadcrumb(params Node?[] segments)
        => new(StackBuilder.FilterNulls(segments), "breadcrumb", Padding: 0);

    public static Image Image(string url, string caption = "", double height = 320, ImageFit fit = ImageFit.Contain)
        => new(url ?? string.Empty, caption ?? string.Empty, height, fit);

    public static JsonTree JsonTree(string title, string json)
        => new(title ?? string.Empty, json ?? string.Empty);

    public static Surface CodeBlock(string title, string code, string language = "csharp", double maxHeight = 360)
        => new([], $"code:{language}", title, code, maxHeight);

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

    public static Surface ScrollBox(Node child, double maxHeight = 360)
    {
        ArgumentNullException.ThrowIfNull(child);
        return new Surface([child], "scroll", Padding: maxHeight);
    }

    public static Surface StudioFrame(string title, string? subtitle, double? viewportWidth, params Node?[] children)
    {
        var kind = viewportWidth is > 0
            ? $"studio-frame:{viewportWidth.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
            : "studio-frame";
        return new Surface(StackBuilder.FilterNulls(children), kind, title, subtitle, 16);
    }

    public static Spacer Spacer(double size = Space.Md) => new(size);

    public static Divider Divider(string? label = null) => new(label);
}
