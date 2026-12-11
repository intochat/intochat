using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Apps.Creator;

public sealed class CreatorScriptStudioFacts
{
    [Fact]
    public async Task Debugger_topology_surfaces_held_scripts_directed_edges_and_relate_summary()
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = new BrainId("local");
        var buttonPublisher = new NeuronId(brain, "control.button", "app.gallery/control.button");
        var scriptSubscriber = new NeuronId(brain, "script", "scrum-master");

        var held = new FakeHeldSynapses(
        [
            new HeldSynapseSummary(
                Subscriber: scriptSubscriber,
                Source: buttonPublisher,
                Aliases: ["control.clicked"],
                Cursor: 12,
                StreamHead: 15,
                LastActiveAt: DateTimeOffset.UtcNow,
                Status: "active"),
        ]);

        using var graphs = new RelateGraphs(roots: null);
        var relate = graphs.For(brain);
        if (relate.IsAvailable)
        {
            await relate.UpsertNodeAsync("Sprint", "name", "Sprint-42", ct: ct);
        }

        await using var sp = new ServiceCollection()
            .AddSingleton<IHeldSynapses>(held)
            .AddSingleton<IRelateGraphs>(graphs)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = sp).Register<DebuggerReadsNeuron>();

        using var _ = os.Edge.Enter(os.Edge.Person("local", "local", brain));
        var topology = await os.Get<IDebuggerReads>(new NeuronId(brain, "creator.reads", IDebuggerReads.DefaultKey)).Topology();

        // 1. Script node surfaced as the script's brain-wide subscriber, with cursor/head metadata.
        var scriptId = IScriptCursor.Subscriber(brain.Value, "scrum-master", null).ToString();
        var scriptNode = Assert.Single(topology.Nodes, n => n.Id == scriptId);
        Assert.Equal(BrainTopologyNode.ScriptRole, scriptNode.Role);
        Assert.Equal("active", scriptNode.Status);
        Assert.Contains("12/15", scriptNode.Subtitle);
        Assert.Equal((12L, 15L), (scriptNode.Cursor, scriptNode.Head));

        // 2. Publisher UI Control Neuron surfaced with ControlRole and real directed edge (no "*" stub).
        var controlNode = Assert.Single(topology.Nodes, n => n.Id == buttonPublisher.ToString());
        Assert.Equal(BrainTopologyNode.ControlRole, controlNode.Role);
        Assert.Contains(topology.Edges, e =>
            e.SourceId == buttonPublisher.ToString()
            && e.TargetId == scriptId
            && e.SignalType == "control.clicked"
            && e.Kind == "script");

        Assert.Single(topology.Nodes, n => n.Role == BrainTopologyNode.ControlRole);
        Assert.NotNull(topology.RelateGraph);

        // 3. BrainGraph projects 3D coordinates; Creator's default Skills Studio omits internal script/control clutter,
        // while deep-linked node inspection renders Scripts, Controls, and RelateDB.
        var scene = BrainGraph.Build(topology, selection: null, key => new Command(".", "creator.select"));
        Assert.Contains(scene.Nodes, n => n.Id == scriptId && n.Kind == "script");
        Assert.Contains(scene.Nodes, n => n.Id == buttonPublisher.ToString() && n.Kind == "control");

        var idleView = CreatorView.Render(
            new CreatorWorkspaceState(),
            topology,
            [],
            new Inspection("none", ""));
        var idleJson = System.Text.Json.JsonSerializer.Serialize(idleView, System.Text.Json.JsonSerializerOptions.Web);
        Assert.DoesNotContain("Held Cursors", idleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("RelateDB", idleJson, StringComparison.Ordinal);

        var inspectedView = CreatorView.Render(
            new CreatorWorkspaceState().SelectNode(scriptId),
            topology,
            [],
            new Inspection(Selection.Node, scriptId));
        var json = System.Text.Json.JsonSerializer.Serialize(inspectedView, System.Text.Json.JsonSerializerOptions.Web);
        Assert.Contains("12/15", json, StringComparison.Ordinal);
        Assert.Contains(BrainGraph.NodeKey(scriptId), json, StringComparison.Ordinal);
        Assert.Contains("\"scrum-master\"", json, StringComparison.Ordinal);
        Assert.Contains("RelateDB", json, StringComparison.Ordinal);
    }

    [Fact]
    public void CreatorView_RendersLiveScriptNodesWithRevokeCommand()
    {
        var scriptId = IScriptCursor.Subscriber("local", "scrum-master", null).ToString();
        var topology = new BrainTopology(
            [
                new BrainTopologyNode(scriptId, "scrum-master", BrainTopologyNode.ScriptRole)
                {
                    Status = "active",
                    Subtitle = "12/15",
                    Cursor = 12,
                    Head = 15,
                },
            ],
            []);

        var state = new CreatorWorkspaceState().SelectNode(scriptId);
        var view = CreatorView.Render(
            state,
            topology,
            [],
            new Inspection(Selection.Node, scriptId));

        var json = System.Text.Json.JsonSerializer.Serialize(view, System.Text.Json.JsonSerializerOptions.Web);
        Assert.Contains("scrum-master", json, StringComparison.Ordinal);
        Assert.Contains("12/15", json, StringComparison.Ordinal);
        Assert.Contains("creator.revoke-script", json, StringComparison.Ordinal);
    }

    // A script that follows the brain and one publisher holds two synapses, and is still one node with an edge per follow.
    [Fact]
    public async Task A_script_with_two_follows_is_one_topology_node_with_an_edge_from_each()
    {
        var brain = new BrainId("local");
        var button = new NeuronId(brain, "control.button", "app.gallery/control.button");
        HeldSynapseSummary Follow(NeuronId? from, string alias, long cursor) => new(
            IScriptCursor.Subscriber(brain.Value, "poems", from), from, [alias], cursor, 20, DateTimeOffset.UtcNow, "active");
        await using var sp = new ServiceCollection()
            .AddSingleton<IHeldSynapses>(new FakeHeldSynapses([Follow(null, "tasks.done", 18), Follow(button, "control.clicked", 9)]))
            .BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp).Register<DebuggerReadsNeuron>();
        using var _ = os.Edge.Enter(os.Edge.Person("local", "local", brain));

        var topology = await os.Get<IDebuggerReads>(new NeuronId(brain, "creator.reads", IDebuggerReads.DefaultKey)).Topology();

        var script = Assert.Single(topology.Nodes, n => n.Role == BrainTopologyNode.ScriptRole);
        Assert.Equal(("local/script/poems", "poems", 9L, 20L), (script.Id, script.Label, script.Cursor, script.Head));
        Assert.Equal(
            [("*", "tasks.done"), (button.ToString(), "control.clicked")],
            topology.Edges.Where(e => e.TargetId == script.Id).Select(e => (e.SourceId, e.SignalType)).OrderBy(e => e.SourceId, StringComparer.Ordinal));
    }

    // A script is active while any of its follows is, and stale only when every follow is.
    [Theory]
    [InlineData("active", "stale", "active")]
    [InlineData("stale", "stale", "stale")]
    public async Task A_scripts_status_is_active_while_any_follow_is(string first, string second, string node)
    {
        var brain = new BrainId("local");
        var button = new NeuronId(brain, "control.button", "app.gallery/control.button");
        HeldSynapseSummary Follow(NeuronId? from, string status) => new(
            IScriptCursor.Subscriber(brain.Value, "poems", from), from, ["tasks.done"], 1, 2, DateTimeOffset.UtcNow, status);
        await using var sp = new ServiceCollection()
            .AddSingleton<IHeldSynapses>(new FakeHeldSynapses([Follow(null, first), Follow(button, second)]))
            .BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp).Register<DebuggerReadsNeuron>();
        using var _ = os.Edge.Enter(os.Edge.Person("local", "local", brain));

        var topology = await os.Get<IDebuggerReads>(new NeuronId(brain, "creator.reads", IDebuggerReads.DefaultKey)).Topology();

        Assert.Equal(node, Assert.Single(topology.Nodes, n => n.Role == BrainTopologyNode.ScriptRole).Status);
    }

    private sealed class FakeHeldSynapses(IReadOnlyList<HeldSynapseSummary> items) : IHeldSynapses
    {
        public Task Hold(HeldStream stream, long from, CancellationToken ct = default) => Task.CompletedTask;

        public Task<HeldPage> Read(HeldStream stream, long after, int limit, CancellationToken ct = default)
            => Task.FromResult(new HeldPage(0, 0, 0, 0, false, []));

        public Task Advance(HeldStream stream, long position, CancellationToken ct = default) => Task.CompletedTask;

        public Task Arrival(HeldStream stream, long after, TimeSpan wait, CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlyList<HeldSynapseSummary>> List(BrainId brain, CancellationToken ct = default)
            => Task.FromResult(items);
    }
}
