using IntoChat.Apps.WorkspaceApps;
using IntoChat.UI.Host.Contracts.WorkspaceApps;

namespace IntoChat.Markdraw.Tests.Unit;

public sealed class MarkdrawPackageFacts
{
    [Fact]
    public async Task CanvasUpsertsNodesConnectsAndAppRenders()
    {
        var canvas = new MarkdrawCanvasNeuron();
        var ct = TestContext.Current.CancellationToken;
        await canvas.UpsertNode(new MarkdrawNode("a", "API", 10, 20), ct);
        await canvas.UpsertNode(new MarkdrawNode("b", "DB", 120, 20), ct);
        var snap = await canvas.Connect("a", "b", "queries", ct);
        var app = new MarkdrawApp();

        Assert.Equal(2, snap.Nodes.Length);
        Assert.Single(snap.Edges);
        Assert.NotNull(app.Render());
        Assert.Equal("markdraw", MarkdrawPackage.SoftwareId.Name);
    }
}
