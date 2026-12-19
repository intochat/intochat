using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.Modules.AI.Models.ModelPolicyTables;

namespace IntoChat.OS.Modules.AI.Models;

internal static partial class ModelDecisionPolicy
{
    private static ModelDecision DecideFromDeploymentAndCatalog(
        ModelRole role, ModelSelection turn, AIOptions configuration, string? topology, LocalRuntimeSnapshot local,
        ProviderReadiness readiness, string? reasoning, int? maxTokens, bool requiresTools)
    {
        var cardsById = new Dictionary<string, ModelCard>(local.Cards.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var card in local.Cards) { cardsById.TryAdd(card.Id.Value, card); }
        var needed = RoleNeeds.Of(role) | (requiresTools ? Abilities.Tools : Abilities.None);
        var profileNames = configuration.ModelProfiles.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

        string? firstExplicit = null;
        foreach (var id in RoleMaps.Candidates(configuration.Roles.ToRoleMap(), topology, role))
        {
            firstExplicit ??= id.Value;
            if (TryResolveDeploymentCandidate(id.Value, turn, configuration, local, readiness, reasoning, maxTokens, requiresTools, cardsById, profileNames) is { } d) { return d; }
        }

        if (TryResolveCatalogFallback(role, configuration, topology, local, readiness, reasoning, maxTokens, requiresTools, cardsById, needed) is { } hit)
        {
            return hit;
        }

        if (firstExplicit is not null)
        {
            return ModelDecisionResolution.ResolveExplicit(firstExplicit, turn, configuration, local, readiness, reasoning, maxTokens, requiresTools, nameof(role));
        }

        var host = new ResolvedModel(AiProvider.Host, "default", null, null, string.Empty, Abilities.Text | Abilities.Tools, NormalizeReasoning(reasoning), maxTokens);
        return new ModelDecision(host with { Revision = ComputeRevision(host) });
    }

    private static ModelDecision? TryResolveCatalogFallback(
        ModelRole role, AIOptions configuration, string? topology, LocalRuntimeSnapshot local,
        ProviderReadiness readiness, string? reasoning, int? maxTokens, bool requiresTools,
        Dictionary<string, ModelCard> cardsById, Abilities needed)
    {
        foreach (var defaultId in RoleMaps.Candidates(RoleMaps.DefaultsFor(configuration), topology, role))
        {
            if (cardsById.TryGetValue(defaultId.Value, out var defaultCard) && (defaultCard.Can & needed) == needed && CheckCardAvailability(defaultCard, configuration, local, readiness).Ready)
            {
                return ModelDecisionResolution.ResolveCard(defaultCard, configuration, local, readiness, reasoning, maxTokens, requiresTools);
            }
        }

        foreach (var card in local.Cards)
        {
            if ((card.Can & needed) == needed && CheckCardAvailability(card, configuration, local, readiness).Ready)
            {
                return ModelDecisionResolution.ResolveCard(card, configuration, local, readiness, reasoning, maxTokens, requiresTools);
            }
        }

        return null;
    }

    private static ModelDecision? TryResolveDeploymentCandidate(
        string candidateKey, ModelSelection turn, AIOptions configuration, LocalRuntimeSnapshot local, ProviderReadiness readiness,
        string? reasoning, int? maxTokens, bool requiresTools, Dictionary<string, ModelCard> cardsById, HashSet<string> profileNames)
    {
        if (!StoredModel.TryParse(candidateKey, profileNames, out var kind, out var parsedValue))
        {
            return cardsById.TryGetValue(candidateKey, out var localCandidate) && CheckCardAvailability(localCandidate, configuration, local, readiness).Ready
                ? ModelDecisionResolution.ResolveCard(localCandidate, configuration, local, readiness, reasoning, maxTokens, requiresTools)
                : null;
        }

        return kind switch
        {
            StoredModelKind.DeviceRoute when !requiresTools => ModelDecisionResolution.ResolveExplicit(candidateKey, turn, configuration, local, readiness, reasoning, maxTokens, requiresTools, "role"),
            StoredModelKind.Profile when TryFindProfile(configuration, parsedValue, out var name, out var profile)
                && ModelDecisionResolution.IsProviderReadyForExplicit(ParseProvider(Clean(profile.Provider) ?? throw new ArgumentException($"Model profile '{name}' requires a provider.")), Clean(profile.Endpoint), local, readiness)
                => ModelDecisionResolution.ResolveExplicit(candidateKey, turn, configuration, local, readiness, reasoning, maxTokens, requiresTools, "role"),
            StoredModelKind.Card when cardsById.TryGetValue(parsedValue, out var card) && CheckCardAvailability(card, configuration, local, readiness).Ready
                => ModelDecisionResolution.ResolveCard(card, configuration, local, readiness, reasoning, maxTokens, requiresTools),
            StoredModelKind.OllamaTag when (cardsById.TryGetValue(parsedValue, out var found) ? found : MakeDynamicOllamaCard(parsedValue)) is var tagCard && CheckCardAvailability(tagCard, configuration, local, readiness).Ready
                => ModelDecisionResolution.ResolveCard(tagCard, configuration, local, readiness, reasoning, maxTokens, requiresTools),
            _ => null,
        };
    }

    private static ModelDecision? TryResolveCloudChoice(
        IReadOnlyDictionary<ModelRole, ModelId> map, ModelRole role, ModelSelection fallbackTurn, HashSet<string> profileNames,
        AIOptions configuration, LocalRuntimeSnapshot local, ProviderReadiness readiness, string? reasoning, int? maxTokens, bool requiresTools)
    {
        if (map.TryGetValue(role, out var modelId) && !string.IsNullOrWhiteSpace(modelId.Value)
            && !DeviceModelRef.TryParse(modelId, out _)
            && ModelDecisionResolution.CanResolveExplicitCloud(modelId.Value, profileNames, configuration, local, readiness))
        {
            return ModelDecisionResolution.ResolveExplicit(modelId.Value, fallbackTurn, configuration, local, readiness, reasoning, maxTokens, requiresTools, nameof(role));
        }

        return null;
    }

    private static List<ModelCard> GatherFrontierCandidates(ModelRole role, AIOptions configuration, LocalRuntimeSnapshot local)
    {
        var candidates = new List<ModelCard>(local.Cards.Length + 2);
        if (configuration.Roles.ToRoleMap().Cloud.TryGetValue(role, out var configured) && KnownModels.Find(configured.Value) is { } configuredCard)
        {
            candidates.Add(configuredCard);
        }
        if (KnownModels.Defaults.Cloud.TryGetValue(role, out var stock) && KnownModels.Find(stock.Value) is { } stockCard)
        {
            candidates.Add(stockCard);
        }

        candidates.AddRange(local.Cards);
        return candidates;
    }

    private static ResolvedModel? TryResolveFrontierCard(
        ModelCard card, AIOptions configuration, LocalRuntimeSnapshot local, ProviderReadiness readiness,
        string? reasoning, int? maxTokens, bool requiresTools, ILogger log)
    {
        try
        {
            var decision = ModelDecisionResolution.ResolveCard(card, configuration, local, readiness, reasoning, maxTokens, requiresTools);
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
