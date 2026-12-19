using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Gallery;


public sealed partial class GalleryApp
{
    protected override Node Render(GalleryState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var ui = this.Controls();
        var page = GalleryPages.Find(state.Page) ?? GalleryPages.All[0];
        var query = state.SearchQuery.Trim();

        // Hide internal low-level *View wire records from the human sidebar (they remain addressable via GalleryPages.All / GalleryOpen),
        // unless the current page explicitly navigated to one.
        var browsablePages = GalleryPages.All
            .Where(p => !GalleryDocCatalog.IsInternalControlWireView(p.Id) || p.Id == page.Id)
            .ToArray();

        var visiblePages = string.IsNullOrEmpty(query)
            ? browsablePages
            : browsablePages
                .Where(p => GalleryDocCatalog.DisplayTitleOf(p).Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.Group.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || GalleryDocCatalog.NavGroupOf(p).Contains(query, StringComparison.OrdinalIgnoreCase)
                    || p.Id == page.Id)
                .ToArray();
        if (visiblePages.Length == 0)
        {
            visiblePages = browsablePages;
        }

        var sidebar = VStack(Space.Sm)[
            ui.SearchBox(
                "nav-filter",
                "Filter controls & patterns…",
                value: state.SearchQuery,
                automationName: "Filter gallery pages",
                onSearch: Sends(new GalleryFilter())),
            Child<IListBoxControl, ListBoxProps>(
                GalleryPages.Nav,
                new ListBoxProps(
                    [
                        .. visiblePages.Select(item => new ListBoxItem(
                            item.Id,
                            GalleryDocCatalog.DisplayTitleOf(item),
                            Group: item.Group,
                            Icon: GalleryDocCatalog.IconOf(item))),
                    ],
                    AutomationName: "Gallery pages",
                    SelectedId: page.Id))
        ];

        var figCraftAction = GhostButton("Open in FigCraft", "pen-tool")
            .Key("open-figcraft-kit")
            .Small()
            .Shortcut("⌘O")
            .Tooltip($"Open {GalleryDocCatalog.FigCraftWorkspacePath} in FigCraft Studio")
            .WithIntent(IntentKind.OpenWindow, "os://window/open?app=figcraft&input=%2Fwork%2Fdesign%2Fintochat-ui-kit.figcraft")
            .ToNode();

        var activeDensity = NormalizeDensity(state.Density);
        (string Id, string Label, string Meta)[] densityChoices =
        [
            ("compact", "Compact", "28px"),
            ("comfortable", "Comfortable", "32px"),
            ("spacious", "Spacious", "36px"),
        ];
        var densitySummary = $"Row {(activeDensity == "compact" ? "28" : activeDensity == "spacious" ? "36" : "32")}px · Card {(activeDensity == "compact" ? "14" : activeDensity == "spacious" ? "22" : "18")}px";
        var densityButtons = densityChoices.Select(choice => ui.Button(
            $"gallery-density-{choice.Id}",
            $"{choice.Label} · {choice.Meta}",
            compact: true,
            variant: activeDensity == choice.Id ? ButtonVariant.Soft : ButtonVariant.Ghost,
            size: ControlSize.Sm,
            onClick: Sends(new GallerySetDensity(choice.Id)))).ToArray();

        var densityToolbar = HStack(Space.Sm, [
            MutedText("OS Density").ToNode(),
            OverflowSafeActionRow(densityButtons, maxVisible: 3, automationName: "OS density selector"),
            FlexSpacer(),
            new Badge(densitySummary),
        ]).ToNode();

        var categoryBadge = new TagPill(
            GalleryDocCatalog.NavGroupOf(page),
            page.Group == GalleryPages.ControlNeuron ? "accent" : "neutral",
            GalleryDocCatalog.IconOf(page));

        var previewStage = Card("", "", [.. Page(page, state)]).ToNode();

        var snippet = GalleryDocCatalog.CSharpSnippetOf(page);
        var signalCard = Card("", "", [.. EventLog(state)]).ToNode();

        var sections = new List<Node>
        {
            SettingsSection(
                $"preview:{page.Id}",
                page.Group == GalleryPages.ControlNeuron ? "INTERACTIVE CONTROL NEURON" : "LIVE PREVIEW STAGE",
                [previewStage],
                trailing: categoryBadge,
                flat: true),
            SettingsSection(
                $"sdk:{page.Id}",
                "C# INTOCHAT.OS.UI.KIT SDK",
                [GalleryDocCatalog.RenderCodeCard(snippet)],
                flat: true),
            SettingsSection(
                "event-log",
                "Published Neuron Signals",
                [signalCard],
                trailing: state.Log.Length > 0
                    ? ui.Button("clear-log", "Clear", icon: "trash-2", tone: "ghost", compact: true, onClick: Sends(new GalleryClearLog()))
                    : new TagPill("0 events", "neutral"),
                flat: true),
        };

        var pageTitle = page.Group == GalleryPages.DataNode
            ? $"{GalleryDocCatalog.DisplayTitleOf(page)} ({page.Id})"
            : GalleryDocCatalog.DisplayTitleOf(page);

        var body = SettingsPage(
            key: $"gallery-page:{page.Id}",
            title: pageTitle,
            line: GalleryDocCatalog.SubtitleOf(page),
            trailing: figCraftAction,
            sections: sections);

        return AppShell(
            key: "gallery-shell",
            toolbar: densityToolbar,
            sidebar: sidebar,
            body: body,
            paneToggles: false);
    }

    private IEnumerable<Node> Page(GalleryPage page, GalleryState state)
    {
        if (page.Group == GalleryPages.DataNode)
        {
            if (GalleryDocCatalog.IsInternalControlWireView(page.Id))
            {
                var hostControl = page.Id.EndsWith("ControlView", StringComparison.Ordinal)
                    ? "control." + page.Id[..^"ControlView".Length]
                    : page.Id[..^"View".Length];
                return
                [
                    Banner(
                        $"Internal Wire View (`{page.Id}`)",
                        $"Rendered automatically by its stateful `{hostControl}` ControlNeuron slot; inspect `{hostControl}` under Controls for live interaction.",
                        "neutral"),
                ];
            }

            var examples = GalleryPages.Examples(page.Id);
            return examples.Count > 0 ? examples : GalleryDocCatalog.FallbackPreviewOf(page.Id);
        }
        return page.Id switch
        {
            "control.button" =>
            [
                VStack(Space.Md)[
                    HStack(Space.Sm)[
                        Child<IButtonControl, ButtonProps>("control.button", new ButtonProps("Send", Tone: "primary", Icon: "send", Variant: ButtonVariant.Primary, Shortcut: "⌘↵")),
                        this.Controls().Button("btn-secondary", "Secondary", icon: "sparkles", variant: ButtonVariant.Secondary),
                        this.Controls().Button("btn-soft", "Soft Accent", icon: "layers", variant: ButtonVariant.Soft),
                        this.Controls().Button("btn-ghost", "Ghost", icon: "wand-sparkles", variant: ButtonVariant.Ghost),
                        this.Controls().Button("btn-danger", "Delete", icon: "trash-2", variant: ButtonVariant.DangerSecondary),
                        this.Controls().Button("btn-danger-solid", "Purge", icon: "flame", variant: ButtonVariant.DangerPrimary)
                    ],
                    HStack(Space.Sm)[
                        this.Controls().Button("btn-sm", "Compact Sm (30px)", size: ControlSize.Sm, variant: ButtonVariant.Secondary),
                        this.Controls().Button("btn-md", "Standard Md (36px)", size: ControlSize.Md, variant: ButtonVariant.Secondary),
                        this.Controls().Button("btn-lg", "Hero Lg (40px)", size: ControlSize.Lg, variant: ButtonVariant.Primary, shortcut: "⌘K"),
                        this.Controls().Button("btn-loading", "Syncing FigCraft", variant: ButtonVariant.Soft, loading: true),
                        this.Controls().Button("btn-disabled", "Guarded", variant: ButtonVariant.Secondary, enabled: false, tooltip: "Requires owner capability approval")
                    ]
                ].ToNode(),
            ],
            "checkBox" => [Child<ICheckBoxControl, CheckBoxProps>("checkBox", new CheckBoxProps("Remember me"))],
            "toggleSwitch" =>
            [
                Child<IToggleSwitchControl, ToggleSwitchProps>("toggleSwitch", new ToggleSwitchProps("Wi-Fi (uncontrolled: the switch keeps its value)", "On", "Off")),
                Child<IToggleSwitchControl, ToggleSwitchProps>(GalleryPages.ControlledSwitch,
                    new ToggleSwitchProps("Controlled: the Gallery owns this value", "On", "Off", IsOn: state.ControlledOn)),
                this.Controls().Toggle("toggle-locked", "Vault Encryption (Locked by OS policy)", isOn: true, locked: true, lockedReason: "Enforced by DigitalBrain hardware enclave"),
                new Text(state.ControlledOn ? "The Gallery stored: on" : "The Gallery stored: off"),
            ],
            "expander" => [Child<IExpanderControl, ExpanderProps>("expander", new ExpanderProps("Details", [new Text("Shown while expanded.")]))],
            "tabStrip" =>
            [
                Child<ITabStripControl, TabStripProps>("tabStrip", new TabStripProps(
                [
                    new("home", "Home", Icon: "home"),
                    new("files", "Files", Icon: "folder", Badge: "12"),
                    new("share", "Share", Icon: "share-2"),
                ])),
            ],
            "comboBox" =>
            [
                Child<IComboBoxControl, ComboBoxProps>("comboBox", new ComboBoxProps("Theme",
                [
                    new("light", "Light", Subtitle: "Warm daylight paper surface"),
                    new("dark", "Dark", Subtitle: "High-contrast warm dark ink"),
                    new("auto", "Auto", Subtitle: "Follow OS appearance schedule"),
                ])),
            ],
            "listBox" =>
            [
                Child<IListBoxControl, ListBoxProps>("listBox", new ListBoxProps(
                [
                    new("ana", "Ana", "Design Lead · PhotoCraft", Group: "Creative Studio", Icon: "artcraft:photocraft", Badge: "Online", BadgeTone: "done"),
                    new("ben", "Ben", "Distributed Systems · .NET Aspire", Group: "Engineering", Icon: "brand:aspire", Badge: "Installed", BadgeTone: "accent"),
                    new("cy", "Cy", "Skill Authoring", Group: "Engineering", Icon: "sparkles", Badge: "v2.1"),
                ], ShowAppIcons: true)),
            ],
            "form" => [Child<IFormControl, FormProps>("form", new FormProps(
                [
                    new FormInput("name", "Name", Placeholder: "Your name", MaxLength: 40), new FormInput("age", "Age", FormFieldKind.Number),
                    new FormInput("bio", "Bio", FormFieldKind.Multiline),
                    new FormInput(GalleryPages.SecretField, "API key", FormFieldKind.Secret, Placeholder: "Stored in your vault; only its reference is sent"),
                ],
                "Save"))],
            "liveChart" or GalleryPages.LiveChart => [Chart(page.Id)],
            "queryTable" =>
            [
                SourceTable(page.Id),
                new Text("Inline rows: the app gives the rows, the person selects one."),
                Child<IQueryTableControl, QueryTableProps>(GalleryPages.InlineTable, new QueryTableProps("Release tasks", GalleryPages.InlineColumns,
                    Rows: GalleryPages.InlineRows, AutomationName: "Release tasks")),
            ],
            GalleryPages.TableQuery => [SourceTable(page.Id)],
            "kanban" => [Child<IKanbanControl, KanbanProps>("kanban", new KanbanProps("Release", GalleryPages.Columns, state.Cards, AutomationName: "Release board"))],
            "stepper" => [Child<IStepperControl, StepperProps>("stepper", new StepperProps(
                [new("plan", "Plan", StepperStatus.Done), new("build", "Build", StepperStatus.Active, "Compiling"), new("ship", "Ship")], "Release"))],
            "tree" => [Child<ITreeControl, TreeProps>("tree", new TreeProps(
                [new("src", "src", IsFolder: true), new("app", "app.cs", "src"), new("docs", "docs", IsFolder: true), new("guide", "guide.md", "docs"), new("readme", "README.md")],
                AutomationName: "Files"))],
            "slider" => [Child<ISliderControl, SliderProps>("slider", new SliderProps("Volume", 0, 100, 5, "%"))],
            "searchBox" => [Child<ISearchBoxControl, SearchBoxProps>("searchBox", new SearchBoxProps("Filter skills, apps, or neurons…"))],
            "canvas" => [Child<IMarkdrawCanvas, CanvasProps>("canvas", new CanvasProps("System Architecture", "/work/architecture.markdraw"))],
            "codeDiff" => [Child<IDiffControl, CodeDiffProps>("codeDiff", new CodeDiffProps("Code Diff"))],
            "chatThread" => [Thread("chatThread", new ChatThreadProps("Write a message", AutomationName: "Chat thread"))],
            GalleryPages.Message => [Thread(page.Id, new ChatThreadProps(AutomationName: "Message"))],
            GalleryPages.FailedReply => [Thread(page.Id, new ChatThreadProps(Status: "failed", AutomationName: "Failed reply"))],
            GalleryPages.CardInChat => [Thread(page.Id, new ChatThreadProps(AutomationName: "Card in chat"))],
            GalleryPages.ActivityRow => [Thread(page.Id, new ChatThreadProps(AutomationName: "Activity row"))],
            GalleryPages.Composer =>
            [
                Child<IComboBoxControl, ComboBoxProps>(GalleryPages.ModelPicker, new ComboBoxProps("Model", GalleryPages.Models)),
                Thread(page.Id, new ChatThreadProps("Message the model", ActiveModelLabel: GalleryPages.Models.First(model => model.Id == state.Model).Label, AutomationName: "Composer")),
            ],
            GalleryPages.Empty => [Thread(page.Id, new ChatThreadProps(EmptyText: "Ask anything to start.", AutomationName: "Empty"))],
            GalleryPages.Waiting => [Thread(page.Id, new ChatThreadProps(CanSend: false, Status: "working", Working: true, AutomationName: "Waiting"))],
            _ => [new Text($"The {page.Id} control has no page yet.")],
        };
    }

    private Node Thread(string key, ChatThreadProps props) => Child<IChatThreadControl, ChatThreadProps>(key, props);

    private Node SourceTable(string key) => Child<IQueryTableControl, QueryTableProps>(key, new QueryTableProps("People",
        [new("id", "Id"), new("name", "Name"), new("status", "Status")], $"{_brain}/control.sampleTableSource/{GalleryPages.SampleSourceKey}"));

    private Node Chart(string key) => new Column(
    [
        Child<ILiveChartControl, LiveChartProps>(key, new LiveChartProps("Live points")),
        this.Controls().Button("append", "Append point", icon: "plus", tone: "primary", automationName: "Append point", onClick: Sends(new GalleryAppend())),
    ]);

    private static IEnumerable<Node> EventLog(GalleryState state)
        => state.Log.Length == 0
            ? [MutedText("No signals published yet — interact with the control above to inspect live Neuron telemetry.").ToNode()]
            : state.Log.Reverse().Select(entry => HStack(Space.Sm)[
                new Badge(entry.At.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
                new Badge(entry.Control, "accent"),
                Text(entry.Signal),
                MutedText(entry.ArgsJson)
            ].ToNode());
}
