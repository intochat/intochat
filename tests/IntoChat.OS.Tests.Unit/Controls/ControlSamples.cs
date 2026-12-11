using DigitalBrain;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using SelectCommand = DigitalBrain.UI.Commands.Select;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.UI.Controls;

namespace IntoChat.OS.Apps.Tests.Unit.Controls;

// Each control neuron's sample: the props a parent gives it, a starting state, and commands that, run in order, exercise every command it takes.
// A new control neuron adds its row here; ControlPublishesFacts fails for a control without one.
internal static class ControlSamples
{
    internal sealed record Sample(ControlProps Props, object State, Signal[] Commands);

    internal static readonly IReadOnlyDictionary<Type, Sample> All = new Dictionary<Type, Sample>
    {
        [typeof(ButtonNeuron)] = new(new ButtonProps("Send", Tone: "primary"), new ButtonState(), [new Click(), new Click()]),
        [typeof(CheckBoxNeuron)] = new(new CheckBoxProps("Terms"), new CheckBoxState(), [new SetChecked(true), new SetChecked(false)]),
        [typeof(ToggleSwitchNeuron)] = new(new ToggleSwitchProps("Dark mode"), new ToggleSwitchState(), [new SetChecked(true), new SetChecked(false)]),
        [typeof(ExpanderNeuron)] = new(new ExpanderProps("Advanced", [new Text("Inside")]), new ExpanderState(), [new Expand(true), new Expand(false)]),
        [typeof(TabStripNeuron)] = new(new TabStripProps([new TabStripItem("a", "A"), new TabStripItem("b", "B")]), new TabStripState(), [new SelectCommand("a"), new SelectCommand("b")]),
        [typeof(ComboBoxNeuron)] = new(new ComboBoxProps("Theme", [new ComboBoxOption("light", "Light"), new ComboBoxOption("dark", "Dark")]), new ComboBoxState(), [new SelectCommand("light"), new SelectCommand("dark")]),
        [typeof(FormNeuron)] = new(new FormProps([new FormInput("name", "Name"), new FormInput("bio", "Bio", FormFieldKind.Multiline)]), new FormState(),
            [new Submit(new Dictionary<string, string> { ["name"] = "Ada", ["bio"] = "Engineer" })]),
        [typeof(ListBoxNeuron)] = new(new ListBoxProps([new ListBoxItem("a", "A"), new ListBoxItem("b", "B", "Second")]), new ListBoxState(), [new SelectCommand("a"), new SelectCommand("b")]),
        [typeof(LiveChartNeuron)] = new(new LiveChartProps("Spend"), new LiveChartState(), [new Replace([new LivePoint("a", "Mon", 1)]), new Append(new LivePoint("b", "Tue", 2))]),
        [typeof(QueryTableNeuron)] = new(new QueryTableProps("People", [new QueryTableColumn("name", "Name")], Rows: [new QueryTableRow("ada", ["Ada"])]), new QueryTableState(),
            [new Filter("a"), new Sort("name"), new Page(2), new SelectRow("ada")]),
        [typeof(KanbanNeuron)] = new(new KanbanProps("Work", [new KanbanColumnItem("todo", "To do"), new KanbanColumnItem("done", "Done")], [new KanbanCardItem("a", "todo", "Write")]),
            new KanbanState(), [new SelectCommand("a"), new MoveCard("a", "done", 0)]),
        [typeof(StepperNeuron)] = new(new StepperProps([new StepperItem("plan", "Plan"), new StepperItem("ship", "Ship")]), new StepperControlState(), [new SelectCommand("plan"), new SelectCommand("ship")]),
        [typeof(TreeNeuron)] = new(new TreeProps([new TreeItem("code", "code", IsFolder: true), new TreeItem("app", "app.cs", "code")]), new TreeState(),
            [new SelectCommand("app"), new ExpandNode("code", true)]),
        [typeof(SliderNeuron)] = new(new SliderProps("Depth", 0, 10), new SliderControlState(), [new SetValue(3), new SetValue(4)]),
        [typeof(ChatThreadNeuron)] = new(new ChatThreadProps("Ask anything."), new ChatThreadState(),
            [new AppendMessage(new ThreadMessage("m1", "assistant", "", "failed")), new UpdateMessage("m1", new ThreadMessagePatch(Failure: "timed-out")),
             new ImportMessages([new ThreadMessage("m2", "user", "hi")]), new Retry("m1"), new SubmitText("hello"), new Stop(), new SelectModel("gpt-5.4"), new ClearContext()]),
        [typeof(CanvasNeuron)] = new(new CanvasProps("Architecture"), new CanvasState(),
            [new AddNode("n1", "rect", "API", 20, 20, 140, 56), new AddNode("n2", "ellipse", "DB", 240, 20, 140, 56),
             new ConnectEdge("e1", "n1", "n2", "SQL"), new UpdateElement("n1", X: 40, Y: 40), new SelectCommand("n1"),
             new ImportMermaid("flowchart LR\n A[API] --> B[DB]"), new SyncCanvas("rect api (20,20 140x56) \"API\""), new Clear()]),
        [typeof(DiffNeuron)] = new(new CodeDiffProps("Review"), new CodeDiffState(),
            [new SetDiff([new DiffFileEntry("Auth/TokenService.cs", DiffFileChangeKind.Modified, 1, 0, [new DiffHunkEntry("@@ -1,1 +1,2 @@", [new DiffLineEntry(DiffLineKind.Added, "return true;", null, 2)])])], ReviewRound: 1, MaxRounds: 3, Verdict: "Passed"),
             new AddInlineComment("Auth/TokenService.cs", 2, "@reviewer", "Ship it.")]),
        [typeof(SearchBoxNeuron)] = new(new SearchBoxProps("Search skills and apps…"), new SearchBoxState(),
            [new Search("aspire"), new Search("")]),
    };
}
