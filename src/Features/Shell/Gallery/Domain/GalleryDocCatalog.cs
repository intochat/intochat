using DigitalBrain.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Gallery;

internal static class GalleryDocCatalog
{
    public const string FigCraftWorkspacePath = "/work/design/intochat-ui-kit.figcraft";

    public static IReadOnlyList<DesignComponentBinding> DesignComponents { get; } =
        DesignComponentCatalog.Discover(typeof(Kit), typeof(ScreenControlKit), typeof(Badge), typeof(Toast));

    internal static readonly IReadOnlyDictionary<string, DesignComponentBinding[]> ComponentsByCatalogKind =
        DesignComponents
            .Where(static b => !string.IsNullOrWhiteSpace(b.CatalogKind))
            .GroupBy(static b => b.CatalogKind!, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);

    private static readonly HashSet<string> InternalControlWireViews = new(StringComparer.Ordinal)
    {
        "buttonControlView", "checkBoxView", "toggleSwitchView", "expanderView", "tabStripView",
        "comboBoxView", "formView", "liveChartView", "chatThreadView", "queryTableView",
        "listBoxView", "kanbanView", "stepperView", "treeView", "sliderView", "canvasView",
        "codeDiffView", "searchBoxView",
    };

    public static bool IsInternalControlWireView(string id) => InternalControlWireViews.Contains(id);

    public static string NavGroupOf(GalleryPage page) => page.Group switch
    {
        GalleryPages.Scenario => "AI & Chat Scenarios",
        GalleryPages.ControlNeuron => "Stateful Control Neurons",
        _ => page.Id switch
        {
            "appShell" or "masterDetail" or "workbenchPage" or "settingsPage" or "settingsSection" or "settingRow" or "navItem" or "threadRow" => "Shell & Page Patterns",
            "approvalCard" or "choiceCard" or "draftCard" or "recordCard" or "secretCard" or "jobCard" or "diffCard" or "statCard" or "metricTile" or "appTile" or "masteryBadge" => "Workflow & Telemetry Cards",
            "chart" or "dataTable" or "jsonTree" or "brainScene" or "conversation" or "webBrowser" or "neuronRef" or "codeBlock" or "lottie" => "Data, Graph & Surfaces",
            "column" or "row" or "grid" or "splitPane" or "surface" or "card" or "divider" or "spacer" or "collection" or "actionRow" => "Layout & Materiality",
            _ => "Primitives & Feedback",
        },
    };

    public static string DisplayTitleOf(GalleryPage page) => page.Id switch
    {
        "control.button" => "Button Neuron",
        "checkBox" => "Checkbox Neuron",
        "toggleSwitch" => "Toggle Switch Neuron",
        "expander" => "Expander Neuron",
        "tabStrip" => "Tab Strip Neuron",
        "comboBox" => "Select / ComboBox Neuron",
        "listBox" => "List View Neuron",
        "searchBox" => "Search Box Neuron",
        "form" => "Form & Vault Neuron",
        "slider" => "Slider Neuron",
        "liveChart" => "Live Chart Neuron",
        "queryTable" => "Query Table Neuron",
        "kanban" => "Kanban Board Neuron",
        "stepper" => "Stepper Neuron",
        "tree" => "Tree View Neuron",
        "canvas" => "Architecture Canvas Neuron",
        "codeDiff" => "Code Diff Neuron",
        "chatThread" => "Chat Thread Neuron",
        _ when page.Group == GalleryPages.Scenario => page.Title,
        _ => HumanizeCamelCase(page.Title),
    };

    private static string HumanizeCamelCase(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return raw;
        }

        var chars = new List<char>(raw.Length + 6) { char.ToUpperInvariant(raw[0]) };
        for (var i = 1; i < raw.Length; i++)
        {
            var c = raw[i];
            if (char.IsUpper(c) && !char.IsUpper(raw[i - 1]))
            {
                chars.Add(' ');
            }

            chars.Add(c);
        }

        return new string([.. chars]);
    }

    public static string IconOf(GalleryPage page) => page.Id switch
    {
        "control.button" or "button" or "buttonControlView" => "mouse-pointer-click",
        "iconButton" => "sparkles",
        "checkBox" or "checkBoxView" => "check-square",
        "toggleSwitch" or "toggleSwitchView" => "toggle-left",
        "expander" or "expanderView" => "chevron-down",
        "tabStrip" or "tabStripView" => "folder-kanban",
        "comboBox" or "comboBoxView" => "chevrons-up-down",
        "listBox" or "listBoxView" => "list",
        "searchBox" or "searchBoxView" => "search",
        "form" or "formView" => "file-spreadsheet",
        "slider" or "sliderView" => "sliders-horizontal",
        "liveChart" or "liveChartView" or "chart" or GalleryPages.LiveChart => "bar-chart-2",
        "queryTable" or "queryTableView" or "dataTable" or GalleryPages.TableQuery => "table",
        "kanban" or "kanbanView" => "columns-3",
        "stepper" or "stepperView" => "git-commit-horizontal",
        "tree" or "treeView" or "jsonTree" => "folder-tree",
        "canvas" or "canvasView" => "pen-tool",
        "codeDiff" or "codeDiffView" or "diffCard" => "git-compare",
        "chatThread" or "chatThreadView" or "conversation" or "threadRow" => "messages-square",
        "masterDetail" or "splitPane" => "panel-left",
        "workbenchPage" or "appShell" => "app-window",
        "settingsPage" or "settingsSection" or "settingRow" => "settings",
        "approvalCard" => "shield-check",
        "choiceCard" => "list-checks",
        "draftCard" => "send",
        "recordCard" => "database",
        "secretCard" => "key-round",
        "jobCard" or "progress" => "activity",
        "statCard" or "metricTile" => "gauge",
        "appTile" or "grid" => "layout-grid",
        "brainScene" or "neuronRef" => "brain-circuit",
        "webBrowser" => "globe",
        "badge" or "tagPill" => "tag",
        "keyCap" => "keyboard",
        "infoBar" or "toast" or "errorLine" or "errorBoundary" => "bell",
        "heading" or "text" or "markdown" => "type",
        "codeBlock" => "code",
        "lottie" => "sparkles",
        "masteryBadge" => "award",
        "actionRow" => "more-horizontal",
        "image" => "image",
        "field" => "text-cursor-input",
        _ when page.Group == GalleryPages.Scenario => "message-circle",
        _ when page.Group == GalleryPages.ControlNeuron => "cpu",
        _ => "box",
    };

    public static string SubtitleOf(GalleryPage page) => page.Id switch
    {
        "control.button" => "Interactive `IButtonControl` neuron with Primary, Secondary, Ghost, and Danger presets, click telemetry, and `OnClick` command redirect.",
        "checkBox" => "Boolean `ICheckBoxControl` neuron backed by `NakedCheckbox` + `Mix` tokens with controlled and uncontrolled modes.",
        "toggleSwitch" => "Tactile `IToggleSwitchControl` neuron demonstrating autonomous neuron state alongside parent-controlled `ICommandRedirect`.",
        "expander" => "Collapsible `IExpanderControl` neuron with smooth disclosure and arbitrary `Kit` child slots.",
        "tabStrip" => "Segmented `ITabStripControl` neuron with roving arrow-key focus, icons, count badges, and `OnSelect` redirect.",
        "comboBox" => "Accessible `IComboBoxControl` popover neuron with elevated surface depth and instant search filtering.",
        "listBox" => "Selectable `IListBoxControl` navigation & catalog neuron with grouped headers, squircle brand icons, and semantic status badges.",
        "searchBox" => "Debounced `ISearchBoxControl` neuron with single-line ellipsis placeholder, Escape-to-clear, and `OnSearch` redirect.",
        "form" => "Transactional `IFormControl` neuron with client-side vault sealing (`secret://`) so plaintext secrets never touch command journals.",
        "slider" => "Continuous & stepped `ISliderControl` neuron with optimistic drag tracking and `tabularFigures` value readout.",
        "liveChart" or GalleryPages.LiveChart => "Streaming `ILiveChartControl` neuron holding a bounded 200-point ring buffer with idempotent event-id deduplication.",
        "queryTable" or GalleryPages.TableQuery => "Server-paged `IQueryTableControl` neuron supporting both `ITableSource` queries and selectable inline rows.",
        "kanban" => "Multi-column `IKanbanControl` neuron with WIP limits and parent-verified `MoveCard` transitions.",
        "stepper" => "Workflow stage `IStepperControl` neuron with semantic `Done`, `Active`, `Error`, and `Pending` states.",
        "tree" => "Hierarchical `ITreeControl` neuron with folder expansion gates and single-item selection.",
        "canvas" => "Vector architecture `IMarkdrawCanvas` neuron with Mermaid import and live node/edge manipulation.",
        "codeDiff" => "Unified & split `IDiffControl` neuron with review rounds, analyzer diagnostics, and inline comments.",
        "chatThread" => "Multimodal `IChatThreadControl` neuron powering `@ino` conversations, tool activity timelines, and inline approval cards.",
        "masterDetail" => "Canonical `MasterDetail` two-pane window template pairing a docked `surfaceSunk` list rail with an animated detail stage.",
        "workbenchPage" => "Canonical studio/IDE `WorkbenchPage` template guaranteeing deterministic 100%-height stage geometry.",
        "appShell" => "Root desktop `AppShell` layout docking sidebars and inspectors flush against the window chrome over a `surfacePage` canvas.",
        "settingsPage" => "Structured `SettingsPage` pattern with `Inter Display` header, reading-width cap (`860px`), and elevated `SettingsSection` cards.",
        "actionRow" => "Overflow-safe `ActionRowNode` (`OverflowSafeActionRow`) preserving full button label widths and spilling trailing items into a More menu.",
        "errorBoundary" => "Recoverable `ErrorBoundaryNode` (`ErrorBoundaryCard`) displaying plain-English `FriendlyError` summary, expandable details, and retry CTA.",
        "masteryBadge" => "Skill certification `MasteryBadgeNode` (`MasteryBadge`) displaying Pass@1, ECE, BDD coverage, and mastery/inhibition status.",
        "lottie" => "Declarative `LottieNode` (`Kit.Lottie`) micro-animation with deterministic reduced-motion Lucide fallback icon.",
        "codeBlock" => "Structured `CodeBlockNode` (`CodeFeatureBlock`) using tabular Inter (`UiType.codeStyle`, zero monospace), line numbers, and copy support.",
        _ when page.Group == GalleryPages.Scenario => $"Live `IChatThreadControl` scenario verifying `{page.Title}` states and signal telemetry.",
        _ => $"Declarative `{page.Id}` UI Kit node rendered on the 4-tier Warm Ink & Paper surface ladder.",
    };

    public static Node RenderCodeCard(string snippet)
        => CodeFeatureBlock("C# IntoChat.OS.UI.Kit Usage", snippet, "csharp", showLineNumbers: true, allowCopy: true, maxHeight: 220);
}
