using System.Globalization;
using DigitalBrain.Runtime.Orleans.Persistence;
using IntoChat.OS.Host.Strategies;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Host.Persistence;

public sealed class SqliteBrainPersistenceStore : IBrainPersistenceStore, IDisposable
{
    private readonly SovereignHome _home;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SqliteConnection? _inMemoryKeepAlive;
    private bool _schemaReady;

    public SqliteBrainPersistenceStore(SovereignHome home)
    {
        _home = home ?? throw new ArgumentNullException(nameof(home));
        _connectionString = home.SystemSqliteConnectionString;
    }

    public async ValueTask UpsertNeuronAsync(BrainId brainId, PersistedNeuronRecord neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        _ = await ExecuteWriteAsync(
            """
            INSERT INTO digitalbrain_neurons (brain_id, neuron_id, threshold_override, updated_unix_ms)
            VALUES ($b, $n, $t, $now)
            ON CONFLICT(brain_id, neuron_id) DO UPDATE SET
                threshold_override = excluded.threshold_override,
                updated_unix_ms = excluded.updated_unix_ms;
            """,
            ct,
            ("$b", brainId.Value),
            ("$n", neuron.Id.ToString()),
            ("$t", neuron.ThresholdOverride.HasValue ? (double)neuron.ThresholdOverride.Value : DBNull.Value),
            ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
    }

    public async ValueTask<bool> DeleteNeuronAsync(BrainId brainId, NeuronId neuronId, CancellationToken ct = default)
    {
        var affected = await ExecuteWriteAsync(
            "DELETE FROM digitalbrain_neurons WHERE brain_id = $b AND neuron_id = $n;",
            ct,
            ("$b", brainId.Value),
            ("$n", neuronId.ToString())).ConfigureAwait(false);
        return affected > 0;
    }

    public async ValueTask<IReadOnlyList<PersistedNeuronRecord>> LoadNeuronsAsync(BrainId brainId, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = CreateCommand(
            conn,
            "SELECT neuron_id, threshold_override FROM digitalbrain_neurons WHERE brain_id = $b ORDER BY neuron_id;",
            ("$b", brainId.Value));
        var list = new List<PersistedNeuronRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var id = NeuronId.Parse(reader.GetString(0), CultureInfo.InvariantCulture);
            float? threshold = reader.IsDBNull(1) ? null : (float)reader.GetDouble(1);
            list.Add(new PersistedNeuronRecord(id, threshold));
        }

        return list;
    }

    public async ValueTask UpsertSynapseAsync(BrainId brainId, PersistedSynapseRecord record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        _ = await ExecuteWriteAsync(
            """
            INSERT INTO digitalbrain_synapses (brain_id, synapse_id, type_name, synapse_utf8, updated_unix_ms)
            VALUES ($b, $s, $type, $utf8, $now)
            ON CONFLICT(brain_id, synapse_id) DO UPDATE SET
                type_name = excluded.type_name,
                synapse_utf8 = excluded.synapse_utf8,
                updated_unix_ms = excluded.updated_unix_ms;
            """,
            ct,
            ("$b", brainId.Value),
            ("$s", record.Id.Value),
            ("$type", record.TypeName),
            ("$utf8", record.SynapseUtf8),
            ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
    }

    public async ValueTask<bool> DeleteSynapseAsync(BrainId brainId, SynapseId synapseId, CancellationToken ct = default)
    {
        var affected = await ExecuteWriteAsync(
            "DELETE FROM digitalbrain_synapses WHERE brain_id = $b AND synapse_id = $s;",
            ct,
            ("$b", brainId.Value),
            ("$s", synapseId.Value)).ConfigureAwait(false);
        return affected > 0;
    }

    public async ValueTask<IReadOnlyList<PersistedSynapseRecord>> LoadSynapsesAsync(BrainId brainId, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = CreateCommand(
            conn,
            "SELECT synapse_id, type_name, synapse_utf8 FROM digitalbrain_synapses WHERE brain_id = $b ORDER BY synapse_id;",
            ("$b", brainId.Value));
        var list = new List<PersistedSynapseRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new PersistedSynapseRecord(new SynapseId(reader.GetString(0)), reader.GetString(1), (byte[])reader.GetValue(2)));
        }

        return list;
    }

    public async ValueTask CommitStreamCursorAsync(string topicKey, string subscriptionId, long cursor, CancellationToken ct = default)
    {
        _ = await ExecuteWriteAsync(
            """
            INSERT INTO digitalbrain_stream_cursors (topic_key, subscription_id, cursor_value, updated_unix_ms)
            VALUES ($t, $s, $c, $now)
            ON CONFLICT(topic_key, subscription_id) DO UPDATE SET
                cursor_value = MAX(digitalbrain_stream_cursors.cursor_value, excluded.cursor_value),
                updated_unix_ms = excluded.updated_unix_ms;
            """,
            ct,
            ("$t", topicKey),
            ("$s", subscriptionId),
            ("$c", cursor),
            ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
    }

    public async ValueTask<long?> GetStreamCursorAsync(string topicKey, string subscriptionId, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = CreateCommand(
            conn,
            "SELECT cursor_value FROM digitalbrain_stream_cursors WHERE topic_key = $t AND subscription_id = $s;",
            ("$t", topicKey),
            ("$s", subscriptionId));
        var scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return scalar is null or DBNull ? null : Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }

    public void Dispose()
    {
        _inMemoryKeepAlive?.Dispose();
        _inMemoryKeepAlive = null;
        _gate.Dispose();
    }

    private async ValueTask<int> ExecuteWriteAsync(string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureSchemaLocked();
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = CreateCommand(conn, sql, parameters);
            return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    private async ValueTask EnsureSchemaAsync(CancellationToken ct)
    {
        if (_schemaReady) { return; }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { EnsureSchemaLocked(); }
        finally { _ = _gate.Release(); }
    }

    private void EnsureSchemaLocked()
    {
        if (_schemaReady) { return; }
        if (_home.IsInMemory)
        {
            _inMemoryKeepAlive ??= OpenKeepAlive(_connectionString);
        }
        else if (Path.GetDirectoryName(new SqliteConnectionStringBuilder(_connectionString).DataSource) is { Length: > 0 } dir)
        {
            _ = System.IO.Directory.CreateDirectory(dir);
        }

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            PRAGMA journal_mode = {(_home.IsInMemory ? "MEMORY" : "WAL")};
            PRAGMA synchronous = NORMAL;
            PRAGMA busy_timeout = 5000;
            CREATE TABLE IF NOT EXISTS digitalbrain_neurons (brain_id TEXT NOT NULL, neuron_id TEXT NOT NULL, threshold_override REAL NULL, updated_unix_ms INTEGER NOT NULL, PRIMARY KEY (brain_id, neuron_id));
            CREATE TABLE IF NOT EXISTS digitalbrain_synapses (brain_id TEXT NOT NULL, synapse_id TEXT NOT NULL, type_name TEXT NOT NULL, synapse_utf8 BLOB NOT NULL, updated_unix_ms INTEGER NOT NULL, PRIMARY KEY (brain_id, synapse_id));
            CREATE TABLE IF NOT EXISTS digitalbrain_stream_cursors (topic_key TEXT NOT NULL, subscription_id TEXT NOT NULL, cursor_value INTEGER NOT NULL, updated_unix_ms INTEGER NOT NULL, PRIMARY KEY (topic_key, subscription_id));
            """;
        _ = cmd.ExecuteNonQuery();
        _schemaReady = true;
    }

    private static SqliteConnection OpenKeepAlive(string connectionString)
    {
        var conn = new SqliteConnection(connectionString);
        conn.Open();
        return conn;
    }

    private async ValueTask<SqliteConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        return conn;
    }

    private static SqliteCommand CreateCommand(SqliteConnection conn, string sql, params (string Name, object Value)[] parameters)
    {
        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) { _ = cmd.Parameters.AddWithValue(name, value); }
        return cmd;
    }
}
