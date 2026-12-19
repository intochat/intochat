using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Ambystech.Relate;

namespace IntoChat.OS.Modules.RelateDb;

internal static class RelateQueryExecutor
{
    private const int MaxStatementTagLength = 2048;

    public static RelateQueryResult RunRolledBack(
        RelateSession session, string cypher, IReadOnlyDictionary<string, object?> parameters, int maxRows, Stopwatch sw, Activity? activity)
    {
        using var tx = session.BeginTransaction();
        try { return Materialize(tx.Run(cypher, parameters), maxRows, sw, activity); }
        finally { if (tx.IsOpen) { tx.Rollback(); } }
    }

    public static RelateQueryResult Materialize(RelateResult result, int maxRows, Stopwatch sw, Activity? activity)
    {
        var columns = result.Keys.ToArray();
        var rows = new List<IReadOnlyDictionary<string, object?>>(Math.Min(result.Count, maxRows));
        foreach (var record in result.Records)
        {
            if (rows.Count == maxRows) { break; }
            var dict = new Dictionary<string, object?>(columns.Length, StringComparer.Ordinal);
            for (var i = 0; i < columns.Length; i++) { dict[columns[i]] = NormalizeValue(record[i]); }
            rows.Add(dict);
        }
        sw.Stop();
        var elapsed = result.Summary.ElapsedMilliseconds > 0 ? result.Summary.ElapsedMilliseconds : sw.Elapsed.TotalMilliseconds;
        var counters = result.Summary.Counters;
        activity?.SetTag("db.relatedb.elapsed_ms", elapsed);
        activity?.SetTag("db.relatedb.rows_returned", rows.Count);
        return new RelateQueryResult(
            Columns: columns,
            Rows: rows,
            ElapsedMs: elapsed,
            NodesCreated: counters.NodesCreated,
            NodesDeleted: counters.NodesDeleted,
            RelationshipsCreated: counters.RelationshipsCreated,
            RelationshipsDeleted: counters.RelationshipsDeleted,
            PropertiesSet: counters.PropertiesSet,
            Truncated: result.Count > rows.Count);
    }

    public static RelateGraphSnapshot ReadSnapshot(RelateDatabase database, int nodeLimit, int relLimit)
    {
        using var session = database.OpenSession();
        var rels = ReadRelationships(session, relLimit, out var connectedIds);
        var nodes = new List<RelateGraphNode>(nodeLimit);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (connectedIds.Count > 0)
        {
            CollectNodes(session.Run("MATCH (n) WHERE (n)--() RETURN elementId(n) AS id, labels(n) AS labels, properties(n) AS props LIMIT $limit",
                new Dictionary<string, object?> { ["limit"] = nodeLimit }), nodes, seen, nodeLimit);
        }
        if (nodes.Count < nodeLimit)
        {
            CollectNodes(session.Run("MATCH (n) RETURN elementId(n) AS id, labels(n) AS labels, properties(n) AS props LIMIT $limit",
                new Dictionary<string, object?> { ["limit"] = nodeLimit }), nodes, seen, nodeLimit);
        }
        var labelCounts = ReadLabelCounts(session);
        return new RelateGraphSnapshot(nodes, rels, labelCounts, true);
    }

    private static List<RelateGraphRelationship> ReadRelationships(RelateSession session, int relLimit, out HashSet<string> connectedIds)
    {
        var relsResult = session.Run(
            "MATCH (a)-[r]->(b) RETURN elementId(r) AS id, type(r) AS type, elementId(a) AS startId, elementId(b) AS endId, properties(r) AS props LIMIT $limit",
            new Dictionary<string, object?> { ["limit"] = relLimit });
        var relationships = new List<RelateGraphRelationship>(relsResult.Count);
        connectedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in relsResult)
        {
            var id = Convert.ToString(row["id"], CultureInfo.InvariantCulture) ?? string.Empty;
            var type = Convert.ToString(row["type"], CultureInfo.InvariantCulture) ?? string.Empty;
            var startId = Convert.ToString(row["startId"], CultureInfo.InvariantCulture) ?? string.Empty;
            var endId = Convert.ToString(row["endId"], CultureInfo.InvariantCulture) ?? string.Empty;
            relationships.Add(new RelateGraphRelationship(id, type, startId, endId, ExtractDictionary(row["props"])));
            if (startId.Length > 0) { connectedIds.Add(startId); }
            if (endId.Length > 0) { connectedIds.Add(endId); }
        }
        return relationships;
    }

    private static void CollectNodes(RelateResult result, List<RelateGraphNode> nodes, HashSet<string> seen, int nodeLimit)
    {
        foreach (var row in result)
        {
            if (nodes.Count >= nodeLimit) { break; }
            var id = Convert.ToString(row["id"], CultureInfo.InvariantCulture) ?? string.Empty;
            if (!seen.Add(id)) { continue; }
            nodes.Add(new RelateGraphNode(id, ExtractStringList(row["labels"]), ExtractDictionary(row["props"])));
        }
    }

    private static Dictionary<string, int> ReadLabelCounts(RelateSession session)
    {
        var labelCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in session.Run("MATCH (n) UNWIND labels(n) AS lbl RETURN lbl, count(*) AS cnt"))
        {
            var lbl = Convert.ToString(row["lbl"], CultureInfo.InvariantCulture) ?? string.Empty;
            if (lbl.Length > 0) { labelCounts[lbl] = Convert.ToInt32(row["cnt"], CultureInfo.InvariantCulture); }
        }
        return labelCounts;
    }

    public static Activity? StartActivity(string operationName, string statement)
    {
        var activity = RelateDbTelemetry.Source.StartActivity(operationName, ActivityKind.Client);
        if (activity is null) { return null; }
        activity.SetTag("db.system", "relatedb");
        activity.SetTag("db.operation.name", operationName);
        activity.SetTag("db.statement", statement.Length <= MaxStatementTagLength ? statement : statement[..MaxStatementTagLength]);
        return activity;
    }

    public static Dictionary<string, object?>? NormalizeParameters(IReadOnlyDictionary<string, object?>? parameters)
    {
        if (parameters is null || parameters.Count == 0) { return null; }
        var copy = new Dictionary<string, object?>(parameters.Count, StringComparer.Ordinal);
        foreach (var (key, value) in parameters) { copy[key] = NormalizeParameter(value); }
        return copy;
    }

    public static object? NormalizeParameter(object? value) => value switch
    {
        null => null,
        JsonElement element => ConvertJsonElement(element),
        _ => value,
    };

    private static object? ConvertJsonElement(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var i64) ? i64 : element.GetDouble(),
        JsonValueKind.Array => element.EnumerateArray().Select(ConvertJsonElement).ToList(),
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(static p => p.Name, static p => ConvertJsonElement(p.Value), StringComparer.Ordinal),
        _ => element.GetRawText(),
    };

    public static void RecordSnapshotActivity(Activity? activity, double elapsedMs, RelateGraphSnapshot snap)
    {
        activity?.SetTag("db.relatedb.elapsed_ms", elapsedMs);
        activity?.SetTag("db.relatedb.nodes_count", snap.Nodes.Count);
        activity?.SetTag("db.relatedb.relationships_count", snap.Relationships.Count);
    }

    public static (string Cypher, Dictionary<string, object?> Params) BuildUpsertNode(
        string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties)
    {
        ValidateIdentifier(label, nameof(label));
        ValidateIdentifier(keyProperty, nameof(keyProperty));
        ArgumentNullException.ThrowIfNull(keyValue);
        var props = BuildPropertyMap(properties);
        props[keyProperty] = NormalizeParameter(keyValue);
        return ($"MERGE (n:{label} {{{keyProperty}: $key}}) SET n += $props RETURN n",
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["key"] = NormalizeParameter(keyValue), ["props"] = props });
    }

    public static (string Cypher, Dictionary<string, object?> Params) BuildUpsertRelationship(
        string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties)
    {
        ValidateIdentifier(fromLabel, nameof(fromLabel));
        ValidateIdentifier(fromKeyProperty, nameof(fromKeyProperty));
        ValidateIdentifier(relationshipType, nameof(relationshipType));
        ValidateIdentifier(toLabel, nameof(toLabel));
        ValidateIdentifier(toKeyProperty, nameof(toKeyProperty));
        ArgumentNullException.ThrowIfNull(fromKeyValue);
        ArgumentNullException.ThrowIfNull(toKeyValue);
        var cypher = $"MERGE (a:{fromLabel} {{{fromKeyProperty}: $fromKey}}) MERGE (b:{toLabel} {{{toKeyProperty}: $toKey}}) MERGE (a)-[r:{relationshipType}]->(b) SET r += $props RETURN a, r, b";
        return (cypher, new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["fromKey"] = NormalizeParameter(fromKeyValue),
            ["toKey"] = NormalizeParameter(toKeyValue),
            ["props"] = BuildPropertyMap(properties),
        });
    }

    private static Dictionary<string, object?> BuildPropertyMap(IReadOnlyDictionary<string, object?>? properties)
    {
        var props = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (properties is not null) { foreach (var (k, v) in properties) { props[k] = NormalizeParameter(v); } }
        return props;
    }

    public static object? NormalizeValue(object? value) => value switch
    {
        null or string or bool or int or long or double or float or decimal => value,
        RelateNode node => NormalizeNode(node),
        RelateRelationship rel => NormalizeRelationship(rel),
        RelatePath path => new Dictionary<string, object?>(StringComparer.Ordinal) { ["length"] = path.Length, ["nodes"] = path.Nodes.Select(NormalizeValue).ToArray(), ["relationships"] = path.Relationships.Select(NormalizeValue).ToArray() },
        RelateVector { IsInteger: true, Integers: { } ints } => ints.ToArray(),
        RelateVector { Floats: { } floats } => floats.ToArray(),
        RelateVector => null,
        RelatePoint pt => new Dictionary<string, object?>(StringComparer.Ordinal) { ["srid"] = pt.Srid, ["x"] = pt.X, ["y"] = pt.Y, ["z"] = pt.Z },
        RelateDuration or RelateTemporal => value.ToString(),
        IReadOnlyDictionary<string, object?> map => map.ToDictionary(static kv => kv.Key, static kv => NormalizeValue(kv.Value), StringComparer.Ordinal),
        IDictionary dict => dict.Keys.Cast<object>().ToDictionary(static k => Convert.ToString(k, CultureInfo.InvariantCulture) ?? string.Empty, k => NormalizeValue(dict[k]), StringComparer.Ordinal),
        IEnumerable list => list.Cast<object?>().Select(NormalizeValue).ToArray(),
        _ => value.ToString(),
    };

    private static Dictionary<string, object?> NormalizeNode(RelateNode node) => new(StringComparer.Ordinal)
    {
        ["elementId"] = node.ElementId,
        ["labels"] = node.Labels.ToArray(),
        ["properties"] = node.Properties.ToDictionary(static kv => kv.Key, static kv => NormalizeValue(kv.Value), StringComparer.Ordinal),
    };
    private static Dictionary<string, object?> NormalizeRelationship(RelateRelationship rel) => new(StringComparer.Ordinal)
    {
        ["elementId"] = rel.ElementId,
        ["type"] = rel.Type,
        ["startNodeElementId"] = rel.StartElementId,
        ["endNodeElementId"] = rel.EndElementId,
        ["properties"] = rel.Properties.ToDictionary(static kv => kv.Key, static kv => NormalizeValue(kv.Value), StringComparer.Ordinal),
    };
    private static string[] ExtractStringList(object? value) => value switch
    {
        IEnumerable<string> strings => strings.ToArray(),
        IEnumerable enumerable => enumerable.Cast<object?>().Select(static item => Convert.ToString(item, CultureInfo.InvariantCulture) ?? string.Empty).Where(static s => s.Length > 0).ToArray(),
        _ => [],
    };
    private static IReadOnlyDictionary<string, object?> ExtractDictionary(object? value) => value switch
    {
        IReadOnlyDictionary<string, object?> map => map.ToDictionary(static kv => kv.Key, static kv => NormalizeValue(kv.Value), StringComparer.Ordinal),
        IDictionary dict => dict.Keys.Cast<object>().ToDictionary(static k => Convert.ToString(k, CultureInfo.InvariantCulture) ?? string.Empty, k => NormalizeValue(dict[k]), StringComparer.Ordinal),
        _ => new Dictionary<string, object?>(StringComparer.Ordinal),
    };
    public static void ValidateIdentifier(string value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value) || (!char.IsAsciiLetter(value[0]) && value[0] != '_') || !value.Skip(1).All(static ch => char.IsAsciiLetterOrDigit(ch) || ch == '_'))
        { throw new ArgumentException($"Invalid Cypher identifier '{value}'.", paramName); }
    }
}
