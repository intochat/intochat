using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Kit;

public static class Ui
{
    public static Panel Panel(string key, string? title = null, string? subtitle = null, string surface = SurfaceKind.Elevated, double padding = 16, params ReadOnlySpan<Node?> children)
        => new(key, Compact(children), title, subtitle, surface, padding);

    public static Panel Panel(string key, Node child, string? title = null, string? subtitle = null, string surface = SurfaceKind.Elevated, double padding = 16)
        => new(key, [child], title, subtitle, surface, padding);

    public static SplitPane SplitPane(Node leading, Node trailing, double ratio = 0.25, double leadingExtent = 280, double gap = 16)
        => new(leading, trailing, ratio, leadingExtent, gap);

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

    public static Divider Divider(string? label = null) => new(label);

    public static TextBox TextBox(
        string key,
        string label,
        TextBoxKind kind = TextBoxKind.Text,
        string? value = null,
        string? placeholder = null,
        Command? onSubmit = null,
        string? helper = null,
        string? error = null,
        bool liveChange = false,
        bool enabled = true)
        => new(key, label, kind, value, placeholder, onSubmit, helper, error, liveChange, enabled);

    public static TextBox TextBox<TSignal>(
        string key,
        string label,
        TSignal onSubmit,
        TextBoxKind kind = TextBoxKind.Text,
        string? value = null,
        string? placeholder = null,
        string? helper = null,
        bool liveChange = false,
        bool enabled = true) where TSignal : Signal
        => new(key, label, kind, value, placeholder, ScreenCommands.Sends(onSubmit), helper, null, liveChange, enabled);

    public static Button Button(
        string key,
        string label,
        Command command,
        ButtonVariant variant = ButtonVariant.Secondary,
        string? icon = null,
        bool small = false,
        bool enabled = true)
        => new(key, label, Command: command, Enabled: enabled, Tone: variant == ButtonVariant.Primary ? ButtonTone.Accent : ButtonTone.Neutral)
        {
            Variant = variant,
            Icon = icon,
            Size = small ? ControlSize.Sm : ControlSize.Md,
        };

    public static Button Button<TSignal>(
        string key,
        string label,
        TSignal signal,
        ButtonVariant variant = ButtonVariant.Secondary,
        string? icon = null,
        bool small = false,
        bool enabled = true) where TSignal : Signal
        => Button(key, label, ScreenCommands.Sends(signal), variant, icon, small, enabled);

    public static Button Button(
        string key,
        string label,
        Intent intent,
        ButtonVariant variant = ButtonVariant.Secondary,
        string? icon = null,
        bool small = false,
        bool enabled = true)
        => new(key, label, Intent: intent, Enabled: enabled, Tone: variant == ButtonVariant.Primary ? ButtonTone.Accent : ButtonTone.Neutral)
        {
            Variant = variant,
            Icon = icon,
            Size = small ? ControlSize.Sm : ControlSize.Md,
        };

    public static IconButton IconButton<TSignal>(string key, string icon, string tooltip, TSignal signal, bool enabled = true)
        where TSignal : Signal
        => new(key, icon, tooltip, Command: ScreenCommands.Sends(signal), Enabled: enabled, AutomationName: tooltip);

    public static Toggle Toggle<TSignal>(string key, string label, bool isOn, TSignal signal, string? help = null, bool enabled = true)
        where TSignal : Signal
        => new(key, label, isOn, ScreenCommands.Sends(signal), help, enabled);

    public static CheckBox CheckBox<TSignal>(string key, string label, bool isOn, TSignal signal, bool enabled = true)
        where TSignal : Signal
        => new(key, label, isOn, ScreenCommands.Sends(signal), enabled);

    public static Select Select<TSignal>(string key, string label, string? selectedId, IReadOnlyList<ComboBoxOption> options, TSignal signal, bool enabled = true)
        where TSignal : Signal
        => new(key, label, selectedId, options, ScreenCommands.Sends(signal), enabled);

    public static Slider Slider<TSignal>(string key, string label, double value, double min, double max, TSignal signal, double step = 1, bool enabled = true)
        where TSignal : Signal
        => new(key, label, value, min, max, ScreenCommands.Sends(signal), step, enabled);

    public static Tabs Tabs<TSignal>(string key, string? selectedId, IReadOnlyList<TabStripItem> items, TSignal signal)
        where TSignal : Signal
        => new(key, selectedId, items, ScreenCommands.Sends(signal));

    public static DataTable DataTable(string title, IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string>> rows, Command? select = null, string? key = null)
        => new(title, columns, rows, select, key);

    public static Badge Badge(string label, string tone = "neutral", string? icon = null) => new(label, tone, icon);

    public static StatusPill StatusPill(StatusKind status, string label, string? icon = null) => status switch
    {
        StatusKind.Done => new(status, label, icon ?? Icons.Check),
        StatusKind.Working => new(status, label, icon ?? Icons.LoaderCircle),
        StatusKind.Error => new(status, label, icon ?? Icons.TriangleAlert),
        StatusKind.NeedsYou => new(status, label, icon ?? Icons.Hand),
        _ => new(status, label, icon),
    };

    public static Heading Heading(string value, int level = 2, string? subtitle = null) => new(value, level, subtitle);

    public static Text Text(string value, string tone = "neutral", bool mono = false, bool tabular = false, double? size = null)
        => new(value) { Tone = tone, Mono = mono, Tabular = tabular, Size = size };

    public static Markdown Markdown(string value) => new(value);

    public static CodeBlock CodeBlock(string code, string language = "text", string? title = null, bool showLineNumbers = true, bool allowCopy = true, double maxHeight = 360)
        => new(code, language, title, showLineNumbers, allowCopy, maxHeight);

    public static ApprovalCard ApprovalCard(string key, string id, string title, string summary, IReadOnlyList<ApprovalRowNode> rows, string status = "pending", Resolve? resolve = null, string? icon = null, string? capabilityLabel = null)
        => new(key, id, title, summary, rows, status, resolve, icon, capabilityLabel);

    public static EmptyState EmptyState(string title, string? body = null, IReadOnlyList<Button>? suggestions = null)
        => new(title, body, suggestions);

    public static MasterDetail MasterDetail(
        string key,
        IReadOnlyList<Node> master,
        IReadOnlyList<Node> detail,
        double masterWidth = 340,
        string? searchKey = null,
        string? searchValue = null,
        string? searchPlaceholder = null,
        Command? onSearch = null)
        => new(key, master, detail, masterWidth, searchKey, searchValue, searchPlaceholder, onSearch);

    public static ListItem ListItem(
        string key,
        string title,
        string? subtitle = null,
        string? icon = null,
        string? brandAsset = null,
        string? accentHex = null,
        string? trailingBadge = null,
        string trailingTone = "neutral",
        bool selected = false,
        Command? onSelect = null)
        => new(key, title, subtitle, icon, brandAsset, accentHex, trailingBadge, trailingTone, selected, onSelect);

    public static ListItem ListItem<TSignal>(
        string key,
        string title,
        TSignal onSelect,
        string? subtitle = null,
        string? icon = null,
        string? brandAsset = null,
        string? accentHex = null,
        string? trailingBadge = null,
        string trailingTone = "neutral",
        bool selected = false) where TSignal : Signal
        => new(key, title, subtitle, icon, brandAsset, accentHex, trailingBadge, trailingTone, selected, ScreenCommands.Sends(onSelect));

    public static SettingRow SettingRow(string key, string title, Node control, string? description = null, string? icon = null)
        => new(key, title, control, description, icon);

    public static InlineSave InlineSave<TSignal>(
        string key,
        string label,
        TSignal onSave,
        string value = "",
        string? placeholder = null,
        bool enabled = true) where TSignal : Signal
        => new(key, label, value, placeholder, ScreenCommands.Sends(onSave), enabled);

    public static Banner Banner(string key, string message, string tone = "info", string? title = null, Button? action = null)
        => new(key, message, tone, title, action);

    public static Lottie Lottie(
        string key,
        string source,
        string? stateMarker = null,
        double width = 48,
        double height = 48,
        bool loop = true,
        bool autoplay = true,
        double speed = 1.0,
        string? fallbackIcon = null,
        string? semanticsLabel = null)
        => new(key, source, stateMarker, width, height, loop, autoplay, speed, fallbackIcon, semanticsLabel);

    public static Viewport Viewport(
        string key,
        string studioId,
        string embedUrl,
        string? documentPath = null,
        bool allowPopOut = true)
        => new(key, studioId, embedUrl, documentPath, allowPopOut);

    public static NavigationView NavigationView(
        string key,
        IReadOnlyList<NavItemNode> items,
        Node content,
        double sidebarWidth = 248,
        string? searchKey = null,
        string? searchValue = null,
        string? searchPlaceholder = "Search...",
        Command? onSearch = null,
        Command? onSelect = null)
        => new(key, items, content, sidebarWidth, searchKey, searchValue, searchPlaceholder, onSearch, onSelect);

    public static DockPanel DockPanel(
        string key,
        Node center,
        Node? top = null,
        Node? bottom = null,
        Node? left = null,
        Node? right = null,
        double gap = 0)
        => new(key, center, top, bottom, left, right, gap);

    public static ModalOverlay ModalOverlay(
        string key,
        string title,
        Node content,
        double width = 520,
        bool secureCaptureGuard = false,
        Command? onClose = null)
        => new(key, title, content, width, secureCaptureGuard, onClose);

    public static Drawer Drawer(
        string key,
        string title,
        Node content,
        double width = 380,
        Command? onClose = null)
        => new(key, title, content, width, onClose);

    public static Popover Popover(
        string key,
        Node anchor,
        Node content,
        bool open = false,
        Command? onDismiss = null)
        => new(key, anchor, content, open, onDismiss);

    public static ScrollViewer ScrollViewer(string key, Node child, double? maxContentWidth = null, double padding = 0)
        => new(key, child, maxContentWidth, padding);

    public static Expander Expander(
        string key,
        string title,
        Node content,
        bool expanded = false,
        string? subtitle = null,
        string? icon = null,
        Command? onToggle = null)
        => new(key, title, content, expanded, subtitle, icon, onToggle);

    public static CommandBar CommandBar(string key, IReadOnlyList<Node> primary, IReadOnlyList<Node>? secondary = null)
        => new(key, primary, secondary);

    public static BreadcrumbBar BreadcrumbBar(string key, IReadOnlyList<BreadcrumbItem> segments, Command? onSelect = null)
        => new(key, segments, onSelect);

    public static StatusBar StatusBar(string key, IReadOnlyList<Node> leading, IReadOnlyList<Node> trailing)
        => new(key, leading, trailing);

    public static BrandIcon BrandIcon(string key, string assetId, double size = 24, bool isAppTile = false)
        => new(key, assetId, size, isAppTile);

    public static KeyCap KeyCap(string label, bool flat = false)
        => new(label, flat);

    public static HyperlinkPill HyperlinkPill(
        string key,
        string label,
        string? appIcon,
        string? brandAsset,
        Intent? intent = null,
        Command? command = null)
        => new(key, label, appIcon, brandAsset, intent, command);

    public static TaskProgressCard TaskProgressCard(
        string key,
        string title,
        IReadOnlyList<TaskProgressStep> steps,
        bool collapsible = true)
        => new(key, title, steps, collapsible);

    public static ChartCard ChartCard(
        string key,
        string title,
        string kind,
        IReadOnlyList<ChartSeries> series,
        Button? action = null)
        => new(key, title, kind, series, action);

    public static MarkdrawCard MarkdrawCard(
        string key,
        string diagramId,
        long revision,
        string svgMarkup,
        Button? openAction = null)
        => new(key, diagramId, revision, svgMarkup, openAction);

    public static VoiceClipCard VoiceClipCard(
        string key,
        string clipId,
        string durationLabel,
        string? transcriptExcerpt = null,
        Command? onPlay = null)
        => new(key, clipId, durationLabel, transcriptExcerpt, onPlay);

    public static ColoredTabStrip ColoredTabStrip(
        string key,
        IReadOnlyList<ColoredTab> tabs,
        Command onSelect,
        Command? onRename = null)
        => new(key, tabs, onSelect, onRename);

    public static MediaGrid MediaGrid(string key, IReadOnlyList<MediaGridItem> items, int columns = 3)
        => new(key, items, columns);

    public static CallDock CallDock(string key, IReadOnlyList<CallDockAction> actions)
        => new(key, actions);

    public static GraphCanvas GraphCanvas(
        string key,
        string queryText,
        IReadOnlyList<GraphNodeItem> nodes,
        IReadOnlyList<GraphEdgeItem> edges)
        => new(key, queryText, nodes, edges);

    public static FilterChipBar FilterChipBar(
        string key,
        IReadOnlyList<FilterChipItem> chips,
        Command onToggle,
        Command? onClearAll = null)
        => new(key, chips, onToggle, onClearAll);

    public static TreeView TreeView(
        string key,
        IReadOnlyList<TreeItemNode> items,
        string? selectedId = null,
        Command? onSelect = null)
        => new(key, items, selectedId, onSelect);

    public static PropertyGrid PropertyGrid(string key, IReadOnlyList<PropertyGridRow> entries, string? title = null)
        => new(key, entries, title);

    public static MetricCard MetricCard(
        string key,
        string label,
        string value,
        string? delta = null,
        string deltaTone = "neutral",
        string? icon = null)
        => new(key, label, value, delta, deltaTone, icon);

    private static Node[] Compact(ReadOnlySpan<Node?> items)
    {
        var result = new List<Node>(items.Length);
        foreach (var item in items)
        {
            if (item is not null) { result.Add(item); }
        }
        return [.. result];
    }
}
