using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

[ViewNode("collection")]
public sealed record Collection(IReadOnlyList<Entry> Entries) : Node
{
    public bool Equals(Collection? other) => other is not null && Entries.SequenceEqual(other.Entries);
    public override int GetHashCode() => Entries.Count;
}

public sealed record Entry(string Id, string Title, string? Subtitle)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Trailing { get; init; }
}

[ViewNode("heading")]
public sealed record Heading(string Value, int Level = 2, string? Subtitle = null) : Node;

[ViewNode("text")]
public sealed record Text(string Value) : Node
{
    public string Tone { get; init; } = "neutral";
    public bool Tabular { get; init; }
    public bool Mono { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Size { get; init; }
}

[ViewNode("badge")]
[DesignComponent(
    "Display/Tag",
    flutterSymbol: "UiBadge",
    csharpSnippet: """new Badge("{Label}", "{Tone}")""",
    flutterTemplate: """UiBadge(label: "{Label}", tone: UiBadgeTone.{Tone})""",
    CatalogKind = "badge")]
public sealed record Badge(string Label, string Tone = "neutral", string? Icon = null) : Node
{
    [Showcase("""{"kind":"badge","label":"Connected","tone":"done","word":true}""")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Word { get; init; }
}

[ViewNode("tagPill")]
public sealed record TagPill(string Label, string Tone = "neutral", string? Icon = null) : Node;

[ViewNode("keyCap")]
public sealed record KeyCap(
    [Showcase("""{"kind":"keyCap","keys":"⌘K"}""")]
    [Showcase("""{"kind":"keyCap","keys":"Esc","flat":true}""")]
    string Keys,
    bool Flat = false) : Node;

[ViewNode("progress")]
public sealed record Progress(
    [Showcase("""{"kind":"progress","label":"Uploading","value":0.42,"detail":"42 of 100 files"}""")]
    [Showcase("""{"kind":"progress","label":"Connecting","value":0,"isIndeterminate":true,"ring":true}""")]
    [Showcase("""{"kind":"progress","label":"Sync failed","value":0.7,"showError":true,"detail":"Stopped at 70%"}""")]
    string Label,
    double Value,
    string? Detail = null,
    bool IsIndeterminate = false,
    bool ShowError = false,
    bool Ring = false) : Node;

[ViewNode("infoBar")]
public sealed record InfoBar(
    [Showcase("""{"kind":"infoBar","key":"sync-paused","title":"Sync paused","message":"Reconnect storage to resume.","tone":"warning","close":{"target":".","signal":"Dismissed"},"automationName":"Sync paused"}""")]
    [Showcase("""{"kind":"infoBar","key":"saved","title":"Saved","message":"Your changes are stored.","tone":"success","automationName":"Saved"}""")]
    string Title,
    string Message,
    string Tone = "neutral",
    Button? Action = null,
    Command? Close = null,
    string Key = "",
    string AutomationName = "") : Node
{
    public string Key { get; init; } = Close is null || !string.IsNullOrWhiteSpace(Key)
        ? Key
        : throw new ArgumentException("An info bar with a Close command needs a Key.", nameof(Key));

    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;
}

[ViewNode("markdown")]
public sealed record Markdown(
    [Showcase(@"""## Release notes\n\n- **Faster** sync\n- A new `Card` footer\n\nSee [the docs](https://example.com).""")]
    string Value) : Node;

[ViewNode("image")]
public sealed record Image(
    [Showcase("""{"kind":"image","url":"data:image/svg+xml;base64,PHN2ZyB4bWxucz0naHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmcnIHZpZXdCb3g9JzAgMCAxNjAgOTAnPjxyZWN0IHdpZHRoPScxNjAnIGhlaWdodD0nOTAnIGZpbGw9JyM0ZjQ2ZTUnLz48Y2lyY2xlIGN4PSc4MCcgY3k9JzQ1JyByPScyNCcgZmlsbD0nI2ZmZicvPjwvc3ZnPg==","caption":"Design preview","height":180,"fit":"Contain"}""")]
    string Url,
    string Caption = "",
    double Height = 320,
    ImageFit Fit = ImageFit.Contain) : Node;

[JsonConverter(typeof(JsonStringEnumConverter<ImageFit>))]
public enum ImageFit
{
    Contain,
    Cover,
}

[ViewNode("jsonTree")]
public sealed record JsonTree(
    [Showcase("""{"kind":"jsonTree","title":"Account state","json":"{\"balance\":42,\"owner\":{\"name\":\"Ada\",\"tags\":[\"admin\",\"ops\"]},\"closed\":false}"}""")]
    string Title,
    string Json) : Node;

[ViewNode("toast")]
[DesignComponent(
    "Feedback/Toast",
    flutterSymbol: "UiMixToastBody",
    csharpSnippet: """new Toast(message)""",
    flutterTemplate: """UiMixToastBody(message: message)""",
    CatalogKind = "toast")]
public sealed record Toast(string Message) : Node;

[ViewNode("card")]
public sealed record Card(
    [Showcase("""{"kind":"card","title":"Weekly report","body":"Five tasks closed, two open.","children":[{"kind":"progress","label":"Done","value":0.7}]}""")]
    [Showcase("""{"kind":"card","title":"Deploy","body":"Ready to ship.","children":[],"header":{"kind":"badge","label":"Staging","tone":"accent"},"footer":{"kind":"button","key":"ship","label":"Ship","command":{"target":".","signal":"Shipped"},"tone":"accent","automationName":"Ship"}}""")]
    string Title,
    string Body,
    IReadOnlyList<Node> Children,
    Node? Header = null,
    Node? Footer = null) : Node
{
    private readonly UiStyle? _style;

    [JsonIgnore]
    public UiStyle? Style
    {
        get => _style;
        init => _style = value;
    }

    [JsonPropertyName("style")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? StyleWire
    {
        get => _style?.ToWireJsonElement();
        init => _style = value is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined }
            ? UiStyle.FromWireJsonElement(value)
            : null;
    }

    public bool Equals(Card? other) => other is not null && Title == other.Title && Body == other.Body && Children.SequenceEqual(other.Children)
        && Equals(Header, other.Header) && Equals(Footer, other.Footer) && Equals(_style, other._style);

    public override int GetHashCode() => HashCode.Combine(Title, Body, Children.Count, Header, Footer, _style);
}

public enum BadgeTone
{
    Neutral = 0,
    Accent = 1,
    Done = 2,
    Working = 3,
    Error = 4,
}

[ViewNode("statCard")]
public sealed record StatCardNode(
    string Key,
    string Label,
    string Value,
    string? Delta = null,
    BadgeTone Tone = BadgeTone.Neutral,
    string? Icon = null,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName) ? AutomationName : !string.IsNullOrWhiteSpace(Label) ? Label : Key ?? "";
}
