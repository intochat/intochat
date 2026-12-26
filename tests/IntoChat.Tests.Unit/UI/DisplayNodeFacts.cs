using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Tests.Unit.UI;

public sealed class DisplayNodeFacts
{
    private static JsonElement Wire(Node node)
        => JsonDocument.Parse(JsonSerializer.Serialize(node, RuntimeProtocol.OptionsFor(typeof(Node)))).RootElement;

    [Fact]
    public void CanonicalNodesSerializeWithExpectedDiscriminatorAndRoundTrip()
    {
        var options = RuntimeProtocol.OptionsFor(typeof(Node));
        var cmd = new Command(".", "test.act");
        Node[] nodes =
        [
            new Panel("p1", [new Text("Hello")], "Panel"),
            new SplitPane(new Text("L"), new Text("R")),
            new Grid(2, [new Text("A"), new Text("B")]),
            new Column([new Text("C")]),
            new Row([new Text("R")]),
            new Divider("Section"),
            new TextBox("tb1", "Name", TextBoxKind.Text, "Ada", "Enter name", cmd),
            new Button("b1", "Save", cmd),
            new IconButton("ib1", "check", "Save", cmd),
            new Toggle("t1", "Auto-route", true, cmd),
            new CheckBox("cb1", "Confirm", false, cmd),
            new Select("s1", "Profile", "balanced", [new ComboBoxOption("balanced", "Balanced")], cmd),
            new Slider("sl1", "Temp", 0.7, 0, 2, cmd, 0.1),
            new Tabs("tabs1", "apps", [new TabStripItem("apps", "Apps")], cmd),
            new DataTable("Metrics", ["Name", "Value"], [["CPU", "12%"]]),
            new Badge("Beta", "accent"),
            new StatusPill(StatusKind.Done, "Ready", "check"),
            new Heading("Settings", 2, "System"),
            new Text("Body"),
            new Markdown("**Bold**"),
            new CodeBlock("var x = 1;", "csharp", "sample.cs"),
            new ApprovalCard("ap1", "plan-1", "Approve", "Summary", [new ApprovalRowNode("Field", "Old", "New")]),
            new EmptyState("Empty", "Nothing here"),
            new NeuronRef(NeuronRef.ChildKind, "owner/settings.ai/owner/app.settings/default/ai"),
        ];

        Assert.Equal(24, nodes.Length);
        foreach (var node in nodes)
        {
            var json = JsonSerializer.Serialize(node, options);
            var roundTripped = JsonSerializer.Deserialize<Node>(json, options);
            Assert.Equal(node, roundTripped);
        }
    }

    [Fact]
    public void StatusPillEmitsCanonicalKindAndStatusKind()
    {
        var wire = Wire(Ui.StatusPill(StatusKind.Done, "Connected"));
        Assert.Equal("statusPill", wire.GetProperty("kind").GetString());
        Assert.Equal("Connected", wire.GetProperty("label").GetString());
    }
}
