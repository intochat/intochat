using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using IntoChat.OS.Tests.Unit;
using Microsoft.AspNetCore.Hosting;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

// Every HTTP route the apps module maps, pinned. A move to another module or a split of a mapping method changes only
// the lines it means to change: a line that leaves this table must appear, unchanged, in the table of its new module.
public sealed class CatalogRouteTableFacts
{
    private static readonly string[] Expected =
    [
        "DELETE /brains/{brainId}/apps/{name}",
        "DELETE /brains/{brainId}/spaces/{spaceId}/channels/{channelId}",
        "DELETE /brains/{brainId}/spaces/{spaceId}/members/{account}",
        "GET /artcraft/catalog.json anonymous order=-100",
        "GET /artcraft/{appId} anonymous order=-100",
        "GET /artcraft/{appId}/index.html anonymous order=-100",
        "GET /artcraft/{appId}/{**assetPath} anonymous order=-100",
        "GET /brains/{brainId}/apps/",
        "GET /brains/{brainId}/apps/manifest",
        "GET /brains/{brainId}/apps/{name}",
        "GET /brains/{brainId}/apps/{name}/export",
        "GET /brains/{brainId}/apps/{name}/icon",
        "GET /brains/{brainId}/apps/{name}/view",
        "GET /brains/{brainId}/spaces/",
        "GET /brains/{brainId}/spaces/{spaceId}",
        "GET /brains/{brainId}/spaces/{spaceId}/feeds/{channelId}",
        "GET /brains/{brain}/studios/{studioId}/bridge-ready order=-100",
        "GET /brains/{brain}/studios/{studioId}/events anonymous order=-100",
        "GET /brains/{brain}/studios/{studioId}/recents anonymous order=-100",
        "GET /brains/{brain}/studios/{studioId}/rpc order=-100",
        "POST /artcraft/{appId}/install anonymous order=-100",
        "POST /brains/{brainId}/apps/import",
        "POST /brains/{brainId}/apps/install",
        "POST /brains/{brainId}/apps/packages/compile",
        "POST /brains/{brainId}/apps/{name}/publish",
        "POST /brains/{brainId}/apps/{name}/request",
        "POST /brains/{brainId}/apps/{name}/rollback",
        "POST /brains/{brainId}/apps/{name}/signal",
        "POST /brains/{brainId}/apps/{name}/update",
        "POST /brains/{brainId}/spaces/",
        "POST /brains/{brainId}/spaces/join",
        "POST /brains/{brainId}/spaces/{spaceId}/categories",
        "POST /brains/{brainId}/spaces/{spaceId}/channels",
        "POST /brains/{brainId}/spaces/{spaceId}/crystallize",
        "POST /brains/{brainId}/spaces/{spaceId}/feeds/{channelId}",
        "POST /brains/{brainId}/spaces/{spaceId}/feeds/{channelId}/{postId}/comments",
        "POST /brains/{brainId}/spaces/{spaceId}/feeds/{channelId}/{postId}/react",
        "POST /brains/{brainId}/spaces/{spaceId}/invites",
        "POST /brains/{brainId}/spaces/{spaceId}/members",
        "POST /brains/{brain}/studios/{studioId}/bridge-ready order=-100",
        "POST /brains/{brain}/studios/{studioId}/recents anonymous order=-100",
        "PUT /brains/{brainId}/apps/{name}/settings",
        "PUT /brains/{brainId}/spaces/{spaceId}",
    ];

    [Fact]
    public void TheAppsModuleMapsExactlyTheseRoutes()
    {
        var routes = RouteTable.Of(new AppsModule().Configure, services => services
            .Known<INeuronProxies>()
            .Known<IBrainObserver>()
            .Known<IWebHostEnvironment>());

        Assert.True(Expected.SequenceEqual(routes), "The apps module maps:" + Environment.NewLine + string.Join(Environment.NewLine, routes));
    }
}
