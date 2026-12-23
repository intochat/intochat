using IntoChat.Access;
using IntoChat.Modules.RelateDb;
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
        var graphs = host.Services.GetRequiredService<IRelateGraphs>();
        var alice = new BrainId("alice-relate");
        var bob = new BrainId(host.Scope);

        using (edge.Enter(Stamp.Of(edge, Who.Person, alice, principal: alice.Value)))
        {
            var graph = graphs.For(alice);
            var created = await graph.QueryAsync("CREATE (:Leak {name: 'from-alice'}) RETURN 1 AS ok", ct: Ct);
            Assert.True(created.Succeeded, created.Error);
            Assert.Equal(1, created.NodesCreated);
            Assert.Single((await graph.SnapshotAsync(ct: Ct)).Nodes);
        }

        using (edge.Enter(Stamp.Of(edge, Who.Person, bob, principal: bob.Value)))
        {
            var bobGraph = graphs.For(bob);
            Assert.Empty((await bobGraph.SnapshotAsync(ct: Ct)).Nodes);
            var leaks = await bobGraph.QueryAsync("MATCH (n:Leak) RETURN count(n) AS leaks", ct: Ct);
            Assert.True(leaks.Succeeded, leaks.Error);
            Assert.Equal(0L, Convert.ToInt64(leaks.Rows[0]["leaks"]));
        }
    }
}
