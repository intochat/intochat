using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace IntoChat.OS.Modules.Postgres.Tables;

internal sealed class TableStore : ITableStore
{
    private const string InspectTableSql = """
        SELECT a.attname, t.typname, a.attnotnull,
            EXISTS (SELECT 1 FROM pg_constraint k WHERE k.conrelid=c.oid AND k.contype='p' AND a.attnum=ANY(k.conkey))
        FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
        JOIN pg_attribute a ON a.attrelid=c.oid JOIN pg_type t ON t.oid=a.atttypid
        WHERE n.nspname='public' AND c.relname=$1 AND c.relkind='r' AND a.attnum>0 AND NOT a.attisdropped
        ORDER BY a.attname COLLATE "C"
        """;

    private readonly PostgresSourceRegistry? _registry;
    private readonly string? _connectionString;

    public TableStore(PostgresSourceRegistry registry) => _registry = registry;

    internal TableStore(string connectionString) => _connectionString = PostgresConnectionSettings.Parse(connectionString).ConnectionString;

    private static string Q(string identifier) { TablePolicy.Identifier(identifier); return "\"" + identifier + "\""; }
    private static string Table(string table) => "public." + Q(table);

    public Task DropAsync(TablePlacement placement, string table, CancellationToken ct)
        => ExecuteAsync(placement, async (connection, transaction, token) =>
        {
            await AcquireAdvisoryLockAsync(table, connection, transaction, token).ConfigureAwait(false);
            await using var drop = new NpgsqlCommand($"DROP TABLE IF EXISTS {Table(table)}", connection, transaction);
            await drop.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task DefineAsync(TablePlacement placement, string table, TableDefinition definition, CancellationToken ct)
        => ExecuteAsync(placement, async (connection, transaction, token) =>
        {
            definition = TablePolicy.Validate(definition);
            await AcquireAdvisoryLockAsync(table, connection, transaction, token).ConfigureAwait(false);
            var columns = string.Join(",", definition.Columns.Select(static c => $"{Q(c.Name)} {TablePolicy.SqlType(c.Type)}"));
            await using (var create = new NpgsqlCommand($"CREATE TABLE IF NOT EXISTS {Table(table)} ({columns}, PRIMARY KEY ({string.Join(",", definition.PrimaryKey.Select(Q))}))", connection, transaction))
            {
                await create.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }
            await VerifyExistingSchemaAsync(table, definition, connection, transaction, token).ConfigureAwait(false);
            return true;
        }, ct);

    private static async Task AcquireAdvisoryLockAsync(string table, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
    {
        await using var guard = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended($1, 0))", connection, transaction);
        guard.Parameters.AddWithValue(table);
        await guard.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task VerifyExistingSchemaAsync(string table, TableDefinition definition, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
    {
        await using var inspect = new NpgsqlCommand(InspectTableSql, connection, transaction);
        inspect.Parameters.AddWithValue(table);
        await using var reader = await inspect.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var actual = new List<TableColumn>();
        var keys = new List<string>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var name = reader.GetString(0);
            var type = reader.GetString(1) switch { "numeric" => "number", "bool" => "boolean", var other => other };
            actual.Add(new(name, type));
            if (reader.GetBoolean(3)) { keys.Add(name); }
            if (reader.GetBoolean(2) != reader.GetBoolean(3))
            {
                throw new PostgresQueryException("Incompatible existing table nullability; migrations are not supported.");
            }
        }
        if (!TablePolicy.Compatible(definition, new([.. actual], [.. keys])))
        {
            throw new PostgresQueryException("Incompatible existing table schema; migrations are not supported.");
        }
    }

    public Task<bool> UpsertAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, TableValue[] values, CancellationToken ct)
    {
        var all = key.Concat(values).ToArray();
        var conflict = values.Length == 0
            ? "DO NOTHING"
            : $"DO UPDATE SET {string.Join(",", values.Select(static v => $"{Q(v.Column)}=EXCLUDED.{Q(v.Column)}"))} WHERE {string.Join(" OR ", values.Select(static v => $"target.{Q(v.Column)} IS DISTINCT FROM EXCLUDED.{Q(v.Column)}"))}";
        var sql = $"INSERT INTO {Table(table)} AS target ({string.Join(",", all.Select(static v => Q(v.Column)))}) VALUES ({string.Join(",", all.Select((v, i) => Parameter(definition, v, i + 1)))}) ON CONFLICT ({string.Join(",", definition.PrimaryKey.Select(Q))}) {conflict}";
        return ChangeAsync(placement, sql, all, ct);
    }

    public Task<bool> DeleteAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct)
        => ChangeAsync(placement, $"DELETE FROM {Table(table)} WHERE {Predicate(definition, key)}", key, ct);

    public async Task<TableValue[]?> ReadAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct)
        => (await RowsAsync(placement, $"SELECT to_jsonb(t)::text FROM {Table(table)} t WHERE {Predicate(definition, key)}", key.Select(static v => (object)v.Json).ToArray(), ct).ConfigureAwait(false)).SingleOrDefault();

    public Task<TableValue[][]> PageAsync(TablePlacement placement, string table, TableDefinition definition, int offset, int limit, CancellationToken ct)
        => RowsAsync(placement, $"SELECT to_jsonb(t)::text FROM {Table(table)} t ORDER BY {string.Join(",", definition.PrimaryKey.Select(Q))} OFFSET $1 LIMIT $2", [offset, limit], ct);

    private static string Parameter(TableDefinition definition, TableValue value, int index)
    {
        var type = TablePolicy.SqlType(definition.Columns.Single(c => c.Name == value.Column).Type);
        return type == "jsonb" ? $"${index}::jsonb" : $"(${index}::jsonb #>> '{{}}')::{type}";
    }

    private static string Predicate(TableDefinition definition, TableValue[] key)
        => string.Join(" AND ", key.Select((v, i) => $"{Q(v.Column)} = {Parameter(definition, v, i + 1)}"));

    private Task<bool> ChangeAsync(TablePlacement placement, string sql, TableValue[] values, CancellationToken ct)
        => ExecuteAsync(placement, async (connection, transaction, token) =>
        {
            await using var command = CreateCommand(sql, values.Select(static v => (object)v.Json).ToArray(), connection, transaction);
            return await command.ExecuteNonQueryAsync(token).ConfigureAwait(false) > 0;
        }, ct);

    private Task<TableValue[][]> RowsAsync(TablePlacement placement, string sql, object[] values, CancellationToken ct)
        => ExecuteAsync<TableValue[][]>(placement, async (connection, transaction, token) =>
        {
            await using var command = CreateCommand(sql, values, connection, transaction);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            var rows = new List<TableValue[]>();
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                using var document = JsonDocument.Parse(reader.GetString(0));
                rows.Add(document.RootElement.EnumerateObject().Select(static p => new TableValue(p.Name, p.Value.GetRawText())).ToArray());
            }
            return [.. rows];
        }, ct);

    private static NpgsqlCommand CreateCommand(string sql, object[] values, NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 15 };
        foreach (var value in values) { command.Parameters.Add(new NpgsqlParameter { Value = value, NpgsqlDbType = value is int ? NpgsqlDbType.Integer : NpgsqlDbType.Text }); }
        return command;
    }

    private async Task<T> ExecuteAsync<T>(TablePlacement placement, Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            await using var owned = _connectionString is null ? null : PostgresConnectionSettings.BuildDataSource(_connectionString, "intochat.postgres.tables.connection");
            var source = owned ?? await _registry!.Get(placement, deadline.Token).ConfigureAwait(false);
            await using var connection = await source.OpenConnectionAsync(deadline.Token).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(deadline.Token).ConfigureAwait(false);
            await using (var setup = new NpgsqlCommand("SET LOCAL statement_timeout='15s'; SET LOCAL lock_timeout='3s'; SET LOCAL timezone='UTC'", connection, transaction))
            {
                await setup.ExecuteNonQueryAsync(deadline.Token).ConfigureAwait(false);
            }
            var result = await action(connection, transaction, deadline.Token).ConfigureAwait(false);
            await transaction.CommitAsync(deadline.Token).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new PostgresQueryException("The table operation timed out."); }
        catch (Exception error) when (error is NpgsqlException) { throw Refusal(error); }
    }

    internal static Exception Refusal(Exception error) => PostgresExceptionClassifier.Classify(error);
}
