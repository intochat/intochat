using System.Globalization;
using IntoChat.UI;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Apps.Gallery;

[GenerateSerializer, Alias("gallery.sample-table-source.state")]
public sealed record SampleTableSourceState;

internal interface ISampleTableSourceGrain : ITableSource, IGrainWithStringKey;

[GrainType("control.sampleTableSource")]
public sealed class SampleTableSource(
    [PersistentState("sample-table-source", "brain-state")] IPersistentState<SampleTableSourceState> state)
    : AggregateGrainBase<SampleTableSourceState>(state), ISampleTableSourceGrain
{
    public SampleTableSource() : this(new InMemoryPersistentState<SampleTableSourceState>()) { }
    private static readonly string[] Statuses = ["active", "away", "offline"];

    private static readonly IReadOnlyList<QueryTableColumn> ColumnList = [new("id", "Id"), new("name", "Name"), new("status", "Status")];

    internal static readonly IReadOnlyList<IReadOnlyDictionary<string, string>> Rows = [.. Enumerable.Range(1, 120).Select(Row)];

    private static IReadOnlyDictionary<string, string> Row(int i) => new Dictionary<string, string>
    {
        ["id"] = i.ToString(CultureInfo.InvariantCulture),
        ["name"] = string.Create(CultureInfo.InvariantCulture, $"Person {i:D3}"),
        ["status"] = Statuses[i % Statuses.Length],
    };

    public Task<IReadOnlyList<QueryTableColumn>> Columns() => Task.FromResult(ColumnList);

    public Task<TablePage> Query(TableQuery q)
    {
        ArgumentNullException.ThrowIfNull(q);
        IEnumerable<IReadOnlyDictionary<string, string>> rows = Rows;
        if (!string.IsNullOrEmpty(q.Filter))
        {
            rows = rows.Where(row => row["name"].Contains(q.Filter, StringComparison.OrdinalIgnoreCase));
        }

        rows = ApplySort(rows, q);
        var matched = rows.ToList();
        var size = Math.Max(1, q.PageSize);
        var page = Math.Max(1, q.Page);
        return Task.FromResult(new TablePage([.. matched.Skip((page - 1) * size).Take(size)], matched.Count));
    }

    private static IEnumerable<IReadOnlyDictionary<string, string>> ApplySort(IEnumerable<IReadOnlyDictionary<string, string>> rows, TableQuery q)
    {
        if (q.SortBy is not { } column || !ColumnList.Any(known => known.Id == column))
        {
            return rows;
        }

        return column == "id"
            ? (q.Descending ? rows.OrderByDescending(IdOf) : rows.OrderBy(IdOf))
            : (q.Descending ? rows.OrderByDescending(row => row[column], StringComparer.Ordinal) : rows.OrderBy(row => row[column], StringComparer.Ordinal));
    }

    private static int IdOf(IReadOnlyDictionary<string, string> row) => int.Parse(row["id"], CultureInfo.InvariantCulture);
}
