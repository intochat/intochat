using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

public sealed class StudioBridgeAndLeaseFacts
{
    [Fact]
    public void StudioBridgeHubReportsNoActiveSessionBeforeWebSocketConnects()
    {
        var hub = new StudioBridgeHub();
        Assert.False(hub.HasActiveSession(new BrainId("owner"), "gridcraft"));
    }

    [Fact]
    public async Task StudioBridgeHubWaitForReadyTimesOutCleanlyWhenNoWindowIsOpen()
    {
        var hub = new StudioBridgeHub();
        var ready = await hub.WaitForReadyAsync(
            new BrainId("owner"),
            "gridcraft",
            TimeSpan.FromMilliseconds(30),
            TestContext.Current.CancellationToken);
        Assert.False(ready);
    }

    [Fact]
    public void ArtCraftLiveToolContributorExposesInspectCommandsExecuteSaveAndScreenshot()
    {
        var contributor = new ArtCraftLiveToolContributor(new StudioBridgeHub());
        var names = contributor.DescribeTools().Select(static t => t.Name).ToArray();

        Assert.Contains(ArtCraftLiveToolContributor.InspectTool, names);
        Assert.Contains(ArtCraftLiveToolContributor.CommandsTool, names);
        Assert.Contains(ArtCraftLiveToolContributor.ExecuteTool, names);
        Assert.Contains(ArtCraftLiveToolContributor.SaveTool, names);
        Assert.Contains(ArtCraftLiveToolContributor.ScreenshotTool, names);
    }

    [Fact]
    public void ArtCraftCatalogNormalizesVideoCraftAliasAndRelativePaths()
    {
        var desc = ArtCraftCatalog.Find("videocraft");
        Assert.NotNull(desc);
        Assert.Equal("filmcraft", desc.Id);
        Assert.Equal("reports/q4.xlsx", ArtCraftCatalog.NormalizeRelativePath("/work/reports/q4.xlsx"));
    }
}
