using System.Diagnostics;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.AI.Manifests;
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
    // Id(1) retired (previously Dictionary<ModelRole, string> RoleDefaults) — never reuse slot 1.
    [Id(2)] public string SelectedRouterModelId { get; set; } = "auto";
    [Id(3)] public Dictionary<string, bool> ProviderOverrides { get; set; } = [];
    // Id(4) retired (previously Dictionary<ModelTier, string>) — never reuse slot 4.
    [Id(5)] public string RoutingProfile { get; set; } = "local-first";
    [Id(6)] public Dictionary<ModelRole, string> RoleBindings { get; set; } = [];
    [Id(7)] public RoutingProfile Profile { get; set; } = Sdk.AI.RoutingProfile.LocalFirst;
    [Id(8)] public List<ModelManifest> CustomManifests { get; set; } = [];
    [Id(9)] public string? OpenAiBaseUrl { get; set; }
    [Id(10)] public string? IntoChatBaseUrl { get; set; }
}

[GrainType(IModelRegistry.TypeName)]
internal sealed class ModelRegistry(
    [PersistentState("model-catalog", "brain-state")] IPersistentState<ModelCatalogState> state,
    TimeProvider clock,
    IntoChat.Sdk.Sandbox.Hosting.SovereignHome home,
    ISecretStatus? secretStatus = null,
    IOptions<AssistantOptions>? options = null,
    ILocalInferenceDiscovery? discovery = null,
    AntigravityCliDiscovery? antigravity = null,
    OpenAiModelDiscovery? openAiDiscovery = null,
    IntoChatClusterDiscovery? clusterDiscovery = null)
    : Neuron<ModelCatalogState>(state), IModelRegistry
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
            new("gpt-5", "GPT-5", "Flagship reasoning, coding & tools") { Tags = ["OpenAI", "Reasoning"] },
            new("gpt-5-mini", "GPT-5 Mini", "Fast everyday cloud model") { Tags = ["OpenAI", "Fast"] },
            new("gpt-4.1", "GPT-4.1", "General reasoning & structured tools") { Tags = ["OpenAI"] },
            new("gpt-4.1-mini", "GPT-4.1 Mini", "Low-latency everyday replies") { Tags = ["OpenAI", "Fast"] },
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

    private const string AntigravityProviderId = "antigravity";

    private AiEnterprisePolicy EffectivePolicy => options?.Value.GetEffectiveEnterprisePolicy() ?? new AiEnterprisePolicy();

    public async Task<ModelRegistrySnapshot> ReadAsync(CancellationToken ct = default)
    {
        var router = await BuildRouterSnapshotAsync(forceRefreshDiscovery: false, ct);
        ModelCard[] models = [.. (State.Models.Count > 0 ? State.Models : KnownModels.All).Where(c => CommandLineProviders.IsShown(c, options?.Value))];
        var profile = RoutingProfiles.Parse(State.RoutingProfile);
        var manifests = await ListManifestsAsync(ct);
        return new ModelRegistrySnapshot(models, profile, router.RoleBindings ?? [], clock.GetUtcNow(), manifests);
    }

    public Task<ModelManifest[]> ListManifestsAsync(CancellationToken ct = default)
    {
        var policy = EffectivePolicy;
        var combined = new List<ModelManifest>(OfficialModelCatalog.Filter(policy));
        var seen = new HashSet<string>(combined.Select(static m => m.Id.Value), StringComparer.OrdinalIgnoreCase);

        foreach (var custom in State.CustomManifests)
        {
            if ((!policy.IsActive || policy.IsModelAllowed(custom)) && seen.Add(custom.Id.Value))
            {
                combined.Add(custom);
            }
        }

        var verified = new List<ModelManifest>(combined.Count);
        foreach (var manifest in combined)
        {
            if (OfficialModelCatalog.TryVerifyManifest(manifest, out _))
            {
                verified.Add(manifest);
            }
        }

        return Task.FromResult(verified.ToArray());
    }

    public async Task RegisterManifestAsync(ModelManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (!OfficialModelCatalog.TryVerifyManifest(manifest, out var error))
        {
            throw new InvalidOperationException(error ?? $"Manifest '{manifest.Id}' failed supply-chain verification.");
        }

        State.CustomManifests.RemoveAll(m => string.Equals(m.Id.Value, manifest.Id.Value, StringComparison.OrdinalIgnoreCase));
        State.CustomManifests.Add(manifest);
        await Save(State, []);
    }

    public async Task<ResolvedRoute> ResolveAsync(
        ModelRole role,
        ModelAbilities required,
        int minContextTokens = 16_384,
        CancellationToken ct = default)
    {
        var profile = RoutingProfiles.Parse(State.RoutingProfile);
        var policy = EffectivePolicy;
        var router = await BuildRouterSnapshotAsync(forceRefreshDiscovery: false, ct);

        if (State.RoleBindings.TryGetValue(role, out var explicitId)
            && !string.IsNullOrWhiteSpace(explicitId)
            && !string.Equals(explicitId, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var explicitCard = KnownModels.Find(explicitId);
            if (!policy.IsActive || policy.IsModelIdAllowed(explicitId, explicitCard))
            {
                var runtime = InferRuntimeId(explicitId, explicitCard);
                var route = new ResolvedRoute(
                    role,
                    new ModelId(explicitId),
                    runtime,
                    explicitCard?.Can ?? (required == ModelAbilities.None ? RoleNeeds.Of(role) : required),
                    Math.Max(minContextTokens, explicitCard?.ContextWindowTokens ?? 32_768),
                    IsLocalRuntime(runtime),
                    explicitCard?.Name ?? explicitId);
                RecordRouteResolved(route, profile);
                return route;
            }
        }

        var existingBinding = router.RoleBindings?.FirstOrDefault(b => b.Role == role && b.IsReady);
        if (existingBinding is not null && !string.IsNullOrWhiteSpace(existingBinding.ResolvedModelId))
        {
            var card = KnownModels.Find(existingBinding.ResolvedModelId);
            if (!policy.IsActive || policy.IsModelIdAllowed(existingBinding.ResolvedModelId, card))
            {
                var runtime = InferRuntimeId(existingBinding.ResolvedModelId, card);
                var abilities = card?.Can ?? (required == ModelAbilities.None ? RoleNeeds.Of(role) : required);
                if ((abilities & required) == required)
                {
                    var route = new ResolvedRoute(
                        role,
                        new ModelId(existingBinding.ResolvedModelId),
                        runtime,
                        abilities,
                        Math.Max(minContextTokens, card?.ContextWindowTokens ?? 32_768),
                        IsLocalRuntime(runtime),
                        existingBinding.ResolvedDisplayName);
                    RecordRouteResolved(route, profile);
                    return route;
                }
            }
        }

        var preferLocal = profile is Sdk.AI.RoutingProfile.LocalOnly or Sdk.AI.RoutingProfile.LocalFirst;
        var map = preferLocal ? KnownModels.Defaults.Device : KnownModels.Defaults.Cloud;
        var fallbackMap = preferLocal ? KnownModels.Defaults.Cloud : KnownModels.Defaults.Device;
        var defaultId = map.TryGetValue(role, out var primary)
            ? primary
            : fallbackMap.TryGetValue(role, out var secondary)
                ? secondary
                : KnownModels.Lfm317BUncensored.Id;

        var defaultCard = KnownModels.Find(defaultId.Value);
        if (policy.IsActive && !policy.IsModelIdAllowed(defaultId.Value, defaultCard))
        {
            var tierDefaults = HardwareTierSelector.SelectDefaultManifests(
                new HardwareCapabilityProfile(16L * 1024 * 1024 * 1024, 0, 64L * 1024 * 1024 * 1024, [Accelerator.Cpu]),
                policy);
            if (tierDefaults.TryGetValue(role, out var replacement))
            {
                var replacedRoute = new ResolvedRoute(
                    role,
                    replacement.Id,
                    replacement.PreferredRuntime,
                    replacement.Abilities | RoleNeeds.Of(role) | required,
                    Math.Max(minContextTokens, replacement.MaxContextTokens),
                    IsLocalRuntime(replacement.PreferredRuntime),
                    replacement.DisplayName);
                RecordRouteResolved(replacedRoute, profile);
                return replacedRoute;
            }
        }

        var defaultRuntime = InferRuntimeId(defaultId.Value, defaultCard);
        var resolved = new ResolvedRoute(
            role,
            defaultId,
            defaultRuntime,
            (defaultCard?.Can ?? ModelAbilities.None) | RoleNeeds.Of(role) | required,
            Math.Max(minContextTokens, defaultCard?.ContextWindowTokens ?? 32_768),
            IsLocalRuntime(defaultRuntime),
            defaultCard?.Name ?? defaultId.Value);
        RecordRouteResolved(resolved, profile);
        return resolved;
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

    public async Task<ProviderRouterSnapshotDto> BindRoleAsync(ModelRole role, ModelId? modelId, CancellationToken ct = default)
    {
        var normalized = modelId is null || string.IsNullOrWhiteSpace(modelId.Value.Value) || string.Equals(modelId.Value.Value.Trim(), "auto", StringComparison.OrdinalIgnoreCase)
            ? "auto"
            : modelId.Value.Value.Trim();

        if (!string.Equals(normalized, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var policy = EffectivePolicy;
            if (policy.IsActive && !policy.IsModelIdAllowed(normalized, KnownModels.Find(normalized)))
            {
                throw new InvalidOperationException($"enterprise_policy_blocked: Model '{normalized}' is not permitted by IntoChatOS:AI:EnterprisePolicy.");
            }
        }

        State.RoleBindings[role] = normalized;
        await Save(State, []);
        return await BuildRouterSnapshotAsync(forceRefreshDiscovery: false, ct);
    }

    public async Task<ProviderRouterSnapshotDto> SetProfileAsync(RoutingProfile profile, CancellationToken ct = default)
    {
        State.Profile = profile;
        State.RoutingProfile = RoutingProfiles.ToWire(profile);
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

    public async Task<ProviderRouterSnapshotDto> SetIntoChatEndpointAsync(string? endpointUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(endpointUrl))
        {
            State.IntoChatBaseUrl = null;
        }
        else
        {
            if (!Uri.TryCreate(endpointUrl.Trim(), UriKind.Absolute, out var parsed)
                || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            {
                throw new ArgumentException("IntoChat server URL must be a valid http:// or https:// URI.", nameof(endpointUrl));
            }

            State.IntoChatBaseUrl = parsed.AbsoluteUri.TrimEnd('/');
        }

        await Save(State, []);
        SparkClusterStore.Save(
            home.RootPath,
            string.IsNullOrWhiteSpace(State.IntoChatBaseUrl) ? null : new Uri(State.IntoChatBaseUrl),
            clock: TimeProvider.System);
        clusterDiscovery?.Invalidate();
        return await BuildRouterSnapshotAsync(forceRefreshDiscovery: true, ct);
    }

    public async Task<ProviderRouterSnapshotDto> SetOpenAiEndpointAsync(string? endpointUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(endpointUrl))
        {
            State.OpenAiBaseUrl = null;
        }
        else
        {
            if (!Uri.TryCreate(endpointUrl.Trim(), UriKind.Absolute, out var parsed)
                || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            {
                throw new ArgumentException("OpenAI-compatible server URL must be a valid http:// or https:// URI.", nameof(endpointUrl));
            }

            State.OpenAiBaseUrl = parsed.AbsoluteUri.TrimEnd('/');
        }

        await Save(State, []);
        return await BuildRouterSnapshotAsync(forceRefreshDiscovery: true, ct);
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

        var medium = snapshot.RoleBindings?.FirstOrDefault(b => b.Role == ModelRole.Medium);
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
            $"No AI engine detected. Start Ollama, add a GGUF under {Path.Combine(home.RootPath, "models", "llama-cpp")}, or connect a cloud API key.",
            null,
            latencyMs);
    }

    private Uri? ResolveEffectiveIntoChatEndpoint()
        => !string.IsNullOrWhiteSpace(State.IntoChatBaseUrl) && Uri.TryCreate(State.IntoChatBaseUrl, UriKind.Absolute, out var parsed)
            ? parsed
            : options?.Value.IntoChatEndpoint ?? SparkClusterStore.TryResolveStoredEndpoint(home.RootPath);

    private async Task<ProviderRouterSnapshotDto> BuildRouterSnapshotAsync(bool forceRefreshDiscovery, CancellationToken ct)
    {
        var policy = EffectivePolicy;
        var effectiveIntoChatEndpoint = ResolveEffectiveIntoChatEndpoint();

        Task<LocalDiscoverySnapshot?> localTask = discovery is not null
            ? ReadLocalOrNullAsync(discovery, forceRefreshDiscovery, ct)
            : Task.FromResult<LocalDiscoverySnapshot?>(null);

        Task<AntigravityDiscoverySnapshot?> agyTask = antigravity is not null && CommandLineProviders.AreOn(options?.Value)
            ? ReadAntigravityOrNullAsync(antigravity, forceRefreshDiscovery, ct)
            : Task.FromResult<AntigravityDiscoverySnapshot?>(null);

        Task<IntoChatClusterSnapshot?> clusterTask = clusterDiscovery is not null
            ? ReadClusterOrNullAsync(clusterDiscovery, effectiveIntoChatEndpoint, forceRefreshDiscovery, ct)
            : Task.FromResult<IntoChatClusterSnapshot?>(null);

        var configuredFlags = await Task.WhenAll(
            CloudTemplates.Select(tpl => IsCloudProviderConfiguredAsync(tpl, ct)));

        var cloudStatuses = new List<ModelProviderStatusDto>(CloudTemplates.Length);
        var openAiConfigured = false;
        for (var i = 0; i < CloudTemplates.Length; i++)
        {
            var tpl = CloudTemplates[i];
            var configured = configuredFlags[i];
            if (string.Equals(tpl.Id, "openai", StringComparison.OrdinalIgnoreCase))
            {
                openAiConfigured = configured;
            }

            cloudStatuses.Add(new ModelProviderStatusDto(
                ProviderId: tpl.Id,
                DisplayName: tpl.DisplayName,
                BrandAsset: tpl.BrandAsset,
                IsConfigured: configured,
                IsLocal: false,
                Models: tpl.Models)
            {
                AuthMode = configured ? "api-key" : null,
                StatusDetail = configured ? "Connected · PIN-Vault" : "Connect API key",
            });
        }

        Uri? customOpenAiUri = !string.IsNullOrWhiteSpace(State.OpenAiBaseUrl) && Uri.TryCreate(State.OpenAiBaseUrl, UriKind.Absolute, out var parsedOpenAi)
            ? parsedOpenAi
            : options?.Value.OpenAiEndpoint;
        Task<ModelDescriptorDto[]?> openAiModelsTask = openAiConfigured && openAiDiscovery is not null
            ? ReadOpenAiModelsOrNullAsync(openAiDiscovery, customOpenAiUri, forceRefreshDiscovery, ct)
            : Task.FromResult<ModelDescriptorDto[]?>(null);

        await Task.WhenAll(localTask, agyTask, openAiModelsTask, clusterTask);

        var local = await localTask;
        var agy = await agyTask;
        var liveOpenAiModels = await openAiModelsTask;
        var cluster = await clusterTask;
        var ollamaModels = local is { Ollama.Models.Length: > 0 }
            ? local.Ollama.Models.Where(IsChatCapable).ToArray()
            : [];
        var ollamaConfigured = ResolveOllamaConfigured(local);
        var ollamaStatus = new ModelProviderStatusDto(
            ProviderId: "ollama",
            DisplayName: "Ollama Local",
            BrandAsset: "assets/icons/svg/ollama.svg",
            IsConfigured: ollamaConfigured,
            IsLocal: true,
            Models: ollamaModels)
        {
            StatusDetail = ollamaConfigured && ollamaModels.Length > 0
                ? $"{ollamaModels.Length} local model(s)"
                : local is { Ollama.IsAvailable: true } ? "No models installed" : "Not running",
        };

        var llamaModels = local is { LlamaCpp.Models.Length: > 0 }
            ? local.LlamaCpp.Models
            : [];
        var llamaConfigured = ResolveLlamaConfigured(local);

        var sparkConnected = cluster is { IsReachable: true };
        var preferSpark = sparkConnected && (options?.Value.PreferPrivateIntoChatServer ?? true);
        var hasCloudIntoChat = await HasDedicatedIntoChatCloudAsync(ct);

        if (agy is { IsSignedIn: true, Models.Length: > 0 })
        {
            // Last in the list, so Auto picks a connected API key first.
            cloudStatuses.Add(new ModelProviderStatusDto(
                ProviderId: AntigravityProviderId,
                DisplayName: "Antigravity",
                BrandAsset: "assets/icons/svg/google.svg",
                IsConfigured: true,
                IsLocal: false,
                Models: agy.Models)
            {
                AuthMode = "antigravity-cli",
                StatusDetail = agy.StatusDetail,
            });
        }

        if (liveOpenAiModels is { Length: > 0 })
        {
            // A custom server may list any id. A choice is saved by id alone, so an id that another provider
            // or an IntoChat route owns stays there.
            var oIdx = cloudStatuses.FindIndex(static p => string.Equals(p.ProviderId, "openai", StringComparison.OrdinalIgnoreCase));
            var taken = cloudStatuses.Where((_, i) => i != oIdx).SelectMany(static p => p.Models)
                .Concat(ollamaModels)
                .Concat(llamaModels)
                .Select(static m => m.ModelId)
                .Concat(cluster?.DiscoveredModelIds ?? [])
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            ModelDescriptorDto[] own = [.. liveOpenAiModels.Where(m => !taken.Contains(m.ModelId) && !IsRoute(m.ModelId) && KnownModels.CommandLineId(m.ModelId) is null)];
            cloudStatuses[oIdx] = cloudStatuses[oIdx] with
            {
                Models = own,
                StatusDetail = $"Connected · {own.Length} models",
            };
        }

        var anyCloud = hasCloudIntoChat || cloudStatuses.Any(static p => p.IsConfigured);
        var anyLocal = sparkConnected || (ollamaConfigured && ollamaModels.Length > 0) || llamaConfigured;
        var anyReady = anyCloud || anyLocal;

        var profile = RoutingProfiles.ToWire(RoutingProfiles.Parse(State.RoutingProfile));
        var allProvidersForLookup = new List<ModelProviderStatusDto>(cloudStatuses) { ollamaStatus };
        if (llamaConfigured || llamaModels.Length > 0)
        {
            allProvidersForLookup.Add(new ModelProviderStatusDto(
                ProviderId: "llamacpp",
                DisplayName: "On-Device Local",
                BrandAsset: "assets/icons/svg/intochat.svg",
                IsConfigured: llamaConfigured,
                IsLocal: true,
                Models: llamaModels)
            {
                StatusDetail = llamaModels.Length > 0 ? $"{llamaModels.Length} GGUF ready" : "On-demand",
            });
        }

        var lightBinding = ResolveRoleBinding(ModelRole.Light, profile, preferSpark, cluster, hasCloudIntoChat, cloudStatuses, local, ollamaConfigured, llamaConfigured, allProvidersForLookup);
        var mediumBinding = ResolveRoleBinding(ModelRole.Medium, profile, preferSpark, cluster, hasCloudIntoChat, cloudStatuses, local, ollamaConfigured, llamaConfigured, allProvidersForLookup);
        var hardBinding = ResolveRoleBinding(ModelRole.Hard, profile, preferSpark, cluster, hasCloudIntoChat, cloudStatuses, local, ollamaConfigured, llamaConfigured, allProvidersForLookup);
        var visionBinding = ResolveRoleBinding(ModelRole.Vision, profile, preferSpark, cluster, hasCloudIntoChat, cloudStatuses, local, ollamaConfigured, llamaConfigured, allProvidersForLookup);
        ModelRoleBindingDto[] roleBindings = [lightBinding, mediumBinding, hardBinding, visionBinding];

        var activeRouteSummary = mediumBinding.IsReady
            ? $"Auto · {mediumBinding.EngineLabel} {mediumBinding.ResolvedDisplayName}"
            : "No AI engine configured";

        var intoChatModels = new List<ModelDescriptorDto>
        {
            new("intochat/auto", "IntoChat Auto", activeRouteSummary) { Tags = ["Auto"] },
            new("intochat/spark", "IntoChat Fast", lightBinding.IsReady ? $"Fast · {lightBinding.ResolvedDisplayName}" : "Fast titles & everyday chat") { Tags = ["Fast"] },
            new("intochat/deep", "IntoChat Deep", hardBinding.IsReady ? $"Deep · {hardBinding.ResolvedDisplayName}" : "Deep reasoning, coding & tools") { Tags = ["Reasoning"] },
        };

        if (sparkConnected && !policy.DisallowUncensoredModels)
        {
            intoChatModels.Add(new(
                "intochat/uncensored",
                "IntoChat Uncensored",
                "Muse Glimmer 1.5 Uncensored (1M Multimodal · PGX Spark)")
            { Tags = ["Uncensored"] });
        }

        intoChatModels.Add(new(
            "intochat/vision",
            "IntoChat Vision",
            visionBinding.IsReady ? $"Vision · {visionBinding.ResolvedDisplayName}" : "Multimodal vision analysis")
        { Tags = ["Vision"] });

        if (cluster is { DiscoveredModelIds.Length: > 0 })
        {
            var seenIds = new HashSet<string>(intoChatModels.Select(static m => m.ModelId), StringComparer.OrdinalIgnoreCase);
            foreach (var cid in cluster.DiscoveredModelIds)
            {
                if (policy.DisallowUncensoredModels && cid.Contains("uncensored", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (seenIds.Add(cid))
                {
                    var card = KnownModels.Find(cid);
                    string[]? declaredCaps = null;
                    cluster.ModelCapabilities?.TryGetValue(cid, out declaredCaps);

                    intoChatModels.Add(new ModelDescriptorDto(
                        cid,
                        card?.Name ?? cid,
                        card is { IsUncensored: true } ? "PGX Spark · Uncensored" : "PGX Spark Cluster",
                        IsLocal: true)
                    {
                        Tags = card is { IsUncensored: true } ? ["PGX Spark", "Uncensored"] : ["PGX Spark"],
                        Capabilities = declaredCaps,
                    });
                }
            }
        }

        var intoChatStatus = new ModelProviderStatusDto(
            ProviderId: "intochat",
            DisplayName: "IntoChat",
            BrandAsset: "assets/icons/svg/intochat.svg",
            IsConfigured: anyReady,
            IsLocal: !anyCloud && anyLocal,
            Models: [.. intoChatModels])
        {
            StatusDetail = sparkConnected
                ? (cluster?.ClusterSummary ?? "PGX Spark Connected")
                : anyReady
                    ? (anyLocal && anyCloud ? "Local + Cloud" : anyLocal ? "Local AI" : "Cloud AI")
                    : "Setup needed",
        };

        var allStatuses = new List<ModelProviderStatusDto>(allProvidersForLookup.Count + 1) { intoChatStatus };
        allStatuses.AddRange(allProvidersForLookup);

        var ordered = allStatuses
            .OrderBy(static p => p.ProviderId.ToLowerInvariant() switch
            {
                "intochat" => 0,
                "ollama" when p.IsConfigured => 1,
                "llamacpp" when p.IsConfigured => 2,
                "openai" when p.IsConfigured => 3,
                "openai" => 5,
                _ when p.IsConfigured => 4,
                "ollama" => 6,
                "llamacpp" => 7,
                _ => 8,
            })
            .ToArray();

        LocalRuntimeStatusDto[] localRuntimes = local is not null
            ? [local.Ollama, local.LlamaCpp]
            : [];

        var filteredModes = cluster?.Modes is { Length: > 0 } rawModes
            ? rawModes.Where(m => !policy.DisallowUncensoredModels || !m.IsUncensored).ToArray()
            : [];

        effectiveIntoChatEndpoint ??= cluster?.Endpoint;
        var resolvedVoiceWsUrl = cluster?.VoiceWsUrl?.ToString()
            ?? SparkClusterStore.TryResolveVoiceWsUri(home.RootPath, effectiveIntoChatEndpoint)?.ToString();

        var selected = string.IsNullOrWhiteSpace(State.SelectedRouterModelId) ? "auto" : KnownModels.CommandLineId(State.SelectedRouterModelId) ?? State.SelectedRouterModelId;
        return new ProviderRouterSnapshotDto(
            SelectedModelId: selected,
            Providers: ordered,
            ActiveRouteSummary: activeRouteSummary,
            RoleBindings: roleBindings,
            LocalRuntimes: localRuntimes,
            RoutingProfile: profile)
        {
            IntoChatEndpoint = effectiveIntoChatEndpoint?.ToString().TrimEnd('/'),
            AvailableModes = filteredModes,
            ClusterSummary = cluster?.ClusterSummary,
            ClusterState = cluster?.State,
            VoiceWsUrl = resolvedVoiceWsUrl,
            OpenAiEndpoint = customOpenAiUri?.AbsoluteUri,
        };
    }

    private ModelRoleBindingDto ResolveRoleBinding(
        ModelRole role,
        string profile,
        bool preferSpark,
        IntoChatClusterSnapshot? cluster,
        bool hasCloudIntoChat,
        List<ModelProviderStatusDto> cloudStatuses,
        LocalDiscoverySnapshot? local,
        bool ollamaConfigured,
        bool llamaConfigured,
        List<ModelProviderStatusDto> allProviders)
    {
        var configured = State.RoleBindings.TryGetValue(role, out var explicitId) && !string.IsNullOrWhiteSpace(explicitId)
            ? explicitId.Trim()
            : "auto";

        if (!string.Equals(configured, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var commandLineId = KnownModels.CommandLineId(configured);
            configured = commandLineId ?? configured;
            var match = allProviders.SelectMany(p => p.Models.Select(m => (Provider: p, Model: m)))
                .FirstOrDefault(x => string.Equals(x.Model.ModelId, configured, StringComparison.OrdinalIgnoreCase));
            if (match.Model is not null)
            {
                return new ModelRoleBindingDto(role, configured, match.Model.ModelId, match.Model.DisplayName, match.Provider.DisplayName, true);
            }

            return new ModelRoleBindingDto(role, configured, configured, configured, InferEngineLabel(configured), IsReady: commandLineId is null);
        }

        if (preferSpark && TryPickSpark(role, cluster) is { } sparkPick)
        {
            return sparkPick;
        }

        if (string.Equals(profile, "local-only", StringComparison.OrdinalIgnoreCase))
        {
            return TryPickLocal(role, local, ollamaConfigured, llamaConfigured)
                ?? new ModelRoleBindingDto(role, "auto", string.Empty, "Not configured", "None", false);
        }

        var preferLocal = string.Equals(profile, "local-first", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(profile, "balanced", StringComparison.OrdinalIgnoreCase) && role != ModelRole.Hard);

        if (preferLocal)
        {
            if (TryPickLocal(role, local, ollamaConfigured, llamaConfigured) is { } localPick)
            {
                return localPick;
            }

            if (TryPickCloud(role, hasCloudIntoChat, cloudStatuses) is { } cloudFallback)
            {
                return cloudFallback;
            }
        }
        else
        {
            if (TryPickCloud(role, hasCloudIntoChat, cloudStatuses) is { } cloudPick)
            {
                return cloudPick;
            }

            if (TryPickLocal(role, local, ollamaConfigured, llamaConfigured) is { } localFallback)
            {
                return localFallback;
            }
        }

        return new ModelRoleBindingDto(role, "auto", string.Empty, "Not configured", "None", false);
    }

    private ModelRoleBindingDto? TryPickSpark(ModelRole role, IntoChatClusterSnapshot? cluster)
    {
        if (cluster is not { IsReachable: true })
        {
            return null;
        }

        var ids = cluster.DiscoveredModelIds;
        var caps = cluster.ModelCapabilities;
        static bool HasCap(IReadOnlyDictionary<string, string[]>? map, string id, string cap)
            => map is not null && map.TryGetValue(id, out var arr) && arr.Contains(cap, StringComparer.OrdinalIgnoreCase);

        static bool IsSparkChatModel(IReadOnlyDictionary<string, string[]>? map, string id)
        {
            if (map is not null && map.TryGetValue(id, out var arr) && arr.Length > 0)
            {
                return arr.Contains("chat", StringComparer.OrdinalIgnoreCase)
                    || arr.Contains("completion", StringComparer.OrdinalIgnoreCase)
                    || arr.Contains("vision", StringComparer.OrdinalIgnoreCase);
            }

            return !string.Equals(id, "flux-schnell", StringComparison.OrdinalIgnoreCase)
                && !id.Contains("personaplex", StringComparison.OrdinalIgnoreCase);
        }

        var chatIds = ids.Where(id => IsSparkChatModel(caps, id)).ToArray();
        var deepTarget = string.IsNullOrWhiteSpace(options?.Value.IntoChatDeepModel)
            || string.Equals(options.Value.IntoChatDeepModel, "gemini-2.5-pro", StringComparison.OrdinalIgnoreCase)
            ? "deepseek-v4-flash"
            : options.Value.IntoChatDeepModel.Trim();
        var medTarget = string.IsNullOrWhiteSpace(options?.Value.IntoChatMediumModel)
            ? "deepseek-v4-flash"
            : options.Value.IntoChatMediumModel.Trim();
        var visionTarget = string.IsNullOrWhiteSpace(options?.Value.IntoChatVisionModel)
            ? "muse-glimmer-1.5-uncensored"
            : options.Value.IntoChatVisionModel.Trim();

        var chosen = role switch
        {
            ModelRole.Vision => chatIds.FirstOrDefault(id => string.Equals(id, visionTarget, StringComparison.OrdinalIgnoreCase))
                ?? chatIds.FirstOrDefault(id => HasCap(caps, id, "vision"))
                ?? chatIds.FirstOrDefault(static id => id.Contains("muse", StringComparison.OrdinalIgnoreCase)),
            ModelRole.Hard => chatIds.FirstOrDefault(id => string.Equals(id, deepTarget, StringComparison.OrdinalIgnoreCase))
                ?? chatIds.FirstOrDefault(id => HasCap(caps, id, "reasoning"))
                ?? chatIds.FirstOrDefault(static id => id.Contains("deepseek", StringComparison.OrdinalIgnoreCase)),
            _ => chatIds.FirstOrDefault(id => string.Equals(id, medTarget, StringComparison.OrdinalIgnoreCase))
                ?? chatIds.FirstOrDefault(id => HasCap(caps, id, "chat"))
                ?? chatIds.FirstOrDefault(),
        };

        if (string.IsNullOrWhiteSpace(chosen))
        {
            return null;
        }

        var displayName = KnownModels.Find(chosen)?.Name ?? chosen;
        return new ModelRoleBindingDto(role, "auto", chosen, displayName, "IntoChat Spark", true);
    }

    private ModelRoleBindingDto? TryPickLocal(
        ModelRole role,
        LocalDiscoverySnapshot? local,
        bool ollamaConfigured,
        bool llamaConfigured)
    {
        var pool = new List<(ModelDescriptorDto Model, string Engine, int Rank)>();
        if (ollamaConfigured && local is { Ollama.Models.Length: > 0 })
        {
            for (var i = 0; i < local.Ollama.Models.Length; i++)
            {
                var candidate = local.Ollama.Models[i];
                if (!IsChatCapable(candidate))
                {
                    continue;
                }

                pool.Add((candidate, "Ollama", EstimateModelRank(candidate, isOllama: true)));
            }
        }

        if (llamaConfigured && local is { LlamaCpp.Models.Length: > 0 })
        {
            for (var i = 0; i < local.LlamaCpp.Models.Length; i++)
            {
                pool.Add((local.LlamaCpp.Models[i], "Local", EstimateModelRank(local.LlamaCpp.Models[i], isOllama: false)));
            }
        }

        if (pool.Count == 0)
        {
            return null;
        }

        var ordered = pool.OrderByDescending(static x => x.Rank).ToArray();
        var chosen = role == ModelRole.Light ? ordered[^1] : ordered[0];
        return new ModelRoleBindingDto(role, "auto", chosen.Model.ModelId, chosen.Model.DisplayName, chosen.Engine, true);
    }

    private static bool IsRoute(string modelId)
        => modelId.StartsWith("intochat/", StringComparison.OrdinalIgnoreCase)
        || string.Equals(modelId, "auto", StringComparison.OrdinalIgnoreCase);

    private static bool IsChatCapable(ModelDescriptorDto model)
        => model.Capabilities is not { Length: > 0 }
        || model.HasCapability("completion")
        || model.HasCapability("vision")
        || model.HasCapability("chat");

    private static int EstimateModelRank(ModelDescriptorDto model, bool isOllama)
    {
        var text = $"{model.ModelId} {model.DisplayName} {model.Subtitle}".ToLowerInvariant();
        if (text.Contains("70b", StringComparison.Ordinal) || text.Contains("35b", StringComparison.Ordinal) || text.Contains("32b", StringComparison.Ordinal)) { return 500 + (isOllama ? 10 : 0); }
        if (text.Contains("14b", StringComparison.Ordinal) || text.Contains("15b", StringComparison.Ordinal)) { return 400 + (isOllama ? 10 : 0); }
        if (text.Contains("8b", StringComparison.Ordinal) || text.Contains("7b", StringComparison.Ordinal)) { return 300 + (isOllama ? 10 : 0); }
        if (text.Contains("3b", StringComparison.Ordinal) || text.Contains("4b", StringComparison.Ordinal)) { return 200 + (isOllama ? 10 : 0); }
        if (text.Contains("1.7b", StringComparison.Ordinal) || text.Contains("1b", StringComparison.Ordinal) || text.Contains("mini", StringComparison.Ordinal)) { return 100 + (isOllama ? 10 : 0); }
        return 250 + (isOllama ? 10 : 0);
    }

    private ModelRoleBindingDto? TryPickCloud(
        ModelRole role,
        bool hasCloudIntoChat,
        List<ModelProviderStatusDto> cloudStatuses)
    {
        if (hasCloudIntoChat)
        {
            var model = role == ModelRole.Hard
                ? (string.IsNullOrWhiteSpace(options?.Value.IntoChatDeepModel) ? "gemini-2.5-pro" : options.Value.IntoChatDeepModel.Trim())
                : (string.IsNullOrWhiteSpace(options?.Value.IntoChatFastModel) ? "gemini-2.5-flash" : options.Value.IntoChatFastModel.Trim());
            return new ModelRoleBindingDto(role, "auto", model, model, "IntoChat Cloud", true);
        }

        foreach (var provider in cloudStatuses.Where(p => p.IsConfigured && (role != ModelRole.Vision || p.ProviderId != AntigravityProviderId)))
        {
            var model = provider.ProviderId switch
            {
                "anthropic" => role == ModelRole.Hard ? "claude-opus-4-6" : "claude-sonnet-4-6",
                "openai" => role == ModelRole.Light ? "gpt-4.1-mini" : "gpt-4.1",
                "google" => role == ModelRole.Hard ? "gemini-2.5-pro" : "gemini-2.5-flash",
                "openrouter" => role == ModelRole.Hard ? "anthropic/claude-sonnet-4.5" : "openrouter/auto",
                _ => provider.Models.FirstOrDefault()?.ModelId ?? string.Empty,
            };
            if (provider.ProviderId == "openai" && !provider.Models.Any(m => string.Equals(m.ModelId, model, StringComparison.OrdinalIgnoreCase)))
            {
                model = provider.Models.FirstOrDefault()?.ModelId ?? string.Empty;
            }

            if (!string.IsNullOrEmpty(model))
            {
                return new ModelRoleBindingDto(role, "auto", model, model, provider.DisplayName, true);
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

    private static void RecordRouteResolved(ResolvedRoute route, RoutingProfile profile)
        => IntoChatTelemetry.AiRouteResolved.Add(
            1,
            new KeyValuePair<string, object?>("role", route.Role.ToString()),
            new KeyValuePair<string, object?>("runtime", route.Runtime.Value),
            new KeyValuePair<string, object?>("profile", profile.ToString()));

    private static RuntimeId InferRuntimeId(string modelId, ModelCard? card)
    {
        if (modelId.StartsWith("ollama/", StringComparison.OrdinalIgnoreCase)) { return RuntimeId.Ollama; }
        if (modelId.StartsWith("llamacpp/", StringComparison.OrdinalIgnoreCase)) { return RuntimeId.LlamaCpp; }
        return card?.Provider switch
        {
            AiProvider.Ollama => RuntimeId.Ollama,
            AiProvider.LlamaCpp => RuntimeId.LlamaCpp,
            AiProvider.FoundryLocal => RuntimeId.FoundryLocal,
            AiProvider.SherpaOnnx => RuntimeId.OnnxInProcess,
            _ => RuntimeId.Cloud,
        };
    }

    private static bool IsLocalRuntime(RuntimeId runtime)
        => runtime != RuntimeId.Cloud;

    private static string InferEngineLabel(string modelId)
    {
        if (ProviderTable.CommandLineProviderOf(modelId) is { } commandLine) { return commandLine.DisplayName; }
        if (modelId.StartsWith("ollama/", StringComparison.OrdinalIgnoreCase)) { return "Ollama"; }
        if (modelId.StartsWith("llamacpp/", StringComparison.OrdinalIgnoreCase)) { return "Local"; }
        if (modelId.StartsWith("claude", StringComparison.OrdinalIgnoreCase)) { return "Anthropic"; }
        if (modelId.StartsWith("gpt", StringComparison.OrdinalIgnoreCase)) { return "OpenAI"; }
        if (modelId.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)) { return "Google"; }
        return "Cloud";
    }

    private static async Task<LocalDiscoverySnapshot?> ReadLocalOrNullAsync(ILocalInferenceDiscovery d, bool forceRefresh, CancellationToken ct)
        => await d.DiscoverAsync(ollamaEndpointOverride: null, forceRefresh: forceRefresh, ct: ct);

    private static async Task<AntigravityDiscoverySnapshot?> ReadAntigravityOrNullAsync(AntigravityCliDiscovery a, bool forceRefresh, CancellationToken ct)
        => await a.DiscoverAsync(forceRefresh, ct);

    private static async Task<ModelDescriptorDto[]?> ReadOpenAiModelsOrNullAsync(OpenAiModelDiscovery o, Uri? endpoint, bool forceRefresh, CancellationToken ct)
        => await o.DiscoverModelsAsync(endpoint, forceRefresh, ct);

    private static async Task<IntoChatClusterSnapshot?> ReadClusterOrNullAsync(IntoChatClusterDiscovery c, Uri? endpoint, bool forceRefresh, CancellationToken ct)
        => await c.DiscoverAsync(endpoint, forceRefresh, ct);
}
