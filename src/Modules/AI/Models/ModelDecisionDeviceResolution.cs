using static IntoChat.OS.Modules.AI.Models.ModelPolicyTables;

namespace IntoChat.OS.Modules.AI.Models;

internal static partial class ModelDecisionResolution
{
    private static ModelDecision? TryResolveDeviceProvider(
        AiProvider provider, string modelId, ref string? endpoint, string? profileName, ref Abilities? declared, ModelCard? preset,
        AIOptions configuration, LocalRuntimeSnapshot local, ProviderReadiness readiness, string? reasoning, int? maxTokens)
    {
        if (Connections.IInferenceConnection.TryParseModelId(modelId, out _, out _))
        {
            declared ??= preset?.Can ?? (Abilities.Text | Abilities.Tools);
            return null;
        }

        if (local.TryGetInstalled(modelId, out var installedHit) && installedHit.Probe.Reachable)
        {
            endpoint ??= installedHit.Probe.Endpoint?.AbsoluteUri;
            declared ??= installedHit.Card.Can;
        }
        else if (endpoint is null && local.IsProviderReachable(provider, out var firstEndpoint))
        {
            endpoint = firstEndpoint?.AbsoluteUri;
        }
        else if (endpoint is null)
        {
            if (readiness.HasHostChatClient && !AnyProviderConfigured(configuration, local, readiness))
            {
                return HostFallback(modelId, profileName, declared, preset, reasoning, maxTokens);
            }

            var detail = provider == AiProvider.Ollama
                ? $"Provider 'Ollama' is not running or model '{modelId}' is not installed."
                : $"Provider '{provider}' is not available for model '{modelId}'.";
            return new ModelDecision(Model: null, UnavailableDetail: detail);
        }

        if (endpoint is not null) { endpoint = NormalizeEndpoint(endpoint, provider); }
        return null;
    }

    private static Abilities ValidateCapabilitiesAndTuning(
        AiProvider provider, string modelId, string? profileName, Abilities? declared, ModelCard? preset,
        ref string? reasoning, int? maxTokens, bool requiresTools)
    {
        var capabilities = declared ?? preset?.Can ?? Abilities.None;
        if ((capabilities & ~AllKnownAbilities) != 0) { throw new ArgumentException("Model capabilities contain unknown flags."); }
        if (requiresTools && !capabilities.HasFlag(Abilities.Tools))
        {
            throw new ArgumentException($"Model '{modelId}' does not declare tool support. Configure Tools capabilities in its model profile before attaching tools.");
        }

        reasoning = NormalizeReasoning(reasoning);
        if (reasoning is not null && profileName is null && !capabilities.HasFlag(Abilities.Reasoning)
            && (provider != AiProvider.Ollama || string.Equals(reasoning, "xhigh", StringComparison.Ordinal)))
        {
            reasoning = null;
        }
        if (requiresTools && provider == AiProvider.OpenAI && modelId.StartsWith("gpt-5.6", StringComparison.OrdinalIgnoreCase) && reasoning is null)
        {
            reasoning = "none";
        }
        if (maxTokens is < 1 or > 1_000_000) { throw new ArgumentException("MaxOutputTokens must be between 1 and 1000000."); }
        return capabilities;
    }

    private static ModelDecision HostFallback(string modelId, string? profileName, Abilities? declared, ModelCard? preset, string? reasoning, int? maxTokens)
    {
        var host = new ResolvedModel(AiProvider.Host, modelId, null, profileName, string.Empty,
            declared ?? preset?.Can ?? (Abilities.Text | Abilities.Tools), NormalizeReasoning(reasoning), maxTokens);
        return new ModelDecision(host with { Revision = ComputeRevision(host) });
    }

    private static bool AnyProviderConfigured(AIOptions configuration, LocalRuntimeSnapshot local, ProviderReadiness readiness)
        => configuration.ModelProfiles.Values.Any(profile => !string.IsNullOrWhiteSpace(profile.Endpoint))
            || readiness.AnyCloudConfigured
            || local.AnyDeviceChatReachable();
}
