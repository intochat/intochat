using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>OpenTelemetry instrumentation source for IntoChat personal &amp; knowledge memory operations.</summary>
public static class MemoryTelemetry
{
    public const string SourceName = "IntoChat.Memory";
    public static readonly ActivitySource Source = new(SourceName);
}

/// <summary>
/// RelateDB Cypher 25 persistence engine for the brain's canonical memory graph:
/// batched <c>UNWIND</c> node and relationship upserts plus <c>[:SUPERSEDES]</c> lineage mutations.
/// Contains zero NLP/domain heuristics.
/// </summary>
internal static class MemoryGraphOntology
{
    /// <summary>
    /// Groups <see cref="MemoryEntity"/> and <see cref="MemoryLink"/> arrays by label/relationship type and executes
    /// batched parameterized Cypher 25 <c>UNWIND</c> statements instead of N serial FFI round-trips.
    /// </summary>
    public static async Task<int> ExecuteBatchedGraphWriteAsync(
        IRelateGraph graph,
        IReadOnlyList<MemoryEntity> entities,
        IReadOnlyList<MemoryLink> links,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(graph);
        using var activity = MemoryTelemetry.Source.StartActivity("memory.graph.batch_link");
        activity?.SetTag("memory.entities_count", entities.Count);
        activity?.SetTag("memory.links_count", links.Count);

        var written = 0;

        foreach (var group in entities.GroupBy(static e => (e.Kind, e.KeyProperty)))
        {
            ValidateCypherIdentifier(group.Key.Kind);
            ValidateCypherIdentifier(group.Key.KeyProperty);

            var rows = new List<Dictionary<string, object?>>(group.Count());
            foreach (var entity in group)
            {
                var props = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (entity.Properties is not null)
                {
                    foreach (var (k, v) in entity.Properties)
                    {
                        if (v is not null)
                        {
                            props[k] = v;
                        }
                    }
                }
                props[group.Key.KeyProperty] = entity.KeyValue;
                rows.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["key"] = entity.KeyValue,
                    ["props"] = props,
                });
            }

            var cypher = $"UNWIND $rows AS row MERGE (n:{group.Key.Kind} {{{group.Key.KeyProperty}: row.key}}) SET n += row.props";
            var res = await graph.Mutate(cypher, new Dictionary<string, object?> { ["rows"] = rows }, ct).ConfigureAwait(false);
            RequireSucceeded(res, $"batch nodes {group.Key.Kind}");
            written += rows.Count;
        }

        foreach (var group in links.GroupBy(static l => (l.FromKind, l.FromKeyProperty, l.RelationType, l.ToKind, l.ToKeyProperty)))
        {
            ValidateCypherIdentifier(group.Key.FromKind);
            ValidateCypherIdentifier(group.Key.FromKeyProperty);
            ValidateCypherIdentifier(group.Key.RelationType);
            ValidateCypherIdentifier(group.Key.ToKind);
            ValidateCypherIdentifier(group.Key.ToKeyProperty);

            var rows = group.Select(static l => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["fromKey"] = l.FromKeyValue,
                ["toKey"] = l.ToKeyValue,
            }).ToList();

            var cypher =
                $"UNWIND $rows AS row " +
                $"MERGE (a:{group.Key.FromKind} {{{group.Key.FromKeyProperty}: row.fromKey}}) " +
                $"MERGE (b:{group.Key.ToKind} {{{group.Key.ToKeyProperty}: row.toKey}}) " +
                $"MERGE (a)-[:{group.Key.RelationType}]->(b)";

            var res = await graph.Mutate(cypher, new Dictionary<string, object?> { ["rows"] = rows }, ct).ConfigureAwait(false);
            RequireSucceeded(res, $"batch relationship {group.Key.RelationType}");
            written += rows.Count;
        }

        return written;
    }

    /// <summary>
    /// Records a rule, preference, or durable fact in RelateDB using the <c>[:SUPERSEDES]</c> lineage pattern
    /// so older beliefs remain auditable while active queries select <c>WHERE NOT ()-[:SUPERSEDES]->(n)</c>.
    /// </summary>
    public static async Task UpsertSupersededMemoryNodeAsync(
        IRelateGraph graph,
        string label,
        string scope,
        string nodeId,
        string subject,
        string body,
        string trust,
        int importance,
        DateTimeOffset recordedAt,
        CancellationToken ct = default)
    {
        ValidateCypherIdentifier(label);
        var cleanSubject = subject.Trim();
        var cypher = $$"""
            MERGE (t:Topic {name: $subject})
            WITH t
            OPTIONAL MATCH (prev:{{label}} {scope: $scope, subjectLower: $subjectLower})
            WHERE prev.id <> $id AND NOT ()-[:SUPERSEDES]->(prev)
            MERGE (curr:{{label}} {id: $id})
            SET curr.scope = $scope,
                curr.subject = $subject,
                curr.subjectLower = $subjectLower,
                curr.text = $body,
                curr.trust = $trust,
                curr.importance = $importance,
                curr.recordedAt = $recordedAt,
                curr.recordedAtMs = $recordedAtMs
            MERGE (curr)-[:ABOUT]->(t)
            FOREACH (old IN CASE WHEN prev IS NULL THEN [] ELSE [prev] END |
                MERGE (curr)-[:SUPERSEDES]->(old))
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
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)));
        return Convert.ToHexStringLower(bytes[..16]);
    }

    private static void RequireSucceeded(RelateQueryResult result, string what)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Memory graph update failed for {what}: {result.Error}");
        }
    }

    private static void ValidateCypherIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || (!char.IsAsciiLetter(value[0]) && value[0] != '_'))
        {
            throw new ArgumentException($"Invalid Cypher identifier '{value}'.", nameof(value));
        }
        for (var i = 1; i < value.Length; i++)
        {
            var ch = value[i];
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '_')
            {
                throw new ArgumentException($"Invalid Cypher identifier '{value}'.", nameof(value));
            }
        }
    }
}
