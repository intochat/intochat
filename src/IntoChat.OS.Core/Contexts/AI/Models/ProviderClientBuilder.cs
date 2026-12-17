using System.ClientModel;
using System.Collections.Immutable;
using DigitalBrain.Brains;
using IntoChat.OS.Modules.AI.Models.AzureFoundry;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Realtime;

namespace IntoChat.OS.Modules.AI.Models;

/// <summary>
/// Unified credential binding, provider factory invocation, and OTel/metering client construction
/// shared by both <see cref="ModelCatalog"/> (chat/embeddings) and <see cref="VoiceClients"/> (hear/speak/talk).
/// </summary>
internal sealed class ProviderClientBuilder
{
    internal const int DefaultOpenAiCompatibleMaxOutputTokens = 8_192;

    private static readonly TimeSpan AudioTimeout = TimeSpan.FromMinutes(5);

    internal static bool UsesOpenAiCompatibleMaxTokensDefault(AiProvider provider) => provider is
        AiProvider.OpenRouter or
        AiProvider.OpenAICompatible or
        AiProvider.OpenAI or
        AiProvider.XAI or
        AiProvider.AzureFoundry;

    private readonly IServiceProvider? _services;
    private readonly IOptionsMonitor<AIOptions>? _options;
    private readonly IAiCredentials? _credentials;
    private readonly IConfiguration? _configuration;
    private readonly ProviderPublicEndpoints? _publicEndpoints;
    private readonly ILoggerFactory _loggerFactory;
    private readonly AzureFoundryProviderFactory _foundryFactory;
    private readonly LocalRuntimeInventory _inventory;
    // How a realtime endpoint's host is resolved before the SDK dials it; DNS unless a fact supplies one.
    private readonly DigitalBrain.Capabilities.Http.VettedConnect.Resolver? _realtimeResolve;

    internal ProviderClientBuilder(
        IServiceProvider services,
        IOptionsMonitor<AIOptions> options,
        LocalRuntimeInventory inventory,
        AzureFoundryProviderFactory? foundryFactory = null,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(inventory);

        _services = services;
        _options = options;
        _inventory = inventory;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _foundryFactory = foundryFactory ?? (AzureFoundryProviderFactory)AIClients.Factory(AiProvider.AzureFoundry);
    }

    internal ProviderClientBuilder(
        IAiCredentials credentials,
        IConfiguration configuration,
        LocalRuntimeInventory inventory,
        ProviderPublicEndpoints? publicEndpoints = null,
        ILoggerFactory? loggerFactory = null,
        AzureFoundryProviderFactory? foundryFactory = null,
        DigitalBrain.Capabilities.Http.VettedConnect.Resolver? realtimeResolve = null,
        IServiceProvider? services = null)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(inventory);

        _services = services;
        _credentials = credentials;
        _configuration = configuration;
        _inventory = inventory;
        _publicEndpoints = publicEndpoints;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _foundryFactory = foundryFactory ?? (AzureFoundryProviderFactory)AIClients.Factory(AiProvider.AzureFoundry);
        _realtimeResolve = realtimeResolve;
    }

    private IAiCredentials DeploymentCredentials
        => _credentials ?? _services!.GetRequiredService<IAiCredentials>();

    private ProviderPublicEndpoints? PublicEndpoints
        => _publicEndpoints ?? _services?.GetService<ProviderPublicEndpoints>();

    internal bool HasHostChatClient
        => _services?.GetService<IChatClient>() is not null and not RebuildingChatClient;

    internal IAiCredentials CredentialsFor(string? brainId)
        => brainId is not null && BrainScope.IsValidId(brainId) && _services?.GetService<BrainKeyAvailability>() is { } keys
            ? new BrainAwareCredentials(DeploymentCredentials, keys, brainId)
            : DeploymentCredentials;

    internal async Task<ProviderReadiness> ReadReadinessAsync(
        AIOptions configuration,
        IAiCredentials credentials,
        CancellationToken ct)
    {
        var configured = ImmutableHashSet.CreateBuilder<AiProvider>();
        foreach (var provider in LocalRuntimeInventory.CloudChatProviders)
        {
            if (await AIClients.Factory(provider).IsConfigured(configuration, credentials, ct).ConfigureAwait(false))
            {
                configured.Add(provider);
            }
        }

        var typeSafeReady = await credentials.IsReady(AiIntegrations.TypeSafe.Id, ct).ConfigureAwait(false);
        return new ProviderReadiness(configured.ToImmutable(), typeSafeReady, HasHostChatClient);
    }

    internal async Task<IChatClient> CreateChatClientAsync(
        string? brainId,
        ResolvedModel resolved,
        CancellationToken ct,
        bool invokesTools = false)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ModelDecisionPolicy.ValidateRevision(resolved);

        var services = _services ?? throw new InvalidOperationException("Creating chat clients requires an IServiceProvider.");
        var credentials = CredentialsFor(brainId);
        _ = services.GetService<ProviderExecutionGate>()?.Bound(new ChatOptions { MaxOutputTokens = resolved.MaxOutputTokens });

        if (resolved.Provider == AiProvider.Host)
        {
            if (services.GetService<IChatClient>() is { } hostClient)
            {
                return new NonDisposingChatClient(hostClient);
            }

            if (services.GetService<IModelInference>() is { } hostInference)
            {
                return new InferenceChatClient(hostInference, selection: null, brainId);
            }

            throw new NoProviderConfiguredException("No AI provider is configured.");
        }

        if (resolved.Provider == AiProvider.Device)
        {
            var (deviceClient, reason) = await _inventory.TryCreateDeviceRouteClientAsync(brainId, resolved, ct).ConfigureAwait(false);
            return deviceClient ?? throw new DeviceUnavailableException(reason ?? "offline");
        }

        IChatClient inner;
        if (Connections.IInferenceConnection.TryParseModelId(resolved.Model, out var nodeConnId, out var nodeModelId))
        {
            if (string.IsNullOrWhiteSpace(brainId) || !BrainScope.IsValidId(brainId))
            {
                throw new NoProviderConfiguredException($"Inference node model '{resolved.Model}' requires a brain scope.");
            }

            var nodeClients = services.GetRequiredService<Connections.InferenceConnectionClients>();
            inner = nodeClients.CreateChatClient(new DigitalBrain.BrainId(brainId), nodeConnId, nodeModelId);
        }
        else if (LocalRuntimeInventory.IsDeviceProvider(resolved.Provider))
        {
            inner = await CreateDeviceChatClientAsync(resolved, ct).ConfigureAwait(false);
        }
        else
        {
            var configuration = new AIOptions { EgressHost = CurrentOptions().EgressHost };
            configuration.Provider(resolved.Provider).Endpoint = resolved.Endpoint;
            if (resolved.Provider == AiProvider.AzureFoundry)
            {
                configuration.AzureFoundry.UseEntraId = CurrentOptions().AzureFoundry.UseEntraId;
            }

            inner = new RebuildingChatClient(
                token => BuildCloudChatClientAsync(brainId, resolved, configuration, token),
                token => AiIntegrations.KeyedProviders.Contains(resolved.Provider)
                    ? credentials.GenerationOf(AiIntegrations.IdOf(resolved.Provider), token)
                    : Task.FromResult(0L));
        }

        var pinned = new ChatClientBuilder(inner).ConfigureOptions(request =>
        {
            request.ModelId = Connections.IInferenceConnection.TryParseModelId(resolved.Model, out _, out var rawNodeModel)
                ? rawNodeModel
                : resolved.Model;
            if (resolved.Reasoning is not null)
            {
                request.Reasoning = ModelDecisionPolicy.ToReasoningOptions(resolved.Reasoning);
            }
            if (resolved.MaxOutputTokens is not null)
            {
                request.MaxOutputTokens = resolved.MaxOutputTokens;
            }
            else if (request.MaxOutputTokens is null && UsesOpenAiCompatibleMaxTokensDefault(resolved.Provider))
            {
                request.MaxOutputTokens = DefaultOpenAiCompatibleMaxOutputTokens;
            }
        }).Build();

        ct.ThrowIfCancellationRequested();
        return AIClients.BuildChatPipeline(
            services,
            !invokesTools || resolved.Capabilities.HasFlag(Abilities.Tools),
            resolved.Provider.ToString(),
            pinned,
            resolved.Provider.ToString(),
            resolved.Model,
            rejectUnsupportedTools: invokesTools,
            useFunctionInvocation: invokesTools,
            loggerFactory: _loggerFactory);
    }

    internal Task<Voice<ISpeechToTextClient>> CreateSpeechToTextClientAsync(
        string brain,
        ModelCard card,
        CancellationToken ct)
        => CreateAudioVoiceClientAsync(
            brain,
            card,
            ModelRole.Hear,
            Abilities.Hear,
            verb: "hear",
            fromRuntime: static (runtime, id) => runtime.Hear(id),
            fromNode: (b, conn, m) => _services?.GetService<Connections.InferenceConnectionClients>()?.CreateSpeechToTextClient(b, conn, m),
            fromCloud: static (client, deployment) => new DeploymentNormalizingSpeechToTextClient(client.GetAudioClient(deployment).AsISpeechToTextClient()),
            fromGoogle: static (modelId, apiKey) => new GeminiSpeechToTextClient(modelId, apiKey),
            wrapTelemetry: raw => raw.AsBuilder().UseOpenTelemetry(_loggerFactory, sourceName: VoiceClients.TelemetrySource).Build(),
            ct);

    internal Task<Voice<ITextToSpeechClient>> CreateTextToSpeechClientAsync(
        string brain,
        ModelCard card,
        CancellationToken ct)
        => CreateAudioVoiceClientAsync(
            brain,
            card,
            ModelRole.Speak,
            Abilities.Speak,
            verb: "speak",
            fromRuntime: static (runtime, id) => runtime.Speak(id),
            fromNode: (b, conn, m) => _services?.GetService<Connections.InferenceConnectionClients>()?.CreateTextToSpeechClient(b, conn, m),
            fromCloud: static (client, deployment) => new DeploymentNormalizingTextToSpeechClient(client.GetAudioClient(deployment).AsITextToSpeechClient()),
            fromGoogle: static (modelId, apiKey) => new GeminiTextToSpeechClient(modelId, apiKey),
            wrapTelemetry: raw => raw.AsBuilder().UseOpenTelemetry(_loggerFactory, sourceName: VoiceClients.TelemetrySource).Build(),
            ct);

    internal async Task<TalkVoice> CreateRealtimeClientAsync(string brain, ModelCard card, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(card);

        if (card.Provider == AiProvider.Google)
        {
            var (googleKey, googleError) = await ResolveGoogleApiKeyAsync(brain, card, ModelRole.Talk, ct).ConfigureAwait(false);
            if (googleKey is null)
            {
                return new TalkVoice(null, card.Id, RecordsItself: false, InputRate: GeminiLiveRealtimeClient.InputSampleRate, googleError);
            }

            IRealtimeClient googleWrapped = new GeminiLiveRealtimeClient(card.Id.Value, googleKey, logger: _loggerFactory.CreateLogger<GeminiLiveRealtimeSession>())
                .AsBuilder()
                .UseOpenTelemetry(_loggerFactory, sourceName: VoiceClients.TelemetrySource)
                .Build();
            return new TalkVoice(googleWrapped, card.Id, RecordsItself: false, InputRate: GeminiLiveRealtimeClient.InputSampleRate, Unavailable: null);
        }

        if (card.Provider is not (AiProvider.OpenAI or AiProvider.AzureFoundry))
        {
            return new TalkVoice(null, card.Id, RecordsItself: false, InputRate: 24_000,
                $"{card.Name} cannot talk in this build.");
        }

        var (realtime, error) = await CreateCloudRealtimeClientAsync(brain, card, ct).ConfigureAwait(false);
        if (realtime is null)
        {
            return new TalkVoice(null, card.Id, RecordsItself: false, InputRate: 24_000, error);
        }

        IRealtimeClient wrapped = realtime
            .AsBuilder()
            .UseOpenTelemetry(_loggerFactory, sourceName: VoiceClients.TelemetrySource)
            .Build();
        return new TalkVoice(wrapped, card.Id, RecordsItself: false, InputRate: 24_000, Unavailable: null);
    }

    private async Task<Voice<T>> CreateAudioVoiceClientAsync<T>(
        string brain,
        ModelCard card,
        ModelRole role,
        Abilities ability,
        string verb,
        Func<ILocalRuntime, ModelId, T?> fromRuntime,
        Func<DigitalBrain.BrainId, string, string, T?> fromNode,
        Func<OpenAIClient, string, T> fromCloud,
        Func<string, string, T> fromGoogle,
        Func<T, T> wrapTelemetry,
        CancellationToken ct) where T : class
    {
        if (!card.Can.HasFlag(ability))
        {
            return new Voice<T>(null, card.Id, $"{card.Name} cannot {verb} in this build.");
        }

        if (Connections.IInferenceConnection.TryParseModelId(card.Id.Value, out var nodeConnId, out var nodeModelId)
            && BrainScope.IsValidId(brain))
        {
            var rawNode = fromNode(new DigitalBrain.BrainId(brain), nodeConnId, nodeModelId);
            if (rawNode is not null)
            {
                return new Voice<T>(wrapTelemetry(rawNode), card.Id, Unavailable: null);
            }
        }

        if (card.Where == Where.Device)
        {
            var runtime = await _inventory.FindInstalledRuntimeAsync(card.Id, ct).ConfigureAwait(false);
            if (runtime is null)
            {
                return new Voice<T>(null, card.Id, $"{card.Name} is not installed for the {role} role.");
            }

            var raw = fromRuntime(runtime, card.Id);
            if (raw is null)
            {
                return new Voice<T>(null, card.Id, $"{card.Name} cannot {verb} in this build.");
            }

            return new Voice<T>(wrapTelemetry(raw), card.Id, Unavailable: null);
        }

        if (card.Provider == AiProvider.Google)
        {
            var (apiKey, googleError) = await ResolveGoogleApiKeyAsync(brain, card, role, ct).ConfigureAwait(false);
            if (apiKey is null)
            {
                return new Voice<T>(null, card.Id, googleError);
            }

            var raw = fromGoogle(card.Id.Value, apiKey);
            return new Voice<T>(wrapTelemetry(raw), card.Id, Unavailable: null);
        }

        if (card.Provider is AiProvider.OpenAI or AiProvider.AzureFoundry)
        {
            var (client, deployment, error) = await CreateCloudAudioOpenAIClientAsync(brain, card, role, ct).ConfigureAwait(false);
            if (client is null || deployment is null)
            {
                return new Voice<T>(null, card.Id, error);
            }

            var raw = fromCloud(client, deployment);
            return new Voice<T>(wrapTelemetry(raw), card.Id, Unavailable: null);
        }

        return new Voice<T>(null, card.Id, $"{card.Name} cannot {verb} in this build.");
    }

    private async Task<IChatClient> CreateDeviceChatClientAsync(ResolvedModel resolved, CancellationToken ct)
    {
        if (HasProfileEndpoint(resolved) && resolved.Endpoint is { Length: > 0 } profileEndpoint)
        {
            var uri = new Uri(profileEndpoint, UriKind.Absolute);
            return new OpenAIClient(new ApiKeyCredential("local"), new OpenAIClientOptions { Endpoint = uri })
                .GetChatClient(resolved.Model)
                .AsIChatClient();
        }

        var chosen = await _inventory.FindRuntimeForModelAsync(resolved.Provider, resolved.Model, ct).ConfigureAwait(false);
        if (chosen is null)
        {
            throw new NoProviderConfiguredException($"No local runtime is registered for provider '{resolved.Provider}' (model '{resolved.Model}').");
        }

        return chosen.Chat(new ModelId(resolved.Model));
    }

    private async Task<IChatClient> BuildCloudChatClientAsync(
        string? brainId,
        ResolvedModel resolved,
        AIOptions configuration,
        CancellationToken ct)
    {
        var factory = AIClients.Factory(resolved.Provider);
        var deployment = DeploymentCredentials;
        if (brainId is not null && BrainScope.IsValidId(brainId) && AiIntegrations.KeyedProviders.Contains(resolved.Provider)
            && !HasProfileEndpoint(resolved)
            && await deployment.BrainKey(brainId, resolved.Provider, ct).ConfigureAwait(false) is { Length: > 0 } key)
        {
            var publicEndpoint = resolved.Provider == AiProvider.AzureFoundry
                ? resolved.Endpoint ?? CurrentOptions().AzureFoundry.Endpoint
                : _services!.GetRequiredService<ProviderPublicEndpoints>().Of(resolved.Provider);
            return await factory.CreateChatClient(
                resolved.Model,
                new AIOptions { EgressHost = configuration.EgressHost },
                new BrainKeyCredentials(AiIntegrations.IdOf(resolved.Provider), key),
                publicEndpoint,
                ct).ConfigureAwait(false);
        }

        return await factory.CreateChatClient(resolved.Model, configuration, deployment, resolved.Endpoint, ct).ConfigureAwait(false);
    }

    private async Task<(OpenAIClient? Client, string? Deployment, string? Error)> CreateCloudAudioOpenAIClientAsync(
        string brain,
        ModelCard card,
        ModelRole role,
        CancellationToken ct)
    {
        if (card.Provider == AiProvider.AzureFoundry)
        {
            try
            {
                var (endpoint, apiKey, policy) = await _foundryFactory.ResolveAuthAsync(
                    CurrentOptions(),
                    DeploymentCredentials,
                    pinnedEndpoint: null,
                    brainId: BrainScope.IsValidId(brain) ? brain : null,
                    ct).ConfigureAwait(false);
                var deploymentName = AzureFoundryProviderFactory.DeploymentNameOf(card.Id.Value);
                var clientOptions = ProviderEndpointHttp.OpenAI(CurrentOptions(), endpoint, AudioTimeout);
                clientOptions.AddPolicy(
                    new AzureFoundryAudioRoutePolicy(endpoint, deploymentName, useApiKeyHeader: apiKey is not null),
                    System.ClientModel.Primitives.PipelinePosition.BeforeTransport);
#pragma warning disable OPENAI001 // OpenAIClient(AuthenticationPolicy, OpenAIClientOptions) for Entra ID BearerTokenPolicy.
                var client = apiKey is not null
                    ? new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions)
                    : new OpenAIClient(policy!, clientOptions);
#pragma warning restore OPENAI001
                return (client, deploymentName, null);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                return (null, null, $"{card.Name} needs an Azure AI Foundry endpoint for the {role} role: {error.Message}");
            }
        }

        var (openAiKey, openAiEndpoint, openAiError) = await ResolveOpenAiCredentialsAsync(brain, card, role, ct).ConfigureAwait(false);
        if (openAiKey is null)
        {
            return (null, null, openAiError);
        }

        // Hear and Speak go through the vetted transport, like every provider call (#839).
        OpenAIClientOptions options;
        try
        {
            options = ProviderEndpointHttp.OpenAI(CurrentOptions(), openAiEndpoint is { Length: > 0 } ? new Uri(openAiEndpoint) : null, AudioTimeout);
        }
        catch (Exception error) when (error is ArgumentException or UriFormatException)
        {
            return (null, null, $"{card.Name} cannot use the OpenAI endpoint for the {role} role: {error.Message}");
        }

        return (new OpenAIClient(new ApiKeyCredential(openAiKey), options), card.Id.Value, null);
    }

    private async Task<(IRealtimeClient? Client, string? Error)> CreateCloudRealtimeClientAsync(
        string brain,
        ModelCard card,
        CancellationToken ct)
    {
#pragma warning disable OPENAI001, OPENAI002 // OpenAI.Realtime client construction for OpenAI and Azure AI Foundry.
        var sessionLogger = _loggerFactory.CreateLogger<Voice.NativeOpenAiRealtimeSession>();
        if (card.Provider == AiProvider.AzureFoundry)
        {
            try
            {
                var (endpoint, apiKey, _) = await _foundryFactory.ResolveAuthAsync(
                    CurrentOptions(),
                    DeploymentCredentials,
                    pinnedEndpoint: null,
                    brainId: BrainScope.IsValidId(brain) ? brain : null,
                    ct).ConfigureAwait(false);
                var realtimeOptions = new RealtimeClientOptions
                {
                    Endpoint = AzureFoundryProviderFactory.RealtimeEndpointOf(await ProviderEndpointHttp.RequireRealtime(endpoint, CurrentOptions(), _realtimeResolve, ct).ConfigureAwait(false)),
                };
                // OpenAI.Realtime.RealtimeSessionClient dials ClientWebSocket directly using ApiKeyCredential ("Authorization: Bearer <token>")
                // rather than running ClientPipeline AuthenticationPolicy middlewares, so materialize a fresh Entra bearer token per session.
                var bearerOrKey = apiKey ?? await _foundryFactory.AcquireRealtimeBearerTokenAsync(ct).ConfigureAwait(false);
                var rawClient = new RealtimeClient(new ApiKeyCredential(bearerOrKey), realtimeOptions);
                return (new Voice.NativeOpenAiRealtimeClient(rawClient, AzureFoundryProviderFactory.DeploymentNameOf(card.Id.Value), sessionLogger), null);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                return (null, $"{card.Name} needs an Azure AI Foundry endpoint for the {ModelRole.Talk} role: {error.Message}");
            }
        }

        var (openAiKey, openAiEndpoint, openAiError) = await ResolveOpenAiCredentialsAsync(brain, card, ModelRole.Talk, ct).ConfigureAwait(false);
        if (openAiKey is null)
        {
            return (null, openAiError);
        }

        if (openAiEndpoint is { Length: > 0 }
            && Uri.TryCreate(openAiEndpoint, UriKind.Absolute, out var customUri)
            && !string.Equals(customUri.Host, "api.openai.com", StringComparison.OrdinalIgnoreCase))
        {
            // The SDK dials the websocket itself with no connect hook: the endpoint and every address it resolves to are checked first.
            try
            {
                await ProviderEndpointHttp.RequireRealtime(customUri, CurrentOptions(), _realtimeResolve, ct).ConfigureAwait(false);
            }
            catch (ArgumentException error)
            {
                return (null, $"{card.Name} cannot use the OpenAI endpoint for the {ModelRole.Talk} role: {error.Message}");
            }

            var realtimeOptions = new RealtimeClientOptions
            {
                Endpoint = AzureFoundryProviderFactory.RealtimeEndpointOf(customUri),
            };
            var rawClient = new RealtimeClient(new ApiKeyCredential(openAiKey), realtimeOptions);
            return (new Voice.NativeOpenAiRealtimeClient(rawClient, card.Id.Value, sessionLogger), null);
        }

        return (new Voice.NativeOpenAiRealtimeClient(openAiKey, card.Id.Value, sessionLogger), null);
#pragma warning restore OPENAI001, OPENAI002
    }

    private async Task<(string? ApiKey, string? Endpoint, string? Error)> ResolveOpenAiCredentialsAsync(
        string brain,
        ModelCard card,
        ModelRole role,
        CancellationToken ct)
    {
        var credentials = DeploymentCredentials;
        if (BrainScope.IsValidId(brain)
            && await credentials.BrainKey(brain, AiProvider.OpenAI, ct).ConfigureAwait(false) is { Length: > 0 } brainKey)
        {
            var endpoint = PublicEndpoints?.Of(AiProvider.OpenAI) ?? AiIntegrations.DefaultEndpointOf(AiProvider.OpenAI);
            return (brainKey, endpoint, null);
        }

        try
        {
            var material = await credentials.MaterializeAsync(AiIntegrations.IdOf(AiProvider.OpenAI), ct).ConfigureAwait(false);
            if (!material.Values.TryGetValue(AiIntegrations.ApiKeyField, out var apiKey) || string.IsNullOrWhiteSpace(apiKey))
            {
                return (null, null, $"{card.Name} needs an OpenAI API key for the {role} role.");
            }

            var endpoint = material.Snapshot.Settings.GetValueOrDefault(AiIntegrations.EndpointField);
            return (apiKey, endpoint, null);
        }
        catch (InvalidOperationException)
        {
            return (null, null, $"{card.Name} needs an OpenAI API key for the {role} role.");
        }
    }

    private async Task<(string? ApiKey, string? Error)> ResolveGoogleApiKeyAsync(
        string brain,
        ModelCard card,
        ModelRole role,
        CancellationToken ct)
    {
        var credentials = DeploymentCredentials;
        if (BrainScope.IsValidId(brain)
            && await credentials.BrainKey(brain, AiProvider.Google, ct).ConfigureAwait(false) is { Length: > 0 } brainKey)
        {
            return (brainKey, null);
        }

        try
        {
            var material = await credentials.MaterializeAsync(AiIntegrations.IdOf(AiProvider.Google), ct).ConfigureAwait(false);
            if (!material.Values.TryGetValue(AiIntegrations.ApiKeyField, out var apiKey) || string.IsNullOrWhiteSpace(apiKey))
            {
                return (null, $"{card.Name} needs a Google Gemini API key for the {role} role.");
            }

            return (apiKey, null);
        }
        catch (InvalidOperationException)
        {
            return (null, $"{card.Name} needs a Google Gemini API key for the {role} role.");
        }
    }

    private AIOptions CurrentOptions()
        => _options?.CurrentValue
            ?? (_configuration is not null ? AIOptionsRuntime.Read(_configuration) : new AIOptions());

    private bool HasProfileEndpoint(ResolvedModel resolved)
        => resolved.Profile is not null
            && ModelDecisionPolicy.Clean(CurrentOptions().ModelProfiles.GetValueOrDefault(resolved.Profile)?.Endpoint) is not null;

    private sealed class NonDisposingChatClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        protected override void Dispose(bool disposing) { }
    }

    internal sealed class DeploymentNormalizingSpeechToTextClient(ISpeechToTextClient inner) : DelegatingSpeechToTextClient(inner)
    {
        public override Task<SpeechToTextResponse> GetTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            CancellationToken cancellationToken = default)
            => base.GetTextAsync(audioSpeechStream, Normalize(options), cancellationToken);

        public override IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            CancellationToken cancellationToken = default)
            => base.GetStreamingTextAsync(audioSpeechStream, Normalize(options), cancellationToken);

        internal static SpeechToTextOptions? Normalize(SpeechToTextOptions? options)
        {
            if (options?.ModelId is not { Length: > 0 } modelId
                || !modelId.TrimStart().StartsWith(AzureFoundryProviderFactory.ModelIdPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return options;
            }

            var clone = options.Clone();
            clone.ModelId = AzureFoundryProviderFactory.DeploymentNameOf(modelId);
            return clone;
        }
    }

    internal sealed class DeploymentNormalizingTextToSpeechClient(ITextToSpeechClient inner) : DelegatingTextToSpeechClient(inner)
    {
        public override Task<TextToSpeechResponse> GetAudioAsync(
            string text,
            TextToSpeechOptions? options = null,
            CancellationToken cancellationToken = default)
            => base.GetAudioAsync(text, Normalize(options), cancellationToken);

        public override IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(
            string text,
            TextToSpeechOptions? options = null,
            CancellationToken cancellationToken = default)
            => base.GetStreamingAudioAsync(text, Normalize(options), cancellationToken);

        internal static TextToSpeechOptions? Normalize(TextToSpeechOptions? options)
        {
            if (options?.ModelId is not { Length: > 0 } modelId
                || !modelId.TrimStart().StartsWith(AzureFoundryProviderFactory.ModelIdPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return options;
            }

            var clone = options.Clone();
            clone.ModelId = AzureFoundryProviderFactory.DeploymentNameOf(modelId);
            return clone;
        }
    }
}
