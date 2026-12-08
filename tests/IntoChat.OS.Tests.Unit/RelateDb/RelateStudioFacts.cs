using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.RelateDb;

// The RelateDB studio (/relate/) is a local developer tool: local-only, the brain owner in person only, read-only by default,
// same-origin JSON only, bounded, and never logging statements.
public sealed class RelateStudioFacts
{
    // The kernel owner's brain; callers arrive as the edge mints them, unstood, and the studio's filter stands them (Decide/Stood)
    // against Members, the membership the identity edge would read.
    private static readonly BrainId Brain = new(RelateDashboard.KernelOwnerBrain);
    private static EdgeAuthority Edge => IntoChat.OS.Tests.TestEdge.Authority;
    private static Actor.Person Ann => new("ann", "ann");
    private static Caller Owner => Edge.Person("ann", "ann", Brain);

    private static readonly Member[] Members =
    [
        new() { PrincipalId = "ann", AccountId = "ann", BrainId = RelateDashboard.KernelOwnerBrain, Role = MemberRole.Owner, DisplayName = "m", JoinedAt = DateTimeOffset.UnixEpoch },
        new() { PrincipalId = "bob", AccountId = "bob", BrainId = RelateDashboard.KernelOwnerBrain, Role = MemberRole.Member, DisplayName = "m", JoinedAt = DateTimeOffset.UnixEpoch },
        new() { PrincipalId = "alice", AccountId = "alice", BrainId = "alice-brain", Role = MemberRole.Owner, DisplayName = "m", JoinedAt = DateTimeOffset.UnixEpoch },
        new() { PrincipalId = "try-0123", AccountId = "try-0123", BrainId = "try-0123", Role = MemberRole.Owner, DisplayName = "m", JoinedAt = DateTimeOffset.UnixEpoch },
    ];

    [OwnerDelegate("test.relate")]
    private sealed class TestDelegate;

    [Fact]
    public async Task A_cloud_profile_host_answers_404_for_the_studio_and_its_query_api()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        await using var host = await StudioHost.StartAsync(graph, Owner, topology: IntoChatOSNames.TopologyCloud, dashboard: true, ct: ct);

        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync(RelateDashboard.TrailingPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.PostQueryAsync("RETURN 1 AS x", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync(RelateDashboard.GraphApiPath, ct)).StatusCode);
    }

    [Fact]
    public async Task Without_the_dashboard_the_studio_is_not_mapped_even_locally()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        await using var host = await StudioHost.StartAsync(graph, Owner, topology: IntoChatOSNames.TopologyLocal, dashboard: false, ct: ct);

        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync(RelateDashboard.TrailingPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.PostQueryAsync("RETURN 1 AS x", ct)).StatusCode);
    }

    [Theory]
    [InlineData(true, IntoChatOSNames.TopologyLocal, true)]
    [InlineData(true, IntoChatOSNames.TopologyLocalCloud, true)]
    [InlineData(true, null, true)]
    [InlineData(true, IntoChatOSNames.TopologyCloud, false)]
    [InlineData(true, "unknown", false)]
    [InlineData(false, IntoChatOSNames.TopologyLocal, false)]
    public void The_studio_maps_only_beside_the_dashboard_on_a_local_topology(bool dashboard, string? topology, bool maps)
        => Assert.Equal(maps, RelateDashboard.MapsOn(dashboard, topology));

    [Fact]
    public async Task A_local_dashboard_host_serves_the_owner_the_studio_with_strict_headers()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        await using var host = await StudioHost.StartAsync(graph, Owner, topology: IntoChatOSNames.TopologyLocal, dashboard: true, ct: ct);

        var page = await host.Client.GetAsync(RelateDashboard.TrailingPath, ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("RelateDB Studio", await page.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        Assert.Equal("no-store", page.Headers.CacheControl?.ToString());
        Assert.Equal("nosniff", Assert.Single(page.Headers.GetValues("X-Content-Type-Options")));
        var csp = Assert.Single(page.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", csp, StringComparison.Ordinal);
    }

    public static TheoryData<string> RefusedCallers => new(
        "member", "guest", "day0-visitor", "agent", "app", "delegated", "relayed", "remote", "in-conversation",
        "owner-of-another-brain", "person-not-a-member", "owner-acting-in-another-brain");

    // Each as the edge mints it, before standing: the filter's Decide/Stood proves what standing it has.
    private static Caller RefusedCaller(string kind) => kind switch
    {
        "member" => Edge.Person("bob", "bob", Brain),
        "guest" => Edge.Guest("ann", "ann", Brain),
        // A Day0 ephemeral visitor owns its own try- brain, and is still refused.
        "day0-visitor" => Edge.Person("try-0123", "try-0123", new BrainId("try-0123")),
        "agent" => Edge.Agent(Ann, Brain),
        "app" => Edge.App("cli", Ann, Brain),
        "delegated" => Edge.OnBehalfOf(Ann, Brain, typeof(TestDelegate)),
        "relayed" => Edge.RelayedPerson("ann", "ann", Brain),
        "remote" => Edge.VerifiedRemotePerson("ann", "ann", Brain),
        "in-conversation" => Edge.Person("ann", "ann", Brain, conversation: "c-1"),
        // A self-registered owner of their own brain on the same kernel: the studio is the kernel owner's tool, not theirs.
        "owner-of-another-brain" => Edge.Person("alice", "alice", new BrainId("alice-brain")),
        "person-not-a-member" => Edge.Person("carol", "carol", Brain),
        "owner-acting-in-another-brain" => Edge.ActingIn(Owner, new BrainId("alice-brain")),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static TheoryData<string> PreStoodCallers => new(
        "member", "guest", "day0-visitor", "agent", "app", "edge-app", "delegated", "relayed", "remote", "in-conversation");

    // The predicate alone, over callers already stood as the edge would stand them.
    private static Caller PreStood(string kind) => kind switch
    {
        "member" => TestCallers.Stand(Edge.Person("bob", "bob", Brain), Standing.Member),
        "guest" => TestCallers.Stand(Edge.Guest("ann", "ann", Brain), Standing.Owner),
        "day0-visitor" => TestCallers.Stand(Edge.Person("try-0123", "try-0123", new BrainId("try-0123")), Standing.Owner),
        "agent" => TestCallers.Stand(Edge.Agent(Ann, Brain), Standing.Owner),
        "app" => TestCallers.Stand(Edge.App("cli", Ann, Brain), Standing.Owner),
        "edge-app" => TestCallers.Stand(Edge.App("cli", Ann, Brain), Standing.Owner, presentEdgeApp: true),
        "delegated" => TestCallers.Stand(Edge.OnBehalfOf(Ann, Brain, typeof(TestDelegate)), Standing.Owner),
        "relayed" => TestCallers.Stand(Edge.RelayedPerson("ann", "ann", Brain), Standing.Owner),
        "remote" => TestCallers.Stand(Edge.VerifiedRemotePerson("ann", "ann", Brain), Standing.Owner),
        "in-conversation" => TestCallers.Stand(Edge.Person("ann", "ann", Brain, conversation: "c-1"), Standing.Owner),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [Theory]
    [MemberData(nameof(PreStoodCallers))]
    public void Only_a_stood_owner_in_person_passes_the_predicate(string kind)
    {
        Assert.True(RelateDashboard.IsOwnerInPerson(TestCallers.Stand(Owner, Standing.Owner)));
        Assert.True(RelateDashboard.IsOwnerInPerson(TestCallers.Stand(Edge.Person("ext-ann", "acct-ann", new BrainId("try-claimed")), Standing.Owner)));
        Assert.False(RelateDashboard.IsOwnerInPerson(Owner));
        Assert.False(RelateDashboard.IsOwnerInPerson(PreStood(kind)));
    }

    [Fact]
    public async Task A_caller_carrying_owner_standing_of_its_own_is_restood_by_the_edge()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        // bob claims Owner; the edge reads his membership and stands him as the member he is.
        await using var host = await StudioHost.StartAsync(graph, TestCallers.Stand(Edge.Person("bob", "bob", Brain), Standing.Owner), ct: ct);

        var response = await host.Client.GetAsync(RelateDashboard.TrailingPath, ct);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("owner presence required", await response.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(RefusedCallers))]
    public async Task Everyone_but_the_owner_in_person_is_refused_on_every_studio_route(string kind)
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        await using var host = await StudioHost.StartAsync(graph, RefusedCaller(kind), ct: ct);

        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(RelateDashboard.TrailingPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(RelateDashboard.GraphApiPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.PostQueryAsync("RETURN 1 AS x", ct)).StatusCode);
    }

    [Fact]
    public async Task No_caller_gets_401_on_every_studio_route()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        await using var host = await StudioHost.StartAsync(graph, caller: null, ct: ct);

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync(RelateDashboard.TrailingPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync(RelateDashboard.GraphApiPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.PostQueryAsync("RETURN 1 AS x", ct)).StatusCode);
    }

    [Fact]
    public async Task The_owner_runs_a_read()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        await using var host = await StudioHost.StartAsync(graph, Owner, ct: ct);

        var response = await host.PostQueryAsync("RETURN 42 AS answer", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        if (!graph.IsAvailable) { return; }
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(payload.GetProperty("succeeded").GetBoolean());
        Assert.Equal(42L, payload.GetProperty("rows")[0].GetProperty("answer").GetInt64());
    }

    [Theory]
    [InlineData("MERGE (n:Probe {id: 1}) RETURN n")]
    [InlineData("CREATE (:Probe {id: 1})")]
    [InlineData("MATCH (n:Seed) SET n.touched = true")]
    [InlineData("MATCH (n:Seed) DETACH DELETE n")]
    [InlineData("MATCH (n:Seed) REMOVE n.id")]
    [InlineData("MATCH (n:Seed) CALL { WITH n SET n.z = 2 } RETURN n")]
    [InlineData("FOREACH (x IN [1] | CREATE (:Probe))")]
    [InlineData("CREATE INDEX probe_idx FOR (n:Seed) ON (n.id)")]
    [InlineData("CALL db.createLabel('Probe')")]
    public async Task Writes_and_schema_statements_are_refused_by_default_and_change_nothing(string cypher)
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        if (!graph.IsAvailable) { return; }
        Assert.True((await graph.UpsertNodeAsync("Seed", "id", 7, ct: ct)).Succeeded);
        await using var host = await StudioHost.StartAsync(graph, Owner, ct: ct);

        var response = await host.PostQueryAsync(cypher, ct);
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.False(payload.GetProperty("succeeded").GetBoolean());
        Assert.StartsWith("Read-only", payload.GetProperty("error").GetString(), StringComparison.Ordinal);

        var after = await graph.SnapshotAsync(ct: ct);
        var seed = Assert.Single(after.Nodes);
        Assert.Equal(["Seed"], seed.Labels);
        Assert.Equal(7L, Convert.ToInt64(seed.Properties["id"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Single(seed.Properties);
        var labels = await graph.QueryAsync("CALL db.labels() YIELD label RETURN label", ct: ct);
        Assert.DoesNotContain(labels.Rows, row => Equals(row["label"], "Probe"));
        var indexes = await graph.QueryAsync("SHOW INDEXES", ct: ct);
        Assert.DoesNotContain(indexes.Rows, row => row.Values.Any(v => Equals(v, "probe_idx")));
    }

    [Theory]
    [InlineData("MATCH (n) RETURN n; CREATE (:Probe)")]
    [InlineData("RETURN 1 AS x; CREATE (:Probe)")]
    [InlineData("MATCH (n) RETURN n /* ; */ ; CREATE (:Probe)")]
    public async Task A_second_statement_after_a_semicolon_is_refused_and_creates_nothing(string cypher)
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        if (!graph.IsAvailable) { return; }
        await using var host = await StudioHost.StartAsync(graph, Owner, ct: ct);

        var payload = await (await host.PostQueryAsync(cypher, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.False(payload.GetProperty("succeeded").GetBoolean());
        Assert.Empty((await graph.SnapshotAsync(ct: ct)).Nodes);
    }

    [Fact]
    public async Task A_semicolon_inside_a_string_literal_is_still_a_read()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        if (!graph.IsAvailable) { return; }
        await using var host = await StudioHost.StartAsync(graph, Owner, ct: ct);

        var payload = await (await host.PostQueryAsync("RETURN 'a; CREATE (:Probe)' AS x", ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(payload.GetProperty("succeeded").GetBoolean(), payload.GetProperty("error").GetString());
        Assert.Equal("a; CREATE (:Probe)", payload.GetProperty("rows")[0].GetProperty("x").GetString());
        Assert.Empty((await graph.SnapshotAsync(ct: ct)).Nodes);
    }

    [Theory]
    [InlineData("CREATE (:Smuggled {id: 1}) RETURN 1 AS x")]
    [InlineData("CALL db.createLabel('Smuggled')")]
    [InlineData("MATCH (n:Seed) SET n.touched = true RETURN n")]
    public async Task A_write_smuggled_into_the_read_path_is_rolled_back(string cypher)
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        if (!graph.IsAvailable) { return; }
        Assert.True((await graph.UpsertNodeAsync("Seed", "id", 7, ct: ct)).Succeeded);

        var ran = graph.ReadRolledBack(cypher, RelateDashboard.MaxRows);
        Assert.True(ran.Succeeded, ran.Error);

        var seed = Assert.Single((await graph.SnapshotAsync(ct: ct)).Nodes);
        Assert.Equal(["Seed"], seed.Labels);
        Assert.Single(seed.Properties);
        var labels = await graph.QueryAsync("CALL db.labels() YIELD label RETURN label", ct: ct);
        Assert.DoesNotContain(labels.Rows, row => Equals(row["label"], "Smuggled"));
    }

    [Fact]
    public async Task Writes_run_only_when_the_host_explicitly_allows_them()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        if (!graph.IsAvailable) { return; }
        await using var host = await StudioHost.StartAsync(graph, Owner, allowWrites: true, ct: ct);

        var payload = await (await host.PostQueryAsync("CREATE (:Probe {id: 1})", ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(payload.GetProperty("succeeded").GetBoolean(), payload.GetProperty("error").GetString());
        Assert.Single((await graph.SnapshotAsync(ct: ct)).Nodes);
    }

    [Fact]
    public async Task A_post_must_be_json()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        await using var host = await StudioHost.StartAsync(graph, Owner, ct: ct);

        using var form = new HttpRequestMessage(HttpMethod.Post, RelateDashboard.QueryApiPath)
        {
            Content = new StringContent("{\"cypher\":\"RETURN 1\"}", Encoding.UTF8, "text/plain"),
        };
        form.Headers.Add("Origin", host.Origin);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await host.Client.SendAsync(form, ct)).StatusCode);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("https://evil.example", null)]
    [InlineData("null", null)]
    [InlineData(null, "https://evil.example/relate/")]
    public async Task A_post_from_another_origin_or_without_one_is_refused(string? origin, string? referer)
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        await using var host = await StudioHost.StartAsync(graph, Owner, ct: ct);

        using var request = StudioHost.Query("RETURN 1 AS x");
        if (origin is not null) { request.Headers.Add("Origin", origin); }
        if (referer is not null) { request.Headers.Referrer = new Uri(referer); }
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(request, ct)).StatusCode);
    }

    [Fact]
    public async Task A_same_origin_referer_stands_in_for_a_missing_origin()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        await using var host = await StudioHost.StartAsync(graph, Owner, ct: ct);

        using var request = StudioHost.Query("RETURN 1 AS x");
        request.Headers.Referrer = new Uri(host.Origin + RelateDashboard.TrailingPath);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.SendAsync(request, ct)).StatusCode);
    }

    [Fact]
    public async Task Rows_are_capped_and_marked_truncated()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        if (!graph.IsAvailable) { return; }
        await using var host = await StudioHost.StartAsync(graph, Owner, ct: ct);

        var payload = await (await host.PostQueryAsync("UNWIND range(1, 5000) AS x RETURN x", ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(RelateDashboard.MaxRows, payload.GetProperty("rows").GetArrayLength());
        Assert.True(payload.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task An_oversized_body_or_statement_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        using var graph = new RelateGraphService();
        await using var host = await StudioHost.StartAsync(graph, Owner, ct: ct);

        var tooLong = "RETURN '" + new string('a', RelateDashboard.MaxCypherLength) + "' AS x";
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await host.PostQueryAsync(tooLong, ct)).StatusCode);
        var tooBig = "RETURN '" + new string('a', RelateDashboard.MaxRequestBytes) + "' AS x";
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await host.PostQueryAsync(tooBig, ct)).StatusCode);
    }

    [Fact]
    public async Task Snapshot_sizes_from_the_query_string_are_clamped()
    {
        var ct = TestContext.Current.CancellationToken;
        var graph = new RecordingGraph();
        await using var host = await StudioHost.StartAsync(graph, Owner, ct: ct);

        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync(RelateDashboard.GraphApiPath + "?maxNodes=2147483647&maxRelationships=-5", ct)).StatusCode);
        Assert.Equal((RelateDashboard.MaxSnapshotNodes, 1), graph.LastSnapshot);
    }

    [Fact]
    public async Task A_query_past_the_timeout_answers_504()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new DigitalBrain.Testing.TestClock(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        var graph = new RecordingGraph { HoldUntilReleased = true };
        try
        {
            await using var host = await StudioHost.StartAsync(graph, Owner, timeout: TimeSpan.FromSeconds(5), clock: clock, ct: ct);

            var queryTask = host.PostQueryAsync("RETURN 1 AS x", ct);
            await clock.AdvanceWhenScheduledAsync(expectedDue: TimeSpan.FromSeconds(5), ct: ct);

            Assert.Equal(HttpStatusCode.GatewayTimeout, (await queryTask).StatusCode);
        }
        finally
        {
            graph.Release();
        }
    }

    [Fact]
    public async Task A_bounded_query_puts_no_statement_on_its_trace()
    {
        var ct = TestContext.Current.CancellationToken;
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == RelateDbTelemetry.SourceName,
            Sample = static (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => { lock (activities) { activities.Add(activity); } },
        };
        ActivitySource.AddActivityListener(listener);
        using var graph = new RelateGraphService();

        await graph.QueryBoundedAsync("RETURN 'secret-marker' AS x", null, new RelateQueryBounds(10), ct);

        lock (activities)
        {
            var recorded = Assert.Single(activities, a => a.OperationName == "cypher.bounded_query");
            Assert.Null(recorded.GetTagItem("db.statement"));
            Assert.DoesNotContain(recorded.TagObjects, tag => tag.Value?.ToString()?.Contains("secret-marker", StringComparison.Ordinal) == true);
        }
    }

    private sealed class StudioHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private StudioHost(WebApplication app, HttpClient client, string origin)
        {
            _app = app;
            Client = client;
            Origin = origin;
        }

        public HttpClient Client { get; }
        public string Origin { get; }

        // topology null maps the endpoints directly (the map condition has its own facts); otherwise MapRelateDashboard decides.
        public static async Task<StudioHost> StartAsync(
            IRelateGraphStore graph, Caller? caller, string? topology = null, bool dashboard = true, bool allowWrites = false,
            TimeSpan? timeout = null, TimeProvider? clock = null, CancellationToken ct = default)
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton<ICallerAmbient>(new FixedCaller(caller));
            builder.Services.AddSingleton(Edge);
            builder.Services.AddSingleton<IBrainAccess>(new FixedMembers());
            builder.Services.AddSingleton<IRelateGraphs>(new FixedGraphs(graph));
            if (clock is not null) { builder.Services.AddKeyedSingleton<TimeProvider>(typeof(RelateDashboard), clock); }
            if (topology is not null)
            {
                builder.Configuration[IntoChatOSNames.TopologyKey] = topology;
                var server = new IntoChatOSServerBuilder();
                if (dashboard) { server.UseOrleansDashboard(); }
                builder.Services.AddSingleton(server);
            }
            var app = builder.Build();
            if (topology is null) { RelateDashboard.MapRelateEndpoints(app, allowWrites, timeout); }
            else if (dashboard) { app.MapRelateDashboard(); }
            await app.StartAsync(ct);
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return new StudioHost(app, new HttpClient { BaseAddress = new Uri(address) }, address.TrimEnd('/'));
        }

        public static HttpRequestMessage Query(string cypher)
            => new(HttpMethod.Post, RelateDashboard.QueryApiPath) { Content = JsonContent.Create(new { cypher }) };

        public async Task<HttpResponseMessage> PostQueryAsync(string cypher, CancellationToken ct)
        {
            using var request = Query(cypher);
            request.Headers.Add("Origin", Origin);
            return await Client.SendAsync(request, ct);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    // The membership the identity edge would read: one row per principal and brain in Members.
    private sealed class FixedMembers : IBrainAccess
    {
        public ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Members.FirstOrDefault(m => m.PrincipalId == principalId && m.BrainId == brainId));
    }

    private sealed class FixedCaller(Caller? caller) : ICallerAmbient
    {
        public Caller? Current => caller;
        public IDisposable Enter(Caller next) => throw new NotSupportedException();
    }

    private sealed class FixedGraphs(IRelateGraphStore graph) : IRelateGraphs
    {
        public IRelateGraphStore For(BrainId brain) => graph;
    }

    private sealed class RecordingGraph : IRelateGraphStore
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool HoldUntilReleased { get; init; }
        public (int Nodes, int Relationships) LastSnapshot { get; private set; }
        public bool IsAvailable => true;
        public string? UnavailableReason => null;

        public void Release() => _release.TrySetResult();

        public Task<RelateQueryResult> QueryAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
            => HoldUntilReleased
                ? WaitUntilReleasedAsync(ct)
                : Task.FromResult(new RelateQueryResult([], [], 0));

        private async Task<RelateQueryResult> WaitUntilReleasedAsync(CancellationToken ct)
        {
            await _release.Task.WaitAsync(ct);
            return new RelateQueryResult([], [], 0);
        }

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
        {
            LastSnapshot = (maxNodes, maxRelationships);
            return Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(StringComparer.Ordinal), true));
        }

        public void Dispose() { }
    }
}
