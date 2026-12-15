using System.ClientModel.Primitives;

namespace IntoChat.OS.Modules.AI.Models.AzureFoundry;

/// <summary>
/// Rewrites OpenAI v1 audio routes (<c>/openai/v1/audio/{transcriptions|translations|speech}</c>)
/// to Azure AI Foundry's deployment-scoped Cognitive Services audio route
/// (<c>/openai/deployments/{deployment}/audio/...?api-version=2025-03-01-preview</c>).
/// </summary>
internal sealed class AzureFoundryAudioRoutePolicy(
    Uri baseEndpoint,
    string deploymentName,
    bool useApiKeyHeader,
    string apiVersion = AzureFoundryAudioRoutePolicy.DefaultApiVersion) : PipelinePolicy
{
    internal const string DefaultApiVersion = "2025-03-01-preview";

    public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        Rewrite(message);
        ProcessNext(message, pipeline, currentIndex);
    }

    public override ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        Rewrite(message);
        return ProcessNextAsync(message, pipeline, currentIndex);
    }

    private void Rewrite(PipelineMessage message)
    {
        if (message.Request?.Uri is not { } uri)
        {
            return;
        }

        var idx = uri.AbsolutePath.IndexOf("/audio/", StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return;
        }

        var audioSuffix = uri.AbsolutePath[idx..];
        var builder = new UriBuilder(baseEndpoint)
        {
            Path = $"/openai/deployments/{Uri.EscapeDataString(deploymentName)}{audioSuffix}",
            Query = $"api-version={Uri.EscapeDataString(apiVersion)}",
            Fragment = string.Empty,
        };
        message.Request.Uri = builder.Uri;

        if (useApiKeyHeader
            && message.Request.Headers.TryGetValue("Authorization", out var auth)
            && !string.IsNullOrWhiteSpace(auth)
            && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            message.Request.Headers.Set("api-key", auth["Bearer ".Length..].Trim());
            message.Request.Headers.Remove("Authorization");
        }
    }
}
