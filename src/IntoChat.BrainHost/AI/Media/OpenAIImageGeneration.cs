using System.ClientModel;
using IntoChat.Capabilities.Http;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Models.AzureFoundry;
using OpenAI;
using OpenAI.Images;

namespace IntoChat.Modules.AI.Media;

internal sealed class OpenAIImageGeneration(ModelCard card, IAiCredentials credentials, EgressHost? egressHost = null) : IImageGeneration, IConditionallyAvailable
{
    private const string DefaultMediaType = "image/png";
    private readonly EgressHost _egressHost = egressHost ?? EgressHost.Hosted;

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
        => ProviderFactoryRegistry.IsConfiguredAsync(card.Provider, credentials, cancellationToken);

    public async Task<GeneratedUiImage> GenerateAsync(string prompt, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var (openAiClient, deploymentModel) = await ResolveClientAsync(cancellationToken).ConfigureAwait(false);
        var image = await openAiClient.GetImageClient(deploymentModel).GenerateImageAsync(prompt, OptionsFor(card), cancellationToken).ConfigureAwait(false);
        var bytes = image.Value.ImageBytes ?? throw new InvalidOperationException($"{card.Name} returned no image bytes.");
        return new GeneratedUiImage(bytes.ToArray(), DefaultMediaType, card.Id.Value);
    }

    private async Task<(OpenAIClient Client, string Deployment)> ResolveClientAsync(CancellationToken cancellationToken)
    {
        if (card.Provider == AiProvider.AzureFoundry)
        {
            var client = await new AzureFoundryProviderFactory().CreateOpenAIClientAsync(_egressHost, credentials, null, cancellationToken).ConfigureAwait(false);
            return (client, AzureFoundryProviderFactory.DeploymentNameOf(card.Id.Value));
        }

        var material = await credentials.MaterializeAsync(AiIntegrations.IdOf(card.Provider), cancellationToken).ConfigureAwait(false);
        var apiKey = material.Values[AiIntegrations.ApiKeyField];
        var endpoint = material.Snapshot.Settings.GetValueOrDefault(AiIntegrations.EndpointField) is { Length: > 0 } named ? new Uri(named) : null;
        return (new OpenAIClient(new ApiKeyCredential(apiKey), ProviderEndpointHttp.OpenAI(_egressHost, endpoint)), card.Id.Value);
    }

    internal static ImageGenerationOptions OptionsFor(ModelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return card.Id.Value.StartsWith("dall-e", StringComparison.OrdinalIgnoreCase)
            ? new ImageGenerationOptions { ResponseFormat = GeneratedImageFormat.Bytes }
            : new ImageGenerationOptions();
    }
}
