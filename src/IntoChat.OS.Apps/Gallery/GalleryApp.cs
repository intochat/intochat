/*
# UI Gallery
Role: Default
Shipped: true
Operations: open, append, showcaseCommand

The one showcase: working, clickable prototypes of every control.* control and every data node, one page per catalog kind and a page
per chat scenario. Control kinds are real children (child key = the kind); data node kinds are drawn inline from their [Showcase]
examples. The app follows every child's facts and keeps the last 50 in an event log shown on every page: the visible proof each control
signals. Controls are uncontrolled (they keep their own state) except the switch labelled as controlled, whose value the app owns, and
the kanban board, whose cards the app owns: a move the board signals lands in the app's state and the board is drawn again with the card
moved. The query table page shows a table read from a source and one with inline rows the person can select; the form page has a secret
field, which the client stores in the vault and submits only as a reference.
*/
using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Log;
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

[Neuron("app.gallery")]
[Screen("app.gallery", Title = "UI Gallery", Icon = "layout-grid", Category = "Developer")]
public sealed class GalleryApp : AggregateScreen<GalleryState>
{
    public const string AppName = "gallery";

    private readonly ILogger _logger;
    private string _brain = "preview";

    public GalleryApp() : this(logger: null) { }

    [ActivatorUtilitiesConstructor]
    public GalleryApp(ILogger<GalleryApp>? logger = null)
    {
        _logger = (ILogger?)logger ?? NullLogger<GalleryApp>.Instance;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<GalleryApp>(
        AppName,
        "4.0.0",
        description: "Working prototypes of every control and data node, with a log of the facts they publish.",
        operations:
        [
            new("open", "Show the page the input names: a scenario id or a catalog kind (the first scenario when empty or unknown)."),
            new("append", "Append the next sample point to the live chart the current page shows."),
            new("showcaseCommand", "Log a command a data node example sent (its kind, signal and args)."),
        ],
        sideWidth: 268d,
        toolbar: [new("open", Icon: "widgets", Label: "Home")]);

    public new GalleryState State => base.State;

    protected override string Title => "UI Gallery";

    /// <summary>The view of the current state, as the screen draws it.</summary>
    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        _brain = Id.Brain.Value;
        await base.OnActivate(cancellationToken);
        await SyncDensityFromSettingsAsync(cancellationToken);
        await FollowChild<IListBoxControl, SelectionChanged>(GalleryPages.Nav);
        await FollowChild<IButtonControl, Clicked>("control.button");
        await FollowChild<ICheckBoxControl, Toggled>("checkBox");
        await FollowChild<IToggleSwitchControl, Toggled>("toggleSwitch");
        await FollowChild<IToggleSwitchControl, Toggled>(GalleryPages.ControlledSwitch);
        await FollowChild<IExpanderControl, Expanded>("expander");
        await FollowChild<ITabStripControl, SelectionChanged>("tabStrip");
        await FollowChild<IComboBoxControl, SelectionChanged>("comboBox");
        await FollowChild<IComboBoxControl, SelectionChanged>(GalleryPages.ModelPicker);
        await FollowChild<IListBoxControl, SelectionChanged>("listBox");
        await FollowChild<IFormControl, Submitted>("form");
        await FollowChild<ILiveChartControl, ChartChanged>("liveChart");
        await FollowChild<ILiveChartControl, ChartChanged>(GalleryPages.LiveChart);
        await FollowChild<IQueryTableControl, TableChanged>("queryTable");
        await FollowChild<IQueryTableControl, TableChanged>(GalleryPages.TableQuery);
        await FollowChild<IQueryTableControl, TableChanged>(GalleryPages.InlineTable);
        await FollowChild<IQueryTableControl, RowSelected>(GalleryPages.InlineTable);
        await FollowChild<IKanbanControl, SelectionChanged>("kanban");
        await FollowChild<IKanbanControl, CardMoved>("kanban");
        await FollowChild<IStepperControl, SelectionChanged>("stepper");
        await FollowChild<ITreeControl, SelectionChanged>("tree");
        await FollowChild<ITreeControl, NodeExpanded>("tree");
        await FollowChild<ISliderControl, ValueChanged>("slider");
        await FollowChild<IMarkdrawCanvas, CanvasElementAdded>("canvas");
        await FollowChild<IMarkdrawCanvas, CanvasEdgeConnected>("canvas");
        await FollowChild<IMarkdrawCanvas, CanvasElementUpdated>("canvas");
        await FollowChild<IMarkdrawCanvas, CanvasSceneImported>("canvas");
        await FollowChild<IMarkdrawCanvas, CanvasCleared>("canvas");
        await FollowChild<IMarkdrawCanvas, SelectionChanged>("canvas");
        await FollowChild<IDiffControl, DiffUpdated>("codeDiff");
        await FollowChild<IDiffControl, DiffCommentAdded>("codeDiff");
        await FollowChild<ISearchBoxControl, Searched>("searchBox");
        foreach (var thread in ThreadSlots)
        {
            await FollowChild<IChatThreadControl, MessageAppended>(thread);
            await FollowChild<IChatThreadControl, MessageUpdated>(thread);
            await FollowChild<IChatThreadControl, RetryRequested>(thread);
            await FollowChild<IChatThreadControl, Submitted>(thread);
            await FollowChild<IChatThreadControl, StopRequested>(thread);
        }
    }

    private static readonly string[] ThreadSlots =
        ["chatThread", GalleryPages.Message, GalleryPages.FailedReply, GalleryPages.CardInChat, GalleryPages.ActivityRow, GalleryPages.Composer, GalleryPages.Empty, GalleryPages.Waiting];

    [On]
    public Task Open(GalleryOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ShowPage(GalleryPages.Find(request.Page)?.Id ?? GalleryPages.First, State);
    }

    [On]
    public async Task Append(GalleryAppend request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var chart = State.Page switch { "liveChart" => "liveChart", GalleryPages.LiveChart => GalleryPages.LiveChart, _ => null };
        if (chart is null) { return; }
        var number = State.Appended + 1;
        await Show(State with { Appended = number });
        await SendTo(chart, new Append(GalleryPages.Point(number)));
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var logged = Log(changed);
        return SignalChild switch
        {
            GalleryPages.Nav when GalleryPages.Find(changed.Id) is { } page => ShowPage(page.Id, logged),
            GalleryPages.ModelPicker when GalleryPages.Models.Any(model => model.Id == changed.Id) => Show(logged with { Model = changed.Id }),
            _ => Show(logged),
        };
    }

    [On]
    public Task OnToggled(Toggled toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        var logged = Log(toggled);
        return Show(SignalChild == GalleryPages.ControlledSwitch ? logged with { ControlledOn = toggled.IsOn } : logged);
    }

    [On]
    public Task FilterNav(GalleryFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return Show(State with { SearchQuery = filter.Value ?? string.Empty });
    }

    [On]
    public Task ClearEventLog(GalleryClearLog clear)
    {
        ArgumentNullException.ThrowIfNull(clear);
        return Show(State with { Log = [] });
    }

    [On]
    public async Task SetDensity(GallerySetDensity request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalized = NormalizeDensity(request.Density);
        await Show(State with { Density = normalized });
        await ApplyBrainDensityAsync(normalized);
    }

    private static string NormalizeDensity(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "compact" => "compact",
        "spacious" => "spacious",
        _ => "comfortable",
    };

    private async Task SyncDensityFromSettingsAsync(CancellationToken cancellationToken)
    {
        var settingsId = new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey);
        if (!Implements<IUserSettings>(settingsId))
        {
            return;
        }

        try
        {
            var stored = await Get<IUserSettings>(settingsId).Read();
            var density = NormalizeDensity(AppearanceSettingsMapping.From(stored).Density);
            if (!string.Equals(State.Density, density, StringComparison.Ordinal))
            {
                await Show(State with { Density = density });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = cancellationToken;
            _logger.LogSwallowed(ex, "reading stored OS density for Gallery preview");
        }
    }

    private async Task ApplyBrainDensityAsync(string density)
    {
        var appearanceId = new NeuronId(Id.Brain, "os.appearance", IAppearanceSettings.DefaultKey);
        if (Implements<IAppearanceSettings>(appearanceId))
        {
            try
            {
                var resolver = Get<IAppearanceSettings>(appearanceId);
                var current = await resolver.Read();
                await resolver.Apply(current with { Density = density });
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogSwallowed(ex, "applying OS density via IAppearanceSettings");
            }
        }

        var settingsId = new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey);
        if (Implements<IUserSettings>(settingsId))
        {
            try
            {
                await Get<IUserSettings>(settingsId).SetVariable(AppearanceSettingsKeys.Density, density);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogSwallowed(ex, "writing OS density variable to os.settings");
            }
        }
    }

    [On]
    public Task ShowcaseCommand(GalleryShowcaseCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Show(State.Logged(new GalleryEvent(command.Kind ?? "(example)", command.OriginalSignal ?? "", command.ArgsJson ?? "null", Context.Time.GetUtcNow())));
    }

    [On]
    public Task OnCardMoved(CardMoved moved)
    {
        ArgumentNullException.ThrowIfNull(moved);
        return Show(Log(moved) with { Cards = GalleryPages.Move(State.Cards, moved.CardId, moved.ColumnId, moved.Index) });
    }

    [On] public Task OnExpanded(Expanded expanded) => Show(Log(expanded));
    [On] public Task OnNodeExpanded(NodeExpanded expanded) => Show(Log(expanded));
    [On] public Task OnValueChanged(ValueChanged changed) => Show(Log(changed));
    [On] public Task OnSubmitted(Submitted submitted) => Show(Log(submitted));
    [On] public Task OnChartChanged(ChartChanged changed) => Show(Log(changed));
    [On] public Task OnTableChanged(TableChanged changed) => Show(Log(changed));
    [On] public Task OnRowSelected(RowSelected selected) => Show(Log(selected));
    [On] public Task OnMessageAppended(MessageAppended appended) => Show(Log(appended));
    [On] public Task OnMessageUpdated(MessageUpdated updated) => Show(Log(updated));
    [On] public Task OnRetryRequested(RetryRequested requested) => Show(Log(requested));
    [On] public Task OnStopRequested(StopRequested requested) => Show(Log(requested));
    [On] public Task OnClicked(Clicked clicked) => Show(Log(clicked));
    [On] public Task OnCanvasElementAdded(CanvasElementAdded added) => Show(Log(added));
    [On] public Task OnCanvasEdgeConnected(CanvasEdgeConnected connected) => Show(Log(connected));
    [On] public Task OnCanvasElementUpdated(CanvasElementUpdated updated) => Show(Log(updated));
    [On] public Task OnCanvasSceneImported(CanvasSceneImported imported) => Show(Log(imported));
    [On] public Task OnCanvasCleared(CanvasCleared cleared) => Show(Log(cleared));
    [On] public Task OnDiffUpdated(DiffUpdated updated) => Show(Log(updated));
    [On] public Task OnDiffCommentAdded(DiffCommentAdded added) => Show(Log(added));
    [On] public Task OnSearched(Searched searched) => Show(Log(searched));

    private GalleryState Log<TSignal>(TSignal signal) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        return State.Logged(new GalleryEvent(SignalChild ?? "(outside)", AliasOf(typeof(TSignal)),
            RuntimeProtocol.SerializeToElement(signal, typeof(TSignal)).GetRawText(), Context.Time.GetUtcNow()));
    }

    // Shows a page; a scenario page then writes its sample messages into its chat thread (idempotent by id, so every show is safe).
    private async Task ShowPage(string page, GalleryState basis)
    {
        await Show(basis with { Page = page });
        if (GalleryPages.Seed(page) is { Count: > 0 } seed) { await SendTo(page, new ImportMessages(seed)); }
        // A chart starts with a few points: the chart ignores an event id it holds, so a later show (or one after Append) adds nothing.
        if (page is "liveChart" or GalleryPages.LiveChart)
        {
            foreach (var point in GalleryPages.ChartSeed) { await SendTo(page, new Append(point)); }
        }
    }

    private static string AliasOf(Type signal) => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<SignalAttribute>(signal)!.Alias;

    private Task SendTo<TCommand>(string slot, TCommand command) where TCommand : Signal
        => Send(new Command(slot, AliasOf(typeof(TCommand)), RuntimeProtocol.SerializeToElement(command, typeof(TCommand))));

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
            .Tooltip("Open /work/design/intochat-ui-kit.figcraft (synced with E:\\intochat\\design\\intochat-ui-kit.figcraft)")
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
        var densityToolbar = HStack(Space.Sm, [
            MutedText("OS Density").ToNode(),
            .. densityChoices.Select(choice => ui.Button(
                $"gallery-density-{choice.Id}",
                $"{choice.Label} · {choice.Meta}",
                compact: true,
                variant: activeDensity == choice.Id ? ButtonVariant.Soft : ButtonVariant.Ghost,
                size: ControlSize.Sm,
                onClick: Sends(new GallerySetDensity(choice.Id)))),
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
