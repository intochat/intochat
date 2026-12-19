using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Tests.Integration.Security;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Tests.Integration.Modules.RelateDb;

// RelateDB is the brain's own graph. On the kernel's own composition, a person of brain A who writes through the host's
// IRelateGraph (the graph the studio binds) leaves brain B's graph untouched: B, the kernel owner, still reads it empty through
// the real studio and in B's creator.reads topology.
public sealed class RelateGraphBrainIsolationFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_write_by_brain_A_never_reaches_brain_B()
    {
        await using var host = await Gate20EdgeApprovalWallFacts.EdgeKernelHarness.StartAsync(Ct, dashboard: true);
        var edge = host.Services.GetRequiredService<EdgeAuthority>();
        var graphs = host.Services.GetRequiredService<IRelateGraphs>();
        var alice = new BrainId("alice-relate");
        // Brain B is the brain this host serves and the kernel owner's: the one brain the studio opens.
        var bob = new BrainId(host.Scope);

        using (edge.Enter(Stamp.Of(edge, Who.Person, alice, principal: alice.Value)))
        {
            var graph = graphs.For(alice);
            var created = await graph.QueryAsync("CREATE (:Leak {name: 'from-alice'}) RETURN 1 AS ok", ct: Ct);
            Assert.True(created.Succeeded, created.Error);
            Assert.Equal(1, created.NodesCreated);

            // Alice reads her own write back: the engine is live, so an empty graph for Bob below is isolation, not absence.
            Assert.Single((await graph.SnapshotAsync(ct: Ct)).Nodes);
        }

        // Bob, the kernel owner proved present, through the studio and the real identity edge.
        Assert.Equal(0, (await Studio(host, HttpMethod.Get, RelateDashboard.GraphApiPath)).GetProperty("nodes").GetArrayLength());
        var leaks = await Studio(host, HttpMethod.Post, RelateDashboard.QueryApiPath, new { cypher = "MATCH (n:Leak) RETURN count(n) AS leaks" });
        Assert.True(leaks.GetProperty("succeeded").GetBoolean(), leaks.GetRawText());
        Assert.Equal(0, leaks.GetProperty("rows")[0].GetProperty("leaks").GetInt32());

        // Bob's own brain view: the creator.reads topology of brain B shows no RelateDB content of brain A.
        using (edge.Enter(Stamp.Of(edge, Who.Person, bob, principal: bob.Value)))
        {
            var reads = host.Services.GetRequiredService<INeuronProxies>()
                .Get<IDebuggerReads>(new NeuronId(bob, "creator.reads", IDebuggerReads.DefaultKey));
            var topology = await reads.Topology();
            Assert.Equal(0, topology.RelateGraph?.NodeCount ?? 0);
            Assert.False(topology.RelateGraph?.LabelCounts.ContainsKey("Leak") ?? false);
            Assert.DoesNotContain(topology.Nodes, n => n.Id == "relate.db" && n.Subtitle is { } s && !s.StartsWith("0 nodes", StringComparison.Ordinal));
        }
    }

    private static async Task<JsonElement> Studio(Gate20EdgeApprovalWallFacts.EdgeKernelHarness host, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add(PresenceProof.HeaderName, host.PresenceToken);
        request.Headers.Add("Origin", host.BaseAddress.GetLeftPart(UriPartial.Authority));
        if (body is not null) { request.Content = JsonContent.Create(body); }
        using var response = await host.Client.SendAsync(request, Ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
