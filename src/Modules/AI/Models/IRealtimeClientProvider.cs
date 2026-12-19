using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models;

public sealed record RealtimeEndpointSpec(
    AiProvider Provider,
    string ModelId,
    string Credential,
    Uri? Endpoint,
    int InputSampleRate);

public sealed record AudioClientResolution<T>(
    T? Client,
    ModelId Model,
    string? Unavailable) where T : class;

public sealed record RealtimeClientResolution(
    IRealtimeClient? Client,
    ModelId Model,
    int InputRate,
    string? Unavailable);

public interface IRealtimeClientProvider
{
    IRealtimeClient CreateRealtimeClient(RealtimeEndpointSpec spec);

    ISpeechToTextClient? CreateGoogleSpeechToText(string modelId, string apiKey) => null;

    ITextToSpeechClient? CreateGoogleTextToSpeech(string modelId, string apiKey) => null;
}
