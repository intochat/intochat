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
    Task<SqliteArchive> OpenAsync(BrainId brain, string attachmentId, Func<IAttachments> fallback, CancellationToken ct);
}

internal sealed class SqliteArchive((IAttachments Port, string Id)? fallback = null) : IAsyncDisposable, IDisposable
{
    public static SqliteArchive FromFile(string path)
    {
        _ = path;
        return new SqliteArchive(null);
    }

    public static SqliteArchive FromAttachments(IAttachments port, string id) => new((port, id));

    public void Dispose()
    {
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public async Task<SqliteSchema> InspectSchemaAsync(CancellationToken ct)
    {
        if (fallback is not { } fb)
        {
            return new SqliteSchema(new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase));
        }

        var tables = await fb.Port.Tables(fb.Id, ct).ConfigureAwait(true);
        var map = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tables.Where(static n => n.Length > 0 && n.All(static c => char.IsLetterOrDigit(c) || c == '_')))
        {
            var cols = await fb.Port.Columns(fb.Id, t, ct).ConfigureAwait(true);
            map[t] = cols.Where(static c => c.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        return new SqliteSchema(map);
    }

    public async Task<T[]> QueryAsync<T>(string sql, Func<SqliteRow, T> mapRow, string?[]? parameters = null, int maxRows = 100_000, CancellationToken ct = default)
    {
        if (fallback is not { } fb)
        {
            return [];
        }

        var raw = await fb.Port.Query(fb.Id, sql, parameters ?? [], Math.Clamp(maxRows, 1, IAttachments.MaxRows), ct).ConfigureAwait(true);
        return [.. raw.Select(cells => mapRow(new SqliteRow(cells)))];
    }
}
