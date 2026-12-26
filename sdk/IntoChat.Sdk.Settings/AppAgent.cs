using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Sdk.Settings;

public enum MemoryScope
{
    None = 0,

    IsolatedBotScope = 1,
}

[GenerateSerializer]
public sealed record AppAgent(
    [property: Id(0)] string Instructions,
    [property: Id(1)] ModelSelection? Model = null,
    [property: Id(2), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    string? Handle = null,
    [property: Id(3), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    string[]? ToolSources = null,
    [property: Id(4), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    MemoryScope MemoryScope = MemoryScope.None)
{
    public bool Equals(AppAgent? other) => other is not null
        && string.Equals(Instructions, other.Instructions, StringComparison.Ordinal)
        && EqualityComparer<ModelSelection?>.Default.Equals(Model, other.Model)
        && string.Equals(Handle, other.Handle, StringComparison.Ordinal)
        && SequenceEqual(ToolSources, other.ToolSources)
        && MemoryScope == other.MemoryScope;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Instructions, StringComparer.Ordinal);
        hash.Add(Model);
        hash.Add(Handle, StringComparer.Ordinal);
        AddSequence(ref hash, ToolSources);
        hash.Add(MemoryScope);
        return hash.ToHashCode();
    }

    private static bool SequenceEqual(string[]? left, string[]? right)
        => (left ?? []).SequenceEqual(right ?? [], StringComparer.Ordinal);

    private static void AddSequence(ref HashCode hash, string[]? items)
    {
        foreach (var item in items ?? [])
        {
            hash.Add(item, StringComparer.Ordinal);
        }
    }
}
