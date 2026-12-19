using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.UI;
using IntoChat.OS.Modules.UI.Controls;
using BrainTopologyNode = IntoChat.OS.Modules.Apps.BrainTopologyNode;

namespace IntoChat.OS.Apps.Gallery;

/// <summary>A page of the Gallery: a scenario or one catalog kind.</summary>
/// <param name="Id">The page id: the scenario id, or the kind (which is also the slot key of a control neuron's page).</param>
/// <param name="Title">The nav title.</param>
/// <param name="Group">Scenario, Control neuron or Data node.</param>
public sealed record GalleryPage(string Id, string Title, string Group);

/// <summary>A data node kind the Gallery shows: its wire kind, its node record type and that type's [Showcase] examples.</summary>
/// <param name="Kind">The node's <c>kind</c> discriminator, which is also its page id.</param>
/// <param name="Type">The node record type.</param>
/// <param name="Examples">Reads the type's [Showcase] examples back as nodes.</param>
public sealed record GalleryNodeKind(string Kind, Type Type, Func<IReadOnlyList<Node>> Examples);

/// <summary>The Gallery's pages: the scenarios first, then every catalog kind (control neurons and data nodes) in kind order.</summary>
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

    /// <summary>The slot key of the composer page's model picker.</summary>
    public const string ModelPicker = "model-picker";

    /// <summary>The slot key of the controlled switch on the toggle switch page.</summary>
    public const string ControlledSwitch = "toggleSwitch-controlled";

    /// <summary>The slot key of the page nav.</summary>
    public const string Nav = "nav";

    /// <summary>The key of the sample table source the table pages read.</summary>
    public const string SampleSourceKey = "gallery-samples";

    /// <summary>The child key of the query table page's table with inline rows.</summary>
    public const string InlineTable = "queryTable-inline";

    /// <summary>The key of the form page's secret field.</summary>
    public const string SecretField = "apiKey";

    /// <summary>The columns of the inline table.</summary>
    public static IReadOnlyList<QueryTableColumn> InlineColumns { get; } = [new("task", "Task"), new("owner", "Owner"), new("stage", "Stage")];

    /// <summary>The inline table's rows, keyed by task id: only these can be selected.</summary>
    public static IReadOnlyList<QueryTableRow> InlineRows { get; } =
    [
        new("notes", ["Write release notes", "Ada", "To do"]),
        new("ship", ["Ship 2.0", "Ben", "Doing"]),
        new("plan", ["Plan", "Cy", "Done"]),
        new("review", ["Review the board", "Ada", "Doing"]),
    ];

    public const string First = Message;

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

    /// <summary>The control neuron kinds, one per control contract: the contract's neuron type without "control." (control.checkBox -> checkBox).</summary>
    public static IReadOnlyList<string> NeuronKinds { get; } =
    [
        Control<IButtonControl>(),
        Control<ICheckBoxControl>(),
        Control<IToggleSwitchControl>(),
        Control<IExpanderControl>(),
        Control<ITabStripControl>(),
        Control<IComboBoxControl>(),
        Control<IListBoxControl>(),
        Control<IFormControl>(),
        Control<ILiveChartControl>(),
        Control<IQueryTableControl>(),
        Control<IKanbanControl>(),
        Control<IStepperControl>(),
        Control<ITreeControl>(),
        Control<ISliderControl>(),
        Control<IChatThreadControl>(),
        Control<IMarkdrawCanvas>(),
        Control<IDiffControl>(),
        Control<ISearchBoxControl>(),
    ];

    /// <summary>The data node kinds, each with the node type whose [Showcase] examples its page shows.</summary>
    public static IReadOnlyList<GalleryNodeKind> NodeKinds { get; } =
    [
        Node<Column>("column"),
        Node<Row>("row"),
        Node<Grid>("grid"),
        Node<SplitPane>("splitPane"),
        Node<Surface>("surface"),
        Node<Divider>("divider"),
        Node<Spacer>("spacer"),
        Node<Collection>("collection"),
        Node<Heading>("heading"),
        Node<Text>("text"),
        Node<Markdown>("markdown"),
        Node<Image>("image"),
        Node<JsonTree>("jsonTree"),
        Node<Badge>("badge"),
        Node<TagPill>("tagPill"),
        Node<KeyCap>("keyCap"),
        Node<Field>("field"),
        Node<Intent>("intent"),
        Node<Progress>("progress"),
        Node<InfoBar>("infoBar"),
        Node<Toast>("toast"),
        Node<Card>("card"),
        Node<Button>("button"),
        Node<IconButton>("iconButton"),
        Node<DataTable>("dataTable"),
        Node<Chart>("chart"),
        Node<ApprovalCardNode>("approvalCard"),
        Node<ChoiceCardNode>("choiceCard"),
        Node<DraftCardNode>("draftCard"),
        Node<RecordCardNode>("recordCard"),
        Node<SecretCardNode>("secretCard"),
        Node<JobCardNode>("jobCard"),
        Node<BrainSceneNode>("brainScene"),
        Node<NeuronRef>("neuronRef"),
        Node<AppShellNode>("appShell"),
        Node<NavItemNode>("navItem"),
        Node<StatCardNode>("statCard"),
        Node<WebBrowser>("webBrowser"),
        Node<Conversation>("conversation"),
        Node<ErrorLineNode>("errorLine"),
        Node<EmptyStateNode>("emptyState"),
        Node<MetricTileNode>("metricTile"),
        Node<AppTileNode>("appTile"),
        Node<DiffCardNode>("diffCard"),
        Node<SettingsPageNode>("settingsPage"),
        Node<SettingsSectionNode>("settingsSection"),
        Node<SettingRowNode>("settingRow"),
        Node<ThreadRowNode>("threadRow"),
        Node<MasterDetailNode>("masterDetail"),
        Node<WorkbenchPageNode>("workbenchPage"),
        Node<ActionRowNode>("actionRow"),
        Node<ErrorBoundaryNode>("errorBoundary"),
        Node<MasteryBadgeNode>("masteryBadge"),
        Node<LottieNode>("lottie"),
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

    /// <summary>Every page, in nav order.</summary>
    public static IReadOnlyList<GalleryPage> All { get; } =
    [
        .. Scenarios,
        .. NeuronKinds.Select(kind => new GalleryPage(NeuronPageId(kind), kind, ControlNeuron))
            .Concat(NodeKinds.Select(node => new GalleryPage(node.Kind, node.Kind, DataNode)))
            .OrderBy(page => page.Id, StringComparer.Ordinal),
    ];

    public static GalleryPage? Find(string? id, bool? isNeuron = null)
        => isNeuron switch
        {
            true => All.FirstOrDefault(page => page.Group == ControlNeuron && (page.Id == id || page.Title == id)),
            false => All.FirstOrDefault(page => page.Group != ControlNeuron && page.Id == id),
            null => All.FirstOrDefault(page => page.Id == id),
        };

    private static string NeuronPageId(string kind)
        => NodeKinds.Any(node => node.Kind == kind) ? BrainTopologyNode.ControlTypePrefix + kind : kind;

    private static string Control<TContract>() where TContract : IScreen
        => typeof(TContract).GetCustomAttribute<DefaultNeuronTypeAttribute>()!.Type[BrainTopologyNode.ControlTypePrefix.Length..];

    private static GalleryNodeKind Node<[DynamicallyAccessedMembers(ShowcaseMembers)] TNode>(string kind) where TNode : Node
        => new(kind, typeof(TNode), () => Examples(kind, typeof(TNode)));

    private const DynamicallyAccessedMemberTypes ShowcaseMembers = DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties;

    /// <summary>The [Showcase] examples of the data node kind <paramref name="kind"/>, or none for a kind the Gallery does not list.</summary>
    public static IReadOnlyList<Node> Examples(string kind)
        => NodeKinds.FirstOrDefault(node => node.Kind == kind) is { } node ? node.Examples() : [];

    // Each example is read back as the node: a whole node, or one property value shown as {kind, prop: value}.
    private static IReadOnlyList<Node> Examples(string kind, [DynamicallyAccessedMembers(ShowcaseMembers)] Type type)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var named = type.GetConstructors().SelectMany(ctor => ctor.GetParameters())
            .SelectMany(parameter => parameter.GetCustomAttributes<ShowcaseAttribute>().Select(showcase => (parameter.Name!, showcase)))
            .Concat(type.GetProperties().SelectMany(property => property.GetCustomAttributes<ShowcaseAttribute>().Select(showcase => (property.Name, showcase))));
        List<Node> nodes = [];
        foreach (var (name, showcase) in named)
        {
            if (!seen.Add(showcase.ExampleJson)) { continue; }
            var value = JsonNode.Parse(showcase.ExampleJson);
            var json = value is JsonObject whole && whole.ContainsKey("kind")
                ? whole
                : new JsonObject { ["kind"] = kind, [JsonNamingPolicy.CamelCase.ConvertName(name)] = value };
            if (Captured(kind, WithDefaults(type, json)) is { } captured
                && RuntimeProtocol.Deserialize(JsonElement.Parse(captured.ToJsonString()), typeof(Node)) is Node node) { nodes.Add(node); }
        }
        return nodes;
    }

    // Every command in an example (an object with a string target and signal) becomes a ShowcaseCommand to the Gallery itself carrying the
    // original signal and args: the example's made-up signals are logged instead of refused. The [Showcase] examples stay as written.
    // The serializer reads a missing constructor parameter as default(T), not its declared default: an example that leaves out
    // Enabled or Visible would come out disabled and hidden. Fill in every declared default the example does not write.
    private static JsonNode? WithDefaults([DynamicallyAccessedMembers(ShowcaseMembers)] Type type, JsonNode? json)
    {
        if (json is not JsonObject node) { return json; }
        foreach (var parameter in type.GetConstructors().SelectMany(ctor => ctor.GetParameters()))
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(parameter.Name!);
            if (parameter.HasDefaultValue && !node.ContainsKey(name) && Declared(parameter.DefaultValue) is { } declared) { node[name] = declared; }
        }
        return node;
    }

    private static JsonValue? Declared(object? value) => value switch
    {
        bool flag => JsonValue.Create(flag),
        string text => JsonValue.Create(text),
        int number => JsonValue.Create(number),
        double number => JsonValue.Create(number),
        _ => null,
    };

    private static JsonNode? Captured(string kind, JsonNode? json)
    {
        switch (json)
        {
            case JsonObject command when command["target"] is JsonValue target && target.TryGetValue<string>(out _)
                && command["signal"] is JsonValue signal && signal.TryGetValue<string>(out var alias):
                var captured = new GalleryShowcaseCommand(kind, alias, command["args"]?.ToJsonString() ?? "null");
                return new JsonObject
                {
                    ["target"] = ".",
                    ["signal"] = ShowcaseCommandSignal,
                    ["args"] = JsonSerializer.SerializeToNode(captured, GalleryJson.Default.GalleryShowcaseCommand),
                };
            case JsonObject node:
                foreach (var name in node.Select(property => property.Key).ToArray()) { node[name] = Captured(kind, node[name]?.DeepClone()); }
                return node;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++) { array[i] = Captured(kind, array[i]?.DeepClone()); }
                return array;
            default:
                return json;
        }
    }

    /// <summary>The alias of <see cref="GalleryShowcaseCommand"/>.</summary>
    public const string ShowcaseCommandSignal = "gallery.showcaseCommand";

    /// <summary>The kanban page's columns.</summary>
    public static IReadOnlyList<KanbanColumnItem> Columns { get; } = [new("todo", "To do"), new("doing", "Doing", WipLimit: 2), new("done", "Done", "check")];

    /// <summary>The kanban page's cards before any move.</summary>
    public static IReadOnlyList<KanbanCardItem> Cards { get; } =
        [new("notes", "todo", "Write release notes", Tag: "docs"), new("ship", "doing", "Ship 2.0", "Due Friday", Assignee: "Ada"), new("plan", "done", "Plan")];

    /// <summary>The cards with <paramref name="cardId"/> moved into <paramref name="columnId"/> at <paramref name="index"/> among that column's
    /// other cards (past the end appends); an unknown card leaves them as they are.</summary>
    public static KanbanCardItem[] Move(IReadOnlyList<KanbanCardItem> cards, string cardId, string columnId, int index)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.FirstOrDefault(card => card.Id == cardId) is not { } moved) { return [.. cards]; }
        List<KanbanCardItem> rest = [.. cards.Where(card => card.Id != cardId)];
        int[] inColumn = [.. rest.Select((card, at) => (card, at)).Where(entry => entry.card.ColumnId == columnId).Select(entry => entry.at)];
        var at = index < inColumn.Length ? inColumn[Math.Max(index, 0)] : inColumn.Length > 0 ? inColumn[^1] + 1 : rest.Count;
        rest.Insert(at, moved with { ColumnId = columnId });
        return [.. rest];
    }

    /// <summary>The points the live chart pages start with (fixed event ids, so writing them again is ignored while the chart holds them).</summary>
    public static IReadOnlyList<LivePoint> ChartSeed { get; } = [new("seed-1", "Mon", 40), new("seed-2", "Tue", 65), new("seed-3", "Wed", 52)];

    /// <summary>The messages a scenario page writes into its chat thread when shown (idempotent by id), or none.</summary>
    public static IReadOnlyList<ThreadMessage> Seed(string page) => page switch
    {
        Message =>
        [
            new("m1", "user", "What's on my calendar today?"),
            new("m2", "assistant", "Two meetings: design review at 10:00 and a 1:1 at 15:30.") { Model = "Claude Sonnet" },
        ],
        FailedReply =>
        [
            new("f1", "user", "Summarise my week"),
            new("f2", "assistant", "", "failed") { Failure = "The model did not answer." },
        ],
        CardInChat =>
        [
            new("c1", "user", "How did the week go?"),
            new("c2", "assistant", "Here is the weekly report.")
            {
                Cards = [new Card("Weekly report", "Five tasks closed, two open.", [new Progress("Done", 0.7)])],
            },
        ],
        ActivityRow =>
        [
            new("a1", "user", "Find the Q3 report"),
            new("a2", "assistant", "Found it in Documents.")
            {
                Activities = [new ActivityNode("s1", "Searched files", "done", "3 matches"), new ActivityNode("s2", "Read report-q3.pdf", "done")],
            },
        ],
        Composer => [new("p1", "assistant", "Pick a model, then write a message.")],
        Waiting =>
        [
            new("w1", "user", "Draft a reply to Ana"),
            new("w2", "assistant", "", "running"),
        ],
        _ => [],
    };

    /// <summary>The next sample point the Append button adds.</summary>
    public static LivePoint Point(int number)
        => new(string.Create(CultureInfo.InvariantCulture, $"gallery-{number}"), string.Create(CultureInfo.InvariantCulture, $"#{number}"), (number * 37 % 90) + 10);
}
