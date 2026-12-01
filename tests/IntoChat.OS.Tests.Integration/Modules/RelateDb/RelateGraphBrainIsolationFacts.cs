using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.Apps.Debugger;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Tests.Integration.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Integration.Modules.RelateDb;

// RelateDB is the brain's own graph. On the kernel's own composition, a person of brain A who writes through the Studio's
// /relate/api/query leaves brain B's graph untouched: B's /relate/api/graph and B's creator.reads topology still read empty.
public sealed class RelateGraphBrainIsolationFacts
{
    private const string BrainHeader = "X-Fact-Brain";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_write_by_brain_A_through_the_studio_never_reaches_brain_B()
    {
        await using var host = await Gate20EdgeApprovalWallFacts.EdgeKernelHarness.StartAsync(Ct);
        var edge = host.Services.GetRequiredService<EdgeAuthority>();
        var alice = new BrainId("alice-relate");
        // Brain B is the brain this host serves, so its creator.reads neuron answers below; brain A is any other brain.
        var bob = new BrainId(host.Scope);

        // The Studio endpoints exactly as the kernel maps them, over the kernel's own IRelateGraph and caller ambient. The one
        // stand-in is sign-in: the edge stamps the person of the brain the request names, as the session layer does.
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(host.Services.GetRequiredService<ICallerAmbient>());
        builder.Services.AddSingleton(_ => host.Services.GetRequiredService<IRelateGraph>());
        await using var studio = builder.Build();
        studio.Use(async (http, next) =>
        {
            var brain = new BrainId(http.Request.Headers[BrainHeader].ToString());
            using (edge.Enter(Stamp.Of(edge, Who.Person, brain, principal: brain.Value)))
            {
                await next(http);
            }
        });
        RelateDashboard.MapRelateEndpoints(studio);
        await studio.StartAsync(Ct);
        using var http = new HttpClient { BaseAddress = new Uri(studio.Urls.First()) };

        var created = await Send(http, alice, HttpMethod.Post, RelateDashboard.QueryApiPath, new { cypher = "CREATE (:Leak {name: 'from-alice'}) RETURN 1 AS ok" });
        Assert.True(created.GetProperty("succeeded").GetBoolean(), created.GetRawText());
        Assert.Equal(1, created.GetProperty("counters").GetProperty("nodesCreated").GetInt32());

        // Alice reads her own write back: the engine is live, so an empty graph for Bob below is isolation, not absence.
        Assert.Equal(1, Nodes(await Send(http, alice, HttpMethod.Get, RelateDashboard.GraphApiPath)));
        Assert.Equal(0, Nodes(await Send(http, bob, HttpMethod.Get, RelateDashboard.GraphApiPath)));

        var leaks = await Send(http, bob, HttpMethod.Post, RelateDashboard.QueryApiPath, new { cypher = "MATCH (n:Leak) RETURN count(n) AS leaks" });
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

        await studio.StopAsync(Ct);
    }

    private static int Nodes(JsonElement snapshot) => snapshot.GetProperty("nodes").GetArrayLength();

    private static async Task<JsonElement> Send(HttpClient http, BrainId brain, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add(BrainHeader, brain.Value);
        if (body is not null) { request.Content = JsonContent.Create(body); }
        using var response = await http.SendAsync(request, Ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
