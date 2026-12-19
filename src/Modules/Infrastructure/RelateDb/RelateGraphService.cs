using System.Diagnostics;
using Ambystech.Relate;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.RelateDb;

internal sealed partial class RelateGraphService : IRelateGraphStore
{
    private readonly Lock _gate = new();
    private readonly string? _storePath;
    private readonly RelateCheckpointSync _checkpointSync;
    private readonly ILogger _logger;
    private RelateDatabase? _database;
    private volatile bool _dirty;
    private bool _disposed;

    public RelateGraphService(
        string? storePath = null,
        BlobClient? checkpointBlob = null,
        BlobContainerClient? checkpointContainer = null,
        ILogger<RelateGraphService>? logger = null)
    {
        _storePath = storePath;
        _logger = (ILogger?)logger ?? NullLogger<RelateGraphService>.Instance;
        _checkpointSync = new RelateCheckpointSync(storePath, checkpointBlob, checkpointContainer, _logger);
        var uri = string.IsNullOrWhiteSpace(storePath) ? RelateDatabase.InMemory : storePath;
        try
        {
            if (!string.Equals(uri, RelateDatabase.InMemory, StringComparison.Ordinal))
            {
                if (Path.GetDirectoryName(uri) is { Length: > 0 } dir) { Directory.CreateDirectory(dir); }
                _checkpointSync.HydrateFromBlobIfMissing(uri);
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

    public Task<RelateQueryResult> QueryAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        return ExecuteCoreAsync("cypher.query", cypher, parameters, ct);
    }

    public async Task<RelateQueryResult> QueryBoundedAsync(
        string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        ArgumentNullException.ThrowIfNull(bounds);
        ArgumentOutOfRangeException.ThrowIfLessThan(bounds.MaxRows, 1);
        using var activity = RelateDbTelemetry.Source.StartActivity("cypher.bounded_query", ActivityKind.Client);
        var sw = Stopwatch.StartNew();
        if (!IsAvailable || _database is null)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "unavailable");
            return RelateQueryResult.Failed(UnavailableReason ?? "Embedded RelateDB native library is unavailable on this platform.", sw.Elapsed.TotalMilliseconds);
        }
        return await RunBoundedAsync(cypher, parameters, bounds, sw, activity, ct).ConfigureAwait(false);
    }

    private async Task<RelateQueryResult> RunBoundedAsync(
        string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, Stopwatch sw, Activity? activity, CancellationToken ct)
    {
        try
        {
            IReadOnlyDictionary<string, object?> normalizedParams =
                RelateQueryExecutor.NormalizeParameters(parameters) ?? new Dictionary<string, object?>(StringComparer.Ordinal);
            return await Task.Run(() => ExecuteBoundedCore(cypher, normalizedParams, bounds, sw, activity, ct), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            LogBoundedQueryFailed(_logger, ex.GetType().Name);
            return RelateQueryResult.Failed(ex is RelateException ? ex.Message : "The statement failed.", sw.Elapsed.TotalMilliseconds);
        }
    }

    private RelateQueryResult ExecuteBoundedCore(
        string cypher, IReadOnlyDictionary<string, object?> normalizedParams, RelateQueryBounds bounds, Stopwatch sw, Activity? activity, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var session = _database!.OpenSession();
            var queryType = session.Run("EXPLAIN " + cypher, normalizedParams).Summary.QueryType;
            activity?.SetTag("db.relatedb.query_type", queryType.ToString());
            var isRead = queryType == RelateQueryType.Read;
            if (!isRead && !bounds.AllowWrites)
            {
                activity?.SetStatus(ActivityStatusCode.Error, "write refused");
                return RelateQueryResult.Failed($"Read-only: the engine plans this statement as {queryType}, and write, read-write and schema statements are refused.", sw.Elapsed.TotalMilliseconds);
            }
            if (isRead) { return RelateQueryExecutor.RunRolledBack(session, cypher, normalizedParams, bounds.MaxRows, sw, activity); }
            var result = session.ExecuteWrite(tx => tx.Run(cypher, normalizedParams), maxRetries: 0);
            _dirty = true;
            return RelateQueryExecutor.Materialize(result, bounds.MaxRows, sw, activity);
        }
    }

    internal RelateQueryResult ReadRolledBack(string cypher, int maxRows)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_database is null) { return RelateQueryResult.Failed(UnavailableReason ?? "unavailable"); }
            using var session = _database.OpenSession();
            return RelateQueryExecutor.RunRolledBack(session, cypher, new Dictionary<string, object?>(StringComparer.Ordinal), maxRows, Stopwatch.StartNew(), null);
        }
    }

    public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
    {
        var (cypher, queryParams) = RelateQueryExecutor.BuildUpsertNode(label, keyProperty, keyValue, properties);
        return ExecuteCoreAsync("cypher.upsert_node", cypher, queryParams, ct);
    }

    public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
    {
        var (cypher, queryParams) = RelateQueryExecutor.BuildUpsertRelationship(fromLabel, fromKeyProperty, fromKeyValue, relationshipType, toLabel, toKeyProperty, toKeyValue, properties);
        return ExecuteCoreAsync("cypher.upsert_relationship", cypher, queryParams, ct);
    }

    public async Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
    {
        if (!IsAvailable || _database is null)
        {
            return new RelateGraphSnapshot([], [], new Dictionary<string, int>(StringComparer.Ordinal), false, UnavailableReason);
        }
        var (nodeLimit, relLimit) = (Math.Clamp(maxNodes, 1, 2000), Math.Clamp(maxRelationships, 1, 5000));
        using var activity = RelateQueryExecutor.StartActivity("cypher.snapshot", "MATCH (n) ... MATCH (a)-[r]->(b) ...");
        var sw = Stopwatch.StartNew();
        try
        {
            var snap = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                lock (_gate) { ObjectDisposedException.ThrowIf(_disposed, this); return RelateQueryExecutor.ReadSnapshot(_database, nodeLimit, relLimit); }
            }, ct).ConfigureAwait(false);
            sw.Stop();
            RelateQueryExecutor.RecordSnapshotActivity(activity, sw.Elapsed.TotalMilliseconds, snap);
            return snap;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            WarnSnapshotFailed(_logger, ex);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            return new RelateGraphSnapshot([], [], new Dictionary<string, int>(StringComparer.Ordinal), false, ex.Message);
        }
    }

    private async Task<RelateQueryResult> ExecuteCoreAsync(string operationName, string cypher, IReadOnlyDictionary<string, object?>? parameters, CancellationToken ct)
    {
        using var activity = RelateQueryExecutor.StartActivity(operationName, cypher);
        var sw = Stopwatch.StartNew();
        if (!IsAvailable || _database is null)
        {
            var reason = UnavailableReason ?? "Embedded RelateDB native library is unavailable on this platform.";
            activity?.SetStatus(ActivityStatusCode.Error, reason);
            return RelateQueryResult.Failed(reason, sw.Elapsed.TotalMilliseconds);
        }
        try
        {
            var normalizedParams = RelateQueryExecutor.NormalizeParameters(parameters);
            return await Task.Run(() => ExecuteUnboundedCore(cypher, normalizedParams, sw, activity, ct), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            WarnCypherFailed(_logger, ex);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            return RelateQueryResult.Failed(ex.Message, sw.Elapsed.TotalMilliseconds);
        }
    }

    private RelateQueryResult ExecuteUnboundedCore(
        string cypher, Dictionary<string, object?>? normalizedParams, Stopwatch sw, Activity? activity, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var session = _database!.OpenSession();
            var result = normalizedParams is { Count: > 0 } ? session.Run(cypher, normalizedParams) : session.Run(cypher);
            var materialized = RelateQueryExecutor.Materialize(result, int.MaxValue, sw, activity);
            if (materialized.NodesCreated + materialized.NodesDeleted + materialized.RelationshipsCreated + materialized.RelationshipsDeleted + materialized.PropertiesSet > 0)
            {
                _dirty = true;
            }
            return materialized;
        }
    }

    internal async Task FlushCheckpointToBlobAsync(CancellationToken ct = default)
    {
        if (!_dirty) { return; }
        var uploaded = await _checkpointSync.UploadSnapshotAsync(CopyAndReopenSnapshot, ct).ConfigureAwait(false);
        if (!uploaded) { _dirty = true; }
    }

    private bool CopyAndReopenSnapshot(string snapshotTemp)
    {
        lock (_gate)
        {
            if (_disposed || !_dirty || string.IsNullOrWhiteSpace(_storePath) || !File.Exists(_storePath)) { return false; }
            _database?.Dispose();
            _database = null;
            try { File.Copy(_storePath, snapshotTemp, overwrite: true); _dirty = false; return true; }
            finally { _database = RelateDatabase.Open(_storePath); }
        }
    }

    public void Dispose()
    {
        if (_dirty) { _checkpointSync.UploadSnapshotSync(CopyAndReopenSnapshot); }
        lock (_gate)
        {
            if (_disposed) { return; }
            _disposed = true;
            _database?.Dispose();
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "RelateDB bounded query failed with {ExceptionType}.")]
    private static partial void LogBoundedQueryFailed(ILogger logger, string exceptionType);
    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB snapshot query failed.")]
    private static partial void WarnSnapshotFailed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB Cypher query failed.")]
    private static partial void WarnCypherFailed(ILogger logger, Exception exception);
}
