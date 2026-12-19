using DigitalBrain.UI;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Gallery;

internal static class GalleryControlPages
{
    internal static IEnumerable<Node> RenderControlPage(GalleryApp app, ScreenControlKit ui, GalleryPage page, GalleryState state, string brain) => page.Id switch
    {
        "control.button" => [RenderButtonShowcase(ui)],
        "checkBox" => [app.ChildControl<ICheckBoxControl, CheckBoxProps>("checkBox", new CheckBoxProps("Remember me"))],
        "toggleSwitch" => RenderToggleShowcase(app, ui, state),
        "expander" => [app.ChildControl<IExpanderControl, ExpanderProps>("expander", new ExpanderProps("Details", [new Text("Shown while expanded.")]))],
        "tabStrip" => [app.ChildControl<ITabStripControl, TabStripProps>("tabStrip", new TabStripProps([new("home", "Home", Icon: "home"), new("files", "Files", Icon: "folder", Badge: "12"), new("share", "Share", Icon: "share-2")]))],
        "comboBox" => [app.ChildControl<IComboBoxControl, ComboBoxProps>("comboBox", new ComboBoxProps("Theme", [new("light", "Light", Subtitle: "Warm daylight paper surface"), new("dark", "Dark", Subtitle: "High-contrast warm dark ink"), new("auto", "Auto", Subtitle: "Follow OS appearance schedule")]))],
        "listBox" => [app.ChildControl<IListBoxControl, ListBoxProps>("listBox", new ListBoxProps([new("ana", "Ana", "Design Lead · PhotoCraft", Group: "Creative Studio", Icon: "artcraft:photocraft", Badge: "Online", BadgeTone: "done"), new("ben", "Ben", "Distributed Systems · .NET Aspire", Group: "Engineering", Icon: "brand:aspire", Badge: "Installed", BadgeTone: "accent"), new("cy", "Cy", "Skill Authoring", Group: "Engineering", Icon: "sparkles", Badge: "v2.1")], ShowAppIcons: true))],
        "form" => [app.ChildControl<IFormControl, FormProps>("form", new FormProps([new FormInput("name", "Name", Placeholder: "Your name", MaxLength: 40), new FormInput("age", "Age", FormFieldKind.Number), new FormInput("bio", "Bio", FormFieldKind.Multiline), new FormInput(GalleryPages.SecretField, "API key", FormFieldKind.Secret, Placeholder: "Stored in your vault; only its reference is sent")], "Save"))],
        "liveChart" or GalleryPages.LiveChart => [Chart(app, ui, page.Id)],
        "queryTable" => [SourceTable(app, page.Id, brain), new Text("Inline rows: the app gives the rows, the person selects one."), app.ChildControl<IQueryTableControl, QueryTableProps>(GalleryPages.InlineTable, new QueryTableProps("Release tasks", GalleryPages.InlineColumns, Rows: GalleryPages.InlineRows, AutomationName: "Release tasks"))],
        GalleryPages.TableQuery => [SourceTable(app, page.Id, brain)],
        "kanban" => [app.ChildControl<IKanbanControl, KanbanProps>("kanban", new KanbanProps("Release", GalleryPages.Columns, state.Cards, AutomationName: "Release board"))],
        "stepper" => [app.ChildControl<IStepperControl, StepperProps>("stepper", new StepperProps([new("plan", "Plan", StepperStatus.Done), new("build", "Build", StepperStatus.Active, "Compiling"), new("ship", "Ship")], "Release"))],
        "tree" => [app.ChildControl<ITreeControl, TreeProps>("tree", new TreeProps([new("src", "src", IsFolder: true), new("app", "app.cs", "src"), new("docs", "docs", IsFolder: true), new("guide", "guide.md", "docs"), new("readme", "README.md")], AutomationName: "Files"))],
        "slider" => [app.ChildControl<ISliderControl, SliderProps>("slider", new SliderProps("Volume", 0, 100, 5, "%"))],
        "searchBox" => [app.ChildControl<ISearchBoxControl, SearchBoxProps>("searchBox", new SearchBoxProps("Filter skills, apps, or neurons…"))],
        "canvas" => [app.ChildControl<IMarkdrawCanvas, CanvasProps>("canvas", new CanvasProps("System Architecture", "/work/architecture.markdraw"))],
        "codeDiff" => [app.ChildControl<IDiffControl, CodeDiffProps>("codeDiff", new CodeDiffProps("Code Diff"))],
        "chatThread" or GalleryPages.Message or GalleryPages.FailedReply or GalleryPages.CardInChat or GalleryPages.ActivityRow or GalleryPages.Composer or GalleryPages.Empty or GalleryPages.Waiting
            => RenderChatScenario(app, page.Id, state),
        _ => [new Text($"The {page.Id} control has no page yet.")],
    };

    private static Node RenderButtonShowcase(ScreenControlKit ui) => VStack(Space.Md)[
        HStack(Space.Sm)[
            ui.ControlsButton("control.button", "Send", tone: "primary", icon: "send", variant: ButtonVariant.Primary, shortcut: "⌘↵"),
            ui.Button("btn-secondary", "Secondary", icon: "sparkles", variant: ButtonVariant.Secondary),
            ui.Button("btn-soft", "Soft Accent", icon: "layers", variant: ButtonVariant.Soft),
            ui.Button("btn-ghost", "Ghost", icon: "wand-sparkles", variant: ButtonVariant.Ghost),
            ui.Button("btn-danger", "Delete", icon: "trash-2", variant: ButtonVariant.DangerSecondary),
            ui.Button("btn-danger-solid", "Purge", icon: "flame", variant: ButtonVariant.DangerPrimary)
        ],
        HStack(Space.Sm)[
            ui.Button("btn-sm", "Compact Sm (30px)", size: ControlSize.Sm, variant: ButtonVariant.Secondary),
            ui.Button("btn-md", "Standard Md (36px)", size: ControlSize.Md, variant: ButtonVariant.Secondary),
            ui.Button("btn-lg", "Hero Lg (40px)", size: ControlSize.Lg, variant: ButtonVariant.Primary, shortcut: "⌘K"),
            ui.Button("btn-loading", "Syncing FigCraft", variant: ButtonVariant.Soft, loading: true),
            ui.Button("btn-disabled", "Guarded", variant: ButtonVariant.Secondary, enabled: false, tooltip: "Requires owner capability approval")
        ]
    ].ToNode();

    private static Node ControlsButton(this ScreenControlKit _, string key, string label, string tone, string icon, ButtonVariant variant, string shortcut)
        => new NeuronRef(DefaultNeuronTypeAttribute.Of(typeof(IButtonControl))!, key, new ButtonProps(label, Tone: tone, Icon: icon, Variant: variant, Shortcut: shortcut));

    private static IEnumerable<Node> RenderToggleShowcase(GalleryApp app, ScreenControlKit ui, GalleryState state) =>
    [
        app.ChildControl<IToggleSwitchControl, ToggleSwitchProps>("toggleSwitch", new ToggleSwitchProps("Wi-Fi (uncontrolled: the switch keeps its value)", "On", "Off")),
        app.ChildControl<IToggleSwitchControl, ToggleSwitchProps>(GalleryPages.ControlledSwitch, new ToggleSwitchProps("Controlled: the Gallery owns this value", "On", "Off", IsOn: state.ControlledOn)),
        ui.Toggle("toggle-locked", "Vault Encryption (Locked by OS policy)", isOn: true, locked: true, lockedReason: "Enforced by DigitalBrain hardware enclave"),
        new Text(state.ControlledOn ? "The Gallery stored: on" : "The Gallery stored: off"),
    ];

    private static IEnumerable<Node> RenderChatScenario(GalleryApp app, string pageId, GalleryState state) => pageId switch
    {
        "chatThread" => [app.ChildControl<IChatThreadControl, ChatThreadProps>("chatThread", new ChatThreadProps("Write a message", AutomationName: "Chat thread"))],
        GalleryPages.Message => [app.ChildControl<IChatThreadControl, ChatThreadProps>(pageId, new ChatThreadProps(AutomationName: "Message"))],
        GalleryPages.FailedReply => [app.ChildControl<IChatThreadControl, ChatThreadProps>(pageId, new ChatThreadProps(Status: "failed", AutomationName: "Failed reply"))],
        GalleryPages.CardInChat => [app.ChildControl<IChatThreadControl, ChatThreadProps>(pageId, new ChatThreadProps(AutomationName: "Card in chat"))],
        GalleryPages.ActivityRow => [app.ChildControl<IChatThreadControl, ChatThreadProps>(pageId, new ChatThreadProps(AutomationName: "Activity row"))],
        GalleryPages.Composer =>
        [
            app.ChildControl<IComboBoxControl, ComboBoxProps>(GalleryPages.ModelPicker, new ComboBoxProps("Model", GalleryPages.Models)),
            app.ChildControl<IChatThreadControl, ChatThreadProps>(pageId, new ChatThreadProps("Message the model", ActiveModelLabel: GalleryPages.Models.First(model => model.Id == state.Model).Label, AutomationName: "Composer")),
        ],
        GalleryPages.Empty => [app.ChildControl<IChatThreadControl, ChatThreadProps>(pageId, new ChatThreadProps(EmptyText: "Ask anything to start.", AutomationName: "Empty"))],
        _ => [app.ChildControl<IChatThreadControl, ChatThreadProps>(pageId, new ChatThreadProps(CanSend: false, Status: "working", Working: true, AutomationName: "Waiting"))],
    };

    private static Node SourceTable(GalleryApp app, string key, string brain) => app.ChildControl<IQueryTableControl, QueryTableProps>(
        key,
        new QueryTableProps("People", [new("id", "Id"), new("name", "Name"), new("status", "Status")], $"{brain}/control.sampleTableSource/{GalleryPages.SampleSourceKey}"));

    private static Node Chart(GalleryApp app, ScreenControlKit ui, string key) => new Column(
    [
        app.ChildControl<ILiveChartControl, LiveChartProps>(key, new LiveChartProps("Live points")),
        ui.Button("append", "Append point", icon: "plus", tone: "primary", automationName: "Append point", onClick: app.SendSignal(new GalleryAppend())),
    ]);
}
