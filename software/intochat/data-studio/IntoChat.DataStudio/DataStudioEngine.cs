using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using IntoChat.UI.Host.Contracts.WorkspaceApps;
using Orleans;

namespace IntoChat.Apps.WorkspaceApps;

[GrainType("data.studio")]
public sealed partial class DataStudioEngine : Grain, IDataStudio
{
    private static readonly byte[] SqliteMagic = Encoding.ASCII.GetBytes("SQLite format 3\0");
    private readonly Dictionary<string, TableData> _tables = new(StringComparer.OrdinalIgnoreCase);

    public DataStudioEngine()
    {
        SeedDefaultTables();
    }

    public Task<string[]> ListTables(CancellationToken ct = default)
        => Task.FromResult(_tables.Keys.OrderBy(static k => k, StringComparer.OrdinalIgnoreCase).ToArray());

    public Task ImportCsv(string tableName, string csvContent, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        ArgumentNullException.ThrowIfNull(csvContent);
        var lines = csvContent.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) { throw new ArgumentException("CSV content must contain a header row.", nameof(csvContent)); }
        var columns = SplitCsvLine(lines[0]);
        var rows = lines.Skip(1).Select(SplitCsvLine).ToList();
        _tables[tableName.Trim()] = new TableData(columns, rows);
        return Task.CompletedTask;
    }

    public Task<SqliteHeaderInfo> InspectSqliteHeader(byte[] headerBytes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(headerBytes);
        if (headerBytes.Length < 20 || !headerBytes.AsSpan(0, 16).SequenceEqual(SqliteMagic))
        {
            return Task.FromResult(new SqliteHeaderInfo(false, 0, 0, 0, "Not a valid SQLite 3 database header."));
        }

        var rawPageSize = (headerBytes[16] << 8) | headerBytes[17];
        var pageSize = rawPageSize == 1 ? 65536 : rawPageSize;
        var writeVersion = headerBytes[18];
        var readVersion = headerBytes[19];
        var summary = $"SQLite format 3 (page={pageSize}, writeV={writeVersion}, readV={readVersion})";
        return Task.FromResult(new SqliteHeaderInfo(true, pageSize, writeVersion, readVersion, summary));
    }

    public Task<DataStudioQueryResult> Query(string sql, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return Task.FromResult(new DataStudioQueryResult(sql ?? string.Empty, [], [], "SQL query cannot be empty."));
        }

        var match = SelectPattern().Match(sql.Trim().TrimEnd(';'));
        if (!match.Success)
        {
            return Task.FromResult(new DataStudioQueryResult(sql, [], [], "Unsupported SQL. Expected SELECT <cols> FROM <table> [WHERE ...] [ORDER BY ...] [LIMIT n]."));
        }

        var tableName = match.Groups["table"].Value;
        if (!_tables.TryGetValue(tableName, out var table))
        {
            return Task.FromResult(new DataStudioQueryResult(sql, [], [], $"Table '{tableName}' not found."));
        }

        return Task.FromResult(ExecuteSelect(sql, table, match));
    }

    private static DataStudioQueryResult ExecuteSelect(string sql, TableData table, Match match)
    {
        var filtered = ApplyWhere(table, match.Groups["where"].Value);
        var ordered = ApplyOrderBy(table, filtered, match.Groups["order"].Value);
        var limited = ApplyLimit(ordered, match.Groups["limit"].Value);
        var selectClause = match.Groups["select"].Value.Trim();
        return TryAggregate(sql, table, limited, selectClause)
            ?? ProjectColumns(sql, table, limited, selectClause);
    }

    private static List<string[]> ApplyWhere(TableData table, string whereClause)
    {
        if (string.IsNullOrWhiteSpace(whereClause)) { return [.. table.Rows]; }
        var match = WherePattern().Match(whereClause.Trim());
        if (!match.Success) { return [.. table.Rows]; }
        var colIndex = table.IndexOf(match.Groups["col"].Value);
        if (colIndex < 0) { return []; }
        var op = match.Groups["op"].Value;
        var rhs = match.Groups["val"].Value.Trim().Trim('\'', '"');
        return table.Rows.Where(row => colIndex < row.Length && CompareValues(row[colIndex], op, rhs)).ToList();
    }

    private static List<string[]> ApplyOrderBy(TableData table, List<string[]> rows, string orderClause)
    {
        if (string.IsNullOrWhiteSpace(orderClause)) { return rows; }
        var parts = orderClause.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var colIndex = table.IndexOf(parts[0]);
        if (colIndex < 0) { return rows; }
        var desc = parts.Length > 1 && string.Equals(parts[1], "DESC", StringComparison.OrdinalIgnoreCase);
        var comparer = Comparer<string>.Create(CompareNatural);
        return desc
            ? rows.OrderByDescending(r => colIndex < r.Length ? r[colIndex] : string.Empty, comparer).ToList()
            : rows.OrderBy(r => colIndex < r.Length ? r[colIndex] : string.Empty, comparer).ToList();
    }

    private static List<string[]> ApplyLimit(List<string[]> rows, string limitClause)
        => int.TryParse(limitClause, NumberStyles.Integer, CultureInfo.InvariantCulture, out var limit) && limit >= 0
            ? rows.Take(limit).ToList()
            : rows;

    private static DataStudioQueryResult? TryAggregate(string sql, TableData table, List<string[]> rows, string selectClause)
    {
        var agg = AggregatePattern().Match(selectClause);
        if (!agg.Success) { return null; }
        var fn = agg.Groups["fn"].Value.ToUpperInvariant();
        var arg = agg.Groups["arg"].Value.Trim();
        if (fn == "COUNT")
        {
            return new DataStudioQueryResult(sql, [selectClause], [[rows.Count.ToString(CultureInfo.InvariantCulture)]]);
        }

        var colIndex = table.IndexOf(arg);
        if (colIndex < 0) { return new DataStudioQueryResult(sql, [], [], $"Column '{arg}' not found."); }
        var numbers = rows
            .Select(r => colIndex < r.Length && double.TryParse(r[colIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (double?)v : null)
            .Where(static v => v.HasValue)
            .Select(static v => v!.Value)
            .ToArray();
        var value = fn switch
        {
            "SUM" => numbers.Sum(),
            "AVG" => numbers.Length > 0 ? numbers.Average() : 0d,
            _ => 0d,
        };
        return new DataStudioQueryResult(sql, [selectClause], [[value.ToString("0.##", CultureInfo.InvariantCulture)]]);
    }

    private static DataStudioQueryResult ProjectColumns(string sql, TableData table, List<string[]> rows, string selectClause)
    {
        var requested = selectClause == "*"
            ? table.Columns
            : selectClause.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var indices = requested.Select(table.IndexOf).ToArray();
        if (indices.Any(static i => i < 0))
        {
            return new DataStudioQueryResult(sql, [], [], "One or more selected columns were not found.");
        }

        var projected = rows
            .Select(r => indices.Select(i => i < r.Length ? r[i] : string.Empty).ToArray())
            .ToArray();
        return new DataStudioQueryResult(sql, requested, projected);
    }

    private static bool CompareValues(string lhs, string op, string rhs)
    {
        var cmp = CompareNatural(lhs, rhs);
        return op switch
        {
            "=" => cmp == 0,
            "!=" or "<>" => cmp != 0,
            ">" => cmp > 0,
            ">=" => cmp >= 0,
            "<" => cmp < 0,
            "<=" => cmp <= 0,
            _ => false,
        };
    }

    private static int CompareNatural(string a, string b)
        => double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var da)
           && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var db)
            ? da.CompareTo(db)
            : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

    private static string[] SplitCsvLine(string line)
        => line.Split(',').Select(static cell => cell.Trim().Trim('"')).ToArray();

    private void SeedDefaultTables()
    {
        _tables["metrics"] = new TableData(
            ["service", "latency_ms", "requests"],
            [
                ["kernel", "12", "420"],
                ["sandbox", "38", "180"],
                ["ui-host", "19", "640"],
                ["browser", "45", "95"],
            ]);
    }

    [GeneratedRegex(@"^SELECT\s+(?<select>.+?)\s+FROM\s+(?<table>[A-Za-z_][A-Za-z0-9_]*)(?:\s+WHERE\s+(?<where>.+?))?(?:\s+ORDER\s+BY\s+(?<order>.+?))?(?:\s+LIMIT\s+(?<limit>\d+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex SelectPattern();

    [GeneratedRegex(@"^(?<col>[A-Za-z_][A-Za-z0-9_]*)\s*(?<op>=|!=|<>|>=|<=|>|<)\s*(?<val>.+)$")]
    private static partial Regex WherePattern();

    [GeneratedRegex(@"^(?<fn>COUNT|SUM|AVG)\s*\(\s*(?<arg>\*|[A-Za-z_][A-Za-z0-9_]*)\s*\)$", RegexOptions.IgnoreCase)]
    private static partial Regex AggregatePattern();

    private sealed record TableData(string[] Columns, List<string[]> Rows)
    {
        public int IndexOf(string column)
            => Array.FindIndex(Columns, c => string.Equals(c, column, StringComparison.OrdinalIgnoreCase));
    }
}
