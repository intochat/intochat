using DigitalBrain.UI;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Brain;

public sealed class BrainGraphFacts
{
    private static readonly BrainTopology Topology = new(
        [new("ada/notes/default", "notes", "unit"), new("ada/apps.app2/apps/files", "files", "app"), new("ada/synapse.installs/default", "synapse.installs", "observed")],
        [new("*", "ada/notes/default", "note.added", "reaction"), new("*", "ada/notes/default", "note.removed", "gate"), new("*", "ada/gone/default", "x", "reaction")]);

    private static Command Select(string? key) => new(".", "creator.select", key is null ? null : System.Text.Json.JsonSerializer.SerializeToElement(new { key }));

    [Fact]
    public void UnitsAndTheirReactionsAreNodesAndEdges()
    {
        var scene = BrainGraph.Build(Topology, "ada/notes/default", Select);

        Assert.Equal(["unit", "app", "kernel"], scene.Nodes.Select(node => node.Kind));
        Assert.Equal(2, scene.Synapses.Count);
        Assert.All(scene.Synapses, edge => Assert.Equal(("*", "ada/notes/default"), (edge.FromId, edge.ToId)));
        Assert.Equal(["note.added", "note.removed#gate"], scene.Synapses.Select(edge => edge.SignalLabel));
        Assert.Equal("ada/notes/default", scene.SelectedId);
        Assert.Null(BrainGraph.Build(Topology, "nobody", Select).SelectedId);
    }

    [Fact]
    public void AReactionAndAGateOnOneAliasStayTwoEdges()
    {
        var scene = BrainGraph.Build(Topology with { Edges = [new("*", "ada/notes/default", "note.added", "reaction"), new("*", "ada/notes/default", "note.added", "gate")] }, null, Select);

        Assert.Equal(["note.added", "note.added#gate"], scene.Synapses.Select(edge => edge.SignalLabel));
    }

    [Fact]
    public void KeysFollowTheInspectorContract()
    {
        var scene = BrainGraph.Build(Topology, null, Select);

        Assert.Equal("node:ada/notes/default", scene.Nodes[0].Select!.Key);
        Assert.Equal(Select("node:ada/notes/default"), scene.Nodes[0].Select!.Command);
        Assert.Equal(Select(null), scene.Select);
        Assert.Equal("edge:*→ada/notes/default:note.added", BrainGraph.EdgeKey("*", "ada/notes/default", "note.added"));
        Assert.Equal("pulse:t1", BrainGraph.PulseKey("t1"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(25)]
    [InlineData(120)]
    public void NodesSpreadOverASphereThatGrowsWithTheirCount(int count)
    {
        var points = BrainGraph.Layout(count);

        Assert.Equal(count, points.Length);
        Assert.Contains(points, point => point.Z != 0);
        var closest = double.MaxValue;
        for (var i = 0; i < count; i++)
        {
            for (var j = i + 1; j < count; j++)
            {
                var (dx, dy, dz) = (points[i].X - points[j].X, points[i].Y - points[j].Y, points[i].Z - points[j].Z);
                closest = Math.Min(closest, Math.Sqrt(dx * dx + dy * dy + dz * dz));
            }
        }
        Assert.True(closest >= 90, $"closest pair {closest:0.0} apart among {count}");
    }
}
