using System.ClientModel;
using System.ClientModel.Primitives;
using IntoChat.Brains;
using IntoChat.Modules.AI.Connections;
using IntoChat.Modules.AI.Models.AzureFoundry;
using IntoChat.Modules.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OpenAI;

namespace IntoChat.Modules.AI.Models;

internal static class ProviderMediaClientBuilder
{
    private static readonly TimeSpan AudioTimeout = TimeSpan.FromMinutes(5);
    private const int DefaultRealtimeSampleRate = 24_000;
    private const int GoogleRealtimeSampleRate = 16_000;

    internal static Task<AudioClientResolution<ISpeechToTextClient>> CreateSpeechToTextResolutionAsync(
        ProviderClientBuilder builder, string brain, ModelCard card, string telemetrySource, CancellationToken ct)
        => CreateAudioClientAsync(
            builder, brain, card, ModelRole.Hear, Abilities.Hear, "hear",
            static (runtime, id) => runtime.Hear(id),
            async (b, conn, m, token) => builder.Services?.GetService<InferenceConnectionClients>() is { } nodes
                ? await nodes.CreateSpeechToTextClientAsync(b, conn, m, token).ConfigureAwait(false)
                : null,
            static (client, deployment) => new DeploymentNormalizingSpeechToTextClient(client.GetAudioClient(deployment).AsISpeechToTextClient()),
            (modelId, apiKey) => builder.RealtimeProvider?.CreateGoogleSpeechToText(modelId, apiKey),
            raw => raw.AsBuilder().UseOpenTelemetry(builder.LoggerFactory, sourceName: telemetrySource).Build(),
            ct);

    internal static Task<AudioClientResolution<ITextToSpeechClient>> CreateTextToSpeechResolutionAsync(
        ProviderClientBuilder builder, string brain, ModelCard card, string telemetrySource, CancellationToken ct)
        => CreateAudioClientAsync(
            builder, brain, card, ModelRole.Speak, Abilities.Speak, "speak",
            static (runtime, id) => runtime.Speak(id),
            async (b, conn, m, token) => builder.Services?.GetService<InferenceConnectionClients>() is { } nodes
                ? await nodes.CreateTextToSpeechClientAsync(b, conn, m, token).ConfigureAwait(false)
                : null,
            static (client, deployment) => new DeploymentNormalizingTextToSpeechClient(client.GetAudioClient(deployment).AsITextToSpeechClient()),
            (modelId, apiKey) => builder.RealtimeProvider?.CreateGoogleTextToSpeech(modelId, apiKey),
            raw => raw.AsBuilder().UseOpenTelemetry(builder.LoggerFactory, sourceName: telemetrySource).Build(),
            ct);

    internal static async Task<RealtimeClientResolution> CreateRealtimeResolutionAsync(
        ProviderClientBuilder builder, string brain, ModelCard card, string telemetrySource, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (builder.RealtimeProvider is not { } provider)
        {
            return new RealtimeClientResolution(null, card.Id, DefaultRealtimeSampleRate, $"{card.Name} realtime provider is unavailable in this host.");
        }

        var (spec, error) = await ResolveRealtimeSpecAsync(builder, brain, card, ct).ConfigureAwait(false);
        if (spec is null)
        {
            return new RealtimeClientResolution(null, card.Id, card.Provider == AiProvider.Google ? GoogleRealtimeSampleRate : DefaultRealtimeSampleRate, error);
        }

        IRealtimeClient wrapped = provider.CreateRealtimeClient(spec)
            .AsBuilder()
            .UseOpenTelemetry(builder.LoggerFactory, sourceName: telemetrySource)
            .Build();
        return new RealtimeClientResolution(wrapped, card.Id, spec.InputSampleRate, null);
    }

    private static async Task<AudioClientResolution<T>> CreateAudioClientAsync<T>(
        ProviderClientBuilder builder, string brain, ModelCard card, ModelRole role, Abilities ability, string verb,
        Func<ILocalRuntime, ModelId, T?> fromRuntime, Func<BrainId, string, string, CancellationToken, Task<T?>> fromNode,
        Func<OpenAIClient, string, T> fromCloud, Func<string, string, T?> fromGoogle, Func<T, T> wrapTelemetry, CancellationToken ct) where T : class
    {
        if (!card.Can.HasFlag(ability)) { return new AudioClientResolution<T>(null, card.Id, $"{card.Name} cannot {verb} in this build."); }

        if (IInferenceConnection.TryParseModelId(card.Id.Value, out var connId, out var modelId) && BrainScope.IsValidId(brain)
            && await fromNode(new BrainId(brain), connId, modelId, ct).ConfigureAwait(false) is { } rawNode)
        {
            return new AudioClientResolution<T>(wrapTelemetry(rawNode), card.Id, null);
        }

        if (card.Where == Where.Device)
        {
            var runtime = await builder.Inventory.FindInstalledRuntimeAsync(card.Id, ct).ConfigureAwait(false);
            if (runtime is null) { return new AudioClientResolution<T>(null, card.Id, $"{card.Name} is not installed for the {role} role."); }
            var raw = fromRuntime(runtime, card.Id);
            return raw is null
                ? new AudioClientResolution<T>(null, card.Id, $"{card.Name} cannot {verb} in this build.")
                : new AudioClientResolution<T>(wrapTelemetry(raw), card.Id, null);
        }

        if (card.Provider == AiProvider.Google)
        {
            var (apiKey, googleError) = await ResolveGoogleApiKeyAsync(builder, brain, card, role, ct).ConfigureAwait(false);
            if (apiKey is null) { return new AudioClientResolution<T>(null, card.Id, googleError); }
            var raw = fromGoogle(card.Id.Value, apiKey);
            return raw is null
                ? new AudioClientResolution<T>(null, card.Id, $"{card.Name} cannot {verb} in this build.")
                : new AudioClientResolution<T>(wrapTelemetry(raw), card.Id, null);
        }

        if (card.Provider is AiProvider.OpenAI or AiProvider.AzureFoundry)
        {
            var (client, deployment, error) = await CreateCloudAudioOpenAIClientAsync(builder, brain, card, role, ct).ConfigureAwait(false);
            return client is null || deployment is null
                ? new AudioClientResolution<T>(null, card.Id, error)
                : new AudioClientResolution<T>(wrapTelemetry(fromCloud(client, deployment)), card.Id, null);
        }

        return new AudioClientResolution<T>(null, card.Id, $"{card.Name} cannot {verb} in this build.");
    }

    private static async Task<(RealtimeEndpointSpec? Spec, string? Error)> ResolveRealtimeSpecAsync(
        ProviderClientBuilder builder, string brain, ModelCard card, CancellationToken ct)
    {
        if (card.Provider == AiProvider.Google)
        {
            var (key, err) = await ResolveGoogleApiKeyAsync(builder, brain, card, ModelRole.Talk, ct).ConfigureAwait(false);
            return key is null
                ? (null, err)
                : (new RealtimeEndpointSpec(AiProvider.Google, card.Id.Value, key, null, GoogleRealtimeSampleRate), null);
        }

        if (card.Provider == AiProvider.AzureFoundry)
        {
            return await ResolveAzureFoundryRealtimeSpecAsync(builder, brain, card, ct).ConfigureAwait(false);
        }

        if (card.Provider != AiProvider.OpenAI)
        {
            return (null, $"{card.Name} cannot talk in this build.");
        }

        var (openAiKey, openAiEndpoint, openAiError) = await ResolveOpenAiCredentialsAsync(builder, brain, card, ModelRole.Talk, ct).ConfigureAwait(false);
        if (openAiKey is null) { return (null, openAiError); }

        Uri? realtimeUri = null;
        if (openAiEndpoint is { Length: > 0 } && Uri.TryCreate(openAiEndpoint, UriKind.Absolute, out var customUri)
            && !string.Equals(customUri.Host, "api.openai.com", StringComparison.OrdinalIgnoreCase))
        {
            try { await ProviderEndpointHttp.RequireRealtime(customUri, builder.CurrentOptions(), builder.RealtimeResolve, ct).ConfigureAwait(false); }
            catch (ArgumentException error) { return (null, $"{card.Name} cannot use the OpenAI endpoint for the {ModelRole.Talk} role: {error.Message}"); }
            realtimeUri = AzureFoundryProviderFactory.RealtimeEndpointOf(customUri);
        }

        return (new RealtimeEndpointSpec(AiProvider.OpenAI, card.Id.Value, openAiKey, realtimeUri, DefaultRealtimeSampleRate), null);
    }

    private static async Task<(RealtimeEndpointSpec? Spec, string? Error)> ResolveAzureFoundryRealtimeSpecAsync(
        ProviderClientBuilder builder, string brain, ModelCard card, CancellationToken ct)
    {
        try
        {
            var (endpoint, apiKey, _) = await builder.FoundryFactory.ResolveAuthAsync(
                builder.CurrentOptions(), builder.DeploymentCredentials, null, BrainScope.IsValidId(brain) ? brain : null, ct).ConfigureAwait(false);
            var vetted = await ProviderEndpointHttp.RequireRealtime(endpoint, builder.CurrentOptions(), builder.RealtimeResolve, ct).ConfigureAwait(false);
            var bearerOrKey = apiKey ?? await builder.FoundryFactory.AcquireRealtimeBearerTokenAsync(ct).ConfigureAwait(false);
            return (new RealtimeEndpointSpec(AiProvider.AzureFoundry, AzureFoundryProviderFactory.DeploymentNameOf(card.Id.Value),
                bearerOrKey, AzureFoundryProviderFactory.RealtimeEndpointOf(vetted), DefaultRealtimeSampleRate), null);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return (null, $"{card.Name} needs an Azure AI Foundry endpoint for the {ModelRole.Talk} role: {error.Message}");
        }
    }

    private static async Task<(OpenAIClient? Client, string? Deployment, string? Error)> CreateCloudAudioOpenAIClientAsync(
        ProviderClientBuilder builder, string brain, ModelCard card, ModelRole role, CancellationToken ct)
    {
        if (card.Provider == AiProvider.AzureFoundry)
        {
            try
            {
                var (endpoint, apiKey, policy) = await builder.FoundryFactory.ResolveAuthAsync(
                    builder.CurrentOptions(), builder.DeploymentCredentials, null, BrainScope.IsValidId(brain) ? brain : null, ct).ConfigureAwait(false);
                var deploymentName = AzureFoundryProviderFactory.DeploymentNameOf(card.Id.Value);
                var clientOptions = ProviderEndpointHttp.OpenAI(builder.CurrentOptions(), endpoint, AudioTimeout);
                clientOptions.AddPolicy(new AzureFoundryAudioRoutePolicy(endpoint, deploymentName, apiKey is not null), PipelinePosition.BeforeTransport);
                var client = apiKey is not null ? new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions) : new OpenAIClient(policy!, clientOptions);
                return (client, deploymentName, null);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                return (null, null, $"{card.Name} needs an Azure AI Foundry endpoint for the {role} role: {error.Message}");
            }
        }

        var (openAiKey, openAiEndpoint, openAiError) = await ResolveOpenAiCredentialsAsync(builder, brain, card, role, ct).ConfigureAwait(false);
        if (openAiKey is null) { return (null, null, openAiError); }

        try
        {
            var options = ProviderEndpointHttp.OpenAI(builder.CurrentOptions(), openAiEndpoint is { Length: > 0 } ? new Uri(openAiEndpoint) : null, AudioTimeout);
            return (new OpenAIClient(new ApiKeyCredential(openAiKey), options), card.Id.Value, null);
        }
        catch (Exception error) when (error is ArgumentException or UriFormatException)
        {
            return (null, null, $"{card.Name} cannot use the OpenAI endpoint for the {role} role: {error.Message}");
        }
    }

    private static async Task<(string? ApiKey, string? Endpoint, string? Error)> ResolveOpenAiCredentialsAsync(
        ProviderClientBuilder builder, string brain, ModelCard card, ModelRole role, CancellationToken ct)
    {
        var credentials = builder.DeploymentCredentials;
        if (BrainScope.IsValidId(brain) && await credentials.BrainKey(brain, AiProvider.OpenAI, ct).ConfigureAwait(false) is { Length: > 0 } brainKey)
        {
            return (brainKey, builder.PublicEndpoints?.Of(AiProvider.OpenAI) ?? AiIntegrations.DefaultEndpointOf(AiProvider.OpenAI), null);
        }

        try
        {
            var material = await credentials.MaterializeAsync(AiIntegrations.IdOf(AiProvider.OpenAI), ct).ConfigureAwait(false);
            if (!material.Values.TryGetValue(AiIntegrations.ApiKeyField, out var apiKey) || string.IsNullOrWhiteSpace(apiKey))
            {
                return (null, null, $"{card.Name} needs an OpenAI API key for the {role} role.");
            }
            return (apiKey, material.Snapshot.Settings.GetValueOrDefault(AiIntegrations.EndpointField), null);
        }
        catch (InvalidOperationException)
        {
            return (null, null, $"{card.Name} needs an OpenAI API key for the {role} role.");
        }
    }

    private static async Task<(string? ApiKey, string? Error)> ResolveGoogleApiKeyAsync(
        ProviderClientBuilder builder, string brain, ModelCard card, ModelRole role, CancellationToken ct)
    {
        var credentials = builder.DeploymentCredentials;
        if (BrainScope.IsValidId(brain) && await credentials.BrainKey(brain, AiProvider.Google, ct).ConfigureAwait(false) is { Length: > 0 } brainKey)
        {
            return (brainKey, null);
        }

        try
        {
            var material = await credentials.MaterializeAsync(AiIntegrations.IdOf(AiProvider.Google), ct).ConfigureAwait(false);
            return material.Values.TryGetValue(AiIntegrations.ApiKeyField, out var apiKey) && !string.IsNullOrWhiteSpace(apiKey)
                ? (apiKey, null)
                : (null, $"{card.Name} needs a Google Gemini API key for the {role} role.");
        }
        catch (InvalidOperationException)
        {
            return (null, $"{card.Name} needs a Google Gemini API key for the {role} role.");
        }
    }
}
