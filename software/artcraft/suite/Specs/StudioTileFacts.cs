using ArtCraft.Software.Suite.Contracts;
using IntoChat.Sdk.Sandbox.Apps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

public sealed class StudioTileFacts
{
    [Fact]
    public void EveryStudioTileIsMarkedPreview()
    {
        ArtCraftSuiteSoftware.ConfigureServices(new ServiceCollection(), new ConfigurationBuilder().Build());

        var studios = ArtCraftCatalog.All.Select(static s => s.Id).Where(static id => id != "artcraft").Order(StringComparer.Ordinal).ToArray();
        var tiles = ScreenPackageRegistry.RegisteredTiles.Values.Select(static tile => tile()).ToArray();

        Assert.NotEmpty(studios);
        Assert.Equal(studios, tiles.Select(static t => t.Id).Order(StringComparer.Ordinal));
        Assert.All(tiles, static t => Assert.True(t.Preview, t.Id));
    }
}
