using System.ClientModel;
using IntoChat.OS.Modules.AI.Media;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Models.AzureFoundry;
using OpenAI;
using OpenAI.Images;

namespace IntoChat.OS.Modules.AI;

internal sealed class OpenAIImageGeneration(ModelCard card, IAiCredentials credentials, AIOptions? options = null) : IImageGeneration, IConditionallyAvailable
{
    private const string DefaultMediaType = "image/png";
    private readonly AIOptions _options = options ?? new AIOptions();

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
        => ProviderFactoryRegistry.IsConfiguredAsync(card.Provider, _options, credentials, cancellationToken);

    public async Task<GeneratedUiImage> GenerateAsync(string prompt, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var (openAiClient, deploymentModel) = await ResolveClientAsync(cancellationToken).ConfigureAwait(false);
        var client = openAiClient.GetImageClient(deploymentModel);
        var image = await client.GenerateImageAsync(prompt, OptionsFor(card), cancellationToken).ConfigureAwait(false);
        var bytes = image.Value.ImageBytes ?? throw new InvalidOperationException($"{card.Name} returned no image bytes.");
        return new GeneratedUiImage(bytes.ToArray(), DefaultMediaType, card.Id.Value);
    }

    private async Task<(OpenAIClient Client, string Deployment)> ResolveClientAsync(CancellationToken cancellationToken)
    {
        if (card.Provider == AiProvider.AzureFoundry)
        {
            var client = await new AzureFoundryProviderFactory().CreateOpenAIClientAsync(_options, credentials, null, cancellationToken).ConfigureAwait(false);
            return (client, AzureFoundryProviderFactory.DeploymentNameOf(card.Id.Value));
        }

        var material = await credentials.MaterializeAsync(AiIntegrations.IdOf(card.Provider), cancellationToken).ConfigureAwait(false);
        var apiKey = material.Values[AiIntegrations.ApiKeyField];
        var endpoint = material.Snapshot.Settings.GetValueOrDefault(AiIntegrations.EndpointField) is { Length: > 0 } named ? new Uri(named) : null;
        return (new OpenAIClient(new ApiKeyCredential(apiKey), ProviderEndpointHttp.OpenAI(_options, endpoint)), card.Id.Value);
    }

    internal static ImageGenerationOptions OptionsFor(ModelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return card.Id.Value.StartsWith("dall-e", StringComparison.OrdinalIgnoreCase)
            ? new ImageGenerationOptions { ResponseFormat = GeneratedImageFormat.Bytes }
            : new ImageGenerationOptions();
    }
}
