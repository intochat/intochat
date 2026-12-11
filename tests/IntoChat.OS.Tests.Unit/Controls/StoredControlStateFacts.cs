using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.UI.Controls;

namespace IntoChat.OS.Apps.Tests.Unit.Controls;

// Stored control state is keyed by the neuron type id (control.*) and holds the plain state record as JSON. Each row is the JSON a
// brain holds today for that type; a control that moves assembly or namespace still reads it, so a person's checked box, selected
// tab, submitted form or chat history survives the move.
public sealed class StoredControlStateFacts
{
    public static TheoryData<string> TypeIds => [.. Rows.Keys];

    private static readonly IReadOnlyDictionary<string, (Type Neuron, string Json, Action<Node> Check)> Rows =
        new Dictionary<string, (Type, string, Action<Node>)>(StringComparer.Ordinal)
        {
            ["control.button"] = (typeof(ButtonNeuron), """{"clickCount":3}""", node => Assert.Equal(3, Assert.IsType<ButtonView>(node).ClickCount)),
            ["control.checkBox"] = (typeof(CheckBoxNeuron), """{"isOn":true}""", node => Assert.True(Assert.IsType<CheckBoxView>(node).IsOn)),
            ["control.toggleSwitch"] = (typeof(ToggleSwitchNeuron), """{"isOn":true}""", node => Assert.True(Assert.IsType<ToggleSwitchView>(node).IsOn)),
            ["control.expander"] = (typeof(ExpanderNeuron), """{"isExpanded":true}""", node => Assert.True(Assert.IsType<ExpanderView>(node).IsExpanded)),
            ["control.tabStrip"] = (typeof(TabStripNeuron), """{"selectedId":"files"}""", node => Assert.Equal("files", Assert.IsType<TabStripView>(node).SelectedId)),
            ["control.comboBox"] = (typeof(ComboBoxNeuron), """{"selectedId":"dark"}""", node => Assert.Equal("dark", Assert.IsType<ComboBoxView>(node).SelectedId)),
            ["control.listBox"] = (typeof(ListBoxNeuron), """{"selectedId":"ben"}""", node => Assert.Equal("ben", Assert.IsType<ListBoxView>(node).SelectedId)),
            ["control.form"] = (typeof(FormNeuron), """{"values":{"name":"Ada"}}""",
                node => Assert.Equal([new FormValue("name", "Ada")], Assert.IsType<FormView>(node).Values)),
            ["control.liveChart"] = (typeof(LiveChartNeuron), """{"version":3,"points":[{"eventId":"e1","label":"Mon","value":2}]}""",
                node =>
                {
                    var chart = Assert.IsType<LiveChartView>(node);
                    Assert.Equal(3, chart.Version);
                    Assert.Equal([new ChartPointNode("Mon", 2)], chart.Points);
                }
            ),
            ["control.queryTable"] = (typeof(QueryTableNeuron), """{"filter":"ann","sortBy":"name","descending":true,"page":2}""",
                node =>
                {
                    var table = Assert.IsType<QueryTableView>(node);
                    Assert.Equal(("ann", "name", true, 2), (table.Filter, table.SortBy, table.Descending, table.Page));
                    Assert.Null(table.SelectedRowId);
                }
            ),
            ["control.kanban"] = (typeof(KanbanNeuron), """{"selectedCardId":"a"}""", node => Assert.Equal("a", Assert.IsType<KanbanView>(node).SelectedCardId)),
            ["control.stepper"] = (typeof(StepperNeuron), """{"activeStepId":"ship"}""", node => Assert.Equal("ship", Assert.IsType<StepperView>(node).ActiveStepId)),
            ["control.tree"] = (typeof(TreeNeuron), """{"selectedId":"app","expandedIds":["code"]}""",
                node =>
                {
                    var tree = Assert.IsType<TreeView>(node);
                    Assert.Equal("app", tree.SelectedId);
                    Assert.Equal(["code"], tree.ExpandedIds);
                }
            ),
            ["control.slider"] = (typeof(SliderNeuron), """{"value":2.5}""", node => Assert.Equal(2.5, Assert.IsType<SliderView>(node).Value)),
            ["control.searchBox"] = (typeof(SearchBoxNeuron), """{"query":"aspire"}""", node => Assert.Equal("aspire", Assert.IsType<SearchBoxView>(node).Query)),
            ["control.chatThread"] = (typeof(ChatThreadNeuron),
                """{"messages":[{"id":"m1","role":"user","text":"hello","status":"completed","activities":[],"cards":[]}],"showsStop":false,"showsRetry":false,"acceptsText":true}""",
                node => Assert.Equal("hello", Assert.Single(Assert.IsType<ChatThreadView>(node).Messages).Text)),
            ["control.canvas"] = (typeof(CanvasNeuron),
                """{"revision":4,"elements":[{"id":"api","shape":"Rect","label":"API","x":20,"y":30,"width":160,"height":64}],"edges":[],"selectedElementId":"api"}""",
                node =>
                {
                    var canvas = Assert.IsType<CanvasView>(node);
                    Assert.Equal(4, canvas.Revision);
                    Assert.Equal("API", Assert.Single(canvas.Elements).Label);
                    Assert.Equal("api", canvas.SelectedElementId);
                }
            ),
            ["control.codeDiff"] = (typeof(DiffNeuron),
                """{"files":[{"path":"Auth/TokenService.cs","changeKind":"Modified","additions":1,"deletions":0,"hunks":[]}],"reviewRound":2,"maxRounds":3,"verdict":"Passed","comments":[{"id":"c1","filePath":"Auth/TokenService.cs","lineNumber":5,"author":"@reviewer","body":"Clean."}]}""",
                node =>
                {
                    var diff = Assert.IsType<CodeDiffView>(node);
                    Assert.Equal((2, 3, DiffVerdict.Passed), (diff.ReviewRound, diff.MaxRounds, diff.Verdict));
                    Assert.Equal("Auth/TokenService.cs", Assert.Single(diff.Files).Path);
                    Assert.Equal("@reviewer", Assert.Single(diff.Comments).Author);
                }
            ),
        };

    [Fact]
    public void Every_control_neuron_has_a_stored_state_row()
        => Assert.Equal(
            ControlSamples.All.Keys.Select(type => type.GetCustomAttribute<NeuronAttribute>()!.Type).Order(StringComparer.Ordinal),
            Rows.Keys.Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(TypeIds))]
    public async Task A_control_reads_the_state_a_brain_already_holds(string typeId)
    {
        var (neuron, json, check) = Rows[typeId];
        Assert.Equal(typeId, neuron.GetCustomAttribute<NeuronAttribute>()!.Type);
        await using var os = TestOS.Local();
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", ControlHarness.Brain));
        typeof(TestOS).GetMethod(nameof(TestOS.Register), Type.EmptyTypes)!.MakeGenericMethod(neuron).Invoke(os, null);
        var id = new NeuronId(ControlHarness.Brain, typeId, "app.gallery/default/stored");
        os.SeedStoredState(id, json);

        var view = await os.Get<IScreen>(id).Read() ?? throw new InvalidOperationException($"{id} has no view.");

        check(view.View.GetProperty("root").Deserialize<Node>(JsonSerializerOptions.Web)!);
    }
}
