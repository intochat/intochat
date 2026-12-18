using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Host.Storage;

/// <summary>
/// AOT-safe, zero-reflection helper for raw <see cref="Microsoft.Data.Sqlite"/> command execution,
/// write-gate serialization, and transactional batches.
/// </summary>
internal static class SqliteConnectionHelper
{
    public static SqliteCommand CreateCommand(
        SqliteConnection conn,
        string sql,
        SqliteTransaction? tx,
        ReadOnlySpan<(string Name, object? Value)> parameters)
    {
        var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return cmd;
    }

    public static async ValueTask<int> ExecuteNonQueryAsync(
        string connStr,
        string sql,
        CancellationToken ct,
        params (string Name, object? Value)[] parameters)
    {
        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        return await ExecuteNonQueryAsync(conn, tx: null, sql, ct, parameters).ConfigureAwait(false);
    }

    public static async ValueTask<int> ExecuteNonQueryAsync(
        SqliteConnection conn,
        SqliteTransaction? tx,
        string sql,
        CancellationToken ct,
        params (string Name, object? Value)[] parameters)
    {
        await using var cmd = CreateCommand(conn, sql, tx, parameters);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public static async ValueTask<T?> QuerySingleOrDefaultAsync<T>(
        string connStr,
        string sql,
        Func<SqliteDataReader, T> map,
        CancellationToken ct,
        params (string Name, object? Value)[] parameters)
    {
        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        return await QuerySingleOrDefaultAsync(conn, tx: null, sql, map, ct, parameters).ConfigureAwait(false);
    }

    public static async ValueTask<T?> QuerySingleOrDefaultAsync<T>(
        SqliteConnection conn,
        SqliteTransaction? tx,
        string sql,
        Func<SqliteDataReader, T> map,
        CancellationToken ct,
        params (string Name, object? Value)[] parameters)
    {
        await using var cmd = CreateCommand(conn, sql, tx, parameters);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? map(reader) : default;
    }

    public static async ValueTask<List<T>> QueryListAsync<T>(
        string connStr,
        string sql,
        Func<SqliteDataReader, T> map,
        CancellationToken ct,
        params (string Name, object? Value)[] parameters)
    {
        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = CreateCommand(conn, sql, tx: null, parameters);
        var rows = new List<T>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    public static async ValueTask<T> WithGateAsync<T>(
        SemaphoreSlim gate,
        Func<ValueTask<T>> action,
        CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public static async ValueTask WithGateAsync(
        SemaphoreSlim gate,
        Func<ValueTask> action,
        CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await action().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public static ValueTask<T> WithTransactionAsync<T>(
        string connStr,
        SemaphoreSlim gate,
        Func<SqliteConnection, SqliteTransaction, ValueTask<T>> action,
        CancellationToken ct)
        => WithGateAsync(gate, async () =>
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            var result = await action(conn, tx).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return result;
        }, ct);

    public static ValueTask WithTransactionAsync(
        string connStr,
        SemaphoreSlim gate,
        Func<SqliteConnection, SqliteTransaction, ValueTask> action,
        CancellationToken ct)
        => WithGateAsync(gate, async () =>
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            await action(conn, tx).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }, ct);
}
