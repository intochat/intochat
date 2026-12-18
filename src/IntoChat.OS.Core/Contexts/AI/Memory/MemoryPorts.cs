using DigitalBrain;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Explicit DDD Domain Port for optional graph &amp; working-memory projections, with a <see cref="NoOp"/> Null-Object
/// implementation so minimal hosts and unit tests never rely on broad try/catch exception swallowing.
/// </summary>
internal interface IMemoryGraphPort
{
    Task ProjectRecordsAsync(
        IReadOnlyList<MemoryEntryRecord> records,
        MemoryEntity[]? extraEntities,
        MemoryLink[]? extraLinks,
        bool flush,
        CancellationToken ct);

    Task DeleteMemoryNodeAsync(MemoryId id, CancellationToken ct);

    Task<(string? Name, string? Email, string? Organization, string[] OpenCommitments)> QueryPersonAsync(
        string normalizedQuery,
        CancellationToken ct);

    Task<(string? Title, string? Summary, string[] Decisions, string[] ActionItems)> QueryRecordingAsync(
        string fileId,
        CancellationToken ct);

    static readonly IMemoryGraphPort NoOp = new NullMemoryGraphPort();

    private sealed partial class NullMemoryGraphPort : IMemoryGraphPort
    {
        public Task ProjectRecordsAsync(
            IReadOnlyList<MemoryEntryRecord> records,
            MemoryEntity[]? extraEntities,
            MemoryLink[]? extraLinks,
            bool flush,
            CancellationToken ct) => Task.CompletedTask;

        public Task DeleteMemoryNodeAsync(MemoryId id, CancellationToken ct) => Task.CompletedTask;

        public Task<(string? Name, string? Email, string? Organization, string[] OpenCommitments)> QueryPersonAsync(
            string normalizedQuery,
            CancellationToken ct) => Task.FromResult<(string?, string?, string?, string[])>((null, null, null, []));

        public Task<(string? Title, string? Summary, string[] Decisions, string[] ActionItems)> QueryRecordingAsync(
            string fileId,
            CancellationToken ct) => Task.FromResult<(string?, string?, string[], string[])>((null, null, [], []));
    }
}

/// <summary>
/// Unified Port 2 (<see cref="IBrainGraphStore"/>) adapter implementing <see cref="IMemoryGraphPort"/>
/// without bypassing the 4-port brain persistence boundary.
/// </summary>
internal sealed partial class BrainGraphStoreMemoryPort(
    IBrainGraphStore graphStore,
    BrainId brain,
    ILogger logger) : IMemoryGraphPort
{
    public async Task ProjectRecordsAsync(
        IReadOnlyList<MemoryEntryRecord> records,
        MemoryEntity[]? extraEntities,
        MemoryLink[]? extraLinks,
        bool flush,
        CancellationToken ct)
    {
        _ = flush;
        try
        {
            var (entities, links) = MemoryProjectionBuilder.BuildGraphMutations(records, extraEntities, extraLinks);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var nodes = entities.Select(static e =>
            {
                var props = e.Properties is null
                    ? new Dictionary<string, object?>(StringComparer.Ordinal)
                    : new Dictionary<string, object?>(e.Properties, StringComparer.Ordinal);
                props[string.IsNullOrWhiteSpace(e.KeyProperty) ? "id" : e.KeyProperty] = e.KeyValue;
                return new GraphNodeRecord(
                    NodeId: e.KeyValue,
                    Labels: [string.IsNullOrWhiteSpace(e.Kind) ? "Concept" : e.Kind],
                    Properties: props);
            }).ToArray();
            var edges = links.Select(l => new GraphEdgeRecord(
                FromNodeId: l.FromKeyValue,
                ToNodeId: l.ToKeyValue,
                RelationshipType: l.RelationType,
                Weight: 1.0f,
                UpdatedAtUnixMs: nowMs))
                .ToArray();

            if (nodes.Length > 0 || edges.Length > 0)
            {
                await graphStore.UpsertGraphBatchAsync(brain, nodes, edges, ct).ConfigureAwait(false);
            }
        }
#pragma warning disable CA1031
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            Warn_BrainGraphStore_batch_projection_skipped(logger, ex);
        }
    }

    public async Task DeleteMemoryNodeAsync(MemoryId id, CancellationToken ct)
    {
        try
        {
            const string cypher = """
                MERGE (ctx:ContextRay {id: $ctxId})
                SET ctx.kind = 'inhibited', ctx.inhibitedAtMs = $nowMs, ctx.targetMemoryId = $id
                WITH ctx
                MATCH (n) WHERE n.memoryId = $id
                SET n.inhibited = true, n.inhibitedAtMs = $nowMs
                MERGE (ctx)-[r:INHIBITS]->(n)
                SET r.weight = -1.0, r.updatedUnixMs = $nowMs
                """;
            await graphStore.QueryAsync(
                brain,
                cypher,
                new Dictionary<string, object?>
                {
                    ["id"] = id.Value,
                    ["ctxId"] = $"ctx:inhibit:{id.Value}",
                    ["nowMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                },
                new GraphQueryLimits(MaxRows: 1, AllowWrites: true),
                ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            Warn_BrainGraphStore_inhibitory_forgetting_edge_skipped(logger, ex);
        }
    }

    public async Task<(string? Name, string? Email, string? Organization, string[] OpenCommitments)> QueryPersonAsync(
        string normalizedQuery,
        CancellationToken ct)
    {
        try
        {
            const string cypher = """
                MATCH (p:Person)
                WHERE toLower(coalesce(p.name, '')) CONTAINS $q OR toLower(coalesce(p.email, '')) CONTAINS $q
                OPTIONAL MATCH (p)-[:AFFILIATED_WITH]->(o:Organization)
                OPTIONAL MATCH (a:ActionItem {status: 'open'})-[:ASSIGNED_TO]->(p)
                RETURN p.name AS name, p.email AS email, o.name AS org, collect(DISTINCT a.text) AS commitments
                LIMIT 5
                """;
            var res = await graphStore.QueryAsync(
                brain,
                cypher,
                new Dictionary<string, object?> { ["q"] = normalizedQuery.ToLowerInvariant() },
                new GraphQueryLimits(MaxRows: 5, AllowWrites: false),
                ct).ConfigureAwait(false);
            if (res.Succeeded && res.Rows.Count > 0)
            {
                var row = res.Rows[0];
                var name = row.TryGetValue("name", out var n) ? n?.ToString() : null;
                var email = row.TryGetValue("email", out var e) ? e?.ToString() : null;
                var org = row.TryGetValue("org", out var o) ? o?.ToString() : null;
                var commitments = row.TryGetValue("commitments", out var c) ? ExtractStringArray(c) : [];
                return (name, email, org, commitments);
            }
        }
#pragma warning disable CA1031
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            Warn_BrainGraphStore_PersonBrief_lookup_skipped(logger, ex);
        }

        return (null, null, null, []);
    }

    public async Task<(string? Title, string? Summary, string[] Decisions, string[] ActionItems)> QueryRecordingAsync(
        string fileId,
        CancellationToken ct)
    {
        try
        {
            const string cypher = """
                MATCH (r:Recording {fileId: $fileId})
                OPTIONAL MATCH (r)-[:PRODUCED_DECISION]->(d:Decision)
                OPTIONAL MATCH (r)-[:PRODUCED_ACTION]->(a:ActionItem)
                RETURN r.title AS title, r.summary AS summary, collect(DISTINCT d.text) AS decisions, collect(DISTINCT a.text) AS actions
                LIMIT 1
                """;
            var res = await graphStore.QueryAsync(
                brain,
                cypher,
                new Dictionary<string, object?> { ["fileId"] = fileId },
                new GraphQueryLimits(MaxRows: 1, AllowWrites: false),
                ct).ConfigureAwait(false);
            if (res.Succeeded && res.Rows.Count > 0)
            {
                var row = res.Rows[0];
                var title = row.TryGetValue("title", out var t) ? t?.ToString() : null;
                var summary = row.TryGetValue("summary", out var s) ? s?.ToString() : null;
                var decisions = row.TryGetValue("decisions", out var d) ? ExtractStringArray(d) : [];
                var actions = row.TryGetValue("actions", out var a) ? ExtractStringArray(a) : [];
                return (title, summary, decisions, actions);
            }
        }
#pragma warning disable CA1031
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            Warn_BrainGraphStore_ReadRecording_lookup_skipped(logger, ex);
        }

        return (null, null, [], []);
    }

    private static string[] ExtractStringArray(object? value)
    {
        if (value is System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Array } arr)
        {
            var list = new List<string>();
            foreach (var item in arr.EnumerateArray())
            {
                var s = item.ValueKind == System.Text.Json.JsonValueKind.String ? item.GetString() : item.ToString();
                if (!string.IsNullOrWhiteSpace(s))
                {
                    list.Add(s);
                }
            }

            return [.. list];
        }

        if (value is IEnumerable<object?> seq)
        {
            return [.. seq.Select(static x => x?.ToString()).Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s!)];
        }

        return [];
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "IBrainGraphStore batch projection in PersonalMemoryNeuron skipped.")]
    private static partial void Warn_BrainGraphStore_batch_projection_skipped(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IBrainGraphStore inhibitory forgetting edge write on ForgetEntry skipped.")]
    private static partial void Warn_BrainGraphStore_inhibitory_forgetting_edge_skipped(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IBrainGraphStore PersonBrief lookup skipped.")]
    private static partial void Warn_BrainGraphStore_PersonBrief_lookup_skipped(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "IBrainGraphStore ReadRecording lookup skipped.")]
    private static partial void Warn_BrainGraphStore_ReadRecording_lookup_skipped(ILogger logger, Exception exception);
}
