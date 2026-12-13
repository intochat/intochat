using System.Diagnostics;
using IntoChat.OS.Modules.RelateDb;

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
            recorded = activities.LastOrDefault(a =>
                a.OperationName == "cypher.query"
                && Equals(a.GetTagItem("db.statement"), "RETURN 1 AS ok"));
        }
        Assert.NotNull(recorded);
        Assert.Equal("relatedb", recorded!.GetTagItem("db.system"));
        Assert.Equal("cypher.query", recorded.GetTagItem("db.operation.name"));
        Assert.Equal("RETURN 1 AS ok", recorded.GetTagItem("db.statement"));
        Assert.NotNull(recorded.GetTagItem("db.relatedb.elapsed_ms"));
    }
}
