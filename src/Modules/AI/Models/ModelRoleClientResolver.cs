using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Runtime;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Models;

internal static class ModelRoleClientResolver
{
    internal static async Task<ResolvedRoleClient> ResolveAsync(
        ModelCatalog catalog, BrainId? brain, ModelRole role, ModelSelection? explicitSelection, bool requiresTools,
        bool invokesTools, Action<FunctionInvokingChatClient>? configureFunctionInvocation, int? ollamaContextWindowTokens,
        bool rejectDowngradedThink, CancellationToken ct)
    {
        if (brain is { Value.Length: > 0 } ephemeralBrain && explicitSelection is null && role == ModelRole.Chat
            && catalog.Services.GetService<IBrainResidencyRegistry>() is { } residency && residency.TryGetEphemeral(ephemeralBrain.Value, out _))
        {
            if (await TryResolveEphemeralFastAsync(catalog, ephemeralBrain, requiresTools, invokesTools, configureFunctionInvocation, ollamaContextWindowTokens, ct).ConfigureAwait(false) is { } fastClient)
            {
                return fastClient;
            }
        }

        var resolved = await catalog.Decide(brain?.Value, role, explicitSelection, requiresTools, ct).ConfigureAwait(false);
        if (resolved.Provider == AiProvider.Host && !catalog.ClientBuilder.HasHostChatClient)
        {
            if (catalog.Services.GetService<IModelInference>() is { } fallback)
            {
                return await ResolveViaModelInferenceAsync(fallback, brain, explicitSelection, requiresTools, invokesTools, configureFunctionInvocation, ollamaContextWindowTokens, catalog.Logger, catalog.LoggerFactory, role, ct).ConfigureAwait(false);
            }
            throw new NoProviderConfiguredException($"No configured tool-capable AI model or local Ollama server is available for role '{role}'.");
        }

        GuardThinkDowngrade(rejectDowngradedThink, role, explicitSelection, resolved);
        return await BuildRoleClientAsync(catalog, brain, role, explicitSelection, requiresTools, resolved, invokesTools, configureFunctionInvocation, ollamaContextWindowTokens, ct).ConfigureAwait(false);
    }

    internal static async Task<ResolvedRoleClient> ResolveFromServicesAsync(
        IServiceProvider? services, BrainId? brain, ModelRole role, ModelSelection? explicitSelection, bool requiresTools,
        bool invokesTools, Action<FunctionInvokingChatClient>? configureFunctionInvocation, int? ollamaContextWindowTokens,
        bool rejectDowngradedThink, CancellationToken ct, ILogger<ModelCatalog>? logger, ILoggerFactory? loggerFactory)
    {
        var log = (ILogger?)logger ?? NullLogger<ModelCatalog>.Instance;
        var resolvedFactory = loggerFactory ?? NullLoggerFactory.Instance;
        if (services?.GetService<ModelCatalog>() is { } catalog)
        {
            try { return await catalog.ResolveRoleClientAsync(brain, role, explicitSelection, requiresTools, invokesTools, configureFunctionInvocation, ollamaContextWindowTokens, rejectDowngradedThink, ct).ConfigureAwait(false); }
            catch (Exception ex) when (!ct.IsCancellationRequested && !rejectDowngradedThink
                && (services.GetService<IChatClient>() is not null || services.GetService<IModelInference>() is not null)
                && ex is ArgumentException or InvalidOperationException or NotSupportedException or ProviderUnavailableException or NoProviderConfiguredException)
            {
                log.LogDebug(ex, "ModelCatalog resolution fell back to host test seam for role '{Role}'.", role);
            }
        }

        if (services?.GetService<IChatClient>() is { } hostChatClient)
        {
            return BuildHostFallbackClient(hostChatClient, explicitSelection, invokesTools, configureFunctionInvocation, resolvedFactory);
        }

        if (services?.GetService<IModelInference>() is { } inference)
        {
            return await ResolveViaModelInferenceAsync(inference, brain, explicitSelection, requiresTools, invokesTools, configureFunctionInvocation, ollamaContextWindowTokens, log, resolvedFactory, role, ct).ConfigureAwait(false);
        }

        throw new NoProviderConfiguredException($"No configured tool-capable AI model or local Ollama server is available for role '{role}'.");
    }

    internal static async Task<ResolvedRoleClient> BuildRoleClientAsync(
        ModelCatalog catalog, BrainId? brain, ModelRole role, ModelSelection? explicitSelection, bool requiresTools,
        ResolvedModel resolved, bool invokesTools, Action<FunctionInvokingChatClient>? configureFunctionInvocation,
        int? ollamaContextWindowTokens, CancellationToken ct)
    {
        var selection = ModelCatalog.ToSelection(resolved);
        ModelDescriptor desc;
        IChatClient client;

        if (catalog.Services.GetService<IModelInference>() is { } inference)
        {
            desc = await inference.Describe(selection, model: null, cancellationToken: ct, brainId: brain?.Value).ConfigureAwait(false);
            client = new InferenceChatClient(inference, selection, brain?.Value, ResolveOllamaContextWindow(resolved.Provider == AiProvider.Ollama, ollamaContextWindowTokens, desc));
        }
        else if (resolved.Provider == AiProvider.Device)
        {
            (resolved, selection, desc, client) = await BuildDeviceRoleClientAsync(catalog, brain, role, explicitSelection, requiresTools, resolved, selection, ct).ConfigureAwait(false);
        }
        else
        {
            (desc, client) = await BuildStandardRoleClientAsync(catalog, brain, resolved, ollamaContextWindowTokens, ct).ConfigureAwait(false);
        }

        if (invokesTools || configureFunctionInvocation is not null)
        {
            client = new ChatClientBuilder(client).UseFunctionInvocation(catalog.LoggerFactory, configureFunctionInvocation).Build();
        }
        return new ResolvedRoleClient(client, resolved, desc, selection);
    }

    private static async Task<ResolvedRoleClient?> TryResolveEphemeralFastAsync(
        ModelCatalog catalog, BrainId brain, bool requiresTools, bool invokesTools,
        Action<FunctionInvokingChatClient>? configureFunctionInvocation, int? ollamaContextWindowTokens, CancellationToken ct)
    {
        try
        {
            var fast = await catalog.Decide(brain.Value, ModelRole.Fast, null, requiresTools, ct).ConfigureAwait(false);
            if (fast.Provider != AiProvider.Host || catalog.ClientBuilder.HasHostChatClient)
            {
                return await BuildRoleClientAsync(catalog, brain, ModelRole.Fast, null, requiresTools, fast, invokesTools, configureFunctionInvocation, ollamaContextWindowTokens, ct).ConfigureAwait(false);
            }
        }
        catch (InvalidOperationException ex)
        {
            catalog.Logger.LogDebug(ex, "Fast model override skipped for ephemeral brain '{BrainId}'.", brain.Value);
        }

        return null;
    }

    private static void GuardThinkDowngrade(bool rejectDowngradedThink, ModelRole role, ModelSelection? explicitSelection, ResolvedModel resolved)
    {
        if (rejectDowngradedThink && role == ModelRole.Think && explicitSelection is null && resolved.Profile is null
            && KnownModels.Find(resolved.Model) is { Tier: not Tier.Deep } downgraded)
        {
            var expectedThink = KnownModels.Defaults.Device.TryGetValue(ModelRole.Think, out var thinkId) ? thinkId.Value : KnownModels.Qwen25Coder14B.Id.Value;
            throw new NoProviderConfiguredException(
                $"No Think/Deep model (such as '{expectedThink}') is available for coding; refusing to silently downgrade to '{downgraded.Id.Value}' ({downgraded.Tier} tier). Pull '{expectedThink}' in Ollama, configure a Think model, or set IntoChatOS:Coder:Model explicitly.");
        }
    }

    private static async Task<(ResolvedModel Resolved, ModelSelection? Selection, ModelDescriptor Desc, IChatClient Client)> BuildDeviceRoleClientAsync(
        ModelCatalog catalog, BrainId? brain, ModelRole role, ModelSelection? explicitSelection, bool requiresTools,
        ResolvedModel resolved, ModelSelection? selection, CancellationToken ct)
    {
        var (deviceClient, unavailableReason) = await catalog.TryCreateDeviceRouteClientAsync(brain?.Value, resolved, ct).ConfigureAwait(false);
        if (deviceClient is null)
        {
            var fallback = await catalog.ResolveCloudFallbackAsync(brain?.Value, role, explicitSelection ?? selection, requiresTools, resolved.Model, unavailableReason ?? "offline", ct).ConfigureAwait(false);
            return (fallback, ModelCatalog.ToSelection(fallback), catalog.Describe(fallback), await catalog.CreateClient(brain?.Value, fallback, ct, invokesTools: false).ConfigureAwait(false));
        }

        var desc = catalog.Describe(resolved);
        var (deviceModelId, brainKey, selForFallback) = (resolved.Model, brain?.Value, explicitSelection ?? selection);
        var failover = new DeviceFailoverChatClient(deviceClient, async (reason, currentOpts, token) =>
        {
            var cloud = await catalog.ResolveCloudFallbackAsync(brainKey, role, selForFallback, requiresTools, deviceModelId, reason, token).ConfigureAwait(false);
            var cloudClient = await catalog.CreateClient(brainKey, cloud, token, invokesTools: false).ConfigureAwait(false);
            var rebuilt = currentOpts?.Clone();
            rebuilt?.ModelId = cloud.Model;
            return (cloudClient, rebuilt);
        });
        return (resolved, selection, desc, failover);
    }

    private static async Task<(ModelDescriptor Desc, IChatClient Client)> BuildStandardRoleClientAsync(
        ModelCatalog catalog, BrainId? brain, ResolvedModel resolved, int? ollamaContextWindowTokens, CancellationToken ct)
    {
        var desc = resolved.Provider == AiProvider.Host
            ? new ModelDescriptor(resolved.Provider.ToString(), resolved.Model, null, resolved.Revision,
                CapabilitySupport.Supported, CapabilitySupport.Supported, CapabilitySupport.Supported,
                Temperature: CapabilitySupport.Supported, TopP: CapabilitySupport.Supported)
            : catalog.Describe(resolved);
        var client = await catalog.CreateClient(brain?.Value, resolved, ct, invokesTools: false).ConfigureAwait(false);
        if (ResolveOllamaContextWindow(resolved.Provider == AiProvider.Ollama, ollamaContextWindowTokens, desc) is { } ctx)
        {
            client = new ChatClientBuilder(client).ConfigureOptions(opts =>
            {
                opts.AdditionalProperties ??= [];
                opts.AdditionalProperties["num_ctx"] = ctx;
            }).Build();
        }
        return (desc, client);
    }

    private static ResolvedRoleClient BuildHostFallbackClient(
        IChatClient hostChatClient, ModelSelection? explicitSelection, bool invokesTools,
        Action<FunctionInvokingChatClient>? configureFunctionInvocation, ILoggerFactory loggerFactory)
    {
        var modelName = !string.IsNullOrWhiteSpace(explicitSelection?.Model) ? explicitSelection.Model.Trim() : "host";
        var desc = new ModelDescriptor(nameof(AiProvider.Host), modelName, null, "1", CapabilitySupport.Supported, CapabilitySupport.Supported, CapabilitySupport.Supported, Temperature: CapabilitySupport.Supported, TopP: CapabilitySupport.Supported);
        var resolved = new ResolvedModel(AiProvider.Host, modelName, null, null, "1", Abilities.Text | Abilities.Tools | Abilities.Vision, explicitSelection?.Reasoning, explicitSelection?.MaxOutputTokens);
        IChatClient client = new NonDisposingHostChatClient(hostChatClient);
        if (invokesTools || configureFunctionInvocation is not null) { client = new ChatClientBuilder(client).UseFunctionInvocation(loggerFactory, configureFunctionInvocation).Build(); }
        return new ResolvedRoleClient(client, resolved, desc, explicitSelection);
    }

    private static async Task<ResolvedRoleClient> ResolveViaModelInferenceAsync(
        IModelInference inference, BrainId? brain, ModelSelection? explicitSelection, bool requiresTools, bool invokesTools,
        Action<FunctionInvokingChatClient>? configureFunctionInvocation, int? ollamaContextWindowTokens, ILogger log, ILoggerFactory loggerFactory, ModelRole role, CancellationToken ct)
    {
        ModelSelection?[] candidates = explicitSelection is not null ? [explicitSelection, null] : [null];
        foreach (var candidate in candidates)
        {
            try
            {
                var desc = await inference.Describe(candidate, null, ct, brain?.Value).ConfigureAwait(false);
                if (desc is null || (requiresTools && desc.Tools != CapabilitySupport.Supported)) { continue; }
                var provider = Enum.TryParse<AiProvider>(desc.Provider, ignoreCase: true, out var parsed) ? parsed : AiProvider.Host;
                var resolved = new ResolvedModel(provider, desc.Model, null, desc.Profile, desc.Revision, desc.Tools == CapabilitySupport.Supported ? Abilities.Text | Abilities.Tools : Abilities.Text, null, null);
                IChatClient client = new InferenceChatClient(inference, candidate, brain?.Value, ResolveOllamaContextWindow(provider == AiProvider.Ollama, ollamaContextWindowTokens, desc));
                if (invokesTools || configureFunctionInvocation is not null) { client = new ChatClientBuilder(client).UseFunctionInvocation(loggerFactory, configureFunctionInvocation).Build(); }
                return new ResolvedRoleClient(client, resolved, desc, candidate);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is ArgumentException or InvalidOperationException or NotSupportedException or ProviderUnavailableException)
            {
                log.LogWarning(ex, "Configured IModelInference candidate '{Model}' could not resolve.", candidate?.Model ?? "default");
            }
        }

        throw new NoProviderConfiguredException($"No configured tool-capable AI model or local Ollama server is available for role '{role}'.");
    }

    private static int? ResolveOllamaContextWindow(bool isOllama, int? requestedContextWindowTokens, ModelDescriptor desc)
        => isOllama && requestedContextWindowTokens is { } req and > 0 && desc.ContextWindowTokens is { } max and > 0 ? (int)Math.Min(req, max) : null;

    private sealed class NonDisposingHostChatClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        protected override void Dispose(bool disposing) { }
    }
}
