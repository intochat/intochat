using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Models;

namespace IntoChat.Sdk.UI.Nodes;

public sealed record EmptyState(string Title, string? Body = null, IReadOnlyList<Button>? Suggestions = null) : Node
{
    public bool Equals(EmptyState? other) =>
        other is not null
        && Title == other.Title
        && Body == other.Body
        && SequenceHash.Equal(Suggestions, other.Suggestions);

    public override int GetHashCode() => HashCode.Combine(Title, Body, Suggestions?.Count ?? 0);
}

public sealed record CodeBlock(
    string Code,
    string Language = "text",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title = null,
    bool ShowLineNumbers = true,
    bool AllowCopy = true,
    double MaxHeight = 360) : Node;
