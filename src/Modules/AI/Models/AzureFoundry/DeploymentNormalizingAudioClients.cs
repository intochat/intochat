using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models.AzureFoundry;

internal sealed class DeploymentNormalizingSpeechToTextClient(ISpeechToTextClient inner) : DelegatingSpeechToTextClient(inner)
{
    public override Task<SpeechToTextResponse> GetTextAsync(Stream audioSpeechStream, SpeechToTextOptions? options = null, CancellationToken cancellationToken = default)
        => base.GetTextAsync(audioSpeechStream, Normalize(options), cancellationToken);

    public override IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(Stream audioSpeechStream, SpeechToTextOptions? options = null, CancellationToken cancellationToken = default)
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
    public override Task<TextToSpeechResponse> GetAudioAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
        => base.GetAudioAsync(text, Normalize(options), cancellationToken);

    public override IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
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
