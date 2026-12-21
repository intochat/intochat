using System.Collections.Immutable;
using static IntoChat.OS.Modules.AI.Models.ModelPolicyTables;

namespace IntoChat.OS.Modules.AI.Models;

internal sealed record ProviderReadiness(
    ImmutableHashSet<AiProvider> ConfiguredCloudProviders,
    bool TypeSafeReady,
    bool HasHostChatClient)
{
    internal static ProviderReadiness Empty { get; } = new(
        ImmutableHashSet<AiProvider>.Empty,
        TypeSafeReady: false,
        HasHostChatClient: false);

    internal bool IsCloudConfigured(AiProvider provider) => ConfiguredCloudProviders.Contains(provider);

    internal bool AnyCloudConfigured => ConfiguredCloudProviders.Count > 0;
}

internal sealed record ModelDecision(
    ResolvedModel? Model,
    AiProvider? MissingCredentialProvider = null,
    string? UnavailableDetail = null,
    string? FallbackFromDeviceModelId = null,
    string? FallbackReason = null);

internal sealed record VoiceRoleSelection(
    ModelId? ModelId,
    ModelCard? Card,
    string? UnavailableReason);

internal static class ModelAvailabilityEvaluator
{
    internal static (bool Ready, string? Reason) CheckCardAvailability(
        ModelCard card,
        AIOptions configuration,
        LocalRuntimeSnapshot local,
        ProviderReadiness readiness)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(readiness);

        return card.Provider switch
        {
            AiProvider.Ollama or AiProvider.FoundryLocal or AiProvider.LlamaCpp => CheckLocalRuntimeCard(card, local),
            AiProvider.SherpaOnnx => local.TryGetInstalled(card.Id.Value, out var sherpaHit) && sherpaHit.Probe.Reachable
                ? (true, null) : (false, ModelDecisionPolicy.NotInstalledReason),
            AiProvider.OpenAICompatible => CheckOpenAICompatibleCard(card, configuration, local),
            AiProvider.OpenAI or AiProvider.Anthropic or AiProvider.Google or AiProvider.XAI or AiProvider.OpenRouter
                => readiness.IsCloudConfigured(card.Provider) ? (true, null) : (false, ModelDecisionPolicy.NoKeyReason),
            AiProvider.AzureFoundry
                => readiness.IsCloudConfigured(AiProvider.AzureFoundry) ? (true, null) : (false, ModelDecisionPolicy.NotConfiguredReason),
            AiProvider.Antigravity or AiProvider.ClaudeCli or AiProvider.CodexCli
                => readiness.IsCloudConfigured(card.Provider) ? (true, null) : (false, ModelDecisionPolicy.NotConfiguredReason),
            AiProvider.TypeSafe => readiness.TypeSafeReady ? (true, null) : (false, ModelDecisionPolicy.NoKeyReason),
            AiProvider.Host => readiness.HasHostChatClient ? (true, null) : (false, ModelDecisionPolicy.NotConfiguredReason),
            AiProvider.Device => (true, null),
            _ => (false, ModelDecisionPolicy.NotConfiguredReason),
        };
    }

    internal static ModelAvailability[] EvaluateAvailability(
        AIOptions configuration,
        LocalRuntimeSnapshot local,
        ProviderReadiness readiness,
        IEnumerable<ModelCard>? deviceRouteCards = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(readiness);

        var results = new List<ModelAvailability>(local.Cards.Length + 4);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddCards(local.Cards, configuration, local, readiness, results, seen);
        AddCards(KnownModels.All, configuration, local, readiness, results, seen);

        foreach (var deviceCard in deviceRouteCards ?? [])
        {
            if (seen.Add(deviceCard.Id.Value))
            {
                results.Add(new ModelAvailability(deviceCard.Id, Ready: true, Reason: null));
            }
        }

        return [.. results];
    }

    internal static VoiceRoleSelection SelectTalkBinding(RoleMap roles, string? topology)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var binding = RoleMaps.Deployment(roles, topology, ModelRole.Talk).FirstOrDefault();
        if (binding is not { Value.Length: > 0 })
        {
            return new VoiceRoleSelection(null, null, null);
        }

        var card = KnownModels.Find(binding.Value);
        return card is null || !card.Can.HasFlag(Abilities.Talk)
            ? new VoiceRoleSelection(binding, card, $"{card?.Name ?? binding.Value} cannot talk in this build.")
            : new VoiceRoleSelection(card.Id, card, UnavailableReason: null);
    }

    internal static string? DescribeMissingVoiceRole(RoleMap roles, string? topology, ModelRole role)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var candidate = RoleMaps.Deployment(roles, topology, role).FirstOrDefault();
        var card = candidate is { Value.Length: > 0 } ? KnownModels.Find(candidate.Value) : null;
        if (card is null) { return null; }

        return card.Where == Where.Device
            ? $"{card.Name} is not installed for the {role} role."
            : $"{card.Name} is not configured for the {role} role.";
    }

    private static void AddCards(
        IEnumerable<ModelCard> source,
        AIOptions configuration,
        LocalRuntimeSnapshot local,
        ProviderReadiness readiness,
        List<ModelAvailability> results,
        HashSet<string> seen)
    {
        foreach (var card in source)
        {
            if (seen.Add(card.Id.Value))
            {
                var (ready, reason) = CheckCardAvailability(card, configuration, local, readiness);
                results.Add(new ModelAvailability(card.Id, ready, reason));
            }
        }
    }

    private static (bool Ready, string? Reason) CheckLocalRuntimeCard(ModelCard card, LocalRuntimeSnapshot local)
    {
        if (local.TryGetInstalled(card.Id.Value, out var hit) && hit.Probe.Reachable)
        {
            return (true, null);
        }

        if (local.ProviderProbes.TryGetValue(card.Provider, out var probe) && !probe.AnyReachable)
        {
            return (false, LocalUnavailableReasons.GetValueOrDefault(card.Provider, ModelDecisionPolicy.NotInstalledReason));
        }

        return (false, ModelDecisionPolicy.NotInstalledReason);
    }

    private static (bool Ready, string? Reason) CheckOpenAICompatibleCard(ModelCard card, AIOptions configuration, LocalRuntimeSnapshot local)
    {
        if (Connections.IInferenceConnection.TryParseModelId(card.Id.Value, out _, out _)) { return (true, null); }
        if (local.TryGetInstalled(card.Id.Value, out var compatHit) && compatHit.Probe.Reachable) { return (true, null); }
        if (configuration.ModelProfiles.Values.Any(p => string.Equals(p.Provider, nameof(AiProvider.OpenAICompatible), StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(p.Endpoint)))
        {
            return (true, null);
        }
        if (local.ProviderProbes.TryGetValue(AiProvider.OpenAICompatible, out var compatProbe) && !compatProbe.AnyReachable)
        {
            return (false, "Local server is not running");
        }

        return local.ProviderProbes.ContainsKey(AiProvider.OpenAICompatible)
            ? (false, ModelDecisionPolicy.NotInstalledReason)
            : (false, ModelDecisionPolicy.NotConfiguredReason);
    }
}
