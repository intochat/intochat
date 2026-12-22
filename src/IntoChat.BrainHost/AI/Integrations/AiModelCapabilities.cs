using IntoChat.Capabilities.Connections.Integrations;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.AI;

internal sealed class AiModelCapabilities(IModuleIntegrations<IntoChat.BrainHost.BrainHostModule> integrations, IOptionsMonitor<AIOptions> options) : ICapabilitySource
{
    public const string LlmKind = "llm";

    public async Task<IntegrationCapability[]> Derive(CancellationToken ct)
    {
        var configuration = options.CurrentValue;
        var capabilities = new List<IntegrationCapability>();
        var textCards = KnownModels.All
            .Where(static card => card.Can.HasFlag(Abilities.Text)
                && (card.Provider == AiProvider.Ollama || AiIntegrations.KeyedProviders.Contains(card.Provider)))
            .ToArray();

        foreach (var provider in textCards.Select(static card => card.Provider).Distinct())
        {
            var integrationId = provider == AiProvider.Ollama ? "ollama" : AiIntegrations.IdOf(provider);
            if (provider != AiProvider.Ollama)
            {
                var snapshot = await integrations.Get(integrationId).ReadAsync(ct).ConfigureAwait(false);
                if (snapshot.Status != IntegrationStatus.Ready) { continue; }
            }
            else if (string.IsNullOrEmpty(configuration.Ollama.Endpoint)) { continue; }

            capabilities.AddRange(textCards
                .Where(card => card.Provider == provider)
                .Where(card => provider != AiProvider.Ollama || HasOllamaModel(configuration.Ollama, card))
                .Select(card => new IntegrationCapability(integrationId, LlmKind, card.Id.Value, card.Name)));
        }

        return [.. capabilities];
    }

    private static bool HasOllamaModel(OllamaOptions ollama, ModelCard card)
        => ollama.Models.ContainsKey(card.Id.Value)
            || ollama.Models.Keys.Any(key => KnownModels.Find(key)?.Id == card.Id);
}
