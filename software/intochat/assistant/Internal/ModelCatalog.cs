using System.Diagnostics;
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
    [Id(4)] public Dictionary<ModelTier, string> TierBindings { get; set; } = [];
    [Id(5)] public string RoutingProfile { get; set; } = "balanced";
}

[GrainType(IAiModels.TypeName)]
internal sealed class ModelCatalog(
    [PersistentState("model-catalog", "brain-state")] IPersistentState<ModelCatalogState> state,
    TimeProvider clock,
    ISecretStatus? secretStatus = null,
    IOptions<AssistantOptions>? options = null,
    ILocalInferenceDiscovery? discovery = null)
    : Neuron<ModelCatalogState>(state), IAiModels
{
    private sealed record ProviderTemplate(
        string Id,
        string DisplayName,
        string BrandAsset,
        bool IsLocal,
        string SecretKey,
        ModelDescriptorDto[] Models);

    private static readonly ProviderTemplate[] CloudTemplates =
    [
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
    ];

    private static readonly ModelDescriptorDto[] FallbackOllamaModels =
    [
        new("ollama/qwen2.5-coder", "Ollama · qwen2.5-coder", "Local GPU · Private", IsLocal: true),
        new("ollama/llama3.2", "Ollama · llama3.2", "Local · Fast", IsLocal: true),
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

    public Task<ProviderRouterSnapshotDto> ReadRouterAsync(CancellationToken ct = default)
        => BuildRouterSnapshotAsync(forceRefreshDiscovery: false, ct);

    public async Task<ProviderRouterSnapshotDto> SelectRouterModelAsync(string modelId, CancellationToken ct = default)
    {
        var normalized = string.IsNullOrWhiteSpace(modelId) ? "auto" : modelId.Trim();
        State.SelectedRouterModelId = normalized;
        await Save(State, []);
        IntoChatTelemetry.AiRouterSelectedProvider.Add(1, new KeyValuePair<string, object?>("model", normalized));
        return await BuildRouterSnapshotAsync(forceRefreshDiscovery: false, ct);
    }

    public async Task<ProviderRouterSnapshotDto> SetRoleModelAsync(ModelTier tier, string? modelId, CancellationToken ct = default)
    {
        var normalized = string.IsNullOrWhiteSpace(modelId) || string.Equals(modelId.Trim(), "auto", StringComparison.OrdinalIgnoreCase)
            ? "auto"
            : modelId.Trim();
        State.TierBindings[tier] = normalized;
        await Save(State, []);
        return await BuildRouterSnapshotAsync(forceRefreshDiscovery: false, ct);
    }

    public async Task<ProviderRouterSnapshotDto> SetRoutingProfileAsync(string profile, CancellationToken ct = default)
    {
        State.RoutingProfile = NormalizeProfile(profile);
        await Save(State, []);
        return await BuildRouterSnapshotAsync(forceRefreshDiscovery: false, ct);
    }

    public async Task SetProviderConfiguredAsync(string providerId, bool configured, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        var key = providerId.Trim().ToLowerInvariant();
        State.ProviderOverrides[key] = configured;
        await Save(State, []);
    }

    public async Task<ProviderProbeResultDto> ProbeAsync(string? providerId = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var snapshot = await BuildRouterSnapshotAsync(forceRefreshDiscovery: true, ct);
        sw.Stop();
        var latencyMs = (int)Math.Max(1, sw.ElapsedMilliseconds);

        var target = providerId?.Trim().ToLowerInvariant();
        if (target is "ollama" or "llamacpp")
        {
            var rt = snapshot.LocalRuntimes?.FirstOrDefault(r => string.Equals(r.RuntimeId, target, StringComparison.OrdinalIgnoreCase));
            if (rt is { IsAvailable: true, Models.Length: > 0 })
            {
                return new ProviderProbeResultDto(true, $"{rt.DisplayName} ready ({rt.Models.Length} model(s): {rt.Models[0].DisplayName}).", rt.Models[0].ModelId, latencyMs);
            }

            return new ProviderProbeResultDto(false, $"{target} is not running or has no models installed.", null, latencyMs);
        }

        var medium = snapshot.RoleBindings?.FirstOrDefault(b => b.Tier == ModelTier.Medium);
        if (medium is { IsReady: true })
        {
            return new ProviderProbeResultDto(
                true,
                $"Ready ({latencyMs}ms) · {snapshot.ActiveRouteSummary}",
                medium.ResolvedModelId,
                latencyMs);
        }

        return new ProviderProbeResultDto(
            false,
            "No AI engine detected. Start Ollama, add a GGUF under ~/.intochat/models/llama-cpp, or connect a cloud API key.",
            null,
            latencyMs);
    }

    private async Task<ProviderRouterSnapshotDto> BuildRouterSnapshotAsync(bool forceRefreshDiscovery, CancellationToken ct)
    {
        var local = discovery is not null
            ? await discovery.DiscoverAsync(ollamaEndpointOverride: null, forceRefresh: forceRefreshDiscovery, ct: ct)
            : null;

        var cloudStatuses = new List<ModelProviderStatusDto>(CloudTemplates.Length);
        foreach (var tpl in CloudTemplates)
        {
            var configured = await IsCloudProviderConfiguredAsync(tpl, ct);
            cloudStatuses.Add(new ModelProviderStatusDto(
                ProviderId: tpl.Id,
                DisplayName: tpl.DisplayName,
                BrandAsset: tpl.BrandAsset,
                IsConfigured: configured,
                IsLocal: false,
                Models: tpl.Models));
        }

        var ollamaModels = local is { Ollama.Models.Length: > 0 }
            ? local.Ollama.Models
            : FallbackOllamaModels;
        var ollamaConfigured = ResolveOllamaConfigured(local);
        var ollamaStatus = new ModelProviderStatusDto(
            ProviderId: "ollama",
            DisplayName: "Ollama Local",
            BrandAsset: "assets/icons/svg/ollama.svg",
            IsConfigured: ollamaConfigured,
            IsLocal: true,
            Models: ollamaModels);

        var llamaModels = local is { LlamaCpp.Models.Length: > 0 }
            ? local.LlamaCpp.Models
            : [];
        var llamaConfigured = ResolveLlamaConfigured(local);

        var hasCloudIntoChat = await HasDedicatedIntoChatCloudAsync(ct);
        var anyCloud = hasCloudIntoChat || cloudStatuses.Any(static p => p.IsConfigured);
        var anyLocal = ollamaConfigured || llamaConfigured;
        var anyReady = anyCloud || anyLocal;

        var profile = NormalizeProfile(State.RoutingProfile);
        var allProvidersForLookup = new List<ModelProviderStatusDto>(cloudStatuses) { ollamaStatus };
        if (llamaConfigured || llamaModels.Length > 0)
        {
            allProvidersForLookup.Add(new ModelProviderStatusDto(
                ProviderId: "llamacpp",
                DisplayName: "On-Device Local (llama.cpp)",
                BrandAsset: "assets/icons/svg/intochat.svg",
                IsConfigured: llamaConfigured,
                IsLocal: true,
                Models: llamaModels));
        }

        var lightBinding = ResolveTierBinding(ModelTier.Light, profile, hasCloudIntoChat, cloudStatuses, local, ollamaConfigured, llamaConfigured, allProvidersForLookup);
        var mediumBinding = ResolveTierBinding(ModelTier.Medium, profile, hasCloudIntoChat, cloudStatuses, local, ollamaConfigured, llamaConfigured, allProvidersForLookup);
        var hardBinding = ResolveTierBinding(ModelTier.Hard, profile, hasCloudIntoChat, cloudStatuses, local, ollamaConfigured, llamaConfigured, allProvidersForLookup);
        ModelRoleBindingDto[] roleBindings = [lightBinding, mediumBinding, hardBinding];

        var activeRouteSummary = mediumBinding.IsReady
            ? $"Auto · {mediumBinding.EngineLabel} {mediumBinding.ResolvedDisplayName}"
            : "No AI engine configured";

        var intoChatStatus = new ModelProviderStatusDto(
            ProviderId: "intochat",
            DisplayName: "IntoChat",
            BrandAsset: "assets/icons/svg/intochat.svg",
            IsConfigured: anyReady,
            IsLocal: !anyCloud && anyLocal,
            Models:
            [
                new("intochat/auto", "IntoChat Auto", activeRouteSummary),
                new("intochat/spark", "IntoChat Spark · Light", lightBinding.IsReady ? $"Light · {lightBinding.ResolvedDisplayName}" : "Fast titles & everyday chat"),
                new("intochat/deep", "IntoChat Deep · Hard", hardBinding.IsReady ? $"Hard · {hardBinding.ResolvedDisplayName}" : "Deep reasoning, coding & tools"),
            ]);

        var allStatuses = new List<ModelProviderStatusDto>(allProvidersForLookup.Count + 1) { intoChatStatus };
        allStatuses.AddRange(allProvidersForLookup);

        var ordered = allStatuses
            .OrderByDescending(static p => string.Equals(p.ProviderId, "intochat", StringComparison.OrdinalIgnoreCase) && p.IsConfigured)
            .ThenByDescending(static p => p.IsConfigured)
            .ToArray();

        LocalRuntimeStatusDto[] localRuntimes = local is not null
            ? [local.Ollama, local.LlamaCpp]
            : [];

        var selected = string.IsNullOrWhiteSpace(State.SelectedRouterModelId) ? "auto" : State.SelectedRouterModelId;
        return new ProviderRouterSnapshotDto(
            SelectedModelId: selected,
            Providers: ordered,
            ActiveRouteSummary: activeRouteSummary,
            RoleBindings: roleBindings,
            LocalRuntimes: localRuntimes,
            RoutingProfile: profile);
    }

    private ModelRoleBindingDto ResolveTierBinding(
        ModelTier tier,
        string profile,
        bool hasCloudIntoChat,
        List<ModelProviderStatusDto> cloudStatuses,
        LocalDiscoverySnapshot? local,
        bool ollamaConfigured,
        bool llamaConfigured,
        List<ModelProviderStatusDto> allProviders)
    {
        var configured = State.TierBindings.TryGetValue(tier, out var explicitId) && !string.IsNullOrWhiteSpace(explicitId)
            ? explicitId.Trim()
            : "auto";

        if (!string.Equals(configured, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var match = allProviders.SelectMany(p => p.Models.Select(m => (Provider: p, Model: m)))
                .FirstOrDefault(x => string.Equals(x.Model.ModelId, configured, StringComparison.OrdinalIgnoreCase));
            if (match.Model is not null)
            {
                return new ModelRoleBindingDto(tier, configured, match.Model.ModelId, match.Model.DisplayName, match.Provider.DisplayName, true);
            }

            return new ModelRoleBindingDto(tier, configured, configured, configured, InferEngineLabel(configured), true);
        }

        var preferLocal = string.Equals(profile, "local-first", StringComparison.OrdinalIgnoreCase);
        if (preferLocal)
        {
            if (TryPickLocal(tier, local, ollamaConfigured, llamaConfigured) is { } localPick)
            {
                return localPick;
            }

            if (TryPickCloud(tier, hasCloudIntoChat, cloudStatuses) is { } cloudFallback)
            {
                return cloudFallback;
            }
        }
        else
        {
            if (TryPickCloud(tier, hasCloudIntoChat, cloudStatuses) is { } cloudPick)
            {
                return cloudPick;
            }

            if (TryPickLocal(tier, local, ollamaConfigured, llamaConfigured) is { } localFallback)
            {
                return localFallback;
            }
        }

        return new ModelRoleBindingDto(tier, "auto", string.Empty, "Not configured", "None", false);
    }

    private ModelRoleBindingDto? TryPickLocal(
        ModelTier tier,
        LocalDiscoverySnapshot? local,
        bool ollamaConfigured,
        bool llamaConfigured)
    {
        if (ollamaConfigured && local is { Ollama.Models.Length: > 0 })
        {
            var chosen = tier == ModelTier.Light ? local.Ollama.Models[^1] : local.Ollama.Models[0];
            return new ModelRoleBindingDto(tier, "auto", chosen.ModelId, chosen.DisplayName, "Ollama", true);
        }

        if (llamaConfigured && local is { LlamaCpp.Models.Length: > 0 })
        {
            var chosen = tier == ModelTier.Light ? local.LlamaCpp.Models[^1] : local.LlamaCpp.Models[0];
            return new ModelRoleBindingDto(tier, "auto", chosen.ModelId, chosen.DisplayName, "Local", true);
        }

        if (ollamaConfigured)
        {
            var fallback = FallbackOllamaModels[0];
            return new ModelRoleBindingDto(tier, "auto", fallback.ModelId, fallback.DisplayName, "Ollama", true);
        }

        return null;
    }

    private ModelRoleBindingDto? TryPickCloud(
        ModelTier tier,
        bool hasCloudIntoChat,
        List<ModelProviderStatusDto> cloudStatuses)
    {
        if (hasCloudIntoChat)
        {
            var model = tier == ModelTier.Hard
                ? (string.IsNullOrWhiteSpace(options?.Value.IntoChatDeepModel) ? "gemini-2.5-pro" : options.Value.IntoChatDeepModel.Trim())
                : (string.IsNullOrWhiteSpace(options?.Value.IntoChatFastModel) ? "gemini-2.5-flash" : options.Value.IntoChatFastModel.Trim());
            return new ModelRoleBindingDto(tier, "auto", model, model, "IntoChat Cloud", true);
        }

        foreach (var provider in cloudStatuses.Where(static p => p.IsConfigured))
        {
            var model = provider.ProviderId switch
            {
                "anthropic" => tier == ModelTier.Hard ? "claude-opus-4-6" : "claude-sonnet-4-6",
                "openai" => tier == ModelTier.Light ? "gpt-4.1-mini" : "gpt-4.1",
                "google" => tier == ModelTier.Hard ? "gemini-2.5-pro" : "gemini-2.5-flash",
                "openrouter" => tier == ModelTier.Hard ? "anthropic/claude-sonnet-4.5" : "openrouter/auto",
                _ => provider.Models.FirstOrDefault()?.ModelId ?? string.Empty,
            };
            if (!string.IsNullOrEmpty(model))
            {
                return new ModelRoleBindingDto(tier, "auto", model, model, provider.DisplayName, true);
            }
        }

        return null;
    }

    private bool ResolveOllamaConfigured(LocalDiscoverySnapshot? local)
    {
        if (State.ProviderOverrides.TryGetValue("ollama", out var overridden))
        {
            return overridden;
        }

        if (options?.Value.OllamaEndpoint is not null)
        {
            return true;
        }

        return local is { Ollama.IsAvailable: true, Ollama.Models.Length: > 0 };
    }

    private bool ResolveLlamaConfigured(LocalDiscoverySnapshot? local)
    {
        if (State.ProviderOverrides.TryGetValue("llamacpp", out var overridden))
        {
            return overridden;
        }

        return local is { LlamaCpp.IsAvailable: true, LlamaCpp.Models.Length: > 0 };
    }

    private async Task<bool> HasDedicatedIntoChatCloudAsync(CancellationToken ct)
    {
        if (State.ProviderOverrides.TryGetValue("intochat", out var overridden))
        {
            return overridden;
        }

        if (options?.Value.IntoChatEndpoint is not null)
        {
            return true;
        }

        if (secretStatus is null)
        {
            return false;
        }

        try
        {
            return await secretStatus.IsConfiguredAsync(Id.Brain, "provider.intochat.api_key", ct);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private async Task<bool> IsCloudProviderConfiguredAsync(ProviderTemplate tpl, CancellationToken ct)
    {
        if (State.ProviderOverrides.TryGetValue(tpl.Id, out var overridden))
        {
            return overridden;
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

    private static string NormalizeProfile(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "local-first" => "local-first",
        "frontier" => "frontier",
        _ => "balanced",
    };

    private static string InferEngineLabel(string modelId)
    {
        if (modelId.StartsWith("ollama/", StringComparison.OrdinalIgnoreCase)) { return "Ollama"; }
        if (modelId.StartsWith("llamacpp/", StringComparison.OrdinalIgnoreCase)) { return "Local"; }
        if (modelId.StartsWith("claude", StringComparison.OrdinalIgnoreCase)) { return "Anthropic"; }
        if (modelId.StartsWith("gpt", StringComparison.OrdinalIgnoreCase)) { return "OpenAI"; }
        if (modelId.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)) { return "Google"; }
        return "Cloud";
    }

    private static ModelCard[] DefaultModels() =>
    [
        new ModelCard(new ModelId("claude-sonnet-4-6"), AiProvider.Anthropic, "Claude Sonnet 4.6", "Claude", Where.Cloud, Abilities.Text | Abilities.Tools, Tier.Balanced),
        new ModelCard(new ModelId("gemini-2.5-flash"), AiProvider.Google, "Gemini 2.5 Flash", "Gemini", Where.Cloud, Abilities.Text | Abilities.Tools | Abilities.Vision, Tier.Fast),
    ];
}
