using System.Globalization;
using IntoChat.Modules.AI.Attachments;

namespace IntoChat.Modules.AI.Memory;

internal readonly struct SqliteRow(string?[]? cells = null)
{
    public string? Raw(int i) => cells is not null && i < cells.Length ? cells[i] : null;

    public string? Text(int i) => Raw(i) is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
    public long Int64(int i) => long.TryParse(Raw(i), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0L;
    public bool Bool(int i) => Raw(i) == "1";
}

internal sealed record SqliteSchema(IReadOnlyDictionary<string, IReadOnlySet<string>> Columns)
{
    private static readonly HashSet<string> Empty = new(StringComparer.OrdinalIgnoreCase);

    public string[] Tables => [.. Columns.Keys.OrderBy(static k => k, StringComparer.Ordinal)];
    public bool HasTable(string table) => Columns.ContainsKey(table);
    public IReadOnlySet<string> ColumnsOf(string table) => Columns.TryGetValue(table, out var cols) ? cols : Empty;

    public string SelectOrNull(string table, params string[] aliases) => aliases.Where(ColumnsOf(table).Contains).ToArray() switch
    {
        [] => "NULL",
        [var single] => single,
        var many => $"COALESCE({string.Join(", ", many)})",
    };

    public string SelectOrEmpty(string table, params string[] aliases)
        => SelectOrNull(table, aliases) is var expr && expr == "NULL" ? "''" : $"COALESCE({expr}, '')";
}

internal interface ISqliteArchiveFactory
{
    Task<SqliteArchive> OpenAsync(BrainId brain, string attachmentId, CancellationToken ct);
}

internal sealed class SqliteArchive : IAsyncDisposable, IDisposable
{
    public static SqliteArchive FromFile(string path)
    {
        _ = path;
        return new SqliteArchive();
    }

    public static SqliteArchive Empty() => new();

    public void Dispose()
    {
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public Task<SqliteSchema> InspectSchemaAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new SqliteSchema(new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase)));
    }

    public Task<T[]> QueryAsync<T>(string sql, Func<SqliteRow, T> mapRow, string?[]? parameters = null, int maxRows = 100_000, CancellationToken ct = default)
    {
        _ = sql;
        _ = mapRow;
        _ = parameters;
        _ = maxRows;
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Array.Empty<T>());
    }
}
