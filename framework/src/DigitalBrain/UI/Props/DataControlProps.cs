using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

/// <summary>The refusal reasons of a command routed to a live chart child.</summary>
public static class ChartRefusals
{
    /// <summary>The alias of the replace command (<c>DigitalBrain.UI.Commands.Replace</c>, which this assembly cannot reference).</summary>
    public const string ReplaceSignal = "control.replace";

    /// <summary>The alias of the append command (<c>DigitalBrain.UI.Commands.Append</c>, which this assembly cannot reference).</summary>
    public const string AppendSignal = "control.append";

    /// <summary>The child's props name a chart kind the chart cannot draw.</summary>
    public const string UnknownKind = "control.unknownKind";

    /// <summary>The chart kinds: bar, line, area, pie.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["bar", "line", "area", "pie"];
}

/// <summary>The props of a live chart: what its parent decides. The chart owns the points.</summary>
/// <param name="Title">The chart's title.</param>
/// <param name="Kind">How it draws: bar, line, area or pie. Any other kind is refused (control.unknownKind) and the client draws an error.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the title.</param>
public sealed record LiveChartProps(string Title, string Kind = "bar", bool IsEnabled = true, string? AutomationName = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    /// <summary>Whether <see cref="Kind"/> is one the chart can draw.</summary>
    [JsonIgnore]
    public bool KindIsKnown => ChartRefusals.Kinds.Contains(Kind, StringComparer.Ordinal);

    /// <inheritdoc />
    public string? RefusalOf(string signal, JsonElement? args)
        => signal is ChartRefusals.ReplaceSignal or ChartRefusals.AppendSignal && !KindIsKnown ? ChartRefusals.UnknownKind : null;
}

/// <summary>A point of a live chart. The event id is how a feed's repeated delivery is recognised and ignored.</summary>
/// <param name="EventId">The id of the event the point came from; blank is never deduplicated.</param>
/// <param name="Label">The point's label.</param>
/// <param name="Value">The point's value.</param>
public sealed record LivePoint(string EventId, string Label, double Value);

/// <summary>The refusal reasons of a command routed to a query table child.</summary>
public static class TableRefusals
{
    /// <summary>The alias of the sort command (<c>DigitalBrain.UI.Commands.Sort</c>, which this assembly cannot reference).</summary>
    public const string SortSignal = "control.sort";

    /// <summary>The alias of the page command (<c>DigitalBrain.UI.Commands.Page</c>, which this assembly cannot reference).</summary>
    public const string PageSignal = "control.page";

    /// <summary>A sort names no column of the child's props.</summary>
    public const string UnknownColumn = "control.unknownColumn";

    /// <summary>The alias of the select-row command (<c>DigitalBrain.UI.Commands.SelectRow</c>, which this assembly cannot reference).</summary>
    public const string SelectRowSignal = "control.selectRow";

    /// <summary>A page number below 1.</summary>
    public const string PageOutOfRange = "control.pageOutOfRange";

    /// <summary>A row selection names no row of the child's props (a table that reads a source has none).</summary>
    public const string UnknownRow = "control.unknownRow";
}

/// <summary>A column of a query table: the id its rows are keyed by and the title drawn above it.</summary>
/// <param name="Id">The column id the source keys row values by.</param>
/// <param name="Title">The header text.</param>
public sealed record QueryTableColumn(string Id, string Title);

/// <summary>A row a parent gives a query table inline: its id and its cells.</summary>
/// <param name="Id">The row id a selection names; unique within the table.</param>
/// <param name="Cells">The cell texts, in the order of the table's columns; a missing cell draws empty.</param>
public sealed record QueryTableRow(string Id, IReadOnlyList<string> Cells)
{
    /// <inheritdoc />
    public bool Equals(QueryTableRow? other) => other is not null && Id == other.Id && Cells.SequenceEqual(other.Cells);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, SequenceHash.Of(Cells));
}

/// <summary>
/// The props of a query table: what its parent decides. The table owns only its query (filter, sort, page) and, unless the parent
/// owns it, the selected row. Its rows are either the parent's <see cref="Rows"/>, which the client filters, sorts and pages by the
/// table's query, or read from the source at <see cref="SourceAddress"/>; neither is stored.
/// </summary>
/// <param name="Title">The table's title.</param>
/// <param name="Columns">The columns to show, in order; a sort naming any other column is refused (control.unknownColumn).</param>
/// <param name="SourceAddress">The address of the neuron the rows are read from (a table source of the same brain); ignored when
/// <paramref name="Rows"/> is set.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the title.</param>
/// <param name="Rows">The rows, inline: for app-computed tables of up to a few hundred rows. Only inline rows can be selected; a
/// selection naming no row here is refused (control.unknownRow). Null reads the rows from the source.</param>
/// <param name="SelectedRowId">Set when the parent owns the selection (a controlled table): drawn instead of the table's state, and a
/// SelectRow only signals RowSelected; the table stores nothing. Null leaves the selection to the table.</param>
public sealed record QueryTableProps(string Title, IReadOnlyList<QueryTableColumn> Columns, string? SourceAddress = null, bool IsEnabled = true,
    string? AutomationName = null, IReadOnlyList<QueryTableRow>? Rows = null, string? SelectedRowId = null)
    : ControlProps(IsEnabled, AutomationName), ICommandGate
{
    /// <inheritdoc />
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

    /// <inheritdoc />
    public bool Equals(QueryTableProps? other) => other is not null && base.Equals(other) && Title == other.Title && SourceAddress == other.SourceAddress
        && SelectedRowId == other.SelectedRowId && Columns.SequenceEqual(other.Columns)
        && (Rows is null ? other.Rows is null : other.Rows is not null && Rows.SequenceEqual(other.Rows));

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Title, SourceAddress, SelectedRowId, SequenceHash.Of(Columns), Rows is null ? 0 : SequenceHash.Of(Rows));
}

/// <summary>What a query table asks its source for: one page of the rows matching a filter, in an order.</summary>
/// <param name="Filter">The filter text; empty matches every row.</param>
/// <param name="SortBy">The column id to order by; null keeps the source's order.</param>
/// <param name="Descending">True orders largest first.</param>
/// <param name="Page">The page number, from 1.</param>
/// <param name="PageSize">The rows per page.</param>
public sealed record TableQuery(string Filter, string? SortBy, bool Descending, int Page, int PageSize = 50);

/// <summary>One page of a table source's rows and how many rows matched in all.</summary>
/// <param name="Rows">The page's rows: each maps a column id to its value.</param>
/// <param name="Total">How many rows matched the filter across every page.</param>
public sealed record TablePage(IReadOnlyList<IReadOnlyDictionary<string, string>> Rows, int Total)
{
    /// <inheritdoc />
    public bool Equals(TablePage? other) => other is not null && Total == other.Total && Rows.Count == other.Rows.Count
        && Rows.Zip(other.Rows).All(pair => pair.First.Count == pair.Second.Count && pair.First.All(cell => pair.Second.TryGetValue(cell.Key, out var v) && v == cell.Value));

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Rows.Count, Total);
}

