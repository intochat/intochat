using IntoChat.OS.Kernel.DevUI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Kernel.Tests.Unit.DevUI;

// The 3D brain shows every neuron and wire, and lights a neuron while a mounted behavior matching it is active.
public sealed class BrainPageFacts
{
    private static BehaviorScriptManifest Behavior(string scriptId, BehaviorMountStatus status, string? lastError = null) =>
        new(scriptId, "sha", [], [], status, [], LastError: lastError);

    private static readonly DigitalBrain.Kernel.ObservedWire[] Wires =
        [new("owner/ino.files/ino/files", "owner/agent/x", "ino.files.write-requested"), new("owner/behavior.host/main", "owner/app.creator/creator", "behavior.changed")];

    private static readonly BrainTopology Topology = new(
        [new("owner/ino.files/ino/files", "ino.files", "kernel"), new("owner/unit/pomodoro", "pomodoro", "unit"), new("owner/agent/x", "agent", "kernel")],
        [new("owner/ino.files/ino/files", "owner/agent/x", "ino.files.write-requested", "wire")]);

    [Fact]
    public void EveryNeuronAndWireIsDrawn()
    {
        var scene = BrainPage.Scene(Topology, Wires, []);
        Assert.Equal(5, scene.Nodes.Length);
        Assert.Contains(scene.Nodes, node => node.Id == "owner/behavior.host/main" && node.Role == BrainTopologyNode.KernelRole);
        Assert.Equal(("owner/ino.files/ino/files", "owner/agent/x"), (scene.Wires[0].From, scene.Wires[0].To));
        Assert.All(scene.Nodes, node => Assert.Null(node.Run));
    }

    [Fact]
    public void AMountedBehaviorLightsItsMatchingNode()
    {
        var scene = BrainPage.Scene(Topology, Wires, [Behavior("ino.files", BehaviorMountStatus.Running, lastError: "waiting cf-1"), Behavior("pomodoro", BehaviorMountStatus.Mounted)]);
        Assert.Equal("waiting cf-1", scene.Nodes[0].Waiting);
        Assert.Equal("pomodoro", scene.Nodes[1].Run);
    }

    [Fact]
    public void AFaultedOrDrainingBehaviorLightsNothing()
        => Assert.All(BrainPage.Scene(Topology, Wires, [Behavior("ino.files", BehaviorMountStatus.Faulted)]).Nodes, node => Assert.Null(node.Run));

    [Fact]
    public void ABehaviorWithNoMatchingNodeIsDrawnOnItsOwn()
    {
        var scene = BrainPage.Scene(Topology, Wires, [Behavior("custom-router", BehaviorMountStatus.Mounted)]);
        var script = Assert.Single(scene.Nodes, node => node.Id == "script:custom-router");
        Assert.Equal((BrainTopologyNode.ScriptRole, "custom-router"), (script.Role, script.Run));
    }

    // The 3D page names a wire end's role by the same rule the Creator's graph draws a topology node's kind with.
    [Fact]
    public void AWireEndHasTheRoleTheCreatorGraphGivesTheSameNeuron()
    {
        (string Id, string Role)[] expected =
        [
            ("owner/apps/notes", BrainTopologyNode.AppRole),
            ("owner/control.button/app.gallery/control.button", BrainTopologyNode.ControlRole),
            ("owner/script/scrum-master", BrainTopologyNode.ScriptRole),
            ("owner/pomodoro/default", BrainTopologyNode.UnitRole),
            ("owner/creator.reads/creator/reads", BrainTopologyNode.KernelRole),
            ("owner/relate.graph/default", BrainTopologyNode.KernelRole),
        ];
        DigitalBrain.Kernel.ObservedWire[] wires = [.. expected.Zip(expected.Skip(1), (from, to) => new DigitalBrain.Kernel.ObservedWire(from.Id, to.Id, "probe"))];
        var topology = new BrainTopology([.. expected.Select(node => new BrainTopologyNode(node.Id, node.Id, node.Role))], []);

        // The page knows the installed units from the topology's unit nodes, and names every other wire end itself.
        var installed = new BrainTopology([new BrainTopologyNode("owner/pomodoro/default", "pomodoro", BrainTopologyNode.UnitRole)], []);
        var page = BrainPage.Scene(installed, wires, []).Nodes.ToDictionary(node => node.Id, node => node.Role);
        var graph = BrainGraph.Build(topology, null, _ => new DigitalBrain.UI.Command(".", "probe")).Nodes.ToDictionary(node => node.Id, node => node.Kind);

        Assert.All(expected, node => Assert.Equal((node.Id, node.Role, node.Role), (node.Id, page[node.Id], graph[node.Id])));
    }

    // Only an installed unit's state neuron is a unit: a kernel singleton keyed default stays kernel, and a unit whose alias looks
    // like a control or an app is still a unit.
    [Fact]
    public void ANeuronKeyedDefaultIsAUnitOnlyWhenItsTypeIsAnInstalledUnit()
    {
        HashSet<string> units = ["pomodoro", "control.panel", "app.notes"];
        Assert.Equal(BrainTopologyNode.UnitRole, BrainGraph.RoleOf("owner/pomodoro/default", units));
        Assert.Equal(BrainTopologyNode.UnitRole, BrainGraph.RoleOf("owner/control.panel/default", units));
        Assert.Equal(BrainTopologyNode.UnitRole, BrainGraph.RoleOf("owner/app.notes/default", units));
        Assert.Equal(BrainTopologyNode.KernelRole, BrainGraph.RoleOf("owner/relate.graph/default", units));
        Assert.Equal(BrainTopologyNode.KernelRole, BrainGraph.RoleOf("owner/synapse.installs/default", units));
        Assert.Equal(BrainTopologyNode.KernelRole, BrainGraph.RoleOf("owner/pomodoro/other", units));
    }
}
