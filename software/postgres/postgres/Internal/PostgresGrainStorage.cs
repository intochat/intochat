using System.Diagnostics;
using IntoChat.Telemetry;
using Npgsql;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace Postgres.Software.Postgres.Internal;

/// <summary>
/// Native-AOT-safe Postgres-wire Orleans <see cref="IGrainStorage"/> compatible with both
/// <c>PostgreSQL 18</c> and <c>pgrust</c>.
/// </summary>
internal sealed class PostgresGrainStorage(
    string storeName,
    NpgsqlDataSource dataSource,
    IGrainStorageSerializer serializer,
    TimeProvider clock) : IGrainStorage
{
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private volatile bool _initialized;

    public async Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var start = Stopwatch.GetTimestamp();
        await EnsureInitializedAsync().ConfigureAwait(false);

        await using var conn = await dataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT etag, payload
            FROM orleans_grain_state
            WHERE store_name = @store AND grain_type = @type AND grain_id = @id
            """;
        cmd.Parameters.AddWithValue("store", storeName);
        cmd.Parameters.AddWithValue("type", stateName);
        cmd.Parameters.AddWithValue("id", grainId.ToString());

        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        if (!await reader.ReadAsync().ConfigureAwait(false))
        {
            grainState.RecordExists = false;
            grainState.ETag = null;
            RecordDuration(start);
            return;
        }

        var etag = reader.GetString(0);
        var bytes = reader.GetFieldValue<byte[]>(1);
        grainState.State = serializer.Deserialize<T>(new BinaryData(bytes));
        grainState.ETag = etag;
        grainState.RecordExists = true;
        RecordDuration(start);
    }

    public async Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var start = Stopwatch.GetTimestamp();
        await EnsureInitializedAsync().ConfigureAwait(false);

        var payload = serializer.Serialize(grainState.State).ToArray();
        var newEtag = Guid.NewGuid().ToString("N");
        var nowUtc = clock.GetUtcNow();
        var key = grainId.ToString();

        await using var conn = await dataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();

        if (string.IsNullOrEmpty(grainState.ETag))
        {
            cmd.CommandText = """
                INSERT INTO orleans_grain_state (store_name, grain_type, grain_id, etag, payload, updated_utc)
                VALUES (@store, @type, @id, @etag, @payload, @updated)
                """;
            cmd.Parameters.AddWithValue("store", storeName);
            cmd.Parameters.AddWithValue("type", stateName);
            cmd.Parameters.AddWithValue("id", key);
            cmd.Parameters.AddWithValue("etag", newEtag);
            cmd.Parameters.AddWithValue("payload", payload);
            cmd.Parameters.AddWithValue("updated", nowUtc);
            try
            {
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw new InconsistentStateException($"State already exists for {storeName}/{stateName}/{key}.", ex);
            }
        }
        else
        {
            cmd.CommandText = """
                UPDATE orleans_grain_state
                SET etag = @newEtag, payload = @payload, updated_utc = @updated
                WHERE store_name = @store AND grain_type = @type AND grain_id = @id AND etag = @expectedEtag
                """;
            cmd.Parameters.AddWithValue("newEtag", newEtag);
            cmd.Parameters.AddWithValue("payload", payload);
            cmd.Parameters.AddWithValue("updated", nowUtc);
            cmd.Parameters.AddWithValue("store", storeName);
            cmd.Parameters.AddWithValue("type", stateName);
            cmd.Parameters.AddWithValue("id", key);
            cmd.Parameters.AddWithValue("expectedEtag", grainState.ETag);
            var rows = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            if (rows == 0)
            {
                throw new InconsistentStateException($"ETag mismatch for {storeName}/{stateName}/{key} (expected '{grainState.ETag}').");
            }
        }

        grainState.ETag = newEtag;
        grainState.RecordExists = true;
        RecordDuration(start);
    }

    public async Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var start = Stopwatch.GetTimestamp();
        await EnsureInitializedAsync().ConfigureAwait(false);

        var key = grainId.ToString();
        await using var conn = await dataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        if (string.IsNullOrEmpty(grainState.ETag))
        {
            cmd.CommandText = """
                DELETE FROM orleans_grain_state
                WHERE store_name = @store AND grain_type = @type AND grain_id = @id
                """;
        }
        else
        {
            cmd.CommandText = """
                DELETE FROM orleans_grain_state
                WHERE store_name = @store AND grain_type = @type AND grain_id = @id AND etag = @expectedEtag
                """;
            cmd.Parameters.AddWithValue("expectedEtag", grainState.ETag);
        }

        cmd.Parameters.AddWithValue("store", storeName);
        cmd.Parameters.AddWithValue("type", stateName);
        cmd.Parameters.AddWithValue("id", key);
        var rows = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        if (!string.IsNullOrEmpty(grainState.ETag) && rows == 0)
        {
            throw new InconsistentStateException($"ETag mismatch clearing {storeName}/{stateName}/{key} (expected '{grainState.ETag}').");
        }

        grainState.ETag = null;
        grainState.RecordExists = false;
        grainState.State = default!;
        RecordDuration(start);
    }

    private async Task EnsureInitializedAsync()
    {
        if (_initialized)
        {
            return;
        }

        await _initGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            await using var conn = await dataSource.OpenConnectionAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS orleans_grain_state (
                    store_name TEXT NOT NULL,
                    grain_type TEXT NOT NULL,
                    grain_id TEXT NOT NULL,
                    etag TEXT NOT NULL,
                    payload BYTEA NOT NULL,
                    updated_utc TIMESTAMPTZ NOT NULL,
                    PRIMARY KEY (store_name, grain_type, grain_id)
                );
                """;
            try
            {
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DuplicateTable)
            {
                // Another store instance created orleans_grain_state concurrently on first boot.
            }

            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    private static void RecordDuration(long startTimestamp)
        => IntoChatTelemetry.StoragePgQueryMs.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
}
