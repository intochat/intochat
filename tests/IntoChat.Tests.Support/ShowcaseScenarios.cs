using System.Text.Json;
using IntoChat.Testing.Scenarios;
using IntoChat.Apps.Gallery;

namespace IntoChat.Tests.Support;

// The UI Gallery scenarios every C# driver runs directly in-memory (zero committed static JSON dumps).
public static class ShowcaseScenarios
{
    public static IReadOnlyList<UiScenario> All { get; } = [.. GalleryPages.All.Select(For)];

    // Meaningful interactive scenarios (chat retry, live-chart append, and active control slots) without "has no [Showcase] example yet" data-node placeholders.
    public static IReadOnlyList<UiScenario> Interactive { get; } =
    [
        .. GalleryPages.All
            .Where(static page => page.Group != GalleryPages.DataNode)
            .Select(For),
    ];

    private static UiScenario For(GalleryPage page) => page.Id switch
    {
        GalleryPages.FailedReply => new(page.Id, GalleryApp.AppName,
        [
            Open(page.Id),
            new Expect(".", page.Title),
            new ExpectShown($"preview:{page.Id}"),
            new Expect(page.Id, "Summarise my week"),
            new Expect(page.Id, "The model did not answer."),
            new Act(".", "gallery.showcaseCommand", Args(new { kind = "chat", originalSignal = "retry", argsJson = "{\"id\":\"f2\"}" })),
            new Expect(".", "retry"),
        ]),
        GalleryPages.LiveChart => new(page.Id, GalleryApp.AppName,
        [
            Open(page.Id),
            new Expect(".", page.Title),
            new ExpectShown($"preview:{page.Id}"),
            new Expect(".", "Live points"),
            new Expect(".", GalleryPages.ChartSeed[^1].Label),
            new Act(".", "gallery.append", null),
            new Expect(".", GalleryPages.Point(1).Label),
        ]),
        // The nav lists every title, so a title alone does not prove the page opened: a control or scenario page is also expected to
        // show its own preview section (only the open page draws it), a data node page a text of its own example that the nav does not show.
        _ when page.Group == GalleryPages.DataNode => new(page.Id, GalleryApp.AppName, [Open(page.Id), new Expect(".", page.Title), new Expect(".", ExampleText(page))]),
        _ => new(page.Id, GalleryApp.AppName, [Open(page.Id), new Expect(".", page.Title), new ExpectShown($"preview:{page.Id}")]),
    };

    // Opening a page is what a user does: dispatch gallery.open on the Gallery screen.
    private static Act Open(string page) => new(".", "gallery.open", Args(new { page }));

    private static string[] Shown => ["value", "text", "title", "label", "body", "content", "subtitle", "placeholder", "caption", "description", "message", "name"];

    // The first text a data node page's own example shows that no nav entry contains, read from the example the page renders.
    private static string ExampleText(GalleryPage page)
    {
        var examples = GalleryPages.Examples(page.Id);
        if (examples.Count == 0) { return $"The {page.Id} node has no [Showcase] example yet."; }
        string[] nav = [.. GalleryPages.All.SelectMany(item => new[] { item.Id, item.Title, item.Group })];
        var texts = examples.SelectMany(node => Strings(JsonSerializer.SerializeToElement(node, JsonSerializerOptions.Web), null)).ToArray();
        return texts.Where(text => text.Name is { } name && Shown.Contains(name, StringComparer.OrdinalIgnoreCase)).Concat(texts)
            .Select(text => Drawn(text.Value))
            .FirstOrDefault(text => text.Length >= 3 && !nav.Any(entry => entry.Contains(text, StringComparison.Ordinal)))
            ?? throw new InvalidOperationException($"The {page.Id} example shows no text of its own.");
    }

    // What a client draws of a text: its first line without markdown marks (a markdown example draws "## Notes" as "Notes").
    private static string Drawn(string text) => text.Split('\n')[0].TrimStart('#', '-', '*', '>', ' ').Trim();

    // A node marked not visible draws none of its texts.
    private static IEnumerable<(string? Name, string Value)> Strings(JsonElement json, string? name) => json.ValueKind switch
    {
        JsonValueKind.Object when json.TryGetProperty("visible", out var visible) && visible.ValueKind == JsonValueKind.False => [],
        JsonValueKind.Object => json.EnumerateObject()
            .Where(property => property.Name is not ("kind" or "key" or "id" or "icon" or "tone" or "command" or "args" or "intent" or "resolve" or "onSubmit" or "automationName"))
            .SelectMany(property => Strings(property.Value, property.Name)),
        JsonValueKind.Array => json.EnumerateArray().SelectMany(item => Strings(item, name)),
        JsonValueKind.String when json.GetString() is { Length: > 0 } value => [(name, value)],
        _ => [],
    };

    private static JsonElement Args(object value) => JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web);
}
