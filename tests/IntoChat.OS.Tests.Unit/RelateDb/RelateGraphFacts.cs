using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.RelateDb;

public sealed class RelateGraphFacts
{
    [Fact]
    public async Task Parameterized_cypher_upserts_and_snapshot_work_in_process()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        if (!graph.IsAvailable)
        {
            // Graceful guard on runtimes without bundled librelate_ffi.
            Assert.NotNull(graph.UnavailableReason);
            return;
        }

        var upsertA = await graph.UpsertNodeAsync(
            "Agent",
            "name",
            "Ino",
            new Dictionary<string, object?> { ["role"] = "assistant" },
            ct);
        Assert.True(upsertA.Succeeded, upsertA.Error);

        var upsertRel = await graph.UpsertRelationshipAsync(
            "Agent", "name", "Ino",
            "MANAGES",
            "Task", "id", "OS-101",
            new Dictionary<string, object?> { ["priority"] = "high" },
            ct);
        Assert.True(upsertRel.Succeeded, upsertRel.Error);

        var query = await graph.QueryAsync(
            "MATCH (a:Agent {name: $agent})-[r:MANAGES]->(t:Task) RETURN a.name AS agent, t.id AS taskId, r.priority AS priority",
            new Dictionary<string, object?> { ["agent"] = "Ino" },
            ct);

        Assert.True(query.Succeeded, query.Error);
        Assert.Equal(["agent", "taskId", "priority"], query.Columns);
        Assert.Single(query.Rows);
        Assert.Equal("Ino", query.Rows[0]["agent"]);
        Assert.Equal("OS-101", query.Rows[0]["taskId"]);
        Assert.Equal("high", query.Rows[0]["priority"]);

        var snapshot = await graph.SnapshotAsync(ct: ct);
        Assert.True(snapshot.IsAvailable);
        Assert.Equal(2, snapshot.Nodes.Count);
        Assert.Single(snapshot.Relationships);
        Assert.Equal(1, snapshot.LabelCounts["Agent"]);
        Assert.Equal(1, snapshot.LabelCounts["Task"]);
    }

    [Fact]
    public async Task Queries_emit_opentelemetry_activities_on_IntoChat_RelateDb()
    {
        var ct = TestContext.Current.CancellationToken;
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == RelateDbTelemetry.SourceName,
            Sample = static (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (activities) { activities.Add(activity); }
            },
        };
        ActivitySource.AddActivityListener(listener);

        using var graph = new RelateGraphService();
        var result = await graph.QueryAsync("RETURN 1 AS ok", ct: ct);

        if (graph.IsAvailable)
        {
            Assert.True(result.Succeeded, result.Error);
        }

        Activity? recorded;
        lock (activities)
        {
            recorded = activities.LastOrDefault(a => a.OperationName == "cypher.query");
        }
        Assert.NotNull(recorded);
        Assert.Equal("relatedb", recorded!.GetTagItem("db.system"));
        Assert.Equal("cypher.query", recorded.GetTagItem("db.operation.name"));
        Assert.Equal("RETURN 1 AS ok", recorded.GetTagItem("db.statement"));
        Assert.NotNull(recorded.GetTagItem("db.relatedb.elapsed_ms"));
    }

    [Fact]
    public async Task Relate_studio_endpoints_require_auth_and_execute_queries()
    {
        var ct = TestContext.Current.CancellationToken;
        var ambient = new TestCallerAmbient();
        using var graph = new RelateGraphService();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<ICallerAmbient>(ambient);
        builder.Services.AddSingleton<IRelateGraph>(graph);

        await using var app = builder.Build();
        RelateDashboard.MapRelateEndpoints(app);
        await app.StartAsync(ct);

        var baseAddress = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.Single();

        using var client = new HttpClient { BaseAddress = new Uri(baseAddress) };

        // 1. Unauthenticated callers are rejected with 401 on UI and API routes.
        var unauthPage = await client.GetAsync("/relate/", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthPage.StatusCode);

        var unauthGraph = await client.GetAsync("/relate/api/graph", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthGraph.StatusCode);

        var unauthQuery = await client.PostAsJsonAsync("/relate/api/query", new { cypher = "RETURN 1 AS x" }, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthQuery.StatusCode);

        // 2. Authenticated callers can load the Studio page, snapshot, and execute Cypher 25 queries.
        ambient.Current = IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("local"));

        var authPage = await client.GetAsync("/relate/", ct);
        Assert.Equal(HttpStatusCode.OK, authPage.StatusCode);
        var html = await authPage.Content.ReadAsStringAsync(ct);
        Assert.Contains("RelateDB Studio", html, StringComparison.Ordinal);

        var authQuery = await client.PostAsJsonAsync("/relate/api/query", new { cypher = "RETURN 42 AS answer" }, ct);
        Assert.Equal(HttpStatusCode.OK, authQuery.StatusCode);
        var payload = await authQuery.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (graph.IsAvailable)
        {
            Assert.True(payload.GetProperty("succeeded").GetBoolean());
            Assert.Equal(42L, payload.GetProperty("rows")[0].GetProperty("answer").GetInt64());
        }

        var authGraph = await client.GetAsync("/relate/api/graph", ct);
        Assert.Equal(HttpStatusCode.OK, authGraph.StatusCode);

        await app.StopAsync(ct);
    }

    private sealed class TestCallerAmbient : ICallerAmbient
    {
        public Caller? Current { get; set; }

        public IDisposable Enter(Caller caller)
        {
            var previous = Current;
            Current = caller;
            return new Scope(this, previous);
        }

        private sealed class Scope(TestCallerAmbient owner, Caller? previous) : IDisposable
        {
            public void Dispose() => owner.Current = previous;
        }
    }
}
