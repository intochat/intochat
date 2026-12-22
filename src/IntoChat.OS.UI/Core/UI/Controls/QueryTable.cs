namespace DigitalBrain.UI.Controls;

public sealed record QueryTableState
{
    public const int PageSize = 50;

    [Showcase("""{"kind":"queryTableView","key":"people","filter":"","sortBy":"name","descending":false,"page":1,"pageSize":50,"total":3,"loaded":true,"columnIds":["id","name","status"],"rows":[["1","Ada","active"],["2","Grace","away"],["3","Linus","active"]],"error":null,"props":{"title":"People","columns":[{"id":"id","title":"Id"},{"id":"name","title":"Name"},{"id":"status","title":"Status"}],"sourceAddress":"local/control.sampleTableSource/people","isEnabled":true,"automationName":"People"}}""")]
    [Showcase("""{"kind":"queryTableView","key":"broken","filter":"","sortBy":null,"descending":false,"page":1,"pageSize":50,"total":0,"loaded":false,"columnIds":[],"rows":[],"error":"The source did not answer.","props":{"title":"Broken","columns":[{"id":"name","title":"Name"}],"sourceAddress":"local/control.sampleTableSource/none","isEnabled":true,"automationName":"Broken"}}""")]
    [Showcase("""{"kind":"queryTableView","key":"crew","filter":"","sortBy":"name","descending":false,"page":1,"pageSize":50,"total":0,"loaded":true,"columnIds":[],"rows":[],"error":null,"selectedRowId":"2","props":{"title":"Crew","columns":[{"id":"name","title":"Name"},{"id":"role","title":"Role"}],"rows":[{"id":"1","cells":["Ada","Engineer"]},{"id":"2","cells":["Grace","Admiral"]},{"id":"3","cells":["Linus","Maintainer"]}],"isEnabled":true,"automationName":"Crew"}}""")]
    public string Filter { get; init; } = "";

    public string? SortBy { get; init; }

    public bool Descending { get; init; }

    public int Page { get; init; } = 1;

    public string? SelectedRowId { get; init; }
}

[ViewNode("queryTableView")]
public sealed record QueryTableView(string Key, string Filter, string? SortBy, bool Descending, int Page, int PageSize, int Total, bool Loaded,
    IReadOnlyList<string> ColumnIds, IReadOnlyList<IReadOnlyList<string>> Rows, string? Error, string? SelectedRowId = null) : Node
{
    public bool Equals(QueryTableView? other) => other is not null && Key == other.Key && Filter == other.Filter && SortBy == other.SortBy
        && Descending == other.Descending && Page == other.Page && PageSize == other.PageSize && Total == other.Total && Loaded == other.Loaded
        && Error == other.Error && SelectedRowId == other.SelectedRowId && ColumnIds.SequenceEqual(other.ColumnIds) && Rows.Count == other.Rows.Count
        && Rows.Zip(other.Rows).All(pair => pair.First.SequenceEqual(pair.Second));

    public override int GetHashCode() => HashCode.Combine(Key, Filter, SortBy, Page, Total, Rows.Count);
}
