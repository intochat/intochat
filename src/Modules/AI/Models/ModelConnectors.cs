using DigitalBrain.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Media;
using IntoChat.OS.Modules.AI.Models.Signals;

namespace IntoChat.OS.Modules.AI.Models;

internal static class ModelConnectors
{
    public static ConnectorDefinition InferenceNode { get; } = new(
        IInferenceConnection.ConnectorId,
        "Inference Server / NVIDIA DGX Spark",
        ["bearer-token", "none"],
        [])
    {
        Neurons = [typeof(IInferenceConnection)],
        Signals = [typeof(InferenceNodeChanged), typeof(InferenceStarted), typeof(InferenceCompleted), typeof(InferenceFailed)],
    };

    public static ConnectorDefinition[] All { get; } = [InferenceNode, .. AiIntegrations.Definitions.Select(Connector)];

    private static ConnectorDefinition Connector(IntegrationSchema schema)
    {
        var provider = AiIntegrations.KeyedProviders.Single(provider => AiIntegrations.IdOf(provider) == schema.Id);
        Type[] media = provider switch
        {
            AiProvider.OpenAI or AiProvider.AzureFoundry => [typeof(IImageGenerator), typeof(IEmbeddingModel)],
            AiProvider.Google => [typeof(IEmbeddingModel)],
            _ => [],
        };
        Type[] signals = provider switch
        {
            AiProvider.OpenAI or AiProvider.AzureFoundry => [typeof(ImageGenerated), typeof(EmbeddingsGenerated), typeof(SpeechRecognized), typeof(SpeechSynthesized), typeof(MediaOperationFailed)],
            AiProvider.Google => [typeof(EmbeddingsGenerated), typeof(MediaOperationFailed)],
            _ => [],
        };
        return new(schema.Id, schema.DisplayName, ["api-key"], [schema.Id])
        {
            Neurons = [typeof(ILLM), .. media],
            Signals = [typeof(InferenceStarted), typeof(InferenceCompleted), typeof(InferenceFailed), .. signals],
        };
    }
}
