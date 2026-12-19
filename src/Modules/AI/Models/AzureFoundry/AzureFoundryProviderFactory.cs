using System.ClientModel;
using System.ClientModel.Primitives;
using Azure.Identity;
using DigitalBrain.Capabilities.Connections.Integrations;
using Microsoft.Extensions.AI;
using OpenAI;

namespace IntoChat.OS.Modules.AI.Models.AzureFoundry;

internal sealed class AzureFoundryProviderFactory
{
    internal const string CognitiveServicesScope = "https://cognitiveservices.azure.com/.default";
    internal const string ModelIdPrefix = AzureFoundryEndpoint.ModelIdPrefix;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(5);
    private static readonly Lazy<AuthenticationTokenProvider> SharedDefaultCredential = new(static () => new DefaultAzureCredential());

    private readonly Func<AuthenticationTokenProvider> _tokenProviderFactory;

    public AzureFoundryProviderFactory()
        : this(static () => SharedDefaultCredential.Value)
    {
    }

    internal AzureFoundryProviderFactory(Func<AuthenticationTokenProvider> tokenProviderFactory)
    {
        ArgumentNullException.ThrowIfNull(tokenProviderFactory);
        _tokenProviderFactory = tokenProviderFactory;
    }

    private static string IntegrationId => AiIntegrations.IdOf(AiProvider.AzureFoundry);

    public async Task<bool> IsConfigured(AIOptions configuration, IAiCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(credentials);

        var snapshot = await credentials.StatusOf(IntegrationId, cancellationToken).ConfigureAwait(false);
        var rawEndpoint = snapshot.Settings.GetValueOrDefault(AiIntegrations.EndpointField)
            ?? configuration.AzureFoundry.Endpoint;
        if (!TryNormalizeEndpoint(rawEndpoint, out var normalized))
        {
            return false;
        }

        return snapshot.Status == IntegrationStatus.Ready
            || (configuration.AzureFoundry.UseEntraId && IsTrustedEntraHost(normalized));
    }

    public Task<IChatClient> CreateChatClient(ModelCard card, AIOptions configuration, IAiCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        return CreateChatClient(card.Id.Value, configuration, credentials, endpoint: null, cancellationToken);
    }

    public async Task<IChatClient> CreateChatClient(
        string model,
        AIOptions configuration,
        IAiCredentials credentials,
        string? endpoint = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        var deployment = DeploymentNameOf(model);
        var client = await CreateOpenAIClientAsync(configuration, credentials, endpoint, cancellationToken).ConfigureAwait(false);

        return new ChatClientBuilder(client.GetChatClient(deployment).AsIChatClient())
            .ConfigureOptions(static options =>
            {
                if (options.ModelId is { Length: > 0 })
                {
                    options.ModelId = DeploymentNameOf(options.ModelId);
                }
            })
            .UseStreamingUsage()
            .Build();
    }

    public async Task<IEmbeddingGenerator<string, Embedding<float>>> CreateEmbeddingGenerator(
        ModelCard card,
        AIOptions configuration,
        IAiCredentials credentials,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        var client = await CreateOpenAIClientAsync(configuration, credentials, pinnedEndpoint: null, cancellationToken).ConfigureAwait(false);
        return client.GetEmbeddingClient(DeploymentNameOf(card.Id.Value)).AsIEmbeddingGenerator();
    }

    internal async Task<OpenAIClient> CreateOpenAIClientAsync(
        AIOptions configuration,
        IAiCredentials credentials,
        string? pinnedEndpoint = null,
        CancellationToken cancellationToken = default)
    {
        var (endpoint, apiKey, policy) = await ResolveAuthAsync(configuration, credentials, pinnedEndpoint, brainId: null, cancellationToken).ConfigureAwait(false);
        var options = new OpenAIClientOptions
        {
            NetworkTimeout = RequestTimeout,
            Endpoint = ProviderEndpointHttp.Require(endpoint, configuration),
            Transport = ProviderEndpointHttp.Transport(configuration),
        };
        return apiKey is not null
            ? new OpenAIClient(new ApiKeyCredential(apiKey), options)
            : new OpenAIClient(policy!, options);
    }

    internal async Task<(Uri Endpoint, string? ApiKey, AuthenticationPolicy? Policy)> ResolveAuthAsync(
        AIOptions configuration,
        IAiCredentials credentials,
        string? pinnedEndpoint,
        string? brainId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(credentials);

        var (explicitKey, integrationEndpoint) = await ReadCredentialsAsync(credentials, brainId, cancellationToken).ConfigureAwait(false);
        var rawEndpoint = pinnedEndpoint is { Length: > 0 } ? pinnedEndpoint
            : integrationEndpoint is { Length: > 0 } ? integrationEndpoint
            : configuration.AzureFoundry.Endpoint;
        var endpoint = NormalizeEndpoint(rawEndpoint);

        if (explicitKey is { Length: > 0 })
        {
            return (endpoint, explicitKey, null);
        }

        if (configuration.AzureFoundry.UseEntraId)
        {
            if (!IsTrustedEntraHost(endpoint))
            {
                throw new ArgumentException(
                    $"Azure AI Foundry Entra ID authentication requires a trusted Azure AI Foundry or Cognitive Services host (*.services.ai.azure.com, *.openai.azure.com, *.cognitiveservices.azure.com) or loopback; '{endpoint.Host}' is not allowed.",
                    nameof(pinnedEndpoint));
            }

            return (endpoint, null, new BearerTokenPolicy(_tokenProviderFactory(), CognitiveServicesScope));
        }

        throw new ProviderUnavailableException(IntegrationId, IntegrationStatus.Unconfigured.ToString(), [AiIntegrations.ApiKeyField]);
    }

    private static async Task<(string? Key, string? Endpoint)> ReadCredentialsAsync(
        IAiCredentials credentials,
        string? brainId,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(brainId)
            && await credentials.BrainKey(brainId, AiProvider.AzureFoundry, ct).ConfigureAwait(false) is { Length: > 0 } brainKey)
        {
            return (brainKey, null);
        }

        var snapshot = await credentials.StatusOf(IntegrationId, ct).ConfigureAwait(false);
        var endpoint = snapshot.Settings.GetValueOrDefault(AiIntegrations.EndpointField);
        if (snapshot.Status != IntegrationStatus.Ready)
        {
            return (null, endpoint);
        }

        var material = await credentials.MaterializeAsync(IntegrationId, ct).ConfigureAwait(false);
        endpoint = material.Snapshot.Settings.GetValueOrDefault(AiIntegrations.EndpointField) ?? endpoint;
        var key = material.Values.TryGetValue(AiIntegrations.ApiKeyField, out var k) && !string.IsNullOrWhiteSpace(k) ? k : null;
        return (key, endpoint);
    }

    internal async Task<string> AcquireRealtimeBearerTokenAsync(CancellationToken cancellationToken)
    {
        var provider = _tokenProviderFactory();
        var properties = new Dictionary<string, object>
        {
            [GetTokenOptions.ScopesPropertyName] = new ReadOnlyMemory<string>([CognitiveServicesScope]),
        };
        var tokenOptions = provider.CreateTokenOptions(properties) ?? new GetTokenOptions(properties);
        var token = await provider.GetTokenAsync(tokenOptions, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token.TokenValue))
        {
            throw new InvalidOperationException("Azure AI Foundry Entra ID token provider returned an empty bearer token.");
        }

        return token.TokenValue;
    }

    internal static string DeploymentNameOf(string modelId) => AzureFoundryEndpoint.DeploymentNameOf(modelId);

    internal static bool TryNormalizeEndpoint(string? raw, out Uri normalized) => AzureFoundryEndpoint.TryNormalize(raw, out normalized);

    internal static Uri NormalizeEndpoint(string? raw) => AzureFoundryEndpoint.Normalize(raw);

    internal static bool IsTrustedEntraHost(Uri endpoint) => AzureFoundryEndpoint.IsTrustedEntraHost(endpoint);

    internal static Uri RealtimeEndpointOf(Uri openAiV1Endpoint) => AzureFoundryEndpoint.RealtimeOf(openAiV1Endpoint);
}
