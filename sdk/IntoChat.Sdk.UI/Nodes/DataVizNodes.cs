using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Nodes;

public sealed record DataTable(
    string Title,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? Select = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Key = null) : Node
{
    public bool Equals(DataTable? other) =>
        other is not null
        && Title == other.Title
        && Key == other.Key
        && Equals(Select, other.Select)
        && Columns.SequenceEqual(other.Columns)
        && Rows.Count == other.Rows.Count
        && Rows.Zip(other.Rows).All(pair => pair.First.SequenceEqual(pair.Second));

    public override int GetHashCode() => HashCode.Combine(Title, Columns.Count, Rows.Count);
}

public sealed record NeuronRef(
    [property: JsonPropertyName("refKind")] string Kind,
    string NeuronUri,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Props = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NeuronType = null) : Node
{
    public const string ChildKind = "child";
}
