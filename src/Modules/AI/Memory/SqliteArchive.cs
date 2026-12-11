using System.Globalization;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.AI.Memory;

internal readonly struct SqliteRow(SqliteDataReader? reader, string?[]? cells = null)
{
    public string? Raw(int i) => reader is not null
        ? (reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))
        : (cells is not null && i < cells.Length ? cells[i] : null);
    public string? Text(int i) => Raw(i) is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
    public long Int64(int i) => MemoryArchiveProjections.ParseLong(Raw(i));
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
    Task<SqliteArchive> OpenAsync(BrainId brain, string attachmentId, Func<IAttachments> fallback, CancellationToken ct);
}

internal sealed class SqliteArchiveFactory(FileAttachmentStore? files = null) : ISqliteArchiveFactory
{
    public async Task<SqliteArchive> OpenAsync(BrainId brain, string attachmentId, Func<IAttachments> fallback, CancellationToken ct)
        => files is not null && await files.TryReadMetadataAsync(brain, attachmentId, ct).ConfigureAwait(true) is { } m
            && AttachmentValidator.IsSqliteMediaType(m.MediaType) && await files.TryResolveBlobPathAsync(brain, attachmentId, ct).ConfigureAwait(true) is { } p
                ? SqliteArchive.FromFile(p) : SqliteArchive.FromAttachments(fallback(), attachmentId);
}

internal sealed class SqliteArchive(string? connectionString, (IAttachments Port, string Id)? fallback = null) : IAsyncDisposable, IDisposable
{
    private SqliteConnection? _sharedConnection;

    public static SqliteArchive FromFile(string path) => new(
        new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
    public static SqliteArchive FromAttachments(IAttachments port, string id) => new(null, (port, id));

    private async ValueTask<SqliteConnection> GetOpenConnectionAsync(CancellationToken ct)
    {
        if (_sharedConnection is { State: System.Data.ConnectionState.Open } open)
        {
            return open;
        }

        _sharedConnection?.Dispose();
        var conn = new SqliteConnection(connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        _sharedConnection = conn;
        return conn;
    }

    public void Dispose()
    {
        _sharedConnection?.Dispose();
        _sharedConnection = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_sharedConnection is { } conn)
        {
            _sharedConnection = null;
            await conn.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async Task<SqliteSchema> InspectSchemaAsync(CancellationToken ct)
    {
        var tables = fallback is { } fb
            ? await fb.Port.Tables(fb.Id, ct).ConfigureAwait(true)
            : await QueryAsync("SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name", static r => r.Text(0) ?? "", ct: ct).ConfigureAwait(false);
        var map = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tables.Where(static n => n.Length > 0 && n.All(static c => char.IsLetterOrDigit(c) || c == '_')))
        {
            var cols = fallback is { } f
                ? await f.Port.Columns(f.Id, t, ct).ConfigureAwait(true)
                : await QueryAsync($"SELECT name FROM pragma_table_info('{t}')", static r => r.Text(0) ?? "", ct: ct).ConfigureAwait(false);
            map[t] = cols.Where(static c => c.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        return new SqliteSchema(map);
    }

    public async Task<T[]> QueryAsync<T>(string sql, Func<SqliteRow, T> mapRow, string?[]? parameters = null, int maxRows = 100_000, CancellationToken ct = default)
    {
        var args = parameters ?? [];
        if (fallback is { } fb)
        {
            var raw = await fb.Port.Query(fb.Id, sql, args, Math.Clamp(maxRows, 1, IAttachments.MaxRows), ct).ConfigureAwait(true);
            return [.. raw.Select(cells => mapRow(new SqliteRow(null, cells)))];
        }
        var conn = await GetOpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        (cmd.CommandText, cmd.CommandTimeout) = (sql, 60);
        for (var i = 0; i < args.Length; i++) { cmd.Parameters.AddWithValue($"@p{i}", (object?)args[i] ?? DBNull.Value); }
        var list = new List<T>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (list.Count < maxRows && await reader.ReadAsync(ct).ConfigureAwait(false)) { list.Add(mapRow(new SqliteRow(reader))); }
        return [.. list];
    }
}
