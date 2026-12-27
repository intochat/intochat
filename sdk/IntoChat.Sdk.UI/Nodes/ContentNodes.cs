using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Kit;

namespace IntoChat.Sdk.UI.Nodes;

public sealed record Heading(string Value, int Level = 2, string? Subtitle = null) : Node;

public sealed record Text(string Value) : Node
{
    public string Tone { get; init; } = "neutral";
    public bool Tabular { get; init; }
    public bool Mono { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Size { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Role { get; init; }
}

public sealed record Badge(string Label, string Tone = "neutral", string? Icon = null) : Node;

public sealed record StatusPill(
    [property: JsonPropertyName("statusKind")] StatusKind Kind,
    string Label,
    string? Icon = null) : Node;

public sealed record Markdown(string Value) : Node;
