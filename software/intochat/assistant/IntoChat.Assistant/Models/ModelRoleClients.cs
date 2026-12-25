using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Inference;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Models;

public sealed class ModelRoleClients(
    ModelClientFactory factory,
    CliToolDiscovery? cliDiscovery = null) : IModelRoleClients
{
    private static readonly AiProvider[] CloudOrder =
    [
        AiProvider.AzureFoundry, AiProvider.OpenAI, AiProvider.Anthropic,
        AiProvider.Google, AiProvider.OpenRouter, AiProvider.XAI,
    ];

    private readonly CliToolDiscovery _cliDiscovery = cliDiscovery ?? new CliToolDiscovery();

    public async Task<IModelRoleClient> ResolveAsync(
        BrainId? brain,
        ModelRole role,
        ModelRoleClientRequest? request = null,
        CancellationToken ct = default)
    {
        var card = await ResolveCardAsync(brain, role, request, ct).ConfigureAwait(false);
        var client = await factory.CreateAsync(card, brain, ct).ConfigureAwait(false);
        return new ScopedModelRoleClient(client, card, request?.ExplicitSelection);
    }

    public async Task<IModelRoleClient?> ResolveFrontierAsync(
        BrainId? brain,
        ModelRole role,
        bool requiresTools = false,
        CancellationToken ct = default)
    {
        var card = await FindReadyCloudOrCliCardAsync(brain, ct).ConfigureAwait(false);
        if (card is null) { return null; }
        var client = await factory.CreateAsync(card, brain, ct).ConfigureAwait(false);
        return new ScopedModelRoleClient(client, card, selection: null);
    }

    public async Task<ModelSelection?> DecideAsync(BrainId? brain, ModelRole role, CancellationToken ct = default)
    {
        var card = await TryResolveDefaultCardAsync(brain, ct).ConfigureAwait(false);
        return card is null ? null : new ModelSelection(card.Id.Value);
    }

    private async Task<ModelCard> ResolveCardAsync(
        BrainId? brain,
        ModelRole role,
        ModelRoleClientRequest? request,
        CancellationToken ct)
    {
        var explicitModel = request?.ExplicitSelection?.Model;
        if (!string.IsNullOrWhiteSpace(explicitModel))
        {
            return ResolveExplicitCard(explicitModel);
        }

        return await TryResolveDefaultCardAsync(brain, ct).ConfigureAwait(false)
            ?? throw new NoProviderConfiguredException($"No ready model provider found for role '{role}'.");
    }

    private static ModelCard ResolveExplicitCard(string raw)
    {
        var trimmed = raw.Trim();
        if (KnownModels.Find(trimmed) is { } known) { return known; }

        if (TryParseProviderAlias(trimmed, out var aliasProvider))
        {
            return ModelClientFactory.DefaultCardForProvider(aliasProvider);
        }

        var colon = trimmed.IndexOf(':');
        if (colon > 0 && colon < trimmed.Length - 1)
        {
            var prefix = trimmed[..colon];
            var modelId = trimmed[(colon + 1)..];
            if (TryParseProviderAlias(prefix, out var provider))
            {
                var where = provider is AiProvider.Ollama or AiProvider.LlamaCpp ? Where.Device : Where.Cloud;
                return new ModelCard(new(modelId), provider, provider.ToString(), modelId, where, Abilities.Text | Abilities.Tools, Tier.Balanced);
            }
        }

        throw new ArgumentException($"Unknown model or provider selection '{raw}'.", nameof(raw));
    }

    private static bool TryParseProviderAlias(string raw, out AiProvider provider)
    {
        var normalized = raw.Trim().Replace("-", string.Empty, StringComparison.Ordinal);
        return Enum.TryParse(normalized, ignoreCase: true, out provider);
    }

    private async Task<ModelCard?> TryResolveDefaultCardAsync(BrainId? brain, CancellationToken ct)
    {
        if (await FindReadyCloudOrCliCardAsync(brain, ct).ConfigureAwait(false) is { } cloudOrCli)
        {
            return cloudOrCli;
        }

        if (await factory.IsProviderReadyAsync(AiProvider.Ollama, brain, ct).ConfigureAwait(false))
        {
            return KnownModels.Qwen3Abliterated14B;
        }

        return null;
    }

    private async Task<ModelCard?> FindReadyCloudOrCliCardAsync(BrainId? brain, CancellationToken ct)
    {
        foreach (var status in _cliDiscovery.ProbeAll())
        {
            if (status.IsInstalled) { return ModelClientFactory.DefaultCardForProvider(status.Provider); }
        }

        foreach (var provider in CloudOrder)
        {
            if (await factory.IsProviderReadyAsync(provider, brain, ct).ConfigureAwait(false))
            {
                return ModelClientFactory.DefaultCardForProvider(provider);
            }
        }

        return null;
    }

    private sealed class ScopedModelRoleClient(IChatClient client, ModelCard card, ModelSelection? selection) : IModelRoleClient
    {
        public IChatClient Client { get; } = client;

        public ResolvedModel Model { get; } = new(
            card.Provider, card.Id.Value, Endpoint: null, Profile: null, Revision: "v1",
            card.Can, selection?.Reasoning, selection?.MaxOutputTokens);

        public ModelDescriptor Descriptor { get; } = new(
            card.Provider.ToString(), card.Id.Value, Profile: null, Revision: "v1",
            card.Can.HasFlag(Abilities.Tools) ? CapabilitySupport.Supported : CapabilitySupport.Unsupported,
            card.Can.HasFlag(Abilities.Vision) ? CapabilitySupport.Supported : CapabilitySupport.Unsupported,
            CapabilitySupport.Unknown, card.ContextWindowTokens);

        public ModelSelection? Selection { get; } = selection;

        public async Task<InferenceResult> GenerateAsync(InferenceRequest request, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            var messages = request.Messages.Select(ToChatMessage).ToArray();
            var options = new ChatOptions
            {
                ModelId = card.Id.Value,
                Temperature = request.Options?.Temperature,
                TopP = request.Options?.TopP,
                MaxOutputTokens = request.Options?.MaxOutputTokens ?? Selection?.MaxOutputTokens,
            };
            var response = await Client.GetResponseAsync(messages, options, ct).ConfigureAwait(false);
            var text = response.Text ?? string.Empty;
            var usage = response.Usage is { } u ? new InferenceUsage(u.InputTokenCount, u.OutputTokenCount, u.TotalTokenCount) : null;
            return new InferenceResult([new AiMessage("assistant", [new AiText(text)])], response.FinishReason?.Value, usage, response.ResponseId, card.Id.Value);
        }

        public void Dispose() => Client.Dispose();

        private static ChatMessage ToChatMessage(AiMessage message)
        {
            var role = new ChatRole(message.Role);
            var text = string.Concat(message.Content.OfType<AiText>().Select(static t => t.Text));
            return new ChatMessage(role, text);
        }
    }
}
