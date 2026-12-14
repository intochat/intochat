using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Memory isolation scope for a custom specialist bot (<see cref="AppAgent"/>).
/// </summary>
public enum MemoryScope
{
    /// <summary>No durable memory recall or persistence.</summary>
    None = 0,

    /// <summary>
    /// Durable memory strictly confined to <c>memory/bots/{appId}</c> with cross-bot and host-secret isolation.
    /// </summary>
    IsolatedBotScope = 1,
}

/// <summary>
/// Pure-data agent declaration on an <see cref="AppManifest"/> (Rung 1 agent app / custom specialist bot).
/// </summary>
public sealed record AppAgent(
    string Instructions,
    ModelSelection? Model = null,
    string[]? Starters = null,
    string[]? Tools = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    string? Handle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    string[]? AllowedContracts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    string[]? ToolSources = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    MemoryScope MemoryScope = MemoryScope.None)
{
    public bool Equals(AppAgent? other) => other is not null
        && string.Equals(Instructions, other.Instructions, StringComparison.Ordinal)
        && EqualityComparer<ModelSelection?>.Default.Equals(Model, other.Model)
        && SequenceEqual(Starters, other.Starters)
        && SequenceEqual(Tools, other.Tools)
        && string.Equals(Handle, other.Handle, StringComparison.Ordinal)
        && SequenceEqual(AllowedContracts, other.AllowedContracts)
        && SequenceEqual(ToolSources, other.ToolSources)
        && MemoryScope == other.MemoryScope;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Instructions, StringComparer.Ordinal);
        hash.Add(Model);
        AddSequence(ref hash, Starters);
        AddSequence(ref hash, Tools);
        hash.Add(Handle, StringComparer.Ordinal);
        AddSequence(ref hash, AllowedContracts);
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
