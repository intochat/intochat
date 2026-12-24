using System.ClientModel;
using System.ClientModel.Primitives;
using Azure.Identity;
using IntoChat.Capabilities.Connections.Integrations;
using IntoChat.Capabilities.Http;
using Microsoft.Extensions.AI;
using OpenAI;

namespace IntoChat.Modules.AI.Models.AzureFoundry;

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

    public async Task<bool> IsConfiguredAsync(ICredentialResolver credentials, BrainId? brainId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        var resolved = await credentials.ResolveAsync(brainId, AiProvider.AzureFoundry, cancellationToken).ConfigureAwait(false);
        if (!TryNormalizeEndpoint(resolved.Endpoint, out var normalized))
        {
            return false;
        }

        return resolved.IsConfigured || IsTrustedEntraHost(normalized);
    }

    public Task<IChatClient> CreateChatClient(ModelCard card, EgressHost egressHost, ICredentialResolver credentials, BrainId? brainId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        return CreateChatClient(card.Id.Value, egressHost, credentials, brainId, endpoint: null, cancellationToken);
    }

    public async Task<IChatClient> CreateChatClient(
        string model,
        EgressHost egressHost,
        ICredentialResolver credentials,
        BrainId? brainId = null,
        string? endpoint = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        var deployment = DeploymentNameOf(model);
        var client = await CreateOpenAIClientAsync(egressHost, credentials, brainId, endpoint, cancellationToken).ConfigureAwait(false);

        return new ChatClientBuilder(client.GetChatClient(deployment).AsIChatClient())
            .ConfigureOptions(static options =>
            {
                if (options.ModelId is { Length: > 0 })
                {
                    options.ModelId = DeploymentNameOf(options.ModelId);
                }
                options.AdditionalProperties ??= [];
                options.AdditionalProperties.TryAdd("stream_options", new Dictionary<string, object?> { ["include_usage"] = true });
            })
            .Build();
    }

    public async Task<IEmbeddingGenerator<string, Embedding<float>>> CreateEmbeddingGenerator(
        ModelCard card,
        EgressHost egressHost,
        ICredentialResolver credentials,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        var client = await CreateOpenAIClientAsync(egressHost, credentials, brainId: null, pinnedEndpoint: null, cancellationToken).ConfigureAwait(false);
        return client.GetEmbeddingClient(DeploymentNameOf(card.Id.Value)).AsIEmbeddingGenerator();
    }

    internal async Task<OpenAIClient> CreateOpenAIClientAsync(
        EgressHost egressHost,
        ICredentialResolver credentials,
        BrainId? brainId = null,
        string? pinnedEndpoint = null,
        CancellationToken cancellationToken = default)
    {
        var (endpoint, apiKey, policy) = await ResolveAuthAsync(credentials, pinnedEndpoint, brainId, cancellationToken).ConfigureAwait(false);
        var options = new OpenAIClientOptions
        {
            NetworkTimeout = RequestTimeout,
            Endpoint = ProviderEndpointHttp.Require(endpoint, egressHost),
            Transport = ProviderEndpointHttp.Transport(egressHost),
        };
        return apiKey is not null
            ? new OpenAIClient(new ApiKeyCredential(apiKey), options)
            : new OpenAIClient(policy!, options);
    }

    internal async Task<(Uri Endpoint, string? ApiKey, AuthenticationPolicy? Policy)> ResolveAuthAsync(
        ICredentialResolver credentials,
        string? pinnedEndpoint,
        BrainId? brainId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        var resolved = await credentials.ResolveAsync(brainId, AiProvider.AzureFoundry, cancellationToken).ConfigureAwait(false);
        var rawEndpoint = pinnedEndpoint is { Length: > 0 } ? pinnedEndpoint : resolved.Endpoint;
        var endpoint = NormalizeEndpoint(rawEndpoint);

        if (resolved.IsConfigured)
        {
            return (endpoint, resolved.ApiKey, null);
        }

        if (IsTrustedEntraHost(endpoint))
        {
            return (endpoint, null, new BearerTokenPolicy(_tokenProviderFactory(), CognitiveServicesScope));
        }

        throw new ProviderUnavailableException(IntegrationId, IntegrationStatus.Unconfigured.ToString(), [AiIntegrations.ApiKeyField]);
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
