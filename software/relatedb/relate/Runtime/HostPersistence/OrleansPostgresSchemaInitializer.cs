using Npgsql;

namespace IntoChat.Host.Persistence;

public static class OrleansPostgresSchemaInitializer
{
    public static async Task EnsureOrleansAndDigitalBrainSchemaAsync(
        string connectionString,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await EnsureOrleansAndDigitalBrainSchemaAsync(dataSource, ct).ConfigureAwait(false);
    }

    public static async Task EnsureOrleansAndDigitalBrainSchemaAsync(
        NpgsqlDataSource dataSource,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);

        await ExecuteDdlAsync(connection, OrleansPostgresSchemaSql.CoreTablesDdl, ct);
        await ExecuteDdlAsync(connection, OrleansPostgresSchemaSql.PostgresFunctionsDdl, ct);
        await ExecuteDdlAsync(connection, OrleansPostgresSchemaSql.StorageAndReminderFunctionsDdl, ct);
        await RecordMigrationAsync(connection, 1, "orleans-digitalbrain-delta-envelopes-v1", ct);

        foreach (var (key, text) in OrleansPostgresSchemaSql.OrleansQueries)
        {
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO OrleansQuery (QueryKey, QueryText)
                VALUES (@key, @text)
                ON CONFLICT (QueryKey) DO UPDATE SET QueryText = EXCLUDED.QueryText;
                """,
                connection);
            _ = cmd.Parameters.AddWithValue("key", key);
            _ = cmd.Parameters.AddWithValue("text", text);
            _ = await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task ExecuteDdlAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, connection);
        _ = await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task RecordMigrationAsync(NpgsqlConnection connection, int version, string name, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO intochat_schema_migrations (version, name) VALUES (@v, @n) ON CONFLICT (version) DO NOTHING;",
            connection);
        _ = cmd.Parameters.AddWithValue("v", version);
        _ = cmd.Parameters.AddWithValue("n", name);
        _ = await cmd.ExecuteNonQueryAsync(ct);
    }
}
