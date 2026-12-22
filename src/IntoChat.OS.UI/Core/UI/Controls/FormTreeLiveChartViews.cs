namespace DigitalBrain.UI.Controls;

public sealed record FormState
{
    [Showcase("""{"kind":"formView","key":"about-you","values":[{"key":"name","value":"Ada"}],"props":{"fields":[{"key":"name","label":"Display name","kind":"Text","maxLength":64},{"key":"bio","label":"Bio","kind":"Multiline","placeholder":"A line about you"},{"key":"age","label":"Age","kind":"Number"},{"key":"id","label":"Account id","kind":"Text","value":"ada-1","isReadOnly":true}],"submitLabel":"Save","isEnabled":true,"automationName":"About you"}}""")]
    [Showcase("""{"kind":"formView","key":"api-key","values":[{"key":"label","value":"Work"}],"props":{"fields":[{"key":"label","label":"Label","kind":"Text"},{"key":"token","label":"API key","kind":"Secret","placeholder":"Stored in your vault"}],"submitLabel":"Seal","isEnabled":true,"automationName":"API key"}}""")]
    [Showcase("""{"kind":"formView","key":"budget","values":[],"props":{"fields":[{"key":"cap","label":"Monthly cap","kind":"Number","value":"50"}],"submitLabel":"Set cap","isEnabled":false,"automationName":"Budget"}}""")]
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    public bool Equals(FormState? other) => other is not null && Values.Count == other.Values.Count
        && Values.All(entry => other.Values.TryGetValue(entry.Key, out var value) && value == entry.Value);

    public override int GetHashCode() => Values.Count;
}

[ViewNode("formView")]
public sealed record FormView(string Key, IReadOnlyList<FormValue> Values) : Node
{
    public bool Equals(FormView? other) => other is not null && Key == other.Key && Values.SequenceEqual(other.Values);
    public override int GetHashCode() => HashCode.Combine(Key, Values.Count);
}

public sealed record TreeState
{
    [Showcase("""{"kind":"treeView","key":"files","selectedId":"app","expandedIds":["src"],"props":{"nodes":[{"id":"src","label":"src","isFolder":true},{"id":"app","label":"app.cs","parentId":"src"},{"id":"lib","label":"lib","parentId":"src","isFolder":true},{"id":"docs","label":"docs","isFolder":true},{"id":"readme","label":"README.md"}],"isEnabled":true,"automationName":"Files"}}""")]
    public string? SelectedId { get; init; }

    [Showcase("""{"kind":"treeView","key":"opened","selectedId":null,"expandedIds":[],"props":{"nodes":[{"id":"src","label":"src","isFolder":true},{"id":"app","label":"app.cs","parentId":"src"}],"isEnabled":true,"automationName":"Opened files","selectedId":"app","expandedIds":["src"]}}""")]
    public IReadOnlyList<string> ExpandedIds { get; init; } = [];
}

[ViewNode("treeView")]
public sealed record TreeView(string Key, string? SelectedId, IReadOnlyList<string> ExpandedIds) : Node
{
    public bool Equals(TreeView? other) => other is not null && Key == other.Key && SelectedId == other.SelectedId && ExpandedIds.SequenceEqual(other.ExpandedIds);
    public override int GetHashCode() => HashCode.Combine(Key, SelectedId, SequenceHash.Of(ExpandedIds));
}

public sealed record LiveChartState
{
    public const int MaxPoints = 200;
    public int Version { get; init; }

    [Showcase("""{"kind":"liveChartView","key":"spend","version":2,"points":[{"label":"Mon","value":12},{"label":"Tue","value":30},{"label":"Wed","value":21}],"props":{"title":"Daily spend","kind":"bar","isEnabled":true,"automationName":"Daily spend"}}""")]
    [Showcase("""{"kind":"liveChartView","key":"share","version":1,"points":[{"label":"Chat","value":60},{"label":"Files","value":40}],"props":{"title":"Share of use","kind":"pie","isEnabled":true,"automationName":"Share of use"}}""")]
    public IReadOnlyList<LivePoint> Points { get; init; } = [];

    public bool Equals(LiveChartState? other) => other is not null && Version == other.Version && Points.SequenceEqual(other.Points);
    public override int GetHashCode() => HashCode.Combine(Version, Points.Count);
}

[ViewNode("liveChartView")]
public sealed record LiveChartView(string Key, int Version, IReadOnlyList<ChartPointNode> Points) : Node
{
    public bool Equals(LiveChartView? other) => other is not null && Key == other.Key && Version == other.Version && Points.SequenceEqual(other.Points);
    public override int GetHashCode() => HashCode.Combine(Key, Version, Points.Count);
}
