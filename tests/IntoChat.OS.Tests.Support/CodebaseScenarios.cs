using System.Text.Json;
using DigitalBrain.Testing.Scenarios;

namespace IntoChat.OS.Tests.Support;

/// <summary>
/// Code-first UiScenario definitions for the self-hosting codebase screen (`app.codebase`). The same steps run on the kernel
/// (KernelDriver/CodebaseSessionScenarioFacts) and are serialisable through <see cref="ScenarioJson"/> for the Flutter driver.
/// </summary>
public static class CodebaseScenarios
{
    public const string AppId = "codebase";

    public static UiScenario OpenSelectAndSearch(string repository) => new(
        "codebase-open-select-search",
        AppId,
        [
            new Act(".", CodebaseAliases.Open, Args(new { repository })),
            new Expect(".", "Codebase"),
            new Expect(".", Path.GetFileName(repository.TrimEnd('/', '\\'))),
            new Act("tree", "control.select", Args(new { id = "file:src/A.cs" })),
            new Expect(".", "Selected file"),
            new Expect(".", "src/A.cs"),
            new Act("search", "control.search", Args(new { value = "A" })),
            new Expect(".", "codebase.search"),
        ]);

    public static UiScenario TaskPanelProjection() => new(
        "codebase-task-panel",
        AppId,
        [
            new Act(".", CodebaseAliases.Refresh, Args(new { })),
            new Expect(".", "Tasks"),
            new Expect(".", "IWork tasks"),
        ]);

    public static IReadOnlyList<UiScenario> All(string repository) =>
    [
        OpenSelectAndSearch(repository),
        TaskPanelProjection(),
    ];

    private static JsonElement Args(object value) => JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web);
}

internal static class CodebaseAliases
{
    public const string Open = "codebase.open";
    public const string Select = "codebase.select";
    public const string Expand = "codebase.expand";
    public const string Search = "codebase.search";
    public const string Refresh = "codebase.refresh";
    public const string Trash = "codebase.trash";
}
