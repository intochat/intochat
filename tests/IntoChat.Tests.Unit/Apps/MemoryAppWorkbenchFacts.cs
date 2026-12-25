using IntoChat.Apps.WorkspaceApps;
using IntoChat.UI;
using Xunit;

namespace IntoChat.Tests.Unit.Apps;

public sealed class MemoryAppWorkbenchFacts
{
    [Fact]
    public void Render_DisplaysFourLayerHealthStrip_SearchField_ScopeSelector_AndLiveMetrics()
    {
        var app = new MemoryApp();
        var state = new MemoryAppState(
            ActiveScope: "workspace",
            Query: "policy",
            Items:
            [
                new MemoryRowItem("mem-1", "rule", "Release Policy", "Always run unit tests in Release.", 0.96),
                new MemoryRowItem("mem-2", "fact", "Graph B", "CSR resonance field tracks 6 active knots.", 0.89),
            ],
            System1Hits: 12,
            PromotedRules: 3,
            GraphBKnots: 6,
            Status: "Loaded live memory.");

        var view = app.PreviewView(state);
        var nodes = Flatten(view.Root).ToList();

        var healthStrip = nodes.OfType<Text>().FirstOrDefault(t => t.Value.Contains("FastCDC", StringComparison.Ordinal));
        Assert.NotNull(healthStrip);
        Assert.Contains("RelateDB", healthStrip.Value, StringComparison.Ordinal);
        Assert.Contains("Qdrant", healthStrip.Value, StringComparison.Ordinal);
        Assert.Contains("Graph B", healthStrip.Value, StringComparison.Ordinal);

        var searchField = nodes.OfType<Field>().Single(f => f.Kind == FieldKind.Search);
        Assert.True(searchField.LiveChange);
        Assert.Equal("policy", searchField.Value);
        Assert.NotNull(searchField.OnSubmit);

        var scopeRow = nodes.OfType<ActionRowNode>().Single(r => r.AutomationName == "Memory scope selector");
        Assert.Equal(["owner", "workspace", "squad"], scopeRow.Actions.OfType<Button>().Select(b => b.Label).ToArray());

        var metrics = nodes.OfType<MetricTileNode>().ToDictionary(m => m.Title, m => m.Value);
        Assert.Equal("2", metrics["Memories Indexed"]);
        Assert.Equal("12", metrics["System-1 Reflex Hits"]);
        Assert.Equal("3", metrics["Promoted Rules"]);
        Assert.Equal("6", metrics["Graph B Knots"]);

        var table = nodes.OfType<DataTable>().Single(t => t.Title == "Indexed Memories");
        Assert.Equal(["Kind", "Subject", "Snippet", "Score"], table.Columns);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("Release Policy", table.Rows[0][1]);
        Assert.Equal("0.96", table.Rows[0][3]);
    }

    [Fact]
    public void Render_ReflectsActiveWorkspaceScopeAndSearchQuery()
    {
        var state = new InMemoryPersistentState<MemoryAppState>
        {
            State = new MemoryAppState(
                ActiveScope: "workspace",
                Query: "graph b",
                Items: [],
                System1Hits: 3,
                PromotedRules: 4,
                GraphBKnots: 12,
                Status: "Filtered workspace memory for 'graph b'."),
        };
        var app = new MemoryApp(state);

        var view = app.Render();
        var searchField = Flatten(view.Root).OfType<Field>().Single(f => f.Kind == FieldKind.Search);
        Assert.Equal("graph b", searchField.Value);
        Assert.Equal("workspace", app.State.ActiveScope);
    }

    private static IEnumerable<Node> Flatten(Node root)
    {
        yield return root;
        switch (root)
        {
            case Column column:
                foreach (var child in column.Children)
                {
                    foreach (var nested in Flatten(child))
                    {
                        yield return nested;
                    }
                }
                break;
            case Row row:
                foreach (var child in row.Children)
                {
                    foreach (var nested in Flatten(child))
                    {
                        yield return nested;
                    }
                }
                break;
            case Grid grid:
                foreach (var child in grid.Children)
                {
                    foreach (var nested in Flatten(child))
                    {
                        yield return nested;
                    }
                }
                break;
            case ActionRowNode actionRow:
                foreach (var button in actionRow.Actions)
                {
                    yield return button;
                }
                break;
        }
    }
}
