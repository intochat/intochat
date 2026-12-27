using Xunit;

namespace ArtCraft.Software.Suite.Specs;

public sealed class ArtCraftOptionsFacts
{
    [Fact]
    public void ResolveMcpUrlMapsUpstreamStudiosAndSkipsLocalOnlyStudios()
    {
        var options = new ArtCraftOptions
        {
            Host = true,
            BaseUrl = "http://127.0.0.1:31607/",
        };

        Assert.Equal("http://127.0.0.1:31607/servers/figcraft/mcp", options.ResolveMcpUrl("figcraft"));
        Assert.Equal("http://127.0.0.1:31607/servers/effectcraft/mcp", options.ResolveMcpUrl("effectcraft"));
        Assert.Equal("http://127.0.0.1:31607/servers/filmcraft/mcp", options.ResolveMcpUrl("videocraft"));
        Assert.Null(options.ResolveMcpUrl("sculta"));
    }
}
