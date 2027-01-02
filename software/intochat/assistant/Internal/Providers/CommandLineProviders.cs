using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Assistant.Contracts;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal static class CommandLineProviders
{
    public static bool AreOn(AssistantOptions? options) => options?.EnableCommandLineProviders ?? true;

    /// <summary>Claude Code and Codex have model cards but no client yet.</summary>
    public static bool HasClient(AiProvider provider) => provider == AiProvider.Antigravity;

    public static bool IsShown(ModelCard card, AssistantOptions? options)
        => ProviderTable.Get(card.Provider)?.Section != ModelSection.Agent
        || (HasClient(card.Provider) && AreOn(options));
}
