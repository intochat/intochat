using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

public static class MemoryTelemetry
{
    public const string SourceName = "IntoChat.Memory";
    public static readonly ActivitySource Source = new(SourceName);
}

internal static class MemoryGraphOntology
{
    private const string SupersedesRelation = "SUPERSEDES";
    private const string AboutRelation = "ABOUT";

    public static async Task<int> ExecuteBatchedGraphWriteAsync(
        IRelateGraph graph, IReadOnlyList<MemoryEntity> entities, IReadOnlyList<MemoryLink> links, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(graph);
        using var activity = MemoryTelemetry.Source.StartActivity("memory.graph.batch_link");
        activity?.SetTag("memory.entities_count", entities.Count);
        activity?.SetTag("memory.links_count", links.Count);

        var written = await WriteEntityBatchesAsync(graph, entities, ct).ConfigureAwait(false);
        written += await WriteLinkBatchesAsync(graph, links, ct).ConfigureAwait(false);
        return written;
    }

    public static async Task UpsertSupersededMemoryNodeAsync(
        IRelateGraph graph, string label, string scope, string nodeId, string subject, string body,
        string trust, int importance, DateTimeOffset recordedAt, CancellationToken ct = default)
    {
        CypherIdentifierValidator.ValidateIdentifier(label, nameof(label));
        CypherIdentifierValidator.ValidateLineageTag(SupersedesRelation, nameof(SupersedesRelation));
        var cleanSubject = subject.Trim();
        var cypher = $$"""
            MERGE (t:Topic {name: $subject})
            WITH t
            OPTIONAL MATCH (prev:{{label}} {scope: $scope, subjectLower: $subjectLower})
            WHERE prev.id <> $id AND NOT ()-[:{{SupersedesRelation}}]->(prev)
            MERGE (curr:{{label}} {id: $id})
            SET curr.scope = $scope, curr.subject = $subject, curr.subjectLower = $subjectLower, curr.text = $body,
                curr.trust = $trust, curr.importance = $importance, curr.recordedAt = $recordedAt, curr.recordedAtMs = $recordedAtMs
            MERGE (curr)-[:{{AboutRelation}}]->(t)
            FOREACH (old IN CASE WHEN prev IS NULL THEN [] ELSE [prev] END | MERGE (curr)-[:{{SupersedesRelation}}]->(old))
            """;

        await graph.Mutate(cypher, new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = $"{scope}:{nodeId}",
            ["scope"] = scope,
            ["subject"] = cleanSubject,
            ["subjectLower"] = cleanSubject.ToLowerInvariant(),
            ["body"] = body,
            ["trust"] = trust,
            ["importance"] = importance,
            ["recordedAt"] = recordedAt.ToString("O"),
            ["recordedAtMs"] = recordedAt.ToUnixTimeMilliseconds(),
        }, ct).ConfigureAwait(false);
    }

    public static string DeterministicId(params string[] parts)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)))[..16]);

    private static async Task<int> WriteEntityBatchesAsync(IRelateGraph graph, IReadOnlyList<MemoryEntity> entities, CancellationToken ct)
    {
        var written = 0;
        foreach (var group in entities.GroupBy(static e => (e.Kind, e.KeyProperty)))
        {
            CypherIdentifierValidator.ValidateIdentifier(group.Key.Kind, nameof(group));
            CypherIdentifierValidator.ValidateIdentifier(group.Key.KeyProperty, nameof(group));
            var rows = group.Select(entity => BuildEntityRow(entity, group.Key.KeyProperty)).ToList();
            var cypher = $"UNWIND $rows AS row MERGE (n:{group.Key.Kind} {{{group.Key.KeyProperty}: row.key}}) SET n += row.props";
            RequireSucceeded(await graph.Mutate(cypher, new Dictionary<string, object?> { ["rows"] = rows }, ct).ConfigureAwait(false), $"batch nodes {group.Key.Kind}");
            written += rows.Count;
        }
        return written;
    }

    private static Dictionary<string, object?> BuildEntityRow(MemoryEntity entity, string keyProp)
    {
        var props = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (entity.Properties is not null)
        {
            foreach (var (k, v) in entity.Properties)
            {
                if (v is not null) { props[k] = v; }
            }
        }
        props[keyProp] = entity.KeyValue;
        return new Dictionary<string, object?>(StringComparer.Ordinal) { ["key"] = entity.KeyValue, ["props"] = props };
    }

    private static async Task<int> WriteLinkBatchesAsync(IRelateGraph graph, IReadOnlyList<MemoryLink> links, CancellationToken ct)
    {
        var written = 0;
        foreach (var group in links.GroupBy(static l => (l.FromKind, l.FromKeyProperty, l.RelationType, l.ToKind, l.ToKeyProperty)))
        {
            CypherIdentifierValidator.ValidateIdentifier(group.Key.FromKind, nameof(group));
            CypherIdentifierValidator.ValidateIdentifier(group.Key.FromKeyProperty, nameof(group));
            CypherIdentifierValidator.ValidateIdentifier(group.Key.RelationType, nameof(group));
            CypherIdentifierValidator.ValidateIdentifier(group.Key.ToKind, nameof(group));
            CypherIdentifierValidator.ValidateIdentifier(group.Key.ToKeyProperty, nameof(group));
            var rows = group.Select(static l => new Dictionary<string, object?>(StringComparer.Ordinal) { ["fromKey"] = l.FromKeyValue, ["toKey"] = l.ToKeyValue }).ToList();
            var cypher = $"UNWIND $rows AS row MERGE (a:{group.Key.FromKind} {{{group.Key.FromKeyProperty}: row.fromKey}}) MERGE (b:{group.Key.ToKind} {{{group.Key.ToKeyProperty}: row.toKey}}) MERGE (a)-[:{group.Key.RelationType}]->(b)";
            RequireSucceeded(await graph.Mutate(cypher, new Dictionary<string, object?> { ["rows"] = rows }, ct).ConfigureAwait(false), $"batch relationship {group.Key.RelationType}");
            written += rows.Count;
        }
        return written;
    }

    private static void RequireSucceeded(RelateQueryResult result, string what)
    {
        if (!result.Succeeded) { throw new InvalidOperationException($"Memory graph update failed for {what}: {result.Error}"); }
    }
}
