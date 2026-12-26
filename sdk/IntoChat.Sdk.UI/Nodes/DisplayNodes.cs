using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Nodes;

public sealed record ErrorLineNode(string What, string? Detail = null, Button? Action = null) : Node;

public sealed record EmptyStateNode(string Title, string? Body = null, IReadOnlyList<Button>? Suggestions = null) : Node
{
    public bool Equals(EmptyStateNode? other)
        => other is not null && Title == other.Title && Body == other.Body && SequenceHash.Equal(Suggestions, other.Suggestions);

    public override int GetHashCode() => HashCode.Combine(Title, Body, Suggestions?.Count ?? 0);
}

public sealed record MetricTileNode(
    string Id,
    string AppId,
    string Title,
    string Value,
    string? Delta = null,
    string DeltaTone = "neutral",
    string? StatusLabel = null,
    string StatusTone = "neutral",
    IReadOnlyList<double>? Sparkline = null,
    double? Threshold = null,
    IReadOnlyList<Button>? Actions = null) : Node
{
    public bool Equals(MetricTileNode? other) =>
        other is not null
        && Id == other.Id
        && AppId == other.AppId
        && Title == other.Title
        && Value == other.Value
        && Delta == other.Delta
        && DeltaTone == other.DeltaTone
        && StatusLabel == other.StatusLabel
        && StatusTone == other.StatusTone
        && SequenceHash.Equal(Sparkline, other.Sparkline)
        && Nullable.Equals(Threshold, other.Threshold)
        && SequenceHash.Equal(Actions, other.Actions);

    public override int GetHashCode() => HashCode.Combine(Id, AppId, Title, Value);
}

public sealed record AppTileNode(
    [Showcase("""{"kind":"appTile","key":"dock-ino","appId":"ino","title":"Ino","icon":"sparkles","category":"System","launch":0,"dock":0,"appKind":"compiled","command":{"target":".","signal":"desktop.open"},"automationName":"Ino"}""")]
    [Showcase("""{"kind":"appTile","key":"catalog-photocraft","appId":"photocraft","title":"PhotoCraft","icon":"image","category":"Creative","launch":1,"appKind":"compiled","description":"Raster photo studio","command":{"target":".","signal":"desktop.open"},"automationName":"PhotoCraft"}""")]
    string Key,
    string AppId,
    string Title,
    string? Icon = null,
    string? Category = null,
    AppLaunch Launch = AppLaunch.Windowed,
    int? Dock = null,
    string AppKind = "compiled",
    string? Description = null,
    Command? Command = null,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName)
        ? AutomationName
        : !string.IsNullOrWhiteSpace(Title)
            ? Title
            : Key ?? "";
}

public sealed record LottieNode(
    [Showcase("""{"kind":"lottie","asset":"assets/lottie/ino_thinking.json","width":48,"height":48,"loop":true,"autoplay":true,"speed":1.0,"fallbackIcon":"sparkles","automationName":"Thinking animation"}""")]
    string Asset,
    double Width = 48,
    double Height = 48,
    bool Loop = true,
    bool Autoplay = true,
    double Speed = 1.0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FallbackIcon = null,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName) ? AutomationName : Asset ?? string.Empty;
}

public sealed record CodeBlockNode(
    [Showcase("""{"kind":"codeBlock","code":"Feature: Skill routing\n  Scenario: Route question\n    Given an active session\n    When the person asks a question\n    Then the assistant responds","language":"gherkin","title":"skill.feature","showLineNumbers":true,"allowCopy":true,"maxHeight":360,"automationName":"skill.feature"}""")]
    string Code,
    string Language = "text",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title = null,
    bool ShowLineNumbers = true,
    bool AllowCopy = true,
    double MaxHeight = 360,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName)
        ? AutomationName
        : !string.IsNullOrWhiteSpace(Title)
            ? Title!
            : !string.IsNullOrWhiteSpace(Language) ? Language : "code";
}
