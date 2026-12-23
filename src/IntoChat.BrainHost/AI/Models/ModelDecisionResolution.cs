using static IntoChat.Modules.AI.Models.ModelPolicyTables;

namespace IntoChat.Modules.AI.Models;

internal static partial class ModelDecisionResolution
{
    private const Abilities AllKnownAbilities = Abilities.Text | Abilities.Tools | Abilities.Vision | Abilities.Reasoning
        | Abilities.StructuredOutput | Abilities.Hear | Abilities.Speak | Abilities.Talk | Abilities.Embed | Abilities.Image;

    private static readonly IReadOnlySet<string> EmptyProfiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    internal static ModelDecision ResolveExplicit(
        string key,
        LocalRuntimeSnapshot local,
        ProviderReadiness readiness,
        string? reasoning,
        int? maxTokens,
        bool requiresTools,
        string paramName)
    {
        if (!StoredModel.TryParse(key, EmptyProfiles, out var kind, out var parsedValue))
        {
            var localCard = local.Cards.FirstOrDefault(c => string.Equals(c.Id.Value, key, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Unknown model '{key}'. Use a catalogued model id.", paramName);
            return FinalizeResolution(localCard.Provider, localCard.Id.Value, null, null, localCard.Can, localCard, local, readiness, reasoning, maxTokens, requiresTools);
        }

        return ResolveParsedExplicit(key, kind, parsedValue, local, readiness, reasoning, maxTokens, requiresTools, paramName);
    }

    internal static ModelDecision ResolveCard(
        ModelCard card,
        LocalRuntimeSnapshot local,
        ProviderReadiness readiness,
        string? reasoning,
        int? maxTokens,
        bool requiresTools)
        => FinalizeResolution(card.Provider, card.Id.Value, null, null, card.Can, card, local, readiness, reasoning, maxTokens, requiresTools);

    internal static bool CanResolveExplicitCloud(
        string key,
        LocalRuntimeSnapshot local,
        ProviderReadiness readiness)
    {
        if (!StoredModel.TryParse(key, EmptyProfiles, out var kind, out var parsed)) { return false; }

        if (kind == StoredModelKind.Card && KnownModels.Find(parsed) is { } card)
        {
            return (readiness.HasHostChatClient && !AnyProviderConfigured(local, readiness))
                || ModelAvailabilityEvaluator.CheckCardAvailability(card, local, readiness).Ready;
        }

        return false;
    }

    private static ModelDecision ResolveParsedExplicit(
        string key, StoredModelKind kind, string parsedValue, LocalRuntimeSnapshot local,
        ProviderReadiness readiness, string? reasoning, int? maxTokens, bool requiresTools, string paramName)
    {
        AiProvider provider;
        string modelId;
        Abilities? declared = null;
        ModelCard? preset = null;

        switch (kind)
        {
            case StoredModelKind.Card:
                preset = KnownModels.Find(parsedValue)!;
                provider = preset.Provider;
                modelId = preset.Id.Value;
                break;
            case StoredModelKind.DeviceRoute:
                provider = AiProvider.Device;
                modelId = parsedValue;
                declared = Abilities.Text;
                break;
            case StoredModelKind.InferenceNode:
                provider = AiProvider.OpenAICompatible;
                modelId = parsedValue;
                preset = local.Cards.FirstOrDefault(c => string.Equals(c.Id.Value, parsedValue, StringComparison.OrdinalIgnoreCase));
                declared = preset?.Can ?? (Abilities.Text | Abilities.Tools);
                break;
            case StoredModelKind.OllamaTag:
                provider = AiProvider.Ollama;
                modelId = parsedValue;
                preset = KnownModels.Find(modelId);
                if (preset is not null && preset.Provider != AiProvider.Ollama) { preset = null; }
                declared = preset?.Can ?? (Abilities.Text | Abilities.Tools);
                break;
            default:
                throw new ArgumentException($"Unknown model '{key}'. Use a catalogued model id.", paramName);
        }

        return FinalizeResolution(provider, modelId, null, null, declared, preset, local, readiness, reasoning, maxTokens, requiresTools);
    }

    private static ModelDecision FinalizeResolution(
        AiProvider provider, string modelId, string? endpoint, string? profileName, Abilities? declared, ModelCard? preset,
        LocalRuntimeSnapshot local, ProviderReadiness readiness, string? reasoning, int? maxTokens, bool requiresTools)
    {
        if (modelId.Length > 200 || modelId.Any(char.IsControl))
        {
            throw new ArgumentException("Model ID must contain at most 200 printable characters.", nameof(modelId));
        }

        if (TryResolveEndpointAndGate(provider, modelId, ref endpoint, profileName, ref declared, preset, local, readiness, reasoning, maxTokens) is { } earlyDecision)
        {
            return earlyDecision;
        }

        var capabilities = ValidateCapabilitiesAndTuning(provider, modelId, profileName, declared, preset, ref reasoning, maxTokens, requiresTools);
        var resolved = new ResolvedModel(provider, modelId, endpoint, profileName, string.Empty, capabilities, reasoning, maxTokens);
        return new ModelDecision(resolved with { Revision = ComputeRevision(resolved) });
    }

    private static ModelDecision? TryResolveEndpointAndGate(
        AiProvider provider, string modelId, ref string? endpoint, string? profileName, ref Abilities? declared, ModelCard? preset,
        LocalRuntimeSnapshot local, ProviderReadiness readiness, string? reasoning, int? maxTokens)
    {
        if (LocalRuntimeInventory.IsCloudChatProvider(provider))
        {
            if (!readiness.IsCloudConfigured(provider))
            {
                return readiness.HasHostChatClient && !AnyProviderConfigured(local, readiness)
                    ? HostFallback(modelId, profileName, declared, preset, reasoning, maxTokens)
                    : new ModelDecision(Model: null, MissingCredentialProvider: provider);
            }
            if (ProviderTable.Get(provider)?.Section == ModelSection.Agent)
            {
                endpoint ??= $"cli://{provider.ToString().ToLowerInvariant()}";
                return null;
            }
            if (endpoint is not null) { endpoint = NormalizeEndpoint(endpoint, provider); }
            return null;
        }

        if (LocalRuntimeInventory.IsDeviceProvider(provider))
        {
            return TryResolveDeviceProvider(provider, modelId, ref endpoint, profileName, ref declared, preset, local, readiness, reasoning, maxTokens);
        }

        if (provider == AiProvider.TypeSafe && !readiness.TypeSafeReady)
        {
            return new ModelDecision(Model: null, MissingCredentialProvider: AiProvider.TypeSafe);
        }

        return null;
    }
}
