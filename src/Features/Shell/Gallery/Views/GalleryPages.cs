using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.UI.Controls;
using BrainTopologyNode = IntoChat.OS.Modules.Apps.BrainTopologyNode;

namespace IntoChat.OS.Apps.Gallery;

public sealed record GalleryPage(string Id, string Title, string Group);

public sealed record GalleryNodeKind(string Kind, Type Type, Func<IReadOnlyList<Node>> Examples);

public static class GalleryPages
{
    public const string Scenario = "Scenarios";
    public const string ControlNeuron = "Controls";
    public const string DataNode = "Data nodes";

    public const string Message = "message";
    public const string FailedReply = "failed-reply";
    public const string CardInChat = "card-in-chat";
    public const string ActivityRow = "activity-row";
    public const string Composer = "composer";
    public const string Empty = "empty";
    public const string Waiting = "waiting";
    public const string LiveChart = "live-chart";
    public const string TableQuery = "table-query";
    public const string ModelPicker = "model-picker";
    public const string ControlledSwitch = "toggleSwitch-controlled";
    public const string Nav = "nav";
    public const string SampleSourceKey = "gallery-samples";
    public const string InlineTable = "queryTable-inline";
    public const string SecretField = "apiKey";
    public const string First = Message;
    public const string ShowcaseCommandSignal = "gallery.showcaseCommand";

    public static IReadOnlyList<QueryTableColumn> InlineColumns { get; } = [new("task", "Task"), new("owner", "Owner"), new("stage", "Stage")];

    public static IReadOnlyList<QueryTableRow> InlineRows { get; } =
    [
        new("notes", ["Write release notes", "Ada", "To do"]),
        new("ship", ["Ship 2.0", "Ben", "Doing"]),
        new("plan", ["Plan", "Cy", "Done"]),
        new("review", ["Review the board", "Ada", "Doing"]),
    ];

    public static IReadOnlyList<ComboBoxOption> Models { get; } =
        [new("sonnet", "Claude Sonnet"), new("haiku", "Claude Haiku"), new("local", "Local model")];

    public static IReadOnlyList<GalleryPage> Scenarios { get; } =
    [
        new(Message, "Message", Scenario),
        new(FailedReply, "Failed reply", Scenario),
        new(CardInChat, "Card in chat", Scenario),
        new(ActivityRow, "Activity row", Scenario),
        new(Composer, "Composer with model picker", Scenario),
        new(Empty, "Empty", Scenario),
        new(Waiting, "Waiting", Scenario),
        new(LiveChart, "Live chart", Scenario),
        new(TableQuery, "Table query", Scenario),
    ];

    public static IReadOnlyList<string> NeuronKinds { get; } =
    [
        Control<IButtonControl>(), Control<ICheckBoxControl>(), Control<IToggleSwitchControl>(), Control<IExpanderControl>(),
        Control<ITabStripControl>(), Control<IComboBoxControl>(), Control<IListBoxControl>(), Control<IFormControl>(),
        Control<ILiveChartControl>(), Control<IQueryTableControl>(), Control<IKanbanControl>(), Control<IStepperControl>(),
        Control<ITreeControl>(), Control<ISliderControl>(), Control<IChatThreadControl>(), Control<IMarkdrawCanvas>(),
        Control<IDiffControl>(), Control<ISearchBoxControl>(),
    ];

    public static IReadOnlyList<GalleryNodeKind> NodeKinds { get; } =
    [
        Node<Column>("column"), Node<Row>("row"), Node<Grid>("grid"), Node<SplitPane>("splitPane"),
        Node<Surface>("surface"), Node<Divider>("divider"), Node<Spacer>("spacer"), Node<Collection>("collection"),
        Node<Heading>("heading"), Node<Text>("text"), Node<Markdown>("markdown"), Node<Image>("image"),
        Node<JsonTree>("jsonTree"), Node<Badge>("badge"), Node<TagPill>("tagPill"), Node<KeyCap>("keyCap"),
        Node<Field>("field"), Node<Intent>("intent"), Node<Progress>("progress"), Node<InfoBar>("infoBar"),
        Node<Toast>("toast"), Node<Card>("card"), Node<Button>("button"), Node<IconButton>("iconButton"),
        Node<DataTable>("dataTable"), Node<Chart>("chart"), Node<ApprovalCardNode>("approvalCard"),
        Node<ChoiceCardNode>("choiceCard"), Node<DraftCardNode>("draftCard"), Node<RecordCardNode>("recordCard"),
        Node<SecretCardNode>("secretCard"), Node<JobCardNode>("jobCard"), Node<BrainSceneNode>("brainScene"),
        Node<NeuronRef>("neuronRef"), Node<AppShellNode>("appShell"), Node<NavItemNode>("navItem"),
        Node<StatCardNode>("statCard"), Node<WebBrowser>("webBrowser"), Node<Conversation>("conversation"),
        Node<ErrorLineNode>("errorLine"), Node<EmptyStateNode>("emptyState"), Node<MetricTileNode>("metricTile"),
        Node<AppTileNode>("appTile"), Node<DiffCardNode>("diffCard"), Node<SettingsPageNode>("settingsPage"),
        Node<SettingsSectionNode>("settingsSection"), Node<SettingRowNode>("settingRow"), Node<ThreadRowNode>("threadRow"),
        Node<MasterDetailNode>("masterDetail"), Node<WorkbenchPageNode>("workbenchPage"), Node<ActionRowNode>("actionRow"),
        Node<ErrorBoundaryNode>("errorBoundary"), Node<MasteryBadgeNode>("masteryBadge"), Node<LottieNode>("lottie"),
        Node<CodeBlockNode>("codeBlock"),
        Node<DigitalBrain.UI.Controls.ButtonView>("buttonControlView"),
        Node<DigitalBrain.UI.Controls.CheckBoxView>("checkBoxView"),
        Node<DigitalBrain.UI.Controls.ToggleSwitchView>("toggleSwitchView"),
        Node<DigitalBrain.UI.Controls.ExpanderView>("expanderView"),
        Node<DigitalBrain.UI.Controls.TabStripView>("tabStripView"),
        Node<DigitalBrain.UI.Controls.ComboBoxView>("comboBoxView"),
        Node<DigitalBrain.UI.Controls.FormView>("formView"),
        Node<DigitalBrain.UI.Controls.LiveChartView>("liveChartView"),
        Node<DigitalBrain.UI.Controls.ChatThreadView>("chatThreadView"),
        Node<DigitalBrain.UI.Controls.QueryTableView>("queryTableView"),
        Node<DigitalBrain.UI.Controls.ListBoxView>("listBoxView"),
        Node<DigitalBrain.UI.Controls.KanbanView>("kanbanView"),
        Node<DigitalBrain.UI.Controls.StepperView>("stepperView"),
        Node<DigitalBrain.UI.Controls.TreeView>("treeView"),
        Node<DigitalBrain.UI.Controls.SliderView>("sliderView"),
        Node<DigitalBrain.UI.Controls.CanvasView>("canvasView"),
        Node<DigitalBrain.UI.Controls.CodeDiffView>("codeDiffView"),
        Node<DigitalBrain.UI.Controls.SearchBoxView>("searchBoxView"),
    ];

    public static IReadOnlyList<GalleryPage> All { get; } =
    [
        .. Scenarios,
        .. NeuronKinds.Select(kind => new GalleryPage(NeuronPageId(kind), kind, ControlNeuron))
            .Concat(NodeKinds.Select(node => new GalleryPage(node.Kind, node.Kind, DataNode)))
            .OrderBy(page => page.Id, StringComparer.Ordinal),
    ];

    public static GalleryPage? Find(string? id, bool? isNeuron = null) => isNeuron switch
    {
        true => All.FirstOrDefault(page => page.Group == ControlNeuron && (page.Id == id || page.Title == id)),
        false => All.FirstOrDefault(page => page.Group != ControlNeuron && page.Id == id),
        null => All.FirstOrDefault(page => page.Id == id),
    };

    private static string NeuronPageId(string kind)
        => NodeKinds.Any(node => node.Kind == kind) ? BrainTopologyNode.ControlTypePrefix + kind : kind;

    private static string Control<TContract>() where TContract : IScreen
        => (DefaultNeuronTypeAttribute.Of(typeof(TContract))
            ?? throw new InvalidOperationException($"Missing DefaultNeuronTypeAttribute on {typeof(TContract).Name}."))[BrainTopologyNode.ControlTypePrefix.Length..];

    private static GalleryNodeKind Node<[DynamicallyAccessedMembers(GalleryShowcaseExamples.ShowcaseMembers)] TNode>(string kind)
        where TNode : Node
        => new(kind, typeof(TNode), () => GalleryShowcaseExamples.ReadExamples(kind, typeof(TNode)));

    public static IReadOnlyList<Node> Examples(string kind)
        => NodeKinds.FirstOrDefault(node => node.Kind == kind) is { } node ? node.Examples() : [];

    public static IReadOnlyList<KanbanColumnItem> Columns { get; } =
        [new("todo", "To do"), new("doing", "Doing", WipLimit: 2), new("done", "Done", "check")];

    public static IReadOnlyList<KanbanCardItem> Cards { get; } =
        [new("notes", "todo", "Write release notes", Tag: "docs"), new("ship", "doing", "Ship 2.0", "Due Friday", Assignee: "Ada"), new("plan", "done", "Plan")];

    public static KanbanCardItem[] Move(IReadOnlyList<KanbanCardItem> cards, string cardId, string columnId, int index)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.FirstOrDefault(card => card.Id == cardId) is not { } moved)
        {
            return [.. cards];
        }

        List<KanbanCardItem> rest = [.. cards.Where(card => card.Id != cardId)];
        int[] inColumn = [.. rest.Select((card, at) => (card, at)).Where(entry => entry.card.ColumnId == columnId).Select(entry => entry.at)];
        var at = index < inColumn.Length ? inColumn[Math.Max(index, 0)] : inColumn.Length > 0 ? inColumn[^1] + 1 : rest.Count;
        rest.Insert(at, moved with { ColumnId = columnId });
        return [.. rest];
    }

    public static IReadOnlyList<LivePoint> ChartSeed { get; } = [new("seed-1", "Mon", 40), new("seed-2", "Tue", 65), new("seed-3", "Wed", 52)];

    public static IReadOnlyList<ThreadMessage> Seed(string page) => page switch
    {
        Message => [new("m1", "user", "What's on my calendar today?"), new("m2", "assistant", "Two meetings: design review at 10:00 and a 1:1 at 15:30.") { Model = "Claude Sonnet" }],
        FailedReply => [new("f1", "user", "Summarise my week"), new("f2", "assistant", "", "failed") { Failure = "The model did not answer." }],
        CardInChat => [new("c1", "user", "How did the week go?"), new("c2", "assistant", "Here is the weekly report.") { Cards = [new Card("Weekly report", "Five tasks closed, two open.", [new Progress("Done", 0.7)])] }],
        ActivityRow => [new("a1", "user", "Find the Q3 report"), new("a2", "assistant", "Found it in Documents.") { Activities = [new ActivityNode("s1", "Searched files", "done", "3 matches"), new ActivityNode("s2", "Read report-q3.pdf", "done")] }],
        Composer => [new("p1", "assistant", "Pick a model, then write a message.")],
        Waiting => [new("w1", "user", "Draft a reply to Ana"), new("w2", "assistant", "", "running")],
        _ => [],
    };

    public static LivePoint Point(int number)
        => new(string.Create(CultureInfo.InvariantCulture, $"gallery-{number}"), string.Create(CultureInfo.InvariantCulture, $"#{number}"), (number * 37 % 90) + 10);
}
