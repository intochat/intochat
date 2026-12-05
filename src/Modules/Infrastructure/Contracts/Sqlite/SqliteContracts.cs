using DigitalBrain.Errors;

namespace IntoChat.OS.Modules.Sqlite;

public sealed record SqliteParameter(string Name, string? Value);

public sealed record SqliteQuery(
    string Sql,
    int MaxRows = SqliteQuery.DefaultMaxRows,
    SqliteParameter[]? Parameters = null)
{
    public const int DefaultMaxRows = 500;
    public const int MaxRowsLimit = 5000;
    public const int MaxParameters = 64;
}

public sealed record SqliteExecuteCommand(
    string Sql,
    SqliteParameter[]? Parameters = null)
{
    public const int MaxParameters = 64;
}

public sealed record SqliteExecuteResult(
    int RowsAffected,
    long? LastInsertRowId,
    double ElapsedMs);

public sealed record SqliteColumn(
    string Name,
    string SqliteType,
    bool Nullable = true,
    bool PrimaryKey = false);

public sealed record SqliteQueryResult(
    IReadOnlyList<SqliteColumn> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    long RowCount,
    bool Truncated,
    double ElapsedMs);

public sealed record ReadSqliteSchema(string? Table = null);

public sealed record SqliteForeignKey(
    string FromColumn,
    string ToTable,
    string ToColumn);

public sealed record SqliteIndexInfo(
    string Name,
    bool Unique,
    IReadOnlyList<string> Columns);

public sealed record SqliteTableInfo(
    string Name,
    string Kind,
    long? ApproximateRows,
    IReadOnlyList<SqliteColumn> Columns,
    IReadOnlyList<SqliteForeignKey> ForeignKeys,
    IReadOnlyList<SqliteIndexInfo> Indexes);

public sealed record SqliteSchema(
    string Database,
    IReadOnlyList<SqliteTableInfo> Tables);

public sealed record SqliteConnectionInfo(
    bool Connected,
    string Database,
    string? SqliteVersion,
    bool ReadOnly,
    long? FileSizeBytes,
    bool WalMode);

public sealed class SqliteQueryException(string message) : InvalidOperationException(message);

public sealed class SqliteUnavailableException(string message) : ServiceUnavailableException(message);
