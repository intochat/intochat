using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

public static class ChartRefusals
{
    public const string ReplaceSignal = "control.replace";

    public const string AppendSignal = "control.append";

    public const string UnknownKind = "control.unknownKind";

    public static readonly IReadOnlyList<string> Kinds = ["bar", "line", "area", "pie"];
}

public sealed record LiveChartProps(string Title, string Kind = "bar", bool IsEnabled = true, string? AutomationName = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    [JsonIgnore]
    public bool KindIsKnown => ChartRefusals.Kinds.Contains(Kind, StringComparer.Ordinal);

    public string? RefusalOf(string signal, JsonElement? args)
        => signal is ChartRefusals.ReplaceSignal or ChartRefusals.AppendSignal && !KindIsKnown ? ChartRefusals.UnknownKind : null;
}

public sealed record LivePoint(string EventId, string Label, double Value);

public static class TableRefusals
{
    public const string SortSignal = "control.sort";

    public const string PageSignal = "control.page";

    public const string UnknownColumn = "control.unknownColumn";

    public const string SelectRowSignal = "control.selectRow";

    public const string PageOutOfRange = "control.pageOutOfRange";

    public const string UnknownRow = "control.unknownRow";
}

public sealed record QueryTableColumn(string Id, string Title);

public sealed record QueryTableRow(string Id, IReadOnlyList<string> Cells)
{
    public bool Equals(QueryTableRow? other) => other is not null && Id == other.Id && Cells.SequenceEqual(other.Cells);

    public override int GetHashCode() => HashCode.Combine(Id, SequenceHash.Of(Cells));
}

public sealed record QueryTableProps(string Title, IReadOnlyList<QueryTableColumn> Columns, string? SourceAddress = null, bool IsEnabled = true,
    string? AutomationName = null, IReadOnlyList<QueryTableRow>? Rows = null, string? SelectedRowId = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    public string? RefusalOf(string signal, JsonElement? args)
    {
        var json = args is { ValueKind: JsonValueKind.Object } value ? value : (JsonElement?)null;
        return signal switch
        {
            TableRefusals.SortSignal => json is { } sort && sort.TryGetProperty("column", out var column) && column.ValueKind == JsonValueKind.String
                && Columns.Any(known => known.Id == column.GetString()) ? null : TableRefusals.UnknownColumn,
            TableRefusals.PageSignal => json is { } page && page.TryGetProperty("number", out var number) && number.TryGetInt32(out var n) && n >= 1
                ? null : TableRefusals.PageOutOfRange,
            TableRefusals.SelectRowSignal => json is { } select && select.TryGetProperty("rowId", out var rowId) && rowId.ValueKind == JsonValueKind.String
                && Rows is { } rows && rows.Any(row => row.Id == rowId.GetString()) ? null : TableRefusals.UnknownRow,
            _ => null,
        };
    }

    public bool Equals(QueryTableProps? other) => other is not null && base.Equals(other) && Title == other.Title && SourceAddress == other.SourceAddress
        && SelectedRowId == other.SelectedRowId && Columns.SequenceEqual(other.Columns)
        && (Rows is null ? other.Rows is null : other.Rows is not null && Rows.SequenceEqual(other.Rows));

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Title, SourceAddress, SelectedRowId, SequenceHash.Of(Columns), Rows is null ? 0 : SequenceHash.Of(Rows));
}

public sealed record TableQuery(string Filter, string? SortBy, bool Descending, int Page, int PageSize = 50);

public sealed record TablePage(IReadOnlyList<IReadOnlyDictionary<string, string>> Rows, int Total)
{
    public bool Equals(TablePage? other) => other is not null && Total == other.Total && Rows.Count == other.Rows.Count
        && Rows.Zip(other.Rows).All(pair => pair.First.Count == pair.Second.Count && pair.First.All(cell => pair.Second.TryGetValue(cell.Key, out var v) && v == cell.Value));

    public override int GetHashCode() => HashCode.Combine(Rows.Count, Total);
}

