using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models.Anthropic;

internal sealed class AnthropicProviderFactory : ApiKeyProviderFactory
{
    public override AiProvider Provider => AiProvider.Anthropic;

    public override async Task<IChatClient> CreateChatClient(string model, AIOptions configuration, IAiCredentials credentials, string? endpoint = null, CancellationToken cancellationToken = default)
    {
        var material = await credentials.MaterializeAsync(IntegrationId, cancellationToken).ConfigureAwait(false);
        var baseUrl = ProviderEndpointHttp.Require(EndpointOf(configuration, material.Snapshot, endpoint), configuration).OriginalString;
        var httpClient = ProviderEndpointHttp.Client(configuration);
        return new AnthropicMessagesChatClient(
            httpClient,
            material.Values[AiIntegrations.ApiKeyField],
            baseUrl,
            model,
            disposeHttp: false);
    }

    public override Task<IEmbeddingGenerator<string, Embedding<float>>> CreateEmbeddingGenerator(
        ModelCard card,
        AIOptions configuration,
        IAiCredentials credentials,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Anthropic does not provide embedding models.");
}
