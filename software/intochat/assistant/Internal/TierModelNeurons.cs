using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Assistant.Internal.Providers;
using Microsoft.Extensions.AI;
using Orleans;

namespace IntoChat.Software.Assistant.Internal;

internal abstract class TierModelBase(IProviderChatClientFactory clientFactory) : Neuron, ITierModel
{
    protected abstract ModelTier Tier { get; }

    public async Task<AiAskResult> AskAsync(string prompt, string? systemPrompt = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var router = await TryReadRouterAsync(ct);
        var (client, modelId) = await clientFactory.CreateAsync(Id.Brain, Tier.ToModelRole(), explicitModel: null, router, ct);
        var messages = new List<ChatMessage>(2);
        if (!string.IsNullOrWhiteSpace(systemPrompt))
        {
            messages.Add(new ChatMessage(ChatRole.System, systemPrompt));
        }

        messages.Add(new ChatMessage(ChatRole.User, prompt));
        var response = await client.GetResponseAsync(messages, cancellationToken: ct);
        return new AiAskResult(response.Text ?? string.Empty, ModelId: modelId);
    }

    public async Task<string> ClassifyJsonAsync(string prompt, string jsonSchema, string? systemPrompt = null, CancellationToken ct = default)
    {
        var combinedSystem = string.IsNullOrWhiteSpace(systemPrompt)
            ? $"Respond ONLY with valid JSON matching this schema:\n{jsonSchema}"
            : $"{systemPrompt}\n\nRespond ONLY with valid JSON matching this schema:\n{jsonSchema}";
        var res = await AskAsync(prompt, combinedSystem, ct);
        return res.Text;
    }

    public async Task<ModelDescriptorDto> DescribeAsync(CancellationToken ct = default)
    {
        var router = await TryReadRouterAsync(ct);
        var binding = router?.RoleBindings?.FirstOrDefault(b => b.Tier == Tier);
        return binding is { IsReady: true }
            ? new ModelDescriptorDto(
                binding.ResolvedModelId,
                binding.ResolvedDisplayName,
                $"{Tier} · {binding.EngineLabel}",
                IsLocal: binding.EngineLabel is "Ollama" or "Local")
            : new ModelDescriptorDto(
                $"intochat/{Tier.ToString().ToLowerInvariant()}",
                $"{Tier} Model",
                "Not configured",
                IsLocal: false);
    }

    private async Task<ProviderRouterSnapshotDto?> TryReadRouterAsync(CancellationToken ct)
    {
        try
        {
            return await Get<IAiModels>(this.PeerId<IAiModels>(IAiModels.DefaultKey)).ReadRouterAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}

[GrainType(ILightModel.TypeName)]
internal sealed class LightModel(IProviderChatClientFactory clientFactory) : TierModelBase(clientFactory), ILightModel
{
    protected override ModelTier Tier => ModelTier.Light;
}

[GrainType(IMediumModel.TypeName)]
internal sealed class MediumModel(IProviderChatClientFactory clientFactory) : TierModelBase(clientFactory), IMediumModel
{
    protected override ModelTier Tier => ModelTier.Medium;
}

[GrainType(IHardModel.TypeName)]
internal sealed class HardModel(IProviderChatClientFactory clientFactory) : TierModelBase(clientFactory), IHardModel
{
    protected override ModelTier Tier => ModelTier.Hard;
}
