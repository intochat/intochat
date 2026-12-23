using System.Text.Json.Serialization;

namespace IntoChat.UI;

[JsonConverter(typeof(JsonStringEnumConverter<TextRole>))]
public enum TextRole
{
    Body = 0,
    Headline = 1,
    Caption = 2,
    Monospace = 3,
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(StackNode), "stack")]
[JsonDerivedType(typeof(TextNode), "text")]
[JsonDerivedType(typeof(ButtonNode), "button")]
[JsonDerivedType(typeof(InputNode), "input")]
[JsonDerivedType(typeof(SurfaceSlotNode), "slot")]
public abstract record UiNode(string? Key = null);

public sealed record StackNode(
    bool Vertical,
    IReadOnlyList<UiNode> Children,
    double Gap = 12,
    string? Key = null) : UiNode(Key);

public sealed record TextNode(
    string Text,
    TextRole Role = TextRole.Body,
    string? Key = null) : UiNode(Key);

public sealed record ButtonNode(
    string Label,
    string SignalAlias,
    bool Enabled = true,
    string? Key = null) : UiNode(Key);

public sealed record InputNode(
    string Label,
    string Value,
    string OnChangeSignal,
    string? Key = null) : UiNode(Key);

public sealed record SurfaceSlotNode(
    string SurfaceType,
    NeuronId Target,
    string? Key = null) : UiNode(Key);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UiNode))]
[JsonSerializable(typeof(StackNode))]
[JsonSerializable(typeof(TextNode))]
[JsonSerializable(typeof(ButtonNode))]
[JsonSerializable(typeof(InputNode))]
[JsonSerializable(typeof(SurfaceSlotNode))]
public partial class IntoChatUiJsonContext : JsonSerializerContext;
