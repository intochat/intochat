using DigitalBrain.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Gallery;

/// <summary>
/// Design System Workbench documentation metadata: semantic category labels, human titles, Lucide icons,
/// control descriptions, rich fallback showcases, and copyable C# <c>IntoChat.OS.UI.Kit</c> + <c>ScreenControlKit</c> SDK snippets.
/// </summary>
internal static class GalleryDocCatalog
{
    public const string FigCraftWorkspacePath = "/work/design/intochat-ui-kit.figcraft";

    public static IReadOnlyList<DesignComponentBinding> DesignComponents { get; } =
        DesignComponentCatalog.Discover(typeof(Kit), typeof(ScreenControlKit), typeof(Badge), typeof(Toast));

    private static readonly IReadOnlyDictionary<string, DesignComponentBinding[]> ComponentsByCatalogKind =
        DesignComponents
            .Where(static b => !string.IsNullOrWhiteSpace(b.CatalogKind))
            .GroupBy(static b => b.CatalogKind!, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);
    private static readonly HashSet<string> InternalControlWireViews = new(StringComparer.Ordinal)
    {
        "buttonControlView",
        "checkBoxView",
        "toggleSwitchView",
        "expanderView",
        "tabStripView",
        "comboBoxView",
        "formView",
        "liveChartView",
        "chatThreadView",
        "queryTableView",
        "listBoxView",
        "kanbanView",
        "stepperView",
        "treeView",
        "sliderView",
        "canvasView",
        "codeDiffView",
        "searchBoxView",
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

    public static int NavGroupOrder(string navGroup) => navGroup switch
    {
        "Stateful Control Neurons" => 0,
        "Shell & Page Patterns" => 1,
        "Workflow & Telemetry Cards" => 2,
        "AI & Chat Scenarios" => 3,
        "Primitives & Feedback" => 4,
        "Layout & Materiality" => 5,
        "Data, Graph & Surfaces" => 6,
        _ => 7,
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
        if (string.IsNullOrWhiteSpace(raw)) { return raw; }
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

    private static Command LoggedExample(string kind, string signal, string argsJson = "{}")
        => Sends(new GalleryShowcaseCommand(kind, signal, argsJson));

    public static IReadOnlyList<Node> FallbackPreviewOf(string kind) => kind switch
    {
        "column" =>
        [
            VStack(Space.Sm)[
                Card("Layer 1 — Sunk → Page → Card")[MutedText("Vertical stack (`VStack(Space.Sm)`) spacing cards evenly on the window stage.")],
                Card("Layer 2 — Specular Top Edge")[MutedText("Cards lift cleanly off `surfacePage` with a 1px top highlight.")]
            ].ToNode(),
        ],
        "row" =>
        [
            HStack(Space.Sm)[
                StatusPill(StatusKind.Done, "Synced"),
                StatusPill(StatusKind.Working, "Indexing"),
                StatusPill(StatusKind.NeedsYou, "Awaiting approval")
            ].ToNode(),
        ],
        "grid" =>
        [
            Grid(3, Space.Md)[
                Metric("Active Neurons", "142", "+12%", BadgeTone.Accent, "cpu"),
                Metric("Turn Latency", "184 ms", "-22 ms", BadgeTone.Done, "zap"),
                Metric("ArtCraft Studios", "15 / 15", "Online", BadgeTone.Done, "palette")
            ].ToNode(),
        ],
        "splitPane" =>
        [
            Split(
                Card("Master Rail")[MutedText("Leading navigation or filter pane (`240px`).")],
                Card("Detail Stage")[Text("Primary workspace content expands to fill remaining width.")],
                leadingExtent: 220),
        ],
        "surface" =>
        [
            VStack(Space.Md)[
                Toolbar(
                    StatusPill(StatusKind.Done, "FigCraft Connected"),
                    FlexSpacer(),
                    GhostButton("Inspect Tokens", "Sliders").Small().Sends(LoggedExample("surface", "InspectTokens"))),
                CodeFeatureBlock("Warm Ink & Paper Surface Ladder", "// Sunk (#110F0B) -> Page (#17140F) -> Card (#211D17) -> Elevated (#2B261E)", "csharp", maxHeight: 140)
            ].ToNode(),
        ],
        "divider" =>
        [
            VStack(Space.Sm)[
                Text("Above the hairline section rule"),
                Divider("SECTION BOUNDARY"),
                MutedText("Below the labelled divider")
            ].ToNode(),
        ],
        "spacer" =>
        [
            Toolbar(
                new Badge("Leading"),
                FlexSpacer(),
                new Badge("Pushed to trailing edge via FlexSpacer()", "accent")),
        ],
        "collection" =>
        [
            new Collection(
            [
                new Entry("c-1", "FigCraft UI Kit", $"Mounted at {FigCraftWorkspacePath}") { Trailing = "Tracked" },
                new Entry("c-2", "VectorCraft Icons", "24x24 keylined SVG assets") { Trailing = "Ready" },
            ]),
        ],
        "heading" =>
        [
            VStack(Space.Sm)[
                Heading("Inter Display Headline", 2, " Crisp optical display typography for titles >= 17px."),
                SectionHeader("UPPERCASE EYEBROW GROUP HEADER")
            ].ToNode(),
        ],
        "text" =>
        [
            VStack(Space.Xs)[
                Text("Primary body copy rendered in Inter 14px with warm high-contrast ink."),
                MutedText("Secondary muted metadata line for supporting context and timestamps.")
            ].ToNode(),
        ],
        "markdown" =>
        [
            Markdown("### Native Markdown Node\nSupports **strong emphasis**, inline `IntoChat.OS.UI.Kit` code pills, and structured bullet lists:\n- **Zero raw CSS drift** across OS apps\n- **Tabular lining numerals** (`1,248.00 ms`)"),
        ],
        "badge" =>
        [
            HStack(Space.Sm)[
                new Badge("Default"),
                new Badge("Accent", "accent"),
                StatusWord(StatusKind.Done, "Healthy"),
                StatusWord(StatusKind.Working, "Compiling"),
                StatusWord(StatusKind.Error, "Refused")
            ].ToNode(),
        ],
        "tagPill" =>
        [
            HStack(Space.Sm)[
                StatusPill(StatusKind.Done, "Verified"),
                StatusPill(StatusKind.Working, "Running"),
                StatusPill(StatusKind.NeedsYou, "Review"),
                StatusPill(StatusKind.Error, "Blocked")
            ].ToNode(),
        ],
        "keyCap" =>
        [
            HStack(Space.Sm)[
                KeyCap("⌘K"),
                KeyCap("⇧⌘P"),
                KeyCap("Esc", flat: true),
                KeyCap("↵", flat: true)
            ].ToNode(),
        ],
        "field" =>
        [
            VStack(Space.Md)[
                InlineSaveField("Brain Endpoint", "https://api.intochat.ai/v1", state: "dirty").Value("https://api.intochat.ai/v1").Sends(LoggedExample("field", "SaveEndpoint")),
                InlineSaveField("Synced Workspace", "/work/design/intochat-ui-kit.figcraft", state: "saved").Value("/work/design/intochat-ui-kit.figcraft").Sends(LoggedExample("field", "SaveWorkspace"))
            ].ToNode(),
        ],
        "intent" =>
        [
            HStack(Space.Sm)[
                Button("Copy Design Path", "copy").WithIntent(IntentKind.Copy, FigCraftWorkspacePath),
                PrimaryButton("Open FigCraft Studio", "pen-tool").WithIntent(IntentKind.OpenWindow, "os://window/open?app=figcraft&input=%2Fwork%2Fdesign%2Fintochat-ui-kit.figcraft")
            ].ToNode(),
        ],
        "progress" =>
        [
            VStack(Space.Sm)[
                new Progress("Extracting WASM Studio Bundle", 0.74),
                new Progress("Indexing Brain RelateDB Graph", 0.38)
            ].ToNode(),
        ],
        "infoBar" =>
        [
            Banner("Design System Synced", $"intochat-ui-kit.figcraft is mounted in the Brain workspace at {FigCraftWorkspacePath}.", "accent"),
        ],
        "toast" =>
        [
            new Toast($"Saved to {FigCraftWorkspacePath}"),
        ],
        "card" =>
        [
            Card("Elevated Warm Paper Card", "Lifted off surfacePage with a crisp 1px top specular highlight.")[
                HStack(Space.Sm)[
                    StatusPill(StatusKind.Done, "WCAG AA"),
                    MutedText("Zero muddy card-on-card blending")
                ]
            ].ToNode(),
        ],
        "dataTable" =>
        [
            Table(
                "Surface Elevation Ladder",
                ["Tier", "Token", "Dark Hex", "Role"],
                [
                    ["0 · Sunk", "surfaceSunk", "#110F0B", "Docked sidebars & code wells"],
                    ["1 · Page", "surfacePage", "#17140F", "OS window background canvas"],
                    ["2 · Card", "surfaceCard", "#2A251E", "Cards & SettingsSections"],
                    ["3 · Elevated", "surfaceElevated", "#332D25", "Menus, popovers & hover lift"],
                ]),
        ],
        "chart" =>
        [
            BarChart("Frame Time Budget (ms)", [("Window", 2.1), ("Sidebar", 1.4), ("Card", 1.8), ("Table", 3.2)], "Render ms"),
        ],
        "neuronRef" =>
        [
            Banner("Live Child Slot (`NeuronRef`)", "Mounts another addressable Neuron (`Child<I*Control, *Props>` or `Kit.Embed(uri)`) inside any view tree with isolated state.", "neutral"),
        ],
        "appShell" =>
        [
            Card("AppShell Chrome Preview", "Every OS window runs inside AppShell: flush-docked surfaceSunk sidebar + padded surfacePage stage.")[
                Split(
                    VStack(Space.Xs)[
                        SectionHeader("SIDEBAR RAIL"),
                        StatusPill(StatusKind.NeedsYou, "Active Route"),
                        MutedText("Secondary Route")
                    ],
                    VStack(Space.Xs)[
                        Heading("Main Window Stage", 3),
                        MutedText("Cards and controls sit here with clear Z-depth contrast.")
                    ],
                    leadingExtent: 180)
            ].ToNode(),
        ],
        "navItem" =>
        [
            VStack(Space.Xs)[
                NavItem("nav-active", "Design Tokens", "palette", "tokens", selected: true, badge: "12", command: LoggedExample("navItem", "Navigate", "{\"route\":\"tokens\"}")),
                NavItem("nav-idle", "Control Neurons", "cpu", "controls", selected: false, subtitle: "18 interactive stateful grains", command: LoggedExample("navItem", "Navigate", "{\"route\":\"controls\"}"))
            ].ToNode(),
        ],
        "statCard" =>
        [
            Grid(2, Space.Md)[
                StatCard("stat-1", "UI Kit Coverage", "100%", "+35 showcases", BadgeTone.Done, "check"),
                StatCard("stat-2", "Contrast Ratio", "11.8 : 1", "AAA Primary Ink", BadgeTone.Accent, "eye")
            ].ToNode(),
        ],
        "webBrowser" =>
        [
            Card("Embedded WASM Studio Host (`WebBrowser`)", "Hosts all 15 ArtCraft WASM creative studios at `/artcraft/{studio}/` with live VFS read/save bridging.")[
                HStack(Space.Sm)[
                    PrimaryButton("Launch FigCraft Studio", "pen-tool")
                        .WithIntent(IntentKind.OpenWindow, "os://window/open?app=figcraft&input=%2Fwork%2Fdesign%2Fintochat-ui-kit.figcraft"),
                    StatusPill(StatusKind.Done, "WebView2 + VFS Bridge Ready")
                ]
            ].ToNode(),
        ],
        "conversation" =>
        [
            new DigitalBrain.UI.Conversation(
                "conv-preview",
                [
                    new MessageNode("m-1", "user", "Redesign the Settings cards with crisp Z-depth."),
                    new MessageNode("m-2", "assistant", "Updated `WindowFrame` to `surfacePage` and added a 1px top specular highlight to `SettingsSection`.")
                    {
                        Activities = [new ActivityNode("act-1", "Synced FigCraft tokens", "done", "12 variables")],
                    },
                ],
                new ComposerNode(
                    "comp-1",
                    Sends(new GalleryShowcaseCommand("conversation", "Submitted", "{}")),
                    "Ask @ino…",
                    Enabled: false),
                AutomationName: "Conversation preview"),
        ],
        "errorLine" =>
        [
            ErrorLine("Connection to local model timed out", "Verify Ollama is listening on localhost:11434."),
        ],
        "emptyState" =>
        [
            Empty("No custom theme packs yet", "Open FigCraft or ask @ino to craft a new OS theme pack from our UI Kit variables."),
        ],
        "metricTile" =>
        [
            MetricTile("mt-1", "figcraft", "FigCraft Token Sync", "12 vars", "+2 modes", "done", "Synced", "done", [10, 11, 11, 12, 12]),
        ],
        "appTile" =>
        [
            HStack(Space.Md)[
                AppTile("tile-fig", "figcraft", "FigCraft", "artcraft:figcraft", "Design", description: "UI, vector & variable design studio", command: LoggedExample("appTile", "LaunchApp", "{\"app\":\"figcraft\"}")),
                AppTile("tile-vec", "vectorcraft", "VectorCraft", "artcraft:vectorcraft", "Design", description: "Precision SVG & icon keyline studio", command: LoggedExample("appTile", "LaunchApp", "{\"app\":\"vectorcraft\"}"))
            ].ToNode(),
        ],
        "settingsPage" or "settingsSection" or "settingRow" =>
        [
            SettingsSection(
                "sample-settings",
                "APPEARANCE & MATERIALITY",
                [
                    SettingRow("sr-1", "Optical Elevation", "4-tier Warm Ink & Paper surface hierarchy", StatusPill(StatusKind.Done, "Active"), icon: "layers"),
                    SettingRow("sr-2", "Design Workspace Sync", FigCraftWorkspacePath, new Badge("Workspace Mounted", "accent"), icon: "folder-git-2"),
                ]),
        ],
        "threadRow" =>
        [
            VStack(Space.Xs)[
                ThreadRow("tr-1", "OS UI Redesign", "sparkles", command: LoggedExample("threadRow", "SelectThread", "{\"id\":\"tr-1\"}"), preview: "Synced FigCraft tokens & rebuilt UI Gallery", active: true, pinned: true),
                ThreadRow("tr-2", "ArtCraft WASM Pipeline", "palette", command: LoggedExample("threadRow", "SelectThread", "{\"id\":\"tr-2\"}"), preview: "All 15 studios healthy on port 5080", unread: 2)
            ].ToNode(),
        ],
        "masterDetail" =>
        [
            Card("MasterDetail Template", "Full-window responsive ListDetailsView (`Kit.MasterDetail(...)`) used by Marketplace, Contacts, and Vault.")[
                Split(
                    VStack(Space.Xs)[
                        SectionHeader("CATALOG"),
                        StatusPill(StatusKind.NeedsYou, "FigCraft Studio"),
                        MutedText("VectorCraft Studio")
                    ],
                    VStack(Space.Xs)[
                        Heading("FigCraft Studio", 3, "Multi-mode variables & Flutter/C# CodeConnect."),
                        MutedText("Opens /work/design/intochat-ui-kit.figcraft directly inside IntoChat.")
                    ],
                    leadingExtent: 190)
            ].ToNode(),
        ],
        "workbenchPage" =>
        [
            Card("WorkbenchPage Template", "Deterministic 100%-height IDE/Studio stage (`Kit.WorkbenchPage(...)`) used by Creator and Data Studio.")[
                VStack(Space.Sm)[
                    Toolbar(new Badge("Schema.cs", "accent"), new Badge("Preview"), FlexSpacer(), StatusPill(StatusKind.Done, "0 Warnings")),
                    CodeFeatureBlock("Stage", "WorkbenchPage(\"studio\", \"Creator\", stage: editorNode);", "csharp", maxHeight: 110)
                ]
            ].ToNode(),
        ],
        _ => [MutedText($"Preview for `{kind}`.").ToNode()],
    };

    public static string CSharpSnippetOf(GalleryPage page) => page.Id switch
    {
        "control.button" => """
            var ui = this.Controls();
            ui.Button("deploy", "Deploy Skill", icon: "zap", tone: "primary",
                onClick: Sends(new DeploySkill(skillId)));
            """,
        "checkBox" => """
            var ui = this.Controls();
            ui.CheckBox("terms", "Require owner capability approval",
                isOn: state.RequireApproval,
                onChange: Sends(new SetRequireApproval()));
            """,
        "toggleSwitch" => """
            var ui = this.Controls();
            // Uncontrolled (stores own state & publishes Toggled):
            ui.Toggle("wifi", "Wi-Fi", onContent: "On", offContent: "Off");

            // Controlled via ICommandRedirect:
            ui.Toggle("dark-mode", "Dark Mode", isOn: state.DarkMode,
                onChange: Sends(new SetDarkMode()));
            """,
        "expander" => """
            var ui = this.Controls();
            ui.Expander("advanced", "Advanced token overrides", [
                Text("Revealed inside the collapsible disclosure body.")
            ]);
            """,
        "tabStrip" => """
            var ui = this.Controls();
            ui.Tabs("view-tabs", [
                new("all", "All", Icon: "layers"),
                new("skills", "Skills", Icon: "sparkles", Badge: "3"),
                new("apps", "Apps", Icon: "layout-grid", Badge: "15"),
            ], selectedId: state.Tab, onSelect: Sends(new SelectTab()));
            """,
        "comboBox" => """
            var ui = this.Controls();
            ui.Select("studio-picker", "Active Studio", [
                new("figcraft", "FigCraft", Subtitle: "UI & Design System Studio"),
                new("vectorcraft", "VectorCraft", Subtitle: "Keylined Icon & SVG Studio"),
            ], selectedId: state.StudioId, onSelect: Sends(new SwitchStudio()));
            """,
        "listBox" => """
            var ui = this.Controls();
            ui.ListView("catalog", [
                new("figcraft", "FigCraft", "UI Kit & Variable Studio",
                    Group: "Creative Studio", Icon: "artcraft:figcraft", Badge: "Synced", BadgeTone: "done"),
                new("aspire", ".NET Aspire", "Distributed app orchestrator",
                    Group: "Developer", Icon: "brand:aspire", Badge: "Installed", BadgeTone: "accent"),
            ], selectedId: state.SelectedId, showAppIcons: true, onSelect: Sends(new SelectCatalogItem()));
            """,
        "searchBox" => """
            var ui = this.Controls();
            ui.SearchBox("search", "Search controls, templates, or neurons…",
                value: state.SearchQuery,
                onSearch: Sends(new FilterCatalog()));
            """,
        "form" => """
            var ui = this.Controls();
            ui.Form("api-key-form", [
                new("provider", "Provider", Placeholder: "Anthropic"),
                new("apiKey", "API Key", FormFieldKind.Secret, Placeholder: "Sealed in vault as secret://…"),
            ], submitLabel: "Connect Provider", onSubmit: Sends(new SaveProviderConnection()));
            """,
        "slider" => """
            var ui = this.Controls();
            ui.Slider("opacity", "Window Opacity", min: 50, max: 100, step: 5, unit: "%", value: state.Opacity);
            """,
        "liveChart" or GalleryPages.LiveChart => """
            var ui = this.Controls();
            ui.LiveChart("telemetry", "Turn Throughput", kind: "bar");
            """,
        "queryTable" or GalleryPages.TableQuery => """
            var ui = this.Controls();
            ui.QueryTable("tasks", "Release Tasks",
                columns: [new("task", "Task"), new("owner", "Owner"), new("stage", "Stage")],
                rows: [new("ship", ["Ship UI Kit 2.0", "Ada", "Doing"])]);
            """,
        "kanban" => """
            var ui = this.Controls();
            ui.Kanban("board", "Release", columns, state.Cards);
            """,
        "stepper" => """
            var ui = this.Controls();
            ui.Stepper("release-steps", [
                new("design", "FigCraft Tokens", StepperStatus.Done),
                new("kit", "Build C# UI Kit", StepperStatus.Active, "Verifying"),
                new("ship", "Publish Theme", StepperStatus.Pending),
            ], title: "Release Pipeline");
            """,
        "tree" => """
            var ui = this.Controls();
            ui.Tree("files", [
                new("design", "design", IsFolder: true),
                new("kit", "intochat-ui-kit.figcraft", ParentId: "design", Icon: "pen-tool"),
            ]);
            """,
        "canvas" => """
            var ui = this.Controls();
            ui.Canvas("arch", title: "System Architecture", document: "/work/architecture.markdraw");
            """,
        "codeDiff" => """
            var ui = this.Controls();
            ui.CodeDiff("review", title: "UI Kit Materiality Review", splitMode: true);
            """,
        "chatThread" or _ when page.Group == GalleryPages.Scenario => """
            var ui = this.Controls();
            ui.ChatThread("assistant", placeholder: "Ask @ino to design or theme…",
                title: "@ino", presence: "Ready", avatarKind: "agent");
            """,
        "masterDetail" => """
            MasterDetail(
                key: "marketplace-window",
                title: "Marketplace",
                subtitle: "Verified skills and workspace apps.",
                master: VStack(Space.Sm)[
                    ui.SearchBox("search", "Search…", state.Query, onSearch: Sends(new SearchCatalog())),
                    ui.ListView("items", items, state.SelectedId, showAppIcons: true, onSelect: Sends(new SelectItem())),
                ],
                detail: RenderSelectedDetail(state));
            """,
        "workbenchPage" => """
            WorkbenchPage(
                key: "creator-workbench",
                title: "UI Kit Studio",
                subtitle: "Deterministic 100%-height stage with top toolbar",
                toolbar: ui.Tabs("files", tabs, state.ActiveTab, onSelect: Sends(new SelectTab())),
                stage: CodeBlock("Kit.cs", sourceCode, "csharp"));
            """,
        _ => ComponentsByCatalogKind.TryGetValue(page.Id, out var bindings)
            ? $"""
            using static IntoChat.OS.UI.Kit;

            {string.Join("\n\n", bindings.Select(static b => $"// FigCraft '{b.Component}' -> Flutter `{b.FlutterSymbol}`:\n{b.CSharpSnippet}"))}
            """
            : $$"""
            using static IntoChat.OS.UI.Kit;

            // Compose '{{page.Id}}' inside any Neuron Screen<TState>.Render:
            Card("{{DisplayTitleOf(page)}}")[
                // Declarative IntoChat.OS.UI.Kit node ('{{page.Id}}')
            ];
            """,
    };

    public static Node RenderCodeCard(string snippet)
        => CodeFeatureBlock("C# IntoChat.OS.UI.Kit Usage", snippet, "csharp", showLineNumbers: true, allowCopy: true, maxHeight: 220);
}
