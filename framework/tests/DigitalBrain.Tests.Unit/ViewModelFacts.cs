using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.UI;

namespace DigitalBrain.Tests.Unit;

public sealed class ViewModelFacts
{
    [Fact]
    public void View_round_trips_through_json()
    {
        var view = new View("Files", new Column([
            new Text("Recent"),
            new Collection([new Entry("a", "Report", "today"), new Entry("b", "Notes", null)]),
            new Field("search", "search", FieldKind.Search, "Search"),
            new Toast("Saved"),
        ]));

        var json = JsonSerializer.Serialize(view);
        var back = JsonSerializer.Deserialize<View>(json);

        Assert.NotNull(back);
        Assert.Equal("Files", back.Title);
        var column = Assert.IsType<Column>(back.Root);
        Assert.Equal(4, column.Children.Count);
        var collection = Assert.IsType<Collection>(column.Children[1]);
        Assert.Equal(new Entry("a", "Report", "today"), collection.Entries[0]);
        Assert.Equal(new Field("search", "search", FieldKind.Search, "Search"), column.Children[2]);
        Assert.Contains("\"kind\":\"column\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Records_round_trip_through_json()
    {
        var entry = new Entry("a", "Report", "today") { Trailing = "2 KB" };
        var entryJson = JsonSerializer.Serialize(entry, RuntimeProtocol.Json);
        Assert.Equal(entry, JsonSerializer.Deserialize<Entry>(entryJson, RuntimeProtocol.Json));
        Assert.NotEqual(entry, entry with { Trailing = "3 KB" });

        var toast = new Toast("Saved");
        var toastJson = JsonSerializer.Serialize<Node>(toast, RuntimeProtocol.Json);
        Assert.Contains("\"kind\":\"toast\"", toastJson, StringComparison.Ordinal);
        Assert.Equal(toast, JsonSerializer.Deserialize<Node>(toastJson, RuntimeProtocol.Json));
        Assert.NotEqual<Node>(toast, new Toast("Failed"));
    }
}
