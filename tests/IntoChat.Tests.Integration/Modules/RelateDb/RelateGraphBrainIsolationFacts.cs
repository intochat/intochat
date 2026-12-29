using IntoChat.Access;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Tests.Integration.Security;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Integration.Modules.RelateDb;

public sealed class RelateGraphBrainIsolationFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_write_by_brain_A_never_reaches_brain_B()
    {
        await using var host = await EdgeKernelHarness.StartAsync(Ct, dashboard: false);
        var edge = host.Services.GetRequiredService<CallerAuthority>();
        var grains = host.Services.GetRequiredService<IGrainFactory>();
        var alice = new BrainId("alice-relate");
        var bob = new BrainId(host.Scope);

        using (edge.Enter(Stamp.Of(edge, Who.Person, alice, principal: alice.Value)))
        {
            var graph = grains.GetGrain<IGraphDatabase>($"{alice.Value}/default");
            var created = await graph.UpsertNodeAsync("Leak", "name", "from-alice", ct: Ct);
            Assert.Equal(1, created.NodesCreated);
            Assert.Single((await graph.SnapshotAsync(ct: Ct)).Nodes);
        }

        using (edge.Enter(Stamp.Of(edge, Who.Person, bob, principal: bob.Value)))
        {
            var bobGraph = grains.GetGrain<IGraphDatabase>($"{bob.Value}/default");
            Assert.Empty((await bobGraph.SnapshotAsync(ct: Ct)).Nodes);
        }
    }
}
