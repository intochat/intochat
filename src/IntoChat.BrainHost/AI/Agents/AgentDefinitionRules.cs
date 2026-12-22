using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.Identity.Contracts.Accounts;
using MemoryScope = IntoChat.Modules.AI.Memory.MemoryScope;

namespace IntoChat.Modules.AI.Agents;

internal static class AgentDefinitionRules
{
    public static void Validate(AgentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.MaxModelCalls is < 1 or > 512
            || definition.Timeout <= TimeSpan.Zero
            || definition.Timeout > TimeSpan.FromMinutes(60)
            || definition.MaxHistoryMessages is < 2 or > 4096
            || definition.CompactionThreshold is < 2 or > 4096
            || definition.CompactionRecentWindow is < 1 or > 4096)
        {
            throw new ArgumentException("Invalid agent execution limits.", nameof(definition));
        }

        if (definition.Instructions.Length > 32_000
            || definition.Contexts.Length > 32
            || definition.Contexts.Any(key => string.IsNullOrWhiteSpace(key) || key.Length > 512)
            || !AreToolSourcesValid(definition.ToolSources)
            || !IsMemoryScopeValid(definition.MemoryScopeKey))
        {
            throw new ArgumentException("Instructions, tool sources, memory scope or contexts are invalid.", nameof(definition));
        }

        if (definition.Responder is { } responder && !ActingApp.IsEdgeApp(responder.Trim()))
        {
            throw new ArgumentException($"Responder '{responder}' must be a valid acting-app identity.", nameof(definition));
        }
    }

    public static AgentDefinition Normalize(AgentDefinition definition) => definition with
    {
        Contexts = [.. definition.Contexts],
        ToolSources = definition.ToolSources is null ? null : [.. definition.ToolSources],
        MemoryScopeKey = definition.MemoryScopeKey?.Trim(),
        Handle = string.IsNullOrWhiteSpace(definition.Handle) ? null : definition.Handle.Trim(),
        Responder = string.IsNullOrWhiteSpace(definition.Responder) ? null : definition.Responder.Trim(),
    };

    public static bool AreEqual(AgentDefinition a, AgentDefinition b)
        => string.Equals(a.DisplayName, b.DisplayName, StringComparison.Ordinal)
            && string.Equals(a.Description, b.Description, StringComparison.Ordinal)
            && string.Equals(a.Instructions, b.Instructions, StringComparison.Ordinal)
            && string.Equals(a.Handle, b.Handle, StringComparison.Ordinal)
            && string.Equals(a.Responder, b.Responder, StringComparison.Ordinal)
            && Equals(a.Model, b.Model)
            && Equals(a.Options, b.Options)
            && a.MaxModelCalls == b.MaxModelCalls
            && a.Timeout == b.Timeout
            && a.MaxHistoryMessages == b.MaxHistoryMessages
            && a.CompactionThreshold == b.CompactionThreshold
            && a.CompactionRecentWindow == b.CompactionRecentWindow
            && a.UseModelSummarizer == b.UseModelSummarizer
            && a.IncludeComponentOperations == b.IncludeComponentOperations
            && a.Contexts.SequenceEqual(b.Contexts, StringComparer.Ordinal)
            && SameOptionalSequence(a.ToolSources, b.ToolSources)
            && string.Equals(a.MemoryScopeKey, b.MemoryScopeKey, StringComparison.Ordinal);

    private static bool AreToolSourcesValid(string[]? toolSources)
        => toolSources is null
            || (toolSources.Length <= 64
                && !toolSources.Any(key => string.IsNullOrWhiteSpace(key) || key.Length > 512)
                && toolSources.Distinct(StringComparer.Ordinal).Count() == toolSources.Length);

    private static bool IsMemoryScopeValid(string? memoryScopeKey)
        => memoryScopeKey is null
            || (MemoryScope.TryParseKey(memoryScopeKey, out var scope) && scope.IsAgentAssignable);

    private static bool SameOptionalSequence(string[]? left, string[]? right) => (left, right) switch
    {
        (null, null) => true,
        (null, _) or (_, null) => false,
        _ => left.SequenceEqual(right, StringComparer.Ordinal),
    };
}
