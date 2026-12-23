using IntoChat.Kernel;
using IntoChat.Neurons;
using IntoChat.Tests.Unit;
using Microsoft.AspNetCore.Hosting;

namespace IntoChat.Modules.Apps.Tests.Unit;

// Every HTTP route the apps module maps, pinned. A move to another module or a split of a mapping method changes only
// the lines it means to change: a line that leaves this table must appear, unchanged, in the table of its new module.
public sealed class CatalogRouteTableFacts
{
    private static readonly string[] Expected =
    [
        "DELETE /brains/{brainId}/apps/{name}",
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
        "POST /brains/{brain}/studios/{studioId}/bridge-ready order=-100",
        "POST /brains/{brain}/studios/{studioId}/recents anonymous order=-100",
        "PUT /brains/{brainId}/apps/{name}/settings",
    ];

    [Fact]
    public void TheAppsModuleMapsExactlyTheseRoutes()
    {
        var routes = RouteTable.Of(WorkspaceModule.MapEndpoints, services => services
            .Known<INeuronProxies>()
            .Known<IBrainObserver>()
            .Known<IWebHostEnvironment>());

        Assert.True(Expected.SequenceEqual(routes), "The apps module maps:" + Environment.NewLine + string.Join(Environment.NewLine, routes));
    }
}
