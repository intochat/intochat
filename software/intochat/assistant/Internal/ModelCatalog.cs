using ModelRole = IntoChat.Sdk.AI.ModelRole;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Secrets;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Telemetry;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal;

[GenerateSerializer, Alias("assistant.model-catalog-state")]
internal sealed class ModelCatalogState
{
    [Id(0)] public List<ModelCard> Models { get; set; } = [];
    [Id(1)] public Dictionary<ModelRole, string> RoleDefaults { get; set; } = [];
    [Id(2)] public string SelectedRouterModelId { get; set; } = "auto";
    [Id(3)] public Dictionary<string, bool> ProviderOverrides { get; set; } = [];
}

[GrainType(IAiModels.TypeName)]
internal sealed class ModelCatalog(
    [PersistentState("model-catalog", "brain-state")] IPersistentState<ModelCatalogState> state,
    TimeProvider clock,
    ISecretStatus? secretStatus = null,
    IOptions<AssistantOptions>? options = null)
    : Neuron<ModelCatalogState>(state), IAiModels
{
    private sealed record ProviderTemplate(
        string Id,
        string DisplayName,
        string BrandAsset,
        bool IsLocal,
        string SecretKey,
        ModelDescriptorDto[] Models);

    private static readonly ProviderTemplate[] Templates =
    [
        new("intochat", "IntoChat", "assets/icons/svg/intochat.svg", false, "provider.intochat.api_key",
        [
            new("intochat/auto", "IntoChat Auto", "Automatic fast & deep routing"),
            new("intochat/spark", "IntoChat Spark", "Fast everyday chat & voice"),
            new("intochat/deep", "IntoChat Deep", "Deep reasoning, coding & tools"),
        ]),
        new("openrouter", "OpenRouter", "assets/icons/svg/openrouter.svg", false, "provider.openrouter.api_key",
        [
            new("openrouter/auto", "OpenRouter Auto", "Multi-provider smart failover"),
            new("anthropic/claude-sonnet-4.5", "Claude Sonnet 4.5 (OpenRouter)", "Balanced reasoning & code"),
        ]),
        new("openai", "OpenAI", "assets/icons/svg/openai.svg", false, "provider.openai.api_key",
        [
            new("gpt-4.1", "GPT-4.1", "General reasoning & tools"),
            new("gpt-4.1-mini", "GPT-4.1 Mini", "Fast everyday replies"),
        ]),
        new("anthropic", "Anthropic", "assets/icons/svg/anthropic.svg", false, "provider.anthropic.api_key",
        [
            new("claude-sonnet-4-6", "Claude Sonnet 4.6", "Coding & synthesis"),
            new("claude-opus-4-6", "Claude Opus 4.6", "Deep architecture & planning"),
        ]),
        new("google", "Google Gemini", "assets/icons/svg/google.svg", false, "provider.google.api_key",
        [
            new("gemini-2.5-pro", "Gemini 2.5 Pro", "High reasoning & multimodal"),
            new("gemini-2.5-flash", "Gemini 2.5 Flash", "Low latency · Everyday"),
        ]),
        new("ollama", "Ollama Local", "assets/icons/svg/ollama.svg", true, "provider.ollama.endpoint",
        [
            new("ollama/qwen2.5-coder", "Ollama · qwen2.5-coder", "Local GPU · Private", IsLocal: true),
            new("ollama/llama3.2", "Ollama · llama3.2", "Local · Fast", IsLocal: true),
        ]),
    ];

    public Task<ModelCatalogSnapshot> ListAsync(ModelRole? role = null, CancellationToken ct = default)
    {
        var models = State.Models.Count > 0
            ? State.Models.ToArray()
            : DefaultModels();
        return Task.FromResult(new ModelCatalogSnapshot(models, clock.GetUtcNow()));
    }

    public Task<ModelCard?> ResolveRoleAsync(ModelRole role, CancellationToken ct = default)
    {
        var models = State.Models.Count > 0 ? State.Models : [.. DefaultModels()];
        if (State.RoleDefaults.TryGetValue(role, out var defaultId))
        {
            var match = models.FirstOrDefault(m => string.Equals(m.Id.Value, defaultId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return Task.FromResult<ModelCard?>(match);
            }
        }

        return Task.FromResult<ModelCard?>(models.FirstOrDefault());
    }

    public async Task<ProviderRouterSnapshotDto> ReadRouterAsync(CancellationToken ct = default)
    {
        var statuses = new List<ModelProviderStatusDto>(Templates.Length);
        foreach (var tpl in Templates)
        {
            var configured = await IsProviderConfiguredAsync(tpl, ct);
            statuses.Add(new ModelProviderStatusDto(
                ProviderId: tpl.Id,
                DisplayName: tpl.DisplayName,
                BrandAsset: tpl.BrandAsset,
                IsConfigured: configured,
                IsLocal: tpl.IsLocal,
                Models: tpl.Models));
        }

        var ordered = statuses
            .OrderByDescending(static p => string.Equals(p.ProviderId, "intochat", StringComparison.OrdinalIgnoreCase) && p.IsConfigured)
            .ThenByDescending(static p => p.IsConfigured)
            .ToArray();

        var selected = string.IsNullOrWhiteSpace(State.SelectedRouterModelId) ? "auto" : State.SelectedRouterModelId;
        return new ProviderRouterSnapshotDto(selected, ordered);
    }

    public async Task<ProviderRouterSnapshotDto> SelectRouterModelAsync(string modelId, CancellationToken ct = default)
    {
        var normalized = string.IsNullOrWhiteSpace(modelId) ? "auto" : modelId.Trim();
        State.SelectedRouterModelId = normalized;
        await Save(State, []);
        IntoChatTelemetry.AiRouterSelectedProvider.Add(1, new KeyValuePair<string, object?>("model", normalized));
        return await ReadRouterAsync(ct);
    }

    public async Task SetProviderConfiguredAsync(string providerId, bool configured, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        var key = providerId.Trim().ToLowerInvariant();
        State.ProviderOverrides[key] = configured;
        await Save(State, []);
    }

    private async Task<bool> IsProviderConfiguredAsync(ProviderTemplate tpl, CancellationToken ct)
    {
        if (State.ProviderOverrides.TryGetValue(tpl.Id, out var overridden))
        {
            return overridden;
        }

        if (string.Equals(tpl.Id, "intochat", StringComparison.OrdinalIgnoreCase))
        {
            if (options?.Value.IntoChatEndpoint is not null
                || options?.Value.OllamaEndpoint is not null)
            {
                return true;
            }

            if (secretStatus is not null)
            {
                try
                {
                    if (await secretStatus.IsConfiguredAsync(Id.Brain, "provider.intochat.api_key", ct)
                        || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.google.api_key", ct)
                        || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.openrouter.api_key", ct)
                        || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.openai.api_key", ct)
                        || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.anthropic.api_key", ct))
                    {
                        return true;
                    }
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            }

            return false;
        }

        if (string.Equals(tpl.Id, "ollama", StringComparison.OrdinalIgnoreCase) && options?.Value.OllamaEndpoint is not null)
        {
            return true;
        }

        if (secretStatus is null)
        {
            return false;
        }

        try
        {
            return await secretStatus.IsConfiguredAsync(Id.Brain, tpl.SecretKey, ct);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static ModelCard[] DefaultModels() =>
    [
        new ModelCard(new ModelId("claude-sonnet-4-6"), AiProvider.Anthropic, "Claude Sonnet 4.6", "Claude", Where.Cloud, Abilities.Text | Abilities.Tools, Tier.Balanced),
        new ModelCard(new ModelId("gemini-2.5-flash"), AiProvider.Google, "Gemini 2.5 Flash", "Gemini", Where.Cloud, Abilities.Text | Abilities.Tools | Abilities.Vision, Tier.Fast),
    ];
}
