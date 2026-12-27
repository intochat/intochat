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
