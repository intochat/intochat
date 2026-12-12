using System.Linq.Expressions;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.UI.Dispatch;

namespace IntoChat.OS.UI;

/// <summary>
/// Canonical 4px spacing scale tokens from <c>DESIGN.md</c> §4.1.
/// </summary>
// The DESIGN.md spacing scale: 2-6 inside controls, 8-12 between related items, 14-18 inside cards and rows, 24-28 between
// blocks, 32-56 page margins.
public static class Space
{
    public const double Xxs = 2;
    public const double Xs = 4;
    public const double S6 = 6;
    public const double Sm = 8;
    public const double S10 = 10;
    public const double Md = 12;
    public const double S14 = 14;
    public const double Lg = 16;
    public const double S18 = 18;
    public const double S20 = 20;
    public const double Xl = 24;
    public const double S28 = 28;
    public const double Xxl = 32;
    public const double Xxxl = 48;
}

/// <summary>
/// Semantic status vocabulary from <c>DESIGN.md</c> §2.5 ("Status Is Never Colour Alone").
/// </summary>
public enum StatusKind
{
    Done,
    Working,
    Error,
    Idle,
    NeedsYou,
}

/// <summary>
/// Common Lucide icon slugs used across IntoChat OS surfaces.
/// </summary>
public static class Icons
{
    public const string Check = "check";
    public const string LoaderCircle = "loader-circle";
    public const string TriangleAlert = "triangle-alert";
    public const string Hand = "hand";
    public const string Plus = "plus";
    public const string Search = "search";
    public const string Sliders = "sliders-horizontal";
    public const string Sparkles = "sparkles";
    public const string Landmark = "landmark";
    public const string PanelLeft = "panel-left";
    public const string RefreshCw = "refresh-cw";
    public const string Trash2 = "trash-2";
    public const string KeyRound = "key-round";
    public const string Folder = "folder";
    public const string Play = "play";
    public const string FileText = "file-text";
    public const string MessageSquare = "message-square";
    public const string LayoutGrid = "layout-grid";
}

/// <summary>
/// Base fluent builder node in <see cref="Kit"/> that converts implicitly to a wire-compatible <see cref="DigitalBrain.UI.Node"/>.
/// </summary>
public abstract class KitNode
{
    /// <summary>Materializes this fluent builder into an immutable <see cref="DigitalBrain.UI.Node"/>.</summary>
    public abstract Node ToNode();

    /// <summary>Implicitly converts any <see cref="KitNode"/> builder into a <see cref="DigitalBrain.UI.Node"/>.</summary>
    public static implicit operator Node(KitNode builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ToNode();
    }
}

/// <summary>
/// Fluent C# Reactor static UI DSL (<c>using static IntoChat.OS.UI.Kit;</c>) emitting 100% wire-compatible
/// <see cref="DigitalBrain.UI.Node"/> trees aligned with <c>DESIGN.md</c>.
/// </summary>
public static class Kit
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

    /// <summary>Two-pane desktop split view (<see cref="SplitPane"/>).</summary>
    public static SplitPane Split(Node leading, Node trailing, double leadingExtent = 280, double gap = Space.Lg)
    {
        ArgumentNullException.ThrowIfNull(leading);
        ArgumentNullException.ThrowIfNull(trailing);
        return new SplitPane(leading, trailing, leadingExtent, gap);
    }

    /// <summary>Responsive two-pane split view (<see cref="SplitPane"/>) collapsing cleanly on narrow viewports in the renderer.</summary>
    public static SplitPane ResponsiveSplit(Node leading, Node trailing, double leadingExtent = 260, double gap = Space.Lg)
        => Split(leading, trailing, leadingExtent, gap);

    /// <summary>Elevated card container (<see cref="DigitalBrain.UI.Card"/>). Supports <c>Card("Title", "Subtitle")[ ... ]</c>.</summary>
    public static CardBuilder Card(string title, string subtitle = "", params Node?[] children)
        => new(title, subtitle, children);

    /// <summary>Materiality surface container (<see cref="DigitalBrain.UI.Surface"/>).</summary>
    public static SurfaceBuilder Surface(
        string kind = SurfaceKind.Elevated,
        string? title = null,
        string? subtitle = null,
        double padding = 18,
        params Node?[] children)
        => new(kind, title, subtitle, padding, children);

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
    public static Surface Toolbar(params Node?[] items)
        => new(StackBuilder.FilterNulls(items), "toolbar", Padding: 8);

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

    // ── Content & Status (DESIGN.md §2.5) ────────────────────────────────────

    /// <summary>Body text (<see cref="DigitalBrain.UI.Text"/>).</summary>
    public static TextBuilder Text(string value)
        => new(value);

    /// <summary>Muted secondary text (<c>tone: "muted"</c>).</summary>
    public static TextBuilder MutedText(string value)
        => new(value, "muted");

    /// <summary>Markdown text (<see cref="DigitalBrain.UI.Markdown"/>): headings, lists, emphasis, links and code drawn by the client.</summary>
    public static Markdown Markdown(string value) => new(value ?? string.Empty);

    /// <summary>Display heading (<see cref="DigitalBrain.UI.Heading"/>).</summary>
    public static Heading Heading(string value, int level = 2, string? subtitle = null)
        => new(value, level, subtitle);

    /// <summary>
    /// Accessible semantic status pill (<c>DESIGN.md</c> §2.5: "Status Is Never Colour Alone")
    /// pairing every <see cref="StatusKind"/> with its canonical tone and Lucide icon prefix.
    /// </summary>
    public static TagPill StatusPill(StatusKind status, string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        var (tone, icon) = StatusLook(status);
        return new TagPill(label, tone, icon);
    }

    private static (string Tone, string? Icon) StatusLook(StatusKind status) => status switch
    {
        StatusKind.Done => ("done", Icons.Check),
        StatusKind.Working => ("working", Icons.LoaderCircle),
        StatusKind.Error => ("error", Icons.TriangleAlert),
        StatusKind.NeedsYou => ("accent", Icons.Hand),
        _ => ("neutral", null),
    };

    /// <summary>Alias for <see cref="StatusPill(StatusKind, string)"/> aligned with the UI Kit component catalogue.</summary>
    public static TagPill StatusChip(StatusKind status, string label)
        => StatusPill(status, label);

    /// <summary>Tactile (26px) or flat (20px) keyboard shortcut keycap (<c>FigCraft</c> <c>Display/KeyCap</c>, <c>DESIGN.md</c> §11.10).</summary>
    public static KeyCap KeyCap(string keys, bool flat = false)
        => new(keys ?? string.Empty, flat);

    /// <summary>Tabular-numeral (<c>tnum</c>) KPI stat card (<see cref="StatCardNode"/>).</summary>
    public static StatCardNode Metric(
        string label,
        string value,
        string? delta = null,
        BadgeTone tone = BadgeTone.Neutral,
        string? icon = null,
        string? key = null,
        string automationName = "")
        => new(key ?? ButtonBuilder.SlugifyKey("metric", label), label, value, delta, tone, icon, automationName);

    /// <summary>Creates a tabular-numeral (<c>tnum</c>) KPI stat card (forwards to <see cref="DigitalBrain.UI.Ui.StatCard"/>).</summary>
    public static StatCardNode StatCard(
        string key,
        string label,
        string value,
        string? delta = null,
        BadgeTone tone = BadgeTone.Neutral,
        string? icon = null,
        string automationName = "")
        => Ui.StatCard(key, label, value, delta, tone, icon, automationName);

    /// <summary>Creates a studio-grade desktop app shell layout (forwards to <see cref="DigitalBrain.UI.Ui.AppShell"/>).</summary>
    public static AppShellNode AppShell(
        string key,
        Node? sidebar,
        Node body,
        Node? toolbar = null,
        Node? inspector = null,
        string automationName = "",
        string transition = "",
        bool edgeToEdge = false,
        string windowStatus = "",
        string windowStatusLabel = "",
        string externalUrl = "",
        bool sidebarResizable = true,
        bool paneToggles = true)
        => Ui.AppShell(key, sidebar, body, toolbar, inspector, automationName, transition, edgeToEdge, windowStatus, windowStatusLabel, externalUrl, sidebarResizable, paneToggles);

    /// <summary>Creates a canonical WinUI 3 <c>ListDetailsView</c> master-detail window template.</summary>
    public static MasterDetailNode MasterDetail(
        string key,
        string title,
        Node master,
        Node detail,
        string? subtitle = null,
        Node? headerActions = null,
        Node? banner = null,
        double masterWidth = 340,
        string automationName = "")
        => Ui.MasterDetail(key, title, master, detail, subtitle, headerActions, banner, masterWidth, automationName);

    /// <summary>Creates a canonical studio/IDE workbench page with deterministic <c>Expanded</c> stage geometry.</summary>
    public static WorkbenchPageNode WorkbenchPage(
        string key,
        string title,
        Node stage,
        string? subtitle = null,
        Node? headerActions = null,
        Node? toolbar = null,
        Node? banner = null,
        bool padStage = true,
        string automationName = "")
        => Ui.WorkbenchPage(key, title, stage, subtitle, headerActions, toolbar, banner, padStage, automationName);

    /// <summary>Builds the <see cref="Command"/> that sends typed <see cref="UiNavigateTo"/> arrival arguments to <paramref name="target"/>.</summary>
    public static Command NavigateToCommand<TArgs>(
        TArgs args,
        string? fromNeuron = null,
        string transition = ViewTransition.FadeThrough,
        string? correlationId = null,
        string target = ".")
    {
        var argsJson = args is null
            ? null
            : DigitalBrain.Invocation.RuntimeProtocol.SerializeToElement(args, typeof(TArgs)).GetRawText();
        var command = DigitalBrain.ScreenCommands.Sends(new UiNavigateTo(argsJson, fromNeuron, transition, correlationId));
        return string.IsNullOrWhiteSpace(target) ? command : command with { Target = target };
    }

    /// <summary>Builds the <see cref="Command"/> that sends a <see cref="UiNavigateFrom"/> departure check to <paramref name="target"/>.</summary>
    public static Command NavigateFromCommand(
        string? toNeuron = null,
        string? route = null,
        bool force = false,
        string target = ".")
    {
        var command = DigitalBrain.ScreenCommands.Sends(new UiNavigateFrom(toNeuron, route, force));
        return string.IsNullOrWhiteSpace(target) ? command : command with { Target = target };
    }

    /// <summary>Creates a sidebar navigation item (forwards to <see cref="DigitalBrain.UI.Ui.NavItem"/>).</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static NavItemNode NavItem(
        string key,
        string label,
        string icon,
        string action,
        bool selected = false,
        string? badge = null,
        Command? command = null,
        string automationName = "",
        string? subtitle = null)
        => Ui.NavItem(key, label, icon, action, selected, badge, command, string.IsNullOrWhiteSpace(automationName) ? label : automationName, subtitle);

    /// <summary>A settings or app page: the page anatomy every Settings and app page uses.</summary>
    public static SettingsPageNode SettingsPage(string key, string title, IReadOnlyList<Node> sections, string? line = null,
        string? backLabel = null, Command? back = null, Node? meta = null, Node? trailing = null, bool danger = false)
        => Ui.SettingsPage(key, title, sections, line, backLabel, back, meta, trailing, danger);

    /// <summary>A group label over a hairline panel of rows.</summary>
    public static SettingsSectionNode SettingsSection(string key, string label, IReadOnlyList<Node> children, Node? trailing = null,
        string? description = null, bool flat = false)
        => Ui.SettingsSection(key, label, children, trailing, description, flat);

    /// <summary>One setting: label and help at the left, the control at the right.</summary>
    public static SettingRowNode SettingRow(string key, string label, string? help = null, Node? control = null, Node? below = null,
        string? icon = null, string? tag = null)
        => Ui.SettingRow(key, label, help, control, below, icon, tag);

    /// <summary>One thread in a chat sidebar.</summary>
    public static ThreadRowNode ThreadRow(string key, string title, string icon, Command? command = null, string? preview = null,
        bool active = false, int unread = 0, bool working = false, bool pinned = false)
        => Ui.ThreadRow(key, title, icon, command, preview, active, unread, working, pinned);

    /// <summary>A status as an icon and a word (a <see cref="Badge"/> drawn as a word), never a coloured dot; the tone picks the icon.</summary>
    public static Badge StatusWord(StatusKind kind, string label) => new(label, StatusLook(kind).Tone) { Word = true };

    /// <summary>The command that brings <paramref name="signal"/> to the <c>[On]</c> reaction of the view's own neuron ("."), for a node that takes a <see cref="Command"/>.</summary>
    public static Command Sends<TSignal>(TSignal signal) where TSignal : DigitalBrain.Signal => DigitalBrain.ScreenCommands.Sends(signal);

    /// <summary>Creates an installed-app launcher tile (forwards to <see cref="DigitalBrain.UI.Ui.AppTile"/>).</summary>
    public static AppTileNode AppTile(
        string key,
        string appId,
        string title,
        string? icon = null,
        string? category = null,
        AppLaunch launch = AppLaunch.Windowed,
        int? dock = null,
        string appKind = "compiled",
        string? description = null,
        Command? command = null,
        string automationName = "")
        => Ui.AppTile(key, appId, title, icon, category, launch, dock, appKind, description, command, automationName);

    /// <summary>Creates a declarative WASM / Web studio browser surface (forwards to <see cref="DigitalBrain.UI.Ui.WebBrowser"/>).</summary>
    public static WebBrowser WebBrowser(
        string url,
        string? title = null,
        string key = "web-browser",
        double height = 520,
        string executionMode = "wasm-ui",
        string automationName = "",
        string chrome = "full",
        bool embedBlocked = false)
        => Ui.WebBrowser(url, title, key, height, executionMode, automationName, chrome, embedBlocked);

    /// <summary>Honest empty-state prompt (<see cref="EmptyStateNode"/>) with optional suggestion buttons.</summary>
    public static EmptyStateNode Empty(string title, string? body = null, params Button[] suggestions)
        => new(title, body, suggestions.Length == 0 ? null : suggestions);

    /// <summary>Inline status or warning banner (<see cref="InfoBar"/>); a closable one names its <paramref name="key"/> and <paramref name="close"/> command.</summary>
    public static InfoBar Banner(string title, string message, string tone = "neutral", Button? action = null, Command? close = null, string key = "")
        => new(title, message, tone, action, close, key);

    // ── Interactive Controls ─────────────────────────────────────────────────

    /// <summary>The single primary CTA button of a surface (typed <see cref="Mix.Style()"/> accent CTA).</summary>
    public static ButtonBuilder PrimaryButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Primary, tone: ButtonTone.Accent, icon: icon);

    /// <summary>Standard secondary button (typed semantic secondary action).</summary>
    public static ButtonBuilder Button(string label, string? icon = null)
        => new(label, ButtonMixPreset.Secondary, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>Soft accent-tinted button (<see cref="ButtonVariant.Soft"/>).</summary>
    public static ButtonBuilder SoftButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Soft, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>Quiet borderless ghost button (<see cref="ButtonVariant.Ghost"/>).</summary>
    public static ButtonBuilder GhostButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Ghost, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>Framed destructive action button (<see cref="ButtonVariant.DangerSecondary"/>).</summary>
    public static ButtonBuilder DangerButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Danger, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>Solid high-emphasis destructive action button (<see cref="ButtonVariant.DangerPrimary"/>).</summary>
    public static ButtonBuilder DangerPrimaryButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.DangerPrimary, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>Inline text link button (<see cref="ButtonVariant.Link"/>).</summary>
    public static ButtonBuilder LinkButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Link, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>An icon-only button; <paramref name="tooltip"/> says what it does (name it: <c>IconButton(icon, tooltip: "...")</c>).</summary>
    public static IconButtonBuilder IconButton(string icon, string tooltip) => new(icon, tooltip);

    /// <summary>Single-line editable text field (<see cref="FieldKind.Text"/>).</summary>
    public static FieldBuilder TextField(string label, string? placeholder = null)
        => new(label, FieldKind.Text, placeholder);

    /// <summary>Multiline text editor field (<see cref="FieldKind.Multiline"/>).</summary>
    public static FieldBuilder MultilineField(string label, string? placeholder = null)
        => new(label, FieldKind.Multiline, placeholder);

    /// <summary>Numeric input field (<see cref="FieldKind.Number"/>).</summary>
    public static FieldBuilder NumberField(string label, string? placeholder = null)
        => new(label, FieldKind.Number, placeholder);

    /// <summary>Search input box (<see cref="FieldKind.Search"/>).</summary>
    public static FieldBuilder SearchField(string placeholder = "Search…", string label = "Search")
        => new(label, FieldKind.Search, placeholder);

    /// <summary>Masked secret/API-key field (<see cref="FieldKind.Secret"/>), never echoed back.</summary>
    public static FieldBuilder SecretField(string label, string? placeholder = null)
        => new(label, FieldKind.Secret, placeholder);

    /// <summary>Single-field inline edit-and-save input (<c>FigCraft</c> <c>Control/InlineSave</c>, <c>DESIGN.md</c> §11.4).</summary>
    public static FieldBuilder InlineSaveField(string label, string? placeholder = null, string state = "dirty", string saveLabel = "Save")
        => new FieldBuilder(label, FieldKind.Text, placeholder).InlineSave(state, saveLabel);

    // ── Rich Cards & Conversation ────────────────────────────────────────────

    /// <summary>Pre-filled inline approval card (<see cref="ApprovalCardNode"/>).</summary>
    public static ApprovalCardNode ApprovalCard(
        string key,
        string id,
        string title,
        string summary,
        IReadOnlyList<ApprovalRowNode> rows,
        string valueLabel = "Value",
        string systemName = "DigitalBrain",
        string status = "pending",
        Resolve? resolve = null,
        string? sourceNeuronUri = null,
        string? icon = null,
        string? capabilityLabel = null,
        string automationName = "")
        => new(key, id, title, summary, rows, valueLabel, systemName, status, resolve, sourceNeuronUri, icon, capabilityLabel, automationName);

    /// <summary>Disambiguation choice card (<see cref="ChoiceCardNode"/>).</summary>
    public static ChoiceCardNode ChoiceCard(
        string id,
        string question,
        IReadOnlyList<ChoiceOptionNode> options,
        int? pickedIndex = null)
        => new(id, question, options, pickedIndex);

    /// <summary>Conversation timeline and composer (<see cref="DigitalBrain.UI.Conversation"/>).</summary>
    public static DigitalBrain.UI.Conversation Conversation(
        string key,
        IReadOnlyList<MessageNode> messages,
        ComposerNode composer,
        Node? waiting = null,
        string status = "ready",
        ErrorLineNode? error = null,
        DigitalBrain.UI.Button? stop = null,
        EmptyStateNode? empty = null,
        string automationName = "")
        => new(key, messages, composer, waiting, status, error, stop, empty, automationName);

    /// <summary>Structured code diff preview card (<see cref="DiffCardNode"/>).</summary>
    public static DiffCardNode DiffCard(
        string id,
        string repo,
        string targetBranch,
        string headSha,
        int filesChanged,
        int additions,
        int deletions,
        IReadOnlyList<DiffFileNode> files)
        => Ui.DiffCard(id, repo, targetBranch, headSha, filesChanged, additions, deletions, files);

    /// <summary>Pre-filled outbound message draft card (<see cref="DraftCardNode"/>).</summary>
    public static DraftCardNode DraftCard(
        string id,
        string channel,
        string to,
        string body,
        string from,
        string? subject = null,
        string status = "pending",
        DigitalBrain.UI.Button? send = null,
        DigitalBrain.UI.Button? discard = null)
        => new(id, channel, to, body, from, subject, status, send, discard);

    /// <summary>Inline recoverable error line (<see cref="ErrorLineNode"/>).</summary>
    public static ErrorLineNode ErrorLine(
        string what,
        string? detail = null,
        DigitalBrain.UI.Button? action = null)
        => new(what, detail, action);

    /// <summary>Multi-step background job progress card (<see cref="JobCardNode"/>).</summary>
    public static JobCardNode JobCard(
        string title,
        IReadOnlyList<JobStepNode> steps,
        double progress = 0,
        string status = "running",
        string? resultText = null,
        DigitalBrain.UI.Button? cancel = null)
        => new(title, steps, progress, status, resultText, cancel);

    /// <summary>Micro-app telemetry tile (<see cref="MetricTileNode"/>).</summary>
    public static MetricTileNode MetricTile(
        string id,
        string appId,
        string title,
        string value,
        string? delta = null,
        string deltaTone = "neutral",
        string? statusLabel = null,
        string statusTone = "neutral",
        IReadOnlyList<double>? sparkline = null,
        double? threshold = null,
        IReadOnlyList<DigitalBrain.UI.Button>? actions = null)
        => Ui.MetricTile(id, appId, title, value, delta, deltaTone, statusLabel, statusTone, sparkline, threshold, actions);

    /// <summary>Structured record summary card (<see cref="RecordCardNode"/>).</summary>
    public static RecordCardNode RecordCard(
        string objectLabel,
        string name,
        IReadOnlyList<RecordFieldNode> fields,
        string? subtitle = null,
        string linkLabel = "Open Neuron",
        DigitalBrain.UI.Button? open = null)
        => new(objectLabel, name, fields, subtitle, linkLabel, open);

    /// <summary>Secure credential request card (<see cref="SecretCardNode"/>).</summary>
    public static SecretCardNode SecretCard(
        string name,
        string why,
        string savedIn = "Variables and secrets",
        string status = "pending",
        DigitalBrain.UI.Button? enter = null,
        DigitalBrain.UI.Button? skip = null)
        => new(name, why, savedIn, status, enter, skip);

    // ── Composition (Embed) ──────────────────────────────────────────────────

    /// <summary>
    /// Mounts another live neuron's view or surface inside this tree (<see cref="NeuronRef"/>),
    /// enabling recursive micro-frontend composition across compiled and runtime units.
    /// </summary>
    public static NeuronRef Embed(string neuronUri, string refKind = "view")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(refKind);
        return new NeuronRef(refKind, neuronUri);
    }

    // ── Data & Topology ──────────────────────────────────────────────────────

    /// <summary>Sortable tabular data card (<see cref="DataTable"/>).</summary>
    public static DataTable Table(
        string title,
        IReadOnlyList<string> columns,
        IReadOnlyList<IReadOnlyList<string>> rows,
        string? sourceNeuronUri = null)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        return new DataTable(title, columns, rows, sourceNeuronUri);
    }

    /// <summary>Single-series or comparison line chart (<see cref="Chart"/> with <c>chartKind: "line"</c>).</summary>
    public static Chart LineChart(
        string title,
        IReadOnlyList<(string Label, double Value)> points,
        string seriesName = "",
        string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(points);
        return new Chart("line", title, [.. points.Select(p => new ChartPointNode(p.Label, p.Value))], SeriesName: seriesName, Prefix: prefix);
    }

    /// <summary>Column / bar chart (<see cref="Chart"/> with <c>chartKind: "columns"</c>).</summary>
    public static Chart BarChart(
        string title,
        IReadOnlyList<(string Label, double Value)> points,
        string seriesName = "",
        string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(points);
        return new Chart("columns", title, [.. points.Select(p => new ChartPointNode(p.Label, p.Value))], SeriesName: seriesName, Prefix: prefix);
    }

    /// <summary>
    /// Renders an unfolded <see cref="StateGraph{TState}"/> produced by <see cref="AggregateExplorer{TState}"/>
    /// as an interactive <see cref="BrainSceneNode"/> graph view.
    /// </summary>
    public static BrainSceneNode StateGraphView<TState>(
        StateGraph<TState> graph,
        string? selectedStateId = null,
        bool includeRejectedSelfLoops = true) where TState : class
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ToScene(selectedStateId, includeRejectedSelfLoops);
    }

    /// <summary>Normalizes any pending <see cref="Emit.Owner"/> placeholders inside <paramref name="node"/> to <paramref name="owner"/>.</summary>
    public static Node BindOwner(Node node, string owner)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        return NodeOwnerNormalizer.Normalize(node, owner);
    }
}
