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
        var scriptSubscriber = IScriptCursor.Subscriber(brain.Value, "scrum-master", buttonPublisher);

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

        using var relate = new RelateGraphService();
        if (relate.IsAvailable)
        {
            await relate.UpsertNodeAsync("Sprint", "name", "Sprint-42", ct: ct);
        }

        await using var sp = new ServiceCollection()
            .AddSingleton<IHeldSynapses>(held)
            .AddSingleton<IRelateGraph>(relate)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => o.Services = sp).Register<DebuggerReadsNeuron>();

        using var _ = os.Edge.Enter(os.Edge.Person("local", "local", brain));
        var topology = await os.Get<IDebuggerReads>(new NeuronId(brain, "creator.reads", IDebuggerReads.DefaultKey)).Topology();

        // 1. Script node surfaced as first-class script.<name> with cursor/head metadata.
        var scriptNode = Assert.Single(topology.Nodes, n => n.Id == "script.scrum-master");
        Assert.Equal(BrainTopologyNode.ScriptRole, scriptNode.Role);
        Assert.Equal("active", scriptNode.Status);
        Assert.Contains("12/15", scriptNode.Subtitle);

        // 2. Publisher UI Control Neuron surfaced with ControlRole and real directed edge (no "*" stub).
        var controlNode = Assert.Single(topology.Nodes, n => n.Id == buttonPublisher.ToString());
        Assert.Equal(BrainTopologyNode.ControlRole, controlNode.Role);
        Assert.Contains(topology.Edges, e =>
            e.SourceId == buttonPublisher.ToString()
            && e.TargetId == "script.scrum-master"
            && e.SignalType == "control.clicked"
            && e.Kind == "script");

        Assert.Single(topology.Scripts);
        Assert.Equal(1, topology.ControlNeuronCount);
        Assert.NotNull(topology.RelateGraph);

        // 3. BrainGraph projects 3D coordinates and CreatorView renders Scripts, Controls, and RelateDB.
        var scene = BrainGraph.Build(topology, selection: null, key => new Command(".", "creator.select"));
        Assert.Contains(scene.Nodes, n => n.Id == "script.scrum-master" && n.Kind == "script");
        Assert.Contains(scene.Nodes, n => n.Id == buttonPublisher.ToString() && n.Kind == "control");

        var view = CreatorView.Render(
            new CreatorWorkspaceState(),
            topology,
            [],
            [],
            new Inspection("none", ""));
        var json = System.Text.Json.JsonSerializer.Serialize(view, System.Text.Json.JsonSerializerOptions.Web);
        Assert.Contains("script.scrum-master", json, StringComparison.Ordinal);
        Assert.Contains("RelateDB", json, StringComparison.Ordinal);
    }

    [Fact]
    public void CreatorView_RendersHostedScriptsWithStatusContractsErrorsAndStartStopCommands()
    {
        var hostedScripts = new IntoChat.OS.Modules.Apps.Scripts.HostedScriptView[]
        {
            new(
                Name: "scrum-master",
                Title: "Scrum Master",
                Summary: "Syncs Linear into RelateDB.",
                Version: "1.0.0",
                AllowedContracts: ["script.cursor", "linear", "relate.graph"],
                SubscribedSignals: ["linear.issue-changed"],
                Status: IntoChat.OS.Modules.Apps.Scripts.HostedScriptStatus.Running,
                StartedAt: DateTimeOffset.UtcNow),
            new(
                Name: "poems",
                Title: "Poem Writer",
                Summary: "Writes poems.",
                Version: "1.0.0",
                AllowedContracts: ["script.cursor", "tasks"],
                SubscribedSignals: ["tasks.changed"],
                Status: IntoChat.OS.Modules.Apps.Scripts.HostedScriptStatus.Faulted,
                LastError: "CS1002: ; expected"),
        };

        var state = new CreatorWorkspaceState().SelectNode("script.poems");
        var view = CreatorView.Render(
            state,
            new BrainTopology([], []),
            [],
            [],
            new Inspection(Selection.Node, "script.poems"),
            hostedScripts: hostedScripts);

        var json = System.Text.Json.JsonSerializer.Serialize(view, System.Text.Json.JsonSerializerOptions.Web);
        Assert.Contains("Scrum Master", json, StringComparison.Ordinal);
        Assert.Contains("Poem Writer", json, StringComparison.Ordinal);
        Assert.Contains("creator.stop-script", json, StringComparison.Ordinal);
        Assert.Contains("creator.start-script", json, StringComparison.Ordinal);
        Assert.Contains("CS1002: ; expected", json, StringComparison.Ordinal);
        Assert.Contains("relate.graph", json, StringComparison.Ordinal);
    }

    private sealed class FakeHeldSynapses(IReadOnlyList<HeldSynapseSummary> items) : IHeldSynapses
    {
        public Task Hold(NeuronId subscriber, IReadOnlyCollection<string> aliases, long from, NeuronId? source, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<HeldPage> Read(NeuronId subscriber, long after, int limit, NeuronId? source, CancellationToken ct = default)
            => Task.FromResult(new HeldPage(0, 0, 0, 0, false, []));

        public Task Advance(NeuronId subscriber, long position, NeuronId? source, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task Arrival(NeuronId subscriber, long after, TimeSpan wait, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<HeldSynapseSummary>> List(BrainId brain, CancellationToken ct = default)
            => Task.FromResult(items);
    }
}
