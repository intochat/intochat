using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Apps;

public enum MemoryScope
{
    None = 0,

    IsolatedBotScope = 1,
}

public sealed record AppAgent(
    string Instructions,
    ModelSelection? Model = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    string? Handle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    string[]? ToolSources = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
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
