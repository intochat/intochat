using IntoChat.Modules.AI.Agents.Context;

namespace IntoChat.Modules.AI.Agents;

internal static class AgentTurnHelpers
{
    internal static bool IsTrustedInterrupt(ContextEntry entry)
        => entry.EffectiveTags.Contains(ContextTags.Interrupt)
            && entry.Provenance?.Trust is ContextTrust.User or ContextTrust.Platform;
}
