using Microsoft.Data.Sqlite;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace Sqlite.Software.Sqlite.Internal;

internal sealed class SqliteGrainStorage(
    string storeName,
    string connectionString,
    IGrainStorageSerializer serializer,
    TimeProvider clock) : IGrainStorage
{
    private readonly string _normalizedConnectionString = NormalizeConnectionString(connectionString);
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private volatile bool _initialized;

    private static string NormalizeConnectionString(string raw)
    {
        var csb = new SqliteConnectionStringBuilder(raw)
        {
            DefaultTimeout = 5,
            Pooling = true,
        };
        return csb.ToString();
    }

    public async Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        await EnsureInitializedAsync().ConfigureAwait(false);

        await using var conn = await OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT etag, payload
            FROM orleans_grain_state
            WHERE store_name = $store AND grain_type = $type AND grain_id = $id
            """;
        cmd.Parameters.AddWithValue("$store", storeName);
        cmd.Parameters.AddWithValue("$type", stateName);
        cmd.Parameters.AddWithValue("$id", grainId.ToString());

        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        if (!await reader.ReadAsync().ConfigureAwait(false))
        {
            grainState.RecordExists = false;
            grainState.ETag = null;
            return;
        }

        var etag = reader.GetString(0);
        var bytes = (byte[])reader[1];
        grainState.State = serializer.Deserialize<T>(new BinaryData(bytes));
        grainState.ETag = etag;
        grainState.RecordExists = true;
    }

    public async Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        await EnsureInitializedAsync().ConfigureAwait(false);

        var payload = serializer.Serialize(grainState.State).ToArray();
        var newEtag = Guid.NewGuid().ToString("N");
        var nowIso = clock.GetUtcNow().ToString("O");
        var key = grainId.ToString();

        await using var conn = await OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();

        if (string.IsNullOrEmpty(grainState.ETag))
        {
            cmd.CommandText = """
                INSERT INTO orleans_grain_state (store_name, grain_type, grain_id, etag, payload, updated_utc)
                VALUES ($store, $type, $id, $etag, $payload, $updated)
                """;
            cmd.Parameters.AddWithValue("$store", storeName);
            cmd.Parameters.AddWithValue("$type", stateName);
            cmd.Parameters.AddWithValue("$id", key);
            cmd.Parameters.AddWithValue("$etag", newEtag);
            cmd.Parameters.AddWithValue("$payload", payload);
            cmd.Parameters.AddWithValue("$updated", nowIso);
            try
            {
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                throw new InconsistentStateException($"State already exists for {storeName}/{stateName}/{key}.", ex);
            }
        }
        else
        {
            cmd.CommandText = """
                UPDATE orleans_grain_state
                SET etag = $newEtag, payload = $payload, updated_utc = $updated
                WHERE store_name = $store AND grain_type = $type AND grain_id = $id AND etag = $expectedEtag
                """;
            cmd.Parameters.AddWithValue("$newEtag", newEtag);
            cmd.Parameters.AddWithValue("$payload", payload);
            cmd.Parameters.AddWithValue("$updated", nowIso);
            cmd.Parameters.AddWithValue("$store", storeName);
            cmd.Parameters.AddWithValue("$type", stateName);
            cmd.Parameters.AddWithValue("$id", key);
            cmd.Parameters.AddWithValue("$expectedEtag", grainState.ETag);
            var rows = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            if (rows == 0)
            {
                throw new InconsistentStateException($"ETag mismatch for {storeName}/{stateName}/{key} (expected '{grainState.ETag}').");
            }
        }

        grainState.ETag = newEtag;
        grainState.RecordExists = true;
    }

    public async Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        await EnsureInitializedAsync().ConfigureAwait(false);

        var key = grainId.ToString();
        await using var conn = await OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        if (string.IsNullOrEmpty(grainState.ETag))
        {
            cmd.CommandText = """
                DELETE FROM orleans_grain_state
                WHERE store_name = $store AND grain_type = $type AND grain_id = $id
                """;
        }
        else
        {
            cmd.CommandText = """
                DELETE FROM orleans_grain_state
                WHERE store_name = $store AND grain_type = $type AND grain_id = $id AND etag = $expectedEtag
                """;
            cmd.Parameters.AddWithValue("$expectedEtag", grainState.ETag);
        }

        cmd.Parameters.AddWithValue("$store", storeName);
        cmd.Parameters.AddWithValue("$type", stateName);
        cmd.Parameters.AddWithValue("$id", key);
        var rows = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        if (!string.IsNullOrEmpty(grainState.ETag) && rows == 0)
        {
            throw new InconsistentStateException($"ETag mismatch clearing {storeName}/{stateName}/{key} (expected '{grainState.ETag}').");
        }

        grainState.ETag = null;
        grainState.RecordExists = false;
        grainState.State = default!;
    }

    private async Task EnsureInitializedAsync()
    {
        if (_initialized) { return; }
        await _initGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_initialized) { return; }
            await using var conn = await OpenConnectionAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode=WAL;
                PRAGMA synchronous=NORMAL;
                PRAGMA busy_timeout=5000;
                CREATE TABLE IF NOT EXISTS orleans_grain_state (
                    store_name TEXT NOT NULL,
                    grain_type TEXT NOT NULL,
                    grain_id TEXT NOT NULL,
                    etag TEXT NOT NULL,
                    payload BLOB NOT NULL,
                    updated_utc TEXT NOT NULL,
                    PRIMARY KEY (store_name, grain_type, grain_id)
                );
                """;
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    private async Task<SqliteConnection> OpenConnectionAsync()
    {
        var conn = new SqliteConnection(_normalizedConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        return conn;
    }
}
