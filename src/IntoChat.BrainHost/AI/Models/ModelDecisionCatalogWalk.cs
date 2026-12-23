using IntoChat.Host.Configuration;
using IntoChat.Modules.Devices;
using Microsoft.Extensions.Logging;
using static IntoChat.Modules.AI.Models.ModelPolicyTables;

namespace IntoChat.Modules.AI.Models;

internal static partial class ModelDecisionPolicy
{
    private static ModelDecision DecideFromCatalog(
        ModelRole role, string? topology, LocalRuntimeSnapshot local,
        ProviderReadiness readiness, string? reasoning, int? maxTokens, bool requiresTools)
    {
        if (readiness.HasHostChatClient && !readiness.AnyCloudConfigured)
        {
            var hostClient = new ResolvedModel(AiProvider.Host, "default", null, null, string.Empty, Abilities.Text | Abilities.Tools, NormalizeReasoning(reasoning), maxTokens);
            return new ModelDecision(hostClient with { Revision = ComputeRevision(hostClient) });
        }

        var cardsById = new Dictionary<string, ModelCard>(local.Cards.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var card in local.Cards) { cardsById.TryAdd(card.Id.Value, card); }
        var needed = RoleNeeds.Of(role) | (requiresTools ? Abilities.Tools : Abilities.None);

        if (TryResolveCatalogFallback(role, topology, local, readiness, reasoning, maxTokens, requiresTools, cardsById, needed) is { } hit)
        {
            return hit;
        }

        var host = new ResolvedModel(AiProvider.Host, "default", null, null, string.Empty, Abilities.Text | Abilities.Tools, NormalizeReasoning(reasoning), maxTokens);
        return new ModelDecision(host with { Revision = ComputeRevision(host) });
    }

    private static ModelDecision? TryResolveCatalogFallback(
        ModelRole role, string? topology, LocalRuntimeSnapshot local,
        ProviderReadiness readiness, string? reasoning, int? maxTokens, bool requiresTools,
        Dictionary<string, ModelCard> cardsById, Abilities needed)
    {
        foreach (var defaultId in RoleMaps.Candidates(RoleMaps.Defaults, topology, role))
        {
            if (cardsById.TryGetValue(defaultId.Value, out var defaultCard) && (defaultCard.Can & needed) == needed && CheckCardAvailability(defaultCard, local, readiness).Ready)
            {
                return ModelDecisionResolution.ResolveCard(defaultCard, local, readiness, reasoning, maxTokens, requiresTools);
            }
        }

        var isCloudOnly = string.Equals(
            IntoChatOSNames.CanonicalTopology(topology),
            IntoChatOSNames.TopologyCloud,
            StringComparison.Ordinal);

        foreach (var card in local.Cards
            .Where(c => (!isCloudOnly || c.Where == Where.Cloud)
                && (role == ModelRole.Embed || (c.Can & Abilities.Embed) == 0))
            .OrderBy(c => FallbackRank(c, isCloudOnly))
            .ThenBy(static c => c.Id.Value, StringComparer.OrdinalIgnoreCase))
        {
            if ((card.Can & needed) == needed && CheckCardAvailability(card, local, readiness).Ready)
            {
                return ModelDecisionResolution.ResolveCard(card, local, readiness, reasoning, maxTokens, requiresTools);
            }
        }

        return null;
    }

    private static int FallbackRank(ModelCard card, bool isCloudOnly)
    {
        if (!isCloudOnly && card.Where == Where.Device)
        {
            return card.Provider switch
            {
                AiProvider.Ollama => 0,
                AiProvider.LlamaCpp => 1,
                AiProvider.FoundryLocal => 2,
                AiProvider.OpenAICompatible => 3,
                _ => 4,
            };
        }

        return card.Provider switch
        {
            AiProvider.OpenAI or AiProvider.Anthropic or AiProvider.Google or AiProvider.XAI or AiProvider.OpenRouter or AiProvider.AzureFoundry => 10,
            AiProvider.Antigravity or AiProvider.ClaudeCli or AiProvider.CodexCli => 20,
            _ => 30,
        };
    }

    private static ModelDecision? TryResolveCloudChoice(
        IReadOnlyDictionary<ModelRole, ModelId> map, ModelRole role,
        LocalRuntimeSnapshot local, ProviderReadiness readiness, string? reasoning, int? maxTokens, bool requiresTools)
    {
        if (map.TryGetValue(role, out var modelId) && !string.IsNullOrWhiteSpace(modelId.Value)
            && !DeviceModelRef.TryParse(modelId, out _)
            && ModelDecisionResolution.CanResolveExplicitCloud(modelId.Value, local, readiness))
        {
            return ModelDecisionResolution.ResolveExplicit(modelId.Value, local, readiness, reasoning, maxTokens, requiresTools, nameof(role));
        }

        return null;
    }

    private static List<ModelCard> GatherFrontierCandidates(ModelRole role, LocalRuntimeSnapshot local)
    {
        var candidates = new List<ModelCard>(local.Cards.Length + 2);
        if (KnownModels.Defaults.Cloud.TryGetValue(role, out var stock) && KnownModels.Find(stock.Value) is { } stockCard)
        {
            candidates.Add(stockCard);
        }

        candidates.AddRange(local.Cards);
        return candidates;
    }

    private static ResolvedModel? TryResolveFrontierCard(
        ModelCard card, LocalRuntimeSnapshot local, ProviderReadiness readiness,
        string? reasoning, int? maxTokens, bool requiresTools, ILogger log)
    {
        try
        {
            var decision = ModelDecisionResolution.ResolveCard(card, local, readiness, reasoning, maxTokens, requiresTools);
            return decision.Model is { } resolved && LocalRuntimeInventory.IsCloudChatProvider(resolved.Provider) ? resolved : null;
        }
        catch (ArgumentException error)
        {
            LogFrontierCandidateFailed(log, error, card.Id.Value);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: resolving frontier candidate '{ModelId}'")]
    private static partial void LogFrontierCandidateFailed(ILogger logger, Exception error, string modelId);
}
