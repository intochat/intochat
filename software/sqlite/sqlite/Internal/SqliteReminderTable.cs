using Microsoft.Data.Sqlite;
using Orleans;
using Orleans.Runtime;

namespace Sqlite.Software.Sqlite.Internal;

internal sealed class SqliteReminderTable(string connectionString) : IReminderTable
{
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private volatile bool _initialized;

    public async Task Init()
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
                CREATE TABLE IF NOT EXISTS orleans_reminders (
                    grain_id TEXT NOT NULL,
                    reminder_name TEXT NOT NULL,
                    start_time_ticks INTEGER NOT NULL,
                    period_ticks INTEGER NOT NULL,
                    grain_hash INTEGER NOT NULL,
                    etag TEXT NOT NULL,
                    PRIMARY KEY (grain_id, reminder_name)
                );
                CREATE INDEX IF NOT EXISTS ix_orleans_reminders_hash ON orleans_reminders (grain_hash);
                """;
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    public async Task<ReminderTableData> ReadRows(GrainId grainId)
    {
        await Init().ConfigureAwait(false);
        var rows = new List<ReminderEntry>();
        await using var conn = await OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT grain_id, reminder_name, start_time_ticks, period_ticks, etag
            FROM orleans_reminders
            WHERE grain_id = $id
            """;
        cmd.Parameters.AddWithValue("$id", grainId.ToString());
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            rows.Add(ReadEntry(reader));
        }

        return new ReminderTableData(rows);
    }

    public async Task<ReminderTableData> ReadRows(uint begin, uint end)
    {
        await Init().ConfigureAwait(false);
        var rows = new List<ReminderEntry>();
        await using var conn = await OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = begin < end
            ? """
              SELECT grain_id, reminder_name, start_time_ticks, period_ticks, etag
              FROM orleans_reminders
              WHERE grain_hash > $begin AND grain_hash <= $end
              """
            : """
              SELECT grain_id, reminder_name, start_time_ticks, period_ticks, etag
              FROM orleans_reminders
              WHERE grain_hash > $begin OR grain_hash <= $end
              """;
        cmd.Parameters.AddWithValue("$begin", (long)begin);
        cmd.Parameters.AddWithValue("$end", (long)end);
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            rows.Add(ReadEntry(reader));
        }

        return new ReminderTableData(rows);
    }

    public async Task<ReminderEntry?> ReadRow(GrainId grainId, string reminderName)
    {
        await Init().ConfigureAwait(false);
        await using var conn = await OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT grain_id, reminder_name, start_time_ticks, period_ticks, etag
            FROM orleans_reminders
            WHERE grain_id = $id AND reminder_name = $name
            """;
        cmd.Parameters.AddWithValue("$id", grainId.ToString());
        cmd.Parameters.AddWithValue("$name", reminderName);
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        return await reader.ReadAsync().ConfigureAwait(false) ? ReadEntry(reader) : null;
    }

    public async Task<string?> UpsertRow(ReminderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await Init().ConfigureAwait(false);
        var newEtag = Guid.NewGuid().ToString("N");
        await using var conn = await OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO orleans_reminders (grain_id, reminder_name, start_time_ticks, period_ticks, grain_hash, etag)
            VALUES ($id, $name, $start, $period, $hash, $etag)
            ON CONFLICT (grain_id, reminder_name) DO UPDATE SET
                start_time_ticks = excluded.start_time_ticks,
                period_ticks = excluded.period_ticks,
                grain_hash = excluded.grain_hash,
                etag = excluded.etag
            """;
        cmd.Parameters.AddWithValue("$id", entry.GrainId.ToString());
        cmd.Parameters.AddWithValue("$name", entry.ReminderName);
        cmd.Parameters.AddWithValue("$start", entry.StartAt.ToUniversalTime().Ticks);
        cmd.Parameters.AddWithValue("$period", entry.Period.Ticks);
        cmd.Parameters.AddWithValue("$hash", (long)entry.GrainId.GetUniformHashCode());
        cmd.Parameters.AddWithValue("$etag", newEtag);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        return newEtag;
    }

    public async Task<bool> RemoveRow(GrainId grainId, string reminderName, string eTag)
    {
        await Init().ConfigureAwait(false);
        await using var conn = await OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            DELETE FROM orleans_reminders
            WHERE grain_id = $id AND reminder_name = $name AND etag = $etag
            """;
        cmd.Parameters.AddWithValue("$id", grainId.ToString());
        cmd.Parameters.AddWithValue("$name", reminderName);
        cmd.Parameters.AddWithValue("$etag", eTag);
        return await cmd.ExecuteNonQueryAsync().ConfigureAwait(false) > 0;
    }

    public async Task TestOnlyClearTable()
    {
        await Init().ConfigureAwait(false);
        await using var conn = await OpenConnectionAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM orleans_reminders";
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static ReminderEntry ReadEntry(SqliteDataReader reader) => new()
    {
        GrainId = GrainId.Parse(reader.GetString(0)),
        ReminderName = reader.GetString(1),
        StartAt = new DateTime(reader.GetInt64(2), DateTimeKind.Utc),
        Period = TimeSpan.FromTicks(reader.GetInt64(3)),
        ETag = reader.GetString(4),
    };

    private async Task<SqliteConnection> OpenConnectionAsync()
    {
        var conn = new SqliteConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout=5000;";
        await pragma.ExecuteNonQueryAsync().ConfigureAwait(false);
        return conn;
    }
}
