using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.AI.Agents;

// Shared validation, defensive array normalization, and structural equality rules for AgentDefinition
// for ConversationNeuron and the legacy import.
internal static class AgentDefinitionRules
{
    public static void Validate(AgentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.MaxModelCalls is < 1 or > 512 || definition.Timeout <= TimeSpan.Zero || definition.Timeout > TimeSpan.FromMinutes(60)
            || definition.MaxHistoryMessages is < 2 or > 4096
            || definition.CompactionThreshold is < 2 or > 4096
            || definition.CompactionRecentWindow is < 1 or > 4096)
        {
            throw new ArgumentException("Invalid agent execution limits.", nameof(definition));
        }

        if (definition.Instructions.Length > 32_000 || definition.Contracts.Length > 128 || definition.Contracts.Any(string.IsNullOrWhiteSpace)
            || definition.Contracts.Distinct(StringComparer.Ordinal).Count() != definition.Contracts.Length
            || definition.Contexts.Length > 32 || definition.Contexts.Any(key => string.IsNullOrWhiteSpace(key) || key.Length > 512)
            || (definition.OperationApps is { } operationApps
                && (operationApps.Length > 64
                    || operationApps.Any(app => string.IsNullOrWhiteSpace(app) || app.Length > 128)
                    || operationApps.Distinct(StringComparer.OrdinalIgnoreCase).Count() != operationApps.Length))
            || (definition.ToolSources is { } toolSources
                && (toolSources.Length > 64
                    || toolSources.Any(key => string.IsNullOrWhiteSpace(key) || key.Length > 512)
                    || toolSources.Distinct(StringComparer.Ordinal).Count() != toolSources.Length))
            || (definition.PreferredContracts is { } preferred
                && (preferred.Length > 32
                    || preferred.Any(string.IsNullOrWhiteSpace)
                    || preferred.Any(contract => !definition.Contracts.Contains(contract, StringComparer.Ordinal))))
            || (definition.MemoryScopeKey is not null
                && !IntoChat.OS.Modules.AI.Memory.MemoryScopes.IsAgentAssignable(definition.MemoryScopeKey)))
        {
            throw new ArgumentException("Instructions, contracts, preferred contracts, operation apps, tool sources, memory scope or contexts are invalid.", nameof(definition));
        }
        if (definition.Responder is { } responder && !ActingApp.IsEdgeApp(responder.Trim()))
        {
            throw new ArgumentException($"Responder '{responder}' must be a valid acting-app identity.", nameof(definition));
        }
    }

    public static AgentDefinition Normalize(AgentDefinition definition) => definition with
    {
        Contracts = [.. definition.Contracts],
        Capabilities = [.. definition.Capabilities],
        RoutingExamples = [.. definition.RoutingExamples],
        Contexts = [.. definition.Contexts],
        OperationApps = definition.OperationApps is null ? null : [.. definition.OperationApps],
        ToolSources = definition.ToolSources is null ? null : [.. definition.ToolSources],
        PreferredContracts = definition.PreferredContracts is null ? null : [.. definition.PreferredContracts],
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
            && a.Contracts.SequenceEqual(b.Contracts, StringComparer.Ordinal)
            && a.Capabilities.SequenceEqual(b.Capabilities, StringComparer.Ordinal)
            && a.RoutingExamples.SequenceEqual(b.RoutingExamples, StringComparer.Ordinal)
            && a.Contexts.SequenceEqual(b.Contexts, StringComparer.Ordinal)
            && SameOptionalSequence(a.OperationApps, b.OperationApps)
            && SameOptionalSequence(a.ToolSources, b.ToolSources)
            && SameOptionalSequence(a.PreferredContracts, b.PreferredContracts)
            && string.Equals(a.MemoryScopeKey, b.MemoryScopeKey, StringComparison.Ordinal);

    private static bool SameOptionalSequence(string[]? left, string[]? right)
        => (left, right) switch
        {
            (null, null) => true,
            (null, _) or (_, null) => false,
            _ => left.SequenceEqual(right, StringComparer.Ordinal),
        };
}
