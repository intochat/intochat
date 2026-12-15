using System.Collections;
using System.Diagnostics;
using System.Text.Json;
using Ambystech.Relate;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.RelateDb;

/// <summary>
/// In-process RelateDB service backed by <see cref="RelateDatabase"/> (librelate_ffi).
/// Guards gracefully if a runtime lacks native FFI support so unit tests stay portable.
/// </summary>
internal sealed partial class RelateGraphService : IRelateGraphStore
{
    private const int MaxStatementTagLength = 2048;

    private readonly object _gate = new();
    private readonly string? _storePath;
    private readonly BlobClient? _checkpointBlob;
    private readonly BlobContainerClient? _checkpointContainer;
    private readonly ILogger _logger;
    private RelateDatabase? _database;
    private Azure.ETag? _checkpointEtag;
    private volatile bool _dirty;
    private bool _disposed;

    public RelateGraphService(
        string? storePath = null,
        BlobClient? checkpointBlob = null,
        BlobContainerClient? checkpointContainer = null,
        ILogger<RelateGraphService>? logger = null)
    {
        _storePath = storePath;
        _checkpointBlob = checkpointBlob;
        _checkpointContainer = checkpointContainer;
        _logger = (ILogger?)logger ?? NullLogger<RelateGraphService>.Instance;
        var uri = string.IsNullOrWhiteSpace(storePath) ? RelateDatabase.InMemory : storePath;
        try
        {
            if (!string.Equals(uri, RelateDatabase.InMemory, StringComparison.Ordinal))
            {
                var directory = Path.GetDirectoryName(uri);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                HydrateFromBlobIfMissing(uri);
            }

            _database = RelateDatabase.Open(uri);
            IsAvailable = true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or TypeInitializationException or RelateException)
        {
            _database = null;
            IsAvailable = false;
            UnavailableReason = $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    public bool IsAvailable { get; }
    public string? UnavailableReason { get; }

    public Task<RelateQueryResult> QueryAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        return ExecuteCoreAsync("cypher.query", cypher, parameters, ct);
    }

    public async Task<RelateQueryResult> QueryBoundedAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        RelateQueryBounds bounds,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        ArgumentNullException.ThrowIfNull(bounds);
        ArgumentOutOfRangeException.ThrowIfLessThan(bounds.MaxRows, 1);

        // No db.statement tag and no exception logging here: the statement, its parameters and its rows stay off traces and logs.
        using var activity = RelateDbTelemetry.Source.StartActivity("cypher.bounded_query", ActivityKind.Client);
        activity?.SetTag("db.system", "relatedb");
        activity?.SetTag("db.operation.name", "cypher.bounded_query");
        var sw = Stopwatch.StartNew();

        if (!IsAvailable || _database is null)
        {
            var reason = UnavailableReason ?? "Embedded RelateDB native library is unavailable on this platform.";
            activity?.SetStatus(ActivityStatusCode.Error, "unavailable");
            return RelateQueryResult.Failed(reason, sw.Elapsed.TotalMilliseconds);
        }

        try
        {
            // Typed as the dictionary overload: the generic Run<T> overload would bind an object's public properties instead.
            IReadOnlyDictionary<string, object?> normalizedParams =
                NormalizeParameters(parameters) ?? new Dictionary<string, object?>(StringComparer.Ordinal);
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    using var session = _database.OpenSession();

                    // The engine's own planner classifies the statement: EXPLAIN plans it without running it.
                    var queryType = session.Run("EXPLAIN " + cypher, normalizedParams).Summary.QueryType;
                    activity?.SetTag("db.relatedb.query_type", queryType.ToString());
                    var isRead = queryType == RelateQueryType.Read;
                    if (!isRead && !bounds.AllowWrites)
                    {
                        activity?.SetStatus(ActivityStatusCode.Error, "write refused");
                        return RelateQueryResult.Failed(
                            $"Read-only: the engine plans this statement as {queryType}, and write, read-write and schema statements are refused.",
                            sw.Elapsed.TotalMilliseconds);
                    }

                    if (isRead)
                    {
                        return RunRolledBack(session, cypher, normalizedParams, bounds.MaxRows, sw, activity);
                    }
                    var result = session.ExecuteWrite(tx => tx.Run(cypher, normalizedParams), maxRetries: 0);
                    _dirty = true;
                    return Materialize(result, bounds.MaxRows, sw, activity);
                }
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            // Only the exception type is logged: the engine's message can quote the statement, so it goes back to the caller alone.
            _logger.LogDebug("RelateDB bounded query failed with {ExceptionType}.", ex.GetType().Name);
            return RelateQueryResult.Failed(ex is RelateException ? ex.Message : "The statement failed.", sw.Elapsed.TotalMilliseconds);
        }
    }

    // A read runs in an explicit transaction that is rolled back once its rows are read, so a write the classifier let through
    // (a mis-classified procedure, say) leaves nothing behind. Schema statements are not transactional: the classifier refuses them.
    private static RelateQueryResult RunRolledBack(
        RelateSession session, string cypher, IReadOnlyDictionary<string, object?> parameters, int maxRows, Stopwatch sw, Activity? activity)
    {
        using var tx = session.BeginTransaction();
        try
        {
            return Materialize(tx.Run(cypher, parameters), maxRows, sw, activity);
        }
        finally
        {
            if (tx.IsOpen) { tx.Rollback(); }
        }
    }

    // The read path alone, without classification: facts use it to prove a smuggled write is rolled back.
    internal RelateQueryResult ReadRolledBack(string cypher, int maxRows)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_database is null) { return RelateQueryResult.Failed(UnavailableReason ?? "unavailable"); }
            using var session = _database.OpenSession();
            return RunRolledBack(session, cypher, new Dictionary<string, object?>(StringComparer.Ordinal), maxRows, Stopwatch.StartNew(), null);
        }
    }

    private static RelateQueryResult Materialize(RelateResult result, int maxRows, Stopwatch sw, Activity? activity)
    {
        var columns = result.Keys.ToArray();
        var rows = new List<IReadOnlyDictionary<string, object?>>(Math.Min(result.Count, maxRows));
        foreach (var record in result.Records)
        {
            if (rows.Count == maxRows) { break; }
            var dict = new Dictionary<string, object?>(columns.Length, StringComparer.Ordinal);
            for (var i = 0; i < columns.Length; i++)
            {
                dict[columns[i]] = NormalizeValue(record[i]);
            }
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

    public Task<RelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
    {
        ValidateIdentifier(label, nameof(label));
        ValidateIdentifier(keyProperty, nameof(keyProperty));
        ArgumentNullException.ThrowIfNull(keyValue);

        var props = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (properties is not null)
        {
            foreach (var (k, v) in properties)
            {
                props[k] = NormalizeParameter(v);
            }
        }
        props[keyProperty] = NormalizeParameter(keyValue);

        var cypher = $"MERGE (n:{label} {{{keyProperty}: $key}}) SET n += $props RETURN n";
        var queryParams = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["key"] = NormalizeParameter(keyValue),
            ["props"] = props,
        };
        return ExecuteCoreAsync("cypher.upsert_node", cypher, queryParams, ct);
    }

    public Task<RelateQueryResult> UpsertRelationshipAsync(
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
    {
        ValidateIdentifier(fromLabel, nameof(fromLabel));
        ValidateIdentifier(fromKeyProperty, nameof(fromKeyProperty));
        ValidateIdentifier(relationshipType, nameof(relationshipType));
        ValidateIdentifier(toLabel, nameof(toLabel));
        ValidateIdentifier(toKeyProperty, nameof(toKeyProperty));
        ArgumentNullException.ThrowIfNull(fromKeyValue);
        ArgumentNullException.ThrowIfNull(toKeyValue);

        var props = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (properties is not null)
        {
            foreach (var (k, v) in properties)
            {
                props[k] = NormalizeParameter(v);
            }
        }

        var cypher =
            $"MERGE (a:{fromLabel} {{{fromKeyProperty}: $fromKey}}) " +
            $"MERGE (b:{toLabel} {{{toKeyProperty}: $toKey}}) " +
            $"MERGE (a)-[r:{relationshipType}]->(b) " +
            "SET r += $props " +
            "RETURN a, r, b";

        var queryParams = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["fromKey"] = NormalizeParameter(fromKeyValue),
            ["toKey"] = NormalizeParameter(toKeyValue),
            ["props"] = props,
        };
        return ExecuteCoreAsync("cypher.upsert_relationship", cypher, queryParams, ct);
    }

    public async Task<RelateGraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default)
    {
        if (!IsAvailable || _database is null)
        {
            return new RelateGraphSnapshot([], [], new Dictionary<string, int>(StringComparer.Ordinal), false, UnavailableReason);
        }

        var nodeLimit = Math.Clamp(maxNodes, 1, 2000);
        var relLimit = Math.Clamp(maxRelationships, 1, 5000);

        using var activity = StartActivity("cypher.snapshot", "MATCH (n) ... MATCH (a)-[r]->(b) ...");
        var sw = Stopwatch.StartNew();
        try
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    using var session = _database.OpenSession();

                    var relsResult = session.Run(
                        "MATCH (a)-[r]->(b) RETURN elementId(r) AS id, type(r) AS type, elementId(a) AS startId, elementId(b) AS endId, properties(r) AS props LIMIT $limit",
                        new Dictionary<string, object?> { ["limit"] = relLimit });

                    var relationships = new List<RelateGraphRelationship>(relsResult.Count);
                    var connectedIds = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var row in relsResult)
                    {
                        var id = Convert.ToString(row["id"], System.Globalization.CultureInfo.InvariantCulture) ?? "";
                        var type = Convert.ToString(row["type"], System.Globalization.CultureInfo.InvariantCulture) ?? "";
                        var startId = Convert.ToString(row["startId"], System.Globalization.CultureInfo.InvariantCulture) ?? "";
                        var endId = Convert.ToString(row["endId"], System.Globalization.CultureInfo.InvariantCulture) ?? "";
                        var props = ExtractDictionary(row["props"]);
                        relationships.Add(new RelateGraphRelationship(id, type, startId, endId, props));
                        if (startId.Length > 0) { connectedIds.Add(startId); }
                        if (endId.Length > 0) { connectedIds.Add(endId); }
                    }

                    // Prioritize connected hub nodes first so connected subgraphs always render together with their edges,
                    // then fill any remaining budget up to nodeLimit with standalone nodes.
                    var nodes = new List<RelateGraphNode>(nodeLimit);
                    var seenNodes = new HashSet<string>(StringComparer.Ordinal);
                    var labelCounts = new Dictionary<string, int>(StringComparer.Ordinal);

                    if (connectedIds.Count > 0)
                    {
                        var connectedResult = session.Run(
                            "MATCH (n) WHERE (n)--() RETURN elementId(n) AS id, labels(n) AS labels, properties(n) AS props LIMIT $limit",
                            new Dictionary<string, object?> { ["limit"] = nodeLimit });
                        foreach (var row in connectedResult)
                        {
                            var id = Convert.ToString(row["id"], System.Globalization.CultureInfo.InvariantCulture) ?? "";
                            if (!seenNodes.Add(id)) { continue; }
                            var labels = ExtractStringList(row["labels"]);
                            var props = ExtractDictionary(row["props"]);
                            nodes.Add(new RelateGraphNode(id, labels, props));
                        }
                    }

                    if (nodes.Count < nodeLimit)
                    {
                        var nodesResult = session.Run(
                            "MATCH (n) RETURN elementId(n) AS id, labels(n) AS labels, properties(n) AS props LIMIT $limit",
                            new Dictionary<string, object?> { ["limit"] = nodeLimit });
                        foreach (var row in nodesResult)
                        {
                            if (nodes.Count >= nodeLimit) { break; }
                            var id = Convert.ToString(row["id"], System.Globalization.CultureInfo.InvariantCulture) ?? "";
                            if (!seenNodes.Add(id)) { continue; }
                            var labels = ExtractStringList(row["labels"]);
                            var props = ExtractDictionary(row["props"]);
                            nodes.Add(new RelateGraphNode(id, labels, props));
                        }
                    }

                    // Global label counts across the whole brain store (not just the 250-node viewport sample).
                    var countResult = session.Run("MATCH (n) UNWIND labels(n) AS lbl RETURN lbl, count(*) AS cnt");
                    foreach (var row in countResult)
                    {
                        var lbl = Convert.ToString(row["lbl"], System.Globalization.CultureInfo.InvariantCulture) ?? "";
                        var cnt = Convert.ToInt32(row["cnt"], System.Globalization.CultureInfo.InvariantCulture);
                        if (lbl.Length > 0) { labelCounts[lbl] = cnt; }
                    }

                    sw.Stop();
                    activity?.SetTag("db.relatedb.elapsed_ms", sw.Elapsed.TotalMilliseconds);
                    activity?.SetTag("db.relatedb.nodes_count", nodes.Count);
                    activity?.SetTag("db.relatedb.relationships_count", relationships.Count);
                    return new RelateGraphSnapshot(nodes, relationships, labelCounts, true);
                }
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            Warn_RelateDB_snapshot_query_failed(_logger, ex);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            activity?.SetTag("db.relatedb.elapsed_ms", sw.Elapsed.TotalMilliseconds);
            return new RelateGraphSnapshot([], [], new Dictionary<string, int>(StringComparer.Ordinal), false, ex.Message);
        }
    }

    private async Task<RelateQueryResult> ExecuteCoreAsync(
        string operationName,
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        CancellationToken ct)
    {
        using var activity = StartActivity(operationName, cypher);
        var sw = Stopwatch.StartNew();

        if (!IsAvailable || _database is null)
        {
            sw.Stop();
            var reason = UnavailableReason ?? "Embedded RelateDB native library is unavailable on this platform.";
            activity?.SetStatus(ActivityStatusCode.Error, reason);
            activity?.SetTag("db.relatedb.elapsed_ms", sw.Elapsed.TotalMilliseconds);
            return RelateQueryResult.Failed(reason, sw.Elapsed.TotalMilliseconds);
        }

        try
        {
            var normalizedParams = NormalizeParameters(parameters);
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    using var session = _database.OpenSession();
                    var result = normalizedParams is { Count: > 0 }
                        ? session.Run(cypher, normalizedParams)
                        : session.Run(cypher);

                    var columns = result.Keys.ToArray();
                    var rows = new List<IReadOnlyDictionary<string, object?>>(result.Count);
                    foreach (var record in result.Records)
                    {
                        var dict = new Dictionary<string, object?>(columns.Length, StringComparer.Ordinal);
                        for (var i = 0; i < columns.Length; i++)
                        {
                            dict[columns[i]] = NormalizeValue(record[i]);
                        }
                        rows.Add(dict);
                    }

                    sw.Stop();
                    var elapsed = result.Summary.ElapsedMilliseconds > 0
                        ? result.Summary.ElapsedMilliseconds
                        : sw.Elapsed.TotalMilliseconds;
                    var counters = result.Summary.Counters;
                    if (counters.NodesCreated > 0 || counters.NodesDeleted > 0 || counters.RelationshipsCreated > 0 || counters.RelationshipsDeleted > 0 || counters.PropertiesSet > 0)
                    {
                        _dirty = true;
                    }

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
                        PropertiesSet: counters.PropertiesSet);
                }
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            Warn_RelateDB_Cypher_query_failed(_logger, ex);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            activity?.SetTag("db.relatedb.elapsed_ms", sw.Elapsed.TotalMilliseconds);
            return RelateQueryResult.Failed(ex.Message, sw.Elapsed.TotalMilliseconds);
        }
    }

    private static Activity? StartActivity(string operationName, string statement)
    {
        var activity = RelateDbTelemetry.Source.StartActivity(operationName, ActivityKind.Client);
        if (activity is null)
        {
            return null;
        }
        activity.SetTag("db.system", "relatedb");
        activity.SetTag("db.operation.name", operationName);
        activity.SetTag("db.statement", statement.Length <= MaxStatementTagLength ? statement : statement[..MaxStatementTagLength]);
        return activity;
    }

    private static Dictionary<string, object?>? NormalizeParameters(IReadOnlyDictionary<string, object?>? parameters)
    {
        if (parameters is null || parameters.Count == 0)
        {
            return null;
        }
        var copy = new Dictionary<string, object?>(parameters.Count, StringComparer.Ordinal);
        foreach (var (key, value) in parameters)
        {
            copy[key] = NormalizeParameter(value);
        }
        return copy;
    }

    private static object? NormalizeParameter(object? value) => value switch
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
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => ConvertJsonElement(p.Value), StringComparer.Ordinal),
        _ => element.GetRawText(),
    };

    private static object? NormalizeValue(object? value) => value switch
    {
        null => null,
        string or bool or int or long or double or float or decimal => value,
        RelateNode node => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["elementId"] = node.ElementId,
            ["labels"] = node.Labels.ToArray(),
            ["properties"] = node.Properties.ToDictionary(kv => kv.Key, kv => NormalizeValue(kv.Value), StringComparer.Ordinal),
        },
        RelateRelationship rel => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["elementId"] = rel.ElementId,
            ["type"] = rel.Type,
            ["startNodeElementId"] = rel.StartElementId,
            ["endNodeElementId"] = rel.EndElementId,
            ["properties"] = rel.Properties.ToDictionary(kv => kv.Key, kv => NormalizeValue(kv.Value), StringComparer.Ordinal),
        },
        RelatePath path => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["length"] = path.Length,
            ["nodes"] = path.Nodes.Select(NormalizeValue).ToArray(),
            ["relationships"] = path.Relationships.Select(NormalizeValue).ToArray(),
        },
        RelateVector { IsInteger: true, Integers: { } ints } => ints.ToArray(),
        RelateVector { Floats: { } floats } => floats.ToArray(),
        RelateVector => null,
        RelatePoint pt => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["srid"] = pt.Srid,
            ["x"] = pt.X,
            ["y"] = pt.Y,
            ["z"] = pt.Z,
        },
        RelateDuration dur => dur.ToString(),
        RelateTemporal temp => temp.ToString(),
        IReadOnlyDictionary<string, object?> map => map.ToDictionary(kv => kv.Key, kv => NormalizeValue(kv.Value), StringComparer.Ordinal),
        IDictionary dict => dict.Keys.Cast<object>()
            .ToDictionary(k => Convert.ToString(k, System.Globalization.CultureInfo.InvariantCulture) ?? "", k => NormalizeValue(dict[k]), StringComparer.Ordinal),
        IEnumerable list => list.Cast<object?>().Select(NormalizeValue).ToArray(),
        _ => value.ToString(),
    };

    private static string[] ExtractStringList(object? value) => value switch
    {
        IEnumerable<string> strings => strings.ToArray(),
        IEnumerable enumerable => enumerable.Cast<object?>()
            .Select(item => Convert.ToString(item, System.Globalization.CultureInfo.InvariantCulture) ?? "")
            .Where(s => s.Length > 0)
            .ToArray(),
        _ => [],
    };

    private static IReadOnlyDictionary<string, object?> ExtractDictionary(object? value) => value switch
    {
        IReadOnlyDictionary<string, object?> map => map.ToDictionary(kv => kv.Key, kv => NormalizeValue(kv.Value), StringComparer.Ordinal),
        IDictionary dict => dict.Keys.Cast<object>()
            .ToDictionary(k => Convert.ToString(k, System.Globalization.CultureInfo.InvariantCulture) ?? "", k => NormalizeValue(dict[k]), StringComparer.Ordinal),
        _ => new Dictionary<string, object?>(StringComparer.Ordinal),
    };

    private static void ValidateIdentifier(string value, string paramName)
    {
        if (!IsValidCypherIdentifier(value))
        {
            throw new ArgumentException($"Invalid Cypher identifier '{value}'.", paramName);
        }
    }

    private static bool IsValidCypherIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) { return false; }
        var first = value[0];
        if (!char.IsAsciiLetter(first) && first != '_') { return false; }
        for (var i = 1; i < value.Length; i++)
        {
            var ch = value[i];
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '_') { return false; }
        }
        return true;
    }

    private void HydrateFromBlobIfMissing(string localPath)
    {
        if (_checkpointBlob is null) { return; }
        try
        {
            if (File.Exists(localPath) && new FileInfo(localPath).Length > 0)
            {
                if (_checkpointBlob.Exists())
                {
                    _checkpointEtag = _checkpointBlob.GetProperties().Value.ETag;
                }
                return;
            }

            if (!_checkpointBlob.Exists()) { return; }
            var tmp = $"{localPath}.hydrate.tmp";
            var response = _checkpointBlob.DownloadTo(tmp);
            File.Move(tmp, localPath, overwrite: true);
            _checkpointEtag = response.Headers.ETag;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_RelateDB_Blob_checkpoint_hydration_s(_logger, ex);
        }
    }

    internal async Task FlushCheckpointToBlobAsync(CancellationToken ct = default)
    {
        if (_checkpointBlob is null || string.IsNullOrWhiteSpace(_storePath) || !_dirty)
        {
            return;
        }

        var snapshotTemp = $"{_storePath}.checkpoint.tmp";
        try
        {
            lock (_gate)
            {
                if (_disposed || !_dirty || !File.Exists(_storePath)) { return; }
                // Safely close mmap handle briefly, copy clean .rl bytes to temp file, and reopen immediately on local SSD.
                _database?.Dispose();
                _database = null;
                try
                {
                    File.Copy(_storePath, snapshotTemp, overwrite: true);
                    _dirty = false;
                }
                finally
                {
                    _database = RelateDatabase.Open(_storePath);
                }
            }

            if (_checkpointContainer is not null)
            {
                await _checkpointContainer.CreateIfNotExistsAsync(cancellationToken: ct).ConfigureAwait(false);
            }
            var options = new BlobUploadOptions();
            if (_checkpointEtag is { } etag)
            {
                options.Conditions = new BlobRequestConditions { IfMatch = etag };
            }

            await using var fs = new FileStream(snapshotTemp, FileMode.Open, FileAccess.Read, FileShare.Read);
            var uploaded = await _checkpointBlob.UploadAsync(fs, options, ct).ConfigureAwait(false);
            _checkpointEtag = uploaded.Value.ETag;
        }
        catch (RequestFailedException conflict) when (conflict.Status == 412)
        {
            // ETag conflict: refresh remote ETag and keep dirty flag so the next tick reconciles.
            _dirty = true;
            try
            {
                var props = await _checkpointBlob.GetPropertiesAsync(cancellationToken: ct).ConfigureAwait(false);
                _checkpointEtag = props.Value.ETag;
            }
            catch (Exception inner) when (inner is not OperationCanceledException)
            {
                Warn_Refreshing_RelateDB_checkpoint_ETag_(_logger, inner);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _dirty = true;
            Warn_RelateDB_Blob_checkpoint_upload_fail(_logger, ex);
        }
        finally
        {
            try { if (File.Exists(snapshotTemp)) { File.Delete(snapshotTemp); } }
            catch (Exception cleanupEx) { Warn_Cleaning_RelateDB_checkpoint_temp_fi(_logger, cleanupEx); }
        }
    }

    public void Dispose()
    {
        if (_dirty && _checkpointBlob is not null)
        {
            FlushCheckpointToBlobAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _database?.Dispose();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB snapshot query failed.")]
    private static partial void Warn_RelateDB_snapshot_query_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB Cypher query failed.")]
    private static partial void Warn_RelateDB_Cypher_query_failed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB Blob checkpoint hydration skipped.")]
    private static partial void Warn_RelateDB_Blob_checkpoint_hydration_s(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Refreshing RelateDB checkpoint ETag failed.")]
    private static partial void Warn_Refreshing_RelateDB_checkpoint_ETag_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB Blob checkpoint upload failed.")]
    private static partial void Warn_RelateDB_Blob_checkpoint_upload_fail(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Cleaning RelateDB checkpoint temp file.")]
    private static partial void Warn_Cleaning_RelateDB_checkpoint_temp_fi(ILogger logger, Exception exception);
}
